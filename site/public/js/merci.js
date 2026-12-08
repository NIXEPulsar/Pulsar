// Page Merci : récupère la licence une fois le paiement confirmé par Stripe (webhook côté serveur).
(() => {
  const id = new URLSearchParams(location.search).get('session_id');
  const state = document.getElementById('state'), box = document.getElementById('keybox'), keyEl = document.getElementById('key');
  const show = (cls, text) => { state.className = 'msg show ' + cls; state.textContent = text; };
  if (!id) { show('err', 'Référence de commande absente. Si vous avez payé, votre licence vous a été envoyée par e-mail.'); return; }
  let tries = 0;
  const poll = async () => {
    tries++;
    try {
      const d = await (await fetch('/api/order?session_id=' + encodeURIComponent(id))).json();
      if (d.status === 'ready') { state.className = 'msg'; keyEl.textContent = d.licenseKey; box.hidden = false; return; }
      if (d.status === 'expired') { show('err', 'Pour votre sécurité, la clé n\'est plus affichée ici (24 h). Elle est dans votre e-mail ; sinon utilisez la récupération sur la page « Mes licences ».'); return; }
      if (d.status === 'revoked') { show('err', 'Cette commande a été remboursée ou contestée : la licence est désactivée.'); return; }
      if (d.error) throw new Error(d.message);
    } catch (e) { show('err', e.message || 'Erreur de connexion.'); return; }
    if (tries < 30) { show('wait', 'Confirmation du paiement en cours…'); setTimeout(poll, 2000); }
    else show('err', 'La confirmation prend plus de temps que prévu. Vous recevrez votre licence par e-mail dès que le paiement est validé ; sinon contactez le support avec votre reçu.');
  };
  poll();
  document.getElementById('copy').addEventListener('click', async (e) => {
    try { await navigator.clipboard.writeText(keyEl.textContent); e.target.textContent = 'Copiée ✓'; } catch { /* sélection manuelle possible */ }
  });
})();
