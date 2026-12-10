import { DatabaseSync } from 'node:sqlite';
import { readFileSync } from 'node:fs';
import { webcrypto as crypto } from 'node:crypto';

/** Petite imitation de Cloudflare D1 au-dessus de node:sqlite (mêmes méthodes : prepare/bind/first/all/run/batch). */
export function makeDB() {
  const db = new DatabaseSync(':memory:');
  db.exec('PRAGMA foreign_keys = ON');
  for (const f of ['0001_init.sql', '0002_edition.sql', '0003_accounts.sql', '0004_account_keys.sql', '0005_analytics.sql', '0006_visit_log.sql', '0007_news.sql', '0008_downloads.sql', '0009_app_login.sql', '0010_reviews.sql']) db.exec(readFileSync(new URL('../migrations/' + f, import.meta.url), 'utf8'));
  const mk = (sql, args = []) => ({
    bind: (...a) => mk(sql, a),
    first: async () => db.prepare(sql).get(...args) ?? null,
    all: async () => ({ results: db.prepare(sql).all(...args) }),
    run: async () => { db.prepare(sql).run(...args); return { success: true }; },
  });
  return {
    prepare: (sql) => mk(sql),
    batch: async (stmts) => {
      db.exec('BEGIN');
      try { for (const s of stmts) await s.run(); db.exec('COMMIT'); } catch (e) { db.exec('ROLLBACK'); throw e; }
    },
    raw: db,
  };
}

const b64 = (u8) => Buffer.from(u8).toString('base64');

export async function makeEnv(extra = {}) {
  const pair = await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, true, ['sign', 'verify']);
  return {
    DB: makeDB(),
    LICENSE_SIGNING_KEY: b64(new Uint8Array(await crypto.subtle.exportKey('pkcs8', pair.privateKey))),
    publicKey: pair.publicKey,
    LICENSE_PEPPER: 'pepper-de-test-0123456789abcdef0123456789abcdef',
    LICENSE_ENC_KEY: b64(crypto.getRandomValues(new Uint8Array(32))),
    ADMIN_TOKEN: 'jeton-admin-de-test-0123456789abcdef',
    STRIPE_SECRET_KEY: 'sk_test_x', STRIPE_PRICE_ID: 'price_123', STRIPE_WEBHOOK_SECRET: 'whsec_test',
    SITE_URL: 'https://pulsar.test', MAIL_FROM: 'PULSAR <no-reply@pulsar.test>',
    ...extra,
  };
}

export const post = (url, body, headers = {}) =>
  new Request('https://pulsar.test' + url, { method: 'POST', headers: { 'content-type': 'application/json', 'cf-connecting-ip': '1.2.3.4', ...headers }, body: JSON.stringify(body) });

export async function stripeSign(secret, body, t = Math.floor(Date.now() / 1000)) {
  const k = await crypto.subtle.importKey('raw', new TextEncoder().encode(secret), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
  const sig = Buffer.from(await crypto.subtle.sign('HMAC', k, new TextEncoder().encode(`${t}.${body}`))).toString('hex');
  return `t=${t},v1=${sig}`;
}

/** Vérifie un jeton comme le fait l'application : signature ECDSA P-256 / SHA-256 au format P1363. */
export async function verifyToken(publicKey, res) {
  const bytes = Buffer.from(res.token, 'base64');
  const ok = await crypto.subtle.verify({ name: 'ECDSA', hash: 'SHA-256' }, publicKey, Buffer.from(res.signature, 'base64'), bytes);
  return { ok, payload: JSON.parse(bytes.toString('utf8')) };
}

export function paidSession(id = 'cs_test_abc1234567890', email = 'client@exemple.fr', pi = 'pi_123') {
  return { id, payment_status: 'paid', payment_intent: pi, amount_total: 1299, currency: 'eur', metadata: { product: 'pulsar-premium' },
    customer_details: { email, address: { country: 'FR' } } };
}

/** Extrait le cookie de session d'une réponse. */
export const cookieOf = (res, name = 'pulsar_session') => {
  const c = res.headers.getSetCookie ? res.headers.getSetCookie() : [res.headers.get('set-cookie')];
  const hit = c.find((x) => x && x.startsWith(name + '='));
  return hit ? hit.split(';')[0] : '';
};
