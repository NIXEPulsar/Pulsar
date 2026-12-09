// Téléchargement : redirige vers le véritable fichier publié depuis l'administration.
// Un seul installateur public : il démarre en Démo et passe en Premium avec une clé de licence. (?edition=demo : installateur Démo verrouillé, hérité.)
import { first } from '../_lib/db.js';
import { githubRelease, latestDownloadUrl } from '../_lib/github.js';
import { recordDownload } from '../_lib/analytics.js';

export async function onRequestGet({ env, request }) {
  const edition = new URL(request?.url || 'https://x/').searchParams.get('edition') === 'demo' ? 'demo' : 'premium';
  let r = await first(env, 'SELECT download_url, published_at FROM releases WHERE is_current = 1 AND edition = ? ORDER BY id DESC LIMIT 1', edition).catch(() => null);
  // Une version saisie à la main ne doit jamais masquer une version plus récente publiée par la compilation.
  if (r) { const g = await githubRelease(env, edition); if (g && g.published_at > (r.published_at || 0)) r = null; }
  if (!r) {
    const g = await githubRelease(env, edition);
    if (g) { await recordDownload(env, request).catch(() => {}); return Response.redirect(g.download_url, 302); }
    const u = latestDownloadUrl(env, edition);
    if (u) { await recordDownload(env, request).catch(() => {}); return Response.redirect(u, 302); }
  }
  if (!r) return new Response('Aucune version n\'est publiée pour le moment. Revenez bientôt.', { status: 404, headers: { 'content-type': 'text/plain; charset=utf-8' } });
  await recordDownload(env, request).catch(() => {});
  return Response.redirect(r.download_url, 302);
}
