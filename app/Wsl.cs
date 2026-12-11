using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace DockApp {
 // Hébergement sur ce PC Windows : une distribution WSL2 dédiée (« Disdock », Ubuntu 24.04 LTS) où
 // tournent systemd, disdockd et les bots. Disdock la pilote avec wsl.exe (en root) et joint l'agent
 // sur 127.0.0.1:7745 grâce au relais localhost de WSL2 : rien n'est ouvert sur le réseau.
 public sealed class WslState {
  public bool Present,Installed,Modern,Registered,NoVirtualization;public string Version="";
 }
 public sealed class WslImage {
  public string Url="",Sha256="";
 }
 public static class WslHost {
  public const string DefaultDistro="Disdock";
  public const string CatalogUrl="https://raw.githubusercontent.com/microsoft/WSL/master/distributions/DistributionInfo.json";
  public const string CatalogName="Ubuntu-24.04";
  // Image de secours si le catalogue de Microsoft ne répond pas (valeurs de ce catalogue en décembre 2026).
  static readonly WslImage FallbackAmd64=new WslImage{Url="https://releases.ubuntu.com/24.04.5/ubuntu-24.04.5-wsl-amd64.wsl",Sha256="bb415d824822c4b878125729af451a5d18fb13d1cf5cbed9a7393ad64ac6039e"};
  static readonly WslImage FallbackArm64=new WslImage{Url="https://cdimages.ubuntu.com/releases/24.04.5/release/ubuntu-24.04.5-wsl-arm64.wsl",Sha256="74478b5024d9047397ba79d17c27f73caf85ada4988f88cffc2892d65e6a806b"};
  public const long MinFreeBytes=4L*1024*1024*1024;
  const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run",RunValue="Disdock WSL";

  public static string Exe{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","wsl.exe");}}
  public static string DefaultFolder{get{return Path.Combine(Settings.Folder,"wsl");}}
  public static bool ValidName(string name){return name!=null&&Regex.IsMatch(name,"^[A-Za-z0-9._-]{1,64}$");}

  // /etc/wsl.conf de la distribution : systemd pour disdockd, root par défaut, et aucun pont vers Windows
  // (pas de lecteurs C: montés, pas de lancement de programmes Windows) : un bot ne peut pas sortir vers ce PC.
  public const string WslConf="[boot]\nsystemd=true\n\n[user]\ndefault=root\n\n[interop]\nenabled=false\nappendWindowsPath=false\n\n[automount]\nenabled=false\nmountFsTab=false\n\n[network]\nhostname=disdock\n";
  public static string ConfigureScript(){return "set -e\ncat > /etc/wsl.conf <<'DISDOCK_EOF'\n"+WslConf+"DISDOCK_EOF\necho WSL_CONF=ok\n";}
  // systemd doit être le processus 1 et avoir fini de démarrer.
  public const string WaitSystemd="if [ \"$(ps -p 1 -o comm= 2>/dev/null)\" != systemd ]; then echo SYSTEMD_READY=no; exit 1; fi; for i in $(seq 90); do s=$(systemctl is-system-running 2>/dev/null); case \"$s\" in running|degraded) echo SYSTEMD_READY=$s; exit 0;; esac; sleep 1; done; echo SYSTEMD_READY=timeout; exit 1";

  // Commande lancée en root dans la distribution. Le script passe en base64 (aucun guillemet à échapper)
  // et bash le lit par substitution de processus : son entrée standard reste libre.
  public static string Arguments(string distro,string script){
   if(!ValidName(distro))throw new Exception(L.T("Nom de distribution WSL invalide.","Invalid WSL distribution name."));
   return "-d "+distro+" -u root --cd ~ --exec /bin/bash -c \"bash <(echo "+Convert.ToBase64String(Encoding.UTF8.GetBytes(script??""))+" | base64 -d)\"";
  }
  static ProcessStartInfo Info(string args){
   var info=new ProcessStartInfo(Exe,args){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
   info.EnvironmentVariables["WSL_UTF8"]="1"; // messages de wsl.exe en UTF-8 plutôt qu'en UTF-16
   return info;
  }
  public static ProcessStartInfo CommandInfo(string distro,string script){return Info(Arguments(distro,script));}
  static void RequireExe(){if(!File.Exists(Exe))throw new Exception(L.T("wsl.exe est absent : cette version de Windows ne prend pas en charge WSL2 (Windows 10 version 2004 ou plus récent, ou Windows 11, est nécessaire).","wsl.exe is missing: this Windows version does not support WSL2 (Windows 10 version 2004 or later, or Windows 11, is required)."));}
  public static Task<RemoteResult> Run(string distro,string script,Action<string> onLine,CancellationToken cancel,TimeSpan timeout){RequireExe();return SshTools.Exec(CommandInfo(distro,script),onLine,cancel,timeout);}
  static Task<RemoteResult> Wsl(string args,TimeSpan timeout,CancellationToken cancel,Action<string> onLine=null){RequireExe();return SshTools.Exec(Info(args),onLine,cancel,timeout);}

  public static string Clean(string text){return (text??"").Replace("\0","");}
  public static bool SaysNotInstalled(string output){string o=Clean(output);return o.Contains("wsl.exe --install")||o.Contains("wsl --install")||o.IndexOf("not installed",StringComparison.OrdinalIgnoreCase)>=0||o.IndexOf("n’est pas installé",StringComparison.OrdinalIgnoreCase)>=0||o.IndexOf("n'est pas installé",StringComparison.OrdinalIgnoreCase)>=0;}
  // WSL est là mais ne peut pas lancer de machine : virtualisation coupée dans le BIOS ou composant Windows absent.
  public static bool NeedsVirtualization(string output){string o=Clean(output);return o.IndexOf("aka.ms/enablevirtualization",StringComparison.OrdinalIgnoreCase)>=0||o.Contains("HCS_E_HYPERV_NOT_INSTALLED")||o.Contains("0x80370102");}
  public static List<string> Distros(int exitCode,string output){
   if(exitCode!=0)return new List<string>();
   return Clean(output).Split('\n').Select(x=>x.Trim()).Where(x=>x!=""&&ValidName(x)).ToList();
  }
  public static string ParseVersion(string output){var m=Regex.Match(Clean(output),@"(\d+\.\d+\.\d+(\.\d+)?)");return m.Success?m.Groups[1].Value:"";}

  public static async Task<WslState> Probe(string distro,CancellationToken cancel){
   var st=new WslState{Present=File.Exists(Exe)};if(!st.Present)return st;
   // « wsl --version » ne répond que si WSL du Microsoft Store (celui qui gère systemd) est installé.
   var version=await Wsl("--version",TimeSpan.FromSeconds(30),cancel);
   st.Version=version.ExitCode==0?ParseVersion(version.Output):"";st.Modern=st.Version!="";
   var status=await Wsl("--status",TimeSpan.FromSeconds(60),cancel);
   st.NoVirtualization=NeedsVirtualization(status.Output);
   st.Installed=st.Modern||(status.ExitCode==0&&!SaysNotInstalled(status.Output));if(!st.Installed)return st;
   var list=await Wsl("--list --quiet",TimeSpan.FromSeconds(30),cancel);
   st.Registered=Distros(list.ExitCode,list.Output).Any(x=>string.Equals(x,distro,StringComparison.OrdinalIgnoreCase));
   return st;
  }

  // Catalogue officiel de Microsoft (celui de « wsl --install ») : adresse et empreinte de l'image Ubuntu.
  public static WslImage ParseCatalog(string json,string name,bool arm){
   foreach(var group in Json.Map(Json.Get(Json.Decode(json),"ModernDistributions")).Values)
    foreach(var entry in Json.Array(group)){
     if(Json.Str(entry,"Name")!=name)continue;
     var url=Json.Get(entry,arm?"Arm64Url":"Amd64Url");var img=new WslImage{Url=Json.Str(url,"Url"),Sha256=Json.Str(url,"Sha256").ToLowerInvariant()};
     Uri u;if(!Uri.TryCreate(img.Url,UriKind.Absolute,out u)||u.Scheme!="https"||!(u.Host=="ubuntu.com"||u.Host.EndsWith(".ubuntu.com")))throw new Exception(L.T("Le catalogue WSL indique une image hors de ubuntu.com : refusée.","The WSL catalog points to an image outside ubuntu.com: refused."));
     if(!Regex.IsMatch(img.Sha256,"^[0-9a-f]{64}$"))throw new Exception(L.T("Empreinte de l’image Ubuntu invalide dans le catalogue WSL.","Invalid Ubuntu image checksum in the WSL catalog."));
     return img;
    }
   throw new Exception(L.T("Ubuntu 24.04 est absent du catalogue WSL.","Ubuntu 24.04 is missing from the WSL catalog."));
  }
  public static async Task<WslImage> Image(bool arm,CancellationToken cancel){
   try{using(var http=new HttpClient{Timeout=TimeSpan.FromSeconds(20)}){var r=await http.GetAsync(CatalogUrl,cancel);r.EnsureSuccessStatusCode();return ParseCatalog(await r.Content.ReadAsStringAsync(),CatalogName,arm);}}
   catch(OperationCanceledException){if(cancel.IsCancellationRequested)throw;}
   catch(HttpRequestException){}
   return arm?FallbackArm64:FallbackAmd64;
  }
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool IsWow64Process2(IntPtr process,out ushort processMachine,out ushort nativeMachine);
  public static bool ArmMachine{get{try{ushort p,n;return IsWow64Process2(Process.GetCurrentProcess().Handle,out p,out n)&&n==0xAA64;}catch{return false;}}}

  public static string Hex(byte[] hash){return BitConverter.ToString(hash).Replace("-","").ToLowerInvariant();}
  // Téléchargement vérifié : le fichier n'est gardé que si son SHA-256 est celui du catalogue.
  public static async Task Download(WslImage image,string path,Action<long,long> progress,CancellationToken cancel){
   bool ok=false;
   try{
    using(var http=new HttpClient{Timeout=TimeSpan.FromHours(2)})
    using(var response=await http.GetAsync(image.Url,HttpCompletionOption.ResponseHeadersRead,cancel)){
     if(!response.IsSuccessStatusCode)throw new Exception(L.T("Téléchargement d’Ubuntu impossible (HTTP ","Cannot download Ubuntu (HTTP ")+(int)response.StatusCode+").");
     long total=response.Content.Headers.ContentLength??-1,done=0;var last=DateTime.MinValue;
     using(var source=await response.Content.ReadAsStreamAsync())
     using(var target=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None,1<<16,true))
     using(var sha=SHA256.Create()){
      var buffer=new byte[1<<20];int n;
      while((n=await source.ReadAsync(buffer,0,buffer.Length,cancel))>0){
       await target.WriteAsync(buffer,0,n,cancel);sha.TransformBlock(buffer,0,n,null,0);done+=n;
       if(progress!=null&&(DateTime.UtcNow-last).TotalMilliseconds>300){last=DateTime.UtcNow;progress(done,total);}
      }
      sha.TransformFinalBlock(new byte[0],0,0);if(progress!=null)progress(done,total);
      if(Hex(sha.Hash)!=image.Sha256)throw new Exception(L.T("L’image Ubuntu téléchargée ne correspond pas à son empreinte SHA-256 : elle a été supprimée. Réessayez.","The downloaded Ubuntu image does not match its SHA-256 checksum: it was deleted. Try again."));
     }
    }
    ok=true;
   }finally{if(!ok)try{File.Delete(path);}catch{}}
  }

  public static Task<RemoteResult> Import(string distro,string folder,string archive,CancellationToken cancel){
   if(!ValidName(distro))throw new Exception(L.T("Nom de distribution WSL invalide.","Invalid WSL distribution name."));
   return Wsl("--import "+distro+" "+Tunnel.Quote(folder)+" "+Tunnel.Quote(archive)+" --version 2",TimeSpan.FromMinutes(30),cancel);
  }
  public static Task<RemoteResult> Terminate(string distro){return Wsl("--terminate "+distro,TimeSpan.FromSeconds(60),CancellationToken.None);}
  public static Task<RemoteResult> Unregister(string distro){if(!ValidName(distro))throw new Exception(L.T("Nom de distribution WSL invalide.","Invalid WSL distribution name."));return Wsl("--unregister "+distro,TimeSpan.FromMinutes(5),CancellationToken.None);}

  // WSL arrête une distribution dès qu'aucun programme Windows ne l'utilise : un « sleep » discret la garde
  // allumée, même Disdock fermé. flock évite d'en lancer deux.
  public static string KeepAliveArguments(string distro){
   if(!ValidName(distro))throw new Exception(L.T("Nom de distribution WSL invalide.","Invalid WSL distribution name."));
   return "-d "+distro+" -u root --cd ~ --exec /usr/bin/flock -n /run/disdock-keepalive.lock /bin/sleep infinity";
  }
  public static void StartKeepAlive(string distro){RequireExe();using(Process.Start(Info(KeepAliveArguments(distro)))){}}
  // Avant de joindre l'agent : distribution présente et démarrée.
  public static async Task Wake(string distro,CancellationToken cancel){
   RequireExe();StartKeepAlive(distro);
   var r=await Run(distro,"true",null,cancel,TimeSpan.FromSeconds(90));
   if(!r.Ok){string why=Explain(r.Output);throw new Exception(why!=""?why:L.T("La machine WSL « ","The WSL machine “")+distro+L.T(" » ne démarre pas. Relancez le guide (option « Sur ce PC »).\n\n","” does not start. Run the guide again (“On this PC” option).\n\n")+Clean(r.Output).Trim());}
  }

  // Démarrage à l'ouverture de session Windows : Disdock relance la machine WSL, sans fenêtre.
  public static bool Autostart{get{try{using(var k=Registry.CurrentUser.OpenSubKey(RunKey))return k!=null&&k.GetValue(RunValue)!=null;}catch{return false;}}}
  public static string AutostartCommand(string exe){return "\""+exe+"\" --wsl-keepalive";}
  public static void SetAutostart(bool on,string exe){
   using(var k=Registry.CurrentUser.CreateSubKey(RunKey)){if(on)k.SetValue(RunValue,AutostartCommand(exe));else k.DeleteValue(RunValue,false);}
  }

  // wsl.exe en administrateur (fenêtre visible : l'utilisateur suit la progression).
  public static async Task<int> Elevated(string args){
   RequireExe();
   try{using(var p=Process.Start(new ProcessStartInfo(Exe,args){UseShellExecute=true,Verb="runas"})){await Task.Run(()=>p.WaitForExit());return p.ExitCode;}}
   catch(Win32Exception ex){if(ex.NativeErrorCode==1223)throw new Exception(L.T("Autorisation administrateur refusée : rien n’a été modifié.","Administrator permission refused: nothing was changed."));throw;}
  }

  public static string Explain(string output){
   string o=Clean(output);
   if(o.Contains("0x80370102")||o.Contains("HCS_E_HYPERV_NOT_INSTALLED")||o.IndexOf("virtualization",StringComparison.OrdinalIgnoreCase)>=0||o.IndexOf("virtualisation",StringComparison.OrdinalIgnoreCase)>=0)
    return L.T("La virtualisation n’est pas disponible. Activez-la dans le BIOS/UEFI du PC (Intel VT-x, AMD-V ou SVM), vérifiez que la fonctionnalité Windows « Plateforme de machine virtuelle » est cochée, puis redémarrez.","Virtualization is not available. Turn it on in the PC BIOS/UEFI (Intel VT-x, AMD-V or SVM), check that the Windows feature “Virtual Machine Platform” is enabled, then restart.");
   if(o.Contains("0x8007019e")||o.Contains("WSL_E_WSL_OPTIONAL_COMPONENT_REQUIRED")||SaysNotInstalled(o))
    return L.T("WSL n’est pas encore actif : utilisez « Installer WSL », puis redémarrez Windows.","WSL is not active yet: use “Install WSL”, then restart Windows.");
   if(o.Contains("ERROR_ALREADY_EXISTS")||o.Contains("0x800700b7"))
    return L.T("Une distribution WSL porte déjà ce nom, ou le dossier choisi contient déjà un disque WSL. Choisissez un autre dossier.","A WSL distribution already has this name, or the chosen folder already holds a WSL disk. Choose another folder.");
   if(o.Contains("WSL_E_DISTRO_NOT_FOUND")||o.IndexOf("no distribution with the supplied name",StringComparison.OrdinalIgnoreCase)>=0)
    return L.T("La machine WSL de Disdock n’existe plus. Relancez le guide (option « Sur ce PC »).","The Disdock WSL machine no longer exists. Run the guide again (“On this PC” option).");
   if(o.Contains("0x80070070")||o.IndexOf("not enough space",StringComparison.OrdinalIgnoreCase)>=0)
    return L.T("Espace disque insuffisant. Choisissez un dossier sur un autre disque.","Not enough disk space. Choose a folder on another drive.");
   return "";
  }
  public static long FreeBytes(string folder){try{return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))).AvailableFreeSpace;}catch{return -1;}}
 }

 // Préparation complète de ce PC, étape par étape (appelée par le guide).
 public sealed class WslSetup {
  public Action<string> Log=delegate{};public Action<string> Status=delegate{};
  public string Distro=WslHost.DefaultDistro,Folder=WslHost.DefaultFolder,Exe="";public bool Autostart=true;
  // Renvoie "ready" (prêt), "needs-wsl" (WSL à installer) ou "reboot" (redémarrage de Windows nécessaire).
  public async Task<string> Run(CancellationToken cancel){
   Status(L.T("Vérification de WSL…","Checking WSL…"));
   var st=await WslHost.Probe(Distro,cancel);
   if(!st.Present||!st.Installed)return "needs-wsl";
   if(!st.Modern){
    Status(L.T("Mise à jour de WSL (fenêtre administrateur)…","Updating WSL (administrator window)…"));Log("wsl --update");
    await WslHost.Elevated("--update");st=await WslHost.Probe(Distro,cancel);
    if(!st.Modern)return "reboot";
   }
   Log("WSL "+st.Version);
   if(st.NoVirtualization)throw new Exception(WslHost.Explain("HCS_E_HYPERV_NOT_INSTALLED"));
   if(!st.Registered){
    if(Folder.IndexOf('"')>=0||!Path.IsPathRooted(Folder))throw new Exception(L.T("Dossier d’installation invalide.","Invalid install folder."));
    Directory.CreateDirectory(Folder);
    if(Directory.EnumerateFileSystemEntries(Folder).Any(x=>!x.EndsWith(".download",StringComparison.OrdinalIgnoreCase)&&!x.EndsWith("ubuntu.tar.gz",StringComparison.OrdinalIgnoreCase)))throw new Exception(L.T("Le dossier ","The folder ")+Folder+L.T(" n’est pas vide : choisissez un dossier vide pour la machine WSL."," is not empty: choose an empty folder for the WSL machine."));
    long free=WslHost.FreeBytes(Folder);
    if(free>=0&&free<WslHost.MinFreeBytes)throw new Exception(L.T("Il reste ","Only ")+(free/1073741824.0).ToString("0.0")+L.T(" Go sur ce disque : il en faut au moins 4 (Ubuntu, langages et bots). Choisissez un dossier sur un autre disque."," GB left on this drive: at least 4 are needed (Ubuntu, languages and bots). Choose a folder on another drive."));
    bool arm=WslHost.ArmMachine;Status(L.T("Recherche de l’image Ubuntu 24.04…","Looking up the Ubuntu 24.04 image…"));
    var image=await WslHost.Image(arm,cancel);Log(image.Url);
    string archive=Path.Combine(Folder,"ubuntu.tar.gz.download");
    await WslHost.Download(image,archive,(done,total)=>Status(L.T("Téléchargement d’Ubuntu : ","Downloading Ubuntu: ")+(done/1048576)+(total>0?" / "+(total/1048576):"")+L.T(" Mo"," MB")),cancel);
    Log(L.T("Image vérifiée (SHA-256 ","Image checked (SHA-256 ")+image.Sha256.Substring(0,16)+"…).");
    string verified=Path.Combine(Folder,"ubuntu.tar.gz");if(File.Exists(verified))File.Delete(verified);File.Move(archive,verified);archive=verified;
    Status(L.T("Création de la machine WSL « ","Creating the WSL machine “")+Distro+L.T(" »…","”…"));
    try{
     var r=await WslHost.Import(Distro,Folder,archive,cancel);
     if(!r.Ok){string why=WslHost.Explain(r.Output);throw new Exception((why!=""?why:L.T("wsl --import a échoué.","wsl --import failed."))+"\n\n"+WslHost.Clean(r.Output).Trim());}
    }finally{try{File.Delete(archive);}catch{}}
    Log(L.T("Machine WSL créée dans ","WSL machine created in ")+Folder);
   }
   Status(L.T("Configuration (systemd, isolation de Windows)…","Configuring (systemd, isolation from Windows)…"));
   var conf=await WslHost.Run(Distro,WslHost.ConfigureScript(),Log,cancel,TimeSpan.FromMinutes(2));
   if(!conf.Ok){string why=WslHost.Explain(conf.Output);throw new Exception(why!=""?why:L.T("Configuration de la machine WSL impossible : ","Cannot configure the WSL machine: ")+WslHost.Clean(conf.Output).Trim());}
   await WslHost.Terminate(Distro);
   Status(L.T("Démarrage de systemd…","Starting systemd…"));
   WslHost.StartKeepAlive(Distro);
   var ready=await WslHost.Run(Distro,WslHost.WaitSystemd,Log,cancel,TimeSpan.FromMinutes(3));
   if(!ready.Ok)throw new Exception(L.T("systemd ne démarre pas dans WSL. Mettez WSL à jour (wsl --update dans un terminal administrateur), puis réessayez.","systemd does not start in WSL. Update WSL (wsl --update in an administrator terminal), then try again."));
   if(Exe!=""){WslHost.SetAutostart(Autostart,Exe);Log(Autostart?L.T("Démarrage automatique à l’ouverture de session activé.","Automatic start at sign-in turned on."):L.T("Démarrage automatique désactivé.","Automatic start turned off."));}
   return "ready";
  }
 }
}
