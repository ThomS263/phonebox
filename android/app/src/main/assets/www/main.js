// PhoneBox desk panel: core, pages, navigation and data from the agent. The widgets live in widgets/*.js;
// they import what they need from here, so this module must not run code that needs them while it loads
// (the start section at the end runs after every module has loaded).
import { designGrid, gridForViewport, hasUprightLayout, landscapePlace, placeWidget, portraitLayout, uprightPlace, UPRIGHT_COLS, UPRIGHT_ROWS, widgetsOnGrid } from './grid.js';
import { W, widgetDef, typeClass } from './registry.js';
import './appearance.js';
import { depthMotion } from './theme-depth.js';
import { refreshAccess, startBrowserPanel } from './browser.js';
import { cardEditActive, cardEditCheck, cardEditRebuilt, exitCardEdit, startCardEdit } from './card-edit.js';
import './tones.js';
import { batteryReminder } from './battery-reminder.js';
import { newYearFireworks } from './fireworks.js';
import { showFinishCard, closeTopFinishCard } from './finish-card.js';
import { watchOtherPcs } from './other-pcs.js';
import { notifyVoice, stopNotifyVoice } from './notify-voice.js';
import { activeQuotaWindow } from './quota-active-hours.js';
import { cached } from './widgets/helpers.js';
import './widgets/basic.js';
import { closeFolder, folderGlyph, isFolder, openFolder } from './folder.js';
import './widgets/stack.js';
import './widgets/time.js';
import './widgets/pc.js';
import './widgets/sky.js';
import './widgets/web.js';
import './widgets/photos.js';
import './widgets/controls.js';
import './widgets/console.js';
import './widgets/numpad/widget.js';
import './widgets/dictate.js';
import './widgets/camera.js';
import './widgets/spectrum.js';
import './widgets/games.js';
import './widgets/steam-library.js';
import './widgets/lyrics.js';
import './widgets/clipboard.js';
import './widgets/prayer-times.js';
import './widgets/slack.js';
import './widgets/trello.js';
import './widgets/gitea.js';
import './widgets/mail.js';
import './widgets/klipper.js';
import './widgets/github-stars.js';
import './widgets/hermes.js';
import './widgets/bambu.js';
import './widgets/octoprint.js';
import './widgets/truenas.js';
import './widgets/websites.js';
import './widgets/jellyfin.js';
import './widgets/isp.js';
import './widgets/lights.js';
import './widgets/computer-time.js';
import './widgets/pet.js';
import './widgets/phoneapps.js';
import './widgets/phone-queue.js';
import './widgets/ha-voice.js';
import './widgets/plugin.js';
import './widgets/basalt.js';

// PhoneBox desk panel. Pages are grids of widgets, designed in the agent's settings page.
// A phone is 12 × 6. A tablet keeps the 12 columns and adds rows, so the page holds more widgets.
// The panel talks to the PhoneBox agent through "/agent/*", which the Android shell proxies over USB
// (adb reverse) or Wi-Fi to the computer.

export const API = '/agent/api';
// The phone's native proxy only forwards requests that carry this header (or image GETs), so script in a sandboxed
// Custom HTML widget cannot reach the agent: adding the header to a cross-origin request needs a CORS preflight,
// which the proxy refuses. See MainActivity.fromPanel.
// A panel in a browser can stand for a device of its own (/panel/?device=monitor): the agent then gives it that device's
// pages and home page from Settings › Phones, as it does for each phone (the app sends its id itself). Same rule as the
// agent's for device ids: letters and digits, up to 32.
const DEVICE = (() => {
  try { const d = new URLSearchParams(location.search).get('device') || ''; return /^[A-Za-z0-9]{1,32}$/.test(d) ? d : ''; } catch (_) { return ''; }
})();
export const PANEL_HEADERS = { 'X-PhoneBox-Panel': '1', ...(DEVICE ? { 'X-PhoneBox-Device': DEVICE, 'X-PhoneBox-Model': 'Browser' } : {}) };
export const I18n = window.PhoneBoxI18n;
export const t = (key, vars) => (I18n ? I18n.t(key, vars) : key);
/** A panel literal translated by its English text (i18n.js PANEL); English when the language has no entry. */
export const tp = (text) => (I18n && I18n.tp ? I18n.tp(text) : text);
/** Fill {name} placeholders in the translated template in one pass so inserted values stay literal. */
export const tpv = (text, vars) => tp(text).replace(/\{([^{}]+)\}/g, (token, key) =>
  Object.prototype.propertyIsEnumerable.call(vars, key) ? String(vars[key]) : token);
/** A quota label or note the agent sends in English ("5-hour session", "Weekly · Opus", "Credits: 1,250"), in the panel
 *  language where it has the words; a model or group name in it stays as it is. */
export function quotaText(s) {
  if (!s || typeof s !== 'string') return s;
  const exact = tp(s);
  if (exact !== s) return exact;
  let m;
  if ((m = /^(.*?) · (.*)$/.exec(s))) return `${quotaText(m[1])} · ${m[2]}`;
  if ((m = /^(.*?) \((.*)\)$/.exec(s))) return `${quotaText(m[1])} (${m[2]})`;
  if ((m = /^(\d+(?:\.\d+)?)-hour$/.exec(s))) return tpv('{n}-hour', { n: m[1] });
  if ((m = /^(\d+)-day$/.exec(s))) return tpv('{n}-day', { n: m[1] });
  if ((m = /^Credits: (.*)$/.exec(s))) return tpv('Credits: {n}', { n: m[1] === 'unlimited' ? tp('unlimited') : m[1] });
  if ((m = /^\$(\d+(?:\.\d+)?) left$/.exec(s))) return tpv('${n} left', { n: m[1] });
  if ((m = /^Purchased \$(\d+(?:\.\d+)?)$/.exec(s))) return tpv('Purchased ${n}', { n: m[1] });
  return s;
}
export let LOCALE = I18n ? I18n.getLocale() : 'en-GB';
export const COLS = 12;
export const ROWS = 6;
export const $ = (id) => document.getElementById(id);
// The native bridge (window.Android) is in every frame, sandboxed widgets included, so each call carries a key that only
// the panel's own frames receive (MainActivity.bridgeKey). This wrapper adds it.
const BRIDGE = ['weatherLocation', 'battery', 'buzz', 'buzzAtStrength', 'haptic', 'is24Hour', 'pcs', 'connectionSettings', 'selectPc', 'forgetPc', 'setPcLook', 'setBrightness', 'setHomeScreen', 'setCallScreen', 'setOrientation',
  'setPinned', 'setVolumeKeys', 'graphics', 'setGraphics', 'setStandby', 'setHostLocked', 'setLanguage', 'transport', 'sensors', 'version', 'canListen', 'listen', 'stopListening', 'cancelListening', 'setBluetoothMic', 'trackpad', 'trackpadDrop', 'screenVideo', 'screenVideoPlace', 'screenVideoStop', 'clipboardText', 'setClipboardText', 'postClipboard', 'canWake', 'wakePc', 'openBridge', 'openPhoneMedia', 'phoneMedia', 'phoneMediaArt', 'phoneMediaControl', 'phoneMediaPlayers', 'phoneMediaPlayerIcon', 'selectPhoneMediaPlayer', 'openPhoneMediaPlayer', 'setPhoneMediaPlayerOrder', 'phoneQueue', 'phoneQueuePlay', 'phoneAudio', 'phoneVolume', 'phoneMute', 'openGitHubPullRequest', 'openGitHubPullRequestHost', 'openYouTubeVideo', 'nextAlarm', 'openAlarms', 'setTorch',
  'phoneApps', 'appInfo', 'appBadges', 'launchApp', 'updateApp', 'fromPlay', 'postHaVoice', 'cancelHaVoice', 'postOpencodeChat', 'cancelOpencodeChat', 'speakHaVoice', 'speakNotification', 'stopHaVoice', 'systemTheme', 'pluginRecovery', 'canMinimize', 'minimizePanel', 'watchOtherPcs'];
export const bridge = typeof Android === 'undefined' ? null : Object.fromEntries(BRIDGE.filter((m) => typeof Android[m] === 'function')
  .map((m) => [m, (...args) => Android[m](window.__phoneboxKey || '', ...args)]));
// Live preview inside the agent's layout editor: the layout comes from the editor (unsaved), not from the agent.
export const PREVIEW = new URLSearchParams(location.search).has('preview') && window.parent !== window;
// The browser panel (#41): this page in a browser on another device, served by the agent on its Wi-Fi port; not in the
// Android app (bridge), not in the iOS app (__phoneboxIOS), not the layout editor's preview and not the web demo
// (tools/pages/demo.js). See browser.js.
export const BROWSER = !bridge && window.__phoneboxIOS !== true && !PREVIEW && !window.PhoneBoxDemo;

/** Used until the agent has sent its settings once (first start without a connection). */
export const FALLBACK_PAGES = [{
  id: 'home', title: 'Home', icon: '🏠', enabled: true, widgets: [
    { id: 'clock', type: 'clock', x: 0, y: 0, w: 6, h: 4, options: {} },
    { id: 'media', type: 'media', x: 6, y: 0, w: 6, h: 4, options: {} },
    { id: 'cpu', type: 'stat', x: 0, y: 4, w: 3, h: 2, options: { metric: 'cpu' } },
    { id: 'gpu', type: 'stat', x: 3, y: 4, w: 3, h: 2, options: { metric: 'gpu' } },
    { id: 'ram', type: 'stat', x: 6, y: 4, w: 3, h: 2, options: { metric: 'ram' } },
    { id: 'net', type: 'stat', x: 9, y: 4, w: 3, h: 2, options: { metric: 'net' } },
  ],
}];

export const DEFAULT_CFG = {
  weather: { city: 'Tallinn', lat: 59.437, lon: 24.745, unit: 'celsius', model: '' },
  night: { enabled: true, start: '00:30', end: '07:30', brightness: 0.02 },
  display: { showSeconds: true, computerTimeZone: false, idleReturnSec: 90, vibrate: true, confirmHighRiskSecondTap: true, finishToast: true, finishToastSec: 3, finishStyle: 'banner', finishSound: false, approvalSound: false, notifySound: false, notifySpeak: false, tapSound: false, minimizeButton: false, finishTone: 'rising', approvalTone: 'beeps', notifyTone: 'beeps', notifyWith: 'both', finishSoundVolume: 70, volumeKeys: true, vibratePageWrap: true, otherPcsAsking: false, nightWhenUnreachable: false, unreachableNightDelayMin: 5, controlsSide: 'none', pageBar: 'dots', pageBarSide: 'bottom' },
  opencode: { alwaysCountdownSec: 10 },
  workBuddy: { alwaysCountdownSec: 10 },
  pages: FALLBACK_PAGES,
  shortcuts: [],
};

// Safe graphics (SafeGraphics.kt, safe-gfx.css): the app puts html.safe-gfx on the page itself when the phone's GPU driver has
// crashed it, or when the owner picked Graphics: Safe. This keeps the class in step with the app after a choice.
/** What the app says about graphics: {mode: 'auto' | 'hardware' | 'safe', safe, software, tripped}, or null outside an app that has it. */
function readGraphics() {
  try {
    const g = JSON.parse(bridge?.graphics?.() || 'null');
    return g && typeof g.mode === 'string' ? g : null;
  } catch (_) { return null; }
}
function applyGraphics(g) { if (g) document.documentElement.classList.toggle('safe-gfx', g.safe === true); }
if (!PREVIEW) applyGraphics(readGraphics());

// The offline copy of the layout ('cfg') is kept per paired computer, under its certificate fingerprint (the id the
// app gives it): a panel switched to a computer that does not answer must not show the previous computer's pages, whose
// web widgets and shortcuts lead to that other computer. The key follows the active computer at each read and write,
// not the one the panel was loaded for: a USB cable makes the plugged-in computer active without a reload. Where the
// bridge lists no paired computers (the browser panel, the layout editor's preview, the demo, an app not paired yet),
// there is one copy under 'cfg' as before.
const CFG_PREFIX = 'cfg:';
function activePcId() {
  if (!bridge?.pcs) return null;
  try {
    const pcs = JSON.parse(bridge.pcs());
    return Array.isArray(pcs) ? pcs.find((p) => p && p.active === true && typeof p.id === 'string' && p.id)?.id || null : null;
  } catch (_) { return null; }
}
const storeKey = (k) => { if (k !== 'cfg') return k; const id = activePcId(); return id ? CFG_PREFIX + id : k; };
/** Once per panel start: the single copy kept before goes to the computer that is active now, and the copies of
 * computers this phone no longer has (forgotten, Wi-Fi turned off on them, paired again with a new certificate) go. */
function sortCfgCopies() {
  if (PREVIEW || !bridge?.pcs) return;
  let pcs;
  try { pcs = JSON.parse(bridge.pcs()); } catch (_) { return; }
  if (!Array.isArray(pcs)) return;
  const ids = new Set(pcs.map((p) => p?.id).filter((id) => typeof id === 'string' && id));
  const active = pcs.find((p) => p?.active === true && ids.has(p.id))?.id;
  if (!active) return; // no list to go by (none paired, or a bridge that refused): keep everything
  try {
    const legacy = localStorage.getItem('cfg');
    if (legacy !== null) {
      localStorage.removeItem('cfg'); // first, so a nearly full storage has room for the move
      if (localStorage.getItem(CFG_PREFIX + active) === null) {
        try { localStorage.setItem(CFG_PREFIX + active, legacy); }
        catch (_) { localStorage.setItem('cfg', legacy); } // put back, so the next start tries again
      }
    }
    for (let i = localStorage.length - 1; i >= 0; i--) {
      const k = localStorage.key(i);
      if (k && k.startsWith(CFG_PREFIX) && !ids.has(k.slice(CFG_PREFIX.length))) localStorage.removeItem(k);
    }
  } catch (_) {}
}
sortCfgCopies();

let configCacheFailed = false;
let cfgStoredFor; // the key the layout was last stored under: another computer's copy is stored even when it is equal
export const store = {
  get(k, d) { try { const v = localStorage.getItem(storeKey(k)); return v ? JSON.parse(v) : d; } catch (_) { return d; } },
  set(k, v) {
    let ok = false;
    const key = storeKey(k);
    const text = JSON.stringify(v);
    try { localStorage.setItem(key, text); ok = true; } catch (_) {
      // no room: the texts kept for a faster start (i18n.js) go first
      try {
        if (localStorage.getItem('pb-texts') !== null) {
          localStorage.removeItem('pb-texts');
          localStorage.setItem(key, text);
          ok = true;
        }
      } catch (_) {}
    }
    if (k === 'cfg') {
      if (ok) cfgStoredFor = key;
      configCacheFailed = !ok;
      const warning = $('configCacheWarning');
      if (warning) warning.hidden = ok;
    }
    return ok;
  },
};

export let cfg = PREVIEW ? { ...DEFAULT_CFG, pages: [] } : { ...DEFAULT_CFG, ...store.get('cfg', {}) };
export let cfgVersion = null;
export function setCfgVersion(v) { if (v != null) cfgVersion = v; }
let configRequest = 0;
let appliedConfigRequest = 0;
let writeBarrier = 0; // config reads numbered below this started before the panel's own last write
export let online = null;
let offlineGeneration = 0;
export let lastTouch = Date.now();
export let lastUserTouch = 0;     // last real touch or key (rules wait a while after it)
let lastFrameTouch = 0;           // Custom HTML touches also pause rotation, but don't defer rule switches
export let wakeUntil = 0;
let hostLockedSent = false;      // what the standby code of the app was last told about the computer's lock
// The Bluetooth headset call link the app was last asked for (BluetoothMic.kt), and when. null until the first state:
// the app outlives a panel reload (switching computers), so the first state must always reach it, a false included.
let btMicSent = null, btMicAt = 0;
export let rulesPaused = null;    // unix ms until which the agent's rules are paused
export let nightOn = null;
let refreshBatteryReminder;
// AOD (#859): the night screen turned on by hand from the overview and kept until it is turned off, with a weather line.
// Only on the phone: kept in the WebView's storage, and a storage that can't be read means off.
export let aodOn = !PREVIEW && store.get('aod', false) === true;
let aodExitTimer = 0;
export let evSeq = null;          // last event seq the agent reported in a state (notifications, page switches…)
let evReplay = false;             // the agent restarted: the next poll replays the events it kept (from 0)
let evGen = 0;                    // bumped when a restart arms evReplay, so an answer already in flight cannot disarm a newer one
let stateTs = 0;                  // server ts of the newest state applied (a late response must not reset the events)
let stateTsAt = 0;                // when (on this phone's clock) the state carrying stateTs arrived
/** The computer's clock now, from the newest state's ts and the time since it arrived: an age taken against it does
 * not depend on the phone's clock being set right. Falls back to the phone's clock before the first state. */
export const agentClock = () => (stateTs && stateTsAt ? stateTs + (Date.now() - stateTsAt) : Date.now());
// How far the computer's clock is from the phone's, kept steady: a state that arrives late looks like a slow clock, so
// the largest difference is the right one, and a new one counts only when a second state agrees with it.
let clockSkew = 0, clockSkewSeen = null;
let clockZone = null;              // the computer's UTC offset in minutes, and the next change of it: { min, next: { at, min } }
let offsetSource = null;           // USB can switch computers without reloading the panel.
const observedOffsetChanges = [];  // Only changes advertised and then seen on the same computer.
const validOffset = (min) => Number.isInteger(min) && Math.abs(min) < 1440;
const validClockChange = (change) => Number.isSafeInteger(change?.at) && validOffset(change.min);
const startedAt = performance.now();
let clockKnown = false;            // the difference is settled: the states of this session agree on it
let clockKept = store.get('clock', null); // the last session's { skew, zone }, for the day before (or without) a state
function learnClock(s) {
  const now = Date.now(), seen = s.ts - now;
  if (Number.isFinite(seen)) {
    if (Math.abs(seen - clockSkew) <= 2000) clockSkew = Math.max(clockSkew, seen);
    else if (clockSkewSeen !== null && Math.abs(seen - clockSkewSeen) <= 2000) clockSkew = Math.max(seen, clockSkewSeen);
    if (Math.abs(seen - clockSkew) <= 2000) clockKnown = true;
    clockSkewSeen = seen;
  }
  const source = s.pc?.runId ?? s.host;
  const previous = clockZone?.next;
  if (source !== offsetSource || !validOffset(s.utcOffset)) observedOffsetChanges.length = 0;
  else if (clockZone?.min !== s.utcOffset) {
    if (validOffset(clockZone?.min) && validClockChange(previous) && previous.min === s.utcOffset && previous.at <= s.ts
      && previous.at > (observedOffsetChanges[observedOffsetChanges.length - 1]?.at ?? -Infinity)) {
      observedOffsetChanges.push({ at: previous.at, before: clockZone.min, min: previous.min });
      if (observedOffsetChanges.length > 32) observedOffsetChanges.shift();
    } else observedOffsetChanges.length = 0;
  }
  offsetSource = source;
  clockZone = Number.isFinite(s.utcOffset) ? { min: s.utcOffset, next: s.utcOffsetNext || null } : null;
  if (!clockKnown || PREVIEW) return;
  if (clockKept && Math.abs(clockKept.skew - clockSkew) <= 2000 && JSON.stringify(clockKept.zone) === JSON.stringify(clockZone)) return;
  store.set('clock', clockKept = { skew: clockSkew, zone: clockZone });
}
/** The current moment by the computer's clock when the phone's is more than a few seconds off, else by the phone's. */
export const clockNow = () => Date.now() + (Math.abs(clockSkew) > 5000 ? clockSkew : 0);
/**
 * A moment as the time of day to show: a Date for reading with the local getters (getHours, toLocaleDateString …) only.
 * With "Use the computer's time zone" on it reads as the computer's wall clock, so its getTime() is not the real moment;
 * two of them can still be compared with each other.
 */
export const wallTime = (ms) => zoneTime(ms, clockZone);
function zoneTime(ms, zone) {
  const d = new Date(ms);
  if (!zone || cfg.display?.computerTimeZone !== true) return d;
  const { min, next } = zone, offset = next && ms >= next.at ? next.min : min;
  if (offset === -d.getTimezoneOffset()) return d;
  const w = new Date(ms + offset * 60_000);
  return new Date(w.getUTCFullYear(), w.getUTCMonth(), w.getUTCDate(), w.getUTCHours(), w.getUTCMinutes(), w.getUTCSeconds(), w.getUTCMilliseconds());
}
export const wallNow = () => wallTime(clockNow());
/**
 * What starts again every day (checklist, counter, water, Pomodoro, Focus history) waits for the computer's clock: a phone
 * whose own is days off would start over on every reload. Without a computer it goes on after a while.
 */
export const dayReady = () => PREVIEW || clockKnown || performance.now() - startedAt > 20_000;
/** A moment of the phone's clock as the time that decides its day; before the first states by the last session's clock. */
export function dayTime(ms = Date.now()) {
  const { skew = 0, zone = null } = clockKnown ? { skew: clockSkew, zone: clockZone } : clockKept || {};
  return zoneTime(ms + (Math.abs(skew) > 5000 ? skew : 0), zone);
}
/** Today for what starts again every day, or null while it isn't known yet: nothing starts over then. */
export const dayToday = () => (dayReady() ? dayTime().toDateString() : null);
/** Minutes the times shown differ from the phone's: a widget that draws only on a change has it in its key. */
export const wallShift = () => Math.round((wallNow() - clockNow()) / 60_000);
const evSeen = new Set();         // event seqs already handled in this agent run (the stream and a poll can repeat one)
const evMark = (s) => { evSeen.add(s); if (evSeen.size > 400) evSeen.delete(evSeen.values().next().value); };
let evQueue = [];                 // live events held while a replay is armed — the backlog must apply before them
let evDrop = 0;                   // highest seq pushed out of a full evQueue (0 = none lost) — replay covers them or retries
const evDrain = () => {           // the backlog applied: release the held events in seq order
  for (const e of evQueue.sort((a, b) => a.seq - b.seq)) if (!evSeen.has(e.seq)) { evMark(e.seq); handleEvent(e); }
  evQueue = [];
};
let evPre = null;                 // stream events before the first state of a connection — that state picks the run first
const evOffer = (e) => {          // one event from the stream or a state answer: dedupe, then hold or dispatch
  if (typeof e.seq !== 'number' || evSeen.has(e.seq)) return;
  // a replay is armed: hold it so the backlog applies first — the drain sorts held and replayed events together
  if (evReplay) {
    if (!evQueue.some((q) => q.seq === e.seq)) evQueue.push(e);
    if (evQueue.length > 100) evDrop = Math.max(evDrop, evQueue.shift().seq);
  } else { evMark(e.seq); handleEvent(e); }
};
export let pushVersion = null;

/** Latest data from the agent and the web; widgets read from here. */
export const D = { state: null, quotas: null, llamaswap: null, work: null, procs: null, procsApp: null, push: {}, weather: null, calendar: null, notes: store.get('notes', []) };

export const HIST = 90;
export const hist = { cpu: [], gpu: [], ram: [], swap: [], vram: [], down: [], up: [], ping: [], gputemp: [], cputemp: [], hotspot: [], gpupower: [], gpuclock: [], cpupower: [], pcbattery: [], cpuclock: [], cpuclockavg: [] };
export const pushHist = (k, v) => { const a = hist[k]; a.push(v ?? 0); if (a.length > HIST) a.shift(); };
// the agent numbers its samples (pc.seq); a state sent again for a media or volume change carries the same one and
// adds no point, so the charts move once per sample. Agents before seq send none: every state adds a point, as before
let histSeq = null;
let histRunId = null;

// ---------------------------------------------------------------- helpers
/** fetch() to the panel's local/USB feed proxy when the phone cannot reach an allowed public HTTPS feed directly. */
export async function safeFetch(url, opts = {}) {
  try {
    return await fetch(url, opts);
  } catch (e) {
    if (!opts.signal?.aborted && typeof url === 'string' && url.startsWith('https://')) {
      return await fetch(`${API}/proxy?url=${encodeURIComponent(url)}`, {
        ...opts,
        headers: {
          ...(opts.headers || {}), ...PANEL_HEADERS,
          ...(/^https:\/\/(?:www\.cbr\.ru|api\.bcra\.gob\.ar|totoro\.banrep\.gov\.co)\//i.test(url)
            ? { 'X-PhoneBox-Timeout': '20000' } : {}),
        },
      });
    }
    throw e;
  }
}

// The open-on-pc endpoints answer 400 with the reason in the body; surface that text instead of a generic toast.
export async function openOnPc(path, timeout = 5000) {
  const ctl = new AbortController();
  const timer = setTimeout(() => ctl.abort(), timeout);
  try {
    const r = await fetch(API + path, { method: 'POST', cache: 'no-store', signal: ctl.signal,
      headers: { ...PANEL_HEADERS, 'X-PhoneBox-Timeout': String(timeout) } });
    if (!r.ok) {
      // the deadline must still be active while the refusal's body settles, or a stalled body hangs the call
      const j = await r.json().catch(() => ({}));
      throw new Error(j.error || 'HTTP ' + r.status);
    }
  } finally {
    clearTimeout(timer);
  }
}

// A browser paired as view only is refused every write: say why, once in a while, after the caller's own message.
let viewOnlyAt = 0, viewOnlyShown = 0;
async function viewOnlyNote() {
  const now = Date.now();
  if (now - viewOnlyAt < 4000) return;
  viewOnlyAt = now;
  // asked again: Settings may have changed this browser since the last check
  // (and no longer than this: without an answer the last one known counts)
  await Promise.race([refreshAccess(API, PANEL_HEADERS), new Promise((done) => setTimeout(done, 2500))]).catch(() => {});
  if (!window.__pbViewOnly) return;
  // it takes no message's place, whoever sent that one: it waits until the screen is free, and is dropped after 10 seconds
  const until = Date.now() + 10_000;
  const show = () => {
    if (!window.__pbViewOnly || Date.now() - viewOnlyShown < 4000 || Date.now() > until) return; // full control again meanwhile: nothing to say
    if ($('toast').classList.contains('on')) { setTimeout(show, 300); return; }
    viewOnlyShown = Date.now();
    toast(t('bp.viewOnly'), 'warn');
  };
  setTimeout(show, 120); // the caller's own message first
}

export async function api(path, method = 'GET', timeout = 2500) {
  const ctl = new AbortController();
  // The deadline rejects the caller itself instead of only aborting the request. Aborting is not enough: a body
  // that started arriving can leave the read pending after the signal fires, and a caller waiting on it never
  // reaches its own finally - that is what left the approval poll switched off for good.
  let timer;
  const deadline = new Promise((_, fail) => {
    timer = setTimeout(() => {
      ctl.abort();
      fail(new DOMException('timeout', 'AbortError'));
    }, timeout);
  });
  try {
    const work = (async () => {
      // the app's bridge waits as long as this call does (X-PhoneBox-Timeout), not its own 4 s (#720)
      // The same stalled code cache lookup affects fetch. Never extend the lifetime of a control action.
      const r = await fetch(API + path, { method, keepalive: !!window.__pbRecovered && method === 'GET',
        signal: ctl.signal, cache: 'no-store', headers: { ...PANEL_HEADERS, 'X-PhoneBox-Timeout': String(timeout) } });
      if (!r.ok) {
        if (BROWSER && r.status === 403 && method !== 'GET') viewOnlyNote();
        throw Object.assign(new Error('HTTP ' + r.status), { status: r.status });
      }
      const ct = r.headers.get('content-type') || '';
      // Awaited on purpose: the timer is cleared in finally, so returning the promise unawaited let a response that
      // sent its headers and then stalled hold the caller for good, past its own deadline.
      return ct.includes('json') ? await r.json() : await r.text();
    })();
    return await Promise.race([work, deadline]);
  } finally { clearTimeout(timer); }
}

export const haptic = () => { try { bridge && bridge.haptic(); } catch (_) {} tapClick(); };
/** Vibrates; false when it can't: no app around the panel, the night screen, or vibration switched off. */
export function buzz(pattern, strength = 0) {
  if (!bridge || nightOn || cfg.display?.vibrate === false) return false;
  try {
    if (strength && bridge.buzzAtStrength) bridge.buzzAtStrength(pattern, strength);
    else bridge.buzz(pattern);
    return true;
  } catch (_) { return false; }
}
const completionPatterns = new Map([['single', '0,70'], ['long', '0,240']]);
const completionStrengths = new Map([['soft', 35], ['medium', 65], ['strong', 100]]);
function buzzCompletion() {
  const d = cfg.display;
  buzz(completionPatterns.get(d?.finishVibrationPattern) ?? '0,70,110,70', completionStrengths.get(d?.finishVibrationStrength));
}
// One AudioContext for the whole panel: Chrome limits how many can be open, so a new one per chime would run out.
// It is suspended a second after the last tone, so a panel that runs all day doesn't keep an audio output open.
let chimeCtx = null, chimeIdle = 0, chimeSleepAt = 0;
// A resumed context reports "running" before its output plays: on a slow phone the output
// needs 0.3 to 0.4 s more, which swallowed a whole chime scheduled right away.
const CHIME_RESUME_LEAD = 0.4;
/**
 * Plays a sound made with Web Audio on the panel's one AudioContext. Silent on the night screen, like buzz().
 * schedule(ctx, lead) schedules the sound to start lead seconds after the context's clock and returns how long it
 * lasts, in seconds. onDropped() is called when the output did not wake in time and the sound was left out.
 */
export const playSound = (schedule, { awakeSec = 1, onlyIfAwake = false, onDropped } = {}) => {
  try {
    if (nightOn) return;
    const Ctx = window.AudioContext || window.webkitAudioContext;
    if (!Ctx) return;
    if (!chimeCtx) chimeCtx = new Ctx();
    const ctx = chimeCtx;
    // The output sleeps at the latest moment any sound asked for, so a chime right after a tap doesn't cut short the
    // awake window the tap opened (TAP_AWAKE_SEC).
    const sleepAfter = (sec) => {
      const now = performance.now();
      chimeSleepAt = Math.max(chimeSleepAt, now + sec * 1000);
      clearTimeout(chimeIdle);
      chimeIdle = setTimeout(() => {
        try { if (ctx.state === 'running' && ctx.suspend) { const r = ctx.suspend(); if (r && r.catch) r.catch(() => {}); } } catch (_) {}
      }, chimeSleepAt - now);
    };
    const play = (lead) => {
      try {
        const length = +schedule(ctx, lead) || 0;
        sleepAfter(lead + length + awakeSec);
      } catch (_) {}
    };
    if (ctx.state !== 'suspended') { play(0.02); return; }
    // A sound that is only right at once (a tap's click) is not played late: it wakes the output for the next one.
    if (onlyIfAwake) {
      clearTimeout(chimeIdle);
      const r = ctx.resume();
      const awake = () => sleepAfter(awakeSec);
      if (r && r.then) r.then(awake, () => {}); else awake();
      return;
    }
    // Suspended after the last sound, or made without a tap in a desktop browser (the phone's WebView allows
    // playback). The sound is scheduled only once it runs again, and later than usual. A resume
    // that takes seconds (a browser waiting for a tap) drops the sound; it would play long after its moment.
    clearTimeout(chimeIdle);
    const asked = performance.now();
    const resumed = () => {
      // the night screen may have come on while it waited: it stays quiet then too
      if (!nightOn && performance.now() - asked < 3000) { play(CHIME_RESUME_LEAD); return; }
      // dropped: let the output sleep again, as it would have after the sound
      sleepAfter(1);
      onDropped?.();
    };
    const r = ctx.resume();
    if (r && r.then) r.then(resumed, () => onDropped?.()); else resumed();
  } catch (_) {}
};
/**
 * A short tone for timers, made with Web Audio so the app needs no sound file. volume is a percentage (10–100); tone
 * is one of the names in tones.js, or, as the timers pass it, true for the rising three-note pattern and false for
 * two beeps.
 */
export const chime = (volume, tone = false) => {
  const name = tone === true ? 'rising' : tone === false ? 'beeps' : tone;
  playSound((ctx, lead) => PhoneBoxTones.play(ctx, name, volume, lead));
};
/** The tone chosen in Settings › Display for a sound ('finish', 'approval' or 'notify'), or the one it always had (#1210). */
export const soundTone = (sound) => PhoneBoxTones.pick(cfg.display?.[sound + 'Tone'], sound);

// A short click on every tap that gives haptic feedback, when Settings › Display › Tap sound is on. It rings at a
// third of the chimes' level, so a panel used all day isn't loud. A sleeping output takes 0.3 to 0.4 s to wake on a
// slow phone (CHIME_RESUME_LEAD), far too late for a click: the first tap after a quiet spell only wakes it, and it
// then stays awake for TAP_AWAKE_SEC so the taps that follow click on time.
const TAP_AWAKE_SEC = 20;
function tapClick() {
  if (cfg.display?.tapSound !== true) return;
  const peak = Math.min(100, Math.max(10, +cfg.display.finishSoundVolume || 70)) / 100 * 0.4 / 3;
  playSound((ctx, lead) => {
    const t = ctx.currentTime + lead;
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.type = 'triangle';
    osc.frequency.setValueAtTime(1800, t);
    gain.gain.setValueAtTime(0, t);
    gain.gain.linearRampToValueAtTime(peak, t + 0.002);
    gain.gain.exponentialRampToValueAtTime(0.0001, t + 0.03);
    osc.connect(gain);
    gain.connect(ctx.destination);
    osc.start(t);
    osc.stop(t + 0.035);
    return 0.035;
  }, { awakeSec: TAP_AWAKE_SEC, onlyIfAwake: true });
}

/** The panel's one AudioContext, made on first use; null without Web Audio. */
export const soundContext = () => {
  const Ctx = window.AudioContext || window.webkitAudioContext;
  if (!chimeCtx && Ctx) chimeCtx = new Ctx();
  return chimeCtx;
};
const customSounds = new Map();
/** Plays a decoded clip. onSource gets its source node right before it starts, to stop it later; false keeps it from starting. */
export const playBuffer = (buf, volume, onSource, onDropped) => {
  playSound((ctx, lead) => {
    const src = ctx.createBufferSource();
    const gain = ctx.createGain();
    src.buffer = buf;
    gain.gain.value = Math.min(100, Math.max(10, +volume || 60)) / 100;
    src.connect(gain);
    gain.connect(ctx.destination);
    if (onSource && onSource(src) === false) return 0;
    src.start(ctx.currentTime + lead);
    return buf.duration || 0;
  }, { onDropped });
};
/** Plays the user's uploaded clip for a sound ('finish', 'approval', 'notify') when present, falling back to its built-in tone (#1339). */
export const playConfiguredSound = (sound, volume, canPlay) => {
  const allowed = () => !nightOn && (!canPlay || canPlay());
  if (!allowed()) return;
  const rev = cfg.soundRevs?.[sound];
  if (!rev) { chime(volume, soundTone(sound)); return; }
  const cached = customSounds.get(sound);
  if (cached && cached.rev === rev && cached.buffer) { playBuffer(cached.buffer, volume); return; }
  const ctx = soundContext();
  if (!ctx) return;
  if (!cached || cached.rev !== rev) {
    const ctl = new AbortController();
    const timer = setTimeout(() => ctl.abort(), 2500);
    const deadline = new Promise((_, fail) => setTimeout(() => fail(new Error('timeout')), 2500));
    const work = fetch(`${API}/sound/${encodeURIComponent(sound)}?v=${encodeURIComponent(String(rev))}`, { headers: PANEL_HEADERS, signal: ctl.signal })
      .then((r) => (r.ok ? r.arrayBuffer() : Promise.reject(new Error('HTTP ' + r.status))))
      .then((ab) => ctx.decodeAudioData(ab))
      .then((buf) => {
        if (customSounds.get(sound)?.promise === promise) customSounds.set(sound, { rev, buffer: buf });
        return buf;
      });
    work.catch(() => {});
    const promise = Promise.race([work, deadline]).finally(() => clearTimeout(timer));
    promise.catch(() => { if (customSounds.get(sound)?.promise === promise) customSounds.delete(sound); });
    customSounds.set(sound, { rev, promise });
  }
  customSounds.get(sound).promise.then(
    (buf) => { if (allowed() && cfg.soundRevs?.[sound] === rev) playBuffer(buf, volume); },
    () => { if (allowed()) chime(volume, soundTone(sound)); }
  );
};
export const transport = () => { try { return bridge ? bridge.transport() : ''; } catch (_) { return ''; } };

/** h('div', 'cls', child, 'text', [more]) */
export function h(tag, cls, ...kids) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  for (const k of kids.flat(3)) if (k != null && k !== false) e.append(k.nodeType ? k : String(k));
  return e;
}

/** Built-in English text (a default widget title) marked lang="en": the panel's <html lang> follows the chosen
 *  language, and text-transform: uppercase would otherwise apply that language's case rules to English words
 *  (in Turkish "Notifications" becomes "NOTİFİCATİONS"). Titles the user typed are left as they are. */
export function en(text) {
  const e = document.createElement('span');
  // a title the panel language has a translation for is that language's text, not English
  const local = tp(text);
  if (local !== text) { e.textContent = local; return e; }
  e.lang = 'en';
  e.textContent = text;
  return e;
}

/* Interface icons: Lucide (https://lucide.dev), ISC license — a small inline set keeps the
   panel's chrome consistent across platforms and works fully offline. Icons are decorative
   (aria-hidden); the controls they sit in carry the accessible names.
   Lucide licence (ISC): Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022 as part of Feather (MIT).
   All other copyright (c) for Lucide are held by Lucide Contributors 2022.
   Permission to use, copy, modify, and/or distribute this software for any purpose with or without fee is hereby
   granted, provided that the above copyright notice and this permission notice appear in all copies. */
const ICONS = {
  x: 'M18 6 6 18M6 6l12 12',
  hourglass: 'M5 22h14M5 2h14M17 22v-4.172a2 2 0 0 0-.586-1.414L12 12l-4.414 4.414A2 2 0 0 0 7 17.828V22M7 2v4.172a2 2 0 0 0 .586 1.414L12 12l4.414-4.414A2 2 0 0 0 17 6.172V2',
  wifi: 'M12 20h.01M2 8.82a15 15 0 0 1 20 0M5 12.859a10 10 0 0 1 14 0M8.5 16.429a5 5 0 0 1 7 0',
  wifiOff: 'M8.5 16.5a5 5 0 0 1 7 0M2 8.82a15 15 0 0 1 4.17-2.65M10.66 5c4.01-.36 8.14.9 11.34 3.76M16.85 11.25a10 10 0 0 1 2.22 1.68M5 13a10 10 0 0 1 5.24-2.76M12 20h.01M2 2l20 20',
  warn: 'M10.29 3.86 1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0zM12 9v4M12 17h.01',
  check: 'M20 6 9 17l-5-5',
  err: 'M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM12 8v4M12 16h.01',
  info: 'M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM12 16v-4M12 8h.01',
  monitor: 'M2 3h20v14H2zM8 21h8M12 17v4',
  'mic-off': 'M12 2a3 3 0 0 0-3 3v6a3 3 0 0 0 6 0V5a3 3 0 0 0-3-3zM19 10v1a7 7 0 0 1-14 0v-1M12 18v4M8 22h8|M3 3l18 18',
  'headphone-off': 'M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3|M3 3l18 18',
  'log-out': 'M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4|M10 17l-5-5 5-5|M5 12h12',
  'chevron-down': 'm6 9 6 6 6-6',
  'chevron-right': 'm9 18 6-6-6-6',
  'arrow-left': 'M19 12H5|M12 19l-7-7 7-7',
  'screen-share': 'M13 3H4a2 2 0 0 0-2 2v10a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-3|M8 21h8|M12 17v4|M17 8l5-5|M17 3h5v5',
  'screen-share-off': 'M13 3H4a2 2 0 0 0-2 2v10a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-3|M8 21h8|M12 17v4|M22 3l-5 5|M17 3l5 5',
  'external-link': 'M15 3h6v6|M10 14L21 3|M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6',
  pause: 'M6 4h4v16H6zM14 4h4v16h-4z',
  play: 'M6 3l14 9-14 9V3z',
  mic: 'M12 2a3 3 0 0 0-3 3v6a3 3 0 0 0 6 0V5a3 3 0 0 0-3-3zM19 10v1a7 7 0 0 1-14 0v-1M12 18v4M8 22h8',
  'alarm-clock': 'M4 13a8 8 0 1 0 16 0a8 8 0 1 0 -16 0|M12 9v4l2 2|M5 3 2 6|m22 6-3-3|M6.38 18.7 4 21|M17.64 18.67 20 21',
  'app-window': 'M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-16a2 2 0 0 1 -2 -2v-12a2 2 0 0 1 2 -2z|M10 4v4|M2 8h20|M6 4v4',
  'arrow-left-right': 'M8 3 4 7l4 4|M4 7h16|m16 21 4-4-4-4|M20 17H4',
  'arrow-down': 'M12 5v14|m19 12-7 7-7-7',
  'arrow-up': 'm5 12 7-7 7 7|M12 19V5',
  'asterisk': 'M12 6v12|M17.196 9 6.804 15|m6.804 9 10.392 6',
  'battery': 'M4 7h12a2 2 0 0 1 2 2v6a2 2 0 0 1 -2 2h-12a2 2 0 0 1 -2 -2v-6a2 2 0 0 1 2 -2z|M22 11L22 13',
  'bed': 'M2 4v16|M2 8h18a2 2 0 0 1 2 2v10|M2 17h20|M6 8v9',
  'bell': 'M10.268 21a2 2 0 0 0 3.464 0|M3.262 15.326A1 1 0 0 0 4 17h16a1 1 0 0 0 .74-1.673C19.41 13.956 18 12.499 18 8A6 6 0 0 0 6 8c0 4.499-1.411 5.956-2.738 7.326',
  'bell-off': 'M10.268 21a2 2 0 0 0 3.464 0|M17 17H4a1 1 0 0 1-.74-1.673C4.59 13.956 6 12.499 6 8a6 6 0 0 1 .258-1.742|m2 2 20 20|M8.668 3.01A6 6 0 0 1 18 8c0 2.687.77 4.653 1.707 6.05',
  'bot': 'M12 8V4H8|M6 8h12a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2h-12a2 2 0 0 1 -2 -2v-8a2 2 0 0 1 2 -2z|M2 14h2|M20 14h2|M15 13v2|M9 13v2',
  'brush': 'm9.06 11.9 8.07-8.06a2.85 2.85 0 1 1 4.03 4.03l-8.06 8.08|M7.07 14.94c-1.66 0-3 1.35-3 3.02 0 1.33-2.5 1.52-2 2.02 1.08 1.1 2.49 2.02 4 2.02 2.2 0 4-1.8 4-4.04a3.01 3.01 0 0 0-3-3.02z',
  'clipboard': 'M9 2h6a1 1 0 0 1 1 1v2a1 1 0 0 1 -1 1h-6a1 1 0 0 1 -1 -1v-2a1 1 0 0 1 1 -1z|M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-12a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2h2',
  'zoom-out': 'M3 11a8 8 0 1 0 16 0a8 8 0 1 0 -16 0|M21 21L16.65 16.65|M8 11L14 11',
  'calculator': 'M6 2h12a2 2 0 0 1 2 2v16a2 2 0 0 1 -2 2h-12a2 2 0 0 1 -2 -2v-16a2 2 0 0 1 2 -2z|M8 6L16 6|M16 14L16 18|M16 10h.01|M12 10h.01|M8 10h.01|M12 14h.01|M8 14h.01|M12 18h.01|M8 18h.01',
  'calendar': 'M8 2v4|M16 2v4|M5 4h14a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2z|M3 10h18',
  'calendar-days': 'M8 2v4|M16 2v4|M5 4h14a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2z|M3 10h18|M8 14h.01|M12 14h.01|M16 14h.01|M8 18h.01|M12 18h.01|M16 18h.01',
  'camera': 'M14.5 4h-5L7 7H4a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V9a2 2 0 0 0-2-2h-3l-2.5-3z|M9 13a3 3 0 1 0 6 0a3 3 0 1 0 -6 0',
  'car': 'M19 17h2c.6 0 1-.4 1-1v-3c0-.9-.7-1.7-1.5-1.9C18.7 10.6 16 10 16 10s-1.3-1.4-2.2-2.3c-.5-.4-1.1-.7-1.8-.7H5c-.6 0-1.1.4-1.4.9l-1.4 2.9A3.7 3.7 0 0 0 2 12v4c0 .6.4 1 1 1h2|M5 17a2 2 0 1 0 4 0a2 2 0 1 0 -4 0|M9 17h6|M15 17a2 2 0 1 0 4 0a2 2 0 1 0 -4 0',
  'cat': 'M12 5c.67 0 1.35.09 2 .26 1.78-2 5.03-2.84 6.42-2.26 1.4.58-.42 7-.42 7 .57 1.07 1 2.24 1 3.44C21 17.9 16.97 21 12 21s-9-3-9-7.56c0-1.25.5-2.4 1-3.44 0 0-1.89-6.42-.5-7 1.39-.58 4.72.23 6.5 2.23A9.04 9.04 0 0 1 12 5Z|M8 14v.5|M16 14v.5|M11.25 16.25h1.5L12 17l-.75-.75Z',
  'chart-column': 'M3 3v16a2 2 0 0 0 2 2h16|M18 17V9|M13 17V5|M8 17v-3',
  'circle-check': 'M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0|m9 12 2 2 4-4',
  'circle-dot': 'M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0|M11 12a1 1 0 1 0 2 0a1 1 0 1 0 -2 0',
  'circle-x': 'M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0|m15 9-6 6|m9 9 6 6',
  'clapperboard': 'M20.2 6 3 11l-.9-2.4c-.3-1.1.3-2.2 1.3-2.5l13.5-4c1.1-.3 2.2.3 2.5 1.3Z|m6.2 5.3 3.1 3.9|m12.4 3.4 3.1 4|M3 11h18v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z',
  'clock': 'M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0|M12 6L12 12L16 14',
  'clock-10': 'M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0|M12 6L12 12L8 10',
  'cloud-fog': 'M4 14.899A7 7 0 1 1 15.71 8h1.79a4.5 4.5 0 0 1 2.5 8.242|M16 17H7|M17 21H9',
  'cloud-lightning': 'M6 16.326A7 7 0 1 1 15.71 8h1.79a4.5 4.5 0 0 1 .5 8.973|m13 12-3 5h4l-3 5',
  'cloud-rain': 'M4 14.899A7 7 0 1 1 15.71 8h1.79a4.5 4.5 0 0 1 2.5 8.242|M16 14v6|M8 14v6|M12 16v6',
  'cloud-snow': 'M4 14.899A7 7 0 1 1 15.71 8h1.79a4.5 4.5 0 0 1 2.5 8.242|M8 15h.01|M8 19h.01|M12 17h.01|M12 21h.01|M16 15h.01|M16 19h.01',
  'cloud-sun': 'M12 2v2|m4.93 4.93 1.41 1.41|M20 12h2|m19.07 4.93-1.41 1.41|M15.947 12.65a4 4 0 0 0-5.925-4.128|M13 22H7a5 5 0 1 1 4.9-6H13a3 3 0 0 1 0 6Z',
  'cloud-sun-rain': 'M12 2v2|m4.93 4.93 1.41 1.41|M20 12h2|m19.07 4.93-1.41 1.41|M15.947 12.65a4 4 0 0 0-5.925-4.128|M3 20a5 5 0 1 1 8.9-4H13a3 3 0 0 1 2 5.24|M11 20v2|M7 19v2',
  'cloudy': 'M17.5 21H9a7 7 0 1 1 6.71-9h1.79a4.5 4.5 0 1 1 0 9Z|M22 10a3 3 0 0 0-3-3h-2.207a5.502 5.502 0 0 0-10.702.5',
  'coffee': 'M10 2v2|M14 2v2|M16 8a1 1 0 0 1 1 1v8a4 4 0 0 1-4 4H7a4 4 0 0 1-4-4V9a1 1 0 0 1 1-1h14a4 4 0 1 1 0 8h-1|M6 2v2',
  'coins': 'M2 8a6 6 0 1 0 12 0a6 6 0 1 0 -12 0|M18.09 10.37A6 6 0 1 1 10.34 18|M7 6h1v4|m16.71 13.88.7.71-2.82 2.82',
  'container': 'M22 7.7c0-.6-.4-1.2-.8-1.5l-6.3-3.9a1.72 1.72 0 0 0-1.7 0l-10.3 6c-.5.2-.9.8-.9 1.4v6.6c0 .5.4 1.2.8 1.5l6.3 3.9a1.72 1.72 0 0 0 1.7 0l10.3-6c.5-.3.9-1 .9-1.5Z|M10 21.9V14L2.1 9.1|m10 14 11.9-6.9|M14 19.8v-8.1|M18 17.5V9.4',
  'cpu': 'M12 20v2|M12 2v2|M17 20v2|M17 2v2|M2 12h2|M2 17h2|M2 7h2|M20 12h2|M20 17h2|M20 7h2|M7 20v2|M7 2v2|M6 4h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z|M9 8h6a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z',
  'door-open': 'M13 4h3a2 2 0 0 1 2 2v14|M2 20h3|M13 20h9|M10 12v.01|M13 4.562v16.157a1 1 0 0 1-1.242.97L5 20V5.562a2 2 0 0 1 1.515-1.94l4-1A2 2 0 0 1 13 4.561Z',
  'droplet': 'M12 22a7 7 0 0 0 7-7c0-2-1-3.9-3-5.5s-3.5-4-4-6.5c-.5 2.5-2 4.9-4 6.5C6 11.1 5 13 5 15a7 7 0 0 0 7 7z',
  'egg-fried': 'M8 12.5a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0|M3 8c0-3.5 2.5-6 6.5-6 5 0 4.83 3 7.5 5s5 2 5 6c0 4.5-2.5 6.5-7 6.5-2.5 0-2.5 2.5-6 2.5s-7-2-7-5.5c0-3 1.5-3 1.5-5C3.5 10 3 9 3 8Z',
  'eye': 'M2.062 12.348a1 1 0 0 1 0-.696 10.75 10.75 0 0 1 19.876 0 1 1 0 0 1 0 .696 10.75 10.75 0 0 1-19.876 0|M9 12a3 3 0 1 0 6 0a3 3 0 1 0 -6 0',
  'fan': 'M10.827 16.379a6.082 6.082 0 0 1-8.618-7.002l5.412 1.45a6.082 6.082 0 0 1 7.002-8.618l-1.45 5.412a6.082 6.082 0 0 1 8.618 7.002l-5.412-1.45a6.082 6.082 0 0 1-7.002 8.618l1.45-5.412Z|M12 12v.01',
  'flame': 'M8.5 14.5A2.5 2.5 0 0 0 11 12c0-1.38-.5-2-1-3-1.072-2.143-.224-4.054 2-6 .5 2.5 2 4.9 4 6.5 2 1.6 3 3.5 3 5.5a7 7 0 1 1-14 0c0-1.153.433-2.294 1-3a2.5 2.5 0 0 0 2.5 2.5z',
  'flask-conical': 'M14 2v6a2 2 0 0 0 .245.96l5.51 10.08A2 2 0 0 1 18 22H6a2 2 0 0 1-1.755-2.96l5.51-10.08A2 2 0 0 0 10 8V2|M6.453 15h11.094|M8.5 2h7',
  'flower-2': 'M12 5a3 3 0 1 1 3 3m-3-3a3 3 0 1 0-3 3m3-3v1M9 8a3 3 0 1 0 3 3M9 8h1m5 0a3 3 0 1 1-3 3m3-3h-1m-2 3v-1|M10 8a2 2 0 1 0 4 0a2 2 0 1 0 -4 0|M12 10v12|M12 22c4.2 0 7-1.667 7-5-4.2 0-7 1.667-7 5Z|M12 22c-4.2 0-7-1.667-7-5 4.2 0 7 1.667 7 5Z',
  'folder': 'M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z',
  'footprints': 'M4 16v-2.38C4 11.5 2.97 10.5 3 8c.03-2.72 1.49-6 4.5-6C9.37 2 10 3.8 10 5.5c0 3.11-2 5.66-2 8.68V16a2 2 0 1 1-4 0Z|M20 20v-2.38c0-2.12 1.03-3.12 1-5.62-.03-2.72-1.49-6-4.5-6C14.63 6 14 7.8 14 9.5c0 3.11 2 5.66 2 8.68V20a2 2 0 1 0 4 0Z|M16 17h4|M4 13h4',
  'gamepad-2': 'M6 11L10 11|M8 9L8 13|M15 12L15.01 12|M18 10L18.01 10|M17.32 5H6.68a4 4 0 0 0-3.978 3.59c-.006.052-.01.101-.017.152C2.604 9.416 2 14.456 2 16a3 3 0 0 0 3 3c1 0 1.5-.5 2-1l1.414-1.414A2 2 0 0 1 9.828 16h4.344a2 2 0 0 1 1.414.586L17 18c.5.5 1 1 2 1a3 3 0 0 0 3-3c0-1.545-.604-6.584-.685-7.258-.007-.05-.011-.1-.017-.151A4 4 0 0 0 17.32 5z',
  'github': 'M15 22v-4a4.8 4.8 0 0 0-1-3.5c3 0 6-2 6-5.5.08-1.25-.27-2.48-1-3.5.28-1.15.28-2.35 0-3.5 0 0-1 0-3 1.5-2.64-.5-5.36-.5-8 0C6 2 5 2 5 2c-.3 1.15-.3 2.35 0 3.5A5.403 5.403 0 0 0 4 9c0 3.5 3 5.5 6 5.5-.39.49-.68 1.05-.85 1.65-.17.6-.22 1.23-.15 1.85v4|M9 18c-4.51 2-5-2-7-2',
  'globe': 'M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0|M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20|M2 12h20',
  'hand': 'M18 11V6a2 2 0 0 0-2-2a2 2 0 0 0-2 2|M14 10V4a2 2 0 0 0-2-2a2 2 0 0 0-2 2v2|M10 10.5V6a2 2 0 0 0-2-2a2 2 0 0 0-2 2v8|M18 8a2 2 0 1 1 4 0v6a8 8 0 0 1-8 8h-2c-2.8 0-4.5-.86-5.99-2.34l-3.6-3.6a2 2 0 0 1 2.83-2.82L7 15',
  'hard-drive': 'M22 12L2 12|M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z|M6 16L6.01 16|M10 16L10.01 16',
  'hash': 'M4 9L20 9|M4 15L20 15|M10 3L8 21|M16 3L14 21',
  'headphones': 'M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3',
  'house': 'M15 21v-8a1 1 0 0 0-1-1h-4a1 1 0 0 0-1 1v8|M3 10a2 2 0 0 1 .709-1.528l7-5.999a2 2 0 0 1 2.582 0l7 5.999A2 2 0 0 1 21 10v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z',
  'image': 'M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2z|M7 9a2 2 0 1 0 4 0a2 2 0 1 0 -4 0|m21 15-3.086-3.086a2 2 0 0 0-2.828 0L6 21',
  'keyboard': 'M10 8h.01|M12 12h.01|M14 8h.01|M16 12h.01|M18 8h.01|M6 8h.01|M7 16h10|M8 12h.01|M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-16a2 2 0 0 1 -2 -2v-12a2 2 0 0 1 2 -2z',
  'laptop': 'M20 16V7a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v9m16 0H4m16 0 1.28 2.55a1 1 0 0 1-.9 1.45H3.62a1 1 0 0 1-.9-1.45L4 16',
  'leaf': 'M11 20A7 7 0 0 1 9.8 6.1C15.5 5 17 4.48 19 2c1 2 2 4.18 2 8 0 5.5-4.78 10-10 10Z|M2 21c0-3 1.85-5.36 5.08-6C9.5 14.52 12 13 13 12',
  'lightbulb': 'M15 14c.2-1 .7-1.7 1.5-2.5 1-.9 1.5-2.2 1.5-3.5A6 6 0 0 0 6 8c0 1 .2 2.2 1.5 3.5.7.7 1.3 1.5 1.5 2.5|M9 18h6|M10 22h4',
  'lock': 'M5 11h14a2 2 0 0 1 2 2v7a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-7a2 2 0 0 1 2 -2z|M7 11V7a5 5 0 0 1 10 0v4',
  'lock-open': 'M5 11h14a2 2 0 0 1 2 2v7a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-7a2 2 0 0 1 2 -2z|M7 11V7a5 5 0 0 1 9.9-1',
  'mail': 'M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-16a2 2 0 0 1 -2 -2v-12a2 2 0 0 1 2 -2z|m22 7-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7',
  'mailbox': 'M22 17a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V9.5C2 7 4 5 6.5 5H18c2.2 0 4 1.8 4 4v8Z|M15 9L18 9L18 11|M6.5 5C9 5 11 7 11 9.5V17a2 2 0 0 1-2 2|M6 10L7 10',
  'message-square': 'M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z',
  'memory-stick': 'M6 19v-3|M10 19v-3|M14 19v-3|M18 19v-3|M8 11V9|M16 11V9|M12 11V9|M2 15h20|M2 7a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v1.1a2 2 0 0 0 0 3.837V17a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2v-5.1a2 2 0 0 0 0-3.837Z',
  'minus': 'M5 12h14',
  'moon': 'M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z',
  'mouse': 'M12 2h0a7 7 0 0 1 7 7v6a7 7 0 0 1 -7 7h-0a7 7 0 0 1 -7 -7v-6a7 7 0 0 1 7 -7z|M12 6v4',
  'music': 'M9 18V5l12-2v13|M3 18a3 3 0 1 0 6 0a3 3 0 1 0 -6 0|M15 16a3 3 0 1 0 6 0a3 3 0 1 0 -6 0',
  'network': 'M17 16h4a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1z|M3 16h4a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1H3a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1z|M10 2h4a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1V3a1 1 0 0 1 1-1z|M5 16v-3a1 1 0 0 1 1-1h12a1 1 0 0 1 1 1v3|M12 12V8',
  'newspaper': 'M4 22h16a2 2 0 0 0 2-2V4a2 2 0 0 0-2-2H8a2 2 0 0 0-2 2v16a2 2 0 0 1-2 2Zm0 0a2 2 0 0 1-2-2v-9c0-1.1.9-2 2-2h2|M18 14h-8|M15 18h-5|M10 6h8v4h-8V6Z',
  'notebook-pen': 'M13.4 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-7.4|M2 6h4|M2 10h4|M2 14h4|M2 18h4|M21.378 5.626a1 1 0 1 0-3.004-3.004l-5.01 5.012a2 2 0 0 0-.506.854l-.837 2.87a.5.5 0 0 0 .62.62l2.87-.837a2 2 0 0 0 .854-.506z',
  'package': 'M11 21.73a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73z|M12 22V12|m3.3 7 7.703 4.734a2 2 0 0 0 1.994 0L20.7 7|m7.5 4.27 9 5.15',
  'pen': 'M21.174 6.812a1 1 0 0 0-3.986-3.987L3.842 16.174a2 2 0 0 0-.5.83l-1.321 4.352a.5.5 0 0 0 .623.622l4.353-1.32a2 2 0 0 0 .83-.497z',
  'person-standing': 'M11 5a1 1 0 1 0 2 0a1 1 0 1 0 -2 0|m9 20 3-6 3 6|m6 8 6 2 6-2|M12 10v4',
  'phone': 'M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92z',
  'plug': 'M12 22v-5|M9 8V2|M15 8V2|M18 8v5a4 4 0 0 1-4 4h-4a4 4 0 0 1-4-4V8Z',
  'plus': 'M5 12h14|M12 5v14',
  'printer': 'M6 18H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2|M6 9V3a1 1 0 0 1 1-1h10a1 1 0 0 1 1 1v6|M7 14h10a1 1 0 0 1 1 1v6a1 1 0 0 1 -1 1h-10a1 1 0 0 1 -1 -1v-6a1 1 0 0 1 1 -1z',
  'radio': 'M4.9 19.1C1 15.2 1 8.8 4.9 4.9|M7.8 16.2c-2.3-2.3-2.3-6.1 0-8.5|M10 12a2 2 0 1 0 4 0a2 2 0 1 0 -4 0|M16.2 7.8c2.3 2.3 2.3 6.1 0 8.5|M19.1 4.9C23 8.8 23 15.1 19.1 19',
  'radio-tower': 'M4.9 16.1C1 12.2 1 5.8 4.9 1.9|M7.8 4.7a6.14 6.14 0 0 0-.8 7.5|M10 9a2 2 0 1 0 4 0a2 2 0 1 0 -4 0|M16.2 4.8c2 2 2.26 5.11.8 7.47|M19.1 1.9a9.96 9.96 0 0 1 0 14.1|M9.5 18h5|m8 22 4-11 4 11',
  'rocket': 'M4.5 16.5c-1.5 1.26-2 5-2 5s3.74-.5 5-2c.71-.84.7-2.13-.09-2.91a2.18 2.18 0 0 0-2.91-.09z|m12 15-3-3a22 22 0 0 1 2-3.95A12.88 12.88 0 0 1 22 2c0 2.72-.78 7.5-6 11a22.35 22.35 0 0 1-4 2z|M9 12H4s.55-3.03 2-4c1.62-1.08 5 0 5 0|M12 15v5s3.03-.55 4-2c1.08-1.62 0-5 0-5',
  'scissors': 'M3 6a3 3 0 1 0 6 0a3 3 0 1 0 -6 0|M8.12 8.12 12 12|M20 4 8.12 15.88|M3 18a3 3 0 1 0 6 0a3 3 0 1 0 -6 0|M14.8 14.8 20 20',
  'scroll-text': 'M15 12h-5|M15 8h-5|M19 17V5a2 2 0 0 0-2-2H4|M8 21h12a2 2 0 0 0 2-2v-1a1 1 0 0 0-1-1H11a1 1 0 0 0-1 1v1a2 2 0 1 1-4 0V5a2 2 0 1 0-4 0v2a1 1 0 0 0 1 1h3',
  'settings': 'M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z|M9 12a3 3 0 1 0 6 0a3 3 0 1 0 -6 0',
  'shower-head': 'm4 4 2.5 2.5|M13.5 6.5a4.95 4.95 0 0 0-7 7|M15 5 5 15|M14 17v.01|M10 16v.01|M13 13v.01|M16 10v.01|M11 20v.01|M17 14v.01|M20 11v.01',
  'signal': 'M2 20h.01|M7 20v-4|M12 20v-8|M17 20V8|M22 4v16',
  'skip-back': 'M19 20L9 12L19 4L19 20z|M5 19L5 5',
  'skip-forward': 'M5 4L15 12L5 20L5 4z|M19 5L19 19',
  'sliders-horizontal': 'M21 4L14 4|M10 4L3 4|M21 12L12 12|M8 12L3 12|M21 20L16 20|M12 20L3 20|M14 2L14 6|M8 10L8 14|M16 18L16 22',
  'smartphone': 'M7 2h10a2 2 0 0 1 2 2v16a2 2 0 0 1 -2 2h-10a2 2 0 0 1 -2 -2v-16a2 2 0 0 1 2 -2z|M12 18h.01',
  'snowflake': 'M2 12L22 12|M12 2L12 22|m20 16-4-4 4-4|m4 8 4 4-4 4|m16 4-4 4-4-4|m8 20 4-4 4 4',
  'sofa': 'M20 9V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v3|M2 16a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-5a2 2 0 0 0-4 0v1.5a.5.5 0 0 1-.5.5h-11a.5.5 0 0 1-.5-.5V11a2 2 0 0 0-4 0z|M4 18v2|M20 18v2|M12 4v9',
  'sprout': 'M7 20h10|M10 20c5.5-2.5.8-6.4 3-10|M9.5 9.4c1.1.8 1.8 2.2 2.3 3.7-2 .4-3.5.4-4.8-.3-1.2-.6-2.3-1.9-3-4.2 2.8-.5 4.4 0 5.5.8z|M14.1 6a7 7 0 0 0-1.1 4c1.9-.1 3.3-.6 4.3-1.4 1-1 1.6-2.3 1.7-4.6-2.7.1-4 1-4.9 2z',
  'square': 'M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2z',
  'star': 'M11.525 2.295a.53.53 0 0 1 .95 0l2.31 4.679a2.123 2.123 0 0 0 1.595 1.16l5.166.756a.53.53 0 0 1 .294.904l-3.736 3.638a2.123 2.123 0 0 0-.611 1.878l.882 5.14a.53.53 0 0 1-.771.56l-4.618-2.428a2.122 2.122 0 0 0-1.973 0L6.396 21.01a.53.53 0 0 1-.77-.56l.881-5.139a2.122 2.122 0 0 0-.611-1.879L2.16 9.795a.53.53 0 0 1 .294-.906l5.165-.755a2.122 2.122 0 0 0 1.597-1.16z',
  'sun': 'M8 12a4 4 0 1 0 8 0a4 4 0 1 0 -8 0|M12 2v2|M12 20v2|m4.93 4.93 1.41 1.41|m17.66 17.66 1.41 1.41|M2 12h2|M20 12h2|m6.34 17.66-1.41 1.41|m19.07 4.93-1.41 1.41',
  'sunrise': 'M12 2v8|m4.93 10.93 1.41 1.41|M2 18h2|M20 18h2|m19.07 10.93-1.41 1.41|M22 22H2|m8 6 4-4 4 4|M16 18a4 4 0 0 0-8 0',
  'target': 'M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0|M6 12a6 6 0 1 0 12 0a6 6 0 1 0 -12 0|M10 12a2 2 0 1 0 4 0a2 2 0 1 0 -4 0',
  'thermometer': 'M14 4v10.54a4 4 0 1 1-4 0V4a2 2 0 0 1 4 0Z',
  'timer': 'M10 2L14 2|M12 14L15 11|M4 14a8 8 0 1 0 16 0a8 8 0 1 0 -16 0',
  'trending-up': 'M22 7L13.5 15.5L8.5 10.5L2 17|M16 7L22 7L22 13',
  'tv': 'M4 7h16a2 2 0 0 1 2 2v11a2 2 0 0 1 -2 2h-16a2 2 0 0 1 -2 -2v-11a2 2 0 0 1 2 -2z|M17 2L12 7L7 2',
  'type': 'M4 7L4 4L20 4L20 7|M9 20L15 20|M12 4L12 20',
  'user': 'M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2|M8 7a4 4 0 1 0 8 0a4 4 0 1 0 -8 0',
  'vibrate': 'm2 8 2 2-2 2 2 2-2 2|m22 8-2 2 2 2-2 2 2 2|M9 5h6a1 1 0 0 1 1 1v12a1 1 0 0 1 -1 1h-6a1 1 0 0 1 -1 -1v-12a1 1 0 0 1 1 -1z',
  'video': 'm16 13 5.223 3.482a.5.5 0 0 0 .777-.416V7.87a.5.5 0 0 0-.752-.432L16 10.5|M4 6h10a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2h-10a2 2 0 0 1 -2 -2v-8a2 2 0 0 1 2 -2z',
  'volume-2': 'M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z|M16 9a5 5 0 0 1 0 6|M19.364 18.364a9 9 0 0 0 0-12.728',
  'volume-x': 'M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z|M22 9L16 15|M16 9L22 15',
  'washing-machine': 'M3 6h3|M17 6h.01|M5 2h14a2 2 0 0 1 2 2v16a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-16a2 2 0 0 1 2 -2z|M7 13a5 5 0 1 0 10 0a5 5 0 1 0 -10 0|M12 18a2.5 2.5 0 0 0 0-5 2.5 2.5 0 0 1 0-5',
  'wind': 'M12.8 19.6A2 2 0 1 0 14 16H2|M17.5 8a2.5 2.5 0 1 1 2 4H2|M9.8 4.4A2 2 0 1 1 11 8H2',
  'wrench': 'M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.77-3.77a6 6 0 0 1-7.94 7.94l-6.91 6.91a2.12 2.12 0 0 1-3-3l6.91-6.91a6 6 0 0 1 7.94-7.94l-3.76 3.76z',
  'zap': 'M4 14a1 1 0 0 1-.78-1.63l9.9-10.2a.5.5 0 0 1 .86.46l-1.92 6.02A1 1 0 0 0 13 10h7a1 1 0 0 1 .78 1.63l-9.9 10.2a.5.5 0 0 1-.86-.46l1.92-6.02A1 1 0 0 0 11 14z',
  'flag': 'M4 15s1-1 4-1 5 2 8 2 4-1 4-1V3s-1 1-4 1-5-2-8-2-4 1-4 1z|M4 22L4 15',
  'rotate-ccw': 'M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8|M3 3v5h5',
  'calendar-range': 'M5 4h14a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2z|M16 2v4|M3 10h18|M8 2v4|M17 14h-6|M13 18H7|M7 14h.01|M17 18h.01',
  'compass': 'm16.24 7.76-1.804 5.411a2 2 0 0 1-1.265 1.265L7.76 16.24l1.804-5.411a2 2 0 0 1 1.265-1.265z|M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0',
  'fast-forward': 'M13 19L22 12L13 5L13 19z|M2 19L11 12L2 5L2 19z',
  'folder-open': 'm6 14 1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2',
  'folders': 'M20 17a2 2 0 0 0 2-2V9a2 2 0 0 0-2-2h-3.9a2 2 0 0 1-1.69-.9l-.81-1.2a2 2 0 0 0-1.67-.9H8a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2Z|M2 8v11a2 2 0 0 0 2 2h14',
  'music-2': 'M4 18a4 4 0 1 0 8 0a4 4 0 1 0 -8 0|M12 18V2l7 4',
  'palette': 'M13 6.5a0.5 0.5 0 1 0 1 0a0.5 0.5 0 1 0 -1 0|M17 10.5a0.5 0.5 0 1 0 1 0a0.5 0.5 0 1 0 -1 0|M8 7.5a0.5 0.5 0 1 0 1 0a0.5 0.5 0 1 0 -1 0|M6 12.5a0.5 0.5 0 1 0 1 0a0.5 0.5 0 1 0 -1 0|M12 2C6.5 2 2 6.5 2 12s4.5 10 10 10c.926 0 1.648-.746 1.648-1.688 0-.437-.18-.835-.437-1.125-.29-.289-.438-.652-.438-1.125a1.64 1.64 0 0 1 1.668-1.668h1.996c3.051 0 5.555-2.503 5.555-5.554C21.965 6.012 17.461 2 12 2z',
  'piano': 'M18.5 8c-1.4 0-2.6-.8-3.2-2A6.87 6.87 0 0 0 2 9v11a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-8.5C22 9.6 20.4 8 18.5 8|M2 14h20|M6 14v4|M10 14v4|M14 14v4|M18 14v4',
  'projector': 'M5 7 3 5|M9 6V3|m13 7 2-2|M6 13a3 3 0 1 0 6 0a3 3 0 1 0 -6 0|M11.83 12H20a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2v-4a2 2 0 0 1 2-2h2.17|M16 16h2',
  'puzzle': 'M15.39 4.39a1 1 0 0 0 1.68-.474 2.5 2.5 0 1 1 3.014 3.015 1 1 0 0 0-.474 1.68l1.683 1.682a2.414 2.414 0 0 1 0 3.414L19.61 15.39a1 1 0 0 1-1.68-.474 2.5 2.5 0 1 0-3.014 3.015 1 1 0 0 1 .474 1.68l-1.683 1.682a2.414 2.414 0 0 1-3.414 0L8.61 19.61a1 1 0 0 0-1.68.474 2.5 2.5 0 1 1-3.014-3.015 1 1 0 0 0 .474-1.68l-1.683-1.682a2.414 2.414 0 0 1 0-3.414L4.39 8.61a1 1 0 0 1 1.68.474 2.5 2.5 0 1 0 3.014-3.015 1 1 0 0 1-.474-1.68l1.683-1.682a2.414 2.414 0 0 1 3.414 0z',
  'shuffle': 'm18 14 4 4-4 4|m18 2 4 4-4 4|M2 18h1.973a4 4 0 0 0 3.3-1.7l5.454-8.6a4 4 0 0 1 3.3-1.7H22|M2 6h1.972a4 4 0 0 1 3.6 2.2|M22 18h-6.041a4 4 0 0 1-3.3-1.8l-.359-.45',
  'sliders-vertical': 'M4 21L4 14|M4 10L4 3|M12 21L12 12|M12 8L12 3|M20 21L20 16|M20 12L20 3|M2 14L6 14|M10 8L14 8|M18 16L22 16',
  'repeat': 'm17 2 4 4-4 4|M3 11v-1a4 4 0 0 1 4-4h14|m7 22-4-4 4-4|M21 13v1a4 4 0 0 1-4 4H3',
  'repeat-1': 'm17 2 4 4-4 4|M3 11v-1a4 4 0 0 1 4-4h14|m7 22-4-4 4-4|M21 13v1a4 4 0 0 1-4 4H3|M11 10h1v4',
  'heart': 'M19 14c1.49-1.46 3-3.21 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.76 0-3 .5-4.5 2-1.5-1.5-2.74-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4.05 3 5.5l7 7Z',
  'trash-2': 'M3 6h18|M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6|M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2|M10 11L10 17|M14 11L14 17',
  'umbrella': 'M22 12a10.06 10.06 1 0 0-20 0Z|M12 12v8a2 2 0 0 0 4 0|M12 2v1',
  'volume-1': 'M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z|M16 9a5 5 0 0 1 0 6',
};

// Lucide shapes with several elements are stored as one path per element, joined with '|'.
export function icon(name, cls = '') {
  const t = document.createElement('template');
  const paths = (ICONS[name] || '').split('|').map((d) => `<path d="${d}"/>`).join('');
  t.innerHTML = `<svg viewBox="${window.PhoneBoxIconViewBox(name)}" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${paths}</svg>`;
  const s = t.content.firstElementChild;
  s.setAttribute('class', 'ico' + (cls ? ' ' + cls : ''));
  s.dataset.icon = name;
  return s;
}

/* Emoji → Lucide icon. Saved configs (shortcut icons, Home Assistant icons, widget catalog) and
   translations still hold emoji as plain text; every place that shows one goes through emo()/rich(),
   so the panel draws the same line icons everywhere and unknown characters (a custom emoji or text) stay as typed. */
const EMOJI_ICON = { '🏠': 'house', '☀': 'sun', '🌙': 'moon', '🌤': 'cloud-sun', '⛅': 'cloud-sun', '☁': 'cloudy', '🌫': 'cloud-fog', '🌦': 'cloud-sun-rain', '🌧': 'cloud-rain', '🌨': 'cloud-snow', '❄': 'snowflake', '⛈': 'cloud-lightning', '🌡': 'thermometer', '📱': 'smartphone', '⚡': 'zap', '📹': 'video', '🎙': 'mic', '📶': 'signal', '🎛': 'sliders-horizontal', '💬': 'message-square', '🔋': 'battery', '⏭': 'skip-forward', '⏮': 'skip-back', '⏯': 'play', '🔤': 'type', '🕒': 'clock', '🎵': 'music', '📈': 'trending-up', '⏲': 'timer', '⏱': 'timer', '📊': 'chart-column', '💾': 'hard-drive', '🎮': 'gamepad-2', '✳': 'asterisk', '🤖': 'bot', '🐙': 'github', '⚙': 'settings', '🔘': 'circle-dot', '🌍': 'globe', '🌐': 'globe', '📅': 'calendar', '🍅': 'timer', '⏳': 'hourglass', '📝': 'notebook-pen', '💻': 'laptop', '📡': 'radio-tower', '📬': 'mailbox', '🕰': 'alarm-clock', '📆': 'calendar-days', '🔢': 'hash', '🫁': 'wind', '✅': 'circle-check', '🔥': 'flame', '🎯': 'target', '🔊': 'volume-2', '🌅': 'sunrise', '🍃': 'leaf', '📰': 'newspaper', '🗞': 'newspaper', '🖼': 'image', '💱': 'arrow-left-right', '🪙': 'coins', '🖥': 'monitor', '🎧': 'headphones', '🖱': 'mouse', '⌨': 'keyboard', '🖊': 'pen', '🔇': 'volume-x', '🔕': 'bell-off', '📞': 'phone', '💡': 'lightbulb', '🔌': 'plug', '🌀': 'fan', '🪟': 'app-window', '📜': 'scroll-text', '🎬': 'clapperboard', '🧑': 'user', '🧹': 'brush', '📷': 'camera', '💧': 'droplet', '🚪': 'door-open', '🏃': 'footprints', '🧍': 'person-standing', '🫧': 'cloudy', '🔒': 'lock', '📳': 'vibrate', '🔓': 'lock-open', '⚠': 'warn', '🔴': 'radio', '🕙': 'clock-10', '👀': 'eye', '❌': 'circle-x', '⏸': 'pause', '🔔': 'bell', '📧': 'mail', '🧮': 'calculator', '✂': 'scissors', '🚀': 'rocket', '🐳': 'container', '🧪': 'flask-conical', '🛠': 'wrench', '📦': 'package', '⭐': 'star', '🦊': 'cat', '📁': 'folder', '📺': 'tv', '🚿': 'shower-head', '🛋': 'sofa', '🛏': 'bed', '🍳': 'egg-fried', '☕': 'coffee', '🌱': 'sprout', '🪴': 'flower-2', '🚗': 'car', '🧺': 'washing-machine', '🖨': 'printer', '📻': 'radio', '➕': 'plus', '⬆': 'arrow-up', '◻': 'square', '👋': 'hand', '🧭': 'compass', '🗓': 'calendar-range', '🏖': 'umbrella', '🧩': 'puzzle', '🗂': 'folders', '🎚': 'sliders-vertical', '🔉': 'volume-1', '⏩': 'fast-forward', '🔀': 'shuffle', '📂': 'folder-open', '📽': 'projector', '🎶': 'music-2', '🎹': 'piano', '🎨': 'palette', '🗑': 'trash-2' };
// A mapped emoji only counts when it stands alone: not part of a longer sequence (skin tone, joined with U+200D, or a combining mark: keycap, either variation selector); a selector that is not ours to take must not be given back.
// No lookbehind for the preceding U+200D: Safari before 16.4 (iOS 15 and older iPads) rejects it and the module
// fails to load. rich() skips a match that follows U+200D instead, which is the same rule.
const EMOJI_RE = new RegExp('(' + Object.keys(EMOJI_ICON).map((k) => k.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('|') + ')\uFE0F?(?![\\u{1F3FB}-\\u{1F3FF}\\u200D\\p{M}])', 'gu');
export const emojiIcon = (e) => EMOJI_ICON[String(e == null ? '' : e).replace(/\uFE0F/g, '').trim()];
/** A node for one emoji: its icon when we have one, otherwise the text as typed. */
/** Names a control that holds only an icon (the icons are aria-hidden), and gives it a tooltip. */
export function labelled(el, text) { el.setAttribute('aria-label', text); el.title = text; return el; }
export function emo(e, cls = '') { const n = emojiIcon(e); return n ? icon(n, cls) : document.createTextNode(e == null ? '' : String(e)); }
/** A text with every known emoji swapped for its inline icon (a DocumentFragment, ready for append/replaceChildren). */
export function rich(text) {
  const frag = document.createDocumentFragment(), s = String(text == null ? '' : text);
  let last = 0, m;
  EMOJI_RE.lastIndex = 0;
  while ((m = EMOJI_RE.exec(s))) {
    if (m.index > 0 && s.charCodeAt(m.index - 1) === 0x200D) {
      EMOJI_RE.lastIndex = m.index + (s.codePointAt(m.index) > 0xFFFF ? 2 : 1);
      continue;
    }
    if (m.index > last) frag.append(s.slice(last, m.index));
    last = m.index + m[0].length;
    // Add text spacing only when something follows the icon.
    frag.append(icon(EMOJI_ICON[m[1]], s.slice(last).trim() ? 'm' : ''));
  }
  if (last < s.length) frag.append(s.slice(last));
  return frag;
}

export const pad = (n) => String(n).padStart(2, '0');
// Clock times follow display.hour12: false ("14:05", default), true ("2:05 PM") or "auto" (follow the phone). Pass hours 0-23.
export function hour12() {
  const pref = cfg.display?.hour12;
  if (pref === true || pref === 'true') return true;
  if (pref === 'auto') {
    try { if (bridge?.is24Hour) return !bridge.is24Hour(); } catch (_) {}
    try { return Boolean(new Intl.DateTimeFormat(undefined, { hour: 'numeric' }).resolvedOptions().hour12); } catch (_) {}
  }
  return false;
}
let clockPeriodLocale, clockPeriodFormatter;
export function clockPeriod(date) {
  const fallback = date.getHours() < 12 ? 'AM' : 'PM';
  try {
    if (clockPeriodLocale !== LOCALE) {
      clockPeriodFormatter = new Intl.DateTimeFormat(LOCALE, { hour: 'numeric', hour12: true });
      clockPeriodLocale = LOCALE;
    }
    return clockPeriodFormatter.formatToParts(date).find(part => part.type === 'dayPeriod')?.value || fallback;
  } catch (_) {
    return fallback;
  }
}
/** A session tool's name as the Sessions widget and the finished card show it. */
export const toolTitle = (tool) => tool === 'copilot' ? 'GitHub Copilot' : tool === 'claude' ? 'Claude Code' : tool === 'codex' ? 'Codex' : tool === 'cursor' ? 'Cursor' : tool === 'opencode' ? 'OpenCode' : tool === 'antigravity' ? 'Antigravity' : tool === 'grok' ? 'Grok' : tool === 'workbuddy' ? 'WorkBuddy' : tool === 'pi' ? 'Pi' : tool === 'gentle-shell' ? 'Gentle Shell' : tool === 'vibe' ? 'Mistral Vibe' : tool === 'zcode' ? 'zcode' : tool === 'minimax-code' ? 'MiniMax Code' : tool === 'commandcode' ? 'Command Code' : tool === 'hermes' ? 'Hermes' : tool === 'cline' ? 'Cline' : tool === 'kiro' ? 'Kiro' : tool === 'dsh' ? 'DeepSeek Harness' : 'Codex';
export const fmtClock = (H, M, period = H < 12 ? 'AM' : 'PM') => (hour12() ? `${H % 12 || 12}:${pad(M)} ${period}` : `${pad(H)}:${pad(M)}`);
const fmtNightClock = (d) => fmtClock(d.getHours(), d.getMinutes(), clockPeriod(d));
// the night clock is sized by the screen's height, and also by its width for the characters it shows (style.css), so a
// phone held upright or a 12-hour time with its period fits instead of being cut off (#1207)
function showNightClock(d) {
  const el = $('nClock'), text = fmtNightClock(d);
  el.textContent = text;
  el.style.setProperty('--n', String(Math.max(5, text.length)));
}
export const fmtHM = (d) => fmtClock(d.getHours(), d.getMinutes());
export const fmtTime = (ms) => { const s = Math.max(0, Math.floor(ms / 1000)), m = Math.floor(s / 60); return (m >= 60 ? Math.floor(m / 60) + ':' + pad(m % 60) : m) + ':' + pad(s % 60); };
// bits: as Settings › Network speed unit says by default; a disk's speed passes false, as it is always in bytes
export function fmtRate(bytesPerSecond, bits = cfg.display?.networkSpeedUnit === 'bits') {
  if (bytesPerSecond == null) return ['—', ''];
  const rate = bits ? bytesPerSecond * 8 : bytesPerSecond;
  if (rate >= 1e9) return [(rate / 1e9).toFixed(1), bits ? tp('Gbps') : tp('GB/s')];
  if (rate >= 1e6) return [(rate / 1e6).toFixed(rate >= 1e8 ? 0 : 1), bits ? tp('Mbps') : tp('MB/s')];
  if (rate >= 1e3) return [(rate / 1e3).toFixed(0), bits ? tp('Kbps') : tp('KB/s')];
  return [Math.round(rate).toString(), bits ? tp('bps') : tp('B/s')];
}
export const rateStr = (b) => fmtRate(b).join(' ');
export function fmtDur(ms) {
  const m = Math.max(0, Math.round(ms / 60000));
  if (m < 60) return t('time.min', { m });
  const hr = Math.floor(m / 60);
  if (hr < 24) return t('time.hMin', { h: hr, m: m % 60 });
  const d = Math.floor(hr / 24);
  return t('time.dH', { d, h: hr % 24 });
}
export function shortDur(ms) {
  const m = Math.max(0, Math.floor(ms / 60000));
  if (m < 1) return t('time.now');
  if (m < 60) return tpv('{m}m', { m });
  const hr = Math.floor(m / 60);
  return hr < 24 ? tpv('{h}h {m}m', { h: hr, m: m % 60 }) : tpv('{d}d', { d: Math.floor(hr / 24) });
}
/** How long ago the computer says something was; a moment noted on the phone itself is measured against Date.now(). */
export const ago = (ts, now = clockNow()) => { const d = now - ts; return d < 60_000 ? t('time.justNow') : t('time.ago', { dur: shortDur(d) }); };
export const r1 = (v) => (v == null ? '—' : (Math.round(v * 10) / 10).toString());
// Swap is sent to 0.01 GB so a small one is not "No swap": below 1 GB it keeps those hundredths, or 8 MiB of 32 MiB would
// read "0 / 0 GB".
export const swapGb = (v) => (v == null ? '—' : v < 1 ? (Math.round(v * 100) / 100).toString() : r1(v));
export const fmtMem = (mb) => (mb >= 1024 ? (mb / 1024).toFixed(1) + ' ' + tp('GB') : Math.round(mb) + ' ' + tp('MB'));
// The panel's colours by name. Reading a style between two widgets' updates makes the browser work out the whole page's
// styles there and then, so a value is read once and kept until the page's own classes, theme or styles change.
const cssVars = new Map();
new MutationObserver(() => cssVars.clear()).observe(document.documentElement, { attributes: true });
new MutationObserver(() => cssVars.clear()).observe(document.body, { attributes: true });
export const cssVar = (name) => {
  if (!cssVars.has(name)) cssVars.set(name, getComputedStyle(document.body).getPropertyValue(name).trim());
  return cssVars.get(name);
};
/** An element's inner size, kept by an observer: asking the element itself between two updates lays the page out each time. */
const boxes = new WeakMap();
const boxWatch = new ResizeObserver((entries) => { for (const { target } of entries) boxes.set(target, [target.clientWidth, target.clientHeight]); });
export function boxOf(el) {
  let box = boxes.get(el);
  if (!box) {
    box = [el.clientWidth, el.clientHeight];
    if (box[0] && box[1] && el.nodeType === 1) { boxes.set(el, box); boxWatch.observe(el); } // not laid out yet: ask again next time
  }
  return box;
}
/** Sets a text only when it is another one: the same text again would still lay the page out anew. */
export const setText = (el, text) => { const s = String(text ?? ''); if (el.textContent !== s) el.textContent = s; };
export const color = (c) => (c && c.startsWith('--') ? cssVar(c) : c);

export let toastTimer = 0;
// How many changed files an opened summary lists before it counts the rest instead: a long turn can touch more files
// than a toast has room for, and a list the user has to scroll to finish reading is no longer a glance.
const CHANGE_LIST_MAX = 8;
// How long an opened summary stays before folding itself: long enough to read eight names, short enough that a list
// the user walked away from does not sit on top of the panel.
const CHANGE_LIST_SECONDS = 8;
// Folds an opened summary, if one is open. Held at module scope because the toast is a single shared element: a new
// toast has to take the old list down, outside-click listener and all, or the listener would outlive what it guards.
let foldSummary = null;

// Takes away everything that makes the toast reachable: a toast that has gone (it only fades to opacity 0) must not
// stay focusable, or a keyboard or switch user could still land on it and reopen an old list (#852).
function toastInert(t) {
  t.onclick = null;
  t.onkeydown = null;
  t.removeAttribute('tabindex');
  t.removeAttribute('role');
  if (document.activeElement === t) t.blur();
}

/** A computer notification's small picture: the agent sends a base64 PNG, drawn from a data URI so nothing is fetched.
 *  Anything that isn't plain base64 of a plausible size is ignored (the note is shown without a picture). */
export function notePic(b64, cls = 'n-pic') {
  if (typeof b64 !== 'string' || b64.length < 40 || b64.length > 44_000 || !/^[A-Za-z0-9+/]+={0,2}$/.test(b64)) return null;
  const img = document.createElement('img');
  img.className = cls;
  img.alt = '';
  img.src = 'data:image/png;base64,' + b64;
  return img;
}

// `seconds` is how long the toast stays up (at least 1). Infinity keeps it until it is tapped or another toast replaces
// it (the finished toast's "Until tapped", #1164): such a toast takes taps even without an `onTap`, and a tap on it with
// nothing to open dismisses it. Any finite value keeps the timer every other caller has always had.
export function toast(msg, kind = '', title = '', seconds = 2.6, onTap = null, pic = null) {
  const t = $('toast');
  const sticky = seconds === Infinity;
  if (foldSummary) foldSummary();
  const ic = { ok: 'check', err: 'err', warn: 'warn' }[kind] || 'info';
  // A tappable toast draws its line as a row so the chevron sits beside the text instead of under it; a plain toast
  // keeps the bare text node, which is what its ellipsis was written for.
  const msgSpan = onTap
    ? h('span', 'tmsg-row', icon(ic, 'm'), h('span', 'tmsg', msg), icon('chevron-down', 'tchev'))
    : h('span', null, pic || icon(ic, 'm'), msg);
  t.replaceChildren(...(title ? [h('b', null, rich(title)), msgSpan] : [msgSpan]));
  t.className = 'toast on ' + kind + (onTap || sticky ? ' tap' : '');
  // assigned rather than added, so the callers that pass no handler cannot inherit one from the toast before them;
  // a plain toast also stays pointer-events: none, so its taps fall through to the panel as they always did.
  // The same applies to everything that makes the element reachable: a toast with something to open becomes a
  // focusable button that answers Enter and Space, and a plain one gives those attributes back, because a div that
  // is focusable but does nothing is worse for a keyboard or switch user than one that is skipped.
  const dismiss = () => {
    clearTimeout(toastTimer);
    t.className = 'toast ' + kind;
    toastInert(t);
    // Keep the text through the 250 ms fade. A replacement cancels this timer below.
    toastTimer = setTimeout(() => t.replaceChildren(), 300);
  };
  t.onclick = onTap || (sticky ? dismiss : null);
  if (onTap || sticky) {
    t.tabIndex = 0;
    t.setAttribute('role', 'button');
    t.onkeydown = (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); t.click(); } };
  } else {
    toastInert(t);
  }
  clearTimeout(toastTimer);
  if (!sticky) toastTimer = setTimeout(dismiss, Math.max(1, seconds) * 1000);
}

const HEX_COLOR = /^#[0-9a-f]{6}$/i;
const TOAST_LEVEL_INKS = { '--toast-ok': ['#bbf7d0', '#17613a'], '--toast-warn': ['#fde68a', '#825306'], '--toast-err': ['#fecaca', '#a3212a'] };
const hexLuminance = (hex) => luminanceOf(cssColour(hex).map((c) => toLinear(c / 255)));
function readableOn(bg, inks) {
  const under = hexLuminance(bg);
  const contrast = (ink) => { const over = hexLuminance(ink); return (Math.max(over, under) + 0.05) / (Math.min(over, under) + 0.05); };
  return inks.find((ink) => contrast(ink) >= 4.5) || (contrast('#ffffff') >= contrast('#000000') ? '#ffffff' : '#000000');
}
function applyToastLook(d) {
  const style = document.body.style;
  const scaleVar = (name, size) => {
    if (Number.isInteger(size) && size > 100 && size <= 200) style.setProperty(name, String(size / 100));
    else style.removeProperty(name);
  };
  scaleVar('--toast-text-scale', d.toastTextSize);
  scaleVar('--toast-scale', d.toastSize);
  const bg = typeof d.toastBackground === 'string' && HEX_COLOR.test(d.toastBackground) ? d.toastBackground : null;
  const ownFg = typeof d.toastTextColor === 'string' && HEX_COLOR.test(d.toastTextColor) ? d.toastTextColor : null;
  const fg = ownFg || (bg && readableOn(bg, ['#eef2f6', '#14181e']));
  for (const [name, inks] of Object.entries(TOAST_LEVEL_INKS)) {
    if (bg) style.setProperty(name, readableOn(bg, inks)); else style.removeProperty(name);
  }
  if (bg) style.setProperty('--toast-bg', bg); else style.removeProperty('--toast-bg');
  if (fg) style.setProperty('--toast-fg', fg); else style.removeProperty('--toast-fg');
  document.body.classList.toggle('toast-wrap', !!style.getPropertyValue('--toast-text-scale'));
  document.body.classList.toggle('toast-bg', !!bg);
  document.body.classList.toggle('toast-fg', !!fg);
}

// How long a finished-session toast stays (#1164): Settings › Display, 3 to 30 seconds, or 0 for "until tapped".
// Only the finished toasts follow it: a session that needs input, a failure or a notification keeps its own timing.
function finishToastSeconds() {
  const s = Number(cfg.display?.finishToastSec);
  if (s === 0) return Infinity;
  return Number.isFinite(s) ? Math.min(30, Math.max(3, s)) : 3;
}

// Settings › Display › Finished message (#2076): the banner (the toast) or a full-screen card. The card takes the
// finished, needs-input and failed messages of a session, each with the time its toast has (the finished one follows
// "How long the finished message stays", the others keep the toast's own 2.6 s); every other toast stays a toast.
// an enlarged camera (the computer's desktop, its keyboard maybe in use) keeps the banner under it, as before
const finishCard = () => cfg.display?.finishStyle === 'card' && !document.querySelector('.cam-big');
/** What a tap on a session's message does: bring its window to the front on the computer, when that is on and the agent knows
 * the session's process (#1164). Null otherwise: the tap closes the message as before. */
function sessionTap(s) {
  if (cfg.display?.sessionTap !== true || !(s.pid > 0)) return null;
  return () => {
    haptic();
    api('/work/show?id=' + encodeURIComponent(s.id), 'POST', 5000)
      .then(() => toast(t('panel.windowShown'), 'ok'), () => toast(t('panel.windowNotFound'), 'warn'));
  };
}
function sessionCard(s, kind, state, detail, say, seconds = 2.6) {
  const now = wallNow();
  showFinishCard({
    kind,
    pic: icon({ ok: 'check', wait: 'warn', err: 'err' }[kind]),
    meta: [s.tool ? toolTitle(s.tool) : '', fmtClock(now.getHours(), now.getMinutes())].filter(Boolean).join(' · '),
    name: s.name || '',
    state,
    detail,
    say,
    seconds,
    onTap: sessionTap(s),
  });
}

/**
 * Opens a finish toast into the files its turn changed. The line the toast already showed becomes the list's header, so
 * a tap adds detail rather than replacing the summary the user just read (#852).
 * `total` is the turn's own file count, which can be larger than the names that came with it: a long turn records more
 * files than the agent keeps names for, and the list has to say so rather than quietly showing a short list as if it
 * were everything.
 */
function toastChanges(line, files, total) {
  const t = $('toast');
  if (!t || !files?.length) return;
  if (foldSummary) foldSummary();
  clearTimeout(toastTimer);
  const away = (ev) => { if (!t.contains(ev.target)) fold(); };
  // hoisted so the listeners below can name it before this line runs. Folding dismisses the toast outright rather than
  // collapsing it back to one line: the summary has already been read (it is what the tap was on), the plain toast
  // would clear itself within seconds anyway, and leaving the rows in the element would let a later reader of #toast
  // find a list nobody has open.
  function fold() {
    foldSummary = null;
    clearTimeout(toastTimer);
    toastInert(t);
    document.removeEventListener('pointerdown', away, true);
    t.replaceChildren();
    t.className = 'toast ok';
  }
  // the marker is a glyph, not a word: it says what happened to the file without carrying a translation of its own
  // the name is cut back to its last segment here as well, because a folder would name this computer's user and the
  // record comes from another program: the agent already cuts it, and a row must not depend on that alone
  const row = (f) => h('div', 'tchg-row',
    h('i', 'tchg-a ' + (f.action || 'modify'), f.action === 'create' ? '+' : f.action === 'delete' ? '×' : '●'),
    h('span', 'tchg-n', String(f.name).split(/[\\/]/).pop() || String(f.name)),
    h('span', 'tchg-c', h('b', 'add', '+' + f.additions), h('b', 'del', '−' + f.deletions)));
  const shown = files.slice(0, CHANGE_LIST_MAX);
  const rest = Math.max(files.length, Number(total) || 0) - shown.length;
  t.replaceChildren(
    h('span', 'tmsg-row', icon('check', 'm'), h('span', 'tmsg', line), icon('chevron-down', 'tchev')),
    h('div', 'tchg', shown.map(row),
      rest > 0 ? h('div', 'tchg-row more', tpv('{n} more files', { n: rest })) : null));
  t.className = 'toast on ok open tap';
  foldSummary = fold;
  t.onclick = () => { haptic(); fold(); };
  // capture, because the panel's own widgets stop their taps from reaching anything else
  document.addEventListener('pointerdown', away, true);
  toastTimer = setTimeout(fold, CHANGE_LIST_SECONDS * 1000);
}

// ---------------------------------------------------------------- charts
export function sizeCanvas(c, [cw, ch] = [c.clientWidth, c.clientHeight]) {
  const dpr = window.devicePixelRatio || 1;
  const w = Math.max(1, Math.round(cw * dpr)), hh = Math.max(1, Math.round(ch * dpr));
  if (c.width !== w || c.height !== hh) { c.width = w; c.height = hh; }
  return [c.getContext('2d'), w, hh, dpr];
}

/** E-ink's High contrast look is on (applyTheme): charts then draw a thick line and no pale fill. */
export const highContrast = () => document.body.classList.contains('e-ink-contrast');

export function whiteChartDash(index) {
  return index ? [2 + index, 3] : [];
}

/** Draws series as area charts. series: [{ data, color, max }] */
export function chart(canvas, series, opts = {}) {
  const box = boxOf(canvas); // drawn with every state, between other widgets' updates
  if (!box[0]) return;
  const [g, w, hh, dpr] = sizeCanvas(canvas, box);
  g.clearRect(0, 0, w, hh);
  const white = document.body.dataset.theme === 'white', strong = highContrast();
  if (opts.grid) {
    g.strokeStyle = strong ? '#666' : white ? '#bcbcbc' : 'rgba(255,255,255,0.06)';
    g.lineWidth = 1;
    for (let i = 1; i < 4; i++) { const y = Math.round((hh * i) / 4) + 0.5; g.beginPath(); g.moveTo(0, y); g.lineTo(w, y); g.stroke(); }
  }
  const top = 4 * dpr, step = w / (HIST - 1);
  const rendered = (white ? series.map((s, i) => ({ ...s, dash: whiteChartDash(i) })) : series)
    .filter(s => s.data.length >= 2);
  const trace = ({ data, max = 1 }) => {
    max = max || 1;
    const x0 = w - (data.length - 1) * step;
    const y = v => hh - (Math.min(v, max) / max) * (hh - top);
    g.beginPath();
    g.moveTo(x0, y(data[0]));
    for (let i = 1; i < data.length; i++) g.lineTo(x0 + i * step, y(data[i]));
    return x0;
  };
  // Draw all shading first so a higher series cannot paint over a different series' line.
  // On e-ink with High contrast there is none: a pale fill is dithered into grey dots.
  if (!strong) for (const s of rendered) {
    const x0 = trace(s);
    g.lineTo(w, hh);
    g.lineTo(x0, hh);
    g.closePath();
    const grad = g.createLinearGradient(0, 0, 0, hh);
    grad.addColorStop(0, s.color + (white ? '18' : '55'));
    grad.addColorStop(1, s.color + '00');
    g.fillStyle = grad;
    g.fill();
  }
  g.lineWidth = (strong ? 3 : 1.6) * dpr;
  g.lineJoin = 'round';
  for (const s of rendered) {
    trace(s);
    g.strokeStyle = s.color;
    if (white) g.setLineDash(s.dash.map(length => length * dpr));
    g.stroke();
  }
  if (white) g.setLineDash([]);
}

export function ringSvg(pct, elapsed) {
  const r = 42, c = 2 * Math.PI * r;
  const off = c * (1 - Math.max(0, Math.min(100, pct)) / 100);
  let tick = '';
  if (elapsed != null) {
    const a = elapsed * 2 * Math.PI;
    const p = (rad) => [50 + Math.cos(a) * rad, 50 + Math.sin(a) * rad].map((v) => v.toFixed(1));
    const [x1, y1] = p(35), [x2, y2] = p(49);
    const points = `x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}"`;
    tick = `<line class="pace-outline" ${points}/><line class="pace" ${points}/>`;
  }
  return `<svg viewBox="0 0 100 100"><circle class="bg" cx="50" cy="50" r="${r}"/>` +
    `<circle class="fg" cx="50" cy="50" r="${r}" stroke-dasharray="${c.toFixed(1)}" stroke-dashoffset="${off.toFixed(1)}"/>${tick}</svg>`;
}

// ---------------------------------------------------------------- metrics (stat, gauge, chart widgets)
export const shortCpu = (n) => (n || '').replace(/^(AMD|Intel\(R\))\s*/, '').split(' ').slice(0, 4).join(' ');
/**
 * A CPU's model without the vendor, trademarks, built-in graphics and filler: "Core i7-12700K" from "12th Gen Intel(R) Core(TM) i7-12700K",
 * "Core i7-9700K" from "Intel(R) Core(TM) i7-9700K CPU @ 3.60GHz", "Ryzen 9 7950X" from "AMD Ryzen 9 7950X 16-Core Processor".
 */
export const cpuModel = (n) => (n || '')
  .replace(/\((TM|R)\)/gi, ' ')
  .replace(/\b\d+(st|nd|rd|th) Gen\b/gi, ' ')
  .replace(/\s*@\s*[\d.]+\s*GHz/gi, ' ')
  .replace(/\b(with|w\/)\s*Radeon\b.*$/i, ' ')
  .replace(/\b(AMD|Intel|CPU|Processor|\d+-Core)\b/gi, ' ')
  .replace(/\s+/g, ' ').trim();
export const gpuOf = (s) => s?.pc?.gpu;
/** All GPUs, main one first (older agents only send pc.gpu). */
export const gpusOf = (s) => (s?.pc?.gpus?.length ? s.pc.gpus : s?.pc?.gpu ? [s.pc.gpu] : []);
export const shortGpu = (n) => (n || 'GPU').replace(/^(NVIDIA|AMD|Intel\(R\))\s+/i, '').replace(/\((TM|R)\)/gi, '').replace(/\s+/g, ' ').trim();
/**
 * The memory a GPU works with. A graphics card: its own VRAM. An integrated GPU has only a small carve-out and lives
 * on shared system memory, so dedicated + shared is what counts (Task Manager's "GPU memory").
 */
export function gpuMem(g) {
  if (!g) return null;
  if (g.integrated && g.sharedTotal) {
    return { label: 'GPU memory', used: (g.vramUsed || 0) + (g.sharedUsed || 0), total: (g.vramTotal || 0) + g.sharedTotal };
  }
  return g.vramTotal ? { label: 'VRAM', used: g.vramUsed || 0, total: g.vramTotal } : null;
}
const memText = (m) => `${r1(m.used)} / ${Math.round(m.total)} ${tp('GB')}`;
// Some cards tell their load and power limit but not their power (an RTX 4060, for one): load times limit is then shown,
// always with "≈" and only as text here. History, charts, rules and Custom HTML still read "no power". Below a tenth of
// the load the guess would be close to 0 W, which no card draws, so nothing is said.
const gpuPowerGuess = (g) => (g?.util >= 10 && g.powerLimit > 0 ? `≈ ${Math.round(Math.min(100, g.util) / 100 * g.powerLimit)} ${tp('W')}` : null);
/** Board power: watts when a sensor gives them, otherwise the share of the power limit Windows reports. */
export const gpuPower = (g) => (g?.power != null ? `${Math.round(g.power)} ${tp("W")}` : g?.powerPct != null ? tpv('{n}% power', { n: Math.round(g.powerPct) }) 
  : gpuPowerGuess(g));
/** The fan: its duty in percent when the card reports one, otherwise its speed. */
export const gpuFan = (g) => (g?.fan != null ? tpv('Fan {n}%', { n: Math.round(g.fan) }) : g?.fanRpm != null ? tpv('Fan {n} rpm', { n: Math.round(g.fanRpm) }) : null);
// Convert only at display time. Sensor history, gauge scales and warning thresholds stay in °C.
const fahrenheit = () => {
  const unit = cfg.display?.sensorTemperatureUnit;
  return unit === 'celsius' || unit === 'fahrenheit' ? unit === 'fahrenheit' : cfg.weather?.unit === 'fahrenheit';
};
/** A sensor temperature (°C) rounded in the configured unit. */
export const pcDeg = (c) => Math.round(fahrenheit() ? c * 9 / 5 + 32 : c);
/** The configured unit's symbol: °C or °F. */
export const degUnit = () => (fahrenheit() ? '°F' : '°C');
/** A sensor temperature (°C) as text in the configured unit, "72°F"; space puts a space before the unit, "72 °F". */
export const degText = (c, space = false) => pcDeg(c) + (space ? ' ' : '') + degUnit();
/** The CPU's temperature and power, as far as the computer reports them ("" without either). */
export const cpuSensors = (pc) => [pc?.cpuTemp != null ? degText(pc.cpuTemp) : null,
  pc?.cpuPower != null ? `${Math.round(pc.cpuPower)} ${tp('W')}` : null].filter(Boolean).join(' · ');
export const netMax = () => Math.max(1, ...hist.down, ...hist.up) * 1.15;

/** A disk's unique id: the agent's full path when it sends one, else its (short) name — an older agent's only key. */
export const diskId = (d) => (typeof d?.id === 'string' && d.id ? d.id : typeof d?.name === 'string' ? d.name : null);
/**
 * The disk a widget's Drive option names, from pc.disks. Empty is the system drive, the one the agent marks isSystem
 * (Windows' own drive, whatever its letter; "/" elsewhere). An agent from before that mark: "/", else C:, else the
 * first one listed. A picked drive that is not listed now (unplugged) is null, not another drive.
 */
export function diskOf(s, drive) {
  const disks = Array.isArray(s?.pc?.disks) ? s.pc.disks.filter((d) => d && typeof d.name === 'string' && d.totalGb > 0) : [];
  // a saved drive is an id; a config saved against an older agent holds the name, which still matches when unique
  if (typeof drive === 'string' && drive) return disks.find((d) => diskId(d) === drive) || disks.find((d) => d.name === drive) || null;
  return disks.find((d) => d.isSystem === true) || disks.find((d) => d.name === '/') || disks.find((d) => /^c:$/i.test(d.name)) || disks[0] || null;
}
const diskPct = (d) => (d && Number.isFinite(d.usedGb) ? Math.min(100, Math.max(0, (d.usedGb / d.totalGb) * 100)) : null);
export const diskHistKey = (disk) => 'disk:' + (typeof disk === 'string' ? disk : diskId(disk) || '');
/** The disk usage metric for one drive (see diskOf); METRICS.disk is the system drive's. */
export function diskMetric(drive) {
  const pick = (s) => diskOf(s, drive);
  return { label: 'DISK', name: 'Disk', color: '--disk', unit: '%', max: () => 100,
    val: (s) => diskPct(pick(s)), pct: (s) => diskPct(pick(s)),
    sub: (s) => { const d = pick(s); return d ? `${Math.round(d.usedGb)} / ${Math.round(d.totalGb)} ${tp('GB')}` : tp('No disk data'); },
    // the drive's own name, for a label; "/" says nothing a plain DISK doesn't
    title: (s) => { const d = pick(s); return d && d.name !== '/' ? d.name : ''; },
    get hist() {
      const d = pick(D.state);
      const k = diskHistKey(d);
      if (!hist[k]) hist[k] = [];
      return k;
    } };
}
export const diskTempHistKey = (disk) => 'disktemp:' + (typeof disk === 'string' ? disk : diskId(disk) || '');
/** A drive's temperature (#1630), from its own sensor: LibreHardwareMonitor on Windows (only when its drive number and
 * model match the volume's), nvme or drivetemp on Linux; the agent sends it only while a panel shows it. */
export function diskTempMetric(drive) {
  const pick = (s) => diskOf(s, drive);
  const key = () => { const k = diskTempHistKey(pick(D.state)); if (!hist[k]) hist[k] = []; return k; };
  return { label: 'DISK TEMP', name: 'Disk temperature', color: '--disk', unit: degUnit, fmt: (v) => String(pcDeg(v)), max: () => 100, hot: [55, 70],
    val: (s) => { const v = pick(s)?.tempC; return Number.isFinite(v) ? v : null; },
    sub: (s) => { const d = pick(s); return !d ? tp('No disk data') : Number.isFinite(d.tempC) ? '' : tp('No temperature data'); },
    title: (s) => { const d = pick(s); return d && d.name !== '/' ? d.name : ''; },
    get hist() { return key(); } };
}
/** A drive's history of its read or write speed (#1630), kept per drive like its used space. */
export const diskRateHistKey = (dir, disk) => 'disk' + dir + ':' + (typeof disk === 'string' ? disk : diskId(disk) || '');
/** The disk read (dir 'read') or write ('write') speed of one drive, in bytes a second like the network's; the agent
 * sends it only while a panel shows it, and not at all on macOS. */
export function diskRateMetric(drive, dir) {
  const pick = (s) => diskOf(s, drive);
  const field = dir === 'read' ? 'readBps' : 'writeBps';
  const name = dir === 'read' ? 'Disk read' : 'Disk write';
  const key = () => { const k = diskRateHistKey(dir, pick(D.state)); if (!hist[k]) hist[k] = []; return k; };
  // bytes: in bytes a second whatever the network's unit is
  return { label: dir === 'read' ? 'DISK READ' : 'DISK WRITE', name, color: dir === 'read' ? '--disk' : '--up', rate: true, bytes: true,
    val: (s) => { const v = pick(s)?.[field]; return Number.isFinite(v) ? v : null; },
    max: () => Math.max(1, ...hist[key()]) * 1.15,
    sub: (s) => { const d = pick(s); return !d ? tp('No disk data') : Number.isFinite(d[field]) ? '' : tp('No speed data'); },
    title: (s) => { const d = pick(s); return d && d.name !== '/' ? d.name : ''; },
    get hist() { return key(); } };
}
export const sensorHistKey = (id) => 'sensor:' + (id || '');
// volts, amperes and plain factors are small numbers that move in the second decimal; the rest reads best as on a meter
const sensorFmt = (v, unit) => (unit === '°C' ? String(pcDeg(v)) : unit === 'B/s' ? fmtRate(v, false)[0]
  : !unit || unit === 'V' || unit === 'A' ? v.toFixed(2) : Number.isInteger(v) || Math.abs(v) >= 100 ? String(Math.round(v)) : v.toFixed(1));
/** Any LibreHardwareMonitor sensor (#1345), by its id there. The agent sends the ones the widgets name, with their unit. */
export function sensorMetric(id) {
  const pick = (s) => (id && Array.isArray(s?.pc?.sensors) ? s.pc.sensors.find((x) => x?.id === id && Number.isFinite(x.value)) : null) || null;
  const unitNow = () => pick(D.state)?.unit;
  const own = () => { const k = sensorHistKey(id); if (!hist[k]) hist[k] = []; return k; };
  return { label: 'SENSOR', name: 'Sensor', color: '--gpuclock',
    val: (s) => pick(s)?.value ?? null,
    unit: (s) => { const r = pick(s); return !r ? '' : r.unit === '°C' ? degUnit() : r.unit === 'B/s' ? fmtRate(r.value, false)[1] : r.unit; },
    fmt: (v) => sensorFmt(v, unitNow()),
    // a fan or a voltage has no top of its own: the highest of its own history
    max: () => (['°C', '%'].includes(unitNow()) ? 100 : Math.max(0.001, ...hist[own()]) * 1.15),
    get hot() { return unitNow() === '°C' ? [75, 85] : [Infinity, Infinity]; },
    sub: (s) => (!id ? tp('Choose a sensor in Settings') : pick(s)?.hardware || tp('No sensor data')),
    title: (s) => pick(s)?.name || '',
    get hist() { return own(); } };
}
// Sensor numbers can be sparse. Keep each core's history independent of its position in a frame.
function cpuClocks(pc) {
  const readings = new Map();
  if (!Array.isArray(pc?.cpuCores)) return readings;
  for (const core of pc.cpuCores) {
    if (Number.isInteger(core?.number) && core.number >= 0 && Number.isFinite(core.clockMhz) && core.clockMhz > 0)
      readings.set('cpuclockcore:' + core.number, core.clockMhz / 1000);
  }
  if (readings.size) {
    const values = [...readings.values()];
    readings.set('cpuclock', Math.max(...values));
    readings.set('cpuclockavg', values.reduce((sum, v) => sum + v, 0) / values.length);
  }
  return readings;
}

function clockMetric(key, name, color) {
  const val = (s) => cpuClocks(s.pc).get(key) ?? null;
  return { label: name, name, color, hist: key, unit: 'GHz', val, fmt: (v) => v.toFixed(2),
    max: () => Math.max(6, ...hist.cpuclock), hot: [Infinity, Infinity],
    sub: (s) => val(s) != null ? shortCpu(s.pc.cpuName) : tp('No clock data') };
}

function coreClock(number) {
  return { ...clockMetric('cpuclockcore:' + number, 'CPU core clock', '--ram'), suffix: ' #' + number };
}

export function metricOf(key, o) {
  if (key === 'disk') return diskMetric(o?.drive);
  if (key === 'diskread' || key === 'diskwrite') return diskRateMetric(o?.drive, key.slice(4));
  if (key === 'disktemp') return diskTempMetric(o?.drive);
  if (key === 'sensor') return sensorMetric(typeof o?.sensor === 'string' ? o.sensor : '');
  if (key === 'cpuclockcore') {
    // an empty field or a value that is no core number is core 1 (not #0 or #NaN)
    const raw = o?.cpuCore, core = raw === '' || raw == null ? NaN : Number(raw);
    return coreClock(Number.isInteger(core) && core >= 0 ? core : 1);
  }
  return METRICS[key];
}

export const METRICS = {
  cpuclock: clockMetric('cpuclock', 'CPU clock (max)', '--cpu'),
  cpuclockavg: clockMetric('cpuclockavg', 'CPU clock (avg)', '--gpuclock'),
  cpuclockcore: coreClock(1),
  cpu: { label: 'CPU', name: 'Processor', color: '--cpu', unit: '%', max: () => 100, val: (s) => s.pc?.cpu,
    sub: (s) => {
      const parts = [s.pc?.cpuTemp != null ? degText(s.pc.cpuTemp) : null, s.pc?.cpuPower != null ? `${Math.round(s.pc.cpuPower)} ${tp("W")}` : null].filter(Boolean);
      return parts.length ? parts.join(' · ') : shortCpu(s.pc?.cpuName);
    }, title: (s) => s.pc?.cpuName },
  gpu: { label: 'GPU', name: 'Graphics', color: '--gpu', unit: '%', max: () => 100, val: (s) => gpuOf(s)?.util,
    sub: (s) => {
      const g = gpuOf(s);
      if (!g) return tp('No GPU data');
      const parts = [g.temp != null ? degText(g.temp) : null, gpuPower(g)].filter(Boolean);
      if (parts.length) return parts.join(' · ');
      const mem = gpuMem(g);
      if (mem) return tpv('{mem} memory', { mem: memText(mem) }); // no sensors (Apple GPU)
      return shortGpu(g.name) || tp('Active');
    }, title: (s) => gpuOf(s)?.name },
  ram: { label: 'RAM', name: 'Memory', color: '--ram', unit: 'GB', max: (s) => s.pc?.ramTotalGb || 1, val: (s) => s.pc?.ramUsedGb, fmt: r1,
    pct: (s) => (Number.isFinite(s.pc?.ramUsedGb) && s.pc.ramTotalGb > 0 ? (s.pc.ramUsedGb / s.pc.ramTotalGb) * 100 : null),
    sub: (s) => (s.pc?.ramTotalGb > 0 ? `${r1(s.pc.ramUsedGb)} / ${Math.round(s.pc.ramTotalGb)} ${tp('GB')}` : '') },
  swap: { label: 'SWAP', name: 'Swap', color: '--swap', unit: 'GB', max: (s) => s.pc?.swapTotalGb || 1, val: (s) => s.pc?.swapUsedGb, fmt: swapGb,
    pct: (s) => (s.pc?.swapTotalGb ? (s.pc.swapUsedGb / s.pc.swapTotalGb) * 100 : null),
    sub: (s) => (s.pc?.swapTotalGb ? `${swapGb(s.pc.swapUsedGb)} / ${swapGb(s.pc.swapTotalGb)} ${tp('GB')}` : tp('No swap')) },
  disk: diskMetric(''),
  disktemp: diskTempMetric(''),
  sensor: sensorMetric(''),
  diskread: diskRateMetric('', 'read'),
  diskwrite: diskRateMetric('', 'write'),
  vram: { label: 'VRAM', name: 'Video memory', color: '--gpu', unit: '%', max: () => 100,
    val: (s) => { const m = gpuMem(gpuOf(s)); return m ? (m.used / m.total) * 100 : null; },
    sub: (s) => { const m = gpuMem(gpuOf(s)); return m ? memText(m) : tp('No GPU data'); } },
  net: { label: 'NETWORK', name: 'Network', color: '--net', rate: true, hist: 'down', max: netMax, val: (s) => s.pc?.netDownBps,
    sub: (s) => '↑ ' + rateStr(s.pc?.netUpBps) + (s.ping?.ms != null ? ` · ${Math.round(s.ping.ms)} ms` : '') },
  down: { label: 'DOWNLOAD', name: 'Download', color: '--net', rate: true, max: netMax, val: (s) => s.pc?.netDownBps },
  up: { label: 'UPLOAD', name: 'Upload', color: '--up', rate: true, max: netMax, val: (s) => s.pc?.netUpBps },
  ping: { label: 'PING', name: 'Ping', color: '--ping', unit: 'ms', max: () => Math.max(50, ...hist.ping) * 1.2, val: (s) => s.ping?.ms,
    sub: (s) => (s.ping ? tpv('avg {avg} ms · loss {loss}%', { avg: s.ping.avgMs ?? '—', loss: s.ping.lossPct }) : '') },
  gputemp: { label: 'GPU TEMP', name: 'GPU temperature', color: '--gputemp', unit: degUnit, fmt: (v) => String(pcDeg(v)), max: () => 100, hot: [75, 85], val: (s) => gpuOf(s)?.temp,
    sub: (s) => {
      const g = gpuOf(s);
      if (!g) return tp('No GPU data');
      const detail = [g.hotSpot != null ? tpv('Hot spot {n}°', { n: pcDeg(g.hotSpot) }) : null,
        gpuFan(g),
        g.clock != null ? `${Math.round(g.clock)} MHz` : null].filter(Boolean);
      return detail.length ? detail.join(' · ') : (g.temp != null ? tp('Temperature') : tp('No GPU data'));
    } },
  hotspot: { label: 'HOT SPOT', name: 'GPU hot spot', color: '--hotspot', unit: degUnit, fmt: (v) => String(pcDeg(v)), max: () => 110, hot: [90, 100], val: (s) => gpuOf(s)?.hotSpot,
    sub: (s) => {
      const g = gpuOf(s);
      if (g?.hotSpot == null) return tp('needs LibreHardwareMonitor');
      return [g.temp != null ? tpv('Edge {n}°', { n: pcDeg(g.temp) }) : null, g.memTemp != null ? tpv('Memory {n}°', { n: pcDeg(g.memTemp) }) : null].filter(Boolean).join(' · ');
    } },
  gpupower: { label: 'GPU POWER', name: 'GPU power', color: '--gpupower', unit: (s) => (gpuOf(s)?.power != null ? 'W' : '%'),
    max: (s) => { const g = gpuOf(s); return g?.power != null ? Math.max(g.powerLimit || 0, ...hist.gpupower, 50) : 100; },
    val: (s) => { const g = gpuOf(s); return g?.power ?? g?.powerPct; },
    sub: (s) => {
      const g = gpuOf(s);
      if (!g || (g.power == null && g.powerPct == null)) return tp('No power data');
      if (g.power != null && g.powerLimit) return tpv('of {n} W limit', { n: Math.round(g.powerLimit) });
      return g.power != null ? shortGpu(g.name) : tp('of the power limit');
    } },
  gpuclock: { label: 'GPU CLOCK', name: 'GPU clock', color: '--gpuclock', unit: 'MHz', max: () => Math.max(1000, ...hist.gpuclock) * 1.1, val: (s) => gpuOf(s)?.clock,
    sub: (s) => { const g = gpuOf(s); return g?.memClock != null ? tpv('Memory {n} MHz', { n: Math.round(g.memClock) }) : g?.clock == null ? tp('No clock data') : ''; } },
  cputemp: { label: 'CPU TEMP', name: 'CPU temperature', color: '--cputemp', unit: degUnit, fmt: (v) => String(pcDeg(v)), max: () => 100, hot: [75, 85], val: (s) => s.pc?.cpuTemp,
    // Windows reads it from LibreHardwareMonitor or, while that doesn't answer, MSI Afterburner (#1735)
    sub: (s) => (s.pc?.cpuTemp != null ? shortCpu(s.pc?.cpuName) : s.os === 'windows' ? tp('needs LibreHardwareMonitor or MSI Afterburner') : tp('No temperature data')) },
  cpupower: { label: 'CPU POWER', name: 'CPU power', color: '--cpupower', unit: 'W', max: () => Math.max(...hist.cpupower, 50), val: (s) => s.pc?.cpuPower,
    sub: (s) => (s.pc?.cpuPower != null ? shortCpu(s.pc?.cpuName) : s.os === 'windows' ? tp('needs LibreHardwareMonitor or MSI Afterburner') : tp('No power data')) },
  pcbattery: { label: 'Computer battery', name: 'Computer battery', color: '--ram', highIsGood: true,
    unit: (s) => s.pc?.battery?.percent == null ? '' : '%', max: () => 100, val: (s) => s.pc?.battery?.percent,
    sub: (s) => {
      const b = s.pc?.battery;
      if (b?.percent == null) return t('w.pcBattery.empty');
      const status = b.status === 'charging' ? t('w.pcBattery.charging') : b.status === 'plugged' ? t('w.pcBattery.plugged')
        : b.status === 'battery' ? t('w.pcBattery.onBattery') : '';
      return [status, b.secondsRemaining == null ? '' : fmtDur(b.secondsRemaining * 1000)].filter(Boolean).join(' · ');
    } },
};

export function metricText(m, s) {
  const v = m.val(s);
  if (m.rate) return m.bytes ? fmtRate(v, false) : fmtRate(v);
  const unit = tp((typeof m.unit === 'function' ? m.unit(s) : m.unit) || '');
  if (v == null) return ['—', unit];
  return [m.fmt ? m.fmt(v) : String(Math.round(v)), unit];
}

// ---------------------------------------------------------------- weather (Open-Meteo, straight from the phone)
// The condition names are i18n keys: they are translated when the line is drawn, not when this table is built, so a
// language change applies without reloading the panel.
export const WX = {
  0: ['wx.clear', '☀️', '🌙'], 1: ['wx.mostlyClear', '🌤️', '🌙'], 2: ['wx.partlyCloudy', '⛅', '☁️'], 3: ['wx.overcast', '☁️', '☁️'],
  45: ['wx.fog', '🌫️'], 48: ['wx.rimeFog', '🌫️'],
  51: ['wx.lightDrizzle', '🌦️'], 53: ['wx.drizzle', '🌦️'], 55: ['wx.heavyDrizzle', '🌧️'], 56: ['wx.freezingDrizzle', '🌧️'], 57: ['wx.freezingDrizzle', '🌧️'],
  61: ['wx.lightRain', '🌦️'], 63: ['wx.rain', '🌧️'], 65: ['wx.heavyRain', '🌧️'], 66: ['wx.freezingRain', '🌧️'], 67: ['wx.freezingRain', '🌧️'],
  71: ['wx.lightSnow', '🌨️'], 73: ['wx.snow', '🌨️'], 75: ['wx.heavySnow', '❄️'], 77: ['wx.snowGrains', '🌨️'],
  80: ['wx.lightShowers', '🌦️'], 81: ['wx.showers', '🌧️'], 82: ['wx.heavyShowers', '⛈️'], 85: ['wx.snowShowers', '🌨️'], 86: ['wx.heavySnowShowers', '❄️'],
  95: ['wx.thunderstorm', '⛈️'], 96: ['wx.thunderstormHail', '⛈️'], 99: ['wx.severeHail', '⛈️'],
};
export const wxIcon = (code, day = 1) => { const x = WX[code] || [null, '🌡️']; return day === 0 && x[2] ? x[2] : x[1]; };
/** The condition in the panel's language, or an em dash for a code Open-Meteo does not list. */
export const wxText = (code) => { const x = WX[code]; return x ? t(x[0]) : '—'; };
/** A temperature from Open-Meteo (always °C) rounded in the configured unit; the raw forecast stays in °C. */
export const wxDeg = (c) => Math.round(cfg.weather?.unit === 'fahrenheit' ? c * 9 / 5 + 32 : c);

let weatherRetry = 0;
let weatherFor = ''; // the location the forecast in D.weather belongs to
let unitShown = ''; // the unit the widgets last drew: a settings change redraws the cached forecast, no new request
// the model is part of the key: another model is another forecast, fetched now rather than in up to 14 minutes
let phonePlace = null, phoneForecast = null;
export const weatherCity = () => phonePlace?.city || cfg.weather?.city || '';
export const radarLocation = () => {
  const place = phonePlace || readPhonePlace() || cfg.weather || DEFAULT_CFG.weather;
  return { lat: Number(place.lat), lon: Number(place.lon), city: place.city || cfg.weather?.city || '' };
};
function readPhonePlace() {
  try {
    const p = JSON.parse(bridge?.weatherLocation?.() || 'null');
    if (Number.isFinite(p?.lat) && Math.abs(p.lat) <= 90 && Number.isFinite(p.lon) && Math.abs(p.lon) <= 180) return p;
  } catch (_) { /* older app or location unavailable */ }
  return null;
}
const weatherKey = () => {
  const { lat, lon } = phonePlace || cfg.weather || DEFAULT_CFG.weather;
  const model = wxModel();
  return `${phonePlace ? 'phone' : 'v3'}:${lat},${lon}${model ? ':' + model : ''}`;
};
window.onWeatherLocation = () => loadWeather();
// the agent passes only known model names; this guard keeps a hand-edited cached config out of the URL as well
const wxModel = () => (/^[a-z0-9_]{1,40}$/.test(cfg.weather?.model || '') ? cfg.weather.model : '');
export async function loadWeather(force = false) {
  const wanted = (anyNeeds('weather') || aodWeatherWanted()) && (PREVIEW || cfgVersion !== null || store.get('cfg', null));
  phonePlace = wanted && !PREVIEW ? readPhonePlace() : null;
  if (!phonePlace) phoneForecast = null;
  const { unit } = cfg.weather || DEFAULT_CFG.weather;
  const { lat, lon } = phonePlace || cfg.weather || DEFAULT_CFG.weather;
  const key = weatherKey();
  const cached = phonePlace ? phoneForecast : store.get('wx', null);
  // a new place starts from its own cache or from "Loading…", never from the previous place's forecast
  if (D.weather && weatherFor !== key) { D.weather = null; emit('weather'); }
  if (cached && cached.key === key && !D.weather) { D.weather = cached.data; weatherFor = key; emit('weather'); }
  // buildLayout keeps the widgets when the pages did not change, so a new unit must be drawn from here
  else if (D.weather && unit !== unitShown) emit('weather');
  unitShown = unit;
  if (!force && cached && cached.key === key && Date.now() - cached.at < 14 * 60_000) return;
  // only while a page shows the weather or AOD is on (PRIVACY.md): no widget, no request with the location;
  // also wait for the first agent config when no cached config exists, so FALLBACK_PAGES never leaks default coordinates
  if (!wanted) return;
  try {
    const url = `https://api.open-meteo.com/v1/forecast?latitude=${lat}&longitude=${lon}` +
      '&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day' +
      '&hourly=temperature_2m,weather_code,precipitation_probability,is_day' +
      '&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset,daylight_duration,uv_index_max' +
      '&timezone=auto&forecast_days=7' + (wxModel() ? '&models=' + wxModel() : '');
    const ctl = new AbortController();
    setTimeout(() => ctl.abort(), 8000);
    // Never proxy the phone's coordinates through the paired computer.
    const r = await (phonePlace ? fetch : safeFetch)(url, { signal: ctl.signal });
    if (!r.ok) throw new Error('HTTP ' + r.status);
    const data = await r.json();
    // an error answer (from Open-Meteo or the agent's fallback) must not be kept as the forecast for 14 minutes
    if (!data || !data.current) throw new Error('no forecast');
    if (weatherKey() !== key) return; // the place changed while this was on its way
    if (phonePlace) {
      delete data.latitude;
      delete data.longitude;
      phoneForecast = { key, at: Date.now(), data };
    } else store.set('wx', { key, at: Date.now(), data });
    D.weather = data;
    weatherFor = key;
    emit('weather');
  } catch (_) {
    // false, not null: the widgets say "Weather unavailable" instead of "Loading…" for good, and try again soon
    if (weatherKey() !== key) return;
    if (!D.weather) { D.weather = false; emit('weather'); }
    if (!weatherRetry) weatherRetry = setTimeout(() => { weatherRetry = 0; loadWeather(); }, 2 * 60_000);
  }
}

/** The forecast as lines of text; humidity only where a widget asks for it (#977). */
export function wxLines({ humidity = false } = {}) {
  const w = D.weather;
  if (!w || !w.current) return null;
  const c = w.current, d = w.daily || {};
  const desc = wxText(c.weather_code);
  const hi = d.temperature_2m_max ? wxDeg(d.temperature_2m_max[0]) : null;
  const lo = d.temperature_2m_min ? wxDeg(d.temperature_2m_min[0]) : null;
  // Isolate signed temperatures and arrows without changing the Arabic description.
  const rtl = document.documentElement.dir === 'rtl';
  const isolate = (value) => rtl ? '\u2066' + value + '\u2069' : value;
  const apparent = wxDeg(c.apparent_temperature);
  const feelsLike = t('wx.feelsLike', { deg: apparent })
    .replace(`\u2068${apparent}\u2069°`, () => isolate(apparent + '°'));
  // nothing at all without a value (a forecast cached before the field was asked for), never "--" or NaN
  const rh = c.relative_humidity_2m;
  const wet = humidity && Number.isFinite(rh) ? ' · ' + isolate(`💧 ${Math.round(rh)}%`) : '';
  return {
    icon: wxIcon(c.weather_code, c.is_day),
    temp: wxDeg(c.temperature_2m) + '°',
    desc: `${desc} · ${weatherCity()}`,
    range: (hi != null ? isolate(`↑${hi}° ↓${lo}°`) + ' · ' : '') + feelsLike + wet,
  };
}

export function wxBlock(opts = {}) {
  const e = h('div', 'wx', h('span', 'wx-icon', '·'), h('span', 'wx-temp', '--°'),
    h('div', 'wx-meta', h('span', 'wx-desc', t('w.loading')), h('span', 'wx-range muted')));
  e.update = () => {
    const l = wxLines(opts);
    if (!l) {
      // no forecast: clear the last one too, so an old temperature never sits next to the new message
      e.querySelector('.wx-icon').textContent = '·';
      e.querySelector('.wx-temp').textContent = '--°';
      e.querySelector('.wx-range').textContent = '';
      e.querySelector('.wx-desc').textContent = D.weather === null ? t('w.loading') : t('w.weatherUnavailable');
      return;
    }
    e.querySelector('.wx-icon').replaceChildren(emo(l.icon));
    e.querySelector('.wx-temp').textContent = l.temp;
    e.querySelector('.wx-desc').textContent = l.desc;
    e.querySelector('.wx-range').textContent = l.range;
  };
  return e;
}

// ---------------------------------------------------------------- status line (clock widget)
export function phoneBattery() {
  if (!bridge) return '';
  try { const b = JSON.parse(bridge.battery()); return rich(`📱 ${b.level}%${b.plugged ? ' ⚡' : ''}`); } catch (_) { return ''; }
}

export function quotaProviders() { return D.quotas?.providers || []; }
// An extra account's card is `claude@<label>`: a widget set to `claude` shows every Claude account, or it names one, and
// `hidden` (see hiddenAccountsFor) keeps single accounts out. Without it this is the match the panel always made.
export const quotaWanted = (want, id, hidden = []) =>
  !hidden.includes(id) && (want.includes(id) || want.includes(String(id).split('@')[0]));
/** The most accounts one widget can hide (#2141). */
export const MAX_HIDDEN_ACCOUNTS = 32;
/**
 * The cards a widget with its own Providers list keeps out (#2141): its `hiddenAccounts`. Only `provider@label` ids count,
 * so the main account is never hidden this way (unticking the provider does that). Trimmed, each once, the first 32. A
 * widget that follows the shared list has nothing to hide from, and anything that is not a list hides nothing. The agent
 * reads the option the same way (HiddenAccounts in Config.cs), and an app that doesn't know it just shows the card.
 */
export function hiddenAccountsFor(o = {}) {
  if (!Array.isArray(o.providers) || !Array.isArray(o.hiddenAccounts)) return [];
  const ids = o.hiddenAccounts
    .filter((x) => typeof x === 'string')
    // ASCII white space only, as Config.cs HiddenAccounts and settings.html trim: String.trim and .NET's Trim disagree on
    // U+FEFF and U+0085, and a hand-edited id must hide the same card in the panel as in the agent
    .map((x) => x.replace(/^[ \t\n\v\f\r]+|[ \t\n\v\f\r]+$/g, ''))
    .filter((x) => { const at = x.indexOf('@'); return at > 0 && at < x.length - 1; });
  return [...new Set(ids)].slice(0, MAX_HIDDEN_ACCOUNTS);
}
// The default shared list. Ollama stays out of it: it is off until ticked (the agent's default list leaves it out too).
export const ALL_PROVIDERS = ['claude', 'codex', 'antigravity', 'grok', 'vibe'];
/**
 * The providers a widget shows (#351): its own Providers list, or else the shared one in Settings › AI quotas ("Tracked
 * AI services"), which is all five by default. A widget without a list (new ones, and templates) follows the shared one.
 */
export function providersFor(o = {}) {
  if (Array.isArray(o.providers)) return o.providers;
  return Array.isArray(cfg.codexBar?.providers) ? cfg.codexBar.providers : ALL_PROVIDERS;
}

// The app's own update over the paired link (#1274): what the phone is doing, shown in place of the notice while it lasts.
// The phone clears it itself ("idle" when the panel comes back from the installer, or after a while); the timer is only a
// last resort for a phone that never reports again.
let appUpdateNote = '';
let appUpdateNoteTimer = 0;
const APP_UPDATE_NOTES = { downloading: 'appUpdate.downloading', confirm: 'appUpdate.confirm' };
const APP_UPDATE_TOASTS = { permission: ['appUpdate.permission', '', 8], pinned: ['appUpdate.pinned', 'warn', 8], preparing: ['appUpdate.preparing', '', 6],
  none: ['appUpdate.none', '', 2.6], failed: ['appUpdate.failed', 'err', 6] };
window.onAppUpdate = (state) => {
  clearTimeout(appUpdateNoteTimer);
  appUpdateNote = APP_UPDATE_NOTES[state] ? t(APP_UPDATE_NOTES[state]) : '';
  if (appUpdateNote) appUpdateNoteTimer = setTimeout(() => window.onAppUpdate('idle'), 180_000);
  const note = APP_UPDATE_TOASTS[state];
  if (note) toast(t(note[0]), note[1], '', note[2]);
  document.querySelectorAll('.status').forEach((el) => { if (el.pbStatusOptions) renderStatus(el, el.pbStatusOptions); });
};

/** a is an older version than b ("0.10.2" < "0.10.12"); a version that can't be read counts as older. */
export function olderVersion(a, b) {
  const parse = (v) => String(v).split('-')[0].split('.').map((n) => (/^\d+$/.test(n) ? Number(n) : NaN));
  const x = parse(a), y = parse(b);
  if (x.some(Number.isNaN) || y.some(Number.isNaN)) return true;
  for (let i = 0; i < Math.max(x.length, y.length); i++) if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) < (y[i] || 0);
  return false;
}

// Another font or theme gives the same line another width, so it is drawn again then.
let lookCount = 0;
window.addEventListener('phonebox-fontstyle', () => { lookCount++; });
document.fonts?.addEventListener?.('loadingdone', () => { lookCount++; });

export function renderStatus(el, o = {}) {
  el.pbStatusOptions = o; // for onAppUpdate, which redraws the line at once
  const via = transport();
  const name = online ? (D.state?.host || 'PC') + (via === 'wifi' ? ' · ' + t('status.wiFi') : via === 'usb' ? ' · ' + t('status.usb') : '') : online === false ? t('panel.pcNotConnected') : t('panel.connecting');
  const kids = [h('span', 'dot ' + (online ? 'on' : online === false ? 'off' : '')), h('span', null, name)];
  const bat = phoneBattery();
  if (bat) kids.push(h('span', 'sep', '·'), h('span', null, bat));
  const wanted = providersFor(o), hidden = hiddenAccountsFor(o);
  for (const p of quotaProviders()) {
    const l = p.limits?.[0];
    if (!l || !quotaWanted(wanted, p.id, hidden)) continue;
    const s = h('span', 'qm', h('span', 'sep', '·'), p.name + ' ', h('b', null, Math.round(l.percent) + '%'));
    if (l.percent >= 95) s.style.color = '#f87171'; else if (l.percent >= 80) s.style.color = '#fbbf24';
    kids.push(s);
  }
  const waiting = (D.work?.sessions || []).filter((s) => s.status === 'waiting').length;
  if (waiting) kids.push(h('span', 'sep', '·'), h('span', 'smini', t('status.waitingCount', { n: waiting })));
  const u = D.state?.update;
  // u.app is true while any phone here has an older app: this phone decides by its own version where it can tell
  let mine = '', play = false;
  try { mine = bridge?.version?.() || ''; play = !!bridge?.fromPlay?.(); } catch (_) {}
  // Google Play updates its own app, and may have a release later than GitHub: no notice for that one
  const appOld = u && !play ? (mine ? olderVersion(mine, u.latest) : !!u.app) : false;
  if (u && (appOld || u.agent)) {
    // a phone not on USB (its port may only charge) gets the app from the agent itself when tapped (#1274), when the agent
    // can hand it over (u.wifiApk: a release with SHA256SUMS, and an agent that has the path); otherwise it still says to
    // plug in USB
    const tap = appOld && via !== 'usb' && !!u.wifiApk && !!bridge?.updateApp;
    const text = appUpdateNote || (!appOld || via === 'usb' ? t('status.updateAvailable', { version: u.latest })
      : t(tap ? 'status.updateTap' : 'status.updateUsb', { version: u.latest }));
    const s = h('span', 'upd' + (tap ? ' tap' : ''), rich(text));
    if (tap) { s.dataset.appUpdate = '1'; s.setAttribute('role', 'button'); s.tabIndex = 0; }
    kids.push(h('span', 'sep', '·'), s);
    if (!el.dataset.appUpdateTap) {
      // on the line itself, which is rebuilt every 30 seconds and on each state update, so a tap between two rebuilds
      // still counts; Enter and Space work it from a keyboard too, like a button
      el.dataset.appUpdateTap = '1';
      const update = (ev) => {
        ev.stopPropagation();
        haptic();
        try { bridge?.updateApp?.(); } catch (_) {}
      };
      el.addEventListener('click', (ev) => { if (ev.target.closest?.('[data-app-update]')) update(ev); });
      el.addEventListener('keydown', (ev) => {
        if ((ev.key !== 'Enter' && ev.key !== ' ') || !ev.target.closest?.('[data-app-update]')) return;
        ev.preventDefault();
        update(ev);
      });
    }
  }
  // the line as it is, in the same size (its height follows its font, and that the card) and look, stays: it is asked for with every state, and hardly ever changes
  const mark = kids.map((k) => k.outerHTML).join('') + '|' + boxOf(el).join('x') + '|' + lookCount;
  if (el.pbStatusMark === mark && el.firstChild) return;
  el.pbStatusMark = mark;
  // the rebuild replaces the update notice: a keyboard that was on it stays on it
  const hadFocus = el.contains(document.activeElement) && document.activeElement.matches('[data-app-update]');
  el.replaceChildren(...kids);
  if (hadFocus) el.querySelector('[data-app-update]')?.focus();
  // Too long for the widget: drop the quota summaries, the most dispensable part.
  while (el.scrollWidth > el.clientWidth + 1 && el.querySelector('.qm')) [...el.querySelectorAll('.qm')].pop().remove();
  el.pbStatusFit?.(el); // a widget that shortens it further for its card (the side-by-side clock, #2276)
}

// ---------------------------------------------------------------- shortcuts
export async function runShortcut(btn, id, hold = false) {
  haptic();
  btn.classList.remove('ok', 'err');
  btn.classList.add('busy');
  let ok = false;
  // hold: the agent runs the key's own long-press shortcut; the phone still sends only this key's id
  try { await api('/run/' + encodeURIComponent(id) + (hold ? '?hold=true' : ''), 'POST', 5000); ok = true; } catch (_) {}
  btn.classList.remove('busy');
  btn.classList.add(ok ? 'ok' : 'err');
  setTimeout(() => btn.classList.remove('ok', 'err'), 900);
}

/** What goes in a key's icon box. With iconStyle "tile" a single emoji we have a line icon for becomes that icon on a
 *  rounded tile in the key's colour (drawn here, so every platform shows the same); anything else (text, an emoji with no
 *  line icon, several emoji) stays as `rich` draws it. */
export function keyGlyph(s) {
  if (isFolder(s) && !s.icon) return folderGlyph(s);
  const name = s.iconStyle === 'tile' ? emojiIcon(s.icon) : undefined;
  if (!name) return s.icon ? rich(s.icon) : '•';
  const tile = h('span', 'k-tilebg', icon(name));
  tile.style.setProperty('--k', s.color || '#6b7280'); // the tile's own, so a cycle key's tile follows the face it shows
  tile.style.setProperty('--k-fg', window.PhoneBoxTileFg ? window.PhoneBoxTileFg(s.color) : '#fff');
  return tile;
}
const isTile = (g) => g instanceof Element && g.classList.contains('k-tilebg');

const ICON_SIZES = new Set(['m', 'l', 'max']); // the agent only sends these; anything else is ignored, never a bad class token
const ICON_SIZE_CLASSES = [...ICON_SIZES].map((z) => 'k-isz-' + z);

/** A shortcut key. The Big button's options: with `cover`, a picture the user uploaded becomes the key's background
 *  instead of the centred icon; without `label`, the key shows no name (screen readers still get it). `mark`: the key that
 *  shows how the run went instead of this one (a folder closes on a tap, so its own key does). */
export function keyButton(s, { cover = false, label = true, mark = null } = {}) {
  const glyph = keyGlyph(s);
  const icon = h('span', 'k-icon', glyph);
  const b = h('button', 'key' + (isTile(glyph) ? ' k-tile' : '') + (s.toggle ? ' toggle' : '') + (s.cycle ? ' cycle' : '') + (label ? '' : ' k-nolabel'), icon, h('span', 'k-label', s.label));
  // The agent accepts a blank label, and a filled key hides its icon, so the id keeps the button named when no text
  // is shown; visible text names it otherwise.
  const name = String(s.label || '').trim();
  if (!label || !name) b.setAttribute('aria-label', name || s.id);
  b.style.setProperty('--k', s.color || '#6b7280');
  if (ICON_SIZES.has(s.iconSize)) b.classList.add('k-isz-' + s.iconSize);
  b.dataset.id = s.id;
  b._cover = cover;
  // a key with a sub page: a tap runs it and opens the page, a long press only opens the page
  const run = () => runShortcut(mark || b, s.id);
  const open = () => openSubPage(s.subPage);
  const tap = s.subPage && !s.subPageHold ? () => { run(); open(); } : run;
  if (isFolder(s)) { // a tap opens it, and holding it does nothing
    b.setAttribute('aria-haspopup', 'dialog');
    holdToRun(b, () => { haptic(); openFolder(s, b); }, () => {});
  } else if (s.subPage) holdToRun(b, tap, () => { haptic(); open(); });
  else if (s.hold) holdToRun(b, tap, () => runShortcut(mark || b, s.id, true));
  else b.addEventListener('click', tap);
  // Only an upload fills the key: a program's own icon is 32 px on Windows, 64 px on macOS, and on Linux whatever logo
  // the icon theme has, none of them a picture the user chose for the button. The agent says which is which, since the
  // picture's size cannot tell (an SVG reports a default size, often 24 px from an icon set). The same goes for the
  // icon size: only an upload is sized by it, a program's own icon keeps its size.
  if (s.iconRev != null) applyShortcutIcon(b, icon, s.id, s.iconRev, cover && s.iconUpload === true, s.iconUpload === true);
  return b;
}

const HOLD_MS = 500, HOLD_SLOP = 12;
/** A key with a long press: a tap runs `tap`, holding it for half a second runs `hold` instead (and the tap that ends
 *  the hold does nothing). Moving the finger more than a few pixels turns it into a scroll, not a hold.
 *  Only the pointer that started the press counts (a second finger, or a mouse's right button, never starts or ends one). */
function holdToRun(b, tap, hold) {
  let timer = 0, held = false, owner = null, x0 = 0, y0 = 0;
  const cancel = () => { clearTimeout(timer); timer = 0; };
  b.addEventListener('pointerdown', (e) => {
    if (owner !== null || (e.pointerType === 'mouse' && e.button !== 0)) return;
    owner = e.pointerId; held = false; x0 = e.clientX; y0 = e.clientY; cancel();
    timer = setTimeout(() => { timer = 0; held = true; hold(); }, HOLD_MS);
  });
  b.addEventListener('pointermove', (e) => { if (timer && e.pointerId === owner && Math.hypot(e.clientX - x0, e.clientY - y0) > HOLD_SLOP) cancel(); });
  // the press is over when its own pointer lifts or is taken over (a scroll); `held` stays set until the click that follows
  for (const ev of ['pointerup', 'pointercancel', 'pointerleave']) b.addEventListener(ev, (e) => { if (e.pointerId === owner) { cancel(); owner = null; } });
  b.addEventListener('contextmenu', (e) => e.preventDefault()); // Android's WebView opens a menu on a long press
  b.addEventListener('click', () => { if (held) held = false; else tap(); });
}

/** Shows another shortcut's face on a key: a cycle key shows the key that ran last, with its icon (emoji, program icon or
 *  upload) and name; the key's own picture is taken off. Shown with the key's own shortcut it restores the key's face. */
export function setKeyFace(b, s, cover = false) {
  b._panelPictureAttempt = null;
  b.dataset.face = s.id === b.dataset.id ? '' : s.id;
  b.querySelectorAll('.k-bg, .k-shade').forEach((n) => n.remove());
  b.classList.remove('k-cover', 'k-tile', ...ICON_SIZE_CLASSES);
  if (ICON_SIZES.has(s.iconSize)) b.classList.add('k-isz-' + s.iconSize);
  const icon = b.querySelector('.k-icon');
  icon.classList.remove('k-icon-img', 'k-icon-up');
  const glyph = keyGlyph(s);
  b.classList.toggle('k-tile', isTile(glyph));
  icon.replaceChildren(glyph);
  b.querySelector('.k-label').textContent = s.label;
  // a key that had no visible name is named by its id; the name follows the face
  if (b.hasAttribute('aria-label')) b.setAttribute('aria-label', String(s.label || '').trim() || s.id);
  if (s.iconRev != null) applyShortcutIcon(b, icon, s.id, s.iconRev, cover && s.iconUpload === true, s.iconUpload === true);
}

// The WebView keeps decoded pictures by URL (#1346). The revision changes when settings replace or remove the picture.
export const shortcutIconUrl = (id, rev) => `${API}/shortcuts/icon?id=${encodeURIComponent(id)}&v=${encodeURIComponent(String(rev))}`;

/** `rev`: the agent's iconRev, which changes when the picture does. `cover`: ask for the upload only and fill the key
 *  with it. `upload`: the picture the agent serves is an upload, so the key's icon size applies to it (k-icon-up); a
 *  program's own icon is not resized. */
function applyShortcutIcon(b, icon, id, rev, cover, upload) {
  loadPanelPicture(b, shortcutIconUrl(id, rev), (img, asCover) => {
    b.classList.remove('k-tile'); // a picture is not drawn on a tile: the key keeps its own colour (it stays if the picture fails)
    if (asCover) {
      img.className = 'k-bg';
      img.alt = '';
      b.prepend(img, h('span', 'k-shade'));
      b.classList.add('k-cover');
    } else {
      icon.replaceChildren(img);
      icon.classList.add('k-icon-img');
      icon.classList.toggle('k-icon-up', !cover && upload === true);
    }
  }, cover);
}

// Device pictures and shortcut keys may stay mounted across an outage. Retry only interrupted
// requests after settings arrive, leaving the label or built-in icon in place until the image loads.
export function loadPanelPicture(b, url, show, cover = false) {
  const request = appliedConfigRequest;
  const offlineAtStart = online === false;
  const offlineGenerationAtStart = offlineGeneration;
  const attempt = { retry: null };
  b._panelPictureAttempt = attempt;
  const current = () => b._panelPictureAttempt === attempt;
  const canRetry = () => b.isConnected && appliedConfigRequest > request;
  const retry = () => loadPanelPicture(b, url, show, cover);
  const interrupted = () => offlineAtStart || offlineGeneration !== offlineGenerationAtStart;
  let failedBeforeState = false;
  const retryAfterInterruption = () => {
    // A request started offline may finish after the reconnect's settings read has already succeeded.
    if (interrupted() && canRetry()) {
      retry();
      return true;
    }
    if (interrupted() || failedBeforeState) {
      attempt.retry = () => {
        // Keep a failed startup image eligible until the first state confirms whether there was an outage.
        if (interrupted()) retry();
        else if (online === true) attempt.retry = null;
      };
    }
    return false;
  };
  const load = (asCover) => {
    const img = new Image();
    img.onload = () => {
      if (!current()) return;
      // The fallback may finish after reconnect made the uploaded cover available again.
      if (cover && !asCover && retryAfterInterruption()) return;
      show(img, asCover);
    };
    img.onerror = () => {
      if (!current()) return;
      if (online === null) failedBeforeState = true;
      if (asCover) {
        if (interrupted() && canRetry()) {
          retry();
          return;
        }
        // If the upload was removed after the config was read, the program icon must stay centred.
        load(false);
        return;
      }
      retryAfterInterruption();
    };
    img.src = url + (asCover ? '&upload=true' : '');
  };
  load(cover);
}

// ---------------------------------------------------------------- media (shared state, any number of widgets)
export let media = null;          // last media state + the time it was received
export let volDragging = null;
export function setVolDragging(control, dragging) {
  if (dragging) volDragging = control;
  else if (volDragging === control) volDragging = null;
}
// the agent says how old the position was when it sent it (it was read up to a second before the 1 s tick sent it);
// counting from "that long before it arrived" keeps the bar from running behind. Capped: a bogus age must not jump it.
const mediaSampleAt = (m) => performance.now() - Math.min(Math.max(Number(m?.ageMs) || 0, 0), 5000);
export const mediaRate = (m) => {
  const r = Number(m?.playbackRate);
  return Number.isFinite(r) && r > 0 ? r : 1;
};
export const mediaPosMs = (m, now = performance.now()) => {
  if (!m) return 0;
  const elapsed = m.playing ? Math.max(0, now - m.at) * mediaRate(m) : 0;
  const pos = (Number(m.posMs) || 0) + elapsed;
  return m.durMs > 0 ? Math.min(m.durMs, Math.max(0, pos)) : Math.max(0, pos);
};
// the same song in two readings: two songs can share a title ("Intro"), so the artist, album and length count too
const sameSong = (a, b) => a.title === b.title && a.app === b.app && a.artist === b.artist && a.album === b.album
  && a.durMs === b.durMs && !!a.phone === !!b.phone;
const PLAY_HOLD_MS = 2500;
/** Play/pause was tapped: the button switches now and holds that state while the player catches up (see mediaFrom).
 * Returns the hold, for endPlayHold, or 0 when there is no song to switch. */
export function tapPlayPause(target = media) {
  const tr = target?.phone ? phoneTrack : (target ? agentTrack : media);
  if (!tr) return 0;
  const now = performance.now();
  // what the player last reported, its state and its position: a tap while a hold is pending keeps the one the hold
  // has, also just after its deadline (it is cleared 50 ms later), so a tapped state is never taken for a reported one
  const real = tr.playHold && tr.playReal ? tr.playReal : { playing: !!tr.playing, posMs: tr.posMs, at: tr.at };
  tr.posMs = mediaPosMs(tr, now);
  tr.playing = !tr.playing;
  tr.at = now;
  tr.playReal = real;
  const hold = tr.playHold = now + PLAY_HOLD_MS;
  // a reading may never follow (the phone's own player reports only changes): the hold must end by itself
  setTimeout(() => endPlayHold(hold), PLAY_HOLD_MS + 50);
  return hold;
}
const SEEK_HOLD_MS = 2500;
/** The user moved the song to [ms]: shown at once and held until the player's readings have it (see mediaFrom). The
 * seek is kept apart from playReal, the reported state a pending play/pause hold falls back to: endPlayHold takes
 * whichever of the two is newer, so a report from before the seek never moves the song back. */
export function seekMedia(ms, target = media) {
  const tr = target?.phone ? phoneTrack : (target ? agentTrack : media);
  if (!tr) return;
  const now = performance.now();
  tr.posMs = ms;
  tr.at = now;
  tr.hold = now + SEEK_HOLD_MS;
  tr.seek = { posMs: ms, at: now };
}
// where the last seek put [m], counted on in the state the player reported (a paused song stays where it was moved to)
const seekPosMs = (m, playing, now) => mediaPosMs({ ...m, playing, posMs: m.seek.posMs, at: m.seek.at }, now);
/** Ends [hold] and shows the state the player last reported; nothing if a newer tap or a reading that agreed ended it. */
export function endPlayHold(hold) {
  if (!hold) return;
  const tr = agentTrack?.playHold === hold ? agentTrack : (phoneTrack?.playHold === hold ? phoneTrack : (media?.playHold === hold ? media : null));
  if (!tr) return;
  tr.playHold = 0;
  const real = tr.playReal;
  tr.playReal = null;
  if (real) {
    // counted from the player's own report, not from the tapped state: a paused song stays where it paused. A seek
    // made after that report is newer, and the song stays where it was moved to.
    const now = performance.now();
    tr.posMs = tr.seek && tr.seek.at > real.at ? seekPosMs(tr, real.playing, now) : mediaPosMs({ ...tr, ...real }, now);
    tr.playing = real.playing;
    tr.at = now;
  }
  emit('state');
}
// The next sample of the same track is not trusted blindly: the bar is counted on the phone between samples, and each
// sample is a second old and read at a slightly different moment, so taking it as is makes the time stutter. A bar
// within 0.3 s of the sample stays as it is, up to 1.5 s off it moves 30 % of the way, and anything bigger (a seek, a
// pause, a new track, a different source) snaps.
export function mediaFrom(prev, m) {
  if (!m) return null;
  const next = { ...m, at: mediaSampleAt(m) };
  const now = performance.now();
  // just after play/pause was tapped the player may still report its old state for a moment: keep the tapped state
  // (and its position) until a sample agrees with it, the song changes or the hold runs out. The sample, state and
  // position, is kept as playReal: it is what the widget shows when the hold ends without another one (see tapPlayPause)
  if (prev?.playHold > now && prev.playing !== m.playing && sameSong(prev, m)) {
    // a seek being held keeps its position over a sample that does not have it yet, as below: the hold ends there
    const seek = prev.hold > now && prev.seek ? seekPosMs(prev, !!prev.playReal?.playing, now) : null;
    const playReal = seek !== null && Math.abs(mediaPosMs(next, now) - seek) >= 1500
      ? { playing: !!m.playing, posMs: seek, at: now }
      : { playing: !!m.playing, posMs: next.posMs, at: next.at };
    return { ...next, playing: prev.playing, posMs: mediaPosMs(prev, now), at: now, playHold: prev.playHold, playReal, hold: prev.hold, seek: prev.seek };
  }
  // just after the user moved the position bar the agent's samples still hold the old position for a moment: keep the
  // chosen one until a sample agrees with it (or the hold runs out)
  if (prev?.hold > now && prev.title === m.title && prev.app === m.app) {
    const target = mediaPosMs(prev, now);
    if (Math.abs(mediaPosMs(next, now) - target) >= 1500) {
      return mediaRate(prev) === mediaRate(next)
        ? { ...next, posMs: prev.posMs, at: prev.at, hold: prev.hold, seek: prev.seek }
        : { ...next, posMs: target, at: now, hold: prev.hold, seek: prev.seek };
    }
    // the sample has the new position: the hold ends, but the seek's mark stays for this one reading, or a widget that
    // has not drawn since the seek would never see that there was one
    next.seek = prev.seek;
  }
  if (!prev || !prev.playing || !m.playing || prev.title !== m.title || prev.app !== m.app || prev.durMs !== m.durMs || mediaRate(prev) !== mediaRate(next)) return next;
  const shown = mediaPosMs(prev, now);
  const off = mediaPosMs(next, now) - shown;
  if (Math.abs(off) < 300) return { ...next, posMs: prev.posMs, at: prev.at };
  if (Math.abs(off) < 1500) return { ...next, posMs: shown + off * 0.3, at: now };
  return next;
}
// The phone's own music (Android's media sessions, read by the app; it never leaves the phone). Each Now playing widget
// decides via its `source` option (`auto`, `auto-phone`, `phone`, `pc`) which side to follow; both smoothed tracks are
// kept independently so switching sides or mounting two widgets never disturbs the other source's timeline or holds.
// D.state.media stays the agent's own reading: the whole of D.state is handed to Custom HTML widgets, and the phone's song must
// not reach their scripts.
let agentMedia = null;   // what the agent said last
let agentTrack = null;   // smoothed agent track (retains timeline & optimistic play/seek holds)
let phoneMedia = null;   // what the phone plays (the app's media object, with phone: true), or null
let phoneTrack = null;   // smoothed phone track (retains timeline & optimistic play/seek holds)
let phoneJson = 'null';  // the last message from the phone, to tell a repeat from a change
let phoneMediaRead = false;
const MEDIA_CHOICE_KEY = 'pb-media-choice';
let mediaChoiceMap = null; // widgetKey -> 'phone' | 'mac' (restored from localStorage, kept in memory)
function loadChoiceMap() {
  if (mediaChoiceMap) return mediaChoiceMap;
  const map = Object.create(null);
  try {
    const raw = localStorage.getItem(MEDIA_CHOICE_KEY);
    const parsed = raw ? JSON.parse(raw) : null;
    if (parsed && typeof parsed === 'object') {
      for (const k of Object.keys(parsed)) {
        if (parsed[k] === 'phone' || parsed[k] === 'mac') map[k] = parsed[k];
      }
    }
  } catch (_) {}
  mediaChoiceMap = map;
  return map;
}
function readMediaChoice(widgetKey = '') {
  const map = loadChoiceMap();
  const v = widgetKey ? (map[widgetKey] || map['']) : map[''];
  return v === 'phone' || v === 'mac' ? v : null;
}
function writeMediaChoice(widgetKey, choice) {
  const map = loadChoiceMap();
  map[widgetKey || ''] = choice;
  try {
    localStorage.setItem(MEDIA_CHOICE_KEY, JSON.stringify(map));
  } catch (_) {}
}
const reportedPlaying = (t) => (t?.playHold && t.playReal ? !!t.playReal.playing : !!t?.playing);
function ensurePhoneMediaRead() {
  if (phoneMediaRead) return;
  phoneMediaRead = true;
  try {
    const j = bridge?.phoneMedia?.();
    if (j && j !== 'null') {
      phoneMedia = JSON.parse(j);
      // phoneJson is left to the first onPhoneMedia(): that one also sets the shared `media` for the other modules (the
      // Pet's musicPlaying), and a matching phoneJson would make it return before it does
      phoneTrack = mediaFrom(null, { ...phoneMedia, ageMs: 0 });
    }
  } catch (_) {}
}
// While the phone has a song an Auto widget offers a switch (computer | phone), so one can look at, or go back to,
// either side. A tap persists that widget's choice in localStorage so it survives reloads and temporary pauses.
let mediaChoice = null; // 'phone' | 'mac' | null (default/shared choice for module-level `media`)
const lastShownByKey = new Map(); // widgetKey -> 'phone' | 'mac'
export let swapOn = false;    // the switch is shown (for default resolution)
export let swapPhone = false; // and it points at the phone's side (for default resolution)
export const setMediaChoice = (choice, widgetKey = '') => {
  const next = choice === 'phone' ? 'phone' : 'mac';
  mediaChoice = next;
  writeMediaChoice(widgetKey, next);
  setMediaState(agentMedia, false);
};
/** Resolves which track and swap state a Now playing widget should show for its configured [source] and [widgetKey]. */
export function resolveMedia(source = 'auto', widgetKey = '') {
  ensurePhoneMediaRead();
  const mode = source === 'auto-phone' || source === 'phone' || source === 'pc' ? source : 'auto';
  if (mode === 'pc') return { media: agentTrack, swapOn: false, swapPhone: false };
  if (mode === 'phone') return { media: phoneTrack, swapOn: false, swapPhone: false };
  const choice = readMediaChoice(widgetKey) || (widgetKey ? null : mediaChoice);
  const hasPhoneSide = !!(phoneTrack || phoneMediaPlayers().length);
  const both = !!(phoneTrack && agentTrack);
  let out;
  if (hasPhoneSide && choice) out = choice === 'phone' ? phoneTrack : agentTrack;
  else if (mode === 'auto-phone') {
    if (reportedPlaying(phoneTrack)) out = phoneTrack;
    else if (reportedPlaying(agentTrack)) out = agentTrack;
    else if (both) out = (lastShownByKey.get(widgetKey) || 'phone') === 'mac' ? agentTrack : phoneTrack;
    else out = phoneTrack || agentTrack;
  } else {
    if (reportedPlaying(agentTrack)) out = agentTrack;
    else if (reportedPlaying(phoneTrack)) out = phoneTrack;
    else if (both) out = (lastShownByKey.get(widgetKey) || 'mac') === 'phone' ? phoneTrack : agentTrack;
    else out = phoneTrack || agentTrack;
  }
  if (out) lastShownByKey.set(widgetKey, out.phone ? 'phone' : 'mac');
  return { media: out || null, swapOn: hasPhoneSide, swapPhone: !!(out ? out.phone : (hasPhoneSide && choice === 'phone')) };
}
/** Updates the agent's track when [fresh] is true and returns the default resolved track for module-level consumers. */
export function effectiveMedia(fromAgentState, fresh = true) {
  if (fresh) {
    agentMedia = fromAgentState || null;
    agentTrack = mediaFrom(agentTrack, agentMedia);
  }
  const r = resolveMedia('auto', '');
  swapOn = r.swapOn;
  swapPhone = r.swapPhone;
  return r.media;
}
export const phoneMediaControl = (action, ms) => { try { return !!bridge?.phoneMediaControl?.(action, ms || 0); } catch (_) { return false; } };
let phonePlayersAt = -1e9, phonePlayersNow = [], phonePlayersRead = false;
const phonePlayerIcons = new Map();
export const phoneMediaPlayers = () => {
  const now = performance.now();
  if (now - phonePlayersAt < 3000 && now >= phonePlayersAt) return phonePlayersNow;
  phonePlayersRead = true;
  try {
    const j = bridge?.phoneMediaPlayers?.();
    const parsed = j ? JSON.parse(j) : [];
    phonePlayersNow = Array.isArray(parsed) ? parsed : [];
  } catch (_) { phonePlayersNow = []; }
  phonePlayersAt = now;
  return phonePlayersNow;
};
function refreshPhonePlayersOnWake() {
  if (!phonePlayersRead || !bridge?.phoneMediaPlayers) return;
  const sig = (list) => list.map((p) => `${p.pkg}:${p.name || ''}:${p.playing ? 1 : 0}:${p.paused ? 1 : 0}:${p.selected ? 1 : 0}:${p.pinned ? 1 : 0}`).join('\n');
  const prev = sig(phonePlayersNow);
  phonePlayersAt = -1e9;
  if (sig(phoneMediaPlayers()) !== prev) emit('state');
}
export const phoneMediaPlayerIcon = (pkg) => {
  if (!pkg) return '';
  if (phonePlayerIcons.has(pkg)) return phonePlayerIcons.get(pkg);
  let src = '';
  try { src = bridge?.phoneMediaPlayerIcon?.(pkg) || ''; } catch (_) {}
  phonePlayerIcons.set(pkg, src);
  return src;
};
export const selectPhoneMediaPlayer = (pkg) => {
  phonePlayersAt = -1e9;
  try { return !!bridge?.selectPhoneMediaPlayer?.(pkg); } catch (_) { return false; }
};
export const openPhoneMediaPlayer = (pkg = '') => {
  try { return !!bridge?.openPhoneMediaPlayer?.(pkg || ''); } catch (_) { return false; }
};
export const setPhoneMediaPlayerOrder = (pkgs) => {
  if (!Array.isArray(pkgs) || !pkgs.length) return false;
  const clean = pkgs.filter((p) => typeof p === 'string' && p.length > 0);
  if (!clean.length) return false;
  const byPkg = new Map(phonePlayersNow.map((p) => [p.pkg, p]));
  const reordered = clean.map((pkg) => byPkg.get(pkg)).filter(Boolean);
  for (const p of phonePlayersNow) if (!clean.includes(p.pkg)) reordered.push(p);
  if (reordered.length) phonePlayersNow = reordered;
  phonePlayersAt = -1e9;
  try { return !!bridge?.setPhoneMediaPlayerOrder?.(clean.join(',')); } catch (_) { return false; }
};
// the volume row follows the song shown: the phone's own media volume for the phone's song, the computer's otherwise
// a bridge call every second the widget redraws would be wasteful: the reading is kept for a few seconds, and dropped when the panel changes it
let audioAt = -1e9, audioNow = null;
export const phoneAudio = () => {
  const now = performance.now();
  if (now - audioAt < 3000 && now >= audioAt) return audioNow;
  try { const j = bridge?.phoneAudio?.(); audioNow = j && j !== 'null' ? JSON.parse(j) : null; } catch (_) { audioNow = null; }
  audioAt = now;
  return audioNow;
};
export const invalidatePhoneAudio = () => { audioAt = -1e9; };
export const phoneVolume = (percent) => { audioAt = -1e9; try { return !!bridge?.phoneVolume?.(percent); } catch (_) { return false; } };
export const phoneMute = () => { audioAt = -1e9; try { return !!bridge?.phoneMute?.(); } catch (_) { return false; } };
export const phoneMediaArt = (id) => { try { return bridge?.phoneMediaArt?.(id) || ''; } catch (_) { return ''; } };
window.onPhoneMedia = (json) => {
  phonePlayersAt = -1e9;
  const next = json && json !== 'null' ? json : 'null';
  if (phoneMediaRead && next === phoneJson) return; // the same message again (null after null, with the switch off): nothing to do
  phoneJson = next;
  const hadPhone = !!phoneTrack;
  try { phoneMedia = next === 'null' ? null : JSON.parse(next); } catch (_) { phoneMedia = null; }
  phoneTrack = phoneMedia ? mediaFrom(phoneTrack, { ...phoneMedia, ageMs: 0 }) : null;
  phoneMediaRead = true;
  const wasPhone = !!media?.phone, wasSwap = swapOn;
  const shown = effectiveMedia(agentMedia, false);
  // nothing on the phone before or now, and the computer's song stays shown: no redraw needed
  if (!phoneTrack && !hadPhone && !shown?.phone && !wasPhone && swapOn === wasSwap) return;
  media = shown;
  emit('state');
};
export const setMediaState = (m, fresh = true) => {
  if (fresh && D.state) D.state.media = m || null; // the agent's own reading, never the phone's
  media = effectiveMedia(m, fresh);
  emit('state');
};
// The state frame carries the agent's last media reading; it reads the players every second only while someone asks.
// A Now playing or Synced lyrics widget on the page on screen asks every few seconds (#523: on macOS each reading
// starts a process, so a panel that is merely on screen must not keep it reading).
let mediaAsked = 0, mediaInflight = false, mediaRetryTimer = 0, mediaForcedInflight = false;
let mediaEpoch = 0, mediaInflightEpoch = -1, mediaRefreshAfter = false;
function clearMediaRetry() { clearTimeout(mediaRetryTimer); mediaRetryTimer = 0; }
function invalidateMediaFlight() { mediaEpoch++; clearMediaRetry(); }
async function watchMedia(now = false, retry = false) {
  if (!online || idle() || nightOn || !pageOf('media')) { clearMediaRetry(); return; }
  if (mediaInflight) {
    if (now) {
      if (mediaInflightEpoch !== mediaEpoch) mediaRefreshAfter = true;
      else mediaForcedInflight = true;
    }
    return;
  }
  if (!now && Date.now() - mediaAsked < 4000) return;
  clearMediaRetry();
  const epoch = mediaEpoch;
  mediaAsked = Date.now();
  mediaInflight = true;
  mediaInflightEpoch = epoch;
  mediaForcedInflight = now;
  mediaRefreshAfter = false;
  let ok = false;
  try {
    const res = await api('/media');
    if (epoch === mediaEpoch && res && typeof res === 'object' && 'media' in res) setMediaState(res.media);
    ok = true;
  } catch (_) {
    if (epoch === mediaEpoch) mediaAsked = 0; // a failed read must not hold back the next scheduled tick or retry
  } finally {
    const stale = epoch !== mediaEpoch;
    const followUp = mediaRefreshAfter && online && !idle() && !nightOn && pageOf('media');
    const shouldRetry = !stale && !ok && mediaForcedInflight && !retry && online && !idle() && !nightOn && pageOf('media');
    mediaInflight = false;
    mediaInflightEpoch = -1;
    mediaForcedInflight = false;
    mediaRefreshAfter = false;
    if (followUp) watchMedia(true);
    else if (shouldRetry) mediaRetryTimer = setTimeout(() => { mediaRetryTimer = 0; watchMedia(true, true); }, 500);
  }
}
// The background glow: the accent colour (Settings › Display), or the album art's colour while music plays.
export let DEFAULT_AMBIENT = '45, 212, 191';
export let artTint = true;
export let currentArtColor = null;
export const setArtColor = (c, img = null) => { currentArtColor = c; currentArtImg = img; setAmbient(c); setAlbumArt(img); };
/** A media widget is going away (destroy()): its cover stops colouring the page at Vivid and Immersive, after the wait
 * for a next cover, so a rebuilt widget that brings it back first leaves no flash. Subtle's glow stays as it was. */
export const releaseArt = (img) => { if (img && img === currentArtImg) { currentArtImg = null; setAlbumArt(null); } };
export const hexToRgb = (hex) => { const m = /^#?([0-9a-f]{6})$/i.exec(hex || ''); if (!m) return null; const n = parseInt(m[1], 16); return `${n >> 16}, ${(n >> 8) & 255}, ${n & 255}`; };

export function averageColor(img) {
  try {
    const c = document.createElement('canvas');
    c.width = c.height = 16;
    const g = c.getContext('2d');
    g.drawImage(img, 0, 0, 16, 16);
    const d = g.getImageData(0, 0, 16, 16).data;
    let r = 0, gg = 0, b = 0, n = 0;
    for (let i = 0; i < d.length; i += 4) {
      const mx = Math.max(d[i], d[i + 1], d[i + 2]), mn = Math.min(d[i], d[i + 1], d[i + 2]);
      if (mx < 30 || mx - mn < 20) continue; // skip very dark / grey pixels
      r += d[i]; gg += d[i + 1]; b += d[i + 2]; n++;
    }
    if (!n) return null;
    const [R, G, B] = [r / n, gg / n, b / n];
    const k = 220 / (Math.max(R, G, B) || 1); // normalise brightness
    return [R, G, B].map((v) => Math.round(Math.min(255, v * k))).join(', ');
  } catch (_) { return null; }
}
export const setAmbient = (rgb) => document.documentElement.style.setProperty('--ambient', (artTint && rgb) || DEFAULT_AMBIENT);

// ---------------------------------------------------------------- album art tint: Vivid and Immersive (#1802)
// display.artTint, or a page's own appearance.artTint: off, subtle (the faint glow of the average colour above, as it
// always was), vivid or immersive. These two take the cover's main colours: a small weighted k-means in OKLab (colourful
// pixels count more, so a pink-and-yellow cover gives pink and yellow, not their muddy average), each colour kept at its
// hue and moved in lightness until the theme's secondary text (--muted) keeps 4.5:1 on it, on the bare background and
// through a card. CSS gradients blend in sRGB, which never makes a mix lighter than its lightest stop, so with light text
// the bound holds everywhere; with dark text two overlapping glows of different hues can come out a little darker than
// either, so that side keeps 4.7:1. Two layers crossfade on opacity; nothing moves once a fade is done, and nothing
// fades with Reduce motion or on the night screen (style.css). E-ink draws no colours at all: gradients band there, so
// Vivid and Immersive show as Subtle.
export const tintLevel = (v) => (v === false || v === 'off' ? 'off' : v === 'vivid' || v === 'immersive' ? v : 'subtle');
let displayTint = 'subtle';
let currentArtImg = null;
/** The tint of the page on screen: its own (Page appearance) or Display's; on e-ink never more than Subtle. */
const shownTint = () => {
  const own = pages[curPage]?.appearance?.artTint, level = own ? tintLevel(own) : displayTint;
  return eInk && (level === 'vivid' || level === 'immersive') ? 'subtle' : level;
};
const TINT_GLOWS = [[20, 30, 44, 80], [86, 18, 40, 72], [66, 95, 42, 76], [3, 98, 34, 62]]; // x %, y %, width %, height %
const toLinear = (c) => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4);
const toGamma = (c) => { c = Math.min(1, Math.max(0, c)); return c <= 0.0031308 ? 12.92 * c : 1.055 * c ** (1 / 2.4) - 0.055; };
function linearToOklab(r, g, b) {
  const l = Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
  const m = Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
  const s = Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
  return [0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
    0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s];
}
function oklabToLinear(L, a, b) {
  const l = (L + 0.3963377774 * a + 0.2158037573 * b) ** 3, m = (L - 0.1055613458 * a - 0.0638541728 * b) ** 3;
  const s = (L - 0.0894841775 * a - 1.2914855480 * b) ** 3;
  return [4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
    -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s];
}
const clamp01 = (v) => Math.min(1, Math.max(0, v));
const luminanceOf = ([r, g, b]) => 0.2126 * clamp01(r) + 0.7152 * clamp01(g) + 0.0722 * clamp01(b);
const cssColour = (s) => {
  const hex = /^#([0-9a-f]{6})$/i.exec(s.trim());
  if (hex) { const n = parseInt(hex[1], 16); return [n >> 16, (n >> 8) & 255, n & 255]; }
  return (s.match(/[\d.]+/g) || []).slice(0, 3).map(Number);
};
/** What the colours must keep, from the theme: light secondary text wants them dark, dark text (white theme) light. */
// Read once per theme (applyDisplay): reading styles right after a cover changes --ambient forced a style recalculation,
// about 30 ms on a small phone.
let tintBoundsOf = null;
function tintBounds() {
  if (tintBoundsOf) return tintBoundsOf;
  const css = getComputedStyle(document.body); // themes set their colours on <body> (body[data-theme="white"] …)
  const muted = luminanceOf(cssColour(css.getPropertyValue('--muted') || '#8a94a3').map((c) => toLinear(c / 255)));
  const card = (css.getPropertyValue('--card-rgb') || '255, 255, 255').split(',').map((c) => Number(c) / 255);
  const alpha = clamp01(Number.parseFloat(css.getPropertyValue('--card-alpha')) || 0);
  const lightText = muted > 0.18;
  // dark text gets a margin (4.7:1): two light glows of different hues mixed in sRGB can be a little darker than either
  tintBoundsOf = { lightText, card, alpha, max: (muted + 0.05) / 4.5 - 0.05, min: (muted + 0.05) * 4.7 - 0.05 };
  return tintBoundsOf;
}
const inGamut = (lin) => lin.every((c) => c >= -1e-4 && c <= 1 + 1e-4);
/** True when the colour keeps the bound on the bare background and seen through a card (blended in sRGB). */
function keepsBound(lin, b) {
  const under = luminanceOf(lin.map((c, i) => toLinear(toGamma(c) * (1 - b.alpha) + b.card[i] * b.alpha)));
  return b.lightText ? Math.max(luminanceOf(lin), under) <= b.max : Math.min(luminanceOf(lin), under) >= b.min;
}
/** The colour of this OKLab lightness and hue with as much chroma as sRGB shows, moved in lightness to the bound: the
 * lightness is searched by halving (darker for light text, lighter for dark text), not stepped. */
function fitColour(L, hue, chroma, b) {
  const at = (l) => {
    let lo = 0, hi = chroma;
    for (let j = 0; j < 14; j++) { const mid = (lo + hi) / 2; if (inGamut(oklabToLinear(l, mid * Math.cos(hue), mid * Math.sin(hue)))) lo = mid; else hi = mid; }
    return [l, lo * Math.cos(hue), lo * Math.sin(hue)];
  };
  let lab = at(L);
  if (keepsBound(oklabToLinear(...lab), b)) return lab;
  let ok = b.lightText ? 0 : 1, bad = L; // ok always keeps the bound (black, or white)
  lab = at(ok);
  for (let i = 0; i < 12; i++) {
    const mid = (ok + bad) / 2, candidate = at(mid);
    if (keepsBound(oklabToLinear(...candidate), b)) { ok = mid; lab = candidate; } else bad = mid;
  }
  return lab;
}
const labDistance = (p, q) => 0.5 * (p[0] - q[0]) ** 2 + (p[1] - q[1]) ** 2 + (p[2] - q[2]) ** 2;
let paletteOf = { src: '', colours: null };
/** Up to four OKLab colours that describe the cover, most important first; null when it cannot be read. */
function albumPalette(img) {
  const src = img.currentSrc || img.src;
  if (paletteOf.src === src) return paletteOf.colours;
  let colours = null;
  try {
    const n = 24, c = document.createElement('canvas');
    c.width = c.height = n;
    const g = c.getContext('2d', { willReadFrequently: true }); // read back on the CPU: a GPU readback cost ~9 ms there
    g.drawImage(img, 0, 0, n, n);
    const d = g.getImageData(0, 0, n, n).data, points = [];
    for (let i = 0; i < d.length; i += 4) {
      const lab = linearToOklab(toLinear(d[i] / 255), toLinear(d[i + 1] / 255), toLinear(d[i + 2] / 255));
      let w = 0.15 + Math.min(Math.hypot(lab[1], lab[2]), 0.3) * 6; // colourful pixels say more about the mood
      if (lab[0] < 0.12 || lab[0] > 0.97) w *= 0.3; // near-black and near-white ones less
      points.push([lab, w]);
    }
    const centres = [points.reduce((best, p) => (p[1] > best[1] ? p : best))[0]];
    while (centres.length < 5) centres.push(points.reduce((best, p) => {
      const score = p[1] * Math.min(...centres.map((k) => labDistance(p[0], k)));
      return score > best[0] ? [score, p[0]] : best;
    }, [-1, null])[1]);
    let sums = [];
    for (let it = 0; it < 10; it++) {
      sums = centres.map(() => [0, 0, 0, 0]);
      for (const [lab, w] of points) {
        let best = 0;
        for (let k = 1; k < centres.length; k++) if (labDistance(lab, centres[k]) < labDistance(lab, centres[best])) best = k;
        const s = sums[best]; s[0] += lab[0] * w; s[1] += lab[1] * w; s[2] += lab[2] * w; s[3] += w;
      }
      sums.forEach((s, k) => { if (s[3]) centres[k] = [s[0] / s[3], s[1] / s[3], s[2] / s[3]]; });
    }
    const merged = [];
    centres.map((k, i) => [k, sums[i][3]]).filter(([, w]) => w).sort((x, y) => y[1] - x[1])
      .forEach(([k]) => { if (merged.every((m) => labDistance(k, m) > 0.0025)) merged.push(k); });
    const colourful = merged.filter((k) => Math.hypot(k[1], k[2]) > 0.035);
    colours = (colourful.length ? colourful : merged).slice(0, 4);
  } catch (_) { colours = null; } // a cover from another origin without CORS taints the canvas: the glow stays subtle
  paletteOf = { src, colours };
  return colours;
}
const cssRgb = (lab, alpha = 1) => {
  const [r, g, b] = oklabToLinear(...lab).map((v) => Math.round(toGamma(v) * 255));
  return alpha === 1 ? `rgb(${r}, ${g}, ${b})` : `rgba(${r}, ${g}, ${b}, ${alpha})`;
};
const hueOf = (lab) => Math.atan2(lab[2], lab[1]);
const chromaOf = (lab) => Math.hypot(lab[1], lab[2]);
/** The page background for these cover colours: soft glows, Immersive also on a base of the main colour. */
function albumBackground(colours, level, b) {
  const lightness = b.lightText ? [0.45, 0.42, 0.39, 0.43] : [0.86, 0.89, 0.92, 0.88];
  const glows = colours.map((k, i) => fitColour(lightness[i], hueOf(k), chromaOf(k) > 0.035 ? Math.min(Math.max(chromaOf(k) * 1.35, 0.07), 0.22) : chromaOf(k), b));
  const first = glows[0];
  while (glows.length < 3) glows.push(fitColour(first[0] + (b.lightText ? -0.05 : 0.03) * glows.length, hueOf(first), chromaOf(first) * 0.8, b));
  const strength = level === 'immersive' ? 1 : 0.6;
  const layers = glows.map((k, i) => {
    const [x, y, w, h] = TINT_GLOWS[i];
    return `radial-gradient(ellipse ${w}% ${h}% at ${x}% ${y}%, ${cssRgb(k, strength)} 0%, ${cssRgb(k, strength * 0.55)} 40%, ${cssRgb(k, 0)} 100%)`;
  });
  if (level === 'immersive') layers.push(cssRgb(fitColour(b.lightText ? 0.10 : 0.97, hueOf(first), chromaOf(first) * 0.7, b)));
  return layers.join(', ');
}
/** The accent (--ambient: the source label, rings, the page dots) over these colours: the main colour's hue, as light
 * (or dark, on light colours) as it needs to read on them. The average colour can be the background's own hue. */
function albumAccent(colours, b) {
  const k = colours[0], c = Math.min(chromaOf(k), 0.12);
  const lab = [b.lightText ? 0.8 : 0.42, c * Math.cos(hueOf(k)), c * Math.sin(hueOf(k))];
  return oklabToLinear(...lab).map((v) => Math.round(toGamma(v) * 255)).join(', ');
}
// tintFront: the layer on screen; tintCss: the background last set (on the other layer until it fades in), tintShown: the
// one faded in; tintColours: the cover colours behind them, kept to fit again while a next cover is awaited
let tintLayers = null, tintFront = 0, tintCss = '', tintShown = '', tintAccent = '', tintColours = null;
let tintWork = 0, tintHold = 0;
// A new song reaches the panel a moment before its cover, and the media widget clears the cover in between: the colours
// and their accent wait this long for the next cover, so a song change goes from one cover's colours straight to the
// next instead of through the theme's accent. Without a new cover by then (the music stopped), they fade to the theme.
const TINT_HOLD_MS = 3000;
/** Crossfades to this background ('' = none): the fade starts two frames after it is set, without forcing a layout. It is
 * always set on the hidden layer, so a newer one set before a fade starts never repaints the colours on screen. A fade
 * that newer work (a page change) cancelled before it started starts again when that work asks for the same one. */
function showTint(css, work) {
  if (css !== tintCss) {
    tintCss = css;
    if (!tintLayers) {
      const box = document.createElement('div');
      box.className = 'album-tint';
      box.setAttribute('aria-hidden', 'true');
      tintLayers = [document.createElement('div'), document.createElement('div')];
      tintLayers.forEach((l) => { l.className = 'at-layer'; box.append(l); });
      document.body.prepend(box); // before a wallpaper, which stays on top (applyWallpaper() puts a new one after it)
    }
    tintLayers[1 - tintFront].style.background = css || 'none';
  } else if (css === tintShown) return;
  requestAnimationFrame(() => requestAnimationFrame(() => {
    if (work !== tintWork) return;
    tintShown = css;
    tintFront = 1 - tintFront;
    document.body.classList.toggle('album-tint-on', !!css);
    tintLayers[tintFront].classList.toggle('on', !!css);
    tintLayers[1 - tintFront].classList.remove('on');
  }));
}
/** Draws the colours of this cover for the page on screen (none below Vivid, or without a cover), crossfading. The
 * colours are worked out in a task after the cover's own load, so the new cover is painted first (on a small phone the
 * work and a forced layout each cost tens of ms in the cover's own frame). A newer cover or page change supersedes one
 * still pending. */
function setAlbumArt(img) {
  const level = shownTint();
  const vivid = level === 'vivid' || level === 'immersive';
  const work = ++tintWork; // first: a task still pending for an earlier cover or level must not draw any more
  if (!vivid && tintAccent) { tintAccent = ''; setAmbient(currentArtColor); } // below Vivid: Subtle's average, or Off's accent
  if (!vivid && !tintLayers) return;
  // the cover went away: keep its colours, and their accent (setAmbient() has just put the theme's back), for
  // TINT_HOLD_MS from when it went; a page change meanwhile does not start the wait again
  const held = vivid && !img && !!tintColours;
  if (held) {
    if (tintAccent) document.documentElement.style.setProperty('--ambient', tintAccent);
    if (!tintHold) tintHold = setTimeout(() => {
      tintHold = 0;
      tintColours = null;
      tintAccent = '';
      setAmbient(currentArtColor);
      showTint('', ++tintWork);
    }, TINT_HOLD_MS);
  } else {
    clearTimeout(tintHold);
    tintHold = 0;
  }
  setTimeout(() => {
    if (work !== tintWork) return;
    // at Vivid or Immersive, a cover still loading (the media widget loads the next one into the same <img>) would read
    // as black: the colours on screen stay, and its load brings it here again. Below Vivid they go at once.
    if (vivid && img && !(img.complete && img.naturalWidth)) return;
    // held colours are fitted again: the page's level or the theme may have changed meanwhile
    const colours = vivid ? (img ? albumPalette(img) : tintColours) : null;
    const bounds = colours?.length ? tintBounds() : null;
    const css = bounds ? albumBackground(colours, level, bounds) : '';
    tintColours = css ? colours : null;
    tintAccent = css ? albumAccent(colours, bounds) : '';
    if (tintAccent) document.documentElement.style.setProperty('--ambient', tintAccent); // after setAmbient()'s average
    showTint(css, work);
  }, 0);
}
/** The main colours of a loaded cover as #rrggbb, each lifted to a glowing lightness (the Synced lyrics styles); null when it cannot be read. */
export function coverGlowColours(img) {
  const colours = img ? albumPalette(img) : null;
  if (!colours || !colours.length) return null;
  const hex = ([L, a, b]) => '#' + oklabToLinear(L, a, b).map((v) => Math.round(toGamma(v) * 255).toString(16).padStart(2, '0')).join('');
  return colours.map((k) => {
    const c = chromaOf(k), hue = hueOf(k), glow = Math.min(0.2, Math.max(0.1, c * 1.4));
    return c < 0.035 ? hex([0.92, 0, 0]) : hex([0.74, glow * Math.cos(hue), glow * Math.sin(hue)]); // greys become a warm white, not mud
  });
}
/** The page on screen changed (or its settings did): its tint level, with the glow and the colours that go with it. */
export function syncArtTint() {
  const was = artTint;
  artTint = shownTint() !== 'off';
  if (was !== artTint) setAmbient(artTint ? currentArtColor : null);
  setAlbumArt(currentArtImg);
}

/** The empty media card. A function, not a constant: its texts are translated when the widget is built. The switch
 *  button's label is not written here: a corrected text may hold a quote, which would end the attribute. W.media names
 *  the player's buttons and the volume for the same reason. */
export const mediaHtml = () => `
  <div class="m-head-actions">
    <div class="m-phone-players" hidden></div>
    <button class="m-swap" hidden data-i18n-aria="w.mediaSwitch" data-i18n-title="w.mediaSwitch"><svg class="sw-pc" viewBox="0 0 24 24" aria-hidden="true"><path d="M3 5h18v11H3zm5 13h8v2H8z"/></svg><svg class="sw-ph" viewBox="0 0 24 24" aria-hidden="true"><path d="M8 2h8a2 2 0 0 1 2 2v16a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2zm4 17a1 1 0 1 0 0-2 1 1 0 0 0 0 2z"/></svg></button>
  </div>
  <div class="m-top">
    <div class="art-wrap"><img class="art" alt=""><div class="art-ph">♪</div></div>
    <div class="m-text"><div class="m-app"><span class="m-source-icon" aria-hidden="true"></span><span class="m-app-name">Media</span></div><div class="m-title">${t('w.nothingPlaying')}</div><div class="m-artist">${t('w.startOnPc')}</div></div>
  </div>
  <div class="m-lyric" hidden></div>
  <div class="m-progress"><div class="bar" role="slider" tabindex="0" aria-label="Position" aria-valuemin="0"><div class="fill"></div><div class="scrub-tip" aria-hidden="true">0:00</div></div><div class="times"><span class="m-pos">0:00</span><span class="m-dur">0:00</span></div></div>
  <div class="m-controls">
    <button class="ic" data-media="prev"><svg viewBox="0 0 24 24"><path d="M6 5h2v14H6zM20 5v14L9.5 12z"/></svg></button>
    <button class="ic play" data-media="playpause">
      <svg class="i-play" viewBox="0 0 24 24"><path d="M8 5v14l11-7z"/></svg>
      <svg class="i-pause" viewBox="0 0 24 24"><path d="M7 5h4v14H7zM13 5h4v14h-4z"/></svg>
    </button>
    <button class="ic" data-media="next"><svg viewBox="0 0 24 24"><path d="M16 5h2v14h-2zM4 5v14l10.5-7z"/></svg></button>
    <div class="vol">
      <button class="ic sm mute">
        <svg class="i-vol" viewBox="0 0 24 24"><path d="M4 9v6h4l5 4V5L8 9zm11.5 3a4.5 4.5 0 0 0-2.5-4v8a4.5 4.5 0 0 0 2.5-4z"/></svg>
        <svg class="i-mute" viewBox="0 0 24 24"><path d="M4 9v6h4l5 4V5L8 9zm12.6 3 2.2-2.2-1.4-1.4-2.2 2.2-2.2-2.2-1.4 1.4 2.2 2.2-2.2 2.2 1.4 1.4 2.2-2.2 2.2 2.2 1.4-1.4z"/></svg>
      </button>
      <span class="vol-slide"><input type="range" class="volr" min="0" max="100" step="1" value="50"><span class="vol-guard" aria-hidden="true"></span></span><span class="vol-val">--</span>
    </div>
  </div>
  <div class="offline-msg"><b data-i18n="panel.computerNotConnected">${t('panel.computerNotConnected')}</b>
    <span data-i18n="panel.offlineHelp">${t('panel.offlineHelp')}</span>
    ${bridge?.connectionSettings && !PREVIEW ? '<button type="button" class="ps-btn" data-wifi></button>' : ''}</div>`;

// ---------------------------------------------------------------- quotas
export const Q_STYLE = {
  antigravity: { color: '#38bdf8', light: '#245c98', logo: '✦' },
  // U+FE0E: as text, in its colour. Without it Samsung's emoji font draws a green emoji (#887)
  claude: { color: '#d97757', light: '#8f432d', logo: '✳\uFE0E' },
  codex: { color: '#e5e7eb', light: '#161616', logo: codexLogo },
  commandcode: { color: '#fbbf24', light: '#92400e', logo: '⌘' },
  cursor: { color: '#67e8f9', light: '#176473', logo: '◆' },
  grok: { color: '#f8fafc', light: '#333333', logo: '✶' },
  ollama: { color: '#a5b4fc', light: '#4338ca', logo: '◉' },
  zai: { color: '#4ade80', light: '#166534', logo: '◇' },
  minimax: { color: '#f472b6', light: '#831843', logo: '◆' },
  opencodego: { color: '#5eead4', light: '#115e59', logo: '◈' },
  kimi: { color: '#f0abfc', light: '#86198f', logo: '◐' },
  stepfun: { color: '#60a5fa', light: '#1e40af', logo: '跃' },
  nan: { color: '#f97316', light: '#9a3412', logo: 'N' },
  cline: { color: '#7dd3fc', light: '#075985', logo: '⬡' },
  vibe: { color: '#9b59b6', light: '#6c3483', logo: '◇' },
  kiro: { color: '#a78bfa', light: '#5b21b6', logo: 'ᗣ' },
  kilo: { color: '#f8f674', light: '#5f5c00', logo: '●' },
};

// A fresh node for each placement: several cards and sessions can show the same provider at once.
export function providerLogo({ logo }) {
  return typeof logo === 'function' ? logo() : logo;
}

function codexLogo() {
  // Six lobes, with the centre and the six openings cut out of a single path.
  const svg = makeSvg('codex-logo',
    'M8.252 4.045A6.44 6.44 0 0 1 19.748 4.045A6.44 6.44 0 0 1 25.495 14A6.44 6.44 0 0 1 19.748 23.955A6.44 6.44 0 0 1 8.252 23.955A6.44 6.44 0 0 1 2.505 14A6.44 6.44 0 0 1 8.252 4.045Z' +
    'M14 10.52L17.014 12.26L17.014 15.74L14 17.48L10.986 15.74L10.986 12.26Z' +
    'M9.92 5.73A4.26 4.26 0 0 1 18.26 6.95L18.26 10.545Z' +
    'M19.122 6.332A4.26 4.26 0 0 1 22.235 14.164L19.122 15.962Z' +
    'M23.202 14.602A4.26 4.26 0 0 1 17.975 21.214L14.862 19.417Z' +
    'M18.08 22.27A4.26 4.26 0 0 1 9.74 21.05L9.74 17.455Z' +
    'M8.878 21.668A4.26 4.26 0 0 1 5.765 13.836L8.878 12.038Z' +
    'M4.798 13.398A4.26 4.26 0 0 1 10.025 6.786L13.138 8.583Z',
    '0 0 28 28');
  svg.setAttribute('fill', 'currentColor');
  svg.setAttribute('fill-rule', 'evenodd');
  return svg;
}

export function fmtReset(ts, dateOnly = false) {
  if (!ts) return '';
  const d = wallTime(ts);
  const label = dateOnly
    ? new Date(ts).toLocaleDateString(LOCALE, { month: 'short', day: 'numeric', timeZone: 'UTC' })
    : fmtHM(d);
  const day = dateOnly || d.toDateString() === wallNow().toDateString()
    ? label : d.toLocaleDateString(LOCALE, { weekday: 'short' }) + ' ' + label;
  return `${day} · ${t('time.inDur', { dur: fmtDur(ts - clockNow()) })}`;
}

/** Compares the share of the quota used with the share of the window elapsed. */
export function paceInfo(l) {
  if (!l.resetsAt || !l.windowSec) return null;
  const win = l.windowSec * 1000;
  const now = clockNow();
  const left = l.resetsAt - now;
  const elapsed = Math.min(1, Math.max(0, 1 - left / win));
  if (cfg.codexBar?.activeHours?.enabled === true && win >= 604_800_000) {
    const active = activePaceInfo(l, now, win, elapsed);
    if (active) return active;
  }
  if (l.percent >= 100) return { elapsed, cls: 'over', text: t('pace.limitReached') };
  if (elapsed < 0.04 || l.percent < 1) return { elapsed, cls: 'calm', text: t('pace.plentyLeft') };
  const rate = l.percent / (elapsed * win);          // % per ms
  const msTo100 = (100 - l.percent) / rate;
  if (msTo100 < left) return { elapsed, cls: 'over', text: t('pace.fullIn', { dur: fmtDur(msTo100) }) };
  const diff = l.percent - elapsed * 100;
  if (diff > 10) return { elapsed, cls: 'fast', text: t('pace.ahead') };
  if (diff < -10) return { elapsed, cls: 'calm', text: t('pace.plentyLeft') };
  return { elapsed, cls: '', text: t('pace.onPace') };
}

function activePaceInfo(l, now, win, legacyElapsed) {
  const { percent, resetsAt } = l;
  const from = resetsAt - win;
  if (!clockKnown || !validOffset(clockZone?.min) || !Number.isFinite(percent)
    || !Number.isSafeInteger(win) || !Number.isSafeInteger(resetsAt) || resetsAt <= 0
    || Math.max(Math.abs(from), resetsAt) > 8.64e15) return null;
  const next = validClockChange(clockZone.next) ? clockZone.next : null;
  const window = activeQuotaWindow(from, resetsAt, now, cfg.codexBar.activeHours, { min: clockZone.min, next }, observedOffsetChanges);
  if (!window) return null;
  const total = window.elapsed + window.remaining;
  const elapsed = total > 0 ? window.elapsed / total : legacyElapsed;
  if (percent >= 100) return { elapsed, cls: 'over', text: t('pace.limitReached') };
  if (!window.elapsed || elapsed < 0.04 || percent < 1)
    return { elapsed, cls: 'calm', text: t('pace.plentyLeft') };

  const needed = window.elapsed * (100 - percent) / percent;
  const tolerance = Number.EPSILON * total * 4;
  if (needed < window.remaining - tolerance) {
    const at = window.at(needed);
    if (at !== null && at >= now && at < resetsAt)
      return { elapsed, cls: 'over', text: t('pace.fullIn', { dur: fmtDur(at - now) }) };
  }
  const diff = percent - elapsed * 100;
  if (diff > 10) return { elapsed, cls: 'fast', text: t('pace.ahead') };
  if (diff < -10) return { elapsed, cls: 'calm', text: t('pace.plentyLeft') };
  return { elapsed, cls: '', text: t('pace.onPace') };
}

// ---------------------------------------------------------------- sessions & GitHub
export const S_ORDER = { waiting: 0, failed: 1, busy: 2, shell: 3, completed: 4, stopped: 4, idle: 5, unknown: 6 };
export const prevStatus = new Map();
export let workLoaded = false;
let workBuddyBusyAt = new Map();
const codexCompletedAt = new Map();
let workStartedAt = 0;
const validAgentTime = (ms) => Number.isFinite(ms) && ms > 0;

/** Vibrates and shows a toast when a session finishes or starts waiting for input; the finish toast can be turned off. */
export function notifyTransitions(sessions, changes = null) {
  if (!workLoaded) workStartedAt = agentClock();
  let finished = 0;
  const nextBusyAt = new Map();
  for (const s of sessions) {
    const before = prevStatus.get(s.id);
    let codexFinished = false;
    const becameIdle = (before === 'busy' || before === 'shell') && s.status === 'idle';
    if (s.tool === 'codex') {
      // Older agents report the latest outcome and activity time only. Remember an
      // announced completion so an agent update cannot announce it again.
      const legacyFinish = s.codexCompletedAt == null && becameIdle && s.outcome === 'completed';
      const at = s.codexCompletedAt ?? (legacyFinish ? s.since : null);
      if (validAgentTime(at)) {
        // A session can first appear after a short turn is already over.
        const last = codexCompletedAt.get(s.id) ?? workStartedAt;
        codexFinished = workLoaded && at > last;
        if (!workLoaded || at > last) codexCompletedAt.set(s.id, at);
      } else if (at === 0 && !codexCompletedAt.has(s.id)) {
        codexCompletedAt.set(s.id, 0);
      } else {
        codexFinished = legacyFinish;
      }
    }
    if (s.tool === 'workbuddy' && s.id && s.status === 'busy') {
      // Keep the first busy frame's agent time, even if it is missing: later heartbeats can advance `since`.
      const at = workBuddyBusyAt.has(s.id) ? workBuddyBusyAt.get(s.id)
        : validAgentTime(s.turnStartedAt) ? s.turnStartedAt : s.since;
      nextBusyAt.set(s.id, at);
    }
    if (workLoaded && (codexFinished || (s.tool !== 'codex' && becameIdle))) {
      buzzCompletion();
      if (cfg.display?.finishToast !== false) {
        const done = t('panel.sessionFinished', { name: s.name });
        if (finishCard()) sessionCard(s, 'ok', t('panel.card.finished'), '', done, finishToastSeconds());
        else toast(done, 'ok', '', finishToastSeconds(), sessionTap(s));
      }
      finished++;
    } else if (workLoaded && before && before !== s.status) {
      if (s.status === 'waiting') {
        buzz('0,90,90,90,90,160');
        const what = s.waitingFor || t('panel.needsInput');
        if (finishCard()) sessionCard(s, 'wait', t('panel.card.needsInput'), s.waitingFor || '', s.name + ': ' + what);
        else toast(what, 'err', s.name, sessionTap(s) ? 6 : 2.6, sessionTap(s));
      }
      // WorkBuddy has no idle: its busy turn ends as completed, stopped or failed. A failed turn
      // reads as a failure (the error buzz and toast, shown like a waiting prompt even with the
      // finish toast off), and a feed that went quiet (unknown) says nothing: the row's STALE badge
      // shows it, and a lost feed is not a finished turn.
      else if (s.tool === 'workbuddy' && before === 'busy' && s.status === 'failed') {
        buzz('0,90,90,90,90,160');
        if (finishCard()) sessionCard(s, 'err', t('sess.failed'), '', s.name + ': ' + t('sess.failed'));
        else toast(t('sess.failed'), 'err', s.name);
      } else if (s.tool === 'workbuddy' && before === 'busy' && (s.status === 'completed' || s.status === 'stopped')) {
        buzzCompletion();
        // the turn's own record of what it touched: "changed 3 files · +127 −40" says whether it is worth a look,
        // which "finished" alone cannot. The agent sends it only while that chat's steps are shared. Both facts go
        // into one toast: toast() draws into a single element, so a second call would replace the first outright and
        // the session's name would never be seen — and the summary would show even with the finish toast turned off.
        if (cfg.display?.finishToast !== false) {
          const busyAt = workBuddyBusyAt.get(s.id);
          const change = s.id ? changes?.[s.id] : null;
          const c = validAgentTime(busyAt) && validAgentTime(change?.at) && change.at >= busyAt ? change : null;
          const detail = c ? tpv('changed {n} files · +{add} −{del}', { n: c.files, add: c.additions, del: c.deletions }) : '';
          const done = t('panel.sessionFinished', { name: s.name });
          const line = detail ? done + ' · ' + detail : done;
          // the names the agent sent ride along unwrapped in the greeting: the tap is offered only when there is
          // something to open, and the file list is a second reading of the same record, not a second toast
          const files = (c?.names || []).filter((f) => f && f.name);
          // the card shows the change line under the state; the list of files stays with the banner's tap
          if (finishCard()) sessionCard(s, 'ok', t('panel.card.finished'), detail, line, finishToastSeconds());
          else toast(line, 'ok', '', finishToastSeconds(), files.length ? () => toastChanges(line, files, c.files) : sessionTap(s));
        }
        finished++;
      }
    }
    prevStatus.set(s.id, s.status);
  }
  workBuddyBusyAt = nextBusyAt;
  if (finished > 0 && cfg.display?.finishSound) playConfiguredSound('finish', cfg.display.finishSoundVolume ?? 70);
  workLoaded = true;
}

export function linkGitHubPullRequest(row, { repo, number, host }) {
  if (PREVIEW || !repo || !(number > 0)) return;
  const targetHost = host === undefined ? 'github.com' : host;
  if (typeof targetHost !== 'string' || targetHost === '') return;
  const openHost = bridge?.openGitHubPullRequestHost;
  const openLegacy = targetHost === 'github.com' && bridge?.openGitHubPullRequest;
  if (!openHost && !openLegacy) return;
  const open = () => {
    haptic();
    if (openHost) openHost(repo, number, targetHost);
    else openLegacy(repo, number);
  };
  row.classList.add('link');
  row.tabIndex = 0;
  row.setAttribute('role', 'button');
  row.addEventListener('click', open);
  row.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); open(); } });
}

export function prRow(p, mine, multi) {
  const row = h('div', 'gh-pr' + (p.draft ? ' draft' : ''));
  if (mine) {
    const ciMap = { SUCCESS: '✓', FAILURE: '✗', ERROR: '✗', PENDING: '●', EXPECTED: '●' };
    row.appendChild(h('span', 'ci ' + (p.ci || 'none'), ciMap[p.ci] || '–'));
  } else {
    row.appendChild(h('span', 'ci none', '◇'));
  }
  const prefix = multi && p.host ? `${p.host} · ` : '';
  row.append(h('span', 'rp', `${prefix}${p.repo.split('/')[1]}#${p.number}`), h('span', 'tt', p.title));
  if (mine && (p.review === 'APPROVED' || p.review === 'CHANGES_REQUESTED'))
    row.appendChild(h('span', 'rv ' + p.review, p.review === 'APPROVED' ? 'approved' : 'changes'));
  linkGitHubPullRequest(row, p);
  return row;
}

// ---------------------------------------------------------------- processes: instance sheet
export function monogramColor(name) {
  let x = 0;
  for (const ch of name) x = (x * 31 + ch.charCodeAt(0)) % 360;
  return `hsl(${x} 70% 65%)`;
}

const ICON_CACHE = new Map();
const MAX_ICON_CACHE = 200;

/** Fills an icon box with the app icon, falling back to a coloured monogram. */
export function fillIcon(box, g) {
  box.replaceChildren();
  const cached = ICON_CACHE.get(g.name);
  if (cached) {
    box.textContent = '';
    box.style.background = 'transparent';
    box.appendChild(cached.cloneNode(true));
    return;
  }
  box.style.background = monogramColor(g.name);
  box.textContent = (g.title || g.name).charAt(0).toUpperCase();
  if (g.hasIcon !== false) {
    const img = new Image();
    img.onload = () => {
      if (ICON_CACHE.size >= MAX_ICON_CACHE) {
        const oldest = ICON_CACHE.keys().next().value;
        if (oldest !== undefined) {
          URL.revokeObjectURL(ICON_CACHE.get(oldest).src);
          ICON_CACHE.delete(oldest);
        }
      }
      // a second load of the same name may finish first: drop the entry it replaces with its blob URL
      const replaced = ICON_CACHE.get(g.name);
      if (replaced && replaced !== img) URL.revokeObjectURL(replaced.src);
      ICON_CACHE.set(g.name, img);
      box.textContent = '';
      box.style.background = 'transparent';
      box.appendChild(img);
    };
    img.onerror = () => { if (img.src.startsWith('blob:')) URL.revokeObjectURL(img.src); };
    // fetched with the panel header rather than as a plain <img>: otherwise any page in a widget's frame could load
    // the icon and tell from load or error whether a program runs on the computer
    fetch(`${API}/procs/icon?name=${encodeURIComponent(g.name)}`, { headers: PANEL_HEADERS })
      .then((r) => (r.ok ? r.blob() : null))
      .then((blob) => { if (blob) img.src = URL.createObjectURL(blob); })
      .catch(() => {});
  }
}

export let sheet = null;   // { group, detail, canKill, byApp }

/** Two-tap confirmation: the first tap arms the button, the second one runs the action. */
export function armButton(btn, armedText, action) {
  btn.addEventListener('click', (ev) => {
    ev.stopPropagation();
    if (btn.disabled) return;
    if (!btn.classList.contains('armed')) {
      haptic();
      btn.dataset.text = btn.textContent;
      btn.textContent = armedText;
      btn.classList.add('armed');
      clearTimeout(btn._t);
      btn._t = setTimeout(() => { btn.classList.remove('armed'); btn.textContent = btn.dataset.text; }, 3500);
      return;
    }
    clearTimeout(btn._t);
    btn.classList.remove('armed');
    action();
  });
}

export function openSheet(g, canKill, byApp = false) {
  sheet = { group: g, detail: null, canKill, byApp };
  fillIcon($('psIco'), g);
  $('psTitle').textContent = g.title;
  $('psSub').textContent = t('w.loading');
  $('psList').replaceChildren();
  $('pSheet').hidden = false;
  loadSheet();
}

export function closeSheet() {
  sheet = null;
  $('pSheet').hidden = true;
  closeSessionDetails();
}

/** The session details dialog (Sessions widget) closes like the other overlays: Back, idle return, page change. */
function closeSessionDetails() {
  const backdrop = document.querySelector('.session-backdrop');
  if (backdrop) backdrop.click(); // a click on the backdrop itself runs the dialog's own dismiss
  return !!backdrop;
}
// a camera enlarged over the page (#1628): a tap on it puts it back, or its close button when the tap is a click on the computer
function closeCameraView() {
  const view = document.querySelector('.cam-big');
  if (view) (view.querySelector('.cam-close') || view).click();
  return !!view;
}

export async function loadSheet() {
  if (!sheet) return;
  try {
    const d = await api('/procs/detail?name=' + encodeURIComponent(sheet.group.name) + (sheet.byApp ? '&group=app' : ''));
    if (!sheet || d.name !== sheet.group.name) return;
    sheet.detail = d;
    renderSheet();
  } catch (_) {}
}

export function renderSheet() {
  const d = sheet.detail, canKill = sheet.canKill;
  const totalCpu = d.instances.reduce((a, i) => a + i.cpu, 0), totalMem = d.instances.reduce((a, i) => a + i.memMb, 0);
  const instLabel = t(d.instances.length === 1 ? 'panel.instanceOne' : 'panel.instanceMany', { n: d.instances.length });
  $('psSub').textContent = `${instLabel} · CPU ${totalCpu.toFixed(1)}% · ${fmtMem(totalMem)}` +
    (d.locked ? ` · ${t('panel.systemProcess')}` : !canKill ? ` · ${t('panel.endingDisabled')}` : '');
  const all = $('psAll');
  if (!all.classList.contains('armed')) all.textContent = d.instances.length > 1 ? t('panel.endAllN', { n: d.instances.length }) : t('panel.end');
  all.disabled = d.locked || !canKill || !d.instances.length;
  // an app row's processes are ended one at a time; a plain row in the grouped list keeps its End all
  all.hidden = sheet.byApp && sheet.group.name.indexOf('app:') === 0;

  const list = $('psList');
  list.replaceChildren();
  if (!d.instances.length) { list.appendChild(h('div', 'empty', t('panel.noInstances'))); return; }
  for (const i of d.instances) {
    const primary = i.session ? Q_STYLE.claude.logo + ' ' + i.session : i.window || i.name || i.args || d.title;
    const secondary = [i.session || i.window || i.name ? i.args : null,
      i.startedAt ? (Date.now() - i.startedAt < 60_000 ? t('panel.justStarted') : t('panel.startedAgo', { dur: shortDur(Date.now() - i.startedAt) })) : null]
      .filter(Boolean).join(' · ');
    const btn = h('button', 'ps-btn danger', t('panel.end'));
    btn.disabled = i.locked || !canKill;
    armButton(btn, t('panel.confirm'), () => killInstance(i, primary));
    list.appendChild(h('div', 'pi', h('span', 'pid', 'PID ' + i.pid),
      h('div', 'lbl', h('b', i.session ? 'sess' : '', primary), h('small', null, secondary)),
      h('div', 'num', h('b', null, i.cpu.toFixed(1) + '%'), h('br'), fmtMem(i.memMb)), btn));
  }
}

export async function postKill(query) {
  const r = await fetch(`${API}/procs/kill?${query}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
  return { ok: r.ok, body: await r.json().catch(() => ({})) };
}

export async function killInstance(i, label) {
  try {
    const { ok, body } = await postKill('pid=' + i.pid);
    ok ? toast(t('panel.endedPid', { label, pid: i.pid }), 'ok') : toast(body.error || t('panel.couldNotEnd'), 'err');
  } catch (_) { toast(t('panel.pcUnreachable'), 'err'); }
  setTimeout(() => { loadSheet(); loadProcs(); }, 500);
}

armButton($('psAll'), t('panel.tapToConfirm'), async () => {
  const g = sheet?.group;
  if (!g) return;
  try {
    const { ok, body } = await postKill('name=' + encodeURIComponent(g.name));
    if (ok) { toast(t('panel.endedGroup', { killed: body.killed, title: g.title }) + (body.failed ? t('panel.failedCount', { n: body.failed }) : ''), 'ok'); closeSheet(); }
    else toast(body.error || t('panel.couldNotEndThem'), 'err');
  } catch (_) { toast(t('panel.pcUnreachable'), 'err'); }
  setTimeout(loadProcs, 500);
});
$('psClose').addEventListener('click', () => { haptic(); closeSheet(); });

// ---------------------------------------------------------------- pushed data (webhook API)
export function applyPushChange(d) {
  if (!d || typeof d.version !== 'number') return;
  if (pushVersion !== null && d.version <= pushVersion) return;
  if (pushVersion === null || d.baseVersion !== pushVersion) { loadPush(); return; }
  if (d.clear === true) D.push = {};
  if (Array.isArray(d.remove)) for (const key of d.remove) if (typeof key === 'string') delete D.push[key];
  if (typeof d.key === 'string') {
    // an own entry even for "__proto__", which a plain assignment would turn into the object's prototype
    if (d.item && typeof d.item === 'object') Object.defineProperty(D.push, d.key, { value: d.item, enumerable: true, writable: true, configurable: true });
    else delete D.push[d.key];
  }
  pushVersion = d.version;
  emit('push');
}

// whether a pushed value is on, as the agent reads it for a toggle (Shortcuts.PushIsOn); null while there is none
export const pushIsOn = (item) => {
  if (!item) return null;
  let d = item.data;
  if (d && typeof d === 'object' && !Array.isArray(d) && 'value' in d) d = d.value;
  if (d === true) return true;
  if (typeof d === 'number') return d !== 0;
  if (typeof d === 'string') return d.length > 0 && !['0', 'false', 'off', 'no'].includes(d.toLowerCase());
  return false;
};

/** Normalises whatever was pushed into { value, title, sub, unit, color, icon, progress, items, level }. */
export function pushView(item) {
  const d = item.data;
  const v = { at: item.at };
  if (Array.isArray(d)) v.items = d;
  else if (d !== null && typeof d === 'object') {
    v.value = d.value ?? d.state ?? d.status;
    v.title = d.title ?? d.label ?? d.name;
    v.sub = d.sub ?? d.subtitle ?? d.text ?? d.message;
    v.unit = d.unit;
    v.color = d.color;
    v.icon = d.icon;
    v.items = Array.isArray(d.items) ? d.items : undefined;
    v.level = d.level;
    if (typeof d.progress === 'number') v.progress = d.progress > 1 ? d.progress / 100 : d.progress;
    if (typeof d.min === 'number') v.min = d.min;
    if (typeof d.max === 'number') v.max = d.max;
    if (v.value === undefined && !v.items && v.sub === undefined) v.value = JSON.stringify(d);
  } else v.value = d;
  return v;
}

export function fmtValue(x) {
  if (typeof x === 'number') return Math.abs(x) >= 100 ? String(Math.round(x)) : String(Math.round(x * 10) / 10);
  if (typeof x === 'boolean') return x ? tp('On') : tp('Off');
  return x == null ? '—' : String(x);
}
export const LEVEL_COLOR = { ok: 'var(--ok)', success: 'var(--ok)', warn: 'var(--warn)', warning: 'var(--warn)', error: 'var(--err)', fail: 'var(--err)', failure: 'var(--err)', info: 'var(--info)' };
export const levelOf = (v) => v.level || (typeof v.value === 'string' ? (/^(ok|pass(ed)?|success|green|up|online)$/i.test(v.value) ? 'ok'
  : /^(fail(ed|ure)?|error|red|down|offline|broken)$/i.test(v.value) ? 'error' : /^(running|pending|building|warn(ing)?|yellow)$/i.test(v.value) ? 'warn' : '') : '');

// ---------------------------------------------------------------- notifications (POST /api/notify)
let notifyChimeAt = -Infinity; // performance.now() of the last chime: the wall clock can step back
export function handleNotify(d) {
  if (d.stopSpeaking === true && !d.title && !d.text) { stopNotifyVoice(); return; } // nothing to show, and no chime
  const level = d.level === 'error' ? 'err' : d.level === 'ok' || d.level === 'success' ? 'ok' : d.level === 'warn' ? 'warn' : '';
  // before the night screen wakes: chime() keeps quiet at night. The notification's own sound wins over the option.
  // Not while the panel is paused or hidden, and one chime for notifications that come together (a backlog handled
  // when the app comes back), not one on top of the other
  // only a chime that plays starts the window: one kept quiet by the night screen leaves the next one free
  // a tone's name (#1835) plays that tone, whatever the option and the chosen tone say; another text is no answer
  const tone = typeof d.sound === 'string' && PhoneBoxTones.names.includes(d.sound.trim().toLowerCase()) ? d.sound.trim().toLowerCase() : null;
  if ((tone || (typeof d.sound === 'boolean' ? d.sound : cfg.display?.notifySound === true)) && !idle() && !nightOn
    && performance.now() - notifyChimeAt > 1500) {
    notifyChimeAt = performance.now();
    const sentAt = notifyChimeAt;
    if (tone) chime(cfg.display?.finishSoundVolume ?? 70, tone);
    else playConfiguredSound('notify', cfg.display?.finishSoundVolume ?? 70, () => !idle() && notifyChimeAt === sentAt);
  }
  notifyVoice(d); // before the night screen wakes, like the chime
  if (d.wake && nightOn) { wakeUntil = Date.now() + 30_000; setNight(false); }
  // Settings › Display › When a notification arrives (#1835): with its message, a vibration, or both. The notification's own
  // "vibrate" wins. Only a vibration that went out stands in for the message, or nobody would learn of it.
  const how = cfg.display?.notifyWith;
  const buzzed = (d.vibrate === true || (d.vibrate !== false && how !== 'show')) && buzz(level === 'err' ? '0,90,90,90,90,160' : '0,70,110,70');
  const show = how !== 'vibrate' || !buzzed;
  if (show) undim();
  // the computer's summary of notifications held back by its burst limit, in this phone's language
  if (d.source === 'computer' && Number.isInteger(d.more) && d.more > 0 && typeof d.app === 'string')
    d = { ...d, title: t('computerNotifications.more', { n: d.more, app: d.app }) };
  // only the computer's own notifications carry a picture; a webhook's is not kept, so saved notes stay small
  const picture = d.source === 'computer' ? d.icon : null;
  if (show) toast(d.text || '', level, d.title || '', d.seconds || 5, null, notePic(picture, 'n-pic toast-pic'));
  const isComputer = d.source === 'computer';
  const note = { title: d.title || '', text: d.text || '', level: typeof d.level === 'string' && d.level ? d.level : 'info', at: clockNow(), isNew: true };
  if (isComputer) { note.transient = true; if (notePic(picture)) note.icon = picture; }
  D.notes.unshift(note);
  // up to 30 saved notes and, apart from them, up to 30 of the computer's session-only ones
  const result = [];
  let kept = 0;
  let keptTransient = 0;
  for (const n of D.notes) {
    if (n.transient ? keptTransient++ < 30 : kept++ < 30) result.push(n);
  }
  D.notes = result;
  notesChanged();
  // the webhook body is passed through as sent; like every other countdown, this one is 0-30 s (or the default)
  // only a number or a numeric string: Number() of an object such as {"toString":null} throws, which would stop the
  // events after this one from being handled
  const raw = d.countdown;
  const countdown = typeof raw === 'number' ? raw : typeof raw === 'string' && raw.trim() !== '' ? Number(raw) : NaN;
  if (d.page != null) requestPage({ page: d.page, name: d.title || null, countdown: Number.isFinite(countdown) ? Math.min(30, Math.max(0, countdown)) : undefined });
}

// ---- unread notifications (#991). A note is new until a Notifications widget has shown it for a few seconds; the mark is
// on the note itself, so a clock that is set back or forth can't turn old ones new or new ones old.
/** The Notifications widgets that also tell on the page dots and the night screen (an option), with their pages. */
export const noteTellers = new Map();
/** A note's colour, or none. The level comes from a webhook and is kept on the phone: one that isn't a word (an object, which
 *  can't even be looked up) must not stop the panel at every start. */
export const noteColour = (n) => (typeof n.level === 'string' && Object.prototype.hasOwnProperty.call(LEVEL_COLOR, n.level) ? LEVEL_COLOR[n.level] : '');
const SERIOUS = ['var(--warn)', 'var(--err)'];
const unreadSerious = () => D.notes.filter((n) => n.isNew && SERIOUS.includes(noteColour(n)));

export function notesChanged() {
  store.set('notes', D.notes.filter((n) => !n.transient));
  emit('notes');
  paintNoteAlerts();
}

export function markNotesRead(which = D.notes) {
  const fresh = which.filter((n) => n.isNew);
  if (!fresh.length) return;
  for (const n of fresh) delete n.isNew;
  notesChanged();
}

/** The mark on the dots of the pages whose widget tells, and the count under the night clock: never a note's text. */
export function paintNoteAlerts() {
  const unread = unreadSerious(), told = new Set(noteTellers.values());
  const colour = unread.some((n) => noteColour(n) === 'var(--err)') ? 'var(--err)' : 'var(--warn)';
  const words = unread.length ? t('w.notesUnread', { n: unread.length }) : '';
  for (const b of document.querySelectorAll('#dots .dot')) {
    const on = !!words && told.has(pages[b.dataset.i]);
    b.classList.toggle('has-alert', on);
    if (on) b.style.setProperty('--ac', colour);
    b.setAttribute('aria-label', b.pbName + (on ? ' · ' + words : ''));
  }
  const el = $('nNotes');
  el.hidden = !words || !told.size;
  if (el.hidden) return;
  el.style.setProperty('--ac', colour);
  el.replaceChildren(icon('bell'), String(unread.length));
  el.setAttribute('aria-label', words);
}

// ---------------------------------------------------------------- permission prompts (AI coding-agent hook → phone)
export let approvals = [];
export let approvalShown = null;

// A list request sent before the answer can land after it and hand back the already answered prompt, which would
// pop the card up again on its own and buzz. Ids answered from this phone are dropped from every later list.
const answered = new Set();
const answeredCap = 50;

// Ids whose answer is on its way to the agent. Tracked per id rather than as one flag because a list request can
// put a different prompt on screen while this one is still posting, and neither may unlock the other's buttons.
const submitting = new Set();

function stillOpen(items) {
  // a list request sent before a card expired can answer after the card was taken off: it must not come back
  return items.filter((x) => !answered.has(x.id) && !(typeof x.expiresAt === 'number' && x.expiresAt <= approvalNow()));
}

// The card's expiresAt is a timestamp of the agent's clock, so the countdown and the lock
// read the agent's now, not the phone's: the offset (agent now − phone now) from each list
// request turns the phone's own Date.now() into the agent's. A phone clock a minute fast
// would otherwise lock a card the agent still accepts, and one too slow would ring a card
// back that the agent has already let go.
let agentOffset = 0;
const approvalNow = () => Date.now() + agentOffset;

let approvalBusy = false;

export async function loadApprovals() {
  if (PREVIEW || approvalBusy) return; // a slow answer must not stack up with the next tick
  approvalBusy = true;
  try {
    // api() gives up after 2.5s by default: plenty for a tap, too little for a list request on a phone that
    // dozes, and the abort then looked exactly like a broken connection.
    // The offset is taken against the midpoint of send and receive: the
    // response's now is stamped on the agent somewhere in between, so
    // comparing it against the receive time alone would blame the whole
    // round trip on the phone's clock.
    const sentAt = Date.now();
    const res = await api('/approvals', 'GET', 8000);
    if (typeof res.now === 'number') agentOffset = res.now - (sentAt + Date.now()) / 2;
    approvals = stillOpen(res.items || []);
  } catch (e) {
    const msg = (e && e.message) || String(e);
    // Logged, never shown. The boot panel is for faults that need a new build; a list request that fails is
    // routine, and an agent that goes away stays unreachable until it is back, so a banner here would outlive the
    // outage it describes and teach the reader to ignore the box. The next tick and the live stream both retry.
    if (!/abort|timeout/i.test(msg)) console.warn('approvals: list request failed:', msg);
    return;
  } finally { approvalBusy = false; }
  renderApproval();
}

// Whether the approval card's detail is fully shown; the clamp resets with every new card.
let detailExpanded = false;

export function renderApproval() {
  const a = approvals[0];
  const box = $('approval');
  if (!a) {
    if (approvalShown !== null) {
      $('apDesc').textContent = $('apDetail').textContent = '';
      $('apChoices').replaceChildren();
      $('apCustomText').value = '';
    }
    box.hidden = true;
    approvalShown = null;
    detailExpanded = false;
    stopAlwaysCountdown();
    return;
  }
  if (approvalShown !== a.id) {
    approvalShown = a.id;
    // a high-risk card opens with the full command on screen: the
    // truncated text is exactly where a dangerous tail would hide
    // A reply card (a finished Claude Code turn) opens with Claude's whole message: the card has room for it (#1254)
    detailExpanded = !!a.highRisk || (a.kind === 'question' && !!a.reply);
    clearConfirmAllow();
    $('apAllow').textContent = t('panel.allow');
    lastTouch = Date.now();
    undim();
    // before the night screen wakes: chime() keeps quiet at night, like the finish sound
    if (cfg.display?.approvalSound) playConfiguredSound('approval', cfg.display.finishSoundVolume ?? 70);
    if (nightOn) { wakeUntil = Date.now() + 60_000; setNight(false); }
    buzz('0,120,80,120,80,240');
    // A prompt whose answer is still in flight comes back locked: it can be shown again while its own post runs.
    // The Send button and the typed draft belong to the previous question: this one starts clean.
    $('apAllow').disabled = $('apDeny').disabled = $('apAlways').disabled = $('apSkip').disabled = $('apCustomSend').disabled = submitting.has(a.id);
    $('apCustomText').value = '';
    renderChoices(a);
    // Allow always saves for the whole project: give the thumb ten seconds (as configured) before
    // it can be pressed by accident. OpenCode saves a pattern, WorkBuddy a workspace + tool — each
    // reads its own agent's countdown.
    const wbSource = /workbuddy/i.test(a.source || '');
    const countdown = Math.max(0, Math.min(60, wbSource ? cfg.workBuddy?.alwaysCountdownSec ?? 10 : cfg.opencode?.alwaysCountdownSec ?? 10));
    // a card without a countdown must not keep the previous card's "· 9" (OpenCode and WorkBuddy count separately)
    if (countdown > 0 && a.kind !== 'question' && a.always) startAlwaysCountdown(countdown);
    else { stopAlwaysCountdown(); $('apAlways').textContent = t('panel.allowAlways'); }
  }
  // A question that carries its answers (OpenCode's, or Claude Code's with "Answer Claude Code's questions on the phone"
  // on) lets the phone send the pick — or a typed answer when allowed. Any other question is answered at the PC; the phone
  // only tells you it is waiting.
  const asking = a.kind === 'question';
  const options = asking && Array.isArray(a.options) ? a.options : [];
  $('apAllow').hidden = $('apDeny').hidden = asking;
  // "Got it" is for questions answered at the PC (Claude's, or OpenCode forms with nothing to tap); a card that
  // carries its own answers answers them right here, so the extra button would only crowd the row.
  // A reply card with choices sends the answer on tap, so dismissing it skips the question.
  // A finished Claude Code turn has no choices and keeps Done to end the turn early.
  const reply = asking && !!a.reply;
  $('apSkip').hidden = !asking || (!reply && (options.length > 0 || !!a.custom));
  // the key too, so a language change while the card is up keeps the right label
  $('apSkip').dataset.i18n = !reply ? 'panel.gotIt' : options.length > 0 ? 's.guide.skip' : 'panel.done';
  $('apSkip').textContent = t($('apSkip').dataset.i18n);
  // "Always allow" comes with OpenCode prompts (OpenCode saves the pattern for the project); the other agents have no
  // such answer and keep their two buttons. Three buttons are tighter: the countdown steps aside while the third shows.
  $('apAlways').hidden = asking || !a.always;
  box.classList.toggle('with-always', !asking && !!a.always);
  // only answer buttons push the question aside: a card with just a text field (a reply card, a typed answer) keeps the
  // question filling the card, with the field and the buttons below it (#1254)
  box.classList.toggle('with-choices', options.length > 0);
  $('apChoices').hidden = options.length === 0;
  $('apCustom').hidden = !(asking && a.custom);
  if (asking && a.custom) $('apCustomText').placeholder = t('panel.answerCustom');
  const source = a.source || 'AI agent';
  const sourceKind = /opencode/i.test(source) ? 'opencode' : /codex/i.test(source) ? 'codex' : /claude/i.test(source) ? 'claude' : /vibe/i.test(source) ? 'vibe' : /workbuddy/i.test(source) ? 'workbuddy' : 'agent';
  $('apLogo').replaceChildren(sourceKind === 'codex' || sourceKind === 'claude' ? providerLogo(Q_STYLE[sourceKind])
    : sourceKind === 'opencode' ? '◈' : sourceKind === 'vibe' ? '✦' : sourceKind === 'workbuddy' ? '❖' : '◆');
  $('apLogo').className = `ap-logo ${sourceKind}`;
  // Claude Code on another machine: the machine's name (from the key it asked with, set on the PC) and a remote mark,
  // so a request from a server never reads as one from this PC
  const machine = typeof a.machine === 'string' && a.machine ? a.machine : '';
  $('apSource').textContent = machine ? `${source} · ${machine}` : source;
  $('apRemote').textContent = machine ? t('panel.remote') : '';
  $('apRemote').hidden = !machine;
  $('apProject').textContent = a.project || a.session || '';
  // a long path keeps its end, which tells projects apart; the whole path is in the title
  $('apCwd').textContent = (a.cwd || '').length > 140 ? '…' + a.cwd.slice(-139) : (a.cwd || '');
  $('apCwd').title = a.cwd || '';
  $('apContextSep').hidden = !(a.cwd && (a.project || a.session));
  $('apCount').textContent = approvals.length > 1 ? t('panel.oneOfN', { n: approvals.length }) : '';
  $('apTool').textContent = a.tool;
  $('apDesc').textContent = a.description || '';
  // the agent judged this a high-risk write; the card says so before any
  // button is touched, so the second tap is a decision, not a surprise
  // The badge follows the same flag the answer gate uses: a Vibe question that is not an approval is not high-risk.
  const risk = !!a.highRisk;
  $('apRisk').textContent = risk ? t('panel.highRisk') : '';
  $('apRisk').hidden = !risk;
  // the detail collapses to its first lines when it is long: the whole text is
  // already in a.detail, so expanding never calls the agent again. The cut ends with
  // "…", so a truncated command never reads as if it were the whole one.
  const detail = a.detail || '';
  const CLAMP_CHARS = 400;
  const longDetail = detail.length > CLAMP_CHARS || detail.split('\n').length > 6;
  const shown = detailExpanded ? detail : longDetail && !detailExpanded
    ? detail.split('\n').slice(0, 6).join('\n').slice(0, CLAMP_CHARS) + '…' : detail;
  $('apDetail').textContent = shown;
  $('apDetail').hidden = !a.detail;
  const toggle = $('apDetailToggle');
  toggle.hidden = !longDetail;
  if (!toggle.hidden) toggle.textContent = detailExpanded ? t('panel.showLess') : t('panel.showMore');
  // what Allow always would save for the project, so the card says what it agrees to from then on
  const pattern = !asking && a.always && a.alwaysPattern ? t('panel.alwaysSaves', { pattern: a.alwaysPattern }) : '';
  $('apPattern').textContent = pattern;
  $('apPattern').hidden = !pattern;
  box.hidden = false;
  fitApproval();
  requestAnimationFrame(fitApproval); // the panel's own layout (docked bars) settles a frame later
  tickApproval();
}

// Approval card text size (#1924): the chosen scale, lowered in steps of 10 % while the card would not fit the screen
// (its buttons pushed past the edge, or the command box left with less than a line), so a short landscape phone still
// shows the whole card. 100 % removes the variable.
let approvalScale = 1;
function fitApproval() {
  const box = $('approval'), card = box.querySelector('.ap-card'), detail = $('apDetail');
  let s = approvalScale;
  const set = () => (s === 1 ? box.style.removeProperty('--approval-scale') : box.style.setProperty('--approval-scale', String(s)));
  set();
  if (box.hidden || !card) return;
  const choices = $('apChoices');
  // the answers shrink first (flex:1; min-height:0): cramped when the list is shorter than its first option
  const choicesCut = () => !choices.hidden && !!choices.firstElementChild && choices.clientHeight < choices.firstElementChild.offsetHeight;
  // the footer (countdown, buttons) pushed past any edge of the card: the top or bottom with the controls on the side,
  // the right on a narrow screen, where the buttons keep their minimum width while the padding and gaps grow
  const footOut = () => {
    const c = card.getBoundingClientRect(), cs = getComputedStyle(card);
    // a footer under the text stays inside the card's padding; one docked on a side sits in that padding by design
    const side = document.body.classList.contains('controls-left') || document.body.classList.contains('controls-right');
    const left = side ? c.left : c.left + parseFloat(cs.paddingLeft), right = side ? c.right : c.right - parseFloat(cs.paddingRight);
    return [...card.querySelectorAll('.ap-foot, .ap-foot > *')].some((el) => {
      const r = el.getClientRects().length && el.getBoundingClientRect();
      return r && (r.top < c.top - 1 || r.bottom > c.bottom + 1 || r.left < left - 1 || r.right > right + 1);
    });
  };
  // the command keeps two whole lines inside its padding, or all of it when it is shorter: a one-line question shows whole
  const detailCut = () => {
    if (detail.hidden || detail.scrollHeight <= detail.clientHeight + 1) return false;
    const cs = getComputedStyle(detail);
    const line = parseFloat(cs.lineHeight) || parseFloat(cs.fontSize) * 1.45;
    return detail.clientHeight - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom) + 1 < line * 2;
  };
  const cramped = () => card.scrollHeight > card.clientHeight + 1 || choicesCut() || footOut() || detailCut();
  while (s > 1 && cramped()) { s = Math.max(1, Math.round(s * 10 - 1) / 10); set(); }
}
window.addEventListener('resize', fitApproval);

// One button per answer the question offers. paintChoice (re)builds the
// button's content, so the confirm arm can put "tap again" on it and take it off.
function paintChoice(b, o) {
  b.replaceChildren();
  const label = document.createElement('b');
  label.textContent = o.label || o.value || '';
  b.appendChild(label);
  if (o.description) { const d = document.createElement('small'); d.textContent = o.description; b.appendChild(d); }
}

// Agent questions (OpenCode forms, Claude Code questions): one button per answer. Built only when the card changes, so the five-second list
// poll never rebuilds the buttons mid-tap or disturbs the typed answer.
function renderChoices(a) {
  const wrap = $('apChoices');
  const options = a.kind === 'question' && Array.isArray(a.options) ? a.options : [];
  wrap.replaceChildren(...options.map((o) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'ap-opt';
    b.disabled = submitting.has(a.id);
    paintChoice(b, o);
    b.addEventListener('click', () => confirmGateChoice(b, o));
    return b;
  }));
}

// Allow always arms after the configured seconds (Settings › General › OpenCode prompts); the seconds show on the
// button itself. A stale countdown never unlocks a newer card (or one whose answer is on its way): every step
// re-checks which card is current.
let alwaysCountdown = null;

function startAlwaysCountdown(seconds) {
  stopAlwaysCountdown();
  const b = $('apAlways');
  const id = approvalShown;
  let left = seconds;
  b.disabled = true;
  b.textContent = `${t('panel.allowAlways')} · ${left}`;
  alwaysCountdown = setInterval(() => {
    left -= 1;
    if (left > 0 && approvalShown === id) { b.textContent = `${t('panel.allowAlways')} · ${left}`; return; }
    stopAlwaysCountdown();
    // an expired card stays locked: the card's own countdown has locked the
    // decisions, and this one must not re-enable its button after that
    if (approvals[0] && approvals[0].expiresAt <= approvalNow()) return;
    if (approvalShown === id && approvals[0] && approvals[0].id === id && !submitting.has(id)) {
      b.disabled = false;
      b.textContent = t('panel.allowAlways');
    }
  }, 1000);
}

function stopAlwaysCountdown() {
  if (alwaysCountdown !== null) { clearInterval(alwaysCountdown); alwaysCountdown = null; }
}

export function tickApproval() {
  const a = approvals[0];
  if (!a || $('approval').hidden) return;
  const left = a.expiresAt - approvalNow();
  // the seconds left on the card as mm:ss while the countdown runs; a prompt
  // that expires stops at 0:00 instead of counting into the negative
  const mmss = (ms) => {
    const s = Math.max(0, Math.ceil(ms / 1000));
    return Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0');
  };
  // a question that offers its choices here is answered here (an answer at the PC removes the card): no terminal line
  const choices = Array.isArray(a.options) && a.options.length > 0;
  $('apTime').textContent = a.kind === 'question' ? (a.reply || choices ? '' : t('panel.answerInTerminal'))
    : left > 0 ? t('panel.askedInTerminalIn', { time: mmss(left) })
    : t('panel.askingInTerminal');
  if (left <= 0 && !lockedCard()) {
    // expired: every button locks at once — an expired prompt must not be
    // answerable here, not even in the seconds before the card goes away
    lockApprovalCard();
    $('apTime').textContent = t('panel.askingInTerminal');
    // three seconds to read why the card went dark, then it leaves. The id is
    // captured: a newer card that arrives in those seconds must not be the
    // one shifted out, and the expired card must leave even if a newer one
    // now sits on top of the list.
    const expiredId = a.id;
    setTimeout(() => {
      const i = approvals.findIndex((x) => x.id === expiredId && x.expiresAt <= approvalNow());
      if (i >= 0) { approvals.splice(i, 1); renderApproval(); }
    }, 3000);
  }
}
setInterval(tickApproval, 1000);

// The card just expired: its buttons are locked by lockApprovalCard(), and a
// newer prompt (or a fresh list) must not stay locked because of it.
function lockedCard() {
  const b = $('apAllow');
  return b.disabled;
}

function lockApprovalCard() {
  $('apAllow').disabled = $('apDeny').disabled = $('apAlways').disabled = $('apSkip').disabled = $('apCustomSend').disabled = true;
  document.querySelectorAll('#apChoices .ap-opt').forEach((b) => { b.disabled = true; });
}

// The live stream reconnects every minute on Wi-Fi and starts at the agent's current sequence, so anything emitted
// while it was down is never replayed. An approval lost that way leaves the command waiting in the dark with nothing
// on screen, so ask for the list outright as well instead of relying on the event alone. Only while the panel is on
// screen: the answer is needed when someone is looking, and a phone in a pocket should not poll all night.
// not while the computer can't be reached: setOnline(true) asks again at once, and each failed ask costs connections (#1291)
setInterval(() => { if (!PREVIEW && !idle() && online !== false) loadApprovals(); }, 5000);

export async function decide(decision, value, label) {
  const a = approvals[0];
  if (!a || submitting.has(a.id)) return;
  haptic();
  submitting.add(a.id);
  $('apAllow').disabled = $('apDeny').disabled = $('apAlways').disabled = $('apSkip').disabled = $('apCustomSend').disabled = true;
  document.querySelectorAll('#apChoices .ap-opt').forEach((b) => { b.disabled = true; });
  let accepted = false;
  try {
    // an answer carries its value as a second parameter; allow / always / deny / skip are plain flags
    const q = value === undefined ? `decision=${decision}` : `decision=answer&value=${encodeURIComponent(value)}`;
    await api(`/approvals/${encodeURIComponent(a.id)}?${q}`, 'POST', 4000);
    accepted = true;
    if (decision === 'skip') { if (!a.reply) toast(t('panel.questionWaiting'), 'warn'); }
    else if (decision === 'answer') toast(t('panel.answered', { answer: label || value || '' }), 'ok');
    else toast(t(decision === 'allow' ? 'panel.allowedTool' : decision === 'always' ? 'panel.allowedAlways' : 'panel.deniedTool', { tool: a.tool }), decision === 'deny' ? 'err' : 'ok');
  } catch (_) { toast(t('panel.alreadyAnswered'), 'warn'); }
  finally { submitting.delete(a.id); }
  if (!accepted) {
    // The agent never took the answer, so the prompt is still live and the command is still blocked. Hiding it
    // here would leave nothing on screen while the computer waits; the buttons come back and the next list
    // request settles whether the prompt really is gone. Only for this prompt though: a list request may have
    // moved on to another approval while this one was in flight, and unlocking that one would let a second
    // answer go out for a prompt whose own post is still running. Allow always stays locked while its own
    // countdown for this card is still running — a failed post does not arm it early.
    if (approvals[0] && approvals[0].id === a.id) {
      const stillCounting = approvalShown === a.id && alwaysCountdown !== null;
      clearConfirmAllow();
      // an expired card stays dark: the agent refuses its answers, so
      // a failed post must not light the buttons back up. It still
      // schedules its own exit: tickApproval skips locked cards, so
      // without this the dark card would sit here until the next
      // successful list request lets it go.
      if (approvals[0].expiresAt <= approvalNow()) {
        const expiredId = a.id;
        setTimeout(() => {
          const i = approvals.findIndex((x) => x.id === expiredId && x.expiresAt <= approvalNow());
          if (i >= 0) { approvals.splice(i, 1); renderApproval(); }
        }, 3000);
        return;
      }
      $('apAllow').disabled = $('apDeny').disabled = $('apSkip').disabled = $('apCustomSend').disabled = false;
      $('apAllow').textContent = t('panel.allow');
      $('apAlways').disabled = stillCounting;
      document.querySelectorAll('#apChoices .ap-opt').forEach((b) => { b.disabled = false; });
    }
    return;
  }
  // The typed draft is cleared only while this card is still the one on screen: a late success (the post landed
  // after the user had moved on) must not wipe the next question's draft. A card change clears it in renderApproval.
  if (decision === 'answer' && approvals[0] && approvals[0].id === a.id) $('apCustomText').value = '';
  // the armed confirm belongs to the card on screen too: a late success must not cancel
  // the next card's timer and leave it armed with no way to fire
  if (approvalShown === a.id) clearConfirmAllow();
  answered.add(a.id);
  if (answered.size > answeredCap) answered.delete(answered.values().next().value);
  approvals = approvals.filter((x) => x.id !== a.id);
  renderApproval();
}
// A high-risk write (judged by the agent, the card only carries the flag) does
// not allow on the first tap: the tapped control becomes a "tap again to
// confirm" for a few seconds, and only a second tap on it sends the answer.
// The gate covers Allow and Always alike — a permanent rule deserves the same
// second look — and a high-risk approval choice (Vibe's approve*) the same way.
// Deny is never held back. The arm resets with every new card.
let confirmArmed = null; // { btn, plain } — the armed control and how to restore its label, or null

function armConfirm(btn, plain) {
  clearConfirmAllow();
  const id = approvalShown;
  let left = 5;
  confirmArmed = { btn, plain };
  const paint = () => { btn.textContent = `${t('panel.confirmAllow')} · ${left}`; };
  paint();
  confirmAllowTimer = setInterval(() => {
    left -= 1;
    if (left > 0 && approvalShown === id) { paint(); return; }
    clearConfirmAllow(); // puts the plain label back on the armed control too
  }, 1000);
}

let confirmAllowTimer = null;

function clearConfirmAllow() {
  if (confirmAllowTimer !== null) { clearInterval(confirmAllowTimer); confirmAllowTimer = null; }
  // the plain label goes back on the armed control: the buttons are shared
  // between cards, and renderApproval only relabels Allow, so an armed
  // Always must not carry its "tap again" text over to the next card
  if (confirmArmed !== null) { confirmArmed.plain(); confirmArmed = null; }
}

// The tap that armed the confirm, so a double-tap cannot ride through it: two taps under
// 400 ms apart are one accidental double-click, not "tap, read, tap to confirm". The card
// stays armed and the second tap is ignored; a deliberate confirm comes after a pause.
let armedAt = 0;

// The second-tap gate for the two yes buttons: a high-risk card arms the
// tapped button on the first tap, and the second tap (after the pause)
// sends the decision. Decisions that are not held back pass straight through.
function confirmGate(btnId, decision) {
  const a = approvals[0];
  // display.confirmHighRiskSecondTap (on by default): off skips only this gate; banner and countdown stay
  const risk = a && (a.kind === 'permission' || !a.kind) && !!a.highRisk
    && cfg.display?.confirmHighRiskSecondTap !== false;
  if (!a || !risk) { decide(decision); return; }
  const btn = $(btnId);
  const plain = () => { btn.textContent = t(btnId === 'apAlways' ? 'panel.allowAlways' : 'panel.allow'); };
  if (confirmArmed === null && !submitting.has(a.id)) {
    armedAt = Date.now();
    armConfirm(btn, plain);
    return;
  }
  if (confirmArmed !== null && confirmArmed.btn === btn && Date.now() - armedAt < 400) return; // a double-tap on the armed control keeps the arm
  // armed on the other button: this tap starts its own gate cleanly
  if (confirmArmed !== null && confirmArmed.btn !== btn) {
    armedAt = Date.now();
    armConfirm(btn, plain);
    return;
  }
  decide(decision);
}

// A high-risk approval choice (Vibe's approve / approve_for_session /
// approve_permanently) gets the same second tap as Allow: the first tap arms
// the choice, the second one answers. A refusal (deny / cancel_turn) and an
// ordinary question's answers are never held back.
function confirmGateChoice(btn, o) {
  const a = approvals[0];
  const gated = a && !!a.highRisk && /^approve/.test(o.value || '')
    && cfg.display?.confirmHighRiskSecondTap !== false;
  if (!gated) { decide('answer', o.value, o.label || o.value); return; }
  if (confirmArmed === null && !submitting.has(a.id)) {
    armedAt = Date.now();
    armConfirm(btn, () => paintChoice(btn, o));
    return;
  }
  if (confirmArmed !== null && confirmArmed.btn === btn && Date.now() - armedAt < 400) return; // a double-tap on the armed control keeps the arm
  // armed on another choice: this tap starts its own gate cleanly
  if (confirmArmed !== null && confirmArmed.btn !== btn) {
    armedAt = Date.now();
    armConfirm(btn, () => paintChoice(btn, o));
    return;
  }
  decide('answer', o.value, o.label || o.value);
}

$('apAllow').addEventListener('click', () => confirmGate('apAllow', 'allow'));
$('apAlways').addEventListener('click', () => confirmGate('apAlways', 'always'));
$('apDeny').addEventListener('click', () => decide('deny'));
$('apSkip').addEventListener('click', () => decide('skip'));
// Expanding the detail only re-renders with what the card already carries.
$('apDetailToggle').addEventListener('click', () => { detailExpanded = !detailExpanded; haptic(); renderApproval(); });

function sendCustomAnswer() {
  const v = $('apCustomText').value.trim();
  if (v) decide('answer', v, v);
}
$('apCustomSend').addEventListener('click', sendCustomAnswer);
$('apCustomText').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); sendCustomAnswer(); } });

export function handleEvent(e) {
  if (PREVIEW && (e.kind === 'goto' || e.kind === 'back' || e.kind === 'reload')) return; // the editor picks the page
  if (e.kind === 'approval' || e.kind === 'approval-done') loadApprovals();
  else if (e.kind === 'push' && e.data) applyPushChange(e.data);
  else if (e.kind === 'notify' && e.data) handleNotify(e.data);
  else if (e.kind === 'goto' && e.data) {
    // "next" and "prev" are relative: the panel alone knows which page it shows, so they step without a queue (#616).
    // They carry e.data.step, not e.data.page: a page id called "next" or "prev" must keep working through the queue.
    if (e.data.step === 'next' || e.data.step === 'prev') stepPage(e.data.step);
    else requestPage(e.data);
  }
  else if (e.kind === 'back' && e.data) requestBack(e.data.rule);
  // basalt and llama-swap are gated here: every ask keeps the agent asking the engine or the router for a while
  else if (e.kind === 'refresh') { loadConfig(); loadQuotas(); if (anyNeeds('llamaswap')) loadLlamaSwap(); if (anyNeeds('basalt')) loadBasalt(); loadWork(); loadPush(); loadWeather(true); loadCalendar(); window.dispatchEvent(new Event('phonebox-refresh')); }
  else if (e.kind === 'reload') location.reload();
}

export const WIDGET_ICONS = { equalizer: '🎚️', phoneapps: '📱', camera: '📹', dictate: '🎙️', spectrum: '📶', 'app-console': '🎛️', discord: '💬', 'discord-bar': '🔊', 'discord-chat': '🗨️', 'discord-pings': '📣', steam: '👥', 'steam-activity': '🔔', slack: '💼', bambu: '🖨️', klipper: '🖨️', octoprint: '🖨️', truenas: '🗄️', isp: '🌐', lights: '💡', websites: '🌐', trello: '🗂️', mail: '✉️', jellyfin: '🎬', rules: '⚡', chargecare: '🔋', nextup: '⏭️', moon: '🌙', wordclock: '🔤', clock: '🕒', weather: '⛅', forecast: '🌦️', media: '🎵', 'audio-devices': '🎧', clipboard: '📋', 'computer-time': '⌛', lyrics: '🎤', stat: '📈', gauge: '⏲️', chart: '📊', meters: '💾', gpu: '🎮', games: '🕹️', quotas: '✳️', sessions: '🤖', 'llama-swap': '🦙', 'hermes-office': '☿',
  github: '🐙', gitea: '🍵', 'github-stars': '⭐', processes: '⚙️', shortcuts: '🎛️', button: '🔘', worldclock: '🌍', calendar: '📅', pomodoro: '🍅', focushistory: '📈', countdown: '⏳', note: '📝', command: '💻', 'ha-voice': '🎙️',
  push: '📡', mqtt: '🛰️', inbox: '📬', label: '🔤', analog: '🕰️', progress: '📆', stopwatch: '⏱️', timer: '⏲️', alarm: '⏰', counter: '🔢', pet: '💧', breathe: '🫁', quote: '💬',
  checklist: '✅', battery: '🔋', topprocs: '🔥', quotaring: '🎯', volume: '🔊', sun: '🌅', air: '🍃', 'prayer-times': '🕌', hackernews: '📰', hadash: '🏡', feeds: '🗞️', photos: '🖼️', exchange: '💱', crypto: '🪙', image: '🖼️', pcswitch: '🖥️', pagebuttons: '🧭', 'plex-queue': '🎛️', 'phone-queue': '🎛️', 'plex-playlists': '🎶', 'spotify-library': '🎶' };

// ================================================================= pages
export const pager = $('pager');
export let pages = [];       // enabled pages
export let mounted = [];     // { pi, def, inst, ctx, dirty }
export let layoutKey = '';
export let curPage = 0;
/** How many of `pages` are ordinary pages. They come first; the sub pages (opened by a key only) follow them, and
 *  swipes, the dots, the overview and rotation stop at this count. */
export let mainCount = 0;
let subFrom = []; // ids of the pages to go back through, from the page that opened the first sub page
/** The ordinary pages, then the sub pages, and how many are ordinary. With no ordinary page, all of them count as one. */
export function orderPages(list) {
  const main = list.filter((p) => !p.subPage);
  return { pages: [...main, ...list.filter((p) => p.subPage)], main: main.length || list.length };
}
// true until the panel first leaves the page it opened on (see buildLayout)
let openedOnHome = true;
let lastHour12 = null;

// A cross-origin web player cannot be paused by the panel. Remember Custom HTML frames that entered fullscreen,
// even after the player or Back closes it, and discard their browsing context when leaving that page. Ordinary web
// widgets (including signed-in dashboards that never entered fullscreen) keep their existing page-to-page state.
const fullscreenWebFrames = new Set();
const parkedFullscreenFrames = new Map();
function rememberFullscreenWebFrame() {
  const frame = document.fullscreenElement;
  if (frame?.matches('iframe.html-frame') && frame.closest('.w-html.url-html')) fullscreenWebFrames.add(frame);
}
// Rotation and system-bar changes resize the panel underneath the video. Rebuilding it while fullscreen
// would destroy the iframe that owns the fullscreen surface.
let fullscreenLayoutPending = false;
function layoutResizedPanel() {
  fullscreenLayoutPending = false;
  buildLayout();
  goPage(curPage, true);
  fitPageBar();
}
document.addEventListener('fullscreenchange', () => {
  rememberFullscreenWebFrame();
  if (!document.fullscreenElement && fullscreenLayoutPending) requestAnimationFrame(() => {
    if (!document.fullscreenElement && fullscreenLayoutPending) layoutResizedPanel();
  });
});

function leaveFullscreenPage(from, to) {
  rememberFullscreenWebFrame();
  if (document.fullscreenElement) document.exitFullscreen().catch(() => {});
  for (const frame of fullscreenWebFrames) {
    if (!frame.isConnected) { fullscreenWebFrames.delete(frame); continue; }
    if (!from?.contains(frame)) continue;
    // Removing the iframe, rather than hiding it, stops its audio/video with no player-specific messaging API.
    const place = document.createComment('fullscreen web frame');
    frame.replaceWith(place);
    parkedFullscreenFrames.set(place, frame);
    fullscreenWebFrames.delete(frame);
  }
  for (const [place, frame] of parkedFullscreenFrames) {
    if (!place.isConnected) { parkedFullscreenFrames.delete(place); continue; }
    if (!to?.contains(place)) continue;
    place.replaceWith(frame); // reload only this player when the user returns to its page
    parkedFullscreenFrames.delete(place);
  }
}

export const isPortrait = () => window.innerHeight > window.innerWidth * 1.05;

// Settings › Display › More rows on a tablet. Off by default, so an arranged tablet keeps its 12 × 6 pages.
const gridOptions = () => ({ tabletRows: cfg.display?.tabletRows === true });

function pageLayout(page, viewport, designed) {
  if (!viewport.portrait) return {
    cols: designed.cols, rows: designed.rows,
    at: (w) => landscapePlace(w) && placeWidget(w, designed.cols, designed.rows),
  };
  if (hasUprightLayout(page, (w) => !!widgetDef(w.type))) return {
    cols: UPRIGHT_COLS, rows: UPRIGHT_ROWS, at: uprightPlace,
  };
  // Automatic upright uses the landscape sizes, including widgets intentionally left off landscape.
  const packed = portraitLayout(widgetsOnGrid(page.widgets, designed.cols, designed.rows), viewport.cols);
  return { cols: viewport.cols, rows: packed.rows, at: (w) => packed.pos.get(w) };
}

let frameKey = ''; // the part of layoutKey that is not the widgets themselves
let grids = [];    // the grid of each page, as in `pages`
// The widgets that read the shortcut list when they are built, on their own or as a Smart Stack card: a changed shortcut
// builds these again. A stack's cards can be written in several ways, so its text is searched for the names; a stack
// that only mentions one is built again for nothing, which does no harm. What reads cfg.shortcuts at a tap has no place here.
const SHORTCUT_WIDGETS = /(^|[^\w-])(shortcuts|button|steam-library)(?![\w-])/;
const shortcutsOf = (w) => {
  const cards = w.type === 'stack' ? w.options?.widgets || '' : w.type;
  return SHORTCUT_WIDGETS.test(typeof cards === 'string' ? cards : JSON.stringify(cards)) ? JSON.stringify(cfg.shortcuts || []) : '';
};
const widgetKey = (w, o, at, cols) => JSON.stringify([w, o, at, cols]);
// a widget edited on the phone (Note, Checklist) writes into its own options: what it shows is not what it was built from
const editedSince = (m) => widgetKey(m.ctx.w, m.ctx.o, m.ctx.at, m.ctx.cols) !== m.key;

/** A widget without a card (the clocks) gets one with its Card background option: then it looks like the others in every theme (#2466). */
export const boxKind = (def, o) => (!def?.bare ? ' card' : o?.card === true ? ' card bare-card' : ' bare');

/** Builds one widget; `place` puts its box on the page before the widget draws in it. */
function mountWidget(p, pi, w, def, at, cols, place) {
  const box = h('div', `w w-${typeClass(w.type)}${boxKind(def, w.options)}`);
  const appearance = PhoneBoxAppearance.resolve(cfg.display?.appearance, p.appearance, w.appearance);
  box.style.gridArea = `${at.y + 1} / ${at.x + 1} / span ${at.h} / span ${at.w}`;
  box.dataset.wid = w.id; // card-edit.js finds the saved widget by it
  place(box);
  const ctx = { page: p, w, o: w.options || {}, box, appearance, at, cols, reflow: () => reflowPage(pi) };
  let inst;
  try { inst = def.create(box, ctx) || {}; } catch (e) { box.replaceChildren(h('div', 'empty', `${w.type}: ${e.message}`)); inst = {}; }
  PhoneBoxAppearance.widget(box, appearance, w.appearance);
  return { pi, key: widgetKey(w, ctx.o, at, cols), shortcuts: shortcutsOf(w), def: inst.needs ? { ...def, needs: inst.needs, always: inst.always ?? def.always } : def, inst, ctx, dirty: true };
}

/**
 * The same pages with other widgets on them: only the widgets that changed, came or went are built or taken away. The
 * others stay as they are, never detached (that would reload their frames). The page objects stay too, as widgets
 * compare theirs with pages[curPage]. False, with nothing touched, when the widgets can't be told apart by their ids
 * or stand in another order: then everything is built again.
 */
function updateWidgets(next, viewport, designed, theme) {
  const plan = [], kept = new Set();
  for (let pi = 0; pi < next.length; pi++) {
    const layout = pageLayout(next[pi], viewport, designed);
    const old = mounted.filter((m) => m.pi === pi), ids = new Set();
    const want = [];
    let last = -1;
    for (const w of next[pi].widgets) {
      const def = widgetDef(w.type), at = def && layout.at(w);
      if (!at) continue;
      if (!w.id || ids.has(w.id)) return false;
      ids.add(w.id);
      const key = widgetKey(w, w.options || {}, at, layout.cols), keys = shortcutsOf(w);
      const i = old.findIndex((m) => m.key === key && m.shortcuts === keys && !editedSince(m));
      if (i >= 0) {
        if (i < last) return false;
        last = i;
        kept.add(old[i]);
      }
      want.push({ w, def, at, m: old[i] });
    }
    plan.push({ layout, want, touched: old.some((m) => !kept.has(m)) || want.some((x) => !x.m) });
  }
  closeSheet();
  const gone = mounted.filter((m) => !kept.has(m));
  mounted = mounted.filter((m) => kept.has(m));
  for (const m of gone) {
    try { m.inst.destroy?.(); } catch (_) {}
    m.ctx.box.remove();
  }
  plan.forEach(({ layout, want, touched }, pi) => {
    pages[pi].widgets = next[pi].widgets;
    if (!touched) return;
    const grid = grids[pi];
    if (viewport.portrait) grid.style.gridTemplateRows = `repeat(${layout.rows}, minmax(0, 1fr))`;
    let before = null;
    for (const x of want) {
      if (!x.m) {
        x.m = mountWidget(pages[pi], pi, x.w, x.def, x.at, layout.cols, (box) => grid.insertBefore(box, before ? before.nextSibling : grid.firstChild));
        mounted.push(x.m);
      }
      before = x.m.ctx.box;
    }
    grid.parentElement.classList.toggle('has-glass', want.some((x) => x.m.ctx.appearance.style === 'glass'));
    reflowPage(pi); // a widget that hides itself may have given its cells away, and the page may be drawn mirrored
  });
  mounted = [].concat(...plan.map((x) => x.want.map((y) => y.m)));
  repaintWidgets(theme);
  paintNoteAlerts();
  applyCustomFont();
  // as after a full build: until the panel leaves the page it opened on, the settings' home page is the one to show
  if (openedOnHome && homeIndex() !== curPage) goPage(homeIndex(), true);
  requestAnimationFrame(() => setActive());
  return true;
}

// A start shows one page, but the browser works out the style and layout of all of them before the first picture, which
// took a quarter of the start with a dozen pages. So a new layout leaves the pages further off out of it (.later, style.css)
// until the panel stands, then takes them in one by one; one that is opened or becomes a neighbour comes in at once.
let laterTimer = 0;
const takeIn = (pi) => grids[pi]?.parentElement?.classList.remove('later');
function takeInNear(pi) {
  for (const i of [pi - 1, pi, pi + 1]) takeIn(pi < mainCount ? (i + mainCount) % mainCount : i); // around the ends too: a ring
}
function takeInLater() {
  clearTimeout(laterTimer);
  laterTimer = setTimeout(function next() {
    const sec = pager.querySelector('.page.later');
    if (!sec) return;
    sec.classList.remove('later');
    laterTimer = setTimeout(next, 250);
  }, 1500);
}

export function buildLayout() {
  const theme = applyTheme();
  const enabled = (cfg.pages || []).filter((p) => p.enabled !== false && Array.isArray(p.widgets));
  const ordered = orderPages(enabled.length ? enabled : FALLBACK_PAGES);
  const next = ordered.pages;
  const viewport = gridForViewport(window.innerWidth, window.innerHeight, gridOptions());
  const portrait = viewport.portrait;
  const designed = designGrid(window.innerWidth, window.innerHeight, gridOptions());
  document.documentElement.style.setProperty('--pb-cols', String(designed.cols));
  document.documentElement.style.setProperty('--pb-rows', String(designed.rows));
  const h12 = hour12();
  // the active language belongs in the key: the widgets render their texts once, when they are created; so does the
  // Home Assistant address, which the dashboard widget reads once (of the address only the URL itself: the other
  // addresses to try, looked up again on the computer every few minutes, are read on each check), and the two
  // WorkBuddy switches that decide whether the sessions widget builds its light.
  const frame = JSON.stringify([next.map((p) => ({ ...p, widgets: null })), cfg.display?.theme, cfg.homeAssistant?.url, cfg.display?.showSeconds, cfg.display?.hour12, h12, cfg.display?.appearance, cfg.display?.pageEdgesCutout === true, cfg.workBuddy?.sessions, cfg.workBuddy?.showProgress, cfg.plugins, viewport.cols, viewport.rows, designed.cols, designed.rows, portrait, I18n?.getLang()]);
  const key = frame + JSON.stringify([next.map((p) => p.widgets), cfg.shortcuts]);
  if (key === layoutKey) { repaintWidgets(theme); cardEditCheck(); return; }
  const sameFrame = !!layoutKey && frame === frameKey;
  layoutKey = key;
  frameKey = frame;
  if (sameFrame && !cardEditActive()) {
    try {
      if (updateWidgets(next, viewport, designed, theme)) return;
    } catch (e) { console.warn('layout', e); } // half done: everything is built again below
  }
  paintedTheme = paintOf(theme);
  lastHour12 = h12;
  const prevId = pages[curPage]?.id;
  pages = next;
  mainCount = ordered.main;
  for (const m of mounted) { try { m.inst.destroy?.(); } catch (_) {} }
  mounted = [];
  mirroredPage = -1; // drawn in their own places; the next tick swaps them again
  fullscreenWebFrames.clear();
  parkedFullscreenFrames.clear();
  closeSheet();
  pager.replaceChildren();
  grids = [];
  ringShift = 0; // the new pages start in their own order
  // the old layout's backgrounds are gone: release their pictures and stop their requests
  for (const bg of photoBg.values()) {
    for (const u of bg.urls) URL.revokeObjectURL(u);
    bg.inflight?.abort();
  }
  photoBg.clear();
  pages.forEach((p, pi) => {
    const grid = h('div', 'grid');
    const pageAppearance = PhoneBoxAppearance.resolve(cfg.display?.appearance, p.appearance);
    const layout = pageLayout(p, viewport, designed);
    if (portrait) {
      grid.style.gridTemplateColumns = `repeat(${layout.cols}, minmax(0, 1fr))`;
      grid.style.gridTemplateRows = `repeat(${layout.rows}, minmax(0, 1fr))`;
    }
    let glass = false;
    for (const w of p.widgets) {
      const def = widgetDef(w.type);
      if (!def) continue;
      const at = layout.at(w);
      if (!at) continue;
      const m = mountWidget(p, pi, w, def, at, layout.cols, (box) => grid.appendChild(box));
      if (m.ctx.appearance.style === 'glass') glass = true;
      mounted.push(m);
    }
    grids.push(grid);
    const sec = h('section', 'page later' + (pi >= mainCount ? ' sub-page' : ''), grid);
    // a page with a glass widget draws the glass mesh behind it (appearance.css); the other pages keep their background
    sec.classList.toggle('has-glass', glass);
    // a page's own picture (photo background "A picture for this page"): drawn once, dimmed, over the wallpaper.
    // Without an uploaded picture nothing is drawn, so the page keeps the wallpaper behind every page.
    if (p.photoBg?.enabled && p.photoBg.source === 'image') {
      if (p.pictureRev != null) sec.prepend(pagePicture(p));
    // a page's photo background (Settings › Pages): a dimmed picture from the Photo frame's folder behind the
    // widgets; the layers crossfade like the Photo frame widget does
    } else if (p.photoBg?.enabled) {
      const dim = pageBgDim(p.photoBg);
      const bg = h('div', 'page-bg');
      const imgs = [h('img', 'page-bg-img'), h('img', 'page-bg-img')];
      for (const im of imgs) { im.alt = ''; im.decoding = 'async'; }
      const shade = h('div', 'page-bg-dim');
      shade.style.setProperty('--pb-dim', String(dim / 100));
      bg.style.setProperty('--pb-blur', `${pageBgBlur(p.photoBg)}px`);
      bg.style.setProperty('--pb-fit', pageBgFit(p.photoBg));
      bg.style.setProperty('--pb-crop', pageBgPos(p.photoBg));
      bg.append(...imgs, shade);
      sec.prepend(bg);
      // the tick drives the slideshow: fetch the list, then a new picture every minute on this page only
      photoBg.set(p.id, { id: p.id, layer: imgs, front: 0, inflight: null, order: [], pos: 0, listAt: 0, nextAt: 0, every: 60_000, urls: new Set(), alive: true });
    }
    PhoneBoxAppearance.page(sec, grid, pageAppearance, { cutoutEdges: cfg.display?.pageEdgesCutout === true });
    sec.dataset.id = p.id;
    pager.appendChild(sec);
  });
  // a new layout keeps the page that was showing; the first one (the app just opened), or one without that page, starts
  // on the home page (this device's own, else the one for all devices), the page the idle return and Back key go to.
  // Until the panel leaves the page it opened on, a new layout goes to the home page too: the first one is built from
  // the cached settings, and the agent's may name another home page
  const kept = openedOnHome ? -1 : pages.findIndex((p) => p.id === prevId);
  const idx = kept >= 0 ? kept : homeIndex();
  if (pagePaused && (mainCount < 2 || (pausedPageId && pages[idx]?.id !== pausedPageId))) {
    pagePaused = false;
    pausedPageId = null;
  }
  buildDots();
  paintNoteAlerts();
  applyCustomFont(); // the widgets drawn now decide whether the custom font is needed
  curPage = -1;
  takeInNear(idx);
  goPage(idx, true);
  takeInLater();
  requestAnimationFrame(() => setActive(true));
  cardEditRebuilt();
}

export function activeSet() {
  const n = mainCount;
  // in a ring the first and last pages are neighbours too: the one that comes in under the finger is already up to date
  return ringOn() && curPage < n ? new Set([(curPage + n - 1) % n, curPage, (curPage + 1) % n]) : new Set([curPage - 1, curPage, curPage + 1]);
}
// a pinned widget (pinned(): a Pet that fills the screen) is on screen whichever page is current. With a kind of data:
// only when what fills the screen needs that kind (a Smart Stack's other cards are hidden then)
const pinned = (m, kind) => { try { return m.inst?.pinned?.(kind) === true; } catch (_) { return false; } };
export const pageOf = (kind) => mounted.filter((m) => (m.pi === curPage || pinned(m, kind)) && m.def.needs.includes(kind)).length > 0;
export const anyNeeds = (kind) => mounted.some((m) => m.def.needs.includes(kind));

export function runUpdate(m, kind, background = false) {
  try { m.inst.update?.(kind, background); } catch (e) { console.warn(m.ctx.w.type, e); }
}

/** Delivers fresh data to the widgets on the visible pages; the others catch up when they come into view. */
export function emit(kind, alarmsOnly = false) {
  const act = activeSet();
  for (const m of mounted) {
    if (!m.def.needs.includes(kind)) continue;
    if (alarmsOnly) { if (m.def.always && kind === 'tick') runUpdate(m, kind, true); continue; }
    // alarms (timer, pomodoro) must go off on whatever page is showing, so those widgets get every tick
    if (act.has(m.pi) || pinned(m, kind)) runUpdate(m, kind);
    else if (m.def.always && kind === 'tick') runUpdate(m, kind, true);
    else m.dirty = true;
  }
}

export function setActive(all = false) {
  const act = activeSet();
  for (const pi of act) takeIn(pi);
  for (const m of mounted) {
    if ((m.dirty || all) && (act.has(m.pi) || pinned(m))) {
      m.dirty = false;
      for (const k of m.def.needs) runUpdate(m, k);
    }
  }
}

// ---------------------------------------------------------------- the WorkBuddy light (C6)
// One small dot in the AI sessions widget's own header that answers "does WorkBuddy need me?" without a number to
// read: red for a chat that wants a decision or has already gone wrong, amber for work in motion (or that just ended),
// green for nothing to do. It is judged from the frames the panel already gets — the sessions list and WorkBuddy's own
// recent flag — so it needs no request of its own and nothing new from the agent.
//
// Only WorkBuddy's rows and WorkBuddy's own approval prompts count. Claude, Codex and the rest draw their own row
// badges a line below, and a light inside this widget going red over another tool's prompt would blame the wrong chat
// in the wrong place. The app's session rows are easy to tell apart (a `tool` field); an approval is not, so it is
// matched on the display name the agent writes into `source` — and a name that does not match is treated as "some other
// agent's", because a missed red is repaired by the row below while a wrong red has no way to be taken back.
//
// It never animates: a pulsing or blinking dot is a second thing to look at, and a dot that moves cannot be read at a
// glance. The colour changes only when the verdict changes, which is what makes the change itself mean something.
/** How long a finished turn still counts as news. The panel cannot know what has been looked at, and a read-flag kept
 *  on the phone would lie the moment another phone is paired, so a finish stays amber for a while and then fades. */
export const LIGHT_FRESH_MS = 10 * 60_000;

/**
 * Whether an approval prompt came from WorkBuddy. `source` is the only field that names the agent: an approval carries
 * the session id but not its `workbuddy:` prefix, and `tool` is the tool's title. Compared folded, so the name's
 * capitalisation in an older hook cannot silently turn the light off.
 */
export const isWorkBuddyApproval = (ap) => String(ap?.source ?? '').trim().toLowerCase() === 'workbuddy';

/**
 * "red", "amber" or "green" for WorkBuddy's rows and its pending prompts; rows of any other tool are ignored. A session
 * whose feed went quiet reads red: silence is the one case the phone cannot judge, and it must never pass for calm.
 * @param sessions the rows of the latest "work" frame
 * @param pending how many WorkBuddy approval prompts are waiting, not the size of the whole approval list
 * @param now the computer's clock, as `agentClock()` gives it (a status time is on that clock, not the phone's)
 */
export function lightOf(sessions, pending = 0, now = agentClock()) {
  let amber = false;
  for (const s of sessions || []) {
    if (s.tool !== 'workbuddy') continue;
    if (s.status === 'waiting' || s.status === 'failed' || s.outcome === 'failed') return 'red';
    // a feed that stopped: the row's own badge says why, the dot says it needs looking at
    if (s.status === 'unknown') return 'red';
    if (s.status === 'busy' || s.status === 'shell') { amber = true; continue; }
    if (s.status === 'completed' || s.status === 'stopped' || s.status === 'idle') {
      // a row with no usable time cannot be judged fresh, and one whose clock is ahead of ours is not news either
      const age = s.since > 0 ? now - s.since : -1;
      if (age >= 0 && age < LIGHT_FRESH_MS) { amber = true; continue; }
      // A heartbeat that stopped is a feed that went quiet, not a finished turn: the agent judged it not recent, and
      // reaching green would let silence pass for calm. This check must come *after* the window above and never
      // before it: a turn that just finished is still `recent === false` once its heartbeat is 90 s old, and judging
      // that first would paint the finish red well inside the ten minutes it is meant to be amber.
      // The flag belongs to the status files only: a row built from a transcript carries no
      // process and no flag (its freshness is its own write time, carried in `since`),
      // so it can never read stale here.
      if (s.pid != null && s.recent === false) return 'red';
    }
  }
  // An unanswered prompt is the one thing that keeps the work from going on: a WorkBuddy chat sitting on a question is
  // exactly what this dot exists to say, and the row itself still reads `busy` while it waits.
  if (pending > 0) return 'red';
  return amber ? 'amber' : 'green';
}

// ---------------------------------------------------------------- a page's photo background (Settings › Pages)
// One dimmed picture from the Photo frame's folder behind a page's widgets. Like the Photo frame widget it keeps
// its two layers crossfading and asks for the next picture on a timer; the only difference is that it is a layer of
// the page itself, so the tick drives it directly instead of a widget emitter.
const photoBg = new Map(); // page id -> { layer, front, inflight, nextAt, urls, alive }

// A photo background's dim, 0-90 % (45 when unset or not a number), like the wallpaper's.
function pageBgDim(pb) { return pb?.dim != null && Number.isFinite(+pb.dim) ? Math.max(0, Math.min(90, +pb.dim)) : 45; }
// A photo background's blur, 0-20 px like the wallpaper's; anything else reads as none.
function pageBgBlur(pb) { return Number.isFinite(+pb?.blur) ? Math.max(0, Math.min(20, +pb.blur)) : 0; }
// A photo background's fit ("cover" by default, or "contain"); anything else reads as "cover".
function pageBgFit(pb) { return typeof pb?.fit === 'string' && pb.fit.trim().toLowerCase() === 'contain' ? 'contain' : 'cover'; }
// A photo background's vertical position ("top", "center" by default, or "bottom") as CSS object-position.
function pageBgPos(pb) {
  const v = typeof pb?.position === 'string' ? pb.position.trim().toLowerCase() : '';
  return v === 'top' ? '50% 0%' : v === 'bottom' ? '50% 100%' : '50% 50%';
}
// The crop of a page's own picture or of the wallpaper: its place in percent (the middle when unset) and its zoom, 1-4. The picture grows
// from that same place, so 0 and 100 stay the picture's edges at any zoom.
function pictureCrop(pb) {
  const num = (v, def, min, max) => v != null && Number.isFinite(+v) ? Math.max(min, Math.min(max, +v)) : def;
  return { x: num(pb?.cropX, 50, 0, 100), y: num(pb?.cropY, 50, 0, 100), zoom: num(pb?.cropZoom, 100, 100, 400) / 100 };
}

// A page's own picture: one layer under the same shade as the slideshow. Its revision is in the address, so an
// unchanged picture comes from the cache; a load that fails (the phone's Wi-Fi not up yet) is tried again, later each
// time, for as long as the page is on screen in this layout, like the wallpaper (#1266).
function pagePicture(p) {
  const dim = pageBgDim(p.photoBg);
  const bg = h('div', 'page-bg');
  bg.style.setProperty('--pb-blur', `${pageBgBlur(p.photoBg)}px`);
  const crop = pictureCrop(p.photoBg);
  bg.style.setProperty('--pb-crop', `${crop.x}% ${crop.y}%`);
  bg.style.setProperty('--pb-zoom', String(crop.zoom));
  const img = h('img', 'page-bg-img');
  img.alt = ''; img.decoding = 'async';
  const shade = h('div', 'page-bg-dim');
  shade.style.setProperty('--pb-dim', String(dim / 100));
  bg.append(img, shade);
  const url = `${API}/wallpaper?page=${encodeURIComponent(p.id)}&v=${encodeURIComponent(String(p.pictureRev))}`;
  let wait = 0;
  img.onload = () => img.classList.add('on');
  img.onerror = () => {
    wait = Math.min(300_000, wait ? wait * 2 : 5_000);
    setTimeout(() => { if (bg.isConnected) { img.removeAttribute('src'); img.src = url; } }, wait);
  };
  img.src = url;
  return bg;
}

function bgVisible(id) {
  // a neighbour page and the night screen keep ticking too: only the shown page may change its background
  return !nightOn && pages[curPage]?.id === id;
}

async function bgNext(st) {
  if (st.inflight || !st.order.length) return;
  const id = st.order[st.pos];
  st.pos = (st.pos + 1) % st.order.length;
  const ctl = new AbortController();
  const timer = setTimeout(() => ctl.abort(), 20_000);
  // aborting doesn't always settle a body that stalled half-way, so the read itself has a deadline that rejects
  let late;
  const deadline = new Promise((_, fail) => { late = setTimeout(() => fail(new Error('timeout')), 20_000); });
  deadline.catch(() => {});
  st.inflight = ctl;
  try {
    const r = await Promise.race([fetch(`${API}/photos/${encodeURIComponent(id)}`, { cache: 'no-store', headers: PANEL_HEADERS, signal: ctl.signal }), deadline]);
    if (!r.ok) throw new Error('HTTP ' + r.status);
    const url = URL.createObjectURL(await Promise.race([r.blob(), deadline]));
    if (!st.alive || ctl.signal.aborted) { URL.revokeObjectURL(url); return; }
    st.urls.add(url);
    const next = st.layer[1 - st.front], prev = st.layer[st.front];
    // the request stays in flight until the image has decoded, so a slow photo is never overtaken
    const ok = await new Promise((done) => {
      next.onload = () => done(true);
      next.onerror = () => done(false);
      ctl.signal.addEventListener('abort', () => done(false));
      next.src = url;
    });
    next.onload = next.onerror = null;
    // hidden while it loaded (another page or the night screen): drop it rather than change a hidden page
    if (!ok || !st.alive || ctl.signal.aborted || !bgVisible(st.id)) {
      if (next.src === url) next.removeAttribute('src');
      URL.revokeObjectURL(url); st.urls.delete(url);
      if (!ok) st.nextAt = Date.now() + 5000;
      return;
    }
    next.classList.add('on'); prev.classList.remove('on');
    st.front = 1 - st.front;
    const old = st.shown; st.shown = url;
    // the old image is released once the crossfade is over
    if (old) setTimeout(() => { if (st.urls.delete(old)) URL.revokeObjectURL(old); }, 1200);
  } catch (_) {
    st.nextAt = Date.now() + 5000; // a missing or slow photo: try the next one soon
  } finally { clearTimeout(timer); clearTimeout(late); st.inflight = null; }
}

function updatePhotoBg() {
  if (nightOn) return;
  for (const [id, st] of photoBg) {
    if (!st.alive || !bgVisible(id)) continue;
    const now = Date.now();
    if (!st.listAt || now - st.listAt > 10 * 60_000) st.listAt = now, st.order = [], st.pos = 0, bgLoadList(st);
    if (st.order.length && now >= st.nextAt) { st.nextAt = now + st.every; bgNext(st); }
  }
}

async function bgLoadList(st) {
  st.listAt = Date.now();
  try {
    const r = await api('/photos', 'GET', 10_000);
    if (!st.alive) return;
    if (r.scanning) { st.listAt = Date.now() - 9 * 60_000; return; } // ask again in a minute
    const list = Array.isArray(r.ids) ? r.ids : [];
    st.order = list; st.pos = 0;
    if (!list.length) st.listAt = Date.now() - 9 * 60_000; // nothing to show: ask again in a minute
  } catch (_) {
    st.listAt = Date.now() - 9 * 60_000; // offline: ask again in a minute
  }
}

// ---------------------------------------------------------------- navigation: swipe, dots, overview, volume keys, agent events
export let pagePaused = false;
let pausedPageId = null;
let pagePauseBtn = null;
let pageAllBtn = null;
let scrubFrom = null, scrubbed = false; // { x, id, at }: a press on the dots that may turn into a slide along them
let pageOverlayTimer = 0;

/** Builds a decorative inline SVG from a built-in path. */
function makeSvg(cls, d, viewBox = '0 0 24 24') {
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  if (cls) svg.setAttribute('class', cls);
  svg.setAttribute('viewBox', viewBox);
  svg.setAttribute('aria-hidden', 'true');
  const path = document.createElementNS(ns, 'path');
  path.setAttribute('d', d);
  svg.appendChild(path);
  return svg;
}

/** Shows a 2-second centered pause or play overlay when page switching is toggled. */
export function showPagePauseFeedback(paused) {
  const overlay = $('pagePauseOverlay');
  if (!overlay) return;
  if (pageOverlayTimer) { clearTimeout(pageOverlayTimer); pageOverlayTimer = 0; }
  overlay.replaceChildren(h('div', 'rot-overlay-icon',
    makeSvg('', paused ? 'M6 5h4v14H6zM14 5h4v14h-4z' : 'M8 5v14l11-7z')));
  overlay.classList.remove('show');
  void overlay.offsetWidth;
  overlay.classList.add('show');
  pageOverlayTimer = setTimeout(() => {
    overlay.classList.remove('show');
    pageOverlayTimer = 0;
  }, 2000);
}

/** Syncs the #dots bar and .page-pause button state with `pagePaused`. */
export function syncPagePauseUi() {
  const dots = $('dots');
  if (dots) dots.classList.toggle('paused', pagePaused);
  if (pagePauseBtn) {
    pagePauseBtn.classList.toggle('on', pagePaused);
    pagePauseBtn.setAttribute('aria-label', t('panel.pagePause'));
    pagePauseBtn.setAttribute('aria-pressed', String(pagePaused));
    pagePauseBtn.title = pagePaused ? t('panel.pagePaused') : t('panel.pagePause');
  }
}

/** Sets whether automatic page switching (idle return and rules) is paused. */
export function setPagePaused(next, { feedback = false, resume = true } = {}) {
  const val = !!(next && mainCount >= 2);
  if (val === pagePaused) return pagePaused;
  pagePaused = val;
  pausedPageId = pagePaused ? (pages[curPage]?.id ?? null) : null;
  lastTouch = Date.now();
  syncPagePauseUi();
  if (feedback) {
    haptic();
    showPagePauseFeedback(pagePaused);
  }
  if (pagePaused && navQueue.length) navQueue = navQueue.filter((r) => r.kind !== 'home');
  // leaving the page by hand ends the pause, but a waiting rule moves only after that page change has landed: the
  // queue's own 250 ms timer picks it up, so a held rule records the page the user went to as the one to return to
  if (resume) pump();
  return pagePaused;
}

/** Toggles page-level switching pause with haptic and visual feedback. */
export function togglePagePaused() {
  if (mainCount < 2) return false;
  return setPagePaused(!pagePaused, { feedback: true });
}

/** The way back from a sub page, in the place of the dots (style.css shows it on a sub page only). */
function subBackButton() {
  const b = h('button', 'sub-back', makeSvg('', 'M15.4 5.4 14 4l-8 8 8 8 1.4-1.4L8.8 12z'), h('span', null, t('panel.subBack')));
  b.type = 'button';
  b.setAttribute('aria-label', t('panel.subBack')); // down a side edge only the arrow shows
  b.addEventListener('click', (e) => { e.stopPropagation(); haptic(); leaveSubPage(); });
  return b;
}

export function buildDots() {
  const dots = $('dots');
  const hasPageDots = mainCount > 1;
  document.body.classList.toggle('has-page-dots', hasPageDots);
  const back = pages.length > mainCount ? subBackButton() : null;
  if (!hasPageDots) {
    pagePauseBtn = pageAllBtn = null;
    dots.replaceChildren(...(back ? [back] : []));
    dots.classList.remove('paused');
    dots.hidden = !back;
    return;
  }
  pagePauseBtn = h('button', 'page-pause',
    makeSvg('i-pause', 'M7 5h4v14H7zM13 5h4v14h-4z'),
    makeSvg('i-play', 'M8 5v14l11-7z'));
  pagePauseBtn.type = 'button';
  pagePauseBtn.addEventListener('click', (e) => {
    e.stopPropagation();
    if (scrubbed) { scrubbed = false; return; } // the touch that opened the page bar
    togglePagePaused();
  });
  // each dot is a finger-sized button that goes to its page; the dot itself stays the small <i> inside
  const dot = (p, i) => {
    const b = h('button', 'dot', h('i'), p.icon ? h('span', 'dot-ic', rich(p.icon)) : null, h('span', 'dot-nm', p.title || `${i + 1}`));
    b.type = 'button';
    b.dataset.i = i;
    b.pbName = `${i + 1} · ${`${p.icon || ''} ${p.title || ''}`.trim()}`;
    b.setAttribute('aria-label', b.pbName);
    return b;
  };
  pageAllBtn = h('button', 'page-all', makeSvg('i-all', 'M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z'));
  pageAllBtn.type = 'button';
  pageAllBtn.title = t('panel.allPages');
  pageAllBtn.setAttribute('aria-label', t('panel.allPages'));
  pageAllBtn.addEventListener('click', (e) => {
    e.stopPropagation();
    if (scrubbed) { scrubbed = false; return; } // the touch that opened the page bar
    openOverview();
  });
  dots.style.setProperty('--n', mainCount);
  dots.replaceChildren(...(back ? [back] : []), ...pages.slice(0, mainCount).map(dot), pageAllBtn, pagePauseBtn);
  dots.hidden = false;
  syncPagePauseUi();
  fitPageBar();
}

/** A widget that hides itself (box.hidden, like the Discord bar outside a voice channel) gives its cells away: the
 *  widgets right below it whose columns lie within its own grow up into its rows; with none below, the ones right above
 *  grow down. A widget with a "Give its space to" option (Lyrics, Notifications, Agenda, Next up) can name a side instead:
 *  the widgets right beside it whose rows lie within its own then grow sideways into its columns. Shown again, all go
 *  back to their own cells (every call starts again from each widget's own place). */
export function reflowPage(pi) {
  const items = mounted.filter((m) => m.pi === pi);
  const area = new Map(items.map((m) => [m, { ...m.ctx.at }]));
  const shown = items.filter((m) => !m.ctx.box.hidden);
  // A neighbour that grows can reach the next hidden widget (two hidden bars stacked above a widget), so the hidden
  // widgets are tried again until none is left or none moves.
  // While the cards are being resized on the phone the saved layout is drawn: the preview and the overlap check
  // describe what is on screen, and a hidden widget's cells stay empty (card-edit.js re-runs this when it starts and ends).
  let left = document.body.classList.contains('card-edit') ? [] : items.filter((m) => m.ctx.box.hidden);
  for (let moved = true; moved && left.length;) {
    moved = false;
    left = left.filter((gone) => {
      const g = gone.ctx.at;
      const inside = (a) => a.x >= g.x && a.x + a.w <= g.x + g.w;
      const rowsInside = (a) => a.y >= g.y && a.y + a.h <= g.y + g.h;
      const at = (m) => area.get(m);
      const sides = {
        below: shown.filter((m) => inside(at(m)) && at(m).y === g.y + g.h),
        above: shown.filter((m) => inside(at(m)) && at(m).y + at(m).h === g.y),
        before: shown.filter((m) => rowsInside(at(m)) && at(m).x + at(m).w === g.x), // the grid is left to right in every language
        after: shown.filter((m) => rowsInside(at(m)) && at(m).x === g.x + g.w),
      };
      const give = gone.ctx.o?.giveTo;
      const order = give === 'left' || give === 'right'
        ? [give === 'left' ? 'before' : 'after', 'below', 'above']
        : ['below', 'above'];
      const side = order.find((k) => sides[k].length);
      if (!side) return true;
      for (const m of sides[side]) {
        const a = at(m);
        if (side === 'below') { a.y = g.y; a.h += g.h; }
        else if (side === 'above') a.h += g.h;
        else if (side === 'after') { a.x = g.x; a.w += g.w; }
        else a.w += g.w;
      }
      moved = true;
      return false;
    });
  }
  // LCD image retention: the places are swapped left to right, the widgets themselves never; not while cards are being moved
  const swap = pi === mirroredPage && !document.body.classList.contains('card-edit');
  for (const m of items) {
    const a = area.get(m), x = swap ? m.ctx.cols - a.x - a.w : a.x;
    m.ctx.box.style.gridArea = `${a.y + 1} / ${x + 1} / span ${a.h} / span ${a.w}`;
  }
}

export function updateDots() {
  $('dots').querySelectorAll('i').forEach((d, i) => d.classList.toggle('on', i === curPage));
  $('dots').querySelectorAll('.dot').forEach((d, i) => d.classList.toggle('on', i === curPage));
}

export let snapTimer = 0;
// The page goPage() takes the pager to, for a moment (a smooth scroll lands a little later). Any other page change is a
// swipe, and counts as a touch for the idle timer (#1015): a swipe that starts on a Custom HTML widget scrolls the pager
// natively while its pointer and touch events stay inside the widget's frame, so the panel's own listeners never see it.
let goingTo = null; // { page, until }
/** A touch inside a Custom HTML widget's frame (#1015), which the panel's own listeners never see. Like the frame's
 *  phonebox.goto(), it only restarts the idle timer, so a widget's page can do no more with it than it already could. */
export function noteFrameTouch() { lastTouch = lastFrameTouch = Date.now(); }
/** A quick sideways swipe inside a Custom HTML widget's frame (dir 1: next page, -1: previous), which the pager never
 *  sees: it turns the page as a swipe on the pager would, and wraps at either end like one. */
export function frameSwipe(dir) {
  if (mainCount < 2 || curPage < 0) return;
  noteFrameTouch();
  if (curPage >= mainCount || !swipeCanTurn()) return; // a swipe on a sub page goes nowhere, nor any with swipes off
  const base = navBase() < mainCount ? navBase() : curPage;
  if (ringOn()) { ringCenter(); goPage((base + dir + mainCount) % mainCount, false, true); return; }   // raw: a swipe slides, it never fades
  const i = base + dir;
  if (i < 0) wrapTo(mainCount - 1, -1);
  else if (i >= mainCount) wrapTo(0, 1);
  else goPage(i, false, true);
}
/** The width of one page: the pager's, which a docked side page bar makes narrower than the window. */
const pageWidth = () => pager.clientWidth || window.innerWidth;
const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
export const scrollBehavior = () => eInk || reducedMotion.matches ? 'auto' : 'smooth';

let subOpen = -1; // the sub page that covers the pager, or -1
/** Opens the sub page a key names, on this phone only. */
export function openSubPage(id) {
  const i = pages.findIndex((p) => p.id === id); // by id alone: resolvePage would read an id like "2" as a number
  if (i < 0) return;
  lastTouch = Date.now();
  goPage(i, Math.abs(i - curPage) > 1);
}
/** Back from a sub page to the page its key was on, or home when that page is gone. */
export function leaveSubPage() {
  const way = subFrom;
  let to = -1;
  while (to < 0 && way.length) { const id = way.pop(); to = pages.findIndex((p) => p.id === id); }
  lastTouch = Date.now();
  if (to < 0) to = homeIndex();
  goPage(to, true);
  if (to >= mainCount) subFrom = way; // goPage took this for one more step forward
}

// ---- Pages in a ring (display.ringPages, #1666): past the last page the first one comes in under the finger, as an
// ordinary page turn, and the other way round. The pages are never copied or moved in the DOM (their widgets would run
// twice and Custom HTML frames would reload, #651): only their CSS `order` in the pager's flex row changes, so that the
// page on screen has a neighbour on both sides. Page i sits in slot (i - ringShift) mod n, n being the
// ordinary pages: the sub pages keep their own slots after them, and the ring never turns while one is open. Only goPage() and onScroll()
// turn pages into slots and back: curPage, the dots, /api/goto, rules and the idle return keep the page's own index.
// With reduced motion, e-ink or fewer than three pages the ring stays off and the wrap stays the jump it is.
let ringShift = 0;
export const ringOn = () => cfg.display?.ringPages === true && mainCount >= 3 && scrollBehavior() === 'smooth';
export const slotOf = (i) => (ringShift && i < mainCount ? (i - ringShift + mainCount) % mainCount : i);
const pageAt = (slot) => (ringShift && slot < mainCount ? (slot + ringShift) % mainCount : slot);
/** How many page turns apart two pages are on screen. */
const slotGap = (a, b) => Math.abs(slotOf(a) - slotOf(b));

/**
 * Turns the ring so page c sits in the middle slot, when it has reached the first or last one (or turns it back when
 * the ring is off). The scroll position moves by the same number of pages in the same frame, so nothing on screen moves.
 */
function ringCenter(c = curPage) {
  const n = mainCount;
  if (c < 0 || c >= n) return;
  let shift = 0;
  if (ringOn()) {
    const slot = slotOf(c);
    if (slot > 0 && slot < n - 1) return; // a neighbour on both sides already
    shift = (c - Math.floor((n - 1) / 2) + n) % n;
  }
  if (shift === ringShift) return;
  ringShift = shift;
  [...pager.children].forEach((sec, i) => { sec.style.order = shift ? String(slotOf(i)) : ''; });
  pager.style.scrollSnapType = 'none'; // as in goPage(): a snap must not animate the jump
  pager.scrollLeft = slotOf(c) * pageWidth();
  clearTimeout(snapTimer);
  snapTimer = setTimeout(() => (pager.style.scrollSnapType = ''), 120);
}

// The ring turns only once the pager has settled: no finger on the screen and no scroll for a moment. Turning it under a finger
// or during a smooth scroll would move the page being dragged or the target of the scroll.
let ringTimer = 0, ringFingers = 0;
export function ringSettle() {
  clearTimeout(ringTimer);
  if (!ringOn() && !ringShift) return;
  ringTimer = setTimeout(() => {
    if (ringFingers > 0 || wrapping || subOpen >= 0) return;
    const at = pager.scrollLeft / pageWidth();
    if (Math.abs(at - Math.round(at)) < 0.02) ringCenter(pageAt(Math.round(at)));
  }, 150);
}

let rotAt = Date.now(); // when automatic rotation last counted from (its own step or any page change)
let pageJumping = false, pageJumpGen = 0, pageJumpTarget = -1, pageJumpOut = null;   // a fade/zoom jump (below) is running
/** Where relative navigation counts from: the page a running jump is heading to, else the page showing. */
const navBase = () => pageJumpTarget >= 0 ? pageJumpTarget : curPage;
/** Drops a pending fade/zoom jump: its out-animation is cancelled and its landing invalidated by generation. */
function cancelPageJump() {
  pageJumpGen++;
  pageJumping = false;
  pageJumpTarget = -1;
  const out = pageJumpOut;
  pageJumpOut = null;
  out?.cancel();
}
/** The configured animation for programmatic page changes: the smooth scroll stays the default (#1044). */
const pageAnimation = () => {
  const mode = cfg.display?.pageAnimation;
  return mode === 'fade' || mode === 'zoom' ? mode : 'slide';
};
export function goPage(i, instant = false, raw = false, auto = false) {
  const pausedAtStart = pagePaused;   // for an automatic move: a pause started during its fade drops it (softGo's guard)
  i = Math.max(0, Math.min(pages.length - 1, i));
  // a sub page lies over the ordinary pages instead of beside them, so there is nothing to slide past
  const sub = i >= mainCount;
  if (sub || curPage >= mainCount) instant = true;
  if (!sub) subFrom = [];
  else if (curPage >= 0 && i !== curPage) {
    const seen = subFrom.indexOf(pages[i].id); // back to one that is already open below: its own way back stays
    subFrom = seen >= 0 ? subFrom.slice(0, seen) : [...subFrom, pages[curPage].id];
  }
  // only a move to another page: staying put (a resize, the current page's tile) must leave no mark behind
  goingTo = i !== curPage ? { page: i, until: Date.now() + 1500 } : null;
  if (i !== curPage) rotAt = Date.now(); // a rule, a webhook or /api/goto: rotation counts from the start of the move
  if (curPage >= 0 && i !== curPage && pagePaused) setPagePaused(false, { feedback: false, resume: false });
  const jump = () => {
    // scroll-snap-stop: always would stop a programmatic jump at the next page, so snapping is paused for the jump.
    pager.style.scrollSnapType = 'none';
    subOpen = sub ? i : -1;
    pager.classList.toggle('sub-open', sub);
    document.body.classList.toggle('on-sub-page', sub);
    [...pager.children].forEach((sec, n) => sec.classList.toggle('sub-on', n === subOpen));
    pager.scrollLeft = sub ? 0 : slotOf(i) * pageWidth();
    onScroll();   // turns the page, and ringSettle() inside it re-centres the ring if the page sits in an end slot
    applyPageBar();
    clearTimeout(snapTimer);
    snapTimer = setTimeout(() => (pager.style.scrollSnapType = ''), 120);
  };
  // Fade/Zoom apply to every move a finger did not drag: a neighbouring dot tap, /api/goto, keys, rules and the
  // idle return (softGo) all come through here, near or far. Fade or scale out, land in the page's ring slot, and
  // come back in. A swipe's own landing (wrapTo, raw) keeps its slide, the smooth scroll below keeps slide's, and
  // a sub page (or the way back from one) stays the instant move main gives it: it lies over the pages, not beside them.
  const anim = pageAnimation();
  if (!raw && !sub && curPage < mainCount && i !== curPage && curPage >= 0 && anim !== 'slide' && scrollBehavior() === 'smooth' && typeof pager.animate === 'function') {
    cancelPageJump();   // a newer request retargets the animation instead of sliding/jumping past a running one
    pageJumping = true;
    pageJumpTarget = i;
    const gen = ++pageJumpGen;
    const fade = anim === 'fade';
    const out = pager.animate(fade ? [{ opacity: 1 }, { opacity: 0 }] : [{ transform: 'none', opacity: 1 }, { transform: 'scale(.96)', opacity: 0 }],
      { duration: 120, easing: 'ease-in', fill: 'forwards' });
    pageJumpOut = out;
    const swap = () => {
      if (gen !== pageJumpGen) return;   // a newer jump (or a swipe) already landed: this landing is stale
      if (auto && !pausedAtStart && pagePaused) {   // paused during the fade-out: drop the automatic switch, keep the pause
        pageJumping = false; pageJumpTarget = -1; pageJumpOut = null; out.cancel();
        return;
      }
      jump();
      const back = pager.animate(fade ? [{ opacity: 0 }, { opacity: 1 }] : [{ transform: 'scale(.96)', opacity: 0 }, { transform: 'none', opacity: 1 }],
        { duration: 180, easing: 'ease-out' });
      out.cancel();
      whenDone(back, () => { if (gen === pageJumpGen) { pageJumping = false; pageJumpTarget = -1; pageJumpOut = null; ringSettle(); } });
    };
    whenDone(out, swap);
    return;
  }
  if (!instant && scrollBehavior() === 'smooth') { cancelPageJump(); pager.scrollTo({ left: slotOf(i) * pageWidth(), behavior: 'smooth' }); return; }
  cancelPageJump();
  jump();
}

export function gotoPageRef(ref) {
  const n = resolvePage(ref);
  if (n < 0) return -1;
  lastTouch = Date.now();
  goPage(n, slotGap(n, curPage) > 1);
  return n;
}

/** The next or previous page from the computer (/api/goto/next, /api/goto/prev): the panel alone knows which page it
 *  shows, so the request carries no position of its own (#616). Like a swipe or an arrow key: it does not queue. */
export function stepPage(dir) {
  if (PREVIEW) return;
  if (curPage >= mainCount) { leaveSubPage(); return; }
  if (mainCount < 2) return;
  lastTouch = Date.now();
  const base = navBase() < mainCount ? navBase() : curPage;
  goPage(Math.min(mainCount - 1, base + (dir === 'prev' ? -1 : 1)), true);
}

let procsSort = 'cpu';
let procsSorter = null;

export function registerProcessesSorter(fn) {
  procsSorter = typeof fn === 'function' ? fn : null;
  if (procsSorter) procsSorter(procsSort);
}

export function currentProcessesSort() {
  return procsSort;
}

export function hasProcessesPage() {
  return resolvePage('procs') >= 0 || resolvePage('processes') >= 0
    || pages.some((p) => (p.widgets || []).some((w) => w.type === 'processes'));
}

export function gotoProcesses(sortTarget = 'cpu') {
  procsSort = sortTarget === 'mem' ? 'mem' : 'cpu';
  let idx = resolvePage('procs');
  if (idx < 0) idx = resolvePage('processes');
  if (idx < 0) idx = pages.findIndex((p) => (p.widgets || []).some((w) => w.type === 'processes'));
  if (idx >= 0) gotoPageRef(idx + 1);
  if (procsSorter) procsSorter(procsSort);
}

export const resolvePage = (ref) => {
  const n = typeof ref === 'number' ? ref - 1 : /^\d+$/.test(String(ref)) ? +ref - 1 : pages.findIndex((p) => p.id === ref || p.title.toLowerCase() === String(ref).toLowerCase());
  return n >= 0 && n < pages.length ? n : -1;
};
// this device's own home page (Settings › Phones) comes before the global one
export const homeIndex = () => { const id = cfg.homePage || cfg.display?.homePage; const i = id ? pages.findIndex((p) => p.id === id) : -1; return i >= 0 && i < mainCount ? i : 0; };

// ================================================================= calm page switching
// Rules, webhooks and the idle return ask for a page instead of jumping to it. A request waits while you are using the
// panel and while the last automatic switch is recent, then counts down on screen ("Switching to AI in 3…") so it can be
// stopped, and fades over. Requests that come one after another are merged: the highest priority goes first, a rule
// that ends before its turn is dropped, and a page that a rule holds is not taken over by a lower rule while it lasts.
// A rule that holds its page "while active" keeps it (no idle return, up to display.holdMaxMin); when the rule ends the
// panel goes back to the page it came from, unless you moved on yourself in the meantime.
export let ruleHold = null;   // { rule, name, page, from, at, priority }
export let navQueue = [];     // { kind: 'goto' | 'back' | 'home', rule, name, detail, page, hold, priority, countdown, now, at }
let navCount = null;          // { req, until, total }
let navTimer = 0;
let lastAutoSwitch = 0;
let lastNav = 0;              // last automatic switch (for the idle timer)
const dsp = () => cfg.display || {};
const pageLabel = (i) => { const p = pages[i]; return p ? `${p.icon || ''} ${p.title}`.trim() : ''; };

export function requestPage(d) {
  if (PREVIEW) return;
  const rule = d.rule || null;
  // a rule stores a page id, and one like "2" is not the second page; everything else may also send a page number
  const byId = rule ? pages.findIndex((p) => p.id === d.page) : -1;
  const page = byId >= 0 ? byId : resolvePage(d.page);
  if (page < 0) return;
  if (rule) {
    // Keep the request object that owns the countdown. Dismissal removes it, so a later retry is welcome.
    if (d.hold && navQueue.some((r) => r.kind === 'goto' && r.hold && r.rule === rule && r.page === page
      && r.priority === (d.priority ?? 5) && r.countdown === d.countdown && r.now === !!d.now
      && r.name === (d.name || null) && r.detail === (d.detail || ''))) return;
    // the rule ended and came back before its "back" ran: just stay
    const back = navQueue.find((r) => r.kind === 'back' && r.rule === rule);
    navQueue = navQueue.filter((r) => r.rule !== rule);
    if (back && ruleHold?.rule === rule && curPage === ruleHold.page) { ruleHold.at = Date.now(); return pump(); }
  }
  navQueue.push({ kind: 'goto', rule, name: d.name || null, detail: d.detail || '', page, hold: !!(d.hold && rule),
    priority: d.priority ?? 5, countdown: d.countdown, now: !!d.now, at: Date.now() });
  soon();
}

// events that arrive together (several rules at once) are looked at together, a moment later
function soon() { if (!navTimer) navTimer = setInterval(pump, 250); }

export function requestBack(rule) {
  if (PREVIEW || !rule) return;
  // the rule ended before its turn: nothing to undo
  const queued = navQueue.findIndex((r) => r.kind === 'goto' && r.rule === rule);
  if (queued >= 0) { navQueue.splice(queued, 1); return pump(); }
  if (!ruleHold || ruleHold.rule !== rule || navQueue.some((r) => r.kind === 'back' && r.rule === rule)) return;
  navQueue.push({ kind: 'back', rule, name: ruleHold.name, page: ruleHold.from, priority: ruleHold.priority, at: Date.now() });
  soon();
}

/** Seconds of no touch after which this page goes home (0 = stay). */
const idleLimit = () => pages[curPage]?.idleSec ?? dsp().idleReturnSec ?? 90;
function idleDue() {
  if (pagePaused) return false;
  const idle = idleLimit();
  if (!(idle > 0)) return false;
  const maxHold = (dsp().holdMaxMin ?? 30) * 60_000;
  const held = ruleHold && curPage === ruleHold.page && (!maxHold || Date.now() - ruleHold.at < maxHold);
  return !held && Date.now() - Math.max(lastTouch, lastNav) > idle * 1000
    && (curPage !== homeIndex() || !!sheet || !$('overview').hidden);
}

function softGo(i) {
  if (i === curPage) return;
  // with Fade/Zoom selected goPage's own animation is the transition, near or far; slide keeps the paths below
  if (scrollBehavior() === 'auto' || pageAnimation() !== 'slide' || slotGap(i, curPage) === 1) { goPage(i, slotGap(i, curPage) > 1, false, true); return; }
  pager.classList.add('fade');
  const pausedBefore = pagePaused; // the Back key goes home through here while paused, and that must still work
  setTimeout(() => {
    pager.classList.remove('fade');
    if (pagePaused && !pausedBefore) return; // paused during the fade: this automatic switch is dropped
    goPage(i, true, true);   // softGo's own fade is the transition here: land raw at its invisible boundary
  }, document.body.dataset.theme === 'instrument' ? 180 : 320); // the length of #pager's fade in the theme's CSS
}

function perform(req) {
  navQueue = navQueue.filter((r) => r !== req);
  navCount = null;
  if (req.kind === 'goto') {
    // a rule taking over another rule's page inherits where that one came from
    const from = ruleHold && curPage === ruleHold.page ? ruleHold.from : curPage;
    navQueue = navQueue.filter((r) => r.kind !== 'back'); // whatever was going back is replaced by this
    if (req.hold) ruleHold = { rule: req.rule, name: req.name, page: req.page, from, at: Date.now(), priority: req.priority };
    else if (ruleHold && req.page !== ruleHold.page) ruleHold = null;
    softGo(req.page);
  } else if (req.kind === 'back') {
    const h = ruleHold;
    ruleHold = null;
    if (h && curPage === h.page && h.from !== h.page) softGo(h.from);
  } else {
    ruleHold = null;
    closeSheet(); closeOverview();
    softGo(homeIndex());
  }
  if (req.kind !== 'home') lastAutoSwitch = Date.now();
  lastNav = Date.now();
  renderNav();
  if (navQueue.length) setTimeout(pump, 0);
}

/** Drops a request (the Stay button). A dropped rule page also gives up its "back". */
function dismiss(req) {
  haptic();
  navQueue = navQueue.filter((r) => r !== req);
  if (req.kind === 'home') lastTouch = Date.now();
  // staying after a rule ended ends its hold, or the list of active rules (applyState) would ask to go back again
  if (req.kind === 'back' && ruleHold?.rule === req.rule) ruleHold = null;
  navCount = null;
  pump();
}

function nextRequest() {
  const hold = ruleHold && curPage === ruleHold.page ? ruleHold : null;
  // the rule ended after you moved on: its hold is over, so coming back to that page later does not undo it
  if (ruleHold && !hold && navQueue.some((r) => r.kind === 'back' && r.rule === ruleHold.rule)) ruleHold = null;
  navQueue = navQueue.filter((r) => (r.kind === 'back' ? hold && hold.rule === r.rule : r.kind === 'home' ? idleDue() : true));
  // already there: a rule just takes the page over
  for (const r of navQueue.filter((r) => r.kind === 'goto' && r.page === curPage)) {
    if (r.hold && (!hold || r.priority >= hold.priority)) ruleHold = { rule: r.rule, name: r.name, page: r.page, from: hold ? hold.from : curPage, at: Date.now(), priority: r.priority };
    navQueue = navQueue.filter((x) => x !== r);
  }
  const ending = hold && navQueue.some((r) => r.kind === 'back' && r.rule === hold.rule);
  const blocked = (r) => r.kind === 'goto' && hold && !ending && r.priority < hold.priority;
  const order = { goto: 0, back: 1, home: 2 };
  // a macro's page: step (now) goes before requests that are still waiting for you to finish
  return navQueue.filter((r) => !blocked(r)).sort((a, b) => order[a.kind] - order[b.kind] || !!b.now - !!a.now
    || b.priority - a.priority || a.at - b.at)[0] || null;
}

/** Why a request has to wait, or '' when it may go. */
function waitReason(req) {
  if (!$('approval').hidden) return 'after the permission prompt';
  if (req.kind === 'home') return '';
  if (pagePaused) return t('panel.pagePausedWait');
  if (sheet || !$('overview').hidden) return 'waits until you are done';
  // a macro's page: step was asked for on purpose, often by a tap on this panel: no touch grace, no dwell (#1248)
  if (req.now) return '';
  const grace = (dsp().touchGraceSec ?? 20) * 1000;
  if (Date.now() - lastUserTouch < grace) return 'waits until you are done';
  const dwell = (dsp().minDwellSec ?? 15) * 1000 - (Date.now() - lastAutoSwitch);
  if (dwell > 0) return `in ${Math.ceil(dwell / 1000)} s`;
  return '';
}

export function pump() {
  const req = nextRequest();
  if (!req) { navCount = null; renderNav(); clearInterval(navTimer); navTimer = 0; return; }
  if (!navTimer) navTimer = setInterval(pump, 250);
  const why = waitReason(req);
  if (why) { navCount = null; renderNav(req, why); return; }
  const seconds = nightOn ? 0 : req.countdown ?? dsp().switchCountdownSec ?? 3;
  if (!navCount || navCount.req !== req) {
    if (seconds <= 0) return perform(req);
    navCount = { req, until: Date.now() + seconds * 1000, total: seconds };
    buzz('0,40');
  }
  if (Date.now() >= navCount.until) return perform(req);
  renderNav(req);
}

// ---------------------------------------------------------------- automatic rotation (Settings › Display › Page switching)
// The panel steps through its own pages on its own: unlike rules and webhooks it never queues a request,
// so a step that cannot happen now is skipped instead of waiting. Each step scrolls directly: no countdown
// card, no vibration, no waking a dimmed panel, and it does not count as touching the panel.
function rotationPages() {
  const ids = pages.slice(0, mainCount).filter((p) => p && p.id && p.enabled !== false).map((p) => p.id);
  const want = dsp().rotationPages;
  // An explicit selection keeps the configured order; without one the panel order wins.
  const list = want && want.length ? want.filter((id) => ids.includes(id)) : ids;
  return list.length >= 2 ? list : null;
}
/** The next page id to step to, or null when a step would have to wait: it is skipped, never queued. */
export function rotationDue(now = Date.now()) {
  if (PREVIEW) return null;
  const d = dsp();
  if (!d.rotationEnabled) return null;
  // the page on screen may have its own time; every other page uses the global one
  const own = d.rotationPageSec ? +d.rotationPageSec[pages[curPage]?.id] : 0;
  const sec = Math.min(3600, Math.max(5, own || +d.rotationSec || 15));
  const dwell = d.minDwellSec ?? 15;
  // paced by its own steps: the interval, or the minimum automatic-switch gap, whichever is longer
  if (now - rotAt < Math.max(sec * 1000, dwell > 0 ? dwell * 1000 : 0)) return null;
  if (pager.classList.contains('fade')) return null;
  if (rulesPaused && rulesPaused > now) return null;
  if (pagePaused) return null;
  // like the idle return: a hold only counts on its page and within its own time
  const maxHold = (d.holdMaxMin ?? 30) * 60_000;
  if (ruleHold && curPage === ruleHold.page && (!maxHold || now - ruleHold.at < maxHold)) return null;
  if (navQueue.length) return null;
  if ($('approval') && !$('approval').hidden) return null;
  if (sheet || !$('overview').hidden) return null;
  if (nightOn) return null;
  if (now - Math.max(lastUserTouch, lastFrameTouch) < (d.touchGraceSec ?? 20) * 1000) return null;
  const list = rotationPages();
  if (!list) return null;
  return list[(list.indexOf(pages[curPage]?.id) + 1) % list.length];
}
/** Rotation is set to step on its own (single skips still apply per step). While the rules are paused from the
 * overview it doesn't step, so it doesn't keep the idle return from taking the panel home either. */
function rotationArmed(now = Date.now()) {
  if (PREVIEW) return false;
  const d = dsp();
  if (!d.rotationEnabled) return false;
  if (rulesPaused && rulesPaused > now) return false;
  return rotationPages() !== null;
}
export function rotationTick(now = Date.now()) {
  const id = rotationDue(now);
  if (id == null) return false;
  const i = pages.findIndex((p) => p.id === id);
  if (i < 0 || i === curPage) return false;
  rotAt = now;
  goPage(i, true);
  return true;
}
setInterval(rotationTick, 1000);

let navShown = null;
let navWoken = null; // the waiting request or the countdown that last brightened a dimmed panel
function renderNav(req = null, why = '') {
  const card = $('navCard'), chip = $('navChip');
  if (!req) { card.classList.remove('on'); chip.classList.remove('on'); navShown = null; navWoken = null; return; }
  // a new waiting request or countdown must not be hidden under the dark layer; this runs every 250 ms while one
  // waits, so only its first appearance counts, or the panel would never dim behind a request that keeps waiting
  const wakeKey = why ? req : navCount;
  if (wakeKey !== navWoken) { navWoken = wakeKey; undim(); }
  const name = req.name || (req.kind === 'home' ? t('panel.nobodyAround') : req.kind === 'back' ? t('panel.done') : t('panel.pageSwitch'));
  const target = req.kind === 'home' ? pageLabel(homeIndex()) : pageLabel(req.page);
  const more = navQueue.length > 1 ? ` +${navQueue.length - 1}` : '';
  if (why) {
    card.classList.remove('on');
    chip.classList.add('on');
    navShown = null;
    $('ncText').replaceChildren(rich(`${name} → ${target}${more}`));
    $('ncWhy').textContent = why;
    $('ncGo').onclick = () => { haptic(); perform(req); };
    $('ncX').onclick = () => dismiss(req);
    return;
  }
  chip.classList.remove('on');
  if (navShown !== navCount) {
    navShown = navCount;
    $('nvName').textContent = name;
    $('nvLine').replaceChildren(rich(req.kind === 'goto' ? t('panel.switchingTo', { target }) : t('panel.backTo', { target })));
    $('nvDetail').textContent = req.detail && req.detail !== 'test' ? req.detail : more ? t('panel.moreWaiting', { n: navQueue.length - 1 }) : '';
    const ring = $('nvRing');
    ring.style.animation = 'none';
    void ring.getBoundingClientRect();
    ring.style.animation = `nav-ring ${Math.max(0.1, (navCount.until - Date.now()) / 1000)}s linear forwards`;
    $('nvStay').onclick = () => dismiss(req);
    $('nvGo').onclick = () => { haptic(); perform(req); };
    card.classList.add('on');
  }
  $('nvNum').textContent = Math.max(1, Math.ceil((navCount.until - Date.now()) / 1000));
}

/** Overview: pause the agent's rules for an hour, or resume them. */
export async function toggleRulesPause() {
  haptic();
  const paused = rulesPaused && rulesPaused > clockNow();
  try {
    const r = await api(`/rules/pause?minutes=${paused ? 0 : 60}`, 'POST', 4000);
    rulesPaused = r.pausedUntil || null;
    if (rulesPaused) navQueue = navQueue.filter((x) => x.kind !== 'goto' || !x.rule);
    toast(rulesPaused ? t('panel.rulesPausedToast') : t('panel.rulesResumedToast'), 'ok');
  } catch (_) { toast(t('panel.pcNoAnswer'), 'warn'); }
  renderRulesBtn();
}
export function renderRulesBtn() {
  const b = $('ovRules');
  if (!b) return;
  const paused = rulesPaused && rulesPaused > clockNow();
  b.hidden = PREVIEW || !online;
  b.classList.toggle('on', !!paused);
  b.replaceChildren(icon(paused ? 'play' : 'pause', 'm'), paused ? t('panel.rulesPausedUntil', { time: fmtHM(wallTime(rulesPaused)) }) : t('panel.pauseRules1h'));
}

export let titleTimer = 0;
/** Shows page i's number, icon and title at the top: until hidden (hold) or for 900 ms. -1 hides it. */
function showPageName(i, hold = false) {
  const el = $('ptitle');
  clearTimeout(titleTimer);
  const p = pages[i];
  if (!p || pages.length < 2) { el.classList.remove('on'); return; }
  el.replaceChildren(rich(`${p.icon || ''} ${p.title}`.trim()));
  el.classList.add('on');
  if (!hold) titleTimer = setTimeout(() => el.classList.remove('on'), 900);
}
export function flashTitle() {
  if (scrubFrom?.at != null) return; // the slide along the dots names the page under the finger
  showPageName(curPage);
}

// Discord More is a body-level modal, so its bar's inactive page may no longer get updates.
function closeDiscordMore() {
  const menu = document.querySelector('dialog.dcb-menu[open]');
  if (!menu) return false;
  menu.close();
  return true;
}

export function onScroll() {
  ringSettle();
  const p = subOpen >= 0 ? subOpen : Math.min(mainCount - 1, pageAt(Math.round(pager.scrollLeft / pageWidth())));
  if (p === curPage) return;
  const prev = curPage;
  // Pages stay mounted beside one another. Close fullscreen and release its video only when another page lands.
  if (prev >= 0) leaveFullscreenPage(pager.children[prev], pager.children[p]);
  closeDiscordMore();
  if (prev >= 0 && prev !== p) mirrorOpen = null; // LCD image retention counts from here
  curPage = p;
  // a smooth goPage() over several pages passes the ones between: they are still its move, until it lands or runs out
  const going = !!goingTo && Date.now() < goingTo.until;
  if (!going || goingTo.page === p) goingTo = null;
  if (!going && prev >= 0) lastTouch = Date.now(); // a swipe (#1015); the panel's own switches leave the idle timer alone
  if (prev >= 0) openedOnHome = false;
  rotAt = Date.now(); // a reached page, however it was reached, restarts the rotation interval
  if (prev >= 0 && pagePaused) setPagePaused(false, { feedback: false, resume: false });
  updateDots();
  flashTitle();
  setActive();
  syncArtTint(); // a page may have its own album art tint
  if (sheet) closeSheet();
  closeFolder();
  if (pageOf('procs')) loadProcs();
  watchMedia(true);
}
pager.addEventListener('scroll', onScroll, { passive: true });

/**
 * The Minimize entry of the All pages overview and the optional corner button (Settings › Display). Both exist only
 * inside the Android app, and only while sending the panel to the background does something: a pinned panel (Home and
 * Recents are held) or one that is the phone's home app has nothing to go back to, so the app says no through
 * canMinimize and neither is shown. The corner button also needs the Display switch; the entry does not.
 */
function renderMinimizeEntries() {
  // the corner button sits at the top with the controls: the class must be there when the button first shows, not a tick later
  document.body.classList.toggle('controls-top', cfg.display?.controlsTop === true && !controlsSide());
  let can = false;
  try { can = !PREVIEW && typeof bridge?.minimizePanel === 'function' && cfg.display?.pin !== true && bridge.canMinimize?.() !== false; } catch (_) {}
  const om = $('ovMin');
  if (om) {
    om.hidden = !can;
    om.replaceChildren(icon('minus', 'm'), t('panel.minimize'));
  }
  const pill = $('minBtn');
  if (pill) {
    pill.hidden = !(can && cfg.display?.minimizeButton === true);
    pill.setAttribute('aria-label', t('panel.minimize'));
    pill.title = t('panel.minimize');
    if (!pill.firstChild) pill.append(icon('minus', 'm'));
  }
}

/**
 * The app's own version in the All pages overview (#2199), read-only. Hidden where the app can't say: a browser panel,
 * the live preview, an app from before the bridge call.
 */
function renderAppVersion() {
  const el = $('ovVer');
  if (!el) return;
  let v = '';
  try { if (!PREVIEW) v = bridge?.version?.() || ''; } catch (_) {}
  // when the computer's agent is another version than this app, say both; the agent's version rides in the state the phone gets.
  // Only the plain numbers are compared: a suffix on a local build ("0.12.0-dev") is not a difference.
  const plain = (x) => (/^\d+(?:\.\d+)*/.exec(x) || [x])[0];
  const agent = typeof D.state?.agentVersion === 'string' ? D.state.agentVersion.trim() : '';
  const drift = !!v && !!agent && plain(agent) !== plain(v);
  el.hidden = !v;
  el.dir = drift ? 'auto' : 'ltr'; // translated words may read right to left; "PhoneBox 0.12.0" is always left to right
  el.textContent = !v ? '' : drift ? t('panel.appAgentVersion', { app: `\u2068${v}\u2069`, agent: `\u2068${agent}\u2069` }) : `PhoneBox ${v}`;
}

export function openOverview() {
  haptic();
  const ov = $('overview');
  const tile = (p, i) => {
    const g = designGrid(window.innerWidth, window.innerHeight, gridOptions());
    const map = h('div', 'ov-map', p.widgets.flatMap((w) => {
      const at = landscapePlace(w) && placeWidget(w, g.cols, g.rows);
      if (!at) return [];
      const b = h('span', null, emo((W[w.type] && W[w.type].icon) || WIDGET_ICONS[w.type] || '◻'));
      b.style.gridArea = `${at.y + 1} / ${at.x + 1} / span ${at.h} / span ${at.w}`;
      return [b];
    }));
    // Tracks follow the same grid as the icons, even when the page layout was not rebuilt after a resize.
    map.style.gridTemplateColumns = `repeat(${g.cols}, 1fr)`;
    map.style.gridTemplateRows = `repeat(${g.rows}, 1fr)`;
    const t = h('button', 'ov-tile' + (i === curPage ? ' on' : ''), map, h('div', 'ov-name', h('b', null, `${i + 1}`), rich(` ${p.icon || ''} ${p.title}`)));
    t.addEventListener('click', (e) => { e.stopPropagation(); haptic(); closeOverview(); goPage(i, true); });
    return t;
  };
  $('ovGrid').replaceChildren(...pages.slice(0, mainCount).map(tile));
  renderRulesBtn();
  renderAodBtn();
  renderGraphicsBtn();
  renderAppVersion();
  // Only the full Mac bridge has clipboard and notification switches.
  const ob = $('ovBridge');
  ob.hidden = PREVIEW || !bridge?.openBridge || cfg.bridge?.supported !== true;
  ob.replaceChildren(icon('smartphone', 'm'), t('s.bridge.title'));
  // On Windows/Linux this opens the same native screen without the Mac-only clipboard and notification controls.
  const opm = $('ovPhoneMedia');
  if (opm) {
    opm.hidden = PREVIEW || !bridge?.openPhoneMedia || cfg.bridge?.supported === true;
    const battery = cfg.bridge?.battery === true;
    opm.replaceChildren(icon(battery ? 'smartphone' : 'music-2', 'm'), t(battery ? 's.bridge.title' : 'panel.phoneMusic'));
  }
  // the computer's address on this Wi-Fi: typed, or searched for (only inside the Android app)
  const oc = $('ovConn');
  oc.hidden = PREVIEW || !bridge?.connectionSettings;
  oc.replaceChildren(icon('wifi', 'm'), t('status.wiFi'));
  renderMinimizeEntries();
  renderOverviewPcs();
  $('ovGrid').style.setProperty('--n', Math.min(4, Math.ceil(Math.sqrt(mainCount * 1.6))));
  ov.hidden = false;
}
window.openOverview = openOverview;

/**
 * Several paired computers: switch between them here, in a row of their own (a USB cable always wins). Holding one
 * picks its icon and colour, which this phone keeps for each computer it is paired with (#340).
 */
function renderOverviewPcs() {
  const row = $('ovPcs'), pcs = pairedPcs();
  row.hidden = pcs.length < 2;
  row.replaceChildren(...(row.hidden ? [] : pcs.map((pc) => {
    const b = pcButton(pc);
    let timer = 0, held = false, down = false;
    if (!PREVIEW && bridge?.setPcLook) {
      b.addEventListener('pointerdown', (e) => {
        if (e.button !== 0) return;
        held = false; down = true; clearTimeout(timer);
        timer = setTimeout(() => { held = true; editPcLook(pc, () => { held = false; }); }, HOLD_MS);
      });
      for (const ev of ['pointerup', 'pointercancel', 'pointerleave']) b.addEventListener(ev, () => { down = false; clearTimeout(timer); });
      // the Menu key or Shift+F10 opens it from the keyboard (and a right click); a press that already opened it doesn't again
      b.addEventListener('contextmenu', (e) => {
        e.preventDefault();
        if (held) return;
        clearTimeout(timer);
        if (down) held = true; // the click that ends this press must not switch
        editPcLook(pc, () => { held = false; }); // a release over the picker never clicks the button, so closing it ends this
      });
    }
    b.addEventListener('click', (e) => { e.stopPropagation(); if (held) held = false; else switchPc(pc); });
    return b;
  })));
}

/** A computer's button: the icon picked on this phone (else a monitor) and its name; a picked colour replaces the accent. */
function pcButton(pc) {
  const b = h('button', 'ov-pc' + (pc.active ? ' on' : ''), pc.icon ? emo(pc.icon, 'm') : icon('monitor', 'm'), pc.name || t('panel.computer'));
  b.dataset.id = pc.id;
  if (/^#[0-9a-f]{6}$/i.test(pc.color || '')) {
    b.style.setProperty('--ambient', [1, 3, 5].map((i) => parseInt(pc.color.slice(i, i + 2), 16)).join(', '));
    b.classList.add('pc-tint');
  }
  return b;
}

const PC_ICONS = ['', '💻', '🎮', '💾', '🏠', '📺', '🎧', '🛠'];
const PC_COLORS = ['', '#ef4444', '#f97316', '#eab308', '#22c55e', '#3b82f6', '#a855f7'];
let pcLookClose = null;

/** Picks a computer's icon and colour; each tap is saved by the app at once. [done] runs when it closes. */
function editPcLook(pc, done) {
  haptic();
  pcLookClose?.();
  const back = h('div', 'session-backdrop'), panel = h('div', 'session-panel pc-look');
  panel.setAttribute('role', 'dialog');
  panel.setAttribute('aria-modal', 'true');
  // focus goes back to the computer's button, which renderOverviewPcs has replaced by then
  const close = () => { back.remove(); pcLookClose = null; done?.(); [...$('ovPcs').children].find((b) => b.dataset.id === pc.id)?.focus(); };
  const render = (row = 0) => {
    const now = pairedPcs().find((p) => p.id === pc.id) || pc;
    const choice = (label, on, kids, save) => {
      const b = h('button', 'ov-pc' + (on ? ' on' : ''), ...kids);
      b.setAttribute('aria-label', label);
      b.setAttribute('aria-pressed', String(on));
      b.addEventListener('click', () => { haptic(); save(); renderOverviewPcs(); render(b.parentNode === panel.children[2] ? 1 : 0); });
      return b;
    };
    const set = (ic, col) => bridge.setPcLook(pc.id, ic, col);
    panel.replaceChildren(
      h('h2', null, `${t('panel.pcLook.title')} · ${now.name || t('panel.computer')}`),
      h('div', 'pc-look-row', ...PC_ICONS.map((e) => choice(e || t('panel.pcLook.default'), (now.icon || '') === e,
        [e ? emo(e) : icon('monitor')], () => set(e, now.color || '')))),
      h('div', 'pc-look-row', ...PC_COLORS.map((c, i) => {
        const dot = h('span', 'pc-dot');
        if (c) dot.style.background = c;
        return choice(c ? `${t('panel.pcLook.color')} ${i}` : t('panel.pcLook.default'), (now.color || '') === c, [dot], () => set(now.icon || '', c));
      })));
    // the chosen icon on opening, else the choice just made (each render replaces the buttons)
    panel.children[row + 1].querySelector('[aria-pressed="true"]')?.focus();
  };
  back.addEventListener('click', (e) => { e.stopPropagation(); if (e.target === back) close(); });
  back.append(panel);
  document.body.append(back);
  render();
  pcLookClose = close;
}

/** The computers this phone is paired with over Wi-Fi: [{ id, name, active, icon?, color? }] (empty outside the app). */
export function pairedPcs() {
  try { return bridge?.pcs ? JSON.parse(bridge.pcs()) : []; } catch (_) { return []; }
}
/** Makes another paired computer the one used over Wi-Fi; the app then reloads the panel from it. */
export function switchPc(pc) {
  if (!pc || pc.active || !bridge?.selectPc) return;
  haptic(); toast(t('panel.switchingPc', { name: pc.name || t('panel.otherComputer') }));
  setTimeout(() => bridge.selectPc(pc.id), 300);
}
export function closeOverview() { pcLookClose?.(); $('overview').hidden = true; }
$('overview').addEventListener('click', closeOverview);
$('ovRules').addEventListener('click', (e) => { e.stopPropagation(); toggleRulesPause(); });
$('ovAod').addEventListener('click', (e) => { e.stopPropagation(); haptic(); setAod(!aodOn); });
$('nAodExit').addEventListener('click', (e) => { e.stopPropagation(); setAod(false); });
document.body.classList.toggle('aod', aodOn);
$('ovBridge').addEventListener('click', (e) => { e.stopPropagation(); haptic(); closeOverview(); bridge?.openBridge?.(); });
if ($('ovPhoneMedia')) $('ovPhoneMedia').addEventListener('click', (e) => { e.stopPropagation(); haptic(); closeOverview(); bridge?.openPhoneMedia?.(); });
$('ovMin')?.addEventListener('click', (e) => { e.stopPropagation(); haptic(); closeOverview(); bridge?.minimizePanel?.(); });
$('minBtn')?.addEventListener('click', (e) => { e.stopPropagation(); haptic(); bridge?.minimizePanel?.(); });

$('ovGfx')?.addEventListener('click', (e) => { e.stopPropagation(); haptic(); const m = $('ovGfxMenu'); m.hidden = !m.hidden; renderGraphicsBtn(true); });
$('ovConn').addEventListener('click', (e) => { e.stopPropagation(); haptic(); closeOverview(); bridge?.connectionSettings?.(); });

let dotsHoldTimer = 0, dotsHoldStart = null, heldDots = false;
// ---- the page bar: the dots shown as buttons with each page's icon and name (Settings › Display › Page navigation)
/** dots (default), auto (a bar while the dots are being used), bar (always, with its own space) or hidden (none). */
export const pageBarMode = () => (['auto', 'bar', 'hidden'].includes(cfg.display?.pageBar) ? cfg.display.pageBar : 'dots');
/** The edge the dots and the Allow / Deny buttons are stacked on: left, right, or '' (bottom or top). */
const controlsSide = () => (['left', 'right'].includes(cfg.display?.controlsSide) ? cfg.display.controlsSide : '');
renderMinimizeEntries(); // the first render reads controlsSide, so it comes after that declaration
/** Left or right when chosen; otherwise the bar goes where the controls are, so it stays within reach. */
const pageBarSide = () => (['left', 'right'].includes(cfg.display?.pageBarSide) ? cfg.display.pageBarSide : controlsSide() || 'bottom');
let pageBarKey = '', pageBarTimer = 0, pageBarOpen = false;
/** In "auto" mode, opens the bar and closes it again 5 s after the last touch on it. */
function showPageBar() {
  pageBarOpen = true;
  applyPageBar();
  clearTimeout(pageBarTimer);
  const close = () => {
    if (scrubFrom) { pageBarTimer = setTimeout(close, 1000); return; } // not while a finger slides along it
    pageBarOpen = false;
    applyPageBar();
  };
  pageBarTimer = setTimeout(close, 5000);
}
export function applyPageBar() {
  const mode = pageBarMode(), side = pageBarSide(), edge = controlsSide();
  const docked = mode === 'bar' && mainCount > 1;
  const shown = docked || (mode === 'auto' && pageBarOpen && curPage < mainCount); // on a sub page only Back shows, in the dots' own place
  const key = `${mode}|${side}|${docked}|${shown}|${edge}`;
  if (key === pageBarKey) return;
  const [wasMode, wasSide, wasDocked] = pageBarKey.split('|');
  const reflow = (wasDocked === 'true') !== docked || (docked && (wasMode !== mode || wasSide !== side));
  pageBarKey = key;
  const b = document.body.classList;
  b.toggle('pagebar-docked', docked);
  b.toggle('dots-hidden', mode === 'hidden'); // swipes, the volume keys and a long press on an empty spot still work (#475)
  b.toggle('pagebar-left', side === 'left');
  b.toggle('pagebar-right', side === 'right');
  b.toggle('controls-left', edge === 'left');
  b.toggle('controls-right', edge === 'right');
  $('dots').classList.toggle('dots-vertical', !!edge && !shown);
  $('dots').classList.toggle('pagebar', shown);
  $('dots').classList.toggle('pb-vertical', shown && side !== 'bottom');
  // a docked bar changes the size of the pages: keep the current one in place
  if (reflow) requestAnimationFrame(() => goPage(curPage, true));
  fitPageBar();
  fitApproval(); // the card's room changed with the classes above, so fit it after they are on
}
/** Adds .pb-tight when a bottom/top page bar does not fit the screen, so only the current page keeps its name (#553). */
export function fitPageBar() {
  const d = $('dots');
  d.classList.remove('pb-tight'); // measure with every name showing
  if (!d.classList.contains('pagebar') || d.classList.contains('pb-vertical')) return;
  // the buttons shrink before the bar overflows, so a name cut short ("首", "播…") is the sign that it does not fit
  const cut = [...d.querySelectorAll('.dot-nm')].some((n) => n.scrollWidth > n.clientWidth);
  if (cut || d.scrollWidth > d.clientWidth) d.classList.add('pb-tight');
}
/** Whether the dots, or their page bar, go down the left or right edge (slides then go up and down). */
const barVertical = () => $('dots').classList.contains('pb-vertical') || $('dots').classList.contains('dots-vertical');
/** Where a pointer is along the bar, and across it. */
const along = (e) => (barVertical() ? e.clientY : e.clientX);
const across = (e) => (barVertical() ? e.clientX : e.clientY);
/** The page whose dot is nearest to position a along the bar. */
function dotAt(a) {
  const v = barVertical();
  let best = 0, gap = Infinity;
  $('dots').querySelectorAll('.dot').forEach((d, i) => {
    const r = d.getBoundingClientRect();
    const dist = v ? Math.abs(a - (r.top + r.height / 2)) : Math.abs(a - (r.left + r.width / 2));
    if (dist < gap) { gap = dist; best = i; }
  });
  return best;
}
/** Ends a slide along the dots: no dot is aimed at any more, and the page name fades. */
function endScrub() {
  if (!scrubFrom) return;
  const was = scrubFrom.at;
  scrubFrom = null;
  $('dots').querySelectorAll('.dot.aim').forEach((d) => d.classList.remove('aim'));
  if (was !== null) showPageName(-1);
}
/** Cancels any pending long-press hold timer on the #dots bar. */
function clearDotsHold() {
  if (dotsHoldTimer) { clearTimeout(dotsHoldTimer); dotsHoldTimer = 0; }
  dotsHoldStart = null;
}
$('dots').addEventListener('pointerdown', (e) => {
  heldDots = false;
  scrubbed = false;
  clearDotsHold();
  if (e.target.closest('.sub-back')) return;
  if (mainCount < 2 || dimmed || document.body.classList.contains('waking')) return;
  if (pageBarMode() === 'auto') {
    const opening = !$('dots').classList.contains('pagebar');
    showPageBar();
    if (opening) { scrubbed = true; return; } // this touch only opens the bar
  }
  if (e.pointerType === 'mouse' && e.button !== 0) return;
  if (e.target.closest('.page-pause, .page-all')) return;
  dotsHoldStart = [e.clientX, e.clientY];
  scrubFrom = { a: along(e), c: across(e), id: e.pointerId, at: null };
  dotsHoldTimer = setTimeout(() => {
    dotsHoldTimer = 0;
    dotsHoldStart = null;
    heldDots = true;
    togglePagePaused();
  }, 450);
});
$('dots').addEventListener('pointermove', (e) => {
  if (dotsHoldStart && Math.hypot(e.clientX - dotsHoldStart[0], e.clientY - dotsHoldStart[1]) > 10) clearDotsHold();
  // sliding along the dots scrubs through the pages: the page under the finger is named, and opened on release
  if (!scrubFrom || e.pointerId !== scrubFrom.id) return;
  if (e.pointerType === 'mouse' && e.buttons === 0) { endScrub(); return; } // released outside the bar
  if (scrubFrom.at === null) {
    // a touch keeps its target while it moves, so a press that went up or down off the bar is ended here
    if (Math.abs(across(e) - scrubFrom.c) > 24) { scrubFrom = null; return; }
    if (Math.abs(along(e) - scrubFrom.a) <= 10) return;
    try { $('dots').setPointerCapture(e.pointerId); } catch (_) {}
  }
  // a slide that wanders far up or down off the bar is called off: nothing opens when the finger lifts
  if (Math.abs(across(e) - scrubFrom.c) > 60) { endScrub(); scrubbed = true; return; }
  const at = dotAt(along(e));
  if (at === scrubFrom.at) return;
  scrubFrom.at = at;
  $('dots').querySelectorAll('.dot').forEach((d, i) => d.classList.toggle('aim', i === at));
  $('dots').querySelectorAll('.dot')[at]?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' }); // a bar with more pages than fit
  showPageName(at, true);
  haptic();
});
$('dots').addEventListener('pointerup', (e) => {
  if (!scrubFrom || e.pointerId !== scrubFrom.id) return;
  const at = scrubFrom.at;
  endScrub();
  if (at === null) return;
  scrubbed = true; // the click that follows a scrub opens nothing
  setTimeout(() => { scrubbed = false; }, 0);
  if (at !== curPage) goPage(at, true);
  else flashTitle();
});
$('dots').addEventListener('pointercancel', endScrub);
// a press that leaves the bar before it became a slide is over (its release happens elsewhere)
$('dots').addEventListener('pointerleave', (e) => { if (scrubFrom && e.pointerId === scrubFrom.id && scrubFrom.at === null) scrubFrom = null; });
['pointerup', 'pointercancel', 'pointerleave'].forEach((ev) => $('dots').addEventListener(ev, clearDotsHold));
window.addEventListener('blur', clearDotsHold);
$('dots').addEventListener('click', (e) => {
  if (heldDots) {
    heldDots = false;
    if (!e.target.closest('.page-pause')) {
      e.preventDefault();
      e.stopPropagation();
      return;
    }
  }
  if (scrubbed) { scrubbed = false; e.preventDefault(); e.stopPropagation(); return; }
  if (e.target.closest('.page-pause, .page-all')) return;
  const dot = e.target.closest('.dot');
  const i = dot ? +dot.dataset.i : -1;
  if (i >= 0 && i !== curPage && i < mainCount) { haptic(); goPage(i, slotGap(i, curPage) > 1); return; }
  openOverview();
});

// Long press on an empty part of a page opens the overview too.
export let pressTimer = 0;
export let pressAt = null;
pager.addEventListener('pointerdown', (e) => {
  if (!e.target.classList.contains('grid') && !e.target.classList.contains('page')) return;
  pressAt = [e.clientX, e.clientY];
  pressTimer = setTimeout(() => { pressAt = null; openOverview(); }, 550);
});
pager.addEventListener('pointermove', (e) => { if (pressAt && Math.hypot(e.clientX - pressAt[0], e.clientY - pressAt[1]) > 12) { clearTimeout(pressTimer); pressAt = null; } });
['pointerup', 'pointercancel'].forEach((ev) => pager.addEventListener(ev, () => { clearTimeout(pressTimer); pressAt = null; }));

// Edge swipe wrap-around: swiping left on the last page wraps to the first page,
// and swiping right on the first page wraps to the last page.
let swipeStartX = 0;
let swipeStartY = 0;
let swipeStartSlot = 0;
let swipeStartTime = 0;
let swipeTracking = false;
let swipeLastX = 0, swipeLastY = 0;

/**
 * Whether a sideways swipe that starts on el turns the page, as the browser decides it from touch-action: the wrap at
 * either end follows the same rule as an ordinary page turn. A button or a card turns the page; the page dots, a
 * slider or anything else that keeps sideways moves for itself does not (#487).
 */
function swipeTurnsPage(el) {
  for (let n = el; n && n !== pager; n = n.parentElement) {
    const ta = getComputedStyle(n).touchAction;
    if (ta !== 'auto' && ta !== 'manipulation' && !/pan-(x|left|right)/.test(ta)) return false;
  }
  return true;
}

/** Whether a sideways move that starts on el belongs to el (a slider, the volume bar, a list, the station carousel), not to the pager. */
function swipeOwnedByTarget(el) {
  return !!el.closest?.('input, textarea, select, [contenteditable], .s-list, .vb, .radio-carousel-track, .ac-dial') || !swipeTurnsPage(el);
}

/**
 * How far a finger must slide sideways before the pager starts to turn the page (#1875). "normal" is the browser's
 * own pan, which starts after a few pixels, so a tap whose finger slips a little can be read as a quick swipe.
 * "short" and "long" hold the pan back until the finger has slid that far sideways; "off" leaves page turns to the
 * dots, the page bar and the volume keys.
 */
export function pageSwipe() {
  const mode = cfg.display?.pageSwipe;
  return mode === 'off' || mode === 'short' || mode === 'long' ? mode : 'normal';
}
/** The sideways travel (CSS px) the pan is held back for: none for "normal", about 3 mm or a sixth of the page. */
function swipeHoldPx() {
  const mode = pageSwipe();
  return mode === 'short' ? Math.max(24, pageWidth() / 24) : mode === 'long' ? Math.max(64, pageWidth() / 6) : 0;
}
/** The travel a quick swipe needs to wrap at either end: today's 40 px, or further when the pan is held back further. */
function swipeMinPx() { return Math.max(40, swipeHoldPx()); }
function swipeCanTurn() { return pageSwipe() !== 'off'; }
function applyPageSwipe() { document.body.classList.toggle('no-page-swipe', !swipeCanTurn()); }

// The pan held back for "short" and "long": a finger that has not yet slid far enough sideways can't start the
// native scroll, so a tap that slips stays on its page. Mostly up-and-down moves are let go at once, so lists scroll.
let swipeHold = null; // { x, y, at, target, free, moved }
pager.addEventListener('touchstart', (e) => {
  // only where a sideways slide would turn the page: sliders, dials and text fields keep their own moves
  swipeHold = swipeHoldPx() > 0 && e.touches.length === 1 && !swipeOwnedByTarget(e.target)
    ? { x: e.touches[0].clientX, y: e.touches[0].clientY, at: Date.now(), target: e.target, free: false, moved: false } : null;
}, { passive: true });
pager.addEventListener('touchmove', (e) => {
  if (!swipeHold || swipeHold.free) return;
  if (e.touches.length !== 1 || !e.cancelable) { swipeHold.free = true; return; }
  const dx = Math.abs(e.touches[0].clientX - swipeHold.x);
  const dy = Math.abs(e.touches[0].clientY - swipeHold.y);
  if ((dy > 10 && dy > dx) || dx >= swipeHoldPx()) { swipeHold.free = true; return; }
  e.preventDefault();
  swipeHold.moved = true;
}, { passive: false });

// The browser gives up a tap once the finger has moved past its own small slop, even though the held-back pan never
// started, so a slipped tap would do nothing at all. It stays a tap: when no click follows a quick touch that only
// slipped, and the finger lifted still within the hold distance, the panel clicks where the finger came down. A real
// click on the same target that still comes later is dropped, so a tap never counts twice; a click anywhere else, or
// after the next touch has started, is left alone.
let slipTap = null;    // { target }: a slipped tap waiting to see whether the browser clicks by itself
let slipClick = null;  // { at, target }: the panel's click for a slipped tap, until its late twin or the next touch
let touchSeq = 0;      // bumped by every touch start, so a slipped tap can tell that a newer touch began
/** Whether a click on el belongs to the tap that came down on target. */
function sameTap(target, el) {
  if (!(el instanceof Node)) return false;
  return target === el || target.contains(el) || (el !== document.body && el !== document.documentElement && el.contains(target));
}
pager.addEventListener('touchend', (e) => {
  const h = swipeHold;
  swipeHold = null;
  if (!h || h.free || !h.moved || e.touches.length || Date.now() - h.at > 500) return;
  // the last touchmove can come well before the lift: a finger released far from where it came down is no tap
  const end = e.changedTouches?.[0];
  if (end) {
    const dx = Math.abs(end.clientX - h.x), dy = Math.abs(end.clientY - h.y);
    if (dx >= swipeHoldPx() || (dy > 10 && dy > dx)) return;
  }
  const mine = slipTap = { target: h.target, seq: touchSeq };
  setTimeout(() => {
    if (slipTap !== mine) return;   // the browser clicked after all
    slipTap = null;
    if (!h.target.isConnected) return;
    // a touch that started since this one lifted owns its own click: only guard against the late twin if none did
    if (mine.seq === touchSeq) slipClick = { at: Date.now(), target: h.target };
    h.target.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, view: window, clientX: h.x, clientY: h.y }));
  }, 80);
}, { passive: true });
pager.addEventListener('touchcancel', () => { swipeHold = null; }, { passive: true });
window.addEventListener('touchstart', () => { slipClick = null; touchSeq++; }, { capture: true, passive: true });
window.addEventListener('click', (e) => {
  if (!e.isTrusted) return;
  if (slipTap && sameTap(slipTap.target, e.target)) { slipTap = null; return; }
  const c = slipClick;
  if (c && Date.now() - c.at < 400 && sameTap(c.target, e.target)) {
    slipClick = null;
    e.preventDefault(); e.stopImmediatePropagation();
  }
}, true);

pager.addEventListener('touchstart', (e) => {
  swipeTracking = false;
  if (e.touches.length !== 1 || mainCount < 2 || curPage >= mainCount) return;
  // Dragging a slider, the volume bar, a list or the station carousel must never flip (or wrap) the page.
  // The position bar and the volume's cover let a quick swipe through (#881); a held drag on them is caught below.
  if (volDragging || swipeOwnedByTarget(e.target)) return;
  swipeStartX = e.touches[0].clientX;
  swipeStartY = e.touches[0].clientY;
  swipeStartSlot = slotOf(curPage);
  swipeStartTime = Date.now();
  swipeLastX = swipeStartX; swipeLastY = swipeStartY;
  swipeTracking = true;
  cancelPageJump();   // a finger turning the page takes over from a fade/zoom still landing
}, { passive: true });

// the last place the finger was seen, for a swipe whose end comes as a touchcancel (#651)
const heldDrag = () => !!volDragging || !!pager.querySelector('.bar.scrubbing, .m-phone-players.reordering');
pager.addEventListener('touchmove', (e) => {
  if (!swipeTracking || e.touches.length !== 1) return;
  if (heldDrag()) { swipeTracking = false; return; } // a scrub or a volume drag armed under this finger: no wrap
  swipeLastX = e.touches[0].clientX; swipeLastY = e.touches[0].clientY;
}, { passive: true });

/** Wraps to the other end when a quick sideways swipe that began on the first or last page ended at (x, y). */
function finishSwipe(x, y) {
  swipeTracking = false;
  if (mainCount < 2 || heldDrag()) return;
  const dx = x - swipeStartX;
  const dy = y - swipeStartY;
  const dt = Date.now() - swipeStartTime;

  if (swipeCanTurn() && dt < 700 && Math.abs(dx) >= swipeMinPx() && Math.abs(dx) > Math.abs(dy) * 1.3) {
    // at the row's real ends: in a ring the page is never there once the pager has settled, so this is the rare
    // swipe that came before the ring could turn
    const n = mainCount, slot = slotOf(curPage);
    if (dx < 0 && swipeStartSlot === n - 1 && slot === n - 1) wrapTo((curPage + 1) % n, 1);
    else if (dx > 0 && swipeStartSlot === 0 && slot === 0) wrapTo((curPage + n - 1) % n, -1);
  }
}

let wrapping = false;
/**
 * The jump from one end to the other (dir 1: last to first, -1: first to last). A smooth scroll would rewind across
 * every page, so the jump stays instant, and the page slides out and the other one in, in the swipe's direction, so it
 * doesn't look like a cut (#956). No slide with reduced motion.
 */
function wrapTo(i, dir) {
  if (wrapping) return;
  // Settings › Display › Vibrate on page wrap (#2246): off drops only the vibration; the Tap sound still plays as for any tap
  if (cfg.display?.vibratePageWrap === false) tapClick(); else haptic();
  if (scrollBehavior() === 'auto' || typeof pager.animate !== 'function') { goPage(i, true); return; }
  wrapping = true;
  const at = (s) => `translateX(${s * 8}%)`;
  // forwards, so the old page stays out of view until the new one starts to come in
  const out = pager.animate([{ transform: 'none', opacity: 1 }, { transform: at(-dir), opacity: 0 }],
    { duration: 120, easing: 'ease-in', fill: 'forwards' });
  const swap = () => {
    goPage(i, true, true);   // raw: wrapTo's own out/in slide above is the transition here
    const back = pager.animate([{ transform: at(dir), opacity: 0 }, { transform: 'none', opacity: 1 }],
      { duration: 180, easing: 'ease-out' });
    out.cancel();
    whenDone(back, () => { wrapping = false; ringSettle(); });
  };
  whenDone(out, swap);
}

// Runs [then] once [animation] has finished or been cancelled. Older WebViews (Chrome before 84, such as Android 10 on
// MIUI 12, #1151) have Element.animate but no Animation.finished promise; reading .then of it threw, the page change
// stopped half way and the panel stayed blank.
function whenDone(animation, then) {
  let ran = false;
  const once = () => { if (!ran) { ran = true; then(); } };
  if (animation.finished && typeof animation.finished.then === 'function') { animation.finished.then(once, once); return; }
  animation.onfinish = once;
  animation.oncancel = once;
}

pager.addEventListener('touchend', (e) => {
  if (!swipeTracking || !e.changedTouches || e.changedTouches.length !== 1) { swipeTracking = false; return; }
  finishSwipe(e.changedTouches[0].clientX, e.changedTouches[0].clientY);
}, { passive: true });

// Some WebViews (a Galaxy M52 on Android 13, #651) hand a swipe at the first or last page to their own overscroll and
// end it with a touchcancel instead of a touchend: the swipe is judged by where the finger was last seen.
// A touch that began at the screen's very edge is left alone: Android's back gesture ends with a touchcancel too.
pager.addEventListener('touchcancel', (e) => {
  if (!swipeTracking) return;
  if (swipeStartX < 24 || swipeStartX > window.innerWidth - 24) { swipeTracking = false; return; }
  // the cancelled touch's own last position when the event has it, else the last move seen
  const t = e.changedTouches?.length === 1 ? e.changedTouches[0] : null;
  if (t && Number.isFinite(t.clientX) && Number.isFinite(t.clientY)) finishSwipe(t.clientX, t.clientY);
  else finishSwipe(swipeLastX, swipeLastY);
}, { passive: true });

const WAKE_MS = 30_000;
// Cap a contact without any move or release so a missed WebView up/cancel cannot hold the screen awake indefinitely.
const TOUCH_STALE_MS = 120_000;
const activePointers = new Map();
const ignoredPointers = new Set();
const activeTouchMap = new Map();
const ignoredTouches = new Set();
// The night flashlight's icon and layer count here too: their taps must not wake the night screen or count as use.
const UNTRACKED = '#navCard, #navChip, #nTorch, #torch';
const isNavControl = (e) => !!e.target?.closest?.(UNTRACKED);
function clearActiveInput() {
  activePointers.clear();
  ignoredPointers.clear();
  activeTouchMap.clear();
  ignoredTouches.clear();
}
function clearMousePointers() {
  for (const [id, p] of activePointers) if (p.mouse) activePointers.delete(id);
}
function isTouching(now = Date.now()) {
  for (const [id, p] of activePointers) if (now - p.at >= TOUCH_STALE_MS) activePointers.delete(id);
  for (const [id, at] of activeTouchMap) if (now - at >= TOUCH_STALE_MS) activeTouchMap.delete(id);
  return activePointers.size > 0 || activeTouchMap.size > 0;
}
// In AOD a touch must not lift the night screen: only an alert's wake does (it sets wakeUntil itself).
const extendWake = (now = Date.now()) => { if (aodOn && nightOn) return; wakeUntil = Math.max(wakeUntil, now + WAKE_MS); };

function wakeFromNight(now = Date.now()) {
  if (aodOn && nightOn) { showAodExit(); return; }
  extendWake(now);
  if (darkRoom) {
    darkRoom = false;
    darkSince = lux !== null && lux < 3 ? now : 0;
  }
  setNight(false);
}

function recordInteraction(now = Date.now()) {
  lastTouch = lastUserTouch = now;
  if (nightOn) wakeFromNight(now);
  else extendWake(now);
}

/** Called by the Android shell (volume keys) and by arrow keys in a desktop browser. */
const turnPage = (k) => {
  const wasNight = nightOn;
  recordInteraction();
  if (wasNight) return;
  if (!$('overview').hidden) closeOverview();
  if (curPage >= mainCount) { if (k === 'next' || k === 'prev') leaveSubPage(); }
  else {
    const base = navBase() < mainCount ? navBase() : curPage;
    if (k === 'next') goPage(base + 1 >= mainCount ? 0 : base + 1, true);
    else if (k === 'prev') goPage(base - 1 < 0 ? mainCount - 1 : base - 1, true);
  }
};
// A volume key, from the app: it already follows the screen's rotation (#1319). A screen that never turns and has its
// keys on the other side swaps them in the settings (#2521); the arrow keys and the mouse wheel are not swapped.
window.onAndroidKey = (k) => turnPage(cfg.display?.volumeKeysSwap !== true ? k : k === 'next' ? 'prev' : k === 'prev' ? 'next' : k);
// A TV remote or keyboard has no tap in AOD (#1321): an arrow, Enter (a remote's centre button) or Space shows the way
// out and focuses it, so a second Enter ends AOD; Escape, Backspace or Back show it too and end AOD once it is showing.
function aodKey(back) {
  if (back && !$('nAodExit').hidden) { setAod(false); return; }
  recordInteraction(); // in AOD it shows the way out instead of the page
  $('nAodExit').focus();
}
const AOD_KEYS = ['Enter', ' ', 'Escape', 'Backspace', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'];
document.addEventListener('keydown', (e) => {
  // a permission prompt over AOD keeps its own keys: Enter on Deny must answer it, not move to the way out of AOD
  if (aodOn && nightOn && $('approval').hidden && !e.altKey && !e.ctrlKey && !e.metaKey && AOD_KEYS.includes(e.key)) {
    if (e.target === $('nAodExit') && (e.key === 'Enter' || e.key === ' ')) return; // the button's own click ends AOD
    e.preventDefault();
    aodKey(e.key === 'Escape' || e.key === 'Backspace');
    return;
  }
  if (e.key === 'Escape') {
    const noteEdit = document.querySelector('.note-edit');
    if (noteEdit) { e.preventDefault(); (noteEdit.close || noteEdit.remove).call(noteEdit); return; } // its own close: the editor's listeners go too
    // the finished card covers what is below it, also when it does not have the focus (a permission prompt, the night
    // screen and the note editor are over it). The CPU and session details listen on the document too, added later:
    // this Escape is not theirs.
    if (closeTopFinishCard()) { e.preventDefault(); e.stopImmediatePropagation(); return; }
    if (closeSessionDetails()) { e.preventDefault(); return; }
    if (closeCameraView()) { e.preventDefault(); return; }
    if (sheet) { e.preventDefault(); closeSheet(); return; }
    if (cardEditActive()) { e.preventDefault(); exitCardEdit(); return; }
    $('overview').hidden ? openOverview() : closeOverview();
    return;
  }
  if (e.altKey || e.ctrlKey || e.metaKey) return;
  if (e.target?.closest?.('input, textarea, select, [contenteditable=""], [contenteditable="true"]') || document.querySelector('.note-edit')) return;
  if (e.key === 'ArrowRight') turnPage('next');
  else if (e.key === 'ArrowLeft') turnPage('prev');
  else if (e.key === 'o') ($('overview').hidden ? openOverview() : closeOverview());
});
// Mouse wheel over the panel turns one page, like the arrow keys (#966): one page per gesture, with ~300 ms of
// quiet before the next step. Never over a widget that scrolls or uses the wheel itself (even at the end of its
// scroll), never while editing or while an overlay (overview, a sheet, a prompt, details, an enlarged camera,
// the night screen) is up.
let wheelQuietUntil = 0, wheelTurned = false;
const wheelOverScrollable = (el) => {
  if (el.closest?.('.radio-carousel-track')) return true;   // the one widget with its own wheel handler today
  for (let n = el; n && n !== document.body; n = n.parentElement) {
    const cs = getComputedStyle(n);
    if ((cs.overflowY === 'auto' || cs.overflowY === 'scroll') && n.scrollHeight > n.clientHeight + 1) return true;
    if ((cs.overflowX === 'auto' || cs.overflowX === 'scroll') && n.scrollWidth > n.clientWidth + 1) return true;
    if (n.classList?.contains('w') || n.classList?.contains('page')) break;   // the pager itself scrolls sideways into place
  }
  return false;
};
document.addEventListener('wheel', (e) => {
  if (e.altKey || e.ctrlKey || e.metaKey || (e.deltaY === 0 && e.deltaX === 0)) return;
  const d = Math.abs(e.deltaY) >= Math.abs(e.deltaX) ? e.deltaY : e.deltaX;
  if (Math.abs(d) < 4) return;   // a tiny delta (a stray notch, a diagonal brush) never turns the page
  const now = performance.now();
  if (wheelTurned && now < wheelQuietUntil) { wheelQuietUntil = now + 300; return; }
  wheelTurned = false;
  wheelQuietUntil = now + 300;
  const editing = (el) => el?.closest?.('input, textarea, select, [contenteditable=""], [contenteditable="true"]');
  if (editing(e.target) || editing(document.activeElement)) return;   // over a field, or focused anywhere (e.g. a dictation draft)
  if (document.querySelector('.note-edit, .session-backdrop, .cam-big')) return;
  if (PREVIEW || (aodOn && nightOn)) return;
  if (sheet || !$('overview').hidden || !$('approval').hidden) return;
  if (wheelOverScrollable(e.target)) return;
  turnPage(d > 0 ? 'next' : 'prev');
  wheelTurned = true;
}, { passive: true });
window.onAndroidBack = () => {
  if (!$('approval').hidden) return; // answer it (or let it time out); Back must not dismiss a permission prompt
  if (closeDiscordMore()) return;
  if (closeTopFinishCard()) return; // the finished card first, unless the night screen or the note editor is over it
  if (cardEditActive()) { exitCardEdit(); return; }
  if (aodOn && nightOn) { aodKey(true); return; }
  const noteEdit = document.querySelector('.note-edit');
  if (noteEdit) { (noteEdit.close || noteEdit.remove).call(noteEdit); return; }
  if (closeSessionDetails()) return;
  if (closeCameraView()) return;
  if (!$('overview').hidden) closeOverview();
  else if (sheet) closeSheet();
  else if (curPage >= mainCount) leaveSubPage();
  else if (curPage !== homeIndex()) goPage(homeIndex(), true);
  else openOverview();
};
window.addEventListener('resize', () => {
  // the browser runs the resize steps before the fullscreen steps, so this can come before fullscreenchange
  rememberFullscreenWebFrame();
  if (document.fullscreenElement?.matches('iframe.html-frame') && fullscreenWebFrames.has(document.fullscreenElement)) {
    fullscreenLayoutPending = true;
    return;
  }
  layoutResizedPanel();
});

let lastMoveTouch = 0;
function noteMove() {
  if (nightOn || dimmed) return;
  const now = Date.now();
  if (Math.abs(now - lastMoveTouch) < 1000) return;
  lastMoveTouch = now;
  recordInteraction(now);
}
function onTouchBegin(e) {
  if (navQueue.length) { navQueue = navQueue.filter((r) => r.kind !== 'home'); pump(); }
  recordInteraction();
}
window.addEventListener('pointerdown', (e) => {
  if (dimmed) wakeFromDim();
  const id = e.pointerId ?? 0;
  if (isNavControl(e)) { ignoredPointers.add(id); return; }
  ignoredPointers.delete(id);
  activePointers.set(id, { at: Date.now(), mouse: e.pointerType === 'mouse' });
  onTouchBegin(e);
}, { passive: true, capture: true });
window.addEventListener('touchstart', (e) => {
  ringFingers = e.touches?.length || 0; // the ring waits for every finger, on the pager or on the dots
  if (dimmed) wakeFromDim();
  const list = e.changedTouches?.length ? e.changedTouches : e.touches;
  const nav = isNavControl(e);
  const now = Date.now();
  let nonNav = false;
  for (let i = 0; list && i < list.length; i++) {
    const t = list[i];
    const id = t.identifier ?? i;
    if (nav || t.target?.closest?.(UNTRACKED)) {
      ignoredTouches.add(id);
      activeTouchMap.delete(id);
    } else {
      ignoredTouches.delete(id);
      activeTouchMap.set(id, now);
      nonNav = true;
    }
  }
  if (!nonNav) return;
  onTouchBegin(e);
}, { passive: true, capture: true });
window.addEventListener('pointermove', (e) => {
  if (e.pointerType === 'mouse' && e.buttons === 0) { clearMousePointers(); return; }
  if (e.buttons === 0 && e.pointerType !== 'touch' && e.pointerType !== 'pen') return;
  const id = e.pointerId ?? 0;
  if (ignoredPointers.has(id) || isNavControl(e)) return;
  if (activePointers.has(id)) activePointers.set(id, { at: Date.now(), mouse: e.pointerType === 'mouse' });
  noteMove();
}, { passive: true, capture: true });
document.documentElement.addEventListener('pointerleave', clearMousePointers, { passive: true });
window.addEventListener('touchmove', (e) => {
  const list = e.changedTouches?.length ? e.changedTouches : e.touches;
  const nav = isNavControl(e);
  const now = Date.now();
  let movedNonNav = false;
  for (let i = 0; list && i < list.length; i++) {
    const id = list[i].identifier ?? i;
    if (ignoredTouches.has(id)) continue;
    if (activeTouchMap.has(id) || !nav) {
      activeTouchMap.set(id, now);
      movedNonNav = true;
    }
  }
  if (movedNonNav) noteMove();
}, { passive: true, capture: true });
['pointerup', 'pointercancel'].forEach((ev) => window.addEventListener(ev, (e) => {
  const id = e.pointerId ?? 0;
  const ignored = ignoredPointers.delete(id);
  const tracked = activePointers.delete(id);
  if (ignored || isNavControl(e) || !tracked) return;
  if (!nightOn) recordInteraction();
}, { passive: true, capture: true }));
['touchend', 'touchcancel'].forEach((ev) => window.addEventListener(ev, (e) => {
  ringFingers = e.touches?.length || 0;
  ringSettle();
  const ended = e.changedTouches?.length ? e.changedTouches : null;
  let releasedNonNav = false;
  if (ended) {
    for (let i = 0; i < ended.length; i++) {
      const id = ended[i].identifier ?? i;
      const ignored = ignoredTouches.delete(id);
      const tracked = activeTouchMap.delete(id);
      if (!ignored && tracked && !isNavControl(e)) releasedNonNav = true;
    }
  } else if ((e.touches?.length ?? 0) === 0) {
    releasedNonNav = activeTouchMap.size > 0 && !isNavControl(e);
    activeTouchMap.clear();
    ignoredTouches.clear();
  }
  if (e.touches && e.touches.length === 0) { activeTouchMap.clear(); ignoredTouches.clear(); }
  if (releasedNonNav && !nightOn) recordInteraction();
}, { passive: true, capture: true }));
window.addEventListener('blur', clearActiveInput);

// ---------------------------------------------------------------- clock tick & night mode
export function parseHM(s) { const [hh, mm] = (s || '0:0').split(':').map(Number); return hh * 60 + (mm || 0); }
// the night schedule is the user's once some settings are known: before the first config arrives on a phone that has
// never had one, the default schedule must not black out the panel and take its first touches
let nightKnown = PREVIEW || !!store.get('cfg', null);
export function isNight(now) {
  const n = cfg.night || {};
  if (!n.enabled || !nightKnown) return false;
  const t = now.getHours() * 60 + now.getMinutes();
  const a = parseHM(n.start), b = parseHM(n.end);
  return a <= b ? t >= a && t < b : t >= a || t < b;
}

export function setNight(on) {
  if (on === nightOn) return;
  nightOn = on;
  document.body.classList.toggle('night', on);
  refreshBatteryReminder?.();
  if (!on) setTorch(false); // the flashlight belongs to the night screen and never outlasts it
  applyBrightness(true);
  if (on) { invalidateMediaFlight(); stopNotifyVoice(); closeFolder(); }
  else watchMedia(true);
  watchOtherPcs(); // the other computers are not asked while the night screen is up
}

/** Turns AOD on (the night screen now, until turned off) or off (back to the page, like a tap on the night screen). */
export function setAod(on) {
  aodOn = !PREVIEW && on;
  store.set('aod', aodOn);
  document.body.classList.toggle('aod', aodOn);
  clearTimeout(aodExitTimer);
  $('nAodExit').hidden = true;
  if (aodOn) {
    closeOverview();
    wakeUntil = 0;
    setNight(true);
    renderAodWeather();
    loadWeather();
  } else if (nightOn) wakeFromNight();
  renderAodBtn();
}

/** A timer or Pomodoro going off under AOD lights the screen for a minute, like a permission prompt; then AOD comes back.
 *  One that goes off while the screen is already lit gets its full minute too, and a longer wake is never cut short. */
export function alarmWake() {
  if (!aodOn) return;
  wakeUntil = Math.max(wakeUntil, Date.now() + 60_000);
  setNight(false);
}

// A tap in AOD shows the way out for a few seconds instead of waking the page, so a hand on the desk can't end it.
function showAodExit() {
  const b = $('nAodExit');
  b.hidden = false;
  clearTimeout(aodExitTimer);
  aodExitTimer = setTimeout(() => { b.hidden = true; }, 5000);
}

// AOD's weather line needs a place: without one it is neither shown nor asked for (PRIVACY.md).
function aodWeatherWanted() {
  const w = cfg.weather;
  return aodOn && !!w?.city && Number.isFinite(w.lat) && Number.isFinite(w.lon);
}

// The weather line under the night clock, only in AOD and only with a place set; no forecast, no line (never an error).
function renderAodWeather() {
  const l = aodWeatherWanted() ? wxLines() : null;
  const el = $('nWx');
  el.hidden = !l;
  if (l) el.replaceChildren(h('span', 'nwx-icon', emo(l.icon)), h('span', 'nwx-temp', l.temp), h('span', 'nwx-desc', l.desc));
}

/**
 * Graphics: Automatic / Hardware / Safe, kept by the app on this phone (not in the agent's settings: it is about this phone's
 * GPU driver). The button shows the state; a tap opens the three choices, so that nobody has to pass through Hardware (which
 * switches the self-healing off) to reach Safe.
 */
function renderGraphicsBtn(keepMenu = false) {
  const b = $('ovGfx'), menu = $('ovGfxMenu');
  if (!b || !menu) return;
  const g = PREVIEW ? null : readGraphics();
  b.hidden = !g;
  if (!keepMenu || !g) menu.hidden = true;
  if (!g) return;
  applyGraphics(g);
  const label = g.mode === 'safe' ? t('panel.graphicsSafe') : g.mode === 'hardware' ? t('panel.graphicsHardware')
    : g.safe ? t('panel.graphicsAutoSafe') : t('panel.graphicsAuto');
  b.classList.toggle('on', g.safe === true);
  b.title = t('panel.graphicsHint');
  b.setAttribute('aria-expanded', String(!menu.hidden));
  b.replaceChildren(icon('image', 'm'), `${t('panel.graphics')}: ${label}`);
  menu.replaceChildren(...[['auto', 'panel.graphicsAuto'], ['hardware', 'panel.graphicsHardware'], ['safe', 'panel.graphicsSafe']].map(([mode, key]) => {
    const c = h('button', 'ov-pc' + (g.mode === mode ? ' on' : ''), t(key));
    c.dataset.mode = mode;
    c.title = t('panel.graphicsHint');
    c.addEventListener('click', (e) => { e.stopPropagation(); haptic(); chooseGraphics(mode); });
    return c;
  }));
}

function chooseGraphics(mode) {
  try { applyGraphics(JSON.parse(bridge.setGraphics(mode) || 'null')); } catch (_) {}
  renderGraphicsBtn(true);
}

function renderAodBtn() {
  const b = $('ovAod');
  if (!b) return;
  b.hidden = PREVIEW;
  b.classList.toggle('on', aodOn);
  b.title = t('panel.aodHint');
  b.replaceChildren(icon('moon', 'm'), t('panel.aod'));
}

// ---------------------------------------------------------------- night flashlight (#369)
// Settings › Night mode › Flashlight puts an icon under the night clock. "flash" lights the camera flash through the
// shell (no camera permission), or the white screen when the phone has none; "screen" is white at full brightness.
// It always turns itself off: after the chosen minutes, on any tap, when the night screen ends and when the panel
// leaves the screen.
export let torchOn = null; // null, 'flash' or 'screen'
let torchTimer = 0;
const torchMode = () => (['flash', 'screen'].includes(cfg.night?.torch) ? cfg.night.torch : 'off');

export function setTorch(on) {
  if (!!on === !!torchOn) return;
  clearTimeout(torchTimer);
  if (on) {
    let mode = torchMode();
    if (mode === 'off' || !nightOn) return;
    if (mode === 'flash') {
      let lit = false;
      try { lit = !!bridge?.setTorch?.(true); } catch (_) {}
      if (!lit) mode = 'screen';
    }
    torchOn = mode;
    const min = [1, 5, 15].includes(+cfg.night?.torchMin) ? +cfg.night.torchMin : 5;
    torchTimer = setTimeout(() => setTorch(false), min * 60_000);
  } else {
    if (torchOn === 'flash') try { bridge?.setTorch?.(false); } catch (_) {}
    torchOn = null;
  }
  const layer = $('torch');
  if (layer) {
    // keyboard users land on the way out while it is on, and back on the icon afterwards
    const hadFocus = document.activeElement === layer;
    layer.hidden = !torchOn;
    if (torchOn) layer.focus();
    else if (hadFocus && nightOn) $('nTorch')?.focus();
  }
  document.body.classList.toggle('torch-screen', torchOn === 'screen');
  applyBrightness(true);
}

/** The night screen's text colour from Settings › Night mode (#2010): warm (the default), white or the accent. */
function applyNightText() {
  const c = cfg.night && cfg.night.textColor;
  document.body.classList.toggle('night-text-white', c === 'white');
  document.body.classList.toggle('night-text-accent', c === 'accent');
}
function renderTorch() {
  const off = PREVIEW || torchMode() === 'off';
  if ($('nTorch')) $('nTorch').hidden = off;
  if (off) setTorch(false);
}
$('nTorch')?.addEventListener('click', () => setTorch(true));
$('torch')?.addEventListener('click', () => setTorch(false));
document.addEventListener('visibilitychange', () => { if (document.hidden) { setTorch(false); closeFolder(); } }); // standby, or another app
let unreachableSince = 0;

function reconcileUnreachableNight(now = wallNow()) {
  const enabled = !PREVIEW && cfg.display?.nightWhenUnreachable === true;
  if (!enabled) unreachableSince = 0;
  else if (online === false && unreachableSince === 0) unreachableSince = Date.now();
  const delayMin = Math.max(1, Math.min(30, +cfg.display?.unreachableNightDelayMin || 5));
  const unreachable = enabled && unreachableSince > 0
    && Date.now() - unreachableSince >= delayMin * 60_000;
  const dark = darkRoom && cfg.display?.nightWhenDark === true;
  // a running rule can hold the night screen up (its "night" action): the agent's active list carries ids only, so match them against cfg.rules
  const ruleNight = (D.state?.rules || []).some((id) => (cfg.rules || []).some((r) => r.id === id && r.then === 'night'));
  setNight(aodOn ? Date.now() > wakeUntil
    : (isNight(now) || dark || unreachable || ruleNight) && Date.now() > wakeUntil && !isTouching());
}
/**
 * Before widgets are built: a timer that ran out while the panel was closed rings during the build, so the night
 * screen must already be on if the schedule says so (nightOn is null at start, and new settings may move the night).
 * Only ever turns night on; tick() keeps the state up to date as before, so the day is unchanged.
 */
function nightBeforeBuild() { if ((aodOn || isNight(wallNow())) && Date.now() > wakeUntil) setNight(true); }

// ---------------------------------------------------------------- phone sensors
// Room light (lux) and proximity come from the Android shell. Brightness can follow the room, the night screen can
// come on when the room goes dark, and a hand near the phone wakes the night screen.
export let lux = null;
export let darkSince = 0;
export let darkRoom = false;
export let lastBrightness = null;

/** 1 lux → 5 %, 10 → 37 %, 100 → 68 %, 1000+ lux → 100 % (perceived brightness is roughly logarithmic). */
export const luxToBrightness = (l) => Math.max(0.05, Math.min(1, 0.05 + (0.95 * Math.log10(l + 1)) / 3));

export function applyBrightness(force = false) {
  if (!bridge) return;
  let v = -1; // the phone's own setting
  if (torchOn === 'screen') v = 1;
  else if (nightOn) v = cfg.night?.brightness ?? 0.02;
  else if (cfg.display?.autoBrightness && lux != null) v = luxToBrightness(lux);
  if (!force && lastBrightness != null && v >= 0 && lastBrightness >= 0 && Math.abs(v - lastBrightness) < 0.04) return;
  lastBrightness = v;
  try { bridge.setBrightness(v); } catch (_) {}
}

window.onAndroidSensor = (kind, value) => {
  if (kind === 'light') {
    lux = +value;
    // dark room: below 3 lux for 30 s; light again above 15 lux
    if (lux < 3) { darkSince = darkSince || Date.now(); } else darkSince = 0;
    // the flashlight's own light is not the room's: it must not end the dark room's night screen it lights
    if (darkRoom && lux > 15 && !torchOn) darkRoom = false;
    applyBrightness();
  } else if (kind === 'proximity' && value === true && cfg.display?.proximityWake !== false && (nightOn || dimmed)) {
    undim();
    if (!nightOn) return;
    wakeFromNight();
  }
};

// ---------------------------------------------------------------- collapsed cards (older WebViews)
// Chromium 119 in an Android 7 tablet's WebView can lose the layout of a card's content when a tap re-renders it (the
// first tap on a Discord or OBS card after the panel loads): everything inside then measures 0 x 0 and the card is
// drawn empty while its buttons still answer taps. Reading offsetHeight does not bring it back; hiding the card for one
// synchronous layout does. So the tapped card is measured before the tap and, for a few seconds after it, again after
// each change to its content (a reply can take a round trip); a card that had something drawn and now has nothing gets
// that fresh layout. Only cards that collapse after a tap are touched, so other browsers never see it.
// A child with display: contents has no box of its own (the timer cards' .timer-layout below 3:2): look at its children.
const drawn = (el) => {
  for (const child of el.children) {
    const r = child.getBoundingClientRect();
    if (r.width || r.height) return true;
    if (!child.getClientRects().length && getComputedStyle(child).display === 'contents' && drawn(child)) return true;
  }
  return false;
};
let collapseWatch = null;
const stopCollapseWatch = () => {
  if (!collapseWatch) return;
  collapseWatch.observer.disconnect();
  clearTimeout(collapseWatch.timer);
  cancelAnimationFrame(collapseWatch.frame);
  collapseWatch = null;
};
document.addEventListener('pointerdown', (e) => {
  stopCollapseWatch();
  const cards = [];
  for (let card = e.target instanceof Element ? e.target.closest('.w') : null; card; card = card.parentElement?.closest('.w')) {
    if (drawn(card)) cards.push(card);
  }
  if (!cards.length) return;
  const check = () => {
    if (!collapseWatch) return;
    collapseWatch.frame = 0;
    for (const card of cards) {
      if (!card.isConnected || !card.children.length || drawn(card)) continue;
      const display = card.style.display;
      card.style.display = 'none';
      void card.offsetHeight;
      card.style.display = display;
    }
  };
  const observer = new MutationObserver(() => {
    if (collapseWatch && !collapseWatch.frame) collapseWatch.frame = requestAnimationFrame(check);
  });
  for (const card of cards) observer.observe(card, { childList: true, subtree: true });
  collapseWatch = { observer, frame: 0, timer: setTimeout(stopCollapseWatch, 5000) };
}, { capture: true, passive: true });

// ---------------------------------------------------------------- OLED burn-in protection
// Pixel shift (display.pixelShift): every 2 minutes the panel steps along a small loop, so
// edges and text don't sit on the same pixels all day; the night clock, the most static thing on screen, drifts further.
// Idle dim (display.idleDimMin): after that many minutes without a touch, page switch, notification or prompt, a dark
// layer covers the panel. Like waking the night screen, the touch that brightens it does nothing else.
const SHIFT = [[0, 0], [1, 0], [2, 1], [1, 2], [0, 2], [-1, 1], [-2, 0], [-1, -1], [0, -2], [1, -1]];
const NIGHT_SHIFT = [[0, 0], [4, -3], [-4, 3], [3, 4], [-4, -2], [2, -4], [-2, 2], [4, 1], [-3, -4], [1, 3]]; // vmin
const SHIFT_MS = 120_000;
let shiftStep = -1;
let shiftDistance = 2;
let lastWake = Date.now();
export let dimmed = false;

/** Something happened that the user should see: brighten a dimmed panel and restart its idle time. */
export function undim() {
  lastWake = Date.now();
  if (!dimmed) return;
  dimmed = false;
  document.body.classList.remove('dimmed');
  refreshBatteryReminder?.();
}

// The dark layer keeps catching this touch until the finger lifts, so the widget under it is not pressed.
function wakeFromDim() {
  const body = document.body.classList;
  body.add('waking');
  undim();
  const done = () => {
    clearTimeout(fallback);
    ['pointerup', 'pointercancel'].forEach((t) => document.removeEventListener(t, done, true));
    setTimeout(() => body.remove('waking'), 300);
  };
  const fallback = setTimeout(done, 3000);
  ['pointerup', 'pointercancel'].forEach((t) => document.addEventListener(t, done, true));
}

// LCD image retention (display.lcdRetention, #642): an LCD keeps a faint picture of edges that stay for hours, and a few
// pixels don't move a card's edge far enough. The open page swaps its places left to right every ten minutes, counted
// from the moment it was opened, and never within half a minute of a touch: nothing moves away from under a finger.
const MIRROR_MS = 600_000;
let mirroredPage = -1; // the page whose places are swapped now
let mirrorOpen = null, mirrorSince = 0;
function applyMirror(on) {
  const now = Date.now(), open = pages[curPage]?.id;
  if (open !== mirrorOpen) { mirrorOpen = open; mirrorSince = now; }
  const want = on && Math.floor((now - mirrorSince) / MIRROR_MS) % 2 === 1 ? curPage : -1;
  if (want === mirroredPage) return;
  // the page in sight waits for the finger; one that was left, or the option switched off, goes back at once
  if (on && (want === curPage || mirroredPage === curPage) && now - lastTouch < 30_000) return;
  const was = mirroredPage;
  mirroredPage = want;
  for (const pi of new Set([was, want])) if (pi >= 0) reflowPage(pi);
}

export function applyBurnIn() {
  const d = cfg.display || {};
  const lcd = d.lcdRetention === true && !PREVIEW;
  // the saved places while cards are being moved; after that the touch on Done holds the swap back like any other
  applyMirror(lcd && !document.body.classList.contains('card-edit'));
  const shift = (d.pixelShift === true || d.lcdRetention === true) && !PREVIEW;
  const distance = d.pixelShiftDistance === 4 || d.pixelShiftDistance === 8 ? d.pixelShiftDistance : 2;
  document.body.classList.toggle('shifted', shift);
  document.body.classList.toggle('shifted-grid', shift && distance > 2);
  // with the LCD option the shift waits for the finger as well
  const held = lcd && shiftStep >= 0 && Date.now() - lastTouch < 30_000;
  const step = !shift ? -1 : held ? shiftStep : Math.floor(Date.now() / SHIFT_MS) % SHIFT.length;
  if (step !== shiftStep || distance !== shiftDistance) {
    shiftStep = step;
    shiftDistance = distance;
    const [x, y] = step < 0 ? [0, 0] : SHIFT[step];
    const [nx, ny] = step < 0 ? [0, 0] : NIGHT_SHIFT[step];
    const root = document.documentElement.style;
    root.setProperty('--shift-distance', `${distance}px`);
    root.setProperty('--shift-x', `${x * distance / 2}px`);
    root.setProperty('--shift-y', `${y * distance / 2}px`);
    // At 2 px the body still supplies the clock's panel offset. Add it here for the larger grid-only shifts.
    root.setProperty('--night-x', distance === 2 ? `${nx}vmin` : `calc(${nx}vmin + ${x}px)`);
    root.setProperty('--night-y', distance === 2 ? `${ny}vmin` : `calc(${ny}vmin + ${y}px)`);
  }
  const after = Math.max(0, Math.floor(+d.idleDimMin || 0)) * 60_000;
  const dim = after > 0 && !PREVIEW && !nightOn && $('approval').hidden
    && Date.now() - Math.max(lastTouch, lastNav, lastWake) > after;
  if (dim !== dimmed) {
    dimmed = dim;
    document.body.classList.toggle('dimmed', dim);
    refreshBatteryReminder?.();
  }
}

document.addEventListener('visibilitychange', () => { if (!document.hidden) undim(); }); // woken on plug-in, back from another app

const fireworks = newYearFireworks({ store, canShow: () => !PREVIEW && cfg.display?.newYearShow !== false && !nightOn && !eInk
  && !reducedMotion.matches && !idle() });

export function tick() {
  if (lastHour12 !== null && hour12() !== lastHour12) { buildLayout(); renderRulesBtn(); }
  const now = wallNow();
  showNightClock(now);
  $('nDate').textContent = now.toLocaleDateString(LOCALE, { weekday: 'long', day: 'numeric', month: 'long' });
  if (aodOn && nightOn) renderAodWeather();
  const nowMs = Date.now();
  const touching = isTouching(nowMs);
  if (touching) { lastTouch = lastUserTouch = nowMs; extendWake(nowMs); }
  if (darkSince && !touching && nowMs - Math.max(darkSince, lastUserTouch) > 30_000) darkRoom = true;
  reconcileUnreachableNight(now);
  renderTorch();
  if (!PREVIEW && idleDue() && !navQueue.some((r) => r.kind === 'home')) {
    if (curPage === homeIndex()) { closeSheet(); closeOverview(); lastNav = Date.now(); } // only a sheet to close
    // rotation keeps its own page; lastNav stays, so the burn-in dim still measures from the last real change
    else if (rotationArmed()) { closeSheet(); closeOverview(); }
    else { navQueue.push({ kind: 'home', at: Date.now(), priority: -1 }); pump(); }
  }
  applyBurnIn();
  fireworks(now);
  document.body.classList.toggle('controls-top', cfg.display?.controlsTop === true && !controlsSide());
  applyPageBar();
  if (!nightOn) { emit('tick'); updatePhotoBg(); }
  // AOD can stay up for hours: a timer or Pomodoro set before it must still go off (alarmWake lights the screen)
  else if (aodOn) emit('tick', true);
  setTimeout(tick, 1000 - (Date.now() % 1000) + 5);
}

// ---------------------------------------------------------------- data from the agent
// The wallpaper (Settings › Display): one picture behind every page, darkened and optionally blurred so the widgets
// stay readable. Its revision is in the URL, so an unchanged picture comes from the cache and a new one is fetched.
let wallpaperRev = null;   // the revision drawn
let wallpaperWant = null;  // the revision being loaded
let wallpaperRetry = 0, wallpaperWait = 0;

// The picture is loaded first and drawn only once it arrived. A load that fails (the phone started before its Wi-Fi
// reached the computer) is tried again, later each time, instead of leaving the panel black until the picture
// changes: the config the panel starts from is the same one, so nothing else would ask again (#1266).
function loadWallpaper(rev) {
  if (rev !== wallpaperWant) wallpaperWait = 0; // another picture starts from the shortest wait; a retry keeps its own
  wallpaperWant = rev;
  clearTimeout(wallpaperRetry);
  const url = `${API}/wallpaper?v=${encodeURIComponent(String(rev))}`;
  const img = new Image();
  img.onload = () => {
    if (wallpaperWant !== rev) return;
    wallpaperWant = null;
    wallpaperWait = 0;
    const el = document.getElementById('wallpaper');
    if (!el) return;
    el.style.backgroundImage = `url("${url}")`;
    wallpaperRev = rev;
  };
  img.onerror = () => {
    if (wallpaperWant !== rev) return;
    wallpaperWait = Math.min(300_000, wallpaperWait ? wallpaperWait * 2 : 5_000);
    wallpaperRetry = setTimeout(() => { if (wallpaperWant === rev) loadWallpaper(rev); }, wallpaperWait);
  };
  img.src = url;
}
function applyWallpaper(w = {}) {
  const rev = cfg.wallpaperRev ?? null;
  let el = document.getElementById('wallpaper');
  document.body.classList.toggle('has-wallpaper', rev != null);
  if (rev == null) { el?.remove(); wallpaperRev = wallpaperWant = null; clearTimeout(wallpaperRetry); wallpaperWait = 0; return; }
  if (!el) {
    el = document.createElement('div');
    el.id = 'wallpaper';
    el.setAttribute('aria-hidden', 'true');
    // after the album art tint (#1802), so the wallpaper stays on top of it whichever came first
    const tint = document.querySelector('body > .album-tint');
    if (tint) tint.after(el); else document.body.prepend(el);
  }
  const num = (v, def, max) => (Number.isFinite(+v) && v !== null && v !== '' ? Math.min(max, Math.max(0, +v)) : def);
  el.style.setProperty('--wp-dim', String(num(w.dim, 45, 90) / 100));
  el.style.setProperty('--wp-blur', `${num(w.blur, 0, 20)}px`);
  const crop = pictureCrop(w);
  el.style.setProperty('--wp-crop', `${crop.x}% ${crop.y}%`);
  el.style.setProperty('--wp-zoom', String(crop.zoom));
  if (rev === wallpaperRev) {
    // back to the picture on screen while another was loading: that load is no longer wanted
    if (wallpaperWant != null) { wallpaperWant = null; clearTimeout(wallpaperRetry); wallpaperWait = 0; }
  } else if (rev !== wallpaperWant) loadWallpaper(rev);
}

// The custom font (Appearance › Font): one uploaded font file, for the widgets whose appearance font is Custom
// (appearance.js names it "PB Custom"). It is fetched here, with the panel header a stylesheet's own request could not
// carry, and registered once it has loaded; until then, and without one, those widgets keep the original font. A load
// that fails is tried again, later each time, like the wallpaper's. With weights chosen for a variable font
// (appearance.js customFontFaces) the family is several faces of the one file, each drawing a band of weights at its
// own value of the weight axis; they share the file through one blob: address.
let customFontKey = null;   // the font and weights in use
let customFontWant = null;  // the font and weights being loaded
let customFontLoaded = [], customFontUrl = null;
let customFontBytes = null; // the file in use, { rev, bytes }: new weights need no new download
let customFontRetry = 0, customFontWait = 0;

function dropCustomFont() {
  for (const face of customFontLoaded) document.fonts.delete(face);
  if (customFontUrl) URL.revokeObjectURL(customFontUrl);
  customFontLoaded = []; customFontUrl = customFontKey = customFontBytes = null;
  document.documentElement.removeAttribute('data-custom-font');
}
async function loadCustomFont(font, mapped, key) {
  const rev = font.rev;
  if (key !== customFontWant) customFontWait = 0;
  customFontWant = key;
  clearTimeout(customFontRetry);
  let url = null;
  try {
    let bytes = customFontBytes?.rev === rev ? customFontBytes.bytes : null;
    if (!bytes) {
      const r = await fetch(`${API}/font?v=${encodeURIComponent(rev)}`, { headers: PANEL_HEADERS });
      if (!r.ok) throw new Error('HTTP ' + r.status);
      bytes = await r.arrayBuffer();
    }
    let faces;
    if (mapped) {
      url = URL.createObjectURL(new Blob([bytes]));
      faces = mapped.map((m) => new FontFace('PB Custom', `url(${url})`, { weight: m.weight, variationSettings: `"wght" ${m.wght}` }));
    } else {
      // a variable font draws every weight itself; any other is the regular weight, and the browser thickens bold
      try { faces = [new FontFace('PB Custom', bytes, font.variable ? { weight: '1 1000' } : {})]; }
      catch (_) { faces = [new FontFace('PB Custom', bytes)]; } // a WebView without weight ranges (before Chromium 62)
    }
    await Promise.all(faces.map((face) => face.load()));
    if (customFontWant !== key) { if (url) URL.revokeObjectURL(url); return; }
    dropCustomFont();
    for (const face of faces) document.fonts.add(face);
    document.documentElement.setAttribute('data-custom-font', ''); // appearance.css applies it from now on
    customFontLoaded = faces;
    customFontUrl = url;
    customFontBytes = { rev, bytes };
    customFontKey = key;
    customFontWant = null;
    customFontWait = 0;
    window.dispatchEvent(new Event('phonebox-fontstyle')); // texts measured in the font before fit themselves again
  } catch (_) {
    if (url) URL.revokeObjectURL(url);
    if (customFontWant !== key) return;
    customFontWait = Math.min(300_000, customFontWait ? customFontWait * 2 : 5_000);
    customFontRetry = setTimeout(() => { if (customFontWant === key) loadCustomFont(font, mapped, key); }, customFontWait);
  }
}
// a widget the layout has drawn uses Custom font: only then is the file (up to 4 MB) downloaded. buildLayout asks
// again, so a widget that only shows once the phone is turned starts the download then.
function customFontUsed() {
  return mounted.some((m) => m.ctx.appearance?.font === 'custom');
}
function applyCustomFont() {
  const font = cfg.customFont;
  const stop = () => { customFontWant = null; clearTimeout(customFontRetry); customFontWait = 0; };
  if (!font?.rev || typeof FontFace === 'undefined' || !document.fonts || !customFontUsed()) { stop(); dropCustomFont(); return; }
  // Some WebViews load the faces but silently ignore the variation descriptor. Keep the font's native weight range there.
  const mapped = 'variationSettings' in FontFace.prototype
    ? window.PhoneBoxAppearance?.customFontFaces?.(font, cfg.display?.customFontWeights) || null
    : null;
  const key = font.rev + (mapped ? '|' + mapped.map((m) => m.wght).join(',') : '');
  if (key === customFontKey) stop(); // back to the font in use while another was loading
  else if (key !== customFontWant) {
    // another file: the old one goes now, so a new one that fails to load leaves the original font, not the old file.
    // New weights for the same file keep it until the new faces are ready.
    if (customFontBytes && customFontBytes.rev !== font.rev) { dropCustomFont(); window.dispatchEvent(new Event('phonebox-fontstyle')); }
    loadCustomFont(font, mapped, key);
  }
}

// "Follow system" picks the light White palette when the system is in light mode and the default dark one otherwise,
// and switches live when the system changes.
const lightQuery = window.matchMedia ? window.matchMedia('(prefers-color-scheme: light)') : null;
// In the Android app the media query follows the app's own (always dark) theme, so the phone's setting comes from the
// bridge. A browser, the iOS app and an older Android app have no such call and keep the media query.
function systemIsLight() {
  let native = '';
  try { native = bridge?.systemTheme?.() || ''; } catch (_) {}
  return native ? native === 'light' : !!lightQuery?.matches;
}
// Repaints in place: the widgets keep their state, only the colours they hold are read again.
let paintedTheme = null; // the palette the mounted widgets were drawn with
const paintOf = (theme) => theme + (highContrast() ? ' high-contrast' : '');
function repaintWidgets(theme) {
  if (paintOf(theme) === paintedTheme) return;
  paintedTheme = paintOf(theme);
  cssVars.clear(); // the observers tell only after this
  lookCount++;
  for (const m of mounted) {
    try { m.inst.theme?.(); } catch (e) { console.warn(m.ctx.w.type, e); }
    m.dirty = true; // pages out of view redraw when they come into view
  }
  setActive();
}
function systemThemeChanged() {
  if (cfg.display?.theme !== 'system') return;
  const before = document.body.dataset.theme, name = applyTheme();
  // the album art colours are fitted to the theme's text colour: work them out again for the new one
  if (name !== before) { tintBoundsOf = null; setAlbumArt(currentArtImg); }
  repaintWidgets(name);
}
window.onAndroidTheme = systemThemeChanged;
if (lightQuery?.addEventListener) lightQuery.addEventListener('change', systemThemeChanged);

function applyTheme() {
  const chosen = cfg.display?.theme;
  const theme = chosen === 'system' ? (systemIsLight() ? 'white' : 'default') : chosen;
  const name = ['amoled', 'midnight', 'warm', 'graphite', 'white', 'instrument', 'terminal', 'neumorphism', 'depth', 'umber', 'slate', 'paper'].includes(theme) ? theme : 'default';
  // Paper is the White theme's light rules with its own colours (style.css, body[data-palette="paper"])
  const paper = name === 'paper';
  for (const el of [document.body, document.documentElement]) {
    el.dataset.theme = paper ? 'white' : name;
    if (paper) el.dataset.palette = 'paper'; else delete el.dataset.palette;
  }
  // E-ink's High contrast (#2273) is drawn over the White theme only (e-ink-contrast.css)
  document.body.classList.toggle('e-ink-contrast', name === 'white' && cfg.display?.eInk === true && cfg.display?.eInkContrast === true);
  // on <html>: style.css maps it to --panel-font. A widget that measured its text in the old font (Stocks) refits on the event.
  const fontStyle = cfg.display?.fontStyle || 'system';
  if (document.documentElement.dataset.fontStyle !== fontStyle) {
    document.documentElement.dataset.fontStyle = fontStyle;
    window.dispatchEvent(new Event('phonebox-fontstyle'));
  }
  cssVars.clear(); // widgets built right after this read the new colours; the observers tell only later
  depthMotion(name === 'depth');
  return name;
}

// The language on screen got its pack only after the layout was built (index.html loads the packs the boot did not
// guess lazily, #1652): the widgets rendered their texts in English once, so build them again in the right language.
window.addEventListener('pb-locale-merged', () => {
  if (!layoutKey) return; // not built yet: the first build already reads the merged texts
  if (I18n?.deriveStrings) I18n.deriveStrings();
  layoutKey = '';
  buildLayout();
  renderApproval();
});

export function applyDisplay() {
  const d = cfg.display || {};
  // the user's corrections of the interface text (Settings › System › Translations); i18n.js checks each one again
  const textChanged = I18n?.setOverrides ? I18n.setOverrides(cfg.translations) : false;
  const langChanged = (I18n ? I18n.setLang(d.language || 'auto') : false) || textChanged;
  LOCALE = I18n ? I18n.getLocale() : 'en-GB';
  I18n?.applyDom();
  if (langChanged) renderAppVersion(); // the words of an open overview's "App · Agent" line follow the language
  const theme = applyTheme();
  applyEInk(d.eInk === true);
  applyNightText();
  // the default teal accent was picked for the default look; the instrument theme keeps its signal orange unless the
  // user chose a colour of their own (#1260)
  // and the terminal theme its phosphor green
  const stock = !d.accent || d.accent.toLowerCase() === '#2dd4bf';
  const quietAccent = { umber: '214, 160, 110', slate: '122, 162, 196', paper: '15, 118, 110' }[theme];
  const accent = (theme === 'instrument' || theme === 'terminal' || quietAccent) && stock ? null : hexToRgb(d.accent);
  const before = DEFAULT_AMBIENT;
  const beforeTint = artTint;
  DEFAULT_AMBIENT = accent || (theme === 'instrument' ? '255, 106, 43' : theme === 'terminal' ? '51, 255, 102' : quietAccent || '45, 212, 191');
  document.documentElement.style.setProperty('--accent', `rgb(${DEFAULT_AMBIENT})`);
  displayTint = tintLevel(d.artTint);
  tintBoundsOf = null; // the theme may have changed its text colours: read them again
  artTint = shownTint() !== 'off';
  if (before !== DEFAULT_AMBIENT || beforeTint !== artTint || !artTint) setAmbient(artTint ? currentArtColor : null);
  setAlbumArt(currentArtImg); // the level or the theme (its text colour) may have changed
  applyWallpaper(d.wallpaper);
  applyCustomFont();
  const fill = d.widgetFill ?? 100;
  document.body.style.setProperty('--global-tile-fill', String(Math.max(0, Math.min(100, fill)) / 100));
  document.body.classList.toggle('no-shadows', d.noShadows === true);
  document.body.classList.toggle('thick-sliders', d.thickSliders === true);
  document.body.classList.toggle('page-edges-cutout', d.pageEdgesCutout === true);
  // Approval card text size (#1924): the card's text, padding and buttons scale together (fitApproval)
  approvalScale = Number.isInteger(d.approvalTextSize) && d.approvalTextSize > 100 && d.approvalTextSize <= 200 ? d.approvalTextSize / 100 : 1;
  fitApproval();
  applyToastLook(d);
  applyPageSwipe();
  if (langChanged) {
    // Clear layoutKey so widgets that render their text once rebuild with the new translation overrides (#2578).
    if (textChanged) layoutKey = '';
    buildLayout();
    renderApproval();
  }
  ringSettle(); // the ring switched on or off, or reduced motion changed under it
  setActive(); // and pages that just became (or stopped being) neighbours catch up
  renderRulesBtn();
  if (PREVIEW || !bridge) return;
  try { bridge.setLanguage?.(I18n?.getPref() || 'auto'); } catch (_) {}
  try { bridge.setVolumeKeys && bridge.setVolumeKeys(d.volumeKeys !== false); } catch (_) {}
  try { bridge.setPinned && bridge.setPinned(d.pin === true); } catch (_) {}
  try { bridge.setOrientation && bridge.setOrientation(['portrait', 'auto'].includes(d.orientation) ? d.orientation : 'landscape'); } catch (_) {}
  try { bridge.setHomeScreen && bridge.setHomeScreen(d.homeScreen === true); } catch (_) {}
  try { bridge.setCallScreen?.(d.callScreen === true); } catch (_) {}
  // standby is opt-in: an absent or older agent leaves the stock behaviour alone
  try { bridge.setStandby && bridge.setStandby(d.standby || 'off', +(d.standbyGraceSec ?? 30)); } catch (_) {}
  applyBrightness(true);
}

/** A mark taken before the panel writes the config itself (a note save). */
export function configMark() { return configRequest; }
/** Whether a config read that started after `mark` has been applied: it already shows the write, or a later one. */
export function configReadSince(mark) { return appliedConfigRequest > mark; }
/** The panel's own write was stored as version `v`: a config read that started before it must not apply over it. */
export function localWriteStored(v) {
  if (v != null) cfgVersion = v;
  writeBarrier = configRequest + 1;
}

export async function loadConfig() {
  if (PREVIEW) return;
  const request = ++configRequest;
  try {
    const asked = storeKey('cfg'); // the computer asked: its answer is kept under its key, never another's
    const r = await api('/config', 'GET', 15000); // large layouts over a slow paired link
    if (request < appliedConfigRequest || request < writeBarrier) return;
    const cacheKey = storeKey('cfg');
    const before = JSON.stringify(cfg);
    const previousCharge = cfg.charge;
    const first = cfgVersion === null;
    cfg = { ...DEFAULT_CFG, ...r.config };
    if (cfg.display?.notifySpeak !== true) stopNotifyVoice(); // switched off while one is speaking
    cfgVersion = r.version;
    nightKnown = true;
    appliedConfigRequest = request;
    const changed = JSON.stringify(cfg) !== before;
    // If offline storage was full, a later identical response must retry the write too; and a computer whose layout
    // equals the one on screen still needs its own copy. An answer that arrives after a USB cable made another computer
    // active is not kept: it may be the computer asked before, and the next read stores the active one's.
    if (cacheKey === asked && (first || changed || configCacheFailed || cfgStoredFor !== cacheKey)) store.set('cfg', cfg);
    if (first || changed) {
      if (JSON.stringify(previousCharge) !== JSON.stringify(cfg.charge)) refreshBatteryReminder?.();
      if (changed) {
        nightBeforeBuild();
        buildLayout();
        // the card's first ask: at setOnline nothing was mounted yet to gate on (this config is what mounts
        // the widgets), so a page showing the widget asks from here instead of waiting for the 30 s tick
        if (anyNeeds('llamaswap')) loadLlamaSwap();
        if (anyNeeds('basalt')) loadBasalt();
        applyDisplay();
        renderMinimizeEntries();
        setTimeout(renderMinimizeEntries, 600); // unpinning stops the lock task on the UI thread, a moment after setPinned returns
        // the night screen follows the new settings now, not at the next tick: a schedule turned off (or the
        // default one, shown before the first config arrives) must not take the next touch
        reconcileUnreachableNight();
      }
      watchOtherPcs(); // Settings › Display › Show prompts waiting on my other computers
      loadWeather();
    }
    document.querySelectorAll('#pager .key, #pager .k-mini, #pager .deck-chooser .deck-button, #pager .bt-picture, .folder-panel .key').forEach(b => b._panelPictureAttempt?.retry?.());
  } catch (_) {}
}

// All-day events have a date but no time zone: the agent sends the UTC midnight of that date. Show them on that date in
// the phone's own zone (west of UTC they would land a day early, east of UTC run into the next day).
const localDay = (ms) => { const d = new Date(ms); return new Date(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate()).getTime(); };
export async function loadCalendar() {
  try {
    const cal = await api('/calendar');
    cal.events = (cal.events || []).map((e) => (e.allDay ? { ...e, start: localDay(e.start), end: localDay(e.end) } : e)).sort((a, b) => a.start - b.start);
    D.calendar = cal;
    emit('calendar');
  } catch (_) {}
}

let quotaReads = 0; // answers of the refresh button; one that was asked for before the last of them is older
export async function loadQuotas() {
  const mine = quotaReads;
  // marked as the panel's: the agent reads Claude for what the panel shows, not because the panel asks (the settings page
  // and scripts ask unmarked)
  try {
    const quotas = await api('/quotas?panel=1');
    if (mine !== quotaReads) return;
    D.quotas = quotas;
    emit('quotas');
  } catch (_) {}
}
/** The refresh button on a Claude card: the agent looks at the sign-in and the usage now. The card keeps what it shows on a failure. */
export async function refreshQuotas() {
  try {
    const quotas = await api('/quotas/refresh', 'POST', 25_000);
    quotaReads++;
    D.quotas = quotas;
  } catch (_) {}
}

let llamaSwapEpoch = 0;
let llamaSwapRetry = 0;
export async function loadLlamaSwap() {
  const mine = ++llamaSwapEpoch;
  try {
    const d = await api('/llamaswap');
    if (mine !== llamaSwapEpoch) return; // a newer request already owns the panel state
    D.llamaswap = d;
    emit('llamaswap');
    // The agent asks the router only while something reads it, so the first ask after a quiet spell answers
    // "loading": ask again in a couple of seconds, as for Basalt, instead of waiting for the next 30 s tick.
    clearTimeout(llamaSwapRetry);
    // only while a page still shows the widget: every ask keeps the agent asking the router
    if (d.connected === false && d.configured !== false && !d.error) llamaSwapRetry = setTimeout(() => { if (anyNeeds('llamaswap')) loadLlamaSwap(); }, 2000);
  } catch (_) {
    if (mine !== llamaSwapEpoch) return; // a stale failure must not erase a newer success
    clearTimeout(llamaSwapRetry); // a loading answer's retry is moot once a later ask failed
    D.llamaswap = { connected: false, error: 'unreachable' };
    emit('llamaswap');
  }
}

let basaltEpoch = 0;
let basaltRetry = 0;
export async function loadBasalt() {
  const mine = ++basaltEpoch;
  try {
    const d = await api('/basalt');
    if (mine !== basaltEpoch) return; // a newer request already owns the panel state
    D.basalt = d;
    emit('basalt');
    // The agent's first refresh may still be running, so the card says loading: ask again in a couple of
    // seconds instead of waiting for the next 30 s tick, or the first numbers arrive half a minute late.
    // One retry per loading answer - once the engine answers (or fails), the 30 s tick takes over.
    clearTimeout(basaltRetry);
    if (d.connected === false && d.configured !== false && !d.error) basaltRetry = setTimeout(loadBasalt, 2000);
  } catch (_) {
    if (mine !== basaltEpoch) return; // a stale failure must not erase a newer success
    D.basalt = { connected: false, error: 'unreachable' };
    emit('basalt');
    clearTimeout(basaltRetry);
  }
}

let workEpoch = 0;
export function applyWork(w) {
  workEpoch++;
  D.work = w;
  notifyTransitions(w.sessions || [], w.changes || null);
  emit('work');
}

export async function loadWork() {
  const stamp = ++workEpoch;
  try {
    const w = await api('/work');
    if (stamp !== workEpoch) return;
    D.work = w;
    notifyTransitions(w.sessions || [], w.changes || null);
    emit('work');
  } catch (_) {}
}

// a Processes widget with Group by app on (#1659) is drawn from its own list, one row per app
const groupsByApp = () => anyNeeds('procsApp');

export async function loadProcs() {
  try { D.procs = await api('/procs?top=200'); } catch (_) { return; }
  // a failed per-app answer keeps its last list, but never holds back the plain list's update
  if (groupsByApp()) { try { D.procsApp = await api('/procs?top=200&group=app'); } catch (_) {} }
  emit('procs');
}

let pushRequest = 0, appliedPushRequest = 0;
export async function loadPush() {
  const req = ++pushRequest, startVersion = pushVersion;
  try {
    const r = await api('/push');
    if (req < appliedPushRequest) return;
    // an event applied while this request was out is newer than an answer with a lower version: the next state asks
    // again. A lower version alone is not stale (the agent restarted or its clock stepped back)
    if (pushVersion !== startVersion && r.version < pushVersion) return;
    appliedPushRequest = req;
    D.push = r.items || {};
    pushVersion = r.version;
    emit('push');
  } catch (_) {}
}

// ---------------------------------------------------------------- Wake-on-LAN
// While the PC is unreachable the app (which holds the PC's MAC addresses) can wake it. The page only ever passes the
// computer's id to the bridge. One tap sends one burst; the button waits 10 s before it can send again and reports
// "didn't wake" after 3 minutes. The agent answering again (setOnline(true)) resets everything.
const WAKE_COOLDOWN_MS = 10_000, WAKE_WINDOW_MS = 180_000;
let wakeAt = 0, wakeTicker = 0, canWakeAt = 0, canWakeNow = false;
// canWake() looks at the phone's network interfaces: asked at most every 5 s, since a PC that sleeps all night keeps
// this panel offline (and calling it on every failed poll) for hours
function wakeAvailable() {
  if (Date.now() - canWakeAt > 5000) { canWakeAt = Date.now(); canWakeNow = !!bridge?.canWake?.(); }
  return canWakeNow;
}
function wakeRender() {
  const box = $('wake');
  if (!box) return;
  const waited = wakeAt ? Date.now() - wakeAt : Infinity;
  const waking = waited < WAKE_WINDOW_MS;
  // the 1 s timer only runs while a wake is in progress (the cooldown and the 3 minutes), not for the whole outage;
  // stopped before the hidden check below, because the phone may have left the network and hidden the button meanwhile
  if (!waking && wakeTicker) { clearInterval(wakeTicker); wakeTicker = 0; }
  const offline = document.body.classList.contains('offline');
  box.hidden = !(offline && wakeAvailable());
  if (box.hidden) return;
  const btn = box.querySelector('button');
  btn.textContent = t(waking ? 'panel.waking' : 'panel.wake');
  btn.disabled = waited < WAKE_COOLDOWN_MS;
  box.querySelector('.note').textContent = wakeAt && !waking ? t('panel.wakeFailed') : '';
}
/** One burst for the active computer, at most every 10 s: a tap on the Wake button, or a Custom HTML widget that may (#1511). */
export function wakeComputer() {
  if (online !== false || PREVIEW || Date.now() - wakeAt < WAKE_COOLDOWN_MS) return;
  const pc = pairedPcs().find((p) => p.active);
  if (!pc || !bridge?.wakePc) return;
  haptic();
  if (bridge.wakePc(pc.id)) {
    wakeAt = Date.now();
    if (!wakeTicker) wakeTicker = setInterval(wakeRender, 1000);
  } else toast(t('panel.wakeFailed'), 'err');
  wakeRender();
}
$('wake')?.querySelector('button').addEventListener('click', wakeComputer);

// In the app, the "PC not connected" pill opens the Wi-Fi connection screen, which has Paste a pairing link: a phone that
// is not paired yet has no other way to reach it without the overview (#988).
const openConnection = (e) => {
  if (!bridge?.connectionSettings) return;
  e.stopPropagation();
  haptic();
  bridge.connectionSettings();
};
$('offline')?.addEventListener('click', openConnection);
// and so does the button under the media card's help text, which is where a new phone's owner is told to pair
document.addEventListener('click', (e) => { if (e.target.closest?.('.offline-msg [data-wifi]')) openConnection(e); });

export function setOnline(on) {
  document.body.classList.toggle('offline', !on);
  if (on) { wakeAt = 0; clearInterval(wakeTicker); wakeTicker = 0; }
  wakeRender();
  // the basalt gate keeps a reconnect from asking the engine while no widget shows it (as wokeUp does)
  if (on && online !== true) { loadConfig(); loadQuotas(); if (anyNeeds('llamaswap')) loadLlamaSwap(); if (anyNeeds('basalt')) loadBasalt(); loadWork(); loadPush(); loadApprovals(); loadCalendar(); }
  const changed = online !== on;
  if (!on && changed) {
    offlineGeneration++;
    unreachableSince = unreachableSince || Date.now();
  }
  if (on && changed) unreachableSince = 0;
  online = on;
  reconcileUnreachableNight();
  if (!on && changed) invalidateMediaFlight();
  if (on && changed) watchMedia(true);
  if (!on) syncBluetoothMic(null); // the phone mic stops with the agent: the headset's music comes back
  if (changed) emit('state');
}

// Phone mic with a Bluetooth headset (phoneMic.bluetooth): the app holds the headset's call link only while the phone
// mic records for the computer and is not muted, as the link turns the headset's music into call-quality sound.
// Only "connecting" and "live" hold it: "waiting" (no phone) and "error" (retrying later) record nothing, and the
// headset's music should not drop to call quality meanwhile. The agent sets bluetooth only for the phone it captures.
// Asked again every 10 s while wanted, so the app reopens a link the headset dropped.
function syncBluetoothMic(m) {
  const want = !!(m && m.bluetooth === true && (m.state === 'live' || m.state === 'connecting') && m.muted !== true);
  if (want === btMicSent && !(want && Date.now() - btMicAt > 10_000)) return;
  btMicSent = want;
  btMicAt = Date.now();
  try { bridge?.setBluetoothMic?.(want); } catch (_) {}
}

export function applyState(s, replayGen = null) {
  lastStateAt = Date.now();
  // compares the agent's wall clock across responses: if the PC's clock steps back (NTP), polled events are
  // ignored until it catches up — the stream still delivers them meanwhile
  // a late answer is at most a few seconds old (the request deadline), so a bigger step back is the clock itself
  const fresh = s.ts == null || s.ts >= stateTs || stateTs - s.ts > 10_000;
  // the answer to a ?ev=0 replay can be overtaken by streamed states on the way; its events are still the backlog.
  // they go through evOffer like live ones: while a replay is armed the queue merges them before dispatch
  if (fresh || replayGen === evGen) for (const e of s.events || []) evOffer(e);
  if (!fresh) return replayGen === evGen;
  const shownMedia = effectiveMedia(s.media); // s.media stays the agent's own reading (see above)
  // the overview may be open before the first frame or when the agent changes (an update): its version label follows
  const agentWas = D.state?.agentVersion;
  D.state = s;
  if (s.agentVersion !== agentWas && $('overview') && !$('overview').hidden) renderAppVersion();
  media = shownMedia;
  setOnline(true);
  if (s.cfgVersion !== undefined && cfgVersion !== null && s.cfgVersion !== cfgVersion) loadConfig();
  if (s.pushVersion !== undefined && s.pushVersion !== pushVersion) loadPush();
  if (fresh) {
    if (s.ts != null) { stateTs = s.ts; stateTsAt = Date.now(); learnClock(s); }
    // the agent restarted: it counts events from 0 again — forget what was handled and replay its backlog once
    if (evSeq != null && s.evSeq != null && s.evSeq < evSeq) { evSeen.clear(); evQueue = []; evDrop = 0; evReplay = true; evGen++; evSeq = 0; }
    evSeq = Math.max(evSeq ?? 0, s.evSeq ?? 0);
  }
  // the "back" event can be missed while offline; the list of active rules settles it
  if (ruleHold && Array.isArray(s.rules) && !s.rules.includes(ruleHold.rule) && Date.now() - ruleHold.at > 8000) requestBack(ruleHold.rule);
  rulesPaused = s.rulesPaused || null;
  // Windows "follow the computer lock": a locked session lets a standby panel release its screen hold until it unlocks
  if ((s.sessionLocked === true) !== hostLockedSent) {
    hostLockedSent = s.sessionLocked === true;
    try { bridge?.setHostLocked?.(hostLockedSent); } catch (_) {}
  }
  syncBluetoothMic(s.phoneMic);
  if (!$('overview').hidden) renderRulesBtn();
  {
    const pc = s.pc;
    if (pc && (pc.seq == null || pc.seq !== histSeq || (pc.runId ?? null) !== histRunId)) {
      histSeq = pc.seq ?? null;
      histRunId = pc.runId ?? null;
      pushHist('cpu', pc.cpu);
      pushHist('gpu', pc.gpu?.util);
      pushHist('ram', pc.ramUsedGb);
      // no swap, or an agent that doesn't measure it (Windows): no samples rather than a measured 0, so a chart shows
      // nothing for it instead of a flat line at zero
      if (pc.swapTotalGb != null) pushHist('swap', pc.swapUsedGb); else hist.swap.length = 0;
      const mem = gpuMem(pc.gpu);
      pushHist('vram', mem ? (mem.used / mem.total) * 100 : 0);
      pushHist('down', pc.netDownBps);
      pushHist('up', pc.netUpBps);
      pushHist('ping', s.ping?.ms);
      pushHist('gputemp', pc.gpu?.temp);
      pushHist('cputemp', pc.cpuTemp);
      pushHist('hotspot', pc.gpu?.hotSpot);
      pushHist('gpupower', pc.gpu?.power ?? pc.gpu?.powerPct);
      pushHist('gpuclock', pc.gpu?.clock);
      pushHist('cpupower', pc.cpuPower);
      if (pc.battery?.percent != null) pushHist('pcbattery', pc.battery.percent);
      const clocks = cpuClocks(pc);
      for (const key of Object.keys(hist)) {
        if (key.startsWith('cpuclock') && !clocks.has(key)) {
          if (key.startsWith('cpuclockcore:')) delete hist[key];
          else hist[key].length = 0;
        }
      }
      for (const [key, value] of clocks) {
        if (!hist[key]) hist[key] = [];
        pushHist(key, value);
      }
      // one series per LibreHardwareMonitor sensor a widget shows; one that is gone doesn't come back with old values
      const seenSensors = new Set();
      for (const r of Array.isArray(pc.sensors) ? pc.sensors : []) {
        if (typeof r?.id !== 'string' || !Number.isFinite(r.value)) continue;
        const k = sensorHistKey(r.id);
        seenSensors.add(k);
        if (!hist[k]) hist[k] = [];
        pushHist(k, r.value);
      }
      for (const key of Object.keys(hist)) if (key.startsWith('sensor:') && !seenSensors.has(key)) delete hist[key];
      // one series per drive, keyed by its unique id, so a chart of any drive has its history whichever one a
      // widget picks — two mounts sharing a short label (/mnt/a/data, /mnt/b/data) keep separate series;
      // drop series for drives no longer reported so a drive returning later does not show stale history as recent
      const seenDisks = new Set();
      for (const dk of Array.isArray(pc.disks) ? pc.disks : []) {
        if (!dk || typeof dk.name !== 'string' || !(dk.totalGb > 0)) continue;
        const k = diskHistKey(dk);
        seenDisks.add(k);
        if (!hist[k]) hist[k] = [];
        pushHist(k, diskPct(dk));
        // its temperature, while the agent sends it; a reading without one keeps the history, as for the speeds
        const tk = diskTempHistKey(dk);
        seenDisks.add(tk);
        if (Number.isFinite(dk.tempC)) {
          if (!hist[tk]) hist[tk] = [];
          pushHist(tk, dk.tempC);
        }
        // its read and write speed too, while the agent sends them (a panel shows them, not on macOS); a reading without
        // one (the counters primed again, a counter reset) keeps the history: it goes only with the drive
        for (const [dir, field] of [['read', 'readBps'], ['write', 'writeBps']]) {
          const rk = diskRateHistKey(dir, dk);
          seenDisks.add(rk);
          if (!Number.isFinite(dk[field])) continue;
          if (!hist[rk]) hist[rk] = [];
          pushHist(rk, dk[field]);
        }
      }
      for (const key of Object.keys(hist)) {
        if (/^disk(read|write|temp)?:/.test(key) && !seenDisks.has(key)) delete hist[key];
      }
    }
  }
  emit('state');
  window.dispatchEvent(new CustomEvent('phonebox-state', { detail: s }));
  return fresh || replayGen === evGen;
}

// Live stream from the Android shell (see AgentStream.kt); polling below is the fallback when it is not running.
export let streamOn = false;
export let lastStateAt = 0;
window.onAgentStream = (event, data) => {
  // the stream can send events before its first state (Program.cs sends the backlog first): an event that is only
  // new to this run would dispatch now and again when the replay delivers it — hold them until the state decides
  if (event === 'open') { streamOn = true; evPre = []; pollFails = 0; return; } // the agent answers: a later outage starts a fresh back-off
  if (event === 'close') { streamOn = false; return; }
  let d;
  try { d = JSON.parse(data); } catch (_) { return; }
  if (event === 'state') { applyState(d); for (const e of evPre || []) evOffer(e); evPre = null; }
  else if (event === 'work') applyWork(d);
  else if (event === 'spectrum') window.dispatchEvent(new CustomEvent('phonebox-spectrum', { detail: d }));
  else if (event === 'event') { if (evPre) { evPre.push(d); if (evPre.length > 100) evPre.shift(); } else evOffer(d); }
};
export const streaming = () => streamOn && Date.now() - lastStateAt < 3000;

// Nobody can see the panel: the screen is off or another app is in front (the shell tells us — WebView.onPause() does not
// stop JavaScript — and a browser tab reports it as hidden). The shell closes the stream then, and the polling that
// would take over, the 250 ms refresh and the periodic loads below all wait. Clocks, timers and alarms keep running.
let appPaused = false;
export const idle = () => appPaused || document.hidden;
window.onAppPause = (paused) => {
  const was = idle();
  appPaused = !!paused;
  if (appPaused) { clearActiveInput(); setTorch(false); invalidateMediaFlight(); stopNotifyVoice(); }
  if (was && !idle()) wokeUp();
  watchOtherPcs();
};
document.addEventListener('visibilitychange', () => {
  if (document.hidden) { clearActiveInput(); invalidateMediaFlight(); stopNotifyVoice(); }
  else if (!appPaused) wokeUp();
  watchOtherPcs();
});
// what the paused panel skipped is fetched at once, not at the next interval
function wokeUp() {
  if (bridge?.weatherLocation) loadWeather();
  refreshPhonePlayersOnWake();
  renderMinimizeEntries(); // the default home app or the pinning may have changed while the panel was away
  if (!online) return;
  loadConfig(); loadPush(); loadApprovals();
  watchMedia(true);
  if (anyNeeds('quotas')) loadQuotas();
  if (anyNeeds('llamaswap')) loadLlamaSwap();
  if (anyNeeds('basalt')) loadBasalt();
  if (anyNeeds('calendar')) loadCalendar();
  if (anyNeeds('work') && !streaming()) loadWork();
}

// Failed polls in a row. While the agent can't be reached, the poll goes on every second for a moment, as a restarted
// agent is back in seconds (#2441), then waits 2, 4, 8 and then 10 s between attempts (#1035): each attempt costs the app a connection, and 10 s is still a quick return once the computer is back.
let pollFails = 0;
const QUICK_POLLS = 8;
export const pollWait = (fails) => (fails > QUICK_POLLS ? Math.min(10_000, 1000 * 2 ** (fails - QUICK_POLLS)) : 1000);

export async function poll() {
  // a pending replay must go through even while the stream is live: the stream only sends events newer than
  // its own connect, so the poll is the only way to get the ones the restarted agent queued before it
  if (idle()) { setTimeout(poll, 2000); return; }
  if (!streaming() || evReplay) {
    const replay = evReplay, gen = evGen;
    try {
      const s = await api('/state' + (replay ? '?ev=0' : evSeq != null ? '?ev=' + evSeq : ''));
      pollFails = 0;
      // disarm only when this replay's own answer applied: a stale answer or a restart armed meanwhile keeps it
      // on, and so does an answer that ends before the seqs pushed out of the full buffer — the next pass gets them
      if (applyState(s, replay ? gen : null) && replay && gen === evGen) { evReplay = s.evSeq != null && s.evSeq < evDrop; evDrop = 0; if (!evReplay) evDrain(); }
    }
    catch (_) { if (!streaming()) { setOnline(false); pollFails++; } }
  } else pollFails = 0; // the live stream answers
  setTimeout(poll, pollWait(pollFails));
}

// The status pulses (session dots, OBS LED, on-air sign, dictation mic, radio equalizer) are stepped here, not by CSS animations:
// an animation that never ends makes the browser draw a frame on every display refresh while it is on screen, and for these
// that cost the panel 50 to 100 percentage points of a core each on a 120 Hz phone. beat-N is on during every other run of N
// ticks of 250 ms (N = 2 is a half-second on, a half-second off). It only moves while something that pulses is on screen
// (every page is mounted, side by side, and a stack keeps its other cards in place at opacity 0, so being in the page is not enough), and the
// tick above is skipped when the panel is not visible or the night screen is up.
const PULSING = '.sess.busy, .sess.shell, .sess.waiting, .obs-pill.on, .w-onair.on, .dc-mic.on, .radio-card.is-playing, .ls-dot.on, .cam-live.on';
// a sub page that is closed (and the pages under one that is open) keeps its place at the pager's edge, only hidden
export const pulseShown = (el) => { if (el.closest('.stack-item:not(.active), .page.sub-page:not(.sub-on), #pager.sub-open > .page:not(.sub-on)')) return false; const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && r.right > 0 && r.left < innerWidth && r.bottom > 0 && r.top < innerHeight; };
let beatN = 0;
export const E_INK_REFRESH_MS = 5000;
export let eInk = false;
let fastTimer = null;

function applyEInk(enabled) {
  if (fastTimer !== null && enabled === eInk) return;
  eInk = enabled;
  document.body.classList.toggle('e-ink', enabled);
  // on <html> too: the terminal theme's scanlines are drawn there and leave out on e-ink
  document.documentElement.classList.toggle('e-ink', enabled);
  if (enabled) {
    beatN = 0;
    document.documentElement.classList.remove('beat-2', 'beat-3', 'beat-4');
  }
  clearInterval(fastTimer);
  fastTimer = setInterval(() => {
    if (nightOn || idle()) return;
    emit('fast');
    if (!eInk) beat();
  }, enabled ? E_INK_REFRESH_MS : 250);
}

// A rect read forces a layout, and emit('fast') has just run the widgets that change the page, so probing the pulsing
// elements on every tick costs the panel a reflow four times a second while it is awake. Probe at most once a second and
// step the classes on every tick instead. Matching a selector forces no layout, so what decides whether a probe can see a
// pulse at all - which elements pulse and which stack cards are the shown ones - is compared by identity on every tick
// and probes at once when it changes: a pulse that appears, is replaced by another, or moves card starts on the next
// tick. A pulse that only comes into view (an open sub page, a scroll) waits for the next probe, never more than a second.
let pulseSeen = false, pulseProbedAt = -Infinity, pulseFound = null, pulseCards = null;
const sameEls = (now, seen) => {
  if (seen === null || now.length !== seen.length) return false;
  for (let i = 0; i < now.length; i++) if (now[i] !== seen[i]) return false;
  return true;
};
function beat() {
  // a for..of leaves the NodeList as it is; spreading it built an array every 250 ms, so the copies are only made when
  // something changed
  const found = document.querySelectorAll(PULSING);
  // every stack keeps its own active card, so the whole list is compared, not the first one in the document
  const cards = document.querySelectorAll('.stack-item.active');
  const at = performance.now();
  if (!sameEls(found, pulseFound) || !sameEls(cards, pulseCards)) {
    pulseFound = [...found];
    pulseCards = [...cards];
    pulseProbedAt = -Infinity;
  }
  if (at - pulseProbedAt >= 1000) {
    pulseProbedAt = at;
    pulseSeen = false;
    for (const el of found) if (pulseShown(el)) { pulseSeen = true; break; }
  }
  if (!pulseSeen) return;
  beatN++;
  const cl = document.documentElement.classList;
  for (const n of [2, 3, 4]) cl.toggle('beat-' + n, Math.floor(beatN / n) % 2 === 1);
}

// ---------------------------------------------------------------- start
nightBeforeBuild();
buildLayout();
applyDisplay();
tick();
loadWeather();
setInterval(loadWeather, 15 * 60_000);
setInterval(() => { if (online && !idle() && anyNeeds('quotas')) loadQuotas(); }, 30_000);
setInterval(() => { if (online && !idle() && anyNeeds('llamaswap')) loadLlamaSwap(); }, 30_000);
setInterval(() => { if (online && !idle() && anyNeeds('basalt')) loadBasalt(); }, 30_000);
// while the router serves requests, their ages change fast: poll every 5 s instead of 30
setInterval(() => { if (online && !idle() && anyNeeds('llamaswap') && (D.llamaswap?.inflight || 0) > 0) loadLlamaSwap(); }, 5_000);
setInterval(() => { if (online && !idle() && anyNeeds('calendar')) loadCalendar(); }, 120_000);
setInterval(() => { if (online && !idle() && anyNeeds('work') && !streaming()) loadWork(); }, 3000);
setInterval(() => { if (idle()) return; if (online && pageOf('procs')) loadProcs(); if (online && sheet) loadSheet(); }, 2000);
setInterval(() => { if (online && !idle()) loadConfig(); }, 60_000);
setInterval(watchMedia, 5000);
document.addEventListener('visibilitychange', () => {
  if (!document.hidden && lastHour12 !== null && hour12() !== lastHour12) {
    buildLayout();
    renderRulesBtn();
    showNightClock(wallNow());
  }
});
// the phone's song at once: with the computer off no state frame comes to ask for it, and the push from onResume runs before this
// page has loaded
window.onPhoneMedia(bridge?.phoneMedia?.() ?? 'null');
poll();

if (PREVIEW) {
  let weatherKey = '';
  window.addEventListener('message', (e) => {
    if (e.origin !== location.origin || e.data?.type !== 'phonebox-preview') return;
    const c = e.data.config || {};
    // no night screen and no idle return in the preview
    cfg = { ...DEFAULT_CFG, ...c, night: { ...(c.night || {}), enabled: false }, display: { ...(c.display || {}), idleReturnSec: 0 } };
    buildLayout();
    applyDisplay();
    const wk = JSON.stringify(cfg.weather);
    if (wk !== weatherKey) { weatherKey = wk; loadWeather(); }
    // the editor's page index counts hidden pages too, and its sub pages stand where you put them
    const list = cfg.pages || [], sel = list[e.data.page];
    const shown = (p) => p.enabled !== false && Array.isArray(p.widgets);
    const i = sel && shown(sel) ? orderPages(list.filter(shown)).pages.indexOf(sel) : -1;
    if (i >= 0 && i !== curPage) goPage(i, true);
  });
  window.parent.postMessage({ type: 'phonebox-preview-ready' }, location.origin);
}

// ---------------------------------------------------------------- battery report (the agent's charge guard)
function reportBattery() {
  if (PREVIEW || !bridge?.battery || !online) return;
  try {
    const b = JSON.parse(bridge.battery());
    // the phone's view of its USB link lets the agent explain a cable that only charges (see UsbDoctor.cs)
    const usb = b.usb ? ['connected', 'configured', 'adb'].filter((k) => b.usb[k]).join(',') || 'none' : '';
    if (b.level >= 0) api(`/phone/battery?level=${b.level}&plugged=${!!b.plugged}&temp=${b.temp || 0}&source=${b.source || ''}&usb=${usb}&viewWidth=${window.innerWidth}&viewHeight=${window.innerHeight}`, 'POST', 4000).catch(() => {});
  } catch (_) {}
}
let resizeReportTimer;
window.addEventListener('resize', () => {
  clearTimeout(resizeReportTimer);
  resizeReportTimer = setTimeout(reportBattery, 300);
});
setInterval(reportBattery, 30_000);
setTimeout(reportBattery, 5000);

if (!PREVIEW && bridge?.battery) {
  const updateReminder = batteryReminder({
    store, t,
    canPresent: () => !nightOn && !dimmed && !idle() &&
      $('approval').hidden && !document.querySelector('.session-backdrop'),
  });
  refreshBatteryReminder = () => {
    const charge = cfg.charge;
    let battery = null;
    if (!idle() && charge?.reminders === true && charge.enabled !== true) {
      // A USB-only panel can still read its own battery after disconnecting from the agent.
      try { battery = JSON.parse(bridge.battery()); } catch (_) {}
    }
    updateReminder(charge, online ? transport() : 'none', battery);
  };
  setInterval(refreshBatteryReminder, 10_000);
}

if (BROWSER) startBrowserPanel({ api: API, headers: PANEL_HEADERS, t });
startCardEdit();

// index.html's boot watchdog waits for this: reaching the end of the module means the panel got through its first
// render, so a throw anywhere above shows up as a message there instead of a black screen.
window.__pbUp = true;
// A slow module graph can still arrive after the watchdog spoke: with the boot warning left in place the panel would
// report a failure while working normally.
if (window.__pbClear) {
  window.__pbClear('the panel did not finish booting');
  window.__pbClear('Panel recovery:');
}
