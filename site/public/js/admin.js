// Interface d'administration. Toutes les données viennent de /api/admin/* (session obligatoire, vérifiée côté serveur).
(() => {
  const $ = (id) => document.getElementById(id);
  const eur = (c) => (c / 100).toLocaleString('fr-FR', { style: 'currency', currency: 'EUR' });
  const dt = (s) => s ? new Date(s * 1000).toLocaleString('fr-FR') : '—';
  const say = (id, cls, t) => { const e = $(id); e.className = 'msg show ' + cls; e.textContent = t; };
  const api = async (method, path, body) => {
    const r = await fetch('/api/admin/' + path, { method, headers: body ? { 'content-type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
    const d = await r.json().catch(() => ({}));
    if (r.status === 401 && path !== 'login') { showLogin(); throw new Error('Session expirée'); }
    if (!r.ok) throw new Error(d.message || 'Erreur ' + r.status);
    return d;
  };
  const cell = (tr, text, cls) => { const td = document.createElement('td'); if (cls) td.className = cls; td.textContent = text; tr.append(td); return td; };
  const pill = (v) => { const s = document.createElement('span'); s.className = 'pill ' + v; s.textContent = v; return s; };
  const actionBtn = (label, fn, cls = 'ghost') => { const b = document.createElement('button'); b.className = 'btn small ' + cls; b.textContent = label; b.addEventListener('click', fn); return b; };

  function showLogin() { $('login').hidden = false; $('panel').hidden = true; }
  async function showPanel() { $('login').hidden = true; $('panel').hidden = false; tab('sales'); }

  $('login-form').addEventListener('submit', async (e) => {
    e.preventDefault();
    try { await api('POST', 'login', { token: $('token').value }); $('token').value = ''; showPanel(); }
    catch (err) { say('login-msg', 'err', err.message); }
  });
  $('logout').addEventListener('click', async () => { await api('POST', 'logout', {}).catch(() => {}); showLogin(); });

  const tabs = { sales, licenses, releases, settings, audit };
  function tab(name) {
    document.querySelectorAll('.tabs button').forEach((b) => b.setAttribute('aria-selected', b.dataset.tab === name));
    document.querySelectorAll('[data-pane]').forEach((p) => { p.hidden = p.dataset.pane !== name; });
    tabs[name]().catch((e) => say('global-msg', 'err', e.message));
  }
  document.querySelectorAll('.tabs button').forEach((b) => b.addEventListener('click', () => tab(b.dataset.tab)));

  async function sales() {
    const d = await api('GET', 'stats');
    $('s-total').textContent = eur(d.orders.cents); $('s-orders').textContent = d.orders.n;
    $('s-30').textContent = eur(d.last30.cents) + ' (' + d.last30.n + ')';
    $('s-lic').textContent = (d.licenses.active || 0) + ' actives / ' + (d.licenses.revoked || 0) + ' révoquées';
    $('s-act').textContent = d.activations; $('s-ref').textContent = d.refunded;
    const v = d.visits;
    $('v-today').textContent = v.today.visitors + ' / ' + v.today.views; $('v-7').textContent = v.last7.visitors + ' / ' + v.last7.views; $('v-30').textContent = v.last30.visitors + ' / ' + v.last30.views;
    const top = $('v-top'); top.replaceChildren();
    v.topPages.forEach((p) => { const tr = document.createElement('tr'); cell(tr, p.path, 'mono'); cell(tr, String(p.views)); top.append(tr); });
    if (!v.topPages.length) { const tr = document.createElement('tr'); cell(tr, 'Pas encore de données'); cell(tr, ''); top.append(tr); }
    const days = $('v-days'); days.replaceChildren();
    v.daily.slice().reverse().forEach((r) => { const tr = document.createElement('tr'); cell(tr, r.day); cell(tr, String(r.visitors)); cell(tr, String(r.views)); days.append(tr); });
    const a = d.accounts;
    $('a-total').textContent = a.total; $('a-new7').textContent = a.new7; $('a-new30').textContent = a.new30;
    $('a-google').textContent = a.google; $('a-discord').textContent = a.discord; $('a-pass').textContent = a.password; $('a-lic').textContent = a.withLicense;
    const tb = $('orders'); tb.replaceChildren();
    d.recent.forEach((o) => { const tr = document.createElement('tr'); cell(tr, dt(o.created_at)); cell(tr, o.email); cell(tr, eur(o.amount)); cell(tr, o.country || '—'); cell(tr, '').append(pill(o.status)); cell(tr, o.id, 'mono'); tb.append(tr); });
  }

  async function licenses() {
    const q = $('lic-q').value.trim();
    const d = await api('GET', 'licenses' + (q ? '?q=' + encodeURIComponent(q) : ''));
    const tb = $('lics'); tb.replaceChildren();
    d.licenses.forEach((l) => {
      const tr = document.createElement('tr'); cell(tr, dt(l.created_at)); cell(tr, l.email); cell(tr, '…' + l.key_hint, 'mono'); cell(tr, '').append(pill(l.status));
      cell(tr, l.devices + ' / ' + l.max_activations); cell(tr, l.source);
      const td = cell(tr, '');
      td.append(
        l.status === 'active' ? actionBtn('Révoquer', async () => { const reason = prompt('Motif de la révocation ?', 'Remboursement'); if (reason === null) return; await api('POST', `licenses/${l.id}/revoke`, { reason }); licenses(); }, 'danger') : actionBtn('Rétablir', async () => { await api('POST', `licenses/${l.id}/restore`, {}); licenses(); }),
        actionBtn('Libérer les appareils', async () => { if (confirm('Supprimer toutes les activations ?')) { await api('POST', `licenses/${l.id}/reset`, {}); licenses(); } }),
        actionBtn('Limite…', async () => { const n = prompt('Nombre maximal d\'appareils (1 à 20)', l.max_activations); if (n) { await api('POST', `licenses/${l.id}/max`, { max: n }); licenses(); } }),
        actionBtn('Nouvelle clé', async () => { if (!confirm('Générer une nouvelle clé ? L\'ancienne sera invalide.')) return; const r = await api('POST', `licenses/${l.id}/new-key`, { send: confirm('Envoyer aussi la clé par e-mail au client ?') }); prompt('Nouvelle clé (à copier, elle ne sera plus affichée) :', r.licenseKey); licenses(); }),
      );
      tb.append(tr);
    });
    if (!d.licenses.length) { const tr = document.createElement('tr'); cell(tr, 'Aucune licence.'); tb.append(tr); }
  }
  $('lic-search').addEventListener('submit', (e) => { e.preventDefault(); licenses().catch((er) => say('global-msg', 'err', er.message)); });
  $('lic-new').addEventListener('submit', async (e) => {
    e.preventDefault();
    try { const r = await api('POST', 'licenses', { email: $('new-email').value, send: $('new-send').checked }); prompt('Clé créée (à copier, elle ne sera plus affichée) :', r.licenseKey); $('new-email').value = ''; licenses(); }
    catch (er) { say('global-msg', 'err', er.message); }
  });

  async function releases() {
    const d = await api('GET', 'releases');
    const tb = $('rels'); tb.replaceChildren();
    d.releases.forEach((r) => {
      const tr = document.createElement('tr'); cell(tr, (r.edition === 'premium' ? 'Premium ' : 'Démo ') + r.version + (r.is_current ? ' ✅ actuelle' : '')); cell(tr, dt(r.published_at)); cell(tr, r.size_bytes ? (r.size_bytes / 1048576).toFixed(1) + ' Mo' : '—'); cell(tr, r.download_url, 'mono');
      const td = cell(tr, '');
      if (!r.is_current) td.append(actionBtn('Rendre actuelle', async () => { await api('POST', `releases/${r.id}/current`, {}); releases(); }));
      td.append(actionBtn('Supprimer', async () => { if (confirm('Supprimer cette version de la liste ?')) { await api('DELETE', `releases/${r.id}`); releases(); } }, 'danger'));
      tb.append(tr);
    });
  }
  $('rel-form').addEventListener('submit', async (e) => {
    e.preventDefault();
    try {
      await api('POST', 'releases', { version: $('r-version').value, download_url: $('r-url').value, size_bytes: $('r-size').value, sha256: $('r-sha').value, notes: $('r-notes').value, min_windows: $('r-win').value, edition: $('r-edition').value, make_current: true });
      say('rel-msg', 'ok', 'Version publiée : le téléchargement correspondant du site pointe maintenant vers ce fichier.'); e.target.reset(); releases();
    } catch (er) { say('rel-msg', 'err', er.message); }
  });

  async function settings() {
    const d = await api('GET', 'settings');
    ['site_notice', 'support_email', 'min_windows'].forEach((k) => { $('st-' + k).value = d.settings[k] || ''; });
  }
  $('st-form').addEventListener('submit', async (e) => {
    e.preventDefault();
    try { await api('PUT', 'settings', { site_notice: $('st-site_notice').value, support_email: $('st-support_email').value, min_windows: $('st-min_windows').value }); say('st-msg', 'ok', 'Réglages enregistrés.'); }
    catch (er) { say('st-msg', 'err', er.message); }
  });

  async function audit() {
    const d = await api('GET', 'audit'); const tb = $('audit'); tb.replaceChildren();
    d.log.forEach((l) => { const tr = document.createElement('tr'); cell(tr, dt(l.at)); cell(tr, l.actor); cell(tr, l.action); cell(tr, l.detail || '', 'mono'); tb.append(tr); });
  }

  api('GET', 'me').then((d) => (d.admin ? showPanel() : showLogin())).catch(() => showLogin());
})();
