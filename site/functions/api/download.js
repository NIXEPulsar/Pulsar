// Téléchargement : redirige vers le véritable fichier publié depuis l'administration.
import { first } from '../_lib/db.js';

export async function onRequestGet({ env }) {
  const r = await first(env, 'SELECT download_url FROM releases WHERE is_current = 1 ORDER BY id DESC LIMIT 1').catch(() => null);
  if (!r) return new Response('Aucune version n\'est publiée pour le moment. Revenez bientôt.', { status: 404, headers: { 'content-type': 'text/plain; charset=utf-8' } });
  return Response.redirect(r.download_url, 302);
}
