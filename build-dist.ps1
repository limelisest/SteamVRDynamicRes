$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csprojPath = Join-Path $root "src\SteamVRDynamicRes.App\SteamVRDynamicRes.App.csproj"
[xml]$csproj = Get-Content $csprojPath
$version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($version)) { $version = "0.0.0" }

$distRoot = Join-Path $root "dist"
$pkgName = "SteamVRDynamicRes-v$version-win-x64"
$pkgDir = Join-Path $distRoot $pkgName
$zipPath = Join-Path $distRoot "$pkgName.zip"
$shaPath = "$zipPath.sha256"

if (Test-Path $pkgDir) { Remove-Item $pkgDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
if (Test-Path $shaPath) { Remove-Item $shaPath -Force }
New-Item -ItemType Directory -Force -Path $distRoot | Out-Null

Write-Host "[1/2] Publishing clean distribution package (framework-dependent, win-x64)..." -ForegroundColor Cyan
dotnet publish $csprojPath `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $pkgDir
if ($LASTEXITCODE -ne 0) { throw "Distribution publish failed" }

Copy-Item (Join-Path $root "README.md") (Join-Path $pkgDir "README.md") -Force
Remove-Item (Join-Path $pkgDir "*.pdb"), (Join-Path $pkgDir "config.json"), (Join-Path $pkgDir "steamvr-restore-backup.json"), (Join-Path $pkgDir "steamvrdynamicres.vrmanifest") -Force -ErrorAction SilentlyContinue

Write-Host "[2/2] Creating ZIP archive and SHA-256 checksum..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $pkgDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path $shaPath -Value "$hash  $pkgName.zip" -Encoding Ascii

Write-Host "Distribution package ready:" -ForegroundColor Green
Write-Host "  Folder: $pkgDir"
Write-Host "  ZIP:    $zipPath ($([Math]::Round((Get-Item $zipPath).Length / 1KB, 1)) KB)"
Write-Host "  SHA256: $hash"
