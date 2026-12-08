import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { makeEnv, post, stripeSign, verifyToken, paidSession } from './helpers.mjs';
import { generateLicenseKey, normalizeKey } from '../functions/_lib/crypto.js';
import { onRequestPost as webhook } from '../functions/api/webhook/stripe.js';
import { onRequestGet as order } from '../functions/api/order.js';
import { onRequestPost as activate } from '../functions/api/license/activate.js';
import { onRequestPost as verify } from '../functions/api/license/verify.js';
import { onRequestPost as deactivate } from '../functions/api/license/deactivate.js';
import { onRequestPost as manage } from '../functions/api/license/manage.js';
import { onRequestPost as recover } from '../functions/api/license/recover.js';
import { onRequestPost as recoverConfirm } from '../functions/api/license/recover/confirm.js';

const MACH = 'a'.repeat(64);
const nonce = () => 'N' + Math.random().toString(36).slice(2).padEnd(20, 'x');

async function sendEvent(env, type, object, id = 'evt_' + Math.random().toString(36).slice(2), secret = env.STRIPE_WEBHOOK_SECRET) {
  const body = JSON.stringify({ id, type, data: { object } });
  const req = new Request('https://pulsar.test/api/webhook/stripe', { method: 'POST', body, headers: { 'stripe-signature': await stripeSign(secret, body) } });
  const res = await webhook({ request: req, env });
  return { res, json: await res.json() };
}
async function buyLicense(env, session = paidSession()) {
  await sendEvent(env, 'checkout.session.completed', session);
  const r = await order({ request: new Request('https://pulsar.test/api/order?session_id=' + session.id, { headers: { 'cf-connecting-ip': '9.9.9.9' } }), env });
  return (await r.json()).licenseKey;
}
const call = async (fn, env, url, body, ip = '1.2.3.4') => {
  const res = await fn({ request: post(url, body, { 'cf-connecting-ip': ip }), env });
  return { status: res.status, body: await res.json() };
};

test('clés : format, normalisation et rejet des clés invalides', () => {
  const k = generateLicenseKey();
  assert.match(k, /^PULS-[0-9A-HJKMNP-TV-Z]{5}(-[0-9A-HJKMNP-TV-Z]{5}){3}$/);
  assert.equal(normalizeKey(k.toLowerCase().replaceAll('-', ' ')), k);
  assert.equal(normalizeKey('PULS-1234'), null);
  assert.equal(normalizeKey('n\'importe quoi'), null);
  assert.notEqual(generateLicenseKey(), generateLicenseKey());
});

test('webhook : signature invalide, expirée ou absente refusée', async () => {
  const env = await makeEnv();
  const body = JSON.stringify({ id: 'e1', type: 'checkout.session.completed', data: { object: paidSession() } });
  for (const header of ['', 't=1,v1=deadbeef', await stripeSign('mauvais-secret', body), await stripeSign(env.STRIPE_WEBHOOK_SECRET, body, 1000)]) {
    const res = await webhook({ request: new Request('https://pulsar.test/w', { method: 'POST', body, headers: { 'stripe-signature': header } }), env });
    assert.equal(res.status, 400, header);
  }
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM licenses').get().n, 0);
});

test('achat : licence créée une seule fois, jamais stockée en clair, affichée sur la page Merci', async () => {
  const env = await makeEnv();
  const s = paidSession();
  const key = await buyLicense(env, s);
  assert.ok(normalizeKey(key));
  await sendEvent(env, 'checkout.session.completed', s);           // Stripe renvoie l'événement : aucune seconde licence
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM licenses').get().n, 1);
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM orders').get().n, 1);
  const row = env.DB.raw.prepare('SELECT * FROM licenses').get();
  assert.ok(!JSON.stringify(row).includes(key.slice(5)), 'la clé ne doit pas apparaître en clair dans la base');
  assert.equal(row.key_hint, key.slice(-4));
});

test('achat non payé (paiement asynchrone) : aucune licence tant que Stripe ne confirme pas', async () => {
  const env = await makeEnv();
  const { json } = await sendEvent(env, 'checkout.session.completed', { ...paidSession(), payment_status: 'unpaid' });
  assert.equal(json.result, 'unpaid');
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM licenses').get().n, 0);
  const r = await order({ request: new Request('https://pulsar.test/api/order?session_id=cs_test_abc1234567890'), env });
  assert.equal((await r.json()).status, 'pending');
  await sendEvent(env, 'checkout.session.async_payment_succeeded', paidSession());
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM licenses').get().n, 1);
});

test('commande d\'un autre produit Stripe ignorée', async () => {
  const env = await makeEnv();
  await sendEvent(env, 'checkout.session.completed', { ...paidSession(), metadata: {} });
  assert.equal(env.DB.raw.prepare('SELECT COUNT(*) n FROM licenses').get().n, 0);
});

test('activation : jeton signé vérifiable, nonce renvoyé, limite de 3 appareils', async () => {
  const env = await makeEnv();
  const key = await buyLicense(env);
  const n1 = nonce();
  const a = await call(activate, env, '/api/license/activate', { key, machineId: MACH, machineName: 'PC-1', appVersion: '1.0', nonce: n1 });
  assert.equal(a.status, 200);
  const v = await verifyToken(env.publicKey, a.body);
  assert.ok(v.ok);
  assert.equal(v.payload.nonce, n1);
  assert.equal(v.payload.status, 'active');
  assert.equal(v.payload.mid.length, 16);
  assert.equal(v.payload.mid, createHash('sha256').update(MACH).digest('hex').slice(0, 16));
  assert.ok(v.payload.validUntil > v.payload.issuedAt);
  assert.ok(!JSON.stringify(v.payload).includes('client@exemple.fr'), 'e-mail masqué');
  // Un jeton modifié ne vérifie plus.
  const tampered = { ...a.body, token: Buffer.from(JSON.stringify({ ...v.payload, validUntil: 9999999999 })).toString('base64') };
  assert.equal((await verifyToken(env.publicKey, tampered)).ok, false);
  // Même appareil : pas de doublon. Deux autres : OK. Quatrième : refusé.
  await call(activate, env, '/api/license/activate', { key, machineId: MACH, nonce: nonce() });
  for (const c of ['b', 'c']) assert.equal((await call(activate, env, '/api/license/activate', { key, machineId: c.repeat(64), nonce: nonce() })).status, 200);
  const fourth = await call(activate, env, '/api/license/activate', { key, machineId: 'd'.repeat(64), nonce: nonce() });
  assert.equal(fourth.status, 409);
  assert.equal(fourth.body.error, 'limit_reached');
});

test('activation : clé inconnue, mal formée, appareil ou nonce invalides', async () => {
  const env = await makeEnv();
  assert.equal((await call(activate, env, '/x', { key: 'PULS-AAAAA-AAAAA-AAAAA-AAAAA', machineId: MACH, nonce: nonce() })).body.error, 'invalid_key');
  assert.equal((await call(activate, env, '/x', { key: 'zzz', machineId: MACH, nonce: nonce() })).body.error, 'invalid_key');
  const key = await buyLicense(env);
  assert.equal((await call(activate, env, '/x', { key, machineId: 'pas-hex', nonce: nonce() })).body.error, 'bad_machine');
  assert.equal((await call(activate, env, '/x', { key, machineId: MACH, nonce: 'court' })).body.error, 'bad_nonce');
});

test('vérification : refusée pour un appareil jamais activé, acceptée sinon ; limitation de débit', async () => {
  const env = await makeEnv();
  const key = await buyLicense(env);
  assert.equal((await call(verify, env, '/v', { key, machineId: MACH, nonce: nonce() })).body.error, 'not_activated');
  await call(activate, env, '/a', { key, machineId: MACH, nonce: nonce() });
  assert.equal((await call(verify, env, '/v', { key, machineId: MACH, nonce: nonce() })).status, 200);
  let last;
  for (let i = 0; i < 20; i++) last = await call(activate, env, '/a', { key: 'PULS-AAAAA-AAAAA-AAAAA-AAAAA', machineId: MACH, nonce: nonce() }, '7.7.7.7');
  assert.equal(last.status, 429);
});

test('remboursement ou litige : licence révoquée, vérification refusée, clé non réaffichable', async () => {
  const env = await makeEnv();
  const key = await buyLicense(env);
  await call(activate, env, '/a', { key, machineId: MACH, nonce: nonce() });
  const partial = await sendEvent(env, 'charge.refunded', { payment_intent: 'pi_123', refunded: false });
  assert.equal(partial.json.result, 'partial');
  assert.equal((await call(verify, env, '/v', { key, machineId: MACH, nonce: nonce() })).status, 200);
  await sendEvent(env, 'charge.refunded', { payment_intent: 'pi_123', refunded: true });
  const v = await call(verify, env, '/v', { key, machineId: MACH, nonce: nonce() });
  assert.equal(v.status, 403);
  assert.equal(v.body.error, 'revoked');
  assert.equal(env.DB.raw.prepare('SELECT status FROM orders').get().status, 'refunded');
  const env2 = await makeEnv();
  await buyLicense(env2);
  await sendEvent(env2, 'charge.dispute.created', { payment_intent: 'pi_123' });
  assert.equal(env2.DB.raw.prepare('SELECT status FROM licenses').get().status, 'revoked');
});

test('gestion : liste des appareils et libération d\'un appareil', async () => {
  const env = await makeEnv();
  const key = await buyLicense(env);
  for (const c of ['a', 'b', 'c']) await call(activate, env, '/a', { key, machineId: c.repeat(64), machineName: 'PC-' + c, nonce: nonce() });
  const info = await call(manage, env, '/m', { key });
  assert.equal(info.body.activations.length, 3);
  assert.equal(info.body.email.includes('client@exemple.fr'), false);
  await call(deactivate, env, '/d', { key, activationId: info.body.activations[0].id });
  assert.equal((await call(manage, env, '/m', { key })).body.activations.length, 2);
  assert.equal((await call(activate, env, '/a', { key, machineId: 'd'.repeat(64), nonce: nonce() })).status, 200);
  await call(deactivate, env, '/d', { key, machineId: 'd'.repeat(64) });
  assert.equal((await call(manage, env, '/m', { key })).body.activations.length, 2);
});

test('récupération : lien par e-mail à usage unique, nouvelle clé, ancienne invalidée, réponse identique si inconnu', async () => {
  const env = await makeEnv({ RESEND_API_KEY: 're_test' });
  const key = await buyLicense(env);
  await call(activate, env, '/a', { key, machineId: MACH, nonce: nonce() });
  const sent = [];
  const realFetch = globalThis.fetch;
  globalThis.fetch = async (url, init) => { sent.push({ url, body: JSON.parse(init.body) }); return new Response('{}', { status: 200 }); };
  try {
    const unknown = await call(recover, env, '/r', { email: 'inconnu@exemple.fr' });
    const known = await call(recover, env, '/r', { email: 'Client@Exemple.fr' });
    assert.deepEqual(unknown.body, known.body);
    assert.equal(sent.length, 1);
    assert.equal(sent[0].body.to[0], 'client@exemple.fr');
    const token = /recuperer=([\w-]+)/.exec(sent[0].body.text)[1];
    const c1 = await call(recoverConfirm, env, '/c', { token });
    assert.equal(c1.status, 200);
    assert.notEqual(c1.body.licenseKey, key);
    assert.equal((await call(recoverConfirm, env, '/c', { token })).status, 410);
    assert.equal((await call(verify, env, '/v', { key, machineId: MACH, nonce: nonce() })).body.error, 'invalid_key');
    assert.equal((await call(activate, env, '/a', { key: c1.body.licenseKey, machineId: MACH, nonce: nonce() })).status, 200);
    assert.equal((await call(recoverConfirm, env, '/c', { token: 'x'.repeat(43) })).status, 410);
  } finally { globalThis.fetch = realFetch; }
});
