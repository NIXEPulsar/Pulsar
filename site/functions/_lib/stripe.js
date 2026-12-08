// Stripe : création de la session de paiement et vérification des webhooks (sans SDK, via fetch + WebCrypto).
import { HttpError, nowSec, safeEqual } from './util.js';
import { hmacHex } from './crypto.js';

const API = 'https://api.stripe.com/v1';

export async function stripeRequest(env, path, params) {
  if (!env.STRIPE_SECRET_KEY) throw new HttpError(503, 'not_configured', 'Paiement non configuré.');
  const res = await fetch(API + path, {
    method: 'POST',
    headers: { authorization: 'Bearer ' + env.STRIPE_SECRET_KEY, 'content-type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams(params).toString(),
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) {
    console.error('Stripe a refusé la requête :', res.status, JSON.stringify(data && data.error || data));
    // Erreur de configuration côté Stripe (clé, prix, adresse des CGV...) : on joint le message de Stripe pour la corriger vite.
    // Ces messages ne contiennent aucun secret (les clés y sont masquées).
    const e = data && data.error;
    const detail = e && ['invalid_request_error', 'authentication_error'].includes(e.type) && e.message ? ' (Détail Stripe : ' + String(e.message).slice(0, 220) + ')' : '';
    throw new HttpError(502, 'payment_unavailable', 'Le service de paiement est indisponible. Réessayez plus tard.' + detail);
  }
  return data;
}

export function checkoutParams(env, { email, userId }) {
  if (!env.STRIPE_PRICE_ID) throw new HttpError(503, 'not_configured', 'Paiement non configuré (prix).');
  const site = String(env.SITE_URL || '').replace(/\/$/, '');
  const p = {
    mode: 'payment',
    'line_items[0][price]': env.STRIPE_PRICE_ID,
    'line_items[0][quantity]': '1',
    success_url: site + '/merci?session_id={CHECKOUT_SESSION_ID}',
    cancel_url: site + '/acheter-premium?annule=1',
    locale: 'fr',
    billing_address_collection: 'required',
    'consent_collection[terms_of_service]': 'required',
    'custom_text[terms_of_service_acceptance][message]':
      "J'accepte les CGV. Je demande la livraison immédiate de ma licence numérique et je reconnais perdre mon droit de rétractation dès sa fourniture.",
    // Le vendeur reste PULSAR (CGV, mentions légales) : on désactive « Managed Payments » de Stripe, qui interdit le texte de consentement.
    'managed_payments[enabled]': 'false',
    'invoice_creation[enabled]': 'true',
    'metadata[product]': 'pulsar-premium',
    'payment_intent_data[description]': 'PULSAR Premium - licence personnelle',
  };
  if (email) p.customer_email = email;
  if (userId) p.client_reference_id = userId; // rattache la licence au compte connecté
  if (env.STRIPE_AUTOMATIC_TAX === '1') p['automatic_tax[enabled]'] = 'true';
  return p;
}

/** Vérifie l'en-tête Stripe-Signature (schéma v1, HMAC-SHA256, tolérance 5 minutes). */
export async function verifyStripeSignature(rawBody, header, secret, now = nowSec(), tolerance = 300) {
  if (!secret || !header) return false;
  let t = null; const sigs = [];
  for (const part of header.split(',')) {
    const [k, v] = part.split('=');
    if (k === 't') t = Number(v); else if (k === 'v1' && v) sigs.push(v);
  }
  if (!t || Number.isNaN(t) || Math.abs(now - t) > tolerance) return false;
  const expected = await hmacHex(secret, `${t}.${rawBody}`);
  return sigs.some((s) => safeEqual(s, expected));
}
