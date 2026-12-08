// Cœur du système de licences : création, activation, vérification, jetons signés.
import { HttpError, nowSec, newId, maskEmail, normEmail, enc, toB64 } from './util.js';
import { generateLicenseKey, normalizeKey, hashKey, hashMachine, encryptText, signPayload, sha256Hex } from './crypto.js';
import { first, all, run, q } from './db.js';

export const TOKEN_VALIDITY_SEC = 7 * 24 * 3600;     // le jeton signé reste utilisable hors ligne 7 jours
export const KEY_DISPLAY_SEC = 24 * 3600;            // la clé reste affichable 24 h après l'achat
export const DEFAULT_MAX_ACTIVATIONS = 1;

/** Crée une licence ; retourne { id, key } (la clé en clair n'existe qu'ici et dans le courriel). */
export async function createLicense(env, { email, orderId = null, source = 'stripe', statements = [] }) {
  const key = generateLicenseKey();
  const id = newId();
  const t = nowSec();
  const insert = q(env,
    'INSERT INTO licenses(id, key_hash, key_hint, key_enc, key_enc_expires, email, order_id, source, created_at, max_activations) VALUES(?,?,?,?,?,?,?,?,?,?)',
    id, await hashKey(env, key), key.slice(-4), await encryptText(env, key), t + KEY_DISPLAY_SEC, normEmail(email), orderId, source, t, DEFAULT_MAX_ACTIVATIONS);
  await env.DB.batch([insert, ...statements.map((s) => s(id))]);
  return { id, key };
}

/** Remplace la clé d'une licence (procédure de récupération) : l'ancienne devient inutilisable, les appareils sont libérés. */
export async function rotateKey(env, licenseId) {
  const key = generateLicenseKey();
  const t = nowSec();
  const enc1 = await encryptText(env, key);
  await env.DB.batch([
    // key_acct : la copie du compte suit la nouvelle clé (ou disparaît si la licence n'a pas de compte).
    q(env, 'UPDATE licenses SET key_hash=?, key_hint=?, key_enc=?, key_enc_expires=?, key_acct=CASE WHEN user_id IS NOT NULL THEN ? ELSE NULL END WHERE id=?',
      await hashKey(env, key), key.slice(-4), enc1, t + KEY_DISPLAY_SEC, enc1, licenseId),
    q(env, 'DELETE FROM activations WHERE license_id=?', licenseId),
  ]);
  return key;
}

export async function findByKey(env, rawKey) {
  const key = normalizeKey(rawKey);
  if (!key) return null;
  return first(env, 'SELECT * FROM licenses WHERE key_hash = ?', await hashKey(env, key));
}

const publicProblem = new HttpError(404, 'invalid_key', 'Clé de licence inconnue.');

function validateMachine(machineId) {
  if (typeof machineId !== 'string' || !/^[0-9a-fA-F]{32,128}$/.test(machineId)) throw new HttpError(400, 'bad_machine', 'Identifiant d\'appareil invalide.');
}
function validateNonce(nonce) {
  if (typeof nonce !== 'string' || !/^[A-Za-z0-9_-]{16,64}$/.test(nonce)) throw new HttpError(400, 'bad_nonce', 'Requête invalide.');
}

async function buildToken(env, lic, machineHash, machineId, nonce, activationsCount) {
  const t = nowSec();
  const mid = (await sha256Hex(String(machineId).toLowerCase())).slice(0, 16); // l'application recalcule la même valeur : jeton lié à l'appareil
  const payload = JSON.stringify({
    v: 1, status: 'active', plan: 'premium', licenseId: lic.id, keyHint: lic.key_hint,
    email: maskEmail(lic.email), machine: machineHash.slice(0, 16), mid, nonce,
    issuedAt: t, validUntil: t + TOKEN_VALIDITY_SEC, purchasedAt: lic.created_at,
    activations: activationsCount, maxActivations: lic.max_activations, licensedMajor: 1,
  });
  return { token: toB64(enc.encode(payload)), signature: await signPayload(env, payload) };
}

/**
 * Active (allowNew=true) ou vérifie (allowNew=false) une licence pour un appareil.
 * La réponse est signée et contient le nonce du client : une ancienne réponse ne peut pas être rejouée.
 */
export async function activateOrVerify(env, { key, machineId, machineName, appVersion, nonce }, allowNew) {
  validateMachine(machineId); validateNonce(nonce);
  const lic = await findByKey(env, key);
  if (!lic) throw publicProblem;
  if (lic.status !== 'active') throw new HttpError(403, 'revoked', 'Cette licence a été désactivée (remboursement ou litige). Contactez le support.');
  const mh = await hashMachine(env, machineId);
  const t = nowSec();
  const existing = await first(env, 'SELECT id FROM activations WHERE license_id=? AND machine_hash=?', lic.id, mh);
  if (existing) {
    await run(env, 'UPDATE activations SET last_seen=?, app_version=?, machine_name=? WHERE id=?', t, String(appVersion || '').slice(0, 20), String(machineName || '').slice(0, 60), existing.id);
  } else {
    if (!allowNew) throw new HttpError(409, 'not_activated', 'Cet appareil n\'est pas activé pour cette licence.');
    const count = (await first(env, 'SELECT COUNT(*) AS n FROM activations WHERE license_id=?', lic.id)).n;
    if (count >= lic.max_activations)
      throw new HttpError(409, 'limit_reached', `Cette licence est déjà activée sur ${count} appareils. Libérez-en un depuis la page « Mes licences ».`);
    await run(env, 'INSERT INTO activations(id, license_id, machine_hash, machine_name, app_version, first_seen, last_seen) VALUES(?,?,?,?,?,?,?)',
      crypto.randomUUID(), lic.id, mh, String(machineName || '').slice(0, 60), String(appVersion || '').slice(0, 20), t, t);
  }
  const n = (await first(env, 'SELECT COUNT(*) AS n FROM activations WHERE license_id=?', lic.id)).n;
  return buildToken(env, lic, mh, machineId, nonce, n);
}

export async function deactivateMachine(env, { key, activationId, machineId }) {
  const lic = await findByKey(env, key);
  if (!lic) throw publicProblem;
  if (machineId) {
    validateMachine(machineId);
    await run(env, 'DELETE FROM activations WHERE license_id=? AND machine_hash=?', lic.id, await hashMachine(env, machineId));
  } else if (typeof activationId === 'string') {
    await run(env, 'DELETE FROM activations WHERE license_id=? AND id=?', lic.id, activationId);
  } else throw new HttpError(400, 'bad_request', 'Appareil non précisé.');
}

export async function describeLicense(env, rawKey) {
  const lic = await findByKey(env, rawKey);
  if (!lic) throw publicProblem;
  const acts = await all(env, 'SELECT id, machine_name, app_version, first_seen, last_seen FROM activations WHERE license_id=? ORDER BY first_seen', lic.id);
  return {
    status: lic.status, keyHint: lic.key_hint, email: maskEmail(lic.email), purchasedAt: lic.created_at,
    maxActivations: lic.max_activations, activations: acts.map((a) => ({
      id: a.id, name: a.machine_name || 'Appareil', appVersion: a.app_version, firstSeen: a.first_seen, lastSeen: a.last_seen })),
  };
}
