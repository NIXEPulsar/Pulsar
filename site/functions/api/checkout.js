// Crée une session Stripe Checkout (réservée aux comptes connectés). Aucune clé secrète n'est jamais envoyée au navigateur.
import { handle, json, readJson, normEmail, isEmail, clientIp, HttpError } from '../_lib/util.js';
import { rateLimit } from '../_lib/db.js';
import { checkoutParams, stripeRequest } from '../_lib/stripe.js';
import { currentUser } from '../_lib/account.js';

export const onRequestPost = handle(async ({ request, env }) => {
  await rateLimit(env, 'checkout:' + clientIp(request), 10, 600);
  await readJson(request);
  // Achat réservé aux comptes : la licence est rattachée au compte dès le paiement, la clé ne peut pas se perdre.
  const user = await currentUser(env, request);
  if (!user) throw new HttpError(401, 'login_required', 'Connectez-vous ou créez un compte pour acheter : votre licence restera attachée à votre compte.');
  const email = normEmail(user.email);
  if (!isEmail(email)) throw new HttpError(400, 'bad_email', 'Adresse e-mail invalide.');
  const session = await stripeRequest(env, '/checkout/sessions', checkoutParams(env, { email, userId: user.id }));
  return json({ url: session.url });
});
