// Retour de Google/Discord : vérifie le « state », récupère le profil, ouvre la session.
import { HttpError, safeEqual } from '../../../_lib/util.js';
import { rateLimit, audit } from '../../../_lib/db.js';
import { clientIp } from '../../../_lib/util.js';
import { fetchProfile } from '../../../_lib/oauth.js';
import { loginWithProvider, createSession, sessionCookie, readCookie } from '../../../_lib/account.js';

export const onRequestGet = async ({ env, params, request }) => {
  const url = new URL(request.url);
  const back = (msg, extra = {}) => new Response(null, { status: 302, headers: {
    location: new URL('/connexion?erreur=' + encodeURIComponent(msg), request.url).toString(),
    'set-cookie': 'pulsar_oauth=; Path=/api/auth; HttpOnly; Secure; SameSite=Lax; Max-Age=0', ...extra } });
  try {
    await rateLimit(env, 'oauth:' + clientIp(request), 30, 600);
    if (url.searchParams.get('error')) return back('Connexion annulée.');
    const cookie = readCookie(request, 'pulsar_oauth') || '';
    const [state, next] = cookie.split('.');
    const got = url.searchParams.get('state') || '';
    const code = url.searchParams.get('code') || '';
    if (!state || !code || !safeEqual(state, got)) return back('Connexion expirée. Réessayez.');
    const profile = await fetchProfile(env, params.provider, code);
    const userId = await loginWithProvider(env, { provider: params.provider, ...profile });
    await audit(env, 'customer', 'login_' + params.provider, userId);
    const headers = new Headers({ location: new URL(next === 'achat' ? '/acheter-premium' : '/compte', request.url).toString(), 'cache-control': 'no-store' });
    headers.append('set-cookie', sessionCookie(await createSession(env, userId)));
    headers.append('set-cookie', 'pulsar_oauth=; Path=/api/auth; HttpOnly; Secure; SameSite=Lax; Max-Age=0');
    return new Response(null, { status: 302, headers });
  } catch (e) {
    if (e instanceof HttpError) return back(e.message);
    console.error('OAuth :', e && e.stack || e);
    return back('Erreur interne. Réessayez dans un instant.');
  }
};
