// Page « Merci » : retrouve la licence d'une commande (la clé n'est affichable que 24 h).
import { handle, json, clientIp, nowSec, HttpError } from '../_lib/util.js';
import { rateLimit, first } from '../_lib/db.js';
import { decryptText } from '../_lib/crypto.js';

export const onRequestGet = handle(async ({ request, env }) => {
  await rateLimit(env, 'order:' + clientIp(request), 60, 600);
  const id = new URL(request.url).searchParams.get('session_id') || '';
  if (!/^cs_[A-Za-z0-9_]{10,200}$/.test(id)) throw new HttpError(400, 'bad_session', 'Référence de commande invalide.');
  const row = await first(env, 'SELECT l.key_enc, l.key_enc_expires, l.status FROM orders o JOIN licenses l ON l.id = o.license_id WHERE o.id = ?', id);
  if (!row) return json({ status: 'pending' });
  if (row.status !== 'active') return json({ status: 'revoked' });
  if (!row.key_enc || row.key_enc_expires < nowSec()) return json({ status: 'expired' });
  return json({ status: 'ready', licenseKey: await decryptText(env, row.key_enc) });
});
