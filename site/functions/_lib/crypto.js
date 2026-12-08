// Cryptographie : empreintes de clés, chiffrement temporaire, signature des jetons de licence.
import { enc, dec, toB64, fromB64, toHex, HttpError } from './util.js';

const ALPHABET = '0123456789ABCDEFGHJKMNPQRSTVWXYZ'; // Crockford : sans I, L, O, U

/** Clé de licence : 100 bits aléatoires, format PULS-XXXXX-XXXXX-XXXXX-XXXXX. */
export function generateLicenseKey() {
  const raw = crypto.getRandomValues(new Uint8Array(20));
  let s = '';
  for (const b of raw) s += ALPHABET[b & 31]; // 256 est divisible par 32 : aucun biais
  return 'PULS-' + [0, 5, 10, 15].map((i) => s.slice(i, i + 5)).join('-');
}

/** Normalise une clé saisie (casse, tirets, confusions O/0 et I/L/1). Retourne null si le format est invalide. */
export function normalizeKey(input) {
  let s = String(input || '').toUpperCase().replace(/[^A-Z0-9]/g, '');
  if (s.startsWith('PULS')) s = s.slice(4);
  s = s.replace(/O/g, '0').replace(/[IL]/g, '1');
  if (s.length !== 20 || [...s].some((c) => !ALPHABET.includes(c))) return null;
  return 'PULS-' + [0, 5, 10, 15].map((i) => s.slice(i, i + 5)).join('-');
}

async function hmacKey(secret) {
  return crypto.subtle.importKey('raw', enc.encode(secret), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign', 'verify']);
}
export async function hmacHex(secret, data) {
  return toHex(await crypto.subtle.sign('HMAC', await hmacKey(secret), enc.encode(data)));
}
export async function sha256Hex(data) {
  return toHex(await crypto.subtle.digest('SHA-256', enc.encode(data)));
}

/** Empreinte stockée pour une clé (HMAC avec un secret serveur : inutilisable en cas de fuite de la base). */
export function hashKey(env, normalizedKey) {
  if (!env.LICENSE_PEPPER) throw new HttpError(503, 'not_configured', 'Service non configuré (LICENSE_PEPPER).');
  return hmacHex(env.LICENSE_PEPPER, 'key:' + normalizedKey);
}
export function hashMachine(env, machineId) {
  return hmacHex(env.LICENSE_PEPPER, 'machine:' + machineId);
}
export function hashToken(env, token) {
  return hmacHex(env.LICENSE_PEPPER, 'token:' + token);
}

// --- Chiffrement AES-GCM (clé affichée une seule fois après l'achat) ---
async function aesKey(env) {
  if (!env.LICENSE_ENC_KEY) throw new HttpError(503, 'not_configured', 'Service non configuré (LICENSE_ENC_KEY).');
  return crypto.subtle.importKey('raw', fromB64(env.LICENSE_ENC_KEY), 'AES-GCM', false, ['encrypt', 'decrypt']);
}
export async function encryptText(env, text) {
  const iv = crypto.getRandomValues(new Uint8Array(12));
  const ct = new Uint8Array(await crypto.subtle.encrypt({ name: 'AES-GCM', iv }, await aesKey(env), enc.encode(text)));
  return toB64(iv) + '.' + toB64(ct);
}
export async function decryptText(env, blob) {
  const [iv, ct] = blob.split('.');
  return dec.decode(await crypto.subtle.decrypt({ name: 'AES-GCM', iv: fromB64(iv) }, await aesKey(env), fromB64(ct)));
}

// --- Signature ECDSA P-256 des jetons (vérifiés par l'application avec la clé publique) ---
let signingKeyCache = { raw: null, key: null };
async function signingKey(env) {
  if (!env.LICENSE_SIGNING_KEY) throw new HttpError(503, 'not_configured', 'Service non configuré (LICENSE_SIGNING_KEY).');
  if (signingKeyCache.raw !== env.LICENSE_SIGNING_KEY) {
    signingKeyCache = {
      raw: env.LICENSE_SIGNING_KEY,
      key: await crypto.subtle.importKey('pkcs8', fromB64(env.LICENSE_SIGNING_KEY), { name: 'ECDSA', namedCurve: 'P-256' }, false, ['sign']),
    };
  }
  return signingKeyCache.key;
}

/** Signe le texte JSON exact du jeton ; la signature est au format IEEE P1363 (r||s), lu tel quel par .NET. */
export async function signPayload(env, payloadText) {
  const sig = await crypto.subtle.sign({ name: 'ECDSA', hash: 'SHA-256' }, await signingKey(env), enc.encode(payloadText));
  return toB64(sig);
}

/** Clé publique (SPKI base64) correspondant à LICENSE_SIGNING_KEY : non secrète, lue par l'application et par la CI. */
export async function publicKeyB64(env) {
  if (!env.LICENSE_SIGNING_KEY) return null;
  const priv = await crypto.subtle.importKey('pkcs8', fromB64(env.LICENSE_SIGNING_KEY), { name: 'ECDSA', namedCurve: 'P-256' }, true, ['sign']);
  const jwk = await crypto.subtle.exportKey('jwk', priv);
  const pub = await crypto.subtle.importKey('jwk', { kty: jwk.kty, crv: jwk.crv, x: jwk.x, y: jwk.y, ext: true }, { name: 'ECDSA', namedCurve: 'P-256' }, true, ['verify']);
  return toB64(await crypto.subtle.exportKey('spki', pub));
}
