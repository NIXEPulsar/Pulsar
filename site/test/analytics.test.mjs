import { test } from 'node:test';
import assert from 'node:assert/strict';
import { makeEnv, post, cookieOf } from './helpers.mjs';
import { onRequestPost as hit } from '../functions/api/hit.js';
import { cleanPath, visitStats, accountStats } from '../functions/_lib/analytics.js';
import { onRequest as account } from '../functions/api/account/[action].js';

const send = (env, path, ip = '1.1.1.1', ua = 'Navigateur A') =>
  hit({ env, request: post('/api/hit', { path }, { 'cf-connecting-ip': ip, 'user-agent': ua }) });

test('chemins : nettoyés, et administration/compte/API jamais comptés', () => {
  assert.equal(cleanPath('/'), '/');
  assert.equal(cleanPath('/index.html'), '/');
  assert.equal(cleanPath('/Telecharger/'), '/telecharger');
  assert.equal(cleanPath('/acheter-premium?x=1#a'), '/acheter-premium');
  for (const p of ['/admin', '/admin/x', '/compte', '/connexion', '/merci', '/api/hit', '/a b', '/../etc', 'http://x', '/' + 'a'.repeat(100), '']) {
    if (p === '') assert.equal(cleanPath(p), '/'); else assert.equal(cleanPath(p), null, p);
  }
});

test('pages vues et visiteurs distincts, sans stocker d\'adresse IP', async () => {
  const env = await makeEnv();
  assert.equal((await send(env, '/')).status, 204);
  await send(env, '/'); await send(env, '/telecharger');           // même visiteur
  await send(env, '/', '2.2.2.2', 'Autre navigateur');               // second visiteur
  await send(env, '/admin');                                         // ignoré
  const s = await visitStats(env);
  assert.deepEqual(s.today, { views: 4, visitors: 2 });
  assert.equal(s.topPages[0].path, '/'); assert.equal(s.topPages[0].views, 3);
  assert.equal(s.daily.length, 1);
  // Une visite = un visiteur du jour : l'heure seule est conservée.
  assert.equal(s.recent.length, 2);
  assert.ok(s.recent.every((t) => Math.abs(t - Math.floor(Date.now() / 1000)) < 60));
  assert.deepEqual(s.yesterday, { visitors: 0 });
  assert.deepEqual(Object.keys(env.DB.raw.prepare('SELECT * FROM pv_visit_log').all()[0]), ['ts']);
  const dump = JSON.stringify(env.DB.raw.prepare('SELECT * FROM pv_seen').all());
  assert.equal(dump.includes('1.1.1.1') || dump.includes('2.2.2.2') || dump.includes('Navigateur'), false);
});

test('requête invalide ou autre origine : 204 sans rien compter', async () => {
  const env = await makeEnv();
  await hit({ env, request: new Request('https://pulsar.test/api/hit', { method: 'POST', body: 'pas du json' }) });
  await hit({ env, request: post('/api/hit', { path: '/' }, { origin: 'https://autre.site' }) });
  assert.equal((await visitStats(env)).today.views, 0);
});

test('limite de débit : un script ne peut pas gonfler les chiffres', async () => {
  const env = await makeEnv();
  for (let i = 0; i < 150; i++) await send(env, '/');
  assert.equal((await visitStats(env)).today.views, 120);
});

test('statistiques des comptes', async () => {
  const env = await makeEnv();
  const reg = (email, ip) => account({ request: post('/api/account/register', { email, password: 'longmotdepasse' }, { 'cf-connecting-ip': ip }), env, params: { action: 'register' } });
  await reg('a@exemple.fr', '3.3.3.3'); await reg('b@exemple.fr', '4.4.4.4');
  env.DB.raw.prepare("INSERT INTO identities(provider, provider_id, user_id) SELECT 'google', 'g1', id FROM users WHERE email = 'a@exemple.fr'").run();
  const a = await accountStats(env);
  assert.deepEqual([a.total, a.new7, a.google, a.discord, a.password, a.withLicense], [2, 2, 1, 0, 2, 0]);
});
