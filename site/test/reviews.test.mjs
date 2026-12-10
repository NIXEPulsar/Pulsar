import { test } from 'node:test';
import assert from 'node:assert/strict';
import { makeEnv, post, cookieOf } from './helpers.mjs';
import { onRequest as account } from '../functions/api/account/[action].js';
import { onRequest as admin } from '../functions/api/admin/[[path]].js';
import { onRequestGet as listReviews, onRequestPost as sendReview } from '../functions/api/reviews.js';

const reg = async (env) => {
  const res = await account({ request: post('/api/account/register', { email: 'anto@exemple.fr', password: 'longmotdepasse', name: 'Anto Dupont' }), env, params: { action: 'register' } });
  return cookieOf(res);
};
const adm = async (env, method, path, body, cookie) => admin({ request: new Request('https://pulsar.test/api/admin/' + path, { method, headers: { 'content-type': 'application/json', 'cf-connecting-ip': '9.9.9.9', origin: 'https://pulsar.test', ...(cookie ? { cookie } : {}) }, body: body ? JSON.stringify(body) : undefined }), env, params: { path: path.split('/') } });
const get = (env, cookie) => listReviews({ request: new Request('https://pulsar.test/api/reviews', { headers: cookie ? { cookie } : {} }), env }).then((r) => r.json());

test('avis : connexion obligatoire, validation avant publication, prénom seulement', async () => {
  const env = await makeEnv();
  assert.equal((await sendReview({ request: post('/api/reviews', { rating: 5, body: 'Très bien, merci !' }), env })).status, 401);
  const cookie = await reg(env);
  assert.equal((await sendReview({ request: post('/api/reviews', { rating: 9, body: 'Très bien, merci !' }, { cookie }), env })).status, 400);
  assert.equal((await sendReview({ request: post('/api/reviews', { rating: 5, body: 'court' }, { cookie }), env })).status, 400);
  assert.equal((await sendReview({ request: post('/api/reviews', { rating: 5, body: 'Très bien, merci <b>!</b>' }, { cookie }), env })).status, 200);

  let d = await get(env, cookie);
  assert.equal(d.reviews.length, 1); assert.equal(d.mine.status, 'approved'); assert.equal(d.loggedIn, true);
  assert.equal(d.reviews[0].author, 'Anto'); assert.equal(d.average, 5);
  assert.ok(!JSON.stringify(d).includes('exemple.fr')); assert.ok(!d.reviews[0].body.includes('<'));

  // l'administrateur peut masquer puis republier
  const ac = (await adm(env, 'POST', 'login', { token: env.ADMIN_TOKEN })).headers.get('set-cookie').split(';')[0];
  const id = (await (await adm(env, 'GET', 'reviews', null, ac)).json()).reviews[0].id;
  assert.equal((await adm(env, 'PUT', `reviews/${id}`, { status: 'hidden' })).status, 401);
  assert.equal((await adm(env, 'PUT', `reviews/${id}`, { status: 'hidden' }, ac)).status, 200);
  assert.equal((await get(env)).reviews.length, 0);
  assert.equal((await adm(env, 'PUT', `reviews/${id}`, { status: 'approved' }, ac)).status, 200);
  assert.equal((await get(env)).reviews.length, 1);

  // modifier son avis le met à jour
  await sendReview({ request: post('/api/reviews', { rating: 4, body: 'Avis modifié, toujours bien.' }, { cookie }), env });
  d = await get(env); assert.equal(d.reviews.length, 1); assert.equal(d.reviews[0].rating, 4);
});
