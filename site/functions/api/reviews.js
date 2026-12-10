// Avis : lecture publique des avis validés ; écriture réservée aux comptes connectés (un avis par compte, publié immédiatement ; l'administrateur peut le masquer ou le supprimer).
import { handle, json, readJson, clientIp, HttpError, nowSec } from '../_lib/util.js';
import { all, first, run, rateLimit } from '../_lib/db.js';
import { currentUser, requireUser, cleanName } from '../_lib/account.js';

export const onRequestGet = handle(async ({ request, env }) => {
  const rows = await all(env, "SELECT author, rating, body, created_at FROM reviews WHERE status = 'approved' ORDER BY created_at DESC LIMIT 60");
  const stat = await first(env, "SELECT COUNT(*) AS n, AVG(rating) AS avg FROM reviews WHERE status = 'approved'");
  const u = await currentUser(env, request);
  const mine = u ? await first(env, 'SELECT rating, body, status FROM reviews WHERE user_id = ?', u.id) : null;
  return json({
    reviews: rows.map((r) => ({ author: r.author || 'Joueur PULSAR', rating: r.rating, body: r.body, at: r.created_at })),
    count: stat?.n || 0, average: stat?.n ? Math.round(stat.avg * 10) / 10 : null,
    loggedIn: !!u, mine,
  }, 200, { 'cache-control': 'private, no-store' });
});

export const onRequestPost = handle(async ({ request, env }) => {
  const u = await requireUser(env, request);
  await rateLimit(env, 'review:' + clientIp(request), 10, 3600);
  const b = await readJson(request, 4096);
  const rating = Number(b.rating), body = String(b.body || '').replace(/[<>\u0000-\u0008\u000b\u000c\u000e-\u001f]/g, '').trim();
  if (!Number.isInteger(rating) || rating < 1 || rating > 5) throw new HttpError(400, 'bad_request', 'Choisissez une note de 1 à 5.');
  if (body.length < 10 || body.length > 600) throw new HttpError(400, 'bad_request', 'Votre avis doit faire entre 10 et 600 caractères.');
  const author = cleanName(u.name).split(/\s+/)[0] || 'Joueur PULSAR'; // prénom/pseudo seulement : jamais l'adresse e-mail
  const now = nowSec();
  await run(env,
    "INSERT INTO reviews(user_id, author, rating, body, status, created_at, updated_at) VALUES(?,?,?,?, 'approved', ?, ?) " +
    "ON CONFLICT(user_id) DO UPDATE SET author = excluded.author, rating = excluded.rating, body = excluded.body, status = 'approved', updated_at = excluded.updated_at",
    u.id, author, rating, body, now, now);
  return json({ ok: true, status: 'approved' });
});

export const onRequestDelete = handle(async ({ request, env }) => {
  const u = await requireUser(env, request);
  await run(env, 'DELETE FROM reviews WHERE user_id = ?', u.id);
  return json({ ok: true });
});
