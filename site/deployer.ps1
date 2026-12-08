# Mise en ligne de PULSAR sur Cloudflare Pages (gratuit). A lancer depuis le dossier site : .\deployer.ps1
# Wrangler ecrit ses avertissements sur stderr : PowerShell 5 les traiterait comme des erreurs fatales en mode Stop.
$ErrorActionPreference = "Continue"
Set-Location $PSScriptRoot
function Etape($t) { Write-Host "`n=== $t ===" -ForegroundColor Cyan }
function Verif($nom) { if ($LASTEXITCODE -ne 0) { throw "Echec : $nom (code $LASTEXITCODE). Lisez le message au-dessus." } }

Etape "1/6 Installation des outils"
if (-not (Get-Command node -ErrorAction SilentlyContinue)) { throw "Node.js est absent : installez la version LTS depuis nodejs.org puis relancez." }
npm install; Verif "npm install"

Etape "2/6 Connexion a Cloudflare (une page s'ouvre : cliquez sur Autoriser)"
npx wrangler login; Verif "connexion Cloudflare"

Etape "3/6 Base de donnees"
$toml = Get-Content wrangler.toml -Raw
if ($toml -match "REMPLACER-PAR-LID-DE-LA-BASE-D1") {
  $out = (npx wrangler d1 create pulsar 2>&1 | Out-String)
  Write-Host $out
  $uuid = '([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})'
  if ($out -notmatch $uuid) {
    # La base existe deja (premier essai interrompu) : on relit son identifiant.
    Write-Host "Lecture de l'identifiant de la base existante..."
    # "d1 info" relit wrangler.toml (encore factice) : on passe par la liste des bases du compte.
    $json = (npx wrangler d1 list --json 2>$null | Out-String)
    $found = $null
    try { $found = (($json.Substring($json.IndexOf('[')) | ConvertFrom-Json) | Where-Object { $_.name -eq "pulsar" } | Select-Object -First 1).uuid } catch {}
    if (-not $found) {
      $out = (npx wrangler d1 list 2>&1 | Out-String)
      Write-Host $out
      if ($out -match "pulsar") { $line = ($out -split "`n" | Where-Object { $_ -match "pulsar" } | Select-Object -First 1); if ($line -match $uuid) { $found = $Matches[1] } }
    }
    if (-not $found) { throw "Identifiant de base introuvable. Tapez : npx wrangler d1 list, puis recopiez l'identifiant de la base pulsar dans wrangler.toml (ligne database_id)." }
    $out = $found
  }
  $out -match $uuid | Out-Null
  $toml.Replace("REMPLACER-PAR-LID-DE-LA-BASE-D1", $Matches[1]) | Set-Content wrangler.toml -Encoding utf8
  Write-Host "Identifiant enregistre dans wrangler.toml : $($Matches[1])"
} else { Write-Host "Base deja configuree." }
npx wrangler d1 migrations apply pulsar --remote; Verif "migrations de la base"

Etape "4/6 Generation du site"
npm run build; Verif "generation du site"

Etape "5/6 Projet Pages"
npx wrangler pages project create pulsar --production-branch main
if ($LASTEXITCODE -ne 0) { Write-Host "Projet deja existant (ou erreur ci-dessus), on continue." }

Etape "6/6 Mise en ligne"
npx wrangler pages deploy public --project-name pulsar --branch main --commit-dirty=true; Verif "mise en ligne"

Write-Host "`nTermine. L'adresse du site est affichee ci-dessus (pulsar.pages.dev ou pulsar-xxx.pages.dev)." -ForegroundColor Green
Write-Host "Envoyez-moi cette adresse. L'achat et les licences demandent encore Stripe et les secrets (DEPLOIEMENT.md)."
