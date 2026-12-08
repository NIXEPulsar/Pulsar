// Version publiée (gérée depuis l'administration). Aucune donnée inventée : sans publication, rien n'est proposé.
import { handle, json } from '../_lib/util.js';
import { first, all } from '../_lib/db.js';

const SETTINGS = ['site_notice', 'support_email', 'min_windows'];

export const onRequestGet = handle(async ({ env, request }) => {
  const edition = new URL(request?.url || 'https://x/').searchParams.get('edition') === 'premium' ? 'premium' : 'demo';
  const r = await first(env, 'SELECT version, size_bytes, sha256, notes, min_windows, published_at FROM releases WHERE is_current = 1 AND edition = ? ORDER BY id DESC LIMIT 1', edition);
  const rows = await all(env, `SELECT key, value FROM settings WHERE key IN (${SETTINGS.map(() => '?').join(',')})`, ...SETTINGS);
  const settings = Object.fromEntries(rows.map((x) => [x.key, x.value]));
  return json({ release: r || null, settings }, 200, { 'cache-control': 'public, max-age=60' });
});
