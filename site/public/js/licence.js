// Mes licences : appareils activés, libération, récupération par e-mail.
(() => {
  const $ = (id) => document.getElementById(id);
  const say = (el, cls, t) => { el.className = 'msg show ' + cls; el.textContent = t; };
  const post = async (url, body) => {
    const r = await fetch(url, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) });
    const d = await r.json().catch(() => ({})); if (!r.ok) throw new Error(d.message || 'Erreur.'); return d;
  };
  const date = (s) => new Date(s * 1000).toLocaleDateString('fr-FR');
  let currentKey = '';

  async function load() {
    const out = $('manage-msg');
    try {
      const d = await post('/api/license/manage', { key: currentKey });
      out.className = 'msg';
      $('result').hidden = false;
      $('lic-status').textContent = d.status === 'active' ? 'Active' : 'Désactivée';
      $('lic-mail').textContent = d.email; $('lic-hint').textContent = '…' + d.keyHint; $('lic-date').textContent = date(d.purchasedAt);
      $('lic-count').textContent = d.activations.length + ' / ' + d.maxActivations;
      const list = $('devices'); list.replaceChildren();
      if (!d.activations.length) { const p = document.createElement('p'); p.className = 'muted'; p.textContent = 'Aucun appareil activé.'; list.append(p); }
      d.activations.forEach((a) => {
        const row = document.createElement('div'); row.className = 'glass card'; row.style.marginBottom = '12px';
        const t = document.createElement('div'); t.innerHTML = '<b></b><br><span class="muted"></span>';
        t.querySelector('b').textContent = a.name;
        t.querySelector('span').textContent = `Activé le ${date(a.firstSeen)} · dernière vérification ${date(a.lastSeen)}` + (a.appVersion ? ` · v${a.appVersion}` : '');
        const b = document.createElement('button'); b.className = 'btn danger small'; b.textContent = 'Libérer cet appareil';
        b.addEventListener('click', async () => {
          if (!confirm('Libérer cet appareil ? PULSAR repassera en version Démo sur cet appareil à sa prochaine vérification.')) return;
          try { await post('/api/license/deactivate', { key: currentKey, activationId: a.id }); load(); } catch (e) { say(out, 'err', e.message); }
        });
        row.append(t, b); row.className += ' devrow'; list.append(row);
      });
    } catch (e) { $('result').hidden = true; say(out, 'err', e.message); }
  }
  $('manage-form').addEventListener('submit', (e) => { e.preventDefault(); currentKey = $('key').value.trim(); load(); });

  $('recover-form').addEventListener('submit', async (e) => {
    e.preventDefault(); const out = $('recover-msg');
    try { const d = await post('/api/license/recover', { email: $('email').value.trim() }); say(out, 'ok', d.message); }
    catch (err) { say(out, 'err', err.message); }
  });

  const token = new URLSearchParams(location.search).get('recuperer');
  if (token) {
    $('confirm-box').hidden = false;
    $('confirm-btn').addEventListener('click', async () => {
      const out = $('confirm-msg');
      try { const d = await post('/api/license/recover/confirm', { token }); $('new-key').textContent = d.licenseKey; $('new-key-box').hidden = false; $('confirm-btn').hidden = true; out.className = 'msg'; history.replaceState(null, '', '/licence'); }
      catch (err) { say(out, 'err', err.message); }
    });
  }
})();
