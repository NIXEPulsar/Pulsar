# Compile PULSAR sur ton PC (sans GitHub Actions) et produit l'installateur.
# Usage (dans le dossier Pulsar) :  .\build-local.ps1
param([string]$Version = "1.0.164")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "SDK .NET 8 introuvable. Installe-le : winget install Microsoft.DotNet.SDK.8" }

# 1) PresentMon (mesure FPS), empreinte vérifiée comme dans la CI
$pm = "src\Pulsar.App\Resources\PresentMon.exe"
New-Item -ItemType Directory -Force -Path "src\Pulsar.App\Resources" | Out-Null
if (-not (Test-Path $pm)) {
  Invoke-WebRequest -Uri "https://github.com/GameTechDev/PresentMon/releases/download/v2.6.1/PresentMon-2.6.1-x64.exe" -OutFile $pm
}
$h = (Get-FileHash $pm -Algorithm SHA256).Hash
if ($h -ne "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A") { Remove-Item $pm; throw "Empreinte PresentMon inattendue : $h" }

# 2) Boutique : clé publique lue sur le site (sinon version Démo)
$site = "https://pulsar-5ce.pages.dev"
try {
  $r = Invoke-RestMethod -Uri "$site/api/health" -TimeoutSec 30
  if ($r.publicKey) {
    @{ siteUrl = $site; publicKey = $r.publicKey } | ConvertTo-Json | Set-Content -Encoding utf8 "src\Pulsar.App\Resources\store.json"
    "Boutique configurée."
  }
} catch { "Clé publique illisible : version Démo. ($($_.Exception.Message))" }

# 3) Tests puis publication
dotnet test tests/Pulsar.Core.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests en échec" }
if (Test-Path publish) { Remove-Item publish -Recurse -Force }
dotnet publish src/Pulsar.App -c Release -o publish "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw "Publication en échec" }

# 4) Installateur (si Inno Setup est installé)
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($iscc) {
  $env:PULSAR_VERSION = $Version
  & $iscc installer\Pulsar.iss
  "`nInstallateur : $PWD\setup\PulsarSetup.exe"
} else {
  "`nInno Setup absent : installe-le (winget install JRSoftware.InnoSetup) pour l'installateur."
  "Exécutable seul : $PWD\publish\Pulsar.exe (ferme PULSAR avant de le lancer)."
}
