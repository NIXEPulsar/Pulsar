import { handle, json, readJson, clientIp } from '../../_lib/util.js';
import { rateLimit } from '../../_lib/db.js';
import { deactivateMachine } from '../../_lib/license.js';

export const onRequestPost = handle(async ({ request, env }) => {
  await rateLimit(env, 'deact:' + clientIp(request), 20, 600);
  await deactivateMachine(env, await readJson(request));
  return json({ ok: true });
});
