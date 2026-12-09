// Page « Nouveautés » : annonces écrites dans l'administration + une ligne « mise à jour » pour chaque version publiée.
import { handle, json } from '../_lib/util.js';
import { all } from '../_lib/db.js';
import { githubVersions } from '../_lib/github.js';

export const onRequestGet = handle(async ({ env }) => {
  const posts = await all(env, 'SELECT id, title, body, published_at FROM news WHERE visible = 1 ORDER BY published_at DESC, id DESC LIMIT 100');
  const manual = await all(env, "SELECT version, notes, published_at FROM releases WHERE edition = 'premium' ORDER BY published_at DESC LIMIT 100");
  const notes = new Map(manual.filter((r) => r.notes).map((r) => [r.version, r.notes]));
  const seen = new Map();
  // Versions saisies dans l'administration, puis versions du dépôt (sans doublon).
  for (const r of manual) seen.set(r.version, r.published_at);
  for (const r of await githubVersions(env, 40)) if (!seen.has(r.version)) seen.set(r.version, r.published_at);
  const updates = [...seen].map(([version, at]) => ({
    type: 'update', version, at, title: `Mise à jour de PULSAR ${version}`,
    body: notes.get(version) || "Une nouvelle version de l'application est disponible. L'application te la propose et se met à jour toute seule.",
  }));
  const items = [
    ...posts.map((p) => ({ type: 'post', title: p.title, body: p.body, at: p.published_at })),
    ...updates,
  ].sort((a, b) => b.at - a.at).slice(0, 60);
  return json({ items }, 200, { 'cache-control': 'public, max-age=60' });
});
