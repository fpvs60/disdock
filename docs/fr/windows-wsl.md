# Faire tourner vos bots sur ce PC Windows (WSL2)

Pas de serveur Linux ? Disdock peut héberger vos bots sur le PC Windows où il est installé. Il crée une petite machine Ubuntu 24.04 LTS dans Windows avec WSL2 (sous-système Windows pour Linux), y installe l'agent `disdockd` et s'y connecte en local, sans SSH. Tout le reste (modèles, console, fichiers, token, déploiement GitHub, retour arrière) fonctionne comme sur un serveur.

*English: [English guide](../windows-wsl.md).*

## Quand la choisir

| | Ce PC (WSL2) | Serveur Linux (EC2, VPS…) |
|---|---|---|
| Coût | Gratuit | Location à l'heure ou au mois |
| Bots en ligne | Tant que le PC est allumé, hors veille, session ouverte | 24 h/24 |
| Mise en place | Un bouton | Guide AWS en 10 étapes ou votre serveur |

Idéal pour essayer Disdock, développer un bot ou pour un PC qui reste allumé. Pour un bot qui ne doit jamais s'arrêter, prenez un serveur.

## Pré-requis

- Windows 10 version 2004 ou plus récent, ou Windows 11.
- La virtualisation activée dans le BIOS/UEFI (Intel VT-x, AMD-V ou SVM), ce qui est le cas sur la plupart des PC récents.
- Environ 2 Go libres pour Ubuntu, plus vos langages et vos bots (Disdock demande 4 Go libres).
- Un compte administrateur, seulement si WSL n'est pas encore installé.

## Étapes

1. Dans le guide d'installation, choisissez **Sur ce PC Windows (WSL2)**.
2. Choisissez si besoin un autre dossier pour la machine (par exemple sur un disque moins plein), puis cliquez sur **Préparer ce PC** :
   - si WSL manque, Disdock lance `wsl --install --no-distribution` dans une fenêtre administrateur. Redémarrez Windows quand c'est demandé, rouvrez Disdock et cliquez à nouveau sur **Préparer ce PC** ;
   - Disdock cherche Ubuntu 24.04 dans le catalogue WSL officiel de Microsoft, le télécharge depuis ubuntu.com et vérifie son empreinte SHA-256 avant de s'en servir ;
   - il crée la machine WSL `Disdock` (`wsl --import`), active systemd et la démarre.
3. **Installez l'agent** avec les langages de vos bots, comme pour un serveur. L'identifiant et le secret de l'agent sont enregistrés dans Disdock, chiffrés pour votre compte Windows.
4. Créez votre premier bot.

## Fonctionnement

- La machine est une distribution WSL à part, nommée `Disdock` : vos autres distributions WSL ne sont pas touchées.
- `disdockd` écoute sur `127.0.0.1:7745` dans la machine. WSL2 le relaie sur le `localhost` de Windows, où Disdock le joint directement. Rien n'est ouvert sur votre réseau.
- WSL arrête une distribution dès qu'aucun programme Windows ne l'utilise. Disdock la garde allumée avec un processus `sleep` invisible, même application fermée. Avec **Démarrer mes bots à l'ouverture de session Windows** (coché par défaut), une entrée `Disdock WSL` dans `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` la relance à chaque ouverture de session.
- Son `/etc/wsl.conf` active systemd, fait de root l'utilisateur par défaut et **coupe les ponts vers Windows** : vos disques ne sont pas montés (`[automount] enabled=false`) et Linux ne peut pas lancer de programmes Windows (`[interop] enabled=false`). Un bot ne peut ni lire vos fichiers ni lancer de programme sur votre PC. Chaque bot garde aussi son utilisateur Linux et son bac à sable systemd, comme sur un serveur.
- Le **Terminal root** lance les commandes dans la machine, en root, par `wsl.exe`.

## Désinstaller

**Réglages → Supprimer la machine WSL…** supprime la machine `Disdock` avec tous les bots, leurs fichiers, leurs tokens et l'agent (`wsl --unregister Disdock`), ainsi que l'entrée de démarrage. Téléchargez d'abord ce que vous voulez garder. WSL lui-même reste installé : retirez-le depuis **Paramètres → Applications** de Windows si vous n'en avez plus besoin.

## Dépannage

| Problème | Solution |
|---|---|
| « La virtualisation n'est pas disponible » | Activez Intel VT-x / AMD-V / SVM dans le BIOS/UEFI, vérifiez que la fonctionnalité Windows **Plateforme de machine virtuelle** est cochée, redémarrez. |
| « systemd ne démarre pas dans WSL » | Mettez WSL à jour : `wsl --update` dans un terminal administrateur, puis **Préparer ce PC** à nouveau. |
| L'agent ne répond pas sur `localhost:7745` | Dans le Terminal root : `systemctl status disdockd`. Si vous avez mis `localhostForwarding=false` dans `%USERPROFILE%\.wslconfig`, retirez-le puis lancez `wsl --shutdown`. |
| Bots arrêtés après un redémarrage | Ouvrez Disdock (il démarre la machine), ou cochez **Démarrer mes bots à l'ouverture de session Windows** dans Réglages. |
| Plus de place sur C: | Choisissez dans le guide un dossier sur un autre disque. Pour déplacer une machine existante : `wsl --export Disdock D:\disdock.tar`, `wsl --unregister Disdock`, `wsl --import Disdock D:\Disdock-WSL D:\disdock.tar`. |
