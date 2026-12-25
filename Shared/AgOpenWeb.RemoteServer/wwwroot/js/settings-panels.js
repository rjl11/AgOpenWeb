// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// Screen & Alerts, vehicle configuration.

// Units (Screen & Alerts) → config bridge write.
const saPanel = document.getElementById('screenalerts');
// Units + device settings (keyboard/fullscreen/elevation) moved to App Settings (File menu).
// Screen & Alerts toggles → config.set|display.X; action rows (theme/quality) → command.
for (const b of saPanel.querySelectorAll('.sa-tgl[data-key]'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); cfgSend(b.dataset.key, b.classList.contains('active') ? '0' : '1'); });
for (const b of saPanel.querySelectorAll('.sa-act'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); transport.send(b.dataset.cmd); });
// On click, not pointerdown: the panel resizes under the finger once the new size applies.
// VT & Web Cards: this browser's layout, not the host's (CardPane).
for (const b of saPanel.querySelectorAll('.sa-cardlay'))
  b.addEventListener('pointerdown', e => {
    e.stopPropagation();
    CardPane.setLayout(b.dataset.lay);
    for (const x of saPanel.querySelectorAll('.sa-cardlay')) x.classList.toggle('active', x.dataset.lay === CardPane.layout);
  });
for (const b of saPanel.querySelectorAll('.sa-scale:not(.sa-cardlay)'))
  b.addEventListener('click', e => { e.stopPropagation(); cfgSend('display.uiScale', b.dataset.scale); });
// Guidance bar (#479): the vehicle's AutoSteer settings, not display.*. The style buttons
// pick one of two; On/Off is apart from them.
for (const b of saPanel.querySelectorAll('.sa-opt[data-val]'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); cfgSend(b.dataset.key, b.dataset.val); });
const saBarOn = document.getElementById('sa-baron'), saCmpp = document.getElementById('sa-cmpp');
saBarOn.addEventListener('pointerdown', e => { e.stopPropagation(); cfgSend(saBarOn.dataset.key, saBarOn.classList.contains('active') ? '0' : '1'); });
saCmpp.addEventListener('change', () => { const v = parseInt(saCmpp.value); if (Number.isFinite(v)) cfgSend('autosteer.cmPerPixel', v); });
// Aerial Imagery (#500): an open field without imagery shows off, and a tap offers to get it
// for the field's boundary; otherwise the button shows and flips the setting.
const saImagery = document.getElementById('sa-imagery');
const fieldLacksImagery = () => !!(scene && scene.hasField) && !scene.imagery;
saImagery.addEventListener('pointerdown', e => {
  e.stopPropagation();
  if (!fieldLacksImagery()) { cfgSend('display.imageryVisible', saImagery.classList.contains('active') ? '0' : '1'); return; }
  showConfirm(tr('Aerial Imagery'), tr('This field has no aerial imagery. Get it for the field boundary now?'), () => {
    if (!config.display.imageryVisible) cfgSend('display.imageryVisible', '1');
    transport.send('boundary.captureImagery');
  });
});
const saExtra = document.getElementById('sa-extracount');
saExtra.addEventListener('change', () => { const v = parseInt(saExtra.value); if (Number.isFinite(v)) cfgSend('display.extraGuidelinesCount', v); });
// ---- a cab terminal's brightness and volume (?hwkeys: its own screen) ----
// The host sets the hardware and keeps the values (TerminalDevice): a brightness for day and one for night, so the
// slider shows and changes that of the colours in use. Elsewhere the host has no /terminal and nothing shows.
const saTerm = {
  box: document.getElementById('sa-terminal'), sending: false, next: {}, tone: -1e9,
  row: { brightness: ['sa-bri', 'sa-brival', 'sa-brirow', 'sa-brilabel'], volume: ['sa-vol', 'sa-volval', 'sa-volrow', 'sa-vollabel'] },
};
// One request at a time; what changes meanwhile waits together, the newest of each: a drawn slider changes faster
// than a slow terminal follows.
async function terminalSet(change) {
  Object.assign(saTerm.next, change);
  if (saTerm.sending) return;
  saTerm.sending = true;
  while (Object.keys(saTerm.next).length) {
    const query = new URLSearchParams(saTerm.next);
    saTerm.next = {};
    try {
      const r = await fetch('/terminal?' + query, { method: 'POST' });
      if (!r.ok) continue;
      const now = await r.json();
      showTerminal(now); showTerminalWarnings(now);
      if (query.has('volume')) volumeTone();
    } catch (_) { /* the host is away: the slider goes back with the next answer */ }
  }
  saTerm.sending = false;
}
// Heard while the volume is drawn, each time at the volume the host has just set.
function volumeTone() {
  if (performance.now() - saTerm.tone < 350) return;
  saTerm.tone = performance.now();
  Sounds.play(8); // SectionOn, the shortest
}
function showTerminal(now) {
  for (const k in saTerm.row) {
    const [slider, value, row, label] = saTerm.row[k].map(id => document.getElementById(id));
    row.hidden = label.hidden = now[k] === null;
    if (now[k] === null || slider.dataset.held || k in saTerm.next) continue;
    slider.value = now[k]; value.textContent = now[k] + '%';
  }
  saTerm.box.hidden = now.brightness === null && now.volume === null;
}
// The ignition is off and the terminal counts down to switching itself off (offIn, seconds), or it can't save (memory).
let termOffAt = null, termMemSeen = false;
function showTerminalWarnings(now) {
  termOffAt = now.offIn === null || now.offIn === undefined ? null : performance.now() + now.offIn * 1000;
  document.getElementById('tw-mem').classList.toggle('show', !!now.memory && !termMemSeen);
  tickTerminalOff();
}
function tickTerminalOff() {
  const el = document.getElementById('tw-off');
  el.classList.toggle('show', termOffAt !== null);
  if (termOffAt === null) return;
  const s = Math.max(0, Math.ceil((termOffAt - performance.now()) / 1000));
  el.textContent = s > 0
    ? tr('Ignition off: switching off in {t}', { t: Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0') })
    : tr('Switching off');
}
if (new URLSearchParams(location.search).has('hwkeys')) {
  document.querySelector('#tw-mem button').addEventListener('click', () => { termMemSeen = true; document.getElementById('tw-mem').classList.remove('show'); });
  setInterval(tickTerminalOff, 1000);
  // Asked for, not sent: it changes a few times a day. No route (another host): asked once.
  (async function watch() {
    let there = true;
    try { const r = await fetch('/terminal'); there = r.status !== 404; if (r.ok) showTerminalWarnings(await r.json()); }
    catch (_) { /* the host is away: again later */ }
    if (there) setTimeout(watch, 3000);
  })();
  for (const k in saTerm.row) {
    const slider = document.getElementById(saTerm.row[k][0]), value = document.getElementById(saTerm.row[k][1]);
    // Kept once the slider is still: WebKit sends no 'change' after a finger's drag.
    let still = 0;
    slider.addEventListener('input', () => {
      const now = slider.value;
      slider.dataset.held = '1'; value.textContent = now + '%';
      terminalSet({ [k]: now });
      clearTimeout(still);
      still = setTimeout(() => {
        delete slider.dataset.held;
        terminalSet({ [k]: now, save: 1 });
      }, 600);
    });
  }
  // Said once at the start and at every change.
  addEventListener('daynight', () => terminalSet({ day: mapIsDay ? 1 : 0 }));
}
function populateScreenAlerts() {
  if (!config || !config.display) return;
  const d = config.display;
  for (const b of saPanel.querySelectorAll('.sa-tgl[data-key]')) b.classList.toggle('active', !!d[b.dataset.key.split('.')[1]]);
  saImagery.classList.toggle('active', !!d.imageryVisible && !fieldLacksImagery());
  if (document.activeElement !== saExtra) saExtra.value = d.extraGuidelinesCount;
  document.getElementById('sa-quality').textContent = d.resolutionLabel || '—';
  for (const b of saPanel.querySelectorAll('.sa-scale:not(.sa-cardlay)')) b.classList.toggle('active', +b.dataset.scale === (d.uiScale || 100));
  for (const b of saPanel.querySelectorAll('.sa-cardlay')) b.classList.toggle('active', b.dataset.lay === CardPane.layout);
  const a = config.autosteer;
  if (a) {
    for (const b of saPanel.querySelectorAll('.sa-opt[data-val]'))
      b.classList.toggle('active', (b.dataset.val === '1') === !!a.steerBarEnabled);
    saBarOn.classList.toggle('active', !!a.lightbarEnabled);
    if (document.activeElement !== saCmpp) saCmpp.value = a.cmPerPixel;
  }
}
// Vehicle config panel (Vehicle/GPS/Roll).
// Generic config controls keyed by data-key="<section>.<field>"; reused by later
// sub-phases. Writes via config.set; Save Profile via profile.save.
const vcPanel = document.getElementById('vehiclecfg'), vcName = document.getElementById('vc-name');
// Hitch-type labels (mirrors ConfigurationViewModel.HitchTypeOptions); value = code =
// index − 1 (code −1 → "Not available").
const HITCH_OPTS = [tr('Not available'), tr('Unknown'), tr('ISO 6489-3 Tractor drawbar'),
  tr('ISO 730 Three-point-hitch semi-mounted'), tr('ISO 730 Three-point-hitch mounted'),
  tr('ISO 6489-1 Hitch-hook'), tr('ISO 6489-2 Clevis coupling 40'), tr('ISO 6489-4 Piton type coupling'),
  tr('ISO 6489-5 CUNA hitch'), tr('ISO 24347 Ball type hitch'), tr('Chassis Mounted - Self-Propelled'),
  tr('ISO 5692-2 Pivot wagon hitch')];
const vcHitchSel = vcPanel.querySelector('.cfg-sel[data-key="vehicle.hitchType"]');
HITCH_OPTS.forEach((label, i) => { const o = document.createElement('option'); o.value = i - 1; o.textContent = label; vcHitchSel.appendChild(o); });
const vcFw = vcPanel.querySelector('.cfg-slider[data-key="gps.headingFusionWeight"]');
// Tabs.
for (const t of vcPanel.querySelectorAll('.cfg-tab'))
  t.addEventListener('pointerdown', e => {
    e.stopPropagation();
    for (const b of vcPanel.querySelectorAll('.cfg-tab')) b.classList.toggle('active', b === t);
    for (const body of vcPanel.querySelectorAll('.cfg-body')) body.hidden = (body.id !== t.dataset.tab);
  });
wireCfgControls(vcPanel);
vcHitchSel.addEventListener('change', () => cfgSend('vehicle.hitchType', vcHitchSel.value));
// The hitch field being typed in picks the hitch picture (the rear 3-point, the drawbar pin or the front 3-point).
let vcHitchKey = null;
for (const k of ['vehicle.threePointHitchLength', 'vehicle.hitchLength', 'vehicle.frontHitchLength']) {
  const el = vcPanel.querySelector('.cfg-num[data-key="' + k + '"]');
  el.addEventListener('focus', () => { vcHitchKey = k; populateVehicleCfg(false); });
  el.addEventListener('blur', () => { if (vcHitchKey === k) vcHitchKey = null; populateVehicleCfg(false); });
}
// Heading fusion = GPS share (0–1), shown like AgOpenGPS: "GPS 30% · IMU 70%" (#112).
const fusionLabel = w => tr('GPS {gps}% · IMU {imu}%', { gps: Math.round(w * 100), imu: 100 - Math.round(w * 100) });
vcFw.addEventListener('input', () => { document.getElementById('vc-hfw').textContent = fusionLabel(+vcFw.value); cfgSend('gps.headingFusionWeight', vcFw.value); });
document.getElementById('vc-save').addEventListener('pointerdown', e => { e.stopPropagation(); saveProfile(); });
// Zero Now captures the current roll as the offset, like AgOpenGPS Zero Roll and
// Tools › Roll Correction; it used to clear the offset (that's Remove Offset, #111).
document.getElementById('vc-rollzero').addEventListener('pointerdown', e => { e.preventDefault(); e.stopPropagation(); transport.send('roll.zeroCalibrate'); });
// Populate every control from the config frame. force (on open) fills all; otherwise
// skip the focused number input so we don't clobber what the user is typing.
function populateVehicleCfg(force) {
  if (!config || !config.vehicle) return;
  vcName.textContent = config.vehicle.name || '—';
  populateCfgControls(vcPanel, force);
  // Type-dependent measurement diagrams (index by VehicleType 0 Tractor / 1 Harvester / 2 FourWD; '' = no image).
  const ty = Math.max(0, Math.min(2, cfgGet('vehicle.type') | 0));
  const setImg = (id, names) => {
    const el = document.getElementById(id), n = names[ty];
    if (!el) return;
    if (n) { const p = '/icons/' + n + '.png'; if (!el.src.endsWith(p)) el.src = p; el.style.display = ''; }
    else el.style.display = 'none';
  };
  // The hitch picture shows the field being typed in, else the hitch the tool hangs on (#547).
  const hk = vcHitchKey || ({ 0: 'vehicle.frontHitchLength', 2: 'vehicle.hitchLength', 3: 'vehicle.hitchLength' }[cfgGet('tool.type')] || 'vehicle.threePointHitchLength');
  setImg('vc-img-hitch', hk === 'vehicle.hitchLength' ? ['Hitch', '', 'HitchArticulated']
    : hk === 'vehicle.frontHitchLength' ? ['VehicleHitch3ptFront', '', 'VehicleHitch3ptFront']
    : ['VehicleHitch3ptRear', '', 'VehicleHitch3ptRear']);
  setImg('vc-img-wheelbase', ['WheelbaseTractor', 'WheelbaseHarvester', 'WheelbaseArticulated']);
  setImg('vc-img-track', ['TrackWidthTractor', 'TrackWidthHarvester', 'TrackWidthArticulated']);
  setImg('vc-img-antside', ['AntennaTractorTop', 'AntennaHarvesterTop', 'AntennaArticulatedTop']);
  setImg('vc-img-antoffset', ['AntennaTractorOffset', 'AntennaHarvesterOffset', 'AntennaArticulatedOffset']);
  vcHitchSel.value = cfgGet('vehicle.hitchType');
  // The front 3-point hitch is asked for only with a front-mounted tool (type 0).
  const front = cfgGet('tool.type') === 0;
  for (const el of vcPanel.querySelectorAll('[data-vshow="front"]')) el.hidden = !front;
  const w = cfgGet('gps.headingFusionWeight') || 0;
  vcFw.value = w; document.getElementById('vc-hfw').textContent = fusionLabel(w);
  // Dual-only fields are live only in Dual GPS mode; reverse detection only in single.
  const dual = !!cfgGet('gps.isDualGps');
  const setEn = (key, en) => { const el = vcPanel.querySelector('[data-key="' + key + '"]'); if (el) { el.disabled = !en; el.style.opacity = en ? '1' : '0.4'; } };
  ['gps.dualHeadingOffset', 'gps.dualReverseDistance', 'gps.autoDualFix', 'gps.dualSwitchSpeed'].forEach(k => setEn(k, dual));
  setEn('gps.reverseDetection', !dual);
}
