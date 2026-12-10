import { test } from 'node:test';
import assert from 'node:assert/strict';
import { makeEnv, post, cookieOf } from './helpers.mjs';
import { onRequest as account } from '../functions/api/account/[action].js';
import { onRequestGet as callback } from '../functions/api/auth/[provider]/callback.js';
import { onRequestGet as start } from '../functions/api/auth/[provider]/start.js';
import { onRequestPost as checkout } from '../functions/api/checkout.js';
import { createLicense } from '../functions/_lib/license.js';
import { checkoutParams } from '../functions/_lib/stripe.js';

const call = async (env, action, body, cookie, method = 'POST') => {
  const req = method === 'GET'
    ? new Request('https://pulsar.test/api/account/' + action, { headers: cookie ? { cookie } : {} })
    : post('/api/account/' + action, body || {}, cookie ? { cookie } : {});
  const res = await account({ request: req, env, params: { action } });
  return { status: res.status, body: await res.json(), res };
};

test('inscription, connexion, déconnexion', async () => {
  const env = await makeEnv();
  assert.equal((await call(env, 'register', { email: 'a@b', password: 'longmotdepasse' })).body.error, 'bad_email');
  assert.equal((await call(env, 'register', { email: 'a@exemple.fr', password: 'court' })).body.error, 'weak_password');
  const r = await call(env, 'register', { email: 'Anto@Exemple.fr', password: 'longmotdepasse', name: 'Anto' });
  assert.equal(r.status, 200);
  const cookie = cookieOf(r.res);
  assert.match(cookie, /^pulsar_session=[0-9a-f]{64}$/);
  assert.ok(r.res.headers.get('set-cookie').includes('HttpOnly'));
  const m = await call(env, 'me', null, cookie, 'GET');
  assert.equal(m.body.user.email, 'anto@exemple.fr');
  assert.equal(m.body.user.hasPassword, true);
  assert.equal(JSON.stringify(m.body).includes('pbkdf2'), false);
  assert.equal((await call(env, 'register', { email: 'anto@exemple.fr', password: 'autremotdepasse' })).body.error, 'email_taken');
  assert.equal((await call(env, 'login', { email: 'anto@exemple.fr', password: 'faux-mot-de-passe' })).status, 401);
  assert.equal((await call(env, 'login', { email: 'inconnu@exemple.fr', password: 'faux-mot-de-passe' })).status, 401);
  const l = await call(env, 'login', { email: 'ANTO@exemple.fr', password: 'longmotdepasse' });
  assert.equal(l.status, 200);
  const c2 = cookieOf(l.res);
  await call(env, 'logout', {}, c2);
  assert.equal((await call(env, 'me', null, c2, 'GET')).body.user, null);
  assert.equal((await call(env, 'me', null, '', 'GET')).body.user, null);
  assert.equal((await call(env, 'me', null, 'pulsar_session=' + 'a'.repeat(64), 'GET')).body.user, null);
});

test('connexion bloquée après trop d\'essais sur une adresse', async () => {
  const env = await makeEnv();
  await call(env, 'register', { email: 'x@exemple.fr', password: 'longmotdepasse' });
  let last;
  for (let i = 0; i < 10; i++) last = await call(env, 'login', { email: 'x@exemple.fr', password: 'mauvais-mot-de-passe' });
  assert.equal(last.status, 429);
});

test('rattachement d\'une licence par sa clé, libération d\'appareil, nouvelle clé', async () => {
  const env = await makeEnv();
  const cookie = cookieOf((await call(env, 'register', { email: 'u@exemple.fr', password: 'longmotdepasse' })).res);
  const { id, key } = await createLicense(env, { email: 'achat@exemple.fr' });
  assert.equal((await call(env, 'claim', { key: 'PULS-AAAAA-AAAAA-AAAAA-AAAAA' }, cookie)).status, 404);
  assert.equal((await call(env, 'claim', { key }, cookie)).status, 200);
  env.DB.raw.prepare("INSERT INTO activations(id, license_id, machine_hash, machine_name, first_seen, last_seen) VALUES('act1', ?, 'h', 'PC', 1, 1)").run(id);
  const m = await call(env, 'me', null, cookie, 'GET');
  assert.equal(m.body.licenses.length, 1);
  assert.equal(m.body.licenses[0].activations.length, 1);
  assert.equal(m.body.licenses[0].keyHint, key.slice(-4));
  assert.equal(JSON.stringify(m.body).includes(key), false, 'la clé complète n\'est jamais renvoyée');
  // Un autre compte ne peut ni la prendre, ni agir dessus.
  const other = cookieOf((await call(env, 'register', { email: 'v@exemple.fr', password: 'longmotdepasse' })).res);
  assert.equal((await call(env, 'claim', { key }, other)).body.error, 'already_claimed');
  assert.equal((await call(env, 'release', { licenseId: id, activationId: 'act1' }, other)).status, 404);
  assert.equal((await call(env, 'newkey', { licenseId: id }, other)).status, 404);
  assert.equal((await call(env, 'release', { licenseId: id, activationId: 'act1' }, cookie)).status, 200);
  assert.equal((await call(env, 'me', null, cookie, 'GET')).body.licenses[0].activations.length, 0);
  const nk = await call(env, 'newkey', { licenseId: id }, cookie);
  assert.match(nk.body.licenseKey, /^PULS-/);
  assert.notEqual(nk.body.licenseKey, key);
  assert.equal((await call(env, 'claim', { key }, other)).status, 404, 'ancienne clé invalide');
});

test('connexion requise pour les actions du compte', async () => {
  const env = await makeEnv();
  for (const a of ['profile', 'claim', 'release', 'newkey', 'delete']) assert.equal((await call(env, a, {})).status, 401);
  assert.equal((await call(env, 'inconnue', {})).status, 404);
  assert.equal((await call(env, 'login', null, '', 'GET')).status, 405);
});

test('suppression du compte : licences conservées mais détachées', async () => {
  const env = await makeEnv();
  const cookie = cookieOf((await call(env, 'register', { email: 'd@exemple.fr', password: 'longmotdepasse' })).res);
  const { key } = await createLicense(env, { email: 'd@exemple.fr' });
  await call(env, 'claim', { key }, cookie);
  assert.equal((await call(env, 'delete', { password: 'faux' }, cookie)).status, 403);
  assert.equal((await call(env, 'delete', { password: 'longmotdepasse' }, cookie)).status, 200);
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM users').get().n, 0);
  assert.equal(env.DB.raw.prepare('SELECT user_id FROM licenses').get().user_id, null);
});

test('mot de passe : changement avec vérification de l\'ancien', async () => {
  const env = await makeEnv();
  const cookie = cookieOf((await call(env, 'register', { email: 'p@exemple.fr', password: 'longmotdepasse' })).res);
  assert.equal((await call(env, 'profile', { newPassword: 'nouveaumotdepasse', currentPassword: 'faux' }, cookie)).status, 403);
  assert.equal((await call(env, 'profile', { newPassword: 'nouveaumotdepasse', currentPassword: 'longmotdepasse', name: 'Nom' }, cookie)).status, 200);
  assert.equal((await call(env, 'login', { email: 'p@exemple.fr', password: 'nouveaumotdepasse' })).status, 200);
});

// --- Google / Discord (appels réseau simulés) ---
const oauthEnv = (extra = {}) => makeEnv({ GOOGLE_CLIENT_ID: 'gid', GOOGLE_CLIENT_SECRET: 'gsec', DISCORD_CLIENT_ID: 'did', DISCORD_CLIENT_SECRET: 'dsec', ...extra });
const fakeFetch = (user) => async (url) => {
  if (String(url).includes('token')) return new Response(JSON.stringify({ access_token: 'tok' }), { status: 200 });
  return new Response(JSON.stringify(user), { status: 200 });
};
async function oauthLogin(env, prov, user) {
  const s = await start({ env, params: { provider: prov }, request: new Request('https://pulsar.test/api/auth/' + prov + '/start') });
  assert.equal(s.status, 302);
  const loc = new URL(s.headers.get('location'));
  assert.equal(loc.searchParams.get('redirect_uri'), `https://pulsar.test/api/auth/${prov}/callback`);
  const state = loc.searchParams.get('state');
  const real = globalThis.fetch; globalThis.fetch = fakeFetch(user);
  try {
    return await callback({ env, params: { provider: prov }, request: new Request(`https://pulsar.test/api/auth/${prov}/callback?code=abc&state=${state}`, { headers: { cookie: cookieOf(s, 'pulsar_oauth') } }) });
  } finally { globalThis.fetch = real; }
}

test('Google : création du compte puis reconnexion', async () => {
  const env = await oauthEnv();
  const r = await oauthLogin(env, 'google', { sub: 'g1', email: 'G@Exemple.fr', email_verified: true, name: 'Gus' });
  assert.equal(r.status, 302);
  assert.equal(new URL(r.headers.get('location')).pathname, '/compte');
  assert.match(cookieOf(r), /^pulsar_session=/);
  await oauthLogin(env, 'google', { sub: 'g1', email: 'g@exemple.fr', email_verified: true });
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM users').get().n, 1);
  assert.equal(env.DB.raw.prepare('SELECT email_verified v, password_hash p FROM users').get().v, 1);
});

test('Discord : adresse non vérifiée refusée', async () => {
  const env = await oauthEnv();
  const r = await oauthLogin(env, 'discord', { id: 'd1', email: 'd@exemple.fr', verified: false, username: 'dd' });
  assert.match(new URL(r.headers.get('location')).searchParams.get('erreur'), /pas vérifiée/);
  assert.equal(cookieOf(r), '');
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM users').get().n, 0);
  const ok = await oauthLogin(env, 'discord', { id: 'd1', email: 'd@exemple.fr', verified: true, global_name: 'Dd' });
  assert.match(cookieOf(ok), /^pulsar_session=/);
});

test('OAuth : « state » faux ou fournisseur non configuré', async () => {
  const env = await oauthEnv();
  const bad = await callback({ env, params: { provider: 'google' }, request: new Request('https://pulsar.test/api/auth/google/callback?code=abc&state=zzz', { headers: { cookie: 'pulsar_oauth=autre.compte' } }) });
  assert.match(new URL(bad.headers.get('location')).searchParams.get('erreur'), /expirée/);
  assert.equal(cookieOf(bad), '');
  const none = await makeEnv();
  const s = await start({ env: none, params: { provider: 'google' }, request: new Request('https://pulsar.test/api/auth/google/start') });
  assert.match(new URL(s.headers.get('location')).searchParams.get('erreur'), /pas encore activée/);
  const unknown = await start({ env, params: { provider: 'evil' }, request: new Request('https://pulsar.test/api/auth/evil/start') });
  assert.match(new URL(unknown.headers.get('location')).searchParams.get('erreur'), /inconnu/);
});

test('prise de contrôle impossible : une adresse non vérifiée ne garde pas son mot de passe', async () => {
  const env = await oauthEnv();
  // L'attaquant crée un compte avec l'adresse de la victime, sans pouvoir la vérifier.
  await call(env, 'register', { email: 'victime@exemple.fr', password: 'motdepasse-attaquant' });
  const r = await oauthLogin(env, 'google', { sub: 'gv', email: 'victime@exemple.fr', email_verified: true });
  assert.match(cookieOf(r), /^pulsar_session=/);
  assert.equal((await call(env, 'login', { email: 'victime@exemple.fr', password: 'motdepasse-attaquant' })).status, 401);
});

test('achat en étant connecté : la licence rejoint le compte', async () => {
  const env = await makeEnv();
  const reg = await call(env, 'register', { email: 'buy@exemple.fr', password: 'longmotdepasse' });
  const userId = env.DB.raw.prepare('SELECT id FROM users').get().id;
  const p = checkoutParams(env, { email: 'buy@exemple.fr', userId });
  assert.equal(p.client_reference_id, userId);
  assert.equal(checkoutParams(env, { email: '' }).client_reference_id, undefined);
  // Le webhook rattache la licence à ce compte.
  const { onRequestPost: webhook } = await import('../functions/api/webhook/stripe.js');
  const { stripeSign } = await import('./helpers.mjs');
  const body = JSON.stringify({ id: 'evt_1', type: 'checkout.session.completed', data: { object: {
    id: 'cs_1', payment_status: 'paid', payment_intent: 'pi_1', client_reference_id: userId, amount_total: 1299, currency: 'eur',
    customer_details: { email: 'buy@exemple.fr', address: { country: 'FR' } }, metadata: { product: 'pulsar-premium' } } } });
  const res = await webhook({ env, request: new Request('https://pulsar.test/api/webhook/stripe', { method: 'POST', headers: { 'stripe-signature': await stripeSign(env.STRIPE_WEBHOOK_SECRET, body) }, body }) });
  assert.equal(res.status, 200);
  assert.equal(env.DB.raw.prepare('SELECT user_id FROM licenses').get().user_id, userId);
  // Compte inexistant : la licence est créée sans propriétaire, sans erreur.
  const body2 = body.replace('cs_1', 'cs_2').replace('evt_1', 'evt_2').replace(userId, 'inconnu');
  const res2 = await webhook({ env, request: new Request('https://pulsar.test/api/webhook/stripe', { method: 'POST', headers: { 'stripe-signature': await stripeSign(env.STRIPE_WEBHOOK_SECRET, body2) }, body: body2 }) });
  assert.equal(res2.status, 200);
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM licenses WHERE user_id IS NULL').get().n, 1);
});

test('historique d\'achats et réaffichage de la clé', async () => {
  const env = await makeEnv();
  const cookie = cookieOf((await call(env, 'register', { email: 'h@exemple.fr', password: 'longmotdepasse' })).res);
  const userId = env.DB.raw.prepare('SELECT id FROM users').get().id;
  const { onRequestPost: webhook } = await import('../functions/api/webhook/stripe.js');
  const { stripeSign } = await import('./helpers.mjs');
  const body = JSON.stringify({ id: 'evt_h', type: 'checkout.session.completed', data: { object: {
    id: 'cs_test_abcdefghij', payment_status: 'paid', payment_intent: 'pi_h', client_reference_id: userId, amount_total: 1299, currency: 'eur',
    customer_details: { email: 'h@exemple.fr' }, metadata: { product: 'pulsar-premium' } } } });
  await webhook({ env, request: new Request('https://pulsar.test/api/webhook/stripe', { method: 'POST', headers: { 'stripe-signature': await stripeSign(env.STRIPE_WEBHOOK_SECRET, body) }, body }) });
  const m = await call(env, 'me', null, cookie, 'GET');
  assert.equal(m.body.orders.length, 1);
  assert.deepEqual([m.body.orders[0].amount, m.body.orders[0].status, m.body.orders[0].reference], [1299, 'paid', 'abcdefghij']);
  const id = m.body.licenses[0].id;
  assert.equal(JSON.stringify(m.body).includes('PULS-'), false);
  // Clé réaffichable seulement avec le mot de passe, et seulement par le propriétaire.
  assert.equal((await call(env, 'showkey', { licenseId: id, password: 'faux' }, cookie)).status, 403);
  const shown = await call(env, 'showkey', { licenseId: id, password: 'longmotdepasse' }, cookie);
  assert.match(shown.body.licenseKey, /^PULS-/);
  const other = cookieOf((await call(env, 'register', { email: 'o@exemple.fr', password: 'longmotdepasse' })).res);
  assert.equal((await call(env, 'showkey', { licenseId: id, password: 'longmotdepasse' }, other)).status, 404);
  // Nouvelle clé : la copie du compte suit.
  const nk = await call(env, 'newkey', { licenseId: id }, cookie);
  const again = await call(env, 'showkey', { licenseId: id, password: 'longmotdepasse' }, cookie);
  assert.equal(again.body.licenseKey, nk.body.licenseKey);
  assert.notEqual(again.body.licenseKey, shown.body.licenseKey);
  // Remboursement : la clé n'est plus affichable, l'achat apparaît remboursé.
  const rb = JSON.stringify({ id: 'evt_r', type: 'charge.refunded', data: { object: { payment_intent: 'pi_h', refunded: true } } });
  await webhook({ env, request: new Request('https://pulsar.test/api/webhook/stripe', { method: 'POST', headers: { 'stripe-signature': await stripeSign(env.STRIPE_WEBHOOK_SECRET, rb) }, body: rb }) });
  assert.equal((await call(env, 'me', null, cookie, 'GET')).body.orders[0].status, 'refunded');
  assert.equal((await call(env, 'showkey', { licenseId: id, password: 'longmotdepasse' }, cookie)).status, 404);
});

test('rattacher une clé existante permet aussi de la réafficher', async () => {
  const env = await makeEnv();
  const cookie = cookieOf((await call(env, 'register', { email: 'c@exemple.fr', password: 'longmotdepasse' })).res);
  const { id, key } = await createLicense(env, { email: 'c@exemple.fr' });
  await call(env, 'claim', { key: key.toLowerCase() }, cookie);
  assert.equal((await call(env, 'showkey', { licenseId: id, password: 'longmotdepasse' }, cookie)).body.licenseKey, key);
});

test('application de bureau : connexion e-mail avec jeton', async () => {
  const env = await makeEnv();
  await call(env, 'register', { email: 'app@exemple.fr', password: 'longmotdepasse' });
  assert.equal((await call(env, 'applogin', { email: 'app@exemple.fr', password: 'mauvais-mot-de-passe' })).status, 401);
  const r = await call(env, 'applogin', { email: 'APP@exemple.fr', password: 'longmotdepasse' });
  assert.equal(r.status, 200);
  assert.match(r.body.token, /^[0-9a-f]{64}$/);
  const m = await call(env, 'me', null, 'pulsar_session=' + r.body.token, 'GET');
  assert.equal(m.body.user.email, 'app@exemple.fr');
});

test('application de bureau : Google/Discord via code secret, usage unique', async () => {
  const env = await oauthEnv();
  const code = 'ab12'.repeat(8);
  const s = await start({ env, params: { provider: 'google' }, request: new Request('https://pulsar.test/api/auth/google/start?next=app&code=' + code) });
  assert.match(s.headers.get('set-cookie'), new RegExp('pulsar_oauth=[0-9a-f]+\\.app\\.' + code));
  const state = new URL(s.headers.get('location')).searchParams.get('state');
  // Avant la connexion dans le navigateur : en attente.
  assert.equal((await call(env, 'appclaim', { code })).body.pending, true);
  const real = globalThis.fetch; globalThis.fetch = fakeFetch({ sub: 'g9', email: 'g9@exemple.fr', email_verified: true, name: 'G' });
  let res;
  try { res = await callback({ env, params: { provider: 'google' }, request: new Request(`https://pulsar.test/api/auth/google/callback?code=abc&state=${state}`, { headers: { cookie: cookieOf(s, 'pulsar_oauth') } }) }); }
  finally { globalThis.fetch = real; }
  assert.equal(res.status, 200);
  assert.match(await res.text(), /Connexion réussie/);
  assert.equal(res.headers.get('set-cookie').includes('pulsar_session'), false);
  const c = await call(env, 'appclaim', { code });
  assert.equal(c.body.ok, true);
  assert.match(c.body.token, /^[0-9a-f]{64}$/);
  assert.equal((await call(env, 'me', null, 'pulsar_session=' + c.body.token, 'GET')).body.user.email, 'g9@exemple.fr');
  assert.equal((await call(env, 'appclaim', { code })).body.pending, true); // déjà utilisé
  assert.equal((await call(env, 'appclaim', { code: 'pas-un-code' })).status, 400);
});
