// Démarre la connexion Google/Discord : un « state » aléatoire est mémorisé dans un cookie court, puis redirection.
import { authorizeUrl, newState } from '../../../_lib/oauth.js';
import { json, HttpError } from '../../../_lib/util.js';

export const onRequestGet = async ({ env, params, request }) => {
  try {
    const state = newState();
    const next = new URL(request.url).searchParams.get('next') === 'achat' ? 'achat' : 'compte';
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
