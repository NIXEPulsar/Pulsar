// Génère tous les secrets de PULSAR. À lancer UNE fois : node scripts/gen-keys.mjs
// Les valeurs « SECRET » se règlent dans Cloudflare (jamais dans le dépôt). La clé « PUBLIQUE » va dans l'application.
import { webcrypto as crypto } from 'node:crypto';
const b64 = (u8) => Buffer.from(u8).toString('base64');
const pair = await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, true, ['sign', 'verify']);
const priv = b64(new Uint8Array(await crypto.subtle.exportKey('pkcs8', pair.privateKey)));
const pub = b64(new Uint8Array(await crypto.subtle.exportKey('spki', pair.publicKey)));
const rnd = (n) => b64(crypto.getRandomValues(new Uint8Array(n)));
const hex = (n) => Buffer.from(crypto.getRandomValues(new Uint8Array(n))).toString('hex');
console.log('=== SECRETS (à enregistrer dans Cloudflare, à ne jamais publier) ===');
console.log('LICENSE_SIGNING_KEY=' + priv);
console.log('LICENSE_PEPPER=' + hex(32));
console.log('LICENSE_ENC_KEY=' + rnd(32));
console.log('ADMIN_TOKEN=' + hex(24));
console.log('\n=== CLÉ PUBLIQUE (non secrète : variable GitHub PULSAR_LICENSE_PUBKEY) ===');
console.log(pub);
