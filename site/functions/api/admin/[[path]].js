// API d'administration (une seule fonction, routage interne). Tout est protégé par la session admin, sauf /login.
import { handle, json, readJson, HttpError, nowSec, clientIp, normEmail, isEmail } from '../../_lib/util.js';
import { first, all, run, rateLimit, audit } from '../../_lib/db.js';
import { checkToken, makeSessionCookie, clearCookie, requireAdmin, isAdmin } from '../../_lib/admin.js';
import { createLicense, rotateKey } from '../../_lib/license.js';
import { sendMail, licenseMail } from '../../_lib/mail.js';
import { visitStats, accountStats, downloadStats } from '../../_lib/analytics.js';
import { githubDownloadStats } from '../../_lib/github.js';

const EDITABLE_SETTINGS = ['site_notice', 'support_email', 'min_windows'];
const id = (s) => { if (!/^[A-Za-z0-9-]{8,64}$/.test(s || '')) throw new HttpError(400, 'bad_id', 'Identifiant invalide.'); return s; };

async function route(ctx) {
  const { request, env, params } = ctx;
  const parts = (params.path || []);
  const key = parts.join('/');
  const method = request.method;

  if (key === 'login' && method === 'POST') {
    await rateLimit(env, 'adm:' + clientIp(request), 8, 900);
    const b = await readJson(request);
    if (!checkToken(env, b.token)) {
      const got = typeof b.token === 'string' ? b.token.trim().length : 0;
      throw new HttpError(401, 'bad_credentials', `Jeton incorrect (reçu : ${got} caractères ; le serveur en attend ${env.ADMIN_TOKEN.trim().length}).`);
    }
    return json({ ok: true }, 200, { 'set-cookie': await makeSessionCookie(env) });
  }
  if (key === 'logout' && method === 'POST') return json({ ok: true }, 200, { 'set-cookie': clearCookie() });
  if (key === 'me') return json({ admin: await isAdmin(request, env) });

  await requireAdmin(request, env);

  if (key === 'stats' && method === 'GET') {
    const since = nowSec() - 30 * 86400;
    return json({
      orders: await first(env, "SELECT COUNT(*) AS n, COALESCE(SUM(amount),0) AS cents FROM orders WHERE status='paid'"),
      last30: await first(env, "SELECT COUNT(*) AS n, COALESCE(SUM(amount),0) AS cents FROM orders WHERE status='paid' AND created_at >= ?", since),
      refunded: (await first(env, "SELECT COUNT(*) AS n FROM orders WHERE status <> 'paid'")).n,
      licenses: await first(env, "SELECT SUM(status='active') AS active, SUM(status='revoked') AS revoked FROM licenses"),
      activations: (await first(env, 'SELECT COUNT(*) AS n FROM activations')).n,
      visits: await visitStats(env),
      accounts: await accountStats(env),
      downloads: { clicks: await downloadStats(env), github: await githubDownloadStats(env) },
      recent: await all(env, 'SELECT id, email, amount, currency, country, status, created_at FROM orders ORDER BY created_at DESC LIMIT 50'),
    });
  }

  if (key === 'accounts' && method === 'GET') {
    const term = (new URL(request.url).searchParams.get('q') || '').trim().toLowerCase().slice(0, 100);
    const base = `SELECT u.id, u.email, u.name, u.created_at, (u.password_hash IS NOT NULL) AS has_password,
      (SELECT GROUP_CONCAT(DISTINCT i.provider) FROM identities i WHERE i.user_id = u.id) AS providers,
      (SELECT COUNT(*) FROM licenses l WHERE l.user_id = u.id) AS licenses FROM users u`;
    const rows = term
      ? await all(env, base + ' WHERE LOWER(u.email) LIKE ? OR LOWER(COALESCE(u.name, \'\')) LIKE ? ORDER BY u.created_at DESC LIMIT 200', '%' + term + '%', '%' + term + '%')
      : await all(env, base + ' ORDER BY u.created_at DESC LIMIT 200');
    return json({ accounts: rows, total: (await first(env, 'SELECT COUNT(*) AS n FROM users')).n });
  }

  if (key === 'licenses' && method === 'GET') {
    const term = (new URL(request.url).searchParams.get('q') || '').trim().toLowerCase().slice(0, 100);
    const rows = term
      ? await all(env, 'SELECT id, email, key_hint, status, max_activations, source, created_at, (SELECT COUNT(*) FROM activations a WHERE a.license_id = licenses.id) AS devices FROM licenses WHERE email LIKE ? OR key_hint = ? OR id LIKE ? ORDER BY created_at DESC LIMIT 100', `%${term}%`, term.toUpperCase(), term + '%')
      : await all(env, 'SELECT id, email, key_hint, status, max_activations, source, created_at, (SELECT COUNT(*) FROM activations a WHERE a.license_id = licenses.id) AS devices FROM licenses ORDER BY created_at DESC LIMIT 100');
    return json({ licenses: rows });
  }
  if (key === 'licenses' && method === 'POST') {
    const b = await readJson(request);
    const email = normEmail(b.email);
    if (!isEmail(email)) throw new HttpError(400, 'bad_email', 'Adresse e-mail invalide.');
    const { id: licId, key: licKey } = await createLicense(env, { email, source: 'manual' });
    await audit(env, 'admin', 'license_created_manual', licId);
    if (b.send) await sendMail(env, { to: email, ...licenseMail(env, licKey) });
    return json({ id: licId, licenseKey: licKey });
  }
  if (parts[0] === 'licenses' && parts[1]) {
    const licId = id(parts[1]); const action = parts[2];
    if (!action && method === 'GET') {
      const lic = await first(env, 'SELECT id, email, key_hint, status, max_activations, source, created_at, revoked_at, revoke_reason FROM licenses WHERE id=?', licId);
      if (!lic) throw new HttpError(404, 'not_found', 'Licence introuvable.');
      return json({ license: lic, activations: await all(env, 'SELECT id, machine_name, app_version, first_seen, last_seen FROM activations WHERE license_id=? ORDER BY first_seen', licId) });
    }
    if (method === 'POST' && action === 'revoke') {
      const b = await readJson(request);
      await run(env, "UPDATE licenses SET status='revoked', revoked_at=?, revoke_reason=?, key_enc=NULL, key_acct=NULL WHERE id=?", nowSec(), String(b.reason || 'Révoquée par l\'administrateur').slice(0, 200), licId);
      await audit(env, 'admin', 'license_revoked', licId); return json({ ok: true });
    }
    if (method === 'POST' && action === 'restore') {
      await run(env, "UPDATE licenses SET status='active', revoked_at=NULL, revoke_reason=NULL WHERE id=?", licId);
      await audit(env, 'admin', 'license_restored', licId); return json({ ok: true });
    }
    if (method === 'POST' && action === 'reset') {
      await run(env, 'DELETE FROM activations WHERE license_id=?', licId);
      await audit(env, 'admin', 'activations_reset', licId); return json({ ok: true });
    }
    if (method === 'POST' && action === 'max') {
      const b = await readJson(request);
      const n = Math.trunc(Number(b.max));
      if (!(n >= 1 && n <= 20)) throw new HttpError(400, 'bad_value', 'Valeur entre 1 et 20.');
      await run(env, 'UPDATE licenses SET max_activations=? WHERE id=?', n, licId);
      await audit(env, 'admin', 'max_activations', licId + '=' + n); return json({ ok: true });
    }
    if (method === 'POST' && action === 'new-key') {
      const lic = await first(env, 'SELECT email FROM licenses WHERE id=?', licId);
      if (!lic) throw new HttpError(404, 'not_found', 'Licence introuvable.');
      const k = await rotateKey(env, licId);
      await audit(env, 'admin', 'license_rekeyed', licId);
      const b = await readJson(request).catch(() => ({}));
      if (b.send) await sendMail(env, { to: lic.email, ...licenseMail(env, k) });
      return json({ licenseKey: k });
    }
  }

  if (key === 'news' && method === 'GET') return json({ news: await all(env, 'SELECT id, title, body, published_at, visible FROM news ORDER BY published_at DESC, id DESC LIMIT 200') });
  if (key === 'news' && method === 'POST') {
    const b = await readJson(request, 16384);
    const title = String(b.title || '').trim().slice(0, 120), body = String(b.body || '').trim().slice(0, 3000);
    if (!title) throw new HttpError(400, 'bad_request', 'Le titre est obligatoire.');
    const r = await env.DB.prepare('INSERT INTO news(title, body, published_at, visible) VALUES(?,?,?,1)').bind(title, body, nowSec()).run();
    await audit(env, 'admin', 'news_created', title);
    return json({ ok: true, id: r?.meta?.last_row_id ?? null });
  }
  if (parts[0] === 'news' && parts[1] && /^\d{1,12}$/.test(parts[1])) {
    const nid = Number(parts[1]);
    if (method === 'PUT') {
      const b = await readJson(request, 16384);
      const title = String(b.title || '').trim().slice(0, 120), body = String(b.body || '').trim().slice(0, 3000);
      if (!title) throw new HttpError(400, 'bad_request', 'Le titre est obligatoire.');
      await run(env, 'UPDATE news SET title = ?, body = ?, visible = ? WHERE id = ?', title, body, b.visible === false || b.visible === 0 ? 0 : 1, nid);
      await audit(env, 'admin', 'news_updated', String(nid)); return json({ ok: true });
    }
    if (method === 'DELETE') { await run(env, 'DELETE FROM news WHERE id = ?', nid); await audit(env, 'admin', 'news_deleted', String(nid)); return json({ ok: true }); }
  }

  if (key === 'reviews' && method === 'GET') return json({ reviews: await all(env, "SELECT id, author, rating, body, status, created_at FROM reviews ORDER BY CASE status WHEN 'pending' THEN 0 ELSE 1 END, created_at DESC LIMIT 300") });
  if (parts[0] === 'reviews' && parts[1] && /^\d{1,12}$/.test(parts[1])) {
    const rid = Number(parts[1]);
    if (method === 'PUT') {
      const b = await readJson(request, 2048);
      if (!['approved', 'pending', 'hidden'].includes(b.status)) throw new HttpError(400, 'bad_request', 'Statut inconnu.');
      await run(env, 'UPDATE reviews SET status = ? WHERE id = ?', b.status, rid);
      await audit(env, 'admin', 'review_' + b.status, String(rid)); return json({ ok: true });
    }
    if (method === 'DELETE') { await run(env, 'DELETE FROM reviews WHERE id = ?', rid); await audit(env, 'admin', 'review_deleted', String(rid)); return json({ ok: true }); }
  }

  if (key === 'releases' && method === 'GET') return json({ releases: await all(env, 'SELECT * FROM releases ORDER BY id DESC LIMIT 100') });
  if (key === 'releases' && method === 'POST') {
    const b = await readJson(request);
    const version = String(b.version || '').trim();
    if (!/^[0-9]+(\.[0-9]+){1,3}([-+][0-9A-Za-z.-]+)?$/.test(version)) throw new HttpError(400, 'bad_version', 'Version attendue, ex. 1.0.0.');
    let url;
    try { url = new URL(String(b.download_url)); } catch { throw new HttpError(400, 'bad_url', 'Lien de téléchargement invalide.'); }
    if (url.protocol !== 'https:') throw new HttpError(400, 'bad_url', 'Le lien doit commencer par https://');
    const size = b.size_bytes === '' || b.size_bytes == null ? null : Math.trunc(Number(b.size_bytes));
    if (size !== null && !(size > 0)) throw new HttpError(400, 'bad_size', 'Taille invalide.');
    const sha = b.sha256 ? String(b.sha256).trim().toLowerCase() : null;
    if (sha && !/^[0-9a-f]{64}$/.test(sha)) throw new HttpError(400, 'bad_sha', 'SHA-256 : 64 caractères hexadécimaux.');
    const cur = b.make_current !== false;
    const edition = b.edition === 'demo' ? 'demo' : 'premium';
    const stmts = [];
    if (cur) stmts.push(env.DB.prepare('UPDATE releases SET is_current = 0 WHERE edition = ?').bind(edition));
    stmts.push(env.DB.prepare('INSERT INTO releases(version, download_url, size_bytes, sha256, notes, min_windows, is_current, published_at, edition) VALUES(?,?,?,?,?,?,?,?,?)')
      .bind(version, url.toString(), size, sha, String(b.notes || '').slice(0, 4000), String(b.min_windows || '').slice(0, 100) || null, cur ? 1 : 0, nowSec(), edition));
    await env.DB.batch(stmts);
    await audit(env, 'admin', 'release_published', edition + ' ' + version);
    return json({ ok: true });
  }
  if (parts[0] === 'releases' && parts[1]) {
    const rid = Math.trunc(Number(parts[1]));
    if (!(rid > 0)) throw new HttpError(400, 'bad_id', 'Identifiant invalide.');
    if (method === 'POST' && parts[2] === 'current') {
      await env.DB.batch([env.DB.prepare('UPDATE releases SET is_current = 0 WHERE edition = (SELECT edition FROM releases WHERE id = ?)').bind(rid), env.DB.prepare('UPDATE releases SET is_current = 1 WHERE id = ?').bind(rid)]);
      await audit(env, 'admin', 'release_current', String(rid)); return json({ ok: true });
    }
    if (method === 'DELETE') { await run(env, 'DELETE FROM releases WHERE id=?', rid); await audit(env, 'admin', 'release_deleted', String(rid)); return json({ ok: true }); }
  }

  if (key === 'settings' && method === 'GET') {
    const rows = await all(env, 'SELECT key, value FROM settings');
    return json({ settings: Object.fromEntries(rows.map((r) => [r.key, r.value])), editable: EDITABLE_SETTINGS });
  }
  if (key === 'settings' && method === 'PUT') {
    const b = await readJson(request);
    for (const k of EDITABLE_SETTINGS) {
      if (typeof b[k] !== 'string') continue;
      const v = b[k].trim().slice(0, 500);
      if (k === 'support_email' && v && !isEmail(v)) throw new HttpError(400, 'bad_email', 'Adresse de support invalide.');
      if (v) await run(env, 'INSERT INTO settings(key, value) VALUES(?,?) ON CONFLICT(key) DO UPDATE SET value=excluded.value', k, v);
      else await run(env, 'DELETE FROM settings WHERE key=?', k);
    }
    await audit(env, 'admin', 'settings_updated', null);
    return json({ ok: true });
  }
  if (key === 'audit' && method === 'GET') return json({ log: await all(env, 'SELECT at, actor, action, detail FROM audit_log ORDER BY id DESC LIMIT 100') });

  throw new HttpError(404, 'not_found', 'Route inconnue.');
}

export const onRequest = handle(route);
