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

  // Carrousel des pages de l'application : onglets + rotation automatique (pause au survol).
  const ts = document.getElementById('dash');
  if (ts) {
    const tabs = [...ts.querySelectorAll('[role=tab]')], slides = [...ts.querySelectorAll('.slide')]; let cur = 0, timer = 0;
    const go = (i) => { cur = i; tabs.forEach((x, k) => x.classList.toggle('on', k === i)); slides.forEach((x, k) => x.classList.toggle('on', k === i)); };
    const auto = () => { clearInterval(timer); if (!reduce) timer = setInterval(() => go((cur + 1) % slides.length), 5200); };
    tabs.forEach((x, i) => x.addEventListener('click', () => { go(i); auto(); }));
    ts.addEventListener('pointerenter', () => clearInterval(timer)); ts.addEventListener('pointerleave', auto); auto();
  }

  document.querySelectorAll('[data-count]').forEach((el) => seen(el, () => count(el, Number(el.dataset.count), 1100)));

  // Estimations indicatives (PC Windows non optimisé) : fourchettes prudentes tirées de guides et tests tiers, PAS des mesures PULSAR.
  const GAMES = [
    { id: 'fortnite', name: 'Fortnite', tag: 'Battle royale', hue: 265, est: [5, 15], low: [10, 20], why: "Souvent limité par la carte graphique : le gain moyen est modeste, mais les saccades (1 % Low) reculent." },
    { id: 'valorant', name: 'Valorant', tag: 'FPS tactique', hue: 350, est: [5, 12], low: [10, 20], why: "Très dépendant du processeur : réduire les tâches de fond aide surtout la régularité." },
    { id: 'cs2', name: 'Counter-Strike 2', tag: 'FPS compétitif', hue: 35, est: [5, 15], low: [10, 20], why: "Jeu sensible au processeur et à la latence : plan d'alimentation et processus de fond comptent beaucoup." },
    { id: 'r6', name: 'Rainbow Six Siege', tag: 'FPS tactique', hue: 200, est: [5, 12], low: [10, 15], why: "Gains surtout sur la stabilité des images quand le PC est chargé en arrière-plan." },
    { id: 'warzone', name: 'Warzone', tag: 'Battle royale', hue: 140, est: [5, 15], low: [10, 20], why: "Jeu très lourd : fermer les applications de fond et régler l'alimentation limite les chutes de FPS." },
    { id: 'apex', name: 'Apex Legends', tag: 'Battle royale', hue: 10, est: [5, 15], low: [10, 20], why: "Moteur exigeant : fermer les applications de fond et régler l'alimentation limite les chutes d'images." },
    { id: 'lol', name: 'League of Legends', tag: 'MOBA', hue: 215, est: [3, 10], low: [8, 15], why: "Jeu léger : le gain en FPS est faible, mais la fluidité des combats et le temps de chargement s'améliorent." },
    { id: 'gta5', name: 'GTA V', tag: 'Monde ouvert', hue: 50, est: [5, 15], low: [10, 20], why: "Très sollicitant pour le processeur et le disque : un PC encombré y perd en régularité." },
    { id: 'minecraft', name: 'Minecraft', tag: 'Bac à sable', hue: 120, est: [5, 15], low: [10, 20], why: "Dépend surtout du processeur et de la mémoire : moins de tâches de fond, plus d'images stables." },
    { id: 'rocket', name: 'Rocket League', tag: 'Sport / voitures', hue: 190, est: [3, 10], low: [8, 15], why: "Jeu déjà bien optimisé : l'intérêt est la régularité et la faible latence." },
    { id: 'cod', name: 'Call of Duty', tag: 'FPS', hue: 25, est: [5, 15], low: [10, 20], why: "Jeu lourd : alimentation, tâches de fond et fichiers temporaires pèsent sur les FPS et les saccades." },
    { id: 'ow2', name: 'Overwatch 2', tag: 'FPS héros', hue: 30, est: [5, 12], low: [10, 15], why: "Gains modestes en moyenne, plus nets sur la stabilité pendant les grosses bagarres." },
    { id: 'roblox', name: 'Roblox', tag: 'Plateforme de jeux', hue: 0, est: [3, 10], low: [8, 15], why: "Dépend du processeur et de la mémoire : fermer les applications de fond aide surtout sur les PC modestes." },
    { id: 'cyberpunk', name: 'Cyberpunk 2077', tag: 'RPG', hue: 60, est: [3, 12], low: [8, 15], why: "Limité par la carte graphique : peu de gain en FPS moyen, mais moins de saccades et un PC plus stable." },
    { id: 'elden', name: 'Elden Ring', tag: 'Action RPG', hue: 40, est: [3, 10], low: [8, 15], why: "Jeu plafonné à 60 FPS : l'intérêt est d'éviter les saccades, pas d'augmenter le nombre d'images." },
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
        const bar = text('div', 'gain-bar est'); const fill = text('i', 'after'); fill.style.setProperty('--w', (g.est[1] / 25 * 100) + '%'); fill.style.setProperty('--s', (g.est[0] / 25 * 100) + '%'); bar.append(fill);
        const big = text('div', 'gain-pct big', '0'); const lowline = text('p', 'gp-low', '1 % Low (régularité) : +' + g.low[0] + ' à +' + g.low[1] + ' %');
        right.append(text('div', 'gp-est', 'ESTIMATION · PC NON OPTIMISÉ'), big, bar, lowline, text('p', 'muted small-print', g.why + " Estimation indicative tirée de guides et tests tiers, pas une mesure PULSAR. Un PC déjà propre gagne plutôt 3 à 5 %. Les résultats varient d'un PC à l'autre."));
        requestAnimationFrame(() => requestAnimationFrame(() => { fill.classList.add('go'); count(big, g.est[0], 700, ''); setTimeout(() => { big.textContent = '+' + g.est[0] + ' à +' + g.est[1] + ' %'; }, reduce ? 0 : 760); big.textContent = '+' + (reduce ? g.est[0] + ' à +' + g.est[1] : 0) + ' %'; }));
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
      c.addEventListener('click', () => { show(g); panel.scrollIntoView({ behavior: reduce ? 'auto' : 'smooth', block: 'nearest' }); }); grid.append(c);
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
