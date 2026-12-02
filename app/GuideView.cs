using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DockApp {
 // Guide d'installation : serveur (existant ou instance EC2), connexion SSH vérifiée, installation de
 // l'agent disdockd par SSH avec enregistrement automatique de ses identifiants, puis premier bot.
 sealed class GuideView : View {
  public override string Title{get{return L.T("Bienvenue dans Disdock","Welcome to Disdock");}}
  public override string Subtitle{get{return L.T("Quelques minutes pour relier votre serveur et lancer votre premier bot.","A few minutes to link your server and run your first bot.");}}
  static readonly string[] StepNames={L.T("Bienvenue","Welcome"),L.T("Serveur","Server"),L.T("Connexion SSH","SSH connection"),L.T("Agent","Agent"),L.T("C’est prêt","Ready")};
  int step;bool ec2,connected,installed,busy;Dictionary<string,string> probe=new Dictionary<string,string>();
  readonly WrapPanel steps=new WrapPanel{Margin=new Thickness(0,0,0,10)};
  readonly ContentControl body=new ContentControl();
  readonly Button back,next,skip;
  readonly FrameworkElement[] pages=new FrameworkElement[5];
  // Connexion
  readonly TextBox host=Ui.Input(),user=Ui.Input("ubuntu"),port=Ui.Input("22"),key=Ui.Input();
  readonly TextBlock sshResult=Ui.T("",12.5,"Secondary"),serverSummary=Ui.T("",13,"Text",true);
  readonly Button test,fixKey;
  // Agent
  readonly Dictionary<string,CheckBox> runtimes=new Dictionary<string,CheckBox>();
  readonly Button install;readonly TextBlock installResult=Ui.T("",12.5,"Secondary");
  readonly TextBox log=new TextBox{IsReadOnly=true,FontFamily=Ui.Mono,FontSize=11.5,Height=210,TextWrapping=TextWrapping.NoWrap,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Ui.Hex("#17211D"),Foreground=Ui.Hex("#D8E4DC"),BorderThickness=new Thickness(0),Padding=new Thickness(12,10,12,10)};
  readonly RadioButton existing=new RadioButton{GroupName="server",IsChecked=true},create=new RadioButton{GroupName="server"};
  readonly FrameworkElement ec2Guide;

  public GuideView(){
   back=Ui.Btn(L.T("← Retour","← Back"),()=>{Go(step-1);return Task.FromResult(0);});
   next=Ui.Btn(L.T("Continuer →","Continue →"),()=>{Go(step+1);return Task.FromResult(0);},"DkPrimary");
   skip=Ui.Btn(L.T("Passer le guide","Skip the guide"),async()=>{await Main.Call("guideDone");Main.Show("settings");},"DkText");
   test=Ui.Btn(L.T("Tester la connexion","Test the connection"),TestConnection,"DkPrimary");
   fixKey=Ui.Btn(L.T("Corriger les permissions de la clé","Fix key permissions"),FixKey);fixKey.Visibility=Visibility.Collapsed;
   install=Ui.Btn(L.T("Installer l’agent","Install the agent"),Install,"DkPrimary");
   foreach(var t in new TextBox[]{host,user,port,key})t.TextChanged+=(o,e)=>{if(!busy){connected=installed=false;Refresh();}};
   host.FontFamily=key.FontFamily=Ui.Mono;
   existing.Content=Choice(L.T("J’ai déjà un serveur Linux","I already have a Linux server"),L.T("Ubuntu, Debian ou Amazon Linux avec systemd, accessible en SSH avec une clé (VPS, instance EC2, serveur maison…).","Ubuntu, Debian or Amazon Linux with systemd, reachable over SSH with a key (VPS, EC2 instance, home server…)."));
   create.Content=Choice(L.T("Je crée une instance AWS EC2","I create an AWS EC2 instance"),L.T("Pas à pas dans la console AWS. Il vous faut un compte AWS.","Step by step in the AWS console. You need an AWS account."));
   ec2Guide=BuildEc2Guide();
   existing.Checked+=(o,e)=>{ec2=false;Refresh();};create.Checked+=(o,e)=>{ec2=true;Refresh();};

   pages[0]=Card(L.T("Ce que fait Disdock","What Disdock does"),Ui.Stack(10,
    Ui.T(L.T("Disdock fait tourner vos bots Discord sur votre propre serveur Linux, chacun isolé dans son service, et vous les pilotez d’ici : console, fichiers, token, modèles prêts à l’emploi et déploiement automatique depuis GitHub.","Disdock runs your Discord bots on your own Linux server, each isolated in its own service, and you drive them from here: console, files, token, ready-made templates and automatic deployment from GitHub."),13,"Text"),
    Ui.H2(L.T("Le guide en 4 étapes","The guide in 4 steps")),
    Bullet("1",L.T("Choisir ou créer le serveur (une instance AWS EC2 par exemple).","Choose or create the server (an AWS EC2 instance for example).")),
    Bullet("2",L.T("Vous y connecter en SSH avec votre clé .pem : rien d’autre n’est ouvert sur internet.","Connect to it over SSH with your .pem key: nothing else is opened to the internet.")),
    Bullet("3",L.T("Installer l’agent disdockd en un clic, avec les langages de vos bots.","Install the disdockd agent in one click, with your bots’ languages.")),
    Bullet("4",L.T("Créer votre premier bot depuis un modèle.","Create your first bot from a template.")),
    Ui.Small(L.T("Vos réglages et secrets restent chiffrés sur ce compte Windows. Vous pourrez rouvrir ce guide depuis Réglages.","Your settings and secrets stay encrypted on this Windows account. You can reopen this guide from Settings."))));

   pages[1]=Ui.Stack(12,Card(L.T("Votre serveur","Your server"),Ui.Stack(8,existing,create)),ec2Guide);

   var keyBrowse=Ui.Btn(L.T("Parcourir","Browse"),()=>{using(var d=new System.Windows.Forms.OpenFileDialog{Filter=L.T("Clé SSH (*.pem)|*.pem|Tous les fichiers|*.*","SSH key (*.pem)|*.pem|All files|*.*")})if(d.ShowDialog(Main.Owner32)==System.Windows.Forms.DialogResult.OK)key.Text=d.FileName;return Task.FromResult(0);});
   var keyRow=new DockPanel();DockPanel.SetDock(keyBrowse,Dock.Right);keyBrowse.Margin=new Thickness(10,0,0,0);keyRow.Children.Add(keyBrowse);keyRow.Children.Add(key);
   var form=new Grid();form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(90)});
   var fh=Ui.Field(L.T("Adresse IP ou nom du serveur","Server IP address or name"),host);var fu=Ui.Field(L.T("Utilisateur","User"),user);var fp=Ui.Field(L.T("Port SSH","SSH port"),port);
   Grid.SetColumn(fu,2);Grid.SetColumn(fp,4);form.Children.Add(fh);form.Children.Add(fu);form.Children.Add(fp);
   pages[2]=Card(L.T("Connexion SSH","SSH connection"),Ui.Stack(12,
    Ui.T(L.T("Utilisateur par défaut : ubuntu sur Ubuntu, admin sur Debian, ec2-user sur Amazon Linux. À la première connexion, Disdock vous montre l’empreinte du serveur pour que vous la vérifiiez.","Default user: ubuntu on Ubuntu, admin on Debian, ec2-user on Amazon Linux. On the first connection, Disdock shows you the server fingerprint so you can check it."),12.5,"Secondary"),
    form,Ui.Field(L.T("Clé privée .pem","Private key .pem"),keyRow),Ui.Row(test,fixKey),serverSummary,sshResult));

   var rtRow=new WrapPanel();
   foreach(var r in new[]{new[]{"git","Git",L.T("déploiement GitHub","GitHub deploy")},new[]{"node","Node.js",L.T("JavaScript et TypeScript","JavaScript and TypeScript")},new[]{"python","Python","discord.py"},new[]{"go","Go","discordgo"},new[]{"rust","Rust",L.T("compilation longue","long builds")}}){
    var cb=new CheckBox{Content=r[1]+" · "+r[2],IsChecked=r[0]=="git"||r[0]=="node",Margin=new Thickness(0,0,18,6)};runtimes[r[0]]=cb;rtRow.Children.Add(cb);}
   pages[3]=Card(L.T("Installer l’agent disdockd","Install the disdockd agent"),Ui.Stack(12,
    Ui.T(L.T("Disdock lance par SSH le script d’installation publié sur GitHub (binaire vérifié par empreinte SHA-256), installe les langages choisis avec le gestionnaire de paquets du serveur, puis enregistre ici l’identifiant et le secret de l’agent. Le secret n’est jamais affiché.","Disdock runs over SSH the install script published on GitHub (binary checked by SHA-256), installs the chosen languages with the server package manager, then saves the agent id and secret here. The secret is never shown."),12.5,"Secondary"),
    Ui.T(L.T("Langages à installer sur le serveur","Languages to install on the server"),12.5,"Text",true),rtRow,Ui.Row(install),installResult,log));

   pages[4]=Card(L.T("Votre serveur est prêt","Your server is ready"),Ui.Stack(10,
    Ui.T(L.T("L’agent tourne et Disdock a enregistré ses accès. Prochaines étapes :","The agent is running and Disdock saved its access. Next steps:"),13,"Text"),
    Bullet("1",L.T("Mes bots → « Ajouter un bot » → choisissez un modèle (Node.js, Python…).","My bots → “Add a bot” → choose a template (Node.js, Python…).")),
    Bullet("2",L.T("Collez le token du bot (Discord Developer Portal → votre application → Bot → Reset Token) dans Configuration.","Paste the bot token (Discord Developer Portal → your application → Bot → Reset Token) in Configuration.")),
    Bullet("3",L.T("« Installer les dépendances », puis Démarrer. Pour déployer votre code, liez un dépôt dans « Déploiement GitHub ».","“Install dependencies”, then Start. To deploy your code, link a repository in “GitHub deploy”.")),
    Ui.Row(Ui.Btn(L.T("Se connecter et ouvrir mes bots","Connect and open my bots"),Finish,"DkPrimary"),Ui.Btn(L.T("Portail développeur Discord ↗","Discord Developer Portal ↗"),()=>Open("https://discord.com/developers/applications"),"DkText"))));

   var footer=new DockPanel{Margin=new Thickness(0,16,0,0)};DockPanel.SetDock(skip,Dock.Left);footer.Children.Add(skip);
   var nav=Ui.Row(back,next);nav.HorizontalAlignment=HorizontalAlignment.Right;footer.Children.Add(nav);
   Root=Ui.Stack(0,steps,body,footer);
   Go(0);
  }

  static Task Open(string url){System.Diagnostics.Process.Start(url);return Task.FromResult(0);}
  static UIElement Choice(string title,string text){return Ui.Stack(2,Ui.T(title,13.5,"Text",true,false),Ui.Small(text));}
  static UIElement Bullet(string n,string text){
   var d=new DockPanel{Margin=new Thickness(0,0,0,2)};var b=new Border{Width=22,Height=22,CornerRadius=new CornerRadius(11),Background=Ui.B("Soft"),Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Top,Child=new TextBlock{Text=n,FontSize=11.5,FontWeight=FontWeights.SemiBold,Foreground=Ui.B("Primary"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
   DockPanel.SetDock(b,Dock.Left);d.Children.Add(b);d.Children.Add(Ui.T(text,13,"Text"));return d;
  }
  static FrameworkElement Card(string title,UIElement content){
   return new Border{Background=Ui.B("Panel"),BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Padding=new Thickness(20,18,20,18),Child=Ui.Stack(10,Ui.H2(title),content)};
  }
  FrameworkElement BuildEc2Guide(){
   var open=Ui.Btn(L.T("Ouvrir la console AWS EC2 ↗","Open the AWS EC2 console ↗"),()=>Open("https://console.aws.amazon.com/ec2/home#LaunchInstances:"),"DkPrimary");
   var pricing=Ui.Btn(L.T("Tarifs EC2 ↗","EC2 pricing ↗"),()=>Open("https://aws.amazon.com/ec2/pricing/on-demand/"),"DkText");
   return Card(L.T("Créer l’instance EC2","Create the EC2 instance"),Ui.Stack(8,
    Ui.Row(open,pricing),
    Bullet("1",L.T("Nom : disdock. Image : Ubuntu Server 24.04 LTS.","Name: disdock. Image: Ubuntu Server 24.04 LTS.")),
    Bullet("2",L.T("Type : t3.small (2 Go) conseillé pour plusieurs bots ; t4g.small (processeur ARM) coûte moins cher ; t3.micro (offre gratuite) suffit pour un ou deux petits bots, sans modèle Rust.","Type: t3.small (2 GB) recommended for several bots; t4g.small (ARM processor) costs less; t3.micro (free tier) is enough for one or two small bots, without the Rust template.")),
    Bullet("3",L.T("Paire de clés : « Créer une paire de clés », type ED25519, format .pem. Le fichier se télécharge une seule fois : gardez-le précieusement.","Key pair: “Create key pair”, type ED25519, format .pem. The file downloads only once: keep it safe.")),
    Bullet("4",L.T("Réseau : autorisez le trafic SSH depuis « Mon IP » uniquement. N’ouvrez aucun autre port : Disdock passe par SSH.","Network: allow SSH traffic from “My IP” only. Do not open any other port: Disdock goes through SSH.")),
    Bullet("5",L.T("Stockage : 20 Gio gp3, puis « Lancer l’instance ».","Storage: 20 GiB gp3, then “Launch instance”.")),
    Bullet("6",L.T("Copiez l’« Adresse IPv4 publique » de l’instance. Conseil : associez-lui une IP Elastic pour qu’elle ne change pas après un arrêt.","Copy the instance “Public IPv4 address”. Tip: associate an Elastic IP so it does not change after a stop.")),
    Ui.Small(L.T("Si votre adresse IP change (box internet), mettez à jour la règle SSH « Mon IP » du groupe de sécurité.","If your IP address changes (home router), update the “My IP” SSH rule of the security group."))));
  }

  internal int Step{get{return step;}}
  internal void Go(int n){step=Math.Max(0,Math.Min(4,n));body.Content=pages[step];Refresh();}
  void Refresh(){
   steps.Children.Clear();
   for(int i=0;i<StepNames.Length;i++){
    bool cur=i==step,done=i<step;
    var chip=new Border{CornerRadius=new CornerRadius(14),Padding=new Thickness(10,5,12,5),Margin=new Thickness(0,0,8,6),Background=cur?Ui.B("Primary"):done?Ui.B("Soft"):Brushes.Transparent,BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(cur?0:1)};
    chip.Child=new TextBlock{Text=(done?"✓ ":(i+1)+"  ")+StepNames[i],FontSize=12,Foreground=cur?Brushes.White:done?Ui.B("Primary"):Ui.B("Secondary"),FontWeight=cur?FontWeights.SemiBold:FontWeights.Normal};
    steps.Children.Add(chip);
   }
   ec2Guide.Visibility=ec2?Visibility.Visible:Visibility.Collapsed;
   back.Visibility=step==0?Visibility.Hidden:Visibility.Visible;
   next.Visibility=step==4?Visibility.Collapsed:Visibility.Visible;
   next.IsEnabled=!busy&&(step!=2||connected)&&(step!=3||installed);
   test.IsEnabled=install.IsEnabled=!busy;back.IsEnabled=!busy;
   install.Content=probe.ContainsKey("AGENT")&&probe["AGENT"]!="none"?L.T("Mettre à jour l’agent et créer un accès pour ce PC","Update the agent and create an access for this PC"):L.T("Installer l’agent","Install the agent");
  }

  // Valeurs saisies, sous forme de réglages vérifiés.
  Settings Build(){
   string u;string h=SetupScript.NormalizeHost(host.Text,out u);if(u!="")user.Text=u;host.Text=h;
   int p;if(!int.TryParse(port.Text.Trim(),out p))p=0;
   var s=Main.Controller.Config.Clone();s.Host=h;s.User=user.Text.Trim();s.SshPort=p;s.KeyPath=key.Text.Trim().Trim('"');s.RemotePort=7745;
   s.Validate();return s;
  }
  void Log(string line){if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(()=>Log(line)));return;}log.AppendText(SetupScript.Display(line)+"\n");log.ScrollToEnd();}
  System.Windows.Threading.Dispatcher Dispatcher{get{return Root.Dispatcher;}}

  async Task TestConnection(){
   busy=true;connected=false;fixKey.Visibility=Visibility.Collapsed;sshResult.Foreground=Ui.B("Secondary");serverSummary.Text="";Refresh();
   try{
    var s=Build();
    if(!SshTools.IsKnown(s.Host,s.SshPort)){
     sshResult.Text=L.T("Lecture de l’identité du serveur…","Reading the server identity…");
     var keys=await SshTools.Scan(s.Host,s.SshPort,CancellationToken.None);
     string list=string.Join("\n",keys.Select(k=>k.Type+"  "+k.Fingerprint));
     if(!Dialogs.Confirm(Main,L.T("Première connexion à ce serveur","First connection to this server"),
      L.T("Vérifiez que l’une de ces empreintes correspond à celle de votre serveur avant de continuer.\n\n","Check that one of these fingerprints matches your server before continuing.\n\n")+list+
      L.T("\n\nSur AWS : instance → Actions → Surveiller et dépanner → Obtenir le journal système, section « SSH HOST KEY FINGERPRINTS ». Si vous venez de créer l’instance, ce contrôle peut attendre la fin de son démarrage.","\n\nOn AWS: instance → Actions → Monitor and troubleshoot → Get system log, “SSH HOST KEY FINGERPRINTS” section. If you just created the instance, this check may need its boot to finish.")))
     {sshResult.Text=L.T("Connexion annulée : le serveur n’a pas été ajouté aux serveurs de confiance.","Connection cancelled: the server was not added to trusted servers.");return;}
     SshTools.Trust(keys,s.Host,s.SshPort);
    }
    sshResult.Text=L.T("Connexion SSH…","Connecting over SSH…");
    var r=await SshTools.Run(s,SetupScript.Probe,null,CancellationToken.None,TimeSpan.FromSeconds(60));
    if(!r.Ok){
     string why=SshTools.Explain(r.Output);fixKey.Visibility=r.Output.Contains("UNPROTECTED PRIVATE KEY FILE")||r.Output.Contains("bad permissions")?Visibility.Visible:Visibility.Collapsed;
     sshResult.Foreground=Ui.B("Danger");sshResult.Text=(why!=""?why:L.T("La connexion a échoué.","The connection failed."))+"\n"+TextSafety.CleanConsole(r.Output.Trim());return;
    }
    probe=SetupScript.ParseProbe(r.Output);
    ShowProbe();
   }catch(Exception ex){sshResult.Foreground=Ui.B("Danger");sshResult.Text=ex.Message;}
   finally{busy=false;Refresh();}
  }
  void ShowProbe(){
   string v;bool systemd=probe.TryGetValue("SYSTEMD",out v)&&v=="yes",sudo=probe.TryGetValue("SUDO",out v)&&v=="yes",curl=probe.TryGetValue("CURL",out v)&&v=="yes";string agent=probe.TryGetValue("AGENT",out v)?v:"none";
   serverSummary.Text=(probe.TryGetValue("OS",out v)?v:"Linux")+"  ·  systemd "+(systemd?"✓":"✗")+"  ·  sudo "+(sudo?"✓":"✗")+"  ·  "+L.T("agent ","agent ")+(agent=="none"?L.T("non installé","not installed"):agent);
   var problems=new List<string>();
   if(!systemd)problems.Add(L.T("systemd est nécessaire (Ubuntu, Debian, Amazon Linux l’utilisent).","systemd is required (Ubuntu, Debian, Amazon Linux use it)."));
   if(!sudo)problems.Add(L.T("cet utilisateur doit pouvoir utiliser sudo sans mot de passe.","this user must be able to use sudo without a password."));
   if(!curl)problems.Add(L.T("curl est absent du serveur (sudo apt install curl).","curl is missing on the server (sudo apt install curl)."));
   connected=problems.Count==0;
   sshResult.Foreground=connected?Ui.B("Primary"):Ui.B("Danger");
   sshResult.Text=connected?L.T("Connexion réussie. Vous pouvez continuer.","Connected. You can continue."):L.T("Connexion réussie, mais : ","Connected, but: ")+string.Join(" ",problems);
  }
  async Task FixKey(){
   if(!Dialogs.Confirm(Main,L.T("Restreindre l’accès à la clé ?","Restrict access to the key?"),key.Text+L.T("\n\nSeul votre compte Windows pourra lire ce fichier, comme l’exige SSH.","\n\nOnly your Windows account will be able to read this file, as SSH requires.")))return;
   await SshTools.FixKeyPermissions(key.Text.Trim().Trim('"'));fixKey.Visibility=Visibility.Collapsed;
   sshResult.Foreground=Ui.B("Secondary");sshResult.Text=L.T("Permissions corrigées : testez à nouveau la connexion.","Permissions fixed: test the connection again.");
  }

  async Task Install(){
   busy=true;installed=false;installResult.Foreground=Ui.B("Secondary");log.Clear();Refresh();
   try{
    var s=Build();var chosen=runtimes.Where(kv=>kv.Value.IsChecked==true).Select(kv=>kv.Key).ToList();
    installResult.Text=chosen.Count>0?L.T("Installation en cours (les langages peuvent prendre quelques minutes)…","Installing (languages can take a few minutes)…"):L.T("Installation en cours…","Installing…");
    var r=await SshTools.Run(s,SetupScript.Install(chosen),Log,CancellationToken.None,TimeSpan.FromMinutes(25));
    if(!r.Ok){string why=SshTools.Explain(r.Output);throw new Exception((why!=""?why:L.T("L’installation a échoué : voyez le journal ci-dessous.","The install failed: see the log below."))+(r.TimedOut?L.T(" (délai dépassé)"," (timed out)"):""));}
    string id,secret;
    if(!SetupScript.ParseCredentials(r.Output,out id,out secret)){
     Log(L.T("Agent déjà installé : création d’un accès pour ce PC…","Agent already installed: creating an access for this PC…"));
     var r2=await SshTools.Run(s,SetupScript.AddClient(Environment.MachineName),Log,CancellationToken.None,TimeSpan.FromMinutes(2));
     if(!r2.Ok||!SetupScript.ParseCredentials(r2.Output,out id,out secret))throw new Exception(L.T("L’agent n’a pas fourni d’identifiants. Voyez le journal ci-dessous.","The agent gave no credentials. See the log below."));
    }
    var values=new Dictionary<string,object>{{"host",s.Host},{"user",s.User},{"keyPath",s.KeyPath},{"clientId",id},{"secret",secret},{"sshPort",s.SshPort},{"remotePort",7745},{"autoConnect",true},{"clearSecret",false}};
    await Main.Call("settings",values);
    installed=true;installResult.Foreground=Ui.B("Primary");installResult.Text=L.T("Agent installé et accès enregistré dans Disdock.","Agent installed and access saved in Disdock.");
   }catch(Exception ex){installResult.Foreground=Ui.B("Danger");installResult.Text=ex.Message;}
   finally{busy=false;Refresh();}
  }

  async Task Finish(){
   await Main.Call("guideDone");
   if(!Json.Bool(Main.S,"connected")&&!Json.Bool(Main.S,"connecting"))await Main.Call("toggle");
   Main.Show("bots");
  }

  public override void Shown(){
   if(host.Text==""&&!busy){var c=Main.Controller.Config;if(c.Host!="127.0.0.1"&&c.Host!=""){host.Text=c.Host;user.Text=c.User;port.Text=c.SshPort.ToString();key.Text=c.KeyPath;}}
   Refresh();
  }

  // Auto-test : valeurs d'exemple pour afficher chaque étape sans serveur.
  internal void Fixture(){
   busy=true;ec2=true;create.IsChecked=true;host.Text="203.0.113.10";user.Text="ubuntu";key.Text=@"C:\Users\me\Downloads\disdock.pem";busy=false;
   probe=SetupScript.ParseProbe("Linux x86_64\nSYSTEMD=yes\nSUDO=yes\nAGENT=none\nCURL=yes");ShowProbe();
   log.Clear();foreach(var line in new[]{"Installing: git nodejs npm","Languages installed.","Downloading disdockd (amd64)…","First install: creating the app access.","DISDOCK_CLIENT_ID=dd_0123456789abcdef01234567","DISDOCK_CLIENT_SECRET=00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff","disdockd v0.5.0 is running."})Log(line);
   installed=true;installResult.Foreground=Ui.B("Primary");installResult.Text=L.T("Agent installé et accès enregistré dans Disdock.","Agent installed and access saved in Disdock.");
   Refresh();
  }
  internal string LogText{get{return log.Text;}}
 }
}
