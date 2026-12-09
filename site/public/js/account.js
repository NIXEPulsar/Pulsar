// Pages « Connexion » et « Mon compte ».
(() => {
  const $ = (id) => document.getElementById(id);
  const say = (el, cls, t) => { if (!el) return; el.className = 'msg show ' + cls; el.textContent = t; };
  const api = async (action, body) => {
    const r = await fetch('/api/account/' + action, body === undefined
      ? {} : { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) });
    const d = await r.json().catch(() => ({}));
    if (!r.ok) throw new Error(d.message || 'Erreur.');
    return d;
  };
  const date = (s) => new Date(s * 1000).toLocaleDateString('fr-FR');
  const mk = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text !== undefined) e.textContent = text; return e; };

  // ---------- Connexion / inscription ----------
  if ($('form-login')) {
    const qs = new URLSearchParams(location.search);
    const toBuy = qs.get('next') === 'achat';
    const after = toBuy ? '/acheter-premium' : '/compte';
    const err = qs.get('erreur');
    if (err) say($('auth-msg'), 'err', err);
    else if (toBuy) say($('auth-msg'), 'wait', 'Connectez-vous ou créez un compte pour acheter PULSAR Premium : votre licence restera attachée à votre compte.');
    if (toBuy) { $('oauth-google').href += '?next=achat'; $('oauth-discord').href += '?next=achat'; }
    const tab = (reg) => {
      $('form-login').hidden = reg; $('form-register').hidden = !reg;
      $('tab-login').setAttribute('aria-selected', String(!reg)); $('tab-register').setAttribute('aria-selected', String(reg));
    };
    $('tab-login').addEventListener('click', () => tab(false));
    $('tab-register').addEventListener('click', () => tab(true));
    fetch('/api/account/me').then((r) => r.json()).then((d) => {
      if (d.user) { location.replace(after); return; }
      const a = d.available || {};
      if (!a.google) $('oauth-google').hidden = true;
      if (!a.discord) $('oauth-discord').hidden = true;
      if (!a.google && !a.discord) $('oauth-box').parentElement.querySelectorAll('#oauth-box, #oauth-box + p').forEach((e) => { e.hidden = true; });
    }).catch(() => {});
    const go = async (action, body, btn) => {
      btn.disabled = true;
      try { await api(action, body); location.href = after; }
      catch (e) { say($('auth-msg'), 'err', e.message); btn.disabled = false; }
    };
    $('form-login').addEventListener('submit', (e) => { e.preventDefault(); go('login', { email: $('l-email').value, password: $('l-pass').value }, e.submitter || e.target.querySelector('button')); });
    $('form-register').addEventListener('submit', (e) => { e.preventDefault(); go('register', { name: $('r-name').value, email: $('r-email').value, password: $('r-pass').value }, e.submitter || e.target.querySelector('button')); });
  }

  // ---------- Mon compte ----------
  if ($('acc')) {
    const out = $('acc-msg');
    let me = null;
    const fresh = {}; // nouvelles clés à afficher une seule fois, par licence

    const render = () => {
      const u = me.user;
      $('acc-name').textContent = u.name || '—'; $('acc-mail').textContent = u.email; $('p-name').value = u.name || '';
      const how = [...u.providers.map((p) => p === 'google' ? 'Google' : 'Discord'), ...(u.hasPassword ? ['e-mail et mot de passe'] : [])];
      $('acc-how').textContent = how.join(', ') || '—';
      $('cur-wrap').hidden = !u.hasPassword; $('del-wrap').hidden = !u.hasPassword;
      $('pass-title').textContent = u.hasPassword ? 'Changer le mot de passe' : 'Définir un mot de passe';
      const box = $('lics'); box.replaceChildren();
      if (!me.licenses.length) box.append(mk('p', 'muted', 'Aucune licence sur ce compte pour le moment.'));
      me.licenses.forEach((l) => {
        const card = mk('div', 'glass card'); card.style.marginBottom = '16px';
        card.append(mk('h3', 'mt0', 'PULSAR Premium · clé …' + l.keyHint));
        card.append(mk('p', 'muted', (l.status === 'active' ? 'Active' : 'Désactivée') + ' · achetée le ' + date(l.purchasedAt) + ' · appareils : ' + l.activations.length + ' / ' + l.maxActivations));
        if (!l.activations.length) card.append(mk('p', 'muted', 'Aucun appareil activé.'));
        l.activations.forEach((a) => {
          const row = mk('div', 'devrow');
          const t = mk('div'); t.append(mk('b', '', a.name), mk('br'), mk('span', 'muted', 'Activé le ' + date(a.firstSeen) + ' · dernière vérification ' + date(a.lastSeen) + (a.appVersion ? ' · v' + a.appVersion : '')));
          const b = mk('button', 'btn danger small', 'Libérer cet appareil');
          b.addEventListener('click', async () => {
            if (!confirm('Libérer cet appareil ? PULSAR repassera en version Démo dessus à sa prochaine vérification.')) return;
            try { await api('release', { licenseId: l.id, activationId: a.id }); await load(); } catch (e) { say(out, 'err', e.message); }
          });
          row.append(t, b); card.append(row);
        });
        if (l.status === 'active') {
          const sk = mk('button', 'btn small', 'Afficher ma clé');
          const skSlot = mk('div');
          sk.addEventListener('click', async () => {
            try {
              let password = '';
              if (me.user.hasPassword) { password = prompt('Pour afficher votre clé, saisissez votre mot de passe :') || ''; if (!password) return; }
              const d = await api('showkey', { licenseId: l.id, password });
              skSlot.replaceChildren(mk('div', 'key', d.licenseKey));
            } catch (e) { say(out, 'err', e.message); }
          });
          card.append(sk, skSlot);
          const nk = mk('button', 'btn small ghost', 'Clé perdue ? Générer une nouvelle clé');
          const slot = mk('div');
          if (fresh[l.id]) slot.append(mk('p', 'muted', 'Votre nouvelle clé (copiez-la maintenant, elle ne sera plus affichée après avoir quitté cette page) :'), mk('div', 'key', fresh[l.id]));
          nk.addEventListener('click', async () => {
            if (!confirm('Générer une nouvelle clé désactive l\'ancienne et libère tous les appareils. Continuer ?')) return;
            try {
              const d = await api('newkey', { licenseId: l.id });
              fresh[l.id] = d.licenseKey;
              await load();
            } catch (e) { say(out, 'err', e.message); }
          });
          card.append(nk, slot);
        }
        box.append(card);
      });
      const ob = $('orders'); ob.replaceChildren();
      if (!me.orders.length) ob.append(mk('p', 'muted', 'Aucun achat sur ce compte pour le moment.'));
      else {
        const t = mk('table', 'table'); const head = mk('thead'); const hr = mk('tr');
        ['Date', 'Produit', 'Montant', 'Statut', 'Référence'].forEach((h) => hr.append(mk('th', '', h))); head.append(hr); t.append(head);
        const tb = mk('tbody');
        const label = { paid: 'Payé', refunded: 'Remboursé', disputed: 'Litige' };
        me.orders.forEach((o) => {
          const tr = mk('tr');
          [date(o.date), 'PULSAR Premium (clé …' + o.keyHint + ')', (o.amount / 100).toLocaleString('fr-FR', { style: 'currency', currency: (o.currency || 'eur').toUpperCase() }), label[o.status] || o.status, o.reference]
            .forEach((c) => tr.append(mk('td', '', c)));
          tb.append(tr);
        });
        t.append(tb); ob.append(t);
      }
    };

    async function load() {
      me = await api('me');
      if (!me.user) { $('acc').hidden = true; $('guest').hidden = false; return; }
      $('guest').hidden = true; $('acc').hidden = false;
      render();
    }
    load().catch((e) => say(out, 'err', e.message));

    $('logout').addEventListener('click', async () => { await api('logout', {}).catch(() => {}); location.href = '/'; });
    $('claim-form').addEventListener('submit', async (e) => {
      e.preventDefault();
      try { await api('claim', { key: $('claim-key').value.trim() }); $('claim-key').value = ''; say(out, 'ok', 'Licence rattachée à votre compte.'); await load(); } catch (er) { say(out, 'err', er.message); }
    });
    $('name-form').addEventListener('submit', async (e) => {
      e.preventDefault();
      try { await api('profile', { name: $('p-name').value }); say(out, 'ok', 'Enregistré.'); await load(); } catch (er) { say(out, 'err', er.message); }
    });
    $('pass-form').addEventListener('submit', async (e) => {
      e.preventDefault();
      try { await api('profile', { currentPassword: $('p-cur').value, newPassword: $('p-new').value }); $('p-cur').value = ''; $('p-new').value = ''; say(out, 'ok', 'Mot de passe enregistré.'); await load(); } catch (er) { say(out, 'err', er.message); }
    });
    $('delete').addEventListener('click', async () => {
      if (!confirm('Supprimer définitivement votre compte ? Vos licences restent valables mais ne seront plus rattachées à un compte.')) return;
      try { await api('delete', { password: $('d-pass').value }); location.href = '/'; } catch (er) { say(out, 'err', er.message); }
    });
  }
})();
