'use strict';
/* HydroNet-AI · Taşkın Erken Uyarı Merkezi — istemci kodu */

// ------------------------------------------------------------ yardımcılar
const $ = s => document.querySelector(s);
const $$ = s => [...document.querySelectorAll(s)];
const jget = async u => { const r = await fetch(u); if (!r.ok) throw new Error(u + ' ' + r.status); return r.json(); };
const jpost = u => fetch(u, { method: 'POST' });
const f1 = v => (+v).toFixed(1), f2 = v => (+v).toFixed(2), f0 = v => Math.round(+v);
const tm = s => new Date(s).toLocaleTimeString('tr-TR');
const CLS = { Normal: 'ok', 'Uyarı': 'warn', Tehlike: 'danger' };
const COL = { ok: '#2ee59d', warn: '#ffb020', danger: '#ff4d5e', none: '#64748b' };
const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const stOf = n => !n.last ? 'none' : (CLS[n.last.level] || 'none');
const setText = (id, v) => { const e = document.getElementById(id); if (e) e.textContent = v; };

let nodes = [], byId = {}, selected = null, activeTab = 'map';
let sim = { active: false }, wx = null, expData = null;
let basinZone = 1, mapBuilt = false, busy = false;
const M = {};            // harita nesneleri
const charts = {};

// ------------------------------------------------------------ sekmeler
$$('.tab-btn').forEach(b => b.onclick = () => openTab(b.dataset.tab));
function openTab(name) {
  activeTab = name;
  $$('.tab-btn').forEach(b => b.classList.toggle('active', b.dataset.tab === name));
  $$('.tab').forEach(t => t.classList.toggle('active', t.id === 'tab-' + name));
  if (name === 'map') setTimeout(() => map.invalidateSize(), 50);
  refreshActive();
}
window.openNode = id => { select(id); openTab('node'); };

// ------------------------------------------------------------ harita
const map = L.map('map', { zoomSnap: 0.25, zoomControl: true }).setView([41.03, 28.98], 11);
const OSM = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png', OSM_ATTR = '© OpenStreetMap katkıcıları';
const bases = {
  'Koyu': L.tileLayer(OSM, { maxZoom: 19, attribution: OSM_ATTR, className: 'tiles-dark' }),
  'Sokak (açık)': L.tileLayer(OSM, { maxZoom: 19, attribution: OSM_ATTR }),
  'Uydu': L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', { maxZoom: 19, attribution: 'Tiles © Esri' }),
  'Topografya': L.tileLayer('https://{s}.tile.opentopomap.org/{z}/{x}/{y}.png', { subdomains: 'abc', maxZoom: 17, attribution: '© OpenStreetMap, SRTM · © OpenTopoMap' })
};
bases['Koyu'].addTo(map);
const haloLayer = L.layerGroup().addTo(map), flowLayer = L.layerGroup().addTo(map), pinLayer = L.layerGroup().addTo(map);
L.control.layers(bases, { 'Risk halesi': haloLayer, 'Havza akış hatları': flowLayer, 'Düğümler': pinLayer }, { collapsed: true }).addTo(map);

function buildMap() {
  const pts = [];
  nodes.forEach(n => {
    pts.push([n.lat, n.lng]);
    const icon = L.divIcon({
      className: 'pin-wrap', iconSize: [46, 46], iconAnchor: [23, 23],
      html: `<div class="pin ${n.role.toLowerCase()} none"><i class="ring"></i><i class="core"><span>–</span></i></div>`
    });
    const marker = L.marker([n.lat, n.lng], { icon, riseOnHover: true }).addTo(pinLayer);
    marker.bindTooltip(esc(n.name), { direction: 'top', offset: [0, -24], className: 'tip' });
    marker.bindPopup('', { maxWidth: 300 });
    marker.on('click', () => select(n.id));
    const halo = L.circle([n.lat, n.lng], { radius: n.role === 'Havza' ? 520 : 380, stroke: false, fillColor: COL.none, fillOpacity: .05, interactive: false }).addTo(haloLayer);
    M[n.id] = { marker, halo };
  });
  nodes.filter(n => n.upstreamNodeId).forEach(n => {
    const up = byId[n.upstreamNodeId]; if (!up) return;
    const line = L.polyline([[up.lat, up.lng], [n.lat, n.lng]], { color: '#3dd6f5', weight: 3, opacity: .85, className: 'flow-line' }).addTo(flowLayer);
    line.bindTooltip(`${esc(up.name.split(' · ')[0])} → ${esc(n.name.split(' · ')[0])} · gecikme ≈ ${n.delayMin} dk`, { sticky: true, className: 'tip' });
    M[n.id].flow = line;
  });
  const bounds = L.latLngBounds(pts);
  map.fitBounds(bounds.pad(0.12));
  M.bounds = bounds;
  // bölge butonları
  const zones = [...new Set(nodes.map(n => n.zoneNo))].sort();
  const zb = $('#zoneBtns'); zb.innerHTML = '<button data-z="0">Tüm şehir</button>' +
    zones.map(z => `<button data-z="${z}">${esc(nodes.find(n => n.zoneNo === z).zone)}</button>`).join('');
  zb.onclick = e => {
    const z = e.target.dataset.z; if (z === undefined) return;
    if (z === '0') map.flyToBounds(M.bounds.pad(0.12), { duration: .9 });
    else map.flyToBounds(L.latLngBounds(nodes.filter(n => n.zoneNo == z).map(n => [n.lat, n.lng])).pad(0.5), { duration: .9 });
  };
  mapBuilt = true;
}

function popupHtml(n) {
  const l = n.last, st = stOf(n);
  if (!l) return `<div class="pop"><h3>${esc(n.name)}</h3>Henüz veri yok</div>`;
  return `<div class="pop"><h3>${esc(n.name)}</h3>
    <span class="tag ${st}">${l.flooded ? 'TAŞKIN' : l.level}</span> <span class="mono">Ri ${f2(l.risk)}</span><br>
    ${esc(l.reason)}<br>
    <span style="color:var(--mut)">Seviye %${f0(l.waterLevelPct)} · η ${f2(l.eta)} · ${f0(l.peakFreqHz)} Hz · ${esc(l.mode)}</span>
    <button class="btn primary" onclick="openNode(${n.id})">Düğüm analizini aç →</button></div>`;
}

// ------------------------------------------------------------ yağış animasyonu
const rc = $('#rain'), rx = rc.getContext('2d');
let drops = [], rainI = 0, flash = 0;
function sizeRain() { rc.width = rc.clientWidth; rc.height = rc.clientHeight; }
new ResizeObserver(sizeRain).observe(rc); sizeRain();
(function loopRain() {
  rx.clearRect(0, 0, rc.width, rc.height);
  const want = Math.min(260, Math.floor(rainI * 5));
  while (drops.length < want) drops.push({ x: Math.random() * rc.width, y: Math.random() * rc.height, l: 8 + Math.random() * 14, v: 9 + Math.random() * 9 });
  if (drops.length > want) drops.length = want;
  rx.strokeStyle = 'rgba(170,215,255,.45)'; rx.lineWidth = 1; rx.beginPath();
  for (const d of drops) {
    rx.moveTo(d.x, d.y); rx.lineTo(d.x - d.l * .25, d.y + d.l);
    d.y += d.v; d.x -= d.v * .25;
    if (d.y > rc.height) { d.y = -20; d.x = Math.random() * (rc.width + 60); }
  }
  rx.stroke();
  if (rainI > 30 && Math.random() < .004) flash = 1;
  if (flash > 0) { rx.fillStyle = `rgba(220,235,255,${flash * .28})`; rx.fillRect(0, 0, rc.width, rc.height); flash -= .07; }
  requestAnimationFrame(loopRain);
})();

// ------------------------------------------------------------ ses alarmı
const snd = { on: false, ctx: null, last: {} };
function ensureAudio() { if (!snd.ctx) snd.ctx = new (window.AudioContext || window.webkitAudioContext)(); if (snd.ctx.state === 'suspended') snd.ctx.resume(); }
function tone(freq, start, dur, type = 'sine', vol = .15) {
  const c = snd.ctx, o = c.createOscillator(), g = c.createGain();
  o.type = type; o.frequency.value = freq;
  g.gain.setValueAtTime(0, c.currentTime + start);
  g.gain.linearRampToValueAtTime(vol, c.currentTime + start + .02);
  g.gain.exponentialRampToValueAtTime(.001, c.currentTime + start + dur);
  o.connect(g).connect(c.destination); o.start(c.currentTime + start); o.stop(c.currentTime + start + dur + .05);
}
function siren() { for (let i = 0; i < 4; i++) { tone(880, i * .5, .25, 'sawtooth', .12); tone(620, i * .5 + .25, .25, 'sawtooth', .12); } }
function beepWarn() { tone(700, 0, .15, 'square', .08); tone(700, .22, .15, 'square', .08); }
function chime() { tone(523, 0, .25, 'sine', .12); tone(784, .15, .4, 'sine', .12); }
function speak(text) {
  try { if (!window.speechSynthesis) return; const u = new SpeechSynthesisUtterance(text); u.lang = 'tr-TR'; u.rate = 1.02; speechSynthesis.speak(u); } catch (e) { }
}
function soundFor(e) {
  if (!snd.on || !snd.ctx) return;
  const now = Date.now(), key = e.sev;
  if (snd.last[key] && now - snd.last[key] < 5000) return;     // aynı türde art arda çalmayı sınırla
  snd.last[key] = now;
  if (e.sev === 'danger') {
    siren();
    const short = e.text.startsWith('TAŞKIN') ? 'taşkın başladı' : e.text.startsWith('TEHLİKE') ? 'tehlike seviyesine ulaştı' : e.text.includes('Yöntem C') ? 'Hidronet erken uyarı verdi' : 'kritik alarm';
    setTimeout(() => speak(`Dikkat. ${e.node.split(' · ').pop()}, ${short}.`), 2200);
  } else if (e.sev === 'warn') beepWarn(); else if (e.sev === 'ok') chime();
}
$('#btnSound').onclick = () => {
  snd.on = !snd.on;
  if (snd.on) { ensureAudio(); chime(); }
  $('#btnSound').textContent = snd.on ? '🔊 Ses açık' : '🔇 Ses kapalı';
  $('#btnSound').classList.toggle('on', snd.on);
};

// ------------------------------------------------------------ toast + olaylar
let evMax = 0, evFirst = true;
function toast(e) {
  const d = document.createElement('div'); d.className = 'toast ' + e.sev;
  d.innerHTML = `<b>${esc(e.node)}</b>${esc(e.text)}`;
  const box = $('#toasts'); box.append(d);
  while (box.children.length > 4) box.firstChild.remove();
  setTimeout(() => d.remove(), 6500);
}
async function refreshEvents() {
  const ev = await jget('/api/events?count=40');
  if (ev.length && ev[0].id < evMax) { evMax = 0; evFirst = true; }     // sunucu yeniden başladı
  const fresh = ev.filter(e => e.id > evMax).reverse();
  if (!evFirst) fresh.forEach(e => { if (e.sev !== 'info') toast(e); soundFor(e); });
  if (ev.length) evMax = Math.max(evMax, ev[0].id);
  evFirst = false;
  $('#events').innerHTML = ev.length ? ev.map(e => `<div class="ev ${e.sev}"><i class="dot"></i><div><small>${tm(e.time)} · ${esc(e.node)}</small>${esc(e.text)}</div></div>`).join('')
    : '<div class="empty">Henüz olay yok. Sağ üstten bir senaryo başlat.</div>';
}

// ------------------------------------------------------------ düğümler / KPI
async function refreshNodes() {
  nodes = await jget('/api/nodes'); byId = Object.fromEntries(nodes.map(n => [n.id, n]));
  if (!mapBuilt) buildMap();
  if (selected === null && nodes.length) selected = nodes[0].id;

  const cnt = { ok: 0, warn: 0, danger: 0 }; let flood = 0, maxR = 0, clean = 0;
  nodes.forEach(n => {
    const l = n.last, st = stOf(n), m = M[n.id];
    if (l) { cnt[st]++; if (l.flooded) flood++; maxR = Math.max(maxR, l.risk); if (l.actuator === 'Çalışıyor') clean++; }
    const el = m.marker.getElement();
    if (el) {
      const pin = el.firstChild;
      pin.className = `pin ${n.role.toLowerCase()} ${st}${l && l.flooded ? ' flooded' : ''}`;
      pin.querySelector('span').textContent = l ? f0(l.risk * 100) : '–';
    }
    m.halo.setStyle({ fillColor: COL[st], fillOpacity: l ? .06 + Math.min(1, l.risk) * .34 : .04 });
    m.marker.setPopupContent(popupHtml(n));
    if (m.flow && l) {
      const q = l.upstreamFlow, c = q < 14 ? '#3dd6f5' : q < 28 ? COL.warn : COL.danger;
      m.flow.setStyle({ color: c, weight: 2 + Math.min(6, q / 7) });
    }
  });
  setText('kTotal', nodes.length); setText('kNormal', cnt.ok); setText('kWarn', cnt.warn); setText('kDanger', cnt.danger);
  setText('kFlood', flood); setText('kMax', f2(maxR)); setText('kClean', clean);
  document.body.dataset.alert = (cnt.danger || flood) ? 'danger' : cnt.warn ? 'warn' : '';

  // yan liste (bölgelere göre)
  const zones = [...new Set(nodes.map(n => n.zoneNo))].sort();
  $('#nodeList').innerHTML = zones.map(z => {
    const zn = nodes.filter(n => n.zoneNo === z);
    return `<div class="zone-h">${esc(zn[0].zone)}</div>` + zn.map(n => {
      const l = n.last, st = stOf(n);
      return `<div class="ncard ${st} ${n.id === selected ? 'sel' : ''}" data-id="${n.id}">
        <div class="nc-top"><span class="role ${n.role}">${n.role === 'Havza' ? 'H' : 'M'}</span><b>${esc(n.name.split(' · ')[1] || n.name)}</b>
          <span class="tag ${st}">${l ? (l.flooded ? 'TAŞKIN' : l.level) : '–'}</span></div>
        <div class="bar"><i style="width:${l ? Math.min(100, l.risk * 100) : 0}%;background:${COL[st]}"></i></div>
        <div class="nc-meta">${l ? `<span>Ri <b>${f2(l.risk)}</b></span><span>Seviye <b>%${f0(l.waterLevelPct)}</b></span><span>η <b>${f2(l.eta)}</b></span><span>${esc(l.mode)}</span>` : 'Veri bekleniyor'}</div></div>`;
    }).join('');
  }).join('');
}
$('#nodeList').onclick = e => {
  const c = e.target.closest('.ncard'); if (!c) return;
  const id = +c.dataset.id; select(id); const n = byId[id];
  map.flyTo([n.lat, n.lng], 14, { duration: .8 }); M[id].marker.openPopup();
};
function select(id) {
  selected = id;
  $$('.ncard').forEach(c => c.classList.toggle('sel', +c.dataset.id === id));
  const s = $('#nodeSel'); if (s.value != id) s.value = id;
  if (activeTab === 'node') refreshNodeTab();
}

// ------------------------------------------------------------ hava + sim durumu
async function refreshWeather() {
  wx = await jget('/api/weather'); rainI = wx.now;
  $('#wxChip').textContent = `🌧 ${f1(wx.now)} mm/sa · ${wx.sourceTag || 'SİMÜLASYON'}`;
}
async function refreshSim() {
  sim = await jget('/api/sim/status');
  const b = $('#stormBanner');
  if (sim.active) {
    const name = sim.scenario === 'splash' ? 'KÖPÜK/ÇAMUR SIÇRAMASI' : 'FIRTINA SİMÜLASYONU';
    b.textContent = `${sim.scenario === 'splash' ? '🫧' : '⛈'} ${name} · ${f0(sim.elapsed)} / ${f0(sim.duration)} sn`;
    b.classList.remove('hidden');
    $('#expProg').textContent = `Çalışıyor: ${f0(sim.elapsed)} / ${f0(sim.duration)} sn`; $('#expProg').className = 'chip storm';
  } else { b.classList.add('hidden'); $('#expProg').textContent = 'Beklemede'; $('#expProg').className = 'chip'; }
}
const startSim = sc => async () => { await jpost('/api/sim/start?scenario=' + sc); tick(); };
$('#btnStart').onclick = () => startSim($('#scenario').value)();
$('#btnStop').onclick = async () => { await jpost('/api/sim/stop'); tick(); };
$('#runStorm').onclick = startSim('storm');
$('#runSplash').onclick = startSim('splash');
$('#resetExp').onclick = async () => { if (confirm('Deney sayaçları ve olay akışı sıfırlansın mı?')) { await jpost('/api/experiment/reset'); evMax = 0; tick(); } };

// ------------------------------------------------------------ Chart.js ortak ayarlar
Chart.defaults.color = '#8aa0c2';
Chart.defaults.borderColor = 'rgba(120,165,220,.12)';
Chart.defaults.font.family = "'JetBrains Mono',monospace"; Chart.defaults.font.size = 10.5;
Chart.defaults.plugins.legend.labels.boxWidth = 10;
Chart.defaults.plugins.legend.labels.font = { family: "'Sora',sans-serif", size: 11 };
function mk(id, cfg) {
  if (charts[id]) return charts[id];
  cfg.options = Object.assign({ responsive: true, maintainAspectRatio: false, animation: false, interaction: { mode: 'index', intersect: false } }, cfg.options || {});
  return charts[id] = new Chart(document.getElementById(id), cfg);
}
const parse = s => s ? s.split(',').map(Number) : [];

// ------------------------------------------------------------ düğüm analizi sekmesi
const resBand = {   // <300 Hz tıkanma rezonansı bölgesini boyar
  id: 'resBand',
  beforeDatasetsDraw(ch) {
    const { ctx, chartArea: a, scales: { x } } = ch; if (!x) return;
    const w = (x.getPixelForValue(1) - x.getPixelForValue(0)) / 2;
    const right = x.getPixelForValue(2) + w;
    ctx.save(); ctx.fillStyle = 'rgba(255,77,94,.14)'; ctx.fillRect(a.left, a.top, right - a.left, a.bottom - a.top);
    ctx.fillStyle = '#ff9aa3'; ctx.font = "10px 'Sora',sans-serif"; ctx.fillText('<300 Hz tıkanma', a.left + 6, a.top + 12); ctx.restore();
  }
};
async function refreshNodeTab() {
  if (selected === null) return;
  const rows = (await jget(`/api/readings/${selected}?count=60`)).reverse();
  const l = rows[rows.length - 1]; if (!l) return;
  const n = byId[selected];

  // çipler + boru hattı
  setText('chipMode', 'Mod: ' + l.mode);
  setText('chipLat', `İletim gecikmesi: ${(l.latencyMs / 1000).toFixed(1)} sn`);
  setText('chipWaste', `Atık: ${l.waste}`);
  setText('chipUp', n && n.upstreamNodeId ? `Besleyen: ${byId[n.upstreamNodeId].name.split(' · ')[0]} · gecikme ≈ ${n.delayMin} dk` : 'Yukarı havza düğümü');
  const stage = { 'Derin Uyku': 1, 'FFT Analiz': 2, 'TinyML Teyit': 3, 'Rezonans': 4, 'GIS Alarm': 5 }[l.mode] || 2;
  $$('#pipe .stage').forEach(s => { const k = +s.dataset.s; s.classList.toggle('active', k === stage); s.classList.toggle('done', k < stage); s.classList.toggle('s4', k === 4); s.classList.toggle('s5', k === 5); });
  setText('pipeMa', l.currentMa < 1 ? `${f0(l.currentMa * 1000)} µA` : `${f0(l.currentMa)} mA`);
  setText('pipeNote', { 1: 'Kuru havada uyku; Pelton türbini dönünce donanımsal kesme ile uyanır.', 2: 'Boru içi akış sesi 2 sn kaydedilip FFT ile analiz ediliyor.', 3: '<300 Hz anomali var: kamera uyandı, FOMO atık türünü teyit ediyor.', 4: 'Tıkanma teyitli: süperkapasitör gücüyle 8 sn rezonans uygulanıyor.', 5: 'Yukarı debi + yağış harmanlandı, belediye paneline açıklanabilir alarm gitti.' }[stage]);

  renderGauge(l); renderTank(l);
  setText('sEta', f2(l.eta)); setText('sRise', f1(l.riseRate)); setText('sFlow', f1(l.upstreamFlow));
  setText('sRain', f1(l.rainIntensity)); setText('sDb', f0(l.noiseDb));
  setText('sMethods', `${l.alarmA ? '●' : '○'} ${l.alarmB ? '●' : '○'} ${l.alarmC ? '●' : '○'}`);
  $('#reasonBox').innerHTML = `<b>Açıklanabilir alarm:</b> ${esc(l.reason)}`;

  // FFT
  const raw = parse(l.specRaw), cln = parse(l.specClean);
  const lab = raw.map((_, i) => i * 100 + 50);
  const c = mk('cFft', {
    type: 'line', plugins: [resBand],
    data: { labels: lab, datasets: [
      { label: 'Ham tayf (trafik + yağış gürültülü)', data: [], borderColor: '#8aa0c2', borderDash: [5, 4], borderWidth: 1.5, pointRadius: 0, tension: .3 },
      { label: 'Filtrelenmiş (spektral çıkarma)', data: [], borderColor: '#3dd6f5', backgroundColor: 'rgba(61,214,245,.18)', fill: true, borderWidth: 2, pointRadius: 0, tension: .3 }] },
    options: { scales: { x: { title: { display: true, text: 'Frekans (Hz)' }, ticks: { maxTicksLimit: 9 } }, y: { min: 0, title: { display: true, text: 'Bant enerjisi' } } } }
  });
  c.data.datasets[0].data = raw; c.data.datasets[1].data = cln; c.update();
  const am = a => a.indexOf(Math.max(...a)) * 100 + 50;
  const pr = am(raw), pc = am(cln);
  setText('fftNote', pr < 300 && pc >= 300
    ? `Ham tayfta <300 Hz'de yanlış tepe (${pr} Hz, araç trafiği). Filtre sonrası gerçek tepe ${pc} Hz → yanlış tıkanma teyidi engellendi.`
    : `Filtrelenmiş tepe frekans: ${pc} Hz · <300 Hz enerji oranı %${f0(l.lowBandRatio * 100)} ${pc < 300 ? '→ boğuk tıkanma rezonansı' : '→ serbest akış'}`);

  renderCamera(l);
  renderTerms(rows);
  renderEnergy(rows, l);
}

function renderGauge(l) {
  const cv = $('#gRisk'), g = cv.getContext('2d'), W = cv.width, H = cv.height, cx = W / 2, cy = 104, R = 92;
  g.clearRect(0, 0, W, H); g.lineWidth = 16; g.lineCap = 'butt';
  const seg = (a, b, c) => { g.beginPath(); g.strokeStyle = c; g.arc(cx, cy, R, Math.PI + a * Math.PI, Math.PI + b * Math.PI); g.stroke(); };
  seg(0, .33, 'rgba(46,229,157,.25)'); seg(.33, .66, 'rgba(255,176,32,.25)'); seg(.66, 1, 'rgba(255,77,94,.25)');
  const v = Math.min(1, l.risk), col = v < .33 ? COL.ok : v < .66 ? COL.warn : COL.danger;
  g.shadowColor = col; g.shadowBlur = 14; seg(0, v, col); g.shadowBlur = 0;
  const ang = Math.PI + v * Math.PI;
  g.strokeStyle = '#e7eefb'; g.lineWidth = 3; g.beginPath(); g.moveTo(cx, cy); g.lineTo(cx + Math.cos(ang) * (R - 24), cy + Math.sin(ang) * (R - 24)); g.stroke();
  g.fillStyle = '#e7eefb'; g.beginPath(); g.arc(cx, cy, 6, 0, 7); g.fill();
  g.font = "500 30px 'JetBrains Mono'"; g.textAlign = 'center'; g.fillStyle = col; g.fillText(f2(l.risk), cx, cy + 38);
  g.font = "12px 'Sora'"; g.fillStyle = '#8aa0c2'; g.fillText(l.flooded ? 'TAŞKIN' : l.level, cx, cy + 56);
}
function renderTank(l) {
  const lvl = Math.max(0, Math.min(100, l.waterLevelPct)), top = 8, h = 184, y = top + h - h * lvl / 100;
  const w = $('#water'); w.setAttribute('y', y); w.setAttribute('height', h * lvl / 100);
  const col = lvl >= 92 ? 'rgba(255,77,94,.65)' : lvl >= 80 ? 'rgba(255,176,32,.6)' : 'rgba(61,214,245,.55)'; w.style.fill = col;
  $('#wave').style.transform = `translate(0,${y}px)`;
  const Y = p => top + h - h * p / 100;
  [['tB', 55], ['tA', 80], ['tF', 92]].forEach(([id, p]) => { const e = $('#' + id); e.setAttribute('y1', Y(p)); e.setAttribute('y2', Y(p)); });
  setText('tankTxt', '%' + f0(lvl));
}

// kamera: ızgara + atık lekeleri + FOMO kutuları (prosedürel görüntü)
function prng(seed) { let s = seed >>> 0; return () => (s = (s * 1664525 + 1013904223) >>> 0) / 4294967296; }
function renderCamera(l) {
  const cv = $('#cam'), g = cv.getContext('2d'), S = 192;
  g.fillStyle = '#0d1117'; g.fillRect(0, 0, S, S);
  // su yüzeyi gölgesi
  const gr = g.createLinearGradient(0, 0, 0, S); gr.addColorStop(0, '#222a33'); gr.addColorStop(1, '#10151b'); g.fillStyle = gr; g.fillRect(0, 0, S, S);
  // ızgara çubukları
  for (let y = 10; y < S; y += 16) { g.fillStyle = '#6b7684'; g.fillRect(0, y, S, 7); g.fillStyle = '#9aa5b3'; g.fillRect(0, y, S, 2); g.fillStyle = '#3b434d'; g.fillRect(0, y + 6, S, 1); }
  for (let x = 24; x < S; x += 48) { g.fillStyle = '#58626f'; g.fillRect(x, 0, 4, S); }
  // atıklar
  const rnd = prng(selected * 977 + 13), N = 34, cams = Math.max(0, l.camClogPct), k = Math.round(cams * N);
  const centers = [[50, 60], [128, 100], [80, 150]].map(([x, y]) => [x + (rnd() - .5) * 30, y + (rnd() - .5) * 20]);
  const blobs = Array.from({ length: N }, (_, i) => { const c = centers[i % 3]; return { c: i % 3, x: c[0] + (rnd() - .5) * 64, y: c[1] + (rnd() - .5) * 44, r: 7 + rnd() * 11, a: rnd() * 3, t: rnd() }; });
  const kind = l.waste === 'Yok' ? 'Yaprak' : l.waste;
  const boxes = [[1e9, 1e9, -1, -1, 0], [1e9, 1e9, -1, -1, 0], [1e9, 1e9, -1, -1, 0]];
  for (let i = 0; i < Math.min(k, N); i++) {
    const b = blobs[i]; g.save(); g.translate(b.x, b.y); g.rotate(b.a);
    if (kind === 'Yaprak') { g.fillStyle = `rgb(${120 + b.t * 70},${126 + b.t * 70},${100 + b.t * 50})`; g.beginPath(); g.ellipse(0, 0, b.r * 1.25, b.r * .55, 0, 0, 7); g.fill(); g.strokeStyle = 'rgba(0,0,0,.45)'; g.lineWidth = 1; g.beginPath(); g.moveTo(-b.r * 1.2, 0); g.lineTo(b.r * 1.2, 0); g.stroke(); }
    else if (kind === 'Plastik') { g.fillStyle = `rgb(${205 + b.t * 40},${215 + b.t * 35},${225 + b.t * 25})`; g.globalAlpha = .92; g.beginPath(); g.moveTo(-b.r, -b.r * .5); g.lineTo(b.r * .9, -b.r * .7); g.lineTo(b.r, b.r * .6); g.lineTo(-b.r * .7, b.r * .8); g.closePath(); g.fill(); g.fillStyle = 'rgba(255,255,255,.55)'; g.fillRect(-b.r * .4, -b.r * .35, b.r * .6, 2); }
    else { g.fillStyle = `rgb(${35 + b.t * 30},${30 + b.t * 25},${26 + b.t * 20})`; g.beginPath(); g.arc(0, 0, b.r * 1.15, 0, 7); g.fill(); g.fillStyle = 'rgba(255,255,255,.07)'; g.beginPath(); g.arc(-b.r * .3, -b.r * .3, b.r * .4, 0, 7); g.fill(); }
    g.restore();
    const bx = boxes[b.c]; bx[0] = Math.min(bx[0], b.x - b.r * 1.2); bx[1] = Math.min(bx[1], b.y - b.r * 1.1); bx[2] = Math.max(bx[2], b.x + b.r * 1.2); bx[3] = Math.max(bx[3], b.y + b.r * 1.1); bx[4]++;
  }
  // sensör gürültüsü + tarama çizgileri
  const nz = prng(Date.now() & 0xffff); g.fillStyle = 'rgba(255,255,255,.08)';
  for (let i = 0; i < 160; i++) g.fillRect(nz() * S, nz() * S, 1, 1);
  g.fillStyle = 'rgba(0,0,0,.12)'; for (let y = 0; y < S; y += 3) g.fillRect(0, y, S, 1);
  // FOMO kutuları
  const bc = { Yaprak: '#6ee7a0', Plastik: '#4cc9f0', 'Balçık': '#ffb020' }[kind] || '#6ee7a0';
  if (l.camClogPct >= 0.25) boxes.forEach(b => {
    if (b[4] < 2) return; const x = Math.max(1, b[0]), y = Math.max(1, b[1]), w = Math.min(S - 2, b[2]) - x, h = Math.min(S - 2, b[3]) - y;
    g.strokeStyle = bc; g.lineWidth = 2; g.strokeRect(x, y, w, h);
    g.fillStyle = bc; g.fillRect(x, y - 11 < 0 ? y : y - 11, 78, 11); g.fillStyle = '#031019'; g.font = "bold 9px 'JetBrains Mono'"; g.fillText(`${kind} ${f2(l.camConf)}`, x + 3, (y - 11 < 0 ? y : y - 11) + 9);
  });
  g.fillStyle = '#ff4d5e'; g.beginPath(); g.arc(10, 10, 3, 0, 7); g.fill(); g.fillStyle = '#e7eefb'; g.font = "9px 'JetBrains Mono'"; g.fillText('CANLI · 96×96', 18, 13);

  setText('camClog', `%${f0(l.camClogPct * 100)}`);
  setText('camWaste', l.camClogPct >= .25 ? l.waste : 'Temiz');
  setText('camConf', l.camClogPct >= .25 ? f2(l.camConf) : '–');
  setText('camConf2', l.clogConfirmed ? 'TEYİTLİ ✔' : 'Yok');
}

function renderTerms(rows) {
  const t = rows.map(r => parse(r.terms));
  const c = mk('cTerms', {
    type: 'line',
    data: { labels: [], datasets: [
      { label: 'α · tıkanma', data: [], borderColor: '#ff4d5e', backgroundColor: 'rgba(255,77,94,.35)', fill: true, stack: 'ri', pointRadius: 0, borderWidth: 1.2, tension: .25 },
      { label: 'β · yükselme', data: [], borderColor: '#ffb020', backgroundColor: 'rgba(255,176,32,.3)', fill: true, stack: 'ri', pointRadius: 0, borderWidth: 1.2, tension: .25 },
      { label: 'γ · Qüst', data: [], borderColor: '#3dd6f5', backgroundColor: 'rgba(61,214,245,.3)', fill: true, stack: 'ri', pointRadius: 0, borderWidth: 1.2, tension: .25 },
      { label: 'δ · yağış', data: [], borderColor: '#8b7cff', backgroundColor: 'rgba(139,124,255,.3)', fill: true, stack: 'ri', pointRadius: 0, borderWidth: 1.2, tension: .25 },
      { label: 'Uyarı 0.33', data: [], borderColor: '#ffb020', borderDash: [6, 4], borderWidth: 1, pointRadius: 0, stack: 't1' },
      { label: 'Tehlike 0.66', data: [], borderColor: '#ff4d5e', borderDash: [6, 4], borderWidth: 1, pointRadius: 0, stack: 't2' }] },
    options: { scales: { y: { stacked: true, min: 0, max: 1, title: { display: true, text: 'Ri' } }, x: { ticks: { maxTicksLimit: 7 } } } }
  });
  c.data.labels = rows.map(r => tm(r.time));
  for (let i = 0; i < 4; i++) c.data.datasets[i].data = t.map(a => a[i] ?? 0);
  c.data.datasets[4].data = rows.map(() => .33); c.data.datasets[5].data = rows.map(() => .66);
  c.update();
}

function renderEnergy(rows, l) {
  setText('eMw', f1(l.turbineMw)); setText('eBat', f0(l.batteryPct)); setText('eCap', f2(l.supercapV));
  $('#eBatBar').style.width = l.batteryPct + '%'; $('#eBatBar').style.background = l.batteryPct < 25 ? COL.danger : COL.ok;
  $('#eCapBar').style.width = Math.min(100, l.supercapV / 5.4 * 100) + '%'; $('#eCapBar').style.background = l.supercapV < 4.6 ? COL.warn : COL.ok;
  setText('eAct', l.actuator);
  setText('eActSub', l.actuator === 'Çalışıyor' ? '8 sn darbeli rezonans' : l.actuator === 'Şarj' ? 'süperkap şarj oluyor' : 'IP67 titreşim hazır');
  const c = mk('cEnergy', {
    type: 'line',
    data: { labels: [], datasets: [
      { label: 'Türbin (mW)', data: [], yAxisID: 'y', borderColor: '#2ee59d', backgroundColor: 'rgba(46,229,157,.15)', fill: true, pointRadius: 0, borderWidth: 1.6, tension: .3 },
      { label: 'Süperkap (V)', data: [], yAxisID: 'y2', borderColor: '#ffb020', pointRadius: 0, borderWidth: 1.6, tension: .2 }] },
    options: { scales: { y: { min: 0, title: { display: true, text: 'mW' } }, y2: { position: 'right', min: 2, max: 5.5, grid: { drawOnChartArea: false }, title: { display: true, text: 'V' } }, x: { ticks: { maxTicksLimit: 6 } } } }
  });
  c.data.labels = rows.map(r => tm(r.time));
  c.data.datasets[0].data = rows.map(r => r.turbineMw); c.data.datasets[1].data = rows.map(r => r.supercapV); c.update();
}

// düğüm seçici
$('#nodeSel').onchange = e => select(+e.target.value);
function fillSelect() {
  const s = $('#nodeSel'); if (s.options.length === nodes.length) return;
  s.innerHTML = nodes.map(n => `<option value="${n.id}">${esc(n.name)}</option>`).join(''); s.value = selected;
}

// ------------------------------------------------------------ havza & meteoroloji
async function refreshBasin() {
  if (!wx) return;
  setText('wxSource', wx.source + ' · ' + wx.station); setText('wxNow', f1(wx.now));
  $('#wxZones').innerHTML = wx.zones.map(z => `<div class="wz"><span>${esc(z.name)}</span><div class="bar"><i style="width:${Math.min(100, z.mm / 50 * 100)}%;background:${z.mm > 30 ? COL.danger : z.mm > 12 ? COL.warn : '#3dd6f5'}"></i></div><b>${f1(z.mm)}</b></div>`).join('');
  const fc = mk('cFc', { type: 'bar', data: { labels: [], datasets: [{ label: 'mm/sa', data: [], backgroundColor: [], borderRadius: 4 }] }, options: { plugins: { legend: { display: false } }, scales: { y: { min: 0, max: 60 } } } });
  fc.data.labels = wx.forecast.map(f => '+' + f.minutes + ' dk'); fc.data.datasets[0].data = wx.forecast.map(f => f.mm);
  fc.data.datasets[0].backgroundColor = wx.forecast.map(f => f.mm > 30 ? 'rgba(255,77,94,.75)' : f.mm > 12 ? 'rgba(255,176,32,.75)' : 'rgba(61,214,245,.7)'); fc.update();
  const h = mk('cWxHist', { type: 'line', data: { labels: [], datasets: [{ label: 'mm/sa', data: [], borderColor: '#3dd6f5', backgroundColor: 'rgba(61,214,245,.18)', fill: true, pointRadius: 0, borderWidth: 1.6, tension: .3 }] }, options: { plugins: { legend: { display: false } }, scales: { y: { min: 0 }, x: { ticks: { maxTicksLimit: 6 } } } } });
  h.data.labels = wx.history.map(p => tm(p.time)); h.data.datasets[0].data = wx.history.map(p => p.mm); h.update();

  // bölge seçici
  const zones = [...new Set(nodes.map(n => n.zoneNo))].sort();
  $('#zoneSeg').innerHTML = zones.map(z => `<button data-z="${z}" class="${z === basinZone ? 'on' : ''}">${esc(nodes.find(n => n.zoneNo === z).zone)}</button>`).join('');
  const zn = nodes.filter(n => n.zoneNo === basinZone), hv = zn.find(n => n.role === 'Havza'), mf = zn.filter(n => n.role === 'Menfez');
  if (!hv) return;
  const data = await Promise.all([hv, ...mf].map(n => jget(`/api/readings/${n.id}?count=60`).then(r => r.reverse())));
  const pal = ['#8b7cff', '#3dd6f5', '#ffb020', '#2ee59d'];
  const corr = mk('cCorr', { type: 'line', data: { labels: [], datasets: [] }, options: { scales: { y: { min: 0, title: { display: true, text: 'Debi (L/sn)' } }, x: { ticks: { maxTicksLimit: 8 } } } } });
  corr.data.labels = data[0].map(r => tm(r.time));
  corr.data.datasets = [{ label: hv.name.split(' · ')[0] + ' havza debisi (anlık)', data: data[0].map(r => r.upstreamFlow), borderColor: pal[0], backgroundColor: 'rgba(139,124,255,.18)', fill: true, borderWidth: 2.2, pointRadius: 0, tension: .3 },
    ...mf.map((n, i) => ({ label: n.name.split(' · ')[0] + ' Qüst (gecikmeli, ' + n.delayMin + ' dk)', data: data[i + 1].map(r => r.upstreamFlow), borderColor: pal[i + 1], borderDash: [6, 4], borderWidth: 1.6, pointRadius: 0, tension: .3 }))];
  corr.update();
  const lv = mk('cLevels', { type: 'line', data: { labels: [], datasets: [] }, options: { scales: { y: { min: 0, max: 100, title: { display: true, text: 'Seviye %' } }, x: { ticks: { maxTicksLimit: 8 } } } } });
  lv.data.labels = corr.data.labels;
  lv.data.datasets = [...mf.map((n, i) => ({ label: n.name, data: data[i + 1].map(r => r.waterLevelPct), borderColor: pal[i + 1], borderWidth: 1.8, pointRadius: 0, tension: .3 })),
    { label: 'Taşkın %92', data: data[0].map(() => 92), borderColor: '#ff4d5e', borderDash: [6, 4], borderWidth: 1, pointRadius: 0 }];
  lv.update();
  $('#basinTbl').innerHTML = '<tr><th>Menfez</th><th>Besleyen havza</th><th>Gecikme</th><th>Qüst</th><th>Seviye</th><th>Ri</th><th>η</th></tr>' +
    mf.map((n, i) => { const l = data[i + 1][data[i + 1].length - 1]; return `<tr><td>${esc(n.name)}</td><td>${esc(hv.name.split(' · ')[0])}</td><td class="num">≈ ${n.delayMin} dk</td><td class="num">${l ? f1(l.upstreamFlow) : '–'} L/sn</td><td class="num">${l ? '%' + f0(l.waterLevelPct) : '–'}</td><td class="num">${l ? f2(l.risk) : '–'}</td><td class="num">${l ? f2(l.eta) : '–'}</td></tr>`; }).join('');
}
$('#zoneSeg').onclick = e => { const z = e.target.dataset.z; if (z) { basinZone = +z; refreshBasin(); } };

// ------------------------------------------------------------ A/B/C deney
async function refreshExp() {
  const d = expData = await jget('/api/experiment');
  const L = d.lead, fa = d.falseAlarms, ms = d.missed;
  const v = x => x === null || x === undefined ? '–' : f1(x);
  setText('aLead', v(L.a)); setText('bLead', v(L.b)); setText('cLead', v(L.c));
  setText('aFa', fa.a); setText('bFa', fa.b); setText('cFa', fa.c);
  setText('aMiss', ms.a); setText('bMiss', ms.b); setText('cMiss', ms.c);

  const col = ['#7c8aa5', '#8b7cff', '#3dd6f5'];
  const c1 = mk('cLead2', { type: 'bar', data: { labels: ['A · salt seviye', 'B · seviye+hız', 'C · HydroNet-AI'], datasets: [{ data: [], backgroundColor: col, borderRadius: 8 }] }, options: { plugins: { legend: { display: false } }, scales: { y: { min: 0, title: { display: true, text: 'dakika' } } } } });
  c1.data.datasets[0].data = [L.a ?? 0, L.b ?? 0, L.c ?? 0]; c1.update();
  const c2 = mk('cFa2', { type: 'bar', data: { labels: ['A · salt seviye', 'B · seviye+hız', 'C · HydroNet-AI'], datasets: [{ data: [], backgroundColor: col, borderRadius: 8 }] }, options: { plugins: { legend: { display: false } }, scales: { y: { min: 0, ticks: { precision: 0 }, title: { display: true, text: 'yanlış alarm' } } } } });
  c2.data.datasets[0].data = [fa.a, fa.b, fa.c]; c2.update();

  const T = [
    ['Erken uyarı öncü süresi (C − A)', '≥ 15 dk', d.leadGainVsA, x => f1(x) + ' dk', x => x >= 15],
    ['Yanlış alarm azalması (C vs A)', '≥ %60', d.falseReductionVsA, x => '%' + f0(x), x => x >= 60],
    ['Atık sınıflandırma F1', '≥ %85', d.tinyml.f1 === null ? null : d.tinyml.f1 * 100, x => '%' + f0(x), x => x >= 85],
    ['Akustik FFT duyarlılığı', '≥ %90', d.fft.sensitivity, x => '%' + f0(x), x => x >= 90],
    ['Uyarı iletim gecikmesi (en yüksek)', '≤ 30 sn', d.latency.maxMs ? d.latency.maxMs / 1000 : null, x => f1(x) + ' sn', x => x <= 30]];
  $('#targets').innerHTML = T.map(([n, tg, val, fmt, ok]) => {
    const has = val !== null && val !== undefined; const cl = !has ? 'wait' : ok(val) ? 'pass' : 'fail';
    return `<div class="tg"><span>${n}</span><span class="val">${has ? fmt(val) : '–'}</span><small>Hedef: ${tg}</small><span class="st ${cl}">${{ wait: 'VERİ YOK', pass: 'SAĞLANDI', fail: 'SAĞLANMADI' }[cl]}</span></div>`;
  }).join('') + `<div class="note">TinyML örnek sayısı: ${d.tinyml.samples} · Önlenen taşkın (rezonans): ${d.averted} · Taşkın: ${d.floods}</div>`;

  const bar = (x, c) => x === null || x === undefined ? '<span>—</span>' : `<div class="lead ${c}"><i class="b" style="width:${Math.min(100, x / 30 * 100)}px"></i><span>${x === 0 ? 'kaçırdı' : f1(x) + ' dk'}</span></div>`;
  $('#expTbl').innerHTML = '<tr><th>#</th><th>Senaryo</th><th>Düğüm</th><th>Sonuç</th><th>A öncü</th><th>B öncü</th><th>C öncü</th><th>Alarm (A/B/C)</th></tr>' +
    (d.rows.length ? d.rows.map(r => `<tr><td class="num">${r.run}</td><td>${esc(r.scenario)}</td><td>${esc(r.node)}</td><td><span class="tag ${r.status === 'Taşkın' ? 'danger' : r.status.startsWith('Önlendi') ? 'ok' : r.status === 'İzleniyor' ? '' : 'warn'}">${r.status}</span></td>
      <td>${bar(r.leadA, '')}</td><td>${bar(r.leadB, 'b2')}</td><td>${bar(r.leadC, 'c')}</td><td class="num">${r.epA} / ${r.epB} / ${r.epC}</td></tr>`).join('')
      : '<tr><td colspan="8" class="empty">Henüz deney verisi yok. Yukarıdan bir senaryo çalıştır.</td></tr>');
}

// ------------------------------------------------------------ ana döngü
function refreshActive() {
  if (activeTab === 'node') return refreshNodeTab();
  if (activeTab === 'basin') return refreshBasin();
  if (activeTab === 'exp') return refreshExp();
}
async function tick() {
  if (busy) return; busy = true;
  try {
    await refreshNodes(); fillSelect();
    await Promise.all([refreshEvents(), refreshWeather(), refreshSim()]);
    await refreshActive();
  } catch (e) { console.error('Yenileme hatası:', e); }
  busy = false;
  setText('clock', new Date().toLocaleTimeString('tr-TR'));
}
tick(); setInterval(tick, 2000);
