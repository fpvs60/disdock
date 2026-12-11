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
  string[] StepNames{get{return new[]{L.T("Bienvenue","Welcome"),L.T("Serveur","Server"),wsl?L.T("Ce PC","This PC"):L.T("Connexion SSH","SSH connection"),L.T("Agent","Agent"),L.T("C’est prêt","Ready")};}}
  int step;bool ec2,wsl,connected,installed,busy;Dictionary<string,string> probe=new Dictionary<string,string>();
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
  readonly RadioButton existing=new RadioButton{GroupName="server",IsChecked=true},create=new RadioButton{GroupName="server"},onThisPc=new RadioButton{GroupName="server"};
  // Sur ce PC : machine WSL2 préparée par Disdock.
  readonly TextBox wslFolder=Ui.Input(WslHost.DefaultFolder);readonly CheckBox wslAuto=new CheckBox{Content=L.T("Démarrer mes bots à l’ouverture de session Windows","Start my bots when I sign in to Windows"),IsChecked=true};
  readonly Button wslPrepare;readonly TextBlock wslResult=Ui.T("",12.5,"Secondary");FrameworkElement wslPage;CancellationTokenSource wslCancel;
  readonly TextBox wslLog=new TextBox{Visibility=Visibility.Collapsed,IsReadOnly=true,FontFamily=Ui.Mono,FontSize=11.5,Height=150,TextWrapping=TextWrapping.NoWrap,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Ui.Hex("#17211D"),Foreground=Ui.Hex("#D8E4DC"),BorderThickness=new Thickness(0),Padding=new Thickness(12,10,12,10)};
  readonly FrameworkElement ec2Guide;internal readonly AwsGuide Aws;
  // Connexion automatique : clé retrouvée, attente du démarrage de l'instance, IP à autoriser.
  readonly TextBlock keyInfo=Ui.T("",12,"Secondary");readonly Button findKey,cancelWait,openSg;CancellationTokenSource waitCancel;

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
   Aws=new AwsGuide(Open);Aws.Finished+=()=>Go(2);ec2Guide=Aws.Root;
   findKey=Ui.Btn(L.T("Retrouver ma clé","Find my key"),()=>{FindKey(true);return Task.FromResult(0);},"DkText");
   cancelWait=Ui.Btn(L.T("Arrêter d’attendre","Stop waiting"),()=>{if(waitCancel!=null)waitCancel.Cancel();return Task.FromResult(0);},"DkText");cancelWait.Visibility=Visibility.Collapsed;
   openSg=Ui.Btn(L.T("Groupes de sécurité AWS ↗","AWS security groups ↗"),()=>Open("https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#SecurityGroups:"),"DkText");openSg.Visibility=Visibility.Collapsed;
   onThisPc.Content=Choice(L.T("Sur ce PC Windows (WSL2)","On this Windows PC (WSL2)"),L.T("Gratuit, rien à louer : Disdock installe un Ubuntu léger dans Windows (WSL2) et vos bots y tournent tant que le PC est allumé et votre session ouverte. Idéal pour essayer ou pour un PC qui reste allumé.","Free, nothing to rent: Disdock installs a light Ubuntu inside Windows (WSL2) and your bots run there while the PC is on and you are signed in. Great to try it out or for a PC that stays on."));
   existing.Checked+=(o,e)=>{ec2=false;SetWsl(false);};create.Checked+=(o,e)=>{ec2=true;SetWsl(false);};onThisPc.Checked+=(o,e)=>{ec2=false;SetWsl(true);};
   wslPrepare=Ui.Btn(L.T("Préparer ce PC","Prepare this PC"),PrepareWsl,"DkPrimary");
   var folderBrowse=Ui.Btn(L.T("Parcourir","Browse"),()=>{using(var d=new System.Windows.Forms.FolderBrowserDialog{Description=L.T("Dossier vide pour la machine WSL de Disdock (4 Go libres au moins)","Empty folder for the Disdock WSL machine (at least 4 GB free)")})if(d.ShowDialog(Main.Owner32)==System.Windows.Forms.DialogResult.OK)wslFolder.Text=System.IO.Path.Combine(d.SelectedPath,"Disdock-WSL");return Task.FromResult(0);});
   var folderRow=new DockPanel();DockPanel.SetDock(folderBrowse,Dock.Right);folderBrowse.Margin=new Thickness(10,0,0,0);folderRow.Children.Add(folderBrowse);folderRow.Children.Add(wslFolder);wslFolder.FontFamily=Ui.Mono;
   wslPage=Card(L.T("Préparer ce PC","Prepare this PC"),Ui.Stack(12,
    Ui.T(L.T("Disdock vérifie WSL (et l’installe si besoin, avec votre accord administrateur), télécharge Ubuntu 24.04 LTS depuis le catalogue officiel de Microsoft en vérifiant son empreinte SHA-256, puis crée une machine « Disdock » avec systemd. Elle est isolée de Windows : ni vos disques ni vos programmes Windows ne sont accessibles aux bots.","Disdock checks WSL (and installs it if needed, with your administrator approval), downloads Ubuntu 24.04 LTS from Microsoft’s official catalog and checks its SHA-256, then creates a “Disdock” machine with systemd. It is isolated from Windows: bots cannot reach your drives or Windows programs."),12.5,"Secondary"),
    Ui.Field(L.T("Dossier de la machine (environ 2 Go, puis la taille de vos bots)","Machine folder (about 2 GB, plus your bots)"),folderRow),wslAuto,
    Ui.Small(L.T("Pré-requis : Windows 10 (2004 ou plus) ou Windows 11, virtualisation activée dans le BIOS. Les bots s’arrêtent quand le PC s’éteint ou se met en veille.","Requirements: Windows 10 (2004 or later) or Windows 11, virtualization enabled in the BIOS. Bots stop when the PC shuts down or sleeps.")),
    Ui.Row(wslPrepare),wslResult,wslLog));

   pages[0]=Card(L.T("Ce que fait Disdock","What Disdock does"),Ui.Stack(10,
    Ui.T(L.T("Disdock fait tourner vos bots Discord sur votre propre serveur Linux, chacun isolé dans son service, et vous les pilotez d’ici : console, fichiers, token, modèles prêts à l’emploi et déploiement automatique depuis GitHub.","Disdock runs your Discord bots on your own Linux server, each isolated in its own service, and you drive them from here: console, files, token, ready-made templates and automatic deployment from GitHub."),13,"Text"),
    Ui.H2(L.T("Le guide en 4 étapes","The guide in 4 steps")),
    Bullet("1",L.T("Choisir où tournent les bots : un serveur Linux (une instance AWS EC2 par exemple) ou ce PC Windows avec WSL2.","Choose where the bots run: a Linux server (an AWS EC2 instance for example) or this Windows PC with WSL2.")),
    Bullet("2",L.T("S’y connecter : en SSH avec votre clé .pem, ou en préparant ce PC. Rien d’autre n’est ouvert sur internet.","Connect to it: over SSH with your .pem key, or by preparing this PC. Nothing else is opened to the internet.")),
    Bullet("3",L.T("Installer l’agent disdockd en un clic, avec les langages de vos bots.","Install the disdockd agent in one click, with your bots’ languages.")),
    Bullet("4",L.T("Créer votre premier bot depuis un modèle.","Create your first bot from a template.")),
    Ui.Small(L.T("Vos réglages et secrets restent chiffrés sur ce compte Windows. Vous pourrez rouvrir ce guide depuis Réglages.","Your settings and secrets stay encrypted on this Windows account. You can reopen this guide from Settings."))));

   pages[1]=Ui.Stack(12,Card(L.T("Où tourneront vos bots ?","Where will your bots run?"),Ui.Stack(8,existing,create,onThisPc)),ec2Guide);

   var keyBrowse=Ui.Btn(L.T("Parcourir","Browse"),()=>{using(var d=new System.Windows.Forms.OpenFileDialog{Filter=L.T("Clé SSH (*.pem)|*.pem|Tous les fichiers|*.*","SSH key (*.pem)|*.pem|All files|*.*")})if(d.ShowDialog(Main.Owner32)==System.Windows.Forms.DialogResult.OK)key.Text=d.FileName;return Task.FromResult(0);});
   var keyRow=new DockPanel();DockPanel.SetDock(keyBrowse,Dock.Right);keyBrowse.Margin=new Thickness(10,0,0,0);keyRow.Children.Add(keyBrowse);DockPanel.SetDock(findKey,Dock.Right);findKey.Margin=new Thickness(10,0,0,0);keyRow.Children.Add(findKey);keyRow.Children.Add(key);
   var form=new Grid();form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(90)});
   var fh=Ui.Field(L.T("Adresse IPv4 publique (ou IP Elastic) du serveur","Server public IPv4 address (or Elastic IP)"),host);var fu=Ui.Field(L.T("Utilisateur","User"),user);var fp=Ui.Field(L.T("Port SSH","SSH port"),port);
   Grid.SetColumn(fu,2);Grid.SetColumn(fp,4);form.Children.Add(fh);form.Children.Add(fu);form.Children.Add(fp);
   pages[2]=Card(L.T("Connexion SSH","SSH connection"),Ui.Stack(12,
    Ui.T(L.T("Collez l’adresse de votre serveur : Disdock retrouve la clé .pem que vous venez de télécharger, la range à l’abri, attend que l’instance ait fini de démarrer et se connecte. Utilisateur : ubuntu sur Ubuntu (admin sur Debian, ec2-user sur Amazon Linux).","Paste your server address: Disdock finds the .pem key you just downloaded, stores it safely, waits for the instance to finish booting and connects. User: ubuntu on Ubuntu (admin on Debian, ec2-user on Amazon Linux)."),12.5,"Secondary"),
    form,Ui.Field(L.T("Clé privée .pem","Private key .pem"),keyRow),keyInfo,Ui.Row(test,cancelWait,fixKey,openSg),serverSummary,sshResult));

   var rtRow=new WrapPanel();
   foreach(var r in new[]{new[]{"git","Git",L.T("déploiement GitHub","GitHub deploy")},new[]{"node","Node.js",L.T("JavaScript et TypeScript","JavaScript and TypeScript")},new[]{"python","Python","discord.py"},new[]{"go","Go","discordgo"},new[]{"rust","Rust",L.T("compilation longue","long builds")}}){
    var cb=new CheckBox{Content=r[1]+" · "+r[2],IsChecked=r[0]=="git"||r[0]=="node",Margin=new Thickness(0,0,18,6)};runtimes[r[0]]=cb;rtRow.Children.Add(cb);}
   pages[3]=Card(L.T("Installer l’agent disdockd","Install the disdockd agent"),Ui.Stack(12,
    Ui.T(L.T("Disdock lance sur le serveur (ou dans la machine WSL) le script d’installation publié sur GitHub (binaire vérifié par empreinte SHA-256), installe les langages choisis avec son gestionnaire de paquets, puis enregistre ici l’identifiant et le secret de l’agent. Le secret n’est jamais affiché.","Disdock runs on the server (or in the WSL machine) the install script published on GitHub (binary checked by SHA-256), installs the chosen languages with its package manager, then saves the agent id and secret here. The secret is never shown."),12.5,"Secondary"),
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
  // Clé .pem : celle qui vient d'être téléchargée depuis AWS (dossier Téléchargements, 7 derniers jours).
  internal void FindKey(bool userAsked){
   if(!userAsked&&key.Text.Trim()!="")return;
   var found=KeyFiles.Recent(KeyFiles.Downloads,TimeSpan.FromDays(7),DateTime.UtcNow);
   if(found.Count==0){keyInfo.Text=userAsked?L.T("Aucune clé .pem récente dans Téléchargements : utilisez « Parcourir ».","No recent .pem key in Downloads: use “Browse”."):"";return;}
   key.Text=found[0];
   keyInfo.Text=L.T("Clé trouvée dans Téléchargements : ","Key found in Downloads: ")+System.IO.Path.GetFileName(found[0])+(found.Count>1?L.T(" (la plus récente des "," (the newest of ")+found.Count+")":"")+L.T(". Elle sera copiée dans votre dossier .ssh avec des droits réservés à votre compte.",". It will be copied into your .ssh folder, readable by your account only.");
  }

  internal int Step{get{return step;}}
  internal void Go(int n){step=Math.Max(0,Math.Min(4,n));body.Content=step==2&&wsl?wslPage:pages[step];if(step==2&&!wsl&&Main!=null&&!Main.Testing)FindKey(false);Refresh();}
  void SetWsl(bool on){if(wsl!=on){wsl=on;connected=installed=false;probe.Clear();}if(Main!=null&&!Main.Testing&&!busy)Ui.Run(()=>Main.Call("hostingMode",new Dictionary<string,object>{{"mode",on?"wsl":"ssh"}}));Refresh();}
  // Auto-test : affiche l'option « Sur ce PC » ou revient à l'exemple EC2.
  internal void Local(bool on){busy=true;if(on)onThisPc.IsChecked=true;else create.IsChecked=true;busy=false;}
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
   // Pendant le guide AWS, son propre bouton mène la marche ; celui-ci sert à qui a déjà son instance.
   bool awsOpen=step==1&&ec2&&!Aws.Complete;
   next.Style=Ui.S(awsOpen?"DkButton":"DkPrimary");next.Content=awsOpen?L.T("J’ai déjà mon instance →","I already have my instance →"):L.T("Continuer →","Continue →");
   test.IsEnabled=install.IsEnabled=findKey.IsEnabled=wslPrepare.IsEnabled=wslFolder.IsEnabled=wslAuto.IsEnabled=!busy;back.IsEnabled=!busy;
   install.Content=probe.ContainsKey("AGENT")&&probe["AGENT"]!="none"?L.T("Mettre à jour l’agent et créer un accès pour ce PC","Update the agent and create an access for this PC"):L.T("Installer l’agent","Install the agent");
  }

  // Valeurs saisies, sous forme de réglages vérifiés.
  Settings Build(){
   if(wsl){var w=Main.Controller.Config.Clone();w.Mode="wsl";w.WslDistro=WslHost.DefaultDistro;w.RemotePort=7745;w.Validate();return w;}
   string u;string h=SetupScript.NormalizeHost(host.Text,out u);if(u!="")user.Text=u;host.Text=h;
   int p;if(!int.TryParse(port.Text.Trim(),out p))p=0;
   var s=Main.Controller.Config.Clone();s.Host=h;s.User=user.Text.Trim();s.SshPort=p;s.KeyPath=key.Text.Trim().Trim('"');s.RemotePort=7745;
   s.Validate();return s;
  }
  void Log(string line){if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(()=>Log(line)));return;}log.AppendText(SetupScript.Display(line)+"\n");log.ScrollToEnd();}
  System.Windows.Threading.Dispatcher Dispatcher{get{return Root.Dispatcher;}}
  void WslLog(string line){if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(()=>WslLog(line)));return;}wslLog.Visibility=Visibility.Visible;wslLog.AppendText(TextSafety.CleanConsole(WslHost.Clean(line))+"\n");wslLog.ScrollToEnd();}
  void WslStatus(string text){if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(()=>WslStatus(text)));return;}wslResult.Foreground=Ui.B("Secondary");wslResult.Text=text;}

  // Sur ce PC : WSL, machine Ubuntu « Disdock », systemd, puis passage à l'installation de l'agent.
  async Task PrepareWsl(){
   busy=true;connected=false;wslLog.Clear();Refresh();wslCancel=new CancellationTokenSource();
   try{
    string folder=wslFolder.Text.Trim().Trim('"');
    var setup=new WslSetup{Folder=folder,Autostart=wslAuto.IsChecked==true,Exe=System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName,Log=WslLog,Status=WslStatus};
    string outcome=await setup.Run(wslCancel.Token);
    if(outcome=="needs-wsl"){
     if(!Dialogs.Confirm(Main,L.T("Installer WSL ?","Install WSL?"),L.T("WSL (le sous-système Windows pour Linux) n’est pas installé. Disdock va lancer « wsl --install --no-distribution » dans une fenêtre administrateur (Windows vous demandera l’autorisation).\n\nUn redémarrage de Windows est souvent nécessaire ensuite : rouvrez alors Disdock, le guide reprendra ici.","WSL (Windows Subsystem for Linux) is not installed. Disdock will run “wsl --install --no-distribution” in an administrator window (Windows will ask for permission).\n\nA Windows restart is often needed afterwards: then open Disdock again, the guide resumes here."))){WslStatus(L.T("WSL n’a pas été installé.","WSL was not installed."));return;}
     WslStatus(L.T("Installation de WSL (fenêtre administrateur)…","Installing WSL (administrator window)…"));WslLog("wsl --install --no-distribution");
     int code=await WslHost.Elevated("--install --no-distribution");WslLog("code "+code);
     outcome=code==0?await setup.Run(wslCancel.Token):"reboot";
     if(outcome=="needs-wsl")outcome="reboot";
    }
    if(outcome=="reboot"){wslResult.Foreground=Ui.B("Primary");wslResult.Text=L.T("WSL est installé. Redémarrez Windows, puis rouvrez Disdock et cliquez à nouveau sur « Préparer ce PC ».","WSL is installed. Restart Windows, then open Disdock again and click “Prepare this PC” again.");return;}
    WslStatus(L.T("Vérification de la machine…","Checking the machine…"));
    var r=await SshTools.Run(Build(),SetupScript.Probe,WslLog,CancellationToken.None,TimeSpan.FromSeconds(90));
    if(!r.Ok)throw new Exception(L.T("La machine WSL ne répond pas : ","The WSL machine does not answer: ")+WslHost.Clean(r.Output).Trim());
    probe=SetupScript.ParseProbe(r.Output);ShowProbe();wslResult.Foreground=sshResult.Foreground;wslResult.Text=connected?L.T("Ce PC est prêt : machine WSL « Disdock » démarrée avec systemd.","This PC is ready: the “Disdock” WSL machine is running with systemd."):sshResult.Text;
    if(connected&&!Main.Testing){await Task.Delay(1500);if(step==2){busy=false;Go(3);}}
   }catch(Exception ex){string why=WslHost.Explain(ex.Message);wslResult.Foreground=Ui.B("Danger");wslResult.Text=why!=""&&!ex.Message.StartsWith(why)?why+"\n\n"+ex.Message:ex.Message;}
   finally{busy=false;Refresh();}
  }

  // Rend la clé utilisable par SSH sans manipulation : copie dans ~/.ssh/disdock, droits réservés.
  async Task SecureKey(){
   string current=key.Text.Trim().Trim('"');
   if(current==""){FindKey(true);current=key.Text.Trim();}
   if(current==""||!System.IO.File.Exists(current))throw new Exception(L.T("Choisissez la clé .pem téléchargée depuis AWS (bouton « Retrouver ma clé » ou « Parcourir »).","Choose the .pem key downloaded from AWS (“Find my key” or “Browse”)."));
   string safe=KeyFiles.InSafeFolder(current)?current:KeyFiles.CopyToSafeFolder(current,KeyFiles.SafeFolder);
   await SshTools.FixKeyPermissions(safe);
   if(safe!=current){busy=true;key.Text=safe;keyInfo.Text=L.T("Clé rangée dans ","Key stored in ")+safe+L.T(" (lisible par votre compte Windows seulement). L’original reste dans Téléchargements : vous pouvez le supprimer.",", readable by your Windows account only. The original stays in Downloads: you can delete it.");}
  }

  // Une instance qui vient de démarrer met une à deux minutes à ouvrir SSH : on réessaie pendant 3 minutes.
  async Task<List<HostKey>> WaitForServer(Settings s){
   waitCancel=new CancellationTokenSource();cancelWait.Visibility=Visibility.Visible;
   var deadline=DateTime.UtcNow.AddMinutes(3);int attempt=0;
   try{
    while(true){
     attempt++;List<HostKey> keys=null;
     try{keys=await SshTools.Scan(s.Host,s.SshPort,waitCancel.Token);}
     catch(OperationCanceledException){throw new Exception(L.T("Attente arrêtée.","Waiting stopped."));}
     catch(Exception){if(DateTime.UtcNow>=deadline)throw;}
     if(keys!=null)return keys;
     var left=deadline-DateTime.UtcNow;
     sshResult.Text=L.T("Le serveur ne répond pas encore (il termine peut-être son démarrage). Nouvel essai dans 10 s · tentative ","The server does not answer yet (it may still be booting). Trying again in 10 s · attempt ")+attempt+" · "+L.T("encore ","")+(int)left.TotalMinutes+":"+left.Seconds.ToString("00")+L.T(""," left");
     await Task.Delay(10000,waitCancel.Token).ContinueWith(t=>{});
     if(waitCancel.IsCancellationRequested)throw new Exception(L.T("Attente arrêtée.","Waiting stopped."));
    }
   }finally{cancelWait.Visibility=Visibility.Collapsed;}
  }

  // Connexion impossible : le plus souvent l'IP de la box a changé depuis la règle « Mon IP ».
  async Task<string> IpHint(){
   string ip=await PublicAddress.Current();openSg.Visibility=Visibility.Visible;
   return ip==""?L.T("Vérifiez que l’instance est « En cours d’exécution » et que son groupe de sécurité autorise SSH depuis votre adresse IP actuelle.","Check that the instance is “Running” and that its security group allows SSH from your current IP address.")
    :L.T("Votre adresse IP publique actuelle est ","Your current public IP address is ")+ip+L.T(". Elle doit figurer dans la règle SSH du groupe de sécurité de l’instance (Groupes de sécurité → votre groupe → Modifier les règles entrantes → source « Mon adresse IP »). Vérifiez aussi que l’instance est « En cours d’exécution ».",". It must be in the SSH rule of the instance security group (Security groups → your group → Edit inbound rules → source “My IP”). Also check that the instance is “Running”.");
  }

  async Task TestConnection(){
   busy=true;connected=false;fixKey.Visibility=openSg.Visibility=Visibility.Collapsed;sshResult.Foreground=Ui.B("Secondary");serverSummary.Text="";Refresh();
   try{
    if(!Main.Testing){sshResult.Text=L.T("Préparation de la clé…","Preparing the key…");await SecureKey();}
    var s=Build();
    if(!SshTools.IsKnown(s.Host,s.SshPort)){
     sshResult.Text=L.T("Lecture de l’identité du serveur…","Reading the server identity…");
     List<HostKey> keys=null;string unreachable=null;
     try{keys=await WaitForServer(s);}
     catch(Exception ex){unreachable=ex.Message;}
     if(unreachable!=null){string hint=await IpHint();sshResult.Foreground=Ui.B("Danger");sshResult.Text=unreachable+"\n\n"+hint;return;}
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
     if(why==""&&(r.TimedOut||r.Output.Contains("timed out")||r.Output.Contains("Connection refused")))why=await IpHint();
     sshResult.Foreground=Ui.B("Danger");sshResult.Text=(why!=""?why:L.T("La connexion a échoué.","The connection failed."))+"\n"+TextSafety.CleanConsole(r.Output.Trim());return;
    }
    probe=SetupScript.ParseProbe(r.Output);
    ShowProbe();
    // Tout est bon : on enchaîne sur l'installation de l'agent.
    if(connected&&!Main.Testing){sshResult.Text+=L.T(" Passage à l’installation de l’agent…"," Moving on to the agent install…");await Task.Delay(1500);if(step==2){busy=false;Go(3);}}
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
    var values=new Dictionary<string,object>{{"host",s.Host},{"user",s.User},{"keyPath",s.KeyPath},{"clientId",id},{"secret",secret},{"sshPort",s.SshPort},{"remotePort",7745},{"autoConnect",true},{"clearSecret",false},{"mode",s.Mode},{"wslDistro",s.WslDistro}};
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
   if(!busy&&!Main.Testing&&Main.Controller.Config.IsWsl()&&onThisPc.IsChecked!=true){busy=true;onThisPc.IsChecked=true;busy=false;}
   if(host.Text==""&&!busy){var c=Main.Controller.Config;if(c.Host!="127.0.0.1"&&c.Host!=""){host.Text=c.Host;user.Text=c.User;port.Text=c.SshPort.ToString();key.Text=c.KeyPath;}}
   Refresh();
  }

  // Auto-test : valeurs d'exemple pour afficher chaque étape sans serveur.
  internal void Fixture(){
   busy=true;ec2=true;create.IsChecked=true;host.Text="203.0.113.10";user.Text="ubuntu";key.Text=@"C:\Users\me\.ssh\disdock\disdock.pem";busy=false;
   keyInfo.Text=L.T("Clé rangée dans ","Key stored in ")+key.Text+L.T(" (lisible par votre compte Windows seulement). L’original reste dans Téléchargements : vous pouvez le supprimer.",", readable by your Windows account only. The original stays in Downloads: you can delete it.");
   probe=SetupScript.ParseProbe("Linux x86_64\nSYSTEMD=yes\nSUDO=yes\nAGENT=none\nCURL=yes");ShowProbe();
   log.Clear();foreach(var line in new[]{"Installing: git nodejs npm","Languages installed.","Downloading disdockd (amd64)…","First install: creating the app access.","DISDOCK_CLIENT_ID=dd_0123456789abcdef01234567","DISDOCK_CLIENT_SECRET=00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff","disdockd v0.5.0 is running."})Log(line);
   installed=true;installResult.Foreground=Ui.B("Primary");installResult.Text=L.T("Agent installé et accès enregistré dans Disdock.","Agent installed and access saved in Disdock.");
   Refresh();
  }
  internal string LogText{get{return log.Text;}}
 }
}
