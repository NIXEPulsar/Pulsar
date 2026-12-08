// Webhook Stripe : seule source de vérité du paiement. Signature vérifiée, traitement idempotent.
import { handle, json, HttpError, nowSec, normEmail } from '../../_lib/util.js';
import { first, run, q, audit } from '../../_lib/db.js';
import { verifyStripeSignature } from '../../_lib/stripe.js';
import { createLicense } from '../../_lib/license.js';
import { encryptText } from '../../_lib/crypto.js';
import { sendMail, licenseMail } from '../../_lib/mail.js';

async function fulfill(env, s) {
  if (s.payment_status !== 'paid') return 'unpaid';            // attente du paiement asynchrone
  if (!s.metadata || s.metadata.product !== 'pulsar-premium') return 'ignored';
  if (await first(env, 'SELECT id FROM orders WHERE id = ?', s.id)) return 'already';
  const email = normEmail(s.customer_details?.email || s.customer_email);
  if (!email) throw new Error('Commande sans e-mail : ' + s.id);
  const { id, key } = await createLicense(env, {
    email, orderId: s.id,
    statements: [(licId) => q(env,
      'INSERT INTO orders(id, payment_intent, email, amount, currency, country, status, license_id, created_at) VALUES(?,?,?,?,?,?,?,?,?)',
      s.id, typeof s.payment_intent === 'string' ? s.payment_intent : null, email, s.amount_total ?? 0, s.currency || 'eur',
      s.customer_details?.address?.country || null, 'paid', licId, nowSec()),
      // Achat fait en étant connecté : la licence rejoint le compte (si ce compte existe toujours).
      (licId) => q(env, 'UPDATE licenses SET user_id = (SELECT id FROM users WHERE id = ?) WHERE id = ?', s.client_reference_id || null, licId)],
  });
  // Licence rattachée à un compte : copie chiffrée de la clé, réaffichable par le propriétaire connecté.
  const owned = await first(env, 'SELECT user_id FROM licenses WHERE id = ?', id);
  if (owned && owned.user_id) await run(env, 'UPDATE licenses SET key_acct = ? WHERE id = ?', await encryptText(env, key), id);
  const mail = licenseMail(env, key);
  await sendMail(env, { to: email, ...mail });                  // un échec d'envoi n'annule pas la commande
  await audit(env, 'stripe', 'order_paid', s.id + ' -> ' + id);
  return 'created';
}

async function revokeByPaymentIntent(env, pi, status, reason) {
  if (!pi) return 'noop';
  const order = await first(env, 'SELECT id, license_id FROM orders WHERE payment_intent = ?', pi);
  if (!order) return 'noop';
  await env.DB.batch([
    q(env, 'UPDATE orders SET status = ? WHERE id = ?', status, order.id),
    q(env, "UPDATE licenses SET status='revoked', revoked_at=?, revoke_reason=?, key_enc=NULL, key_acct=NULL WHERE id = ?", nowSec(), reason, order.license_id),
  ]);
  await audit(env, 'stripe', 'license_revoked', order.license_id + ' ' + reason);
  return 'revoked';
}

export const onRequestPost = handle(async ({ request, env }) => {
  const raw = await request.text();
  if (raw.length > 1_000_000) throw new HttpError(413, 'too_large', 'Trop volumineux.');
  if (!(await verifyStripeSignature(raw, request.headers.get('stripe-signature'), env.STRIPE_WEBHOOK_SECRET)))
    throw new HttpError(400, 'bad_signature', 'Signature invalide.');
  const event = JSON.parse(raw);
  const obj = event.data && event.data.object;
  let result = 'ignored';
  switch (event.type) {
    case 'checkout.session.completed':
    case 'checkout.session.async_payment_succeeded':
      result = await fulfill(env, obj); break;
    case 'charge.refunded':
      // Remboursement total uniquement ; un remboursement partiel ne retire pas la licence.
      result = obj.refunded ? await revokeByPaymentIntent(env, obj.payment_intent, 'refunded', 'Remboursement') : 'partial'; break;
    case 'charge.dispute.created':
      result = await revokeByPaymentIntent(env, obj.payment_intent, 'disputed', 'Litige bancaire'); break;
    default: break;
  }
  await run(env, 'INSERT OR IGNORE INTO webhook_events(id, received_at) VALUES(?, ?)', event.id, nowSec());
  return json({ received: true, result });
});
