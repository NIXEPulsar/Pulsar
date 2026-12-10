// Effets visuels (aucune donnée, aucune dépendance) : particules, courbe animée, inclinaison 3D, lueur qui suit le curseur, barre de défilement.
(() => {
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const root = document.documentElement;

  // Barre de progression de lecture + ombre du menu.
  const bar = document.createElement('div'); bar.className = 'progress'; document.body.append(bar);
  const nav = document.querySelector('.nav');
  const onScroll = () => {
    const h = root.scrollHeight - innerHeight;
    bar.style.setProperty('--p', h > 0 ? (scrollY / h).toFixed(4) : '0');
    if (nav) nav.classList.toggle('scrolled', scrollY > 12);
  };
  addEventListener('scroll', onScroll, { passive: true }); onScroll();

  // Apparition en cascade : chaque enfant d'une grille arrive avec un petit retard.
  document.querySelectorAll('.features,.plans,.stats,.rv-grid,.game-grid').forEach((g) => [...g.children].forEach((c, i) => c.style.setProperty('--d', (i * 70) + 'ms')));

  // Apparition au défilement sur TOUTES les pages (sauf l'administration) : titres, textes, cartes, questions.
  if (!reduce && !/^\/admin/.test(location.pathname) && 'IntersectionObserver' in window) {
    const targets = document.querySelectorAll('.page .narrow > *, .page .wrap > *, .page .glass, .page details, .page table, footer .fcols > div');
    const io = new IntersectionObserver((es) => es.forEach((e) => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { threshold: .08 });
    targets.forEach((el, i) => {
      if (el.classList.contains('rv') || el.closest('.rv') || el.hidden) return;
      el.classList.add('rv'); el.style.setProperty('--d', Math.min(i % 6, 5) * 60 + 'ms'); io.observe(el);
    });
  }

  if (reduce) return;

  // Lueur qui suit le curseur sur les cartes.
  document.addEventListener('pointermove', (e) => {
    const c = e.target.closest && e.target.closest('.glass'); if (!c) return;
    const r = c.getBoundingClientRect();
    c.style.setProperty('--mx', (e.clientX - r.left) + 'px'); c.style.setProperty('--my', (e.clientY - r.top) + 'px');
  }, { passive: true });

  // Inclinaison 3D de la capture d'écran.
  const shot = document.querySelector('.hero .shot');
  if (shot) shot.style.transition = 'transform .25s ease-out';
  if (shot) {
    shot.addEventListener('pointermove', (e) => {
      const r = shot.getBoundingClientRect(), x = (e.clientX - r.left) / r.width - .5, y = (e.clientY - r.top) / r.height - .5;
      shot.style.transform = `perspective(1600px) rotateX(${(-y * 7).toFixed(2)}deg) rotateY(${(x * 9).toFixed(2)}deg) scale(1.012)`;
    });
    shot.addEventListener('pointerleave', () => { shot.style.transform = ''; });
  }

  // Particules reliées en arrière-plan de TOUTES les pages (fixes, derrière le contenu).
  {
    const cv = document.createElement('canvas'); cv.className = 'bg-fx'; cv.setAttribute('aria-hidden', 'true');
    Object.assign(cv.style, { position: 'fixed', inset: '0', width: '100%', height: '100%', pointerEvents: 'none', zIndex: '-1' });
    const halos = document.querySelector('.halos'); if (halos && halos.parentNode) halos.after(cv); else document.body.prepend(cv);
    const ctx = cv.getContext('2d'); let w = 0, h = 0, pts = [], raf = 0, mx = -999, my = -999;
    const size = () => { const dpr = Math.min(devicePixelRatio || 1, 1.5); w = innerWidth; h = innerHeight; cv.width = w * dpr; cv.height = h * dpr; ctx.setTransform(dpr, 0, 0, dpr, 0, 0); const n = Math.round(Math.min(110, Math.max(40, w * h / 17000))); pts = Array.from({ length: n }, () => ({ x: Math.random() * w, y: Math.random() * h, vx: (Math.random() - .5) * .38, vy: (Math.random() - .5) * .38, r: Math.random() * 1.7 + .6 })); };
    addEventListener('pointermove', (e) => { mx = e.clientX; my = e.clientY; }, { passive: true });
    const draw = () => {
      raf = 0; if (document.hidden) return;
      ctx.clearRect(0, 0, w, h);
      for (const p of pts) {
        p.x += p.vx; p.y += p.vy; if (p.x < 0 || p.x > w) p.vx *= -1; if (p.y < 0 || p.y > h) p.vy *= -1;
        const dx = p.x - mx, dy = p.y - my, d = Math.hypot(dx, dy); if (d < 120 && d > 0) { p.x += dx / d * .6; p.y += dy / d * .6; } // les points s'écartent doucement du curseur
      }
      for (let i = 0; i < pts.length; i++) {
        const a = pts[i];
        for (let j = i + 1; j < pts.length; j++) { const b = pts[j], d = Math.hypot(a.x - b.x, a.y - b.y); if (d < 140) { ctx.strokeStyle = `rgba(0,229,255,${(1 - d / 140) * .26})`; ctx.lineWidth = 1; ctx.beginPath(); ctx.moveTo(a.x, a.y); ctx.lineTo(b.x, b.y); ctx.stroke(); } }
        ctx.fillStyle = 'rgba(125,243,255,.8)'; ctx.beginPath(); ctx.arc(a.x, a.y, a.r, 0, 6.283); ctx.fill();
      }
      raf = requestAnimationFrame(draw);
    };
    const kick = () => { if (!raf) raf = requestAnimationFrame(draw); };
    size(); kick(); addEventListener('resize', size); document.addEventListener('visibilitychange', kick);
  }

  // Courbe « frametime » décorative (illustration, sans valeur chiffrée).
  const live = document.getElementById('live-graph');
  if (live) {
    const ctx = live.getContext('2d'), W = live.width, H = live.height; let t = 0, on = true;
    new IntersectionObserver((es) => { on = es[0].isIntersecting; }).observe(live);
    const y = (x) => H * .55 - Math.sin((x + t) / 38) * 12 - Math.sin((x + t * 1.7) / 13) * 5 - Math.sin((x - t * .6) / 90) * 10;
    const loop = () => {
      if (on && !document.hidden) {
        t += 1.4; ctx.clearRect(0, 0, W, H);
        const g = ctx.createLinearGradient(0, 0, W, 0); g.addColorStop(0, 'rgba(10,132,255,0)'); g.addColorStop(.35, '#0a84ff'); g.addColorStop(1, '#00e5ff');
        ctx.beginPath(); for (let x = 0; x <= W; x += 3) { const v = y(x); x ? ctx.lineTo(x, v) : ctx.moveTo(x, v); }
        ctx.strokeStyle = g; ctx.lineWidth = 2.4; ctx.shadowColor = '#00e5ff'; ctx.shadowBlur = 12; ctx.stroke(); ctx.shadowBlur = 0;
        ctx.lineTo(W, H); ctx.lineTo(0, H); ctx.closePath(); const f = ctx.createLinearGradient(0, 0, 0, H); f.addColorStop(0, 'rgba(0,229,255,.18)'); f.addColorStop(1, 'rgba(0,229,255,0)'); ctx.fillStyle = f; ctx.fill();
      }
      requestAnimationFrame(loop);
    };
    loop();
  }
})();
