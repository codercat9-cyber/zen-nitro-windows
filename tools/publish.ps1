# Сборка ZEN NITRO для Windows в корень папки (рядом с cores\ и rules\).
#   .\tools\publish.ps1                 — один ZenNitro.exe со своим .NET 9 рантаймом (работает на любой Windows x64)
#   .\tools\publish.ps1 -NoSelfContained — компактный exe (нужен установленный .NET 9 Desktop Runtime)
#   .\tools\publish.ps1 -Check          — после сборки прогнать матрицу конфигов
param([switch]$NoSelfContained, [switch]$Check)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path $root 'src'
$out = Join-Path $root 'build\publish'

Get-Process ZenNitro -ErrorAction SilentlyContinue | ForEach-Object { throw "ZEN NITRO запущен (PID $($_.Id)) — закройте его перед сборкой" }

$sc = if ($NoSelfContained) { 'false' } else { 'true' }
dotnet publish "$src\ZenNitro.App\ZenNitro.App.csproj" -c Release -r win-x64 --self-contained $sc `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:GenerateDocumentationFile=false -o $out -nologo
if ($LASTEXITCODE -ne 0) { throw "publish упал ($LASTEXITCODE)" }

# В корень — только exe (и родные dll WPF, если сборка со своим рантаймом).
Copy-Item "$out\ZenNitro.exe" $root -Force
Get-ChildItem $out -Filter *.dll | ForEach-Object { Copy-Item $_.FullName $root -Force }
Remove-Item (Join-Path $root 'build') -Recurse -Force

foreach ($need in 'cores\sing-box.exe','cores\xray.exe','cores\amneziawg-go.exe','cores\wintun.dll','cores\zapret2\winws2.exe','rules\geosite-ru.srs') {
    if (-not (Test-Path (Join-Path $root $need))) { Write-Warning "нет $need" }
}
Write-Host "Готово: $root\ZenNitro.exe ($([math]::Round((Get-Item "$root\ZenNitro.exe").Length/1MB,1)) МБ)"

if ($Check) {
    dotnet run --project "$src\ZenNitro.Check\ZenNitro.Check.csproj" -c Release -- $root
}
