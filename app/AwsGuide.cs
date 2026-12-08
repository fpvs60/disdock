using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DockApp {
 // Création pas à pas d'une instance AWS EC2 pour héberger des bots Discord, pensée pour un débutant :
 // une étape par écran, des boutons qui ouvrent directement la bonne page de la console AWS en
 // Virginie du Nord (us-east-1), et les libellés exacts à chercher dans la console.
 sealed class AwsGuide {
  public const string Region="us-east-1";
  const string Ec2="https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#";

  sealed class Step {
   public string Title,Intro,Note,Warning;public string[] Actions;public string[][] Links;
  }
  readonly List<Step> list=new List<Step>();
  readonly bool[] done;int index;
  readonly Func<string,Task> open;
  readonly ContentControl body=new ContentControl();
  readonly StackPanel bar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,2,0,14)};
  readonly TextBlock counter=Ui.T("",12,"Secondary",false,false);
  readonly Button prev,next;
  public readonly FrameworkElement Root;
  public event Action Finished=delegate{};

  public AwsGuide(Func<string,Task> openUrl){
   open=openUrl;
   Build();done=new bool[list.Count];
   prev=Ui.Btn(L.T("← Étape précédente","← Previous step"),()=>{Go(index-1);return Task.FromResult(0);});
   next=Ui.Btn(L.T("C’est fait, étape suivante →","Done, next step →"),()=>{done[index]=true;if(index==list.Count-1){Render();Finished();}else Go(index+1);return Task.FromResult(0);},"DkPrimary");
   var nav=new DockPanel{Margin=new Thickness(0,16,0,0)};DockPanel.SetDock(prev,Dock.Left);nav.Children.Add(prev);
   var right=Ui.Row(next);right.HorizontalAlignment=HorizontalAlignment.Right;nav.Children.Add(right);
   var head=new DockPanel();DockPanel.SetDock(counter,Dock.Right);counter.VerticalAlignment=VerticalAlignment.Center;head.Children.Add(counter);
   head.Children.Add(Ui.H2(L.T("Créer votre serveur AWS en Virginie du Nord","Create your AWS server in North Virginia")));
   var intro=Ui.T(L.T("Comptez 15 à 20 minutes la première fois. Gardez cette fenêtre ouverte à côté de votre navigateur : chaque bouton ouvre la bonne page de la console AWS, déjà dans la bonne région. Les libellés peuvent légèrement varier selon la langue de votre console.","Allow 15 to 20 minutes the first time. Keep this window open next to your browser: each button opens the right AWS console page, already in the right region. Labels may vary slightly with your console language."),12.5,"Secondary");
   intro.Margin=new Thickness(0,6,0,10);
   Root=new Border{Background=Ui.B("Panel"),BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Padding=new Thickness(20,18,20,18),Child=Ui.Stack(0,head,intro,bar,body,nav)};
   Go(0);
  }

  public int Index{get{return index;}}
  public int Count{get{return list.Count;}}
  public bool Complete{get{foreach(var d in done)if(!d)return false;return true;}}
  public void Go(int n){index=Math.Max(0,Math.Min(list.Count-1,n));Render();}
  // Auto-test : tous les liens du guide.
  internal IEnumerable<string> Links(){foreach(var s in list)if(s.Links!=null)foreach(var l in s.Links)yield return l[1];}

  void Render(){
   var s=list[index];
   counter.Text=L.T("Étape ","Step ")+(index+1)+" / "+list.Count;
   bar.Children.Clear();
   for(int i=0;i<list.Count;i++){
    int target=i;var seg=new Button{Width=30,Height=8,Margin=new Thickness(0,0,4,0),Cursor=System.Windows.Input.Cursors.Hand,ToolTip=(i+1)+". "+list[i].Title,
     Background=i==index?Ui.B("Primary"):done[i]?Ui.Hex("#9CC9B2"):Ui.B("Line"),BorderThickness=new Thickness(0),Template=SegmentTemplate()};
    seg.Click+=(o,e)=>Go(target);bar.Children.Add(seg);
   }
   var content=new StackPanel();
   var title=Ui.T((index+1)+". "+s.Title,16,"Text",true);title.Margin=new Thickness(0,0,0,6);content.Children.Add(title);
   if(!string.IsNullOrEmpty(s.Intro)){var t=Ui.T(s.Intro,13,"Text");t.Margin=new Thickness(0,0,0,10);content.Children.Add(t);}
   if(s.Links!=null&&s.Links.Length>0){
    var links=new WrapPanel{Margin=new Thickness(0,0,0,10)};bool first=true;
    foreach(var l in s.Links){string url=l[1];var b=Ui.Btn(l[0],()=>open(url),first?"DkPrimary":"DkText");b.Margin=new Thickness(0,0,10,6);links.Children.Add(b);first=false;}
    content.Children.Add(links);
   }
   for(int i=0;i<s.Actions.Length;i++)content.Children.Add(Action(i+1,s.Actions[i]));
   if(!string.IsNullOrEmpty(s.Note))content.Children.Add(Box(s.Note,"Soft","SoftText"));
   if(!string.IsNullOrEmpty(s.Warning))content.Children.Add(Box(s.Warning,null,"Danger"));
   body.Content=content;
   prev.Visibility=index==0?Visibility.Hidden:Visibility.Visible;
   next.Content=index==list.Count-1?L.T("C’est fait : passer à la connexion →","Done: go to the connection →"):L.T("C’est fait, étape suivante →","Done, next step →");
  }
  static ControlTemplate SegmentTemplate(){
   var t=new ControlTemplate(typeof(Button));var f=new FrameworkElementFactory(typeof(Border));
   f.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
   f.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));t.VisualTree=f;return t;
  }
  static UIElement Action(int n,string text){
   var d=new DockPanel{Margin=new Thickness(0,0,0,7)};
   var badge=new Border{Width=20,Height=20,CornerRadius=new CornerRadius(10),Background=Ui.B("Soft"),Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Top,
    Child=new TextBlock{Text=n.ToString(),FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=Ui.B("Primary"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
   DockPanel.SetDock(badge,Dock.Left);d.Children.Add(badge);d.Children.Add(Ui.T(text,13,"Text"));return d;
  }
  static UIElement Box(string text,string background,string foreground){
   var t=Ui.T(text,12.5,foreground);
   return new Border{Background=background!=null?Ui.B(background):Ui.Hex("#FBEFEC"),CornerRadius=new CornerRadius(9),Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,6,0,0),Child=t};
  }

  void Add(string title,string intro,string[] actions,string[][] links,string note=null,string warning=null){
   list.Add(new Step{Title=title,Intro=intro,Actions=actions,Links=links,Note=note,Warning=warning});
  }

  void Build(){
   Add(L.T("Créer votre compte AWS","Create your AWS account"),
    L.T("AWS (Amazon Web Services) loue des serveurs à l’heure. Il vous faut un compte, une adresse e-mail, un téléphone et une carte bancaire (vérifiée, même si vous restez dans les crédits offerts).","AWS (Amazon Web Services) rents servers by the hour. You need an account, an e-mail address, a phone and a bank card (checked, even if you stay within the free credits)."),
    new[]{
     L.T("Cliquez sur « Créer un compte AWS » ci-dessus et suivez les écrans : e-mail, nom du compte, mot de passe, coordonnées, carte, vérification par SMS ou appel.","Click “Create an AWS account” above and follow the screens: e-mail, account name, password, contact details, card, SMS or call check."),
     L.T("Choisissez le plan d’assistance « Basique » (gratuit).","Choose the “Basic” support plan (free)."),
     L.T("Une fois connecté, sécurisez le compte : ouvrez « Sécurité du compte » ci-dessus et activez l’authentification multifacteur (MFA) avec une application comme Google Authenticator ou Microsoft Authenticator.","Once signed in, secure the account: open “Account security” above and turn on multi-factor authentication (MFA) with an app such as Google Authenticator or Microsoft Authenticator.")},
    new[]{new[]{L.T("Créer un compte AWS ↗","Create an AWS account ↗"),"https://portal.aws.amazon.com/billing/signup"},new[]{L.T("Sécurité du compte (MFA) ↗","Account security (MFA) ↗"),"https://console.aws.amazon.com/iam/home#/security_credentials"},new[]{L.T("Offre gratuite AWS ↗","AWS Free Tier ↗"),"https://aws.amazon.com/free/"}},
    L.T("Les nouveaux comptes reçoivent en général des crédits de bienvenue : vérifiez les conditions actuelles sur la page de l’offre gratuite.","New accounts usually get welcome credits: check the current conditions on the Free Tier page."),
    L.T("Ne partagez jamais votre mot de passe AWS ni de clé d’accès. Disdock n’en a pas besoin : il passe uniquement par SSH.","Never share your AWS password or an access key. Disdock does not need them: it only uses SSH."));

   Add(L.T("Poser une alerte de budget","Set a budget alert"),
    L.T("C’est le meilleur réflexe pour éviter les mauvaises surprises : AWS vous écrit dès que vos dépenses du mois approchent du montant choisi.","It is the best habit to avoid surprises: AWS e-mails you as soon as your monthly spending gets close to the amount you choose."),
    new[]{
     L.T("Ouvrez « Créer un budget » ci-dessus.","Open “Create a budget” above."),
     L.T("Choisissez « Utiliser un modèle (simplifié) », puis « Budget de coût mensuel ».","Choose “Use a template (simplified)”, then “Monthly cost budget”."),
     L.T("Montant : par exemple 10 $. E-mail : votre adresse. Validez avec « Créer un budget ».","Amount: for example $10. E-mail: your address. Confirm with “Create budget”.")},
    new[]{new[]{L.T("Créer un budget ↗","Create a budget ↗"),"https://console.aws.amazon.com/costmanagement/home#/budgets/create"}},
    L.T("Une alerte ne bloque rien : elle prévient. Vous gardez la main sur vos dépenses.","An alert blocks nothing: it warns you. You stay in control of your spending."));

   Add(L.T("Choisir la région Virginie du Nord","Choose the North Virginia region"),
    L.T("Une région, c’est l’endroit où tourne votre serveur. Pour des bots Discord, la Virginie du Nord (us-east-1) est le bon choix : elle est proche des serveurs de Discord sur la côte Est des États-Unis, donc vos bots répondent vite, et c’est l’une des régions les moins chères.","A region is where your server runs. For Discord bots, North Virginia (us-east-1) is the right choice: it is close to Discord’s servers on the US East Coast, so your bots answer quickly, and it is one of the cheapest regions."),
    new[]{
     L.T("Ouvrez la console EC2 ci-dessus : elle s’ouvre directement en Virginie du Nord.","Open the EC2 console above: it opens directly in North Virginia."),
     L.T("Vérifiez en haut à droite que la région affichée est « USA Est (Virginie du Nord) » ou « N. Virginia ». Sinon, cliquez dessus et choisissez-la.","Check at the top right that the region shown is “US East (N. Virginia)”. Otherwise click it and choose it."),
     L.T("Gardez cette région pour toutes les étapes suivantes : une instance créée dans une autre région n’apparaîtrait pas ici.","Keep this region for all the next steps: an instance created in another region would not show up here.")},
    new[]{new[]{L.T("Console EC2 en Virginie du Nord ↗","EC2 console in North Virginia ↗"),Ec2+"Home:"}});

   Add(L.T("Lancer une instance Ubuntu","Launch an Ubuntu instance"),
    L.T("Une instance est votre serveur. On part d’Ubuntu, le système Linux le plus simple à utiliser avec Disdock.","An instance is your server. We start from Ubuntu, the easiest Linux system to use with Disdock."),
    new[]{
     L.T("Ouvrez « Lancer une instance » ci-dessus.","Open “Launch an instance” above."),
     L.T("Nom et balises : tapez disdock.","Name and tags: type disdock."),
     L.T("Images d’application et de système d’exploitation : cliquez sur « Ubuntu », puis choisissez « Ubuntu Server 24.04 LTS » et l’architecture « 64 bits (x86) ».","Application and OS images: click “Ubuntu”, then choose “Ubuntu Server 24.04 LTS” and the “64-bit (x86)” architecture."),
     L.T("Ne cliquez pas encore sur « Lancer l’instance » : les étapes suivantes se font sur la même page, plus bas.","Do not click “Launch instance” yet: the next steps are on the same page, further down.")},
    new[]{new[]{L.T("Lancer une instance ↗","Launch an instance ↗"),Ec2+"LaunchInstances:"}});

   Add(L.T("Choisir la taille du serveur","Choose the server size"),
    L.T("Dans « Type d’instance », choisissez la puissance du serveur. Vous pourrez en changer plus tard (instance arrêtée → Actions → Paramètres de l’instance → Modifier le type d’instance).","In “Instance type”, choose the server power. You can change it later (stopped instance → Actions → Instance settings → Change instance type)."),
    new[]{
     L.T("t3.small (2 processeurs, 2 Gio de mémoire) : conseillé, pour plusieurs bots et tous les modèles de Disdock.","t3.small (2 processors, 2 GiB of memory): recommended, for several bots and every Disdock template."),
     L.T("t3.micro (1 Gio) : suffit pour un ou deux petits bots en Node.js ou Python. Évitez le modèle Rust, dont la compilation manque de mémoire.","t3.micro (1 GiB): enough for one or two small Node.js or Python bots. Avoid the Rust template, whose build runs out of memory."),
     L.T("Le prix s’affiche à côté de chaque type ; comparez-le avec la page des tarifs ci-dessus.","The price shows next to each type; compare it with the pricing page above.")},
    new[]{new[]{L.T("Tarifs EC2 ↗","EC2 pricing ↗"),"https://aws.amazon.com/ec2/pricing/on-demand/"}},
    L.T("Une instance coûte tant qu’elle est allumée ; son disque reste facturé même éteinte. Arrêter n’est pas supprimer : voyez la documentation de Disdock pour tout supprimer proprement.","An instance costs money while it runs; its disk is billed even when stopped. Stopping is not deleting: see the Disdock documentation to delete everything cleanly."));

   Add(L.T("Créer la clé de connexion (.pem)","Create the login key (.pem)"),
    L.T("La clé remplace le mot de passe : c’est le fichier qui permet à Disdock d’entrer sur votre serveur. AWS ne vous la donne qu’une seule fois.","The key replaces the password: it is the file that lets Disdock into your server. AWS gives it to you only once."),
    new[]{
     L.T("Section « Paire de clés (connexion) » : cliquez sur « Créer une nouvelle paire de clés ».","“Key pair (login)” section: click “Create new key pair”."),
     L.T("Nom : disdock. Type : ED25519. Format : .pem. Cliquez sur « Créer une paire de clés ».","Name: disdock. Type: ED25519. Format: .pem. Click “Create key pair”."),
     L.T("Votre navigateur télécharge disdock.pem dans Téléchargements. Ne le renommez pas et ne l’ouvrez pas : Disdock le trouvera tout seul à l’étape de connexion et le rangera à l’abri.","Your browser downloads disdock.pem into Downloads. Do not rename or open it: Disdock finds it by itself at the connection step and stores it safely.")},
    new string[0][],
    null,
    L.T("Quiconque possède ce fichier peut entrer sur votre serveur : ne l’envoyez à personne et ne le mettez jamais dans un dépôt GitHub.","Anyone who has this file can get into your server: never send it to anyone and never put it in a GitHub repository."));

   Add(L.T("Fermer le serveur à tout le monde sauf vous","Close the server to everyone but you"),
    L.T("Le pare-feu d’AWS s’appelle un groupe de sécurité. Disdock n’a besoin que de SSH, et seulement depuis chez vous.","AWS’s firewall is called a security group. Disdock only needs SSH, and only from your place."),
    new[]{
     L.T("Section « Paramètres réseau » : laissez « Créer un groupe de sécurité » sélectionné.","“Network settings” section: leave “Create security group” selected."),
     L.T("Cochez « Autoriser le trafic SSH depuis » et choisissez « Mon adresse IP » dans la liste (pas « N’importe où »).","Tick “Allow SSH traffic from” and choose “My IP” in the list (not “Anywhere”)."),
     L.T("Laissez décochées les cases HTTPS et HTTP : vos bots se connectent eux-mêmes à Discord, rien ne doit entrer.","Leave the HTTPS and HTTP boxes unticked: your bots connect to Discord themselves, nothing needs to come in.")},
    new string[0][],
    L.T("Votre box internet peut changer d’adresse IP. Si un jour Disdock n’arrive plus à se connecter, il vous montrera votre nouvelle IP et le lien pour mettre à jour cette règle.","Your home router may change IP address. If one day Disdock can no longer connect, it will show you your new IP and the link to update this rule."));

   Add(L.T("Disque, puis lancement","Disk, then launch"),
    L.T("Dernier réglage avant de démarrer le serveur.","Last setting before starting the server."),
    new[]{
     L.T("Section « Configurer le stockage » : mettez 20 Gio, type gp3.","“Configure storage” section: set 20 GiB, type gp3."),
     L.T("Dans le résumé à droite, cliquez sur « Lancer l’instance ».","In the summary on the right, click “Launch instance”."),
     L.T("Cliquez sur l’identifiant de l’instance (i-…) puis patientez environ 2 minutes : l’état doit passer à « En cours d’exécution » et le contrôle des statuts à « 2/2 contrôles réussis ».","Click the instance id (i-…) then wait about 2 minutes: the state must turn to “Running” and the status check to “2/2 checks passed”.")},
    new[]{new[]{L.T("Mes instances ↗","My instances ↗"),Ec2+"Instances:"}});

   Add(L.T("Donner une adresse fixe au serveur","Give the server a fixed address"),
    L.T("Sans adresse fixe, l’adresse IP du serveur change à chaque arrêt/redémarrage, et Disdock ne le retrouve plus. L’adresse IP Elastic règle ça.","Without a fixed address, the server IP changes at every stop/start, and Disdock cannot find it anymore. An Elastic IP fixes that."),
    new[]{
     L.T("Ouvrez « Adresses IP Elastic » ci-dessus, cliquez sur « Allouer l’adresse IP Elastic », puis « Allouer ».","Open “Elastic IP addresses” above, click “Allocate Elastic IP address”, then “Allocate”."),
     L.T("Sélectionnez la nouvelle adresse, puis Actions → « Associer l’adresse IP Elastic ».","Select the new address, then Actions → “Associate Elastic IP address”."),
     L.T("Instance : choisissez disdock, puis « Associer ».","Instance: choose disdock, then “Associate”.")},
    new[]{new[]{L.T("Adresses IP Elastic ↗","Elastic IP addresses ↗"),Ec2+"Addresses:"}},
    L.T("AWS facture chaque adresse IPv4 publique quelques dollars par mois, fixe ou non ; une adresse Elastic gardée sans instance est facturée aussi : libérez-la si vous supprimez le serveur.","AWS bills every public IPv4 address a few dollars a month, fixed or not; an Elastic IP kept without an instance is billed too: release it if you delete the server."));

   Add(L.T("Copier l’adresse et l’empreinte","Copy the address and the fingerprint"),
    L.T("Il ne reste qu’à donner l’adresse du serveur à Disdock. L’empreinte permet de vérifier, à la première connexion, que c’est bien votre serveur.","All that is left is to give the server address to Disdock. The fingerprint lets you check, on the first connection, that it really is your server."),
    new[]{
     L.T("Dans « Mes instances », cliquez sur disdock et copiez l’« Adresse IPv4 publique » (icône de copie). C’est votre adresse Elastic.","In “My instances”, click disdock and copy the “Public IPv4 address” (copy icon). It is your Elastic IP."),
     L.T("Facultatif mais conseillé : Actions → Surveiller et dépanner → « Obtenir le journal système ». Cherchez les lignes « SSH HOST KEY FINGERPRINTS » et notez celle qui contient ED25519.","Optional but recommended: Actions → Monitor and troubleshoot → “Get system log”. Find the “SSH HOST KEY FINGERPRINTS” lines and note the one with ED25519."),
     L.T("Cliquez sur le bouton vert ci-dessous : Disdock passe à la connexion, retrouve votre clé et s’occupe du reste.","Click the green button below: Disdock moves on to the connection, finds your key and takes care of the rest.")},
    new[]{new[]{L.T("Mes instances ↗","My instances ↗"),Ec2+"Instances:"}});
  }
 }
}
