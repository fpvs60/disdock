param([switch]$SkipUi,[string]$Dist='dist')
$ErrorActionPreference='Stop'
# Suites logiques + auto-test visuel WPF de Disdock.
$dockCsc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$dockChecks=Join-Path $PSScriptRoot 'checks'
$dockExe=Join-Path (Join-Path $PSScriptRoot $Dist) 'Disdock.exe'
New-Item -ItemType Directory -Force -Path $dockChecks | Out-Null
$dockRefs=@('/r:System.dll','/r:System.Core.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll')
function Invoke-Suite($name,$main,$sources,$extra){
 $out=Join-Path $dockChecks ($name+'.Tests.exe')
 $args=@('/nologo','/utf8output','/target:exe','/platform:x64',('/out:'+$out))+$dockRefs+$extra
 if($main){$args+='/main:'+$main}
 & $dockCsc @args ($sources|ForEach-Object{Join-Path $PSScriptRoot $_})
 if($LASTEXITCODE -ne 0){throw "$name test compilation failed"}
 & $out $dockExe
 if($LASTEXITCODE -ne 0){throw "$name tests failed"}
}
$io=@('/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll')
Invoke-Suite 'Core' $null @('Core.cs','Setup.cs','Wsl.cs','Tests.cs') @()
Invoke-Suite 'Controller' 'DockApp.IntegrationTests' @('Core.cs','Setup.cs','Wsl.cs','Controller.cs','FileExplorer.cs','BotTokens.cs','Operations.cs','TokenVerifier.cs','FileImports.cs','Tests.cs','IntegrationTests.cs') @('/r:System.Windows.Forms.dll')
Invoke-Suite 'Explorer' 'DockApp.ExplorerTests' @('Core.cs','Setup.cs','Wsl.cs','FileExplorer.cs','ExplorerTests.cs') @()
Invoke-Suite 'Updates' 'DockApp.UpdateTests' @('Core.cs','Setup.cs','Wsl.cs','Updates.cs','UpdateTests.cs') $io
Invoke-Suite 'Features' 'DockApp.FeatureTests' @('Core.cs','Setup.cs','Wsl.cs','FileExplorer.cs','BotTokens.cs','Operations.cs','TokenVerifier.cs','FileImports.cs','HostMonitor.cs','Updates.cs','TokenTests.cs','FeatureTests.cs') $io
Invoke-Suite 'Operations' 'DockApp.OperationsTests' @('Core.cs','Setup.cs','Wsl.cs','Controller.cs','FileExplorer.cs','BotTokens.cs','Operations.cs','TokenVerifier.cs','FileImports.cs','Tests.cs','TokenTests.cs','OperationsTests.cs','FeatureTests.cs','HostMonitor.cs','Updates.cs') ($io+'/r:System.Windows.Forms.dll')
if($SkipUi){Write-Output 'UI verification skipped.';return}
# Interface: every screen in French then in English (English labels are often longer).
foreach($lang in 'fr','en'){
 $dir=if($lang -eq 'fr'){$dockChecks}else{Join-Path $dockChecks 'en'}
 New-Item -ItemType Directory -Force -Path $dir | Out-Null
 $dockResults=Join-Path $dir 'ui-results.json'
 $dockProcess=Start-Process -FilePath $dockExe -ArgumentList @('--self-test',('"'+$dockResults+'"'),$lang) -WindowStyle Hidden -PassThru
 if(-not $dockProcess.WaitForExit(180000)){$dockProcess.Kill();throw "UI test timeout ($lang)"}
 if($dockProcess.ExitCode -ne 0){throw ("UI test process failed ($lang): "+(Get-Content -Raw $dockResults))}
 $dockData=Get-Content -Raw -LiteralPath $dockResults | ConvertFrom-Json
 foreach($dockSize in $dockData){if(-not $dockSize.result.ok){throw ("UI checks failed ($lang) at "+$dockSize.width+' : '+($dockSize.result.errors -join ' | '))}}
 Write-Output "PASS: WPF UI ($lang, 15 screens) at 1360, 1024, 800 and 720 pixels + functional checks; captures in $dir."
}
