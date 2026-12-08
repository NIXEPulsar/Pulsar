// Accès D1 + limitation de débit.
import { HttpError, nowSec } from './util.js';

export const q = (env, sql, ...args) => env.DB.prepare(sql).bind(...args);
export const first = (env, sql, ...args) => q(env, sql, ...args).first();
export const all = async (env, sql, ...args) => (await q(env, sql, ...args).all()).results || [];
export const run = (env, sql, ...args) => q(env, sql, ...args).run();

/** Limite le nombre d'appels par clé et par fenêtre de temps ; lève 429 au-delà. */
export async function rateLimit(env, key, limit, windowSec) {
  const w = Math.floor(nowSec() / windowSec);
  await run(env,
    'INSERT INTO rate_limits(k, window, count) VALUES(?, ?, 1) ' +
    'ON CONFLICT(k) DO UPDATE SET count = CASE WHEN window = excluded.window THEN count + 1 ELSE 1 END, window = excluded.window',
    key, w);
  const row = await first(env, 'SELECT count FROM rate_limits WHERE k = ?', key);
  if (row && row.count > limit) throw new HttpError(429, 'rate_limited', 'Trop de tentatives. Patientez quelques minutes.');
  if (Math.random() < 0.01) await run(env, 'DELETE FROM rate_limits WHERE window < ?', Math.floor(nowSec() / windowSec) - 2000 / windowSec - 1).catch(() => {});
}

export const audit = (env, actor, action, detail) =>
  run(env, 'INSERT INTO audit_log(at, actor, action, detail) VALUES(?, ?, ?, ?)', nowSec(), actor, action, detail ? String(detail).slice(0, 500) : null);
