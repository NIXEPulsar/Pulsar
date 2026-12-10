// Accueil : gains de FPS animés (données réelles de /data/fps-gains.json, section masquée si vide) + avis validés.
(() => {
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const text = (tag, cls, s) => { const e = document.createElement(tag); if (cls) e.className = cls; e.textContent = s; return e; };
  const seen = (el, fn) => { if (reduce || !('IntersectionObserver' in window)) return fn(); const o = new IntersectionObserver((es) => { if (es.some((x) => x.isIntersecting)) { o.disconnect(); fn(); } }, { threshold: 0.35 }); o.observe(el); };
  const count = (el, to, ms = 1200, suffix = '') => {
    if (reduce) { el.textContent = to + suffix; return; }
    const t0 = performance.now();
    const step = (t) => { const k = Math.min(1, (t - t0) / ms), e = 1 - Math.pow(1 - k, 3); el.textContent = Math.round(to * e) + suffix; if (k < 1) requestAnimationFrame(step); };
    requestAnimationFrame(step);
  };

  const gains = document.getElementById('gains');
  if (gains) fetch('/data/fps-gains.json').then((r) => r.ok ? r.json() : []).then((rows) => {
    rows = (Array.isArray(rows) ? rows : []).filter((r) => r && r.game && r.before > 0 && r.after > 0);
    if (!rows.length) return;
    const grid = document.getElementById('gains-grid'); const max = Math.max(...rows.map((r) => Math.max(r.before, r.after)));
    rows.forEach((r) => {
      const pct = Math.round((r.after / r.before - 1) * 100);
      const card = text('article', 'glass gain-card');
      const head = text('div', 'gain-head'); head.append(text('h3', '', r.game), text('span', 'gain-pct' + (pct < 0 ? ' neg' : ''), (pct > 0 ? '+' : '') + pct + ' %'));
      const mk = (label, v, cls) => { const row = text('div', 'gain-row'); const bar = text('div', 'gain-bar'); const fill = text('i', cls); fill.style.setProperty('--w', (v / max * 100).toFixed(1) + '%'); bar.append(fill); const num = text('b', '', '0'); row.append(text('span', '', label), bar, num); return { row, num, fill }; };
      const a = mk('Avant', r.before, 'before'), b = mk('Après', r.after, 'after');
      card.append(head, a.row, b.row, text('p', 'muted small-print', (r.config || '') + (r.note ? ' · ' + r.note : '')));
      grid.append(card);
      seen(card, () => { a.fill.classList.add('go'); b.fill.classList.add('go'); count(a.num, r.before, 1000, ' FPS'); count(b.num, r.after, 1400, ' FPS'); });
    });
    gains.hidden = false;
  }).catch(() => {});

  const strip = document.getElementById('home-reviews');
  if (strip) fetch('/api/reviews').then((r) => r.json()).then((d) => {
    if (!d.reviews || !d.reviews.length) return;
    const grid = document.getElementById('home-reviews-grid');
    d.reviews.slice(0, 3).forEach((r) => {
      const a = text('article', 'glass card rv-card'); a.append(text('div', 'rv-stars', '★'.repeat(r.rating) + '☆'.repeat(5 - r.rating)), text('p', '', r.body), text('div', 'muted small-print', r.author)); grid.append(a);
    });
    strip.hidden = false;
  }).catch(() => {});
})();
