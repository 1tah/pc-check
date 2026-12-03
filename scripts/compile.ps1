param([string]$OutputPath)
$ErrorActionPreference='Stop'
$repoRoot=Split-Path -Parent $PSScriptRoot
$buildDir=Join-Path $repoRoot 'build'
$generatedDir=Join-Path $buildDir 'generated'
New-Item -ItemType Directory -Force -Path $buildDir,$generatedDir | Out-Null
if(-not $OutputPath){$OutputPath=Join-Path $buildDir 'PC-Check.exe'}
$OutputPath=[IO.Path]::GetFullPath($OutputPath)
$outputDirectory=Split-Path -Parent $OutputPath
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(-not (Test-Path -LiteralPath $compiler)){throw 'Нужны Windows и компилятор .NET Framework 4.8.'}
$requirements=Join-Path $repoRoot 'config\requirements.json'
$validator=Join-Path $generatedDir 'ValidateRequirements.exe'
& $compiler /nologo /target:exe /utf8output "/out:$validator" /reference:System.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll (Join-Path $repoRoot 'src\Requirements.cs') (Join-Path $PSScriptRoot 'ValidateRequirements.cs')
if($LASTEXITCODE -ne 0){throw 'Не удалось собрать валидатор требований.'}
& $validator $requirements
if($LASTEXITCODE -ne 0){throw 'Сборка остановлена: исправьте config/requirements.json.'}
& (Join-Path $PSScriptRoot 'build-icon.ps1') -OutputDirectory $generatedDir
$iconPath=Join-Path $generatedDir 'AppIcon.ico'
$logoPath=Join-Path $generatedDir 'Logo.png'
$sources=Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src') -Filter '*.cs' -File | Sort-Object Name | ForEach-Object {$_.FullName}
$manifest=Join-Path $repoRoot 'src\app.manifest'
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /utf8output "/win32icon:$iconPath" "/win32manifest:$manifest" "/resource:$iconPath,RemoteWorkCheck.AppIcon.ico" "/resource:$logoPath,RemoteWorkCheck.Logo.png" "/resource:$requirements,RemoteWorkCheck.Requirements.json" "/out:$OutputPath" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll $sources
if($LASTEXITCODE -ne 0){throw 'Компиляция приложения завершилась ошибкой.'}
$sha=[Security.Cryptography.SHA256]::Create()
try{$requirementsHash=([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes([IO.File]::ReadAllText($requirements))))).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose()}
$commit=$env:GITHUB_SHA
if(-not $commit){$commit='local'}
$metadata=[ordered]@{source_commit=$commit;requirements_text_sha256=$requirementsHash;profile_id=$requirementsHash.Substring(0,12);exe_sha256=(Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256).Hash.ToLowerInvariant()}
$metadata | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outputDirectory 'build-info.json') -Encoding utf8
Write-Output "Готово: $OutputPath"
Write-Output "Профиль требований: $($metadata.profile_id)"
