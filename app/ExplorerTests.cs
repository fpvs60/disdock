using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace DockApp {
 sealed class ExplorerFake : HttpMessageHandler {
  public Dictionary<string,byte[]> Files=new Dictionary<string,byte[]>(StringComparer.Ordinal);
  public HashSet<string> Dirs=new HashSet<string>(StringComparer.Ordinal){""};
  public Dictionary<string,double> Sizes=new Dictionary<string,double>();
  public List<string> Events=new List<string>();public string FailWrite,CorruptWrite,ChangeSource;
  public ExplorerFake(){Dirs.Add("docs");Dirs.Add("docs/empty");Dirs.Add("target");Files["app.py"]=Encoding.UTF8.GetBytes("print('hello')\n");Files["docs/data.json"]=Encoding.UTF8.GetBytes("{}");}
  static HttpResponseMessage Response(int code,string text){return new HttpResponseMessage((HttpStatusCode)code){Content=new StringContent(text,Encoding.UTF8,"application/json")};}
  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel){
   cancel.ThrowIfCancellationRequested();string path=request.RequestUri.AbsolutePath;if(path=="/oauth2/token")return Response(200,"{\"access_token\":\"fixture\",\"expires_in\":3600}");
   const string prefix="/api/servers/b1/file/";if(!path.StartsWith(prefix))return Response(404,"");string file=Uri.UnescapeDataString(path.Substring(prefix.Length));Events.Add(request.Method+" "+file);
   if(request.Method==HttpMethod.Get){
    if(Dirs.Contains(file)){var children=new List<object>();foreach(string dir in Dirs.Where(d=>d!=""&&FileExplorer.Parent(d)==file))children.Add(new{name=FileExplorer.Leaf(dir),isFile=false,size=0});foreach(var item in Files.Where(p=>FileExplorer.Parent(p.Key)==file))children.Add(new{name=FileExplorer.Leaf(item.Key),isFile=true,size=Sizes.ContainsKey(item.Key)?Sizes[item.Key]:(double)item.Value.Length});return Response(200,Json.Encode(children));}
    byte[] bytes;if(!Files.TryGetValue(file,out bytes))return Response(404,"");if(ChangeSource!=null&&file.StartsWith("target/")){Files[ChangeSource]=Encoding.UTF8.GetBytes("changed externally");ChangeSource=null;}return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)};
   }
   if(request.Method==HttpMethod.Put){if(file==FailWrite)return Response(500,"");if(request.RequestUri.Query=="?folder=true"){Dirs.Add(file);return Response(204,"");}byte[] body=await request.Content.ReadAsByteArrayAsync();Files[file]=file==CorruptWrite?Encoding.UTF8.GetBytes("corrupted"):body;return Response(204,"");}
   if(request.Method==HttpMethod.Delete){foreach(string key in Files.Keys.Where(p=>FileExplorer.Within(p,file)).ToArray())Files.Remove(key);foreach(string dir in Dirs.Where(p=>FileExplorer.Within(p,file)).ToArray())Dirs.Remove(dir);return Response(204,"");}
   return Response(404,"");
  }
 }
 static class ExplorerTests {
  static int count;
  static void Assert(bool value,string label){if(!value)throw new Exception(label);count++;}
  static async Task Reject(Func<Task> action,string label){try{await action();}catch{count++;return;}throw new Exception(label);}
  static async Task With(Func<ExplorerFake,FileExplorer,Task> action){var fake=new ExplorerFake();using(var api=new Api("http://127.0.0.1:12345",new Settings{ClientId="fixture",ClientSecret="fixture"},CancellationToken.None,fake)){var service=new FileExplorer(api,"b1",()=>{});await action(fake,service);}}
  static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("PASS: "+count+" Explorer assertions; in-memory files only.");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static async Task Run(){
   await Reject(()=>Task.FromResult(FileExplorer.Normalize("../outside")),"traversal accepted");await Reject(()=>Task.FromResult(FileExplorer.Normalize("C:/outside")),"drive path accepted");await Reject(()=>Task.FromResult(FileExplorer.Normalize("/",false)),"root accepted");await Reject(()=>Task.FromResult(FileExplorer.Name("a/b")),"invalid leaf accepted");
   Assert(FileExplorer.Roots(new[]{"docs","docs/data.json"}).SequenceEqual(new[]{"docs"}),"overlapping selection");
   await With(async(fake,service)=>{var list=await service.List("");Assert(!list[0].IsFile&&list.Last().Name=="app.py","folder-first listing");await service.MakeDirectory("new");Assert(fake.Dirs.Contains("new"),"mkdir");await Reject(()=>service.MakeDirectory("docs"),"existing mkdir should fail");});
   await With(async(fake,service)=>{await service.Transfer(new[]{"app.py"},"target",false);Assert(fake.Files["app.py"].SequenceEqual(fake.Files["target/app.py"]),"file copy integrity");Assert(fake.Files.ContainsKey("app.py"),"copy deleted source");await service.Transfer(new[]{"app.py"},"",false);Assert(fake.Files.ContainsKey("app - Copie.py"),"same folder duplicate name");});
   await With(async(fake,service)=>{await service.Transfer(new[]{"docs"},"target",false);Assert(fake.Dirs.Contains("target/docs/empty")&&fake.Files.ContainsKey("target/docs/data.json"),"recursive copy including empty directories");});
   await With(async(fake,service)=>{await service.Transfer(new[]{"app.py"},"",true,"main.py");Assert(fake.Files.ContainsKey("main.py")&&!fake.Files.ContainsKey("app.py"),"rename");int verified=fake.Events.FindIndex(e=>e=="GET main.py"),deleted=fake.Events.FindIndex(e=>e=="DELETE app.py");Assert(verified>=0&&deleted>verified,"delete before target verification");});
   await With(async(fake,service)=>{await service.Transfer(new[]{"docs"},"target",true);Assert(!fake.Dirs.Contains("docs")&&fake.Files.ContainsKey("target/docs/data.json"),"folder move");});
   await With(async(fake,service)=>{await Reject(()=>service.Transfer(new[]{"docs"},"docs/empty",true),"self move accepted");Assert(!fake.Events.Any(e=>e.StartsWith("PUT ")||e.StartsWith("DELETE ")),"self move wrote data");await Reject(()=>service.Delete(new[]{"/"}),"root deletion accepted");});
   await With(async(fake,service)=>{fake.Files["target/app.py"]=new byte[]{1};await Reject(()=>service.Transfer(new[]{"app.py"},"target",true),"overwrite accepted");Assert(fake.Files["target/app.py"].SequenceEqual(new byte[]{1})&&fake.Files.ContainsKey("app.py"),"collision changed data");});
   await With(async(fake,service)=>{fake.FailWrite="target/app.py";await Reject(()=>service.Transfer(new[]{"app.py"},"target",true),"write failure accepted");Assert(fake.Files.ContainsKey("app.py")&&!fake.Events.Any(e=>e.StartsWith("DELETE ")),"write failure deleted source");});
   await With(async(fake,service)=>{fake.CorruptWrite="target/app.py";await Reject(()=>service.Transfer(new[]{"app.py"},"target",true),"corrupt target accepted");Assert(fake.Files.ContainsKey("app.py")&&!fake.Events.Any(e=>e.StartsWith("DELETE ")),"corrupt target deleted source");});
   await With(async(fake,service)=>{fake.ChangeSource="app.py";await Reject(()=>service.Transfer(new[]{"app.py"},"target",true),"concurrent source change accepted");Assert(fake.Files.ContainsKey("app.py")&&!fake.Events.Any(e=>e.StartsWith("DELETE ")),"changed source deleted");});
   await With(async(fake,service)=>{fake.Sizes["app.py"]=21*1024*1024;await Reject(()=>service.Transfer(new[]{"app.py"},"target",false),"oversize accepted");Assert(!fake.Events.Any(e=>e.StartsWith("PUT ")),"oversize wrote target");});
   await With(async(fake,service)=>{await service.Delete(new[]{"docs","docs/data.json"});Assert(!fake.Dirs.Contains("docs")&&!fake.Files.ContainsKey("docs/data.json"),"recursive delete");Assert(fake.Events.Count(e=>e.StartsWith("DELETE "))==1,"nested item deleted twice");});
  }
 }
}
