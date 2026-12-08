import { json } from '../_lib/util.js';
import { publicKeyB64 } from '../_lib/crypto.js';
export const onRequestGet = async ({ env }) => {
  let publicKey = null;
  try { publicKey = await publicKeyB64(env); } catch { /* clé absente ou invalide */ }
  return json({ ok: true, publicKey });
};
