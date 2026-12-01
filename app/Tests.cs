using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace DockApp {
 class FakePuffer : HttpMessageHandler {
  public int AuthCount,Calls;public bool FailAuth,Denied,ExpireOnce,FailStats;public string LastBody,LastPath,LastDataBody;public string State="running";
  public long ConsoleEpoch=1234;public string ConsoleText="Prêt.\n";public TaskCompletionSource<bool> ConsoleStarted=null,ConsoleGate=null;
  public Dictionary<string,byte[]> Files=new Dictionary<string,byte[]> {{"app.py",Encoding.UTF8.GetBytes("print('salut')\n")}};
  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
   ct.ThrowIfCancellationRequested();Calls++;string path=req.RequestUri.AbsolutePath;LastPath=path;LastBody=req.Content==null?"":await req.Content.ReadAsStringAsync();
   if(path=="/oauth2/token") {AuthCount++;Check.True(LastBody.Contains("grant_type=client_credentials")&&LastBody.Contains("client_id=test-client"),"OAuth2 form fields");if(FailAuth)return Response(400,"client_secret=must-never-leak");return Response(200,"{\"access_token\":\"test-access\",\"expires_in\":3600}");}
   Check.True(req.Headers.Authorization!=null&&req.Headers.Authorization.ToString()=="Bearer test-access","Bearer header on API requests");
   if(Denied)return Response(403,"password=must-never-leak");if(ExpireOnce){ExpireOnce=false;return Response(401,"");}
   if(path=="/api/servers")return Response(200,req.RequestUri.Query.Contains("page=2")?"{\"servers\":[{\"id\":\"b2\",\"name\":\"Pixel\"}],\"metadata\":{\"paging\":{\"total\":2}}}":"{\"servers\":[{\"id\":\"b1\",\"name\":\"Aurora\"}],\"metadata\":{\"paging\":{\"total\":2}}}");
   if(path.EndsWith("/status"))return Response(200,"{\"running\":"+(State=="running"?"true":"false")+",\"installing\":false}");
   if(path.EndsWith("/stats"))return FailStats?Response(500,""):Response(200,"{\"cpu\":4.25,\"memory\":257949696}");
   if(path.EndsWith("/console")){if(req.Method==HttpMethod.Get){long consoleEpoch=ConsoleEpoch;string consoleText=req.RequestUri.Query=="?time="+consoleEpoch?"":ConsoleText;if(ConsoleGate!=null){ConsoleStarted.TrySetResult(true);await ConsoleGate.Task;}return Response(200,Json.Encode(new {epoch=consoleEpoch,logs=Convert.ToBase64String(Encoding.UTF8.GetBytes(consoleText))}));}return Response(204,"");}
   if(path.EndsWith("/start")||path.EndsWith("/restart")){State="running";return Response(202,"");}if(path.EndsWith("/stop")){State="stopped";return Response(202,"");}
   int k=path.IndexOf("/file/");if(k>=0){string file=Uri.UnescapeDataString(path.Substring(k+6));if(req.Method==HttpMethod.Put){Files[file]=await req.Content.ReadAsByteArrayAsync();return Response(204,"");}if(file=="")return Response(200,"[{\"name\":\"app.py\",\"isFile\":true,\"size\":15}]");if(Files.ContainsKey(file))return new HttpResponseMessage(HttpStatusCode.OK) {Content=new ByteArrayContent(Files[file])};return Response(404,"");}
   if(path.EndsWith("/data")){if(req.Method==HttpMethod.Post)LastDataBody=LastBody;return Response(200,"{\"data\":{\"token\":{\"value\":\"secret\",\"type\":\"string\",\"userEditable\":true}}}");}
   return Response(404,"");
  }
  static HttpResponseMessage Response(int code,string body){return new HttpResponseMessage((HttpStatusCode)code){Content=new StringContent(body,Encoding.UTF8,"application/json")};}
 }
 static class Check {
  public static int Count;
  public static void True(bool b,string name){if(!b)throw new Exception("FAIL: "+name);Count++;}
  public static void Reject(Action action,string name){try{action();}catch{Count++;return;}throw new Exception("FAIL: "+name);}
 }
 static class Tests {
  static int Main(string[] args){try{Run().GetAwaiter().GetResult();Console.WriteLine("PASS: "+Check.Count+" assertions; no live AWS connection.");return 0;}catch(Exception ex){Console.Error.WriteLine(ex.ToString());return 1;}}
  static async Task Run(){
   var settings=new Settings {ClientId="test-client",ClientSecret="s+e&c=r et"};
   var mock=new FakePuffer();using(var api=new Api("http://127.0.0.1:34567",settings,CancellationToken.None,mock)){
    var bots=await api.Bots();Check.True(bots.Count==2&&bots[1].Name=="Pixel","List follows API pagination");Check.True(mock.AuthCount==1,"Token reused across pages");
    await api.Status(bots[0]);Check.True(bots[0].Running==true&&bots[0].Cpu==4.25&&bots[0].Memory==257949696,"Actual stats and state");
    await api.Action(bots[0].Id,"stop");await api.Status(bots[0]);Check.True(bots[0].Running==false,"Stop reflected in state");
    await api.Action(bots[0].Id,"start");await api.Action(bots[0].Id,"restart");Check.True(mock.State=="running","Start and restart");
    var logs=await api.Get(Api.Root("b1")+"/console?time=0");Check.True(TextSafety.ConsoleLogs(logs)=="Prêt.\n","Go byte-array logs decoded from Base64");
    await api.Request("POST",Api.Root("b1")+"/console",Encoding.UTF8.GetBytes("status"),"text/plain");Check.True(mock.LastBody=="status","Console command sent as raw text");
    byte[] uploaded=Encoding.UTF8.GetBytes("print('été')\n");await api.PutFile("b1","dossier/a b.py",uploaded);var back=await api.Request("GET",Api.Root("b1")+"/file/"+Api.FilePath("dossier/a b.py"));Check.True(back.SequenceEqual(uploaded),"File bytes roundtrip, spaces and UTF8");
    var files=await api.Get(Api.Root("b1")+"/file/");Check.True(Json.Array(files).Count()==1&&Json.Bool(Json.Array(files).First(),"isFile"),"Directory is JSON array");
    var data=await api.Get(Api.Root("b1")+"/data");Check.True(Json.Str(Json.Get(Json.Get(data,"data"),"token"),"value")=="secret","Variable payload shape");
    mock.ExpireOnce=true;await api.Get(Api.Root("b1")+"/status");Check.True(mock.AuthCount==2,"401 refreshes token and retries once");
    mock.FailStats=true;await api.Status(bots[0]);Check.True(bots[0].Running==true&&bots[0].Memory==null,"Unavailable stats stay unknown");mock.FailStats=false;
    mock.Denied=true;try{await api.Get(Api.Root("b1")+"/status");throw new Exception("missing error");}catch(Exception ex){Check.True(ex.Message.Contains("403")&&!ex.Message.Contains("must-never-leak"),"Permission errors redact response body");}
   }
   using(var api=new Api("http://127.0.0.1:34567",settings,CancellationToken.None,new FakePuffer {FailAuth=true})) {try{await api.Bots();throw new Exception("missing error");}catch(Exception ex){Check.True(ex.Message.Contains("Authentification")&&!ex.Message.Contains("must-never-leak"),"Auth failure does not expose credentials");}}
   var cts=new CancellationTokenSource();cts.Cancel();using(var api=new Api("http://127.0.0.1:34567",settings,cts.Token,new FakePuffer())){bool canceled=false;try{await api.Bots();}catch(OperationCanceledException){canceled=true;}Check.True(canceled,"Disconnect cancels API requests");}
   Check.True(Api.FilePath("folder/a b.py")=="folder/a%20b.py","Path encoding");Check.Reject(()=>Api.FilePath("../secret"),"Reject traversal");Check.Reject(()=>Api.FilePath("x/../../secret"),"Reject nested traversal");Check.Reject(()=>Api.FilePath("C:/key"),"Reject drive paths");
   Check.True(TextSafety.CleanConsole("\x1b[31mERROR\x1b[0m\ntoken=abc\n").Contains("[masqué]"),"Console secrets redacted");Check.True(!TextSafety.CleanConsole("\x1b[31mERROR").Contains("\x1b"),"ANSI control removed");Check.Reject(()=>TextSafety.Utf8(new byte[]{0,1,2}),"Binary editor rejected");Check.Reject(()=>TextSafety.Utf8(new byte[]{0xff,0xfe}),"Non UTF8 editor rejected");Check.True(TextSafety.Utf8(Encoding.UTF8.GetBytes("été"))=="été","French UTF8 editor");
   string key=Path.Combine(Path.GetTempPath(),"dock-test-"+Guid.NewGuid().ToString("N")+".pem");try{
    File.WriteAllText(key,"TEST FIXTURE ONLY");settings.KeyPath=key;settings.Validate();string arguments=Tunnel.Arguments(settings,34567);Check.True(arguments.Contains("127.0.0.1:34567:127.0.0.1:8080")&&arguments.Contains("StrictHostKeyChecking=yes")&&arguments.Contains("BatchMode=yes"),"Tunnel bound to loopback and host check enforced");settings.Host="-oProxyCommand=whoami";Check.Reject(()=>settings.Validate(),"Reject SSH option injection");settings.Host="http://example.com";Check.Reject(()=>settings.Validate(),"Reject URL as SSH host");settings.Host="127.0.0.1";settings.User="ubuntu;cmd";Check.Reject(()=>settings.Validate(),"Reject username injection");settings.User="ubuntu";settings.RemotePort=0;Check.Reject(()=>settings.Validate(),"Reject invalid port");
   }finally{File.Delete(key);}
   byte[] plain=Encoding.UTF8.GetBytes("local-secret-fixture");byte[] encrypted=ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser);Check.True(!Encoding.UTF8.GetString(encrypted).Contains("local-secret-fixture")&&ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser).SequenceEqual(plain),"Windows DPAPI roundtrip");
   IntPtr job=Native.CreateKillJob();using(var child=new Process {StartInfo=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","ping.exe"),"-n 30 127.0.0.1"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden}}){try{child.Start();Check.True(Native.AssignProcessToJobObject(job,child.Handle),"Child assigned to job");Native.CloseHandle(job);job=IntPtr.Zero;Check.True(child.WaitForExit(5000),"Only owned child killed when job closes");}finally{if(job!=IntPtr.Zero)Native.CloseHandle(job);if(!child.HasExited)child.Kill();}}
  }
 }
}
