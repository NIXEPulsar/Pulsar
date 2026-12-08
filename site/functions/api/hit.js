// Réception d'une page vue (envoyée par le navigateur). Toujours 204 : le visiteur n'a rien à voir.
import { clientIp } from '../_lib/util.js';
import { rateLimit } from '../_lib/db.js';
import { cleanPath, recordHit } from '../_lib/analytics.js';

export const onRequestPost = async ({ request, env }) => {
  try {
    if (new URL(request.url).origin !== (request.headers.get('origin') || new URL(request.url).origin)) return new Response(null, { status: 204 });
    await rateLimit(env, 'hit:' + clientIp(request), 120, 600);
    const body = await request.json().catch(() => ({}));
    const path = body && typeof body.path === 'string' ? cleanPath(body.path) : null;
    if (path) await recordHit(env, request, path);
  } catch { /* la mesure ne doit jamais gêner le site */ }
  return new Response(null, { status: 204, headers: { 'cache-control': 'no-store' } });
};
