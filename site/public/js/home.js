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

  document.querySelectorAll('[data-count]').forEach((el) => seen(el, () => count(el, Number(el.dataset.count), 1100)));

  const GAMES = [
    { id: 'fortnite', name: 'Fortnite', tag: 'Battle royale', hue: 265 },
    { id: 'valorant', name: 'Valorant', tag: 'FPS tactique', hue: 350 },
    { id: 'cs2', name: 'Counter-Strike 2', tag: 'FPS compétitif', hue: 35 },
    { id: 'r6', name: 'Rainbow Six Siege', tag: 'FPS tactique', hue: 200 },
    { id: 'warzone', name: 'Warzone', tag: 'Battle royale', hue: 140 },
  ];
  const grid = document.getElementById('game-grid'), panel = document.getElementById('game-panel');
  if (grid && panel) {
    let rows = [];
    const show = (g) => {
      [...grid.children].forEach((c) => { const on = c.dataset.id === g.id; c.classList.toggle('on', on); c.setAttribute('aria-selected', String(on)); });
      panel.replaceChildren();
      const r = rows.find((x) => x.id === g.id && x.before > 0 && x.after > 0);
      const left = text('div', 'gp-text'); left.append(text('h3', '', g.name), text('p', 'muted', "PULSAR détecte le jeu, prépare Windows à son lancement (avec confirmation), affiche l'overlay FPS et le 1 % Low, et garde chaque réglage réversible."));
      const right = text('div', 'gp-gain');
      if (r) {
        const pct = Math.round((r.after / r.before - 1) * 100), max = Math.max(r.before, r.after);
        const big = text('div', 'gain-pct big' + (pct < 0 ? ' neg' : ''), (pct > 0 ? '+' : '') + pct + ' %');
        const mk = (label, v, cls) => { const row = text('div', 'gain-row'); const bar = text('div', 'gain-bar'); const fill = text('i', cls); fill.style.setProperty('--w', (v / max * 100).toFixed(1) + '%'); bar.append(fill); const num = text('b', '', '0'); row.append(text('span', '', label), bar, num); return { row, num, fill }; };
        const a = mk('Avant', r.before, 'before'), b = mk('Après', r.after, 'after');
        right.append(big, a.row, b.row, text('p', 'muted small-print', (r.config || '') + (r.note ? ' · ' + r.note : '')));
        requestAnimationFrame(() => requestAnimationFrame(() => { a.fill.classList.add('go'); b.fill.classList.add('go'); count(a.num, r.before, 900, ' FPS'); count(b.num, r.after, 1300, ' FPS'); }));
      } else {
        right.append(text('div', 'gp-none', 'Mesure à venir'), text('p', 'muted small-print', "Nous ne publions un gain que s'il a été mesuré sur un vrai PC. Mesurez le vôtre avec le benchmark avant/après de PULSAR."));
      }
      panel.append(left, right);
    };
    GAMES.forEach((g) => {
      const c = text('button', 'game-card'); c.type = 'button'; c.dataset.id = g.id; c.setAttribute('role', 'tab');
      c.style.setProperty('--h', String(g.hue));
      const art = text('span', 'game-art', g.name[0]), shine = text('span', 'game-shine');
      c.append(art, shine, text('b', '', g.name), text('small', '', g.tag));
      const img = new Image(); img.onload = () => { c.style.setProperty('--img', 'url(/img/games/' + g.id + '.jpg)'); c.classList.add('has-img'); }; img.src = '/img/games/' + g.id + '.jpg';
      if (!reduce) {
        c.addEventListener('pointermove', (e) => { const r = c.getBoundingClientRect(), x = (e.clientX - r.left) / r.width - .5, y = (e.clientY - r.top) / r.height - .5; c.style.setProperty('--rx', (-y * 16).toFixed(2) + 'deg'); c.style.setProperty('--ry', (x * 18).toFixed(2) + 'deg'); c.style.setProperty('--gx', ((x + .5) * 100).toFixed(1) + '%'); c.style.setProperty('--gy', ((y + .5) * 100).toFixed(1) + '%'); });
        c.addEventListener('pointerleave', () => { c.style.setProperty('--rx', '0deg'); c.style.setProperty('--ry', '0deg'); });
      }
      c.addEventListener('click', () => show(g)); grid.append(c);
    });
    show(GAMES[0]);
    fetch('/data/fps-gains.json').then((r) => r.ok ? r.json() : []).then((d) => { rows = Array.isArray(d) ? d : []; const on = grid.querySelector('.on'); if (on) show(GAMES.find((g) => g.id === on.dataset.id)); }).catch(() => {});
  }

  const strip = document.getElementById('home-reviews');
  if (strip) fetch('/api/reviews').then((r) => r.json()).then((d) => {
    if (!d.reviews || !d.reviews.length) return;
    const grid = document.getElementById('home-reviews-grid');
    d.reviews.slice(0, 3).forEach((r) => {
      const a = text('article', 'glass card rv-card'); a.append(text('div', 'rv-stars', '★'.repeat(r.rating) + '☆'.repeat(5 - r.rating)), text('p', '', r.body), text('div', 'muted small-print', r.author)); grid.append(a);
    });
  }).catch(() => {});
})();
