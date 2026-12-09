// Mesure d'audience minimale : pages vues et visiteurs distincts par jour. Aucun cookie, aucune adresse IP ni identifiant conservé.
import { nowSec, clientIp } from './util.js';
import { first, all, run, q } from './db.js';
import { hmacHex } from './crypto.js';

const PATH_RE = /^\/[a-z0-9\-\/]{0,60}$/;
export const dayOf = (t = nowSec()) => new Date(t * 1000).toISOString().slice(0, 10);

/** Chemins non comptés : administration, compte, API. */
const IGNORED = /^\/(admin|compte|connexion|merci|api)(\/|$)/;

export function cleanPath(p) {
  let s = String(p || '/').split('?')[0].split('#')[0].toLowerCase();
  if (s.length > 1) s = s.replace(/\/+$/, '').replace(/\.html$/, '');
  if (s === '/index') s = '/';
  return PATH_RE.test(s) && !IGNORED.test(s) ? s : null;
}

/** Enregistre une page vue. Le visiteur n'est reconnu que pour la journée : son empreinte dépend d'un sel qui change chaque jour. */
export async function recordHit(env, request, path) {
  const day = dayOf();
  // Au plus 200 pages différentes par jour : un programme malveillant ne peut pas remplir la base.
  const known = await first(env, 'SELECT 1 AS x FROM pv_daily WHERE day = ? AND path = ?', day, path);
  if (!known) {
    const n = await first(env, 'SELECT COUNT(*) AS n FROM pv_daily WHERE day = ?', day);
    if (n.n >= 200) return;
  }
  await run(env, 'INSERT INTO pv_daily(day, path, views) VALUES(?,?,1) ON CONFLICT(day, path) DO UPDATE SET views = views + 1', day, path);
  const h = (await hmacHex((env.LICENSE_PEPPER || 'x') + ':visit:' + day, clientIp(request) + '|' + (request.headers.get('user-agent') || ''))).slice(0, 24);
  if (!(await first(env, 'SELECT 1 AS x FROM pv_seen WHERE day = ? AND h = ?', day, h))) {
    await env.DB.batch([
      q(env, 'INSERT OR IGNORE INTO pv_seen(day, h) VALUES(?,?)', day, h),
      q(env, 'INSERT INTO pv_uniques(day, n) VALUES(?,1) ON CONFLICT(day) DO UPDATE SET n = n + 1', day),
      q(env, 'INSERT INTO pv_visit_log(ts) VALUES(?)', nowSec()),
    ]);
  }
  if (Math.random() < 0.02) {
    await run(env, 'DELETE FROM pv_seen WHERE day < ?', dayOf(nowSec() - 2 * 86400)).catch(() => {});
    await run(env, 'DELETE FROM pv_daily WHERE day < ?', dayOf(nowSec() - 400 * 86400)).catch(() => {});
    await run(env, 'DELETE FROM pv_visit_log WHERE ts < ?', nowSec() - 90 * 86400).catch(() => {});
  }
}

/** Chiffres pour l'administration. */
export async function visitStats(env) {
  const d1 = dayOf(), d7 = dayOf(nowSec() - 6 * 86400), d30 = dayOf(nowSec() - 29 * 86400), d14 = dayOf(nowSec() - 13 * 86400);
  const views = async (since) => (await first(env, 'SELECT COALESCE(SUM(views),0) AS n FROM pv_daily WHERE day >= ?', since)).n;
  const uniq = async (since) => (await first(env, 'SELECT COALESCE(SUM(n),0) AS n FROM pv_uniques WHERE day >= ?', since)).n;
  return {
    today: { views: await views(d1), visitors: await uniq(d1) },
    yesterday: { visitors: (await first(env, 'SELECT COALESCE(SUM(n),0) AS n FROM pv_uniques WHERE day = ?', dayOf(nowSec() - 86400))).n },
    recent: (await all(env, 'SELECT ts FROM pv_visit_log ORDER BY ts DESC LIMIT 40')).map((r) => r.ts),
    last7: { views: await views(d7), visitors: await uniq(d7) },
    last30: { views: await views(d30), visitors: await uniq(d30) },
    topPages: await all(env, 'SELECT path, SUM(views) AS views FROM pv_daily WHERE day >= ? GROUP BY path ORDER BY views DESC LIMIT 10', d7),
    daily: await all(env, 'SELECT p.day AS day, p.views AS views, COALESCE(u.n,0) AS visitors FROM (SELECT day, SUM(views) AS views FROM pv_daily WHERE day >= ? GROUP BY day) p LEFT JOIN pv_uniques u ON u.day = p.day ORDER BY p.day', d14),
  };
}

/** Un clic sur « Télécharger » (compteur du jour). Les robots d'indexation ne sont pas comptés. */
export async function recordDownload(env, request) {
  if (/bot|crawl|spider|slurp|preview|facebookexternalhit/i.test(request?.headers?.get('user-agent') || '')) return;
  await run(env, 'INSERT INTO dl_daily(day, n) VALUES(?,1) ON CONFLICT(day) DO UPDATE SET n = n + 1', dayOf());
}

export async function downloadStats(env) {
  const sum = async (since) => (await first(env, 'SELECT COALESCE(SUM(n),0) AS n FROM dl_daily WHERE day >= ?', since)).n;
  return {
    today: await sum(dayOf()),
    last7: await sum(dayOf(nowSec() - 6 * 86400)),
    last30: await sum(dayOf(nowSec() - 29 * 86400)),
    total: await sum('0000-00-00'),
    daily: await all(env, 'SELECT day, n FROM dl_daily WHERE day >= ? ORDER BY day DESC', dayOf(nowSec() - 13 * 86400)),
  };
}

export async function accountStats(env) {
  const since7 = nowSec() - 7 * 86400, since30 = nowSec() - 30 * 86400;
  const one = async (sql, ...a) => (await first(env, sql, ...a)).n;
  return {
    total: await one('SELECT COUNT(*) AS n FROM users'),
    new7: await one('SELECT COUNT(*) AS n FROM users WHERE created_at >= ?', since7),
    new30: await one('SELECT COUNT(*) AS n FROM users WHERE created_at >= ?', since30),
    google: await one("SELECT COUNT(DISTINCT user_id) AS n FROM identities WHERE provider = 'google'"),
    discord: await one("SELECT COUNT(DISTINCT user_id) AS n FROM identities WHERE provider = 'discord'"),
    password: await one('SELECT COUNT(*) AS n FROM users WHERE password_hash IS NOT NULL'),
    withLicense: await one('SELECT COUNT(DISTINCT user_id) AS n FROM licenses WHERE user_id IS NOT NULL'),
  };
}
