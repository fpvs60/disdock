using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DockApp {
 public sealed class DockController : IDisposable {
  public event Action<object> Changed;
  public Settings Config;
  public readonly List<string> Activity=new List<string>();
  public List<Bot> Bots=new List<Bot>();
  public string Selected="",Logs="",Error="";
  public bool Connecting,ApiReady,ActionBusy,FileBusy;
  public int FileDone,FileTotal;public string FileLabel="";
  Tunnel tunnel;Api api;CancellationTokenSource session;bool refreshing,disposed;
  readonly SemaphoreSlim consoleLock=new SemaphoreSlim(1,1);int generation,logRevision;long epoch;DateTime lastDiscovery=DateTime.MinValue;
  readonly HashSet<string> manualStops=new HashSet<string>();FileImporter importer;
  readonly Dictionary<string,EditTicket> edits=new Dictionary<string,EditTicket>();
  sealed class EditTicket {public string Bot,Path,Hash;public int Generation;public bool New;}
  BotTokenStore botToken;
  readonly Dictionary<string,object> variableOriginals=new Dictionary<string,object>();
  string variableBot;int variableGeneration;
  readonly bool testBackend;
  readonly BackupVault vault;readonly TokenVerifier verifier;readonly bool backupEnabled;readonly Dictionary<string,StartupCheck> checks=new Dictionary<string,StartupCheck>();readonly ActivityJournal journal;
  string verifiedToken="",verifiedBot="";DateTime verifiedAt;
  string ServerIdentity {get{return Config.Host+":"+Config.SshPort;}}
  public void Record(string category,string status,string bot,string title,string detail="",long duration=0){journal.Add(category,status,bot,title,detail,duration);Notify();}
  string Backup(string bot,string reason,string path,byte[] before,byte[] after){if(!backupEnabled)return "test-backup";string id=vault.Create(ServerIdentity,bot,reason,new[]{new BackupEntry{path=path,bytes=before,after=TextSafety.Hash(after)}});Record("sauvegarde","success",bot,"Sauvegarde vérifiée",reason+" · "+id);return id;}
  public object Backups(string expected){TokenBot(expected);return vault.List(ServerIdentity,expected);}
  async Task<byte[]> ReadRestorable(Api current,string bot,string path){
   if(path!="@variables")return await current.Request("GET",Api.Root(bot)+"/file/"+Api.FilePath(path));
   var source=await current.Get(Api.Root(bot)+"/data");var variables=Json.Map(Json.Get(source,"data"));if(variables.Count==0)variables=Json.Map(Json.Get(source,"variables"));return BackupVault.ValuesBytes(variables.ToDictionary(x=>x.Key,x=>Json.Get(x.Value,"value")));
  }
  public async Task RestoreBackup(string expected,string backupId,bool confirmed){
   TokenBot(expected);if(!confirmed||FileBusy||ActionBusy)throw new Exception("Confirmez la restauration et attendez la fin de l'opération en cours.");
   var current=api;int g=generation,done=0;FileBusy=true;Notify();
   Action guard=()=>{if(g!=generation||Selected!=expected)throw new Exception("La sélection ou la connexion a changé.");};
   string rescue="";
   try{
    var backup=vault.Read(backupId,ServerIdentity,expected);var entries=Json.Array(Json.Get(backup,"files")).ToArray();var originals=new List<BackupEntry>();
    foreach(var entry in entries){guard();string path=Json.Str(entry,"path");byte[] now=await ReadRestorable(current,expected,path);guard();if(TextSafety.Hash(now)!=Json.Str(entry,"after"))throw new Exception("La destination a changé depuis cette modification. Restauration bloquée : "+path);originals.Add(new BackupEntry{path=path,bytes=now,after=Json.Str(entry,"hash")});}
    rescue=vault.Create(ServerIdentity,expected,"Avant restauration de "+backupId,originals);
    foreach(var entry in entries){
     guard();string path=Json.Str(entry,"path");byte[] latest=await ReadRestorable(current,expected,path);guard();if(TextSafety.Hash(latest)!=Json.Str(entry,"after"))throw new Exception("La destination a changé pendant la préparation : "+path);
     byte[] bytes=Convert.FromBase64String(Json.Str(entry,"data"));if(path=="@variables")await current.Request("POST",Api.Root(expected)+"/data",bytes);else await current.PutFile(expected,path,bytes);
     if(TextSafety.Hash(await ReadRestorable(current,expected,path))!=Json.Str(entry,"hash"))throw new Exception("La relecture de l'élément restauré a échoué : "+path);done++;
    }
    botToken=null;verifiedToken="";variableOriginals.Clear();variableBot=null;Record("sauvegarde","success",expected,"Restauration vérifiée",done+" élément(s). Sauvegarde de secours : "+rescue+". Aucun redémarrage effectué.");
   }catch(Exception ex){throw new Exception("Restauration interrompue après "+done+" élément(s) vérifié(s). "+(rescue!=""?"Sauvegarde de secours : "+rescue+". ":"")+ex.Message);}finally{if(g==generation)FileBusy=false;Notify();}
  }
  public async Task<object> VerifyToken(string expected,string ticket,string value){TokenBot(expected);if(botToken==null)throw new Exception("Rechargez la configuration.");string token=string.IsNullOrWhiteSpace(value)?Json.Str(Json.Decode(Json.Encode(botToken.Reveal(ticket))),"value"):value.Trim();var result=await verifier.Verify(token);TokenBot(expected);botToken.Reveal(ticket);verifiedToken=TextSafety.Hash(Encoding.UTF8.GetBytes(token));verifiedBot=expected;verifiedAt=DateTime.UtcNow;return result;}
  async Task PollChecks(Api current,int g){foreach(var pair in checks.Where(x=>x.Value.Active).ToArray()){var check=pair.Value;try{var logs=await current.Get(Api.Root(pair.Key)+"/console?time="+check.Cursor);if(g!=generation)return;long cursor=(long)Json.Num(logs,"epoch");string text=cursor>check.Cursor?TextSafety.ConsoleLogs(logs):"";check.Cursor=Math.Max(cursor,check.Cursor);var bot=Bots.FirstOrDefault(x=>x.Id==pair.Key);check.Observe(text,bot==null?null:bot.Running,DateTime.UtcNow);if(!check.Active)Record("santé",check.Status=="error"?"error":check.Status=="reported"?"success":"warning",pair.Key,"Contrôle après démarrage",check.Detail,(long)(DateTime.UtcNow-check.Began).TotalMilliseconds);}catch(OperationCanceledException){throw;}catch{if(g==generation){check.Status="unavailable";check.Detail="Contrôle indisponible. Vérifiez l'accès API et la console.";Record("santé","warning",pair.Key,"Contrôle indisponible",check.Detail);}}}}
  public Task<object> ExportConsole(string expected,IWin32Window owner){TokenBot(expected);string text=TextSafety.CleanConsole(Logs);using(var picker=new SaveFileDialog{FileName="console-"+expected+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".log",Filter="Journal texte (*.log)|*.log"}){if(picker.ShowDialog(owner)!=DialogResult.OK)return Task.FromResult<object>(null);File.WriteAllText(picker.FileName,text,new UTF8Encoding(false));return Task.FromResult<object>(new{exported=true});}}
  public void ExportActivity(IWin32Window owner){using(var picker=new SaveFileDialog{FileName="dock-activite-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json",Filter="Historique JSON (*.json)|*.json"}){if(picker.ShowDialog(owner)==DialogResult.OK)File.WriteAllText(picker.FileName,Json.Encode(journal.Snapshot()),new UTF8Encoding(false));}}

  public DockController(Settings config):this(config,null){}
  internal DockController(Settings config,Api testApi,BackupVault testVault=null,TokenVerifier testVerifier=null){Config=config;api=testApi;testBackend=testApi!=null;journal=new ActivityJournal(memory:testBackend);vault=testVault??new BackupVault();verifier=testVerifier??new TokenVerifier();backupEnabled=!testBackend||testVault!=null;}
  public bool Connected {get{return testBackend||tunnel!=null&&tunnel.Alive;}}
  public string TestAgent="";
  public string Agent{get{return testBackend?TestAgent:tunnel!=null&&Connected?tunnel.Agent??"":"";}}
  // disdockd : création d'un bot (utilisateur Linux et service systemd isolés), puis sélection.
  public async Task<object> CreateBot(object data){
   Require();if(Agent!="disdockd")throw new Exception(L.T("La création depuis Disdock nécessite l’agent disdockd.","Creating bots from Disdock requires the disdockd agent."));
   if(ActionBusy||FileBusy)throw new Exception(L.T("Une opération est déjà en cours.","An operation is already running."));
   var current=api;int g=generation;ActionBusy=true;Notify();
   try{
    var request=new Dictionary<string,object>{{"name",Json.Str(data,"name").Trim()},{"start",Json.Str(data,"start").Trim()},{"install",Json.Str(data,"install").Trim()}};
    if(Json.Str(data,"template")!="")request["template"]=Json.Str(data,"template");else request["runtime"]=Json.Str(data,"runtime")==""?"custom":Json.Str(data,"runtime");
    var body=Encoding.UTF8.GetBytes(Json.Encode(request));
    var created=Json.Decode(Encoding.UTF8.GetString(await current.Request("POST","/api/servers",body)));string id=Json.Str(created,"id");
    if(g!=generation)throw new Exception(L.T("La connexion a changé.","The connection changed."));
    Record("bot","success",id,L.T("Bot créé","Bot created"),Json.Str(created,"name"));
    await Refresh(true);if(Bots.Any(b=>b.Id==id)){Selected=id;logRevision++;Logs="";epoch=0;}
    return created;
   }finally{if(g==generation)ActionBusy=false;Notify();}
  }
  // disdockd : lien GitHub du bot sélectionné (dépôt, branche, historique ; le jeton n'est jamais renvoyé).
  string RequireAgentBot(){string id=RequireBot();if(Agent!="disdockd")throw new Exception(L.T("Le déploiement GitHub nécessite l’agent disdockd.","GitHub deployment requires the disdockd agent."));return id;}
  public async Task<object> SourceGet(){string id=RequireAgentBot();return await api.Get(Api.Root(id)+"/source");}
  public async Task<object> SourceSave(object data){
   string id=RequireAgentBot();
   var body=Encoding.UTF8.GetBytes(Json.Encode(new Dictionary<string,object>{{"repo",Json.Str(data,"repo")},{"branch",Json.Str(data,"branch")},{"auto",Json.Bool(data,"auto")},{"token",Json.Str(data,"token")},{"clearToken",Json.Bool(data,"clearToken")}}));
   var result=Json.Decode(Encoding.UTF8.GetString(await api.Request("PUT",Api.Root(id)+"/source",body)));
   Record("déploiement","success",id,L.T("Dépôt GitHub lié","GitHub repository linked"),Json.Str(result,"repo")+" · "+Json.Str(result,"branch"));return result;
  }
  public async Task SourceUnlink(){string id=RequireAgentBot();await api.Request("DELETE",Api.Root(id)+"/source");Record("déploiement","success",id,L.T("Dépôt GitHub délié","GitHub repository unlinked"));}
  public async Task SourceDeploy(object data){
   string id=RequireAgentBot();string sha=Json.Str(data,"sha");
   await api.Request("POST",Api.Root(id)+"/deploy",Encoding.UTF8.GetBytes(Json.Encode(new Dictionary<string,object>{{"sha",sha}})));
   Record("déploiement","success",id,sha==""?L.T("Déploiement lancé","Deployment started"):L.T("Retour à la version ","Rollback to version ")+sha.Substring(0,Math.Min(7,sha.Length)));
  }
  // disdockd : modèles de bots du serveur, avec les langages qui y manquent.
  public async Task<object> Templates(){
   Require();if(Agent!="disdockd")throw new Exception(L.T("Les modèles nécessitent l’agent disdockd.","Templates require the disdockd agent."));
   return await api.Get("/api/templates");
  }
  // disdockd : lance la commande d'installation (npm ci, pip install…) sous l'utilisateur du bot.
  public async Task InstallBot(){
   string id=RequireBot();if(Agent!="disdockd")throw new Exception(L.T("Installation disponible avec l’agent disdockd.","Install is available with the disdockd agent."));
   if(ActionBusy||FileBusy)throw new Exception(L.T("Une action est déjà en cours.","An action is already running."));
   var current=api;int g=generation;ActionBusy=true;Notify();
   try{await current.Request("POST",Api.Root(id)+"/install");Note(L.T("Installation lancée : suivez-la dans la console.","Install started: follow it in the console."));Record("bot","success",id,L.T("Installation lancée","Install started"));await Refresh();}
   finally{if(g==generation)ActionBusy=false;Notify();}
  }
  public object Snapshot(){return new {agent=Agent,connected=Connected,connecting=Connecting,apiReady=ApiReady,busy=ActionBusy,fileBusy=FileBusy,fileOperation=new{done=FileDone,total=FileTotal,label=FileLabel},host=Config.Host,error=Error,selected=Selected,logs=Logs,activity=Activity.ToArray(),events=journal.Snapshot(),activityWarning=journal.Warning,bots=Bots.Select(b=>new{id=b.Id,name=b.Name,expectedStopped=manualStops.Contains(b.Id),running=b.Running,installing=b.Installing,memory=b.Memory,cpu=b.Cpu,state=b.State,health=checks.ContainsKey(b.Id)?checks[b.Id].Snapshot():null}).ToArray(),settings=PublicSettings()};}
  public object PublicSettings(){return new{host=Config.Host,user=Config.User,keyPath=Config.KeyPath,sshPort=Config.SshPort,remotePort=Config.RemotePort,clientId=Config.ClientId,hasSecret=!string.IsNullOrEmpty(Config.ClientSecret),autoConnect=Config.AutoConnect,language=Config.Language};}
  public void Notify(){if(!disposed&&Changed!=null)Changed(Snapshot());}
  void Note(string text){Activity.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"  "+text);if(Activity.Count>200)Activity.RemoveAt(Activity.Count-1);}
  public async Task Toggle(){
   if(Connecting||Connected){Disconnect();return;}
   int g=++generation;Connecting=true;Error="";session=new CancellationTokenSource();var token=session.Token;var current=new Tunnel();tunnel=current;Notify();
   try{await current.Start(Config,token);if(g!=generation)return;Connecting=false;Note("Tunnel SSH connecté.");
    if(string.IsNullOrWhiteSpace(Config.ClientId)||string.IsNullOrWhiteSpace(Config.ClientSecret)){Error=L.T("Tunnel connecté — renseignez l’identifiant et le secret de l’agent dans Réglages pour retrouver vos bots.","Tunnel connected — enter the agent id and secret in Settings to see your bots.");Notify();return;}
    api=new Api(current.BaseUrl,Config,token);await Refresh();
   }catch(Exception ex){if(g==generation){Disconnect();Error=ex is OperationCanceledException?"Connexion annulée.":ex.Message;}}
   finally{if(g==generation)Connecting=false;Notify();}
  }
  public void Disconnect(){botToken=null;verifiedToken="";checks.Clear();lastDiscovery=DateTime.MinValue;generation++;Connecting=false;ApiReady=false;ActionBusy=false;FileBusy=false;FileDone=0;FileTotal=0;FileLabel="";Selected="";Bots.Clear();Logs="";epoch=0;edits.Clear();manualStops.Clear();importer=null;variableOriginals.Clear();if(session!=null){session.Cancel();session.Dispose();session=null;}if(api!=null){api.Dispose();api=null;}if(tunnel!=null){tunnel.Dispose();tunnel=null;}Note("Accès déconnecté. Les bots restent sur AWS.");Notify();}
  public async Task Refresh(bool discover=false){
   if(refreshing||Connecting||disposed)return;
   if(tunnel!=null&&!Connected){Disconnect();Error="Le tunnel SSH a été interrompu. Reconnectez Disdock.";Notify();return;}
   if(api==null)return;refreshing=true;int g=generation;var current=api;
   try{bool scan=discover||Bots.Count==0||(DateTime.UtcNow-lastDiscovery).TotalSeconds>=30;var list=scan?await current.Bots():Bots.Select(x=>new Bot{Id=x.Id,Name=x.Name}).ToList();if(scan)lastDiscovery=DateTime.UtcNow;await Task.WhenAll(list.Select(async b=>{try{await current.Status(b);}catch(OperationCanceledException){throw;}catch{b.Running=null;}}));if(g!=generation)return;
    foreach(var bot in list){var before=Bots.FirstOrDefault(x=>x.Id==bot.Id);if(before!=null&&before.Running==true&&bot.Running==false&&!manualStops.Contains(bot.Id)&&!ActionBusy&&(!checks.ContainsKey(bot.Id)||!checks[bot.Id].Active))journal.Add("santé","warning",bot.Id,"Arrêt inattendu observé","Le processus était actif au contrôle précédent.");else if(before!=null&&before.Running==false&&bot.Running==true&&!ActionBusy)journal.Add("santé","success",bot.Id,"Processus actif observé","Cette observation ne prouve pas la connexion Discord.");}if(Error!="")journal.Add("connexion","success","","Accès API rétabli");Bots=list;ApiReady=true;Error="";if(!Bots.Any(b=>b.Id==Selected)){Selected=Bots.Count>0?Bots[0].Id:"";logRevision++;Logs="";epoch=0;}
    if(Selected!="")await ReadLogs(current,Selected,g);await PollChecks(current,g);Notify();
   }catch(Exception ex){if(g==generation){string nextError=ex is OperationCanceledException?"Actualisation annulée.":ex.Message;if(Error!=nextError)journal.Add("connexion","error","","Actualisation impossible",nextError);Error=nextError;foreach(var b in Bots){b.Running=null;b.Memory=null;b.Cpu=null;}Notify();}}
   finally{refreshing=false;}
  }
  async Task ReadLogs(Api current,string id,int g){await consoleLock.WaitAsync(current.Cancel);try{if(g!=generation||id!=Selected)return;int revision=logRevision;var data=await current.Get(Api.Root(id)+"/console?time="+epoch);if(g!=generation||id!=Selected)return;epoch=(long)Json.Num(data,"epoch");if(revision!=logRevision)return;string text=TextSafety.CleanConsole(TextSafety.ConsoleLogs(data));if(text.Length>0){Logs+=text.Replace("\r\n","\n");if(Logs.Length>180000)Logs=Logs.Substring(Logs.Length-120000);}}finally{consoleLock.Release();}}
  public void ClearConsole(string expectedBot){if(Selected==""||Selected!=expectedBot)throw new Exception("Le bot sélectionné a changé. Relancez l'action.");logRevision++;Logs="";Note("Affichage de la console vidé.");Notify();}
  void Require(){if(api==null||!Connected||!ApiReady)throw new Exception(L.T("Connectez Disdock au serveur avant cette action.","Connect Disdock to the server first."));}
  string RequireBot(){Require();if(Selected==""||!Bots.Any(b=>b.Id==Selected))throw new Exception("Sélectionnez un bot.");return Selected;}
  public async Task Select(string id){Require();if(!Bots.Any(b=>b.Id==id))throw new Exception("Bot inaccessible.");if(id!=Selected){Selected=id;logRevision++;Logs="";epoch=0;Notify();}int g=generation;await ReadLogs(api,id,g);Notify();}
  public async Task Action(string action){string id=RequireBot();if(ActionBusy||FileBusy)throw new Exception("Une action est déjà en cours.");if(!new[]{"start","stop","restart"}.Contains(action))throw new Exception("Action inconnue.");int g=generation;var current=api;ActionBusy=true;Notify();try{StartupCheck watch=null;if(action!="stop"){var baseline=await current.Get(Api.Root(id)+"/console?time=0");if(g!=generation)throw new Exception("La connexion a changé.");watch=new StartupCheck{Cursor=(long)Json.Num(baseline,"epoch"),Began=DateTime.UtcNow};}await current.Action(id,action);if(g==generation){if(watch!=null)checks[id]=watch;else checks.Remove(id);if(action=="stop")manualStops.Add(id);else manualStops.Remove(id);Note(Bots.First(b=>b.Id==id).Name+" : "+action+" demandé.");await Refresh();}}finally{if(g==generation)ActionBusy=false;Notify();}}
  public async Task Command(string text){string id=RequireBot();if(string.IsNullOrWhiteSpace(text)||text.Length>4000)throw new Exception("Commande vide ou trop longue.");var current=api;int g=generation;await current.Request("POST",Api.Root(id)+"/console",Encoding.UTF8.GetBytes(text),"text/plain");Note("Commande envoyée à la console du bot.");await ReadLogs(current,id,g);Notify();foreach(int delay in new[]{200,600}){await Task.Delay(delay,current.Cancel);if(g!=generation||id!=Selected)return;await ReadLogs(current,id,g);Notify();}}
  public void OpenPanel(){if(!Connected)throw new Exception("Connectez d’abord le tunnel SSH.");Process.Start(new ProcessStartInfo(tunnel.BaseUrl+"/"){UseShellExecute=true});}
  public async Task<object> Files(string dir){string id=RequireBot();int g=generation;dir=(dir??"").Replace('\\','/').Trim('/');var data=await api.Get(Api.Root(id)+"/file/"+Api.FilePath(dir));if(g!=generation||id!=Selected)throw new Exception("Le bot sélectionné a changé.");return new{folder=dir,items=Json.Array(data is object[]?data:Json.Get(data,"files")).OrderBy(x=>Json.Bool(x,"isFile")).ThenBy(x=>Json.Str(x,"name")).Select(x=>new{name=Json.Str(x,"name"),isFile=Json.Bool(x,"isFile"),size=Json.Num(x,"size")}).ToArray()};}
  public async Task<object> OpenFile(string path,bool create){string id=RequireBot();Api.FilePath(path);if(string.IsNullOrWhiteSpace(path))throw new Exception("Nom de fichier vide.");int g=generation;if(create){var existing=await new FileExplorer(api,id,()=>{if(g!=generation||id!=Selected)throw new Exception("Le bot sélectionné a changé.");}).List(FileExplorer.Parent(path));if(existing.Any(x=>x.Path==path))throw new Exception("Un élément existe déjà à cet emplacement dans ce bot. Ouvrez-le pour le modifier.");}byte[] bytes=create?new byte[0]:await api.Request("GET",Api.Root(id)+"/file/"+Api.FilePath(path));string text=TextSafety.Utf8(bytes);if(g!=generation||id!=Selected)throw new Exception("La connexion ou le bot a changé.");string ticket=Guid.NewGuid().ToString("N");edits.Clear();edits[ticket]=new EditTicket{Bot=id,Path=path,Hash=TextSafety.Hash(bytes),Generation=g,New=create};return new{ticket=ticket,path=path,text=text,botName=Bots.First(b=>b.Id==id).Name};}
  public async Task SaveFile(string ticket,string value,IWin32Window owner){Require();if(FileBusy||ActionBusy)throw new Exception("Attendez la fin de l’opération en cours.");int busyGeneration=generation;FileBusy=true;Notify();try{EditTicket edit;if(!edits.TryGetValue(ticket,out edit)||edit.Generation!=generation||edit.Bot!=Selected)throw new Exception("Rouvrez ce fichier : la session a changé.");if(value==null||Encoding.UTF8.GetByteCount(value)>2*1024*1024)throw new Exception("Fichier limité à 2 Mo.");byte[] previous=null;if(!edit.New){byte[] latest=await api.Request("GET",Api.Root(edit.Bot)+"/file/"+Api.FilePath(edit.Path));previous=latest;if(TextSafety.Hash(latest)!=edit.Hash)throw new Exception("Le fichier a changé sur le serveur. Rouvrez-le pour préserver les modifications.");}else{var listing=await new FileExplorer(api,edit.Bot,()=>{if(edit.Generation!=generation||edit.Bot!=Selected)throw new Exception("Le bot sélectionné a changé.");}).List(FileExplorer.Parent(edit.Path));if(listing.Any(x=>x.Path==edit.Path))throw new Exception("Un élément a été créé à cet emplacement. Rouvrez-le avant de modifier son contenu.");}byte[] data=Encoding.UTF8.GetBytes(value);if(edit.Generation!=generation||edit.Bot!=Selected)throw new Exception("La connexion ou le bot a changé.");if(previous!=null)Backup(edit.Bot,"Avant enregistrement",edit.Path,previous,data);if(edit.Generation!=generation||edit.Bot!=Selected)throw new Exception("La connexion ou le bot a changé.");await api.PutFile(edit.Bot,edit.Path,data);if(TextSafety.Hash(await api.Request("GET",Api.Root(edit.Bot)+"/file/"+Api.FilePath(edit.Path)))!=TextSafety.Hash(data))throw new Exception("La relecture du fichier enregistré a échoué.");edit.Hash=TextSafety.Hash(data);edit.New=false;Note("Fichier enregistré sur le serveur.");Record("fichiers","success",edit.Bot,"Fichier relu et vérifié",edit.Path);Notify();}finally{if(busyGeneration==generation)FileBusy=false;Notify();}}
  public async Task<object> Import(string dir,IWin32Window owner){string id=RequireBot();if(FileBusy||ActionBusy)throw new Exception("Une opération sur les fichiers est en cours.");var current=api;int g=generation;importer=null;FileBusy=true;Notify();try{using(var picker=new OpenFileDialog{Multiselect=true,Title="Importer dans "+Bots.First(b=>b.Id==id).Name+" : /"+FileExplorer.Normalize(dir)}){if(picker.ShowDialog(owner)!=DialogResult.OK)return null;var plan=new FileImporter(current,id,ServerIdentity,Bots.First(b=>b.Id==id).Name,()=>{if(g!=generation||id!=Selected)throw new Exception("La connexion ou le bot a changé. Relancez l'import.");},testBackend);var result=await plan.Prepare(dir,picker.FileNames);importer=plan;return result;}}finally{if(g==generation){FileBusy=false;Notify();}}}
  public void CancelImport(){importer=null;}
  public async Task<object> ApplyImport(string ticket,object choices,string expectedBot){string id=RequireBot();if(id!=expectedBot||importer==null)throw new Exception("Le bot ou la préparation a changé. Relancez l'import.");if(FileBusy||ActionBusy)throw new Exception("Une opération sur les fichiers est en cours.");int g=generation;var plan=importer;FileBusy=true;Notify();try{var result=await plan.Apply(ticket,choices);importer=null;Note("Import vérifié dans "+Bots.First(b=>b.Id==id).Name+".");var outcome=Json.Decode(Json.Encode(result));Record("fichiers","success",id,"Import relu et vérifié",Json.Num(outcome,"imported")+" importé(s), "+Json.Num(outcome,"skipped")+" ignoré(s), "+Json.Num(outcome,"renamed")+" conservé(s) sous un autre nom. Sauvegarde : "+Json.Str(outcome,"backup"));return result;}finally{if(g==generation){FileBusy=false;Notify();}}}
  public async Task Download(string path,IWin32Window owner){string id=RequireBot();Api.FilePath(path);var current=api;using(var picker=new SaveFileDialog{FileName=Path.GetFileName(path),Title=L.T("Télécharger depuis le serveur","Download from the server")}){if(picker.ShowDialog(owner)!=DialogResult.OK)return;byte[] bytes=await current.Request("GET",Api.Root(id)+"/file/"+Api.FilePath(path));File.WriteAllBytes(picker.FileName,bytes);Note("Téléchargement terminé.");Notify();}}
  public async Task FileOperation(string operation,IEnumerable<string> paths,string destination,string name,string expectedBot,bool confirmed){
   string id=RequireBot();if(id!=expectedBot)throw new Exception("Le bot sélectionné a changé. Relancez l’action.");if(FileBusy||ActionBusy)throw new Exception("Une opération sur les fichiers est déjà en cours.");
   if(!new[]{"mkdir","copy","move","rename","delete"}.Contains(operation))throw new Exception("Opération inconnue.");
   if((operation=="delete"||operation=="move"||operation=="rename")&&!confirmed)throw new Exception("Confirmation requise.");
   int g=generation;FileBusy=true;FileDone=0;FileTotal=0;FileLabel=operation;Notify();
   var explorer=new FileExplorer(api,id,()=>{if(g!=generation||Selected!=id)throw new Exception("La connexion ou le bot a changé. Opération interrompue.");},(done,total,label)=>{FileDone=done;FileTotal=total;FileLabel=label;Notify();});
   try{if(operation=="mkdir")await explorer.MakeDirectory(FileExplorer.Join(FileExplorer.Normalize(destination),FileExplorer.Name(name)));
    else if(operation=="delete")await explorer.Delete(paths);
    else if(operation=="rename"){var selectedPaths=FileExplorer.Roots(paths);if(selectedPaths.Count!=1)throw new Exception("Sélectionnez un seul élément.");await explorer.Transfer(selectedPaths,FileExplorer.Parent(selectedPaths[0]),true,FileExplorer.Name(name));}
    else await explorer.Transfer(paths,destination,operation=="move");
    Note("Fichiers : opération "+operation+" terminée.");
   }finally{if(g==generation){FileBusy=false;Notify();}}
  }
  void TokenBot(string expected){if(RequireBot()!=expected)throw new Exception("Le bot sélectionné a changé. Rechargez sa configuration.");}
  public async Task<object> TokenLoad(string expected){TokenBot(expected);var current=api;int g=generation;var store=new BotTokenStore(current,expected,()=>{if(g!=generation)throw new Exception("La connexion a changé.");TokenBot(expected);},(path,before,after)=>Backup(expected,"Avant modification du token",path,before,after));var result=await store.Load();TokenBot(expected);botToken=store;return result;}
  public object TokenReveal(string expected,string ticket){TokenBot(expected);if(botToken==null)throw new Exception("Rechargez la configuration.");return botToken.Reveal(ticket);}
  public async Task TokenSave(string expected,string ticket,string value){TokenBot(expected);if(verifiedBot!=expected||verifiedToken!=TextSafety.Hash(Encoding.UTF8.GetBytes((value??"").Trim()))||(DateTime.UtcNow-verifiedAt).TotalMinutes>2)throw new Exception("Vérifiez ce token avec Discord avant de l’enregistrer.");if(botToken==null||FileBusy||ActionBusy)throw new Exception("Rechargez la configuration ou attendez la fin de l'opération.");int g=generation;FileBusy=true;Notify();try{await botToken.Save(ticket,value);Note("Token du bot enregistré. Redémarrage nécessaire pour l'appliquer.");}finally{if(g==generation)FileBusy=false;Notify();}}
  public async Task<object> Variables(){string id=RequireBot();int g=generation;var data=await api.Get(Api.Root(id)+"/data");if(g!=generation||id!=Selected)throw new Exception("La sélection a changé.");var entries=Json.Map(Json.Get(data,"data"));if(entries.Count==0)entries=Json.Map(Json.Get(data,"variables"));variableOriginals.Clear();variableBot=id;variableGeneration=g;var fields=new List<object>();foreach(var entry in entries){object v=entry.Value;if(Json.Get(v,"userEditable") is bool&&!Json.Bool(v,"userEditable"))continue;object value=Json.Get(v,"value");bool secret=Json.Str(v,"type")=="password"||System.Text.RegularExpressions.Regex.IsMatch(entry.Key,"token|secret|password|key",System.Text.RegularExpressions.RegexOptions.IgnoreCase);variableOriginals[entry.Key]=value;if(System.Text.RegularExpressions.Regex.IsMatch(entry.Key,"^(DISCORD_TOKEN|BOT_TOKEN|TOKEN)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))continue;fields.Add(new{key=entry.Key,label=Json.Str(v,"display")==""?entry.Key:Json.Str(v,"display"),secret=secret,kind=value is bool?"bool":value is int||value is long||value is double||value is decimal?"number":"text",value=secret?null:value});}return new{fields=fields};}
  public async Task SaveVariables(object values){Require();if(FileBusy||ActionBusy)throw new Exception("Attendez la fin de l’opération en cours.");int busyGeneration=generation;FileBusy=true;Notify();try{if(variableBot==null||variableGeneration!=generation||variableBot!=Selected)throw new Exception("Rouvrez les variables.");var result=new Dictionary<string,object>();foreach(var field in Json.Map(values)){if(System.Text.RegularExpressions.Regex.IsMatch(field.Key,"^(DISCORD_TOKEN|BOT_TOKEN|TOKEN)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))throw new Exception("Modifiez le token depuis son champ dédié et sa vérification Discord.");if(!variableOriginals.ContainsKey(field.Key))throw new Exception("Variable inconnue.");object original=variableOriginals[field.Key];if(original is bool){if(!(field.Value is bool))throw new Exception("Valeur booléenne attendue.");result[field.Key]=field.Value;}else if(original is int||original is long||original is decimal||original is double){decimal number;if(!decimal.TryParse(Convert.ToString(field.Value,CultureInfo.InvariantCulture),NumberStyles.Any,CultureInfo.InvariantCulture,out number))throw new Exception("Nombre invalide : "+field.Key);result[field.Key]=number;}else result[field.Key]=Convert.ToString(field.Value)??"";}foreach(var field in variableOriginals)if(!result.ContainsKey(field.Key))result[field.Key]=field.Value;byte[] next=BackupVault.ValuesBytes(result);var source=await api.Get(Api.Root(variableBot)+"/data");var live=Json.Map(Json.Get(source,"data"));if(live.Count==0)live=Json.Map(Json.Get(source,"variables"));var liveOriginal=live.ToDictionary(x=>x.Key,x=>Json.Get(x.Value,"value"));if(variableGeneration!=generation||variableBot!=Selected||variableOriginals.Any(x=>!liveOriginal.ContainsKey(x.Key)||Json.Encode(liveOriginal[x.Key])!=Json.Encode(x.Value)))throw new Exception("Les variables ou la sélection ont changé. Rouvrez la configuration.");foreach(var x in liveOriginal)if(!result.ContainsKey(x.Key))result[x.Key]=x.Value;next=BackupVault.ValuesBytes(result);Backup(variableBot,"Avant modification des variables","@variables",BackupVault.ValuesBytes(liveOriginal),next);await api.Request("POST",Api.Root(variableBot)+"/data",next);var saved=await api.Get(Api.Root(variableBot)+"/data");var savedValues=Json.Map(Json.Get(saved,"data"));if(savedValues.Count==0)savedValues=Json.Map(Json.Get(saved,"variables"));if(!BackupVault.ValuesBytes(savedValues.ToDictionary(x=>x.Key,x=>Json.Get(x.Value,"value"))).SequenceEqual(next))throw new Exception("La relecture des variables enregistrées a échoué. La sauvegarde est conservée.");Note("Variables de lancement enregistrées.");Notify();}finally{if(busyGeneration==generation)FileBusy=false;Notify();}}
  public void SaveSettings(object values){var next=Config.Clone();next.Host=Json.Str(values,"host");next.User=Json.Str(values,"user");next.KeyPath=Json.Str(values,"keyPath");next.SshPort=(int)Json.Num(values,"sshPort");next.RemotePort=(int)Json.Num(values,"remotePort");next.ClientId=Json.Str(values,"clientId").Trim();string secret=Json.Str(values,"secret");if(Json.Bool(values,"clearSecret"))next.ClientSecret="";else if(secret!="")next.ClientSecret=secret.Trim();next.AutoConnect=Json.Bool(values,"autoConnect");next.Validate();next.Save();Disconnect();Config=next;Error="";Note("Réglages enregistrés. Reconnectez Disdock.");Notify();}
  public void MarkGuideDone(){var next=Config.Clone();next.GuideDone=true;next.Save();Config=next;Notify();}
  public void SaveLanguage(string lang){var next=Config.Clone();next.Language=lang=="fr"||lang=="en"?lang:"";next.Save();Config=next;Notify();}
  public void Dispose(){if(disposed)return;Disconnect();verifier.Dispose();disposed=true;}
 }
}
