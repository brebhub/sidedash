(function () {
  'use strict';

  const webview = window.chrome && window.chrome.webview;
  const $ = id => document.getElementById(id);

  function send(cmd, args) {
    if (webview) webview.postMessage({ cmd, args: args || {} });
    else console.log('cmd', cmd, args || {});
  }

  // ---------- helpers ----------
  const pad2 = n => String(n).padStart(2, '0');
  const isNum = v => typeof v === 'number' && isFinite(v);

  function clock12(d) {
    return (d.getHours() % 12 || 12) + ':' + pad2(d.getMinutes());
  }
  function stamp(d) { // 12:03a
    return clock12(d) + (d.getHours() < 12 ? 'a' : 'p');
  }
  function hourLabel(h) { // 10a 12p
    return (h % 12 || 12) + (h < 12 ? 'a' : 'p');
  }
  function money(v) {
    return isNum(v) ? '$' + v.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) : '—';
  }
  function mmss(sec) {
    sec = Math.max(0, Math.floor(sec));
    return Math.floor(sec / 60) + ':' + pad2(sec % 60);
  }
  function el(tag, cls, text) {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  }

  function setMeta(node, normal, msg, cls) {
    const stale = !!(msg && msg.stale && msg.updatedText);
    node.textContent = stale ? msg.updatedText : (normal || '');
    node.classList.toggle('stale', stale);
    if (cls) node.classList.toggle(cls, !stale && !!normal);
  }

  // ---------- optional theme override (?theme=neon or localStorage sd.theme=neon) ----------
  try {
    const qTheme = new URLSearchParams(location.search).get('theme');
    const theme = qTheme || localStorage.getItem('sd.theme') || '';
    if (theme === 'neon') document.body.classList.add('theme-neon');
  } catch {}

  // ---------- fit to window ----------
  function fit() {
    $('dash').style.transform = 'scale(' + (innerWidth / 1280) + ')';
  }
  addEventListener('resize', fit);
  fit();

  // ---------- clock ----------
  function tickClock() {
    const now = new Date();
    const hm = clock12(now).split(':');
    const c = $('clock');
    c.textContent = hm[0];
    c.appendChild(el('i', null, ':'));
    c.appendChild(document.createTextNode(hm[1]));
    $('ampm').textContent = now.getHours() < 12 ? 'am' : 'pm';
    $('date').textContent = now.toLocaleDateString('en-US', { weekday: 'long', month: 'long', day: 'numeric' });
  }
  let clockTimer = 0;
  function scheduleClock() {
    clearTimeout(clockTimer);
    clockTimer = setTimeout(function () {
      tickClock();
      scheduleClock();
    }, 60000 - (Date.now() % 60000) + 20);
  }
  tickClock();
  scheduleClock();

  const ticksHost = $('ticks');
  const tickEls = [];
  if (ticksHost) {
    let lastSec = -1;
    for (let i = 0; i < 60; i++) tickEls.push(ticksHost.appendChild(el('i', i % 5 === 0 ? 'maj' : null)));
    function tickSeconds() {
      if (document.visibilityState !== 'visible') return;
      const s = new Date().getSeconds();
      if (s === lastSec) return;
      if (lastSec === -1 || s !== lastSec + 1) {
        for (let i = 0; i < 60; i++) {
          tickEls[i].classList.toggle('on', i < s);
          tickEls[i].classList.toggle('cur', i === s);
        }
      } else {
        tickEls[lastSec].classList.remove('cur');
        tickEls[lastSec].classList.add('on');
        tickEls[s].classList.add('cur');
      }
      lastSec = s;
    }
    tickSeconds();
    setInterval(tickSeconds, 1000);
  }
  document.addEventListener('visibilitychange', function () {
    if (document.visibilityState === 'visible') { tickClock(); scheduleClock(); }
  });

  // ---------- weather ----------
  const WXC = { sun: '#fbbf24', moon: '#e9e4c9', cloud: '#e2e8f0', dark: '#94a3b8', rain: '#60a5fa', snow: '#f4f7fb' };
  const CLOUD = 'M6.5 18A3.5 3.5 0 0 1 6.2 11.02A5.5 5.5 0 0 1 16.6 9.6A4.25 4.25 0 0 1 17.25 18Z';

  function sun(cx, cy, r) {
    let s = '<circle cx="' + cx + '" cy="' + cy + '" r="' + r + '" fill="' + WXC.sun + '"/>';
    for (let k = 0; k < 8; k++) {
      const a = k * Math.PI / 4, c = Math.cos(a), n = Math.sin(a);
      s += '<line x1="' + (cx + c * (r + 1.6)).toFixed(2) + '" y1="' + (cy + n * (r + 1.6)).toFixed(2) +
        '" x2="' + (cx + c * (r + 3.3)).toFixed(2) + '" y2="' + (cy + n * (r + 3.3)).toFixed(2) +
        '" stroke="' + WXC.sun + '" stroke-width="1.7" stroke-linecap="round"/>';
    }
    return s;
  }
  function moon(cx, cy, r) {
    return '<path d="M' + cx + ' ' + (cy - r) + 'A' + r + ' ' + r + ' 0 1 0 ' + (cx + r) + ' ' + cy +
      'A' + r + ' ' + r + ' 0 0 1 ' + cx + ' ' + (cy - r) + 'Z" fill="' + WXC.moon + '"/>';
  }
  function cloud(fill, tf) {
    return '<path d="' + CLOUD + '" fill="' + fill + '"' + (tf ? ' transform="' + tf + '"' : '') + '/>';
  }
  const UP = 'translate(0 -3.5)';
  function drops(color, w) {
    return [8, 12, 16].map(x => '<line x1="' + x + '" y1="17" x2="' + (x - 1.2) + '" y2="21" stroke="' + color +
      '" stroke-width="' + w + '" stroke-linecap="round"/>').join('');
  }
  const WX_ICONS = {
    'clear-day': () => sun(12, 12, 4.6),
    'clear-night': () => moon(11, 12.5, 7),
    'partly-day': () => sun(9, 8.5, 3.4) + cloud(WXC.cloud, 'translate(5 5.5) scale(.8)'),
    'partly-night': () => moon(9, 9.5, 5) + cloud(WXC.cloud, 'translate(5 5.5) scale(.8)'),
    'cloudy': () => cloud(WXC.dark, 'translate(6 -1) scale(.75)') + cloud(WXC.cloud, 'translate(-1 1.5)'),
    'fog': () => cloud(WXC.cloud, UP) +
      '<path d="M5 18h14M7 21h10" stroke="' + WXC.dark + '" stroke-width="1.7" stroke-linecap="round"/>',
    'drizzle': () => cloud(WXC.cloud, UP) +
      [8, 12, 16].map(x => '<circle cx="' + x + '" cy="19" r="1.2" fill="' + WXC.rain + '"/>').join(''),
    'rain': () => cloud(WXC.cloud, UP) + drops(WXC.rain, 1.8),
    'showers-day': () => sun(17, 6, 3) + cloud(WXC.cloud, UP) + drops(WXC.rain, 1.8),
    'showers-night': () => moon(16.5, 6, 3.6) + cloud(WXC.cloud, UP) + drops(WXC.rain, 1.8),
    'snow': () => cloud(WXC.cloud, UP) +
      [8, 12, 16].map((x, i) => '<circle cx="' + x + '" cy="' + (i % 2 ? 20.5 : 18) + '" r="1.4" fill="' + WXC.snow + '"/>').join(''),
    'thunder': () => cloud(WXC.dark, UP) +
      '<path d="M12.6 14.5 9.6 19.2h2.6l-1.4 4.3 4.5-5.9h-2.6l1.6-3.1Z" fill="' + WXC.sun + '"/>'
  };
  function wxIcon(key, label) {
    const f = WX_ICONS[key];
    if (!f) return '';
    return '<svg viewBox="0 0 24 24" role="img"' + (label ? ' aria-label="' + label.replace(/"/g, '') + '"' : '') + '>' + f() + '</svg>';
  }

  let lastWx = null;

  function renderWeather(msg) {
    const d = msg.data;
    const hasRain = !!(d && d.rain && d.rain.label);
    setMeta($('wxMeta'), hasRain ? d.rain.label : '', msg);
    $('wxMeta').classList.toggle('rain', hasRain && !(msg && msg.stale));
    if (!d) return;
    lastWx = d;
    $('wxNow').textContent = isNum(d.nowTempF) ? Math.round(d.nowTempF) + '°' : '—';
    const ic = $('wxIcon');
    ic.innerHTML = wxIcon(d.icon, d.condition);
    ic.title = d.condition || '';
    $('wxHum').textContent = isNum(d.humidityPct) ? d.humidityPct + '%' : '—';
    $('wxWind').textContent = isNum(d.windMph) ? d.windMph + ' mph' : '—';
    const r = v => isNum(v) ? Math.round(v) + '°' : '—';
    $('wxFeels').textContent = r(d.feelsF);
    const hilo = $('wxHilo');
    hilo.innerHTML = 'H <span class="hi">' + r(d.highF) + '</span> · L <span class="lo">' + r(d.lowF) + '</span>';
    drawStrip(Array.isArray(d.curve) ? d.curve : []);
  }

  function drawStrip(curve) {
    const svg = $('wxsvg'), hrs = $('wxHrs'), ics = $('wxIcs'), pops = $('wxPops');
    const pts = curve.filter(p => p && isNum(p.tempF));
    const n = pts.length;
    hrs.textContent = ''; ics.textContent = ''; pops.textContent = '';
    if (n < 2) { svg.innerHTML = ''; return; }
    svg.parentNode.style.setProperty('--n', n);

    const anyRain = pts.some(q => isNum(q.precipProb) && q.precipProb >= 10);

    pts.forEach((q, i) => {
      const m = /T(\d\d)/.exec(q.time || '');
      const h = m ? parseInt(m[1], 10) : new Date(q.time).getHours();
      hrs.appendChild(el('span', i === 0 ? 'h0' : null, i === 0 ? 'Now' : hourLabel(h)));
      const s = el('span');
      s.innerHTML = wxIcon(q.icon, '');
      ics.appendChild(s);
      const pr = isNum(q.precipProb) ? Math.round(q.precipProb) : 0;
      const ps = el('span');
      if (pr >= 10) {
        ps.className = pr >= 30 ? 'wet' : '';
        ps.textContent = pr + '%';
      } else {
        ps.innerHTML = '<i class="dry"></i>';
      }
      pops.appendChild(ps);
    });

    const W = svg.clientWidth || 480, H = svg.clientHeight || 90;
    svg.setAttribute('viewBox', '0 0 ' + W + ' ' + H);
    const barZone = anyRain ? 18 : 4;
    const top = 22, bot = H - barZone - 10;
    const temps = pts.map(p => p.tempF);
    const lo = Math.min.apply(null, temps), hi = Math.max.apply(null, temps);
    const span = Math.max(hi - lo, 6);
    const base = (hi + lo) / 2 - span / 2;
    const colW = W / n;
    const x = i => (i + 0.5) * colW;
    const y = t => bot - ((t - base) / span) * (bot - top);
    const p = temps.map((t, i) => [x(i), y(t)]);
    let d = 'M' + p[0][0] + ',' + p[0][1];
    for (let i = 0; i < n - 1; i++) {
      const p0 = p[i - 1] || p[i], p1 = p[i], p2 = p[i + 1], p3 = p[i + 2] || p2;
      d += ' C' + (p1[0] + (p2[0] - p0[0]) / 6) + ',' + (p1[1] + (p2[1] - p0[1]) / 6) + ' ' +
        (p2[0] - (p3[0] - p1[0]) / 6) + ',' + (p2[1] - (p3[1] - p1[1]) / 6) + ' ' + p2[0] + ',' + p2[1];
    }

    const floor = H - barZone;
    let bars = '', labels = '', dots = '';
    pts.forEach((q, i) => {
      const pr = isNum(q.precipProb) ? Math.max(0, Math.min(100, q.precipProb)) : 0;
      if (anyRain && pr >= 10) {
        const bw = Math.min(14, colW * 0.42), bh = Math.max(3, pr / 100 * barZone);
        bars += '<rect x="' + (x(i) - bw / 2) + '" y="' + (H - bh) + '" width="' + bw + '" height="' + bh +
          '" rx="2" fill="#60a5fa" opacity="' + (0.35 + pr / 180).toFixed(2) + '"/>';
      }
      labels += '<text x="' + x(i) + '" y="' + (p[i][1] - 9) + '" fill="' + (i === 0 ? '#38bdf8' : '#cbd5e1') +
        '" font-size="11.5" font-weight="' + (i === 0 ? '600' : '400') + '" text-anchor="middle" font-family="Geist Mono,monospace">' + Math.round(q.tempF) + '°</text>';
      if (i > 0) dots += '<circle cx="' + p[i][0] + '" cy="' + p[i][1] + '" r="2.2" fill="#0f131c" stroke="#cbd5e1" stroke-width="1.4"/>';
    });

    let guides = '';
    [top, (top + bot) / 2, bot].forEach(gy => {
      guides += '<line x1="0" x2="' + W + '" y1="' + gy + '" y2="' + gy + '" stroke="rgba(255,255,255,0.075)" stroke-dasharray="2 5"/>';
    });

    const defs = '<defs>' +
      '<linearGradient id="areaFill" x1="0" x2="1" y1="0" y2="0">' +
        '<stop offset="0%" stop-color="#38bdf8" stop-opacity="0.20"/>' +
        '<stop offset="55%" stop-color="#38bdf8" stop-opacity="0.14"/>' +
        '<stop offset="100%" stop-color="#fbbf24" stop-opacity="0.22"/>' +
      '</linearGradient>' +
      '<linearGradient id="areaFade" x1="0" x2="0" y1="0" y2="1">' +
        '<stop offset="0%" stop-color="white" stop-opacity="1"/>' +
        '<stop offset="100%" stop-color="white" stop-opacity="0"/>' +
      '</linearGradient>' +
      '<mask id="fadeMask"><rect width="' + W + '" height="' + H + '" fill="url(#areaFade)"/></mask>' +
      '<linearGradient id="ln" gradientUnits="userSpaceOnUse" x1="0" y1="' + top + '" x2="0" y2="' + bot + '">' +
        '<stop offset="0%" stop-color="#fbbf24"/>' +
        '<stop offset="55%" stop-color="#e2e8f0"/>' +
        '<stop offset="100%" stop-color="#38bdf8"/>' +
      '</linearGradient></defs>';

    svg.innerHTML = defs + guides +
      '<line x1="' + p[0][0] + '" y1="' + p[0][1] + '" x2="' + p[0][0] + '" y2="' + floor + '" stroke="#38bdf8" stroke-opacity=".4" stroke-dasharray="2 3"/>' +
      '<path d="' + d + ' L' + p[n - 1][0] + ',' + floor + ' L' + p[0][0] + ',' + floor + ' Z" fill="url(#areaFill)" mask="url(#fadeMask)"/>' +
      '<path d="' + d + '" fill="none" stroke="url(#ln)" stroke-width="2.2" stroke-linecap="round"/>' +
      bars + dots +
      '<circle cx="' + p[0][0] + '" cy="' + p[0][1] + '" r="7" fill="#38bdf8" opacity="0.24"/>' +
      '<circle cx="' + p[0][0] + '" cy="' + p[0][1] + '" r="3.8" fill="#38bdf8"/>' +
      labels;
  }
  addEventListener('resize', () => { if (lastWx) drawStrip(Array.isArray(lastWx.curve) ? lastWx.curve : []); });

  // ---------- emulated stream deck + on-demand earnings flip ----------
  const DECK_ICONS = {
    gamepad: '<svg viewBox="0 0 24 24"><rect x="2" y="6" width="20" height="12" rx="4"/><path d="M6 12h4M8 10v4M15 11h.01M18 13h.01"/></svg>',
    moon: '<svg viewBox="0 0 24 24"><path d="M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z"/></svg>',
    projector: '<svg viewBox="0 0 24 24"><rect x="2" y="7" width="20" height="10" rx="2"/><circle cx="15" cy="12" r="2.5"/><path d="M6 12h4M5 17v2M19 17v2"/></svg>',
    ac: '<svg viewBox="0 0 24 24"><path d="M12 2v20M2 12h20M4.93 4.93l14.14 14.14M19.07 4.93 4.93 19.07"/></svg>',
    dim: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="4.5"/><path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M4.93 19.07l1.41-1.41M17.66 6.34l1.41-1.41"/></svg>',
    clip: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="3.2" fill="currentColor" stroke="none"/></svg>',
    headset: '<svg viewBox="0 0 24 24"><path d="M3 18v-6a9 9 0 0 1 18 0v6"/><path d="M21 19a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3ZM3 19a2 2 0 0 0 2 2h1a2 2 0 0 0 2-2v-3a2 2 0 0 0-2-2H3Z"/></svg>',
    pulse: '<svg viewBox="0 0 24 24"><path d="M22 12h-4l-3 9L9 3l-3 9H2"/></svg>',
    guide: '<svg viewBox="0 0 24 24"><path d="M4 19.5v-15A2.5 2.5 0 0 1 6.5 2H20v20H6.5a2.5 2.5 0 0 1 0-5H20"/></svg>',
    sync: '<svg viewBox="0 0 24 24"><path d="m17 2 4 4-4 4"/><path d="M3 11v-1a4 4 0 0 1 4-4h14"/><path d="m7 22-4-4 4-4"/><path d="M21 13v1a4 4 0 0 1-4 4H3"/></svg>',
    sunon: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="5"/><path d="M12 1v3M12 20v3M4.22 4.22l2.12 2.12M17.66 17.66l2.12 2.12M1 12h3M20 12h3M4.22 19.78l2.12-2.12M17.66 6.34l2.12-2.12"/></svg>',
    sparkle: '<svg viewBox="0 0 24 24"><path d="m12 3-1.9 5.8a2 2 0 0 1-1.3 1.3L3 12l5.8 1.9a2 2 0 0 1 1.3 1.3L12 21l1.9-5.8a2 2 0 0 1 1.3-1.3L21 12l-5.8-1.9a2 2 0 0 1-1.3-1.3Z"/></svg>',
    clean: '<svg viewBox="0 0 24 24"><rect x="3" y="4" width="18" height="14" rx="2"/><path d="M8 21h8M9 12h6"/></svg>',
    volume: '<svg viewBox="0 0 24 24"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"/><path d="M15.54 8.46a5 5 0 0 1 0 7.07M19.07 4.93a10 10 0 0 1 0 14.14"/></svg>',
    refresh: '<svg viewBox="0 0 24 24"><path d="M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/></svg>',
    lock: '<svg viewBox="0 0 24 24"><rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/></svg>'
  };

  const DECK_PAGES = {
    1: [
      { id: 'ps5_gaming', title: 'Game Mode', icon: 'gamepad', color: '#38bdf8', defSub: 'Standby' },
      { id: 'bedtime', title: 'Bedtime', icon: 'moon', color: '#fb923c', defSub: 'All Off' },
      { id: 'projector', title: 'Projector', icon: 'projector', color: '#c084fc', defSub: 'HUD' },
      { id: 'ac_quiet', title: 'AC Quiet', icon: 'ac', color: '#38bdf8', defSub: 'Auto' },
      { id: 'dim_screens', title: 'Dim', icon: 'dim', color: '#34d399', defSub: '100%' },
      { id: 'quickrec', title: 'QuickRec', icon: 'clip', color: '#f87171', defSub: 'Clip' },
      { id: 'headset', title: 'Audio Out', icon: 'headset', color: '#f472b6', defSub: 'Switch' },
      { id: 'fleet_health', title: 'Fleet', icon: 'pulse', color: '#34d399', defSub: 'Check' }
    ],
    2: [
      { id: 'daily_guide', title: 'Dashboard', icon: 'guide', color: '#38bdf8', defSub: 'Local' },
      { id: 'wake_mouse', title: 'Wake Mouse', icon: 'sync', color: '#60a5fa', defSub: 'KVM' },
      { id: 'all_lights_on', title: 'All On', icon: 'sunon', color: '#fbbf24', defSub: 'Morning' },
      { id: 'ambient_scene', title: 'Ambient', icon: 'sparkle', color: '#f472b6', defSub: 'Scene' },
      { id: 'clean_desk', title: 'Clean Desk', icon: 'clean', color: '#c084fc', defSub: 'Rec Mode' },
      { id: 'soundboard', title: 'SFX', icon: 'volume', color: '#fb923c', defSub: 'Sound' },
      { id: 'reload_dash', title: 'Reload', icon: 'refresh', color: '#34d399', defSub: 'SideDash' },
      { id: 'lock_fleet', title: 'Lock All', icon: 'lock', color: '#f87171', defSub: 'Workstation' }
    ]
  };

  let deckPage = 1;
  let deckSlide = 0; // 0 = Page 1, 1 = Page 2, 2 = Earnings
  let deckShowingEarnings = false;
  let deckDefaultApplied = false;
  let deckReturnTimer = null;
  let deckToastTimer = null;
  let deckFiringId = '';
  let lastDeckState = null;

  // Pixel-tracked 3-slide horizontal carousel state (#elTrack)
  let deckPosPx = 0;
  let deckTargetPx = 0;
  let deckRaf = 0;
  let deckLastFrame = 0;
  let deckTau = 74;
  let deckDragging = false;
  let deckGestureStartSlide = 0;
  let deckSnapTimer = null;
  let deckLastScrollAt = 0;
  let deckPointerDownUntil = 0;
  let deckClickLockUntil = 0;

  function getDeckSlideWidth() {
    const vp = $('elViewport') || $('elCard');
    return (vp && vp.clientWidth > 40) ? vp.clientWidth : 400;
  }

  function applyDeckTrackTransform(px) {
    const tr = $('elTrack');
    if (tr) tr.style.transform = 'translate3d(' + (-px).toFixed(2) + 'px,0,0)';
  }

  function stopDeckRaf() {
    if (deckRaf) {
      cancelAnimationFrame(deckRaf);
      deckRaf = 0;
    }
  }

  function tickDeckCarousel(now) {
    const dt = deckLastFrame ? Math.min(48, Math.max(1, now - deckLastFrame)) : 16.67;
    deckLastFrame = now;
    const alpha = 1 - Math.exp(-dt / Math.max(12, deckTau));
    deckPosPx += (deckTargetPx - deckPosPx) * alpha;

    if (Math.abs(deckTargetPx - deckPosPx) < 0.35) {
      deckPosPx = deckTargetPx;
      applyDeckTrackTransform(Math.round(deckPosPx));
      deckRaf = 0;
      deckLastFrame = 0;
      return;
    }
    applyDeckTrackTransform(deckPosPx);
    deckRaf = requestAnimationFrame(tickDeckCarousel);
  }

  function kickDeckRaf() {
    if (!deckRaf) {
      deckLastFrame = performance.now();
      deckRaf = requestAnimationFrame(tickDeckCarousel);
    }
  }

  function goToDeckSlide(slideIdx, immediate) {
    const clamped = Math.max(0, Math.min(2, Math.round(slideIdx)));
    deckSlide = clamped;
    deckDragging = false;
    clearTimeout(deckSnapTimer);

    const showEarn = clamped === 2;
    deckShowingEarnings = showEarn;
    if (!showEarn) deckPage = clamped + 1;

    const card = $('elCard');
    if (card) card.classList.toggle('deck-mode', !showEarn);

    clearTimeout(deckReturnTimer);
    if (showEarn) {
      armEarningsAutoReturn();
    } else if (isEarningsRevealed()) {
      lockEarnings();
    }

    const w = getDeckSlideWidth();
    deckTargetPx = clamped * w;
    deckTau = 74;
    if (immediate) {
      stopDeckRaf();
      deckPosPx = deckTargetPx;
      applyDeckTrackTransform(Math.round(deckPosPx));
    } else {
      kickDeckRaf();
    }
  }

  window.addEventListener('resize', () => {
    if (deckDragging) return;
    const w = getDeckSlideWidth();
    deckTargetPx = deckSlide * w;
    deckPosPx = deckTargetPx;
    stopDeckRaf();
    applyDeckTrackTransform(Math.round(deckPosPx));
  });
  window.addEventListener('pointerup', () => { deckPointerDownUntil = 0; });
  window.addEventListener('pointercancel', () => { deckPointerDownUntil = 0; });

  function setDeckView(showEarnings, immediate) {
    if (showEarnings) {
      goToDeckSlide(2, !!immediate);
    } else {
      goToDeckSlide(deckPage === 2 ? 1 : 0, !!immediate);
    }
  }

  function armEarningsAutoReturn() {
    clearTimeout(deckReturnTimer);
    if (lastDeckState && lastDeckState.defaultDeckView === false) return;
    deckReturnTimer = setTimeout(() => {
      if (deckShowingEarnings && !isEarningsRevealed()) {
        setDeckView(false);
      } else if (deckShowingEarnings) {
        armEarningsAutoReturn();
      }
    }, 20000);
  }

  function showDeckToast(text, isErr) {
    const lbls = [$('deckLbl'), $('deckLbl2')].filter(Boolean);
    if (!lbls.length) return;
    clearTimeout(deckToastTimer);
    lbls.forEach(lbl => {
      lbl.textContent = text;
      lbl.classList.toggle('toast', !isErr);
      lbl.classList.toggle('toast-err', !!isErr);
    });
    deckToastTimer = setTimeout(() => {
      if ($('deckLbl')) {
        $('deckLbl').textContent = 'Stream Deck';
        $('deckLbl').classList.remove('toast', 'toast-err');
      }
      if ($('deckLbl2')) {
        $('deckLbl2').textContent = 'Stream Deck · Page 2';
        $('deckLbl2').classList.remove('toast', 'toast-err');
      }
    }, 3400);
  }

  function tileLive(id) {
    const b = (lastDeckState && lastDeckState.bridge) || {};
    const a = (lastDeckState && lastDeckState.audio) || {};
    if (id === 'ps5_gaming') {
      const g = b.gaming || {};
      return { sub: g.label || 'Standby', on: !!g.active };
    }
    if (id === 'projector') {
      const p = b.projector || {};
      return { sub: p.label || 'HUD', on: !!p.on };
    }
    if (id === 'ac_quiet') {
      const ac = b.ac || {};
      return { sub: ac.label || 'Auto', on: !!ac.quiet };
    }
    if (id === 'dim_screens') {
      const m = b.monitors || {};
      return { sub: m.label || '100%', on: !!m.dimmed };
    }
    if (id === 'headset') {
      return { sub: a.label || 'Switch', on: !!a.isHeadset };
    }
    if (id === 'fleet_health') {
      const f = b.fleet || {};
      const color = f.fail > 0 ? '#f87171' : (f.warn > 0 ? '#fbbf24' : '#34d399');
      return { sub: f.label || 'Check', on: (f.total || 0) > 0, color };
    }
    return { sub: null, on: false };
  }

  function renderDeckPageInto(grid, pageNum) {
    if (!grid) return;
    grid.textContent = '';
    const items = DECK_PAGES[pageNum] || DECK_PAGES[1];
    items.forEach(item => {
      const live = tileLive(item.id);
      const col = live.color || item.color;
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'dkey' + (live.on ? ' on' : '') + (deckFiringId === item.id ? ' firing' : '');
      btn.style.setProperty('--kc', col);
      btn.innerHTML =
        '<i class="dkey-led"></i>' +
        '<span class="dkey-ico">' + (DECK_ICONS[item.icon] || '') + '</span>' +
        '<span class="dkey-ttl ell">' + item.title + '</span>' +
        '<span class="dkey-sub mono ell">' + (live.sub || item.defSub) + '</span>';
      btn.addEventListener('pointerdown', () => {
        const t = performance.now();
        deckPointerDownUntil = t + 2500;
        deckClickLockUntil = t + 180;
      });
      btn.addEventListener('click', ev => {
        ev.stopPropagation();
        deckPointerDownUntil = 0;
        deckClickLockUntil = performance.now() + 180;
        deckFiringId = item.id;
        btn.classList.add('firing');
        showDeckToast(item.title + '...', false);
        send('deck.action', { id: item.id });
        setTimeout(() => {
          if (deckFiringId === item.id) deckFiringId = '';
          btn.classList.remove('firing');
        }, 420);
      });
      grid.appendChild(btn);
    });
  }

  function drawDeckGrid() {
    const f = (lastDeckState && lastDeckState.bridge && lastDeckState.bridge.fleet) || {};
    const isFail = (f.fail || 0) > 0;
    const isWarn = !isFail && (f.warn || 0) > 0;
    [$('deckDot'), $('deckDot2')].forEach(dot => {
      if (!dot) return;
      dot.classList.toggle('fail', isFail);
      dot.classList.toggle('warn', isWarn);
    });

    renderDeckPageInto($('deckGrid'), 1);
    renderDeckPageInto($('deckGrid2'), 2);
  }

  function renderDeck(msg) {
    lastDeckState = msg && msg.data ? msg.data : null;
    if (!deckDefaultApplied && lastDeckState && typeof lastDeckState.defaultDeckView === 'boolean') {
      deckDefaultApplied = true;
      setDeckView(!lastDeckState.defaultDeckView, true);
    }
    drawDeckGrid();
  }

  function renderDeckToast(msg) {
    const d = msg && msg.data;
    if (!d || !d.message) return;
    showDeckToast(d.message, d.ok === false);
  }

  if ($('elCard')) {
    $('elCard').addEventListener('click', e => {
      const pageBtn = e.target.closest('button[data-dpage]');
      if (pageBtn) {
        e.stopPropagation();
        goToDeckSlide(pageBtn.dataset.dpage === '2' ? 1 : 0, false);
        return;
      }
      const flipBtn = e.target.closest('button[data-dslide="2"]');
      if (flipBtn) {
        e.stopPropagation();
        goToDeckSlide(2, false);
        return;
      }
    });
  }
  if ($('earnToDeck')) $('earnToDeck').addEventListener('click', e => { e.stopPropagation(); setDeckView(false); });
  drawDeckGrid();
  applyDeckTrackTransform(0);

  // ---------- earnings (censored by default; 3 clicks reveals for 10s; click bars to inspect days) ----------
  const DOW = ['Su', 'Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa'];
  const EL_REVEAL_MS = 10000;
  const EL_TAP_WINDOW_MS = 2500;
  let lastEarningsMsg = null;
  let elRevealedUntil = 0;
  let elSelectedDate = null;
  let elTapCount = 0;
  let elTapResetTimer = null;
  let elRevealTick = null;

  function isEarningsRevealed() {
    return Date.now() < elRevealedUntil;
  }

  function updateEarningsPrivacyUi() {
    const card = $('elCard');
    if (!card) return;
    const revealed = isEarningsRevealed();
    card.classList.toggle('revealed', revealed);
    card.classList.toggle('masked', !revealed);

    const pips = $('elPips') ? $('elPips').querySelectorAll('i') : [];
    pips.forEach((p, idx) => p.classList.toggle('lit', !revealed && idx < elTapCount));

    const bar = $('elTimerBar');
    const cd = $('elCd');
    if (revealed) {
      const remMs = Math.max(0, elRevealedUntil - Date.now());
      const pct = Math.max(0, Math.min(100, (remMs / EL_REVEAL_MS) * 100));
      if (bar) bar.style.width = pct.toFixed(1) + '%';
      if (cd) cd.textContent = Math.ceil(remMs / 1000) + 's';
    } else {
      if (bar) bar.style.width = '0%';
      if (cd) cd.textContent = '';
    }
  }

  function lockEarnings() {
    elRevealedUntil = 0;
    elSelectedDate = null;
    elTapCount = 0;
    clearTimeout(elTapResetTimer);
    clearInterval(elRevealTick);
    elRevealTick = null;
    updateEarningsPrivacyUi();
    if (lastEarningsMsg) renderEarnings(lastEarningsMsg);
  }

  function unlockEarningsFor10s() {
    elTapCount = 0;
    elSelectedDate = null;
    clearTimeout(elTapResetTimer);
    elRevealedUntil = Date.now() + EL_REVEAL_MS;
    updateEarningsPrivacyUi();
    if (lastEarningsMsg) renderEarnings(lastEarningsMsg);
    clearInterval(elRevealTick);
    elRevealTick = setInterval(() => {
      if (!isEarningsRevealed()) {
        lockEarnings();
      } else {
        updateEarningsPrivacyUi();
      }
    }, 100);
  }

  if ($('elPriv')) {
    $('elPriv').addEventListener('click', (e) => {
      if (!isEarningsRevealed()) return;
      e.stopPropagation();
      lockEarnings();
    });
  }

  if ($('elCard')) {
    $('elCard').addEventListener('click', () => {
      if (!deckShowingEarnings || deckSlide !== 2 || deckDragging || performance.now() - deckLastScrollAt < 180) return;
      armEarningsAutoReturn();
      if (isEarningsRevealed()) return;
      elTapCount += 1;
      clearTimeout(elTapResetTimer);
      if (elTapCount >= 3) {
        unlockEarningsFor10s();
      } else {
        updateEarningsPrivacyUi();
        elTapResetTimer = setTimeout(() => {
          elTapCount = 0;
          updateEarningsPrivacyUi();
        }, EL_TAP_WINDOW_MS);
      }
    });
  }

  function formatShortDate(iso) {
    const m = /^(\d{4})-(\d\d)-(\d\d)/.exec(iso || '');
    if (!m) return iso || '';
    const dt = new Date(+m[1], +m[2] - 1, +m[3]);
    return dt.toLocaleDateString('en-US', { weekday: 'short', month: 'short', day: 'numeric' });
  }

  function earningsProblem(msg) {
    const d = msg.data;
    if (msg.stale) return 'Can\'t reach the earnings server' + (msg.updatedText ? ', ' + msg.updatedText : '');
    if (!d) return '';
    if (isNum(d.checked) && isNum(d.enabled) && d.checked < d.enabled) {
      const n = d.enabled - d.checked;
      return n + ' of ' + d.enabled + ' account' + (d.enabled === 1 ? '' : 's') + ' failed in the last run';
    }
    const t = d.checkedAt ? new Date(d.checkedAt) : null;
    if (t && !isNaN(t) && Date.now() - t > 36 * 3600 * 1000) {
      return 'No run since ' + t.toLocaleDateString('en-US', { weekday: 'short', month: 'short', day: 'numeric' }) + ', ' + stamp(t);
    }
    return '';
  }

  function renderEarnings(msg) {
    lastEarningsMsg = msg;
    const d = msg.data;
    const problem = earningsProblem(msg);
    $('elAlert').textContent = problem;
    if ($('elCard')) $('elCard').classList.toggle('bad', !!problem);
    updateEarningsPrivacyUi();
    if (!d) return;

    const revealed = isEarningsRevealed();
    const days = Array.isArray(d.last7) ? d.last7 : [];
    const selDay = revealed && elSelectedDate ? days.find(x => x.date === elSelectedDate) : null;

    const dayTag = $('elDayTag');
    if (dayTag) {
      if (revealed && selDay && !selDay.isToday) {
        dayTag.textContent = formatShortDate(selDay.date);
        dayTag.classList.add('show');
      } else {
        dayTag.textContent = '';
        dayTag.classList.remove('show');
      }
    }

    const displayAmt = selDay ? selDay.amount : d.today;
    const bigEl = $('elToday');
    bigEl.textContent = '';
    if (!revealed) {
      bigEl.appendChild(document.createTextNode('$•••'));
      bigEl.appendChild(el('span', 'cents', '.••'));
    } else if (isNum(displayAmt)) {
      const parts = displayAmt.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).split('.');
      bigEl.appendChild(document.createTextNode('$' + parts[0]));
      bigEl.appendChild(el('span', 'cents', '.' + parts[1]));
    } else {
      bigEl.textContent = '—';
    }

    $('elReady').textContent = revealed ? money(d.readyToPayOut) : '$••••';

    const total = days.reduce((t, x) => t + (isNum(x.amount) ? x.amount : 0), 0);
    const avg = days.length ? total / days.length : null;
    $('elAvg').textContent = revealed ? (avg != null ? money(avg) : '—') : '$•••';

    const max = Math.max.apply(null, days.map(x => isNum(x.amount) ? x.amount : 0).concat([0]));
    const avgLine = $('elAvgLine');
    if (max > 0 && avg != null) {
      avgLine.style.display = 'block';
      avgLine.style.bottom = Math.min(96, Math.max(6, (avg / max) * 100)).toFixed(1) + '%';
    } else {
      avgLine.style.display = 'none';
    }

    const bars = $('elBars'), labels = $('elDays');
    bars.textContent = ''; labels.textContent = '';
    days.forEach(x => {
      const isSel = !!(selDay && selDay.date === x.date && !x.isToday);
      const b = el('i', (x.isToday ? 'today ' : '') + (isSel ? 'sel' : ''));
      const pct = max > 0 && isNum(x.amount) ? Math.max(6, x.amount / max * 100) : 6;
      b.style.height = pct + '%';

      const onPickDay = (e) => {
        if (!isEarningsRevealed()) return;
        e.stopPropagation();
        elSelectedDate = (elSelectedDate === x.date || x.isToday) ? null : x.date;
        renderEarnings(lastEarningsMsg);
      };
      b.addEventListener('click', onPickDay);
      bars.appendChild(b);

      const m = /^(\d{4})-(\d\d)-(\d\d)/.exec(x.date || '');
      const wd = m ? DOW[new Date(+m[1], +m[2] - 1, +m[3]).getDay()] : '';
      const s = el('span', (x.isToday ? 'today ' : '') + (x.partial ? 'part ' : '') + (isSel ? 'sel' : ''), wd);
      s.addEventListener('click', onPickDay);
      labels.appendChild(s);
    });
  }

  // ---------- optional T3 sessions switcher (activates automatically when T3SessionsUrl is configured) ----------
  const T3_TARGET_KEY = 'sidedash_t3_target';
  const T3_PAGE_SIZE = 36;
  let lastT3Data = null;
  let t3Enabled = false;
  let t3UserChoseDates = false;
  let t3Filter = 'all';
  let t3Target = 'pc';
  try {
    const saved = localStorage.getItem(T3_TARGET_KEY);
    if (saved === 'pc' || saved === 'mac') t3Target = saved;
  } catch {}
  let t3Limit = T3_PAGE_SIZE;
  let lastT3Sig = '';
  let t3ScrollBusyUntil = 0;
  let t3DeferredTimer = null;

  function setUpCardMode(showT3) {
    const card = $('upCard');
    if (card) card.classList.toggle('t3-mode', !!showT3);
    if ($('upToT3')) $('upToT3').classList.toggle('hide', !t3Enabled);
  }
  if ($('t3ToUp')) $('t3ToUp').addEventListener('click', () => { t3UserChoseDates = true; setUpCardMode(false); });
  if ($('upToT3')) $('upToT3').addEventListener('click', () => { t3UserChoseDates = false; setUpCardMode(true); });

  function syncT3DestUi() {
    const wrap = $('t3Dest');
    if (!wrap) return;
    wrap.querySelectorAll('button[data-dest]').forEach(btn => {
      btn.classList.toggle('sel', btn.dataset.dest === t3Target);
    });
  }
  syncT3DestUi();

  if ($('t3Dest')) {
    $('t3Dest').addEventListener('click', e => {
      const b = e.target.closest('button[data-dest]');
      if (!b) return;
      const next = b.dataset.dest === 'mac' ? 'mac' : 'pc';
      if (next === t3Target) return;
      t3Target = next;
      try { localStorage.setItem(T3_TARGET_KEY, t3Target); } catch {}
      syncT3DestUi();
    });
  }

  function t3DayBucket(tsSec) {
    if (!tsSec) return '';
    const d = new Date(tsSec * 1000);
    const now = new Date();
    const startToday = new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime();
    const startItem = new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
    const days = Math.round((startToday - startItem) / 86400000);
    if (days <= 0) return 'Today';
    if (days === 1) return 'Yesterday';
    if (days < 7) return days + ' days ago';
    return 'Earlier';
  }

  function renderT3Sessions(msg, forceRebuild) {
    const d = msg && msg.data ? msg.data : null;
    if (d) {
      if (d.enabled === false) {
        t3Enabled = false;
        setUpCardMode(false);
        return;
      }
      t3Enabled = true;
      lastT3Data = d;
      if (!t3UserChoseDates) setUpCardMode(true);
      else if ($('upToT3')) $('upToT3').classList.remove('hide');
    }
    const data = lastT3Data;
    const list = $('t3List');
    if (!list) return;

    const counts = (data && data.counts) || { needsYou: 0, working: 0, ready: 0, total: 0 };
    if ($('t3CntNeeds')) $('t3CntNeeds').textContent = counts.needsYou || 0;
    if ($('t3CntWork')) $('t3CntWork').textContent = counts.working || 0;
    if ($('t3CntReady')) $('t3CntReady').textContent = counts.ready || 0;

    const badge = $('t3Badge');
    if (badge) {
      badge.className = 't3-badge mono';
      if (counts.needsYou > 0) {
        badge.classList.add('needs');
        badge.textContent = counts.needsYou + ' need';
      } else if (counts.working > 0) {
        badge.classList.add('work');
        badge.textContent = counts.working + ' live';
      } else {
        badge.textContent = '';
      }
    }

    let items = (data && Array.isArray(data.items)) ? data.items : [];
    if (t3Filter === 'needs') items = items.filter(x => x.state === 'needs_you');
    else if (t3Filter === 'active') items = items.filter(x => x.state === 'needs_you' || x.state === 'working');

    const visible = items.slice(0, t3Limit);
    const sig = t3Filter + '|' + t3Limit + '|' + items.length + '|' + visible.map(x =>
      (x.envId || '') + ':' + x.threadId + ':' + x.state + ':' + x.reason + ':' + x.ago + ':' + x.title
    ).join('\n');
    if (!forceRebuild && sig === lastT3Sig) return;
    if (!forceRebuild && performance.now() < t3ScrollBusyUntil) {
      clearTimeout(t3DeferredTimer);
      t3DeferredTimer = setTimeout(() => renderT3Sessions(null, false), Math.max(80, t3ScrollBusyUntil - performance.now() + 40));
      return;
    }
    lastT3Sig = sig;

    const prevScroll = list.scrollTop;
    list.textContent = '';

    if (!items.length) {
      const emptyMsg = t3Filter === 'needs' ? 'Nothing waiting on you'
        : t3Filter === 'active' ? 'No active sessions right now'
        : 'No recent parent T3 sessions';
      list.appendChild(el('li', 'empty', emptyMsg));
      return;
    }

    let lastBucket = 'Today';
    visible.forEach((item, idx) => {
      if (idx > 0 && item.state !== 'needs_you' && item.state !== 'working') {
        const bucket = t3DayBucket(item.ts);
        if (bucket && bucket !== lastBucket) {
          lastBucket = bucket;
          const sep = el('li', 't3-sep mono');
          sep.appendChild(document.createTextNode(bucket));
          sep.appendChild(el('i'));
          list.appendChild(sep);
        }
      }

      const stCls = item.state === 'needs_you' ? 'st-needs'
        : item.state === 'working' ? 'st-work'
        : item.state === 'ready' ? 'st-ready' : 'st-idle';
      const dotCls = item.state === 'needs_you' ? 'dot t3d-needs'
        : item.state === 'working' ? 'dot t3d-work'
        : item.state === 'ready' ? 'dot t3d-ready' : 'dot t3d-idle';
      const li = el('li', stCls);
      if (item.color) li.style.setProperty('--pc', item.color);

      const icoWrap = el('div', 't3-ico');
      if (item.icon) {
        const img = document.createElement('img');
        img.src = item.icon;
        img.alt = item.project || '';
        icoWrap.appendChild(img);
      } else {
        icoWrap.appendChild(el('span', 't3-mono', (item.project || 'T').slice(0, 1).toUpperCase()));
      }
      icoWrap.appendChild(el('i', dotCls));
      li.appendChild(icoWrap);

      const mid = el('div');
      mid.appendChild(el('div', 'ttl ell', item.title || 'Untitled'));
      const metaRow = el('div', 'meta-row');
      metaRow.appendChild(el('span', 'meta ell', item.project || 'General'));
      const hostKey = item.host === 'mac' ? 'mac' : (item.host === 'laptop' ? 'laptop' : 'pc');
      const hostLbl = item.hostLabel || (hostKey === 'mac' ? 'Mac' : hostKey === 'laptop' ? 'Laptop' : 'PC');
      metaRow.appendChild(el('span', 't3-host mono h-' + hostKey, hostLbl));
      mid.appendChild(metaRow);
      li.appendChild(mid);

      const right = el('div', 't3-right');
      const pill = el('span', 't3-pill', item.reason || item.state);
      right.appendChild(pill);
      right.appendChild(el('span', 't3-ago mono', item.ago || ''));
      li.appendChild(right);

      li.addEventListener('click', () => {
        const dest = t3Target;
        const flashCls = dest === 'mac' ? 'flash-mac' : 'flash-pc';
        const origText = item.reason || item.state;
        li.classList.remove('flash-mac', 'flash-pc');
        li.classList.add(flashCls);
        pill.textContent = dest === 'mac' ? '→ Mac' : '→ PC';
        setTimeout(() => {
          li.classList.remove(flashCls);
          pill.textContent = origText;
        }, 900);
        send('t3.open', {
          threadId: item.threadId,
          envId: item.envId || '',
          project: item.project || '',
          target: dest
        });
      });
      list.appendChild(li);
    });

    if (visible.length < items.length) {
      list.appendChild(el('li', 't3-end mono', 'Scroll for more (' + visible.length + ' / ' + items.length + ')'));
    } else if (items.length > 6) {
      const days = (data && data.windowDays) || 7;
      list.appendChild(el('li', 't3-end mono', 'Last ' + days + ' days · ' + items.length + ' sessions'));
    }

    if (prevScroll > 0) list.scrollTop = prevScroll;
  }

  if ($('t3List')) {
    $('t3List').addEventListener('scroll', () => {
      const list = $('t3List');
      if (!list || !lastT3Data || !Array.isArray(lastT3Data.items)) return;
      if (t3Limit >= lastT3Data.items.length) return;
      if (list.scrollTop + list.clientHeight >= list.scrollHeight - 150) {
        t3Limit = Math.min(lastT3Data.items.length, t3Limit + 12);
        renderT3Sessions(null, true);
      }
    }, { passive: true });
  }

  if ($('t3Filt')) {
    $('t3Filt').addEventListener('click', e => {
      const b = e.target.closest('button[data-f]');
      if (!b) return;
      t3Filter = b.dataset.f;
      t3Limit = T3_PAGE_SIZE;
      $('t3Filt').querySelectorAll('button').forEach(x => x.classList.toggle('sel', x === b));
      if ($('t3List')) {
        resetSmoothScroll($('t3List'));
        $('t3List').scrollTop = 0;
      }
      renderT3Sessions(null, true);
    });
  }

  // ---------- coming up ----------
  const DOT = { school: 'var(--school)', test: 'var(--school)', birthday: 'var(--bday)', holiday: 'var(--hol)', reminder: 'transparent' };
  const URGENT_COLOR = { school: 'var(--school)', test: 'var(--school)', birthday: 'var(--bday)', holiday: 'var(--hol)', reminder: 'var(--rem)' };

  function renderComingUp(msg) {
    const d = msg.data;
    const list = $('upList');
    list.textContent = '';
    if (d === null || d === undefined) { setMeta($('upMeta'), '', msg); return; }
    setMeta($('upMeta'), '',
      msg.stale ? msg : (d.canvasText ? { stale: true, updatedText: d.canvasText } : msg));
    const rows = Array.isArray(d.rows) ? d.rows : [];
    if (!rows.length) {
      list.appendChild(el('li', 'empty', 'Nothing coming up'));
      return;
    }
    rows.slice(0, 6).forEach(r => {
      const li = el('li', r.soon ? 'urgent' : '');
      if (r.soon) li.style.setProperty('--u', URGENT_COLOR[r.kind] || 'var(--hol)');
      const dot = el('i', r.kind === 'reminder' ? 'dot rem' : 'dot');
      dot.style.background = DOT[r.kind] || 'var(--t3)';
      const mid = el('div');
      mid.appendChild(el('div', 'ttl ell', r.title));
      mid.appendChild(el('div', 'meta ell', r.meta));
      li.appendChild(dot);
      li.appendChild(mid);
      li.appendChild(el('span', 'cd mono ell' + (r.soon ? ' soon' : ''), r.countdown));
      if (r.id) {
        li.classList.add('can');
        li.dataset.id = r.id;
        if (r.id === armedId) arm(li, false);
      }
      list.appendChild(li);
    });
  }

  const CHECK = '<svg class="i" viewBox="0 0 24 24"><path d="M20 6 9 17l-5-5"/></svg>';
  const CROSS = '<svg class="i" viewBox="0 0 24 24"><path d="M18 6 6 18"/><path d="m6 6 12 12"/></svg>';
  let armedId = null, armTimer = 0;

  function arm(li, restart) {
    li.classList.add('arm');
    const cf = el('span', 'cf');
    const ok = el('button', 'ok');
    ok.innerHTML = CHECK + '<span>Done</span>';
    ok.setAttribute('aria-label', 'Mark done');
    const no = el('button', 'no');
    no.innerHTML = CROSS;
    no.setAttribute('aria-label', 'Cancel');
    cf.appendChild(ok);
    cf.appendChild(no);
    li.appendChild(cf);
    armedId = li.dataset.id;
    if (restart !== false) {
      clearTimeout(armTimer);
      armTimer = setTimeout(disarm, 6000);
    }
  }
  function disarm() {
    clearTimeout(armTimer);
    armedId = null;
    document.querySelectorAll('#upList li.arm').forEach(li => {
      li.classList.remove('arm');
      const cf = li.querySelector('.cf');
      if (cf) cf.remove();
    });
  }
  document.addEventListener('click', e => {
    const ok = e.target.closest('#upList .ok');
    if (ok) {
      const li = ok.closest('li');
      const id = li.dataset.id;
      disarm();
      li.classList.add('gone');
      send('comingUp.done', { id });
      return;
    }
    if (e.target.closest('#upList .no')) { disarm(); return; }
    const li = e.target.closest('#upList li.can');
    if (li && !li.classList.contains('arm') && !li.classList.contains('gone')) { disarm(); arm(li); return; }
    if (!e.target.closest('#upList li.arm')) disarm();
  });

  // ---------- lights ----------
  // hex = readable UI swatch color; rgb = true 100%-saturated hardware LED RGB (no white washout on strips).
  const SWATCHES = [
    { name: 'Warm white', hex: '#ffd3a1', k: 2700 },
    { name: 'Daylight', hex: '#f4f1ea', k: 5000 },
    { name: 'Candle', hex: '#ff9a3c', rgb: { r: 255, g: 90, b: 0 } },
    { name: 'Red', hex: '#ff1a1a', rgb: { r: 255, g: 0, b: 0 } },
    { name: 'Pink', hex: '#ff5ea8', rgb: { r: 255, g: 0, b: 110 } },
    { name: 'Purple', hex: '#a464ff', rgb: { r: 140, g: 0, b: 255 } },
    { name: 'Blue', hex: '#3d74ff', rgb: { r: 0, g: 24, b: 255 } },
    { name: 'Cyan', hex: '#28d2e6', rgb: { r: 0, g: 230, b: 255 } },
    { name: 'Green', hex: '#34d36c', rgb: { r: 0, g: 255, b: 20 } },
    { name: 'Lime', hex: '#b8e635', rgb: { r: 165, g: 255, b: 0 } },
    { name: 'Amber', hex: '#ffbc26', rgb: { r: 255, g: 160, b: 0 } },
    { name: 'Coral', hex: '#ff6a45', rgb: { r: 255, g: 40, b: 8 } }
  ];

  const swEls = SWATCHES.map(s => {
    const b = el('button');
    b.style.background = s.hex;
    b.setAttribute('aria-label', s.name);
    b.addEventListener('click', () => {
      if (s.k) send('lights.kelvin', { k: s.k });
      else send('lights.rgb', s.rgb);
    });
    $('ltSw').appendChild(b);
    return b;
  });

  const slider = $('ltSlider');
  let sliding = false;
  function paintSlider(v) {
    slider.style.setProperty('--fill', Math.max(4, v) + '%');
  }
  slider.addEventListener('input', () => {
    sliding = true;
    paintSlider(+slider.value);
    $('ltBri').textContent = slider.value + '%';
  });
  slider.addEventListener('change', () => {
    sliding = false;
    send('lights.brightness', { pct: Math.min(100, Math.max(1, +slider.value)) });
  });

  let sceneSig = '';

  function setRadialOpen(open) {
    const ov = $('ltRadial');
    if (!ov) return;
    ov.classList.toggle('open', !!open);
    ov.setAttribute('aria-hidden', open ? 'false' : 'true');
  }
  if ($('ltRadBtn')) $('ltRadBtn').addEventListener('click', () => setRadialOpen(!$('ltRadial').classList.contains('open')));
  if ($('ltRadClose')) $('ltRadClose').addEventListener('click', () => setRadialOpen(false));

  function buildRadialSvg(targets, activeIdx) {
    const svg = $('ltRadSvg');
    if (!svg || !targets.length) return;
    const ns = 'http://www.w3.org/2000/svg';
    svg.textContent = '';

    const ringItems = targets.slice(1);
    const n = ringItems.length;
    const rIn = 52, rOut = 136, gapDeg = 3.5;

    function polar(r, deg) {
      const rad = (deg - 90) * Math.PI / 180;
      return [r * Math.cos(rad), r * Math.sin(rad)];
    }

    function wedgePath(a0, a1) {
      const [x1, y1] = polar(rOut, a0);
      const [x2, y2] = polar(rOut, a1);
      const [x3, y3] = polar(rIn, a1);
      const [x4, y4] = polar(rIn, a0);
      const large = (a1 - a0) > 180 ? 1 : 0;
      return `M ${x1.toFixed(1)} ${y1.toFixed(1)} A ${rOut} ${rOut} 0 ${large} 1 ${x2.toFixed(1)} ${y2.toFixed(1)} L ${x3.toFixed(1)} ${y3.toFixed(1)} A ${rIn} ${rIn} 0 ${large} 0 ${x4.toFixed(1)} ${y4.toFixed(1)} Z`;
    }

    if (n > 0) {
      const step = 360 / n;
      ringItems.forEach((t, idx) => {
        const targetIdx = idx + 1;
        const sel = targetIdx === activeIdx;
        const centerDeg = idx * step;
        const a0 = centerDeg - step / 2 + gapDeg / 2;
        const a1 = centerDeg + step / 2 - gapDeg / 2;
        const col = t.on && t.colorHex ? t.colorHex : '#475569';

        const g = document.createElementNS(ns, 'g');
        g.setAttribute('class', 'rad-slice');

        const path = document.createElementNS(ns, 'path');
        path.setAttribute('d', wedgePath(a0, a1));
        path.setAttribute('fill', t.on ? col : 'rgba(255,255,255,0.06)');
        path.setAttribute('fill-opacity', t.on ? (sel ? '0.34' : '0.20') : (sel ? '0.16' : '0.07'));
        path.setAttribute('stroke', sel ? '#f8fafc' : (t.on ? col : 'rgba(255,255,255,0.14)'));
        path.setAttribute('stroke-width', sel ? '2.2' : '1.1');
        g.appendChild(path);

        const [lx, ly] = polar((rIn + rOut) / 2, centerDeg);
        const dot = document.createElementNS(ns, 'circle');
        dot.setAttribute('cx', lx.toFixed(1));
        dot.setAttribute('cy', (ly - 14).toFixed(1));
        dot.setAttribute('r', '3.6');
        dot.setAttribute('fill', t.on ? col : 'rgba(148,163,184,0.35)');
        g.appendChild(dot);

        const lbl = document.createElementNS(ns, 'text');
        lbl.setAttribute('class', 'rad-lbl');
        lbl.setAttribute('x', lx.toFixed(1));
        lbl.setAttribute('y', (ly + 1).toFixed(1));
        lbl.textContent = t.label;
        g.appendChild(lbl);

        const sub = document.createElementNS(ns, 'text');
        sub.setAttribute('class', 'rad-sub');
        sub.setAttribute('x', lx.toFixed(1));
        sub.setAttribute('y', (ly + 14).toFixed(1));
        sub.textContent = t.available === false ? 'Off' : (t.on ? (isNum(t.brightnessPct) ? Math.round(t.brightnessPct) + '%' : 'On') : 'Off');
        g.appendChild(sub);

        g.addEventListener('click', () => {
          send('lights.target.set', { index: targetIdx });
          setRadialOpen(false);
        });
        g.addEventListener('contextmenu', e => {
          e.preventDefault();
          send('lights.toggle', { index: targetIdx });
        });
        svg.appendChild(g);
      });
    }

    // Center hub = target 0 (e.g. "All Lights")
    const hub = targets[0];
    const hubSel = activeIdx === 0;
    const hubCol = hub.on && hub.colorHex ? hub.colorHex : '#475569';
    const hg = document.createElementNS(ns, 'g');
    hg.setAttribute('class', 'rad-slice');

    const hc = document.createElementNS(ns, 'circle');
    hc.setAttribute('cx', '0');
    hc.setAttribute('cy', '0');
    hc.setAttribute('r', String(rIn - 6));
    hc.setAttribute('fill', hub.on ? hubCol : '#131621');
    hc.setAttribute('fill-opacity', hub.on ? (hubSel ? '0.42' : '0.24') : '0.92');
    hc.setAttribute('stroke', hubSel ? '#f8fafc' : (hub.on ? hubCol : 'rgba(255,255,255,0.22)'));
    hc.setAttribute('stroke-width', hubSel ? '2.4' : '1.2');
    hg.appendChild(hc);

    const hl = document.createElementNS(ns, 'text');
    hl.setAttribute('class', 'rad-lbl');
    hl.setAttribute('x', '0');
    hl.setAttribute('y', '-2');
    hl.textContent = hub.label;
    hg.appendChild(hl);

    const hs = document.createElementNS(ns, 'text');
    hs.setAttribute('class', 'rad-sub');
    hs.setAttribute('x', '0');
    hs.setAttribute('y', '13');
    hs.textContent = hub.on ? (isNum(hub.brightnessPct) ? Math.round(hub.brightnessPct) + '%' : 'On') : 'Off';
    hg.appendChild(hs);

    hg.addEventListener('click', () => {
      send('lights.target.set', { index: 0 });
      setRadialOpen(false);
    });
    hg.addEventListener('contextmenu', e => {
      e.preventDefault();
      send('lights.toggle', { index: 0 });
    });
    svg.appendChild(hg);
  }

  function renderLights(msg) {
    const d = msg.data;
    const problem = d && d.problem ? d.problem : '';
    const bad = !!d && (d.available === false || !!problem);
    setMeta($('ltMeta'), problem || (d && d.available === false ? 'Unavailable' : ''), { stale: !problem && msg.stale, updatedText: msg.updatedText });
    if (!d) { $('ltCtls').classList.add('off'); $('ltTog').classList.add('off'); return; }
    $('ltTarget').textContent = d.targetLabel || '';
    if ($('ltRadLbl')) $('ltRadLbl').textContent = d.targetLabel || 'Zones';
    $('ltTog').classList.toggle('on', !!d.on);
    $('ltCtls').classList.toggle('off', bad);
    $('ltTog').classList.toggle('off', bad);

    const targets = Array.isArray(d.targets) ? d.targets : [];
    buildRadialSvg(targets, d.targetIndex || 0);

    const quick = $('ltQuick'), more = $('ltMore');
    quick.textContent = ''; more.textContent = '';
    $('ltCtls').parentNode.classList.toggle('multi', targets.length > 0);
    // Top 2 quick tiles: target 0 + target 1 (or the currently active outer zone in slot 2).
    const slotIndices = targets.length <= 1 ? [0] : [0, (d.targetIndex > 1 && d.targetIndex < targets.length) ? d.targetIndex : 1];
    slotIndices.forEach(i => {
      const t = targets[i];
      if (!t) return;
      const sel = i === d.targetIndex;
      const tile = el('button', 'qt' + (sel ? ' sel' : '') + (t.on ? ' on' : '') + (t.available === false ? ' gone' : ''));
      tile.style.setProperty('--c', t.on && t.colorHex ? t.colorHex : '#64748b');
      const tx = el('span', 'tx');
      tx.appendChild(el('b', 'ell', t.label));
      tx.appendChild(el('span', 'mono', t.available === false ? 'Unavailable' : t.on ? (isNum(t.brightnessPct) ? Math.round(t.brightnessPct) + '%' : 'On') : 'Off'));
      tile.appendChild(tx);
      const sw = el('span', 'tog' + (t.on ? ' on' : ''));
      sw.setAttribute('role', 'switch');
      sw.addEventListener('click', e => { e.stopPropagation(); send('lights.toggle', { index: i }); });
      tile.appendChild(sw);
      tile.addEventListener('click', () => send('lights.target.set', { index: i }));
      quick.appendChild(tile);
    });
    $('ltCtls').style.setProperty('--lc', d.on && d.colorHex ? d.colorHex : 'var(--t1)');

    const label = d.colorLabel || '';
    const low = label.toLowerCase();
    SWATCHES.forEach((s, i) => swEls[i].classList.toggle('sel', !!label && low.startsWith(s.name.toLowerCase())));

    const cur = $('ltColor');
    cur.textContent = '';
    const cut = label.indexOf(' · ');
    if (cut >= 0) {
      cur.appendChild(el('b', null, label.slice(0, cut)));
      cur.appendChild(document.createTextNode(label.slice(cut)));
    } else if (label) cur.appendChild(el('b', null, label));

    if (!sliding) {
      const v = isNum(d.brightnessPct) ? Math.min(100, Math.max(1, Math.round(d.brightnessPct))) : null;
      $('ltBri').textContent = v == null ? '—' : v + '%';
      if (v != null) { slider.value = v; paintSlider(v); }
    }

    const scenes = Array.isArray(d.scenes) ? d.scenes : [];
    const sig = JSON.stringify(scenes);
    if (sig !== sceneSig) {
      sceneSig = sig;
      const box = $('ltScenes');
      box.textContent = '';
      scenes.forEach(sc => {
        const b = el('button', null, sc.label);
        b.addEventListener('click', () => send('lights.scene', { entityId: sc.entityId }));
        box.appendChild(b);
      });
    }
  }

  // ---------- media ----------
  const ICON_PLAY = '<polygon points="6 3 20 12 6 21 6 3" fill="currentColor" stroke="none"/>';
  const ICON_PAUSE = '<rect x="14" y="4" width="4" height="16" rx="1" fill="currentColor" stroke="none"/><rect x="6" y="4" width="4" height="16" rx="1" fill="currentColor" stroke="none"/>';
  let media = null, mediaTimer = 0;

  function paintMedia() {
    if (!media) return;
    let pos = media.pos;
    if (media.playing) pos += (Date.now() - media.at) / 1000;
    if (media.dur > 0) pos = Math.min(pos, media.dur);
    pos = Math.max(0, pos);
    $('npProg').style.width = media.dur > 0 ? (pos / media.dur * 100) + '%' : '0';
    $('npTime').textContent = mmss(pos) + (media.dur > 0 ? ' / ' + mmss(media.dur) : '');
    nudgeVideoSync(pos);
  }
  function stopMediaTimer() { if (mediaTimer) { clearInterval(mediaTimer); mediaTimer = 0; } }

  function renderMedia(msg) {
    const d = msg.data;
    const art = $('npArt');
    art.textContent = '';
    if (!d) {
      media = null;
      stopMediaTimer();
      $('npSong').textContent = 'Nothing playing';
      $('npBy').textContent = '';
      $('npProg').style.width = '0';
      $('npTime').textContent = '';
      $('npPP').innerHTML = ICON_PLAY;
      $('npBtns').classList.add('off');
      $('npBg').style.backgroundImage = '';
      syncMusicVideo();
      return;
    }
    $('npBtns').classList.remove('off');
    $('npSong').textContent = d.title || '';
    $('npBy').textContent = [d.artist, d.app].filter(Boolean).join(' · ');
    $('npBg').style.backgroundImage = d.artDataUri ? 'url("' + d.artDataUri + '")' : '';
    if (d.artDataUri) {
      const img = el('img');
      img.alt = '';
      img.src = d.artDataUri;
      art.appendChild(img);
    }
    $('npPP').innerHTML = d.playing ? ICON_PAUSE : ICON_PLAY;
    media = { pos: isNum(d.positionSec) ? d.positionSec : 0, dur: isNum(d.durationSec) ? d.durationSec : 0, playing: !!d.playing, at: Date.now() };
    paintMedia();
    stopMediaTimer();
    if (media.playing) mediaTimer = setInterval(paintMedia, 1000);
    syncMusicVideo();
  }

  // ---------- synced 1080p music video (frame-cleaned YouTube embed + direct <video> PLL sync) ----------
  let musicVideo = null;
  let vidReady = false;
  let vidMinimized = false;
  let vidLoadedId = '';
  let vidCollapseTimer = 0;
  let vidFallbackTimer = 0;
  const npVid = $('npVid');
  const npVidWrap = $('npVidWrap');
  const dashEl = $('dash');
  const npVidPop = $('npVidPop');
  const npVidFs = $('npVidFs');
  const npVidFsIcon = $('npVidFsIcon');
  const VID_FS_TTL_MS = 20 * 60 * 1000;
  const ICON_FS_ENTER = '<path d="M15 3h6v6M9 21H3v-6M21 3l-7 7M3 21l7-7"/>';
  const ICON_FS_EXIT = '<path d="M4 14h6v6M20 10h-6V4M14 10l7-7M3 21l7-7"/>';
  let vidFullscreen = false;
  let vidFsRevertTimer = 0;

  function setVidFullscreen(on) {
    vidFullscreen = !!on;
    clearTimeout(vidFsRevertTimer);
    vidFsRevertTimer = 0;
    try {
      localStorage.setItem('sd.vidFs', vidFullscreen ? '1' : '0');
      if (!vidFullscreen) localStorage.removeItem('sd.vidFsStoppedAt');
    } catch {}
    npVidFsIcon.innerHTML = vidFullscreen ? ICON_FS_EXIT : ICON_FS_ENTER;
    npVidFs.setAttribute('aria-label', vidFullscreen ? 'Exit fullscreen video' : 'Fullscreen video');
    dashEl.classList.toggle('vid-fs', vidFullscreen);
  }

  function updateFsTimer(isPlaying) {
    if (!vidFullscreen) {
      clearTimeout(vidFsRevertTimer);
      vidFsRevertTimer = 0;
      return;
    }
    if (isPlaying) {
      clearTimeout(vidFsRevertTimer);
      vidFsRevertTimer = 0;
      try { localStorage.removeItem('sd.vidFsStoppedAt'); } catch {}
      return;
    }
    if (vidFsRevertTimer) return;
    let stoppedAt = Date.now();
    try {
      const saved = parseInt(localStorage.getItem('sd.vidFsStoppedAt') || '', 10);
      if (isFinite(saved) && saved > 0) stoppedAt = saved;
      else localStorage.setItem('sd.vidFsStoppedAt', String(stoppedAt));
    } catch {}
    const remaining = VID_FS_TTL_MS - (Date.now() - stoppedAt);
    if (remaining <= 0) {
      setVidFullscreen(false);
    } else {
      vidFsRevertTimer = setTimeout(() => {
        vidFsRevertTimer = 0;
        if (!(media && media.playing)) setVidFullscreen(false);
      }, remaining);
    }
  }

  // Restore saved fullscreen preference if it hasn't expired (20 min after music stopped).
  (function initVidFs() {
    try {
      if (localStorage.getItem('sd.vidFs') === '1') {
        const stoppedAt = parseInt(localStorage.getItem('sd.vidFsStoppedAt') || '', 10);
        if (isFinite(stoppedAt) && stoppedAt > 0 && (Date.now() - stoppedAt) >= VID_FS_TTL_MS) {
          setVidFullscreen(false);
        } else {
          setVidFullscreen(true);
          if (isFinite(stoppedAt) && stoppedAt > 0) updateFsTimer(false);
        }
      }
    } catch {}
  })();

  function expectedMediaPos() {
    if (!media) return 0;
    let pos = media.pos;
    if (media.playing) pos += (Date.now() - media.at) / 1000;
    if (media.dur > 0) pos = Math.min(pos, media.dur);
    return Math.max(0, pos);
  }

  function nudgeVideoSync(targetPos) {
    if (!musicVideo || !vidLoadedId || !npVid.contentWindow) return;
    try {
      npVid.contentWindow.postMessage(JSON.stringify({
        type: 'sdSync',
        pos: targetPos,
        playing: !!(media && media.playing)
      }), '*');
    } catch {}
  }

  function updateVideoLayout() {
    const isPlaying = !!(media && media.playing);
    updateFsTimer(isPlaying);
    const hasVideo = !!(musicVideo && musicVideo.videoId && isPlaying);
    const alreadyOpen = dashEl.classList.contains('vid-open');
    const shouldOpen = hasVideo && !vidMinimized && (vidReady || alreadyOpen);

    if (shouldOpen) {
      clearTimeout(vidCollapseTimer);
      vidCollapseTimer = 0;
      npVidWrap.classList.remove('preloading');
      dashEl.classList.add('vid-open');
      npVidPop.classList.remove('avail');
      return;
    }

    if (hasVideo && !vidMinimized && !vidReady) {
      npVidWrap.classList.add('preloading');
      npVidPop.classList.remove('avail');
      return;
    }

    npVidWrap.classList.remove('preloading');
    npVidPop.classList.toggle('avail', hasVideo && vidReady && vidMinimized);

    if (hasVideo && vidMinimized) {
      clearTimeout(vidCollapseTimer);
      vidCollapseTimer = 0;
      dashEl.classList.remove('vid-open');
      return;
    }

    if (alreadyOpen && !vidCollapseTimer) {
      vidCollapseTimer = setTimeout(() => {
        vidCollapseTimer = 0;
        if (!(musicVideo && musicVideo.videoId && media && media.playing)) {
          dashEl.classList.remove('vid-open');
        }
      }, 1500);
    }
  }

  function loadYouTubeEmbed(videoId) {
    const start = Math.floor(expectedMediaPos() + 1);
    vidLoadedId = videoId;
    vidReady = false;
    clearTimeout(vidFallbackTimer);
    npVidWrap.classList.remove('playing');
    if (!dashEl.classList.contains('vid-open')) npVidWrap.classList.add('preloading');
    npVid.src = 'https://www.youtube.com/embed/' + encodeURIComponent(videoId) +
      '?autoplay=1&mute=1&controls=0&disablekb=1&fs=0&iv_load_policy=3&modestbranding=1&rel=0&playsinline=1&vq=hd1080&start=' + start;
  }

  window.addEventListener('message', e => {
    if (!vidLoadedId || !e.data || typeof e.data !== 'string') return;
    let m;
    try { m = JSON.parse(e.data); } catch { return; }
    if (m && m.type === 'sdVidReady') {
      clearTimeout(vidFallbackTimer);
      vidFallbackTimer = 0;
      vidReady = true;
      if (media && media.playing) {
        nudgeVideoSync(expectedMediaPos());
        npVidWrap.classList.remove('preloading');
        npVidWrap.classList.add('playing');
      }
      updateVideoLayout();
    } else if (m && m.type === 'sdVidEnded') {
      npVidWrap.classList.remove('playing');
    }
  });

  function syncMusicVideo() {
    if (!musicVideo || !musicVideo.videoId) {
      updateVideoLayout();
      return;
    }
    if (!media || !media.playing) {
      nudgeVideoSync(expectedMediaPos());
      updateVideoLayout();
      return;
    }
    if (vidLoadedId !== musicVideo.videoId) {
      loadYouTubeEmbed(musicVideo.videoId);
    } else {
      nudgeVideoSync(expectedMediaPos());
      if (vidReady) npVidWrap.classList.add('playing');
    }
    updateVideoLayout();
  }

  function renderMusicVideo(msg) {
    const d = msg.data;
    if (!d || !d.videoId) {
      musicVideo = null;
      vidReady = false;
      vidMinimized = false;
      clearTimeout(vidFallbackTimer);
      vidFallbackTimer = 0;
      npVidWrap.classList.remove('playing', 'preloading');
      if (vidLoadedId) {
        vidLoadedId = '';
        npVid.src = 'about:blank';
      }
      clearTimeout(vidCollapseTimer);
      vidCollapseTimer = 0;
      dashEl.classList.remove('vid-open');
      npVidPop.classList.remove('avail');
      return;
    }
    if (musicVideo && musicVideo.videoId === d.videoId) {
      syncMusicVideo();
      return;
    }
    musicVideo = d;
    vidMinimized = false;
    if (media && media.playing) loadYouTubeEmbed(d.videoId);
    updateVideoLayout();
  }

  npVidFs.addEventListener('click', () => {
    setVidFullscreen(!vidFullscreen);
    updateFsTimer(!!(media && media.playing));
  });
  $('npVidMin').addEventListener('click', () => {
    vidMinimized = true;
    updateVideoLayout();
  });
  npVidPop.addEventListener('click', () => {
    vidMinimized = false;
    syncMusicVideo();
  });

  // ---------- Multi-Theme Studio Audio Spectrum Visualizer ----------
  const VIZ_COLS = 32;
  const VIZ_THEMES = [
    { id: 'wave', name: 'Dual Wave' },
    { id: 'led', name: 'Retro LED' },
    { id: 'pills', name: 'Mirrored Bars' },
    { id: 'kitt2008', name: 'Knight Rider' },
    { id: 'future', name: 'Orbital Pulse' }
  ];
  let vizThemeIdx = 0;
  try {
    const saved = localStorage.getItem('sd.vizTheme');
    const idx = VIZ_THEMES.findIndex(t => t.id === saved);
    if (idx >= 0) vizThemeIdx = idx;
  } catch {}

  const vizTarget = new Float32Array(VIZ_COLS);
  const vizOuter = new Float32Array(VIZ_COLS);
  const vizInner = new Float32Array(VIZ_COLS);
  const vizPeak = new Float32Array(VIZ_COLS);
  const vizPeakHold = new Float32Array(VIZ_COLS);
  const vizCanvas = $('vizCanvas');
  const vizCtx = vizCanvas.getContext('2d', { alpha: false }) || vizCanvas.getContext('2d');
  const vizBadge = $('vizBadge');
  const VIZ_FRAME_MS = 48; // ~20 fps timer-driven paint (zero 60 Hz requestAnimationFrame compositor wake)
  let vizBadgeTimer = 0;
  let vizActive = false;
  let vizLastFrame = 0;
  let vizLastMsgAt = 0;
  let vizTimer = 0;
  let vizCacheW = 0;
  let vizCacheOuter = null;
  let vizCacheCore = null;
  let vizCacheKitt = null;
  let vizCacheCyan = null;
  let vizCacheViolet = null;

  function ensureVizGrads(ctx, cw) {
    if (vizCacheW === cw && vizCacheOuter) return;
    vizCacheW = cw;
    vizCacheOuter = makeRainbowGrad(ctx, cw, false);
    vizCacheCore = makeRainbowGrad(ctx, cw, true);
    vizCacheKitt = ctx.createLinearGradient(0, 0, cw, 0);
    vizCacheKitt.addColorStop(0, '#991b1b');
    vizCacheKitt.addColorStop(0.5, '#ff1e1e');
    vizCacheKitt.addColorStop(1, '#991b1b');
    vizCacheCyan = ctx.createLinearGradient(0, 0, cw, 0);
    vizCacheCyan.addColorStop(0, '#0066ff');
    vizCacheCyan.addColorStop(0.5, '#00f0ff');
    vizCacheCyan.addColorStop(1, '#7c3aed');
    vizCacheViolet = ctx.createLinearGradient(0, 0, cw, 0);
    vizCacheViolet.addColorStop(0, '#7c3aed');
    vizCacheViolet.addColorStop(0.5, '#e879f9');
    vizCacheViolet.addColorStop(1, '#00f0ff');
  }

  function showVizBadge(name) {
    vizBadge.textContent = name;
    vizBadge.classList.add('show');
    clearTimeout(vizBadgeTimer);
    vizBadgeTimer = setTimeout(() => vizBadge.classList.remove('show'), 1600);
  }

  $('vizBay').addEventListener('click', () => {
    vizThemeIdx = (vizThemeIdx + 1) % VIZ_THEMES.length;
    const t = VIZ_THEMES[vizThemeIdx];
    try { localStorage.setItem('sd.vizTheme', t.id); } catch {}
    showVizBadge(t.name);
    kickViz();
  });

  function makeRainbowGrad(ctx, cw, vibrant) {
    const g = ctx.createLinearGradient(0, 0, cw, 0);
    if (vibrant) {
      g.addColorStop(0.00, '#0066ff');
      g.addColorStop(0.22, '#00d4ff');
      g.addColorStop(0.45, '#00e676');
      g.addColorStop(0.68, '#ff9e00');
      g.addColorStop(0.86, '#ff006e');
      g.addColorStop(1.00, '#8338ec');
    } else {
      g.addColorStop(0.00, '#2979ff');
      g.addColorStop(0.22, '#00e5ff');
      g.addColorStop(0.45, '#00ff88');
      g.addColorStop(0.68, '#ffbe0b');
      g.addColorStop(0.86, '#ff2a85');
      g.addColorStop(1.00, '#b5179e');
    }
    return g;
  }

  function groupBands(arr, count) {
    const out = new Float32Array(count);
    for (let i = 0; i < count; i++) {
      const s0 = Math.max(1, Math.floor((i * (VIZ_COLS - 1)) / count) + 1);
      const s1 = Math.max(s0 + 1, Math.floor(((i + 1) * (VIZ_COLS - 1)) / count) + 1);
      let pk = 0;
      for (let j = s0; j < s1 && j < VIZ_COLS; j++) if (arr[j] > pk) pk = arr[j];
      out[i] = pk;
    }
    return out;
  }

  function drawMirroredWave(ctx, pts, w, h, grad, alpha) {
    const midY = h / 2;
    const n = pts.length;
    if (n < 2) return;
    ctx.save();
    ctx.globalAlpha = alpha;
    ctx.fillStyle = grad;
    ctx.beginPath();
    // Top half (left -> right)
    ctx.moveTo(pts[0].x, midY);
    for (let i = 0; i < n; i++) {
      const p = pts[i];
      const next = pts[Math.min(n - 1, i + 1)];
      const mx = (p.x + next.x) * 0.5;
      const my = midY - (p.y + next.y) * 0.5;
      ctx.quadraticCurveTo(p.x, midY - p.y, mx, my);
    }
    ctx.lineTo(pts[n - 1].x, midY);
    // Bottom half mirrored (right -> left)
    for (let i = n - 1; i >= 0; i--) {
      const p = pts[i];
      const prev = pts[Math.max(0, i - 1)];
      const mx = (p.x + prev.x) * 0.5;
      const my = midY + (p.y + prev.y) * 0.5;
      ctx.quadraticCurveTo(p.x, midY + p.y, mx, my);
    }
    ctx.closePath();
    ctx.fill();
    ctx.restore();
  }

  function drawSmoothStroke(ctx, pts, midY, dir, strokeStyle, lineWidth, alpha) {
    const n = pts.length;
    if (n < 2) return;
    ctx.save();
    ctx.globalAlpha = alpha;
    ctx.strokeStyle = strokeStyle;
    ctx.lineWidth = lineWidth;
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.beginPath();
    ctx.moveTo(pts[0].x, midY + dir * pts[0].y);
    for (let i = 0; i < n - 1; i++) {
      const p0 = pts[i];
      const p1 = pts[i + 1];
      const mx = (p0.x + p1.x) * 0.5;
      const my = midY + dir * (p0.y + p1.y) * 0.5;
      ctx.quadraticCurveTo(p0.x, midY + dir * p0.y, mx, my);
    }
    const last = pts[n - 1];
    ctx.lineTo(last.x, midY + dir * last.y);
    ctx.stroke();
    ctx.restore();
  }

  function paintVizFrame() {
    vizTimer = 0;
    const ts = performance.now();
    const dt = vizLastFrame ? Math.min(0.10, (ts - vizLastFrame) / 1000) : 0.05;
    vizLastFrame = ts;

    if (webview && vizActive && vizLastMsgAt && (ts - vizLastMsgAt) > 280) {
      vizActive = false;
      vizTarget.fill(0);
    }

    if (!webview && media && media.playing) {
      vizActive = true;
      const t = ts * 0.004;
      for (let c = 0; c < VIZ_COLS; c++) {
        const env = 0.55 + 0.45 * Math.sin(t * (1.1 + c * 0.17) + c * 0.7);
        const shape = 1.0 - (c / VIZ_COLS) * 0.45;
        vizTarget[c] = Math.max(0.08, Math.min(0.98, env * shape));
      }
    }

    const relOuter = 1 - Math.exp(-dt * 18);
    const atkInner = 1 - Math.exp(-dt * 52);
    const relInner = 1 - Math.exp(-dt * 22);
    let anyMoving = false;
    let energy = 0;

    for (let c = 0; c < VIZ_COLS; c++) {
      const target = vizActive ? vizTarget[c] : 0;
      vizOuter[c] = target >= vizOuter[c] ? target : vizOuter[c] + (target - vizOuter[c]) * relOuter;
      const innerT = target * 0.66;
      vizInner[c] += (innerT - vizInner[c]) * (innerT >= vizInner[c] ? atkInner : relInner);
      if (vizOuter[c] >= vizPeak[c]) {
        vizPeak[c] = vizOuter[c];
        vizPeakHold[c] = 0.16;
      } else if (vizPeakHold[c] > 0) {
        vizPeakHold[c] -= dt;
      } else {
        vizPeak[c] = Math.max(0, vizPeak[c] - dt * 1.65);
      }
      if (vizOuter[c] < 0.003) vizOuter[c] = 0;
      if (vizInner[c] < 0.003) vizInner[c] = 0;
      if (vizOuter[c] > 0.003 || vizInner[c] > 0.003 || vizPeak[c] > 0.003) anyMoving = true;
      energy += vizOuter[c];
    }
    energy /= VIZ_COLS;

    const cw = vizCanvas.clientWidth || 360;
    const ch = vizCanvas.clientHeight || 86;
    if (vizCanvas.width !== cw || vizCanvas.height !== ch) {
      vizCanvas.width = cw;
      vizCanvas.height = ch;
    }
    ensureVizGrads(vizCtx, cw);
    vizCtx.fillStyle = '#121212';
    vizCtx.fillRect(0, 0, cw, ch);

    const midY = ch * 0.5;
    const isFs = dashEl.classList.contains('vid-open') && dashEl.classList.contains('vid-fs');
    const theme = VIZ_THEMES[vizThemeIdx].id;

    if (theme === 'wave') {
      vizCtx.strokeStyle = 'rgba(255,255,255,0.035)';
      vizCtx.lineWidth = 1;
      vizCtx.beginPath();
      vizCtx.moveTo(0, Math.round(ch * 0.25) + 0.5); vizCtx.lineTo(cw, Math.round(ch * 0.25) + 0.5);
      vizCtx.moveTo(0, Math.round(ch * 0.75) + 0.5); vizCtx.lineTo(cw, Math.round(ch * 0.75) + 0.5);
      vizCtx.stroke();
      vizCtx.strokeStyle = anyMoving ? 'rgba(255,255,255,0.12)' : 'rgba(255,255,255,0.06)';
      vizCtx.beginPath();
      vizCtx.moveTo(0, Math.round(midY) + 0.5); vizCtx.lineTo(cw, Math.round(midY) + 0.5);
      vizCtx.stroke();

      const outerGrad = vizCacheOuter;
      const coreGrad = vizCacheCore;
      const nodes = isFs ? 34 : 24;
      const maxAmp = (ch * 0.5) - 3;
      const gO = groupBands(vizOuter, nodes);
      const gI = groupBands(vizInner, nodes);
      const outerPts = [], innerPts = [];
      for (let i = 0; i < nodes; i++) {
        const t = i / (nodes - 1);
        outerPts.push({ x: t * cw, y: gO[i] * maxAmp });
        innerPts.push({ x: Math.min(1, t + 0.012) * cw, y: gI[i] * maxAmp });
      }
      if (anyMoving) {
        drawMirroredWave(vizCtx, outerPts, cw, ch, outerGrad, 0.30);
        drawMirroredWave(vizCtx, innerPts, cw, ch, coreGrad, 0.94);
        drawSmoothStroke(vizCtx, outerPts, midY, -1, outerGrad, 1.3, 0.50);
        drawSmoothStroke(vizCtx, outerPts, midY, 1, outerGrad, 1.3, 0.50);
        vizCtx.save();
        vizCtx.strokeStyle = outerGrad;
        vizCtx.globalAlpha = Math.min(0.28, 0.08 + energy * 0.35);
        vizCtx.lineWidth = 1;
        vizCtx.beginPath(); vizCtx.moveTo(0, midY); vizCtx.lineTo(cw, midY); vizCtx.stroke();
        vizCtx.restore();
      }
    } else if (theme === 'led') {
      // Classic Petru Sync 10-row rainbow LED brick matrix with floating peak-hold bricks
      const cols = isFs ? 36 : 24;
      const rows = 10;
      const padX = 10, padY = 8, gapX = 3, gapY = 3;
      const bw = (cw - padX * 2 - gapX * (cols - 1)) / cols;
      const bh = (ch - padY * 2 - gapY * (rows - 1)) / rows;
      const gL = groupBands(vizOuter, cols);
      const gP = groupBands(vizPeak, cols);
      for (let c = 0; c < cols; c++) {
        const hue = Math.round((215 - (c / (cols - 1)) * 270 + 360) % 360);
        const lit = gL[c] > 0.03 ? Math.max(1, Math.round(gL[c] * rows)) : 0;
        const pk = gP[c] > 0.06 ? Math.min(rows - 1, Math.max(0, Math.round(gP[c] * rows) - 1)) : -1;
        const x = padX + c * (bw + gapX);
        for (let r = 0; r < rows; r++) {
          const y = ch - padY - (r + 1) * bh - r * gapY;
          if (r < lit) {
            vizCtx.fillStyle = `hsl(${hue}, 96%, 58%)`;
          } else if (r === pk && pk >= lit) {
            vizCtx.fillStyle = `hsl(${hue}, 100%, 78%)`;
          } else {
            vizCtx.fillStyle = 'rgba(255,255,255,0.045)';
          }
          vizCtx.fillRect(x, y, bw, bh);
        }
      }
    } else if (theme === 'pills') {
      // Mirrored Center-Out Rainbow Pills
      const cols = isFs ? 52 : 34;
      const padX = 10, gap = 3;
      const bw = Math.min(5, (cw - padX * 2 - gap * (cols - 1)) / cols);
      const step = (cw - padX * 2) / cols;
      const gL = groupBands(vizOuter, cols);
      vizCtx.strokeStyle = 'rgba(255,26,26,0.20)';
      vizCtx.beginPath(); vizCtx.moveTo(padX, midY); vizCtx.lineTo(cw - padX, midY); vizCtx.stroke();
      for (let c = 0; c < cols; c++) {
        const lvl = gL[c];
        const bh = lvl > 0.02 ? Math.max(6, lvl * (ch - 14)) : 3;
        const x = padX + c * step + (step - bw) * 0.5;
        const y = midY - bh * 0.5;
        vizCtx.fillStyle = lvl > 0.02 ? '#ff1a1a' : 'rgba(255,26,26,0.18)';
        vizCtx.beginPath();
        vizCtx.roundRect(x, y, bw, bh, bw * 0.5);
        vizCtx.fill();
      }
    } else if (theme === 'kitt2008') {
      // Knight Rider: crimson laser oscilloscope wave (zero shadowBlur passes)
      const gL = groupBands(vizOuter, isFs ? 44 : 28);
      const pts = [];
      for (let i = 0; i < gL.length; i++) {
        const t = i / (gL.length - 1);
        const win = Math.sin(t * Math.PI);
        pts.push({ x: t * cw, y: gL[i] * ((ch * 0.5) - 5) * (0.25 + 0.75 * win) });
      }
      if (anyMoving) {
        drawMirroredWave(vizCtx, pts, cw, ch, vizCacheKitt, 0.36);
        drawSmoothStroke(vizCtx, pts, midY, -1, 'rgba(255,40,40,0.28)', 4.5, 1);
        drawSmoothStroke(vizCtx, pts, midY, 1, 'rgba(255,40,40,0.28)', 4.5, 1);
        drawSmoothStroke(vizCtx, pts, midY, -1, '#ff4d4d', 1.6, 0.95);
        drawSmoothStroke(vizCtx, pts, midY, 1, '#ff4d4d', 1.6, 0.95);
      }
      vizCtx.strokeStyle = 'rgba(255, 60, 60, 0.45)';
      vizCtx.lineWidth = 1;
      vizCtx.beginPath(); vizCtx.moveTo(0, midY); vizCtx.lineTo(cw, midY); vizCtx.stroke();
    } else if (theme === 'future') {
      // Orbital Pulse: twin-phase cyan/violet plasma arcs + horizon scanline + beat sparks
      const nodes = isFs ? 36 : 24;
      const gO = groupBands(vizOuter, nodes);
      const gP = groupBands(vizPeak, nodes);
      const maxAmp = (ch * 0.5) - 6;

      // Subtle sci-fi perspective horizon glow
      const hg = vizCtx.createLinearGradient(0, midY - 14, 0, midY + 14);
      hg.addColorStop(0, 'rgba(0, 229, 255, 0)');
      hg.addColorStop(0.5, `rgba(0, 229, 255, ${0.08 + energy * 0.16})`);
      hg.addColorStop(1, 'rgba(0, 229, 255, 0)');
      vizCtx.fillStyle = hg;
      vizCtx.fillRect(0, midY - 14, cw, 28);

      const ptsA = [], ptsB = [];
      const phase = ts * 0.005;
      for (let i = 0; i < nodes; i++) {
        const t = i / (nodes - 1);
        const x = t * cw;
        const env = Math.sin(t * Math.PI);
        const a = gO[i] * maxAmp * (0.35 + 0.65 * env);
        const b = gO[nodes - 1 - i] * maxAmp * 0.58 * (0.35 + 0.65 * env);
        const ripple = Math.sin(t * 10 - phase) * (2.5 * energy);
        ptsA.push({ x, y: Math.max(0, a + ripple) });
        ptsB.push({ x, y: Math.max(0, b - ripple) });
      }

      if (anyMoving) {
        drawMirroredWave(vizCtx, ptsA, cw, ch, vizCacheCyan, 0.26);
        drawSmoothStroke(vizCtx, ptsA, midY, -1, vizCacheCyan, 1.8, 0.95);
        drawSmoothStroke(vizCtx, ptsA, midY, 1, vizCacheCyan, 1.8, 0.95);
        drawSmoothStroke(vizCtx, ptsB, midY, -1, vizCacheViolet, 1.2, 0.65);
        drawSmoothStroke(vizCtx, ptsB, midY, 1, vizCacheViolet, 1.2, 0.65);

        // Floating peak-hold energy sparks above & below the arc
        vizCtx.fillStyle = '#e0f2fe';
        for (let i = 1; i < nodes - 1; i += 2) {
          if (gP[i] > 0.18) {
            const x = (i / (nodes - 1)) * cw;
            const yOff = gP[i] * maxAmp * (0.35 + 0.65 * Math.sin((i / (nodes - 1)) * Math.PI)) + 3;
            vizCtx.fillRect(x - 1, midY - yOff - 1, 2, 2);
            vizCtx.fillRect(x - 1, midY + yOff - 1, 2, 2);
          }
        }
      }

      // Razor-sharp laser horizon line
      vizCtx.strokeStyle = anyMoving ? 'rgba(0, 240, 255, 0.55)' : 'rgba(0, 240, 255, 0.16)';
      vizCtx.lineWidth = 1;
      vizCtx.beginPath(); vizCtx.moveTo(0, midY); vizCtx.lineTo(cw, midY); vizCtx.stroke();
    }

    if (anyMoving || vizActive) {
      if (!vizTimer) vizTimer = setTimeout(paintVizFrame, (webview && vizActive) ? 300 : VIZ_FRAME_MS);
    } else {
      vizLastFrame = 0;
    }
  }

  function kickViz() {
    if (vizTimer) { clearTimeout(vizTimer); vizTimer = 0; }
    paintVizFrame();
  }

  function onSpectrum(msg) {
    vizActive = !!msg.active;
    vizLastMsgAt = performance.now();
    const b = msg.bands;
    if (Array.isArray(b)) {
      const len = b.length;
      for (let i = 0; i < VIZ_COLS; i++) {
        const src = len > 0 ? b[Math.min(len - 1, Math.floor((i * len) / VIZ_COLS))] : 0;
        vizTarget[i] = isNum(src) ? Math.max(0, Math.min(1, src)) : 0;
      }
    }
    kickViz();
  }

  // ---------- shortcuts ----------
  const ICON_MIC = '<path d="M12 2a3 3 0 0 0-3 3v7a3 3 0 0 0 6 0V5a3 3 0 0 0-3-3Z"/><path d="M19 10v2a7 7 0 0 1-14 0v-2"/><line x1="12" x2="12" y1="19" y2="22"/>';
  const ICON_MIC_OFF = '<line x1="2" x2="22" y1="2" y2="22"/><path d="M18.89 13.23A7.12 7.12 0 0 0 19 12v-2"/><path d="M5 10v2a7 7 0 0 0 12 5"/><path d="M15 9.34V5a3 3 0 0 0-5.68-1.33"/><path d="M9 9v3a3 3 0 0 0 5.12 2.12"/><line x1="12" x2="12" y1="19" y2="22"/>';
  let focusEnds = 0, focusTimer = 0, lastJustEnded = false, focusMin = 25;

  function paintFocus() {
    const key = $('kFocus'), label = key.querySelector('span');
    const left = focusEnds - Date.now();
    if (focusEnds && left > 0) {
      label.textContent = mmss(Math.ceil(left / 1000));
      key.classList.add('on');
    } else {
      label.textContent = 'Focus ' + focusMin + ':00';
      key.classList.remove('on');
      if (focusTimer) { clearInterval(focusTimer); focusTimer = 0; }
      focusEnds = 0;
    }
  }

  function renderShortcuts(msg) {
    const d = msg.data;
    if (!d) return;
    const mic = $('kMic');
    mic.classList.toggle('on', !!d.micMuted);
    mic.querySelector('svg').innerHTML = d.micMuted ? ICON_MIC_OFF : ICON_MIC;
    mic.querySelector('span').textContent = d.micMuted ? 'Mic muted' : 'Mute mic';

    $('kSun').classList.toggle('hide', !d.sunshadeAvailable);
    $('kSun').classList.toggle('on', !!d.sunshadeOn);

    if (isNum(d.focusMinutes) && d.focusMinutes >= 1) focusMin = Math.floor(d.focusMinutes);
    if (focusTimer) { clearInterval(focusTimer); focusTimer = 0; }
    focusEnds = d.focusEndsAt ? Date.parse(d.focusEndsAt) : 0;
    if (!isFinite(focusEnds)) focusEnds = 0;
    paintFocus();
    if (focusEnds) focusTimer = setInterval(paintFocus, 1000);

    const ended = !!d.focusJustEnded;
    if (ended && !lastJustEnded) {
      const key = $('kFocus');
      key.classList.remove('flash');
      void key.offsetWidth;
      key.classList.add('flash');
    }
    lastJustEnded = ended;
  }
  $('kFocus').addEventListener('animationend', e => e.currentTarget.classList.remove('flash'));

  // ---------- optional teleprompter + recording mode ----------
  let tpState = { enabled: false, editions: [], activeId: '', widgetRunning: false, recording: false };
  let tpFilter = 'All';
  let tpSelectedId = '';
  let tpQuietAc = localStorage.getItem('sd_quiet_ac') !== '0';

  function fmtSec(sec) {
    sec = Math.max(0, Math.round(sec || 0));
    const m = Math.floor(sec / 60), s = sec % 60;
    return '~' + m + ':' + pad2(s);
  }

  function setTpOpen(open) {
    const ov = $('tpOverlay');
    if (!ov) return;
    ov.classList.toggle('open', !!open);
    ov.setAttribute('aria-hidden', open ? 'false' : 'true');
    if (open) send('teleprompter.refresh');
  }

  function syncTpChrome() {
    const enabled = tpState.enabled === true;
    if ($('kRec')) {
      $('kRec').classList.toggle('hide', !enabled);
      $('kRec').classList.toggle('on', !!tpState.recording);
      $('kRec').querySelector('span').textContent = tpState.recording ? 'Recording' : 'Record';
    }
    if ($('kTp')) {
      $('kTp').classList.toggle('hide', !enabled);
      $('kTp').classList.toggle('on', !!tpState.widgetRunning);
    }
    if ($('kFocus')) {
      $('kFocus').classList.toggle('hide', enabled);
    }
    if ($('tpHudPill')) {
      $('tpHudPill').textContent = tpState.widgetRunning ? 'HUD live' : 'HUD off';
      $('tpHudPill').classList.toggle('live', !!tpState.widgetRunning);
    }
    if ($('tpCloseHud')) $('tpCloseHud').classList.toggle('hide', !tpState.widgetRunning);
    if ($('tpQuietAc')) $('tpQuietAc').classList.toggle('on', !!tpQuietAc);
    if ($('tpRecBtn')) $('tpRecBtn').classList.toggle('on', !!tpState.recording);
    if ($('tpRecLbl')) $('tpRecLbl').textContent = tpState.recording ? 'Stop Record' : 'Record: Blue';
  }

  function renderTpDetail() {
    const box = $('tpDetail');
    if (!box) return;
    const ed = (tpState.editions || []).find(x => x.id === tpSelectedId) || (tpState.editions || [])[0];
    if (!ed) {
      box.innerHTML = '<div class="tp-det-empty">No scripts indexed yet. Add scripts to your teleprompter server to launch them into the floating HUD.</div>';
      return;
    }
    tpSelectedId = ed.id;
    box.textContent = '';
    box.appendChild(el('div', 'tp-det-ttl', ed.title || 'Untitled'));
    const meta = el('div', 'tp-det-meta mono');
    meta.appendChild(el('span', 'tp-tag', ed.edition || 'Cut'));
    if (ed.project) meta.appendChild(el('span', 'tp-proj', ed.project));
    meta.appendChild(el('span', null, fmtSec(ed.estSeconds) + ' · ' + (ed.wordCount || 0) + 'w · ' + (ed.wpm || 150) + ' WPM'));
    box.appendChild(meta);
    if (ed.notes) box.appendChild(el('div', 'tp-det-notes', ed.notes));
    box.appendChild(el('div', 'tp-det-prev', ed.preview || 'Click Launch to load this script into the floating teleprompter HUD.'));
    const cta = el('div', 'tp-det-cta');
    const launchBtn = el('button', 'tp-btn-main', tpState.widgetRunning && tpState.activeId === ed.id ? 'Reload in Floating HUD' : 'Launch Floating HUD');
    launchBtn.type = 'button';
    launchBtn.addEventListener('click', () => send('teleprompter.launch', { editionId: ed.id }));
    cta.appendChild(launchBtn);
    box.appendChild(cta);
  }

  function renderTeleprompter(msg) {
    if (msg && msg.data) tpState = msg.data;
    syncTpChrome();
    if (tpState.enabled !== true) return;

    const eds = Array.isArray(tpState.editions) ? tpState.editions : [];
    const counts = new Map();
    counts.set('All', eds.length);
    for (const e of eds) {
      const grp = (e.project || '').trim() || 'Global';
      counts.set(grp, (counts.get(grp) || 0) + 1);
    }
    if (!counts.has(tpFilter)) tpFilter = 'All';

    const fbar = $('tpFilters');
    if (fbar) {
      fbar.textContent = '';
      for (const [name, cnt] of counts.entries()) {
        const b = el('button', 'tp-fbtn' + (name === tpFilter ? ' sel' : ''));
        b.type = 'button';
        b.appendChild(document.createTextNode(name + ' '));
        b.appendChild(el('b', 'mono', String(cnt)));
        b.addEventListener('click', () => { tpFilter = name; renderTeleprompter(null); });
        fbar.appendChild(b);
      }
    }

    const filtered = tpFilter === 'All'
      ? eds
      : eds.filter(e => (((e.project || '').trim() || 'Global') === tpFilter));
    if (!filtered.some(x => x.id === tpSelectedId)) {
      tpSelectedId = (filtered.find(x => x.id === tpState.activeId) || filtered[0] || {}).id || '';
    }

    const list = $('tpList');
    if (list) {
      list.textContent = '';
      if (!filtered.length) {
        list.appendChild(el('li', 'empty', 'No scripts in this project yet'));
      } else {
        for (const e of filtered) {
          const isLive = tpState.widgetRunning && e.id === tpState.activeId;
          const li = el('li', (e.id === tpSelectedId ? 'sel ' : '') + (isLive ? 'live' : ''));
          const left = el('div');
          left.appendChild(el('div', 'tp-row-ttl ell', e.title || 'Untitled'));
          const m = el('div', 'tp-row-meta mono');
          m.appendChild(el('span', 'tp-tag', e.edition || 'Cut'));
          m.appendChild(el('span', 'tp-proj', (e.project || '').trim() || 'Global'));
          m.appendChild(el('span', null, fmtSec(e.estSeconds) + ' · ' + (e.wpm || 150) + 'wpm'));
          left.appendChild(m);
          li.appendChild(left);

          const btn = el('button', 'tp-launch-sm', isLive ? 'Live' : 'Launch');
          btn.type = 'button';
          btn.addEventListener('click', ev => {
            ev.stopPropagation();
            tpSelectedId = e.id;
            renderTeleprompter(null);
            send('teleprompter.launch', { editionId: e.id });
          });
          li.appendChild(btn);

          li.addEventListener('click', () => {
            tpSelectedId = e.id;
            renderTeleprompter(null);
          });
          list.appendChild(li);
        }
      }
    }
    renderTpDetail();
  }

  if ($('kTp')) $('kTp').addEventListener('click', () => setTpOpen(!$('tpOverlay').classList.contains('open')));
  if ($('tpClose')) $('tpClose').addEventListener('click', () => setTpOpen(false));
  if ($('tpCloseHud')) $('tpCloseHud').addEventListener('click', () => send('teleprompter.close'));
  if ($('tpQuietAc')) {
    $('tpQuietAc').addEventListener('click', () => {
      tpQuietAc = !tpQuietAc;
      localStorage.setItem('sd_quiet_ac', tpQuietAc ? '1' : '0');
      syncTpChrome();
    });
  }
  function triggerRecordToggle() {
    const turningOn = !tpState.recording;
    send('record.toggle', { quietAc: tpQuietAc });
    if (turningOn) setTpOpen(true);
  }
  if ($('kRec')) $('kRec').addEventListener('click', triggerRecordToggle);
  if ($('tpRecBtn')) $('tpRecBtn').addEventListener('click', triggerRecordToggle);
  syncTpChrome();

  // ---------- pc ----------
  function renderPc(msg) {
    const d = msg.data;
    if (!d) return;
    $('pcCpu').textContent = isNum(d.cpuPct) ? Math.round(d.cpuPct) + '%' : '—';
    $('pcGpu').textContent = isNum(d.gpuTempC) ? Math.round(d.gpuTempC) + '°' : '—';
    $('pcDisk').textContent = isNum(d.freeGb) ? Math.round(d.freeGb) + ' GB' : '—';
    $('pcNet').textContent = d.online ? 'ok' : 'offline';
    $('pcNetWrap').classList.toggle('offline', !d.online);
  }

  // ---------- 60fps pixel-tracked smooth scrolling + horizontal Stream Deck / Earnings carousel ----------
  const smoothScrollStates = new WeakMap();
  let wheelHitCache = { x: -999, y: -999, ts: 0, el: null };

  function resetSmoothScroll(node) {
    if (!node) return;
    const st = smoothScrollStates.get(node);
    if (!st) return;
    if (st.raf) {
      cancelAnimationFrame(st.raf);
      st.raf = 0;
    }
    st.pos = 0;
    st.target = 0;
    st.lastFrame = 0;
  }

  function stepSmoothScroll(node, st, now) {
    const dt = st.lastFrame ? Math.min(48, Math.max(1, now - st.lastFrame)) : 16.67;
    st.lastFrame = now;

    const maxScroll = Math.max(0, node.scrollHeight - node.clientHeight);
    if (st.target > maxScroll) st.target = maxScroll;
    if (st.target < 0) st.target = 0;

    const alpha = 1 - Math.exp(-dt / Math.max(12, st.tau));
    st.pos += (st.target - st.pos) * alpha;

    if (Math.abs(st.target - st.pos) < 0.35) {
      st.pos = st.target;
      node.scrollTop = st.pos;
      st.raf = 0;
      st.lastFrame = 0;
      return;
    }

    node.scrollTop = st.pos;
    st.raf = requestAnimationFrame(t => stepSmoothScroll(node, st, t));
  }

  function applySmoothScroll(node, pxDelta, tauMs) {
    if (!node || !pxDelta || !isFinite(pxDelta)) return;
    const maxScroll = Math.max(0, node.scrollHeight - node.clientHeight);
    if (maxScroll <= 1) return;

    let st = smoothScrollStates.get(node);
    if (!st) {
      st = { pos: node.scrollTop, target: node.scrollTop, tau: tauMs, raf: 0, lastFrame: 0 };
      smoothScrollStates.set(node, st);
    }

    if (!st.raf || Math.abs(node.scrollTop - st.pos) > 3) {
      st.pos = node.scrollTop;
      if (!st.raf) st.target = node.scrollTop;
    }

    st.tau = tauMs;
    st.target = Math.max(0, Math.min(maxScroll, st.target + pxDelta));

    if (node.id === 't3List') {
      t3ScrollBusyUntil = performance.now() + 380;
    }

    if (!st.raf) {
      st.lastFrame = performance.now();
      st.raf = requestAnimationFrame(t => stepSmoothScroll(node, st, t));
    }
  }

  function snapDeckCarousel() {
    const w = getDeckSlideWidth();
    const raw = deckTargetPx / w;
    const diff = raw - deckGestureStartSlide;
    let nextSlide;
    if (Math.abs(diff) < 0.14) {
      nextSlide = deckGestureStartSlide;
    } else if (Math.abs(diff) < 1.15) {
      nextSlide = Math.max(0, Math.min(2, deckGestureStartSlide + (diff > 0 ? 1 : -1)));
    } else {
      nextSlide = Math.max(0, Math.min(2, Math.round(raw)));
    }
    goToDeckSlide(nextSlide, false);
  }

  function handleDeckCardWheel(axisDelta, isNativePx) {
    if (!axisDelta || !isFinite(axisDelta)) return;
    const now = performance.now();
    if (now < deckPointerDownUntil || now < deckClickLockUntil) return;

    const w = getDeckSlideWidth();
    if (!deckDragging) {
      deckDragging = true;
      deckGestureStartSlide = Math.max(0, Math.min(2, Math.round(deckPosPx / w)));
    }
    deckLastScrollAt = now;

    let dp;
    if (isNativePx) {
      dp = axisDelta * 1.15;
      deckTau = 20;
    } else {
      const isDiscreteNotch = Math.abs(axisDelta) >= 115 && (axisDelta % 120 === 0);
      if (isDiscreteNotch) {
        dp = (axisDelta / 120) * (w * 0.48);
        deckTau = 62;
      } else {
        dp = (axisDelta / 120) * (w * 1.35);
        deckTau = 20;
      }
    }

    const maxPx = 2 * w;
    if ((deckTargetPx <= 0 && dp < 0) || (deckTargetPx >= maxPx && dp > 0)) {
      dp *= 0.22;
    }
    const maxOver = w * 0.14;
    deckTargetPx = Math.max(-maxOver, Math.min(maxPx + maxOver, deckTargetPx + dp));

    kickDeckRaf();
    clearTimeout(deckSnapTimer);
    deckSnapTimer = setTimeout(snapDeckCarousel, 130);
  }

  function findScrollableAt(vx, vy) {
    const now = performance.now();
    let hit = wheelHitCache.el;
    if (!hit || !hit.isConnected || Math.abs(vx - wheelHitCache.x) > 3 || Math.abs(vy - wheelHitCache.y) > 3 || (now - wheelHitCache.ts) > 85) {
      hit = document.elementFromPoint(vx, vy);
      wheelHitCache = { x: vx, y: vy, ts: now, el: hit };
    }
    return hit;
  }

  function resolveScrollNode(hit) {
    if (!hit) return null;
    const fast = hit.closest('#t3List, #tpList, #tpDetail');
    if (fast && fast.scrollHeight > fast.clientHeight + 1) return fast;
    let node = hit;
    while (node && node !== document.body && node !== document.documentElement) {
      const oy = getComputedStyle(node).overflowY;
      if ((oy === 'auto' || oy === 'scroll') && node.scrollHeight > node.clientHeight + 1) return node;
      node = node.parentElement;
    }
    return null;
  }

  function onWheel(msg) {
    const dx = isNum(msg.dx) ? msg.dx : 0;
    const dy = isNum(msg.dy) ? msg.dy : 0;
    if (!dx && !dy) return;

    const vx = Math.max(0, Math.min(innerWidth - 1, (isNum(msg.x) ? msg.x : 0) * innerWidth));
    const vy = Math.max(0, Math.min(innerHeight - 1, (isNum(msg.y) ? msg.y : 0) * innerHeight));
    const hit = findScrollableAt(vx, vy);
    if (!hit) return;

    if (hit.closest('#elCard')) {
      const axis = Math.abs(dx) >= Math.abs(dy) ? dx : -dy;
      handleDeckCardWheel(axis, false);
      return;
    }

    if (dy !== 0) {
      const scroller = resolveScrollNode(hit);
      if (scroller) {
        const isDiscreteNotch = Math.abs(dy) >= 115 && (dy % 120 === 0);
        const px = isDiscreteNotch ? -(dy / 120) * 76 : -(dy / 120) * 92;
        const tau = isDiscreteNotch ? 68 : 20;
        applySmoothScroll(scroller, px, tau);
      }
    }
  }

  // Fallback native wheel listener on #elCard (non-WorkerW / browser preview)
  if ($('elCard')) {
    $('elCard').addEventListener('wheel', e => {
      const axis = Math.abs(e.deltaX) >= Math.abs(e.deltaY) ? e.deltaX : e.deltaY;
      if (!axis) return;
      e.preventDefault();
      handleDeckCardWheel(axis, true);
    }, { passive: false });
  }

  // ---------- dispatch ----------
  const RENDER = {
    weather: renderWeather, deck: renderDeck, deckToast: renderDeckToast, earnings: renderEarnings,
    comingUp: renderComingUp, t3Sessions: renderT3Sessions, teleprompter: renderTeleprompter,
    lights: renderLights, media: renderMedia, musicVideo: renderMusicVideo, shortcuts: renderShortcuts, pc: renderPc
  };

  function render(msg) {
    if (!msg) return;
    if (msg.type === 'spectrum') { onSpectrum(msg); return; }
    if (msg.type === 'wheel') { onWheel(msg); return; }
    if (msg.type !== 'card') return;
    const fn = RENDER[msg.card];
    if (fn) fn(msg);
    if (msg.card === 'media') kickViz();
  }

  document.addEventListener('click', e => {
    const b = e.target.closest('[data-cmd]');
    if (b) send(b.dataset.cmd);
  });

  // ---------- start ----------
  if (webview) {
    webview.addEventListener('message', e => render(e.data));
    webview.postMessage({ cmd: 'page.ready', args: { w: innerWidth, h: innerHeight, dpr: devicePixelRatio } });
  } else {
    fetch('fixtures/sample.json')
      .then(r => r.json())
      .then(list => list.forEach(render))
      .catch(err => console.error('fixture load failed', err));
  }
})();
