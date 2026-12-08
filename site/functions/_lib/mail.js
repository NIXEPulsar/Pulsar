// Envoi de courriels via Resend (https://resend.com). Sans clé configurée, rien n'est envoyé (et le dit).
export async function sendMail(env, { to, subject, text, html }) {
  if (!env.RESEND_API_KEY || !env.MAIL_FROM) { console.warn('Courriel non envoyé : RESEND_API_KEY / MAIL_FROM absents.'); return false; }
  try {
    const res = await fetch('https://api.resend.com/emails', {
      method: 'POST',
      headers: { authorization: 'Bearer ' + env.RESEND_API_KEY, 'content-type': 'application/json' },
      body: JSON.stringify({ from: env.MAIL_FROM, to: [to], subject, text, html }),
    });
    if (!res.ok) console.error('Resend a refusé le courriel :', res.status);
    return res.ok;
  } catch (e) { console.error('Courriel : échec réseau', e && e.message); return false; }
}

const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

export function licenseMail(env, key) {
  const site = String(env.SITE_URL || '').replace(/\/$/, '');
  const text = `Merci pour votre achat de PULSAR Premium.\n\nVotre clé de licence :\n${key}\n\nActivation : ouvrez PULSAR, page « Boutique et licence », collez la clé puis cliquez sur « Activer ».\nTéléchargement : ${site}/telecharger\nGestion de vos appareils : ${site}/licence\n\nConservez ce message. Si vous perdez votre clé : ${site}/licence (récupération par courriel).\n`;
  const html = `<div style="font-family:Segoe UI,Arial,sans-serif;background:#05080d;color:#e6f3f7;padding:28px"><h2 style="color:#00e5ff;margin:0 0 12px">PULSAR Premium</h2><p>Merci pour votre achat. Voici votre clé de licence :</p><p style="font-size:20px;letter-spacing:1px;background:#0b1620;border:1px solid #14586a;border-radius:10px;padding:14px;color:#00e5ff;font-family:Consolas,monospace">${esc(key)}</p><p>Dans PULSAR, ouvrez <b>Boutique et licence</b>, collez la clé, puis cliquez sur <b>Activer</b>.</p><p><a style="color:#00e5ff" href="${site}/telecharger">Télécharger PULSAR</a> · <a style="color:#00e5ff" href="${site}/licence">Gérer mes appareils</a></p><p style="color:#8aa3ad;font-size:12px">Conservez ce message. En cas de perte, la clé peut être récupérée depuis la page Mes licences.</p></div>`;
  return { subject: 'Votre licence PULSAR Premium', text, html };
}

export function recoverMail(env, link) {
  const text = `Vous avez demandé la récupération de votre licence PULSAR.\n\nCliquez sur ce lien (valable 30 minutes) pour générer une nouvelle clé. L'ancienne clé sera désactivée :\n${link}\n\nSi vous n'êtes pas à l'origine de cette demande, ignorez ce message : rien ne sera modifié.\n`;
  const html = `<div style="font-family:Segoe UI,Arial,sans-serif;background:#05080d;color:#e6f3f7;padding:28px"><h2 style="color:#00e5ff">Récupération de licence</h2><p>Cliquez sur le lien ci-dessous (valable 30 minutes) pour générer une nouvelle clé. L'ancienne clé sera désactivée.</p><p><a style="color:#00e5ff" href="${esc(link)}">Récupérer ma licence</a></p><p style="color:#8aa3ad;font-size:12px">Si vous n'êtes pas à l'origine de cette demande, ignorez ce message : rien ne sera modifié.</p></div>`;
  return { subject: 'Récupération de votre licence PULSAR', text, html };
}
