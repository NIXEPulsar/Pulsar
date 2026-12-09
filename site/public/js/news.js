// Page « Nouveautés » : lit /api/news et affiche les entrées (texte brut uniquement, jamais de HTML).
(() => {
  const list = document.getElementById('news-list'), more = document.getElementById('news-more');
  if (!list) return;
  const PAGE = 12; let items = [], shown = 0;
  const fmt = (s) => new Date(s * 1000).toLocaleDateString('fr-FR', { day: 'numeric', month: 'long', year: 'numeric' });
  function draw() {
    items.slice(shown, shown + PAGE).forEach((it) => {
      const card = document.createElement('article'); card.className = 'glass card news-item';
      const tag = document.createElement('span'); tag.className = 'pill ' + (it.type === 'update' ? 'active' : ''); tag.textContent = it.type === 'update' ? 'Mise à jour' : 'Annonce';
      const date = document.createElement('span'); date.className = 'muted small-print'; date.textContent = ' ' + fmt(it.at);
      const h = document.createElement('h3'); h.textContent = it.title;
      card.append(tag, date, h);
      if (it.body) { const p = document.createElement('p'); p.style.whiteSpace = 'pre-line'; p.textContent = it.body; card.append(p); }
      list.append(card);
    });
    shown = Math.min(items.length, shown + PAGE); more.hidden = shown >= items.length;
  }
  fetch('/api/news').then((r) => r.json()).then((d) => {
    items = Array.isArray(d.items) ? d.items : []; list.replaceChildren();
    if (!items.length) { const p = document.createElement('p'); p.className = 'muted'; p.textContent = "Rien à afficher pour l'instant."; list.append(p); return; }
    draw();
  }).catch(() => { list.replaceChildren(); const p = document.createElement('p'); p.className = 'muted'; p.textContent = 'Impossible de charger les nouveautés pour le moment.'; list.append(p); });
  more.addEventListener('click', draw);
})();
