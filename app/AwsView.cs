using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace DockApp {
 // Console AWS : raccourcis vers les pages utiles, déjà dans la région du serveur, et l'IP publique
 // actuelle de ce PC (pour la règle SSH « Mon IP » du groupe de sécurité).
 sealed class AwsView : View {
  public override string Title{get{return L.T("Console AWS","AWS console");}}
  public override string Subtitle{get{return L.T("Les pages AWS de votre serveur, en un clic.","Your server's AWS pages, in one click.");}}
  internal static readonly string[][] Regions={
   new[]{"us-east-1",L.T("USA Est (Virginie du Nord)","US East (N. Virginia)")},new[]{"us-east-2",L.T("USA Est (Ohio)","US East (Ohio)")},
   new[]{"us-west-2",L.T("USA Ouest (Oregon)","US West (Oregon)")},new[]{"ca-central-1",L.T("Canada (Centre)","Canada (Central)")},
   new[]{"eu-west-1",L.T("Europe (Irlande)","Europe (Ireland)")},new[]{"eu-west-2",L.T("Europe (Londres)","Europe (London)")},
   new[]{"eu-west-3",L.T("Europe (Paris)","Europe (Paris)")},new[]{"eu-central-1",L.T("Europe (Francfort)","Europe (Frankfurt)")},
   new[]{"eu-north-1",L.T("Europe (Stockholm)","Europe (Stockholm)")},new[]{"ap-southeast-1",L.T("Asie-Pacifique (Singapour)","Asia Pacific (Singapore)")},
   new[]{"ap-northeast-1",L.T("Asie-Pacifique (Tokyo)","Asia Pacific (Tokyo)")},new[]{"sa-east-1",L.T("Amérique du Sud (São Paulo)","South America (São Paulo)")}};
  readonly ComboBox region=new ComboBox{MinWidth=260,HorizontalAlignment=HorizontalAlignment.Left};
  readonly TextBlock ip=Ui.T("—",20,"Text",false,false),ipNote=Ui.Small(""),serverIp=Ui.Small("");
  readonly Button copyIp;bool loading;string current="us-east-1",myIp="";

  // Adresse d'une page de la console EC2 dans une région (page = ancre de la console, ex. « SecurityGroups: »).
  internal static string Ec2(string region,string page){return "https://"+region+".console.aws.amazon.com/ec2/home?region="+region+"#"+page;}
  internal static bool ValidRegion(string r){return Regions.Any(x=>x[0]==r);}

  public AwsView(){
   foreach(var r in Regions)region.Items.Add(r[1]+"  ·  "+r[0]);
   region.SelectionChanged+=async(o,e)=>{if(loading||region.SelectedIndex<0)return;current=Regions[region.SelectedIndex][0];
    await Ui.Run(async()=>{await Main.Call("awsRegion",new Dictionary<string,object>{{"region",current}});});};
   copyIp=Ui.Btn(L.T("Copier","Copy"),()=>{if(myIp!="")Clipboard.SetText(myIp);Main.ShowNotice(L.T("Adresse IP copiée.","IP address copied."));return Task.FromResult(0);});copyIp.IsEnabled=false;
   var regionCard=Ui.Panel(L.T("Région du serveur","Server region"),null,Ui.Stack(8,
    Ui.T(L.T("Choisissez la région où tourne votre instance : les liens ci-dessous s’y ouvrent directement. Une instance n’apparaît que dans sa propre région.","Choose the region where your instance runs: the links below open straight there. An instance only shows in its own region."),12.5,"Secondary"),
    region,serverIp));
   var ipCard=Ui.Panel(L.T("Votre adresse IP publique","Your public IP address"),null,Ui.Stack(8,
    Ui.Row(ip,copyIp),ipNote,
    Ui.Row(Ui.Btn(L.T("Groupes de sécurité ↗","Security groups ↗"),()=>Open("SecurityGroups:"),"DkPrimary"),Ui.Btn(L.T("Actualiser","Refresh"),LoadIp,"DkText"))));
   ipCard.Margin=new Thickness(0,16,0,0);
   var ec2=Card(L.T("Serveur (EC2)","Server (EC2)"),L.T("Démarrer, arrêter ou redémarrer l’instance, lire son journal système (empreintes SSH), gérer ses disques et son adresse.","Start, stop or reboot the instance, read its system log (SSH fingerprints), manage its disks and address."),new[]{
    Link(L.T("Instances","Instances"),()=>Open("Instances:"+(ServerIp()!=""?"search="+ServerIp():""))),
    Link(L.T("Groupes de sécurité","Security groups"),()=>Open("SecurityGroups:")),
    Link(L.T("IP Elastic","Elastic IPs"),()=>Open("Addresses:")),
    Link(L.T("Paires de clés","Key pairs"),()=>Open("KeyPairs:")),
    Link(L.T("Disques (volumes)","Disks (volumes)"),()=>Open("Volumes:")),
    Link(L.T("Tableau de bord EC2","EC2 dashboard"),()=>Open("Home:")),
    Link("CloudShell",()=>Url("https://"+current+".console.aws.amazon.com/cloudshell/home?region="+current))});
   var money=Card(L.T("Coûts et compte","Costs and account"),L.T("Ce que coûte le serveur, les alertes de budget et la sécurité du compte (MFA).","What the server costs, budget alerts and account security (MFA)."),new[]{
    Link(L.T("Facturation","Billing"),()=>Url("https://console.aws.amazon.com/billing/home#/")),
    Link(L.T("Budgets","Budgets"),()=>Url("https://console.aws.amazon.com/costmanagement/home#/budgets")),
    Link(L.T("Coûts par service","Costs by service"),()=>Url("https://console.aws.amazon.com/costmanagement/home#/cost-explorer")),
    Link(L.T("Sécurité du compte (MFA)","Account security (MFA)"),()=>Url("https://console.aws.amazon.com/iam/home#/security_credentials"))});
   ec2.Margin=money.Margin=new Thickness(0,16,0,0);
   Root=Ui.Stack(0,regionCard,ipCard,ec2,money);
  }
  static Button Link(string label,Func<Task> action){var b=Ui.Btn(label+" ↗",action);b.Margin=new Thickness(0,0,8,8);return b;}
  static FrameworkElement Card(string title,string help,Button[] links){
   var row=new WrapPanel();foreach(var b in links)row.Children.Add(b);
   var t=Ui.T(help,12.5,"Secondary");t.Margin=new Thickness(0,0,0,10);
   return Ui.Panel(title,null,Ui.Stack(0,t,row));
  }
  string ServerIp(){string h=Json.Str(Json.Get(Main.S,"settings"),"host");return Regex.IsMatch(h,@"^\d{1,3}(\.\d{1,3}){3}$")&&h!="127.0.0.1"?h:"";}
  Task Open(string page){return Url(Ec2(current,page));}
  Task Url(string url){if(Main!=null&&!Main.Testing)System.Diagnostics.Process.Start(url);return Task.FromResult(0);}

  // IP publique vue par AWS (la même que pour « Mon IP » dans la console).
  async Task LoadIp(){
   if(Main==null||Main.Testing)return;
   ip.Text="…";copyIp.IsEnabled=false;
   try{
    using(var http=new HttpClient{Timeout=TimeSpan.FromSeconds(8)}){
     string text=(await http.GetStringAsync("https://checkip.amazonaws.com")).Trim();
     if(!Regex.IsMatch(text,@"^[0-9a-fA-F:.]{3,45}$"))throw new Exception();
     myIp=text;ip.Text=text;copyIp.IsEnabled=true;
     ipNote.Text=L.T("Si la connexion SSH échoue depuis un autre lieu ou après un changement de box, modifiez la règle SSH du groupe de sécurité de l’instance sur « Mon IP ».","If SSH fails from another place or after your internet box changed, set the SSH rule of the instance security group to “My IP”.");
    }
   }catch{ip.Text="—";ipNote.Text=L.T("Adresse introuvable : vérifiez la connexion internet.","Address not found: check the internet connection.");}
  }
  internal void Fixture(string address){myIp=address;ip.Text=address;copyIp.IsEnabled=true;ipNote.Text=L.T("Exemple d’auto-test.","Self-test sample.");}

  public override void Shown(){Render();if(myIp=="")Ui.Run(LoadIp);}
  public override void Render(){
   var c=Json.Get(Main.S,"settings");string r=Json.Str(c,"awsRegion");if(!ValidRegion(r))r=AwsGuide.Region;
   if(r!=current||region.SelectedIndex<0){loading=true;current=r;region.SelectedIndex=Array.FindIndex(Regions,x=>x[0]==r);loading=false;}
   string s=ServerIp();serverIp.Text=s!=""?L.T("Serveur relié : ","Linked server: ")+s+L.T(" — le lien Instances le recherche directement."," — the Instances link searches for it."):L.T("Aucun serveur relié pour l’instant.","No server linked yet.");
  }
 }
}
