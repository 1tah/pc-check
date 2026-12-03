param([string]$ExePath)
$ErrorActionPreference='Stop'
$repoRoot=Split-Path -Parent $PSScriptRoot
if(-not $ExePath){$ExePath=Join-Path $repoRoot 'build\PC-Check.exe'}
$testLog=Join-Path $repoRoot 'build\self-test.txt'
$process=Start-Process -FilePath $ExePath -ArgumentList @('--self-test',('"'+$testLog+'"')) -WindowStyle Hidden -PassThru
if(-not $process.WaitForExit(30000)){$process.Kill();throw 'Самопроверки не завершились за 30 секунд.'}
if(Test-Path -LiteralPath $testLog){Get-Content -LiteralPath $testLog}
if($process.ExitCode -ne 0){throw "Самопроверки завершились с кодом $($process.ExitCode)."}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$repaintTest=Join-Path (Split-Path -Parent $ExePath) 'TestRepaint.exe'
& $compiler /nologo /target:exe "/out:$repaintTest" /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/reference:$ExePath" (Join-Path $PSScriptRoot 'TestRepaint.cs')
if($LASTEXITCODE -ne 0){throw 'Не удалось собрать тест перерисовки.'}
& $repaintTest
if($LASTEXITCODE -ne 0){throw 'Проверка перерисовки не пройдена.'}
