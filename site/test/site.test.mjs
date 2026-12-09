import { test } from 'node:test';
import assert from 'node:assert/strict';
import { makeEnv, post, cookieOf } from './helpers.mjs';
import { onRequest as account } from '../functions/api/account/[action].js';
import { onRequestPost as checkout } from '../functions/api/checkout.js';
import { onRequest as admin } from '../functions/api/admin/[[path]].js';
import { onRequestGet as release } from '../functions/api/release.js';
import { onRequestGet as download } from '../functions/api/download.js';

const adminCall = async (env, method, path, body, cookie, origin = 'https://pulsar.test') => {
  const headers = { 'content-type': 'application/json', 'cf-connecting-ip': '5.5.5.5' };
  if (cookie) headers.cookie = cookie;
  if (method !== 'GET' && origin) headers.origin = origin;
  const res = await admin({ request: new Request('https://pulsar.test/api/admin/' + path, { method, headers, body: body ? JSON.stringify(body) : undefined }), env, params: { path: path.split('?')[0].split('/') } });
  return { status: res.status, body: await res.json(), headers: res.headers };
};
const login = async (env) => {
  const r = await adminCall(env, 'POST', 'login', { token: env.ADMIN_TOKEN });
  return r.headers.get('set-cookie').split(';')[0];
};

test('checkout : réservé aux comptes connectés, session Stripe créée côté serveur, clé secrète jamais renvoyée', async () => {
  const env = await makeEnv();
  // Sans compte : refus, et Stripe n'est jamais appelé.
  const realFetch = globalThis.fetch;
  let calls = 0;
  globalThis.fetch = async () => { calls++; return new Response('{}', { status: 200 }); };
  try {
    const anon = await checkout({ request: post('/api/checkout', { email: 'a@b.fr' }), env });
    assert.equal(anon.status, 401);
    assert.equal((await anon.json()).error, 'login_required');
    assert.equal(calls, 0);
  } finally { globalThis.fetch = realFetch; }

  const reg = await account({ request: post('/api/account/register', { email: 'Client@Exemple.fr', password: 'longmotdepasse' }), env, params: { action: 'register' } });
  const cookie = cookieOf(reg);
  let sent;
  globalThis.fetch = async (url, init) => { sent = { url, init }; return new Response(JSON.stringify({ url: 'https://checkout.stripe.com/c/pay/cs_test_1' }), { status: 200 }); };
  try {
    // L'e-mail envoyé dans la requête est ignoré : seul celui du compte compte.
    const res = await checkout({ request: post('/api/checkout', { email: 'autre@exemple.fr' }, { cookie }), env });
    const text = await res.text();
    assert.equal(res.status, 200);
    assert.equal(JSON.parse(text).url, 'https://checkout.stripe.com/c/pay/cs_test_1');
    assert.ok(!text.includes('sk_test'));
    assert.equal(sent.url, 'https://api.stripe.com/v1/checkout/sessions');
    assert.equal(sent.init.headers.authorization, 'Bearer sk_test_x');
    const p = new URLSearchParams(sent.init.body);
    assert.equal(p.get('mode'), 'payment');
    assert.equal(p.get('line_items[0][price]'), 'price_123');
    assert.equal(p.get('consent_collection[terms_of_service]'), 'required');
    assert.equal(p.get('customer_email'), 'client@exemple.fr');
    assert.ok(p.get('client_reference_id'), 'la commande est rattachée au compte');
    assert.match(p.get('success_url'), /^https:\/\/pulsar\.test\/merci\?session_id=\{CHECKOUT_SESSION_ID\}$/);
    assert.equal(p.get('automatic_tax[enabled]'), null);
  } finally { globalThis.fetch = realFetch; }
  const env2 = await makeEnv({ STRIPE_SECRET_KEY: undefined });
  const reg2 = await account({ request: post('/api/account/register', { email: 'x@exemple.fr', password: 'longmotdepasse' }), env: env2, params: { action: 'register' } });
  assert.equal((await checkout({ request: post('/api/checkout', {}, { cookie: cookieOf(reg2) }), env: env2 })).status, 503);
});

test('administration : refus sans session, jeton incorrect, cookie sécurisé, origine contrôlée', async () => {
  const env = await makeEnv();
  assert.equal((await adminCall(env, 'GET', 'stats')).status, 401);
  assert.equal((await adminCall(env, 'POST', 'login', { token: 'faux' })).status, 401);
  const ok = await adminCall(env, 'POST', 'login', { token: env.ADMIN_TOKEN });
  const setCookie = ok.headers.get('set-cookie');
  assert.match(setCookie, /HttpOnly/); assert.match(setCookie, /Secure/); assert.match(setCookie, /SameSite=Strict/);
  const cookie = setCookie.split(';')[0];
  assert.equal((await adminCall(env, 'GET', 'stats', null, cookie)).status, 200);
  assert.equal((await adminCall(env, 'GET', 'stats', null, cookie.slice(0, -3) + 'aaa')).status, 401);
  assert.equal((await adminCall(env, 'PUT', 'settings', { site_notice: 'x' }, cookie, 'https://evil.example')).status, 403);
  assert.equal((await adminCall(env, 'PUT', 'settings', { site_notice: 'x' }, cookie, null)).status, 403);
  assert.equal((await adminCall(await makeEnv({ ADMIN_TOKEN: 'court' }), 'POST', 'login', { token: 'court' })).status, 503);
  for (let i = 0; i < 9; i++) await adminCall(env, 'POST', 'login', { token: 'faux' });
  assert.equal((await adminCall(env, 'POST', 'login', { token: 'faux' })).status, 429);
});

test('publication : sans version rien n\'est proposé ; avec version le téléchargement redirige vers le vrai fichier', async () => {
  const env = await makeEnv();
  assert.equal((await (await release({ env })).json()).release, null);
  assert.equal((await download({ env })).status, 404);
  const cookie = await login(env);
  assert.equal((await adminCall(env, 'POST', 'releases', { version: 'abc', download_url: 'https://x.y/z.exe' }, cookie)).status, 400);
  assert.equal((await adminCall(env, 'POST', 'releases', { version: '1.0.0', download_url: 'http://x.y/z.exe' }, cookie)).status, 400);
  assert.equal((await adminCall(env, 'POST', 'releases', { version: '1.0.0', download_url: 'https://github.com/o/r/releases/download/v1/Pulsar.exe', size_bytes: 123456789, sha256: 'a'.repeat(64), notes: 'Première version' }, cookie)).status, 200);
  await adminCall(env, 'POST', 'releases', { version: '1.1.0', download_url: 'https://github.com/o/r/releases/download/v11/Pulsar.exe' }, cookie);
  const r = (await (await release({ env })).json()).release;
  assert.equal(r.version, '1.1.0'); assert.equal(r.size_bytes, null);
  const d = await download({ env });
  assert.equal(d.status, 302);
  assert.equal(d.headers.get('location'), 'https://github.com/o/r/releases/download/v11/Pulsar.exe');
  const list = (await adminCall(env, 'GET', 'releases', null, cookie)).body.releases;
  await adminCall(env, 'POST', `releases/${list[1].id}/current`, {}, cookie);
  assert.equal((await (await release({ env })).json()).release.version, '1.0.0');
});

test('administration : licence manuelle, révocation, restauration, appareils, réglages', async () => {
  const env = await makeEnv();
  const cookie = await login(env);
  const made = await adminCall(env, 'POST', 'licenses', { email: 'ami@exemple.fr' }, cookie);
  assert.match(made.body.licenseKey, /^PULS-/);
  const list = (await adminCall(env, 'GET', 'licenses?q=ami@', null, cookie)).body.licenses;
  assert.equal(list.length, 1);
  const id = list[0].id;
  assert.equal((await adminCall(env, 'POST', `licenses/${id}/revoke`, { reason: 'test' }, cookie)).status, 200);
  assert.equal(env.DB.raw.prepare('SELECT status FROM licenses').get().status, 'revoked');
  await adminCall(env, 'POST', `licenses/${id}/restore`, {}, cookie);
  assert.equal((await adminCall(env, 'POST', `licenses/${id}/max`, { max: 99 }, cookie)).status, 400);
  assert.equal((await adminCall(env, 'POST', `licenses/${id}/max`, { max: 5 }, cookie)).status, 200);
  assert.equal((await adminCall(env, 'GET', `licenses/${id}`, null, cookie)).body.license.max_activations, 5);
  assert.equal((await adminCall(env, 'GET', 'licenses/../x', null, cookie)).status, 400);
  assert.equal((await adminCall(env, 'PUT', 'settings', { site_notice: 'Maintenance dimanche', support_email: 'invalide' }, cookie)).status, 400);
  await adminCall(env, 'PUT', 'settings', { site_notice: 'Maintenance dimanche', support_email: 'aide@exemple.fr' }, cookie);
  assert.equal((await (await release({ env })).json()).settings.site_notice, 'Maintenance dimanche');
  const stats = (await adminCall(env, 'GET', 'stats', null, cookie)).body;
  assert.equal(stats.licenses.active, 1);
  assert.ok((await adminCall(env, 'GET', 'audit', null, cookie)).body.log.length >= 4);
});

test('deux fichiers : la Démo et Premium ont chacun leur version actuelle et leur lien', async () => {
  const env = await makeEnv();
  const cookie = login ? await login(env) : null;
  const url = (path, q) => ({ env, request: new Request('https://pulsar.test' + path + q) });
  assert.equal((await download(url('/api/download', '?edition=premium'))).status, 404);
  await adminCall(env, 'POST', 'releases', { version: '1.0.1', download_url: 'https://h.test/demo.exe', edition: 'demo' }, cookie);
  assert.equal((await download(url('/api/download', '?edition=premium'))).status, 404);
  await adminCall(env, 'POST', 'releases', { version: '1.0.1', download_url: 'https://h.test/premium.exe', edition: 'premium' }, cookie);
  await adminCall(env, 'POST', 'releases', { version: '1.0.2', download_url: 'https://h.test/premium2.exe', edition: 'premium' }, cookie);
  // Sans paramètre : l'installateur unique (démarre en Démo, Premium avec une clé).
  assert.equal((await download(url('/api/download', ''))).headers.get('location'), 'https://h.test/premium2.exe');
  assert.equal((await download(url('/api/download', '?edition=demo'))).headers.get('location'), 'https://h.test/demo.exe');
  assert.equal((await (await release(url('/api/release', ''))).json()).release.version, '1.0.2');
  assert.equal((await (await release(url('/api/release', '?edition=demo'))).json()).release.version, '1.0.1');
});

test('sans version saisie, le site lit la dernière version du dépôt public (aucun lien inventé)', async () => {
  const env = await makeEnv({ RELEASES_REPO: 'o/Pulsar-releases' });
  const realFetch = globalThis.fetch;
  const sha = 'b'.repeat(64);
  globalThis.fetch = async (u) => {
    assert.equal(String(u), 'https://api.github.com/repos/o/Pulsar-releases/releases/latest');
    return new Response(JSON.stringify({ tag_name: 'v1.0.91', published_at: '2026-12-08T14:00:00Z', body: 'PULSAR 1.0.91. SHA-256 PulsarDemoSetup.exe : ' + sha + '. SHA-256 PulsarSetup.exe (Premium, licence requise) : ' + 'c'.repeat(64),
      assets: [{ name: 'PulsarDemoSetup.exe', size: 123, browser_download_url: 'https://github.com/o/Pulsar-releases/releases/download/v1.0.91/PulsarDemoSetup.exe' }, { name: 'PulsarSetup.exe', size: 456, browser_download_url: 'https://github.com/o/Pulsar-releases/releases/download/v1.0.91/PulsarSetup.exe' }] }), { status: 200 });
  };
  try {
    const q = (path, query) => ({ env, request: new Request('https://pulsar.test' + path + query) });
    const p = (await (await release(q('/api/release', ''))).json()).release;
    assert.equal(p.version, '1.0.91'); assert.equal(p.size_bytes, 456); assert.equal(p.sha256, 'c'.repeat(64)); assert.equal(p.download_url, undefined);
    const d = (await (await release(q('/api/release', '?edition=demo'))).json()).release;
    assert.equal(d.size_bytes, 123); assert.equal(d.sha256, sha);
    assert.equal((await download(q('/api/download', ''))).headers.get('location'), 'https://github.com/o/Pulsar-releases/releases/download/v1.0.91/PulsarSetup.exe');
  } finally { globalThis.fetch = realFetch; }
});

test('API GitHub indisponible : le téléchargement reste possible via le lien « latest »', async () => {
  const env = await makeEnv({ RELEASES_REPO: 'o/Pulsar-releases' });
  const realFetch = globalThis.fetch;
  globalThis.fetch = async () => new Response('{}', { status: 403 });
  try {
    const q = (path, query) => ({ env, request: new Request('https://pulsar.test' + path + query) });
    assert.equal((await download(q('/api/download', ''))).headers.get('location'), 'https://github.com/o/Pulsar-releases/releases/latest/download/PulsarSetup.exe');
    assert.equal((await download(q('/api/download', '?edition=demo'))).headers.get('location'), 'https://github.com/o/Pulsar-releases/releases/latest/download/PulsarDemoSetup.exe');
    const r = (await (await release(q('/api/release', ''))).json()).release;
    assert.equal(r.version, null);
  } finally { globalThis.fetch = realFetch; }
});

test('sans dépôt configuré et sans version, le téléchargement reste en 404 (aucun lien inventé)', async () => {
  const env = await makeEnv({ RELEASES_REPO: '' });
  assert.equal((await download({ env, request: new Request('https://pulsar.test/api/download') })).status, 404);
  assert.equal((await (await release({ env, request: new Request('https://pulsar.test/api/release') })).json()).release, null);
});

test('health expose la clé publique correspondant à la clé de signature', async () => {
  const { webcrypto: c } = await import('node:crypto');
  const pair = await c.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, true, ['sign', 'verify']);
  const priv = Buffer.from(await c.subtle.exportKey('pkcs8', pair.privateKey)).toString('base64');
  const pub = Buffer.from(await c.subtle.exportKey('spki', pair.publicKey)).toString('base64');
  const { onRequestGet } = await import('../functions/api/health.js');
  const res = await onRequestGet({ env: { LICENSE_SIGNING_KEY: priv } });
  const body = await res.json();
  assert.equal(body.publicKey, pub);
  const none = await (await onRequestGet({ env: {} })).json();
  assert.equal(none.publicKey, null);
});

test('administration : liste des comptes clients (recherche, méthode de connexion, licences), refusée sans session', async () => {
  const env = await makeEnv();
  assert.equal((await adminCall(env, 'GET', 'accounts')).status, 401);
  await account({ request: post('/api/account/register', { email: 'alice@exemple.fr', password: 'longmotdepasse', name: 'Alice' }), env, params: { action: 'register' } });
  await account({ request: post('/api/account/register', { email: 'bob@exemple.fr', password: 'longmotdepasse' }), env, params: { action: 'register' } });
  const cookie = await login(env);
  const all = await adminCall(env, 'GET', 'accounts', undefined, cookie);
  assert.equal(all.status, 200);
  assert.equal(all.body.total, 2);
  assert.equal(all.body.accounts.length, 2);
  const alice = all.body.accounts.find((u) => u.email === 'alice@exemple.fr');
  assert.equal(alice.name, 'Alice');
  assert.equal(alice.has_password, 1);
  assert.equal(alice.licenses, 0);
  assert.equal(JSON.stringify(all.body).includes('pbkdf2'), false, 'jamais d\'empreinte de mot de passe');
  const found = await adminCall(env, 'GET', 'accounts?q=BOB', undefined, cookie);
  assert.deepEqual(found.body.accounts.map((u) => u.email), ['bob@exemple.fr']);
});
