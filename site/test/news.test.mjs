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

test('téléchargement : une version plus récente sur le dépôt passe avant une version saisie à la main', async () => {
  const { onRequestGet: release } = await import('../functions/api/release.js');
  const { onRequestGet: download } = await import('../functions/api/download.js');
  const env = await makeEnv({ RELEASES_REPO: 'org/pulsar-releases' });
  const old = Math.floor(Date.parse('2026-12-01T00:00:00Z') / 1000);
  env.DB.raw.prepare("INSERT INTO releases(version, download_url, notes, is_current, published_at, edition) VALUES('1.0.100','https://github.com/org/pulsar-releases/releases/download/v1.0.100/PulsarSetup.exe','',1,?,'premium')").run(old);
  const real = globalThis.fetch;
  const asset = (v) => ({ name: 'PulsarSetup.exe', size: 5, browser_download_url: `https://github.com/org/pulsar-releases/releases/download/v${v}/PulsarSetup.exe`, updated_at: '2026-12-09T10:00:00Z' });
  globalThis.fetch = async () => new Response(JSON.stringify({ tag_name: 'v1.0.132', published_at: '2026-12-09T10:00:00Z', body: '', assets: [asset('1.0.132')] }), { status: 200 });
  try {
    const req = new Request('https://pulsar.test/api/release');
    assert.equal((await (await release({ env, request: req })).json()).release.version, '1.0.132');
    assert.match((await download({ env, request: new Request('https://pulsar.test/api/download') })).headers.get('location'), /v1\.0\.132/);
    // Version saisie plus récente que le dépôt : elle garde la priorité.
    env.DB.raw.prepare('UPDATE releases SET published_at = ?').run(Math.floor(Date.parse('2026-12-20T00:00:00Z') / 1000));
    assert.equal((await (await release({ env, request: req })).json()).release.version, '1.0.100');
    assert.match((await download({ env, request: new Request('https://pulsar.test/api/download') })).headers.get('location'), /v1\.0\.100/);
  } finally { globalThis.fetch = real; }
});

test('téléchargements : chaque clic sur le bouton est compté (robots exclus) et visible dans l\'administration', async () => {
  const { onRequestGet: download } = await import('../functions/api/download.js');
  const env = await makeEnv({ RELEASES_REPO: 'org/pulsar-releases' });
  const real = globalThis.fetch;
  globalThis.fetch = async (url) => String(url).includes('per_page')
    ? new Response(JSON.stringify([{ tag_name: 'v1.0.2', assets: [{ name: 'PulsarSetup.exe', download_count: 7 }] }, { tag_name: 'v1.0.1', assets: [{ name: 'PulsarSetup.exe', download_count: 5 }] }]), { status: 200 })
    : new Response(JSON.stringify({ tag_name: 'v1.0.2', published_at: '2026-12-09T10:00:00Z', body: '', assets: [{ name: 'PulsarSetup.exe', size: 5, browser_download_url: 'https://github.com/org/pulsar-releases/releases/download/v1.0.2/PulsarSetup.exe' }] }), { status: 200 });
  try {
    const go = (ua) => download({ env, request: new Request('https://pulsar.test/api/download', { headers: { 'user-agent': ua } }) });
    assert.equal((await go('Mozilla/5.0 Chrome')).status, 302);
    assert.equal((await go('Mozilla/5.0 Firefox')).status, 302);
    assert.equal((await go('Googlebot/2.1')).status, 302);
    const cookie = await login(env);
    const stats = await (await call(env, 'GET', 'stats', null, cookie)).json();
    assert.equal(stats.downloads.clicks.today, 2);
    assert.equal(stats.downloads.clicks.total, 2);
    assert.equal(stats.downloads.github.total, 12);
    assert.equal(stats.downloads.github.latest.version, '1.0.2');
  } finally { globalThis.fetch = real; }
});
