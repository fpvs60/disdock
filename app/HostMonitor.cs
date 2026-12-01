using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DockApp {
 public sealed class HostMonitor : IDisposable {
  readonly object gate=new object();Process process;IntPtr job=IntPtr.Zero;object sample;
  DateTime updated=DateTime.MinValue,lastAttempt=DateTime.MinValue;string error="Connectez le serveur AWS pour lire ses performances.",identity="",source="";bool enabled=true;
  public object Snapshot(){lock(gate){bool fresh=sample!=null&&(DateTime.UtcNow-updated).TotalSeconds<12;return new{source=source,available=fresh,enabled=enabled,collecting=process!=null&&!process.HasExited,updatedAt=updated==DateTime.MinValue?null:updated.ToString("o"),error=fresh?"":error,sample=sample};}}
  static bool Number(object data,string key,double minimum,double maximum,bool optional=false){object value=Json.Get(data,key);if(value==null)return optional;if(!(value is int||value is long||value is double||value is decimal))return false;double number=Json.Num(data,key);return !double.IsNaN(number)&&!double.IsInfinity(number)&&number>=minimum&&number<=maximum;}
  public static object Parse(string line){if(line==null||line.Length>1024*1024)throw new Exception("Mesure AWS trop volumineuse.");var data=Json.Decode(line);if(!Number(data,"schema",1,1)||!Number(data,"time",0,double.MaxValue)||!Number(data,"cores",1,65536)||!Number(data,"memory_total",1,double.MaxValue)||!Number(data,"memory_used",0,Json.Num(data,"memory_total"))||!(Json.Get(data,"processes") is object[])||Json.Array(Json.Get(data,"processes")).Count()>500)throw new Exception("Format de mesure AWS invalide.");if(!Number(data,"cpu",0,100,true))throw new Exception("Mesure CPU invalide.");foreach(string key in new[]{"memory_available","disk_total","disk_used","disk_available","network_receive","network_send","uptime","swap_used","swap_total"})if(!Number(data,key,0,double.MaxValue,true))throw new Exception("Mesure AWS invalide : "+key);foreach(var item in Json.Array(Json.Get(data,"processes")))if(!Number(item,"pid",1,int.MaxValue)||Json.Str(item,"name").Length>128||!Number(item,"memory",0,double.MaxValue)||!Number(item,"cpu",0,100,true))throw new Exception("Mesure de processus invalide.");return data;}
  public void SetEnabled(bool value){enabled=value;if(!value){Stop();lock(gate){sample=null;error="Collecte mise en pause.";}}lastAttempt=DateTime.MinValue;}
  public void Tick(Settings settings,bool connected){if(!connected||!enabled){Stop();lock(gate){sample=null;if(enabled)error="Connectez le serveur AWS pour lire ses performances.";}return;}string next=settings.Host+"|"+settings.User+"|"+settings.SshPort+"|"+settings.KeyPath;if(next!=identity){Stop();identity=next;source=settings.Host+":"+settings.SshPort;lastAttempt=DateTime.MinValue;lock(gate)sample=null;}if(process!=null&&!process.HasExited)return;if((DateTime.UtcNow-lastAttempt).TotalSeconds<30)return;Stop();lastAttempt=DateTime.UtcNow;try{Start(settings);}catch(Exception ex){lock(gate)error=ex.Message;Stop();}}
  void Start(Settings settings){settings=settings.Clone();settings.Validate();string script;using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("DockRuntime.host_metrics.py")){if(stream==null)throw new Exception("Collecteur AWS absent.");using(var reader=new StreamReader(stream,Encoding.UTF8))script=reader.ReadToEnd();}string encoded=Convert.ToBase64String(Encoding.UTF8.GetBytes(script));// disdockd fournit les mesures (binaire Go) ; sinon le collecteur Python historique.
   string command="if command -v disdockd >/dev/null 2>&1; then exec disdockd metrics; else exec python3 -u -c \"import base64;exec(base64.b64decode('"+encoded+"'))\"; fi";
   string args="-F NUL -T -p "+settings.SshPort+" -i "+Tunnel.Quote(settings.KeyPath)+" -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=15 -o ServerAliveInterval=15 -o ServerAliveCountMax=3 "+settings.User+"@"+settings.Host+" "+Tunnel.Quote(command);
   string ssh=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","OpenSSH","ssh.exe");var owned=new Process{StartInfo=new ProcessStartInfo(ssh,args){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true,RedirectStandardError=true}};process=owned;
   owned.OutputDataReceived+=(o,e)=>{if(e.Data==null)return;try{var parsed=Parse(e.Data);lock(gate){if(process!=owned)return;sample=parsed;updated=DateTime.UtcNow;error="Les mesures AWS ne sont plus actualisées.";}}catch{lock(gate){if(process==owned)error="Le collecteur AWS a renvoyé une mesure invalide.";}}};
   owned.ErrorDataReceived+=(o,e)=>{if(!string.IsNullOrEmpty(e.Data))lock(gate){if(process==owned)error=L.T("Collecte indisponible. Vérifiez SSH et l’agent disdockd (ou Python 3) sur le serveur.","Metrics unavailable. Check SSH and the disdockd agent (or Python 3) on the server.");}};
   job=Native.CreateKillJob();owned.Start();if(!Native.AssignProcessToJobObject(job,owned.Handle))throw new Exception("Le collecteur SSH ne peut pas être supervisé.");owned.BeginOutputReadLine();owned.BeginErrorReadLine();lock(gate)error="Premières mesures AWS en cours…";
  }
  void Stop(){Process old;lock(gate){old=process;process=null;}if(job!=IntPtr.Zero){Native.CloseHandle(job);job=IntPtr.Zero;}if(old!=null){try{if(!old.HasExited)old.Kill();}catch{}old.Dispose();}}
  public void Dispose(){Stop();}
 }
}
