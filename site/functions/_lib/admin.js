// Authentification de l'administration : jeton secret -> cookie de session signé (HttpOnly, SameSite=Strict).
import { HttpError, enc, toB64Url, fromB64Url, safeEqual, nowSec } from './util.js';
import { hmacHex } from './crypto.js';

const COOKIE = 'pulsar_admin';
const SESSION_SEC = 8 * 3600;

function secretFor(env) {
  if (!env.ADMIN_TOKEN || env.ADMIN_TOKEN.length < 24) throw new HttpError(503, 'not_configured', 'Administration non configurée (ADMIN_TOKEN, 24 caractères minimum).');
  return 'admin-session:' + env.ADMIN_TOKEN;
}

export async function makeSessionCookie(env) {
  const payload = toB64Url(enc.encode(JSON.stringify({ exp: nowSec() + SESSION_SEC })));
  const sig = await hmacHex(secretFor(env), payload);
  return `${COOKIE}=${payload}.${sig}; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=${SESSION_SEC}`;
}
export const clearCookie = () => `${COOKIE}=; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=0`;

export function checkToken(env, token) {
  secretFor(env);
  // Espaces ou retour à la ligne ajoutés par erreur au copier-coller (côté Cloudflare ou dans le champ) : ignorés.
  return typeof token === 'string' && safeEqual(token.trim(), env.ADMIN_TOKEN.trim());
}

export async function isAdmin(request, env) {
  const cookie = (request.headers.get('cookie') || '').split(/;\s*/).find((c) => c.startsWith(COOKIE + '='));
  if (!cookie) return false;
  const [payload, sig] = cookie.slice(COOKIE.length + 1).split('.');
  if (!payload || !sig) return false;
  if (!safeEqual(sig, await hmacHex(secretFor(env), payload))) return false;
  try { return JSON.parse(new TextDecoder().decode(fromB64Url(payload))).exp > nowSec(); } catch { return false; }
}

/** Exige une session valide ; pour les écritures, exige aussi une origine identique (anti-CSRF en plus de SameSite). */
export async function requireAdmin(request, env) {
  if (!(await isAdmin(request, env))) throw new HttpError(401, 'unauthorized', 'Connexion requise.');
  if (request.method !== 'GET') {
    const origin = request.headers.get('origin');
    if (!origin || origin !== new URL(request.url).origin) throw new HttpError(403, 'bad_origin', 'Origine refusée.');
  }
}
