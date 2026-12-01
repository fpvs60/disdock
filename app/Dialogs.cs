using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DockApp {
 // Fenêtres modales au style de Dock.
 static class Dialogs {
  static Window Frame(Window owner,string title,double width,UIElement body){
   var w=new Window{Owner=owner,Title=title,Width=width,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Background=Ui.B("Panel"),FontFamily=Ui.Sans,Foreground=Ui.B("Text")};
   w.Content=new Border{Padding=new Thickness(24,22,24,20),Child=body};
   return w;
  }

  // Confirmation, ou saisie si promptLabel est fourni. Renvoie null si annulé.
  // danger : bouton rouge au libellé explicite, et ni Entrée ni le focus initial ne le valident
  // (Entrée = Annuler) ; il faut cliquer dessus.
  public static string Ask(Window owner,string title,string text,string promptLabel=null,string danger=null){
   TextBox input=null;string result=null;Window w=null;
   var body=new StackPanel();
   body.Children.Add(Ui.T(title,17,"Text",true));
   var t=Ui.T(text,13,"Secondary");t.Margin=new Thickness(0,10,0,16);body.Children.Add(t);
   if(promptLabel!=null){input=Ui.Input();var f=Ui.Field(promptLabel,input);((FrameworkElement)f).Margin=new Thickness(0,0,0,16);body.Children.Add(f);}
   var cancel=new Button{Content="Annuler",Style=Ui.S("DkButton"),IsCancel=true,IsDefault=danger!=null,Margin=new Thickness(0,0,8,0)};
   var ok=new Button{Content=danger??"Confirmer",Style=Ui.S(danger!=null?"DkDanger":"DkPrimary"),IsDefault=danger==null};
   ok.Click+=(o,e)=>{result=input!=null?input.Text.Trim():"";w.DialogResult=true;};
   var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};row.Children.Add(cancel);row.Children.Add(ok);body.Children.Add(row);
   w=Frame(owner,title,440,body);
   if(input!=null)w.Loaded+=(o,e)=>input.Focus();
   else if(danger!=null)w.Loaded+=(o,e)=>cancel.Focus();
   return w.ShowDialog()==true?result:null;
  }
  public static bool Confirm(Window owner,string title,string text){return Ask(owner,title,text)!=null;}
  // Action lourde (arrêt du GPU…) : confirmation au clic uniquement, sur un bouton nommé.
  public static bool ConfirmDanger(Window owner,string title,string text,string action){return Ask(owner,title,text,null,action)!=null;}

  // Éditeur de fichier texte (UTF-8, 2 Mo) : Ctrl+S enregistre, Tab insère 4 espaces.
  public static void Editor(Window owner,string path,string text,Func<string,Task> save){
   string initial=text;bool saving=false;
   var box=new TextBox{Text=text,AcceptsReturn=true,AcceptsTab=false,FontFamily=Ui.Mono,FontSize=13,TextWrapping=TextWrapping.NoWrap,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Ui.Hex("#FBFCFA"),BorderBrush=Ui.B("Line"),Padding=new Thickness(12),Height=480};
   var state=Ui.Small("Texte UTF-8 · modification sur le serveur");
   var w=new Window{Owner=owner,Title=path,Width=1000,Height=660,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=Ui.B("Panel"),FontFamily=Ui.Sans};
   Func<Task> doSave=async()=>{
    if(saving)return;saving=true;box.IsReadOnly=true;
    try{await save(box.Text);initial=box.Text;state.Text="Enregistré à "+DateTime.Now.ToString("HH:mm:ss");}
    finally{saving=false;box.IsReadOnly=false;}
   };
   box.PreviewKeyDown+=(o,e)=>{
    if(e.Key==Key.Tab&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;int at=box.CaretIndex;box.SelectedText="    ";box.CaretIndex=at+4;box.SelectionLength=0;}
    if(e.Key==Key.S&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Ui.Run(doSave);}
   };
   var close=new Button{Content="Fermer",Style=Ui.S("DkButton")};close.Click+=(o,e)=>w.Close();
   var saveBtn=Ui.Btn("Enregistrer sur le serveur",doSave,"DkPrimary");
   w.Closing+=(o,e)=>{if(box.Text!=initial&&MessageBox.Show(w,"Fermer sans enregistrer ?","Disdock",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)e.Cancel=true;};
   var head=new DockPanel{Margin=new Thickness(0,0,0,14)};var title=Ui.T(path,16,"Text",true,false);head.Children.Add(close);DockPanel.SetDock(close,Dock.Right);head.Children.Add(title);
   var foot=new DockPanel{Margin=new Thickness(0,14,0,0)};DockPanel.SetDock(saveBtn,Dock.Right);foot.Children.Add(saveBtn);foot.Children.Add(state);
   var root=new DockPanel();DockPanel.SetDock(head,Dock.Top);DockPanel.SetDock(foot,Dock.Bottom);root.Children.Add(head);root.Children.Add(foot);box.Height=double.NaN;root.Children.Add(box);
   w.Content=new Border{Padding=new Thickness(24,20,24,20),Child=root};
   w.Loaded+=(o,e)=>box.Focus();
   w.ShowDialog();
  }

  // Langages proposés à la création (disdockd) : commandes de départ, modifiables.
  internal static readonly string[][] Runtimes={
   new[]{"node","Node.js","node index.js","npm ci --omit=dev || npm install --omit=dev"},
   new[]{"typescript","TypeScript","node dist/index.js","npm ci && npm run build"},
   new[]{"python","Python","./.venv/bin/python main.py","python3 -m venv .venv && ./.venv/bin/pip install -r requirements.txt"},
   new[]{"go","Go","./bot","go build -o bot ."},
   new[]{"rust","Rust","./target/release/bot","cargo build --release"},
   new[]{"custom",L.T("Autre","Other"),"",""}};

  // Nouveau bot sur disdockd. Renvoie null si annulé.
  public static Dictionary<string,object> NewBot(Window owner){
   var name=Ui.Input();var start=Ui.Input();var install=Ui.Input();var runtime=new ComboBox{MinWidth=200,HorizontalAlignment=HorizontalAlignment.Left};
   start.FontFamily=Ui.Mono;install.FontFamily=Ui.Mono;
   foreach(var r in Runtimes)runtime.Items.Add(r[1]);
   string lastStart="",lastInstall="";
   runtime.SelectionChanged+=(o,e)=>{var r=Runtimes[Math.Max(0,runtime.SelectedIndex)];
    // Ne remplace que les commandes non modifiées à la main.
    if(start.Text==lastStart)start.Text=r[2];if(install.Text==lastInstall)install.Text=r[3];lastStart=r[2];lastInstall=r[3];};
   runtime.SelectedIndex=0;
   Dictionary<string,object> result=null;Window w=null;
   var error=Ui.T("",12.5,"Danger");error.Visibility=Visibility.Collapsed;
   var body=new StackPanel();
   body.Children.Add(Ui.T(L.T("Nouveau bot","New bot"),17,"Text",true));
   var note=Ui.Small(L.T("Le serveur lui crée un utilisateur Linux et un service isolé. Ajoutez ensuite ses fichiers dans l’onglet Fichiers et son token dans Configuration.","The server creates a Linux user and an isolated service for it. Then add its files in the Files tab and its token in Configuration."));note.Margin=new Thickness(0,8,0,16);body.Children.Add(note);
   foreach(var f in new[]{Ui.Field(L.T("Nom","Name"),name),Ui.Field(L.T("Langage","Language"),runtime),Ui.Field(L.T("Commande de démarrage (lancée depuis le dossier du bot)","Start command (run from the bot folder)"),start),Ui.Field(L.T("Commande d’installation (facultative : dépendances, compilation)","Install command (optional: dependencies, build)"),install)}){((FrameworkElement)f).Margin=new Thickness(0,0,0,14);body.Children.Add(f);}
   body.Children.Add(error);
   var cancel=new Button{Content=L.T("Annuler","Cancel"),Style=Ui.S("DkButton"),IsCancel=true,Margin=new Thickness(0,0,8,0)};
   var ok=new Button{Content=L.T("Créer le bot","Create bot"),Style=Ui.S("DkPrimary"),IsDefault=true};
   ok.Click+=(o,e)=>{
    string problem=name.Text.Trim()==""?L.T("Donnez un nom au bot.","Give the bot a name."):start.Text.Trim()==""?L.T("Indiquez la commande de démarrage.","Enter the start command."):null;
    if(problem!=null){error.Text=problem;error.Visibility=Visibility.Visible;return;}
    result=new Dictionary<string,object>{{"name",name.Text.Trim()},{"runtime",Runtimes[Math.Max(0,runtime.SelectedIndex)][0]},{"start",start.Text.Trim()},{"install",install.Text.Trim()}};w.DialogResult=true;};
   var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};row.Children.Add(cancel);row.Children.Add(ok);body.Children.Add(row);
   w=Frame(owner,L.T("Nouveau bot","New bot"),560,body);w.Loaded+=(o,e)=>name.Focus();
   return w.ShowDialog()==true?result:null;
  }

  // Variables de lancement. Un champ sensible laissé vide conserve sa valeur.
  public static Dictionary<string,object> Variables(Window owner,IEnumerable<object> fields){
   var inputs=new List<KeyValuePair<object,FrameworkElement>>();
   var form=new WrapPanel();
   foreach(var f in fields){
    string kind=Json.Str(f,"kind");FrameworkElement control;
    if(kind=="bool")control=new CheckBox{IsChecked=Json.Bool(f,"value"),Content=Json.Str(f,"label")};
    else if(Json.Bool(f,"secret"))control=new PasswordBox{Style=Ui.S("DkPassword"),ToolTip="Laisser vide pour conserver la valeur actuelle"};
    else control=Ui.Input(Json.Get(f,"value")==null?"":Json.Str(f,"value"));
    var cell=kind=="bool"?control:Ui.Field(Json.Str(f,"label"),control);cell.Width=330;cell.Margin=new Thickness(0,0,16,14);
    form.Children.Add(cell);inputs.Add(new KeyValuePair<object,FrameworkElement>(f,control));
   }
   Dictionary<string,object> result=null;Window w=null;
   var body=new StackPanel();
   body.Children.Add(Ui.T("Variables de lancement",17,"Text",true));
   var note=Ui.Small("Les changements s’appliqueront au prochain démarrage. Un champ sensible laissé vide conserve sa valeur.");note.Margin=new Thickness(0,8,0,16);body.Children.Add(note);
   if(!inputs.Any())body.Children.Add(Ui.T("Aucune variable éditable dans ce modèle.",13,"Secondary"));
   body.Children.Add(new ScrollViewer{Content=form,MaxHeight=460,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
   var cancel=new Button{Content="Fermer",Style=Ui.S("DkButton"),IsCancel=true,Margin=new Thickness(0,0,8,0)};
   var ok=new Button{Content="Enregistrer",Style=Ui.S("DkPrimary"),IsEnabled=inputs.Any()};
   ok.Click+=(o,e)=>{
    result=new Dictionary<string,object>();
    foreach(var kv in inputs){
     string key=Json.Str(kv.Key,"key");
     var cb=kv.Value as CheckBox;var pw=kv.Value as PasswordBox;var tb=kv.Value as TextBox;
     if(cb!=null)result[key]=cb.IsChecked==true;
     else if(pw!=null){if(pw.Password!="")result[key]=pw.Password;}
     else if(tb!=null)result[key]=tb.Text;
    }
    w.DialogResult=true;
   };
   var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};row.Children.Add(cancel);row.Children.Add(ok);body.Children.Add(row);
   w=Frame(owner,"Variables de lancement",740,body);
   return w.ShowDialog()==true?result:null;
  }
 }
}
