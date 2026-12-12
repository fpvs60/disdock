using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DockApp {
 // Outils du guide d'installation : identité SSH du serveur, commandes à distance, installation de l'agent.
 public sealed class HostKey {
  public string Type,Key,Fingerprint;
 }
 public sealed class RemoteResult {
  public int ExitCode;public string Output="";public bool TimedOut;
  public bool Ok{get{return ExitCode==0&&!TimedOut;}}
 }

 public static class SshTools {
  static readonly string[] KeyTypes={"ssh-ed25519","ecdsa-sha2-nistp256","ecdsa-sha2-nistp384","ecdsa-sha2-nistp521","ssh-rsa"};
  public static string Exe(string name){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","OpenSSH",name);}
  public static bool Available{get{return File.Exists(Exe("ssh.exe"))&&File.Exists(Exe("ssh-keyscan.exe"));}}
  public static string KnownHostsPath{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ssh","known_hosts");}}

  // Empreinte SHA256 au format d'OpenSSH (ssh-keygen -l).
  public static string Fingerprint(string base64Key){
   using(var sha=SHA256.Create())return "SHA256:"+Convert.ToBase64String(sha.ComputeHash(Convert.FromBase64String(base64Key))).TrimEnd('=');
  }
  public static string HostPattern(string host,int port){return port==22?host:"["+host+"]:"+port;}

  // Sortie de ssh-keyscan : « hôte type clé ».
  public static List<HostKey> ParseScan(string output){
   var keys=new List<HostKey>();
   foreach(var raw in (output??"").Split('\n')){
    var line=raw.Trim();if(line==""||line.StartsWith("#"))continue;
    var f=line.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);if(f.Length<3||!KeyTypes.Contains(f[1]))continue;
    try{keys.Add(new HostKey{Type=f[1],Key=f[2],Fingerprint=Fingerprint(f[2])});}catch(FormatException){}
   }
   return keys.GroupBy(k=>k.Key).Select(g=>g.First()).ToList();
  }

  // Le serveur figure-t-il déjà dans known_hosts (entrées en clair ou hachées « |1|sel|hmac ») ?
  public static bool IsKnown(string host,int port,string knownHostsText){
   string pattern=HostPattern(host,port);
   foreach(var raw in (knownHostsText??"").Split('\n')){
    var line=raw.Trim();if(line==""||line.StartsWith("#")||line.StartsWith("@"))continue;
    var names=line.Split(new[]{' ','\t'},2)[0];
    foreach(var name in names.Split(',')){
     if(name==pattern)return true;
     if(name.StartsWith("|1|")){
      var parts=name.Split('|');if(parts.Length!=4)continue;
      try{using(var h=new HMACSHA1(Convert.FromBase64String(parts[2])))if(Convert.ToBase64String(h.ComputeHash(Encoding.ASCII.GetBytes(pattern)))==parts[3])return true;}catch(FormatException){}
     }
    }
   }
   return false;
  }
  public static bool IsKnown(string host,int port){return IsKnown(host,port,File.Exists(KnownHostsPath)?File.ReadAllText(KnownHostsPath):"");}

  public static string KnownHostsLines(IEnumerable<HostKey> keys,string host,int port){
   var sb=new StringBuilder();foreach(var k in keys)sb.Append(HostPattern(host,port)).Append(' ').Append(k.Type).Append(' ').Append(k.Key).Append('\n');return sb.ToString();
  }
  public static void Trust(IEnumerable<HostKey> keys,string host,int port){
   Directory.CreateDirectory(Path.GetDirectoryName(KnownHostsPath));
   string existing=File.Exists(KnownHostsPath)?File.ReadAllText(KnownHostsPath):"";
   File.AppendAllText(KnownHostsPath,(existing.Length>0&&!existing.EndsWith("\n")?"\n":"")+KnownHostsLines(keys,host,port),new UTF8Encoding(false));
  }

  public static async Task<List<HostKey>> Scan(string host,int port,CancellationToken cancel){
   var r=await Process(Exe("ssh-keyscan.exe"),"-T 10 -p "+port+" -t ed25519,ecdsa,rsa "+host,null,cancel,TimeSpan.FromSeconds(30));
   var keys=ParseScan(r.Output);
   if(keys.Count==0)throw new Exception(L.T("Le serveur ne répond pas en SSH (port ","The server does not answer over SSH (port ")+port+L.T("). Vérifiez l’adresse, que l’instance est démarrée et que le groupe de sécurité autorise SSH depuis votre IP.","). Check the address, that the instance is running and that the security group allows SSH from your IP."));
   return keys;
  }

  // Commande à distance, avec les mêmes garde-fous que le tunnel (clé seule, identité du serveur vérifiée).
  public static string Arguments(Settings s,string command){
   return "-F NUL -T -p "+s.SshPort+" -i "+Tunnel.Quote(s.KeyPath)+
    " -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=15 -o ServerAliveInterval=15 -o ServerAliveCountMax=3 "+
    s.User+"@"+s.Host+" "+Tunnel.Quote(command);
  }
  public static Task<RemoteResult> Run(Settings s,string command,Action<string> onLine,CancellationToken cancel,TimeSpan timeout){
   s.Validate();return Process(Exe("ssh.exe"),Arguments(s,command),onLine,cancel,timeout);
  }

  static async Task<RemoteResult> Process(string exe,string args,Action<string> onLine,CancellationToken cancel,TimeSpan timeout){
   if(!File.Exists(exe))throw new Exception(L.T("Le client OpenSSH de Windows est absent : Paramètres → Applications → Fonctionnalités facultatives → Client OpenSSH.","The Windows OpenSSH client is missing: Settings → Apps → Optional features → OpenSSH Client."));
   var output=new StringBuilder();var result=new RemoteResult();
   var info=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
   using(var p=new System.Diagnostics.Process{StartInfo=info,EnableRaisingEvents=true}){
    var done=new TaskCompletionSource<bool>();int open=2;
    DataReceivedEventHandler handler=(o,e)=>{
     if(e.Data==null){if(Interlocked.Decrement(ref open)==0)done.TrySetResult(true);return;}
     lock(output){if(output.Length<400000)output.AppendLine(e.Data);}
     if(onLine!=null)onLine(e.Data);
    };
    p.OutputDataReceived+=handler;p.ErrorDataReceived+=handler;
    IntPtr job=Native.CreateKillJob();
    try{
     p.Start();Native.AssignProcessToJobObject(job,p.Handle);p.StandardInput.Close();p.BeginOutputReadLine();p.BeginErrorReadLine();
     var limit=Task.Delay(timeout,cancel);
     if(await Task.WhenAny(done.Task,limit)!=done.Task){result.TimedOut=true;try{p.Kill();}catch{}cancel.ThrowIfCancellationRequested();}
     await Task.Run(()=>p.WaitForExit(5000));
     result.ExitCode=p.HasExited?p.ExitCode:-1;
    }finally{Native.CloseHandle(job);}
   }
   lock(output)result.Output=output.ToString();
   return result;
  }

  // Message lisible pour les erreurs SSH courantes.
  public static string Explain(string output){
   string o=output??"";
   if(o.Contains("UNPROTECTED PRIVATE KEY FILE")||o.Contains("bad permissions"))return L.T("Windows laisse d’autres comptes lire la clé .pem, alors SSH la refuse. Utilisez « Corriger les permissions de la clé ».","Windows lets other accounts read the .pem key, so SSH refuses it. Use “Fix key permissions”.");
   if(o.Contains("Permission denied (publickey"))return L.T("Le serveur refuse la clé : vérifiez l’utilisateur (ubuntu sur Ubuntu, admin sur Debian, ec2-user sur Amazon Linux) et que la clé .pem est celle de l’instance.","The server refuses the key: check the user (ubuntu on Ubuntu, admin on Debian, ec2-user on Amazon Linux) and that the .pem key belongs to this instance.");
   if(o.Contains("Host key verification failed")||o.Contains("REMOTE HOST IDENTIFICATION"))return L.T("L’identité du serveur a changé depuis la dernière connexion. Si vous avez recréé l’instance, retirez son ancienne entrée de ","The server identity changed since the last connection. If you recreated the instance, remove its old entry from ")+KnownHostsPath+L.T(" ; sinon, ne continuez pas.","; otherwise, do not continue.");
   if(o.Contains("timed out")||o.Contains("Connection refused")||o.Contains("No route to host"))return L.T("Connexion impossible : instance arrêtée, mauvaise adresse, ou groupe de sécurité qui n’autorise pas SSH depuis votre IP actuelle.","Cannot connect: stopped instance, wrong address, or a security group that does not allow SSH from your current IP.");
   if(o.Contains(SetupScript.NoRoot)||o.Contains("a password is required")||o.Contains("sudo: a terminal is required"))return L.T("Il faut les droits root sans mot de passe : connectez-vous en root, ou autorisez sudo ou doas sans mot de passe pour cet utilisateur (c’est le cas par défaut sur EC2).","Root access without a password is needed: log in as root, or allow sudo or doas without a password for this user (the default on EC2).");
   return "";
  }

  // Clé .pem lisible par vous seul : condition imposée par OpenSSH.
  public static async Task<RemoteResult> FixKeyPermissions(string keyPath){
   if(!File.Exists(keyPath))throw new Exception(L.T("Clé .pem introuvable.","The .pem key is missing."));
   string account=Environment.UserDomainName+"\\"+Environment.UserName;
   var r=await Process(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","icacls.exe"),Tunnel.Quote(keyPath)+" /inheritance:r /grant:r "+Tunnel.Quote(account+":R"),null,CancellationToken.None,TimeSpan.FromSeconds(20));
   if(!r.Ok)throw new Exception(L.T("Impossible de modifier les permissions de la clé : ","Cannot change the key permissions: ")+r.Output.Trim());
   return r;
  }
 }

 // Commandes lancées sur le serveur par le guide.
 public static class SetupScript {
  public static readonly string[] Runtimes={"git","node","python","go","rust"};
  // Processeurs pour lesquels disdockd est publié (uname -m).
  public static readonly string[] Processors={"x86_64","amd64","aarch64","arm64","armv7l","armv8l","armv6l","i386","i486","i586","i686","riscv64"};
  // Ce que le guide doit savoir de la machine : système, processeur, init, droits root, outil de téléchargement.
  public const string Probe="uname -sm; if [ -d /run/systemd/system ]; then echo INIT=systemd; elif command -v openrc-run >/dev/null 2>&1; then echo INIT=openrc; else echo INIT=none; fi; if [ \"$(id -u)\" = 0 ]; then echo PRIV=root; elif sudo -n true 2>/dev/null; then echo PRIV=sudo; elif doas -n true 2>/dev/null; then echo PRIV=doas; else echo PRIV=none; fi; if command -v disdockd >/dev/null 2>&1; then echo AGENT=$(disdockd version | cut -d' ' -f2); else echo AGENT=none; fi; if command -v curl >/dev/null 2>&1; then echo DL=curl; elif command -v wget >/dev/null 2>&1; then echo DL=wget; else echo DL=none; fi";
  // Passe root sans mot de passe : déjà root, sudo -n ou doas -n. Laisse $P vide s'il n'y a aucun moyen.
  public const string Elevate="P=; if [ \"$(id -u)\" != 0 ]; then if sudo -n true 2>/dev/null; then P='sudo -n'; elif doas -n true 2>/dev/null; then P='doas -n'; fi; fi; ";
  public const string NoRoot="disdock: root access is required (log in as root, or allow sudo or doas without a password)";
  public const string RequireRoot="if [ \"$(id -u)\" != 0 ] && [ -z \"$P\" ]; then echo '"+NoRoot+"' >&2; exit 126; fi; ";
  public const string InstallUrl="https://github.com/fpvs60/disdock/releases/latest/download/install.sh";
  public static string Install(IEnumerable<string> runtimes){
   var list=(runtimes??new string[0]).Where(r=>Runtimes.Contains(r)).Distinct().ToList();
   return "set -e; cd /tmp; "+Elevate+RequireRoot+"if command -v curl >/dev/null 2>&1; then curl -fsSL -o disdock-install.sh "+InstallUrl+"; else wget -q -O disdock-install.sh "+InstallUrl+"; fi; $P sh disdock-install.sh"+(list.Count>0?" --runtimes "+string.Join(",",list):"")+"; rm -f disdock-install.sh";
  }
  // Agent déjà installé : nouvel accès pour ce PC (l'ancien secret n'est jamais relu), puis redémarrage
  // de l'agent par systemd ou OpenRC.
  public static string AddClient(string machine){
   string name=Regex.Replace("Disdock "+(machine??""),@"[^A-Za-z0-9 ._()-]","").Trim();if(name.Length>60)name=name.Substring(0,60);
   return Elevate+RequireRoot+"$P disdockd client add -name '"+name+"' && if [ -d /run/systemd/system ]; then $P systemctl restart disdockd; else $P rc-service disdockd restart; fi";
  }
  public static Dictionary<string,string> ParseProbe(string output){
   var d=new Dictionary<string,string>();
   foreach(var raw in (output??"").Split('\n')){var line=raw.Trim();var m=Regex.Match(line,@"^(INIT|PRIV|AGENT|DL)=([A-Za-z0-9._-]{1,40})$");if(m.Success)d[m.Groups[1].Value]=m.Groups[2].Value;else if(!d.ContainsKey("OS")&&Regex.IsMatch(line,@"^\S+ \S+$")&&!line.Contains("="))d["OS"]=line;}
   return d;
  }
  // Problèmes qui empêchent l'installation, à partir de la sonde (vide si tout va bien).
  public static List<string> Problems(Dictionary<string,string> probe){
   var problems=new List<string>();string v;
   string os=probe.TryGetValue("OS",out v)?v:"";string[] parts=os.Split(' ');
   if(parts.Length!=2||parts[0]!="Linux"){problems.Add(L.T("cette machine n’est pas un Linux (","this machine is not Linux (")+(os==""?L.T("système inconnu","unknown system"):os)+L.T(") : Disdock gère pour l’instant les serveurs Linux.","): Disdock currently handles Linux servers."));return problems;}
   if(!Processors.Contains(parts[1]))problems.Add(L.T("processeur ","processor ")+parts[1]+L.T(" non pris en charge (x64, ARM64, ARMv7, ARMv6, x86, RISC-V).", " is not supported (x64, ARM64, ARMv7, ARMv6, x86, RISC-V)."));
   if(!probe.TryGetValue("INIT",out v)||v=="none")problems.Add(L.T("systemd ou OpenRC est nécessaire pour lancer l’agent au démarrage.","systemd or OpenRC is required to start the agent at boot."));
   if(!probe.TryGetValue("PRIV",out v)||v=="none")problems.Add(L.T("il faut se connecter en root, ou que cet utilisateur puisse utiliser sudo ou doas sans mot de passe.","log in as root, or this user must be able to use sudo or doas without a password."));
   if(!probe.TryGetValue("DL",out v)||v=="none")problems.Add(L.T("curl ou wget est nécessaire (apt install curl, apk add curl…).","curl or wget is required (apt install curl, apk add curl…)."));
   return problems;
  }
  public static string ProcessorName(string machine){
   switch(machine){case "x86_64":case "amd64":return "x64";case "aarch64":case "arm64":return "ARM64";case "armv7l":case "armv8l":return "ARMv7";case "armv6l":return "ARMv6";case "riscv64":return "RISC-V";}
   return machine.StartsWith("i")&&machine.EndsWith("86")?"x86":machine;
  }
  public static bool ParseCredentials(string output,out string id,out string secret){
   var i=Regex.Match(output??"",@"(?m)^DISDOCK_CLIENT_ID=(dd_[0-9a-f]{24})\r?$");var s=Regex.Match(output??"",@"(?m)^DISDOCK_CLIENT_SECRET=([0-9a-f]{64})\r?$");
   id=i.Success?i.Groups[1].Value:"";secret=s.Success?s.Groups[1].Value:"";return id!=""&&secret!="";
  }
  // Ligne affichée dans le journal du guide : le secret n'apparaît jamais.
  public static string Display(string line){
   if(line==null)return "";
   if(Regex.IsMatch(line,@"^DISDOCK_CLIENT_SECRET="))return "DISDOCK_CLIENT_SECRET=•••••••• "+L.T("(enregistré dans Disdock)","(saved in Disdock)");
   return TextSafety.CleanConsole(line);
  }
  // Adresse saisie ou collée : « ubuntu@1.2.3.4 », « ssh://… », espaces.
  public static string NormalizeHost(string value,out string user){
   user="";string v=(value??"").Trim();
   if(v.StartsWith("ssh://",StringComparison.OrdinalIgnoreCase))v=v.Substring(6);
   int at=v.IndexOf('@');if(at>0){user=v.Substring(0,at);v=v.Substring(at+1);}
   v=v.TrimEnd('/');var m=Regex.Match(v,@"^(.+):22$");if(m.Success)v=m.Groups[1].Value;
   return v;
  }
 }
}
namespace DockApp {
 // Clé .pem téléchargée depuis AWS : retrouvée automatiquement, puis rangée à l'abri avec les
 // permissions qu'exige OpenSSH (lisible par ce compte Windows seulement).
 public static class KeyFiles {
  public static string Downloads{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");}}
  public static string SafeFolder{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ssh","disdock");}}

  // Une clé privée OpenSSH ou PEM, pas un autre fichier renommé en .pem.
  public static bool LooksLikePrivateKey(string path){
   try{var info=new FileInfo(path);if(!info.Exists||info.Length<100||info.Length>32*1024)return false;
    string head=File.ReadAllText(path);return Regex.IsMatch(head,@"-----BEGIN (OPENSSH |RSA |EC )?PRIVATE KEY-----");}
   catch{return false;}
  }
  // Clés .pem récentes d'un dossier, la plus récente d'abord.
  public static List<string> Recent(string folder,TimeSpan maxAge,DateTime now){
   if(!Directory.Exists(folder))return new List<string>();
   return new DirectoryInfo(folder).GetFiles("*.pem").Where(f=>now-f.LastWriteTimeUtc<=maxAge&&LooksLikePrivateKey(f.FullName))
    .OrderByDescending(f=>f.LastWriteTimeUtc).Select(f=>f.FullName).ToList();
  }
  public static bool InSafeFolder(string path){
   try{return Path.GetFullPath(path).StartsWith(Path.GetFullPath(SafeFolder)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}catch{return false;}
  }
  // Copie la clé dans ~/.ssh/disdock (l'original reste en place) et renvoie le chemin à utiliser.
  public static string CopyToSafeFolder(string source,string folder){
   if(!LooksLikePrivateKey(source))throw new Exception(L.T("Ce fichier n’est pas une clé privée SSH (.pem).","This file is not an SSH private key (.pem)."));
   Directory.CreateDirectory(folder);
   byte[] data=File.ReadAllBytes(source);string name=Path.GetFileNameWithoutExtension(source);
   name=Regex.Replace(name,@"[^A-Za-z0-9._-]","-");if(name=="")name="disdock";
   for(int i=1;;i++){
    string dest=Path.Combine(folder,name+(i==1?"":"-"+i)+".pem");
    if(!File.Exists(dest)){File.WriteAllBytes(dest,data);return dest;}
    if(File.ReadAllBytes(dest).SequenceEqual(data))return dest;
   }
  }
 }

 public static class PublicAddress {
  // Adresse IP publique de ce PC, pour vérifier la règle SSH « Mon IP » du groupe de sécurité AWS.
  public static async Task<string> Current(){
   try{
    using(var http=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromSeconds(6)})
     return Parse(await http.GetStringAsync("https://checkip.amazonaws.com/"));
   }catch{return "";}
  }
  public static string Parse(string text){
   var m=Regex.Match((text??"").Trim(),@"^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$");
   if(!m.Success)return "";
   for(int i=1;i<=4;i++)if(int.Parse(m.Groups[i].Value)>255)return "";
   return m.Value;
  }
 }
}
