import { API, PREVIEW, PANEL_HEADERS, api, applyState, bridge, buzz, curPage, D, dimmed, eInk, emojiIcon, evSeq, fmtTime, h, en, haptic, icon, idle, invalidatePhoneAudio, online, phoneAudio, phoneVolume, loadPanelPicture, nightOn, pages, toast, store, scrollBehavior, t, tp, tpv, clockNow } from '../main.js';
import { W } from '../registry.js';
import { wholeTitle } from './helpers.js';
import { trackpadLink } from './trackpad-link.js';

let cached = null, at = 0, epoch = 0, pending = null, cachedLevels = false, pendingLevels = false;
// the widget types that draw level meters (the agent checks the same list against the enabled pages)
export const METER_TYPES = new Set(['audio-mixer', 'app-volume', 'device-volume', 'audio-balance', 'audio-meter']);
export function invalidateDeckState() {
  epoch++;
  cached = null;
  at = 0;
  pending = null;
}
// levels: only a widget that draws meters asks for them, so the agent reads levels only while one is on screen (the
// settings page and every other widget read the same state without it). A kept answer without levels does not serve it.
export async function deckState(force = false, levels = false) {
  if (!force && cached && (cachedLevels || !levels) && performance.now() - at < 650) return cached;
  if (!force && pending && (pendingLevels || !levels)) return pending;
  const stamp = epoch;
  const task = api('/controls/state' + (levels ? '?levels=true' : ''), 'GET', 15000).then(data => {
    if (stamp === epoch) { cached = data; cachedLevels = levels; at = performance.now(); }
    return data;
  }).finally(() => { if (pending === task) pending = null; });
  pending = task; pendingLevels = levels;
  return task;
}
export async function deckCommand(kind, values = {}) {
  const query = new URLSearchParams();
  for (const [key, value] of Object.entries(values)) if (value != null) query.set(key, String(value));
  invalidateDeckState();
  const result = await api(`/controls/command/${encodeURIComponent(kind)}?${query}`, 'POST', 20000);
  if (!result.ok) {
    // the whole answer stays on the error, for a control that reports more than one outcome (mics-camera-off)
    const error = new Error(result.error || tp('Control is unavailable')); error.result = result;
    throw error;
  }
  invalidateDeckState();
  if (kind === 'action' || kind === 'sound-stop' || kind === 'media') {
    api('/state' + (evSeq != null ? '?ev=' + evSeq : '')).then(s => {
      if (s && (evSeq == null || s.evSeq == null || s.evSeq >= evSeq) && (!D.state?.ts || !s.ts || s.ts >= D.state.ts)) applyState(s);
    }).catch(() => {});
  }
  return result;
}
// the Plex page-gate messages are translated on every path, also when a deck control (a playlist) is refused
const fail = error => toast(streamerBotText(plexText(error?.message)) || tp('The computer did not answer'), 'err');
// `locked` says whether the button must stay disabled once its request has settled (read then, not when it was pressed)
const button = (label, click, name = label, locked = () => false) => {
  const b = h('button', 'deck-button', label); b.type = 'button'; b.setAttribute('aria-label', name);
  b.onclick = async () => { haptic(); b.disabled = true; try { await click(); } catch (e) { fail(e); } finally { b.disabled = locked(); } };
  return b;
};
let followed = ''; // the player shown last without a choice: it stays while it plays, and after it is paused here
const selectedPlayer = (data, options) => {
  const chosen = options.player || store.get('control-player', '');
  const selected = chosen && data.media?.find(p => p.id === chosen);
  if (options.player || selected) return selected || null;
  // without a choice, only the apps that count for Now playing (Settings › Now playing): one picked by name is used anyway
  const counted = (data.media || []).filter(p => p.counts !== false);
  const last = counted.find(p => p.id === followed);
  const next = last?.playing ? last : counted.find(p => p.playing) || last || counted[0];
  if (next) followed = next.id;
  return next;
};
function reconcile(root, nodes) {
  nodes.forEach((node, index) => { if (root.children[index] !== node) root.insertBefore(node, root.children[index] || null); });
  [...root.children].filter(node => !nodes.includes(node)).forEach(node => node.remove());
}
function empty(root, text) { root.replaceChildren(h('div', 'deck-empty', tp(text))); }
// "Mics off, camera off" (#387): what happened to the microphones and to the OBS virtual camera, in the panel's
// language. A camera OBS did not stop is never shown as off.
function micsCameraText(r) {
  const mics = r.mics === 'muted' ? tp('Microphones muted') : r.mics === 'pending' ? tp('A microphone could not be muted; retrying')
    : tp('No microphone could be muted');
  const camera = r.camera === 'stopped' ? tp('OBS virtual camera stopped') : r.camera === 'off' ? tp('OBS virtual camera was already off')
    : r.camera === 'not-connected' ? tp('Camera not turned off: OBS is not connected') : tp('Camera not turned off: OBS did not stop the virtual camera');
  return mics + ' · ' + camera;
}
async function micsCameraOff() {
  let result;
  try { result = await deckCommand('mics-camera-off'); }
  catch (e) { if (!e.result?.camera) throw e; toast(micsCameraText(e.result), 'err', '', 6); return; }
  toast(micsCameraText(result), 'ok', '', 4);
}
// "Unmute microphones" (#645): opens again only the microphones the emergency mute or "Mics off" closed
async function micsOn() {
  let r;
  try { r = await deckCommand('mics-on'); }
  catch (e) { if (!e.result?.mics) throw e; r = e.result; }
  const text = r.mics === 'unmuted' ? tp('Microphones unmuted') : r.mics === 'none' ? tp('No microphone muted by PhoneBox to unmute')
    : tp('A microphone could not be unmuted');
  toast(text, r.ok ? 'ok' : 'err', '', 4);
}
function slider(label, send, max = 100, followFocused = false) {
  const input = h('input', 'deck-slider'); input.type = 'range'; input.min = 0; input.max = max; input.step = 1;
  input.setAttribute('aria-label', label);
  const number = h('output', 'deck-value');
  let editing = false;
  // the track's filled part (style.css reads --p); min and max may be changed by the caller after creation
  const fill = () => { const lo = +input.min || 0, hi = +input.max || 100; input.style.setProperty('--p', (hi > lo ? Math.max(0, Math.min(100, (input.value - lo) / (hi - lo) * 100)) : 0) + '%'); };
  input.onpointerdown = () => { editing = true; };
  input.oninput = () => { number.textContent = input.value; fill(); };
  input.onchange = async () => { editing = false; try { await send(+input.value); } catch (e) { fail(e); } };
  // a touch that does not move the fader sends no "change": the fader must follow the computer again afterwards
  input.onpointerup = input.onpointercancel = input.onlostpointercapture = input.onblur = () => { editing = false; };
  return { input, number, set(value) { if (!editing && (followFocused || document.activeElement !== input)) input.value = String(value); number.textContent = String(editing ? input.value : value); fill(); } };
}
// A meter reads in dB, as mixers and the computer's own meters do: -60 dBFS is empty, 0 dBFS full. Ordinary music
// around -20 dBFS (a linear peak of 0.1) then fills two thirds of the bar instead of a tenth.
export const meterLevel = peak => { const p = Number(peak) || 0; return p > 0 ? Math.max(0, Math.min(1, 1 + 20 * Math.log10(p) / 60)) : 0; };
// The bar is clipped rather than scaled, so its colours stay put: green up to -12 dB, yellow up to -3 dB, red above.
// The vertical meter (option "Level meter": vertical, #793 step 3) fills upwards and keeps a peak mark: it holds the
// loudest level for PEAK_HOLD_MS, then falls PEAK_FALL_PER_S of the scale (60 dB) a second, never below the level.
const PEAK_HOLD_MS = 1500, PEAK_FALL_PER_S = 0.5;
export function peakHold(hold, level, now) {
  const since = hold ? now - hold.at : 0;
  const fallen = !hold ? 0 : since <= PEAK_HOLD_MS ? hold.level : hold.level - (since - PEAK_HOLD_MS) / 1000 * PEAK_FALL_PER_S;
  // a level at or above where the mark is now (held or already falling) is a new peak: it holds from now
  if (!hold || level >= fallen) return { level, at: now, shown: level };
  return { ...hold, shown: fallen };
}
function showLevel(e, peak) {
  const level = meterLevel(peak);
  if (!e.classList.contains('deck-meter-v')) { e.firstChild.style.clipPath = `inset(0 ${((1 - level) * 100).toFixed(1)}% 0 0)`; return; }
  e.firstChild.style.clipPath = `inset(${((1 - level) * 100).toFixed(1)}% 0 0 0)`;
  const hold = e._hold = peakHold(e._hold, level, performance.now());
  // at full scale the 2 px mark stays inside the meter (its overflow is hidden)
  e.lastChild.style.bottom = `min(${(hold.shown * 100).toFixed(1)}%, calc(100% - 2px))`;
  e.lastChild.hidden = hold.shown <= 0;
}
function meter(value, vertical = false) {
  const e = vertical ? h('div', 'deck-meter deck-meter-v', h('i'), h('b')) : h('div', 'deck-meter', h('i'));
  showLevel(e, value);
  return e;
}

// Between the state requests (about once a second) the meters move with /controls/levels: only the ids and peaks,
// one shared reading on the agent (#793). It is asked about ten times a second, and only while a meter widget is on
// the page on screen, the app is in front and the panel is neither on its night screen nor dimmed; after an error it
// backs off (up to 5 s) instead of asking again at 10 Hz. A widget's own update (each tick) starts it again.
const meterViews = new Set();
let levelsTimer = 0, levelsDelay = 100, levelsBusy = false; // one request on its way at a time
// a meter in a Smart Stack card that is not the one shown sits in an inert card: it counts as hidden
const meterShown = v => !eInk && !idle() && !nightOn && !dimmed && v.page && pages[curPage]?.id === v.page.id && v.box.isConnected && !v.box.closest('[inert]');
export const levelsWanted = () => [...meterViews].some(meterShown);
function kickLevels() { if (!levelsTimer && !levelsBusy && levelsWanted()) levelsTimer = setTimeout(pollLevels, levelsDelay); }
async function pollLevels() {
  levelsTimer = 0;
  if (levelsBusy || !levelsWanted()) return;
  levelsBusy = true;
  try {
    const data = await api('/controls/levels', 'GET', 2000);
    levelsDelay = 100;
    const peaks = new Map();
    for (const d of data?.devices || []) peaks.set('d:' + d.id, d.peak);
    for (const s of data?.sessions || []) peaks.set('s:' + s.id, s.peak);
    for (const v of meterViews) for (const e of v.box.querySelectorAll('.deck-meter[data-level]')) {
      if (peaks.has(e.dataset.level)) showLevel(e, peaks.get(e.dataset.level));
    }
  } catch (_) { levelsDelay = Math.min(levelsDelay * 2, 5000); }
  finally { levelsBusy = false; }
  kickLevels();
}

// The device list, the microphone, per-app volume and switching devices need the agent's full audio backend: Windows
// Core Audio, or pactl on Linux. Without one (macOS, or Linux without pactl) the agent reports only the system output
// ("default"), so these say so instead of showing an empty list (#613). When the backend is there but did not answer
// (pactl with no sound server) audio is unavailable, not Windows-only.
const audioUnavailable = data => data?.audio?.available === false;
const onlyOnWindows = data => !!D.state?.os && D.state.os !== 'windows' && !audioUnavailable(data)
  && !(data?.audio?.devices || []).some(d => d.id !== 'default');
// macOS lists every device (Core Audio) but no application streams and no per-channel volume
const missingOnMac = (data, mode) => D.state?.os === 'macos' && !audioUnavailable(data) && ['apps', 'app', 'balance'].includes(mode);
const WINDOWS_ONLY = {
  apps: () => tp('Per-app volume is only on Windows for now'),
  app: () => tp('Per-app volume is only on Windows for now'),
  mic: () => tp('Microphone control is only on Windows for now'),
  balance: () => tp('Balance is only on Windows for now'),
};

let verticalRangeSupported;
function supportsVerticalRange() {
  if (verticalRangeSupported !== undefined) return verticalRangeSupported;
  // Writing-mode alone can be accepted while a native range input stays horizontal in older WebViews.
  const range = document.createElement('input');
  range.type = 'range';
  verticalRangeSupported = !!window.CSS?.supports
    && CSS.supports('writing-mode', 'vertical-lr')
    && ('orient' in range || CSS.supports('appearance', 'slider-vertical')
      || CSS.supports('-webkit-appearance', 'slider-vertical'));
  return verticalRangeSupported;
}

// "default" was the only device a Mac (and Linux without pactl) listed before it listed every device: a widget saved
// with it keeps following the default output instead of finding nothing
// a saved "default" is the default output, unless a device is itself named "default" (a Pulse sink can be)
const pickedDevice = (d, device, devices) => d.id === device
  || device === 'default' && !devices.some(x => x.id === 'default') && d.direction === 'output' && d.default;
// an output hidden in Settings › Control Deck is left out of the lists; one picked on the widget itself still shows
const listed = d => !d.hidden;
const microphoneInputs = (devices, device) =>
  devices.filter(d => d.direction === 'input' && (device ? d.id === device : d.default));

function microphoneMuteView(box, heading, options) {
  let input = null;
  let working = false;
  let awaitingReading = false;
  let face = '';
  const title = heading.textContent;
  const setInput = next => {
    input = next?.canControl !== false && typeof next?.muted === 'boolean' ? next : null;
    const state = input ? t(input.muted ? 'w.microphoneMuted' : 'w.microphoneUnmuted') : t('w.unavailable');
    const name = options.title || input?.name || title;
    caption.textContent = state;
    const nextFace = input && !input.muted ? 'mic' : 'mic-off';
    if (face !== nextFace) { glyph.replaceChildren(icon(nextFace)); face = nextFace; }
    toggle.setAttribute('aria-label', t('w.mute') + ' · ' + name);
    if (input) toggle.setAttribute('aria-pressed', String(input.muted));
    else toggle.removeAttribute('aria-pressed');
    toggle.title = name + ' · ' + state;
    toggle.disabled = !input;
  };
  const glyph = h('span', 'deck-mic-mute-icon');
  glyph.setAttribute('aria-hidden', 'true');
  const caption = h('span', 'deck-mic-mute-status');
  const toggle = button('', async () => {
    if (!input || working || awaitingReading) return;
    const { id, muted } = input;
    working = true;
    try {
      await deckCommand('device', { id, muted: !muted });
    } finally {
      working = false;
      // Wait for a fresh reading before another tap can use this device or state.
      awaitingReading = true;
    }
  }, '', () => working || awaitingReading || !input);
  toggle.classList.add('deck-mic-mute-toggle');
  if (options.title) toggle.append(h('span', 'deck-mic-mute-title', options.title));
  toggle.append(glyph, caption);
  box.classList.add('deck-mic-mute-only');
  heading.remove();
  box.append(toggle);
  setInput(null);
  return data => {
    if (working) return;
    awaitingReading = false;
    setInput(data.audio?.available ? microphoneInputs(data.audio.devices || [], options.device)[0] : null);
  };
}

function chooseAppOutput(box, row, outputs, widget) {
  const dialog = h('dialog', 'session-panel deck-app-output-picker');
  const heading = h('strong', null, row.item.name);
  dialog.setAttribute('aria-label', t('w.appOutput'));
  const close = button('', () => dialog.close(), t('w.appOutputClose'));
  close.replaceChildren(icon('x'));
  const choices = outputs.map(device => button(device.name, async () => {
    dialog.close();
    row.route.disabled = true;
    try {
      await deckCommand('route-application', { id: row.item.id, output: device.id, widget });
      toast(t('w.appRoutingRequested'));
    } catch (error) {
      toast(t('w.appRoutingFailed'), 'err');
    } finally {
      row.route.disabled = false;
    }
  }));
  dialog.append(h('div', 'session-panel-head', heading, close), h('div', 'deck-app-output-options', ...choices));
  dialog.addEventListener('close', () => dialog.remove(), { once: true });
  box.append(dialog);
  dialog.showModal();
}

function audioView(box, options, mode, widget) {
  const bigMic = mode === 'mic' && options.layout === 'big';
  const root = h('div', `deck-list ${options.layout === 'vertical' ? 'deck-vertical' : ''}${bigMic ? ' deck-mic-big-list' : ''}`);
  box.append(root);
  const rows = new Map();
  const routeEnabled = mode === 'apps' && options.routeOutput === true;
  let outputs = [];
  return data => {
    if (!data.audio?.available) { empty(root, data.audio?.error || tp('Audio is unavailable on this computer')); return; }
    let items = mode === 'apps' || mode === 'app' ? data.audio.sessions || [] : data.audio.devices || [];
    if (mode === 'mic') items = microphoneInputs(items, options.device);
    if (mode === 'output') items = items.filter(d => d.direction === 'output');
    if (mode !== 'mic' && options.device) items = items.filter(d => pickedDevice(d, options.device, data.audio.devices || []));
    else if (mode !== 'balance') items = items.filter(listed);
    // one app (text, as saved before) or several ticked in Settings (a list); none = all
    const wanted = [options.application].flat().filter(a => typeof a === 'string' && a).map(a => a.toLowerCase());
    if (wanted.length) items = items.filter(d => [d.name, d.processName].some(n => wanted.some(want => n?.toLowerCase().includes(want))));
    if (mode === 'balance') items = items.filter(d => d.direction === 'output' && d.channels >= 2 && (options.device || d.default));
    outputs = routeEnabled && data.canRouteApplications ? data.audio.devices.filter(d => d.direction === 'output') : [];
    if (!items.length) {
      empty(root, (onlyOnWindows(data) || missingOnMac(data, mode)) && WINDOWS_ONLY[mode] ? WINDOWS_ONLY[mode]()
        : mode === 'app' ? tp('Start the selected application and play audio') : tp('No matching audio devices'));
      return;
    }
    const nodes = items.map(item => {
      let row = rows.get(item.id);
      if (!row) {
        const el = h('div', bigMic ? 'deck-mic-big-content' : 'deck-channel');
        const name = bigMic ? null : h('div', 'deck-channel-name', item.name);
        const signal = meter(item.peak, options.meterStyle === 'vertical');
        if (options.meterStyle === 'vertical') el.classList.add('deck-vmeter');
        if (options.meterStyle === 'vertical' && mode === 'meter') el.classList.add('deck-vmeter-alone');
        const kind = mode === 'app' || mode === 'apps' ? 'session' : 'device';
        signal.dataset.level = (kind === 'session' ? 's:' : 'd:') + item.id; // the id /controls/levels answers with
        const controls = slider(tpv('{name} volume', { name: item.name }), value => deckCommand(kind, { id: item.id, value }));
        const mute = button('', () => deckCommand(kind, { id: item.id, muted: !row.item.muted }), 'Mute ' + item.name);
        mute.classList.add(bigMic ? 'deck-mic-big-mute' : 'deck-mute');
        const balance = [];
        let route = null;
        if (bigMic) {
          controls.input.classList.add('deck-mic-big-slider');
          const fader = h('div', 'deck-mic-big-fader', controls.input, controls.number);
          el.append(h('div', 'deck-mic-big-controls', fader, mute), signal);
        } else {
          if (routeEnabled) {
            route = button('', () => chooseAppOutput(box, row, outputs.filter(listed), widget));
            route.classList.add('deck-app-output');
            route.setAttribute('aria-haspopup', 'dialog');
            el.append(h('div', 'deck-app-output-head', name, route));
          } else el.append(name);
          el.append(signal);
        }
        if (mode === 'balance') {
          const left = slider(tp('Left channel'), value => deckCommand('device', { id: item.id, op: 'left', value }));
          const right = slider(tp('Right channel'), value => deckCommand('device', { id: item.id, op: 'right', value }));
          left.set(item.volume); right.set(item.volume);
          balance.push(left, right);
          el.append(h('label', '', 'L', left.input, left.number), h('label', '', 'R', right.input, right.number));
        } else if (!bigMic && mode !== 'meter') el.append(controls.input, h('div', 'deck-channel-foot', controls.number, mute));
        row = { el, name, signal, controls, mute, item, balance, route }; rows.set(item.id, row);
      }
      row.item = item; if (row.name) row.name.textContent = item.name;
      if (row.route) {
        row.route.hidden = !outputs.some(listed) || item.pid <= 0;
        const observed = (item.outputDeviceIds || [item.deviceId]).map(id =>
          outputs.find(device => device.id === id)?.name || t('w.appOutputUnknown'));
        row.route.textContent = [...new Set(observed)].join(', ');
        row.route.setAttribute('aria-label', t('w.appOutput') + ': ' + item.name);
        row.route.title = row.route.textContent;
      }
      row.controls.set(item.volume);
      const muteAction = item.muted ? t('w.unmute') : t('w.mute');
      row.mute.replaceChildren(icon(item.muted ? 'volume-x' : 'volume-2'));
      row.mute.title = muteAction;
      row.mute.setAttribute('aria-label', muteAction + ' ' + item.name);
      // a device whose volume the computer can't set says so instead of a dead slider at 100, on every platform: a
      // monitor's speakers, or a microphone with only a mute (hasVolume false), which keeps its mute button
      const noVolume = item.canControl === false || item.hasVolume === false;
      row.controls.input.disabled = noVolume; row.mute.disabled = item.canControl === false;
      if (noVolume) row.controls.number.textContent = t('w.unavailable');
      row.balance.forEach((slider, channel) => { const value = item.channelVolumes?.[channel]; slider.input.disabled = value == null; slider.set(value || 0); if (value == null) slider.number.textContent = 'n/a'; });
      row.mute.setAttribute('aria-pressed', String(item.muted));
      row.el.classList.toggle('deck-muted', item.muted); showLevel(row.signal, item.peak);
      return row.el;
    });
    reconcile(root, nodes);
    for (const key of rows.keys()) if (!items.some(item => item.id === key)) rows.delete(key);
  };
}

// Keep the original text-only button until a picture loads. Neither a missing file nor an unknown
// icon should cost the user the device label or leave a broken image in the chooser.
function outputIcon(button, value) {
  if (typeof value !== 'string' || !value) return;
  const show = picture => {
    button.classList.add('deck-output-icon');
    button.replaceChildren(picture, h('span', '', button.textContent));
    button.closest('.deck-chooser')?.classList.add('deck-has-icons'); // a class, as :has() would check every button at each change of the page
  };
  if (/^[a-f0-9]{64}$/.test(value)) {
    loadPanelPicture(button, API + '/shortcuts/icon?output=true&id=' + value, img => {
      img.alt = '';
      show(img);
    });
  } else {
    const name = emojiIcon(value);
    if (typeof name === 'string') show(icon(name));
  }
}

function chooser(box, options, which) {
  const layout = ['horizontal', 'grid', 'vertical'].includes(options.layout) ? options.layout : 'vertical';
  const list = h('div', `deck-list deck-chooser deck-chooser-${layout}`); box.append(list);
  const labels = new Map();
  for (const line of String(options.labels || '').split(/\r?\n/)) {
    const spacedSeparator = line.lastIndexOf(' = ');
    const separator = spacedSeparator >= 0 ? spacedSeparator + 1 : line.indexOf('=');
    if (separator < 0) continue;
    const name = line.slice(0, separator).trim(), label = line.slice(separator + 1).trim();
    if (name && label) labels.set(name, label);
  }
  let signature = '', selection;
  return data => {
    // the system output is listed on every system, but only a full audio backend can switch the default device
    if ((which === 'input' || which === 'output') && onlyOnWindows(data)) {
      if (signature !== 'windows-only') { signature = 'windows-only'; empty(list, tp('Switching audio devices is only on Windows for now')); }
      return;
    }
    if ((which === 'input' || which === 'output') && audioUnavailable(data)) {
      const text = data.audio.error || tp('Audio is unavailable on this computer');
      if (signature !== 'unavailable:' + text) { signature = 'unavailable:' + text; empty(list, text); }
      return;
    }
    let items = which === 'media' ? data.media || [] : which === 'plans' ? data.powerPlans || [] : (data.audio?.devices || []).filter(d => d.direction === which);
    // Devices to show: the picked endpoint ids narrow the device list; empty or absent shows every device of its
    // direction. A picked device that is not connected now is skipped, and when none of them is, the widget says so.
    const want = (which === 'input' || which === 'output') && Array.isArray(options.devices) ? options.devices.filter(id => typeof id === 'string' && id) : [];
    const role = options.role || 'all';
    const roleIndex = {console:0,media:1,communications:2}[role];
    const chosen = which === 'media' ? selectedPlayer(data, options)?.id : roleIndex != null && ['input','output'].includes(which)
      ? data.audio?.defaults?.[which+':'+roleIndex] : items.find(d => d.default || d.state === 'Active')?.id;
    // filtered after the default is found, so a hidden default device is not replaced by a shown one
    items = items.filter(d => want.length ? want.includes(d.id) : listed(d));
    // Switching the default only changes the pressed state. Keep loaded pictures and focus in place.
    const icons = which === 'output' ? options.outputIcons : null;
    const key = JSON.stringify([items.map(i => [i.id, i.name]), layout, [...labels], want, icons]);
    const mark = (button, selected) => {
      button.classList.toggle('selected', selected);
      button.setAttribute('aria-pressed', String(selected));
    };
    if (key === signature) {
      if (chosen !== selection) items.forEach((item, i) => mark(list.children[i], item.id === chosen));
      selection = chosen;
      return;
    }
    signature = key;
    selection = chosen;
    if (!items.length && want.length) { empty(list, tp('None of the picked devices is connected')); return; }
    if (!items.length) { empty(list, which === 'media' ? tp('Start a media player on the computer') : tp('No compatible devices found')); return; }
    list.replaceChildren(...items.map(item => {
      const b = button(labels.get(item.name) || item.name, async () => {
        if (which === 'media') store.set('control-player', item.id);
        else await deckCommand(which === 'plans' ? 'power-plan' : 'default', { id: item.id, op:role });
      }, item.name);
      b.title = item.name;
      if (icons) outputIcon(b, icons[item.id]);
      mark(b, item.id === chosen);
      return b;
    }));
    list.classList.toggle('deck-has-icons', !!list.querySelector('.deck-output-icon'));
  };
}

// Both device choosers on one card (#1037): same rows, labels, picked-device lists and default switching as the
// separate Output/Microphone selection widgets, one section per direction.
function audioDevicesView(box, options) {
  const sections = {};
  for (const [which, heading] of [['output', tp('Output selection')], ['input', tp('Microphone selection')]]) {
    const section = h('div', 'deck-section');
    section.append(h('div', 'w-title', heading));
    box.append(section);
    sections[which] = chooser(section, { ...options, devices: which === 'output' ? options.outputDevices : options.inputDevices }, which);
  }
  return (data) => { sections.output(data); sections.input(data); };
}

const holdLabel = (power) => (power === 'sleep' ? tp('Hold: sleep') : power === 'hibernate' ? tp('Hold: hibernate')
  : power === 'restart' ? tp('Hold: restart') : power === 'shutdown' ? tp('Hold: shutdown') : tp('Hold to talk'));
// How long an emergency button must be held before it acts, when "Hold to activate" is on (#2686).
const EMERGENCY_HOLD_MS = 600;
/**
 * A press that lasts, by finger, mouse or keyboard: Power controls, Push to talk and the emergency buttons share it.
 * `start` runs when it begins and `stop` when it ends for whatever reason: letting go, a press taken over by a scroll,
 * the button or the window losing focus, a hidden page, or the button leaving the screen. Only the finger or key
 * that began it ends it by letting go. `release` ends it from code, `destroy` also stops listening.
 */
function watchPress(b, start, stop) {
  let down = false, pointer = null, key = null;
  const release = () => { if (!down) return; down = false; pointer = key = null; b.classList.remove('held'); stop(); };
  const begin = event => {
    if (down || b.disabled || event.button > 0) return;
    event.preventDefault(); down = true; pointer = event.pointerId ?? null; key = event.key ?? null; b.classList.add('held');
    if (pointer != null) try { b.setPointerCapture(pointer); } catch (_) {}
    start();
  };
  const lift = event => { if (event.pointerId === pointer) release(); };
  b.onpointerdown = begin; b.onpointerup = lift; b.onpointercancel = lift; b.onlostpointercapture = lift;
  b.onkeydown = e => { if (!e.repeat && (e.key === ' ' || e.key === 'Enter')) begin(e); };
  b.onkeyup = e => { if (e.key === key) release(); };
  b.onblur = release;
  b.addEventListener('contextmenu', e => e.preventDefault()); // Android's WebView opens a menu on a long press
  const visibility = () => { if (document.hidden) release(); };
  const observer = typeof IntersectionObserver === 'function' ? new IntersectionObserver(entries => { if (entries.some(entry => !entry.isIntersecting)) release(); }) : null;
  observer?.observe(b);
  window.addEventListener('blur', release); document.addEventListener('visibilitychange', visibility);
  return {
    release,
    destroy() { release(); observer?.disconnect(); window.removeEventListener('blur', release); document.removeEventListener('visibilitychange', visibility); },
  };
}
/** A button that acts only after EMERGENCY_HOLD_MS, with a caption that says so (#2686). */
function heldButton(box, label, action) {
  const b = h('button', 'deck-hold', label); b.type = 'button';
  let timer = 0;
  const press = watchPress(b, () => {
    timer = setTimeout(async () => {
      press.release(); haptic(); b.disabled = true;
      try { await action(); } catch (e) { fail(e); } finally { b.disabled = false; }
    }, EMERGENCY_HOLD_MS);
  }, () => clearTimeout(timer));
  box.append(b, h('div', 'deck-caption', tp('Hold to activate')));
  return press;
}
function hold(box, options, power = null) {
  const b = h('button', 'deck-hold', holdLabel(power)); b.type = 'button';
  b.disabled = true;
  const status = h('div', 'deck-caption', power ? tp('Hold for 2 seconds') : tp('Release to restore the microphone')); box.append(b, status);
  let held = false, lease = null, timer = 0, renewal = 0, device = null, turn = 0;
  const giveBack = async old => {
    if (old && !power) try { await deckCommand('ptt', { op: 'end', lease: old }); } catch (_) { /* the server lease expires independently */ }
  };
  const stop = () => {
    held = false; clearTimeout(timer); clearInterval(renewal);
    const old = lease; lease = null; giveBack(old);
  };
  const start = async () => {
    held = true; const mine = ++turn;
    try {
      const result = await deckCommand(power ? 'power-arm' : 'ptt', { id: power || device, op: 'begin' });
      // let go meanwhile, or pressed again: this answer belongs to a press that is over
      if (!held || mine !== turn) { giveBack(result.lease); return; }
      lease = result.lease;
      if (power) timer = setTimeout(async () => {
        try { await deckCommand('power', { id: power, lease }); status.textContent = tp('Power action scheduled'); } catch (e) { fail(e); }
        press.release();
      }, 1700);
      else renewal = setInterval(() => deckCommand('ptt', { op: 'renew', lease }).catch(() => { if (mine === turn) press.release(); }), 1000);
    } catch (e) { fail(e); if (mine === turn) press.release(); }
  };
  const press = watchPress(b, start, stop);
  return {
    render(data) {
      device = options.device || data.audio?.devices?.find(d => d.direction === 'input' && d.default)?.id;
      b.disabled = power ? !data.allowPower : !device;
      if (b.disabled) status.textContent = power ? tp('Enable power controls in desktop settings')
        : audioUnavailable(data) ? data.audio.error || tp('Audio is unavailable on this computer')
        : onlyOnWindows(data) ? tp('Microphone control is only on Windows for now') : tp('No microphone is available');
    },
    destroy: press.destroy,
  };
}

// Keep the ordinary title and controls in place until the selected session's image loads.
function remoteArtwork(box, title, source) {
  const row = h('div', 'deck-cover-row'), text = h('div', 'deck-cover-text');
  let key = '', image = null, retryAt = 0, delay = 5000;
  const reset = () => {
    if (image) { image.onload = image.onerror = null; image.removeAttribute('src'); image.remove(); }
    if (row.parentNode) row.replaceWith(title, source);
    image = null;
    retryAt = 0;
    delay = 5000;
  };
  const draw = player => {
    const id = player?.artworkId;
    const next = typeof id === 'string' && /^[a-f0-9]{32}$/.test(id) &&
      box.clientWidth >= 180 && box.clientHeight >= 150 ? id : '';
    if (next !== key) { reset(); key = next; }
    if (!key || image || performance.now() < retryAt) return;
    const img = image = new Image();
    img.alt = '';
    img.hidden = true;
    img.onload = () => {
      if (image !== img) return;
      img.onload = img.onerror = null;
      img.hidden = false;
      title.before(row);
      text.replaceChildren(title, source);
      row.replaceChildren(img, text);
    };
    img.onerror = () => {
      if (image !== img) return;
      img.remove();
      image = null;
      retryAt = performance.now() + delay;
      delay = Math.min(delay * 2, 60000);
    };
    img.src = API + '/art?remote=' + key;
    box.append(img);
  };
  draw.stop = reset;
  return draw;
}

function inlineMediaSources(heading, choose) {
  const list = h('div', 'deck-inline-sources');
  list.setAttribute('role', 'group');
  list.setAttribute('aria-label', tp('Media sources'));
  const header = h('div', 'deck-media-header', list);
  const buttons = new Map();
  return (media, current) => {
    const players = new Map();
    for (const player of media) if (!players.has(player.id)) players.set(player.id, player);
    if (players.size < 2) {
      if (header.parentNode) header.replaceWith(heading);
      list.replaceChildren();
      buttons.clear();
      return;
    }
    if (!header.parentNode) {
      heading.replaceWith(header);
      header.prepend(heading);
    }
    for (const id of buttons.keys()) if (!players.has(id)) buttons.delete(id);
    reconcile(list, [...players.values()].map(player => {
      const name = player.name || player.id;
      let entry = buttons.get(player.id);
      if (!entry || entry.name !== name) {
        const badge = Array.from(name)[0]?.toUpperCase() || '?';
        const element = button(badge, () => choose(player.id), name);
        element.title = name;
        entry = { element, name, badge };
        buttons.set(player.id, entry);
      }
      const id = typeof player.iconId === 'string' && /^[a-f0-9]{16}$/.test(player.iconId) ? player.iconId : null;
      if (entry.iconId !== id) {
        entry.iconId = id;
        entry.element.textContent = entry.badge;
        entry.retryAt = 0;
        entry.attempts = 0;
      }
      // Keep the same button (and its focus) while the image loads. Retry a slow conversion
      // once after the agent's negative cache expires, without a timer on a discarded widget.
      if (id && entry.attempts < 2 && performance.now() >= entry.retryAt) {
        entry.attempts++;
        entry.retryAt = Infinity;
        const img = new Image();
        entry.image = img;
        img.alt = '';
        img.onload = () => {
          if (entry.image === img && entry.iconId === id) entry.element.replaceChildren(img);
        };
        img.onerror = () => {
          if (entry.image === img) entry.retryAt = performance.now() + 15000;
        };
        img.src = API + '/apps/icon?id=' + id + '&v=2&media=true';
      }
      entry.element.setAttribute('aria-pressed', String(player.id === current?.id));
      return entry.element;
    }));
  };
}

function remoteProgress(box, controls, call) {
  const row = h('div', 'deck-progress');
  box.insertBefore(row, controls);
  let seek, key;
  return player => {
    const duration = player?.duration;
    const visible = Number.isFinite(duration) && duration > 0;
    row.hidden = !visible;
    box.classList.toggle('with-progress', visible);
    // A drag started on another track must never seek the newly selected player.
    // Linux and macOS use the same id ("current") for different applications.
    const next = visible && JSON.stringify([player.id, player.name, player.title, duration, player.canSeek]);
    if (next !== key) {
      key = next;
      row.replaceChildren();
      if (!visible) return;
      seek = slider(tp('Playback position'), value => {
        if (input.isConnected && key === next && player.canSeek === true) return call('seek', value);
      }, duration, true);
      const { input, number } = seek;
      input.disabled = player.canSeek !== true;
      // The shared slider works in milliseconds. Move five seconds per arrow key instead.
      input.addEventListener('keydown', event => {
        if (input.disabled || !['ArrowLeft', 'ArrowRight', 'ArrowDown', 'ArrowUp'].includes(event.key)) return;
        event.preventDefault();
        const delta = event.key === 'ArrowRight' || event.key === 'ArrowUp' ? 5000 : -5000;
        input.value = String(+input.value + delta);
        input.dispatchEvent(new Event('input'));
        input.dispatchEvent(new Event('change'));
      });
      input.addEventListener('input', () => updateTime(input, number));
      row.append(input, number);
    }
    if (!visible) return;
    seek.set(player.position || 0);
    updateTime(seek.input, seek.number);
  };
  function updateTime(input, number) {
    const text = fmtTime(+input.value) + ' / ' + fmtTime(+input.max);
    number.textContent = text;
    input.setAttribute('aria-valuetext', text);
  }
}

function mediaView(box, options, mode, heading) {
  let latest = null;
  const renderSources = mode === 'remote' && options.showSources === true && !options.player
    ? inlineMediaSources(heading, id => {
      store.set('control-player', id);
      render(latest);
    }) : null;
  const title = h('div', 'deck-track'), source = h('div', 'deck-caption'); box.append(title, source);
  const showTitle = wholeTitle(title, box);
  const artwork = mode === 'remote' && options.showArtwork === true ? remoteArtwork(box, title, source) : null;
  let current = null;
  const call = (op, value) => current ? deckCommand('media', { id: current.id, op, value }) : Promise.reject(new Error(t('w.noMediaSelected')));
  const controls = h('div', 'deck-toolbar'); box.append(controls);
  let seek = null, shuffle = null, repeat = null, playPause = null;
  const progress = mode === 'remote' && options.showProgress === true ? remoteProgress(box, controls, call) : null;
  if (mode === 'seek') {
    // Playback keeps advancing after a seek. Only an active drag should hold the thumb in place.
    seek = slider(tp('Playback position'), value => call('seek', value), 100, true);
    box.append(seek.input, seek.number);
  } else if (mode === 'modes') {
    shuffle = button(tp('Shuffle'), () => call('shuffle', current.shuffle ? 0 : 1));
    repeat = button(tp('Repeat'), () => call('repeat', current.repeat === 'None' ? 1 : current.repeat === 'Track' ? 2 : 0));
    controls.append(shuffle, repeat);
  } else {
    playPause = button(icon('play'), () => call('playpause'), tp('Play or pause'));
    controls.append(button(icon('skip-back'), () => call('prev'), tp('Previous track')), playPause,
      button(icon('skip-forward'), () => call('next'), tp('Next track')));
  }
  const render = data => {
    latest = data;
    current = selectedPlayer(data, options);
    renderSources?.(data.media || [], current);
    progress?.(current);
    if (playPause && playPause.dataset.playing !== String(!!current?.playing)) {
      playPause.dataset.playing = String(!!current?.playing);
      playPause.replaceChildren(icon(current?.playing ? 'pause' : 'play'));
    }
    artwork?.(current);
    showTitle(current?.title || t('w.noMediaSelected')); source.textContent = current?.name || tp('Choose a source in Media sources');
    controls.querySelectorAll('button').forEach(b => b.disabled = !current);
    if (seek) { seek.input.max = Math.max(1, current?.duration || 1); seek.set(current?.position || 0); seek.number.textContent = `${Math.floor((current?.position || 0) / 1000)} / ${Math.floor((current?.duration || 0) / 1000)} s`; seek.input.disabled = !current?.canSeek; }
    if (shuffle) { shuffle.disabled = !current?.canShuffle; shuffle.setAttribute('aria-pressed', String(!!current?.shuffle)); }
    if (repeat) { repeat.disabled = !current?.canRepeat; repeat.textContent = tp('Repeat: ') + tp(current?.repeat || 'None'); }
  };
  render.stop = () => { artwork?.stop(); showTitle.stop(); };
  return render;
}

const groups = {
  'app-dock': ['app', 'shortcut'], hotkeys: ['keys'], 'macro-pad': ['macro', 'streamerbot'], 'window-layouts': ['window-layout'],
  'project-launcher': ['project', 'app'], snippets: ['snippet', 'text'], presentation: ['presentation'],
  'display-profiles': ['display-profile'], 'focus-profile': ['focus', 'macro'],
  'meeting-controls': ['meeting'], 'discord-controls': ['discord'], 'meeting-profile': ['meeting', 'macro'],
  'task-runner': ['task'], 'dev-servers': ['server'], services: ['service'], 'workflow-runner': ['workflow'], 'script-pad': ['task', 'shortcut', 'streamerbot'],
  soundboard: ['sound'], radio: ['radio'], playlists: ['playlist'], 'plex-playlists': ['plex-playlist'], 'audio-routing': ['audio-route'],
  'external-mixer': ['mixer', 'mixer-mute'], 'midi-pad': ['midi'], 'osc-pad': ['osc'],
};
function actionsView(box, options, type) {
  const grid = h('div', 'deck-actions'); box.append(grid); let signature = '';
  return data => {
    const permitted = groups[type] || [];
    let items = [...(data.actions || []), ...(data.shortcuts || []).map(s => ({ ...s, id: 'shortcut:' + s.id }))]
      .filter(item => permitted.includes(item.kind));
    if(type === 'focus-profile' || type === 'meeting-profile') items.push(...(data.profiles || []));
    if (options.ids?.length) items = items.filter(item => options.ids.includes(item.id));
    const key = JSON.stringify(items); if (key === signature) return; signature = key;
    if (!items.length) { empty(grid, 'Assign controls in the computer’s Control Deck settings'); return; }
    grid.replaceChildren(...items.map(item => {
      const label = h('span', '', item.name), state = h('small', '', tp(item.state || 'Ready'));
      const b = button('', async () => { await deckCommand(item.kind === 'profile' ? 'profile' : 'action', { id: item.id, op: item.kind === 'radio' ? 'toggle' : (type === 'app-dock' ? 'focus' : '') }); signature = ''; });
      b.disabled = item.available === false;
      b.append(label, state);
      if (type === 'soundboard') return h('div', 'deck-task', b, button(tp('Stop'), () => deckCommand('sound-stop', { id: item.id }), tp('Stop') + ' ' + item.name));
      return b;
    }));
  };
}

// Development servers: each server shows its state and only the action that state allows, Start or Stop. The agent
// reports "Not started", "Starting", "Running", "Completed", "Failed (n)", "Stopped", "Timed out" or "Failed to start";
// a server that ended by itself reads as stopped with its exit code. Cards stay the default, as the grid the widget
// drew before: the whole card is the switch, and it can take the running and stopped colours set in the widget's
// options. The list layout gives each server a row with its own Start or Stop button. The option is `layout`, as on
// the other list widgets, and a widget saved without it keeps the cards.
const DEV_RUNNING = new Set(['Starting', 'Running', 'Stopping']);
function devServerStatus(state) {
  if (state === 'Running') return ['on', tp('Running')];
  if (state === 'Starting') return ['busy', tp('Starting')];
  if (state === 'Stopping') return ['busy', tp('Stopping')];
  if (state === 'Stopped') return ['off', tp('Stopped')];
  if (state === 'Completed') return ['off', tpv('Stopped (Exit code {code})', { code: 0 })];
  const failed = /^Failed \((-?\d+)\)$/.exec(state || '');
  if (failed) return ['err', tpv('Stopped (Exit code {code})', { code: failed[1] })];
  if (state === 'Timed out') return ['err', tp('Stopped (Timed out)')];
  if (state === 'Failed to start') return ['err', tp('Failed to start')];
  return ['off', !state || state === 'Not started' ? tp('Not started') : tp(state)];
}

// A chosen card colour as the tint, the border and the dot's ring. Worked out here rather than with CSS color-mix(),
// which WebViews before Chromium 111 drop (83 to 86 is where many phones are stuck).
function devCardColours(box, prefix, hex) {
  const m = /^#([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})$/i.exec(hex || '');
  if (!m) return;
  const rgb = m.slice(1).map(x => parseInt(x, 16)).join(',');
  box.style.setProperty(prefix, hex);
  for (const [part, alpha] of [['bg', .22], ['line', .65], ['ring', .3]]) box.style.setProperty(`${prefix}-${part}`, `rgba(${rgb},${alpha})`);
}

let devServersSeen = 0;
function devServersView(box, options) {
  const cards = options.layout !== 'list';
  const uid = 'dev-servers-' + (++devServersSeen);
  box.classList.add('dev-servers', cards ? 'dev-cards' : 'dev-rows');
  if (cards && options.customColors === true) {
    box.classList.add('dev-custom');
    devCardColours(box, '--dev-on', options.runningColor);
    devCardColours(box, '--dev-off', options.stoppedColor);
  }
  const root = h('div', cards ? 'deck-actions' : 'deck-list'); box.append(root);
  // A stop is asked for at once, but the agent reports the server running until its process tree is gone.
  const stopping = new Map();
  // Each poll that changes something redraws the controls. Focus that was on a server's control (a keyboard or a screen
  // reader user who just pressed it, or is resting on it) moves to its new control, so it is not dropped onto the page,
  // and the new control's name, with the new state, is read out.
  let signature = '', refocus = null;
  const render = data => {
    const now = Date.now();
    let items = (data.actions || []).filter(item => item.kind === 'server');
    if (options.ids?.length) items = items.filter(item => options.ids.includes(item.id));
    items = items.map(item => {
      const until = stopping.get(item.id);
      if (until && (now > until || !DEV_RUNNING.has(item.state))) stopping.delete(item.id);
      return stopping.has(item.id) ? { ...item, state: 'Stopping' } : item;
    });
    const key = JSON.stringify(items); if (key === signature) return; signature = key;
    if (!items.length) { empty(root, 'Assign controls in the computer’s Control Deck settings'); return; }
    const focused = root.contains(document.activeElement) ? document.activeElement.closest('[data-dev-server]') : null;
    const target = focused ? focused.dataset.devServer : refocus;
    let next = null;
    root.replaceChildren(...items.map((item, index) => {
      const running = DEV_RUNNING.has(item.state);
      const [tone, text] = devServerStatus(item.state);
      const verb = running ? tp('Stop') : tp('Start');
      const status = h('small', 'dev-state', text);
      status.id = `${uid}-${index}`;
      // Stopping stays focusable (aria-disabled), so focus is not lost while the agent ends the process tree
      const stoppingNow = item.state === 'Stopping';
      const locked = () => item.available === false;
      let el = null, control = null;
      const toggle = async () => {
        if (stoppingNow) return;
        if (root.contains(document.activeElement)) refocus = item.id;
        if (running) stopping.set(item.id, Date.now() + 10000);
        else { status.textContent = tp('Starting'); el.classList.replace('dev-' + tone, 'dev-busy'); }
        try { await deckCommand('action', { id: item.id, op: running ? 'stop' : '' }); }
        catch (e) { stopping.delete(item.id); throw e; }
        finally { signature = ''; deckState(true).then(render).catch(() => {}); }
      };
      const head = [h('i', 'dev-dot'), h('span', 'dev-name', item.name)];
      if (cards) {
        el = control = button('', toggle, `${item.name} · ${text} · ${verb}`, locked);
        el.classList.add('dev-card', 'dev-' + tone);
        el.classList.toggle('is-on', running);
        el.append(h('span', 'dev-head', ...head), status, h('span', 'dev-hint', icon(running ? 'square' : 'play'), verb));
      } else {
        control = button(icon(running ? 'square' : 'play'), toggle, verb + ' ' + item.name, locked);
        control.classList.add('dev-act', running ? 'is-stop' : 'is-start');
        control.title = verb;
        control.setAttribute('aria-describedby', status.id);
        el = h('div', 'dev-row dev-' + tone, head[0], h('div', 'dev-info', head[1], status), control);
      }
      control.dataset.devServer = item.id;
      control.disabled = locked();
      // a press does nothing then; not through button(), whose disabling while it waits would drop the focus
      if (stoppingNow) { control.setAttribute('aria-disabled', 'true'); control.onclick = null; }
      if (item.id === target) next = control;
      return el;
    }));
    if (next && !next.disabled) next.focus();
    refocus = null;
  };
  return render;
}

function radioInitials(label) {
  const parts = (label || 'FM').replace(/\([^)]*\)/g, '').trim().split(/[\s\-_.]+/).filter(Boolean);
  if (!parts.length) return 'FM';
  const chars = (s, n) => Array.from(s).slice(0, n).join('');
  return parts.length > 1 ? (chars(parts[0], 1) + chars(parts[1], 1)).toUpperCase() : chars(parts[0], 2).toUpperCase();
}

function radioView(box, options) {
  const isCarousel = options.view === 'carousel';
  box.classList.add('deck-radio-widget', isCarousel ? 'is-carousel' : 'is-grid');
  const wrap = h('div', isCarousel ? 'radio-carousel' : 'radio-grid-wrap');
  const track = h('div', isCarousel ? 'radio-carousel-track' : 'radio-grid');
  let prevBtn = null, nextBtn = null;

  const syncNav = () => {
    if (!isCarousel) return;
    const max = Math.max(0, track.scrollWidth - track.clientWidth);
    const canScroll = max > 6;
    wrap.classList.toggle('can-scroll', canScroll);
    if (prevBtn) prevBtn.disabled = !canScroll || track.scrollLeft <= 4;
    if (nextBtn) nextBtn.disabled = !canScroll || track.scrollLeft >= max - 4;
  };

  if (isCarousel) {
    const stepScroll = (dir) => {
      haptic();
      const step = Math.max(130, Math.round(track.clientWidth * 0.72));
      track.scrollBy({ left: dir * step, behavior: scrollBehavior() });
    };
    prevBtn = h('button', 'radio-nav radio-nav-prev', '‹');
    prevBtn.type = 'button';
    prevBtn.setAttribute('aria-label', tp('Previous stations'));
    prevBtn.onclick = (e) => { e.stopPropagation(); stepScroll(-1); };

    nextBtn = h('button', 'radio-nav radio-nav-next', '›');
    nextBtn.type = 'button';
    nextBtn.setAttribute('aria-label', tp('Next stations'));
    nextBtn.onclick = (e) => { e.stopPropagation(); stepScroll(1); };

    track.addEventListener('scroll', syncNav, { passive: true });

    let startX = 0, startY = 0;
    track.addEventListener('touchstart', (e) => {
      if (e.touches.length !== 1) return;
      startX = e.touches[0].clientX;
      startY = e.touches[0].clientY;
    }, { passive: true });
    track.addEventListener('touchmove', (e) => {
      if (e.touches.length !== 1) return;
      const dx = e.touches[0].clientX - startX;
      const dy = e.touches[0].clientY - startY;
      if (Math.abs(dx) <= Math.abs(dy)) return;
      const max = Math.max(0, track.scrollWidth - track.clientWidth);
      if (max <= 1 || (track.scrollLeft <= 0 && dx > 0) || (track.scrollLeft >= max - 1 && dx < 0)) {
        if (e.cancelable) e.preventDefault();
      }
    }, { passive: false });

    let dragDown = false, dragged = false, dragStartX = 0, dragScrollLeft = 0;
    track.addEventListener('pointerdown', (e) => {
      if (e.pointerType !== 'mouse' || e.button !== 0) return;
      dragDown = true; dragged = false;
      dragStartX = e.clientX; dragScrollLeft = track.scrollLeft;
    });
    track.addEventListener('pointermove', (e) => {
      if (!dragDown) return;
      const dx = e.clientX - dragStartX;
      if (Math.abs(dx) > 6) {
        dragged = true;
        track.classList.add('is-dragging');
      }
      if (dragged) track.scrollLeft = dragScrollLeft - dx;
    });
    const endDrag = () => {
      if (!dragDown) return;
      dragDown = false;
      track.classList.remove('is-dragging');
      if (dragged) setTimeout(() => { dragged = false; }, 0);
    };
    track.addEventListener('pointerup', endDrag);
    track.addEventListener('pointercancel', endDrag);
    track.addEventListener('pointerleave', endDrag);
    track.addEventListener('click', (e) => {
      if (dragged) { e.preventDefault(); e.stopPropagation(); dragged = false; }
    }, true);
    track.addEventListener('wheel', (e) => {
      if (Math.abs(e.deltaY) > Math.abs(e.deltaX) && track.scrollWidth > track.clientWidth) {
        const max = Math.max(0, track.scrollWidth - track.clientWidth);
        const canLeft = e.deltaY < 0 && track.scrollLeft > 0;
        const canRight = e.deltaY > 0 && track.scrollLeft < max;
        if (canLeft || canRight) {
          e.preventDefault();
          track.scrollLeft += e.deltaY;
        }
      }
    }, { passive: false });

    wrap.append(prevBtn, track, nextBtn);
  } else {
    wrap.append(track);
  }
  box.append(wrap);

  const cards = new Map();
  let latestItems = [];
  let optimisticId = null;
  let optimisticUntil = 0;
  let lastScrolledPlayingId = '';
  let cmdSeq = 0;
  let commandBusy = false;

  const effectivePlayingId = () => {
    if (optimisticId !== null && performance.now() < optimisticUntil) return optimisticId;
    optimisticId = null;
    return latestItems.find(i => i.state === 'Playing')?.id || '';
  };

  const syncCardsState = (allowAutoScroll) => {
    const activeId = effectivePlayingId();
    for (const [id, entry] of cards.entries()) {
      const playing = id === activeId;
      const unavail = entry.item.available === false;
      const subState = unavail && entry.item.state ? entry.item.state : '';
      entry.el.classList.toggle('is-playing', playing);
      entry.el.setAttribute('aria-pressed', String(playing));
      entry.el.disabled = unavail;
      entry.el.title = subState || entry.item.name;
      entry.name.textContent = subState ? `${entry.item.name} · ${subState}` : entry.item.name;
      entry.fallback.textContent = radioInitials(entry.item.name);
      entry.el.setAttribute('aria-label', entry.item.name + (playing ? ' (Playing)' : subState ? ` (${subState})` : ''));
    }
    if (isCarousel && allowAutoScroll && activeId && activeId !== lastScrolledPlayingId) {
      const activeEntry = cards.get(activeId);
      if (activeEntry) {
        const firstMount = !lastScrolledPlayingId;
        lastScrolledPlayingId = activeId;
        requestAnimationFrame(() => {
          const target = Math.max(0, activeEntry.el.offsetLeft - (track.clientWidth - activeEntry.el.offsetWidth) / 2);
          track.scrollTo({ left: target, behavior: firstMount ? 'auto' : scrollBehavior() });
          syncNav();
        });
      }
    } else if (!activeId) {
      lastScrolledPlayingId = '';
    }
  };

  const filterItems = (actions) => {
    const list = (actions || []).filter(item => item.kind === 'radio');
    if (!options.ids?.length) return list;
    const byId = new Map(list.map(item => [item.id, item]));
    return options.ids.map(id => byId.get(id)).filter(Boolean);
  };

  return (data) => {
    const items = filterItems(data.actions);
    latestItems = items;
    if (!items.length) {
      cards.clear();
      empty(track, 'Assign radio streams in the computer’s Control Deck settings');
      syncNav();
      return;
    }
    const emptyEl = track.querySelector('.deck-empty');
    if (emptyEl) emptyEl.remove();

    const nodes = items.map(item => {
      let entry = cards.get(item.id);
      if (!entry) {
        const fallback = h('span', 'radio-fallback', radioInitials(item.name));
        const img = h('img', 'radio-logo');
        img.alt = '';
        img.loading = 'lazy';
        img.decoding = 'async';
        img.draggable = false;
        const eq = h('span', 'radio-eq', h('i'), h('i'), h('i'));
        eq.setAttribute('aria-hidden', 'true');
        const logoBox = h('div', 'radio-logo-box', fallback, img, eq);
        img.onload = () => logoBox.classList.add('has-logo');
        img.onerror = () => logoBox.classList.remove('has-logo');

        const name = h('span', 'radio-name', item.name);
        const el = h('button', 'radio-card');
        el.type = 'button';
        el.append(logoBox, name);

        entry = { el, img, name, fallback, logoBox, item, busy: false, logoKey: '' };
        el.onclick = async () => {
          if (commandBusy || entry.busy) return;
          haptic();
          const seq = ++cmdSeq;
          const wasPlaying = effectivePlayingId() === entry.item.id;
          optimisticId = wasPlaying ? '' : entry.item.id;
          optimisticUntil = performance.now() + 3000;
          lastScrolledPlayingId = optimisticId;
          syncCardsState(false);
          if (isCarousel && optimisticId) {
            const target = Math.max(0, el.offsetLeft - (track.clientWidth - el.offsetWidth) / 2);
            track.scrollTo({ left: target, behavior: scrollBehavior() });
          }
          commandBusy = true;
          entry.busy = true;
          try {
            await deckCommand('action', { id: entry.item.id, op: 'toggle' });
            const fresh = await deckState(true);
            if (seq !== cmdSeq) return;
            latestItems = filterItems(fresh.actions);
            for (const next of latestItems) { const c = cards.get(next.id); if (c) c.item = next; }
            optimisticId = null; optimisticUntil = 0;
            syncCardsState(false);
          } catch (e) {
            if (seq === cmdSeq) {
              optimisticId = null; optimisticUntil = 0;
              syncCardsState(false);
            }
            fail(e);
          } finally {
            commandBusy = false;
            entry.busy = false;
          }
        };
        cards.set(item.id, entry);
      } else {
        entry.item = item;
      }
      return entry.el;
    });

    reconcile(track, nodes);
    for (const [id, entry] of cards.entries()) {
      const rev = entry.item.rev || entry.item.name || '';
      const nextKey = `${id}:${rev}`;
      if (entry.logoKey !== nextKey) {
        entry.logoKey = nextKey;
        entry.logoBox.classList.remove('has-logo');
        entry.img.src = `${API}/controls/radio-logo?id=${encodeURIComponent(id)}&v=${encodeURIComponent(rev)}`;
      }
    }
    for (const id of [...cards.keys()]) {
      if (!items.some(i => i.id === id)) cards.delete(id);
    }
    syncCardsState(true);
    requestAnimationFrame(syncNav);
  };
}

function mixerView(box,options){
  const root=h('div','deck-list');box.append(root);const rows=new Map();
  return data=>{
    const items=(data.actions || []).filter(a=>['mixer','mixer-mute'].includes(a.kind)&&(!options.ids?.length || options.ids.includes(a.id)));
    if(!items.length){empty(root,'Configure Voicemeeter bindings in desktop settings');return;}
    reconcile(root,items.map(item=>{
      let row=rows.get(item.id);
      if(!row){
        const el=h('div','deck-channel'),label=h('div','deck-channel-name',item.name),state=h('div','deck-caption');
        el.append(label,state);row={el,label,state,item};
        if(item.kind==='mixer'){
          row.slider=slider(item.name+' gain',value=>deckCommand('action',{id:item.id,value}),12);row.slider.input.min=-60;
          el.append(row.slider.input,row.slider.number);
        }else {row.toggle=button(tp('Toggle'),()=>deckCommand('action',{id:item.id,value:Number(row.item.state)>0?0:1}));el.append(row.toggle);}
        rows.set(item.id,row);
      }
      row.item=item;row.label.textContent=item.name;row.state.textContent=item.available===false?item.state || t('w.notConnected'):'';
      if(row.slider){row.slider.input.disabled=item.available===false;row.slider.set(Number(item.state)||0);row.slider.number.textContent=item.available===false?'n/a':item.state+' dB';}
      if(row.toggle){row.toggle.disabled=item.available===false;row.toggle.textContent=Number(item.state)>0?t('w.disable'):t('w.enable');row.toggle.setAttribute('aria-pressed',String(Number(item.state)>0));}
      return row.el;
    }));
    for(const id of rows.keys())if(!items.some(i=>i.id===id))rows.delete(id);
  };
}

// The Listen widgets playing right now: while any plays, the page carries pb-listening (the Pet puts its headphones on)
const listeners = new Set();
const markListening = (owner, on) => {
  if (on) listeners.add(owner); else listeners.delete(owner);
  document.body.classList.toggle('pb-listening', listeners.size > 0);
};

// One shared player for every Listen widget, so every button shows and stops the same stream. By default it
// keeps the old guard: it stops when the widget that started it leaves the screen (or the panel is hidden), so
// the computer's sound never plays unnoticed. A widget with "Keep playing on other pages" (#1364) instead keeps
// playing across page switches — the agent only checks that the widget named at start is on an enabled page this
// phone shows, not which page is showing now — and a visible sign stays on the panel while it plays, also a stop.
// With "Start again by itself" (#2520) a stream that was playing and ended by itself (the network, the computer
// restarting, another default output) is asked for again: `again` holds what played until then. Only the user's stop, the
// guard above, a refusal by the computer or the option turned off ends that; a fresh panel never starts by itself.
const listenPlayer = { ctl: null, context: null, next: 0, views: new Set(), keep: false, check: 0, sign: null, ready: false, silence: false, again: null, retry: 0 };
// The Listen widgets on the pages now, by key: a rebuilt page brings the same widget back in a new box
const listenWidgets = new Map();
const listenShown = (key) => {
  const box = listenWidgets.get(key)?.box;
  if (!box) return false;
  const r = box.getBoundingClientRect();
  const stackItem = box.closest('.stack-item');   // a stack card rotated away is hidden in place, still in bounds
  return !(r.right <= 0 || r.left >= innerWidth || (stackItem && !stackItem.classList.contains('active')));
};
const listenWaits = () => !!listenPlayer.again && !listenPlayer.ready;
const paintListenViews = () => {
  for (const paint of listenPlayer.views) paint();
  if (!listenPlayer.sign) {
    listenPlayer.sign = h('button', 'pb-listen-sign');
    listenPlayer.sign.type = 'button';
    listenPlayer.sign.onclick = () => stopListenPlayer();
    document.body.appendChild(listenPlayer.sign);
  }
  const sign = listenPlayer.sign;
  sign.textContent = '🎧 ' + t(listenWaits() ? 'w.listeningWaits' : 'w.listeningOn');
  sign.setAttribute('aria-label', sign.textContent);
  sign.hidden = !(listenPlayer.again ? listenPlayer.again.keep : listenPlayer.ctl && listenPlayer.keep);
};
const endListenStream = () => {
  listenPlayer.ctl?.abort(); listenPlayer.ctl = null;
  listenPlayer.context?.close(); listenPlayer.context = null; listenPlayer.next = 0;
  clearInterval(listenPlayer.check); listenPlayer.check = 0; listenPlayer.keep = false;
  listenPlayer.ready = false; listenPlayer.silence = false;
  invalidatePhoneAudio();
  markListening(listenPlayer, false); paintListenViews();
};
const stopListenPlayer = () => {
  listenPlayer.again = null; clearInterval(listenPlayer.retry); listenPlayer.retry = 0;
  endListenStream();
};
// The stream ended without the user: wait for the next try, longer after each one that brought nothing
const RETRY_SEC = [1, 2, 5, 10, 30];
function listenAgainLater() {
  const again = listenPlayer.again;
  if (again.since && Date.now() - again.since > 10_000) again.tries = 0;
  again.since = 0;
  again.at = Date.now() + RETRY_SEC[Math.min(again.tries++, RETRY_SEC.length - 1)] * 1000;
  if (!listenPlayer.retry) listenPlayer.retry = setInterval(listenAgain, 500);
  paintListenViews();
}
function listenAgain() {
  const again = listenPlayer.again;
  if (listenPlayer.ctl || document.hidden) return;   // a hidden panel plays nothing; it goes on when it shows again
  const o = listenWidgets.get(again.key)?.o;   // the options as they are now: they may have changed while it waited
  if (again.keep !== (o?.keepPlaying === true)) { again.keep = !again.keep; paintListenViews(); }
  if (o?.autoResume !== true || (!again.keep && !listenShown(again.key))) { stopListenPlayer(); return; }
  if (!online) { again.at = 0; again.tries = 0; return; }   // the computer is away: try as soon as it is back
  again.silence = listenWidgets.get(again.key).silence();
  if (Date.now() >= again.at) startListenPlayer(again.key, again.keep, again.silence);
}
async function startListenPlayer(key, keep, silence = false) {
  if (PREVIEW || listenPlayer.ctl) return;   // the settings preview is another document: starting there would play a second, out-of-sync stream on the same device
  const Audio = window.AudioContext || window.webkitAudioContext;
  if (!Audio || !window.ReadableStream) { fail(new Error(tp('This WebView does not support live audio'))); return; }
  const linkAt = callLink;   // the way this output is opened on; a route change while it starts is caught up below
  const mine = newListenOutput();
  const own = new AbortController();
  listenPlayer.ctl = own; listenPlayer.context = mine; listenPlayer.ready = false; listenPlayer.silence = false;
  try {
    await mine.resume();
  } catch (e) {
    if (listenPlayer.ctl === own) { listenPlayer.ctl = null; listenPlayer.context = null; }
    mine.close();
    if (own.signal.aborted) return;
    if (listenPlayer.again) listenAgainLater(); else fail(e);
    return;
  }
  if (listenPlayer.ctl !== own || listenPlayer.context !== mine) { mine.close(); return; }   // stopped while starting
  listenPlayer.keep = !!keep;
  if (!listenPlayer.again) markListening(listenPlayer, true);   // a new try after an interruption: once it plays, below
  paintListenViews();
  // reopenListenOutput waits for check (startup finished): a reopen during resume() would close this output under the
  // code above, which would then take the swap for a stop. If the link moved meanwhile, reopen now instead (after the
  // same settling time as a route change: Android may still be moving its routes).
  if (callLink !== linkAt) { clearTimeout(routeTimer); routeTimer = setTimeout(reopenListenOutput, 500); }
  listenPlayer.check = setInterval(() => {
    if (document.hidden) { if (listenPlayer.again) { endListenStream(); listenAgainLater(); } else stopListenPlayer(); }
    else if (!keep && !listenShown(key)) stopListenPlayer();
  }, 250);
  try {
    // the agent listens only for a Listen widget this phone shows, named as pageId/widgetId
    const response = await fetch(API + '/controls/listen?widget=' + encodeURIComponent(key), { headers: PANEL_HEADERS, signal: own.signal });
    if (response.status === 403) listenPlayer.again = null;   // listening was turned off, or the widget is gone: not an interruption
    if (!response.ok || !response.body) throw new Error(tp('Listening is unavailable'));
    // a try of its own, and the option was turned off while it was asking
    if (listenPlayer.ctl === own && listenPlayer.again && listenWidgets.get(key)?.o?.autoResume !== true) { stopListenPlayer(); return; }
    if (listenPlayer.ctl === own) {
      listenPlayer.ready = true;
      if (listenWidgets.get(key)?.o?.autoResume === true)
        listenPlayer.again = { key, keep: !!keep, silence, tries: listenPlayer.again?.tries || 0, at: 0, since: Date.now() };
      listenPlayer.silence = !!silence;
      markListening(listenPlayer, true);
      invalidatePhoneAudio();
      paintListenViews();
    }
    const reader = response.body.getReader(), decoder = new TextDecoder(); let text = '';
    while (listenPlayer.ctl === own) {
      const chunk = await reader.read(); if (chunk.done) break;
      text += decoder.decode(chunk.value, { stream: true });
      if (text.length > 1e6) throw new Error(tp('Invalid audio stream'));
      let newline;
      while ((newline = text.indexOf('\n')) >= 0) {
        const packet = JSON.parse(text.slice(0, newline)); text = text.slice(newline + 1);
        if (!packet.data) continue;
        const out = listenPlayer.context;   // swapped by reopenListenOutput when the way to the earphones changes
        // half a second already waits to be played (the network held the packets back and then sent them all at once):
        // leave this one out. Starting over from now would play it on top of what is waiting.
        if (listenPlayer.next > out.currentTime + 0.5) continue;
        const raw = Uint8Array.from(atob(packet.data), c => c.charCodeAt(0)); const view = new DataView(raw.buffer);
        const bytes = packet.bits / 8, frames = raw.length / bytes / packet.channels;
        if (!Number.isInteger(frames) || ![16, 32].includes(packet.bits)) throw new Error(tp('Unsupported audio format'));
        const buffer = out.createBuffer(packet.channels, frames, packet.rate);
        for (let channel = 0; channel < packet.channels; channel++) {
          const samples = buffer.getChannelData(channel);
          for (let frame = 0; frame < frames; frame++) {
            const offset = (frame * packet.channels + channel) * bytes;
            samples[frame] = packet.encoding === 'IeeeFloat' ? view.getFloat32(offset, true)
              : packet.bits === 16 ? view.getInt16(offset, true) / 32768 : view.getInt32(offset, true) / 2147483648;
          }
        }
        const source = out.createBufferSource(); source.buffer = buffer; source.connect(out.destination);
        let next = listenPlayer.next;
        if (next < out.currentTime) next = out.currentTime + 0.06;
        source.start(next); listenPlayer.next = next + buffer.duration;
      }
    }
  } catch (e) { if (!own.signal.aborted && !listenPlayer.again) fail(e); }
  finally {
    if (listenPlayer.ctl === own) {
      if (listenPlayer.again) { endListenStream(); listenAgainLater(); } else stopListenPlayer();
    }
  }
}

export const isListening = () => !!listenPlayer.ctl && listenPlayer.ready;
export const isSilencingSpeakers = () => isListening() && listenPlayer.silence && D.state?.os === 'linux';

// The app says the Bluetooth headset's call link came up or went down (the phone mic with the headset's microphone):
// an audio output stays on the way it was opened on, so the stream goes on into a new one opened on the current way,
// half a second later, once Android has moved its routes. While the link is up the output asks for "playback"
// latency: a low-latency one gets the fast (MMAP) path, which cannot reach the call link and plays on the earpiece
// (silent on a phone without one, as a Boox Poke5); the "playback" one goes through the mixer, which follows it.
let callLink = false;
const newListenOutput = () => new (window.AudioContext || window.webkitAudioContext)(callLink ? { latencyHint: 'playback' } : undefined);
async function reopenListenOutput() {
  const own = listenPlayer.ctl, old = listenPlayer.context;
  if (!own || !old || !listenPlayer.check) return;   // not started yet: startListenPlayer catches up on the route itself
  const fresh = newListenOutput();
  try { await fresh.resume(); } catch (_) { fresh.close(); return; }
  if (listenPlayer.ctl !== own || listenPlayer.context !== old) { fresh.close(); return; }   // stopped meanwhile
  listenPlayer.context = fresh; listenPlayer.next = 0;
  old.close();
}
let routeTimer = 0;
addEventListener('pb-audio-route', (e) => {
  const up = e.detail?.callLink === true;
  // the app also repeats the current state (to a reloaded panel, every 10 s while the mic wants the link): only a
  // change moves the routes, and reopening on a repeat would put a gap in the sound each time
  if (up === callLink) return;
  callLink = up;
  clearTimeout(routeTimer); routeTimer = setTimeout(reopenListenOutput, 500);
});

// The Listen toggle button itself, for the pc-listen widget and for a media widget that carries its own (#1661):
// both drive the one shared player above. compact keeps only the headphone glyph (the words stay in the aria-label).
export function listenToggleButton(key, o, guardBox, compact = false, onState = null, { canSilence = false } = {}) {
  let allowed = false, lastState = '';   // the desktop permission from render(); toggle.disabled also flaps while a tap is handled
  const widget = { box: guardBox, o, silence: () => canSilence && o?.listen === true && o?.silenceSpeakers === true && D.state?.os === 'linux' };
  listenWidgets.set(key, widget);
  // not awaited: the stream loop runs until stopped, and button() keeps the button disabled while its handler runs
  const toggle = button(t('w.listen'), async () => {
    if (listenPlayer.ctl || listenPlayer.again) stopListenPlayer();
    else {
      startListenPlayer(key, o?.keepPlaying === true, widget.silence());
    }
  });
  const paint = () => {
    const on = !!(listenPlayer.ctl || listenPlayer.again);
    toggle.textContent = compact ? '🎧' : t(on ? 'w.stopListening' : 'w.listen');
    toggle.setAttribute('aria-label', t(on ? 'w.stopListening' : 'w.listen'));
    toggle.setAttribute('aria-pressed', String(on));
    toggle.classList.toggle('on', on);
    const state = `${on}:${listenPlayer.ready}:${listenPlayer.silence}`;
    if (lastState && state !== lastState) onState?.(on);
    lastState = state;
  };
  listenPlayer.views.add(paint);
  toggle.disabled = true;
  paint();
  return {
    toggle,
    render(data) {
      allowed = !!data.allowListening;
      toggle.disabled = PREVIEW || !allowed;   // inert in the layout/appearance preview, like stepPage
      paint();
    },
    destroy() { listenPlayer.views.delete(paint); if (listenWidgets.get(key) === widget) listenWidgets.delete(key); },
    get allowed() { return allowed; },
  };
}

function listening(box, key, o, heading) {
  const body = h('div', 'listen-body', heading);
  box.append(body);
  const state = h('div', 'deck-caption', t('w.listeningOff'));
  const parts = listenToggleButton(key, o, box);
  const readVolume = () => !PREVIEW && parts.allowed && isListening() ? phoneAudio() : null;
  const volume = slider(tp('Volume'), value => {
    if (!readVolume()?.canControl || !phoneVolume(value)) return;
    paintCaption();
  }, 100, true);
  const row = h('label', 'listen-volume', icon('volume-2'), volume.input, volume.number);
  row.hidden = true;
  const paintCaption = () => {
    if (listenWaits()) state.textContent = t('w.listeningWaits');
    else if (listenPlayer.ctl) state.textContent = t('w.listeningOn');
    else if (parts.allowed) state.textContent = t('w.listeningOff');
    const audio = readVolume();
    row.hidden = !(audio?.canControl && Number.isFinite(audio.volume));
    if (!row.hidden) volume.set(audio.volume);
    // Use the volume row in place of the status text so a two-row widget still fits.
    state.hidden = !row.hidden;
  };
  listenPlayer.views.add(paintCaption);
  body.append(parts.toggle, state, row);
  return {
    render(data) {
      parts.render(data);
      paintCaption();
      if (!parts.allowed) state.textContent = tp('Enable listening in desktop settings');
    },
    destroy() { parts.destroy(); listenPlayer.views.delete(paintCaption); },
  };
}

// Equalizer: one fader per band (31 Hz to 16 kHz) of the ten-band equalizer the agent runs on this computer's sound
// server (Linux, PipeWire). Faders move in half-dB steps and send once the finger lifts; the agent keeps the curve.
function equalizerView(box, options) {
  const root = h('div', 'deck-eq');
  const bands = h('div', 'deck-eq-bands');
  const caption = h('div', 'deck-caption');
  let enabled = false;
  // like the other widgets that control the computer, the phone may only change it when the widget's option allows it
  const allowed = options?.control === true;
  // a widget that may not control the equalizer can turn it off, but then cannot turn it back on
  const power = button('', () => deckCommand('equalizer', { op: enabled ? 'off' : 'on' }), undefined, () => !enabled && !allowed);
  const reset = button(tp('Reset'), () => deckCommand('equalizer', { op: 'reset' }));
  // turning it off always works, so a widget that may not control it can still turn it off
  reset.disabled = !allowed;
  const head = h('div', 'deck-eq-head', caption, power, reset);
  root.append(head, bands);
  box.append(root);
  const text = half => (half > 0 ? '+' : '') + (half / 2).toFixed(1).replace('.0', '');
  const hz = f => f >= 1000 ? (f / 1000) + 'k' : String(f);
  // the range counts half dB (up to 24): what a screen reader says is the gain, like the number on screen
  const spoken = half => text(half) + ' dB';
  let rows = [], key = '';
  return data => {
    const eq = data.equalizer;
    if (!eq?.available) { rows = []; key = ''; empty(root, eq?.error || tp('The equalizer is available on Linux only')); return; }
    if (!bands.isConnected) root.replaceChildren(head, bands);
    const shape = eq.freqs.join(',');
    if (shape !== key) {
      key = shape;
      const limit = Math.round(eq.limit * 2);
      rows = eq.freqs.map((f, band) => {
        const s = slider(tpv('{name} Hz', { name: f }), half => deckCommand('equalizer', { op: 'band', id: band, value: half * 5 }), limit);
        s.input.min = -limit; s.input.max = limit; s.input.step = 1;
        s.input.disabled = !allowed;
        const show = () => { s.number.textContent = text(+s.input.value); s.input.setAttribute('aria-valuetext', spoken(+s.input.value)); };
        s.input.addEventListener('input', show);
        const set = s.set; s.set = half => { set(half); show(); };
        const el = h('div', 'deck-eq-band', s.number, s.input, h('div', 'deck-eq-hz', hz(f)));
        return { s, el };
      });
      bands.replaceChildren(...rows.map(r => r.el));
    }
    enabled = eq.enabled;
    caption.textContent = enabled ? tp('Equalizer on') : tp('Equalizer off');
    power.textContent = enabled ? tp('Turn off') : tp('Turn on');
    power.disabled = !enabled && !allowed;
    power.setAttribute('aria-pressed', String(enabled));
    rows.forEach((r, i) => r.s.set(Math.round(eq.gains[i] * 2)));
  };
}

export function registerDeckWidget(type, title, mode = type) {
  W[type] = {
    needs: ['tick'],
    create(box, { o, page, w, at }) {
      box.classList.add('control-deck');
      const heading = h('div', 'w-title', o.title || en(title));
      heading.hidden = mode === 'remote' && o.hideTitle === true;
      box.append(heading);
      const meterView = METER_TYPES.has(type) ? { box, page } : null;
      if (meterView) meterViews.add(meterView);
      const muteOnly = mode === 'mic' && o.layout === 'mute';
      const bigMicRequested = mode === 'mic' && o.layout === 'big';
      const bigMic = bigMicRequested && supportsVerticalRange();
      const audioOptions = bigMicRequested && !bigMic ? { ...o, layout: 'classic' } : o;
      if (bigMic) {
        box.classList.add('deck-mic-big');
        if (at.w === 2 && at.h === 2) box.classList.add('deck-mic-big-no-value');
        if ((at.w >= 5 && at.h === 2) || (at.w >= 7 && at.h >= 3)) box.classList.add('deck-mic-big-value-left');
      }
      let render = null, component = null, alive = true, loading = false;
      if (muteOnly) render = microphoneMuteView(box, heading, o);
      else if (['apps', 'app', 'mic', 'output', 'balance', 'meter'].includes(mode))
        render = audioView(box, audioOptions, mode, `${page.id}/${w.id}`);
      else if (mode === 'equalizer') render = equalizerView(box, o);
      else if(mode === 'external-mixer')render=mixerView(box,o);
      else if (mode === 'inputs' || mode === 'outputs') render = chooser(box, o, mode === 'inputs' ? 'input' : 'output');
      else if (mode === 'devices') render = audioDevicesView(box, o);
      else if (mode === 'sources' || mode === 'plans') render = chooser(box, o, mode === 'sources' ? 'media' : 'plans');
      else if (mode === 'ptt') component = hold(box, o);
      else if (mode === 'listen') component = listening(box, `${page.id}/${w.id}`, o, heading);
      else if (['remote', 'seek', 'modes'].includes(mode)) render = mediaView(box, o, mode, heading);
      else if (mode === 'panic' || mode === 'mics-camera-off') {
        const label = mode === 'panic' ? tp('Mute audio + microphones') : tp('Mute microphones + stop OBS camera');
        const action = mode === 'panic' ? () => deckCommand('panic') : micsCameraOff;
        const press = o.longPress === true ? heldButton(box, label, action) : null;
        if (!press) box.append(button(label, action));
        // shown only while there is something to open again, so the widget looks as before until it is used
        const unmute = button(tp('Unmute microphones'), micsOn); unmute.hidden = true; box.append(unmute);
        component = { render(data) { unmute.hidden = !(data.micsToUnmute > 0); }, destroy() { press?.destroy(); } };
      }
      else if (mode === 'desktops') box.append(button(tp('← Desktop'), () => deckCommand('desktop', { value: -1 })), button(tp('Desktop →'), () => deckCommand('desktop', { value: 1 })));
      else if (mode === 'system') box.append(button(tp('Lock'), () => deckCommand('lock')), button(tp('Display off'), () => deckCommand('monitor-off')));
      else if (mode === 'power') {
        const group = h('div', 'deck-power-grid'); box.append(group);
        // each button can be hidden in the widget's options (#1308); saved widgets default sleep/restart/shutdown to shown and hibernate to hidden
        const shown = ['sleep', 'restart', 'shutdown', 'hibernate'].filter(action =>
          action === 'hibernate' ? o.showHibernate === true : o['show' + action[0].toUpperCase() + action.slice(1)] !== false);
        const components = shown.map(action => { const item = h('div', 'deck-power-item'); group.append(item); return hold(item, o, action); });
        component = { render(data) { components.forEach(c => c.render(data)); }, destroy() { components.forEach(c => c.destroy()); } };
      } else if (mode === 'duck') {
        let enabled = false; const b = button(t('w.enableDucking'), () => deckCommand('duck', { op: enabled ? 'off' : 'on', value: o.level ?? 25 })); box.append(b);
        render = data => { enabled = data.ducking; b.textContent = enabled ? t('w.disableDucking') : t('w.enableDucking'); b.setAttribute('aria-pressed', String(enabled)); };
      } else if (mode === 'profiles') {
        const list = h('div', 'deck-actions'); box.append(list); let key = '';
        render = data => { const next = JSON.stringify(data.profiles); if (next === key) return; key = next;
          if (!data.profiles?.length) empty(list, 'Save an audio profile in desktop settings');
          else list.replaceChildren(...data.profiles.map(p => button(p.name, () => deckCommand('profile', { id: p.id })))); };
      } else if (mode === 'sleep') {
        let player = null; const caption = h('div', 'deck-caption');
        box.append(button(tpv('Sleep in {n} min', { n: o.minutes || 30 }), () => deckCommand('sleep', { id: player?.id || '', value: o.minutes || 30 })),
          button(tp('Cancel timer'), () => deckCommand('sleep', { id: player?.id || '', value: 0 })), caption);
        render = data => { player = selectedPlayer(data, o); const timer = data.sleep?.find(t => t.id === player?.id);
          caption.textContent = timer ? tpv('Pausing {player} in {n} min', { player: player?.name || tp('player'), n: Math.max(0, Math.ceil((timer.at - clockNow()) / 60000)) }) : t('w.noSleepTimer'); };
      } else if (mode === 'brightness') {
        const list = h('div', 'deck-list'); box.append(list); const rows = new Map();
        render = data => {
          const items = (data.monitors || []).filter(m => !o.device || m.id === o.device);
          if (!items.length) { empty(list, t('w.noMonitors')); return; }
          reconcile(list, items.map(m => { if (!rows.has(m.id)) { const s = slider(tpv('{name} brightness', { name: m.name }), value => deckCommand('brightness', { id: m.id, value }));
            rows.set(m.id, { ...s, el: h('div', 'deck-channel', h('div', 'deck-channel-name', m.name), s.input, s.number) }); }
            const row = rows.get(m.id); row.input.disabled = m.brightness == null; row.set(m.brightness || 0); if (m.brightness == null) row.number.textContent = tp('DDC/CI unavailable'); return row.el; }));
        };
      } else if (mode === 'radio') render = radioView(box, o);
      else if (type === 'dev-servers') render = devServersView(box, o);
      else render = actionsView(box, o, type);
      return {
        async update() {
          if (loading || !alive || (!render && !component)) return;
          loading = true;
          const stamp = epoch;
          try { const data = await deckState(false, !!meterView && meterShown(meterView)); /* a neighbour or dimmed page asks for no levels */ if (alive && (!muteOnly || stamp === epoch)) { render?.(data); component?.render(data); box.classList.remove('deck-offline'); if (meterView) kickLevels(); } }
          catch (_) { if (alive && (!muteOnly || stamp === epoch)) { if (muteOnly) render({}); else box.classList.add('deck-offline'); } }
          finally { loading = false; }
        },
        destroy() { alive = false; component?.destroy(); render?.stop?.(); if (meterView) meterViews.delete(meterView); },
      };
    },
  };
}

for (const [type, title, mode] of [
  ['audio-mixer', 'Application mixer', 'apps'], ['app-volume', 'Application volume', 'app'],
  ['device-volume', 'Device volume', 'output'], ['audio-balance', 'Channel balance', 'balance'], ['audio-meter', 'Audio levels', 'meter'],
  ['equalizer', 'Equalizer', 'equalizer'],
  ['panic-mute', 'Emergency mute', 'panic'], ['mics-camera-off', 'Mics off, camera off', 'mics-camera-off'], ['microphone', 'Microphone', 'mic'], ['audio-inputs', 'Microphone selection', 'inputs'],
  ['audio-outputs', 'Output selection', 'outputs'], ['audio-devices', 'Audio devices', 'devices'], ['push-to-talk', 'Push to talk', 'ptt'], ['audio-profiles', 'Audio profiles', 'profiles'],
  ['audio-ducking', 'Audio ducking', 'duck'], ['media-sources', 'Media sources', 'sources'], ['media-remote', 'Media remote', 'remote'],
  ['media-seek', 'Playback position', 'seek'], ['media-modes', 'Shuffle and repeat', 'modes'], ['media-sleep', 'Music sleep timer', 'sleep'],
  ['brightness', 'Display brightness', 'brightness'], ['power-plans', 'Power plans', 'plans'], ['desktops', 'Virtual desktops', 'desktops'],
  ['system-keys', 'Lock and displays', 'system'], ['power-controls', 'Power controls', 'power'], ['pc-listen', 'Listen to PC audio', 'listen'],
]) registerDeckWidget(type, title, mode);
for (const type of Object.keys(groups)) registerDeckWidget(type, type.split('-').map(s => s[0].toUpperCase() + s.slice(1)).join(' '));

W['meeting-status'] = { needs: ['state', 'push'], create: (box, ctx) => W.onair.create(box, ctx) };

async function integrationCommand(path, values = {}) {
  const result = await api('/controls/' + path + '?' + new URLSearchParams(values), 'POST', 20000);
  if (!result.ok) throw new Error((path.startsWith('plex/') ? plexText(result.error) : result.error) || tp('Integration refused this control'));
  return result;
}
// drawn: what of the answer the widget shows; it is drawn again only when that changes (OBS's answer carries the
// stream and recording times, which change every second, and a mixer redrawn each second would drop a fader in use)
function integrationWidget(type, title, endpoint, create, drawn = (data) => data) {
  W[type] = { needs: ['tick'], create(box, {o}) {
    box.classList.add('control-deck'); box.append(h('div', 'w-title', o.title || en(title)));
    const root = h('div', 'deck-list'); box.append(root);
    let alive = true, busy = false, signature = '', data = null;
    // A redraw waits only while a control is in use: held down, a fader moved by the keyboard a moment ago, a list
    // open, or text being typed. A control that merely keeps the focus after it was let go does not hold it (a tap
    // focuses a fader on a phone, and the list would stay as it was until the next tap elsewhere).
    let held = false, keyedAt = 0, listOpen = false;
    const release = () => { held = false; };
    root.addEventListener('pointerdown', () => { held = true; }, true);
    window.addEventListener('pointerup', release, true);
    window.addEventListener('pointercancel', release, true);
    root.addEventListener('keydown', (e) => {
      if (e.target.matches?.('input[type=range]')) keyedAt = Date.now();
      if (e.target.matches?.('select') && (e.key === ' ' || e.key === 'Enter' || e.key === 'F4' || (e.altKey && e.key === 'ArrowDown'))) listOpen = true;
    }, true);
    root.addEventListener('mousedown', (e) => { if (e.target.matches?.('select')) listOpen = true; }, true);
    const closeList = (e) => { if (e.target.matches?.('select')) listOpen = false; };
    root.addEventListener('change', closeList, true);
    root.addEventListener('focusout', closeList, true);
    const typing = (el) => el?.matches?.('textarea, input:not([type=range]):not([type=checkbox]):not([type=radio]):not([type=button]):not([type=submit])');
    const inUse = () => held || listOpen || Date.now() - keyedAt < 1200 || (root.contains(document.activeElement) && typing(document.activeElement))
      || root.matches(':active') || !!root.querySelector(':active');
    // the control that has the focus, to give it back after a redraw: by its name, else by its place among the controls
    const CONTROLS = 'input, button, select, textarea, a[href]';
    const nameOf = (el) => el.getAttribute('aria-label') || el.textContent.trim();
    const focusedPlace = () => {
      const el = document.activeElement;
      if (!el || !root.contains(el) || !el.matches(CONTROLS)) return null;
      const all = [...root.querySelectorAll(CONTROLS)];
      const same = all.filter((x) => x.tagName === el.tagName && nameOf(x) === nameOf(el));
      return { tag: el.tagName, name: nameOf(el), nth: same.indexOf(el), at: all.indexOf(el) };
    };
    const refocus = (place) => {
      if (!place) return;
      const all = [...root.querySelectorAll(CONTROLS)];
      const same = all.filter((x) => x.tagName === place.tag && nameOf(x) === place.name);
      const el = same[place.nth] || same[0] || all[Math.min(place.at, all.length - 1)];
      el?.focus({ preventScroll: true });
    };
    return { async update() {
      if (!alive || busy) return; busy = true;
      try {
        data = await api('/controls/' + endpoint, 'GET', 20000); if (!alive) return;
        if (inUse()) return;
        const key = JSON.stringify(drawn(data)); if (key === signature) return; signature = key;
        const place = focusedPlace();
        if (!data.connected) { empty(root, (endpoint.startsWith('plex/') ? plexText(data.error) : data.error) || tp('Connect this integration in desktop settings')); return; }
        root.replaceChildren();
        create(root, data, (action, args) => integrationCommand(endpoint === 'obs' ? 'obs/' + action : endpoint.startsWith('plex/') ? 'plex/action/' + action : 'spotify/action/' + action, args).finally(()=>{signature='';}), o);
        refocus(place);
      } catch (error) {
        // the error replaces the list: the next answer is drawn again, even one the same as before the failure
        signature = '';
        if (alive) empty(root, error.message || tp('Integration is unavailable'));
      }
      finally { busy = false; }
    }, destroy() {
      alive = false;
      window.removeEventListener('pointerup', release, true);
      window.removeEventListener('pointercancel', release, true);
    } };
  } };
}
/**
 * The OBS mixer inputs to draw (#2685): with no names chosen all of them in OBS's own order, else only those named, in the
 * order of the names. Spaces around a name don't count. Hiding an input changes nothing in OBS.
 */
export function visibleObsInputs(inputs, shown) {
  const names = [...new Set((Array.isArray(shown) ? shown : []).map(name => String(name).trim()).filter(Boolean))];
  if (!names.length) return inputs || [];
  return names.flatMap(name => (inputs || []).filter(input => String(input.name).trim() === name));
}
integrationWidget('obs-mixer', 'OBS mixer', 'obs', (root, data, send, o) => {
  // the audio mixers' upright faders, side by side (#1174); horizontal stays the default
  root.classList.toggle('deck-vertical', o.layout === 'vertical');
  const inputs = visibleObsInputs(data.inputs, o.sources);
  if (!inputs.length) { empty(root, data.inputs?.length ? 'None of the chosen OBS inputs are available' : 'No OBS inputs found'); return; }
  for (const input of inputs) {
    const s = slider(tpv('{name} volume', { name: input.name }), value => send('volume', {id:input.id,value}));
    s.set(input.volume || 0); s.input.disabled = input.volume == null;
    const mute = button(input.muted ? tp('Unmute') : tp('Mute'), ()=>send('mute',{id:input.id,enabled:!input.muted}), 'Mute ' + input.name);
    mute.disabled = input.muted == null;
    root.append(h('div','deck-channel',h('div','deck-channel-name',input.name),s.input,h('div','deck-channel-foot',s.number,mute)));
  }
}, (d) => [d.connected, d.error, d.inputs]);
integrationWidget('obs-scenes', 'OBS scenes', 'obs', (root, data, send) => {
  for (const name of data.scenes || []) { const b=button(name,()=>send('scene',{id:name}));b.classList.toggle('selected',name===data.scene);root.append(b); }
}, (d) => [d.connected, d.error, d.scenes, d.scene]);
integrationWidget('obs-sources', 'OBS sources', 'obs', (root, data, send) => {
  if (!data.sources?.length) empty(root,'No sources in the current scene');
  for(const source of data.sources || []) { const b=button((source.enabled?'● ':'○ ')+source.name,()=>send('source',{id:source.id,enabled:!source.enabled}));b.setAttribute('aria-pressed',String(source.enabled));root.append(b); }
}, (d) => [d.connected, d.error, d.sources]);
integrationWidget('obs-recording', 'OBS recording and stream', 'obs', (root,data,send)=>{
  root.append(h('div','deck-track',tp('Recording ')+fmtTime(data.recordMs)),h('div','deck-caption',tp('Stream ')+fmtTime(data.streamMs)),
    button(data.recording?tp('Stop recording'):tp('Start recording'),()=>send('record')),
    button(data.streaming?tp('Stop stream'):tp('Start stream'),()=>send('stream')));
  const pause=button(data.recordPaused?tp('Resume recording'):tp('Pause recording'),()=>send('pause'));pause.disabled=!data.recording;root.append(pause);
});
integrationWidget('obs-replay', 'OBS replay buffer', 'obs', (root,data,send)=>{
  const toggle=button(data.replayActive?tp('Stop replay buffer'):tp('Start replay buffer'),()=>send('replay'));toggle.disabled=!data.replayAvailable;
  const save=button(tp('Save replay'),()=>send('save-replay'));save.disabled=!data.replayActive;root.append(toggle,save);
}, (d) => [d.connected, d.error, d.replayAvailable, d.replayActive]);
integrationWidget('obs-transition', 'OBS transition', 'obs', (root,data,send)=>{
  for(const t of data.transitions || []) {const b=button(t.transitionName,()=>send('transition',{id:t.transitionName}));b.classList.toggle('selected',data.transition===t.transitionName);root.append(b);}
  const s=slider(tp('Transition duration'),value=>send('duration',{value}),10000);s.input.min=50;s.input.step=50;s.set(data.duration || 300);s.input.disabled=data.duration==null;root.append(s.input,s.number);
}, (d) => [d.connected, d.error, d.transitions, d.transition, d.duration]);
integrationWidget('obs-camera', 'OBS virtual camera', 'obs', (root,data,send)=>{
  const b=button(data.cameraActive?tp('Stop virtual camera'):tp('Start virtual camera'),()=>send('camera'));b.disabled=!data.cameraAvailable;root.append(b);
}, (d) => [d.connected, d.error, d.cameraAvailable, d.cameraActive]);
// Spotify's image server only (the agent passes nothing else); the phone loads covers itself while the option is on.
const SPOTIFY_COVER = /^https:\/\/i\.scdn\.co\/image\/[A-Za-z0-9]+$/;
function spotifyCover(url, o) {
  if (o.covers === false) return null; // no cover column at all: more room for the titles
  const c = h('span','sq-cover');
  if (SPOTIFY_COVER.test(url || '')) {
    const img = h('img'); img.alt = ''; img.decoding = 'async'; img.referrerPolicy = 'no-referrer';
    img.onerror = () => img.remove(); img.src = url; c.append(img);
  }
  return c;
}
// Player buttons in the Now playing card; each tap goes to the player, and the next read shows the new state.
// A button the player won't take right now (shuffle while a radio plays, for one) is disabled. transport: previous, play
// and next only, for a player with nothing else to press (Plex, #1840).
function playerButtons(root, data, send, transport = false) {
  const no = new Set(Array.isArray(data.disallows) ? data.disallows : []);
  const btn = (name, label, action, args, pressed, off = false) => {
    const b = h('button','sq-btn', icon(name)); b.type = 'button'; b.setAttribute('aria-label', label);
    if (pressed != null) b.setAttribute('aria-pressed', String(pressed));
    b.disabled = off;
    // stays off after a success until the refresh draws the new state, so a second tap can't repeat the same toggle
    b.onclick = () => { haptic(); b.disabled = true; send(action, args).catch(e => { b.disabled = off; fail(e); }); };
    return b;
  };
  const repeat = data.repeat === 'track' || data.repeat === 'context' ? data.repeat : 'off';
  // off, then the playlist, then the song, skipping a mode Spotify won't take
  const allowed = mode => mode === 'off' || !no.has(mode === 'context' ? 'toggling_repeat_context' : 'toggling_repeat_track');
  const order = ['off', 'context', 'track'], at = order.indexOf(repeat);
  const nextRepeat = [1, 2].map(i => order[(at + i) % 3]).find(allowed);
  const liked = data.liked === true;
  // flips on the tap like Now playing does, so a quick second tap sends the other command, and flips back if refused
  const playButton = () => {
    // kept on the widget, so a refresh while a tap is still on its way doesn't forget it
    const st = root.sqPlay || (root.sqPlay = { taps: 0, pending: 0, playing: false });
    if (!st.pending) st.playing = data.playing === true;
    const b = h('button','sq-btn', icon(st.playing ? 'pause' : 'play')); b.type = 'button'; b.setAttribute('aria-label', tp('Play or pause'));
    b.disabled = no.has(st.playing ? 'pausing' : 'resuming');
    st.show = () => b.replaceChildren(icon(st.playing ? 'pause' : 'play'));
    b.onclick = () => {
      haptic();
      const action = st.playing ? 'pause' : 'play', tap = ++st.taps;
      st.playing = !st.playing; st.pending++; st.show();
      // sent one after another, so the player gets them in tap order
      const run = (st.chain || Promise.resolve()).then(() => send(action));
      st.chain = run.catch(() => {});
      // only the latest tap flips back; an older one failing must not undo it
      run.catch(e => { if (tap === st.taps) { st.playing = action === 'pause'; st.show(); } fail(e); })
        .finally(() => { st.pending--; });
    };
    return b;
  };
  const back = btn('skip-back', tp('Previous track'), 'prev', undefined, null, no.has('skipping_prev'));
  const forward = btn('skip-forward', tp('Next track'), 'next', undefined, null, no.has('skipping_next'));
  if (transport) return h('div','sq-ctl', back, playButton(), forward);
  return h('div','sq-ctl',
    btn('shuffle', tp('Shuffle'), 'shuffle', {id: String(data.shuffle !== true)}, data.shuffle === true, no.has('toggling_shuffle')),
    back, playButton(), forward,
    btn(repeat === 'track' ? 'repeat-1' : 'repeat', tp('Repeat'), 'repeat', {id: nextRepeat}, repeat !== 'off', !nextRepeat),
    btn('heart', t(liked ? 'w.sq.unlike' : 'w.sq.like'), liked ? 'unfavorite' : 'favorite', {id: data.current?.id}, liked));
}
integrationWidget('media-queue', 'Spotify queue', 'spotify/state', (root,data,send,o)=>{
  const cover = url => spotifyCover(url, o);
  const text = (name, artist) => h('div','sq-txt', h('div','sq-name',name || ''), artist ? h('div','sq-artist',artist) : null);
  const cur = data.current;
  root.classList.add('sq');
  root.append(h('div','sq-now' + (data.playing ? ' playing' : ''), cover(cur?.image),
    h('div','sq-txt', h('div','sq-label', t(cur ? 'w.nowPlaying' : 'w.nothingPlaying')),
      cur ? h('div','sq-name',cur.name || '') : null, cur?.artist ? h('div','sq-artist',cur.artist) : null),
    cur && o.controls !== false ? playerButtons(root, data, send) : null));
  if (!data.queue?.length) { root.append(h('div','deck-empty',t('w.queueEmpty'))); return; }
  root.append(h('div','sq-head',t('w.upNext')));
  for (const item of data.queue) {
    const b = h('button','sq-item', cover(item.image), text(item.name, item.artist));
    b.type = 'button';
    b.setAttribute('aria-label', item.name + (item.artist ? ' · ' + item.artist : ''));
    b.onclick = () => { haptic(); send('play-queued',{id:item.id}).catch(fail); };
    root.append(b);
  }
});
// Agent error text for the Plex widgets: the two page-gate messages are translated; any other text is shown as the agent sent it.
const plexText = text => text === 'Add a Plex widget to an enabled page' ? tp('Add a Plex widget to an enabled page') : text === 'Add a Plex playlists widget to an enabled page' ? tp('Add a Plex playlists widget to an enabled page') : text;
const streamerBotText = text => {
  if (text === 'Streamer.bot does not answer. Is its HTTP server on?') return tp('Streamer.bot does not answer. Is its HTTP server on?');
  if (text === 'Choose a Streamer.bot action in the computer’s Control Deck settings') return tp('Choose a Streamer.bot action in the computer’s Control Deck settings');
  if (text === "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings") return tp("Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings");
  return text;
};
// Plex music (Caldera Amp): the same queue as above without covers. The agent passes on only an id, a name and an artist.
integrationWidget('plex-queue', 'Plex queue', 'plex/state', (root,data,send,o)=>{
  const text = (name, artist) => h('div','sq-txt', h('div','sq-name',name || ''), artist ? h('div','sq-artist',artist) : null);
  const cur = data.current;
  root.classList.add('sq');
  root.append(h('div','sq-now' + (data.playing ? ' playing' : ''),
    h('div','sq-txt', h('div','sq-label', t(cur ? 'w.nowPlaying' : 'w.nothingPlaying')),
      cur ? h('div','sq-name',cur.name || '') : null, cur?.artist ? h('div','sq-artist',cur.artist) : null),
    // an agent from before the buttons sends no "disallows": it would refuse every tap
    cur && o.controls !== false && Array.isArray(data.disallows) ? playerButtons(root, data, send, true) : null));
  // a connected answer can still carry a reason for an empty queue (the player is playing from another server)
  if (!data.queue?.length) { root.append(h('div','deck-empty',(data.error ? plexText(data.error) : '') || t('w.queueEmpty'))); return; }
  root.append(h('div','sq-head',t('w.upNext')));
  for (const item of data.queue) {
    const b = h('button','sq-item', text(item.name, item.artist));
    b.type = 'button';
    b.setAttribute('aria-label', item.name + (item.artist ? ' · ' + item.artist : ''));
    b.onclick = () => { haptic(); send('play-queued',{id:item.id}).catch(fail); };
    root.append(b);
  }
});
// Spotify library (#1283)
const spotifyLibraryText = text => ({
  'Add a Spotify library widget to an enabled page': t('w.spl.noWidget'), 'Reconnect Spotify to allow playlists': t('w.spl.reconnect'),
  'Spotify lists the tracks only of playlists you own or collaborate on': t('w.spl.notOwn'),
  'That item is no longer available; refresh the list': t('w.spl.gone'),
})[text] || text;
W['spotify-library'] = { needs: ['tick'], create(box, {o}) {
  box.classList.add('control-deck'); box.append(h('div', 'w-title', o.title || en('Spotify library')));
  const tabs = h('div', 'spl-tabs'), root = h('div', 'deck-list sq'); box.append(tabs, root);
  let alive = true, view = 'playlists', playlist = null, items = [], page = 0, more = false, note = '', stamp = 0, wait = 0, shownAt = 0, seq = 0;
  const tab = (name, label) => { const b = button(label, () => { playlist = null; open(name); }); tabs.append(b); return [name, b]; };
  const tabButtons = [tab('playlists', t('w.spl.playlists')), tab('liked', t('w.spl.liked'))];
  const text = item => h('div', 'sq-txt', h('div', 'sq-name', item.name || ''), item.artist ? h('div', 'sq-artist', item.artist) : null);
  const play = (action, args) => { haptic(); integrationCommand('spotify/action/' + action, args).catch(e => toast(spotifyLibraryText(e?.message) || tp('The computer did not answer'), 'err')); };
  const query = n => {
    const q = new URLSearchParams({ view: playlist ? 'playlist' : view, page: String(n) });
    if (playlist) q.set('id', playlist.id);
    return api('/controls/spotify/library?' + q, 'GET', 20000);
  };
  // again: reload pages 0..next in place, so the list stays as it is
  async function load(next, again) {
    const mine = ++seq, started = Date.now(); wait = 0;
    try {
      let data = null, list = next === 0 || again ? [] : items;
      for (let n = again ? 0 : next; n <= next; n++) {
        data = await query(n);
        if (!alive || mine !== seq) return;
        if (!data.connected || data.reconnect) break;
        list = list.concat(data.items || []);
      }
      stamp = Date.now();
      if (!data.connected || data.reconnect) {
        items = []; more = false; note = spotifyLibraryText(data.error) || tp('Connect this integration in desktop settings');
        wait = data.reconnect ? 60000 : 30000;
      } else { items = list; page = next; more = !!data.more; note = data.note ? spotifyLibraryText(data.note) : ''; wait = 600000;
        // the reread is due by the oldest page shown: a fresh list resets it, Load more (or its retry) doesn't
        if (next === 0 || again) shownAt = started;
        stamp = shownAt; }
      render();
    } catch (error) { if (alive && mine === seq) { stamp = Date.now(); wait = 10000; if (!items.length) empty(root, error.message || 'Integration is unavailable'); } }
  }
  function open(name) { view = name; items = []; page = 0; more = false; note = ''; root.replaceChildren(); render(); load(0); }
  function render() {
    for (const [name, b] of tabButtons) b.classList.toggle('selected', !playlist && name === view);
    const nodes = [];
    if (playlist) {
      const back = h('button', 'sq-item spl-back', h('span', 'spl-arrow', '‹'), text(playlist));
      back.type = 'button'; back.setAttribute('aria-label', t('w.spl.back')); back.onclick = () => { playlist = null; open('playlists'); };
      nodes.push(back, button(t('w.spl.playAll'), () => play('play-playlist', { id: playlist.id })));
    }
    if (note || !items.length) nodes.push(h('div', 'deck-empty', note || t('w.spl.empty')));
    for (const item of items) {
      const b = h('button', 'sq-item', spotifyCover(item.image, o), text(item));
      b.type = 'button'; b.setAttribute('aria-label', item.name + (item.artist ? ' · ' + item.artist : ''));
      // tap a playlist to open it, a track to play it
      b.onclick = view === 'playlists' && !playlist ? () => { haptic(); playlist = item; open('playlists'); }
        : () => play('play-track', playlist ? { id: item.id, playlist: playlist.id } : { id: item.id });
      nodes.push(b);
    }
    if (more) { const m = button(t('w.spl.more'), () => load(page + 1)); m.classList.add('spl-more'); nodes.push(m); }
    root.replaceChildren(...nodes);
  }
  open('playlists');
  // retry errors (10-60 s), reread a shown list every 10 min so taps stay inside the agent's 15 min window
  return { update() { if (alive && wait && Date.now() - stamp > wait) load(page, true); }, destroy() { alive = false; } };
} };
integrationWidget('media-favorites', 'Spotify favorites', 'spotify/state', (root,data,send)=>{
  root.append(h('div','deck-track',data.current?.name || t('w.nothingPlaying')),h('div','deck-caption',data.current?.artist || ''));
  const b=button(tp('Save to library'),()=>send('favorite'));b.disabled=!data.current?.id;root.append(b);
});
W['meeting-timer'] = {needs:['tick'],create(box,{o}){
  const key='meeting-timer:'+ (o.timerId || 'default');
  const clock=h('div','deck-track');box.classList.add('control-deck');box.append(h('div','w-title',o.title || en('Meeting timer')),clock);
  let state=store.get(key,{elapsed:0,started:0});
  const persist=()=>store.set(key,state);
  const start=button(state.started?tp('Pause'):tp('Start'),()=>{state=store.get(key,state);if(state.started){state.elapsed+=Date.now()-state.started;state.started=0;}else state.started=Date.now();persist();render();});
  box.append(start,button(tp('Reset'),()=>{state={elapsed:0,started:0};persist();render();}));
  function render(){state=store.get(key,state);const elapsed=state.elapsed+(state.started?Date.now()-state.started:0);clock.textContent=fmtTime(elapsed);start.textContent=state.started?t('w.pause'):t('w.start');start.setAttribute('aria-label',start.textContent);clock.classList.toggle('deck-overdue',elapsed>=(o.minutes || 30)*60000);}
  render();return {update:render};
}};

W.trackpad = {
  needs: [],
  create(box, { o }) {
    box.classList.add('control-deck');
    const controlEnabled = Boolean(o.control);
    const sensitivity = Number(o.sensitivity) || 1.0;
    const acceleration = o.acceleration !== false;
    const scrollSpeed = Number(o.scrollSpeed) || 1.0;
    const natural = Boolean(o.naturalScroll);
    const inertialScroll = o.inertialScroll !== false;
    const doubleTapDrag = Boolean(o.doubleTapDrag);
    const holdDuration = Math.max(100, Number(o.holdDuration) || 350);
    const scrollBar = o.scrollBar || 'right';
    const scrollBarWidth = Math.max(16, Number(o.scrollBarWidth) || 36);
    // A different feel for each thing the pad does: a tick for a click, two for a right click, a firmer press when a
    // drag starts, a longer one when a gesture fires, and a light tick for every notch of a scroll. "Haptic feedback"
    // sets how strong they are (or turns them off) and "Tick while scrolling" turns the scroll ticks on (off by default).
    // They go through the panel's buzz(), so night mode and the display's vibration switch silence them too. The gestures
    // vibrate only where the agent says they do something (a Mac, or Linux with /dev/uinput); elsewhere it ignores them, and a
    // vibration would suggest something happened. An agent from before it said so sends no `gestures`: then only a Mac.
    const strength = o.haptics === 'off' ? 0 : ({ light: 0.6, strong: 1.8 }[o.haptics] ?? 1);
    const scrollTicks = o.scrollHaptics === true;
    const patterns = { click: '0,14', rightClick: '0,14,70,14', drag: '0,30', swipe: '0,20,45,20', spread: '0,45', pinch: '0,45', scroll: '0,8' };
    const feel = (kind) => {
      if (!strength || (kind === 'scroll' && !scrollTicks) || !patterns[kind]) return;
      if ((kind === 'swipe' || kind === 'spread' || kind === 'pinch') && !(D.state?.gestures ?? D.state?.os === 'macos')) return;
      // only the vibrations get weaker or stronger, not the pauses between them
      const pattern = patterns[kind].split(',').map((ms, i) => (i % 2 ? Math.max(4, Math.round(Number(ms) * strength)) : Number(ms))).join(',');
      buzz(pattern);
    };

    const surface = h('div', 'deck-trackpad-surface',
      h('div', 'deck-trackpad-icon', icon(controlEnabled ? 'mouse' : 'lock')),
      h('div', 'deck-trackpad-hint', !controlEnabled
        ? tp('Enable mouse control in widget settings')
        : doubleTapDrag
          ? (scrollBar !== 'none'
            ? tp('Drag to move · Tap to click · Double-tap to drag · Bar or 2 fingers to scroll')
            : tp('Drag to move · Tap to click · Double-tap to drag · Two fingers to scroll'))
          : (scrollBar !== 'none'
            ? tp('Drag to move · Tap to click · Hold to drag · Bar or 2 fingers to scroll')
            : tp('Drag to move · Tap to click · Hold to drag · Two fingers to scroll')))
    );

    let scrollBarEl = null;
    if (controlEnabled && scrollBar !== 'none') {
      scrollBarEl = h('div', 'deck-trackpad-bar',
        h('div', 'deck-trackpad-bar-icon',
          h('span', null, '▲'),
          h('span', null, '▼')
        )
      );
      scrollBarEl.style.width = scrollBarWidth + 'px';
    }

    const pad = h('div', 'deck-trackpad' + (scrollBar === 'left' ? ' has-scroll-left' : ''), surface);
    pad.setAttribute('tabindex', '0');
    pad.setAttribute('role', 'region');
    pad.setAttribute('aria-label', o.title || tp('Trackpad'));
    if (scrollBarEl) pad.append(scrollBarEl);
    box.append(h('div', 'w-title', o.title || en('Trackpad')), pad);

    if (!controlEnabled) {
      pad.classList.add('is-disabled');
      return { update() {}, destroy() {} };
    }

    let destroyed = false;
    const link = trackpadLink();
    const send = (msg) => link.send(msg);

    // Windows Precision Touchpad ballistics curve: 3.5x base gain with controlled +1.6x dynamic flick boost
    function getGain(v) {
      const vp = v * v;
      return 3.5 + (1.6 * vp) / (2.0 + vp);
    }

    let accDx = 0, accDy = 0, moveScheduled = false;
    let initMoveDx = 0, initMoveDy = 0, landingTimer = null;
    const LANDING_GRACE_MS = 40;
    function clearPendingInitMove() {
      if (landingTimer) { clearTimeout(landingTimer); landingTimer = null; }
      initMoveDx = 0; initMoveDy = 0;
    }
    function queueMove(dx, dy) {
      accDx += dx; accDy += dy;
      if (!moveScheduled) {
        moveScheduled = true;
        requestAnimationFrame(() => {
          moveScheduled = false;
          flushMove();
        });
      }
    }
    function flushMove() {
      if (destroyed) return;
      moveScheduled = false;
      const sendDx = Math.round(accDx), sendDy = Math.round(accDy);
      accDx -= sendDx; accDy -= sendDy;
      if (sendDx !== 0 || sendDy !== 0) send({ type: 'move', dx: sendDx, dy: sendDy });
    }

    let accScrollX = 0, accScrollY = 0, scrollScheduled = false;
    let scrollSamples = [], inertiaRaf = 0, inertiaVx = 0, inertiaVy = 0, inertiaLastTime = 0;
    const SCROLL_VEL_WINDOW_MS = 90;
    const SCROLL_INERTIA_TAU_MS = 230;
    const SCROLL_INERTIA_MIN_START = 1.2 * scrollSpeed;
    const SCROLL_INERTIA_MIN_STOP = 0.12;
    const SCROLL_INERTIA_MAX_V = 45;
    const SCROLL_INERTIA_MAX_GAP_MS = 200;
    function cancelInertia() {
      if (inertiaRaf) { cancelAnimationFrame(inertiaRaf); inertiaRaf = 0; }
      inertiaVx = 0; inertiaVy = 0;
      scrollSamples.length = 0;
    }
    function recordScrollSample(dx, dy) {
      if (dx === 0 && dy === 0) return;
      const now = performance.now();
      scrollSamples.push({ t: now, dx, dy });
      while (scrollSamples.length > 0 && now - scrollSamples[0].t > SCROLL_VEL_WINDOW_MS) {
        scrollSamples.shift();
      }
    }
    function startInertia() {
      if (!inertialScroll || destroyed || scrollSamples.length === 0) { scrollSamples.length = 0; return; }
      const now = performance.now();
      const newestT = scrollSamples[scrollSamples.length - 1].t;
      if (now - newestT > SCROLL_VEL_WINDOW_MS) { scrollSamples.length = 0; return; }
      const cutoff = newestT - SCROLL_VEL_WINDOW_MS;
      let sumDx = 0, sumDy = 0, oldestT = newestT;
      for (const s of scrollSamples) {
        if (s.t >= cutoff) {
          sumDx += s.dx; sumDy += s.dy;
          if (s.t < oldestT) oldestT = s.t;
        }
      }
      scrollSamples.length = 0;
      const span = Math.max(24, newestT - oldestT);
      let vx = sumDx / span, vy = sumDy / span;
      const speed = Math.hypot(vx, vy);
      if (speed < SCROLL_INERTIA_MIN_START) return;
      if (speed > SCROLL_INERTIA_MAX_V) {
        const k = SCROLL_INERTIA_MAX_V / speed;
        vx *= k; vy *= k;
      }
      inertiaVx = vx; inertiaVy = vy; inertiaLastTime = now;
      const tick = (t) => {
        if (destroyed || !inertiaRaf) return;
        const dt = t - inertiaLastTime;
        inertiaLastTime = t;
        if (dt <= 0) {
          inertiaRaf = requestAnimationFrame(tick);
          return;
        }
        if (dt > SCROLL_INERTIA_MAX_GAP_MS) {
          inertiaRaf = 0; inertiaVx = 0; inertiaVy = 0;
          accScrollX = 0; accScrollY = 0;
          return;
        }
        const decay = Math.exp(-dt / SCROLL_INERTIA_TAU_MS);
        const stepDx = inertiaVx * SCROLL_INERTIA_TAU_MS * (1 - decay);
        const stepDy = inertiaVy * SCROLL_INERTIA_TAU_MS * (1 - decay);
        inertiaVx *= decay; inertiaVy *= decay;
        accScrollX += stepDx; accScrollY += stepDy;
        flushScroll();
        if (Math.hypot(inertiaVx, inertiaVy) < SCROLL_INERTIA_MIN_STOP) {
          inertiaRaf = 0;
          accScrollX = 0; accScrollY = 0;
          return;
        }
        inertiaRaf = requestAnimationFrame(tick);
      };
      inertiaRaf = requestAnimationFrame(tick);
    }
    // two-finger scrolling that the computer plays on a touchpad (Linux, #2313): sent in the fingers' own direction, with no
    // coasting here, since the desktop's natural-scrolling setting and its own coasting apply there
    let scrollByFingers = false;
    const fingerScroll = () => Boolean(D.state?.touchpadScroll);
    function queueScroll(dx, dy) {
      accScrollX += dx;
      accScrollY += dy;
      if (!scrollScheduled) {
        scrollScheduled = true;
        requestAnimationFrame(() => {
          scrollScheduled = false;
          flushScroll();
        });
      }
    }
    function flushScroll() {
      if (destroyed) return;
      scrollScheduled = false;
      const sx = Math.round(accScrollX);
      const sy = Math.round(accScrollY);
      accScrollX -= sx;
      accScrollY -= sy;
      if (sx !== 0 || sy !== 0) { send(scrollByFingers ? { type: 'fingerscroll', dx: sx, dy: sy, delta: sy } : { type: 'scroll', dx: sx, dy: sy, delta: sy }); scrollFeel(sx, sy); }
    }
    // a light tick for each notch of a wheel (120), at most one every 45 ms so a fast scroll hums instead of buzzing
    let scrollSince = 0, lastScrollTick = 0;
    function scrollFeel(dx, dy) {
      scrollSince += Math.abs(dx) + Math.abs(dy);
      const now = performance.now();
      if (scrollSince < 120 || now - lastScrollTick < 45) return;
      scrollSince %= 120;
      lastScrollTick = now;
      feel('scroll');
    }

    const activePointers = new Map();
    let maxActivePointers = 0, moved = false, tapFired = false, sequenceCancelled = false;
    let isDragging = false, holdTimer = null;
    let pendingTapTimer = null, lastTapUpTime = 0;
    function flushPendingTap() {
      if (!pendingTapTimer) return;
      clearTimeout(pendingTapTimer);
      pendingTapTimer = null;
      if (destroyed) return;
      flushMove();
      send({ type: 'click' });
      feel('click');
    }
    let scrollAxis = null, cumScrollX = 0, cumScrollY = 0;

    // Three or more fingers make a gesture, as on a Mac's trackpad: a swipe (3 or 4 fingers) or, with 4 or more, a spread
    // or pinch. The agent decides what it does from the Mac's own Trackpad settings and ignores it on other computers.
    let gestureBase = null, gestureFired = false, gestureCheckScheduled = false, gestureQuietTimer = null;
    const touches = () => [...activePointers.values()].filter((p) => !p.isBar);
    function gestureShape() {
      const ps = touches(), n = ps.length;
      let cx = 0, cy = 0, r = 0;
      for (const p of ps) { cx += p.lastX; cy += p.lastY; }
      cx /= n; cy /= n;
      for (const p of ps) r += Math.hypot(p.lastX - cx, p.lastY - cy);
      return { n, cx, cy, r: r / n };
    }
    // measure from here: with three or more fingers down, or no gesture to judge
    function rebase() {
      clearTimeout(gestureQuietTimer);
      const ps = touches();
      gestureBase = !gestureFired && ps.length >= 3 ? gestureShape() : null;
      for (const p of ps) { p.baseX = p.lastX; p.baseY = p.lastY; }
    }
    // 'out' when every finger that has moved went mostly away from the middle it started around, 'in' when mostly towards it
    function radialMotion(b) {
      let out = 0, inward = 0, other = 0;
      for (const p of touches()) {
        const dx = p.lastX - p.baseX, dy = p.lastY - p.baseY, d = Math.hypot(dx, dy);
        if (d <= 12) continue; // it rests
        const rx = p.baseX - b.cx, ry = p.baseY - b.cy, r = Math.hypot(rx, ry);
        if (r < 8) continue; // it started in the middle: there is no away or towards, so it neither helps nor hinders
        const along = (dx * rx + dy * ry) / (d * r);
        if (along >= 0.6) out++; else if (along <= -0.6) inward++; else other++;
      }
      return other === 0 && out > 0 && inward === 0 ? 'out' : other === 0 && inward > 0 && out === 0 ? 'in' : null;
    }
    // A swipe is judged as it goes, from how far the fingers' middle has moved. A spread or pinch is judged only when the fingers
    // have finished (one lifts, or they have been still for a moment): while they are moving, a frame can show some of them
    // moved and the others not yet, which is a partial sample that looks like one.
    function checkGesture(final = false) {
      const g = gestureShape(), b = gestureBase;
      if (g.n !== b.n) { rebase(); return; } // a finger landed or lifted: measure again from here
      const dx = g.cx - b.cx, dy = g.cy - b.cy, dist = Math.hypot(dx, dy);
      const ratio = b.r > 8 ? g.r / b.r : 1;
      // A spread or pinch is the fingers moving apart or together, so at least half of them must have moved: one finger that
      // has moved before the others (a frame, a pause, a finger lifting) is not one, and fingers that rest do not stop it.
      const together = touches().filter((p) => Math.hypot(p.lastX - p.baseX, p.lastY - p.baseY) > 12).length >= Math.ceil(g.n / 2);
      // and the way they moved: away from the middle for a spread, towards it for a pinch. One finger that moved along
      // (up, say, while the others have yet to follow) changed the spread of the fingers but did not open them.
      const way = radialMotion(b);
      let type = null;
      if (final && g.n >= 4 && together && way === 'out' && dist < 45 && ratio > 1.35) type = 'spread';
      else if (final && g.n >= 4 && together && way === 'in' && dist < 45 && ratio < 0.72) type = 'pinch';
      else if (dist > 60) type = 'swipe' + Math.min(g.n, 4) + (Math.abs(dx) > Math.abs(dy) ? (dx < 0 ? 'left' : 'right') : (dy < 0 ? 'up' : 'down'));
      if (!type) return;
      gestureFired = true;
      clearTimeout(gestureQuietTimer);
      cancelInertia();
      moved = true;
      send({ type });
      feel(type.startsWith('swipe') ? 'swipe' : type);
    }

    pad.addEventListener('pointerdown', (e) => {
      e.stopPropagation(); e.preventDefault();
      try { pad.setPointerCapture(e.pointerId); } catch (_) {}
      cancelInertia();
      const isBar = scrollBarEl && (e.target === scrollBarEl || scrollBarEl.contains(e.target));
      if (isBar) scrollBarEl.classList.add('is-scrolling');
      const now = performance.now();
      activePointers.set(e.pointerId, {
        startX: e.clientX, startY: e.clientY,
        lastX: e.clientX, lastY: e.clientY,
        downTime: now,
        lastMoveTime: now,
        history: [{ t: now, x: e.clientX, y: e.clientY }],
        isBar,
      });
      maxActivePointers = Math.max(maxActivePointers, activePointers.size);
      // two fingers land: the computer's touchpad gets them at once, which stops the desktop's coasting as a real touch does
      if (activePointers.size === 2 && !isBar && fingerScroll() && ![...activePointers.values()].some(p => p.isBar)) {
        flushScroll();
        scrollByFingers = true;
        send({ type: 'fingerscroll', dx: 0, dy: 0, delta: 0 });
      }
      if (activePointers.size > 1) {
        clearPendingInitMove();
        accDx = 0; accDy = 0; moveScheduled = false;
        if (holdTimer) { clearTimeout(holdTimer); holdTimer = null; }
        if (pendingTapTimer) { clearTimeout(pendingTapTimer); pendingTapTimer = null; }
        if (isDragging) {
          isDragging = false;
          send({ type: 'mouseup' });
        }
        scrollAxis = null;
        cumScrollX = 0;
        cumScrollY = 0;
        if (activePointers.size >= 3) scrollSamples.length = 0;
      }
      if (isBar && pendingTapTimer) flushPendingTap();
      if (!isBar) rebase();
      if (!isBar && activePointers.size === 1) {
        moved = false;
        tapFired = false;
        if (doubleTapDrag) {
          if (pendingTapTimer) {
            const withinInterval = now - lastTapUpTime < holdDuration;
            clearTimeout(pendingTapTimer);
            pendingTapTimer = null;
            if (withinInterval) {
              isDragging = true;
              flushMove();
              send({ type: 'mousedown' });
              feel('drag');
            } else {
              flushMove();
              send({ type: 'click' });
              feel('click');
            }
          }
        } else {
          holdTimer = setTimeout(() => {
            if (!moved && !tapFired && maxActivePointers === 1 && activePointers.size === 1 && !isDragging) {
              isDragging = true;
              clearPendingInitMove();
              flushMove();
              send({ type: 'mousedown' });
              feel('drag');
            }
          }, holdDuration);
        }
      }
    });

    pad.addEventListener('pointermove', (e) => {
      e.stopPropagation(); e.preventDefault();
      const pt = activePointers.get(e.pointerId);
      if (!pt) return;
      const rawDx = e.clientX - pt.lastX, rawDy = e.clientY - pt.lastY;
      pt.lastX = e.clientX; pt.lastY = e.clientY;
      // after a gesture fires, the fingers still down do nothing until all of them lift (no scroll, no pointer)
      if (gestureFired) return;

      if (pt.isBar) {
        const factor = natural ? 1 : -1;
        if (scrollByFingers) flushScroll();
        scrollByFingers = false;
        queueScroll(0, rawDy * scrollSpeed * 10 * factor);
        return;
      }

      if (Math.hypot(e.clientX - pt.startX, e.clientY - pt.startY) > 6) {
        moved = true;
        if (!isDragging && holdTimer) { clearTimeout(holdTimer); holdTimer = null; }
      }

      // a finger's pointermove comes one at a time, so look at the fingers together once per frame, not between two of them
      if (gestureBase && !gestureFired && !gestureCheckScheduled) {
        gestureCheckScheduled = true;
        requestAnimationFrame(() => {
          gestureCheckScheduled = false;
          if (!destroyed && gestureBase && !gestureFired) checkGesture();
        });
      }
      clearTimeout(gestureQuietTimer);
      if (gestureBase && !gestureFired) {
        gestureQuietTimer = setTimeout(() => { if (!destroyed && gestureBase && !gestureFired) checkGesture(true); }, 90);
      }

      // Never move the cursor once a second finger has been part of this touch sequence
      if (activePointers.size === 1 && maxActivePointers === 1) {
        const now = performance.now();
        let gain = 1.0;
        if (acceleration) {
          const elapsed = now - pt.lastMoveTime;
          if (elapsed > 60) {
            const dt = Math.max(12, Math.min(35, elapsed));
            const dist = Math.hypot(rawDx, rawDy);
            gain = getGain(dist / dt);
            pt.history = [
              { t: now - dt, x: pt.lastX - rawDx, y: pt.lastY - rawDy },
              { t: now, x: e.clientX, y: e.clientY },
            ];
          } else {
            pt.history.push({ t: now, x: e.clientX, y: e.clientY });
            while (pt.history.length > 2 && (now - pt.history[0].t) > 45) {
              pt.history.shift();
            }
            const oldest = pt.history[0];
            const dt = now - oldest.t;
            if (dt > 0) {
              const dist = Math.hypot(e.clientX - oldest.x, e.clientY - oldest.y);
              gain = getGain(dist / dt);
            } else {
              gain = getGain(0);
            }
          }
          pt.lastMoveTime = now;
        }
        const moveDx = rawDx * gain * sensitivity, moveDy = rawDy * gain * sensitivity;
        // Keep <=6 px tap jitter buffered until movement intent (>6 px) is established, and defer initial moves briefly for 2-finger landings
        if (!isDragging && (!moved || now - pt.downTime < LANDING_GRACE_MS)) {
          initMoveDx += moveDx;
          initMoveDy += moveDy;
          if (!landingTimer && moved) {
            landingTimer = setTimeout(() => {
              landingTimer = null;
              if (destroyed || maxActivePointers !== 1 || activePointers.size !== 1 || (!moved && !isDragging)) {
                initMoveDx = 0; initMoveDy = 0;
                return;
              }
              if (initMoveDx !== 0 || initMoveDy !== 0) {
                queueMove(initMoveDx, initMoveDy);
                initMoveDx = 0; initMoveDy = 0;
              }
            }, Math.max(0, LANDING_GRACE_MS - (now - pt.downTime)));
          }
        } else {
          if (landingTimer) { clearTimeout(landingTimer); landingTimer = null; }
          const totalDx = initMoveDx + moveDx, totalDy = initMoveDy + moveDy;
          initMoveDx = 0; initMoveDy = 0;
          queueMove(totalDx, totalDy);
        }
      } else if (activePointers.size === 2) {
        if (isDragging) {
          isDragging = false;
          send({ type: 'mouseup' });
        }
        const byFingers = fingerScroll() && ![...activePointers.values()].some(p => p.isBar);
        if (byFingers !== scrollByFingers) { flushScroll(); scrollByFingers = byFingers; }
        const factorY = natural && !byFingers ? 1 : -1;
        const factorX = natural && !byFingers ? -1 : 1;
        // Two pointers concurrently fire pointermove; scale by 5 so total 2-finger sensitivity matches 1-finger scrollbar
        const scale = scrollSpeed * 5;
        const dxDelta = rawDx * scale * factorX;
        const dyDelta = rawDy * scale * factorY;

        cumScrollX += Math.abs(rawDx);
        cumScrollY += Math.abs(rawDy);

        if (!scrollAxis) {
          if (cumScrollX + cumScrollY > 3) {
            moved = true;
            if (cumScrollY >= cumScrollX * 1.25) scrollAxis = 'y';
            else if (cumScrollX >= cumScrollY * 1.25) scrollAxis = 'x';
            else scrollAxis = 'free';
          }
        } else if (scrollAxis === 'y') {
          if (Math.abs(rawDx) > Math.abs(rawDy) * 2.5 && Math.abs(rawDx) > 7) {
            scrollAxis = 'x';
            cumScrollX = Math.abs(rawDx);
            cumScrollY = 0;
          }
        } else if (scrollAxis === 'x') {
          if (Math.abs(rawDy) > Math.abs(rawDx) * 2.5 && Math.abs(rawDy) > 7) {
            scrollAxis = 'y';
            cumScrollY = Math.abs(rawDy);
            cumScrollX = 0;
          }
        }

        let sendX = 0, sendY = 0;
        if (scrollAxis === 'y') {
          sendY = dyDelta;
        } else if (scrollAxis === 'x') {
          sendX = dxDelta;
        } else {
          sendX = Math.abs(rawDx) >= 1.5 ? dxDelta : 0;
          sendY = Math.abs(rawDy) >= 1.5 ? dyDelta : 0;
        }
        queueScroll(sendX, sendY);
        recordScrollSample(sendX, sendY);
      }
    });

    const onPointerEnd = (e) => {
      e.stopPropagation(); e.preventDefault();
      try { pad.releasePointerCapture(e.pointerId); } catch (_) {}
      if (holdTimer) { clearTimeout(holdTimer); holdTimer = null; }
      if (e.type === 'pointercancel') {
        sequenceCancelled = true;
        scrollSamples.length = 0;
      }
      if (activePointers.size === 1 && maxActivePointers === 1) {
        if (landingTimer) { clearTimeout(landingTimer); landingTimer = null; }
        if ((moved || isDragging) && e.type !== 'pointercancel' && (initMoveDx !== 0 || initMoveDy !== 0)) {
          accDx += initMoveDx; accDy += initMoveDy;
        }
        initMoveDx = 0; initMoveDy = 0;
      }
      // a quick flick can lift in the frame of its last move: judge the fingers now, before the one that lifts is gone
      if (e.type === 'pointerup' && gestureBase && !gestureFired) checkGesture(true);
      const pt = activePointers.get(e.pointerId);
      const duration = pt ? performance.now() - pt.downTime : 9999;
      if (pt?.isBar) {
        if (scrollBarEl) scrollBarEl.classList.remove('is-scrolling');
        flushScroll();
      } else if (isDragging) {
        flushMove();
        send({ type: 'mouseup' });
        isDragging = false;
        tapFired = true;
        if (doubleTapDrag && !moved && maxActivePointers === 1 && duration < 300 && e.type !== 'pointercancel') {
          send({ type: 'click' });
          feel('click');
        }
      } else if (!moved && !tapFired && e.type !== 'pointercancel') {
        if (maxActivePointers === 1 && duration < 300) {
          if (doubleTapDrag) {
            lastTapUpTime = performance.now();
            pendingTapTimer = setTimeout(flushPendingTap, holdDuration);
            tapFired = true;
          } else {
            flushMove();
            send({ type: 'click' });
            feel('click');
            tapFired = true;
          }
        } else if (maxActivePointers === 2 && duration < 400) {
          flushMove();
          flushScroll();
          send({ type: 'rightClick' });
          feel('rightClick');
          tapFired = true;
        }
      }
      activePointers.delete(e.pointerId);
      rebase();
      if (activePointers.size < 2) {
        scrollAxis = null;
        cumScrollX = 0;
        cumScrollY = 0;
      }
      if (activePointers.size === 0) {
        const shouldCoast = !sequenceCancelled && e.type !== 'pointercancel' && !gestureFired && maxActivePointers === 2 && moved && !scrollByFingers;
        maxActivePointers = 0; moved = false; tapFired = false; sequenceCancelled = false;
        gestureFired = false; gestureBase = null; scrollSince = 0;
        if (scrollBarEl) scrollBarEl.classList.remove('is-scrolling');
        flushMove(); flushScroll();
        if (shouldCoast) startInertia();
        else scrollSamples.length = 0;
      }
    };

    pad.addEventListener('pointerup', onPointerEnd);
    pad.addEventListener('pointercancel', onPointerEnd);
    pad.addEventListener('touchstart', (e) => { e.stopPropagation(); e.preventDefault(); }, { passive: false });
    pad.addEventListener('touchmove', (e) => { e.stopPropagation(); e.preventDefault(); }, { passive: false });
    pad.addEventListener('touchend', (e) => { e.stopPropagation(); e.preventDefault(); }, { passive: false });
    pad.addEventListener('contextmenu', (e) => { e.preventDefault(); e.stopPropagation(); });

    return {
      update() {},
      destroy() {
        destroyed = true;
        moveScheduled = false;
        scrollScheduled = false;
        accScrollX = 0;
        accScrollY = 0;
        scrollAxis = null;
        cumScrollX = 0;
        cumScrollY = 0;
        clearPendingInitMove();
        cancelInertia();
        sequenceCancelled = false;
        if (holdTimer) clearTimeout(holdTimer);
        if (pendingTapTimer) { clearTimeout(pendingTapTimer); pendingTapTimer = null; }
        clearTimeout(gestureQuietTimer);
        if (isDragging) { send({ type: 'mouseup' }); isDragging = false; }
        link.close();
        activePointers.clear();
      }
    };
  }
};
