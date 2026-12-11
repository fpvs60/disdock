param([string]$Dist='dist')
$ErrorActionPreference='Stop'
# Disdock : interface WPF native pour gérer, déployer et surveiller des bots Discord.
# Compilé avec le csc de .NET Framework, sans outil à installer.
# -Dist dist-next : compile à côté si dist\Disdock.exe est ouvert.
$dockRoot=$PSScriptRoot
$fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$dockCsc=Join-Path $fw 'csc.exe'
$wpf=Join-Path $fw 'WPF'
$dockDist=Join-Path $dockRoot $Dist
New-Item -ItemType Directory -Force -Path $dockDist | Out-Null
Get-ChildItem $dockDist -Filter 'Microsoft.Web.WebView2*.dll' -ErrorAction SilentlyContinue | Remove-Item -Force
Remove-Item (Join-Path $dockDist 'WebView2Loader.dll') -Force -ErrorAction SilentlyContinue
# /nowarn:4014 : les actions d'interface lancées sans attente passent par Ui.Run, qui intercepte les erreurs.
$dockArgs=@('/nologo','/utf8output','/target:winexe','/platform:x64','/optimize+','/warn:4','/nowarn:4014',('/out:'+(Join-Path $dockDist 'Disdock.exe')),('/win32manifest:'+(Join-Path $dockRoot 'app.manifest')),('/win32icon:'+(Join-Path $dockRoot 'Disdock.ico')),
 '/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',
 ('/r:'+(Join-Path $wpf 'PresentationFramework.dll')),('/r:'+(Join-Path $wpf 'PresentationCore.dll')),('/r:'+(Join-Path $wpf 'WindowsBase.dll')),('/r:'+(Join-Path $fw 'System.Xaml.dll')),
 ('/resource:'+(Join-Path $dockRoot 'Theme.xaml')+',DockUI.Theme.xaml'),
 ('/resource:'+(Join-Path $dockRoot 'Apply-Update.ps1')+',DockUpdate.Apply.ps1'),
 ('/resource:'+(Join-Path $dockRoot 'runtime\host_metrics.py')+',DockRuntime.host_metrics.py'))
$logic=@('Setup.cs','Wsl.cs','BotTokens.cs','Operations.cs','TokenVerifier.cs','FileImports.cs','HostMonitor.cs','Core.cs','Controller.cs','FileExplorer.cs','Updates.cs')
$ui=@('Bridge.cs','Ui.cs','Dialogs.cs','MainWindow.cs','BotViews.cs','AwsGuide.cs','GuideView.cs','TerminalView.cs','Icons.cs','ExplorerPanel.cs','MonitorViews.cs','SelfTest.cs','Program.cs')
$dockSources=($logic+$ui) | ForEach-Object {Join-Path $dockRoot $_}
& $dockCsc @dockArgs @dockSources
if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
Write-Output (Join-Path $dockDist 'Disdock.exe')
