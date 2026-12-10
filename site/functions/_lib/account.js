// Comptes clients : mots de passe (PBKDF2), sessions par cookie HttpOnly, rattachement des licences.
import { HttpError, enc, toB64, fromB64, toHex, nowSec, newId, safeEqual, normEmail, isEmail } from './util.js';
import { first, run, all, q } from './db.js';

export const COOKIE = 'pulsar_session';
export const SESSION_SEC = 30 * 86400;
const ITER = 100000; // maximum accepté par Cloudflare Workers

async function pbkdf2(password, salt, iter) {
  const k = await crypto.subtle.importKey('raw', enc.encode(password), 'PBKDF2', false, ['deriveBits']);
  return new Uint8Array(await crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-256', salt, iterations: iter }, k, 256));
}
export async function hashPassword(password) {
  const salt = crypto.getRandomValues(new Uint8Array(16));
  return `pbkdf2$${ITER}$${toB64(salt)}$${toB64(await pbkdf2(password, salt, ITER))}`;
}
export async function checkPassword(password, stored) {
  // Si le compte n'existe pas ou n'a pas de mot de passe, on fait quand même le calcul : même durée de réponse.
  const [alg, iter, salt, hash] = String(stored || 'pbkdf2$' + ITER + '$AAAAAAAAAAAAAAAAAAAAAA==$AAAA').split('$');
  const got = toB64(await pbkdf2(password, fromB64(salt), Number(iter) || ITER));
  return Boolean(stored) && alg === 'pbkdf2' && safeEqual(got, hash);
}

export function validatePassword(p) {
  if (typeof p !== 'string' || p.length < 8) throw new HttpError(400, 'weak_password', 'Le mot de passe doit contenir au moins 8 caractères.');
  if (p.length > 128) throw new HttpError(400, 'weak_password', 'Mot de passe trop long (128 caractères maximum).');
}
export const cleanName = (n) => String(n || '').replace(/[<>\u0000-\u001f]/g, '').trim().slice(0, 60);

const sha = async (s) => toHex(await crypto.subtle.digest('SHA-256', enc.encode(s)));

export async function createSession(env, userId) {
  const raw = toHex(crypto.getRandomValues(new Uint8Array(32)));
  await run(env, 'INSERT INTO sessions(token_hash, user_id, expires) VALUES(?,?,?)', await sha(raw), userId, nowSec() + SESSION_SEC);
  if (Math.random() < 0.02) await run(env, 'DELETE FROM sessions WHERE expires < ?', nowSec()).catch(() => {});
  return raw;
}
export const sessionCookie = (raw, maxAge = SESSION_SEC) =>
  `${COOKIE}=${raw}; Path=/; HttpOnly; Secure; SameSite=Lax; Max-Age=${maxAge}`;
export const clearCookie = () => sessionCookie('', 0);

export function readCookie(request, name) {
  for (const part of (request.headers.get('cookie') || '').split(';')) {
    const i = part.indexOf('=');
    if (i > 0 && part.slice(0, i).trim() === name) return part.slice(i + 1).trim();
  }
  return null;
}

/** Utilisateur connecté (ou null). */
export async function currentUser(env, request) {
  const raw = readCookie(request, COOKIE);
  if (!raw || !/^[0-9a-f]{64}$/.test(raw)) return null;
  return first(env,
    'SELECT u.id, u.email, u.email_verified, u.name, u.password_hash FROM sessions s JOIN users u ON u.id = s.user_id WHERE s.token_hash = ? AND s.expires > ?',
    await sha(raw), nowSec());
}
export async function requireUser(env, request) {
  const u = await currentUser(env, request);
  if (!u) throw new HttpError(401, 'not_logged_in', 'Connectez-vous pour continuer.');
  return u;
}
export const endSession = async (env, request) => {
  const raw = readCookie(request, COOKIE);
  if (raw) await run(env, 'DELETE FROM sessions WHERE token_hash = ?', await sha(raw));
};

export async function registerUser(env, { email, password, name }) {
  const e = normEmail(email);
  if (!isEmail(e)) throw new HttpError(400, 'bad_email', 'Adresse e-mail invalide.');
  validatePassword(password);
  if (await first(env, 'SELECT id FROM users WHERE email = ?', e))
    throw new HttpError(409, 'email_taken', 'Un compte existe déjà avec cette adresse. Connectez-vous.');
  const id = newId();
  await run(env, 'INSERT INTO users(id, email, email_verified, name, password_hash, created_at) VALUES(?,?,0,?,?,?)',
    id, e, cleanName(name) || null, await hashPassword(password), nowSec());
  return id;
}

/**
 * Connexion Google/Discord. L'adresse n'est utilisée que si le fournisseur la déclare vérifiée.
 * Un compte à mot de passe jamais vérifié et portant la même adresse est repris : son mot de passe est supprimé,
 * pour que personne ne puisse « réserver » l'adresse d'un autre.
 */
export async function loginWithProvider(env, { provider, providerId, email, emailVerified, name }) {
  const known = await first(env, 'SELECT user_id FROM identities WHERE provider = ? AND provider_id = ?', provider, providerId);
  if (known) return known.user_id;
  const e = normEmail(email);
  if (!emailVerified || !isEmail(e)) throw new HttpError(400, 'email_unverified', `Votre adresse e-mail ${provider === 'google' ? 'Google' : 'Discord'} n'est pas vérifiée : connexion impossible.`);
  let user = await first(env, 'SELECT id, email_verified FROM users WHERE email = ?', e);
  let id;
  if (user) {
    id = user.id;
    if (!user.email_verified) {
      await run(env, 'UPDATE users SET email_verified = 1, password_hash = NULL WHERE id = ?', id);
      await run(env, 'DELETE FROM sessions WHERE user_id = ?', id);
    }
  } else {
    id = newId();
    await run(env, 'INSERT INTO users(id, email, email_verified, name, password_hash, created_at) VALUES(?,?,1,?,NULL,?)', id, e, cleanName(name) || null, nowSec());
  }
  await run(env, 'INSERT INTO identities(provider, provider_id, user_id) VALUES(?,?,?)', provider, providerId, id);
  return id;
}

/** Licences du compte, avec leurs appareils (jamais la clé en clair : seulement les 4 derniers caractères). */
export async function accountLicenses(env, userId) {
  const lics = await all(env, 'SELECT id, key_hint, status, max_activations, created_at FROM licenses WHERE user_id = ? ORDER BY created_at DESC', userId);
  const out = [];
  for (const l of lics) {
    const acts = await all(env, 'SELECT id, machine_name, app_version, first_seen, last_seen FROM activations WHERE license_id = ? ORDER BY first_seen', l.id);
    out.push({
      id: l.id, keyHint: l.key_hint, status: l.status, maxActivations: l.max_activations, purchasedAt: l.created_at,
      activations: acts.map((a) => ({ id: a.id, name: a.machine_name || 'Appareil', appVersion: a.app_version, firstSeen: a.first_seen, lastSeen: a.last_seen })),
    });
  }
  return out;
}

/** Historique d'achats du compte (une ligne par commande payée d'une licence du compte). */
export async function accountOrders(env, userId) {
  const rows = await all(env,
    'SELECT o.id, o.amount, o.currency, o.status, o.created_at, l.key_hint FROM orders o JOIN licenses l ON l.id = o.license_id WHERE l.user_id = ? ORDER BY o.created_at DESC', userId);
  return rows.map((o) => ({ reference: o.id.slice(-10), amount: o.amount, currency: o.currency, status: o.status, date: o.created_at, keyHint: o.key_hint }));
}

export const deleteAccount = (env, userId) => env.DB.batch([
  q(env, 'UPDATE licenses SET user_id = NULL, key_acct = NULL WHERE user_id = ?', userId),
  q(env, 'DELETE FROM sessions WHERE user_id = ?', userId),
  q(env, 'DELETE FROM identities WHERE user_id = ?', userId),
  q(env, 'DELETE FROM users WHERE id = ?', userId),
]);

/** Application de bureau : le navigateur dépose l'utilisateur authentifié sous le hash du code secret de l'application (10 min, usage unique). */
export async function storeAppLogin(env, code, userId) {
  await run(env, 'DELETE FROM app_logins WHERE expires < ?', nowSec()).catch(() => {});
  await run(env, 'INSERT OR REPLACE INTO app_logins(code_hash, user_id, expires) VALUES(?,?,?)', await sha(code), userId, nowSec() + 600);
}
/** Réclamé par l'application : renvoie un jeton de session (une seule fois) ou null si la connexion n'est pas (encore) faite. */
export async function claimAppLogin(env, code) {
  const h = await sha(code);
  const row = await first(env, 'SELECT user_id FROM app_logins WHERE code_hash = ? AND expires > ?', h, nowSec());
  if (!row) return null;
  await run(env, 'DELETE FROM app_logins WHERE code_hash = ?', h);
  return createSession(env, row.user_id);
}
