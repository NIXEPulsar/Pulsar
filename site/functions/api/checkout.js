// Crée une session Stripe Checkout. Aucune clé secrète n'est jamais envoyée au navigateur.
import { handle, json, readJson, normEmail, isEmail, clientIp, HttpError } from '../_lib/util.js';
import { rateLimit } from '../_lib/db.js';
import { checkoutParams, stripeRequest } from '../_lib/stripe.js';

export const onRequestPost = handle(async ({ request, env }) => {
  await rateLimit(env, 'checkout:' + clientIp(request), 10, 600);
  const body = await readJson(request);
  const email = body.email ? normEmail(body.email) : '';
  if (email && !isEmail(email)) throw new HttpError(400, 'bad_email', 'Adresse e-mail invalide.');
  const session = await stripeRequest(env, '/checkout/sessions', checkoutParams(env, { email }));
  return json({ url: session.url });
});
