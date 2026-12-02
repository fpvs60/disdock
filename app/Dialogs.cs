using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DockApp {
 // Fenêtres modales au style de Disdock.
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
   var cancel=new Button{Content=L.T("Annuler","Cancel"),Style=Ui.S("DkButton"),IsCancel=true,IsDefault=danger!=null,Margin=new Thickness(0,0,8,0)};
   var ok=new Button{Content=danger??L.T("Confirmer","Confirm"),Style=Ui.S(danger!=null?"DkDanger":"DkPrimary"),IsDefault=danger==null};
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
   var state=Ui.Small(L.T("Texte UTF-8 · modification sur le serveur","UTF-8 text · editing on the server"));
   var w=new Window{Owner=owner,Title=path,Width=1000,Height=660,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=Ui.B("Panel"),FontFamily=Ui.Sans};
   Func<Task> doSave=async()=>{
    if(saving)return;saving=true;box.IsReadOnly=true;
    try{await save(box.Text);initial=box.Text;state.Text=L.T("Enregistré à ","Saved at ")+DateTime.Now.ToString("HH:mm:ss");}
    finally{saving=false;box.IsReadOnly=false;}
   };
   box.PreviewKeyDown+=(o,e)=>{
    if(e.Key==Key.Tab&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;int at=box.CaretIndex;box.SelectedText="    ";box.CaretIndex=at+4;box.SelectionLength=0;}
    if(e.Key==Key.S&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Ui.Run(doSave);}
   };
   var close=new Button{Content=L.T("Fermer","Close"),Style=Ui.S("DkButton")};close.Click+=(o,e)=>w.Close();
   var saveBtn=Ui.Btn(L.T("Enregistrer sur le serveur","Save on the server"),doSave,"DkPrimary");
   w.Closing+=(o,e)=>{if(box.Text!=initial&&MessageBox.Show(w,L.T("Fermer sans enregistrer ?","Close without saving?"),"Disdock",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)e.Cancel=true;};
   var head=new DockPanel{Margin=new Thickness(0,0,0,14)};var title=Ui.T(path,16,"Text",true,false);head.Children.Add(close);DockPanel.SetDock(close,Dock.Right);head.Children.Add(title);
   var foot=new DockPanel{Margin=new Thickness(0,14,0,0)};DockPanel.SetDock(saveBtn,Dock.Right);foot.Children.Add(saveBtn);foot.Children.Add(state);
   var root=new DockPanel();DockPanel.SetDock(head,Dock.Top);DockPanel.SetDock(foot,Dock.Bottom);root.Children.Add(head);root.Children.Add(foot);box.Height=double.NaN;root.Children.Add(box);
   w.Content=new Border{Padding=new Thickness(24,20,24,20),Child=root};
   w.Loaded+=(o,e)=>box.Focus();
   w.ShowDialog();
  }

  // Nouveau bot sur disdockd : un modèle fourni par le serveur (Node.js, TypeScript, Python, Go, Rust)
  // ou un bot vide aux commandes libres. Renvoie null si annulé.
  public static Dictionary<string,object> NewBot(Window owner,object[] templates){
   var name=Ui.Input();var start=Ui.Input();var install=Ui.Input();start.FontFamily=Ui.Mono;install.FontFamily=Ui.Mono;
   var choices=new StackPanel();var radios=new List<KeyValuePair<RadioButton,object>>();
   Dictionary<string,object> result=null;Window w=null;object chosen=null;bool touched=false;
   var commands=new Expander{Header=Ui.T(L.T("Commandes (avancé)","Commands (advanced)"),12.5,"Secondary",false,false),
    Content=Ui.Stack(10,Ui.Field(L.T("Commande de démarrage (lancée depuis le dossier du bot)","Start command (run from the bot folder)"),start),Ui.Field(L.T("Commande d’installation (dépendances, compilation)","Install command (dependencies, build)"),install))};
   start.TextChanged+=(o,e)=>{if(start.IsKeyboardFocused)touched=true;};install.TextChanged+=(o,e)=>{if(install.IsKeyboardFocused)touched=true;};
   Action<object> pick=t=>{chosen=t;
    if(!touched){start.Text=t==null?"":Json.Str(t,"start");install.Text=t==null?"":Json.Str(t,"install");}
    if(t==null)commands.IsExpanded=true;};
   Func<string,string,string,object,RadioButton> option=(title,description,warning,t)=>{
    var text=Ui.Stack(2,Ui.T(title,13.5,"Text",true,false),Ui.Small(description));
    if(warning!=null){var warn=Ui.T(warning,12,"Danger");warn.TextWrapping=TextWrapping.Wrap;text.Children.Add(warn);}
    var rb=new RadioButton{GroupName="template",Content=text,Margin=new Thickness(0,0,0,10),VerticalContentAlignment=VerticalAlignment.Top};
    rb.Checked+=(o,e)=>pick(t);choices.Children.Add(rb);radios.Add(new KeyValuePair<RadioButton,object>(rb,t));return rb;};
   foreach(var t in templates){
    string warning=Json.Bool(t,"available")?null:L.T("Absent du serveur : ","Missing on the server: ")+string.Join(", ",Json.Array(Json.Get(t,"missing")).Select(x=>Convert.ToString(x)))+". "+Json.Str(t,"hint");
    option(Json.Str(t,"name"),Json.Str(t,"description"),warning,t);
   }
   option(L.T("Bot vide","Empty bot"),L.T("Aucun fichier : vous importez votre code et choisissez les commandes.","No files: you import your code and choose the commands."),null,null);
   var first=radios.FirstOrDefault(r=>r.Value!=null&&Json.Bool(r.Value,"available"));(first.Key??radios[0].Key).IsChecked=true;
   var error=Ui.T("",12.5,"Danger");error.Visibility=Visibility.Collapsed;
   var body=new StackPanel();
   body.Children.Add(Ui.T(L.T("Nouveau bot","New bot"),17,"Text",true));
   var note=Ui.Small(L.T("Le serveur lui crée un utilisateur Linux et un service isolé. Un modèle fournit un bot prêt à l’emploi avec /ping et /about.","The server creates a Linux user and an isolated service for it. A template gives you a ready-to-run bot with /ping and /about."));note.Margin=new Thickness(0,8,0,14);body.Children.Add(note);
   var nameField=Ui.Field(L.T("Nom","Name"),name);((FrameworkElement)nameField).Margin=new Thickness(0,0,0,14);body.Children.Add(nameField);
   body.Children.Add(Ui.T(L.T("Modèle","Template"),12.5,"Secondary",false,false));
   body.Children.Add(new ScrollViewer{Content=choices,MaxHeight=330,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,6,0,8)});
   body.Children.Add(commands);body.Children.Add(error);
   var cancel=new Button{Content=L.T("Annuler","Cancel"),Style=Ui.S("DkButton"),IsCancel=true,Margin=new Thickness(0,0,8,0)};
   var ok=new Button{Content=L.T("Créer le bot","Create bot"),Style=Ui.S("DkPrimary"),IsDefault=true};
   ok.Click+=(o,e)=>{
    string problem=name.Text.Trim()==""?L.T("Donnez un nom au bot.","Give the bot a name."):start.Text.Trim()==""?L.T("Indiquez la commande de démarrage.","Enter the start command."):null;
    if(problem!=null){error.Text=problem;error.Visibility=Visibility.Visible;return;}
    result=new Dictionary<string,object>{{"name",name.Text.Trim()},{"start",start.Text.Trim()},{"install",install.Text.Trim()}};
    if(chosen!=null)result["template"]=Json.Str(chosen,"id");else result["runtime"]="custom";
    w.DialogResult=true;};
   var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};row.Children.Add(cancel);row.Children.Add(ok);body.Children.Add(row);
   w=Frame(owner,L.T("Nouveau bot","New bot"),600,body);w.Loaded+=(o,e)=>name.Focus();
   return w.ShowDialog()==true?result:null;
  }

  // Variables de lancement. Un champ sensible laissé vide conserve sa valeur.
  public static Dictionary<string,object> Variables(Window owner,IEnumerable<object> fields){
   var inputs=new List<KeyValuePair<object,FrameworkElement>>();
   var form=new WrapPanel();
   foreach(var f in fields){
    string kind=Json.Str(f,"kind");FrameworkElement control;
    if(kind=="bool")control=new CheckBox{IsChecked=Json.Bool(f,"value"),Content=Json.Str(f,"label")};
    else if(Json.Bool(f,"secret"))control=new PasswordBox{Style=Ui.S("DkPassword"),ToolTip=L.T("Laisser vide pour conserver la valeur actuelle","Leave empty to keep the current value")};
    else control=Ui.Input(Json.Get(f,"value")==null?"":Json.Str(f,"value"));
    var cell=kind=="bool"?control:Ui.Field(Json.Str(f,"label"),control);cell.Width=330;cell.Margin=new Thickness(0,0,16,14);
    form.Children.Add(cell);inputs.Add(new KeyValuePair<object,FrameworkElement>(f,control));
   }
   Dictionary<string,object> result=null;Window w=null;
   var body=new StackPanel();
   body.Children.Add(Ui.T(L.T("Variables de lancement","Start variables"),17,"Text",true));
   var note=Ui.Small(L.T("Les changements s’appliqueront au prochain démarrage. Un champ sensible laissé vide conserve sa valeur.","Changes apply at the next start. A sensitive field left empty keeps its value."));note.Margin=new Thickness(0,8,0,16);body.Children.Add(note);
   if(!inputs.Any())body.Children.Add(Ui.T(L.T("Aucune variable éditable dans ce modèle.","No editable variable in this template."),13,"Secondary"));
   body.Children.Add(new ScrollViewer{Content=form,MaxHeight=460,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
   var cancel=new Button{Content=L.T("Fermer","Close"),Style=Ui.S("DkButton"),IsCancel=true,Margin=new Thickness(0,0,8,0)};
   var ok=new Button{Content=L.T("Enregistrer","Save"),Style=Ui.S("DkPrimary"),IsEnabled=inputs.Any()};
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
   w=Frame(owner,L.T("Variables de lancement","Start variables"),740,body);
   return w.ShowDialog()==true?result:null;
  }
 }
}
