param(
    [string]$Configuration = "Release",
    [string]$OutZip = "",
    [string]$OutLiteZip = "",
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
$distLiteDir = Join-Path $root "dist-lite"
$releaseDir = Join-Path $root "release"
if ([string]::IsNullOrWhiteSpace($OutZip)) {
    $OutZip = Join-Path $releaseDir "GardenSandbox-win-x64.zip"
}
if ([string]::IsNullOrWhiteSpace($OutLiteZip)) {
    $OutLiteZip = Join-Path $releaseDir "GardenSandbox-win-x64-dotnet10.zip"
}

Write-Host "Building GardenSandbox v$Version ($Configuration)..."
Write-Host "[1/6] Restoring and running PrivateServer.Tests..."
dotnet restore (Join-Path $root "PrivateServer.sln")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet test (Join-Path $root "PrivateServer.sln") --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[2/6] Building PrivateServerRedirect plugin v$Version ($Configuration)..."
dotnet build (Join-Path $root "PrivateServerRedirect\PrivateServerRedirect.csproj") -c $Configuration -p:Version=$Version
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$pluginDll = Join-Path $root "PrivateServerRedirect\bin\$Configuration\net6.0\PrivateServerRedirect.dll"
if (-not (Test-Path $pluginDll)) {
    throw "PrivateServerRedirect.dll not found at $pluginDll"
}

function New-StagedZip {
    param([string]$SourceDist, [string]$ZipPath, [string]$Tag)
    $stageDir = Join-Path $releaseDir "stage-$Tag"
    if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    Copy-Item (Join-Path $SourceDist "*") $stageDir -Recurse -Force -Exclude "data", "cache", "*.log", "private_save.json", "master_data.bin"
    Copy-Item (Join-Path $root "Play_GardenSandbox.bat") $stageDir -Force
    Copy-Item (Join-Path $root "Sync_Account_Scenes.bat") $stageDir -Force
    Copy-Item (Join-Path $root "Update_GardenSandbox.bat") $stageDir -Force
    Copy-Item (Join-Path $root "Update_GardenSandbox.ps1") $stageDir -Force
    Copy-Item (Join-Path $root "Manage_Choices.bat") $stageDir -Force
    Copy-Item (Join-Path $root "Manage_Choices.ps1") $stageDir -Force
    Copy-Item (Join-Path $root "README.md") $stageDir -Force
    Copy-Item (Join-Path $root "import_besthttp_scenes.py") $stageDir -Force
    Copy-Item (Join-Path $root "requirements.txt") $stageDir -Force

    $pluginDest = Join-Path $stageDir "BepInEx\plugins"
    New-Item -ItemType Directory -Path $pluginDest -Force | Out-Null
    Copy-Item $pluginDll $pluginDest -Force

    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $ZipPath -Force
    Remove-Item $stageDir -Recurse -Force
}

Write-Host "[3/6] Publishing PrivateServer v$Version (win-x64 self-contained)..."
if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
dotnet publish $csprojPath -c $Configuration -r win-x64 --self-contained true -p:PublishSingleFile=true -o $distDir -p:Version=$Version
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[4/6] Publishing PrivateServer v$Version (framework-dependent .NET 10)..."
if (Test-Path $distLiteDir) { Remove-Item $distLiteDir -Recurse -Force }
dotnet publish $csprojPath -c $Configuration -o $distLiteDir -p:Version=$Version --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[5/6] Creating $OutZip..."
New-StagedZip -SourceDist $distDir -ZipPath $OutZip -Tag "standalone"

Write-Host "[6/6] Creating $OutLiteZip..."
New-StagedZip -SourceDist $distLiteDir -ZipPath $OutLiteZip -Tag "dotnet10"

Write-Host "Done: $OutZip"
Write-Host "Done: $OutLiteZip"
