# Mise en ligne de PULSAR sur Cloudflare Pages (gratuit). A lancer depuis le dossier site : .\deployer.ps1
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
function Etape($t) { Write-Host "`n=== $t ===" -ForegroundColor Cyan }

Etape "1/6 Installation des outils"
if (-not (Get-Command node -ErrorAction SilentlyContinue)) { throw "Node.js est absent : installez la version LTS depuis nodejs.org puis relancez." }
npm install

Etape "2/6 Connexion a Cloudflare (une page s'ouvre : cliquez sur Autoriser)"
npx wrangler login

Etape "3/6 Base de donnees"
$toml = Get-Content wrangler.toml -Raw
if ($toml -match "REMPLACER-PAR-LID-DE-LA-BASE-D1") {
  $out = npx wrangler d1 create pulsar 2>&1 | Out-String
  Write-Host $out
  if ($out -notmatch '([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})') { throw "Identifiant de base introuvable dans la reponse ci-dessus. Recopiez-le a la main dans wrangler.toml." }
  $toml.Replace("REMPLACER-PAR-LID-DE-LA-BASE-D1", $Matches[1]) | Set-Content wrangler.toml -Encoding utf8
  Write-Host "Identifiant enregistre dans wrangler.toml : $($Matches[1])"
} else { Write-Host "Base deja configuree." }
npx wrangler d1 migrations apply pulsar --remote

Etape "4/6 Generation du site"
npm run build

Etape "5/6 Projet Pages"
try { npx wrangler pages project create pulsar --production-branch main } catch { Write-Host "Projet deja existant, on continue." }

Etape "6/6 Mise en ligne"
npx wrangler pages deploy public --project-name pulsar --branch main --commit-dirty=true

Write-Host "`nTermine. L'adresse du site est affichee ci-dessus (pulsar.pages.dev ou pulsar-xxx.pages.dev)." -ForegroundColor Green
Write-Host "Envoyez-moi cette adresse. L'achat et les licences demandent encore Stripe et les secrets (DEPLOIEMENT.md)."
