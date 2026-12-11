using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DockApp {
 public static class Json {
  public static string Encode(object value) { return new JavaScriptSerializer { MaxJsonLength=8*1024*1024 }.Serialize(value); }
  public static object Decode(string value) { return new JavaScriptSerializer { MaxJsonLength=8*1024*1024 }.DeserializeObject(value); }
  public static Dictionary<string,object> Map(object value) { return value as Dictionary<string,object> ?? new Dictionary<string,object>(); }
  public static object Get(object value,string key) { object x; return Map(value).TryGetValue(key,out x)?x:null; }
  public static string Str(object value,string key) { return Convert.ToString(Get(value,key),CultureInfo.InvariantCulture)??""; }
  public static double Num(object value,string key) { double n; return double.TryParse(Str(value,key),NumberStyles.Any,CultureInfo.InvariantCulture,out n)?n:0; }
  public static bool Bool(object value,string key) { return Get(value,key) is bool && (bool)Get(value,key); }
  public static IEnumerable<object> Array(object value) { return (value as IEnumerable<object>)??new object[0]; }
 }
 public sealed class Settings {
  public string Host="127.0.0.1";
  public string User="ubuntu";
  public int SshPort=22;
  public int RemotePort=7745; // disdockd (PufferPanel écoute en général sur 8080)
  public string KeyPath="";
  public string ClientId="";
  public string ClientSecret="";
  public bool AutoConnect=false;
  public string Language=""; // fr | en ; vide = langue de Windows
  public bool GuideDone=false; // guide d'installation terminé ou passé
  public string Mode="ssh"; // ssh : serveur Linux par tunnel SSH ; wsl : machine WSL2 de ce PC
  public string WslDistro="Disdock";
  public bool IsWsl(){return Mode=="wsl";}
  public string Display(){return IsWsl()?L.T("Ce PC · WSL","This PC · WSL"):Host;}
  public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Disdock"); } }
  public static string ConfigPath { get { return Path.Combine(Folder,"settings.dat"); } }
  public static string LoadWarning="";
  public static Settings Load() {
   if(!File.Exists(ConfigPath)) return new Settings();
   try { return new JavaScriptSerializer().Deserialize<Settings>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(ConfigPath),null,DataProtectionScope.CurrentUser)))??new Settings(); }
   catch { LoadWarning=L.T("Les réglages sauvegardés ne peuvent pas être lus. Renseignez-les à nouveau.","The saved settings cannot be read. Enter them again."); return new Settings(); }
  }
  public void Save() {
   Directory.CreateDirectory(Folder);
   byte[] bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Encode(this)),null,DataProtectionScope.CurrentUser);
   string temp=ConfigPath+"."+Guid.NewGuid().ToString("N")+".tmp";
   try { File.WriteAllBytes(temp,bytes); if(File.Exists(ConfigPath)) File.Replace(temp,ConfigPath,null); else File.Move(temp,ConfigPath); }
   finally { if(File.Exists(temp)) File.Delete(temp); }
  }
  public Settings Clone() { return new JavaScriptSerializer().Deserialize<Settings>(Json.Encode(this)); }
  public void Validate() {
   Host=(Host??"").Trim(); User=(User??"").Trim(); KeyPath=(KeyPath??"").Trim();
   if(Mode!="wsl")Mode="ssh";
   if(IsWsl()){
    if(!WslHost.ValidName(WslDistro))throw new Exception(L.T("Nom de distribution WSL invalide.","Invalid WSL distribution name."));
    if(RemotePort<1||RemotePort>65535)throw new Exception(L.T("Les ports doivent être compris entre 1 et 65535.","Ports must be between 1 and 65535."));
    return;
   }
   if(Host.Length>253 || !Regex.IsMatch(Host,@"^[a-zA-Z0-9][a-zA-Z0-9.\-]*$")) throw new Exception(L.T("Adresse du serveur invalide. Utilisez une IPv4 ou un nom DNS, sans http://.","Invalid server address. Use an IPv4 address or a DNS name, without http://."));
   if(!Regex.IsMatch(User,@"^[a-zA-Z_][a-zA-Z0-9_\-]{0,63}$")) throw new Exception(L.T("Utilisateur SSH invalide.","Invalid SSH user."));
   if(SshPort<1||SshPort>65535||RemotePort<1||RemotePort>65535) throw new Exception(L.T("Les ports doivent être compris entre 1 et 65535.","Ports must be between 1 and 65535."));
   if(KeyPath.IndexOf('"')>=0 || KeyPath.IndexOf('\n')>=0 || !Path.IsPathRooted(KeyPath) || !File.Exists(KeyPath)) throw new Exception(L.T("La clé .pem est introuvable. Sélectionnez son fichier dans Réglages.","The .pem key cannot be found. Select its file in Settings."));
  }
 }
 public sealed class Tunnel : IDisposable {
  Process process; IntPtr job=IntPtr.Zero; StringBuilder errors=new StringBuilder();
  public int Port {get; private set;}
  public string Agent {get; private set;} // "disdockd" ou "pufferpanel"
  bool local; // machine WSL de ce PC : pas de processus SSH, l'agent répond sur localhost
  public bool Alive {get { if(local)return true; try {return process!=null&&!process.HasExited;}catch{return false;} }}
  public string BaseUrl {get {return "http://127.0.0.1:"+Port;}}
  public static string Quote(string s) { return "\""+s.Replace("\"","\\\"")+"\""; }
  public static string Arguments(Settings s,int localPort) {
   s.Validate();
   return "-F NUL -N -T -p "+s.SshPort+" -i "+Quote(s.KeyPath)+
    " -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o ExitOnForwardFailure=yes -o ConnectTimeout=15 -o ServerAliveInterval=15 -o ServerAliveCountMax=3"+
    " -L 127.0.0.1:"+localPort+":127.0.0.1:"+s.RemotePort+" "+s.User+"@"+s.Host;
  }
  public async Task Start(Settings s,CancellationToken cancel) {
   s.Validate();
   if(s.IsWsl()){
    local=true;Port=s.RemotePort;
    await WslHost.Wake(s.WslDistro,cancel);
    await Probe(cancel,true);
    if(Agent!="disdockd")throw new Exception(L.T("Un autre programme que disdockd répond sur le port ","A program other than disdockd answers on port ")+Port+L.T(" de ce PC. Fermez-le ou changez le port de l’agent."," of this PC. Close it or change the agent port."));
    return;
   }
   string ssh=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","OpenSSH","ssh.exe");
   if(!File.Exists(ssh)) throw new Exception(L.T("Le client OpenSSH Windows est absent. Installez « Client OpenSSH » dans les fonctionnalités facultatives Windows.","The Windows OpenSSH client is missing. Install “OpenSSH Client” in Windows optional features."));
   var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); Port=((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
   var info=new ProcessStartInfo(ssh,Arguments(s,Port)) { UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardError=true,RedirectStandardOutput=true,RedirectStandardInput=true };
   process=new Process {StartInfo=info};
   process.ErrorDataReceived+=(o,e)=>{ if(e.Data!=null) lock(errors) {if(errors.Length<12000) errors.AppendLine(e.Data);} };
   try {
    job=Native.CreateKillJob();
    process.Start();
    if(!Native.AssignProcessToJobObject(job,process.Handle)) throw new Exception(L.T("Windows n’a pas pu superviser le tunnel SSH. Relancez Disdock hors d’un environnement restreint.","Windows could not supervise the SSH tunnel. Start Disdock outside a restricted environment."));
    process.BeginErrorReadLine(); process.BeginOutputReadLine();
    await Probe(cancel,false);
   } catch { Dispose(); throw; }
  }
  // Attend que l'agent réponde (le tunnel SSH ou la machine WSL peut mettre quelques secondes à s'ouvrir).
  async Task Probe(CancellationToken cancel,bool wsl) {
   {
    using(var probe=new HttpClient(new HttpClientHandler {UseProxy=false,AllowAutoRedirect=false}) {Timeout=TimeSpan.FromSeconds(2)}) {
     for(int i=0;i<50;i++) {
      cancel.ThrowIfCancellationRequested();
      if(!Alive) {process.WaitForExit(); throw new Exception(FriendlyError());}      try {
       using(var response=await probe.GetAsync(BaseUrl+"/",cancel)) {
        if((int)response.StatusCode>=200&&(int)response.StatusCode<400){string body=response.Content==null?"":await response.Content.ReadAsStringAsync();Agent=body.Contains("\"name\":\"disdockd\"")?"disdockd":"pufferpanel";return;}
        throw new InvalidOperationException(L.T("Le tunnel répond, mais l’agent du serveur renvoie HTTP ","The tunnel answers, but the server agent returns HTTP ")+(int)response.StatusCode+".");
       }
      }catch(HttpRequestException){} catch(TaskCanceledException){cancel.ThrowIfCancellationRequested();}
      await Task.Delay(350,cancel);
     }
    }
    if(wsl)throw new Exception(L.T("La machine WSL est démarrée, mais l’agent ne répond pas sur localhost:","The WSL machine is running, but the agent does not answer on localhost:")+Port+L.T(". Vérifiez le service dans Terminal (systemctl status disdockd) et que localhostForwarding n’est pas désactivé dans votre fichier .wslconfig.",". Check the service in Terminal (systemctl status disdockd) and that localhostForwarding is not turned off in your .wslconfig file."));
    throw new Exception(L.T("Le tunnel est ouvert, mais l’agent ne répond pas. Vérifiez le service (systemctl status disdockd) et le port distant dans Réglages.","The tunnel is open, but the agent does not answer. Check the service (systemctl status disdockd) and the remote port in Settings."));
   }
  }
  string FriendlyError() {
   string e;lock(errors)e=errors.ToString();
   return FriendlySshError(e);
  }
  internal static string FriendlySshError(string e) {
   if(e.IndexOf("connect to host",StringComparison.OrdinalIgnoreCase)>=0&&e.IndexOf("Permission denied",StringComparison.OrdinalIgnoreCase)>=0)return L.T("Windows ou l’environnement d’exécution bloque la connexion sortante SSH au serveur. Vérifiez les autorisations réseau et la règle SSH AWS. La clé n’a pas encore été authentifiée.\n\n","Windows or the runtime environment blocks the outgoing SSH connection to the server. Check network permissions and the SSH rule of the server. The key was not authenticated yet.\n\n")+e;
   if(e.IndexOf("Host key verification failed",StringComparison.OrdinalIgnoreCase)>=0 || e.Contains("REMOTE HOST IDENTIFICATION")) return L.T("L’identité SSH du serveur n’est pas reconnue ou a changé. Vérifiez-la par une connexion SSH manuelle ou le guide d’installation. Disdock ne contourne pas cette vérification.","The server SSH identity is unknown or changed. Check it with a manual SSH connection or the setup guide. Disdock does not bypass this check.");
   if(e.Contains("Permission denied")||e.Contains("bad permissions")||e.Contains("UNPROTECTED")) return L.T("SSH refuse la clé. Vérifiez son chemin, ses permissions Windows et l’utilisateur SSH.\n\n","SSH refuses the key. Check its path, its Windows permissions and the SSH user.\n\n")+e;
   return L.T("Connexion SSH impossible. Vérifiez l’IP, le serveur allumé et la règle SSH « Mon adresse IP » dans AWS.\n\n","SSH connection failed. Check the IP, that the server is on, and the SSH rule “My IP” of its security group.\n\n")+e;
  }
  public void Dispose() {
   if(job!=IntPtr.Zero) {Native.CloseHandle(job);job=IntPtr.Zero;}
   if(process!=null) {try {if(!process.HasExited)process.Kill();}catch{} process.Dispose();process=null;}
  }
 }
 static class Native {
  [StructLayout(LayoutKind.Sequential)] struct Basic { public long a,b;public uint LimitFlags; public UIntPtr c,d; public uint e;public UIntPtr f;public uint g,h; }
  [StructLayout(LayoutKind.Sequential)] struct IO {public ulong a,b,c,d,e,f;}
  [StructLayout(LayoutKind.Sequential)] struct Extended {public Basic Basic;public IO Io;public UIntPtr a,b,c,d;}
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attr,string name);
  [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job,int cls,IntPtr info,uint length);
  [DllImport("kernel32.dll")] internal static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
  [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
  internal static IntPtr CreateKillJob() {
   var handle=CreateJobObject(IntPtr.Zero,null);if(handle==IntPtr.Zero)throw new Exception(L.T("Impossible de créer le superviseur SSH.","Cannot create the SSH supervisor."));
   var ext=new Extended();ext.Basic.LimitFlags=0x2000;int n=Marshal.SizeOf(ext);IntPtr ptr=Marshal.AllocHGlobal(n);
   try {Marshal.StructureToPtr(ext,ptr,false);if(!SetInformationJobObject(handle,9,ptr,(uint)n)){CloseHandle(handle);throw new Exception(L.T("Impossible de protéger la fermeture du tunnel.","Cannot protect the tunnel shutdown."));}return handle;}finally{Marshal.FreeHGlobal(ptr);}
  }
 }
 public sealed class Bot {
  public string Id,Name; public bool? Running; public bool Installing;public double? Memory,Cpu;
  public string State {get {return Installing?L.T("Installation","Installing"):(!Running.HasValue?L.T("Inconnu","Unknown"):(Running.Value?L.T("En cours","Running"):L.T("Arrêté","Stopped")));}}
 }
 public sealed class Api : IDisposable {
  readonly HttpClient http; readonly Settings settings; readonly SemaphoreSlim authLock=new SemaphoreSlim(1,1);string token="";DateTime expiry=DateTime.MinValue;
  public CancellationToken Cancel;
  public Api(string baseUrl,Settings s,CancellationToken cancel,HttpMessageHandler handler=null) {
   settings=s.Clone();Cancel=cancel;
   http=new HttpClient(handler??new HttpClientHandler {UseProxy=false,AllowAutoRedirect=false}) {BaseAddress=new Uri(baseUrl),Timeout=TimeSpan.FromSeconds(20),MaxResponseContentBufferSize=24*1024*1024};
  }
  async Task Authenticate(bool force) {
   await authLock.WaitAsync(Cancel);
   try {
    if(!force&&token!=""&&DateTime.UtcNow<expiry)return;
    if(string.IsNullOrWhiteSpace(settings.ClientId)||string.IsNullOrWhiteSpace(settings.ClientSecret)) throw new Exception(L.T("Ajoutez l’identifiant et le secret de l’agent dans Réglages (affichés par l’installation de disdockd). Ce ne sont ni vos identifiants AWS ni le token Discord.","Add the agent id and secret in Settings (printed when disdockd is installed). They are neither your AWS credentials nor the Discord token."));
    using(var req=new HttpRequestMessage(HttpMethod.Post,"/oauth2/token")) {
     req.Content=new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type","client_credentials"},{"client_id",settings.ClientId},{"client_secret",settings.ClientSecret}});
     using(var response=await http.SendAsync(req,Cancel)) {if(!response.IsSuccessStatusCode)throw new Exception(L.T("Authentification refusée par l’agent (HTTP ","Authentication refused by the agent (HTTP ")+(int)response.StatusCode+L.T("). Vérifiez l’identifiant et le secret dans Réglages.","). Check the id and secret in Settings."));
      var data=Json.Decode(await response.Content.ReadAsStringAsync());token=Json.Str(data,"access_token");if(token=="")throw new Exception(L.T("L’agent n’a pas renvoyé de jeton d’accès.","The agent returned no access token."));
      expiry=DateTime.UtcNow.AddSeconds(Math.Max(5,Json.Num(data,"expires_in")-30));
     }
    }
   } finally {authLock.Release();}
  }
  public async Task<byte[]> Request(string method,string path,byte[] body=null,string contentType="application/json") {
   await Authenticate(false);
   for(int attempt=0;attempt<2;attempt++) {
    using(var req=new HttpRequestMessage(new HttpMethod(method),path)) {
     req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
     if(body!=null){req.Content=new ByteArrayContent(body);req.Content.Headers.ContentType=new MediaTypeHeaderValue(contentType);}
     using(var response=await http.SendAsync(req,Cancel)) {
      if(response.StatusCode==HttpStatusCode.Unauthorized&&attempt==0){await Authenticate(true);continue;}
      if(!response.IsSuccessStatusCode) {
       int code=(int)response.StatusCode;
       // Never echo request contents or arbitrary response text (could include tokens).
       throw new Exception(code==403?L.T("L’agent refuse cette opération : droits insuffisants (403).","The agent refuses this operation: insufficient rights (403)."):code==404?L.T("Ressource introuvable sur le serveur (404).","Not found on the server (404)."):code==409?L.T("Une autre opération est en cours pour ce bot (409). Réessayez dans un instant.","Another operation is running for this bot (409). Try again in a moment."):code==501?L.T("Cette opération n’est pas prise en charge par l’agent du serveur (501).","The server agent does not support this operation (501)."):code==400?L.T("Requête refusée par l’agent (400) : vérifiez les valeurs saisies.","Request refused by the agent (400): check the values you entered."):L.T("L’agent a renvoyé HTTP ","The agent returned HTTP ")+code+L.T(". Détails : journalctl -u disdockd sur le serveur.",". Details: journalctl -u disdockd on the server."));
      }
      return response.Content==null?new byte[0]:await response.Content.ReadAsByteArrayAsync();
     }
    }
   }
   throw new Exception(L.T("La session API a expiré.","The API session expired."));
  }
  public async Task<object> Get(string path) {return Json.Decode(Encoding.UTF8.GetString(await Request("GET",path)));}
  public static string Root(string id) {return "/api/servers/"+Uri.EscapeDataString(id);}
  public static string FilePath(string path) {
   path=(path??"").Replace('\\','/').Trim('/');
   if(path.Split('/').Any(x=>x==".."||x=="."||x.IndexOf('\0')>=0||x.IndexOf(':')>=0))throw new Exception(L.T("Chemin de fichier invalide.","Invalid file path."));
   return string.Join("/",path.Split('/').Select(Uri.EscapeDataString));
  }
  public async Task<List<Bot>> Bots() {
   var result=new List<Bot>();int page=1;
   while(true) {
    var data=await Get("/api/servers?limit=100&page="+page);var entries=Json.Array(Json.Get(data,"servers")).ToList();
    foreach(var x in entries) {string id=Json.Str(x,"id");if(id=="")id=Json.Str(x,"identifier");if(id!="")result.Add(new Bot {Id=id,Name=Json.Str(x,"name")});}
    var paging=Json.Get(Json.Get(data,"metadata"),"paging");double total=Json.Num(paging,"total");
    if(entries.Count==0||result.Count>=total||page>=100)break;page++;
   }
   return result;
  }
  public async Task Status(Bot b) {
   b.Running=null;b.Memory=null;b.Cpu=null;b.Installing=false;
   var s=await Get(Root(b.Id)+"/status");b.Installing=Json.Bool(s,"installing");b.Running=Json.Bool(s,"running");
   try {var v=await Get(Root(b.Id)+"/stats");if(Json.Get(v,"memory")!=null)b.Memory=Json.Num(v,"memory");if(Json.Get(v,"cpu")!=null)b.Cpu=Json.Num(v,"cpu");}catch(OperationCanceledException){throw;}catch{}
  }
  public async Task Action(string id,string action) {
   if(!new[]{"start","stop","restart"}.Contains(action))throw new ArgumentException("Action invalide");await Request("POST",Root(id)+"/"+action);
  }
  public async Task PutFile(string id,string path,byte[] data) {await Request("PUT",Root(id)+"/file/"+FilePath(path),data,"application/octet-stream");}
  public void Dispose(){http.Dispose();}
 }
 public static class TextSafety {
  public static string CleanConsole(string text) {
   text=Regex.Replace(text??"",@"\x1B\[[0-?]*[ -/]*[@-~]","");
   text=Regex.Replace(text,@"[A-Za-z0-9_\-]{20,}\.[A-Za-z0-9_\-]{6,}\.[A-Za-z0-9_\-]{20,}","[jeton masqué]");
   return Regex.Replace(text,@"(?im)((?:token|secret|password|authorization)\s*[:=]\s*)[^\r\n]+","$1[masqué]");
  }
  public static string Utf8(byte[] bytes) {if(bytes.Length>2*1024*1024||bytes.Contains((byte)0))throw new Exception(L.T("Éditeur limité aux fichiers texte UTF-8 de 2 Mo. Utilisez Télécharger pour les autres fichiers.","The editor is limited to UTF-8 text files of 2 MB. Use Download for other files."));return new UTF8Encoding(false,true).GetString(bytes);}
  public static string ConsoleLogs(object data) {
   object raw=Json.Get(data,"logs");
   if(raw==null)return "";
   if(raw is string){try{return Encoding.UTF8.GetString(Convert.FromBase64String((string)raw));}catch(FormatException){throw new Exception(L.T("Format des logs PufferPanel inattendu.","Unexpected PufferPanel log format."));}}
   return string.Join("\n",Json.Array(raw).Select(x=>Convert.ToString(x)));
  }
  public static string Hash(byte[] b){using(var h=SHA256.Create())return Convert.ToBase64String(h.ComputeHash(b));}
 }
}
namespace DockApp {
 // Traduction : chaque texte est écrit dans les deux langues au même endroit, L.T("français","English").
 // Langue choisie dans Réglages (Settings.Language) ; par défaut celle de Windows (français, sinon anglais).
 static class L {
  public static string Lang="fr";
  public static string T(string fr,string en){return Lang=="en"?en:fr;}
  public static void Init(string configured){
   Lang=configured=="fr"||configured=="en"?configured:System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="fr"?"fr":"en";
  }
 }
}
