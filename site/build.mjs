// Assemble les pages (pages/*.html) dans le gabarit commun et écrit les fichiers finaux dans public/.
// Usage : node build.mjs   (aucune dépendance)
import { readFileSync, writeFileSync, readdirSync } from 'node:fs';
import { createHash } from 'node:crypto';

const cfg = JSON.parse(readFileSync(new URL('./site.config.json', import.meta.url), 'utf8'));
const missing = new Set();
const get = (path) => path.split('.').reduce((o, k) => (o == null ? o : o[k]), cfg);
const fill = (html) => html.replace(/\{\{([\w.]+)\}\}/g, (_, key) => {
  const v = get(key);
  if (v === undefined) throw new Error('Variable inconnue : ' + key);
  if (v === '') { missing.add(key); return `<span class="todo">[À compléter : ${key}]</span>`; }
  return String(v).replace(/[&<>]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' }[c]));
});

const NAV = [['/fonctionnalites', 'Fonctionnalités'], ['/#games', 'Jeux'], ['/telecharger', 'Télécharger'], ['/acheter-premium', 'Premium'], ['/nouveautes', 'Nouveautés'], ['/avis', 'Avis'], ['/faq', 'FAQ'], ['/support', 'Support']];
const esc = (s) => s.replace(/"/g, '&quot;');
// Adresse d'un fichier statique avec une empreinte de son contenu : le navigateur recharge dès que le fichier change
// (sinon un ancien script en cache pouvait tourner avec une nouvelle page).
const asset = (path) => path + '?v=' + createHash('sha1').update(readFileSync(new URL('./public' + path, import.meta.url))).digest('hex').slice(0, 8);

function layout({ title, description, path, noindex, script, body, jsonld }) {
  const url = cfg.siteUrl.replace(/\/$/, '') + (path === '/' ? '' : path);
  const full = path === '/' ? 'PULSAR — PC Performance Suite | Take control of your performance.' : `${title} — PULSAR`;
  return `<!doctype html>
<html lang="fr">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>${full}</title>
<meta name="description" content="${esc(description)}">
<meta name="theme-color" content="#03060b">
${noindex ? '<meta name="robots" content="noindex,nofollow">' : `<link rel="canonical" href="${url}">`}
<link rel="icon" type="image/svg+xml" href="/favicon.svg">
<meta property="og:type" content="website"><meta property="og:site_name" content="PULSAR">
<meta property="og:title" content="${esc(full)}"><meta property="og:description" content="${esc(description)}">
<meta property="og:url" content="${url}"><meta property="og:image" content="${cfg.siteUrl.replace(/\/$/, '')}/img/og.png"><meta property="og:locale" content="fr_FR">
<meta name="twitter:card" content="summary_large_image"><meta name="twitter:title" content="${esc(full)}"><meta name="twitter:description" content="${esc(description)}"><meta name="twitter:image" content="${cfg.siteUrl.replace(/\/$/, '')}/img/og.png">
<link rel="preload" href="/fonts/inter-latin-wght-normal.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="/fonts/space-grotesk-latin-wght-normal.woff2" as="font" type="font/woff2" crossorigin>
<link rel="stylesheet" href="${asset('/css/pulsar.css')}">
${jsonld ? `<script type="application/ld+json">${JSON.stringify(jsonld)}</script>` : ''}
</head>
<body>
<div class="halos" aria-hidden="true"><div class="grid-bg"></div><div class="halo h1"></div><div class="halo h2"></div><div class="halo h3"></div></div>
<div class="notice" id="notice" role="status"></div>
<header class="nav"><div class="wrap">
<a class="brand" href="/" aria-label="PULSAR, accueil"><img src="/img/logo.svg" alt="" width="34" height="34"><span>PULSAR<small>PC PERFORMANCE SUITE</small></span></a>
<button class="burger" aria-label="Menu" aria-expanded="false">☰</button>
<nav class="links" aria-label="Navigation principale">
${NAV.map(([h, l]) => `<a href="${h}"${h === path ? ' aria-current="page"' : ''}>${l}</a>`).join('\n')}
<a id="nav-account" href="/connexion">Connexion</a>
<a class="btn small" href="/acheter-premium">Acheter Premium</a>
</nav></div></header>
<main>
${body}
</main>
<footer><div class="wrap">
<div class="fcols">
<div><a class="brand" href="/"><img src="/img/logo.svg" alt="" width="34" height="34"><span>PULSAR</span></a><p>PC Performance Suite.<br>Take control of your performance.</p><p>Un logiciel Windows de monitoring et d'optimisation pour les joueurs, transparent et réversible.</p></div>
<div><h4>Produit</h4><a href="/fonctionnalites">Fonctionnalités</a><a href="/telecharger">Télécharger la démo</a><a href="/acheter-premium">Acheter Premium</a><a href="/licence">Mes licences</a><a href="/compte">Mon compte</a></div>
<div><h4>Aide</h4><a href="/nouveautes">Nouveautés</a><a href="/avis">Avis</a><a href="/faq">FAQ</a><a href="/support">Support</a><a href="/a-propos">À propos</a></div>
<div><h4>Légal</h4><a href="/cgv">Conditions générales de vente</a><a href="/confidentialite">Confidentialité</a><a href="/mentions-legales">Mentions légales</a></div>
</div>
<div class="copy"><span>© ${new Date().getFullYear()} PULSAR. Tous droits réservés.</span><span>Paiement sécurisé par Stripe · Prix TTC</span></div>
</div></footer>
<script src="${asset('/js/site.js')}" defer></script>
<script src="${asset('/js/fx.js')}" defer></script>
${script ? `<script src="${asset('/js/' + script)}" defer></script>` : ''}
</body>
</html>
`;
}

let count = 0;
const pages = [];
for (const file of readdirSync(new URL('./pages/', import.meta.url)).filter((f) => f.endsWith('.html'))) {
  const raw = readFileSync(new URL('./pages/' + file, import.meta.url), 'utf8').replace(/\r\n/g, '\n'); // Windows (CRLF) ou Linux (LF)
  const m = /^<!--meta (\{[\s\S]*?\}) -->\n/.exec(raw);
  if (!m) throw new Error(file + ' : bloc meta manquant');
  const meta = JSON.parse(m[1]);
  const html = layout({ ...meta, body: fill(raw.slice(m[0].length)), jsonld: meta.jsonld && JSON.parse(fill(JSON.stringify(meta.jsonld))) });
  const out = file === 'index.html' ? 'index.html' : file;
  writeFileSync(new URL('./public/' + out, import.meta.url), html);
  if (!meta.noindex) pages.push(meta.path);
  count++;
}
const base = cfg.siteUrl.replace(/\/$/, '');
writeFileSync(new URL('./public/sitemap.xml', import.meta.url),
  `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${pages.map((p) => `  <url><loc>${base}${p === '/' ? '' : p}</loc></url>`).join('\n')}\n</urlset>\n`);
writeFileSync(new URL('./public/robots.txt', import.meta.url),
  `User-agent: *\nAllow: /\nDisallow: /admin\nDisallow: /merci\nDisallow: /api/\nSitemap: ${base}/sitemap.xml\n`);
console.log(`${count} pages générées.`);
if (missing.size) console.warn('\n⚠ À compléter dans site.config.json avant la mise en ligne :\n  - ' + [...missing].join('\n  - '));
