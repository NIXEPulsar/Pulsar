// Récupération : un lien à usage unique est envoyé à l'e-mail d'achat. Réponse identique que l'adresse existe ou non.
import { handle, json, readJson, clientIp, normEmail, isEmail, nowSec, toB64Url, HttpError } from '../../_lib/util.js';
import { rateLimit, all, run } from '../../_lib/db.js';
import { hashToken } from '../../_lib/crypto.js';
import { sendMail, recoverMail } from '../../_lib/mail.js';

export const onRequestPost = handle(async ({ request, env }) => {
  const ip = clientIp(request);
  await rateLimit(env, 'rec:' + ip, 5, 3600);
  const b = await readJson(request);
  const email = normEmail(b.email);
  if (!isEmail(email)) throw new HttpError(400, 'bad_email', 'Adresse e-mail invalide.');
  await rateLimit(env, 'rec-mail:' + email, 3, 3600);
  const licenses = await all(env, "SELECT id FROM licenses WHERE email = ? AND status = 'active'", email);
  for (const lic of licenses) {
    const token = toB64Url(crypto.getRandomValues(new Uint8Array(32)));
    await run(env, 'INSERT INTO recover_tokens(token_hash, license_id, expires) VALUES(?,?,?)', await hashToken(env, token), lic.id, nowSec() + 1800);
    const link = String(env.SITE_URL || '').replace(/\/$/, '') + '/licence?recuperer=' + token;
    await sendMail(env, { to: email, ...recoverMail(env, link) });
  }
  return json({ ok: true, message: 'Si une licence existe pour cette adresse, un e-mail vient d\'être envoyé.' });
});
