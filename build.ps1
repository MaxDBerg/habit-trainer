# Builds release\HabitTrainer.exe (one file, no .NET needed), a zip with the readme and licences, and SHA256SUMS.txt.
#   powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$out = Join-Path $PSScriptRoot 'release'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

dotnet run --project tests
if ($LASTEXITCODE -ne 0) { throw 'tests failed' }
dotnet publish app -c Release -r win-x64 --self-contained -o "$out\bin" --nologo -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
Move-Item "$out\bin\HabitTrainer.exe" $out
$rest = Get-ChildItem "$out\bin" -Recurse -File | Where-Object Extension -notin '.xml', '.pdb'
if ($rest) { throw "not in the exe: $($rest.Name -join ', ')" }
Remove-Item "$out\bin" -Recurse -Force

$version = (Get-Item "$out\HabitTrainer.exe").VersionInfo.ProductVersion -replace '\+.*$', ''
$zip = "$out\HabitTrainer-$version-win-x64.zip"
Compress-Archive "$out\HabitTrainer.exe", README.md, LICENSE, THIRD-PARTY-NOTICES.txt -DestinationPath $zip
$sums = Get-Item "$out\HabitTrainer.exe", $zip | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_).Hash.ToLowerInvariant(), $_.Name }
[IO.File]::WriteAllText("$out\SHA256SUMS.txt", ($sums -join "`n") + "`n")
"Habit Trainer $version, $([math]::Round((Get-Item "$out\HabitTrainer.exe").Length / 1MB)) MB"
$sums
