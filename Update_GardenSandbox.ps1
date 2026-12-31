$ErrorActionPreference = 'Stop'

$repo = 'takoyune/GardenSandbox'
$gameDir = $PSScriptRoot.TrimEnd('\')
$headers = @{ 'User-Agent' = 'GardenSandbox-Updater' }

Write-Host 'Checking latest GardenSandbox release on GitHub...'

# Use the web redirect URL instead of api.github.com to avoid the 60 req/hr unauthenticated API rate limit.
$latestUrl = "https://github.com/$repo/releases/latest"
$tag = ''
try {
    $req = [System.Net.HttpWebRequest]::Create($latestUrl)
    $req.Method = 'HEAD'
    $req.AllowAutoRedirect = $false
    $req.UserAgent = 'GardenSandbox-Updater'
    $resp = $req.GetResponse()
    $location = $resp.Headers['Location']
    $resp.Close()
} catch [System.Net.WebException] {
    $resp = $_.Exception.Response
    if ($resp -and $resp.Headers['Location']) {
        $location = $resp.Headers['Location']
        $resp.Close()
    } else {
        throw
    }
}

if ($location -and ($location -match '/releases/tag/([^/?#]+)')) {
    $tag = $Matches[1]
} else {
    throw "Could not determine latest release tag from $latestUrl (Location: $location)."
}

$localVer = ''
$exePath = Join-Path $gameDir 'private_server.exe'
if (Test-Path $exePath) {
    $pv = (Get-Item $exePath).VersionInfo.ProductVersion
    if ($pv) { $localVer = 'v' + ($pv -split '\+')[0] }
}

$dllPath = Join-Path $gameDir 'private_server.dll'
$isLite = (Test-Path $dllPath) -and (Test-Path $exePath) -and ((Get-Item $exePath).Length -lt 5MB)
$assetName = if ($isLite) { 'GardenSandbox-win-x64-dotnet10.zip' } else { 'GardenSandbox-win-x64.zip' }
$downloadUrl = "https://github.com/$repo/releases/latest/download/$assetName"

Write-Host ''
Write-Host '  +----------------------------------------------------------+' -ForegroundColor DarkCyan
Write-Host ('  |  GardenSandbox Update: {0} -> {1}' -f $(if ($localVer) { $localVer } else { 'none' }), $tag).PadRight(61) + '|' -ForegroundColor Cyan
Write-Host ('  |  Package: ' + $assetName).PadRight(61) + '|' -ForegroundColor DarkGray
Write-Host '  +----------------------------------------------------------+' -ForegroundColor DarkCyan

try {
    $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/tags/$tag" -Headers $headers -TimeoutSec 4 -UseBasicParsing
    if ($rel -and $rel.body) {
        Write-Host ''
        Write-Host "  What's new in $tag" -ForegroundColor Yellow
        Write-Host '  ----------------------------------------------------------' -ForegroundColor DarkGray
        foreach ($rawLine in ($rel.body -split "`r?`n")) {
            $line = $rawLine.Trim()
            if (-not $line -or $line -match '^##\s+GardenSandbox') { continue }
            $line = $line -replace '\[([^\]]+)\]\([^\)]+\)', '$1'
            $line = $line -replace '`([^`]+)`', '$1'
            $line = $line -replace '\*\*([^*]+)\*\*', '$1'
            $line = $line -replace '\*([^*]+)\*', '$1'
            if ($line -match '^#{1,4}\s+(.+)$') {
                Write-Host ''
                Write-Host ('  ' + $Matches[1]) -ForegroundColor Cyan
            } elseif ($line -match '^-\s+(.+)$') {
                Write-Host ('   * ' + $Matches[1]) -ForegroundColor Gray
            } else {
                Write-Host ('   ' + $line) -ForegroundColor Gray
            }
        }
        Write-Host ''
    }
} catch {}

$ans = Read-Host '  Download and install this update now? [Y/n]'
if ($ans -match '^(n|no)$') {
    Write-Host 'Cancelled.'
    exit 0
}

# Stop only private_server.exe running from this game folder so files aren't locked.
Get-Process private_server -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($gameDir, [System.StringComparison]::OrdinalIgnoreCase) } |
    Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

$tmpZip = Join-Path $env:TEMP ("GardenSandbox_update_" + [Guid]::NewGuid().ToString('N') + '.zip')
$tmpStage = Join-Path $env:TEMP ("GardenSandbox_stage_" + [Guid]::NewGuid().ToString('N'))

try {
    Write-Host "Downloading $assetName..."
    Invoke-WebRequest -Uri $downloadUrl -OutFile $tmpZip -Headers $headers -UseBasicParsing
    Write-Host 'Extracting update...'
    Expand-Archive -Path $tmpZip -DestinationPath $tmpStage -Force
    Get-ChildItem $tmpStage -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

    $preserve = @(
        'data',
        'cache',
        'scenes_to_upload',
        'private_save.json',
        'master_data.bin',
        'doorstop_config.ini',
        '.env',
        'private_server.log'
    )

    Get-ChildItem $tmpStage | Where-Object { $preserve -notcontains $_.Name } | ForEach-Object {
        Copy-Item $_.FullName -Destination $gameDir -Recurse -Force
    }

    Write-Host "Updated GardenSandbox to $tag successfully! (Your save, cache, and config were preserved.)"
} finally {
    Remove-Item $tmpZip -Force -ErrorAction SilentlyContinue
    Remove-Item $tmpStage -Recurse -Force -ErrorAction SilentlyContinue
}
