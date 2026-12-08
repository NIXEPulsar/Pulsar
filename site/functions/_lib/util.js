// Utilitaires communs : réponses JSON, erreurs, encodages, comparaison à temps constant.
export class HttpError extends Error {
  constructor(status, code, message) { super(message || code); this.status = status; this.code = code; }
}

export function json(data, status = 200, headers = {}) {
  return new Response(JSON.stringify(data), {
    status,
    headers: { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store', ...headers },
  });
}

/** Enveloppe une route : transforme les HttpError en JSON propre, masque toute autre erreur. */
export const handle = (fn) => async (ctx) => {
  try { return await fn(ctx); }
  catch (e) {
    if (e instanceof HttpError) return json({ error: e.code, message: e.message }, e.status);
    console.error('Erreur serveur :', e && e.stack || e);
    return json({ error: 'server_error', message: 'Erreur interne. Réessayez dans un instant.' }, 500);
  }
};

export async function readJson(request, max = 8192) {
  const type = request.headers.get('content-type') || '';
  if (!type.includes('application/json')) throw new HttpError(415, 'bad_content_type', 'Corps JSON attendu.');
  const text = await request.text();
  if (text.length > max) throw new HttpError(413, 'too_large', 'Requête trop volumineuse.');
  try { const v = JSON.parse(text); if (v && typeof v === 'object') return v; } catch { /* ci-dessous */ }
  throw new HttpError(400, 'bad_json', 'JSON invalide.');
}

export const enc = new TextEncoder();
export const dec = new TextDecoder();

export function toB64(bytes) {
  let s = '';
  const b = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
  for (let i = 0; i < b.length; i++) s += String.fromCharCode(b[i]);
  return btoa(s);
}
export function fromB64(str) {
  const bin = atob(str);
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
}
export const toB64Url = (bytes) => toB64(bytes).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
export const fromB64Url = (s) => fromB64(s.replace(/-/g, '+').replace(/_/g, '/') + '==='.slice((s.length + 3) % 4));

export const toHex = (bytes) => [...new Uint8Array(bytes)].map((x) => x.toString(16).padStart(2, '0')).join('');

/** Comparaison de chaînes à temps constant (évite de révéler la longueur du préfixe commun). */
export function safeEqual(a, b) {
  const x = enc.encode(String(a)), y = enc.encode(String(b));
  let diff = x.length ^ y.length;
  const n = Math.max(x.length, y.length);
  for (let i = 0; i < n; i++) diff |= (x[i] || 0) ^ (y[i] || 0);
  return diff === 0;
}

export const nowSec = () => Math.floor(Date.now() / 1000);
export const normEmail = (e) => String(e || '').trim().toLowerCase();
export const isEmail = (e) => typeof e === 'string' && e.length <= 254 && /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/.test(e);
export const clientIp = (request) => request.headers.get('cf-connecting-ip') || request.headers.get('x-forwarded-for') || 'local';
export const newId = () => crypto.randomUUID();

export function maskEmail(email) {
  const [u, d] = String(email).split('@');
  if (!d) return '***';
  return (u.length <= 2 ? u[0] + '*' : u.slice(0, 2) + '***') + '@' + d;
}

export function requireEnv(env, ...names) {
  for (const n of names) if (!env[n]) throw new HttpError(503, 'not_configured', 'Service non configuré (' + n + ').');
}
