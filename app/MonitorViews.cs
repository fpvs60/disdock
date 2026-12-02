using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DockApp {
 public sealed class ProcRow {public string Name{get;set;}public long Pid{get;set;}public double? Cpu{get;set;}public double? Memory{get;set;}public string State{get;set;}
  public string CpuText{get{return MonitorView.Percent(Cpu);}}public string MemoryText{get{return MonitorView.Bytes(Memory);}}}

 // ================= Supervision (performances et processus du serveur AWS) =================
 sealed class MonitorView : View {
  public override string Title{get{return L.T("Supervision","Monitoring");}}
  public override string Subtitle{get{return L.T("Les performances de votre serveur, en temps réel.","Your server performance, in real time.");}}
  static readonly string[][] Metrics={new[]{"cpu",L.T("Processeur","Processor"),L.T("Capacité totale","Total capacity")},new[]{"memory",L.T("Mémoire","Memory"),L.T("Utilisation physique","Physical usage")},new[]{"disk",L.T("Disque système","System disk"),L.T("Espace occupé","Space used")},new[]{"network",L.T("Réseau","Network"),L.T("Débits cumulés","Cumulated throughput")}};
  object current;readonly List<object> history=new List<object>();double? lastTime;string metric="memory",tab="performance",sortKey="cpu";int sortDir=-1;
  readonly TextBlock host=Ui.H2(L.T("Votre serveur AWS","Your server")),state=Ui.Small(L.T("Connectez AWS pour lire ses performances.","Connect to the server to read its performance.")),metricTitle=Ui.T(L.T("Mémoire","Memory"),15,"Text",true),metricSub=Ui.Small(L.T("Utilisation physique","Physical usage")),metricValue=Ui.T("—",20,"Text",true,false),scale=Ui.Small("100 %"),chartEmpty=Ui.Small(L.T("En attente de mesures réelles","Waiting for real metrics")),memCaption=Ui.Small(L.T("Aucune mesure mémoire","No memory metric")),procCount=Ui.Small(L.T("Aucune mesure reçue","No metric received")),procEmpty=Ui.Small("");
  readonly Badge signal=new Badge(L.T("Collecte indisponible","Collection unavailable"),"off");readonly Button pause;readonly Dictionary<string,Button> tabs=new Dictionary<string,Button>();
  readonly StackPanel resources=new StackPanel();readonly Canvas chart=new Canvas{Height=200,ClipToBounds=true,Background=Brushes.Transparent};readonly Border memUsed=new Border{Background=Ui.B("Primary"),CornerRadius=new CornerRadius(4),HorizontalAlignment=HorizontalAlignment.Left,Width=0};
  readonly Grid memBar=new Grid{Height=10};readonly UniformGrid details=new UniformGrid{Columns=3};readonly FrameworkElement perf,procs;readonly TextBox search=Ui.Input();
  readonly ListView procList=new ListView{BorderThickness=new Thickness(0),MaxHeight=520};readonly DispatcherTimer staleTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};

  public MonitorView(){
   pause=Ui.Btn(L.T("Mettre en pause","Pause"),async()=>Update(await Main.Call("monitorToggle",new Dictionary<string,object>{{"enabled",current!=null&&Json.Get(current,"enabled") is bool&&!Json.Bool(current,"enabled")}})));
   var right=Ui.Row(signal,pause);var top=new DockPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(right,Dock.Right);top.Children.Add(right);top.Children.Add(Ui.Stack(2,host,state));
   var tabRow=new StackPanel{Orientation=Orientation.Horizontal};
   foreach(var t in new[]{new[]{"performance",L.T("Performances","Performance")},new[]{"processes",L.T("Processus","Processes")}}){string k=t[0];var b=new Button{Content=t[1],Style=Ui.S("DkTab")};b.Click+=(o,e)=>{tab=k;Render2();};tabs[k]=b;tabRow.Children.Add(b);}
   var tabLine=new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,0,0,1),Child=tabRow,Margin=new Thickness(0,0,0,14)};
   // Performances
   memBar.Children.Add(new Border{Background=Ui.B("Soft"),CornerRadius=new CornerRadius(4)});memBar.Children.Add(memUsed);
   var head=new DockPanel();DockPanel.SetDock(metricValue,Dock.Right);head.Children.Add(metricValue);head.Children.Add(Ui.Stack(2,metricTitle,metricSub));
   var labels=new DockPanel{Margin=new Thickness(0,10,0,4)};DockPanel.SetDock(scale,Dock.Right);labels.Children.Add(scale);labels.Children.Add(Ui.Small(L.T("Utilisation","Usage")));
   var chartBox=new Grid();chartBox.Children.Add(new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Child=chart});chartEmpty.HorizontalAlignment=HorizontalAlignment.Center;chartEmpty.VerticalAlignment=VerticalAlignment.Center;chartBox.Children.Add(chartEmpty);
   chart.SizeChanged+=(o,e)=>DrawChart();
   var time=new DockPanel{Margin=new Thickness(0,4,0,12)};var now=Ui.Small(L.T("Maintenant","Now"));DockPanel.SetDock(now,Dock.Right);time.Children.Add(now);time.Children.Add(Ui.Small(L.T("60 secondes","60 seconds")));
   var mem=Ui.Stack(6,Ui.T(L.T("Composition de la mémoire","Memory breakdown"),12.5,"Text",true),memBar,memCaption);mem.Margin=new Thickness(0,0,0,14);
   var main=Ui.Stack(0,head,labels,chartBox,time,mem,details);
   var pg=new Grid();pg.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(250)});pg.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(18)});pg.ColumnDefinitions.Add(new ColumnDefinition());
   pg.Children.Add(resources);Grid.SetColumn(main,2);pg.Children.Add(main);perf=pg;
   // Processus
   search.TextChanged+=(o,e)=>ProcessList();search.ToolTip=L.T("Rechercher un nom ou un PID","Search a name or a PID");search.Width=260;
   var ptools=new DockPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(search,Dock.Right);ptools.Children.Add(search);procCount.VerticalAlignment=VerticalAlignment.Center;ptools.Children.Add(procCount);
   var gv=new GridView();
   foreach(var c in new[]{new[]{"name",L.T("Nom du processus","Process name"),"Name","300"},new[]{"pid","PID","Pid","90"},new[]{"cpu","CPU","CpuText","90"},new[]{"memory",L.T("Mémoire","Memory"),"MemoryText","120"},new[]{"",L.T("État","State"),"State","120"}}){
    var h=new GridViewColumnHeader{Content=c[1],Tag=c[0],HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(8,4,8,4)};
    gv.Columns.Add(new GridViewColumn{Header=h,Width=double.Parse(c[3],CultureInfo.InvariantCulture),CellTemplate=(DataTemplate)XamlReader.Parse("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><TextBlock Text='{Binding "+c[2]+"}'/></DataTemplate>")});
   }
   procList.View=gv;procList.AddHandler(GridViewColumnHeader.ClickEvent,new RoutedEventHandler((o,e)=>{var h=e.OriginalSource as GridViewColumnHeader;if(h==null||(string)h.Tag=="")return;string k=(string)h.Tag;sortDir=sortKey==k?-sortDir:k=="name"?1:-1;sortKey=k;ProcessList();}));
   procs=Ui.Stack(0,ptools,procList,procEmpty,Ui.T(L.T("Lecture seule. CPU rapporté à la capacité totale du serveur. Mémoire résidente (RSS) : les pages partagées ne doivent pas être additionnées. Jusqu’à 500 processus. Les arguments et variables des processus ne sont pas lus.","Read-only. CPU relative to the total server capacity. Resident memory (RSS): shared pages must not be added up. Up to 500 processes. Process arguments and variables are not read."),11.5,"Secondary"));
   ((FrameworkElement)procs).Visibility=Visibility.Collapsed;
   var shell=Ui.Card(Ui.Stack(0,top,tabLine,perf,procs));
   Root=shell;
   staleTimer.Tick+=(o,e)=>{if(current!=null&&Json.Bool(current,"available")&&!Fresh()){var d=(Dictionary<string,object>)current;d["available"]=false;d["error"]=L.T("Les mesures ne sont plus actualisées. Vérifiez la connexion SSH.","Metrics are no longer updated. Check the SSH connection.");Render2();}};staleTimer.Start();
   Render2();
  }

  // ---------- Formats ----------
  public static string Percent(double? x){return x.HasValue&&!double.IsNaN(x.Value)?Ui.Num(x.Value,1)+" %":"—";}
  public static string Bytes(double? n){if(!n.HasValue||double.IsNaN(n.Value))return "—";double v=n.Value;int i=0;while(v>=1024&&i<4){v/=1024;i++;}return Ui.Num(v,i>0?1:0)+" "+new[]{L.T("o","B"),L.T("Kio","KiB"),L.T("Mio","MiB"),L.T("Gio","GiB"),L.T("Tio","TiB")}[i];}
  static double? N(object s,string k){var v=Json.Get(s,k);if(v==null)return null;double d;return double.TryParse(Convert.ToString(v,CultureInfo.InvariantCulture),NumberStyles.Any,CultureInfo.InvariantCulture,out d)?(double?)d:null;}
  static double? Ratio(double? a,double? b){return a.HasValue&&b.HasValue&&b.Value>0?(double?)Math.Max(0,Math.Min(100,a.Value/b.Value*100)):null;}
  static double? Value(object s,string key){return key=="cpu"?N(s,"cpu"):key=="memory"?Ratio(N(s,"memory_used"),N(s,"memory_total")):key=="disk"?Ratio(N(s,"disk_used"),N(s,"disk_total")):N(s,"network_receive");}
  string Summary(object s,string key){return key=="cpu"?Percent(N(s,"cpu")):key=="memory"?Bytes(N(s,"memory_used"))+" / "+Bytes(N(s,"memory_total")):key=="disk"?Percent(Ratio(N(s,"disk_used"),N(s,"disk_total"))):"↓ "+Bytes(N(s,"network_receive"))+"/s  ↑ "+Bytes(N(s,"network_send"))+"/s";}
  bool Fresh(){if(current==null||!Json.Bool(current,"available"))return false;DateTime d;return DateTime.TryParse(Json.Str(current,"updatedAt"),CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out d)&&(DateTime.UtcNow-d).TotalSeconds<12;}

  // ---------- Données ----------
  public void Update(object data){
   if(data==null){Render2();return;}
   var sample=Json.Get(data,"sample");
   if(Json.Str(data,"source")!=Json.Str(current,"source")||(sample!=null&&lastTime.HasValue&&Json.Num(sample,"time")<lastTime.Value)){history.Clear();lastTime=null;}
   current=data;
   if(Json.Bool(data,"available")&&sample!=null&&(!lastTime.HasValue||Json.Num(sample,"time")!=lastTime.Value)){
    double t=Json.Num(sample,"time");
    if(lastTime.HasValue&&t-lastTime.Value>6)history.Add(new Dictionary<string,object>{{"time",lastTime.Value+0.001}});
    lastTime=t;history.Add(sample);history.RemoveAll(s=>t-Json.Num(s,"time")>60);while(history.Count>100)history.RemoveAt(0);
   }
   Render2();
  }
  public override void Render(){} // rendu piloté par Update (toutes les 3 s)

  void Render2(){
   bool live=Fresh();var s=current==null?null:Json.Get(current,"sample");
   bool paused=current!=null&&Json.Get(current,"enabled") is bool&&!Json.Bool(current,"enabled");
   signal.Set(live?L.T("Mesures en direct","Live metrics"):paused?L.T("Collecte en pause","Collection paused"):L.T("Collecte indisponible","Collection unavailable"),live?"":"off");
   state.Text=live?L.T("Serveur AWS · SSH chiffré · actualisation toutes les 3 secondes","Your server · encrypted SSH · refreshed every 3 seconds"):Json.Str(current,"error")!=""?Json.Str(current,"error"):L.T("Connectez le serveur AWS pour afficher ses performances.","Connect to the server to see its performance.");
   pause.Content=paused?L.T("Reprendre","Resume"):L.T("Mettre en pause","Pause");host.Text=live?Json.Str(s,"host"):L.T("Votre serveur AWS","Your server");
   foreach(var kv in tabs)kv.Value.Tag=kv.Key==tab?"current":null;perf.Visibility=tab=="performance"?Visibility.Visible:Visibility.Collapsed;procs.Visibility=tab=="processes"?Visibility.Visible:Visibility.Collapsed;
   // Ressources
   resources.Children.Clear();
   foreach(var m in Metrics){string key=m[0];
    var spark=new Canvas{Width=86,Height=34,ClipToBounds=true};DrawSeries(spark,key,86,34,true);
    var txt=Ui.Stack(1,Ui.T(m[1],12.5,"Text",true,false),Ui.T(live?Summary(s,key):L.T("En attente","Waiting"),11.5,"Text",false,false),Ui.Small(m[2]));txt.Margin=new Thickness(10,0,0,0);
    var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Child=spark});row.Children.Add(txt);
    var b=new Button{Content=row,Style=Ui.S("DkButton"),HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(10,8,10,8),Margin=new Thickness(0,0,0,8),Background=key==metric?Ui.B("Soft"):Ui.B("Panel"),BorderBrush=key==metric?Ui.Hex("#9EBFB1"):Ui.B("Line")};
    b.Click+=(o,e)=>{metric=key;Render2();};resources.Children.Add(b);}
   var entry=Metrics.First(x=>x[0]==metric);metricTitle.Text=entry[1];metricSub.Text=entry[2];metricValue.Text=live?Summary(s,metric):"—";
   DrawChart();chartEmpty.Visibility=live&&history.Count>0?Visibility.Collapsed:Visibility.Visible;chartEmpty.Text=live?L.T("Première mesure…","First metric…"):L.T("En attente de mesures réelles","Waiting for real metrics");
   details.Children.Clear();
   if(s!=null){double up=Json.Num(s,"uptime");int hours=(int)(up/3600),days=hours/24;
    foreach(var d in new[]{new[]{L.T("Processus","Processes"),Json.Get(s,"process_count")==null?"—":Json.Str(s,"process_count")},new[]{L.T("Processeurs logiques","Logical processors"),Json.Get(s,"cores")==null?"—":Json.Str(s,"cores")},new[]{L.T("Depuis le démarrage","Since boot"),days+L.T(" j "," d ")+(hours%24)+" h"},new[]{L.T("Mémoire disponible","Available memory"),Bytes(N(s,"memory_available"))},new[]{L.T("Swap utilisé","Swap used"),Bytes(N(s,"swap_used"))},new[]{L.T("Disque disponible","Available disk"),Bytes(N(s,"disk_available"))}}){
     var c=new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,8,8),Child=Ui.Stack(2,Ui.Small(d[0]),Ui.T(d[1],14,"Text",true,false))};details.Children.Add(c);}}
   double frac=live&&N(s,"memory_total")>0?(Ratio(N(s,"memory_used"),N(s,"memory_total"))??0):0;memBar.SizeChanged-=MemSize;memBar.SizeChanged+=MemSize;memUsed.Tag=frac;MemSize(null,null);
   memCaption.Text=live?Bytes(N(s,"memory_used"))+L.T(" utilisés · "," used · ")+Bytes(N(s,"memory_available"))+L.T(" disponibles"," available"):L.T("Aucune mesure mémoire","No memory metric");
   ProcessList();
  }
  void MemSize(object o,SizeChangedEventArgs e){double f=memUsed.Tag is double?(double)memUsed.Tag:0;memUsed.Width=Math.Max(0,memBar.ActualWidth*f/100);}

  double Max(string key){return key=="network"?Math.Max(1024,history.SelectMany(s=>new[]{N(s,"network_receive")??0,N(s,"network_send")??0}).DefaultIfEmpty(0).Max()):100;}
  void DrawChart(){
   chart.Children.Clear();double w=chart.ActualWidth,h=chart.ActualHeight;if(w<=0||h<=0)return;
   for(int i=0;i<=20;i++){double x=w*i/20;chart.Children.Add(new Line{X1=x,Y1=0,X2=x,Y2=h,Stroke=Ui.Hex("#EEF2EE"),StrokeThickness=1});}
   for(int i=0;i<=6;i++){double y=h*i/6;chart.Children.Add(new Line{X1=0,Y1=y,X2=w,Y2=y,Stroke=Ui.Hex("#EEF2EE"),StrokeThickness=1});}
   DrawSeries(chart,metric,w,h,false);scale.Text=metric=="network"?Bytes(Max("network"))+"/s":"100 %";
  }
  // Une courbe par série ; les trous (aucune mesure pendant plus de 6 s) coupent la ligne.
  void DrawSeries(Canvas target,string key,double w,double h,bool small){
   double max=Max(key);Func<object,double?> get=s=>Value(s,key);
   Action<Func<object,double?>,bool> series=(sel,send)=>{
    var seg=new PointCollection();
    Action flush=()=>{if(seg.Count==0)return;var stroke=send?Ui.Hex("#B7791F"):Ui.B("Primary");
     if(!small&&seg.Count>1){var fill=new PointCollection(seg);fill.Insert(0,new Point(seg[0].X,h));fill.Add(new Point(seg[seg.Count-1].X,h));target.Children.Add(new Polygon{Points=fill,Fill=new SolidColorBrush(Color.FromArgb(send?(byte)18:(byte)30,send?(byte)183:(byte)8,send?(byte)121:(byte)127,send?(byte)31:(byte)107))});}
     target.Children.Add(new Polyline{Points=seg,Stroke=stroke,StrokeThickness=small?1.4:2});seg=new PointCollection();};
    foreach(var s in history){var n=sel(s);if(!n.HasValue){flush();continue;}double t=Json.Num(s,"time");double x=w-((lastTime??t)-t)*(w/60.0);double y=h-Math.Min(1,Math.Max(0,n.Value/max))*(h*0.96);seg.Add(new Point(x,y));}
    flush();};
   series(get,false);if(key=="network")series(s=>N(s,"network_send"),true);
  }
  void ProcessList(){
   bool live=Fresh();var s=current==null?null:Json.Get(current,"sample");string q=search.Text.ToLowerInvariant();
   var rows=live?Json.Array(Json.Get(s,"processes")).Select(p=>new ProcRow{Name=Json.Str(p,"name"),Pid=(long)Json.Num(p,"pid"),Cpu=N(p,"cpu"),Memory=N(p,"memory"),State=StateName(Json.Str(p,"state"))}).ToList():new List<ProcRow>();
   rows=rows.Where(p=>(p.Name+" "+p.Pid).ToLowerInvariant().Contains(q)).ToList();
   Comparison<ProcRow> cmp=(a,b)=>{int v=sortKey=="name"?string.Compare(a.Name,b.Name,StringComparison.CurrentCulture):sortKey=="pid"?a.Pid.CompareTo(b.Pid):sortKey=="cpu"?(a.Cpu??-1).CompareTo(b.Cpu??-1):(a.Memory??-1).CompareTo(b.Memory??-1);v*=sortDir;return v!=0?v:a.Pid.CompareTo(b.Pid);};
   rows.Sort(cmp);procList.ItemsSource=rows;
   procEmpty.Visibility=rows.Count>0?Visibility.Collapsed:Visibility.Visible;procEmpty.Text=live?L.T("Aucun processus ne correspond à la recherche.","No process matches the search."):L.T("Connectez AWS pour afficher ses processus.","Connect to the server to see its processes.");
   procCount.Text=live?Json.Str(s,"process_count")+L.T(" processus"," processes")+(Json.Num(s,"inaccessible")>0?" · "+Json.Str(s,"inaccessible")+L.T(" non lisibles"," unreadable"):""):L.T("Aucune mesure reçue","No metric received");
  }
  static string StateName(string st){switch(st){case "R":return L.T("Actif","Active");case "S":return L.T("En attente","Waiting");case "D":return "E/S";case "T":return L.T("Suspendu","Suspended");case "Z":return L.T("Terminé","Terminated");}return st;}

  // Auto-test : 20 mesures fictives et deux processus (dont un nom hostile).
  internal void Fixture(){
   history.Clear();lastTime=null;
   current=new Dictionary<string,object>{{"source","preview"}}; // même source : l'historique d'essai est conservé
   for(int i=0;i<20;i++){var d=Sample(i*3,20+Math.Sin(i/3.0)*7,(2.8+Math.Sin(i/4.0)*0.2)*1073741824);history.Add(d);}lastTime=57;
   Update(new Dictionary<string,object>{{"source","preview"},{"available",true},{"enabled",true},{"updatedAt",DateTime.UtcNow.ToString("o")},{"sample",Sample(60,23,3.0*1073741824)}});
  }
  static Dictionary<string,object> Sample(double t,double cpu,double used){return new Dictionary<string,object>{{"time",t},{"host","my-server"},{"cores",2},{"cpu",cpu},{"memory_total",8.0*1073741824},{"memory_used",used},{"memory_available",8.0*1073741824-used},{"swap_used",0},{"disk_total",30.0*1073741824},{"disk_used",11.0*1073741824},{"disk_available",19.0*1073741824},{"network_receive",18000.0},{"network_send",5000.0},{"uptime",123456},{"process_count",2},{"processes",new object[]{new Dictionary<string,object>{{"pid",42},{"name","python3"},{"cpu",8.0},{"memory",157286400.0},{"state","S"}},new Dictionary<string,object>{{"pid",43},{"name","<script>bad</script>"},{"cpu",2.0},{"memory",10485760.0},{"state","S"}}}}};}
  internal string MetricText{get{return metricValue.Text;}}
  internal int ProcessCount{get{var l=procList.ItemsSource as List<ProcRow>;return l==null?0:l.Count;}}
  internal void ShowProcesses(){tab="processes";Render2();}
 }

 // ================= Mises à jour de Disdock =================
 sealed class UpdatesView : View {
  public override string Title{get{return L.T("Mises à jour","Updates");}}
  public override string Subtitle{get{return L.T("Nouvelles versions de Disdock, vérifiées avant installation.","New Disdock versions, verified before install.");}}
  readonly TextBlock status=Ui.T("",12.5,"SoftText"),current=new TextBlock{FontSize=21},available=new TextBlock{FontSize=21};
  readonly TextBox repository=Ui.Input("fpvs60/disdock");readonly PasswordBox token=new PasswordBox();
  readonly CheckBox checkAtStartup=new CheckBox{Content=L.T("Vérifier à l’ouverture et toutes les 15 minutes","Check on startup and every 15 minutes"),IsChecked=true},
   installOnClose=new CheckBox{Content=L.T("Installer automatiquement à la fermeture","Install automatically on close"),IsChecked=true},
   clearToken=new CheckBox{Content=L.T("Effacer le jeton","Clear token")};
  readonly Button save,check,install,notes;readonly TextBlock tokenHint=Ui.Small("");object last;bool dirty;
  public UpdatesView(){
   token.Style=Ui.S("DkPassword");
   foreach(var c in new[]{checkAtStartup,installOnClose,clearToken})c.Click+=(o,e)=>dirty=true;repository.TextChanged+=(o,e)=>dirty=true;token.PasswordChanged+=(o,e)=>dirty=true;
   save=Ui.Btn(L.T("Enregistrer","Save"),async()=>{var data=new Dictionary<string,object>{{"repository",repository.Text},{"token",token.Password},{"clearToken",clearToken.IsChecked==true},{"checkAtStartup",checkAtStartup.IsChecked==true},{"installOnClose",installOnClose.IsChecked==true}};
    Update(await Main.Call("deploySave",data));dirty=false;token.Clear();clearToken.IsChecked=false;Main.ShowNotice(L.T("Préférences enregistrées.","Preferences saved."));});
   check=Ui.Btn(L.T("Rechercher une mise à jour","Check for updates"),async()=>Update(await Main.Call("deployCheck")));
   install=Ui.Btn(L.T("Installer et relancer","Install and restart"),async()=>{
    if(last==null||!Json.Bool(last,"ready"))return;
    if(!Dialogs.Confirm(Main,L.T("Installer Disdock ","Install Disdock ")+Json.Str(last,"available")+" ?",L.T("Disdock va se fermer et relancer la nouvelle version. Vos réglages et secrets sont conservés ; en cas d’échec au démarrage, la version précédente est restaurée.","Disdock will close and restart on the new version. Your settings and secrets are kept; if the new version fails to start, the previous one is restored.")))return;
    await Main.Call("deployInstall");},"DkPrimary");
   notes=Ui.Btn(L.T("Notes de version ↗","Release notes ↗"),()=>Main.Call("deployOpen"),"DkText");
   var versions=Ui.Columns(18,Ui.Stack(2,Ui.Small(L.T("Installée","Installed")),current),Ui.Stack(2,Ui.Small(L.T("Disponible","Available")),available));
   var note=new Border{Background=Ui.B("Soft"),CornerRadius=new CornerRadius(9),Padding=new Thickness(12,8,12,8),Child=status};
   var advanced=new Expander{Header=Ui.T(L.T("Avancé : dépôt et jeton (forks, dépôt privé)","Advanced: repository and token (forks, private repo)"),12.5,"Secondary",false,false),
    Content=Ui.Stack(10,Ui.Field(L.T("Dépôt GitHub des publications","GitHub repository for releases"),repository),Ui.Stack(4,Ui.Field(L.T("Jeton GitHub (dépôt privé seulement)","GitHub token (private repository only)"),token),tokenHint),Ui.Row(clearToken))};
   var body=Ui.Stack(12,versions,note,Ui.Row(check,install,notes),Ui.Separator(),Ui.Row(checkAtStartup,installOnClose),advanced,Ui.Row(save),
    Ui.T(L.T("Chaque archive est vérifiée par son empreinte SHA-256 publiée par GitHub avant d’être installée.","Every archive is checked against its SHA-256 digest published by GitHub before it is installed."),12,"Secondary"));
   Root=Ui.Panel(L.T("Disdock","Disdock"),null,body);
  }
  public void Update(object s){
   if(s==null)return;last=s;status.Text=Json.Str(s,"status");current.Text=Json.Str(s,"current");
   string av=Json.Str(s,"available");available.Text=av==""?"—":av;bool busy=Json.Bool(s,"busy");
   check.IsEnabled=save.IsEnabled=!busy;install.IsEnabled=Json.Bool(s,"ready")&&!busy;
   if(!dirty){repository.Text=Json.Str(s,"repository");checkAtStartup.IsChecked=Json.Bool(s,"checkAtStartup");installOnClose.IsChecked=Json.Bool(s,"installOnClose");
    tokenHint.Text=Json.Bool(s,"hasToken")?L.T("Jeton enregistré : laisser vide pour le conserver.","Token saved: leave empty to keep it."):L.T("Inutile pour le dépôt public.","Not needed for the public repository.");dirty=false;}
  }
  internal bool TokenEmpty{get{return token.Password=="";}}
 }
}
