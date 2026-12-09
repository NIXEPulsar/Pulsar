import { test } from 'node:test';
import assert from 'node:assert/strict';
import { makeEnv } from './helpers.mjs';
import { onRequest as admin } from '../functions/api/admin/[[path]].js';
import { onRequestGet as news } from '../functions/api/news.js';

async function call(env, method, path, body, cookie) {
  const headers = { 'content-type': 'application/json', 'cf-connecting-ip': '9.9.9.9' };
  if (method !== 'GET') headers.origin = 'https://pulsar.test';
  if (cookie) headers.cookie = cookie;
  return admin({ request: new Request('https://pulsar.test/api/admin/' + path, { method, headers, body: body ? JSON.stringify(body) : undefined }), env, params: { path: path.split('/') } });
}
const login = async (env) => (await call(env, 'POST', 'login', { token: env.ADMIN_TOKEN })).headers.get('set-cookie').split(';')[0];

test('annonces : réservées à l\'administrateur, publiées, masquables, supprimables', async () => {
  const env = await makeEnv({ RELEASES_REPO: '' });
  assert.equal((await call(env, 'POST', 'news', { title: 'x' })).status, 401);
  const cookie = await login(env);
  assert.equal((await call(env, 'POST', 'news', { title: '  ' }, cookie)).status, 400);
  assert.equal((await call(env, 'POST', 'news', { title: 'Nouvel onglet Périphériques', body: 'Micro, souris, clavier.' }, cookie)).status, 200);
  let items = (await (await news({ env })).json()).items;
  assert.equal(items.length, 1); assert.equal(items[0].type, 'post'); assert.equal(items[0].title, 'Nouvel onglet Périphériques');

  const id = (await (await call(env, 'GET', 'news', null, cookie)).json()).news[0].id;
  await call(env, 'PUT', `news/${id}`, { title: 'Nouvel onglet', body: '', visible: false }, cookie);
  assert.equal((await (await news({ env })).json()).items.length, 0);
  await call(env, 'PUT', `news/${id}`, { title: 'Nouvel onglet', body: '', visible: true }, cookie);
  assert.equal((await (await news({ env })).json()).items.length, 1);
  await call(env, 'DELETE', `news/${id}`, null, cookie);
  assert.equal((await (await news({ env })).json()).items.length, 0);
});

test('mises à jour : une entrée par version publiée sur le dépôt, sans doublon avec la liste de l\'administration', async () => {
  const env = await makeEnv({ RELEASES_REPO: 'org/pulsar-releases' });
  const real = globalThis.fetch;
  globalThis.fetch = async () => new Response(JSON.stringify([
    { tag_name: 'v1.0.131', published_at: '2026-12-08T10:00:00Z' },
    { tag_name: 'v1.0.130', published_at: '2026-12-07T10:00:00Z' },
    { tag_name: 'brouillon', published_at: '2026-12-06T10:00:00Z' },
    { tag_name: 'v1.0.129', published_at: '2026-12-05T10:00:00Z', draft: true },
  ]), { status: 200 });
  try {
    const cookie = await login(env);
    await call(env, 'POST', 'releases', { version: '1.0.130', download_url: 'https://github.com/org/pulsar-releases/releases/download/v1.0.130/PulsarSetup.exe', notes: 'Onglet Périphériques.', edition: 'premium', make_current: false }, cookie);
    const items = (await (await news({ env })).json()).items.filter((i) => i.type === 'update');
    assert.deepEqual(items.map((i) => i.version).sort(), ['1.0.130', '1.0.131']);
    assert.equal(items.find((i) => i.version === '1.0.130').body, 'Onglet Périphériques.');
    assert.match(items.find((i) => i.version === '1.0.131').title, /Mise à jour de PULSAR 1\.0\.131/);
  } finally { globalThis.fetch = real; }
});

test('dépôt injoignable : la page reste valable, avec seulement les annonces', async () => {
  const env = await makeEnv({ RELEASES_REPO: 'org/pulsar-releases' });
  const real = globalThis.fetch; globalThis.fetch = async () => { throw new Error('hors ligne'); };
  try { assert.deepEqual((await (await news({ env })).json()).items, []); } finally { globalThis.fetch = real; }
});
