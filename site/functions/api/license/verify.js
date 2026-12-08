import { handle, json, readJson, clientIp } from '../../_lib/util.js';
import { rateLimit } from '../../_lib/db.js';
import { activateOrVerify } from '../../_lib/license.js';

export const onRequestPost = handle(async ({ request, env }) => {
  await rateLimit(env, 'ver:' + clientIp(request), 60, 600);
  const b = await readJson(request);
  return json(await activateOrVerify(env, b, false));
});
