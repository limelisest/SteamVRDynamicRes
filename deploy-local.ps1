param(
    [switch]$NoLaunch
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$runtimeDir = Join-Path $root "runtime"
$stagingDir = Join-Path $root "obj\deploy-local-staging"

if (Test-Path $stagingDir) { Remove-Item $stagingDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $runtimeDir | Out-Null

Write-Host "[1/3] Publishing framework-dependent win-x64 build..." -ForegroundColor Cyan
dotnet publish (Join-Path $root "src\SteamVRDynamicRes.App\SteamVRDynamicRes.App.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $stagingDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

Write-Host "[2/3] Updating local runtime (preserving config/backup/manifest)..." -ForegroundColor Cyan
$targetExe = [System.IO.Path]::GetFullPath((Join-Path $runtimeDir "SteamVRDynamicRes.exe"))
$running = Get-Process -Name "SteamVRDynamicRes" -ErrorAction SilentlyContinue | Where-Object {
    try { [string]::Equals([System.IO.Path]::GetFullPath($_.MainModule.FileName), $targetExe, [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
}
foreach ($p in $running) {
    Write-Host "Stopping existing local runtime PID=$($p.Id)..."
    $p.CloseMainWindow() | Out-Null
    if (-not $p.WaitForExit(3000)) {
        Stop-Process -Id $p.Id -Force
        $p.WaitForExit(3000) | Out-Null
    }
}
if ($running) { Start-Sleep -Milliseconds 300 }

$preserveNames = @("config.json", "steamvr-restore-backup.json", "steamvrdynamicres.vrmanifest")
Get-ChildItem $stagingDir -File | Where-Object { $preserveNames -notcontains $_.Name } | ForEach-Object {
    $dst = Join-Path $runtimeDir $_.Name
    if (Test-Path $dst) {
        $srcHash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash
        $dstHash = (Get-FileHash $dst -Algorithm SHA256).Hash
        if ($srcHash -eq $dstHash) { return }
    }
    Copy-Item $_.FullName $dst -Force
}

Remove-Item $stagingDir -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "[3/3] Local runtime ready: $runtimeDir" -ForegroundColor Green
if (-not $NoLaunch) {
    Start-Process -FilePath $targetExe -WorkingDirectory $runtimeDir
    Write-Host "Launched: $targetExe" -ForegroundColor Green
}
