// Page « Avis » : liste des avis validés + formulaire (compte connecté requis). Texte brut uniquement, jamais de HTML.
(() => {
  const list = document.getElementById('rv-list'); if (!list) return;
  const $ = (id) => document.getElementById(id);
  let rating = 0;
  const starsText = (n) => '★'.repeat(n) + '☆'.repeat(5 - n);
  const msg = (cls, text) => { const m = $('rv-msg'); m.className = 'msg ' + cls; m.textContent = text; };

  const box = $('rv-stars');
  for (let i = 1; i <= 5; i++) {
    const b = document.createElement('button'); b.type = 'button'; b.className = 'star'; b.textContent = '★'; b.setAttribute('role', 'radio'); b.setAttribute('aria-label', i + ' sur 5');
    b.addEventListener('click', () => paint(i)); box.append(b);
  }
  function paint(n) { rating = n; [...box.children].forEach((b, i) => { b.classList.toggle('on', i < n); b.setAttribute('aria-checked', String(i + 1 === n)); }); }

  function load() {
    fetch('/api/reviews', { credentials: 'same-origin' }).then((r) => r.json()).then((d) => {
      list.replaceChildren();
      const s = $('rv-summary');
      if (d.count) { s.hidden = false; s.textContent = d.average.toFixed(1).replace('.', ',') + ' / 5 · ' + d.count + ' avis'; }
      if (d.mine) {
        const a = document.createElement('article'); a.className = 'glass card rv-card mine';
        const badge = document.createElement('span'); badge.className = 'pill'; badge.textContent = d.mine.status === 'approved' ? 'Votre avis · publié' : d.mine.status === 'hidden' ? 'Votre avis · non publié' : 'Votre avis · en attente de validation';
        const st = document.createElement('div'); st.className = 'rv-stars'; st.textContent = starsText(d.mine.rating);
        const p = document.createElement('p'); p.textContent = d.mine.body;
        a.append(badge, st, p); list.append(a);
      }
      if (!d.reviews.length && !d.mine) { const p = document.createElement('p'); p.className = 'muted'; p.textContent = "Pas encore d'avis publié. Soyez le premier à donner le vôtre."; list.append(p); }
      d.reviews.forEach((r) => {
        const a = document.createElement('article'); a.className = 'glass card rv-card';
        const st = document.createElement('div'); st.className = 'rv-stars'; st.textContent = starsText(r.rating); st.setAttribute('aria-label', r.rating + ' sur 5');
        const p = document.createElement('p'); p.textContent = r.body;
        const who = document.createElement('div'); who.className = 'muted small-print'; who.textContent = r.author + ' · ' + new Date(r.at * 1000).toLocaleDateString('fr-FR', { month: 'long', year: 'numeric' });
        a.append(st, p, who); list.append(a);
      });
      $('rv-login').hidden = d.loggedIn; $('rv-fields').hidden = !d.loggedIn;
      if (d.mine) { paint(d.mine.rating); $('rv-body').value = d.mine.body; if (d.mine.status === 'pending') msg('ok', 'Votre avis est en attente de relecture.'); }
    }).catch(() => { list.replaceChildren(); const p = document.createElement('p'); p.className = 'muted'; p.textContent = 'Impossible de charger les avis pour le moment.'; list.append(p); });
  }
  $('rv-form').addEventListener('submit', async (e) => {
    e.preventDefault();
    if (!rating) return msg('err', 'Choisissez une note.');
    try {
      const r = await fetch('/api/reviews', { method: 'POST', credentials: 'same-origin', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ rating, body: $('rv-body').value }) });
      const d = await r.json(); if (!r.ok) throw new Error(d.message || 'Erreur');
      msg('ok', 'Merci ! Votre avis sera publié après relecture.');
    } catch (er) { msg('err', er.message); }
  });
  load();
})();
