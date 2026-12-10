// Démarre la connexion Google/Discord : un « state » aléatoire est mémorisé dans un cookie court, puis redirection.
import { authorizeUrl, newState } from '../../../_lib/oauth.js';
import { json, HttpError } from '../../../_lib/util.js';

export const onRequestGet = async ({ env, params, request }) => {
  try {
    const state = newState();
    const q = new URL(request.url).searchParams;
    const appCode = q.get('next') === 'app' && /^[0-9a-f]{32}$/.test(q.get('code') || '') ? q.get('code') : null;
    const next = appCode ? 'app.' + appCode : q.get('next') === 'achat' ? 'achat' : 'compte';
    return new Response(null, { status: 302, headers: {
      location: authorizeUrl(env, params.provider, state),
      'set-cookie': `pulsar_oauth=${state}.${next}; Path=/api/auth; HttpOnly; Secure; SameSite=Lax; Max-Age=600`,
      'cache-control': 'no-store',
    } });
  } catch (e) {
    if (e instanceof HttpError) return Response.redirect(new URL('/connexion?erreur=' + encodeURIComponent(e.message), request.url).toString(), 302);
    console.error(e); return json({ error: 'server_error' }, 500);
  }
};
