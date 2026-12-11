using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DockApp {
 // Auto-test visuel : chaque écran à 4 tailles avec des données d’exemple, sans réseau.
 // Contrôles : débordements, barre d'état, secrets jamais affichés, filtres console, explorateur
 // (recherche, 5 000 entrées virtualisées), supervision. Captures PNG pour relecture.
 static class SelfTest {
  public static int Run(Application app,string output){
   var config=new Settings{ClientId="test-client",ClientSecret="must-not-reach-ui"};
   var controller=new DockController(config,new Api("http://127.0.0.1:1",config,CancellationToken.None));
   controller.Bots=new List<Bot>{new Bot{Id="a",Name="Aurora",Running=true,Memory=257949696,Cpu=4},new Bot{Id="b",Name="Pixel",Running=false,Memory=0,Cpu=0}};
   controller.Selected="a";controller.ApiReady=true;controller.TestAgent="disdockd";
   controller.Logs="16:12:03 INFO Connexion à Discord.\n16:12:04 WARNING Latence élevée.\n16:12:05 ERROR Token refusé.\n16:12:06 INFO Prêt.\n";
   controller.Record("sauvegarde","success","a","Sauvegarde vérifiée","Avant enregistrement · app.py",120);
   controller.Record("santé","error","b","Authentification Discord refusée","Vérifiez le token dans Configuration.",800);
   var w=new MainWindow(controller,true){ShowInTaskbar=false};
   int code=0;
   w.ContentRendered+=async(o,e)=>{
    try{File.WriteAllText(output,Json.Encode(await Check(w,Path.GetDirectoryName(output))));}
    catch(Exception ex){File.WriteAllText(output,"FAILED: "+ex);code=1;}
    finally{w.Close();}
   };
   app.Run(w);
   return code;
  }

  static async Task<List<object>> Check(MainWindow w,string dir){
   var results=new List<object>();var bots=(BotsView)w.ViewOf("bots");var monitor=(MonitorView)w.ViewOf("monitor");
   monitor.Fixture();
   ((UpdatesView)w.ViewOf("updates")).Update(new Dictionary<string,object>{{"current","0.1.0.0"},{"available",""},{"status",L.T("Disdock est à jour.","Disdock is up to date.")},{"repository","fpvs60/disdock"},{"checkAtStartup",true},{"installOnClose",true}});
   var guide=(GuideView)w.ViewOf("guide");guide.Fixture();
   ((TerminalView)w.ViewOf("terminal")).Fixture();
   bots.Deploy.Fixture(Json.Decode("{\"linked\":true,\"git\":true,\"repo\":\"fpvs60/aurora-bot\",\"branch\":\"main\",\"auto\":true,\"hasToken\":false,\"deployed\":\"8f3c2a1b4d5e6f708192a3b4c5d6e7f809a1b2c3\",\"failed\":\"c0ffee00112233445566778899aabbccddeeff00\",\"deploying\":false,\"lastCheck\":\""+DateTime.UtcNow.AddSeconds(-12).ToString("o")+"\",\"remote\":\"c0ffee00112233445566778899aabbccddeeff00\",\"checkError\":\"\",\"history\":[{\"sha\":\"c0ffee00112233445566778899aabbccddeeff00\",\"message\":\"Add /poll command\",\"author\":\"coding-agent\",\"at\":\""+DateTime.UtcNow.AddMinutes(-3).ToString("o")+"\",\"trigger\":\"push\",\"status\":\"failed\",\"error\":\"install command failed (see the console): exit status 1; previous version 8f3c2a1 restored\"},{\"sha\":\"8f3c2a1b4d5e6f708192a3b4c5d6e7f809a1b2c3\",\"message\":\"Welcome message on join\",\"author\":\"fpvs60\",\"at\":\""+DateTime.UtcNow.AddHours(-2).ToString("o")+"\",\"trigger\":\"push\",\"status\":\"success\"},{\"sha\":\"1a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d\",\"message\":\"Initial bot\",\"author\":\"fpvs60\",\"at\":\""+DateTime.UtcNow.AddDays(-1).ToString("o")+"\",\"trigger\":\"manual\",\"status\":\"success\"}]}"));
   bots.Explorer.Fixture(new[]{F("app.py",4082),F("requirements.txt",128),F(".env",97),D("data"),D("logs"),F("<script>alert(1)</script>.txt",10)});
   var screens=new List<string[]>{new[]{"monitor",""},new[]{"bots","console"},new[]{"bots","files"},new[]{"bots","config"},new[]{"bots","deploy"},new[]{"activity",""},new[]{"updates",""},new[]{"settings",""},new[]{"terminal",""},new[]{"guide","0"},new[]{"guide","1"},new[]{"guide","2"},new[]{"guide","3"},new[]{"guide","4"},new[]{"guide","w"}};
   foreach(var size in new[]{new Size(1360,900),new Size(1024,768),new Size(800,660),new Size(720,600)}){
    w.Width=size.Width;w.Height=size.Height;var errors=new List<string>();
    foreach(var sc in screens){
     w.Show(sc[0]);if(sc[0]=="guide"){guide.Local(sc[1]=="w");guide.Go(sc[1]=="w"?2:int.Parse(sc[1]));}else if(sc[1]!="")bots.SetTab(sc[1]);
     await Settle(w);
     string name=sc[0]=="guide"?"guide-"+sc[1]:sc[1]==""?sc[0]:sc[1];
     foreach(var err in Overflow(w))errors.Add(name+" : "+err);
     double used=w.BarChips.ActualWidth+(w.BarPath.IsVisible?w.BarPath.ActualWidth+16:0);
     if(used>w.Bar.ActualWidth+0.5)errors.Add(name+" : barre d’état trop chargée");
     if(size.Width==1360)Capture(w,Path.Combine(dir,"disdock-"+name+".png"));
    }
    // Guide AWS pour débutants : chacune des étapes, à chaque taille de fenêtre.
    guide.Local(false);w.Show("guide");guide.Go(1);
    for(int i=0;i<guide.Aws.Count;i++){
     guide.Aws.Go(i);await Settle(w);
     foreach(var err in Overflow(w))errors.Add("aws-"+(i+1)+" : "+err);
     if(size.Width==1360)Capture(w,Path.Combine(dir,"disdock-aws-"+(i+1)+".png"));
    }
    guide.Aws.Go(0);
    if(size.Width==1360){w.Show("bots");bots.SetTab("deploy");await Settle(w);CaptureElement(bots.Deploy.Root,Path.Combine(dir,"disdock-deploy-panel.png"));
     if(!Descendants<TextBlock>(w).Any(t=>t.Text.Contains("previous version 8f3c2a1 restored")))errors.Add("historique : retour arrière non affiché");
     if(!Descendants<Button>(w).Any(b=>Label(b)==L.T("Remettre cette version","Restore this version")))errors.Add("historique : bouton de retour absent");}
    if(size.Width==1360){w.Show("bots");bots.SetTab("files");bots.Explorer.SetTiles(true);await Settle(w);Capture(w,Path.Combine(dir,"disdock-tiles.png"));bots.Explorer.SetTiles(false);
     monitor.ShowProcesses();w.Show("monitor");await Settle(w);Capture(w,Path.Combine(dir,"disdock-processes.png"));}
    // Secrets jamais affichés
    w.Show("settings");await Settle(w);foreach(var pb in Descendants<PasswordBox>(w))if(pb.Password!="")errors.Add("secret affiché");
    if(Json.Encode(w.Controller.Snapshot()).Contains("must-not-reach-ui"))errors.Add("secret dans l’état");
    if(!((UpdatesView)w.ViewOf("updates")).TokenEmpty)errors.Add("jeton GitHub affiché");
    w.Show("bots");bots.SetTab("console");await Settle(w);
    if(Descendants<TextBlock>(w).All(t=>t.Text!="Aurora"))errors.Add("carte du bot absente");
    if(size.Width!=1360)Capture(w,Path.Combine(dir,"disdock-"+(int)size.Width+".png"));
    results.Add(new{width=(int)size.Width,height=(int)size.Height,result=new{ok=errors.Count==0,errors=errors}});
   }
   // Contrôles fonctionnels
   var fx=new List<string>();
   if(string.Join("",ConsolePanel.SelectLines("INFO prêt\nERROR échec\nWARNING lent","","error"))!="ERROR échec")fx.Add("filtre de niveau console");
   if(string.Join("",ConsolePanel.SelectLines("<img>\nbonjour","bonjour","all"))!="bonjour")fx.Add("recherche console");
   // Bandeau de mise à jour : affiché pour une version publiée, une seule fois par version.
   if(w.UpdateBannerShown)fx.Add("bandeau de mise à jour affiché sans nouvelle version");
   w.ShowUpdate(new Dictionary<string,object>{{"available","9.9.9.0"},{"ready",true}});await Settle(w);
   if(!w.UpdateBannerShown)fx.Add("bandeau de mise à jour absent");
   if(!Descendants<TextBlock>(w).Any(t=>t.Text.Contains("9.9.9.0")))fx.Add("version absente du bandeau");
   Capture(w,Path.Combine(dir,"disdock-update-banner.png"));
   if(TerminalView.Danger("sudo reboot")==null||TerminalView.Danger("rm -rf /")==null||TerminalView.Danger("dd if=x of=/dev/nvme0n1")==null||TerminalView.Danger("systemctl stop disdockd")==null||TerminalView.Danger("ls -la")!=null||TerminalView.Danger("rm -rf ./build")!=null||TerminalView.Danger("systemctl restart disdockd")!=null)fx.Add("détection des commandes risquées du terminal");
   if(!TerminalView.Script("pwd","/tmp/a'b").Contains("__DISDOCK_CWD__")||!TerminalView.Script("pwd","/tmp/a'b").Contains("cd '/tmp/a'\\''b'")||!TerminalView.Remote("x",true).EndsWith("| sudo -n bash")||TerminalView.Remote("x",false).Contains("sudo"))fx.Add("script du terminal");
   if(guide.LogText.Contains("0011223344556677")||!guide.LogText.Contains("DISDOCK_CLIENT_SECRET=•"))fx.Add("secret de l’agent visible dans le journal du guide");
   // Guide AWS : 10 étapes, liens HTTPS vers AWS, console EC2 toujours en Virginie du Nord ; la dernière étape mène à la connexion.
   if(guide.Aws.Count!=10)fx.Add("guide AWS : "+guide.Aws.Count+" étapes au lieu de 10");
   foreach(var link in guide.Aws.Links()){
    if(!link.StartsWith("https://")||!(link.Contains(".aws.amazon.com/")||link.StartsWith("https://aws.amazon.com/")))fx.Add("guide AWS : lien inattendu "+link);
    if(link.Contains("console.aws.amazon.com/ec2/")&&!link.Contains("region=us-east-1"))fx.Add("guide AWS : console EC2 hors Virginie du Nord "+link);
   }
   { w.Show("guide");guide.Go(1);guide.Aws.Go(guide.Aws.Count-1);await Settle(w);var last=Descendants<Button>(w).FirstOrDefault(b=>Label(b)==L.T("C’est fait : passer à la connexion →","Done: go to the connection →"));
     if(last==null)fx.Add("guide AWS : bouton final absent");else{last.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));await Settle(w);if(guide.Step!=2)fx.Add("guide AWS : la fin du guide ne mène pas à la connexion SSH");} }
   foreach(var pair in new[]{new[]{"https://github.com/fpvs60/aurora-bot.git","fpvs60/aurora-bot"},new[]{"git@github.com:fpvs60/aurora-bot.git","fpvs60/aurora-bot"},new[]{"https://github.com/fpvs60/aurora-bot/tree/main","fpvs60/aurora-bot"},new[]{"fpvs60/aurora-bot","fpvs60/aurora-bot"},new[]{"github.com/a-b/c.d","a-b/c.d"}})
    if(DeployPanel.NormalizeRepo(pair[0])!=pair[1])fx.Add("URL de dépôt mal lue : "+pair[0]+" → "+DeployPanel.NormalizeRepo(pair[0]));
   // Formulaire « Nouveau bot » : modèles du serveur, langage manquant signalé, valeurs envoyées.
   { var catalogue=new object[]{Json.Decode("{\"id\":\"node\",\"name\":\"Node.js\",\"description\":\"discord.js 14 with /ping and /about.\",\"start\":\"node index.js\",\"install\":\"npm ci --omit=dev\",\"available\":true,\"missing\":[]}"),
      Json.Decode("{\"id\":\"rust\",\"name\":\"Rust\",\"description\":\"serenity 0.12.\",\"start\":\"./target/release/bot\",\"install\":\"cargo build --release\",\"available\":false,\"missing\":[\"cargo\"],\"hint\":\"sudo apt install cargo\"}")};
     string dialogErr="";var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(700)};
     timer.Tick+=(o,e)=>{timer.Stop();var dlg=Application.Current.Windows.OfType<Window>().FirstOrDefault(x=>x!=w&&x.IsVisible);
      if(dlg==null){dialogErr="formulaire Nouveau bot absent";return;}
      dlg.UpdateLayout();Capture(dlg,Path.Combine(dir,"disdock-new-bot.png"));
      if(!Descendants<TextBlock>(dlg).Any(t=>t.Text.Contains(L.T("Absent du serveur : cargo","Missing on the server: cargo"))))dialogErr="langage manquant non signalé";
      Descendants<TextBox>(dlg).First().Text="Mon bot";
      var create=Descendants<Button>(dlg).First(b=>Label(b)==L.T("Créer le bot","Create bot"));create.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));};
     timer.Start();var picked=Dialogs.NewBot(w,catalogue);
     if(dialogErr!="")fx.Add(dialogErr);
     else if(picked==null||Json.Str(picked,"template")!="node"||Json.Str(picked,"name")!="Mon bot"||Json.Str(picked,"start")!="node index.js"||Json.Str(picked,"install")!="npm ci --omit=dev")fx.Add("valeurs du formulaire Nouveau bot ("+Json.Encode(picked)+")"); }
   bots.SetTab("files");bots.Explorer.SetSearch("app");await Settle(w);if(bots.Explorer.VisibleCount!=1)fx.Add("recherche explorateur");bots.Explorer.SetSearch("");
   bots.Explorer.Fixture(Enumerable.Range(0,5000).Select(i=>F("item-"+i+".txt",i)));w.Show("bots");bots.SetTab("files");await Settle(w);
   int realized=Descendants<ListViewItem>(w).Count();if(bots.Explorer.VisibleCount!=5000||realized>200)fx.Add("liste virtualisée ("+realized+" lignes créées)");
   monitor.Fixture();w.Show("monitor");await Settle(w); // mesures fraîches (elles expirent après 12 s, comme en vrai)
   if(!monitor.MetricText.Contains(L.T("Gio","GiB")))fx.Add("valeurs de supervision ("+monitor.MetricText+")");if(monitor.ProcessCount!=2)fx.Add("liste des processus");
   results.Add(new{width=0,height=0,result=new{ok=fx.Count==0,errors=fx}});
   return results;
  }
  static FxEntry F(string n,double s){return new FxEntry{Name=n,Path=n,IsFile=true,Size=s,Opacity=1};}
  static FxEntry D(string n){return new FxEntry{Name=n,Path=n,IsFile=false,Opacity=1};}

  static async Task Settle(Window w){for(int i=0;i<4;i++){w.UpdateLayout();await Task.Delay(120);}}

  static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject{
   var stack=new Stack<DependencyObject>();stack.Push(root);
   while(stack.Count>0){var d=stack.Pop();var t=d as T;if(t!=null)yield return t;
    int n=d is Visual||d is System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetChildrenCount(d):0;for(int i=0;i<n;i++)stack.Push(VisualTreeHelper.GetChild(d,i));}
  }
  // Bouton visible dont une partie sort de la fenêtre.
  static IEnumerable<string> Overflow(Window w){
   var root=(FrameworkElement)w.Content;double width=root.ActualWidth;
   foreach(var b in Descendants<Button>(w)){
    if(!b.IsVisible||b.ActualWidth==0||!InViewport(b))continue;
    Rect r=b.TransformToAncestor(root).TransformBounds(new Rect(0,0,b.ActualWidth,b.ActualHeight));
    if(r.Left<-0.5||r.Right>width+0.5)yield return "débordement du bouton « "+Label(b)+" » ("+Math.Round(r.Right)+" > "+Math.Round(width)+")";
   }
  }
  // Ignore les éléments dans une zone à défilement horizontal (débordement voulu) et les en-têtes de colonnes.
  static bool InViewport(FrameworkElement e){DependencyObject p=e;while(p!=null){var sv=p as ScrollViewer;if(sv!=null&&sv.HorizontalScrollBarVisibility!=ScrollBarVisibility.Disabled)return false;if(p is GridViewColumnHeader)return false;p=VisualTreeHelper.GetParent(p);}return true;}
  static string Label(Button b){var t=b.Content as string;if(t!=null)return t;var tb=b.Content as TextBlock;return tb!=null?tb.Text:b.Content==null?"?":b.Content.GetType().Name;}

  static void CaptureElement(FrameworkElement el,string path){
   var bmp=new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth),(int)Math.Ceiling(el.ActualHeight),96,96,PixelFormats.Pbgra32);
   var bg=new DrawingVisual();using(var dc=bg.RenderOpen())dc.DrawRectangle(Ui.B("Panel"),null,new Rect(0,0,el.ActualWidth,el.ActualHeight));
   bmp.Render(bg);var vb=new VisualBrush(el);var dv=new DrawingVisual();using(var dc=dv.RenderOpen())dc.DrawRectangle(vb,null,new Rect(0,0,el.ActualWidth,el.ActualHeight));bmp.Render(dv);
   var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create(path))enc.Save(f);
  }
  static void Capture(Window w,string path){
   var root=(FrameworkElement)w.Content;
   var bmp=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
   // Fond + rendu direct à l'échelle 1 (un VisualBrush réduirait l'image si un élément dépasse, même masqué)
   var bg=new DrawingVisual();using(var dc=bg.RenderOpen())dc.DrawRectangle(Ui.B("Bg"),null,new Rect(0,0,root.ActualWidth,root.ActualHeight));
   bmp.Render(bg);bmp.Render(root);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
   using(var f=File.Create(path))enc.Save(f);
  }
 }
}
