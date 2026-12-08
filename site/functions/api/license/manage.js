// Page « Mes licences » : liste des appareils d'une licence (la clé fait office d'identifiant).
import { handle, json, readJson, clientIp } from '../../_lib/util.js';
import { rateLimit } from '../../_lib/db.js';
import { describeLicense } from '../../_lib/license.js';

export const onRequestPost = handle(async ({ request, env }) => {
  await rateLimit(env, 'manage:' + clientIp(request), 20, 600);
  const b = await readJson(request);
  return json(await describeLicense(env, b.key));
});
