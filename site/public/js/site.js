// Comportements communs : menu mobile, apparition au défilement, bandeau d'information, achat.
(() => {
  const burger = document.querySelector('.burger'), links = document.querySelector('.links');
  if (burger) burger.addEventListener('click', () => { const o = links.classList.toggle('open'); burger.setAttribute('aria-expanded', o); });

  const els = document.querySelectorAll('.rv');
  if ('IntersectionObserver' in window) {
    const io = new IntersectionObserver((es) => es.forEach((e) => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { threshold: .12 });
    els.forEach((el) => io.observe(el));
  } else els.forEach((el) => el.classList.add('in'));

  // Bandeau d'information géré depuis l'administration (aucun contenu par défaut).
  const notice = document.getElementById('notice');
  if (notice) fetch('/api/release').then((r) => r.ok ? r.json() : null).then((d) => {
    const t = d && d.settings && d.settings.site_notice;
    if (t) { notice.textContent = t; notice.classList.add('show'); }
  }).catch(() => {});

  // Mesure d'audience sans cookie ni identifiant : une page vue anonyme. Non envoyée si le navigateur demande de ne pas être suivi.
  try {
    if (navigator.doNotTrack !== '1' && !/^(localhost|127\.)/.test(location.hostname))
      fetch('/api/hit', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ path: location.pathname }), keepalive: true }).catch(() => {});
  } catch { /* ignoré */ }

  // Lien « Connexion » du menu : devient « Mon compte » quand on est connecté.
  const navAcc = document.getElementById('nav-account');
  if (navAcc) fetch('/api/account/me').then((r) => r.ok ? r.json() : null).then((d) => {
    if (d && d.user) { navAcc.textContent = 'Mon compte'; navAcc.href = '/compte'; }
  }).catch(() => {});

  // Page d'achat : le bouton annonce s'il faut d'abord se connecter.
  const who = document.getElementById('buy-who');
  if (who) fetch('/api/account/me').then((r) => r.ok ? r.json() : null).then((d) => {
    const btn = document.querySelector('[data-buy]');
    if (d && d.user) {
      who.textContent = 'Connecté : ' + d.user.email + '. La licence sera ajoutée à ce compte dès le paiement.';
      if (btn) btn.textContent = 'Acheter PULSAR PREMIUM';
    }
  }).catch(() => {});

  // Boutons d'achat : la session de paiement est créée par le serveur, jamais dans le navigateur.
  document.querySelectorAll('[data-buy]').forEach((btn) => btn.addEventListener('click', async (ev) => {
    ev.preventDefault();
    const out = document.getElementById('buy-msg');
    const label = btn.textContent; btn.disabled = true; btn.textContent = 'Redirection vers le paiement…';
    try {
      const res = await fetch('/api/checkout', { method: 'POST', headers: { 'content-type': 'application/json' }, body: '{}' });
      const data = await res.json().catch(() => ({}));
      if (res.ok && data.url) { location.href = data.url; return; }
      if (res.status === 401) { location.href = '/connexion?next=achat'; return; }
      throw new Error(data.message || 'Le paiement est momentanément indisponible.');
    } catch (e) {
      if (out) { out.textContent = e.message; out.className = 'msg err show'; }
      else alert(e.message);
      btn.disabled = false; btn.textContent = label;
    }
  }));
})();
