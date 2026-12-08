# Créer son serveur AWS pour ses bots Discord (guide débutant)

Ce guide vous emmène de zéro à un serveur prêt pour Disdock, hébergé en **Virginie du Nord (us-east-1)**. Le même pas à pas existe dans Disdock : au premier lancement, choisissez **« Je crée une instance AWS EC2 »**. Comptez 15 à 20 minutes la première fois.

> Pourquoi la Virginie du Nord ? Elle est proche des serveurs de Discord sur la côte Est des États-Unis, donc vos bots répondent vite, et c'est l'une des régions AWS les moins chères.

Les libellés cités sont ceux de la console AWS en français ; en anglais, l'équivalent est indiqué entre parenthèses quand il diffère beaucoup.

## 1. Créer votre compte AWS

1. Allez sur [Créer un compte AWS](https://portal.aws.amazon.com/billing/signup) : e-mail, nom du compte, mot de passe, coordonnées, carte bancaire, vérification par SMS ou appel.
2. Plan d'assistance : **Basique** (gratuit).
3. Sécurisez le compte : [Sécurité du compte](https://console.aws.amazon.com/iam/home#/security_credentials) → **Attribuer un dispositif MFA** avec une application (Google Authenticator, Microsoft Authenticator…).

Les nouveaux comptes reçoivent en général des crédits de bienvenue : vérifiez les conditions actuelles sur la page de l'[offre gratuite AWS](https://aws.amazon.com/free/).

> Ne donnez jamais votre mot de passe AWS ni de « clé d'accès » à un outil. Disdock n'en a pas besoin : il passe uniquement par SSH.

## 2. Poser une alerte de budget

[Créer un budget](https://console.aws.amazon.com/costmanagement/home#/budgets/create) → **Utiliser un modèle (simplifié)** → **Budget de coût mensuel** → montant (par exemple 10 $) et votre e-mail → **Créer un budget**. AWS vous écrira avant que la dépense du mois n'atteigne ce montant.

## 3. Choisir la région

Ouvrez la [console EC2 en Virginie du Nord](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#Home:). En haut à droite, la région doit être **USA Est (Virginie du Nord)** (*US East (N. Virginia)*). Restez dans cette région pour toute la suite.

## 4. Lancer une instance Ubuntu

[Lancer une instance](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#LaunchInstances:) :

- **Nom et balises** : `disdock`
- **Images d'application et de système d'exploitation** : **Ubuntu** → **Ubuntu Server 24.04 LTS**, architecture **64 bits (x86)**

Ne lancez pas encore : la suite est plus bas sur la même page.

## 5. Choisir la taille

**Type d'instance** :

| Type | Mémoire | Pour qui |
|---|---|---|
| **t3.small** (conseillé) | 2 Gio | plusieurs bots, tous les modèles de Disdock |
| t3.micro | 1 Gio | un ou deux petits bots Node.js ou Python (pas le modèle Rust) |

Le prix s'affiche à côté de chaque type ; comparez avec les [tarifs EC2](https://aws.amazon.com/ec2/pricing/on-demand/). Vous pourrez changer de taille plus tard (instance arrêtée → **Actions → Paramètres de l'instance → Modifier le type d'instance**).

## 6. Créer la clé de connexion (.pem)

**Paire de clés (connexion)** → **Créer une nouvelle paire de clés** :

- Nom : `disdock`
- Type : **ED25519**
- Format : **.pem**

Le navigateur télécharge `disdock.pem` dans **Téléchargements**. Ne le renommez pas : Disdock le retrouvera seul.

> AWS ne vous donne cette clé qu'une fois. Quiconque la possède peut entrer sur votre serveur : ne l'envoyez à personne, ne la mettez jamais dans un dépôt GitHub.

## 7. Fermer le serveur à tout le monde sauf vous

**Paramètres réseau** :

- laissez **Créer un groupe de sécurité** ;
- cochez **Autoriser le trafic SSH depuis** → **Mon adresse IP** (pas *N'importe où*) ;
- laissez décochés HTTP et HTTPS : vos bots se connectent eux-mêmes à Discord, rien n'a besoin d'entrer.

## 8. Disque, puis lancement

**Configurer le stockage** : **20 Gio**, type **gp3**. Puis **Lancer l'instance**, cliquez sur son identifiant (`i-…`) et attendez environ 2 minutes : **En cours d'exécution** et **2/2 contrôles réussis**.

## 9. Donner une adresse fixe au serveur

Sans adresse fixe, l'IP change à chaque arrêt/démarrage. [Adresses IP Elastic](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#Addresses:) → **Allouer l'adresse IP Elastic** → **Allouer**, puis sélectionnez-la → **Actions → Associer l'adresse IP Elastic** → instance `disdock` → **Associer**.

> AWS facture chaque adresse IPv4 publique quelques dollars par mois, fixe ou non. Une adresse Elastic gardée sans instance reste facturée : libérez-la si vous supprimez le serveur.

## 10. Copier l'adresse (et l'empreinte)

Dans [Mes instances](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#Instances:), cliquez sur `disdock` et copiez l'**Adresse IPv4 publique**.

Facultatif mais conseillé : **Actions → Surveiller et dépanner → Obtenir le journal système**, repérez le bloc `BEGIN SSH HOST KEY FINGERPRINTS` et notez la ligne **ED25519**. Disdock vous la montrera à la première connexion pour que vous compariez.

## La connexion, automatiquement

Dans Disdock, étape **Connexion SSH** : collez l'adresse et cliquez sur **Tester la connexion**. Disdock :

1. retrouve `disdock.pem` dans Téléchargements (bouton **Retrouver ma clé** sinon), la copie dans `%USERPROFILE%\.ssh\disdock\` et la rend lisible par votre seul compte Windows, comme l'exige SSH ;
2. attend jusqu'à 3 minutes que l'instance ait fini de démarrer, en réessayant toutes les 10 secondes ;
3. vous montre l'empreinte du serveur : si elle correspond à celle notée à l'étape 10, acceptez ;
4. vérifie le serveur (systemd, sudo, curl) et passe seul à l'**installation de l'agent**.

Cochez les langages de vos bots, cliquez sur **Installer l'agent** : Disdock installe tout par SSH et enregistre ses accès. Ensuite, il se connecte automatiquement à chaque ouverture.

## Si ça bloque

| Message | Que faire |
|---|---|
| *Le serveur ne répond pas…* puis *Votre adresse IP publique actuelle est …* | Votre box a changé d'IP, ou l'instance est arrêtée. [Groupes de sécurité](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#SecurityGroups:) → le groupe de l'instance → **Modifier les règles entrantes** → règle SSH, source **Mon adresse IP** → **Enregistrer**. |
| *Le serveur refuse la clé* | Mauvais utilisateur (`ubuntu` pour Ubuntu) ou clé d'une autre instance. |
| *L'identité du serveur a changé* | Vous avez recréé l'instance à la même adresse : supprimez son ancienne ligne dans `%USERPROFILE%\.ssh\known_hosts`. Sinon, n'allez pas plus loin. |

Plus de cas : [dépannage](../troubleshooting.md) (en anglais).

## Arrêter de payer

- **Arrêter** l'instance (Actions → État de l'instance → Arrêter) coupe le coût du serveur, mais le disque et l'adresse IP restent facturés.
- Pour **tout supprimer** : Actions → État de l'instance → **Résilier (supprimer)** l'instance (son disque part avec elle), puis dans Adresses IP Elastic → **Libérer** l'adresse. Vous pouvez aussi supprimer la paire de clés `disdock` et le budget.
