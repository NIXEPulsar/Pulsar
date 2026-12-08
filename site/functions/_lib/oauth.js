// Connexion Google et Discord (OAuth 2.0, flux « code »). Les identifiants se règlent dans les secrets Cloudflare.
import { HttpError, toHex } from './util.js';

export const PROVIDERS = {
  google: {
    label: 'Google', idVar: 'GOOGLE_CLIENT_ID', secretVar: 'GOOGLE_CLIENT_SECRET',
    authUrl: 'https://accounts.google.com/o/oauth2/v2/auth', tokenUrl: 'https://oauth2.googleapis.com/token',
    userUrl: 'https://openidconnect.googleapis.com/v1/userinfo', scope: 'openid email profile',
    profile: (u) => ({ providerId: String(u.sub || ''), email: u.email, emailVerified: u.email_verified === true, name: u.name }),
  },
  discord: {
    label: 'Discord', idVar: 'DISCORD_CLIENT_ID', secretVar: 'DISCORD_CLIENT_SECRET',
    authUrl: 'https://discord.com/oauth2/authorize', tokenUrl: 'https://discord.com/api/oauth2/token',
    userUrl: 'https://discord.com/api/users/@me', scope: 'identify email',
    profile: (u) => ({ providerId: String(u.id || ''), email: u.email, emailVerified: u.verified === true, name: u.global_name || u.username }),
  },
};

export function provider(env, name) {
  const p = Object.prototype.hasOwnProperty.call(PROVIDERS, name) ? PROVIDERS[name] : null;
  if (!p) throw new HttpError(404, 'not_found', 'Fournisseur inconnu.');
  if (!env[p.idVar] || !env[p.secretVar]) throw new HttpError(503, 'not_configured', `La connexion ${p.label} n'est pas encore activée sur ce site.`);
  return p;
}

export const redirectUri = (env, name) => String(env.SITE_URL || '').replace(/\/$/, '') + `/api/auth/${name}/callback`;
export const newState = () => toHex(crypto.getRandomValues(new Uint8Array(24)));

export function authorizeUrl(env, name, state) {
  const p = provider(env, name);
  const u = new URL(p.authUrl);
  u.search = new URLSearchParams({
    client_id: env[p.idVar], redirect_uri: redirectUri(env, name), response_type: 'code', scope: p.scope, state,
    ...(name === 'google' ? { prompt: 'select_account' } : {}),
  });
  return u.toString();
}

/** Échange le code contre le profil du fournisseur. */
export async function fetchProfile(env, name, code) {
  const p = provider(env, name);
  const tokenRes = await fetch(p.tokenUrl, {
    method: 'POST', headers: { 'content-type': 'application/x-www-form-urlencoded', accept: 'application/json' },
    body: new URLSearchParams({ grant_type: 'authorization_code', code, redirect_uri: redirectUri(env, name), client_id: env[p.idVar], client_secret: env[p.secretVar] }),
  });
  const tok = await tokenRes.json().catch(() => ({}));
  if (!tokenRes.ok || !tok.access_token) throw new HttpError(502, 'oauth_failed', `${p.label} a refusé la connexion.`);
  const userRes = await fetch(p.userUrl, { headers: { authorization: 'Bearer ' + tok.access_token, accept: 'application/json' } });
  const user = await userRes.json().catch(() => ({}));
  if (!userRes.ok) throw new HttpError(502, 'oauth_failed', `Profil ${p.label} indisponible.`);
  const prof = p.profile(user);
  if (!prof.providerId) throw new HttpError(502, 'oauth_failed', `Profil ${p.label} invalide.`);
  return prof;
}
