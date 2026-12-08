// Confirmation du lien reçu par e-mail : génère une nouvelle clé (l'ancienne est invalidée).
import { handle, json, readJson, clientIp, nowSec, HttpError } from '../../../_lib/util.js';
import { rateLimit, first, run, audit } from '../../../_lib/db.js';
import { hashToken } from '../../../_lib/crypto.js';
import { rotateKey } from '../../../_lib/license.js';

export const onRequestPost = handle(async ({ request, env }) => {
  await rateLimit(env, 'recc:' + clientIp(request), 10, 600);
  const b = await readJson(request);
  if (typeof b.token !== 'string' || !/^[A-Za-z0-9_-]{30,80}$/.test(b.token)) throw new HttpError(400, 'bad_token', 'Lien invalide.');
  const hash = await hashToken(env, b.token);
  const row = await first(env, 'SELECT license_id, expires, used FROM recover_tokens WHERE token_hash = ?', hash);
  if (!row || row.used || row.expires < nowSec()) throw new HttpError(410, 'expired_token', 'Ce lien a expiré ou a déjà été utilisé. Refaites une demande.');
  await run(env, 'UPDATE recover_tokens SET used = 1 WHERE token_hash = ?', hash);
  const lic = await first(env, 'SELECT status FROM licenses WHERE id = ?', row.license_id);
  if (!lic || lic.status !== 'active') throw new HttpError(403, 'revoked', 'Licence désactivée.');
  const key = await rotateKey(env, row.license_id);
  await audit(env, 'customer', 'license_recovered', row.license_id);
  return json({ licenseKey: key });
});
