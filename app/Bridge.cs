using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace DockApp {
 // Pont de commandes entre l'interface et le contrôleur : mêmes commandes, mêmes
 // contrôles, même journalisation dans l'Activité. Les écrans WPF appellent Call(commande, données).
 public sealed class Bridge : IDisposable {
  public readonly DockController Controller;
  readonly HostMonitor hostMonitor=new HostMonitor();readonly DeploymentManager deployment;
  readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)},updateTimer=new DispatcherTimer{Interval=TimeSpan.FromMinutes(15)};
  readonly bool testing;bool installNow,disposed;
  public Func<System.Windows.Forms.IWin32Window> Owner=()=>null;
  public event Action<object> State=delegate{};
  public event Action<object> Deployment=delegate{};
  public event Action<object> Monitor=delegate{};
  public event Action RequestClose=delegate{};

  public Bridge(DockController controller,bool test){
   testing=test;Controller=controller;deployment=new DeploymentManager(test);
   deployment.Changed+=s=>Dispatch(()=>Deployment(Plain(s)));
   Controller.Changed+=s=>Dispatch(()=>State(Plain(s)));
   updateTimer.Tick+=async(o,e)=>{if(deployment.Preferences.CheckAtStartup)await Safe(()=>deployment.Check());};
   timer.Tick+=async(o,e)=>{
    hostMonitor.Tick(Controller.Config,Controller.Connected);PushMonitor();
    await Safe(()=>Controller.Refresh());
   };
  }

  // Données au format JSON (dictionnaires, tableaux) : les écrans lisent les mêmes champs que l'ancienne interface.
  public static object Plain(object o){return o==null?null:Json.Decode(Json.Encode(o));}
  static void Dispatch(Action a){var d=Application.Current!=null?Application.Current.Dispatcher:null;if(d==null||d.CheckAccess())a();else d.BeginInvoke(a);}
  static async Task Safe(Func<Task> a){try{await a();}catch{}}
  public object Snapshot(){return Plain(Controller.Snapshot());}
  public void PushMonitor(){Monitor(Plain(hostMonitor.Snapshot()));}

  public async Task Start(){
   if(testing)return;
   timer.Start();updateTimer.Start();DeploymentManager.Acknowledge(Program.UpdateAckPath);
   await Task.WhenAll(Controller.Config.AutoConnect?Controller.Toggle():Task.FromResult(0),deployment.Preferences.CheckAtStartup?Safe(()=>deployment.Check()):Task.FromResult(0));
  }

  // À la fermeture : installe une mise à jour prête si demandé.
  public void Closing(Window owner){
   if(!testing&&deployment.Ready&&(installNow||deployment.Preferences.InstallOnClose)){
    try{deployment.StartInstaller(installNow);}catch(Exception ex){MessageBox.Show(owner,ex.Message,"Disdock");}
   }
   Dispose();
  }

  public async Task<object> Call(string command,object data=null){
   if(data==null)data=new Dictionary<string,object>();
   object result=null;string target=Controller.Selected;var elapsed=Stopwatch.StartNew();
   string category=command=="command"||command=="clearConsole"||command=="consoleExport"?"console":command.StartsWith("backup")?"sauvegarde":command.StartsWith("botToken")?"sécurité":command=="action"?"processus":command=="fileOp"||command=="write"||command=="importApply"?"fichiers":"connexion";
   bool tracked=Array.IndexOf(new[]{"action","command","clearConsole","consoleExport","toggle","write","fileOp","importApply","botTokenCheck","botTokenSave","saveVariables","backupRestore"},command)>=0;
   string title=command=="action"?L.T("Processus : ","Processes: ")+Json.Str(data,"action"):command=="fileOp"?L.T("Fichiers : ","Files: ")+Json.Str(data,"operation"):command=="write"?L.T("Enregistrement du fichier","Saving the file"):command=="command"?L.T("Envoi d’une commande (contenu non journalisé)","Sending a command (content not logged)"):command=="botTokenCheck"?L.T("Vérification du token","Checking the token"):command=="botTokenSave"?L.T("Enregistrement du token","Saving the token"):command=="backupRestore"?L.T("Restauration locale","Local restore"):command=="clearConsole"?L.T("Affichage de console vidé","Console display cleared"):command=="toggle"?L.T("Connexion SSH / API","SSH / API connection"):command=="importApply"?L.T("Import de fichiers","File import"):command=="saveVariables"?L.T("Variables de lancement","Start variables"):command=="consoleExport"?L.T("Export console","Console export"):command;
   try{
    switch(command){
     case "monitorInit":result=hostMonitor.Snapshot();break;
     case "monitorToggle":hostMonitor.SetEnabled(Json.Bool(data,"enabled"));if(!testing)hostMonitor.Tick(Controller.Config,Controller.Connected);result=hostMonitor.Snapshot();break;
     case "deployInit":result=deployment.Snapshot();break;
     case "deploySave":deployment.Save(data);result=deployment.Snapshot();break;
     case "deployCheck":await deployment.Check();result=deployment.Snapshot();break;
     case "deployInstall":if(Controller.FileBusy||Controller.ActionBusy)throw new Exception(L.T("Attendez la fin de l’opération sur le bot.","Wait for the operation on the bot to finish."));if(!deployment.Ready)throw new Exception(L.T("Aucune mise à jour prête.","No update ready."));installNow=true;RequestClose();return null;
     case "deployOpen":deployment.Preferences.Validate();Process.Start(new ProcessStartInfo("https://github.com/"+deployment.Preferences.Repository+"/releases"){UseShellExecute=true});break;
     case "init":result=Controller.Snapshot();break;
     case "toggle":await Controller.Toggle();break;
     case "refresh":await Controller.Refresh(true);break;
     case "select":await Controller.Select(Json.Str(data,"id"));break;
     case "action":await Controller.Action(Json.Str(data,"action"));break;
     case "clearConsole":Controller.ClearConsole(Json.Str(data,"bot"));break;
     case "command":await Controller.Command(Json.Str(data,"text"));break;
     case "panel":Controller.OpenPanel();break;
     case "templates":result=await Controller.Templates();break;
     case "sourceGet":result=await Controller.SourceGet();break;
     case "sourceSave":result=await Controller.SourceSave(data);break;
     case "sourceUnlink":await Controller.SourceUnlink();break;
     case "sourceDeploy":await Controller.SourceDeploy(data);break;
     case "botCreate":result=await Controller.CreateBot(data);break;
     case "botInstall":await Controller.InstallBot();break;
     case "files":result=await Controller.Files(Json.Str(data,"folder"));break;
     case "read":result=await Controller.OpenFile(Json.Str(data,"path"),false);break;
     case "new":result=await Controller.OpenFile(Json.Str(data,"path"),true);break;
     case "write":await Controller.SaveFile(Json.Str(data,"ticket"),Json.Str(data,"text"),Owner());break;
     case "import":result=await Controller.Import(Json.Str(data,"folder"),Owner());break;
     case "importCancel":Controller.CancelImport();break;
     case "importApply":result=await Controller.ApplyImport(Json.Str(data,"ticket"),Json.Get(data,"choices"),Json.Str(data,"bot"));break;
     case "download":await Controller.Download(Json.Str(data,"path"),Owner());break;
     case "fileOp":await Controller.FileOperation(Json.Str(data,"operation"),Json.Array(Json.Get(data,"paths")).Select(x=>Convert.ToString(x)),Json.Str(data,"destination"),Json.Str(data,"name"),Json.Str(data,"bot"),Json.Bool(data,"confirmed"));break;
     case "copyPath":{string clipboard=Json.Str(data,"path");if(clipboard.Length>4000)throw new Exception(L.T("Chemin trop long.","Path too long."));Clipboard.SetText(clipboard);break;}
     case "activityExport":Controller.ExportActivity(Owner());break;
     case "consoleExport":result=await Controller.ExportConsole(Json.Str(data,"bot"),Owner());break;
     case "backupList":result=Controller.Backups(Json.Str(data,"bot"));break;
     case "backupRestore":await Controller.RestoreBackup(Json.Str(data,"bot"),Json.Str(data,"backup"),Json.Bool(data,"confirmed"));break;
     case "botTokenCheck":result=await Controller.VerifyToken(Json.Str(data,"bot"),Json.Str(data,"ticket"),Json.Str(data,"value"));break;
     case "botTokenLoad":result=await Controller.TokenLoad(Json.Str(data,"bot"));break;
     case "botTokenReveal":result=Controller.TokenReveal(Json.Str(data,"bot"),Json.Str(data,"ticket"));break;
     case "botTokenSave":await Controller.TokenSave(Json.Str(data,"bot"),Json.Str(data,"ticket"),Json.Str(data,"value"));break;
     case "variables":result=await Controller.Variables();break;
     case "saveVariables":await Controller.SaveVariables(data);break;
     case "settings":Controller.SaveSettings(data);break;
     case "language":Controller.SaveLanguage(Json.Str(data,"language"));break;
     case "guideDone":Controller.MarkGuideDone();break;
     case "hostingMode":Controller.SaveMode(Json.Str(data,"mode"));break;
     case "wslRemove":await Controller.RemoveWsl(Json.Bool(data,"confirmed"));break;
     default:throw new Exception(L.T("Commande inconnue.","Unknown command."));
    }
    if(tracked&&command!="write"&&command!="importApply")Controller.Record(category,command=="toggle"&&Controller.Error!=""?"error":"success",target,title,command=="toggle"?Controller.Error:command=="botTokenCheck"?Json.Str(Plain(result),"name")+" · ID "+Json.Str(Plain(result),"id"):"",elapsed.ElapsedMilliseconds);
    return Plain(result);
   }catch(Exception ex){
    if(tracked)Controller.Record(category,"error",target,title,ex is OperationCanceledException?L.T("Action annulée.","Action cancelled."):ex.Message,elapsed.ElapsedMilliseconds);
    if(ex is OperationCanceledException)throw new OperationCanceledException(L.T("Action annulée.","Action cancelled."));
    throw;
   }
  }

  public void Dispose(){
   if(disposed)return;disposed=true;
   updateTimer.Stop();timer.Stop();hostMonitor.Dispose();Controller.Dispose();
  }
 }
}
