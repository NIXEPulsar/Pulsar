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

// Lien de secours : GitHub redirige « latest/download/<fichier> » vers la dernière version publiée (sans appel d'API).
export function latestDownloadUrl(env, edition) {
  const repo = String(env.RELEASES_REPO || '');
  if (!/^[\w.-]+\/[\w.-]+$/.test(repo)) return null;
  return `https://github.com/${repo}/releases/latest/download/${FILES[edition === 'premium' ? 'premium' : 'demo']}`;
}
