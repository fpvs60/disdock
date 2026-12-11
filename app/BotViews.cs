using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DockApp {
 static class St {
  public static IEnumerable<object> Bots(object s){return Json.Array(Json.Get(s,"bots"));}
  public static object Bot(object s,string id){return Bots(s).FirstOrDefault(b=>Json.Str(b,"id")==id);}
  public static object Selected(object s){return Bot(s,Json.Str(s,"selected"));}
  public static string Name(object s,string id){var b=Bot(s,id);return b!=null?Json.Str(b,"name"):id==""?"Disdock":id;}
  public static bool? Running(object b){var v=Json.Get(b,"running");return v is bool?(bool?)(bool)v:null;}
  public static ComboBox Combo(params string[][] items){var c=new ComboBox{FontSize=12.5,MinWidth=150,Padding=new Thickness(8,5,8,5)};foreach(var i in items)c.Items.Add(new ComboBoxItem{Content=i[1],Tag=i[0]});c.SelectedIndex=0;return c;}
  public static string Value(ComboBox c){var i=c.SelectedItem as ComboBoxItem;return i==null?"":Convert.ToString(i.Tag);}
 }

 // ================= Mes bots =================
 sealed class BotsView : View {
  public override string Title{get{return L.T("Mes bots","My bots");}}
  public override string Subtitle{get{return L.T("Votre hébergement, au même endroit.","Your hosting, in one place.");}}
  public override bool Fill{get{return true;}}
  readonly ContentControl rootHost=new ContentControl();readonly StackPanel normalStack;
  readonly TextBlock count=Ui.Small(L.T("Connectez Disdock pour afficher vos bots.","Connect Disdock to see your bots."));
  readonly Button refreshBtn,panelBtn,addBtn;readonly StackPanel toolsPanel=new StackPanel{Orientation=Orientation.Horizontal};
  readonly UniformGrid cards=new UniformGrid{Columns=2};readonly Dictionary<string,BotCard> cardById=new Dictionary<string,BotCard>();
  readonly Border empty;readonly TextBlock emptyTitle=Ui.T(L.T("Votre espace est prêt.","Your space is ready."),15,"Text",true),emptyText=Ui.Small(L.T("Connectez Disdock à votre serveur pour retrouver vos bots.","Connect Disdock to your server to find your bots."));
  readonly Border workspace;readonly DockPanel wsLayout=new DockPanel();readonly TextBlock wsName=Ui.H2(""),wsState=Ui.Small("");
  readonly Button start,restart,stop,install;readonly Dictionary<string,Button> tabs=new Dictionary<string,Button>();readonly Border tabBody=new Border{Padding=new Thickness(20,14,20,16)};
  string tab="console",selected="";bool fileMode;
  internal readonly ConsolePanel Console;internal readonly ConfigPanel Config;internal readonly ExplorerPanel Explorer;internal readonly DeployPanel Deploy;

  public BotsView(){
   Console=new ConsolePanel(this);Config=new ConfigPanel(this);Explorer=new ExplorerPanel(this);Deploy=new DeployPanel(this);
   panelBtn=Ui.Btn("PufferPanel ↗",()=>Main.Call("panel"),"DkQuiet");
   addBtn=Ui.Btn(L.T("＋ Ajouter un bot","＋ Add a bot"),AddBot,"DkPrimary");
   addBtn.Margin=new Thickness(8,0,0,0);toolsPanel.Children.Add(panelBtn);toolsPanel.Children.Add(addBtn);
   refreshBtn=Ui.Btn(L.T("↻ Actualiser","↻ Refresh"),()=>Main.Call("refresh"),"DkText");
   var listHead=new DockPanel{Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(refreshBtn,Dock.Right);listHead.Children.Add(refreshBtn);count.VerticalAlignment=VerticalAlignment.Center;listHead.Children.Add(count);
   var emptyBody=Ui.Stack(8,emptyTitle,emptyText,Ui.Btn(L.T("Ouvrir les réglages","Open settings"),()=>{Main.Show("settings");return Task.FromResult(0);}));
   foreach(var c in emptyBody.Children.OfType<FrameworkElement>())c.HorizontalAlignment=HorizontalAlignment.Center;
   empty=new Border{BorderBrush=Ui.Hex("#BDCBBC"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(16),Background=Ui.Hex("#F3F5EF"),Padding=new Thickness(24,34,24,34),Child=emptyBody};

   start=Ui.Btn(L.T("▷ Démarrer","▷ Start"),()=>Main.Call("action",D("action","start")));
   restart=Ui.Btn(L.T("↻ Redémarrer","↻ Restart"),()=>BotAction("restart"));stop=Ui.Btn(L.T("□ Arrêter","□ Stop"),()=>BotAction("stop"),"DkDanger");
   install=Ui.Btn(L.T("⤓ Installer les dépendances","⤓ Install dependencies"),()=>Main.Call("botInstall"));install.ToolTip=L.T("Lance la commande d’installation du bot (npm ci, pip install…) ; suivez-la dans la console.","Runs the bot install command (npm ci, pip install…); follow it in the console.");
   var actions=Ui.Row(install,start,restart,stop);
   var nameRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};nameRow.Children.Add(new Ellipse{Width=7,Height=7,Fill=Ui.B("Primary"),Margin=new Thickness(0,0,9,0)});nameRow.Children.Add(wsName);wsState.Margin=new Thickness(8,2,0,0);nameRow.Children.Add(wsState);
   var wsHead=new DockPanel{Margin=new Thickness(20,14,20,4)};DockPanel.SetDock(actions,Dock.Right);wsHead.Children.Add(actions);wsHead.Children.Add(nameRow);
   // Fenêtre étroite : les actions passent sous le nom au lieu de le recouvrir
   wsHead.SizeChanged+=(o,e)=>{var dock=e.NewSize.Width<620?Dock.Bottom:Dock.Right;if(DockPanel.GetDock(actions)!=dock){DockPanel.SetDock(actions,dock);actions.Margin=new Thickness(0,dock==Dock.Bottom?8:0,0,0);}};
   var tabRow=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(20,0,20,0)};
   foreach(var t in new[]{new[]{"console","Console"},new[]{"files",L.T("Fichiers","Files")},new[]{"config","Configuration"},new[]{"deploy",L.T("Déploiement GitHub","GitHub deploy")}}){var key=t[0];var b=new Button{Content=t[1],Style=Ui.S("DkTab")};b.Click+=(o,e)=>SetTab(key);tabs[key]=b;tabRow.Children.Add(b);}
   var tabLine=new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,0,0,1),Child=tabRow};
   DockPanel.SetDock(wsHead,Dock.Top);DockPanel.SetDock(tabLine,Dock.Top);wsLayout.Children.Add(wsHead);wsLayout.Children.Add(tabLine);wsLayout.Children.Add(tabBody);
   workspace=Ui.Card(wsLayout,0);workspace.Visibility=Visibility.Collapsed;
   cards.Margin=new Thickness(-8,0,-8,0);
   normalStack=Ui.Stack(0,listHead,cards,empty);
   Root=rootHost;ApplyMode();SetTab("console");
  }
  public override FrameworkElement Tools{get{return toolsPanel;}}
  static Dictionary<string,object> D(params object[] kv){var d=new Dictionary<string,object>();for(int i=0;i+1<kv.Length;i+=2)d[(string)kv[i]]=kv[i+1];return d;}

  async Task BotAction(string action){
   var b=St.Selected(Main.S);if(b==null)return;
   if(!Dialogs.Confirm(Main,action=="stop"?L.T("Arrêter le bot ?","Stop the bot?"):L.T("Redémarrer le bot ?","Restart the bot?"),Json.Str(b,"name")+" sera "+(action=="stop"?L.T("arrêté.","stopped."):L.T("redémarré.","restarted."))))return;
   await Main.Call("action",D("action",action));
  }
  public void SetTab(string key){
   tab=key;foreach(var kv in tabs)kv.Value.Tag=kv.Key==key?"current":null;
   tabBody.Child=key=="console"?(UIElement)Console.Root:key=="files"?Explorer.Root:key=="deploy"?Deploy.Root:(UIElement)Config.Root;
   Deploy.Shown(key=="deploy"&&Main!=null&&!Main.Testing);
   tabBody.Padding=key=="files"?new Thickness(0):new Thickness(20,14,20,16);
   if(key=="config"&&Main!=null&&!Main.Testing)Config.Open();
   if(key=="files"&&Main!=null&&!Main.Testing&&!Explorer.Loaded&&Json.Bool(Main.S,"apiReady"))Ui.Run(()=>Explorer.Load(""));
   ApplyMode();
  }
  // Mode fichiers : l'explorateur occupe toute la hauteur.
  void ApplyMode(){
   bool want=tab=="files"&&Main!=null&&St.Selected(Main.S)!=null;
   if(want==fileMode&&rootHost.Content!=null)return;fileMode=want;
   var sv=rootHost.Content as ScrollViewer;if(sv!=null)sv.Content=null;rootHost.Content=null;
   normalStack.Children.Remove(workspace);
   if(fileMode){workspace.Margin=new Thickness(0);rootHost.Content=workspace;}
   else{workspace.Margin=new Thickness(0,16,0,0);normalStack.Children.Add(workspace);rootHost.Content=new ScrollViewer{Content=normalStack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(0,0,6,0)};}
  }

  async Task AddBot(){
   if(Json.Str(Main.S,"agent")!="disdockd"){if(Dialogs.Confirm(Main,L.T("Ajouter un bot","Add a bot"),L.T("Avec PufferPanel, la création et l’installation se font dans son interface. Revenez ensuite ici et cliquez sur Actualiser.","With PufferPanel, bots are created in its own interface. Come back here and click Refresh afterwards.")))await Main.Call("panel");return;}
   var catalogue=await Main.Call("templates");var d=Dialogs.NewBot(Main,Json.Array(Json.Get(catalogue,"templates")).ToArray());if(d==null)return;
   await Main.Call("botCreate",d);bool fromTemplate=d.ContainsKey("template");SetTab(fromTemplate?"config":"files");
   Main.ShowNotice(fromTemplate?L.T("Bot créé depuis le modèle. Étapes suivantes : son token ici, puis « Installer les dépendances », puis Démarrer.","Bot created from the template. Next: its token here, then “Install dependencies”, then Start."):L.T("Bot créé. Ajoutez ses fichiers ici, son token dans Configuration, puis installez ses dépendances et démarrez-le.","Bot created. Add its files here, its token in Configuration, then install its dependencies and start it."));
  }
  public override void Render(){
   var s=Main.S;bool on=Json.Bool(s,"connected"),api=Json.Bool(s,"apiReady"),busy=Json.Bool(s,"busy"),fileBusy=Json.Bool(s,"fileBusy");
   string agent=Json.Str(s,"agent");bool disdockd=agent=="disdockd";
   panelBtn.Visibility=agent=="pufferpanel"?Visibility.Visible:Visibility.Collapsed;install.Visibility=disdockd?Visibility.Visible:Visibility.Collapsed;
   panelBtn.IsEnabled=on;addBtn.IsEnabled=on&&(api||agent=="pufferpanel");refreshBtn.IsEnabled=api;
   var bots=St.Bots(s).ToList();
   count.Text=api?bots.Count+L.T(" bot"+(bots.Count>1?"s":"")+" accessible"+(bots.Count>1?"s":"")," bot"+(bots.Count>1?"s":"")+" available"):L.T("Connectez l’agent du serveur pour afficher vos bots.","Connect the server agent to see your bots.");
   var ids=new HashSet<string>(bots.Select(b=>Json.Str(b,"id")));
   foreach(var id in cardById.Keys.Where(k=>!ids.Contains(k)).ToList()){cards.Children.Remove(cardById[id]);cardById.Remove(id);}
   foreach(var b in bots){
    string id=Json.Str(b,"id");BotCard card;
    if(!cardById.TryGetValue(id,out card)){card=new BotCard(()=>Ui.Run(async()=>{await Main.Call("select",D("id",id));SetTab("console");}));cardById[id]=card;cards.Children.Add(card);}
    card.Update(b,id==Json.Str(s,"selected"),api&&!fileBusy);
   }
   cards.Columns=Math.Max(1,Math.Min(2,bots.Count));
   empty.Visibility=bots.Count==0?Visibility.Visible:Visibility.Collapsed;
   emptyTitle.Text=api?L.T("Aucun bot accessible.","No bot available."):L.T("Votre espace est prêt.","Your space is ready.");
   emptyText.Text=api?(disdockd?L.T("Créez votre premier bot avec « Ajouter un bot ».","Create your first bot with “Add a bot”."):L.T("Créez un bot dans PufferPanel ou vérifiez les droits de votre client API.","Create a bot in PufferPanel or check your API client rights.")):L.T("Connectez Disdock à votre serveur pour retrouver vos bots.","Connect Disdock to your server to find your bots.");
   var sel=St.Selected(s);string selId=Json.Str(s,"selected");
   if(selected!=selId){selected=selId;Explorer.Reset(selId);}
   workspace.Visibility=sel==null?Visibility.Collapsed:Visibility.Visible;
   if(sel!=null){
    wsName.Text=Json.Str(sel,"name");wsState.Text="· "+Json.Str(sel,"state");var run=St.Running(sel);
    start.IsEnabled=!busy&&api&&run!=true;stop.IsEnabled=restart.IsEnabled=!busy&&api&&run==true;install.IsEnabled=!busy&&api&&!Json.Bool(sel,"installing");
   }
   tabs["deploy"].Visibility=disdockd?Visibility.Visible:Visibility.Collapsed;if(!disdockd&&tab=="deploy")SetTab("console");
   Console.Update(s);Config.Update(s);Explorer.Update(s);Deploy.Update(s);ApplyMode();
  }

  // Éditeur de fichier partagé (explorateur, import).
  internal async Task OpenEditor(string path,bool create){
   var file=await Main.Call(create?"new":"read",D("path",path));string ticket=Json.Str(file,"ticket");
   string name=Json.Str(file,"botName");
   Dialogs.Editor(Main,(name==""?L.T("Ce bot","This bot"):name)+" · /"+Json.Str(file,"path"),Json.Str(file,"text"),async text=>{await Main.Call("write",D("ticket",ticket,"text",text));Explorer.Invalidate();});
  }
 }

 sealed class BotCard : Border {
  readonly TextBlock avatar=new TextBlock{FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=Ui.B("Primary"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
  readonly TextBlock name=Ui.H2("");readonly Badge badge=new Badge("—");
  readonly TextBlock mem=new TextBlock{FontSize=19,Foreground=Ui.B("Text")},cpu=new TextBlock{FontSize=19,Foreground=Ui.B("Text")};readonly Button manage;
  public BotCard(Action onManage){
   Background=Ui.B("Panel");BorderBrush=Ui.B("Line");BorderThickness=new Thickness(1);CornerRadius=new CornerRadius(14);Padding=new Thickness(20,16,20,14);Margin=new Thickness(8,0,8,16);
   var top=new DockPanel();DockPanel.SetDock(badge,Dock.Right);badge.VerticalAlignment=VerticalAlignment.Top;top.Children.Add(badge);
   var idp=new StackPanel{Orientation=Orientation.Horizontal};idp.Children.Add(new Border{Width=36,Height=36,CornerRadius=new CornerRadius(10),Background=Ui.B("Soft"),Child=avatar,Margin=new Thickness(0,0,11,0)});
   var info=new StackPanel{VerticalAlignment=VerticalAlignment.Center};info.Children.Add(name);info.Children.Add(Ui.Small(L.T("Bot Discord","Discord bot")));idp.Children.Add(info);top.Children.Add(idp);
   var res=Ui.Columns(18,Stat(L.T("Mémoire","Memory"),mem),Stat("CPU",cpu));res.Margin=new Thickness(0,14,0,10);
   manage=new Button{Content=L.T("Gérer →","Manage →"),Style=Ui.S("DkButton"),MinHeight=30,Padding=new Thickness(12,4,12,4),FontSize=12};manage.Click+=(o,e)=>onManage();
   var foot=new DockPanel();DockPanel.SetDock(manage,Dock.Right);foot.Children.Add(manage);var cap=Ui.Small(L.T("Données du serveur","Server data"));cap.VerticalAlignment=VerticalAlignment.Center;foot.Children.Add(cap);
   Child=Ui.Stack(0,top,res,new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(0,10,0,0),Child=foot});
  }
  static FrameworkElement Stat(string label,TextBlock value){var s=new StackPanel();s.Children.Add(Ui.Small(label));s.Children.Add(value);return s;}
  public void Update(object b,bool sel,bool canManage){
   string n=Json.Str(b,"name");name.Text=n;avatar.Text=n.Length>=2?n.Substring(0,2).ToUpper():"?";
   badge.Set(Json.Str(b,"state"),St.Running(b)==true?"":"off");
   var m=Json.Get(b,"memory");double mv=Json.Num(b,"memory");mem.Text=m==null?"—":mv>=1073741824?Ui.Num(mv/1073741824)+L.T(" Gio"," GiB"):Ui.Num(mv/1048576,0)+L.T(" Mio"," MiB");
   cpu.Text=Json.Get(b,"cpu")==null?"—":Ui.Num(Json.Num(b,"cpu"),1)+" %";
   BorderBrush=sel?Ui.Hex("#9EBFB1"):Ui.B("Line");manage.IsEnabled=canManage;
  }
 }

 // ================= Console (recherche, niveaux, pause, export) =================
 sealed class ConsolePanel {
  readonly BotsView owner;public readonly FrameworkElement Root;
  readonly TextBox terminal=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontFamily=Ui.Mono,FontSize=12,Height=330,Padding=new Thickness(14,10,14,10),BorderThickness=new Thickness(0)};
  readonly TextBox search=Ui.Input(),command=Ui.Input();readonly ComboBox level=St.Combo(new[]{"all",L.T("Tous les niveaux","All levels")},new[]{"error",L.T("Erreurs","Errors")},new[]{"warning",L.T("Avertissements","Warnings")},new[]{"info",L.T("Informations","Information")});
  readonly Button pause,export,clear,send;readonly CheckBox follow=new CheckBox{Content=L.T("Défilement automatique","Auto-scroll"),IsChecked=true,FontSize=11.5};
  readonly TextBlock live=Ui.Small(L.T("Collecte active","Collecting")),countText=Ui.Small(""),healthText=Ui.T("",12.5);readonly Border health;
  string bot="",latest="",frozen="",key="";bool paused;object state;
  static readonly Regex Err=new Regex(@"\b(error|critical|fatal|exception|traceback|LoginFailure|ModuleNotFoundError)\b",RegexOptions.IgnoreCase),Warn=new Regex(@"\b(warn(?:ing)?|avertissement)\b",RegexOptions.IgnoreCase);
  public ConsolePanel(BotsView o){
   owner=o;terminal.Background=Ui.B("Terminal");terminal.Foreground=Ui.B("TerminalText");
   clear=Ui.Btn(L.T("Vider la console","Clear console"),()=>owner.Main.Call("clearConsole",new Dictionary<string,object>{{"bot",Json.Str(owner.Main.S,"selected")}}));clear.ToolTip=L.T("Vider l’affichage local de la console","Clear the local console display");
   var head=new DockPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(clear,Dock.Right);head.Children.Add(clear);var lbl=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};lbl.Children.Add(new Ellipse{Width=6,Height=6,Fill=Ui.B("Primary"),Margin=new Thickness(0,0,7,0)});lbl.Children.Add(Ui.T(L.T("Sortie du bot","Bot output"),12.5,"Text",true));head.Children.Add(lbl);
   pause=Ui.Btn("Pause",()=>{paused=!paused;if(paused)frozen=latest;Render();return Task.FromResult(0);});
   export=Ui.Btn(L.T("Exporter les logs","Export logs"),()=>owner.Main.Call("consoleExport",new Dictionary<string,object>{{"bot",Json.Str(owner.Main.S,"selected")}}));
   search.TextChanged+=(s,e)=>Render();level.SelectionChanged+=(s,e)=>Render();search.ToolTip="Ctrl+F";
   var sf=Ui.Field(L.T("Rechercher (Ctrl+F)","Search (Ctrl+F)"),search);sf.Width=260;var lf=Ui.Field(L.T("Niveau","Level"),level);
   var tools=new WrapPanel{Margin=new Thickness(0,0,0,10)};foreach(var x in new FrameworkElement[]{sf,lf,pause,export}){x.Margin=new Thickness(0,0,10,6);x.VerticalAlignment=VerticalAlignment.Bottom;tools.Children.Add(x);}
   health=new Border{Background=Ui.B("Soft"),CornerRadius=new CornerRadius(9),Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,10),Child=healthText,Visibility=Visibility.Collapsed};
   send=Ui.Btn(L.T("Envoyer ↵","Send ↵"),Send);
   command.KeyDown+=async(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;await Ui.Run(Send);}};
   var cmd=new DockPanel{Margin=new Thickness(0,10,0,0)};var prefix=new TextBlock{Text="›",FontFamily=Ui.Mono,FontSize=15,Foreground=Ui.B("Primary"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
   DockPanel.SetDock(prefix,Dock.Left);DockPanel.SetDock(send,Dock.Right);send.Margin=new Thickness(10,0,0,0);cmd.Children.Add(prefix);cmd.Children.Add(send);cmd.Children.Add(command);
   var meta=new WrapPanel{Margin=new Thickness(0,10,0,0)};foreach(var x in new FrameworkElement[]{follow,live,countText}){x.Margin=new Thickness(0,0,16,0);meta.Children.Add(x);}
   Root=Ui.Stack(0,head,tools,health,new Border{CornerRadius=new CornerRadius(10),Background=Ui.B("Terminal"),ClipToBounds=true,Child=terminal},cmd,meta);
   Root.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;search.Focus();search.SelectAll();}};
  }
  async Task Send(){string text=command.Text;if(string.IsNullOrWhiteSpace(text))return;send.IsEnabled=false;try{await owner.Main.Call("command",new Dictionary<string,object>{{"text",text}});command.Text="";}finally{send.IsEnabled=Json.Bool(owner.Main.S,"apiReady");}}
  static string Severity(string line){return Err.IsMatch(line)?"error":Warn.IsMatch(line)?"warning":"info";}
  internal static List<string> SelectLines(string text,string query,string lvl){
   string previous="info";var output=new List<string>();
   foreach(var line in text.Split('\n')){string cur=Severity(line);previous=line.Length>0&&char.IsWhiteSpace(line[0])&&cur=="info"?previous:cur;
    if((query==""||line.ToLowerInvariant().Contains(query))&&(lvl=="all"||previous==lvl))output.Add(line);}
   return output;
  }
  void Render(){
   string raw=paused?frozen:latest,q=search.Text.ToLowerInvariant(),lvl=St.Value(level),k=raw.Length+"|"+raw.GetHashCode()+"|"+q+"|"+lvl;
   if(k!=key){key=k;var lines=SelectLines(raw,q,lvl);var vis=lines.Skip(Math.Max(0,lines.Count-3000)).ToList();
    double at=terminal.VerticalOffset;terminal.Text=vis.Count>0&&string.Join("",vis)!=""?string.Join("\n",vis):raw!=""?L.T("Aucune ligne ne correspond aux filtres.","No line matches the filters."):L.T("La console ne contient aucune ligne pour le moment.","The console has no lines yet.");
    if(follow.IsChecked==true&&!paused)terminal.ScrollToEnd();else terminal.ScrollToVerticalOffset(at);
    countText.Text=vis.Count(x=>x!="")+L.T(" ligne(s) affichée(s)"," line(s) shown")+(lines.Count>3000?L.T(" · seules les 3 000 dernières sont affichées"," · only the last 3,000 are shown"):"");}
   pause.Content=paused?L.T("Reprendre le direct","Back to live"):"Pause";live.Text=paused?L.T("Affichage en pause · la collecte continue","Display paused · collection continues"):L.T("Collecte active · lecture après envoi de commande","Collecting · read after sending a command");
   export.IsEnabled=state!=null&&Json.Str(state,"logs")!="";
  }
  public void Update(object s){
   state=s;string sel=Json.Str(s,"selected");
   if(bot!=sel||!Json.Bool(s,"connected")){bot=sel;paused=false;frozen="";}
   string logs=Json.Str(s,"logs");if(logs==""&&latest!=""){paused=false;frozen="";}latest=logs;Render();
   var b=St.Selected(s);clear.IsEnabled=b!=null&&logs!="";command.IsEnabled=send.IsEnabled=Json.Bool(s,"apiReady");
   var h=b==null?null:Json.Get(b,"health");health.Visibility=h==null?Visibility.Collapsed:Visibility.Visible;
   if(h!=null){healthText.Text=Json.Str(h,"detail");string st=Json.Str(h,"status");health.Background=Ui.Hex(st=="error"?"#FBE9E7":st=="warning"||st=="checking"?"#FFF3DC":"#EAF3EC");}
  }
 }

 // ================= Configuration : jeton Discord, sauvegardes, variables =================
 sealed class ConfigPanel {
  readonly BotsView owner;public readonly FrameworkElement Root;
  readonly PasswordBox hidden=new PasswordBox{IsEnabled=false};readonly TextBox shown=Ui.Input();readonly Grid tokenBox=new Grid();
  readonly Button toggle,check,save,backupLoad,backupRestore;readonly TextBlock tokenStatus=Ui.Small(""),idName=Ui.T("",13,"Text",true),idId=Ui.Small(""),backupStatus=Ui.Small(L.T("Sauvegardes chiffrées sur ce compte Windows.","Backups encrypted on this Windows account."));
  readonly Image avatar=new Image{Width=40,Height=40,Margin=new Thickness(0,0,10,0)};readonly Border identity;readonly ComboBox backups=new ComboBox{FontSize=12.5,MinWidth=320};
  Button panelLink;
  string bot="",backupBot="";object info,verified;string verifiedValue="";bool busy,attempted,revealed;int sequence;List<object> backupList=new List<object>();
  public ConfigPanel(BotsView o){
   owner=o;hidden.Style=Ui.S("DkPassword");shown.Visibility=Visibility.Collapsed;tokenBox.Children.Add(hidden);tokenBox.Children.Add(shown);tokenBox.MinWidth=280;
   hidden.PasswordChanged+=(s,e)=>{verified=null;identity.Visibility=Visibility.Collapsed;};shown.TextChanged+=(s,e)=>{verified=null;identity.Visibility=Visibility.Collapsed;};
   toggle=Ui.Btn(L.T("Afficher","View"),Toggle);check=Ui.Btn(L.T("Vérifier avec Discord","Check with Discord"),async()=>{await Verify();});save=Ui.Btn(L.T("Enregistrer le token","Save token"),Save,"DkPrimary");
   var idRow=new StackPanel{Orientation=Orientation.Horizontal};idRow.Children.Add(avatar);var idt=new StackPanel{VerticalAlignment=VerticalAlignment.Center};idt.Children.Add(idName);idt.Children.Add(idId);idRow.Children.Add(idt);
   identity=new Border{Background=Ui.B("Soft"),CornerRadius=new CornerRadius(10),Padding=new Thickness(10),Margin=new Thickness(0,8,0,0),Child=idRow,Visibility=Visibility.Collapsed,HorizontalAlignment=HorizontalAlignment.Left};
   var tokenRow=new WrapPanel();foreach(var x in new FrameworkElement[]{tokenBox,toggle,check,save}){x.Margin=new Thickness(0,0,8,6);tokenRow.Children.Add(x);}
   var tokenCard=Card(L.T("Token du bot","Bot token"),L.T("Identifiant secret de connexion à Discord. Un champ vide conserve le token actuel.","Secret identifier used to connect to Discord. An empty field keeps the current token."),Ui.Stack(0,Ui.Small(L.T("Token Discord","Discord token")),tokenRow,identity,tokenStatus));
   backupLoad=Ui.Btn(L.T("Charger les sauvegardes","Load backups"),LoadBackups);backupRestore=Ui.Btn(L.T("Restaurer","Restore"),RestoreBackup);backupRestore.IsEnabled=false;
   backups.SelectionChanged+=(s,e)=>backupRestore.IsEnabled=backups.SelectedIndex>0;
   var bRow=new WrapPanel();foreach(var x in new FrameworkElement[]{backupLoad,Ui.Field(L.T("Sauvegarde du bot sélectionné","Backup of the selected bot"),backups),backupRestore}){x.Margin=new Thickness(0,0,10,6);x.VerticalAlignment=VerticalAlignment.Bottom;bRow.Children.Add(x);}
   var backupCard=Card(L.T("Sauvegardes avant modification","Backups before changes"),L.T("Avant un enregistrement, remplacement par import, changement de token ou de variables, le contenu précédent est chiffré et vérifié sur ce compte Windows. Ce coffre ne remplace pas une sauvegarde des bases de données en cours d’utilisation.","Before a save, an import that replaces files, or a token or variable change, the previous content is encrypted and verified on this Windows account. This vault does not replace a backup of databases in use."),Ui.Stack(4,bRow,backupStatus));
   var vars=Ui.Stack(8,Ui.H2(L.T("Variables de lancement","Start variables")),Ui.T(L.T("Fichier de lancement, dépendances et variables définis par le modèle de votre bot.","Start file, dependencies and variables defined by your bot template."),12.5,"Secondary"),Ui.Row(Ui.Btn(L.T("Modifier les variables","Edit variables"),EditVariables,"DkPrimary"),panelLink=Ui.Btn(L.T("Options avancées dans PufferPanel ↗","Advanced options in PufferPanel ↗"),()=>owner.Main.Call("panel"))));
   Root=Ui.Stack(14,tokenCard,backupCard,vars);
   Reset();ResetBackups();
  }
  static FrameworkElement Card(string title,string help,UIElement body){var t=Ui.T(help,12.5,"Secondary");t.Margin=new Thickness(0,4,0,10);return new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(16,14,16,14),Child=Ui.Stack(0,Ui.H2(title),t,body)};}
  string Value{get{return revealed?shown.Text:hidden.Password;}set{shown.Text=value;hidden.Password=value;}}
  void Mask(){if(revealed){hidden.Password=shown.Text;}revealed=false;shown.Visibility=Visibility.Collapsed;hidden.Visibility=Visibility.Visible;toggle.Content=L.T("Afficher","View");}
  void Reset(){Value="";hidden.IsEnabled=shown.IsEnabled=false;info=null;attempted=false;verified=null;verifiedValue="";identity.Visibility=Visibility.Collapsed;Mask();check.IsEnabled=toggle.IsEnabled=save.IsEnabled=false;tokenStatus.Text=L.T("Ouvrez la configuration pour charger le token de ce bot.","Open the configuration to load this bot token.");}
  void ResetBackups(){backupBot="";backupList.Clear();backups.Items.Clear();backups.Items.Add(L.T("Charger les sauvegardes de ce bot","Load this bot backups"));backups.SelectedIndex=0;backupRestore.IsEnabled=false;backupStatus.Text=L.T("Sauvegardes chiffrées sur ce compte Windows. Chargez la liste pour le bot sélectionné.","Backups encrypted on this Windows account. Load the list for the selected bot.");}
  public void Open(){if(bot!=""&&info==null&&!busy&&Json.Bool(owner.Main.S,"apiReady"))Ui.Run(Load);}
  async Task Load(){
   if(bot==""||info!=null||busy)return;string expected=bot;int id=++sequence;busy=true;attempted=true;tokenStatus.Text=L.T("Chargement de la configuration…","Loading configuration…");
   try{var data=await owner.Main.Call("botTokenLoad",new Dictionary<string,object>{{"bot",expected}});if(id!=sequence||expected!=bot)return;
    info=data;hidden.IsEnabled=shown.IsEnabled=true;bool conf=Json.Bool(data,"configured");hidden.ToolTip=conf?L.T("Token enregistré · laisser vide pour le conserver","Token saved · leave empty to keep it"):L.T("Renseigner le token Discord","Enter the Discord token");
    check.IsEnabled=toggle.IsEnabled=save.IsEnabled=true;tokenStatus.Text=(conf?L.T("Token enregistré","Token saved"):L.T("Aucun token enregistré","No token saved"))+" · "+Json.Str(data,"storage");}
   catch(Exception ex){if(id==sequence)tokenStatus.Text=ex.Message;throw;}finally{busy=false;}
  }
  async Task Toggle(){
   if(info==null||busy)return;if(revealed){Mask();return;}string expected=bot;int id=sequence;
   if(Value==""&&Json.Bool(info,"configured")){busy=true;toggle.IsEnabled=false;try{var d=await owner.Main.Call("botTokenReveal",new Dictionary<string,object>{{"bot",expected},{"ticket",Json.Str(info,"ticket")}});if(id!=sequence||expected!=bot)return;Value=Json.Str(d,"value");}finally{busy=false;toggle.IsEnabled=info!=null;}}
   if(id==sequence){shown.Text=hidden.Password;revealed=true;hidden.Visibility=Visibility.Collapsed;shown.Visibility=Visibility.Visible;toggle.Content=L.T("Masquer","Hide");}
  }
  async Task<object> Verify(){
   if(info==null||busy)return null;string expected=bot;int id=sequence;busy=true;check.IsEnabled=save.IsEnabled=toggle.IsEnabled=false;string value=Value;Mask();
   try{var d=await owner.Main.Call("botTokenCheck",new Dictionary<string,object>{{"bot",expected},{"ticket",Json.Str(info,"ticket")},{"value",value}});if(id!=sequence)return null;
    verified=d;verifiedValue=value;idName.Text=Json.Str(d,"name");idId.Text="ID "+Json.Str(d,"id");identity.Visibility=Visibility.Visible;avatar.Source=DataImage(Json.Str(d,"avatar"));avatar.Visibility=avatar.Source==null?Visibility.Collapsed:Visibility.Visible;tokenStatus.Text=Json.Str(d,"note");return d;}
   finally{busy=false;check.IsEnabled=save.IsEnabled=toggle.IsEnabled=info!=null;}
  }
  // L'avatar est fourni en data:image (aucun chargement réseau par l'interface).
  static ImageSource DataImage(string uri){
   if(string.IsNullOrEmpty(uri)||!uri.StartsWith("data:image/"))return null;int comma=uri.IndexOf(",");if(comma<0||!uri.Substring(0,comma).EndsWith(";base64"))return null;
   try{var bytes=Convert.FromBase64String(uri.Substring(comma+1));var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.StreamSource=new MemoryStream(bytes);img.EndInit();img.Freeze();return img;}catch{return null;}
  }
  async Task Save(){
   if(info==null||busy)return;if(Value.Trim()==""){Mask();owner.Main.ShowNotice(L.T("Le token enregistré est conservé.","The saved token is kept."));return;}
   string expected=bot;int id=sequence;object ident=verified!=null&&verifiedValue==Value?verified:await Verify();if(ident==null||id!=sequence)return;
   if(!Dialogs.Confirm(owner.Main,L.T("Enregistrer le token ?","Save the token?"),Json.Str(ident,"name")+" (ID "+Json.Str(ident,"id")+L.T(") sera utilisé pour ",") will be used for ")+St.Name(owner.Main.S,expected)+L.T(". Le changement prendra effet au prochain redémarrage.",". The change takes effect at the next restart.")))return;if(id!=sequence)return;
   string value=Value;Mask();busy=true;check.IsEnabled=save.IsEnabled=toggle.IsEnabled=false;
   try{await owner.Main.Call("botTokenSave",new Dictionary<string,object>{{"bot",expected},{"ticket",Json.Str(info,"ticket")},{"value",value}});if(id!=sequence)return;
    Value="";verified=null;verifiedValue="";((Dictionary<string,object>)info)["configured"]=true;tokenStatus.Text=L.T("Token enregistré. Redémarrez ce bot pour appliquer le changement.","Token saved. Restart this bot to apply the change.");owner.Main.ShowNotice(L.T("Token enregistré pour le bot sélectionné. Redémarrage nécessaire.","Token saved for the selected bot. Restart needed."));}
   finally{busy=false;check.IsEnabled=save.IsEnabled=toggle.IsEnabled=info!=null;}
  }
  async Task LoadBackups(){
   string expected=Json.Str(owner.Main.S,"selected");backupLoad.IsEnabled=false;
   try{var data=Json.Array(await owner.Main.Call("backupList",new Dictionary<string,object>{{"bot",expected}})).ToList();if(expected!=Json.Str(owner.Main.S,"selected"))return;
    backupList=data;backupBot=expected;backups.Items.Clear();backups.Items.Add(data.Count>0?L.T("Choisir une sauvegarde","Choose a backup"):L.T("Aucune sauvegarde pour ce bot","No backup for this bot"));
    foreach(var x in data){DateTime d;string date=DateTime.TryParse(Json.Str(x,"date"),CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal,out d)?d.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss"):Json.Str(x,"date");backups.Items.Add(date+" · "+Json.Str(x,"reason")+" · "+string.Join(", ",Json.Array(Json.Get(x,"paths")).Select(p=>Convert.ToString(p))));}
    backups.SelectedIndex=0;backupStatus.Text=data.Count+L.T(" sauvegarde(s). Une destination modifiée depuis sera protégée contre l’écrasement."," backup(s). A destination changed since then is protected against overwriting.");backupRestore.IsEnabled=false;}
   finally{backupLoad.IsEnabled=true;}
  }
  async Task RestoreBackup(){
   string expected=backupBot;int i=backups.SelectedIndex-1;if(i<0||i>=backupList.Count||expected!=Json.Str(owner.Main.S,"selected"))return;var item=backupList[i];
   string paths=string.Join(", ",Json.Array(Json.Get(item,"paths")).Select(p=>Convert.ToString(p)));
   if(!Dialogs.Confirm(owner.Main,L.T("Restaurer pour ","Restore for ")+St.Name(owner.Main.S,expected)+" ?",paths+L.T(" : retour au contenu sauvegardé. La destination sera vérifiée et sauvegardée à son tour. Aucun redémarrage automatique.",": back to the saved content. The destination is checked and backed up in turn. No automatic restart.")))return;
   backupRestore.IsEnabled=false;
   try{await owner.Main.Call("backupRestore",new Dictionary<string,object>{{"bot",expected},{"backup",Json.Str(item,"id")},{"confirmed",true}});Reset();Ui.Run(Load);owner.Main.ShowNotice(L.T("Restauration relue et vérifiée. Redémarrez le bot si nécessaire.","Restore read back and verified. Restart the bot if needed."));await LoadBackups();}
   finally{backupRestore.IsEnabled=backups.SelectedIndex>0;}
  }
  async Task EditVariables(){
   var data=await owner.Main.Call("variables");var fields=Json.Array(Json.Get(data,"fields")).ToList();
   var values=Dialogs.Variables(owner.Main,fields);if(values==null)return;
   await owner.Main.Call("saveVariables",values);owner.Main.ShowNotice(L.T("Variables enregistrées.","Variables saved."));
  }
  public void Update(object s){if(panelLink!=null)panelLink.Visibility=Json.Str(s,"agent")=="pufferpanel"?Visibility.Visible:Visibility.Collapsed;
   string sel=Json.Bool(s,"connected")?Json.Str(s,"selected"):"";
   if(sel!=bot){bot=sel;sequence++;Reset();ResetBackups();}
  }
 }

 sealed class ActivityView : View {
  public override string Title{get{return L.T("Activité","Activity");}}
  public override string Subtitle{get{return L.T("Les dernières actions sur vos bots.","Latest actions on your bots.");}}
  readonly TextBox search=Ui.Input();readonly ComboBox category,status,botFilter=new ComboBox{FontSize=12.5,MinWidth=150};
  readonly TextBlock summary=Ui.Small(""),warningText=Ui.T("",12.5,"Text");readonly Border warning;readonly StackPanel list=new StackPanel();string key="";
  static readonly Dictionary<string,string> Labels=new Dictionary<string,string>{{"console","Console"},{"fichiers",L.T("Fichiers","Files")},{"sécurité",L.T("Sécurité","Security")},{"sauvegarde",L.T("Sauvegardes","Backups")},{"processus",L.T("Processus","Processes")},{"connexion",L.T("Connexion","Connection")},{"santé",L.T("Santé","Health")},{"déploiement",L.T("Déploiement","Deployment")}};
  public ActivityView(){
   category=St.Combo(new[]{"all",L.T("Toutes","All")},new[]{"console","console"},new[]{"fichiers","fichiers"},new[]{"sécurité","sécurité"},new[]{"sauvegarde","sauvegarde"},new[]{"processus","processus"},new[]{"connexion","connexion"},new[]{"santé","santé"},new[]{"déploiement","déploiement"});
   status=St.Combo(new[]{"all",L.T("Tous","All")},new[]{"success",L.T("Réussi","Success")},new[]{"error",L.T("Échec","Failed")},new[]{"warning",L.T("À vérifier","To check")});
   botFilter.Items.Add(new ComboBoxItem{Content=L.T("Tous les bots","All bots"),Tag="all"});botFilter.SelectedIndex=0;
   search.TextChanged+=(s,e)=>{key="";Render();};foreach(var c in new[]{category,status,botFilter})c.SelectionChanged+=(s,e)=>{key="";Render();};
   warning=new Border{Background=Ui.B("Soft"),CornerRadius=new CornerRadius(9),Padding=new Thickness(12,8,12,8),Child=warningText,Visibility=Visibility.Collapsed};
   var sf=Ui.Field(L.T("Recherche","Search"),search);sf.Width=280;
   var filters=new WrapPanel();foreach(var x in new FrameworkElement[]{sf,Ui.Field(L.T("Catégorie","Category"),category),Ui.Field(L.T("Résultat","Result"),status),Ui.Field("Bot",botFilter)}){x.Margin=new Thickness(0,0,12,6);filters.Children.Add(x);}
   var body=Ui.Stack(10,summary,warning,filters,Ui.Small(L.T("Les 500 derniers événements sont conservés, chiffrés sur ce compte Windows. Les tokens et le contenu des commandes ne sont pas journalisés.","The last 500 events are kept, encrypted on this Windows account. Tokens and command contents are not logged.")),list);
   Root=Ui.Panel(L.T("Journal d’activité","Activity log"),Ui.Btn(L.T("Exporter l’historique","Export history"),()=>Main.Call("activityExport")),body);
  }
  public override void Render(){
   var s=Main.S;var source=Json.Array(Json.Get(s,"events")).ToList();
   string chosen=St.Value(botFilter);var bots=new Dictionary<string,string>();foreach(var e in source){string b=Json.Str(e,"bot");if(b!=""&&!bots.ContainsKey(b))bots[b]=St.Name(s,b);}
   string sig=string.Join("|",bots.Keys);if(Convert.ToString(botFilter.Tag)!=sig){botFilter.Tag=sig;botFilter.Items.Clear();botFilter.Items.Add(new ComboBoxItem{Content=L.T("Tous les bots","All bots"),Tag="all"});foreach(var kv in bots)botFilter.Items.Add(new ComboBoxItem{Content=kv.Value,Tag=kv.Key});botFilter.SelectedIndex=0;for(int i=0;i<botFilter.Items.Count;i++)if(Convert.ToString(((ComboBoxItem)botFilter.Items[i]).Tag)==chosen)botFilter.SelectedIndex=i;}
   string cat=St.Value(category),st=St.Value(status),bt=St.Value(botFilter),q=search.Text.ToLowerInvariant();
   var events=source.Where(e=>(cat=="all"||Json.Str(e,"category")==cat)&&(st=="all"||Json.Str(e,"status")==st)&&(bt=="all"||Json.Str(e,"bot")==bt)&&(q==""||(Json.Str(e,"title")+" "+Json.Str(e,"detail")+" "+St.Name(s,Json.Str(e,"bot"))).ToLowerInvariant().Contains(q))).ToList();
   string k=Json.Encode(events)+Json.Str(s,"activityWarning");if(k==key)return;key=k;
   summary.Text=source.Count+L.T(" événement(s) · "," event(s) · ")+source.Count(e=>Json.Str(e,"status")=="error")+L.T(" échec(s) · "," failure(s) · ")+source.Count(e=>Json.Str(e,"category")=="sauvegarde"&&Json.Str(e,"status")=="success")+" sauvegarde(s) / restauration(s)";
   string w=Json.Str(s,"activityWarning");warningText.Text=w;warning.Visibility=w==""?Visibility.Collapsed:Visibility.Visible;
   list.Children.Clear();if(events.Count==0){list.Children.Add(Ui.Small(L.T("Aucun événement ne correspond à cette vue.","No event matches this view.")));return;}
   foreach(var e in events){
    DateTime d;string when=DateTime.TryParse(Json.Str(e,"date"),CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal,out d)?d.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss"):Json.Str(e,"date");
    string c=Json.Str(e,"category"),stt=Json.Str(e,"status");string label;if(!Labels.TryGetValue(c,out label))label=c;
    string res=stt=="success"?L.T("Réussi","Success"):stt=="error"?L.T("Échec","Failed"):stt=="warning"?L.T("À vérifier","To check"):stt;double ms=Json.Num(e,"durationMs");
    var tags=Ui.Small(label+" · "+St.Name(s,Json.Str(e,"bot"))+" · "+res+(ms>0?" · "+Ui.Num(ms/1000,2)+" s":""));
    var titleT=Ui.T(Json.Str(e,"title"),13,"Text",true);if(stt=="error")titleT.Foreground=Ui.B("Danger");
    var content=Ui.Stack(2,tags,titleT);string detail=Json.Str(e,"detail");if(detail!="")content.Children.Add(new Expander{Header=L.T("Détails","Details"),Content=Ui.T(detail,12.5),Margin=new Thickness(0,2,0,0)});
    var row=new Grid();row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(150)});row.ColumnDefinitions.Add(new ColumnDefinition());
    var t=new TextBlock{Text=when,FontFamily=Ui.Mono,FontSize=11,Foreground=Ui.B("Secondary"),Margin=new Thickness(0,2,0,0)};Grid.SetColumn(content,1);row.Children.Add(t);row.Children.Add(content);
    list.Children.Add(new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(0,10,0,10),Child=row});
   }
  }
 }

 // ================= Réglages =================
 sealed class SettingsView : View {
  public override string Title{get{return L.T("Réglages","Settings");}}
  public override string Subtitle{get{return L.T("Connexion, accès et préférences.","Connection, access and preferences.");}}
  readonly TextBox host=Ui.Input(),user=Ui.Input(),sshPort=Ui.Input(),remotePort=Ui.Input(),keyPath=Ui.Input(),clientId=Ui.Input();
  readonly PasswordBox secret=new PasswordBox();readonly CheckBox autoConnect=new CheckBox{Content=L.T("Connexion à l’ouverture","Connect on startup")},clearSecret=new CheckBox{Content=L.T("Effacer le secret enregistré","Clear the saved secret")};
  readonly TextBlock status=Ui.Small(""),secretHint=Ui.Small("");bool dirty;
  readonly List<FrameworkElement> sshFields=new List<FrameworkElement>();string mode="ssh";FrameworkElement wslBox;readonly CheckBox wslAutostart=new CheckBox{Content=L.T("Démarrer mes bots à l’ouverture de session Windows","Start my bots when I sign in to Windows")};
  public SettingsView(){
   secret.Style=Ui.S("DkPassword");
   var pick=Ui.Btn(L.T("Parcourir","Browse"),()=>{using(var d=new System.Windows.Forms.OpenFileDialog{Filter=L.T("Clé SSH (*.pem)|*.pem|Tous les fichiers|*.*","SSH key (*.pem)|*.pem|All files|*.*")})if(d.ShowDialog(Main.Owner32)==System.Windows.Forms.DialogResult.OK){keyPath.Text=d.FileName;dirty=true;}return Task.FromResult(0);});
   var keyRow=new DockPanel();DockPanel.SetDock(pick,Dock.Right);pick.Margin=new Thickness(10,0,0,0);keyRow.Children.Add(pick);keyRow.Children.Add(keyPath);
   var form=new Grid();form.ColumnDefinitions.Add(new ColumnDefinition());form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(18)});form.ColumnDefinitions.Add(new ColumnDefinition());
   Func<FrameworkElement,int,int,int,FrameworkElement> put=(el,row,col,span)=>{while(form.RowDefinitions.Count<=row)form.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});el.Margin=new Thickness(0,0,0,14);Grid.SetRow(el,row);Grid.SetColumn(el,col);Grid.SetColumnSpan(el,span);form.Children.Add(el);return el;};
   sshFields.Add(put(Ui.Field(L.T("Serveur AWS","Server address"),host),0,0,1));sshFields.Add(put(Ui.Field(L.T("Utilisateur SSH","SSH user"),user),0,2,1));sshFields.Add(put(Ui.Field(L.T("Port SSH","SSH port"),sshPort),1,0,1));put(Ui.Field(L.T("Port de l’agent (disdockd : 7745)","Agent port (disdockd: 7745)"),remotePort),1,2,1);
   sshFields.Add(put(Ui.Field(L.T("Clé privée .pem","Private key .pem"),keyRow),2,0,3));put(Ui.Field(L.T("Identifiant de l’agent (DISDOCK_CLIENT_ID)","Agent id (DISDOCK_CLIENT_ID)"),clientId),3,0,1);put(Ui.Stack(4,Ui.Field(L.T("Secret de l’agent (DISDOCK_CLIENT_SECRET)","Agent secret (DISDOCK_CLIENT_SECRET)"),secret),secretHint),3,2,1);
   foreach(var tb in new[]{host,user,sshPort,remotePort,keyPath,clientId})tb.TextChanged+=(o,e)=>dirty=true;
   secret.PasswordChanged+=(o,e)=>dirty=true;autoConnect.Click+=(o,e)=>dirty=true;clearSecret.Click+=(o,e)=>dirty=true;
   var note=new Border{Background=Ui.B("Soft"),CornerRadius=new CornerRadius(9),Padding=new Thickness(14,10,14,10),Margin=new Thickness(0,0,0,16),Child=Ui.T(L.T("Vos réglages sont conservés sur ce compte Windows. Laissez le secret vide pour garder sa valeur actuelle.","Your settings are kept on this Windows account. Leave the secret empty to keep its current value."),12.5,"SoftText")};
   // Hébergement sur ce PC (WSL2) : pas de champs SSH, démarrage automatique et suppression de la machine.
   wslAutostart.Click+=(o,e)=>Ui.Run(()=>{WslHost.SetAutostart(wslAutostart.IsChecked==true,System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);Main.ShowNotice(wslAutostart.IsChecked==true?L.T("Vos bots redémarreront à l’ouverture de session Windows.","Your bots will start when you sign in to Windows."):L.T("Démarrage automatique désactivé : ouvrez Disdock pour relancer vos bots après un redémarrage.","Automatic start turned off: open Disdock to start your bots after a restart."));return Task.FromResult(0);});
   var removeWsl=Ui.Btn(L.T("Supprimer la machine WSL…","Remove the WSL machine…"),async()=>{
    if(!Dialogs.ConfirmDanger(Main,L.T("Supprimer la machine WSL ?","Remove the WSL machine?"),L.T("La machine WSL « Disdock » sera supprimée avec tous ses bots, leurs fichiers, leurs tokens et l’agent. C’est définitif : sauvegardez d’abord ce que vous voulez garder (Fichiers → Télécharger).","The “Disdock” WSL machine will be removed with all its bots, their files, their tokens and the agent. This cannot be undone: first save what you want to keep (Files → Download)."),L.T("Supprimer définitivement","Remove permanently")))return;
    await Main.Call("wslRemove",new Dictionary<string,object>{{"confirmed",true}});Main.S=Main.Bridge.Snapshot();Render();Main.ShowNotice(L.T("Machine WSL supprimée. Relancez le guide pour choisir un autre hébergement.","WSL machine removed. Run the guide again to choose another hosting."));},"DkDanger");
   wslBox=new Border{Background=Ui.B("Soft"),CornerRadius=new CornerRadius(9),Padding=new Thickness(14,12,14,12),Margin=new Thickness(0,0,0,16),Child=Ui.Stack(8,
    Ui.T(L.T("Hébergement : ce PC Windows, dans la machine WSL2 « Disdock ». Vos bots tournent tant que le PC est allumé et votre session ouverte ; Disdock joint l’agent sur localhost, sans SSH.","Hosting: this Windows PC, in the “Disdock” WSL2 machine. Your bots run while the PC is on and you are signed in; Disdock reaches the agent on localhost, without SSH."),12.5,"SoftText"),
    wslAutostart,Ui.Row(removeWsl))};
   var access=Ui.Panel(L.T("Connexion et accès","Connection and access"),status,Ui.Stack(0,wslBox,note,form,Ui.Row(autoConnect,clearSecret),Ui.Row(Ui.Btn(L.T("Enregistrer les réglages","Save settings"),Save,"DkPrimary"),Ui.Small(L.T("Une reconnexion sera nécessaire.","A reconnection will be needed.")))));
   // Langue de l'interface : appliquée au prochain lancement (les écrans sont construits à l'ouverture).
   foreach(var o in new[]{L.T("Automatique (langue de Windows)","Automatic (Windows language)"),"Français","English"})language.Items.Add(o);
   language.SelectionChanged+=async(o,e)=>{if(loadingLanguage)return;string v=language.SelectedIndex==1?"fr":language.SelectedIndex==2?"en":"";
    await Ui.Run(async()=>{await Main.Call("language",new Dictionary<string,object>{{"language",v}});Main.ShowNotice(L.T("Langue enregistrée : elle s’applique au prochain lancement de Disdock.","Language saved: it applies the next time Disdock starts."));});};
   var prefs=Ui.Panel(L.T("Préférences","Preferences"),null,Ui.Stack(10,Ui.Field(L.T("Langue de l’interface","Interface language"),language)));
   prefs.Margin=new Thickness(0,16,0,0);
   var guideBtn=Ui.Btn(L.T("Ouvrir le guide d’installation","Open the setup guide"),()=>{Main.Show("guide");return Task.FromResult(0);},"DkPrimary");
   var guidePanel=Ui.Panel(L.T("Guide d’installation","Setup guide"),null,Ui.Stack(10,Ui.T(L.T("Connecter un nouveau serveur, réinstaller ou mettre à jour l’agent disdockd, ou relier ce PC à un serveur existant.","Connect a new server, reinstall or update the disdockd agent, or link this PC to an existing server."),12.5,"Secondary"),Ui.Row(guideBtn)));
   guidePanel.Margin=new Thickness(0,0,0,16);
   Root=Ui.Stack(0,guidePanel,access,prefs);
  }
  readonly ComboBox language=new ComboBox{MinWidth=260,HorizontalAlignment=HorizontalAlignment.Left};bool loadingLanguage;
  async Task Save(){
   int ssh,remote;int.TryParse(sshPort.Text.Trim(),out ssh);int.TryParse(remotePort.Text.Trim(),out remote);
   var values=new Dictionary<string,object>{{"host",host.Text},{"user",user.Text},{"keyPath",keyPath.Text},{"clientId",clientId.Text},{"secret",secret.Password},{"sshPort",ssh},{"remotePort",remote},{"autoConnect",autoConnect.IsChecked==true},{"clearSecret",clearSecret.IsChecked==true},{"mode",mode}};
   await Main.Call("settings",values);dirty=false;secret.Clear();clearSecret.IsChecked=false;Main.S=Main.Bridge.Snapshot();Render();Main.ShowNotice(L.T("Réglages enregistrés. Cliquez sur Connecter.","Settings saved. Click Connect."));
  }
  public override void Render(){
   var c=Json.Get(Main.S,"settings");string lang=Json.Str(c,"language");loadingLanguage=true;language.SelectedIndex=lang=="fr"?1:lang=="en"?2:0;loadingLanguage=false;if(dirty)return;
   mode=Json.Str(c,"mode")=="wsl"?"wsl":"ssh";foreach(var x in sshFields)x.Visibility=mode=="wsl"?Visibility.Collapsed:Visibility.Visible;wslBox.Visibility=mode=="wsl"?Visibility.Visible:Visibility.Collapsed;wslAutostart.IsChecked=WslHost.Autostart;
   host.Text=Json.Str(c,"host");user.Text=Json.Str(c,"user");sshPort.Text=Json.Str(c,"sshPort");remotePort.Text=Json.Str(c,"remotePort");keyPath.Text=Json.Str(c,"keyPath");clientId.Text=Json.Str(c,"clientId");autoConnect.IsChecked=Json.Bool(c,"autoConnect");
   bool has=Json.Bool(c,"hasSecret");secretHint.Text=has?L.T("Secret enregistré : laisser vide pour le conserver.","Secret saved: leave empty to keep it."):L.T("Collez le secret affiché par l’installation de disdockd.","Paste the secret printed when disdockd was installed.");status.Text=has?L.T("Profil actuel chargé","Current profile loaded"):L.T("Accès API à configurer","Agent access to configure");dirty=false;
  }
 }
}
namespace DockApp {
 // ================= Déploiement depuis GitHub (agent disdockd) =================
 // Le serveur surveille la branche toutes les 20 s, déploie chaque nouveau commit, installe les
 // dépendances, redémarre le bot s'il tournait et revient à la version précédente en cas d'échec.
 sealed class DeployPanel {
  readonly BotsView owner;public readonly FrameworkElement Root;
  readonly TextBox repo=Ui.Input(),branch=Ui.Input("main");readonly PasswordBox token=new PasswordBox();
  readonly CheckBox auto=new CheckBox{Content=L.T("Déployer automatiquement chaque nouveau commit","Deploy every new commit automatically"),IsChecked=true},
   clearToken=new CheckBox{Content=L.T("Effacer le jeton enregistré","Clear the saved token")};
  readonly Button save,unlink,deployNow;readonly Badge badge=new Badge("—","off");
  readonly TextBlock tokenHint=Ui.Small(""),current=Ui.T("",13.5,"Text",true),currentSub=Ui.Small(""),check=Ui.Small(""),gitMissing=Ui.T("",12.5,"Danger");
  readonly StackPanel history=new StackPanel();readonly FrameworkElement liveCard,historyCard;
  readonly System.Windows.Threading.DispatcherTimer timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
  string bot="";object state;bool dirty,loading;int sequence;
  internal object State{get{return state;}}

  public DeployPanel(BotsView o){
   owner=o;token.Style=Ui.S("DkPassword");repo.FontFamily=Ui.Mono;branch.FontFamily=Ui.Mono;
   repo.TextChanged+=(s,e)=>dirty=true;branch.TextChanged+=(s,e)=>dirty=true;token.PasswordChanged+=(s,e)=>dirty=true;auto.Click+=(s,e)=>dirty=true;clearToken.Click+=(s,e)=>dirty=true;
   save=Ui.Btn(L.T("Enregistrer le lien","Save link"),Save,"DkPrimary");
   unlink=Ui.Btn(L.T("Délier","Unlink"),Unlink,"DkDanger");
   deployNow=Ui.Btn(L.T("Déployer maintenant","Deploy now"),()=>Deploy(""),"DkPrimary");
   var newToken=Ui.Btn(L.T("Créer un jeton ↗","Create a token ↗"),()=>{System.Diagnostics.Process.Start("https://github.com/settings/personal-access-tokens/new");return Task.FromResult(0);},"DkText");
   var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
   var f1=Ui.Field(L.T("Dépôt GitHub (propriétaire/nom ou URL)","GitHub repository (owner/name or URL)"),repo);var f2=Ui.Field(L.T("Branche","Branch"),branch);Grid.SetColumn(f2,2);grid.Children.Add(f1);grid.Children.Add(f2);
   var tokenRow=new DockPanel();DockPanel.SetDock(newToken,Dock.Right);newToken.Margin=new Thickness(8,0,0,0);tokenRow.Children.Add(newToken);tokenRow.Children.Add(token);
   var link=Card(L.T("Dépôt GitHub","GitHub repository"),badge,L.T("Le serveur vérifie la branche toutes les 20 secondes. À chaque nouveau commit (par exemple poussé par un agent de code), il récupère le code, lance la commande d’installation, redémarre le bot s’il tournait, puis revient à la version précédente si l’installation échoue ou si le bot plante. Un fichier disdock.json à la racine peut définir \"start\" et \"install\".","The server checks the branch every 20 seconds. On each new commit (for example pushed by a coding agent) it fetches the code, runs the install command, restarts the bot if it was running, and goes back to the previous version if the install fails or the bot crashes. A disdock.json file at the root can set \"start\" and \"install\"."),
    Ui.Stack(10,grid,Ui.Field(L.T("Jeton GitHub (dépôt privé seulement : jeton « fine-grained », accès Contents en lecture à ce dépôt)","GitHub token (private repository only: fine-grained token with read access to Contents of this repository)"),tokenRow),tokenHint,Ui.Row(auto,clearToken),gitMissing,Ui.Row(save,unlink)));
   liveCard=Card(L.T("Version en ligne","Live version"),null,L.T("Commit actuellement déployé dans le dossier du bot.","Commit currently deployed in the bot folder."),Ui.Stack(6,current,currentSub,check,Ui.Row(deployNow)));
   historyCard=Card(L.T("Historique des déploiements","Deployment history"),null,L.T("Les 30 derniers déploiements. Une version réussie peut être remise en ligne.","The last 30 deployments. A successful version can be put back online."),history);
   Root=Ui.Stack(14,link,liveCard,historyCard);
   timer.Tick+=(s,e)=>{if(bot!=""&&!loading)Ui.Run(Load);};
   Render();
  }
  static FrameworkElement Card(string title,UIElement right,string help,UIElement body){
   var head=new DockPanel();if(right!=null){DockPanel.SetDock(right,Dock.Right);head.Children.Add(right);}head.Children.Add(Ui.H2(title));
   var t=Ui.T(help,12.5,"Secondary");t.Margin=new Thickness(0,4,0,10);
   return new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(16,14,16,14),Child=Ui.Stack(0,head,t,body)};
  }

  // owner/name à partir d'une URL GitHub (https, ssh) ou d'une saisie directe.
  internal static string NormalizeRepo(string value){
   string v=(value??"").Trim();
   var m=System.Text.RegularExpressions.Regex.Match(v,@"^(?:https?://(?:www\.)?github\.com/|git@github\.com:|github\.com/)?([A-Za-z0-9][A-Za-z0-9-]{0,38})/([A-Za-z0-9._-]{1,100}?)(?:\.git)?(?:[/#?].*)?$");
   return m.Success?m.Groups[1].Value+"/"+m.Groups[2].Value:v;
  }

  public void Shown(bool visible){if(visible){timer.Start();if(bot!="")Ui.Run(Load);}else timer.Stop();}
  public void Update(object s){
   string sel=Json.Str(s,"selected");
   if(sel!=bot){bot=sel;state=null;dirty=false;token.Clear();clearToken.IsChecked=false;Render();if(bot!=""&&timer.IsEnabled)Ui.Run(Load);}
   bool busy=Json.Bool(s,"busy")||Json.Bool(s,"fileBusy");save.IsEnabled=!busy&&bot!="";
  }
  async Task Load(){
   if(bot==""||owner.Main==null||owner.Main.Testing&&state!=null)return;
   string expected=bot;int id=++sequence;loading=true;
   try{var data=await owner.Main.Call("sourceGet");if(id!=sequence||expected!=bot)return;state=data;Render();}
   finally{loading=false;}
  }
  internal void Fixture(object data){state=data;dirty=false;Render();}

  void Render(){
   bool linked=state!=null&&Json.Bool(state,"linked");
   if(!dirty){repo.Text=linked?Json.Str(state,"repo"):"";branch.Text=linked?Json.Str(state,"branch"):"main";auto.IsChecked=!linked||Json.Bool(state,"auto");dirty=false;}
   tokenHint.Text=linked&&Json.Bool(state,"hasToken")?L.T("Jeton enregistré sur le serveur (jamais réaffiché) : laissez vide pour le conserver.","Token saved on the server (never shown again): leave empty to keep it."):L.T("Inutile pour un dépôt public. Le jeton est envoyé une fois au serveur, lisible par root seulement.","Not needed for a public repository. The token is sent once to the server and is readable by root only.");
   clearToken.Visibility=linked&&Json.Bool(state,"hasToken")?Visibility.Visible:Visibility.Collapsed;
   gitMissing.Text=state!=null&&!Json.Bool(state,"git")?L.T("Git n’est pas installé sur le serveur : sudo apt install git","Git is not installed on the server: sudo apt install git"):"";gitMissing.Visibility=gitMissing.Text==""?Visibility.Collapsed:Visibility.Visible;
   unlink.Visibility=linked?Visibility.Visible:Visibility.Collapsed;
   liveCard.Visibility=historyCard.Visibility=linked?Visibility.Visible:Visibility.Collapsed;
   bool deploying=linked&&Json.Bool(state,"deploying");deployNow.IsEnabled=linked&&!deploying&&Json.Bool(state,"git");
   if(!linked){badge.Set(state==null?"—":L.T("Non lié","Not linked"),"off");history.Children.Clear();return;}
   string deployed=Json.Str(state,"deployed"),failed=Json.Str(state,"failed"),err=Json.Str(state,"checkError");
   badge.Set(deploying?L.T("Déploiement…","Deploying…"):err!=""?L.T("Erreur","Error"):failed!=""?L.T("Dernier commit refusé","Last commit rejected"):Json.Bool(state,"auto")?L.T("Suivi automatique","Auto-deploy"):L.T("Manuel","Manual"),deploying?"warn":err!=""||failed!=""?"bad":"");
   var items=Json.Array(Json.Get(state,"history")).ToList();var live=items.FirstOrDefault(x=>Json.Str(x,"sha")==deployed&&Json.Str(x,"status")=="success");
   current.Text=deployed==""?L.T("Aucune version déployée pour l’instant.","Nothing deployed yet."):Short(deployed)+" · "+(live!=null?Json.Str(live,"message"):"");
   currentSub.Text=live!=null?Json.Str(live,"author")+" · "+When(Json.Str(live,"at")):deployed==""&&Json.Bool(state,"auto")?L.T("Le premier déploiement démarre au prochain contrôle (20 s au plus).","The first deployment starts at the next check (20 s at most)."):"";
   string checkedAt=Json.Str(state,"lastCheck");
   check.Text=deploying?L.T("Déploiement en cours : suivez-le dans la console.","Deployment running: follow it in the console."):err!=""?L.T("Contrôle de la branche impossible : ","Cannot check the branch: ")+err:checkedAt!=""?L.T("Branche contrôlée ","Branch checked ")+When(checkedAt)+(Json.Str(state,"remote")!=""?" · "+L.T("dernier commit ","latest commit ")+Short(Json.Str(state,"remote")):""):"";
   check.Foreground=err!=""?Ui.B("Danger"):Ui.B("Secondary");
   history.Children.Clear();
   if(items.Count==0){history.Children.Add(Ui.Small(L.T("Aucun déploiement.","No deployment yet.")));return;}
   foreach(var d in items){
    string sha=Json.Str(d,"sha"),status=Json.Str(d,"status"),trigger=Json.Str(d,"trigger");
    var b=new Badge(status=="success"?L.T("Réussi","Success"):status=="running"?L.T("En cours","Running"):L.T("Échec","Failed"),status=="success"?"":status=="running"?"warn":"bad");
    var title=Ui.T(Short(sha)+" · "+Json.Str(d,"message"),13,"Text",false,false);title.TextTrimming=TextTrimming.CharacterEllipsis;
    var sub=Ui.Small(Json.Str(d,"author")+" · "+When(Json.Str(d,"at"))+" · "+(trigger=="push"?L.T("nouveau commit","new commit"):trigger=="rollback"?L.T("retour arrière","rollback"):L.T("manuel","manual"))+(sha==deployed&&status=="success"?" · "+L.T("en ligne","live"):""));
    var text=Ui.Stack(2,title,sub);string error=Json.Str(d,"error");if(error!=""){var e=Ui.T(error,12,"Danger");text.Children.Add(e);}
    var row=new DockPanel{Margin=new Thickness(0,0,0,10)};b.Margin=new Thickness(0,2,10,0);b.VerticalAlignment=VerticalAlignment.Top;DockPanel.SetDock(b,Dock.Left);row.Children.Add(b);
    if(status=="success"&&sha!=deployed){string target=sha;var back=Ui.Btn(L.T("Remettre cette version","Restore this version"),()=>Restore(target));back.IsEnabled=!deploying;DockPanel.SetDock(back,Dock.Right);back.VerticalAlignment=VerticalAlignment.Top;row.Children.Add(back);}
    row.Children.Add(text);history.Children.Add(row);
   }
  }
  static string Short(string sha){return sha.Length>7?sha.Substring(0,7):sha;}
  static string When(string iso){DateTime d;if(!DateTime.TryParse(iso,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AdjustToUniversal|System.Globalization.DateTimeStyles.AssumeUniversal,out d))return "";var ago=DateTime.UtcNow-d;
   if(ago.TotalSeconds<60)return L.T("il y a "," ")+Math.Max(0,(int)ago.TotalSeconds)+" s"+L.T("","ago");if(ago.TotalMinutes<60)return L.T("il y a "," ")+(int)ago.TotalMinutes+" min"+L.T("","ago");return d.ToLocalTime().ToString("dd/MM HH:mm");}

  async Task Save(){
   string r=NormalizeRepo(repo.Text);repo.Text=r;
   if(!System.Text.RegularExpressions.Regex.IsMatch(r,@"^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9._-]{1,100}$"))throw new Exception(L.T("Indiquez le dépôt sous la forme propriétaire/nom (ou collez son URL GitHub).","Enter the repository as owner/name (or paste its GitHub URL)."));
   bool relink=state!=null&&Json.Bool(state,"linked")&&(Json.Str(state,"repo")!=r||Json.Str(state,"branch")!=branch.Text.Trim());
   if(!(state!=null&&Json.Bool(state,"linked"))||relink){
    if(!Dialogs.Confirm(owner.Main,L.T("Lier ce bot à ","Link this bot to ")+r+" ?",L.T("Les fichiers du dépôt remplaceront ceux du bot portant le même nom à chaque déploiement. Les autres fichiers (dépendances installées, données, .env) sont conservés. Une sauvegarde de vos fichiers actuels peut être utile avant le premier déploiement.","Repository files will replace bot files with the same name on every deployment. Other files (installed dependencies, data, .env) are kept. Backing up your current files before the first deployment can be useful.")))return;
   }
   var data=new Dictionary<string,object>{{"repo",r},{"branch",branch.Text.Trim()==""?"main":branch.Text.Trim()},{"auto",auto.IsChecked==true},{"token",token.Password},{"clearToken",clearToken.IsChecked==true}};
   state=await owner.Main.Call("sourceSave",data);dirty=false;token.Clear();clearToken.IsChecked=false;Render();
   owner.Main.ShowNotice(auto.IsChecked==true?L.T("Lien enregistré : le serveur déploiera la branche dans les 20 secondes.","Link saved: the server will deploy the branch within 20 seconds."):L.T("Lien enregistré. Déployez quand vous le souhaitez.","Link saved. Deploy whenever you want."));
  }
  async Task Unlink(){
   if(!Dialogs.ConfirmDanger(owner.Main,L.T("Délier le dépôt ?","Unlink the repository?"),L.T("Le bot ne suivra plus la branche et l’historique des déploiements sera effacé. Ses fichiers actuels restent en place.","The bot will stop following the branch and the deployment history will be erased. Its current files stay in place."),L.T("Délier","Unlink")))return;
   await owner.Main.Call("sourceUnlink");state=null;dirty=false;await Load();owner.Main.ShowNotice(L.T("Dépôt délié.","Repository unlinked."));
  }
  async Task Deploy(string sha){await owner.Main.Call("sourceDeploy",new Dictionary<string,object>{{"sha",sha}});owner.Main.ShowNotice(L.T("Déploiement lancé : suivez-le dans la console.","Deployment started: follow it in the console."));await Load();}
  async Task Restore(string sha){
   if(!Dialogs.Confirm(owner.Main,L.T("Remettre la version ","Restore version ")+Short(sha)+" ?",L.T("Son code est réinstallé et le bot redémarre s’il tournait. Le suivi automatique continue : un nouveau commit sur la branche la remplacera.","Its code is reinstalled and the bot restarts if it was running. Auto-deploy continues: a new commit on the branch will replace it.")))return;
   await Deploy(sha);
  }
 }
}
