// Page Télécharger : affiche la vraie version publiée (jamais de valeur inventée).
(() => {
  const box = document.getElementById('release'), btns = document.querySelectorAll('[data-download]');
  const fmt = (b) => b >= 1048576 ? (b / 1048576).toFixed(1).replace('.', ',') + ' Mo' : Math.round(b / 1024) + ' Ko';
  const set = (id, v) => { const e = document.getElementById(id); if (e) e.textContent = v; };
  fetch('/api/release').then((r) => r.json()).then((d) => {
    const r = d.release;
    if (!r) {
      btns.forEach((b) => b.classList.add('disabled'));
      if (box) { box.className = 'note'; box.textContent = 'Aucune version n\'est publiée pour le moment. Le téléchargement sera disponible dès la première publication.'; }
      return;
    }
    set('rel-version', r.version || 'dernière version');
    set('rel-size', r.size_bytes ? fmt(r.size_bytes) : 'non renseignée');
    set('rel-date', r.published_at ? new Date(r.published_at * 1000).toLocaleDateString('fr-FR', { day: 'numeric', month: 'long', year: 'numeric' }) : 'non renseignée');
    set('rel-sha', r.sha256 || 'non renseignée');
    set('rel-notes', r.notes || '');
    btns.forEach((b) => { b.textContent = r.version ? b.dataset.label.replace('{v}', r.version) : b.dataset.label.replace(' (v{v})', ''); });
  }).catch(() => { if (box) { box.className = 'note'; box.textContent = 'Impossible de récupérer la version disponible. Réessayez dans un instant.'; } });
})();
