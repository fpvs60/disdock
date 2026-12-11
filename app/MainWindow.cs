using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DockApp {
 abstract class View {
  public MainWindow Main;
  public FrameworkElement Root;
  public abstract string Title{get;}
  public abstract string Subtitle{get;}
  public virtual bool Fill{get{return false;}}          // occupe toute la hauteur (pas de défilement global)
  public virtual FrameworkElement Tools{get{return null;}} // boutons à droite du titre
  public virtual void Shown(){}                          // à chaque ouverture de l'écran
  public virtual void Render(){}                         // à chaque changement d'état du contrôleur
 }

 // Pastille de la barre d'état : point coloré + libellé.
 sealed class StatusChip : StackPanel {
  readonly Ellipse dot=new Ellipse{Width=6,Height=6,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center};
  readonly TextBlock text=new TextBlock{FontSize=11.5,FontWeight=FontWeights.Medium,VerticalAlignment=VerticalAlignment.Center};
  public StatusChip(string label){Orientation=Orientation.Horizontal;Margin=new Thickness(0,0,14,0);VerticalAlignment=VerticalAlignment.Center;Children.Add(dot);Children.Add(text);Set(label,"off");}
  public void Set(string label,string kind){
   text.Text=label;string c=kind=="on"?"#087F6B":kind=="warn"?"#B7791F":kind=="bad"?"#A64940":"#94A398";
   dot.Fill=Ui.Hex(c);text.Foreground=kind=="off"?Ui.B("Secondary"):Ui.Hex(kind=="on"?"#087F6B":c);
  }
 }

 sealed class Win32Owner : System.Windows.Forms.IWin32Window {
  readonly Window w;public Win32Owner(Window window){w=window;}
  public IntPtr Handle{get{return new WindowInteropHelper(w).Handle;}}
 }

 sealed class MainWindow : Window {
  public readonly Bridge Bridge;
  public DockController Controller{get{return Bridge.Controller;}}
  // Dernier état du contrôleur, au format JSON
  public object S;
  public Task<object> Call(string command,object data=null){return Bridge.Call(command,data);}
  readonly MonitorView monitorView=new MonitorView();readonly UpdatesView updatesView=new UpdatesView();
  public readonly bool Testing;
  public System.Windows.Forms.IWin32Window Owner32{get{return new Win32Owner(this);}}
  readonly Dictionary<string,View> views=new Dictionary<string,View>();
  readonly Dictionary<string,Button> nav=new Dictionary<string,Button>();
  string current="";
  readonly ContentControl host=new ContentControl();
  readonly TextBlock breadcrumb=Ui.T("",12,"Text",true,false),title=new TextBlock{FontFamily=Ui.Serif,FontSize=30,Foreground=Ui.B("Text")},subtitle=Ui.Small("");
  readonly ContentControl tools=new ContentControl{VerticalAlignment=VerticalAlignment.Center};
  readonly Border alert=new Border{Background=Ui.Hex("#FFF7E7"),BorderBrush=Ui.Hex("#E4D4AF"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(14,10,10,10),Margin=new Thickness(0,0,0,14),Visibility=Visibility.Collapsed};
  readonly TextBlock alertText=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Ui.Hex("#775520"),FontSize=12.5,VerticalAlignment=VerticalAlignment.Center};
  readonly Border toast=new Border{Background=Ui.B("Soft"),BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(14,10,10,10),Margin=new Thickness(0,0,0,14),Visibility=Visibility.Collapsed};
  readonly TextBlock toastText=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Ui.Hex("#315D4B"),FontSize=12.5,VerticalAlignment=VerticalAlignment.Center};
  // Bandeau « mise à jour disponible », affiché à l'ouverture quand une version plus récente est publiée
  readonly Border updateBanner=new Border{Background=Ui.Hex("#EAF3EC"),BorderBrush=Ui.Hex("#B9D8C4"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(14,10,10,10),Margin=new Thickness(0,0,0,14),Visibility=Visibility.Collapsed};
  readonly TextBlock updateText=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Ui.Hex("#21684F"),FontSize=12.5,VerticalAlignment=VerticalAlignment.Center};
  readonly StatusChip ssh=new StatusChip(L.T("SSH déconnecté","SSH disconnected")),api=new StatusChip(L.T("API déconnectée","API disconnected"));
  readonly TextBlock serverHost=Ui.Small(""),serverAccess=Ui.Small(L.T("Accès privé par SSH","Private access over SSH"));
  internal StackPanel BarPath,BarChips;internal DockPanel Bar;
  readonly ColumnDefinition railCol=new ColumnDefinition{Width=new GridLength(200)};
  readonly Button connect;

  public MainWindow(DockController controller,bool testing){
   Testing=testing;Bridge=new Bridge(controller,testing);S=Bridge.Snapshot();
   Bridge.Owner=()=>Owner32;
   Title="Disdock";Width=1360;Height=900;MinWidth=720;MinHeight=600;WindowStartupLocation=WindowStartupLocation.CenterScreen;
   Background=Ui.B("Bg");FontFamily=Ui.Sans;Foreground=Ui.B("Text");TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
   UseLayoutRounding=true;
   connect=Ui.Btn(L.T("Connecter","Connect"),async()=>{ClearMessages();await Call("toggle");});
   Ui.OnError=ShowError;Ui.OnNotice=ShowNotice;

   Register("monitor",monitorView);Register("bots",new BotsView());Register("activity",new ActivityView());Register("updates",updatesView);Register("settings",new SettingsView());Register("guide",new GuideView());Register("terminal",new TerminalView());

   var shell=new Grid();shell.ColumnDefinitions.Add(railCol);shell.ColumnDefinitions.Add(new ColumnDefinition());
   SizeChanged+=(o,e)=>Adapt(e.NewSize.Width);
   shell.Children.Add(BuildRail());
   var main=BuildMain();Grid.SetColumn(main,1);shell.Children.Add(main);
   Content=shell;

   Bridge.State+=s=>{S=s;RenderAll();};
   Bridge.Monitor+=m=>monitorView.Update(m);
   Bridge.Deployment+=d=>{updatesView.Update(d);ShowUpdate(d);};
   Bridge.RequestClose+=()=>Close();
   Loaded+=async(o,e)=>{
    Show("bots");RenderAll();
    if(Testing)return;
    // Premier lancement (ou réglages incomplets) : le guide d'installation s'ouvre.
    var c=Controller.Config;if(!c.GuideDone&&(c.ClientId==""||c.KeyPath==""))Show("guide");
    if(Settings.LoadWarning!="")ShowError(Settings.LoadWarning);
    await Ui.Run(async()=>{monitorView.Update(await Call("monitorInit"));var d=await Call("deployInit");updatesView.Update(d);ShowUpdate(d);});
    await Ui.Run(()=>Bridge.Start());
   };
   Closing+=(o,e)=>Bridge.Closing(this);
  }

  void Register(string key,View v){v.Main=this;views[key]=v;}

  FrameworkElement BuildRail(){
   var rail=new DockPanel{LastChildFill=false};
   var brand=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(12,26,0,26)};
   brand.Children.Add(new Border{Width=29,Height=29,CornerRadius=new CornerRadius(9),Background=Ui.B("Primary"),Child=new TextBlock{Text="d.",FontFamily=Ui.Serif,FontSize=19,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,-2,0,0)}});
   brand.Children.Add(new TextBlock{Text="Disdock",FontFamily=Ui.Serif,FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new Thickness(9,-2,0,0),TextTrimming=TextTrimming.None,Foreground=Ui.B("Text")});
   DockPanel.SetDock(brand,Dock.Top);rail.Children.Add(brand);
   var groups=new StackPanel();
   groups.Children.Add(Ui.Eyebrow(L.T("Mes bots Discord","My Discord bots")));
   groups.Children.Add(NavButton("bots","▦",L.T("Bots","Bots")));groups.Children.Add(NavButton("monitor","◴",L.T("Serveur","Server")));
   groups.Children.Add(NavButton("activity","≡",L.T("Activité","Activity")));groups.Children.Add(NavButton("updates","↻",L.T("Mises à jour","Updates")));
   var awsLabel=Ui.Eyebrow(L.T("Hébergement","Hosting"));awsLabel.Margin=new Thickness(12,18,0,8);groups.Children.Add(awsLabel);groups.Children.Add(NavButton("terminal","›_",L.T("Terminal root","Root terminal")));
   DockPanel.SetDock(groups,Dock.Top);rail.Children.Add(groups);
   var bottom=new StackPanel{Margin=new Thickness(0,0,0,20)};
   bottom.Children.Add(NavButton("settings","⚙",L.T("Réglages","Settings")));
   var server=new StackPanel();server.Children.Add(Ui.T(L.T("Serveur","Server"),12,"Text",true));server.Children.Add(serverHost);server.Children.Add(serverAccess);
   bottom.Children.Add(new Border{Background=Ui.B("RailBox"),CornerRadius=new CornerRadius(11),Padding=new Thickness(12,11,12,11),Margin=new Thickness(0,14,0,12),Child=server});
   var version=Ui.Small("Disdock "+DeploymentManager.CurrentVersionShort);version.Margin=new Thickness(12,0,0,0);bottom.Children.Add(version);
   DockPanel.SetDock(bottom,Dock.Bottom);rail.Children.Add(bottom);
   return new Border{Background=Ui.B("Rail"),BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,0,1,0),Padding=new Thickness(14,0,14,0),Child=rail};
  }

  Button NavButton(string key,string symbol,string label){
   var content=new StackPanel{Orientation=Orientation.Horizontal};
   content.Children.Add(new TextBlock{Text=symbol,Width=20,FontSize=16,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,0,10,0)});
   content.Children.Add(new TextBlock{Text=label});
   var b=new Button{Content=content,Style=Ui.S("DkNav"),HorizontalAlignment=HorizontalAlignment.Stretch};
   b.Click+=(o,e)=>Show(key);nav[key]=b;return b;
  }

  FrameworkElement BuildMain(){
   var grid=new Grid{Margin=new Thickness(28,0,28,18)};
   for(int i=0;i<4;i++)grid.RowDefinitions.Add(new RowDefinition{Height=i==3?new GridLength(1,GridUnitType.Star):GridLength.Auto});
   // Barre d'état permanente
   var bar=new DockPanel{Height=62};Bar=bar;
   var path=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};path.Children.Add(Ui.T("Disdock",12,"Secondary",false,false));path.Children.Add(Ui.T("  /  ",12,"Secondary",false,false));path.Children.Add(breadcrumb);
   DockPanel.SetDock(path,Dock.Left);bar.Children.Add(path);BarPath=path;
   var chips=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};BarChips=chips;
   chips.Children.Add(ssh);chips.Children.Add(api);
   connect.Margin=new Thickness(14,0,0,0);chips.Children.Add(connect);
   DockPanel.SetDock(chips,Dock.Right);bar.Children.Add(chips);
   var barBorder=new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,0,0,1),Child=bar};grid.Children.Add(barBorder);
   // Titre de la page
   var heading=new DockPanel{Margin=new Thickness(0,20,0,16)};
   var titles=new StackPanel();titles.Children.Add(title);subtitle.Margin=new Thickness(0,4,0,0);titles.Children.Add(subtitle);
   DockPanel.SetDock(tools,Dock.Right);heading.Children.Add(tools);heading.Children.Add(titles);
   Grid.SetRow(heading,1);grid.Children.Add(heading);
   // Alertes, notifications et mise à jour disponible
   var alerts=new StackPanel();alert.Child=Banner(alertText,alert);toast.Child=Banner(toastText,toast);
   var see=new Button{Content=L.T("Voir la mise à jour","See the update"),Style=Ui.S("DkPrimary"),Margin=new Thickness(12,0,8,0)};see.Click+=(o,e)=>Show("updates");
   var ub=new DockPanel();var close=new Button{Content="✕",Style=Ui.S("DkText"),Foreground=Ui.B("Secondary")};close.Click+=(o,e)=>updateBanner.Visibility=Visibility.Collapsed;
   DockPanel.SetDock(close,Dock.Right);ub.Children.Add(close);DockPanel.SetDock(see,Dock.Right);ub.Children.Add(see);ub.Children.Add(updateText);updateBanner.Child=ub;
   alerts.Children.Add(updateBanner);alerts.Children.Add(alert);alerts.Children.Add(toast);
   Grid.SetRow(alerts,2);grid.Children.Add(alerts);
   Grid.SetRow(host,3);grid.Children.Add(host);
   return grid;
  }

  // Une version plus récente est publiée : bandeau à l'ouverture (une fois par version et par session).
  string announced="";
  internal bool UpdateBannerShown{get{return updateBanner.Visibility==Visibility.Visible;}}
  internal void ShowUpdate(object d){
   string v=Json.Str(d,"available");
   if(v==""||v==announced)return;announced=v;
   updateText.Text=Json.Bool(d,"ready")?L.T("Disdock "+v+" est disponible et prêt à installer.","Disdock "+v+" is available and ready to install."):L.T("Disdock "+v+" est disponible.","Disdock "+v+" is available.");
   updateBanner.Visibility=Visibility.Visible;
  }

  // Fenêtre étroite : le fil d'Ariane disparaît d'abord.
  void Adapt(double width){
   railCol.Width=new GridLength(width<900?168:200);
   BarPath.Visibility=width<1000?Visibility.Collapsed:Visibility.Visible;
   compactChips=width<780;if(S!=null)RenderAll();
  }

  static UIElement Banner(TextBlock text,Border owner){
   var d=new DockPanel();var close=new Button{Content="✕",Style=Ui.S("DkText"),Foreground=Ui.B("Secondary")};close.Click+=(o,e)=>owner.Visibility=Visibility.Collapsed;
   DockPanel.SetDock(close,Dock.Right);d.Children.Add(close);d.Children.Add(text);return d;
  }

  public void ShowError(string message){alertText.Text=message;alert.Visibility=Visibility.Visible;toast.Visibility=Visibility.Collapsed;}
  public void ShowNotice(string message){toastText.Text=message;toast.Visibility=Visibility.Visible;}
  public void ClearMessages(){alert.Visibility=Visibility.Collapsed;toast.Visibility=Visibility.Collapsed;}

  public void Show(string key){
   View v;if(!views.TryGetValue(key,out v))return;
   current=key;foreach(var kv in nav)kv.Value.Tag=kv.Key==key?"current":null;
   breadcrumb.Text=title.Text=v.Title;subtitle.Text=v.Subtitle;tools.Content=v.Tools;
   var old=host.Content as ScrollViewer;if(old!=null)old.Content=null;else host.Content=null; // libère la vue précédente
   host.Content=v.Fill?(object)v.Root:new ScrollViewer{Content=v.Root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(0,0,6,0)};
   v.Render();v.Shown();
  }
  public string Current{get{return current;}}
  internal View ViewOf(string key){View v;return views.TryGetValue(key,out v)?v:null;}

  string lastError="";bool compactChips;
  void RenderAll(){
   bool on=Json.Bool(S,"connected"),connecting=Json.Bool(S,"connecting"),apiReady=Json.Bool(S,"apiReady");
   bool wsl=Json.Str(S,"mode")=="wsl";
   string sshText=wsl?(connecting?L.T("Démarrage de WSL…","Starting WSL…"):on?L.T("WSL connecté","WSL connected"):L.T("WSL déconnecté","WSL disconnected")):connecting?L.T("Connexion SSH…","Connecting SSH…"):on?L.T("SSH connecté","SSH connected"):L.T("SSH déconnecté","SSH disconnected");
   string apiText=apiReady?L.T("API connectée","API connected"):L.T("API déconnectée","API disconnected");
   ssh.Set(compactChips?(wsl?"WSL":"SSH"):sshText,connecting?"warn":on?"on":"off");api.Set(compactChips?"API":apiText,apiReady?"on":"off");
   ssh.ToolTip=sshText;api.ToolTip=apiText;
   connect.Content=connecting?L.T("Annuler","Cancel"):on?L.T("Déconnecter","Disconnect"):L.T("Connecter","Connect");
   serverHost.Text=Json.Str(S,"host");serverAccess.Text=wsl?L.T("Accès local, sans SSH","Local access, no SSH"):L.T("Accès privé par SSH","Private access over SSH");
   string err=Json.Str(S,"error");if(err!=lastError){lastError=err;if(err!="")ShowError(err);}
   foreach(var v in views.Values)v.Render();
  }
 }
}
