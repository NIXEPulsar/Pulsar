// Compte client : inscription, connexion, profil, rattachement d'une licence, gestion des appareils.
import { handle, json, readJson, clientIp, normEmail, HttpError } from '../../_lib/util.js';
import { rateLimit, first, run, audit } from '../../_lib/db.js';
import {
  registerUser, checkPassword, createSession, sessionCookie, clearCookie, currentUser, requireUser, endSession,
  accountLicenses, accountOrders, deleteAccount, hashPassword, validatePassword, cleanName, claimAppLogin,
} from '../../_lib/account.js';
import { findByKey, rotateKey } from '../../_lib/license.js';
import { encryptText, decryptText, normalizeKey } from '../../_lib/crypto.js';

const withSession = async (env, userId, body) => json(body, 200, { 'set-cookie': sessionCookie(await createSession(env, userId)) });
const publicUser = (u, providers) => ({ email: u.email, name: u.name || '', emailVerified: !!u.email_verified, hasPassword: !!u.password_hash, providers });

async function me(env, u) {
  const ids = await env.DB.prepare('SELECT provider FROM identities WHERE user_id = ?').bind(u.id).all();
  return { user: publicUser(u, (ids.results || []).map((r) => r.provider)), licenses: await accountLicenses(env, u.id), orders: await accountOrders(env, u.id), ...available(env) };
}

const available = (env) => ({ available: { google: !!(env.GOOGLE_CLIENT_ID && env.GOOGLE_CLIENT_SECRET), discord: !!(env.DISCORD_CLIENT_ID && env.DISCORD_CLIENT_SECRET) } });

const actions = {
  async register({ request, env }) {
    await rateLimit(env, 'reg:' + clientIp(request), 10, 3600);
    const b = await readJson(request);
    const id = await registerUser(env, b);
    await audit(env, 'customer', 'account_created', id);
    return withSession(env, id, { ok: true });
  },

  async login({ request, env }) {
    const ip = clientIp(request);
    await rateLimit(env, 'login:' + ip, 20, 600);
    const b = await readJson(request);
    const email = normEmail(b.email);
    await rateLimit(env, 'loginmail:' + email.slice(0, 120), 8, 600);
    const u = await first(env, 'SELECT id, password_hash FROM users WHERE email = ?', email);
    const ok = await checkPassword(String(b.password || '').slice(0, 128), u && u.password_hash);
    if (!u || !ok) throw new HttpError(401, 'bad_credentials', 'E-mail ou mot de passe incorrect. (Compte créé avec Google ou Discord ? Utilisez le bouton correspondant.)');
    return withSession(env, u.id, { ok: true });
  },

  /** Application de bureau : connexion e-mail + mot de passe, le jeton de session est rendu dans la réponse (en plus du cookie). */
  async applogin({ request, env }) {
    const ip = clientIp(request);
    await rateLimit(env, 'login:' + ip, 20, 600);
    const b = await readJson(request);
    const email = normEmail(b.email);
    await rateLimit(env, 'loginmail:' + email.slice(0, 120), 8, 600);
    const u = await first(env, 'SELECT id, password_hash FROM users WHERE email = ?', email);
    const ok = await checkPassword(String(b.password || '').slice(0, 128), u && u.password_hash);
    if (!u || !ok) throw new HttpError(401, 'bad_credentials', 'E-mail ou mot de passe incorrect. (Compte créé avec Google ou Discord ? Utilisez le bouton correspondant.)');
    return json({ ok: true, token: await createSession(env, u.id) });
  },

  /** Application de bureau : récupère la session ouverte dans le navigateur (Google/Discord) avec le code secret de l'application. */
  async appclaim({ request, env }) {
    await rateLimit(env, 'appclaim:' + clientIp(request), 120, 600);
    const b = await readJson(request);
    const code = String(b.code || '');
    if (!/^[0-9a-f]{32}$/.test(code)) throw new HttpError(400, 'bad_code', 'Code invalide.');
    const token = await claimAppLogin(env, code);
    return json(token ? { ok: true, token } : { ok: false, pending: true });
  },

  async logout({ request, env }) {
    await endSession(env, request);
    return json({ ok: true }, 200, { 'set-cookie': clearCookie() });
  },

  async me({ request, env }) {
    const u = await currentUser(env, request);
    return json(u ? await me(env, u) : { user: null, licenses: [], ...available(env) });
  },

  async profile({ request, env }) {
    const u = await requireUser(env, request);
    const b = await readJson(request);
    if (b.name !== undefined) await run(env, 'UPDATE users SET name = ? WHERE id = ?', cleanName(b.name) || null, u.id);
    if (b.newPassword !== undefined) {
      validatePassword(b.newPassword);
      if (u.password_hash && !(await checkPassword(String(b.currentPassword || '').slice(0, 128), u.password_hash)))
        throw new HttpError(403, 'bad_credentials', 'Mot de passe actuel incorrect.');
      await run(env, 'UPDATE users SET password_hash = ? WHERE id = ?', await hashPassword(b.newPassword), u.id);
    }
    return json({ ok: true });
  },

  /** Rattache au compte une licence déjà achetée, à partir de sa clé. */
  async claim({ request, env }) {
    const u = await requireUser(env, request);
    await rateLimit(env, 'claim:' + clientIp(request), 10, 600);
    const b = await readJson(request);
    const lic = await findByKey(env, b.key);
    if (!lic) throw new HttpError(404, 'invalid_key', 'Clé de licence inconnue.');
    if (lic.user_id && lic.user_id !== u.id) throw new HttpError(409, 'already_claimed', 'Cette licence est déjà rattachée à un autre compte.');
    await run(env, 'UPDATE licenses SET user_id = ?, key_acct = ? WHERE id = ?', u.id, await encryptText(env, normalizeKey(b.key)), lic.id);
    await audit(env, 'customer', 'license_claimed', lic.id);
    return json({ ok: true });
  },

  /** Libère un appareil d'une licence du compte. */
  async release({ request, env }) {
    const u = await requireUser(env, request);
    const b = await readJson(request);
    const lic = await first(env, 'SELECT id FROM licenses WHERE id = ? AND user_id = ?', String(b.licenseId || ''), u.id);
    if (!lic) throw new HttpError(404, 'not_found', 'Licence introuvable.');
    await run(env, 'DELETE FROM activations WHERE license_id = ? AND id = ?', lic.id, String(b.activationId || ''));
    return json({ ok: true });
  },

  /** Nouvelle clé pour une licence du compte (clé perdue) : l'ancienne devient inutilisable, les appareils sont libérés. */
  async newkey({ request, env }) {
    const u = await requireUser(env, request);
    await rateLimit(env, 'newkey:' + u.id, 5, 3600);
    const b = await readJson(request);
    const lic = await first(env, "SELECT id FROM licenses WHERE id = ? AND user_id = ? AND status = 'active'", String(b.licenseId || ''), u.id);
    if (!lic) throw new HttpError(404, 'not_found', 'Licence introuvable.');
    const key = await rotateKey(env, lic.id);
    await audit(env, 'customer', 'license_rekeyed_from_account', lic.id);
    return json({ licenseKey: key });
  },

  /** Réaffiche la clé d'une licence du compte (mot de passe redemandé si le compte en a un). */
  async showkey({ request, env }) {
    const u = await requireUser(env, request);
    await rateLimit(env, 'showkey:' + u.id, 10, 600);
    const b = await readJson(request);
    if (u.password_hash && !(await checkPassword(String(b.password || '').slice(0, 128), u.password_hash)))
      throw new HttpError(403, 'bad_credentials', 'Mot de passe incorrect.');
    const lic = await first(env, "SELECT key_acct FROM licenses WHERE id = ? AND user_id = ? AND status = 'active'", String(b.licenseId || ''), u.id);
    if (!lic || !lic.key_acct) throw new HttpError(404, 'not_found', 'Clé indisponible : générez-en une nouvelle.');
    return json({ licenseKey: await decryptText(env, lic.key_acct) });
  },

  async delete({ request, env }) {
    const u = await requireUser(env, request);
    const b = await readJson(request);
    if (u.password_hash && !(await checkPassword(String(b.password || '').slice(0, 128), u.password_hash)))
      throw new HttpError(403, 'bad_credentials', 'Mot de passe incorrect.');
    await deleteAccount(env, u.id);
    await audit(env, 'customer', 'account_deleted', u.id);
    return json({ ok: true }, 200, { 'set-cookie': clearCookie() });
  },
};

const POST_ONLY = new Set(['register', 'login', 'applogin', 'appclaim', 'logout', 'profile', 'claim', 'release', 'newkey', 'showkey', 'delete']);

export const onRequest = handle(async (ctx) => {
  const name = ctx.params.action;
  const fn = Object.prototype.hasOwnProperty.call(actions, name) ? actions[name] : null;
  if (!fn) throw new HttpError(404, 'not_found', 'Introuvable.');
  const method = ctx.request.method;
  if (POST_ONLY.has(name) ? method !== 'POST' : method !== 'GET') throw new HttpError(405, 'method_not_allowed', 'Méthode non autorisée.');
  return fn(ctx);
});
