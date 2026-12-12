using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DockApp {
 // Terminal du serveur : commandes lancées par SSH (root par défaut, via sudo), sortie en direct, dossier
 // courant conservé d'une commande à l'autre. Pas de pseudo-terminal : les programmes plein écran
 // (nano, top, vim) ne sont pas pris en charge.
 sealed class TerminalView : View {
  public override string Title{get{return L.T("Terminal du serveur","Server terminal");}}
  public override string Subtitle{get{return L.T("Commandes sur votre serveur, en root par défaut.","Commands on your server, as root by default.");}}
  public override bool Fill{get{return true;}}
  const string Marker="__DISDOCK_CWD__";
  readonly TextBox output=new TextBox{IsReadOnly=true,FontFamily=Ui.Mono,FontSize=12.5,TextWrapping=TextWrapping.NoWrap,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Ui.Hex("#17211D"),Foreground=Ui.Hex("#D8E4DC"),BorderThickness=new Thickness(0),Padding=new Thickness(14,12,14,12),AcceptsReturn=true};
  readonly TextBox input=new TextBox{FontFamily=Ui.Mono,FontSize=13,BorderThickness=new Thickness(0),Background=Ui.Hex("#17211D"),Foreground=Ui.Hex("#FFFFFF"),CaretBrush=Ui.Hex("#FFFFFF"),Padding=new Thickness(6,9,6,9),VerticalContentAlignment=VerticalAlignment.Center};
  readonly TextBlock prompt=new TextBlock{FontFamily=Ui.Mono,FontSize=13,Foreground=Ui.Hex("#7FD1A8"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,0,0)};
  readonly CheckBox root=new CheckBox{Content=L.T("Root (sudo)","Root (sudo)"),IsChecked=true,VerticalAlignment=VerticalAlignment.Center};
  readonly Button run,stop,clear;readonly WrapPanel shortcuts=new WrapPanel();
  readonly List<string> history=new List<string>();int historyIndex=-1;
  string cwd="";CancellationTokenSource running;
  internal string OutputText{get{return output.Text;}}

  // Commandes qui demandent une confirmation (le serveur pilote aussi d'autres services).
  internal static string Danger(string command){
   string c=" "+(command??"")+" ";
   if(Regex.IsMatch(c,@"\b(reboot|shutdown|poweroff|halt)\b|\binit\s+[06]\b"))return L.T("Le serveur va redémarrer ou s’éteindre : tous les bots et les autres services (contrôleur du GPU de l’IA par exemple) seront coupés, et la connexion perdue.","The server will reboot or shut down: every bot and other service (such as the AI GPU controller) stops, and the connection is lost.");
   if(Regex.IsMatch(c,@"\brm\s+(-[a-zA-Z]*[rf][a-zA-Z]*\s+)+(/|/\*|/(etc|usr|var|boot|bin|lib|home|root)\b)(\s|$)"))return L.T("Cette commande supprime des dossiers système : le serveur peut devenir inutilisable.","This command deletes system folders: the server may become unusable.");
   if(Regex.IsMatch(c,@"\bmkfs(\.\w+)?\b|\bdd\b[^\n]*\bof=/dev/|>\s*/dev/(sd|nvme|xvd)"))return L.T("Cette commande écrit directement sur un disque : les données peuvent être détruites.","This command writes straight to a disk: data can be destroyed.");
   if(Regex.IsMatch(c,@"\bsystemctl\s+(stop|disable|mask|kill)\s+(ssh|sshd|disdockd)\b"))return L.T("Arrêter SSH ou l’agent coupe Disdock de ce serveur.","Stopping SSH or the agent cuts Disdock off from this server.");
   return null;
  }
  // Script envoyé au serveur : se place dans le dossier courant, lance la commande, renvoie le dossier final.
  internal static string Script(string command,string directory){
   var sb=new StringBuilder();
   if(!string.IsNullOrEmpty(directory))sb.Append("cd '"+directory.Replace("'","'\\''")+"' 2>/dev/null || cd ~\n");
   sb.Append(command.Replace("\r\n","\n")).Append("\n__rc=$?\nprintf '\\n"+Marker+"%s\\n' \"$(pwd)\"\nexit $__rc\n");
   return sb.ToString();
  }
  internal static string Remote(string script,bool asRoot){
   // bash s'il existe (Alpine n'a que sh) ; root par root, sudo ou doas sans mot de passe.
   string decode="echo "+Convert.ToBase64String(Encoding.UTF8.GetBytes(script))+" | base64 -d | ";
   string shell="$(command -v bash || echo sh)";
   return asRoot?SetupScript.Elevate+SetupScript.RequireRoot+decode+"$P "+shell:decode+shell;
  }

  public TerminalView(){
   run=Ui.Btn(L.T("Exécuter","Run"),()=>Execute(input.Text),"DkPrimary");
   stop=Ui.Btn(L.T("Arrêter","Stop"),()=>{if(running!=null)running.Cancel();return Task.FromResult(0);},"DkDanger");stop.IsEnabled=false;
   clear=Ui.Btn(L.T("Effacer","Clear"),()=>{output.Clear();return Task.FromResult(0);},"DkText");
   foreach(var s in new[]{
    new[]{L.T("État des bots","Bot status"),"if [ -d /run/systemd/system ]; then systemctl list-units 'disdock-*' --all --no-pager; else ls -l /var/lib/disdock/supervisor/units; { ps -e -o user,pid,etime,args 2>/dev/null || ps -o user,pid,etime,args; } | grep '^dd-'; fi"},
    new[]{L.T("Journal de l’agent","Agent log"),"journalctl -u disdockd -n 40 --no-pager 2>/dev/null || tail -n 40 /var/log/disdockd.log"},
    new[]{L.T("Mémoire et disque","Memory and disk"),"free -h && df -h /"},
    new[]{L.T("Processus gourmands","Top processes"),"ps -eo user,pid,pcpu,pmem,etime,comm --sort=-pcpu | head -15"},
    new[]{"PufferPanel","systemctl is-active pufferpanel; ls /var/lib/pufferpanel/servers"}}){
    string cmd=s[1];var b=Ui.Btn(s[0],()=>Execute(cmd),"DkText");b.ToolTip=cmd;b.Margin=new Thickness(0,0,6,0);shortcuts.Children.Add(b);}
   input.KeyDown+=(o,e)=>{
    if(e.Key==Key.Enter){e.Handled=true;Ui.Run(()=>Execute(input.Text));}
    else if(e.Key==Key.Up&&history.Count>0){e.Handled=true;historyIndex=historyIndex<0?history.Count-1:Math.Max(0,historyIndex-1);input.Text=history[historyIndex];input.CaretIndex=input.Text.Length;}
    else if(e.Key==Key.Down&&historyIndex>=0){e.Handled=true;historyIndex++;if(historyIndex>=history.Count){historyIndex=-1;input.Text="";}else{input.Text=history[historyIndex];input.CaretIndex=input.Text.Length;}}
    else if(e.Key==Key.C&&Keyboard.Modifiers==ModifierKeys.Control&&running!=null&&input.SelectionLength==0){e.Handled=true;running.Cancel();}};
   root.Click+=(o,e)=>UpdatePrompt();
   var warn=Ui.T(L.T("Root peut tout modifier sur le serveur. Les commandes risquées (redémarrage, suppression système, disques, arrêt de SSH ou de l’agent) demandent une confirmation. Pas de programmes plein écran (nano, top) : utilisez des commandes simples.","Root can change anything on the server. Risky commands (reboot, system deletion, disks, stopping SSH or the agent) ask for confirmation. No full-screen programs (nano, top): use plain commands."),12,"Secondary");
   var head=new DockPanel{Margin=new Thickness(0,0,0,10)};var tools=Ui.Row(root,stop,clear);DockPanel.SetDock(tools,Dock.Right);head.Children.Add(tools);head.Children.Add(shortcuts);
   var line=new DockPanel{Background=Ui.Hex("#17211D")};DockPanel.SetDock(prompt,Dock.Left);line.Children.Add(prompt);DockPanel.SetDock(run,Dock.Right);run.Margin=new Thickness(6,6,6,6);line.Children.Add(run);line.Children.Add(input);
   var term=new DockPanel();DockPanel.SetDock(line,Dock.Bottom);term.Children.Add(line);term.Children.Add(output);
   var frame=new Border{CornerRadius=new CornerRadius(12),ClipToBounds=true,Background=Ui.Hex("#17211D"),Child=term};
   var rootPanel=new DockPanel();DockPanel.SetDock(head,Dock.Top);rootPanel.Children.Add(head);warn.Margin=new Thickness(0,8,0,0);DockPanel.SetDock(warn,Dock.Bottom);rootPanel.Children.Add(warn);rootPanel.Children.Add(frame);
   Root=rootPanel;UpdatePrompt();
  }

  string Host(){return Main!=null?Json.Str(Json.Get(Main.S,"settings"),"host"):"";}
  void UpdatePrompt(){bool r=root.IsChecked==true;string user=r?"root":(Main!=null?Json.Str(Json.Get(Main.S,"settings"),"user"):"ubuntu");prompt.Text=user+"@"+(Host()==""?"serveur":Host())+":"+(cwd==""?"~":cwd)+(r?"#":"$");}
  void Append(string text){if(!output.Dispatcher.CheckAccess()){output.Dispatcher.BeginInvoke(new Action(()=>Append(text)));return;}
   output.AppendText(text);if(output.Text.Length>300000)output.Text=output.Text.Substring(output.Text.Length-200000);output.ScrollToEnd();}

  async Task Execute(string command){
   command=(command??"").Trim();if(command==""||running!=null)return;
   if(command=="clear"){output.Clear();input.Clear();return;}
   string danger=Danger(command);
   if(danger!=null&&!Dialogs.ConfirmDanger(Main,L.T("Commande risquée","Risky command"),command+"\n\n"+danger,L.T("Exécuter quand même","Run anyway")))return;
   if(history.Count==0||history[history.Count-1]!=command)history.Add(command);historyIndex=-1;input.Clear();
   bool asRoot=root.IsChecked==true;Append(prompt.Text+" "+command+"\n");
   if(Main==null||Main.Testing){Append(L.T("(auto-test : commande non envoyée)\n","(self-test: command not sent)\n"));return;}
   var s=Main.Controller.Config.Clone();var watch=Stopwatch.StartNew();
   running=new CancellationTokenSource();run.IsEnabled=false;stop.IsEnabled=true;
   string lastCwd=null;
   try{
    var r=await SshTools.Run(s,Remote(Script(command,cwd),asRoot),l=>{
     if(l.StartsWith(Marker)){lastCwd=l.Substring(Marker.Length).Trim();return;}
     Append(TextSafety.CleanConsole(l)+"\n");},running.Token,TimeSpan.FromMinutes(30));
    if(lastCwd!=null){cwd=lastCwd;}
    string why=r.ExitCode==255?SshTools.Explain(r.Output):"";
    if(why!="")Append(why+"\n");
    else if(asRoot&&r.Output.Contains(SetupScript.NoRoot))Append(L.T("Cet utilisateur ne peut pas passer root sans mot de passe (sudo ou doas) : décochez Root, ou connectez-vous en root.\n","This user cannot become root without a password (sudo or doas): untick Root, or log in as root.\n"));
    Append(L.T("— terminé","— done")+(r.TimedOut?L.T(" (délai dépassé)"," (timed out)"):"")+" · code "+r.ExitCode+" · "+watch.Elapsed.TotalSeconds.ToString("0.0")+" s\n\n");
   }catch(OperationCanceledException){Append(L.T("— arrêté (connexion coupée ; une commande longue peut continuer sur le serveur)\n\n","— stopped (connection closed; a long command may keep running on the server)\n\n"));}
   finally{running=null;run.IsEnabled=true;stop.IsEnabled=false;UpdatePrompt();input.Focus();}
  }

  internal void Fixture(){cwd="/var/lib/disdock";UpdatePrompt();output.Text="root@203.0.113.10:~# systemctl list-units 'disdock-*' --no-pager\n  disdock-bot-a1b2c3d4.service loaded active running Disdock bot Example (a1b2c3d4)\n— terminé · code 0 · 0.4 s\n\n";}
  public override void Shown(){UpdatePrompt();input.Focus();}
  public override void Render(){UpdatePrompt();}
 }
}
