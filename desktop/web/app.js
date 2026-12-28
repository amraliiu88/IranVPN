(() => {
  const $ = (id) => document.getElementById(id);
  let state = null;
  let currentTab = 0;
  let sortMode = 'ping'; // ping | name | protocol | recent
  let filterProto = 'ALL';
  let multiSelect = false;
  let selectedIds = new Set();
  let selectedSpeedServerId = 'auto';
  let toastTimer = null;

  const I18N = {
    fa: {
      connect: 'اتصال', disconnect: 'قطع اتصال', connecting: 'در حال اتصال...',
      connected: 'متصل', disconnected: 'قطع', hold: 'قفل Kill Switch فعال', error: 'خطا',
      navHome: 'اتصال', navConfigs: 'کانفیگ‌ها', navSpeed: 'تست سرعت', navSettings: 'تنظیمات',
      configsTitle: 'کانفیگ‌ها', speedTitle: 'تست سرعت', settingsTitle: 'تنظیمات',
      pick: 'انتخاب', noProfile: 'هنوز سروری انتخاب نشده', dl: 'دانلود', ul: 'آپلود', vol: 'حجم',
      search: 'جستجوی سرور یا پروتکل...', addTitle: 'انتخاب خانواده پروتکل',
      importMethodTitle: 'روش ورود کانفیگ',
      methods: {
        CLIPBOARD: '۱) کلیپ‌بورد (تشخیص خودکار)',
        QR_CODE: '۲) لینک یا متن QR Code',
        FILE: '۳) وارد کردن فایل (.json / .conf / .ovpn)',
        SUBSCRIPTION: '۴) لینک اشتراک (HTTPS Subscription)',
        MANUAL: '۵) افزودن دستی (Advanced Mode)'
      },
      editSimple: 'ویرایش ساده', advMode: 'Advanced Mode', save: 'ذخیره', cancel: 'انصراف', revert: 'بازگردانی',
      speedStart: 'شروع تست سرعت', speedStop: 'توقف تست', speedAgain: 'تکرار تست'
    },
    en: {
      connect: 'Connect', disconnect: 'Disconnect', connecting: 'Connecting...',
      connected: 'Connected', disconnected: 'Disconnected', hold: 'Kill Switch Hold', error: 'Error',
      navHome: 'Home', navConfigs: 'Configs', navSpeed: 'Speed Test', navSettings: 'Settings',
      configsTitle: 'Configs', speedTitle: 'Speed Test', settingsTitle: 'Settings',
      pick: 'Select', noProfile: 'No server selected', dl: 'Download', ul: 'Upload', vol: 'Total',
      search: 'Search server or protocol...', addTitle: 'Select Protocol Family',
      importMethodTitle: 'Import Method',
      methods: {
        CLIPBOARD: '1) Clipboard (Auto-detect)',
        QR_CODE: '2) Paste QR Link / Payload',
        FILE: '3) Import File (.json / .conf / .ovpn)',
        SUBSCRIPTION: '4) HTTPS Subscription URL',
        MANUAL: '5) Manual Entry (Advanced Mode)'
      },
      editSimple: 'Simple Edit', advMode: 'Advanced Mode', save: 'Save', cancel: 'Cancel', revert: 'Revert',
      speedStart: 'Start Test', speedStop: 'Stop Test', speedAgain: 'Run Again'
    }
  };

  function tr() {
    const lang = state?.preferences?.language === 'fa' ? 'fa' : 'en';
    return I18N[lang];
  }
  function isFa() { return state?.preferences?.language === 'fa'; }

  // Cold-launch-only memorial splash (never replays on refresh/minimize until window is fully closed)
  (function initSplash() {
    const el = $('memorialSplash');
    if (!el || sessionStorage.getItem('iranvpn_splash_shown') === '1') return;
    el.hidden = false;
    const hide = () => {
      if (el.classList.contains('fade-out')) return;
      sessionStorage.setItem('iranvpn_splash_shown', '1');
      el.classList.add('fade-out');
      setTimeout(() => { el.hidden = true; }, 380);
    };
    el.addEventListener('click', hide);
    setTimeout(hide, 2400);
  })();

  function toast(msg) {
    const el = $('toast');
    el.textContent = msg;
    el.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { el.hidden = true; }, 3400);
  }

  async function api(path, body) {
    const opts = body !== undefined
      ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }
      : { method: 'GET' };
    const r = await fetch(path, opts);
    const data = await r.json().catch(() => ({}));
    if (!r.ok) throw new Error(data.error || ('HTTP ' + r.status));
    return data;
  }

  function fmtBytes(b) {
    if (!b || b < 1024) return (b || 0) + ' B';
    const kb = b / 1024;
    if (kb < 1024) return kb.toFixed(0) + ' KB';
    const mb = kb / 1024;
    if (mb < 1024) return mb.toFixed(1) + ' MB';
    return (mb / 1024).toFixed(2) + ' GB';
  }
  function fmtRate(b) { return fmtBytes(b) + '/s'; }
  function fmtDur(ms) {
    if (!ms) return '00:00';
    const sec = Math.max(0, Math.floor((Date.now() - ms) / 1000));
    const h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60), s = sec % 60;
    const p = (n) => String(n).padStart(2, '0');
    return h > 0 ? `${h}:${p(m)}:${p(s)}` : `${p(m)}:${p(s)}`;
  }

  function familyFor(proto) {
    const fams = state?.families || [];
    return fams.find((f) => f.protocols.includes(proto)) || { shortCode: 'VN', color: '#6e7382' };
  }

  function escapeHtml(s) {
    return String(s || '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  // Tab navigation
  function setTab(idx) {
    currentTab = idx;
    document.querySelectorAll('.tab-view').forEach((el, i) => el.classList.toggle('active', i === idx));
    document.querySelectorAll('.tab-btn').forEach((el, i) => el.classList.toggle('active', i === idx));
    $('tabPill').style.transform = `translateX(${idx * 100}%)`;
    if (idx === 3) refreshLogs();
  }
  document.querySelectorAll('.tab-btn').forEach((btn) => {
    btn.addEventListener('click', () => setTab(Number(btn.dataset.tab)));
  });

  // Modals
  function openModal(html, onBind) {
    $('modalBox').innerHTML = html;
    $('modalBackdrop').hidden = false;
    if (onBind) onBind($('modalBox'));
  }
  function closeModal() {
    $('modalBackdrop').hidden = true;
    $('modalBox').innerHTML = '';
  }
  $('modalBackdrop').addEventListener('click', (e) => {
    if (e.target === $('modalBackdrop')) closeModal();
  });

  // Drawer
  function toggleDrawer(open) {
    $('drawerBackdrop').hidden = !open;
    $('hamburgerDrawer').hidden = !open;
  }
  $('openDrawerBtn').onclick = () => toggleDrawer(true);
  $('closeDrawerBtn').onclick = () => toggleDrawer(false);
  $('drawerBackdrop').onclick = () => toggleDrawer(false);

  async function refreshState() {
    try {
      state = await api('/api/state');
      if (state.alerts?.length) state.alerts.forEach(toast);
      render();
    } catch (e) {
      console.error(e);
    }
  }

  function render() {
    const t = tr();
    const p = state.preferences;
    document.documentElement.lang = p.language;
    document.documentElement.dir = p.language === 'fa' ? 'rtl' : 'ltr';
    document.body.classList.toggle('theme-light', p.themeMode === 'light');
    document.body.classList.toggle('theme-dark', p.themeMode !== 'light');
    document.body.classList.toggle('matte-mode', !!p.matteLowPowerMode);

    const tun = state.tunnel;
    document.body.classList.toggle('state-connected', tun.phase === 'CONNECTED');
    document.body.classList.toggle('state-hold', tun.phase === 'KILL_SWITCH_HOLD');

    $('navHome').textContent = t.navHome;
    $('navConfigs').textContent = t.navConfigs;
    $('navSpeed').textContent = t.navSpeed;
    $('navSettings').textContent = t.navSettings;
    $('configsTitle').textContent = t.configsTitle;
    $('speedTitle').textContent = t.speedTitle;
    $('settingsTitle').textContent = t.settingsTitle;
    $('configSearch').placeholder = t.search;
    $('lblDl').textContent = t.dl;
    $('lblUl').textContent = t.ul;
    $('lblVol').textContent = t.vol;
    $('spdLblDl').textContent = t.dl;
    $('spdLblUl').textContent = t.ul;
    $('homePickServerBtn').textContent = t.pick;

    renderHome();
    renderConfigs();
    renderSpeed();
    renderSettings();
  }

  function renderHome() {
    const t = tr();
    const tun = state.tunnel;
    const orb = $('connectOrb');
    orb.className = 'connect-orb';
    if (tun.phase === 'CONNECTED') {
      orb.classList.add('state-connected');
      $('orbLabel').textContent = t.disconnect;
      $('homeStatusLine').textContent = t.connected + ' · ' + tun.routeMode;
    } else if (tun.phase === 'CONNECTING' || tun.phase === 'RECONNECTING') {
      orb.classList.add('state-connecting');
      $('orbLabel').textContent = t.connecting;
      $('homeStatusLine').textContent = t.connecting;
    } else if (tun.phase === 'KILL_SWITCH_HOLD') {
      orb.classList.add('state-hold');
      $('orbLabel').textContent = t.disconnect;
      $('homeStatusLine').textContent = t.hold;
    } else if (tun.phase === 'ERROR') {
      orb.classList.add('state-error');
      $('orbLabel').textContent = t.connect;
      $('homeStatusLine').textContent = tun.lastError || t.error;
    } else {
      orb.classList.add('state-disconnected');
      $('orbLabel').textContent = t.connect;
      $('homeStatusLine').textContent = t.disconnected;
    }
    $('homeRouteBadge').textContent = tun.routeMode || 'Direct';

    const sel = state.profiles.find((x) => x.id === (tun.activeProfileId || state.preferences.selectedProfileId));
    if (sel) {
      const fam = familyFor(sel.protocol);
      $('homeProtoBadge').textContent = fam.shortCode;
      $('homeProtoBadge').style.background = fam.color;
      $('homeProfileName').textContent = sel.name;
      $('homeProfileSub').textContent = `${sel.protocol} · ${sel.server}:${sel.port}`;
      const pingTxt = sel.lastTestFailed ? (isFa() ? 'ناموفق' : 'Failed') : (sel.lastLatencyMs != null ? `${sel.lastLatencyMs} ms` : '—');
      $('homePing').textContent = (isFa() ? 'پینگ: ' : 'Ping: ') + pingTxt;
      if (sel.quota?.enabled && sel.quota.limitValue > 0) {
        const unitBytes = sel.quota.unit === 'GiB' ? 1073741824 : 1000000000;
        const limitB = sel.quota.limitValue * unitBytes;
        const usedB = (sel.quota.usedRxBytes || 0) + (sel.quota.usedTxBytes || 0);
        const pct = Math.min(100, (usedB / limitB) * 100);
        $('homeQuotaWrap').hidden = false;
        $('homeQuotaFill').style.width = pct.toFixed(1) + '%';
        $('homeQuotaFill').style.background = pct >= 95 ? 'var(--red)' : (pct >= sel.quota.warningPercent ? 'var(--amber)' : 'var(--blue)');
        $('homeQuotaText').textContent = `${fmtBytes(usedB)} / ${sel.quota.limitValue} ${sel.quota.unit}`;
      } else {
        $('homeQuotaWrap').hidden = true;
      }
    } else {
      $('homeProtoBadge').textContent = '--';
      $('homeProtoBadge').style.background = 'var(--gray)';
      $('homeProfileName').textContent = t.noProfile;
      $('homeProfileSub').textContent = '—';
      $('homePing').textContent = '—';
      $('homeQuotaWrap').hidden = true;
    }

    $('homeExitIp').textContent = 'IP: ' + (tun.exitIp || '—');
    $('homeDuration').textContent = tun.phase === 'CONNECTED' ? fmtDur(tun.connectedSinceMs) : '00:00';
    $('homeDlSpeed').textContent = fmtRate(tun.rxBytesPerSec);
    $('homeUlSpeed').textContent = fmtRate(tun.txBytesPerSec);
    $('homeTotalVol').textContent = fmtBytes((tun.rxBytes || 0) + (tun.txBytes || 0));

    // Sparkline SVG
    const hist = tun.rxHistory || [];
    const maxV = Math.max(1024, ...hist);
    const pts = hist.map((v, i) => {
      const x = (i / Math.max(1, hist.length - 1)) * 300;
      const y = 36 - (v / maxV) * 30;
      return `${x.toFixed(1)},${y.toFixed(1)}`;
    }).join(' ');
    $('homeSparkline').innerHTML = hist.length > 1
      ? `<polyline fill="none" stroke="${tun.phase === 'CONNECTED' ? '#00b95c' : '#3186ff'}" stroke-width="2" points="${pts}" />`
      : '';

    $('homeFullTunnelToggle').checked = !!state.preferences.fullTunnelMode;
    $('homeFullTunnelHint').textContent = state.preferences.fullTunnelMode
      ? (state.elevated && state.preferences.useTunWhenAdmin ? 'TUN (Full Tunnel · Admin/Root)' : 'System Proxy (Local Mixed Port)')
      : 'Local Proxy Only (127.0.0.1)';
  }

  $('connectOrb').onclick = async () => {
    const tun = state.tunnel;
    if (tun.phase === 'CONNECTED' || tun.phase === 'CONNECTING' || tun.phase === 'KILL_SWITCH_HOLD') {
      await api('/api/disconnect', {});
      refreshState();
      return;
    }
    const sel = state.profiles.find((p) => p.id === state.preferences.selectedProfileId);
    if (!sel) { setTab(1); return; }
    try {
      await api('/api/connect', { id: sel.id });
    } catch (e) {
      if (String(e.message).startsWith('QUOTA_EXHAUSTED:')) {
        showQuotaBlockedModal(sel);
      } else {
        toast(e.message);
      }
    }
    refreshState();
  };

  $('homePickServerBtn').onclick = () => setTab(1);
  $('homeFullTunnelToggle').onchange = async (e) => {
    const prefs = { ...state.preferences, fullTunnelMode: e.target.checked };
    await api('/api/prefs', prefs);
    refreshState();
  };

  function showQuotaBlockedModal(p) {
    openModal(`
      <h3>${isFa() ? 'سقف مصرف تکمیل شده' : 'Data Limit Reached'}</h3>
      <p class="sub-sm">${escapeHtml(p.name)} (${p.quota.limitValue} ${p.quota.unit})</p>
      <div class="row-between">
        <button class="outline-btn" id="qAllowOnce">${isFa() ? 'اتصال با اجازه' : 'Allow Once'}</button>
        <button class="primary-btn" id="qResetConnect">${isFa() ? 'بازنشانی و اتصال' : 'Reset & Connect'}</button>
      </div>
    `, (box) => {
      box.querySelector('#qAllowOnce').onclick = async () => { closeModal(); await api('/api/connect', { id: p.id, allowOverQuota: true }); refreshState(); };
      box.querySelector('#qResetConnect').onclick = async () => {
        closeModal();
        await api('/api/profile/reset-quota', { id: p.id });
        await api('/api/connect', { id: p.id, allowOverQuota: true });
        refreshState();
      };
    });
  }

  function renderConfigs() {
    const q = ($('configSearch').value || '').trim().toLowerCase();
    const protos = ['ALL', ...new Set(state.profiles.map((p) => p.protocol))];
    $('filterChips').innerHTML = protos.map((pr) =>
      `<button class="chip ${filterProto === pr ? 'active' : ''}" data-p="${pr}">${pr}</button>`
    ).join('');
    $('filterChips').querySelectorAll('.chip').forEach((c) => {
      c.onclick = () => { filterProto = c.dataset.p; renderConfigs(); };
    });

    $('batchBanner').hidden = !state.batch?.running;
    if (state.batch?.running) {
      $('batchText').textContent = (isFa() ? 'تست پینگ گروهی: ' : 'Ping All: ') + `${state.batch.done}/${state.batch.total}`;
    }
    $('bulkBar').hidden = !multiSelect;
    $('bulkCount').textContent = `${selectedIds.size} ${isFa() ? 'انتخاب‌شده' : 'selected'}`;

    let list = state.profiles.filter((p) => {
      if (filterProto !== 'ALL' && p.protocol !== filterProto) return false;
      if (!q) return true;
      return `${p.name} ${p.protocol} ${p.server} ${p.group}`.toLowerCase().includes(q);
    });

    list.sort((a, b) => {
      if (a.isFavorite !== b.isFavorite) return a.isFavorite ? -1 : 1;
      if (sortMode === 'name') return a.name.localeCompare(b.name);
      if (sortMode === 'protocol') return a.protocol.localeCompare(b.protocol);
      if (sortMode === 'recent') return (b.lastUsedAt || 0) - (a.lastUsedAt || 0);
      const la = a.lastTestFailed || a.lastLatencyMs == null ? 999999 : a.lastLatencyMs;
      const lb = b.lastTestFailed || b.lastLatencyMs == null ? 999999 : b.lastLatencyMs;
      return la - lb;
    });

    if (!list.length) {
      $('configsList').innerHTML = `<div class="glass-card sub-sm">${isFa() ? 'هنوز کانفیگی ذخیره نشده است. دکمه + بالا سمت راست را بزنید.' : 'No configs yet. Tap + at top-right to add.'}</div>`;
      return;
    }

    $('configsList').innerHTML = list.map((p) => {
      const fam = familyFor(p.protocol);
      const isSel = p.id === state.preferences.selectedProfileId || selectedIds.has(p.id);
      const isAct = p.id === state.tunnel.activeProfileId && state.tunnel.phase === 'CONNECTED';
      let pingStr = '—', pingCol = 'var(--muted)';
      if (p.lastTestFailed) { pingStr = isFa() ? 'ناموفق' : 'Timeout'; pingCol = 'var(--red)'; }
      else if (p.lastLatencyMs != null) {
        pingStr = `${p.lastLatencyMs} ms`;
        pingCol = p.lastLatencyMs < 180 ? 'var(--green)' : (p.lastLatencyMs < 400 ? 'var(--amber)' : 'var(--red)');
      }
      return `
        <div class="cfg-card ${isSel ? 'selected' : ''} ${isAct ? 'active-vpn' : ''}" data-id="${p.id}" dir="ltr">
          <div class="proto-badge" style="background:${fam.color}">${fam.shortCode}</div>
          <div class="cfg-main">
            <div class="cfg-name">${p.isFavorite ? '★ ' : ''}${escapeHtml(p.name)}</div>
            <div class="cfg-sub"><span>${escapeHtml(p.protocol)}</span><span>·</span><span>${escapeHtml(p.server)}:${p.port}</span></div>
          </div>
          <span class="ping-badge" style="color:${pingCol}">${pingStr}</span>
          <button class="cfg-more" data-more="${p.id}" type="button" aria-label="Menu">⋮</button>
        </div>
      `;
    }).join('');

    $('configsList').querySelectorAll('.cfg-card').forEach((card) => {
      card.onclick = async (e) => {
        if (e.target.closest('.cfg-more')) return;
        const id = card.dataset.id;
        if (multiSelect) {
          if (selectedIds.has(id)) selectedIds.delete(id); else selectedIds.add(id);
          renderConfigs();
          return;
        }
        await api('/api/prefs', { ...state.preferences, selectedProfileId: id });
        refreshState();
      };
    });
    $('configsList').querySelectorAll('.cfg-more').forEach((btn) => {
      btn.onclick = (e) => {
        e.stopPropagation();
        const p = state.profiles.find((x) => x.id === btn.dataset.more);
        if (p) openCardMenu(p);
      };
    });
  }

  $('configSearch').oninput = renderConfigs;
  $('stopBatchBtn').onclick = async () => { await api('/api/ping-stop', {}); refreshState(); };
  $('bulkCancelBtn').onclick = () => { multiSelect = false; selectedIds.clear(); renderConfigs(); };
  $('bulkDeleteBtn').onclick = async () => {
    if (!selectedIds.size) return;
    await api('/api/profiles/bulk-delete', { ids: [...selectedIds] });
    multiSelect = false; selectedIds.clear(); refreshState();
  };
  $('bulkMoveBtn').onclick = () => {
    openModal(`<h3>${isFa() ? 'انتقال به گروه' : 'Move to Group'}</h3>
      <input id="grpInput" class="glass-input" placeholder="Group name">
      <div class="row-between"><button class="outline-btn" id="grpCancel">${tr().cancel}</button><button class="primary-btn" id="grpOk">${tr().save}</button></div>`,
      (box) => {
        box.querySelector('#grpCancel').onclick = closeModal;
        box.querySelector('#grpOk').onclick = async () => {
          const g = box.querySelector('#grpInput').value.trim();
          if (g) await api('/api/profiles/bulk-move', { ids: [...selectedIds], group: g });
          closeModal(); multiSelect = false; selectedIds.clear(); refreshState();
        };
      });
  };

  function openCardMenu(p) {
    const isAct = p.id === state.tunnel.activeProfileId && state.tunnel.phase === 'CONNECTED';
    const items = [
      { id: 'conn', label: isAct ? (isFa() ? 'قطع اتصال' : 'Disconnect') : (p.protocol === 'MTPROTO' ? (isFa() ? 'باز کردن در تلگرام' : 'Open in Telegram') : (isFa() ? 'اتصال' : 'Connect')) },
      { id: 'edit', label: isFa() ? 'ویرایش' : 'Edit' },
      { id: 'ping', label: isFa() ? 'تست پینگ' : 'Test Ping' },
      { id: 'health', label: isFa() ? 'تست سلامت تونل' : 'Test Tunnel Health' },
      { id: 'quota', label: isFa() ? 'تنظیم سقف مصرف' : 'Data Usage Limit' },
      { id: 'fav', label: p.isFavorite ? (isFa() ? 'حذف از علاقه‌مندی' : 'Unfavorite') : (isFa() ? 'افزودن به علاقه‌مندی' : 'Favorite') },
      { id: 'rename', label: isFa() ? 'تغییر نام' : 'Rename' },
      { id: 'dup', label: isFa() ? 'تکثیر' : 'Duplicate' },
      { id: 'share', label: isFa() ? 'اشتراک‌گذاری امن (لینک)' : 'Safe Share Link' },
      { id: 'info', label: isFa() ? 'مشاهده اطلاعات' : 'View Info' },
      { id: 'del', label: isFa() ? 'حذف' : 'Delete', danger: true }
    ];
    openModal(`<h3>${escapeHtml(p.name)}</h3><div class="drawer-items">` +
      items.map((i) => `<button class="drawer-item ${i.danger ? 'danger-txt' : ''}" data-act="${i.id}">${i.label}</button>`).join('') +
      `</div>`, (box) => {
      box.querySelectorAll('.drawer-item').forEach((b) => {
        b.onclick = async () => {
          closeModal();
          const act = b.dataset.act;
          try {
            if (act === 'conn') {
              if (isAct) await api('/api/disconnect', {});
              else if (p.protocol === 'MTPROTO') {
                const r = await api('/api/profile/export', { id: p.id });
                toast(r.link);
              } else await api('/api/connect', { id: p.id });
            } else if (act === 'edit') openEditor(p, false);
            else if (act === 'quota') openEditor(p, true);
            else if (act === 'ping') { const r = await api('/api/ping', { id: p.id, tunnelHealth: false }); toast(r.detail); }
            else if (act === 'health') { const r = await api('/api/ping', { id: p.id, tunnelHealth: true }); toast(r.detail); }
            else if (act === 'fav') await api('/api/profile/favorite', { id: p.id });
            else if (act === 'dup') await api('/api/profile/duplicate', { id: p.id });
            else if (act === 'del') await api('/api/profile/delete', { id: p.id });
            else if (act === 'rename') {
              openModal(`<h3>${isFa() ? 'تغییر نام' : 'Rename'}</h3><input id="rnInput" class="glass-input" value="${escapeHtml(p.name)}"><div class="row-between"><button class="outline-btn" id="rnNo">${tr().cancel}</button><button class="primary-btn" id="rnOk">${tr().save}</button></div>`, (bx) => {
                bx.querySelector('#rnNo').onclick = closeModal;
                bx.querySelector('#rnOk').onclick = async () => { await api('/api/profile/rename', { id: p.id, name: bx.querySelector('#rnInput').value }); closeModal(); refreshState(); };
              });
              return;
            } else if (act === 'share') {
              const r = await api('/api/profile/export', { id: p.id });
              openModal(`<h3>${isFa() ? 'اشتراک‌گذاری امن' : 'Safe Share Warning'}</h3>
                <p class="sub-xs">${isFa() ? 'این لینک شامل کلید/رمز حساس است.' : 'Contains sensitive credentials.'}</p>
                <textarea class="glass-input" rows="4" dir="ltr" readonly>${escapeHtml(r.link)}</textarea>
                <button class="primary-btn" id="cpShare">${isFa() ? 'کپی لینک' : 'Copy'}</button>`, (bx) => {
                bx.querySelector('#cpShare').onclick = async () => { await navigator.clipboard.writeText(r.link); toast('Copied'); closeModal(); };
              });
              return;
            } else if (act === 'info') {
              openModal(`<h3>${escapeHtml(p.name)}</h3><pre class="logs-box" dir="ltr">${escapeHtml(JSON.stringify({ protocol: p.protocol, server: p.server, port: p.port, transport: p.transport, tls: p.tls, lastProbe: p.lastProbeType, lastDetail: p.lastTestDetail, localUsedBytes: (p.quota?.usedRxBytes || 0) + (p.quota?.usedTxBytes || 0), serverUsedBytes: p.quota?.serverQuotaUsedBytes, serverTotalBytes: p.quota?.serverQuotaTotalBytes }, null, 2))}</pre>`);
              return;
            }
          } catch (e) { toast(e.message); }
          refreshState();
        };
      });
    });
  }

  // + Button -> Exact 16-family picker -> Compatible import methods (Clipboard ALWAYS first!)
  $('openAddBtn').onclick = () => {
    const t = tr();
    openModal(`<h3>${t.addTitle}</h3><div class="family-grid">` +
      state.families.map((f) =>
        `<button class="family-item" data-fid="${f.id}">
          <span class="proto-badge" style="background:${f.color};width:30px;height:30px;font-size:11px">${f.shortCode}</span>
          <span class="title-xs ellipsis">${escapeHtml(isFa() ? f.nameFa : f.nameEn)}</span>
        </button>`
      ).join('') + `</div>`, (box) => {
      box.querySelectorAll('.family-item').forEach((btn) => {
        btn.onclick = () => {
          const fam = state.families.find((f) => f.id === btn.dataset.fid);
          if (fam) openMethodPicker(fam);
        };
      });
    });
  };

  function openMethodPicker(fam) {
    const t = tr();
    const note = isFa() ? fam.noteFa : fam.noteEn;
    openModal(`<h3>${escapeHtml(isFa() ? fam.nameFa : fam.nameEn)}</h3>` +
      (note ? `<p class="sub-xs" style="color:${fam.isLegacyWarning ? 'var(--red)' : 'var(--amber)'}">${escapeHtml(note)}</p>` : '') +
      `<div class="drawer-items">` +
      fam.importMethods.map((m) => `<button class="drawer-item" data-m="${m}">${t.methods[m]}</button>`).join('') +
      `</div>`, (box) => {
      box.querySelectorAll('.drawer-item').forEach((b) => {
        b.onclick = async () => {
          const m = b.dataset.m;
          if (m === 'CLIPBOARD') {
            try {
              const txt = await navigator.clipboard.readText();
              if (!txt || !txt.trim()) {
                openPasteModal(t.methods.CLIPBOARD);
                return;
              }
              closeModal();
              await runImport(txt);
            } catch {
              openPasteModal(t.methods.CLIPBOARD);
            }
          } else if (m === 'QR_CODE') {
            openPasteModal(t.methods.QR_CODE);
          } else if (m === 'FILE') {
            closeModal();
            $('fileImportInput').click();
          } else if (m === 'SUBSCRIPTION') {
            openSubModal();
          } else if (m === 'MANUAL') {
            openEditor({
              name: fam.shortCode + ' Server', group: 'Default', protocol: fam.protocols[0],
              server: '', port: 443, tls: true, transport: 'tcp',
              quota: { enabled: false, limitValue: 50, unit: 'GB', warningPercent: 80 }
            }, true);
          }
        };
      });
    });
  }

  function openPasteModal(title) {
    openModal(`<h3>${escapeHtml(title)}</h3>
      <textarea id="pasteArea" class="glass-input" rows="5" dir="ltr" placeholder="vless://... / vmess://... / ss://... / hy2://... / wireguard / t.me/proxy"></textarea>
      <div class="row-between"><button class="outline-btn" id="pNo">${tr().cancel}</button><button class="primary-btn" id="pOk">${isFa() ? 'ورود' : 'Import'}</button></div>`,
      (box) => {
        box.querySelector('#pNo').onclick = closeModal;
        box.querySelector('#pOk').onclick = async () => {
          const txt = box.querySelector('#pasteArea').value;
          closeModal();
          await runImport(txt);
        };
      });
  }

  async function runImport(text) {
    try {
      const rep = await api('/api/import', { text });
      toast(`${isFa() ? 'وارد شده' : 'Imported'}: ${rep.imported} | ${isFa() ? 'تکراری' : 'Dup'}: ${rep.duplicates} | ${isFa() ? 'ناقص' : 'Inc'}: ${rep.incomplete} | ${isFa() ? 'نامعتبر' : 'Inv'}: ${rep.invalid}`);
      if (rep.items?.length === 1 && rep.items[0].status === 'INCOMPLETE' && rep.items[0].profile) {
        openEditor(rep.items[0].profile, true);
      } else if (rep.subscriptions > 0 && rep.imported === 0) {
        const subUrl = rep.items.find((i) => i.status === 'SUBSCRIPTION')?.url;
        if (subUrl) { await api('/api/sub/add', { name: 'Subscription', url: subUrl }); toast('Subscription added'); }
      }
      refreshState();
    } catch (e) { toast(e.message); }
  }

  $('fileImportInput').onchange = async (e) => {
    const f = e.target.files?.[0];
    if (f) { const txt = await f.text(); await runImport(txt); }
    e.target.value = '';
  };

  function openSubModal() {
    openModal(`<h3>HTTPS Subscription</h3>
      <input id="subName" class="glass-input" placeholder="${isFa() ? 'نام اشتراک' : 'Name'}">
      <input id="subUrl" class="glass-input" dir="ltr" placeholder="https://example.com/sub">
      <div class="row-between"><button class="outline-btn" id="sNo">${tr().cancel}</button><button class="primary-btn" id="sOk">${tr().save}</button></div>`,
      (box) => {
        box.querySelector('#sNo').onclick = closeModal;
        box.querySelector('#sOk').onclick = async () => {
          try {
            const r = await api('/api/sub/add', { name: box.querySelector('#subName').value, url: box.querySelector('#subUrl').value });
            toast(`Updated ${r.count} configs`);
          } catch (err) { toast(err.message); }
          closeModal(); refreshState();
        };
      });
  }

  // Simple / Advanced Profile Editor + Independent Data Usage Limit
  function openEditor(orig, startAdv) {
    const draft = JSON.parse(JSON.stringify(orig));
    let adv = !!startAdv;
    const renderEd = () => {
      const t = tr();
      const q = draft.quota || { enabled: false, limitValue: 50, unit: 'GB', warningPercent: 80, usedRxBytes: 0, usedTxBytes: 0 };
      const usedB = (q.usedRxBytes || 0) + (q.usedTxBytes || 0);
      openModal(`
        <div class="row-between"><h3>${adv ? t.advMode : t.editSimple} · ${escapeHtml(draft.protocol)}</h3>
          <label class="switch"><input type="checkbox" id="edAdv" ${adv ? 'checked' : ''}><span class="slider"></span></label>
        </div>
        <div class="field-group"><label>${isFa() ? 'نام نمایشی' : 'Display Name'}</label><input id="edName" class="glass-input" value="${escapeHtml(draft.name)}"></div>
        ${(draft.protocol === 'SSH' || draft.protocol === 'SOCKS5' || draft.protocol === 'HTTP_PROXY' || draft.protocol === 'OPENVPN' || draft.protocol === 'SSTP')
          ? `<div class="field-group"><label>${isFa() ? 'نام کاربری' : 'Username'}</label><input id="edUser" class="glass-input" dir="ltr" value="${escapeHtml(draft.username || '')}"></div>` : ''}
        ${(draft.protocol === 'TROJAN' || draft.protocol === 'SHADOWSOCKS' || draft.protocol === 'HYSTERIA2' || draft.protocol === 'TUIC' || draft.protocol === 'SSH' || draft.protocol === 'SOCKS5' || draft.protocol === 'HTTP_PROXY')
          ? `<div class="field-group"><label>${isFa() ? 'رمز عبور' : 'Password'}</label><input id="edPass" type="password" class="glass-input" dir="ltr" value="${escapeHtml(draft.password || '')}"></div>` : ''}
        ${adv ? `
          <div class="field-group"><label>Server</label><input id="edServer" class="glass-input" dir="ltr" value="${escapeHtml(draft.server || '')}"></div>
          <div class="field-group"><label>Port</label><input id="edPort" type="number" class="glass-input" dir="ltr" value="${draft.port || 443}"></div>
          <div class="field-group"><label>Group</label><input id="edGroup" class="glass-input" value="${escapeHtml(draft.group || 'Default')}"></div>
          ${(draft.protocol === 'VLESS' || draft.protocol === 'VMESS' || draft.protocol === 'TUIC') ? `<div class="field-group"><label>UUID</label><input id="edUUID" class="glass-input" dir="ltr" value="${escapeHtml(draft.uuid || '')}"></div>` : ''}
          ${(draft.protocol === 'SHADOWSOCKS' || draft.protocol === 'VMESS') ? `<div class="field-group"><label>Method / Cipher</label><input id="edMethod" class="glass-input" dir="ltr" value="${escapeHtml(draft.method || '')}"></div>` : ''}
          ${(draft.protocol === 'MTPROTO') ? `<div class="field-group"><label>Secret</label><input id="edSecret" class="glass-input" dir="ltr" value="${escapeHtml(draft.secret || '')}"></div>` : ''}
          ${(draft.protocol === 'WIREGUARD') ? `
            <div class="field-group"><label>PrivateKey</label><input id="edPriv" class="glass-input" dir="ltr" value="${escapeHtml(draft.privateKey || '')}"></div>
            <div class="field-group"><label>PublicKey</label><input id="edPub" class="glass-input" dir="ltr" value="${escapeHtml(draft.publicKey || '')}"></div>
            <div class="field-group"><label>Address</label><input id="edAddr" class="glass-input" dir="ltr" value="${escapeHtml(draft.address || '10.0.0.2/32')}"></div>
          ` : ''}
          ${(draft.protocol === 'VLESS' || draft.protocol === 'VMESS' || draft.protocol === 'TROJAN' || draft.protocol === 'HYSTERIA2' || draft.protocol === 'TUIC') ? `
            <div class="field-group"><label>SNI</label><input id="edSni" class="glass-input" dir="ltr" value="${escapeHtml(draft.sni || '')}"></div>
            <div class="field-group"><label>Transport (tcp/ws/grpc/httpupgrade)</label><input id="edTrans" class="glass-input" dir="ltr" value="${escapeHtml(draft.transport || 'tcp')}"></div>
            <div class="field-group"><label>Path / Host</label><input id="edPath" class="glass-input" dir="ltr" value="${escapeHtml(draft.path || '')}"></div>
            <div class="field-group"><label>REALITY Public Key (pbk) / Short ID</label><input id="edPbk" class="glass-input" dir="ltr" value="${escapeHtml(draft.publicKey || '')}"></div>
          ` : ''}
          <div class="field-group"><label>DNS / MTU</label>
            <div class="row-between"><input id="edDns" class="glass-input" dir="ltr" placeholder="1.1.1.1" value="${escapeHtml(draft.dns || '')}"><input id="edMtu" type="number" class="glass-input compact" dir="ltr" value="${draft.mtu || 1420}"></div>
          </div>
          <div class="glass-card" style="padding:10px">
            <div class="row-between"><strong class="title-xs">${isFa() ? 'محدودیت مصرف (Data Usage Limit)' : 'Data Usage Limit'}</strong>
              <label class="switch"><input type="checkbox" id="edQEn" ${q.enabled ? 'checked' : ''}><span class="slider"></span></label>
            </div>
            <div class="row-between" style="margin-top:8px">
              <input id="edQVal" type="number" class="glass-input compact" dir="ltr" value="${q.limitValue || 50}">
              <select id="edQUnit" class="glass-select"><option value="GB" ${q.unit === 'GB' ? 'selected' : ''}>GB</option><option value="GiB" ${q.unit === 'GiB' ? 'selected' : ''}>GiB</option></select>
            </div>
            <div class="sub-xs" style="margin-top:6px">${isFa() ? 'مصرف محلی دستگاه:' : 'Local device usage:'} ${fmtBytes(usedB)}</div>
            ${q.serverQuotaTotalBytes ? `<div class="sub-xs">${isFa() ? 'سهمیه سرور (جدا از محلی):' : 'Server quota:'} ${fmtBytes(q.serverQuotaUsedBytes || 0)} / ${fmtBytes(q.serverQuotaTotalBytes)}</div>` : ''}
            <button class="mini-btn danger" id="edQReset" type="button" style="margin-top:6px">${isFa() ? 'بازنشانی مصرف محلی' : 'Reset Local Usage'}</button>
          </div>
        ` : ''}
        <div class="row-between">
          <button class="outline-btn" id="edCancel">${t.cancel}</button>
          <button class="outline-btn" id="edRevert">${t.revert}</button>
          <button class="primary-btn" id="edSave">${t.save}</button>
        </div>
      `, (box) => {
        const pull = () => {
          draft.name = box.querySelector('#edName').value;
          if (box.querySelector('#edUser')) draft.username = box.querySelector('#edUser').value;
          if (box.querySelector('#edPass')) draft.password = box.querySelector('#edPass').value;
          if (adv) {
            draft.server = box.querySelector('#edServer').value;
            draft.port = Number(box.querySelector('#edPort').value) || 443;
            draft.group = box.querySelector('#edGroup').value || 'Default';
            if (box.querySelector('#edUUID')) draft.uuid = box.querySelector('#edUUID').value;
            if (box.querySelector('#edMethod')) draft.method = box.querySelector('#edMethod').value;
            if (box.querySelector('#edSecret')) draft.secret = box.querySelector('#edSecret').value;
            if (box.querySelector('#edPriv')) draft.privateKey = box.querySelector('#edPriv').value;
            if (box.querySelector('#edPub')) draft.publicKey = box.querySelector('#edPub').value;
            if (box.querySelector('#edAddr')) draft.address = box.querySelector('#edAddr').value;
            if (box.querySelector('#edSni')) draft.sni = box.querySelector('#edSni').value;
            if (box.querySelector('#edTrans')) draft.transport = box.querySelector('#edTrans').value;
            if (box.querySelector('#edPath')) draft.path = box.querySelector('#edPath').value;
            if (box.querySelector('#edPbk')) draft.publicKey = box.querySelector('#edPbk').value;
            draft.dns = box.querySelector('#edDns').value;
            draft.mtu = Number(box.querySelector('#edMtu').value) || 1420;
            draft.quota = { ...q, enabled: box.querySelector('#edQEn').checked, limitValue: Number(box.querySelector('#edQVal').value) || 50, unit: box.querySelector('#edQUnit').value };
          }
        };
        box.querySelector('#edAdv').onchange = (e) => { pull(); adv = e.target.checked; renderEd(); };
        box.querySelector('#edCancel').onclick = closeModal;
        box.querySelector('#edRevert').onclick = () => { Object.assign(draft, JSON.parse(JSON.stringify(orig))); renderEd(); };
        if (box.querySelector('#edQReset')) box.querySelector('#edQReset').onclick = async () => {
          if (draft.id) await api('/api/profile/reset-quota', { id: draft.id });
          draft.quota.usedRxBytes = 0; draft.quota.usedTxBytes = 0; toast('Quota reset'); renderEd();
        };
        box.querySelector('#edSave').onclick = async () => {
          pull();
          await api('/api/profile/save', draft);
          closeModal(); refreshState();
        };
      });
    };
    renderEd();
  }

  // Hamburger Drawer Global Actions
  $('actPingAll').onclick = async () => { toggleDrawer(false); await api('/api/ping-all', {}); refreshState(); };
  $('actStopPing').onclick = async () => { toggleDrawer(false); await api('/api/ping-stop', {}); refreshState(); };
  $('actFastest').onclick = async () => {
    toggleDrawer(false);
    const r = await api('/api/select-fastest', {});
    toast(r.ok ? `${isFa() ? 'سریع‌ترین:' : 'Fastest:'} ${r.profile.name} (${r.profile.lastLatencyMs}ms)` : r.error);
    refreshState();
  };
  $('actSort').onclick = () => {
    const modes = ['ping', 'name', 'protocol', 'recent'];
    sortMode = modes[(modes.indexOf(sortMode) + 1) % modes.length];
    $('actSort').textContent = (isFa() ? 'مرتب‌سازی: ' : 'Sort: ') + sortMode;
    toggleDrawer(false); renderConfigs();
  };
  $('actMultiSelect').onclick = () => { multiSelect = !multiSelect; selectedIds.clear(); toggleDrawer(false); renderConfigs(); };
  $('actRefreshSubs').onclick = async () => { toggleDrawer(false); const r = await api('/api/sub/refresh-all', {}); toast(`Updated ${r.count} profiles`); refreshState(); };
  $('actBackup').onclick = () => { toggleDrawer(false); window.location.href = '/api/backup'; };
  $('actRestore').onclick = () => { toggleDrawer(false); $('fileRestoreInput').click(); };
  $('fileRestoreInput').onchange = async (e) => {
    const f = e.target.files?.[0];
    if (f) { const txt = await f.text(); const r = await api('/api/restore', { json: txt }); toast(`Restored ${r.count} configs`); refreshState(); }
    e.target.value = '';
  };
  $('actDedupe').onclick = async () => {
    toggleDrawer(false);
    const r = await api('/api/profiles/dedupe-preview', {});
    const dups = r.duplicates || [];
    if (!dups.length) { toast(isFa() ? 'مورد تکراری یافت نشد' : 'No duplicates found'); return; }
    openModal(`<h3>${isFa() ? 'حذف تکراری‌ها' : 'Remove Duplicates'} (${dups.length})</h3>
      <div class="sub-xs">${dups.map((d) => escapeHtml(d.name)).join(', ')}</div>
      <div class="row-between"><button class="outline-btn" id="ddNo">${tr().cancel}</button><button class="primary-btn danger" id="ddOk">${isFa() ? 'حذف' : 'Delete'}</button></div>`,
      (box) => {
        box.querySelector('#ddNo').onclick = closeModal;
        box.querySelector('#ddOk').onclick = async () => { await api('/api/profiles/bulk-delete', { ids: dups.map((d) => d.id) }); closeModal(); refreshState(); };
      });
  };

  // Speed Test
  function drawGauge(mbps, stage) {
    const c = $('speedGauge');
    const ctx = c.getContext('2d');
    const w = c.width, h = c.height;
    ctx.clearRect(0, 0, w, h);
    const cx = w / 2, cy = h * 0.62, r = 122;
    const start = Math.PI * 0.78, sweep = Math.PI * 1.44;
    ctx.lineWidth = 22; ctx.lineCap = 'round';
    ctx.strokeStyle = document.body.classList.contains('theme-light') ? 'rgba(0,0,0,0.1)' : 'rgba(255,255,255,0.12)';
    ctx.beginPath(); ctx.arc(cx, cy, r, start, start + sweep); ctx.stroke();

    const frac = mbps <= 0 ? 0 : Math.min(1, Math.log10(mbps + 1) / 3.0);
    if (frac > 0.005) {
      const grad = ctx.createLinearGradient(cx - r, cy, cx + r, cy);
      grad.addColorStop(0, '#3186ff'); grad.addColorStop(1, '#00b95c');
      ctx.strokeStyle = grad;
      ctx.beginPath(); ctx.arc(cx, cy, r, start, start + sweep * frac); ctx.stroke();
      const ang = start + sweep * frac;
      ctx.fillStyle = '#fff';
      ctx.beginPath(); ctx.arc(cx + r * Math.cos(ang), cy + r * Math.sin(ang), 9, 0, Math.PI * 2); ctx.fill();
    }
  }

  function renderSpeed() {
    const sp = state.speed || { stage: 'IDLE' };
    const tun = state.tunnel;
    const running = ['LOCATING', 'PINGING', 'DOWNLOADING', 'UPLOADING'].includes(sp.stage);
    const t = tr();

    $('speedEngineLabel').textContent = sp.engineLabel || (isFa() ? 'خودکار (Cloudflare / NDT7 / CDN)' : 'Auto (Cloudflare / NDT7 / CDN)');
    $('speedRouteTitle').textContent = tun.phase === 'CONNECTED'
      ? `${isFa() ? 'از طریق VPN:' : 'Via VPN:'} ${tun.activeProfileName} (${tun.routeMode})`
      : (tun.phase === 'KILL_SWITCH_HOLD' ? (isFa() ? 'Kill Switch فعال (مسدود)' : 'Kill Switch Hold') : (isFa() ? 'اتصال مستقیم (بدون VPN)' : 'Direct Internet (VPN Off)'));
    $('speedRouteMeta').textContent = `IP: ${sp.exitIp || tun.exitIp || '—'}${sp.city ? ' · ' + sp.city : ''}${sp.country ? ', ' + sp.country : ''}`;

    const val = (sp.stage === 'DOWNLOADING' || sp.stage === 'UPLOADING') ? sp.currentMbps : 0;
    drawGauge(val, sp.stage);
    $('gaugeValue').textContent = running && val > 0 ? val.toFixed(val >= 10 ? 1 : 2) : (sp.stage === 'COMPLETED' ? 'OK' : '—');
    $('speedStage').textContent = sp.stage === 'ERROR' ? (sp.error || 'Error') : sp.stage;
    $('speedStartBtn').textContent = running ? t.speedStop : (sp.stage === 'COMPLETED' || sp.stage === 'ERROR' ? t.speedAgain : t.speedStart);
    $('speedStartBtn').classList.toggle('danger', running);
    $('speedDisconnectDirectBtn').hidden = !(!running && sp.stage === 'ERROR' && (tun.phase === 'CONNECTED' || tun.phase === 'KILL_SWITCH_HOLD'));

    $('spdDl').textContent = sp.downloadMbps > 0 ? sp.downloadMbps.toFixed(1) : '—';
    $('spdUl').textContent = sp.uploadMbps > 0 ? sp.uploadMbps.toFixed(1) : '—';
    $('spdPing').textContent = sp.pingMs != null ? sp.pingMs.toFixed(1) + ' ms' : '—';
    $('spdJitter').textContent = sp.jitterMs != null ? sp.jitterMs.toFixed(1) + ' ms' : '—';
    $('spdLoss').textContent = sp.packetLossPercent != null ? sp.packetLossPercent.toFixed(2) + '%' : '—';
    const totB = (sp.bytesDownloaded || 0) + (sp.bytesUploaded || 0);
    $('spdBytes').hidden = totB <= 0;
    $('spdBytes').textContent = (isFa() ? 'حجم واقعی مصرف‌شده: ' : 'Actual test bytes: ') + fmtBytes(totB);

    const hist = state.preferences.speedTestHistory || [];
    $('speedHistoryTitle').textContent = `${isFa() ? 'تاریخچه تست‌ها' : 'Test History'} (${hist.length})`;
    $('speedHistoryList').innerHTML = hist.map((h) => `
      <div class="glass-card" style="padding:10px 12px" dir="ltr">
        <div class="row-between"><strong style="color:${h.vpnActive ? 'var(--green)' : 'var(--blue)'};font-size:12px">${escapeHtml(h.routeLabel)}</strong><span class="sub-xs">${new Date(h.timestampMs).toLocaleString()}</span></div>
        <div class="row-between" style="margin-top:4px"><strong class="blue">↓ ${h.downloadMbps} Mbps</strong><strong class="green">↑ ${h.uploadMbps > 0 ? h.uploadMbps + ' Mbps' : '—'}</strong><span class="sub-xs">${h.pingMs != null ? h.pingMs.toFixed(0) + ' ms' : '—'}</span></div>
        <div class="sub-xs">${escapeHtml(h.engineLabel)} · ${escapeHtml(h.serverName)} ${h.exitIp ? '· ' + h.exitIp : ''}</div>
      </div>`).join('');
  }

  $('speedStartBtn').onclick = async () => {
    const running = ['LOCATING', 'PINGING', 'DOWNLOADING', 'UPLOADING'].includes(state.speed?.stage);
    if (running) { await api('/api/speedtest/stop', {}); refreshState(); return; }
    try {
      await api('/api/speedtest/start', { serverId: selectedSpeedServerId, customUrl: state.preferences.speedTestCustomServer || '', duration: 6 });
    } catch (e) { toast(e.message); }
    refreshState();
  };
  $('speedDisconnectDirectBtn').onclick = async () => {
    await api('/api/disconnect', {});
    toast(isFa() ? 'VPN قطع شد؛ آماده تست مستقیم اینترنت' : 'VPN disconnected; ready for direct test');
    refreshState();
  };
  $('speedClearHistoryBtn').onclick = async () => { await api('/api/speedtest/clear-history', {}); refreshState(); };
  $('speedServerCard').onclick = () => {
    const srvs = state.speedServers || [];
    openModal(`<h3>${isFa() ? 'انتخاب سرور تست سرعت' : 'Speed Test Server'}</h3>
      <div class="drawer-items">
        <button class="drawer-item" data-sid="auto">${isFa() ? 'خودکار — بهترین سرور (Cloudflare / NDT7 / CDN)' : 'Auto (Cloudflare / NDT7 / CDN)'}</button>
        ${srvs.map((s) => `<button class="drawer-item" data-sid="${s.id}">${escapeHtml(s.city || s.machine)} · ${s.provider.toUpperCase()}</button>`).join('')}
      </div>
      <div class="field-group"><label>Custom NDT7 URL</label><input id="spdCustom" class="glass-input" dir="ltr" value="${escapeHtml(state.preferences.speedTestCustomServer || '')}" placeholder="wss://ndt.example.com:443"></div>
      <div class="row-between"><button class="outline-btn" id="spMLab">${isFa() ? 'دریافت M-Lab (با رضایت)' : 'Fetch M-Lab'}</button><button class="primary-btn" id="spSave">${tr().save}</button></div>`,
      (box) => {
        box.querySelectorAll('[data-sid]').forEach((b) => {
          b.onclick = async () => {
            selectedSpeedServerId = b.dataset.sid;
            $('speedServerLabel').textContent = b.textContent;
            await api('/api/prefs', { ...state.preferences, speedTestCustomServer: '' });
            closeModal(); refreshState();
          };
        });
        box.querySelector('#spMLab').onclick = async () => {
          await api('/api/prefs', { ...state.preferences, mlabConsentGiven: true });
          const r = await api('/api/speedtest/discover', {});
          toast(r.ok ? `Found ${r.found} M-Lab servers` : (r.error || 'M-Lab unavailable; Cloudflare fallback ready'));
          closeModal(); refreshState();
        };
        box.querySelector('#spSave').onclick = async () => {
          await api('/api/prefs', { ...state.preferences, speedTestCustomServer: box.querySelector('#spdCustom').value.trim() });
          closeModal(); refreshState();
        };
      });
  };
  $('speedCompareBtn').onclick = () => {
    const hist = state.preferences.speedTestHistory || [];
    const vpnR = hist.find((h) => h.vpnActive);
    const dirR = hist.find((h) => !h.vpnActive);
    openModal(`<h3>${isFa() ? 'مقایسه VPN و مستقیم' : 'Compare VPN vs Direct'}</h3>
      <p class="sub-xs">${isFa() ? 'برنامه هرگز VPN را به‌صورت خودکار قطع نمی‌کند.' : 'Never auto-disconnects your VPN.'}</p>
      <div class="glass-card sub-sm" dir="ltr">VPN: ${vpnR ? `↓${vpnR.downloadMbps} ↑${vpnR.uploadMbps} Mbps (${vpnR.pingMs?.toFixed(0) ?? '—'}ms)` : '—'}</div>
      <div class="glass-card sub-sm" dir="ltr">Direct: ${dirR ? `↓${dirR.downloadMbps} ↑${dirR.uploadMbps} Mbps (${dirR.pingMs?.toFixed(0) ?? '—'}ms)` : '—'}</div>
      ${state.tunnel.phase === 'CONNECTED' ? `<button class="outline-btn warn-btn" id="cmpDisc">${isFa() ? 'قطع VPN برای تست مستقیم' : 'Disconnect for Direct Test'}</button>` : ''}`,
      (box) => {
        if (box.querySelector('#cmpDisc')) box.querySelector('#cmpDisc').onclick = async () => { closeModal(); await api('/api/disconnect', {}); refreshState(); };
      });
  };

  // Settings
  function renderSettings() {
    const p = state.preferences;
    $('setLang').value = p.language;
    $('setTheme').value = p.themeMode;
    $('setMatte').checked = !!p.matteLowPowerMode;
    $('setKillSwitch').checked = !!p.killSwitchHold;
    $('setTunAdmin').checked = !!p.useTunWhenAdmin;
    $('setIpv6').value = p.ipv6Mode;
    $('setDns').value = p.globalDns || '';
    $('setMtu').value = p.globalMtu || 1420;
    $('sysInfoLine').textContent = `${state.appName} v${state.appVersion} · sing-box ${state.singBoxVer} · ${state.os}/${state.arch} · elevated=${state.elevated}`;
  }

  async function savePrefsPatch(patch) {
    await api('/api/prefs', { ...state.preferences, ...patch });
    refreshState();
  }
  $('setLang').onchange = (e) => savePrefsPatch({ language: e.target.value });
  $('setTheme').onchange = (e) => savePrefsPatch({ themeMode: e.target.value });
  $('setMatte').onchange = (e) => savePrefsPatch({ matteLowPowerMode: e.target.checked });
  $('setKillSwitch').onchange = (e) => savePrefsPatch({ killSwitchHold: e.target.checked });
  $('setTunAdmin').onchange = (e) => savePrefsPatch({ useTunWhenAdmin: e.target.checked });
  $('setIpv6').onchange = (e) => savePrefsPatch({ ipv6Mode: e.target.value });
  $('setDns').onchange = (e) => savePrefsPatch({ globalDns: e.target.value });
  $('setMtu').onchange = (e) => savePrefsPatch({ globalMtu: Number(e.target.value) || 1420 });

  async function refreshLogs() {
    try {
      const r = await api('/api/logs');
      $('logsPre').textContent = (r.logs || []).map((l) => `[${l.timestamp}] ${l.level}/${l.tag}: ${l.message}`).join('\n') || '(no logs yet)';
    } catch {}
  }
  $('refreshLogsBtn').onclick = refreshLogs;
  $('wipeVaultBtn').onclick = async () => {
    openModal(`<h3>${isFa() ? 'پاکسازی کامل؟' : 'Wipe Vault?'}</h3><div class="row-between"><button class="outline-btn" id="wNo">${tr().cancel}</button><button class="primary-btn danger" id="wOk">Wipe</button></div>`, (box) => {
      box.querySelector('#wNo').onclick = closeModal;
      box.querySelector('#wOk').onclick = async () => { await api('/api/vault/wipe', {}); closeModal(); refreshState(); };
    });
  };

  refreshState();
  setInterval(refreshState, 900);
})();
