param(
    [string]$Configuration = "Release",
    [string]$OutZip = "",
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$csprojPath = Join-Path $root "PrivateServer\PrivateServer.csproj"
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content $csprojPath
    $Version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if ([string]::IsNullOrWhiteSpace($Version)) { $Version = "1.0.0" }
}
$distDir = Join-Path $root "dist"
$releaseDir = Join-Path $root "release"
if ([string]::IsNullOrWhiteSpace($OutZip)) {
    $OutZip = Join-Path $releaseDir "GardenSandbox-win-x64.zip"
}

Write-Host "Building GardenSandbox v$Version ($Configuration)..."
Write-Host "[1/5] Restoring and running PrivateServer.Tests..."
dotnet restore (Join-Path $root "PrivateServer.sln")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet test (Join-Path $root "PrivateServer.sln") --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[2/5] Building PrivateServerRedirect plugin v$Version ($Configuration)..."
dotnet build (Join-Path $root "PrivateServerRedirect\PrivateServerRedirect.csproj") -c $Configuration -p:Version=$Version
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[3/5] Publishing PrivateServer v$Version ($Configuration, win-x64 self-contained)..."
if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
dotnet publish $csprojPath -c $Configuration -r win-x64 --self-contained true -p:PublishSingleFile=true -o $distDir -p:Version=$Version
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[4/5] Staging release files..."
$stageDir = Join-Path $releaseDir "stage"
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

Copy-Item (Join-Path $distDir "*") $stageDir -Recurse -Force -Exclude "data", "cache", "*.log", "private_save.json", "master_data.bin"
Copy-Item (Join-Path $root "Play_GardenSandbox.bat") $stageDir -Force
Copy-Item (Join-Path $root "Sync_Account_Scenes.bat") $stageDir -Force
Copy-Item (Join-Path $root "README.md") $stageDir -Force
Copy-Item (Join-Path $root "import_besthttp_scenes.py") $stageDir -Force
Copy-Item (Join-Path $root "requirements.txt") $stageDir -Force

$pluginDll = Join-Path $root "PrivateServerRedirect\bin\$Configuration\net6.0\PrivateServerRedirect.dll"
if (-not (Test-Path $pluginDll)) {
    throw "PrivateServerRedirect.dll not found at $pluginDll"
}
$pluginDest = Join-Path $stageDir "BepInEx\plugins"
New-Item -ItemType Directory -Path $pluginDest -Force | Out-Null
Copy-Item $pluginDll $pluginDest -Force

Write-Host "[5/5] Creating $OutZip..."
if (Test-Path $OutZip) { Remove-Item $OutZip -Force }
Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $OutZip -Force
Remove-Item $stageDir -Recurse -Force
Write-Host "Done: $OutZip"
