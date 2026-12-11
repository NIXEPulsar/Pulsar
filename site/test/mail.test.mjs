import { test } from 'node:test';
import assert from 'node:assert/strict';
import { parseSender, sendMail } from '../functions/_lib/mail.js';

test('expéditeur : nom et adresse, ou adresse seule', () => {
  assert.deepEqual(parseSender('PULSAR <pulsar.optimisation@gmail.com>'), { name: 'PULSAR', email: 'pulsar.optimisation@gmail.com' });
  assert.deepEqual(parseSender('a@b.fr'), { name: 'PULSAR', email: 'a@b.fr' });
  assert.equal(parseSender(''), null);
});

test('Brevo est utilisé quand sa clé est présente, avec le bon format', async () => {
  const calls = [];
  const old = globalThis.fetch;
  globalThis.fetch = async (url, opt) => { calls.push({ url, opt }); return new Response('{}', { status: 201 }); };
  try {
    const ok = await sendMail({ BREVO_API_KEY: 'k', RESEND_API_KEY: 'r', MAIL_FROM: 'PULSAR <x@gmail.com>' }, { to: 'c@d.fr', subject: 'S', text: 'T', html: '<p>H</p>' });
    assert.equal(ok, true);
    assert.equal(calls[0].url, 'https://api.brevo.com/v3/smtp/email');
    assert.equal(calls[0].opt.headers['api-key'], 'k');
    const body = JSON.parse(calls[0].opt.body);
    assert.deepEqual(body.sender, { name: 'PULSAR', email: 'x@gmail.com' });
    assert.deepEqual(body.to, [{ email: 'c@d.fr' }]);
  } finally { globalThis.fetch = old; }
});

test('rien n\'est envoyé avec l\'adresse d\'exemple ou sans clé', async () => {
  const old = globalThis.fetch;
  let called = false;
  globalThis.fetch = async () => { called = true; return new Response('{}'); };
  try {
    assert.equal(await sendMail({ BREVO_API_KEY: 'k', MAIL_FROM: 'PULSAR <no-reply@pulsar.example>' }, { to: 'c@d.fr', subject: 'S', text: 'T', html: 'H' }), false);
    assert.equal(await sendMail({ MAIL_FROM: 'x@gmail.com' }, { to: 'c@d.fr', subject: 'S', text: 'T', html: 'H' }), false);
    assert.equal(called, false);
  } finally { globalThis.fetch = old; }
});
