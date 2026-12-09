// Dernière version publiée par l'intégration continue dans le dépôt public de téléchargement.
// Aucune valeur inventée : si le dépôt ou le fichier n'existe pas, on renvoie null.
const FILES = { demo: 'PulsarDemoSetup.exe', premium: 'PulsarSetup.exe' };

export async function githubRelease(env, edition) {
  const repo = String(env.RELEASES_REPO || '');
  if (!/^[\w.-]+\/[\w.-]+$/.test(repo)) return null;
  const file = FILES[edition === 'premium' ? 'premium' : 'demo'];
  try {
    const res = await fetch(`https://api.github.com/repos/${repo}/releases/latest`, {
      headers: { accept: 'application/vnd.github+json', 'user-agent': 'pulsar-site' },
      cf: { cacheTtl: 300, cacheEverything: true },
    });
    if (!res.ok) return null;
    const j = await res.json();
    const asset = (j.assets || []).find((a) => a.name === file);
    if (!asset || !String(asset.browser_download_url || '').startsWith('https://')) return null;
    const m = new RegExp(file.replace('.', '\\.') + '[^:]*:\\s*([0-9a-f]{64})', 'i').exec(j.body || '');
    return {
      version: String(j.tag_name || '').replace(/^v/, ''),
      size_bytes: asset.size || null,
      sha256: m ? m[1].toLowerCase() : null,
      notes: '',
      min_windows: null,
      published_at: Math.floor(Date.parse(j.published_at || asset.updated_at || '') / 1000) || Math.floor(Date.now() / 1000),
      download_url: asset.browser_download_url,
    };
  } catch { return null; }
}

// Historique des versions publiées (une entrée par version, de la plus récente à la plus ancienne). Sans dépôt ou si GitHub ne répond pas : liste vide.
export async function githubVersions(env, limit = 40) {
  const repo = String(env.RELEASES_REPO || '');
  if (!/^[\w.-]+\/[\w.-]+$/.test(repo)) return [];
  try {
    const res = await fetch(`https://api.github.com/repos/${repo}/releases?per_page=${Math.min(100, limit)}`, {
      headers: { accept: 'application/vnd.github+json', 'user-agent': 'pulsar-site' },
      cf: { cacheTtl: 300, cacheEverything: true },
    });
    if (!res.ok) return [];
    const list = await res.json();
    return (Array.isArray(list) ? list : [])
      .filter((r) => r && !r.draft && !r.prerelease && /^v?\d+(\.\d+){1,3}$/.test(String(r.tag_name || '')))
      .map((r) => ({ version: String(r.tag_name).replace(/^v/, ''), published_at: Math.floor(Date.parse(r.published_at || r.created_at || '') / 1000) || 0 }))
      .filter((r) => r.published_at > 0)
      .slice(0, limit);
  } catch { return []; }
}

// Nombre de téléchargements réellement faits du fichier (compteur de GitHub, toutes versions confondues). null si GitHub ne répond pas.
export async function githubDownloadStats(env) {
  const repo = String(env.RELEASES_REPO || '');
  if (!/^[\w.-]+\/[\w.-]+$/.test(repo)) return null;
  try {
    const res = await fetch(`https://api.github.com/repos/${repo}/releases?per_page=100`, {
      headers: { accept: 'application/vnd.github+json', 'user-agent': 'pulsar-site' },
      cf: { cacheTtl: 300, cacheEverything: true },
    });
    if (!res.ok) return null;
    const list = await res.json();
    if (!Array.isArray(list)) return null;
    let total = 0, latest = null;
    for (const r of list) {
      const a = (r.assets || []).find((x) => x.name === FILES.premium);
      if (!a) continue;
      total += Number(a.download_count) || 0;
      if (!latest) latest = { version: String(r.tag_name || '').replace(/^v/, ''), count: Number(a.download_count) || 0 };
    }
    return { total, latest, versions: list.length };
  } catch { return null; }
}

// Lien de secours : GitHub redirige « latest/download/<fichier> » vers la dernière version publiée (sans appel d'API).
export function latestDownloadUrl(env, edition) {
  const repo = String(env.RELEASES_REPO || '');
  if (!/^[\w.-]+\/[\w.-]+$/.test(repo)) return null;
  return `https://github.com/${repo}/releases/latest/download/${FILES[edition === 'premium' ? 'premium' : 'demo']}`;
}
