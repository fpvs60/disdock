using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace DockApp {
 static class IntegrationTests {
  static int assertions;
  static void Assert(bool ok,string label){if(!ok)throw new Exception(label);assertions++;}
  static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("PASS: "+assertions+" controller assertions; mocked PufferPanel, no AWS connection.");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
  static async Task Run(){
   var config=new Settings{ClientId="test-client",ClientSecret="must-not-reach-ui"};var handler=new FakePuffer();var api=new Api("http://127.0.0.1:32000",config,CancellationToken.None,handler);
   using(var c=new DockController(config,api)){
    Assert(Tunnel.FriendlySshError("ssh: connect to host server port 22: Permission denied").Contains("connexion sortante"),"Network denial misclassified as key failure");
    Assert(Tunnel.FriendlySshError("Permission denied (publickey).").Contains("clé"),"Authentication failure classification");
    Assert(!Json.Encode(c.PublicSettings()).Contains("must-not-reach-ui"),"OAuth secret leaked to settings UI");
    Assert(!Json.Encode(c.Snapshot()).Contains("must-not-reach-ui"),"OAuth secret leaked to snapshot");
    await c.Refresh();Assert(c.Bots.Count==2&&c.ApiReady,"API bots not loaded");Assert(c.Selected=="b1","Default selected bot");Assert(c.Logs.Contains("Prêt."),"Console logs missing");
    int calls=handler.Calls;c.ClearConsole("b1");Assert(c.Logs==""&&handler.Calls==calls,"Clear console must be local only");await c.Refresh();Assert(c.Logs=="","Cleared lines reappeared on refresh");
    handler.ConsoleText="Nouvelle ligne\n";handler.ConsoleEpoch++;await c.Refresh();Assert(c.Logs=="Nouvelle ligne\n","New logs missing after clear");
    handler.ConsoleText="Requête en cours\n";handler.ConsoleEpoch++;handler.ConsoleStarted=new TaskCompletionSource<bool>();handler.ConsoleGate=new TaskCompletionSource<bool>();var pending=c.Refresh();await handler.ConsoleStarted.Task;c.ClearConsole("b1");handler.ConsoleGate.SetResult(true);await pending;handler.ConsoleGate=null;Assert(c.Logs=="","In-flight request restored cleared logs");await c.Refresh();Assert(c.Logs=="","Discarded batch cursor was reset");
    handler.ConsoleText="Après clear\n";handler.ConsoleEpoch++;await c.Refresh();Assert(c.Logs=="Après clear\n","Polling stopped after clear");bool stale=false;try{c.ClearConsole("b2");}catch{stale=true;}Assert(stale&&c.Logs!="","Stale clear erased another bot console");
    await c.Select("b2");Assert(c.Selected=="b2","Bot selection");await c.Action("stop");Assert(c.Bots[1].Running==false,"Stop state");await c.Action("start");Assert(c.Bots[1].Running==true,"Start state");await c.Action("restart");Assert(c.Activity.Count>=3,"Activity events");
    var listing=Json.Decode(Json.Encode(await c.Files("")));Assert(Json.Array(Json.Get(listing,"items")).GetEnumerator().MoveNext(),"File listing");
    var file=Json.Decode(Json.Encode(await c.OpenFile("app.py",false)));Assert(Json.Str(file,"text").Contains("salut"),"Editor text");await c.SaveFile(Json.Str(file,"ticket"),"print('updated')\n",null);Assert(Encoding.UTF8.GetString(handler.Files["app.py"]).Contains("updated"),"File save");
    handler.Files["app.py"]=Encoding.UTF8.GetBytes("external change");bool conflict=false;try{await c.SaveFile(Json.Str(file,"ticket"),"stale edit",null);}catch(Exception e){conflict=e.Message.Contains("changé");}Assert(conflict,"Concurrent file edit must be rejected");
    var variables=await c.Variables();string encoded=Json.Encode(variables);Assert(!encoded.Contains("\"value\":\"secret\""),"Variable secret exposed");await c.SaveVariables(new Dictionary<string,object>());Assert(handler.LastDataBody.Contains("secret"),"Unedited secret variable not preserved");
    await c.Command("status");Assert(c.Activity.Exists(x=>x.Contains("Commande")),"Command activity");
    handler.Denied=true;await c.Refresh();Assert(c.Error.Contains("403"),"API errors must be visible");Assert(c.Bots.TrueForAll(x=>x.Running==null),"Stale status must be unknown");
   }
  }
 }
}
