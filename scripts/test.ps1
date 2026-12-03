param([string]$ExePath)
$ErrorActionPreference='Stop'
$repoRoot=Split-Path -Parent $PSScriptRoot
if(-not $ExePath){$ExePath=Join-Path $repoRoot 'build\PC-Check.exe'}
$testLog=Join-Path $repoRoot 'build\self-test.txt'
$process=Start-Process -FilePath $ExePath -ArgumentList @('--self-test',('"'+$testLog+'"')) -WindowStyle Hidden -PassThru
if(-not $process.WaitForExit(30000)){$process.Kill();throw 'Самопроверки не завершились за 30 секунд.'}
if(Test-Path -LiteralPath $testLog){Get-Content -LiteralPath $testLog}
if($process.ExitCode -ne 0){throw "Самопроверки завершились с кодом $($process.ExitCode)."}
