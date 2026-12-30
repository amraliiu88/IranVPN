/* Iran VPN Web Console — PRISM Obsidian Glass inspired UI
 * Pure Vanilla JS. Honest browser companion: manages, parses, validates,
 * edits, backs up, and previews multi-protocol configs in localStorage.
 * Browsers cannot create OS-level VPN/TUN interfaces directly. */
(function () {
  "use strict";

  const STORE_KEY = "iranvpn_web_console_v2";
  const SESSION_SPLASH = "iranvpn_web_splash_seen";

  const PROTO_META = {
    VLESS: { code: "VL", color: "#5cc8f0", port: 443 },
    VMESS: { code: "VM", color: "#8b7bff", port: 443 },
    TROJAN: { code: "TR", color: "#f5b544", port: 443 },
    SHADOWSOCKS: { code: "SS", color: "#3dd68c", port: 8388 },
    HYSTERIA2: { code: "H2", color: "#ff7f8f", port: 443 },
    TUIC: { code: "TU", color: "#6a8cff", port: 443 },
    WIREGUARD: { code: "WG", color: "#e05b5b", port: 51820 },
    OPENVPN: { code: "OV", color: "#f2994a", port: 1194 },
    OPENCONNECT: { code: "OC", color: "#4fd3ee", port: 443 },
    SSH: { code: "SH", color: "#a3a7b5", port: 22 },
    SOCKS5: { code: "S5", color: "#46d99c", port: 1080 },
    HTTP_PROXY: { code: "HT", color: "#888da1", port: 8080 },
    MTPROTO: { code: "MT", color: "#2fcbe6", port: 443 }
  };

  const ACCENTS = [
    { key: "emerald", en: "Emerald", fa: "زمردی", dark: "#2fc489", light: "#087f53", onDark: "#04150e" },
    { key: "prism", en: "Prism", fa: "منشور", dark: "#6461f2", light: "#5653ea", onDark: "#ffffff" },
    { key: "cyan", en: "Cyan", fa: "فیروزه‌ای", dark: "#36c5e6", light: "#0b7fa0", onDark: "#03141b" },
    { key: "amber", en: "Amber", fa: "کهربایی", dark: "#f2b54a", light: "#a86200", onDark: "#1a1203" },
    { key: "rose", en: "Rose", fa: "رز", dark: "#d03a64", light: "#cf3760", onDark: "#ffffff" },
    { key: "graphite", en: "Graphite", fa: "گرافیت", dark: "#e6e8ee", light: "#1f2229", onDark: "#111318" }
  ];

  const ICONS = {
    home: '<path d="M3 10.5L12 3l9 7.5M5.5 9.2V20a1 1 0 0 0 1 1h3.5v-5.5a1 1 0 0 1 1-1h2a1 1 0 0 1 1 1V21h3.5a1 1 0 0 0 1-1V9.2"/>',
    servers: '<path d="M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6zm0 9a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-3zm4-7.5h.01M8 16.5h.01M12 7.5h5M12 16.5h5"/>',
    speed: '<path d="M12 14l4-4M3.34 17a10 10 0 1 1 17.32 0"/>',
    settings: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9c.26.6.85 1 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/>',
    power: '<path d="M12 3v8.5M6.8 6.4a8 8 0 1 0 10.4 0"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    search: '<circle cx="11" cy="11" r="8"/><path d="M21 21l-4.35-4.35"/>',
    shield: '<path d="M12 3l7.5 3v5.5c0 5.05-3.2 8.45-7.5 9.8-4.3-1.35-7.5-4.75-7.5-9.8V6L12 3zm-3 9.2l2.1 2.1L15.4 10"/>',
    sliders: '<path d="M4 6h9M17 6h3M4 12h3M11 12h9M4 18h11M19 18h1M15 4v4M9 10v4M17 16v4"/>',
    moreV: '<circle cx="12" cy="5.5" r="1"/><circle cx="12" cy="12" r="1"/><circle cx="12" cy="18.5" r="1"/>',
    menu: '<path d="M4 7h16M4 12h16M4 17h16"/>',
    sun: '<circle cx="12" cy="12" r="4.5"/><path d="M12 2.5v2M12 19.5v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2.5 12h2M19.5 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>',
    moon: '<path d="M20.5 14.5A8.5 8.5 0 0 1 9.5 3.5a8.5 8.5 0 1 0 11 11z"/>',
    x: '<path d="M6 6l12 12M18 6L6 18"/>',
    check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>',
    chevR: '<path d="M9 6l6 6-6 6"/>',
    chevL: '<path d="M15 6l-6 6 6 6"/>',
    star: '<path d="M12 3l2.7 5.5 6.1.9-4.4 4.3 1 6.1L12 16.9 6.6 19.8l1-6.1-4.4-4.3 6.1-.9L12 3z"/>',
    edit: '<path d="M12 20h9M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z"/>',
    copy: '<rect x="9" y="9" width="12" height="12" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/>',
    trash: '<path d="M4 7h16M10 11v6M14 11v6M6 7l1 12a2 2 0 0 0 2 2h6a2 2 0 0 0 2-2l1-12M9 7V4h6v3"/>',
    bolt: '<path d="M13 2L4.5 13.5H11L10 22l9.5-11.5H13L13 2z"/>',
    list: '<path d="M8 6h12M8 12h12M8 18h12M4 6h.01M4 12h.01M4 18h.01"/>',
    grid: '<rect x="4" y="4" width="6.5" height="6.5"/><rect x="13.5" y="4" width="6.5" height="6.5"/><rect x="4" y="13.5" width="6.5" height="6.5"/><rect x="13.5" y="13.5" width="6.5" height="6.5"/>',
    download: '<path d="M12 3v12m0 0l-4.5-4.5M12 15l4.5-4.5M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2"/>',
    upload: '<path d="M12 15V3m0 0L7.5 7.5M12 3l4.5 4.5M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2"/>',
    clipboard: '<path d="M9 4h6a1 1 0 0 1 1 1v1H8V5a1 1 0 0 1 1-1zm-1 2H6a2 2 0 0 0-2 2v11a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-2"/>',
    info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v4.5M12 8.2h.01"/>',
    file: '<path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8l-5-5zm0 0v5h5"/>'
  };

  function svg(name, size = 16, filled = false) {
    const f = filled ? ' style="fill:currentColor"' : "";
    return `<svg class="icon" width="${size}" height="${size}" viewBox="0 0 24 24" aria-hidden="true"${f}>${ICONS[name] || ICONS.info}</svg>`;
  }

  const I18N = {
    en: {
      appName: "Iran VPN",
      home: "Home", configs: "Configs", speed: "Speed Test", settings: "Settings",
      workspace: "Workspace", addConfig: "Add Config", search: "Search configs...",
      advanced: "Advanced", advancedMode: "Advanced Mode",
      advHint: "Show DNS, MTU, LAN bypass, quota, backups & browser diagnostics",
      homeSub: "Calm web companion for organizing multi-protocol VPN profiles",
      webOnlyBanner: "Web Console: browsers cannot create OS-level VPN tunnels directly. Use the native app for real encrypted routing.",
      getApps: "Download App",
      browserReady: "Browser Ready",
      disconnected: "Not Tunneling",
      connectingNote: "Web console cannot start OS tunnel — use Desktop or Android app",
      fullTunnel: "Full Tunnel",
      fullTunnelSub: "Default policy saved for native app export",
      proxyOnlySub: "Proxy-only policy saved for native app export",
      ping: "Last Ping", exitIp: "Tunnel IP", used: "Tracked Quota",
      noServer: "No config selected", noServerSub: "Click to choose or import a profile",
      all: "All", healthy: "Healthy", fav: "Favorites",
      manageAll: "Manage All", loadSamples: "Load Sample Set",
      emptyConfigs: "No configs yet — paste a link, import a file, or add manually.",
      startTest: "Run Browser Probe", stopTest: "Stop",
      speedSub: "Measures real browser HTTP timing to Cloudflare Edge when reachable (no fake numbers).",
      dl: "Download", ul: "Upload", latency: "Latency", status: "Status",
      history: "Recent Probes", noHistory: "No browser probes run yet.",
      appearance: "Appearance", themeLight: "Light", themeDark: "Obsidian Dark", themeMatte: "Matte (No Blur)",
      accent: "Accent Colour", language: "Language", density: "Row Density",
      comfortable: "Comfortable", compact: "Compact", reduceMotion: "Reduce Motion",
      protection: "Defaults", killSwitch: "Kill Switch Hold (default preference)",
      autoReconnect: "Auto Reconnect (default preference)",
      netTuning: "Network Tuning (Advanced)", dns: "Global DNS", mtu: "Global MTU", bypassLan: "Bypass LAN",
      backupTitle: "Backup & Data (Advanced)", exportJson: "Export JSON", restoreJson: "Import JSON", wipe: "Clear Local Data",
      liveProbe: "BROWSER PROBE",
      save: "Save", cancel: "Cancel", delete: "Delete", edit: "Edit", dup: "Duplicate", favToggle: "Favorite",
      pasteBtn: "Paste / URI Import", manualBtn: "Add Manually", fileBtn: "Import File (.conf/.ovpn/.json)",
      displayName: "Display Name", serverHost: "Server Host / IP", port: "Port", protocol: "Protocol",
      username: "Username", password: "Password", sni: "SNI / Host", transport: "Transport", tls: "TLS",
      quotaTitle: "Data Usage Limit", quotaLimit: "Limit",
      requiredErr: "Server host is required."
    },
    fa: {
      appName: "ایران وی‌پی‌ان",
      home: "خانه", configs: "کانفیگ‌ها", speed: "تست سرعت", settings: "تنظیمات",
      workspace: "فضای کاری", addConfig: "افزودن کانفیگ", search: "جست‌وجوی کانفیگ...",
      advanced: "پیشرفته", advancedMode: "حالت پیشرفته (Advanced Mode)",
      advHint: "نمایش DNS، MTU، شبکه محلی، سهمیه، پشتیبان‌گیری و جزئیات فنی",
      homeSub: "رابط وب خلوت برای مدیریت، بررسی و آماده‌سازی کانفیگ‌های VPN",
      webOnlyBanner: "کنسول وب: مرورگر امکان ساخت تونل VPN سیستم‌عامل را ندارد؛ برای اتصال واقعی از نسخه دسکتاپ یا اندروید استفاده کنید.",
      getApps: "دانلود برنامه",
      browserReady: "آماده در مرورگر",
      disconnected: "بدون تونل سیستم",
      connectingNote: "تونل واقعی در مرورگر فعال نمی‌شود — نسخه دسکتاپ یا اندروید را اجرا کنید",
      fullTunnel: "Full Tunnel",
      fullTunnelSub: "سیاست پیش‌فرض برای خروجی نسخه بومی",
      proxyOnlySub: "حالت پروکسی فقط برای برنامه‌های سازگار",
      ping: "آخرین پینگ", exitIp: "IP تونل", used: "مصرف ثبت‌شده",
      noServer: "کانفیگی انتخاب نشده", noServerSub: "برای انتخاب یا افزودن کلیک کنید",
      all: "همه", healthy: "سالم", fav: "علاقه‌مندی",
      manageAll: "مدیریت همه", loadSamples: "بارگذاری نمونه نمایشی",
      emptyConfigs: "هنوز کانفیگی ثبت نشده — لینک را بچسبانید، فایل وارد کنید یا دستی بسازید.",
      startTest: "شروع تست مرورگر", stopTest: "توقف",
      speedSub: "اندازه‌گیری واقعی زمان‌سنجی HTTP مرورگر در صورت دسترسی شبکه (بدون عدد ساختگی).",
      dl: "دانلود", ul: "آپلود", latency: "تأخیر", status: "وضعیت",
      history: "نتایج اخیر", noHistory: "هنوز تستی انجام نشده است.",
      appearance: "ظاهر", themeLight: "روشن", themeDark: "تاریک Obsidian", themeMatte: "مات (بدون Blur)",
      accent: "رنگ تاکیدی (Accent)", language: "زبان", density: "تراکم فهرست",
      comfortable: "راحت", compact: "فشرده", reduceMotion: "کاهش انیمیشن",
      protection: "تنظیمات پایه", killSwitch: "قفل Kill Switch (پیش‌فرض)",
      autoReconnect: "اتصال مجدد خودکار (پیش‌فرض)",
      netTuning: "تنظیمات تخصصی شبکه", dns: "DNS سراسری", mtu: "MTU سراسری", bypassLan: "عبور مستقیم شبکه محلی",
      backupTitle: "پشتیبان‌گیری و داده‌ها", exportJson: "خروجی JSON", restoreJson: "ورود JSON", wipe: "پاک کردن داده‌های محلی",
      liveProbe: "پروب مرورگر",
      save: "ذخیره", cancel: "انصراف", delete: "حذف", edit: "ویرایش", dup: "تکثیر", favToggle: "علاقه‌مندی",
      pasteBtn: "وارد کردن لینک / متن", manualBtn: "افزودن دستی", fileBtn: "وارد کردن فایل (.conf/.ovpn/.json)",
      displayName: "نام نمایشی", serverHost: "آدرس سرور", port: "پورت", protocol: "پروتکل",
      username: "نام کاربری", password: "رمز عبور", sni: "SNI / Host", transport: "Transport", tls: "TLS",
      quotaTitle: "محدودیت مصرف داده", quotaLimit: "سقف",
      requiredErr: "آدرس سرور الزامی است."
    }
  };

  const DEFAULT_STATE = {
    lang: "en",
    theme: "dark", // dark | light | matte
    accent: "emerald",
    density: "comfortable", // comfortable | compact
    reduceMotion: false,
    advanced: false,
    fullTunnel: true,
    killSwitch: true,
    autoReconnect: true,
    bypassLan: true,
    dns: "1.1.1.1,9.9.9.9",
    mtu: 1420,
    selectedId: "",
    tab: "home",
    filter: "all",
    sort: "recent",
    search: "",
    profiles: [],
    speedHistory: [],
    spark: [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]
  };

  let state = loadState();
  let speedAbort = null;
  let toastTimer = null;
  let searchExpanded = false;
  let multiSelect = false;
  const selectedIds = new Set();
  let speedAdv = false;
  let customSpeedUrl = "";

  function loadState() {
    try {
      const raw = localStorage.getItem(STORE_KEY);
      if (raw) return { ...DEFAULT_STATE, ...JSON.parse(raw) };
    } catch {}
    return { ...DEFAULT_STATE };
  }
  function saveState() {
    try { localStorage.setItem(STORE_KEY, JSON.stringify(state)); } catch {}
  }
  function t(k) { return (I18N[state.lang] || I18N.en)[k] || k; }
  function esc(s) {
    return String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  }
  function uid() { return Math.random().toString(36).slice(2, 10) + Date.now().toString(36).slice(-4); }
  function fmtBytes(b) {
    if (!b || b < 1024) return `${Math.max(0, b || 0)} B`;
    if (b < 1048576) return `${(b / 1024).toFixed(1)} KB`;
    if (b < 1073741824) return `${(b / 1048576).toFixed(1)} MB`;
    return `${(b / 1073741824).toFixed(2)} GB`;
  }

  function applyThemeAttrs() {
    const html = document.documentElement;
    html.setAttribute("data-theme", state.theme === "light" ? "light" : "dark");
    html.setAttribute("data-accent", state.accent);
    html.setAttribute("lang", state.lang);
    html.setAttribute("dir", state.lang === "fa" ? "rtl" : "ltr");
    html.classList.toggle("no-blur", state.theme === "matte");
    html.classList.toggle("reduce-motion", !!state.reduceMotion);
  }

  function toast(msg, isErr = false) {
    const el = document.getElementById("toast");
    el.className = "toast glass glass-strong" + (isErr ? " is-err" : "");
    el.innerHTML = `${svg(isErr ? "info" : "check", 16)}<span>${esc(msg)}</span>`;
    el.classList.remove("hidden");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.add("hidden"), 4000);
  }

  function openModal(title, bodyHtml, footHtml = "") {
    document.getElementById("modalTitle").textContent = title;
    document.getElementById("modalBody").innerHTML = bodyHtml;
    const foot = document.getElementById("modalFoot");
    foot.innerHTML = footHtml;
    foot.classList.toggle("hidden", !footHtml);
    document.getElementById("modalScrim").classList.remove("hidden");
  }
  function closeModal() { document.getElementById("modalScrim").classList.add("hidden"); }

  /* ---------- Real Multi-Protocol Parser ---------- */
  function parseInput(raw) {
    const text = (raw || "").trim();
    if (!text) return [];
    const results = [];

    // WireGuard .conf
    if (/\[Interface\]/i.test(text) && /\[Peer\]/i.test(text)) {
      const ep = (text.match(/Endpoint\s*=\s*([^\s:]+):(\d+)/i) || []);
      const pk = (text.match(/PrivateKey\s*=\s*(\S+)/i) || [])[1] || "";
      const pub = (text.match(/PublicKey\s*=\s*(\S+)/i) || [])[1] || "";
      const dns = (text.match(/DNS\s*=\s*([^\r\n]+)/i) || [])[1] || "";
      if (ep[1]) {
        results.push({ id: uid(), name: `WireGuard ${ep[1]}`, protocol: "WIREGUARD", server: ep[1], port: Number(ep[2]) || 51820, privateKey: pk, publicKey: pub, dns: dns.trim(), tls: false, transport: "udp", quotaEnabled: false, quotaLimit: 50, quotaUnit: "GB", usedBytes: 0, fav: false, updatedAt: Date.now() });
        return results;
      }
    }

    // OpenVPN .ovpn
    if (/\bremote\s+\S+/i.test(text) && /(^|\n)\s*(client|dev\s+tun)/i.test(text)) {
      const rem = (text.match(/remote\s+(\S+)\s*(\d+)?/i) || []);
      const proto = (/proto\s+tcp/i.test(text)) ? "tcp" : "udp";
      if (rem[1]) {
        results.push({ id: uid(), name: `OpenVPN ${rem[1]}`, protocol: "OPENVPN", server: rem[1], port: Number(rem[2]) || 1194, transport: proto, tls: false, quotaEnabled: false, quotaLimit: 50, quotaUnit: "GB", usedBytes: 0, fav: false, updatedAt: Date.now() });
        return results;
      }
    }

    // Line-by-line URIs
    const lines = text.split(/\r?\n/).map(l => l.trim()).filter(Boolean);
    for (const line of lines) {
      try {
        if (/^vmess:\/\//i.test(line)) {
          const obj = JSON.parse(atob(line.slice(8).replace(/-/g, "+").replace(/_/g, "/")));
          if (obj.add) results.push({ id: uid(), name: obj.ps || `VMess ${obj.add}`, protocol: "VMESS", server: obj.add, port: Number(obj.port) || 443, uuid: obj.id || "", transport: obj.net || "tcp", tls: obj.tls === "tls", sni: obj.sni || obj.host || "", quotaEnabled: false, quotaLimit: 50, quotaUnit: "GB", usedBytes: 0, fav: false, updatedAt: Date.now() });
        } else if (/^(vless|trojan|hy2|hysteria2|tuic|ssh|socks5|http|https):\/\//i.test(line)) {
          const u = new URL(line);
          const scheme = u.protocol.replace(":", "").toLowerCase();
          const proto = scheme === "vless" ? "VLESS" : scheme === "trojan" ? "TROJAN" : (scheme === "hy2" || scheme === "hysteria2") ? "HYSTERIA2" : scheme === "tuic" ? "TUIC" : scheme === "ssh" ? "SSH" : scheme === "socks5" ? "SOCKS5" : "HTTP_PROXY";
          const label = decodeURIComponent(u.hash.slice(1) || `${proto} ${u.hostname}`);
          results.push({ id: uid(), name: label, protocol: proto, server: u.hostname, port: Number(u.port) || PROTO_META[proto]?.port || 443, username: decodeURIComponent(u.username || ""), password: decodeURIComponent(u.password || ""), uuid: proto === "VLESS" ? decodeURIComponent(u.username || "") : "", transport: u.searchParams.get("type") || "tcp", tls: u.searchParams.get("security") === "tls" || u.searchParams.get("security") === "reality" || scheme === "https", sni: u.searchParams.get("sni") || u.searchParams.get("host") || "", quotaEnabled: false, quotaLimit: 50, quotaUnit: "GB", usedBytes: 0, fav: false, updatedAt: Date.now() });
        } else if (/^ss:\/\//i.test(line)) {
          const hashIdx = line.indexOf("#");
          const label = hashIdx > -1 ? decodeURIComponent(line.slice(hashIdx + 1)) : "";
          const core = (hashIdx > -1 ? line.slice(5, hashIdx) : line.slice(5));
          const atIdx = core.lastIndexOf("@");
          const hostPart = atIdx > -1 ? core.slice(atIdx + 1) : core;
          const [host, portStr] = hostPart.split(":");
          if (host) results.push({ id: uid(), name: label || `SS ${host}`, protocol: "SHADOWSOCKS", server: host, port: Number(portStr) || 8388, transport: "tcp", tls: false, quotaEnabled: false, quotaLimit: 50, quotaUnit: "GB", usedBytes: 0, fav: false, updatedAt: Date.now() });
        } else if (/^(npvs1:|npvt1:|NPVS)/i.test(line) || /\.(npvt|npvs)$/i.test(line) || (line.includes('"AppKey"') && line.startsWith('{'))) {
          toast("Encrypted/proprietary NPV Tunnel format (.npvt/.npvs/npvs1:/npvt1:) has no public specification.", true);
        } else if (/t\.me\/(proxy|socks)/i.test(line)) {
          const u = new URL(line.startsWith("http") ? line : "https://" + line);
          const host = u.searchParams.get("server");
          if (host) results.push({ id: uid(), name: u.pathname.includes("socks") ? `TG SOCKS ${host}` : `MTProto ${host}`, protocol: u.pathname.includes("socks") ? "SOCKS5" : "MTPROTO", server: host, port: Number(u.searchParams.get("port")) || 443, secret: u.searchParams.get("secret") || "", quotaEnabled: false, quotaLimit: 50, quotaUnit: "GB", usedBytes: 0, fav: false, updatedAt: Date.now() });
        }
      } catch {}
    }
    return results;
  }

  /* ---------- Rendering ---------- */
  function renderChrome() {
    applyThemeAttrs();
    document.querySelectorAll('[data-i18n="appName"]').forEach(el => el.textContent = t("appName"));
    document.querySelector('[data-i18n="liveProbe"]').textContent = t("liveProbe");
    document.getElementById("modalClose").innerHTML = svg("x", 16);
    document.getElementById("btnAddTop").innerHTML = `${svg("plus", 14)}<span>${esc(t("addConfig"))}</span>`;
    document.getElementById("btnAdvTop").innerHTML = `${svg("sliders", 13)}<span>${esc(t("advanced"))}</span>`;
    document.getElementById("btnAdvTop").classList.toggle("is-on", state.advanced);
    document.getElementById("btnThemeQuick").innerHTML = svg(state.theme === "light" ? "moon" : "sun", 15);
    document.getElementById("btnAdvQuick").innerHTML = svg("sliders", 15);
    document.getElementById("btnAdvQuick").classList.toggle("is-on", state.advanced);

    const navItems = [
      { id: "home", icon: "home", label: t("home") },
      { id: "configs", icon: "servers", label: t("configs"), count: state.profiles.length },
      { id: "speed", icon: "speed", label: t("speed") }
    ];
    document.getElementById("sideNav").innerHTML = navItems.map(n => `
      <button class="side-item" data-tab="${n.id}" aria-current="${state.tab === n.id ? "page" : "false"}">
        ${svg(n.icon, 16)}<span class="side-item__label truncate">${esc(n.label)}</span>
        ${n.count !== undefined ? `<span class="side-item__count tnum">${n.count}</span>` : ""}
      </button>
    `).join("") + `
      <div class="side-sep"></div>
      <div class="side-section">${esc(t("workspace"))}</div>
      <button class="side-item" data-tab="settings" aria-current="${state.tab === "settings" ? "page" : "false"}">
        ${svg("settings", 16)}<span class="side-item__label truncate">${esc(t("settings"))}</span>
      </button>`;

    document.getElementById("bottomNav").innerHTML = [...navItems, { id: "settings", icon: "settings", label: t("settings") }]
      .map(n => `<button data-tab="${n.id}" aria-current="${state.tab === n.id ? "page" : "false"}">${svg(n.icon, 17)}<span>${esc(n.label)}</span></button>`)
      .join("");

    document.querySelectorAll("[data-tab]").forEach(b => b.addEventListener("click", () => {
      state.tab = b.dataset.tab; saveState(); renderAll();
    }));

    document.getElementById("sideStatusText").textContent = t("browserReady");
    document.getElementById("barLeft").textContent = `${state.fullTunnel ? "Full Tunnel" : "Proxy Only"} · ${state.profiles.length} configs · Web Console (no OS tunnel)`;
    document.getElementById("barRight").textContent = `Iran VPN v2.2.1 Web${state.advanced ? " · ADV" : ""}`;
    renderMiniSpark();
  }

  function renderMiniSpark() {
    const arr = state.spark.length >= 2 ? state.spark : [0, 0];
    const max = Math.max(10, ...arr) * 1.15;
    const pts = arr.map((v, i) => [+(i * 200 / (arr.length - 1)).toFixed(1), +(37 - Math.min(1, v / max) * 32).toFixed(1)]);
    const lineD = pts.map((p, i) => `${i === 0 ? "M" : "L"}${p[0]},${p[1]}`).join(" ");
    document.getElementById("sparkLine").setAttribute("d", lineD);
    document.getElementById("sparkArea").setAttribute("d", `${lineD} L200,40 L0,40 Z`);
  }

  function renderHome() {
    const sel = state.profiles.find(p => p.id === state.selectedId) || null;
    const meta = sel ? (PROTO_META[sel.protocol] || { code: sel.protocol.slice(0, 2), color: "#888da1" }) : { code: "—", color: "#646979" };
    const chev = state.lang === "fa" ? "chevL" : "chevR";

    document.getElementById("viewHome").innerHTML = `
      <div class="view-head">
        <div>
          <h1 class="view-title">${esc(t("home"))}</h1>
          <p class="view-sub">${esc(t("homeSub"))}</p>
        </div>
      </div>

      <div class="web-notice">
        ${svg("info", 15)}
        <span>${esc(t("webOnlyBanner"))}</span>
        <a href="https://github.com/amraliiu88/IranVPN/releases" target="_blank" rel="noopener noreferrer">${esc(t("getApps"))} →</a>
      </div>

      <div class="home-grid">
        <div class="hero">
          <div class="orb-wrap" id="heroOrb">
            <div class="orb-ring"></div>
            <div class="orb-arc"></div>
            <button class="orb-btn" id="btnOrb" aria-label="Connection status">${svg("power", 48)}</button>
          </div>
          <div class="hero__status">${esc(t("disconnected"))}</div>
          <div class="hero__route">${esc(t("connectingNote"))}</div>
        </div>

        <div class="home-stack">
          <button class="card server-card" id="btnPickServer">
            <div class="proto-tile" style="--c:${meta.color}">${esc(meta.code)}</div>
            <div class="truncate" style="flex:1">
              <div style="font-size:13.5px;font-weight:600" class="truncate">${esc(sel ? sel.name : t("noServer"))}</div>
              <div class="${sel ? "mono" : ""} truncate" style="font-size:11.5px;color:var(--text-tertiary)">${esc(sel ? `${sel.protocol} · ${sel.server}:${sel.port}` : t("noServerSub"))}</div>
            </div>
            ${svg(chev, 16)}
          </button>

          <div class="card setting-row" style="padding:11px 14px">
            <div style="display:flex;align-items:center;gap:11px;min-width:0">
              <div class="proto-tile" style="--c:var(--accent)">${svg("shield", 16)}</div>
              <div class="truncate">
                <div style="font-size:13px;font-weight:600">${esc(t("fullTunnel"))}</div>
                <div style="font-size:11.5px;color:var(--text-tertiary)" class="truncate">${esc(state.fullTunnel ? t("fullTunnelSub") : t("proxyOnlySub"))}</div>
              </div>
            </div>
            <button class="switch" id="swFullTunnel" role="switch" aria-checked="${state.fullTunnel}" aria-label="${esc(t("fullTunnel"))}"></button>
          </div>

          <div class="stats-3">
            <div class="stat-tile"><div class="stat-tile__label">${esc(t("ping"))}</div><div class="stat-tile__val mono tnum">${sel && sel.pingMs ? sel.pingMs + " ms" : "—"}</div></div>
            <div class="stat-tile"><div class="stat-tile__label">${esc(t("exitIp"))}</div><div class="stat-tile__val mono tnum">—</div></div>
            <div class="stat-tile"><div class="stat-tile__label">${esc(t("used"))}</div><div class="stat-tile__val mono tnum">${sel ? fmtBytes(sel.usedBytes || 0) : "0 B"}</div></div>
          </div>

          ${state.advanced && sel ? `
          <div class="card" style="padding:11px 14px;font-size:11.5px;color:var(--text-secondary)">
            <div class="mono">DNS: ${esc(state.dns)} · MTU: ${state.mtu} · Transport: ${esc(sel.transport || "tcp")} · TLS: ${sel.tls ? "ON" : "OFF"}</div>
          </div>` : ""}
        </div>
      </div>`;

    document.getElementById("btnOrb").addEventListener("click", () => {
      openModal(t("appName"), `
        <p style="font-size:13px;color:var(--text-secondary);line-height:1.6">${esc(t("webOnlyBanner"))}</p>
        <div class="menu-list" style="margin-top:6px">
          <a class="menu-row is-primary" style="text-decoration:none" href="https://github.com/amraliiu88/IranVPN/releases/tag/v2.2.1" target="_blank" rel="noopener">${svg("download", 15)}<span>Android · Windows · Linux · macOS (v2.2.1 Pre-release)</span></a>
          <a class="menu-row" style="text-decoration:none" href="https://github.com/amraliiu88/IranVPN/releases/tag/v1.0.3" target="_blank" rel="noopener">${svg("download", 15)}<span>Previous Stable (v1.0.3)</span></a>
        </div>`);
    });
    document.getElementById("btnPickServer").addEventListener("click", openQuickPicker);
    document.getElementById("swFullTunnel").addEventListener("click", () => {
      state.fullTunnel = !state.fullTunnel; saveState(); renderAll();
    });
  }

  function renderConfigs() {
    const q = state.search.trim().toLowerCase();
    let list = [...state.profiles];
    if (q) list = list.filter(p => (p.name + p.protocol + p.server).toLowerCase().includes(q));
    if (state.filter === "healthy") list = list.filter(p => p.pingMs > 0);
    if (state.filter === "fav") list = list.filter(p => p.fav);
    if (state.sort === "name") list.sort((a, b) => a.name.localeCompare(b.name));
    else if (state.sort === "proto") list.sort((a, b) => a.protocol.localeCompare(b.protocol));
    else list.sort((a, b) => (b.fav ? 1 : 0) - (a.fav ? 1 : 0) || (b.updatedAt || 0) - (a.updatedAt || 0));

    document.getElementById("viewConfigs").innerHTML = `
      <div class="view-head">
        <div>
          <h1 class="view-title">${esc(t("configs"))}</h1>
          <p class="view-sub tnum">${state.profiles.length} saved · ${state.profiles.filter(p => p.fav).length} favorites</p>
        </div>
        <div style="display:flex;align-items:center;gap:6px;flex-wrap:wrap">
          <div class="segmented" role="group">
            ${["all", "healthy", "fav"].map(f => `<button data-filter="${f}" aria-pressed="${state.filter === f}">${esc(t(f))}</button>`).join("")}
          </div>
          <button class="icon-btn" id="btnDensToggle" title="Density">${svg(state.density === "compact" ? "grid" : "list", 15)}</button>
          <button class="icon-btn" id="btnManage" title="${esc(t("manageAll"))}">${svg("menu", 15)}</button>
          <button class="icon-btn ${searchExpanded || state.search ? "is-on" : ""}" id="btnSearchToggle" title="${esc(t("search"))}">${svg("search", 15)}</button>
          <button class="btn btn--primary btn--sm" id="btnAddCfg">${svg("plus", 14)}<span>${esc(t("addConfig"))}</span></button>
        </div>
      </div>
      ${searchExpanded || state.search ? `
        <div style="margin:0 0 10px">
          <div class="search-box" style="width:100%;max-width:none;display:flex">
            <span>${svg("search", 14)}</span>
            <input id="inlineCfgSearch" type="search" value="${esc(state.search)}" placeholder="Search name, protocol, or server..." autocomplete="off" style="flex:1" />
            <button class="icon-btn" id="btnClearSearch" style="width:24px;height:24px">${svg("x", 13)}</button>
          </div>
        </div>` : ""}
      ${multiSelect ? `
        <div class="card" style="padding:8px 10px;margin:0 0 10px;display:flex;align-items:center;gap:6px;flex-wrap:wrap">
          <span class="badge badge--ok tnum">Selected: ${selectedIds.size}</span>
          <button class="btn btn--sm" id="msAll">Select All</button>
          <button class="btn btn--sm" id="msClear">Clear</button>
          <button class="btn btn--sm" id="msDup">Remove Duplicates</button>
          <button class="btn btn--danger btn--sm" id="msDel">Delete (${selectedIds.size})</button>
          <button class="btn btn--sm" id="msCancel" style="margin-inline-start:auto">Cancel</button>
        </div>` : ""}
      <div class="configs-list ${state.density === "compact" ? "is-compact" : ""}">
        ${list.length === 0 ? `
          <div class="empty-state">
            <div class="proto-tile" style="--c:var(--text-tertiary);width:44px;height:44px">${svg("servers", 20)}</div>
            <div>${esc(t("emptyConfigs"))}</div>
            <div style="display:flex;gap:8px;flex-wrap:wrap;justify-content:center">
              <button class="btn btn--primary" id="btnEmptyAdd">${svg("plus", 14)}<span>${esc(t("addConfig"))}</span></button>
              <button class="btn" id="btnLoadSamples">${svg("bolt", 14)}<span>${esc(t("loadSamples"))}</span></button>
            </div>
          </div>` : list.map(p => {
            const m = PROTO_META[p.protocol] || { code: p.protocol.slice(0, 2), color: "#888da1" };
            const sel = multiSelect ? selectedIds.has(p.id) : p.id === state.selectedId;
            return `
              <div class="cfg-row ${sel ? "is-selected" : ""}" data-id="${esc(p.id)}">
                ${multiSelect ? `<input type="checkbox" ${selectedIds.has(p.id) ? "checked" : ""} aria-label="Select" />` : `<div class="proto-tile" style="--c:${m.color}">${esc(m.code)}</div>`}
                <div class="cfg-row__info">
                  <div class="cfg-row__name truncate">${esc(p.name)} ${p.fav ? `<span style="color:var(--warning)">${svg("star", 11, true)}</span>` : ""}</div>
                  <div class="cfg-row__meta truncate ${state.advanced ? "mono" : ""}">${esc(p.protocol)} · ${esc(p.server)}${state.advanced ? `:${p.port} · ${esc(p.transport || "tcp")}` : ""}</div>
                </div>
                <span class="badge mono tnum ${p.pingMs ? (p.pingMs < 150 ? "badge--ok" : "badge--warn") : ""}">${p.pingMs ? p.pingMs + " ms" : "—"}</span>
                <button class="icon-btn" data-menu="${esc(p.id)}" aria-label="Actions">${svg("moreV", 15)}</button>
              </div>`;
          }).join("")}
      </div>`;

    document.querySelectorAll("[data-filter]").forEach(b => b.addEventListener("click", () => { state.filter = b.dataset.filter; saveState(); renderConfigs(); }));
    document.getElementById("btnDensToggle").addEventListener("click", () => { state.density = state.density === "compact" ? "comfortable" : "compact"; saveState(); renderConfigs(); });
    document.getElementById("btnManage").addEventListener("click", openManageMenu);
    document.getElementById("btnAddCfg").addEventListener("click", openAddModal);
    document.getElementById("btnSearchToggle").addEventListener("click", () => {
      searchExpanded = !searchExpanded;
      if (!searchExpanded) state.search = "";
      renderConfigs();
      if (searchExpanded) { const el = document.getElementById("inlineCfgSearch"); if (el) el.focus(); }
    });
    const inS = document.getElementById("inlineCfgSearch");
    if (inS) inS.addEventListener("input", e => {
      state.search = e.target.value;
      const pos = e.target.selectionStart;
      renderConfigs();
      const nf = document.getElementById("inlineCfgSearch");
      if (nf) { nf.focus(); try { nf.setSelectionRange(pos, pos); } catch {} }
    });
    const clrS = document.getElementById("btnClearSearch");
    if (clrS) clrS.addEventListener("click", () => { state.search = ""; searchExpanded = false; renderConfigs(); });
    if (multiSelect) {
      document.getElementById("msAll").onclick = () => { list.forEach(p => selectedIds.add(p.id)); renderConfigs(); };
      document.getElementById("msClear").onclick = () => { selectedIds.clear(); renderConfigs(); };
      document.getElementById("msDup").onclick = removeDuplicatesWeb;
      document.getElementById("msDel").onclick = () => {
        if (selectedIds.size === 0) return toast("No configs selected.", true);
        openModal("Delete Selected", `<p style="font-size:13px">Delete ${selectedIds.size} selected config(s)?</p>`,
          `<button class="btn" onclick="document.getElementById('modalScrim').classList.add('hidden')">${esc(t("cancel"))}</button><button class="btn btn--danger" id="cfBulkDel">Delete</button>`);
        document.getElementById("cfBulkDel").onclick = () => {
          const n = selectedIds.size;
          state.profiles = state.profiles.filter(x => !selectedIds.has(x.id));
          if (!state.profiles.some(x => x.id === state.selectedId)) state.selectedId = state.profiles[0]?.id || "";
          selectedIds.clear(); multiSelect = false; saveState(); closeModal(); renderAll();
          toast(`Deleted ${n} config(s).`);
        };
      };
      document.getElementById("msCancel").onclick = () => { selectedIds.clear(); multiSelect = false; renderConfigs(); };
    }
    const ea = document.getElementById("btnEmptyAdd"); if (ea) ea.addEventListener("click", openAddModal);
    const ls = document.getElementById("btnLoadSamples"); if (ls) ls.addEventListener("click", loadSampleProfiles);
    document.querySelectorAll(".cfg-row").forEach(row => row.addEventListener("click", e => {
      if (e.target.closest("[data-menu]")) return;
      const id = row.dataset.id;
      if (multiSelect) {
        if (selectedIds.has(id)) selectedIds.delete(id); else selectedIds.add(id);
        renderConfigs();
        return;
      }
      state.selectedId = id; saveState(); renderAll();
    }));
    document.querySelectorAll("[data-menu]").forEach(btn => btn.addEventListener("click", e => {
      e.stopPropagation();
      const p = state.profiles.find(x => x.id === btn.dataset.menu);
      if (p) openProfileMenu(p);
    }));
  }

  function renderSpeed() {
    const running = !!speedAbort;
    const last = state.speedHistory[0];
    document.getElementById("viewSpeed").innerHTML = `
      <div class="speed-wrap">
        <div class="view-head" style="width:100%;align-items:center">
          <div>
            <h1 class="view-title">${esc(t("speed"))}</h1>
            <p class="view-sub">${esc(t("speedSub"))}</p>
          </div>
          <button class="btn btn--sm btn--pill-adv ${speedAdv ? "is-on" : ""}" id="btnSpeedAdv">${svg("sliders", 13)}<span>${esc(t("advanced"))}</span></button>
        </div>
        <div class="gauge-box">
          <svg viewBox="0 0 220 220" aria-hidden="true">
            <defs>
              <linearGradient id="gArc" x1="0" y1="1" x2="1" y2="0">
                <stop offset="0%" stop-color="var(--accent-solid)"/>
                <stop offset="75%" stop-color="var(--accent-2)"/>
                <stop offset="100%" stop-color="#f2c14e"/>
              </linearGradient>
            </defs>
            <path d="M 48 172 A 88 88 0 1 1 172 172" fill="none" stroke="var(--track-bg)" stroke-width="11" stroke-linecap="round"/>
            <path id="gaugeArc" d="M 48 172 A 88 88 0 1 1 172 172" fill="none" stroke="url(#gArc)" stroke-width="11" stroke-linecap="round" stroke-dasharray="415" stroke-dashoffset="415"/>
          </svg>
          <div class="gauge-center">
            <div class="gauge-val tnum" id="gVal">${last ? last.dl.toFixed(1) : "0.0"}</div>
            <div class="gauge-unit" id="gUnit">Mbps</div>
          </div>
        </div>
        <button class="btn btn--primary btn--lg" id="btnRunSpeed">${svg(running ? "x" : "bolt", 15)}<span>${esc(running ? t("stopTest") : t("startTest"))}</span></button>
        <div class="stats-4" style="width:100%;grid-template-columns:repeat(3,1fr)">
          <div class="stat-tile"><div class="stat-tile__label">${esc(t("dl"))}</div><div class="stat-tile__val mono tnum" id="stDl">${last ? last.dl.toFixed(1) + " Mbps" : "—"}</div></div>
          <div class="stat-tile"><div class="stat-tile__label">${esc(t("ul"))}</div><div class="stat-tile__val mono tnum">—</div></div>
          <div class="stat-tile"><div class="stat-tile__label">${esc(t("latency"))}</div><div class="stat-tile__val mono tnum" id="stLat">${last && last.lat ? last.lat + " ms" : "—"}</div></div>
        </div>
        ${speedAdv ? `
          <div class="card" style="width:100%;display:flex;flex-direction:column;gap:8px">
            <div style="font-size:12px;color:var(--text-secondary)">Route: <strong>Browser Direct</strong> (browsers cannot inspect or override OS VPN routing — your active browser network path is used).</div>
            <div class="field">
              <label>Custom HTTPS Test URL (optional)</label>
              <input id="inCustomSpeed" class="input mono" value="${esc(customSpeedUrl)}" placeholder="https://speed.cloudflare.com/__down?bytes=2000000" />
            </div>
            <div style="font-size:11.5px;color:var(--text-tertiary)">Status: <span id="stNote">${last ? esc(last.note) : "Idle"}</span> · Jitter &amp; Loss are omitted unless actually measured.</div>
          </div>
          <div style="width:100%">
            <div class="section-label">${esc(t("history"))}</div>
            ${state.speedHistory.length === 0 ? `<p style="font-size:12px;color:var(--text-tertiary)">${esc(t("noHistory"))}</p>` : state.speedHistory.slice(0, 6).map(h => `
              <div class="card setting-row" style="padding:9px 13px;margin-bottom:6px">
                <span class="badge">Browser</span>
                <span class="mono tnum" style="font-size:12px">↓ ${h.dl.toFixed(1)} Mbps · ${h.lat ? h.lat + " ms" : "—"}</span>
                <span style="font-size:11px;color:var(--text-tertiary)">${esc(h.ts)}</span>
              </div>`).join("")}
          </div>` : ""}
      </div>`;

    if (last) setGauge(last.dl);
    document.getElementById("btnRunSpeed").addEventListener("click", runBrowserProbe);
    document.getElementById("btnSpeedAdv").addEventListener("click", () => { speedAdv = !speedAdv; renderSpeed(); });
    const cs = document.getElementById("inCustomSpeed");
    if (cs) cs.addEventListener("input", e => { customSpeedUrl = e.target.value.trim(); });
  }

  function setGauge(mbps) {
    const arc = document.getElementById("gaugeArc");
    const val = document.getElementById("gVal");
    if (!arc || !val) return;
    const norm = Math.min(1, Math.log10(1 + Math.max(0, mbps)) / Math.log10(1001));
    arc.setAttribute("stroke-dashoffset", String(415 * (1 - norm)));
    val.textContent = mbps >= 100 ? mbps.toFixed(0) : mbps.toFixed(1);
  }

  async function runBrowserProbe() {
    if (speedAbort) { speedAbort.abort(); speedAbort = null; renderSpeed(); return; }
    speedAbort = new AbortController();
    const signal = speedAbort.signal;
    const note = document.getElementById("stNote");
    if (note) note.textContent = "Probing...";
    document.getElementById("miniPill").textContent = "Live";
    document.getElementById("miniPill").classList.add("live");

    try {
      const target = (customSpeedUrl && /^https:\/\//i.test(customSpeedUrl))
        ? customSpeedUrl
        : "https://speed.cloudflare.com/__down?bytes=2000000";
      const t0 = performance.now();
      await fetch("https://speed.cloudflare.com/cdn-cgi/trace", { signal, cache: "no-store" });
      const lat = Math.round(performance.now() - t0);
      const d0 = performance.now();
      const resp = await fetch(target, { signal, cache: "no-store" });
      const buf = await resp.arrayBuffer();
      const sec = Math.max(0.05, (performance.now() - d0) / 1000);
      const mbps = (buf.byteLength * 8) / sec / 1e6;

      state.spark.push(mbps); if (state.spark.length > 24) state.spark.shift();
      state.speedHistory.unshift({ dl: mbps, lat, note: customSpeedUrl ? "Custom HTTPS" : "Cloudflare Edge", ts: new Date().toLocaleTimeString() });
      state.speedHistory = state.speedHistory.slice(0, 12);
      document.getElementById("miniRate").textContent = `${mbps.toFixed(1)} Mbps`;
      saveState(); setGauge(mbps); toast(`Measured ${mbps.toFixed(1)} Mbps (${lat} ms)`);
    } catch (e) {
      toast("Probe blocked or offline (CORS/sandbox). No fake speed recorded.", true);
      if (note) note.textContent = "Offline / CORS";
    } finally {
      speedAbort = null;
      document.getElementById("miniPill").textContent = "Idle";
      document.getElementById("miniPill").classList.remove("live");
      renderMiniSpark();
      renderSpeed();
    }
  }

  function renderSettings() {
    const isLight = state.theme === "light";
    const mocks = [
      { key: "light", label: t("themeLight"), bg: "#e6e8ee", side: "#ffffff", sheet: "#fbfbfd", ink: "#111318" },
      { key: "dark", label: t("themeDark"), bg: "#07080b", side: "#14151c", sheet: "#0d0e13", ink: "#eceef4" },
      { key: "matte", label: t("themeMatte"), bg: "#111319", side: "#181a24", sheet: "#111319", ink: "#eceef4" }
    ];

    document.getElementById("viewSettings").innerHTML = `
      <div class="settings-wrap">
        <div class="view-head">
          <div>
            <h1 class="view-title">${esc(t("settings"))}</h1>
            <p class="view-sub">${esc(t("advHint"))}</p>
          </div>
        </div>

        <div class="section-label" style="margin-top:0">${esc(t("appearance"))}</div>
        <div class="card">
          <div class="theme-cards">
            ${mocks.map(m => `
              <button class="theme-card ${state.theme === m.key ? "is-on" : ""}" data-theme-pick="${m.key}">
                <div class="theme-mock" style="background:${m.bg};color:${m.ink}">
                  <div class="theme-mock__side" style="background:${m.side}"></div>
                  <div class="theme-mock__sheet" style="background:${m.sheet}">
                    <div class="theme-mock__line accent"></div>
                    <div class="theme-mock__line"></div>
                    <div class="theme-mock__line" style="width:70%"></div>
                  </div>
                </div>
                <div class="theme-card__label">${esc(m.label)}</div>
              </button>`).join("")}
          </div>
          <div class="setting-div"></div>
          <div style="font-size:12px;font-weight:500;color:var(--text-secondary);margin-bottom:8px">${esc(t("accent"))}</div>
          <div class="swatches">
            ${ACCENTS.map(a => `
              <button class="swatch ${state.accent === a.key ? "is-on" : ""}" data-accent-pick="${a.key}">
                <span class="swatch__dot" style="background:${isLight ? a.light : a.dark};color:${isLight ? "#fff" : a.onDark}">${state.accent === a.key ? svg("check", 13) : ""}</span>
                <span class="swatch__label">${esc(state.lang === "fa" ? a.fa : a.en)}</span>
              </button>`).join("")}
          </div>
          <div class="setting-div"></div>
          <div class="grid-2">
            <div class="field"><label>${esc(t("language"))}</label>
              <div class="segmented" style="width:max-content">
                <button data-lang="en" aria-pressed="${state.lang === "en"}">English</button>
                <button data-lang="fa" aria-pressed="${state.lang === "fa"}">فارسی</button>
              </div>
            </div>
            <div class="field"><label>${esc(t("density"))}</label>
              <div class="segmented" style="width:max-content">
                <button data-dens="comfortable" aria-pressed="${state.density === "comfortable"}">${esc(t("comfortable"))}</button>
                <button data-dens="compact" aria-pressed="${state.density === "compact"}">${esc(t("compact"))}</button>
              </div>
            </div>
          </div>
          <div class="setting-div"></div>
          <div class="setting-row"><span class="setting-row__title">${esc(t("reduceMotion"))}</span><button class="switch" id="swMotion" role="switch" aria-checked="${state.reduceMotion}"></button></div>
        </div>

        <div class="section-label">${esc(t("protection"))}</div>
        <div class="card">
          <div class="setting-row"><span class="setting-row__title">${esc(t("killSwitch"))}</span><button class="switch" id="swKs" role="switch" aria-checked="${state.killSwitch}"></button></div>
          <div class="setting-div"></div>
          <div class="setting-row"><span class="setting-row__title">${esc(t("autoReconnect"))}</span><button class="switch" id="swRecon" role="switch" aria-checked="${state.autoReconnect}"></button></div>
        </div>

        <div class="card adv-gate ${state.advanced ? "is-on" : ""}" style="margin-top:16px">
          <div class="setting-row">
            <div style="display:flex;align-items:center;gap:12px">
              <div class="proto-tile" style="--c:var(--accent)">${svg("sliders", 16)}</div>
              <div>
                <div class="setting-row__title">${esc(t("advancedMode"))}</div>
                <div class="setting-row__desc">${esc(t("advHint"))}</div>
              </div>
            </div>
            <button class="switch" id="swAdvGate" role="switch" aria-checked="${state.advanced}"></button>
          </div>
        </div>

        ${state.advanced ? `
          <div class="section-label">${esc(t("netTuning"))}</div>
          <div class="card">
            <div class="grid-2">
              <div class="field"><label>${esc(t("dns"))}</label><input id="inDns" class="input mono" value="${esc(state.dns)}" /></div>
              <div class="field"><label>${esc(t("mtu"))}</label><input id="inMtu" class="input mono" type="number" min="1280" max="9000" value="${state.mtu}" /></div>
            </div>
            <div class="setting-div"></div>
            <div class="setting-row"><span class="setting-row__title">${esc(t("bypassLan"))}</span><button class="switch" id="swLan" role="switch" aria-checked="${state.bypassLan}"></button></div>
          </div>

          <div class="section-label">${esc(t("backupTitle"))}</div>
          <div class="card" style="display:flex;gap:8px;flex-wrap:wrap">
            <button class="btn" id="btnExport">${svg("download", 14)}<span>${esc(t("exportJson"))}</span></button>
            <button class="btn" id="btnImportJson">${svg("upload", 14)}<span>${esc(t("restoreJson"))}</span></button>
            <button class="btn btn--danger" id="btnWipe" style="margin-inline-start:auto">${svg("trash", 14)}<span>${esc(t("wipe"))}</span></button>
          </div>` : ""}
      </div>`;

    document.querySelectorAll("[data-theme-pick]").forEach(b => b.addEventListener("click", () => { state.theme = b.dataset.themePick; saveState(); renderAll(); }));
    document.querySelectorAll("[data-accent-pick]").forEach(b => b.addEventListener("click", () => { state.accent = b.dataset.accentPick; saveState(); renderAll(); }));
    document.querySelectorAll("[data-lang]").forEach(b => b.addEventListener("click", () => { state.lang = b.dataset.lang; saveState(); renderAll(); }));
    document.querySelectorAll("[data-dens]").forEach(b => b.addEventListener("click", () => { state.density = b.dataset.dens; saveState(); renderAll(); }));
    document.getElementById("swMotion").addEventListener("click", () => { state.reduceMotion = !state.reduceMotion; saveState(); renderAll(); });
    document.getElementById("swKs").addEventListener("click", () => { state.killSwitch = !state.killSwitch; saveState(); renderSettings(); });
    document.getElementById("swRecon").addEventListener("click", () => { state.autoReconnect = !state.autoReconnect; saveState(); renderSettings(); });
    document.getElementById("swAdvGate").addEventListener("click", () => { state.advanced = !state.advanced; saveState(); renderAll(); });

    if (state.advanced) {
      document.getElementById("inDns").addEventListener("change", e => { state.dns = e.target.value.trim() || "1.1.1.1"; saveState(); });
      document.getElementById("inMtu").addEventListener("change", e => { state.mtu = Math.min(9000, Math.max(1280, Number(e.target.value) || 1420)); saveState(); });
      document.getElementById("swLan").addEventListener("click", () => { state.bypassLan = !state.bypassLan; saveState(); renderSettings(); });
      document.getElementById("btnExport").addEventListener("click", exportBackup);
      document.getElementById("btnImportJson").addEventListener("click", triggerJsonImport);
      document.getElementById("btnWipe").addEventListener("click", () => { localStorage.removeItem(STORE_KEY); state = { ...DEFAULT_STATE }; renderAll(); toast("Local data cleared."); });
    }
  }

  /* ---------- Modals ---------- */
  function openQuickPicker() {
    if (state.profiles.length === 0) { openAddModal(); return; }
    openModal(t("configs"), `<div class="menu-list">${state.profiles.map(p => {
      const m = PROTO_META[p.protocol] || { code: p.protocol.slice(0, 2), color: "#888da1" };
      return `<button class="menu-row" data-pick="${esc(p.id)}"><div class="proto-tile" style="--c:${m.color};width:24px;height:24px;font-size:9px">${esc(m.code)}</div><span class="truncate" style="flex:1">${esc(p.name)}</span><span class="mono" style="font-size:11px;color:var(--text-tertiary)">${esc(p.protocol)}</span></button>`;
    }).join("")}</div>`);
    document.querySelectorAll("[data-pick]").forEach(b => b.addEventListener("click", () => {
      state.selectedId = b.dataset.pick; saveState(); closeModal(); renderAll();
    }));
  }

  function openAddModal() {
    openModal(t("addConfig"), `
      <div class="menu-list">
        <button class="menu-row is-primary" id="mPaste">${svg("clipboard", 15)}<span>${esc(t("pasteBtn"))}</span></button>
        <button class="menu-row" id="mFile">${svg("file", 15)}<span>${esc(t("fileBtn"))}</span></button>
        <button class="menu-row" id="mManual">${svg("sliders", 15)}<span>${esc(t("manualBtn"))}</span></button>
      </div>`);
    document.getElementById("mPaste").addEventListener("click", () => {
      openModal(t("pasteBtn"), `<div class="field"><label>URI / Base64 / WireGuard .conf / OpenVPN .ovpn / t.me/proxy</label><textarea id="pasteBox" class="input mono" placeholder="vless://... or [Interface] ..."></textarea></div>`,
        `<button class="btn" onclick="document.getElementById('modalScrim').classList.add('hidden')">${esc(t("cancel"))}</button><button class="btn btn--primary" id="doPaste">${esc(t("save"))}</button>`);
      document.getElementById("doPaste").addEventListener("click", () => {
        const parsed = parseInput(document.getElementById("pasteBox").value);
        if (parsed.length === 0) { toast("No supported config format detected.", true); return; }
        state.profiles.push(...parsed);
        if (!state.selectedId) state.selectedId = parsed[0].id;
        saveState(); closeModal(); state.tab = "configs"; renderAll();
        toast(`Imported ${parsed.length} config(s).`);
      });
    });
    document.getElementById("mFile").addEventListener("click", () => {
      const inp = document.createElement("input"); inp.type = "file"; inp.accept = ".conf,.ovpn,.json,.txt";
      inp.onchange = async () => {
        const f = inp.files[0]; if (!f) return;
        const txt = await f.text();
        const parsed = parseInput(txt);
        if (parsed.length) { state.profiles.push(...parsed); if (!state.selectedId) state.selectedId = parsed[0].id; saveState(); closeModal(); state.tab = "configs"; renderAll(); toast(`Imported ${parsed.length} config(s) from ${f.name}.`); }
        else toast("Unrecognized file contents.", true);
      };
      inp.click();
    });
    document.getElementById("mManual").addEventListener("click", () => openEditModal({ id: uid(), name: "", protocol: "VLESS", server: "", port: 443, username: "", password: "", transport: "tcp", tls: true, sni: "", quotaEnabled: false, quotaLimit: 50, quotaUnit: "GB", usedBytes: 0, fav: false, updatedAt: Date.now() }, true));
  }

  function openEditModal(draft, isNew = false) {
    let adv = isNew ? state.advanced : false;
    function draw() {
      openModal(isNew ? t("addConfig") : `${t("edit")} · ${draft.protocol}`, `
        <div class="card setting-row" style="padding:9px 12px">
          <span style="font-size:12.5px;font-weight:600">${esc(t("advancedMode"))}</span>
          <button class="switch" id="edAdv" role="switch" aria-checked="${adv}"></button>
        </div>
        <div class="field"><label>${esc(t("protocol"))}</label><select id="edProto" class="input">${Object.keys(PROTO_META).map(k => `<option ${draft.protocol === k ? "selected" : ""}>${k}</option>`).join("")}</select></div>
        <div class="field"><label>${esc(t("displayName"))}</label><input id="edName" class="input" value="${esc(draft.name)}"/></div>
        <div class="field"><label>${esc(t("serverHost"))} *</label><input id="edHost" class="input mono" value="${esc(draft.server)}"/></div>
        <div class="grid-2">
          <div class="field"><label>${esc(t("username"))}</label><input id="edUser" class="input" value="${esc(draft.username || "")}"/></div>
          <div class="field"><label>${esc(t("password"))}</label><input id="edPass" class="input mono" type="password" value="${esc(draft.password || "")}"/></div>
        </div>
        ${adv ? `
          <div class="grid-2">
            <div class="field"><label>${esc(t("port"))}</label><input id="edPort" class="input mono" type="number" value="${draft.port}"/></div>
            <div class="field"><label>${esc(t("transport"))}</label><input id="edTrans" class="input mono" value="${esc(draft.transport || "tcp")}"/></div>
          </div>
          <div class="field"><label>${esc(t("sni"))}</label><input id="edSni" class="input mono" value="${esc(draft.sni || "")}"/></div>
          <div class="setting-row"><span style="font-size:12.5px">${esc(t("tls"))}</span><button class="switch" id="edTls" role="switch" aria-checked="${!!draft.tls}"></button></div>
          <div class="card" style="padding:10px 12px">
            <div class="setting-row"><span style="font-size:12.5px;font-weight:600">${esc(t("quotaTitle"))}</span><button class="switch" id="edQ" role="switch" aria-checked="${!!draft.quotaEnabled}"></button></div>
            ${draft.quotaEnabled ? `<div class="field" style="margin-top:8px"><label>${esc(t("quotaLimit"))} (GB)</label><input id="edQLim" class="input mono" type="number" value="${draft.quotaLimit || 50}"/></div>` : ""}
          </div>` : ""}`,
        `<button class="btn" id="edCancel">${esc(t("cancel"))}</button><button class="btn btn--primary" id="edSave">${esc(t("save"))}</button>`);

      const sync = () => {
        draft.protocol = document.getElementById("edProto").value;
        draft.name = document.getElementById("edName").value.trim();
        draft.server = document.getElementById("edHost").value.trim();
        draft.username = document.getElementById("edUser").value;
        draft.password = document.getElementById("edPass").value;
        if (adv) {
          draft.port = Number(document.getElementById("edPort").value) || PROTO_META[draft.protocol]?.port || 443;
          draft.transport = document.getElementById("edTrans").value.trim() || "tcp";
          draft.sni = document.getElementById("edSni").value.trim();
          const ql = document.getElementById("edQLim"); if (ql) draft.quotaLimit = Number(ql.value) || 50;
        }
      };
      document.getElementById("edAdv").onclick = () => { sync(); adv = !adv; draw(); };
      const edTls = document.getElementById("edTls"); if (edTls) edTls.onclick = () => { sync(); draft.tls = !draft.tls; draw(); };
      const edQ = document.getElementById("edQ"); if (edQ) edQ.onclick = () => { sync(); draft.quotaEnabled = !draft.quotaEnabled; draw(); };
      document.getElementById("edCancel").onclick = closeModal;
      document.getElementById("edSave").onclick = () => {
        sync();
        if (!draft.server) { toast(t("requiredErr"), true); return; }
        if (!draft.name) draft.name = `${draft.protocol} ${draft.server}`;
        draft.updatedAt = Date.now();
        if (isNew) { state.profiles.push(draft); if (!state.selectedId) state.selectedId = draft.id; }
        else { const i = state.profiles.findIndex(x => x.id === draft.id); if (i >= 0) state.profiles[i] = draft; }
        saveState(); closeModal(); renderAll(); toast(`Saved ${draft.name}`);
      };
    }
    draw();
  }

  function openProfileMenu(p) {
    openModal(p.name, `<div class="menu-list">
      <button class="menu-row" id="paEdit">${svg("edit", 15)}<span>${esc(t("edit"))}</span></button>
      <button class="menu-row" id="paFav">${svg("star", 15, p.fav)}<span>${esc(t("favToggle"))}</span></button>
      <button class="menu-row" id="paDup">${svg("copy", 15)}<span>${esc(t("dup"))}</span></button>
      <button class="menu-row is-danger" id="paDel">${svg("trash", 15)}<span>${esc(t("delete"))}</span></button>
    </div>`);
    document.getElementById("paEdit").onclick = () => openEditModal({ ...p }, false);
    document.getElementById("paFav").onclick = () => { p.fav = !p.fav; saveState(); closeModal(); renderAll(); };
    document.getElementById("paDup").onclick = () => { state.profiles.push({ ...p, id: uid(), name: p.name + " (Copy)", updatedAt: Date.now() }); saveState(); closeModal(); renderAll(); };
    document.getElementById("paDel").onclick = () => { state.profiles = state.profiles.filter(x => x.id !== p.id); if (state.selectedId === p.id) state.selectedId = state.profiles[0]?.id || ""; saveState(); closeModal(); renderAll(); };
  }

  function removeDuplicatesWeb() {
    const seen = new Set();
    const dups = [];
    for (const p of state.profiles) {
      const fp = `${p.protocol}|${(p.server || "").toLowerCase()}|${p.port}|${p.uuid || p.username || ""}`;
      if (seen.has(fp)) dups.push(p.id);
      else seen.add(fp);
    }
    if (dups.length === 0) return toast("No duplicate configs found.");
    openModal("Remove Duplicates", `<p style="font-size:13px">Remove ${dups.length} duplicate config(s)?</p>`,
      `<button class="btn" onclick="document.getElementById('modalScrim').classList.add('hidden')">${esc(t("cancel"))}</button><button class="btn btn--danger" id="cfDupDel">Remove ${dups.length}</button>`);
    document.getElementById("cfDupDel").onclick = () => {
      const set = new Set(dups);
      state.profiles = state.profiles.filter(x => !set.has(x.id));
      if (!state.profiles.some(x => x.id === state.selectedId)) state.selectedId = state.profiles[0]?.id || "";
      dups.forEach(id => selectedIds.delete(id));
      saveState(); closeModal(); renderConfigs();
      toast(`Removed ${dups.length} duplicate(s).`);
    };
  }

  function openManageMenu() {
    openModal(t("manageAll"), `<div class="menu-list">
      <button class="menu-row" id="mmMulti">${svg("list", 15)}<span>${multiSelect ? "Exit Multi-Select" : "Multi-Select / Bulk Actions"}</span></button>
      <button class="menu-row" id="mmSort">${svg("sliders", 15)}<span>Sort: ${esc(state.sort)} (cycle)</span></button>
      <button class="menu-row" id="mmDup">${svg("trash", 15)}<span>Remove Duplicates</span></button>
      <button class="menu-row" id="mmSamples">${svg("bolt", 15)}<span>${esc(t("loadSamples"))}</span></button>
      <button class="menu-row" id="mmExport">${svg("download", 15)}<span>${esc(t("exportJson"))}</span></button>
      <button class="menu-row" id="mmImport">${svg("upload", 15)}<span>${esc(t("restoreJson"))}</span></button>
    </div>`);
    document.getElementById("mmMulti").onclick = () => { multiSelect = !multiSelect; selectedIds.clear(); closeModal(); renderConfigs(); };
    document.getElementById("mmSort").onclick = () => { state.sort = state.sort === "recent" ? "name" : state.sort === "name" ? "proto" : "recent"; saveState(); closeModal(); renderConfigs(); };
    document.getElementById("mmDup").onclick = () => { closeModal(); removeDuplicatesWeb(); };
    document.getElementById("mmSamples").onclick = () => { closeModal(); loadSampleProfiles(); };
    document.getElementById("mmExport").onclick = () => { closeModal(); exportBackup(); };
    document.getElementById("mmImport").onclick = () => { closeModal(); triggerJsonImport(); };
  }

  function loadSampleProfiles() {
    const samples = [
      { id: uid(), name: "Sample · VLESS Edge (Demo)", protocol: "VLESS", server: "edge.example.invalid", port: 443, transport: "ws", tls: true, sni: "cdn.example.invalid", pingMs: null, fav: true, usedBytes: 0, quotaEnabled: true, quotaLimit: 50, updatedAt: Date.now() },
      { id: uid(), name: "Sample · WireGuard EU (Demo)", protocol: "WIREGUARD", server: "wg.example.invalid", port: 51820, transport: "udp", tls: false, pingMs: null, fav: false, usedBytes: 0, quotaEnabled: false, quotaLimit: 50, updatedAt: Date.now() - 1000 },
      { id: uid(), name: "Sample · OpenVPN TCP (Demo)", protocol: "OPENVPN", server: "ovpn.example.invalid", port: 443, transport: "tcp", tls: false, pingMs: null, fav: false, usedBytes: 0, quotaEnabled: false, quotaLimit: 50, updatedAt: Date.now() - 2000 },
      { id: uid(), name: "Sample · Trojan TLS (Demo)", protocol: "TROJAN", server: "tr.example.invalid", port: 443, transport: "tcp", tls: true, pingMs: null, fav: false, usedBytes: 0, quotaEnabled: false, quotaLimit: 50, updatedAt: Date.now() - 3000 }
    ];
    state.profiles.push(...samples);
    if (!state.selectedId) state.selectedId = samples[0].id;
    saveState(); renderAll();
    toast("Added 4 clearly labeled sample entries (no real server).");
  }

  function exportBackup() {
    const blob = new Blob([JSON.stringify({ app: "Iran VPN Web Console", exportedAt: new Date().toISOString(), profiles: state.profiles }, null, 2)], { type: "application/json" });
    const a = document.createElement("a"); a.href = URL.createObjectURL(blob); a.download = "iranvpn-web-backup.json"; a.click();
    toast("Exported JSON backup.");
  }

  function triggerJsonImport() {
    const inp = document.createElement("input"); inp.type = "file"; inp.accept = ".json";
    inp.onchange = async () => {
      try {
        const data = JSON.parse(await inp.files[0].text());
        if (Array.isArray(data.profiles)) {
          state.profiles.push(...data.profiles);
          if (!state.selectedId && state.profiles[0]) state.selectedId = state.profiles[0].id;
          saveState(); renderAll(); toast(`Imported ${data.profiles.length} profile(s).`);
        }
      } catch { toast("Invalid backup JSON.", true); }
    };
    inp.click();
  }

  function renderAll() {
    renderChrome();
    ["Home", "Configs", "Speed", "Settings"].forEach(k => {
      document.getElementById("view" + k).classList.toggle("hidden", state.tab !== k.toLowerCase());
    });
    if (state.tab === "home") renderHome();
    else if (state.tab === "configs") renderConfigs();
    else if (state.tab === "speed") renderSpeed();
    else renderSettings();
  }

  /* ---------- Wire Global Controls & Splash ---------- */
  document.getElementById("btnAddTop").addEventListener("click", openAddModal);
  document.getElementById("btnThemeQuick").addEventListener("click", () => { state.theme = state.theme === "light" ? "dark" : "light"; saveState(); renderAll(); });
  document.getElementById("btnAdvQuick").addEventListener("click", () => { state.advanced = !state.advanced; saveState(); renderAll(); });
  document.getElementById("btnAdvTop").addEventListener("click", () => { state.advanced = !state.advanced; saveState(); renderAll(); });
  document.getElementById("modalClose").addEventListener("click", closeModal);
  document.getElementById("modalScrim").addEventListener("click", e => { if (e.target.id === "modalScrim") closeModal(); });

  document.addEventListener("keydown", e => {
    if (e.key === "Escape") closeModal();
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
      e.preventDefault(); state.tab = "configs"; searchExpanded = true; renderAll();
      const el = document.getElementById("inlineCfgSearch"); if (el) el.focus();
    } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "l") {
      e.preventDefault(); state.theme = state.theme === "light" ? "dark" : "light"; saveState(); renderAll();
    }
  });

  const splash = document.getElementById("splash");
  if (sessionStorage.getItem(SESSION_SPLASH)) splash.remove();
  else {
    const dismiss = () => { sessionStorage.setItem(SESSION_SPLASH, "1"); splash.classList.add("is-gone"); setTimeout(() => splash.remove(), 380); };
    splash.addEventListener("click", dismiss);
    setTimeout(dismiss, 1800);
  }

  renderAll();
})();
