$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$testRuntimeDir = Join-Path $root "runtime-test"

Write-Host "[1/3] Running core + hardware test suite..." -ForegroundColor Cyan
dotnet build (Join-Path $root "SteamVRDynamicRes.slnx") -c Release -v minimal
if ($LASTEXITCODE -ne 0) { throw "Solution build failed" }

dotnet run --project (Join-Path $root "tests\SteamVRDynamicRes.Tests\SteamVRDynamicRes.Tests.csproj") -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw "Tests failed" }

Write-Host "[2/3] Publishing isolated test environment -> $testRuntimeDir" -ForegroundColor Cyan
$targetExe = [System.IO.Path]::GetFullPath((Join-Path $testRuntimeDir "SteamVRDynamicRes.exe"))
Get-Process -Name "SteamVRDynamicRes" -ErrorAction SilentlyContinue | Where-Object {
    try { [string]::Equals([System.IO.Path]::GetFullPath($_.MainModule.FileName), $targetExe, [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
} | Stop-Process -Force -ErrorAction SilentlyContinue

if (Test-Path $testRuntimeDir) { Remove-Item $testRuntimeDir -Recurse -Force }
dotnet publish (Join-Path $root "src\SteamVRDynamicRes.App\SteamVRDynamicRes.App.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -o $testRuntimeDir
if ($LASTEXITCODE -ne 0) { throw "Test environment publish failed" }

Write-Host "[3/3] Running GUI smoke test in isolated runtime-test..." -ForegroundColor Cyan
$smokePng = Join-Path $testRuntimeDir "smoke-preview.png"
Start-Process -FilePath $targetExe -ArgumentList "--screenshot", "`"$smokePng`"", "--screenshot-mode", "simple" -WorkingDirectory $testRuntimeDir -Wait
if (-not (Test-Path $smokePng)) { throw "GUI smoke test failed" }

Write-Host "Test environment verified: $testRuntimeDir" -ForegroundColor Green
