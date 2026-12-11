using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
[assembly:AssemblyTitle("Disdock")]
[assembly:AssemblyDescription("Disdock — manage, deploy and monitor your Discord bots on your own server")]
[assembly:AssemblyProduct("Disdock")]
[assembly:AssemblyCopyright("MIT License")]
// L'outil de mise à jour n'installe qu'une version strictement supérieure à celle-ci.
[assembly:AssemblyVersion("1.1.0.0")]
[assembly:AssemblyFileVersion("1.1.0.0")]
namespace DockApp {
 static class Program {
  public static string UpdateAckPath="";
  [STAThread]static int Main(string[] args){
   // Ouverture de session Windows : relance la machine WSL des bots, sans fenêtre, puis quitte.
   if(args.Length==1&&args[0]=="--wsl-keepalive"){
    try{var hosting=Settings.Load();if(hosting.IsWsl()&&WslHost.ValidName(hosting.WslDistro))WslHost.StartKeepAlive(hosting.WslDistro);}catch{}
    return 0;
   }
   System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
   System.Windows.Forms.Application.EnableVisualStyles(); // dialogues de fichiers WinForms
   var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
   try{Ui.LoadTheme();app.Resources.MergedDictionaries.Add(Ui.Theme);}
   catch(Exception ex){MessageBox.Show("Theme not found: "+ex.Message,"Disdock");return 1;}
   app.DispatcherUnhandledException+=(o,e)=>{e.Handled=true;Ui.OnError(e.Exception.Message);};
   // --self-test <résultats> [fr|en] : l'outil de mise à jour l'utilise avec deux arguments (français).
   if((args.Length==2||args.Length==3)&&args[0]=="--self-test"){L.Init(args.Length==3?args[2]:"fr");return SelfTest.Run(app,Path.GetFullPath(args[1]));}
   if(args.Length==2&&args[0]=="--updated")UpdateAckPath=args[1];
   bool fresh;
   using(var mutex=new Mutex(true,"Local\\Disdock-"+Environment.UserName,out fresh)){
    var settings=Settings.Load();L.Init(settings.Language);
    if(!fresh){MessageBox.Show(L.T("Disdock est déjà ouvert.","Disdock is already open."),"Disdock");return 0;}
    try{app.Run(new MainWindow(new DockController(settings),false));}
    catch(Exception ex){MessageBox.Show(ex.Message,"Disdock",MessageBoxButton.OK,MessageBoxImage.Error);return 1;}
   }
   return 0;
  }
 }
}
