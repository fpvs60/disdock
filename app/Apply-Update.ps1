param([Parameter(Mandatory=$true)][string]$JobPath)
$ErrorActionPreference='Stop'
$work=Split-Path -LiteralPath $JobPath
$log=Join-Path $work 'result.txt'
$target=$null;$candidate=$null;$installed=$false;$backedUp=$false
$files=@('Disdock.exe')
$backup=Join-Path $work 'backup'
$mutex=New-Object Threading.Mutex($false,('Local\Disdock-'+$env:USERNAME))
$locked=$false
try{
 $job=Get-Content -Raw -LiteralPath $JobPath | ConvertFrom-Json
 $target=[IO.Path]::GetFullPath($job.target);$stage=[IO.Path]::GetFullPath($job.stage)
 if((Split-Path -LiteralPath $stage) -ne $work -or (Split-Path -Leaf $stage) -ne 'stage'){throw 'Invalid staging directory'}
 if(-not(Test-Path -LiteralPath (Join-Path $target 'Disdock.exe'))){throw 'Disdock installation not found'}
 if(([IO.File]::GetAttributes($target) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Installation directory must not be a link'}
 $manifest=Get-Content -Raw -LiteralPath (Join-Path $stage 'manifest.json') | ConvertFrom-Json
 if($manifest.version -ne $job.version){throw 'Version mismatch'}
 foreach($name in $files){$expected=$manifest.files.PSObject.Properties[$name].Value;if($expected -notmatch '^[a-f0-9]{64}$' -or (Get-FileHash -LiteralPath (Join-Path $stage $name)).Hash.ToLowerInvariant() -ne $expected){throw 'Staged file hash mismatch'}}
 $parent=Get-Process -Id $job.parent -ErrorAction SilentlyContinue
 if($parent -and $parent.StartTime.ToUniversalTime().ToString('o') -eq $job.parentStarted){if(-not $parent.WaitForExit(120000)){throw 'Disdock did not close'}}
 try{$locked=$mutex.WaitOne(5000)}catch [Threading.AbandonedMutexException]{$locked=$true}
 if(-not $locked){throw 'Another Disdock instance is running'}
 New-Item -ItemType Directory -Path $backup | Out-Null
 foreach($name in $files){Copy-Item -LiteralPath (Join-Path $target $name) -Destination $backup}
 $backedUp=$true;$installed=$true
 foreach($name in $files){$destination=Join-Path $target $name;if(([IO.File]::GetAttributes($destination) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Installation file must not be a link'};Copy-Item -LiteralPath (Join-Path $stage $name) -Destination $destination -Force}
 if($locked){$mutex.ReleaseMutex();$locked=$false}
 $ack=Join-Path $work 'healthy.txt'
 if(Test-Path -LiteralPath $ack){Remove-Item -LiteralPath $ack}
 if($job.restart){$candidate=Start-Process -FilePath (Join-Path $target 'Disdock.exe') -ArgumentList @('--updated',('"'+$ack+'"')) -WindowStyle Normal -PassThru}else{
  $smoke=Join-Path $work 'smoke.json'
  $candidate=Start-Process -FilePath (Join-Path $target 'Disdock.exe') -ArgumentList @('--self-test',('"'+$smoke+'"')) -WindowStyle Hidden -PassThru
  if(-not $candidate.WaitForExit(120000)){throw 'New version startup check timed out'}
  if($candidate.ExitCode -ne 0 -or -not(Test-Path -LiteralPath $smoke)){throw 'New version startup check failed'}
  $results=Get-Content -Raw -LiteralPath $smoke | ConvertFrom-Json
  $sizes=@($results | Where-Object {$_.width -gt 0} | ForEach-Object {[int]$_.width}); if(@(1360,1024,800,720 | Where-Object {$sizes -notcontains $_}).Count -gt 0 -or @($results | Where-Object {-not $_.result.ok}).Count -gt 0){throw 'New version UI checks failed'}
  'Update installed and UI checks passed. Disdock remains closed.' | Set-Content -LiteralPath $log
  exit 0
 }
 $deadline=[DateTime]::UtcNow.AddSeconds(60)
 while([DateTime]::UtcNow -lt $deadline -and -not $candidate.HasExited){if((Test-Path -LiteralPath $ack) -and (Get-Content -Raw -LiteralPath $ack) -eq $job.version){'Update installed and UI startup acknowledged.' | Set-Content -LiteralPath $log;exit 0};Start-Sleep -Milliseconds 250}
 throw 'New version did not confirm startup'
}catch{
 $reason=$_.Exception.Message
 if($candidate -and -not $candidate.HasExited){$candidate.Kill();$candidate.WaitForExit()}
 if($installed -and $backedUp){
  if(-not $locked){try{$locked=$mutex.WaitOne(5000)}catch [Threading.AbandonedMutexException]{$locked=$true}}
  if($locked){foreach($name in $files){Copy-Item -LiteralPath (Join-Path $backup $name) -Destination (Join-Path $target $name) -Force};$mutex.ReleaseMutex();$locked=$false;if($job.restart){Start-Process -FilePath (Join-Path $target 'Disdock.exe') -WindowStyle Normal | Out-Null};$reason+='; previous version restored.'}else{$reason+='; another Disdock instance prevented restore. Backup retained.'}
 }
 $reason | Set-Content -LiteralPath $log
 exit 1
}finally{if($locked){$mutex.ReleaseMutex()};$mutex.Dispose()}
