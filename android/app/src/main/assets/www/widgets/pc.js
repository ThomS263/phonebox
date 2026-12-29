import { $, API, BROWSER, D, setText, degText, pcDeg, cpuModel, curPage, pages, PANEL_HEADERS, PREVIEW, LOCALE, Q_STYLE, providerLogo, agentClock, ago, api, openOnPc, bridge, cfg, cfgVersion, configMark, configReadSince, localWriteStored, loadConfig, loadPanelPicture, ringSvg, noteFrameTouch, frameSwipe, online, wakeComputer, color, cssVar, rulesPaused, toggleRulesPause, fillIcon, fmtDur, fmtHM, fmtMem, fmtReset, gotoPageRef, gpuMem, gpusOf, h, en, haptic, icon, openSheet, paceInfo, pad, pairedPcs, quotaProviders, r1, shortDur, shortGpu, store, switchPc, t, tick, toast, transport, emo, labelled, rich, tp, tpv, quotaText, clockNow, wallNow, wallTime } from '../main.js';
import { W } from '../registry.js';
import { batteryStep, batteryTime } from './battery-pace.js';
import { bindCpuDetails } from './basic.js';
import { canKillAnywhere, dialEl, emptyHider, every } from './helpers.js';
import { sameOriginFrame } from '../browser.js';
import { FRAME_GRACE, spectrumShown, watchSpectrum } from './spectrum.js';

// ---------------------------------------------------------------- phone & PC
// The most OBS actions one Custom HTML widget has under way at a time: a page in a loop can't fill the agent's queue.
const HTML_OBS_ACTS = 4;
// Your own HTML / CSS / JavaScript in a sandboxed iframe (no access to the panel, the agent or the phone). It gets
// the panel's data through window.phonebox: phonebox.on('state' | 'push' | 'weather' | 'work' | 'quotas', fn), plus
// phonebox.on('spectrum', fn) when the widget's "Receive the audio spectrum" option is on (at about 15 fps, only while
// on screen), phonebox.data, and may ask for phonebox.run(shortcutId), phonebox.run(shortcutId, number) (for a key whose settings
// give a value range, #677) or phonebox.goto(page). phonebox.on('online', fn) tells whether the computer answers, and
// phonebox.on('obs', fn) and phonebox.obs.act(action, args) are the OBS widgets' state and actions, each behind an option of
// its own (#2177, both off by default) and only while the widget is on screen; the agent checks the second one again.
// phonebox.wake() does what the panel's Wake button does when the widget may (#1511, off by default). A touch inside the frame tells the panel, at most once a second, so
// the idle return counts it (#1015); the panel's own touch listeners never see it. For the same reason a sideways swipe
// inside the frame never reaches the pager, so the prelude tells the panel of a quick one, which turns the page as a
// swipe on the pager would when the widget's "A sideways swipe turns the page" is on (off by default, #1418, so a page
// whose own sideways gestures don't say so keeps them): not one that starts on something that keeps sideways moves for
// itself (touch-action, as for the pager, #487, a form control or editable text, or a box that scrolls sideways), and
// not one whose touchstart, touchmove or touchend the page cancelled (preventDefault): that is read once the event has
// reached all of the page's own listeners, those it adds to window after the prelude's included. The swipe is measured
// on the screen: the frame's own coordinates move with it when the swipe drags the pager along.
// Only the panel's own window may send it data: another frame (a plugin's, say) can post to this one too.
// A dragged slider calls run(id, value) for every move. The prelude sends one value per key at most every VALUE_GAP ms,
// always the newest, and the last one when the moves stop, so the key ends where the slider did. The agent itself
// refuses more than 4 values a second for one key (429). The pace runs on performance.now(), so a change of the wall
// clock cannot hold a value back; each value carries when it was asked for (timeOrigin + now, a time every frame
// shares, and never the same twice in one frame), so the panel can drop one that another widget has already overtaken. A value still held back when the
// widget goes away (the layout is rebuilt on a turn of the phone) is sent as the frame unloads.
export const VALUE_GAP = 300;
export const HTML_PRELUDE = `<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="color-scheme" content="dark"><style>:root{color-scheme:dark}html,body{margin:0;height:100%;background:transparent;color:#eef2f6;font-family:Roboto,"Segoe UI",system-ui,sans-serif;overflow:hidden}</style>
<script>(function(){var subs={},data={},pushBase=null,vals=Object.create(null),last=0,post=function(m){m.frame='__PB_FRAME__';parent.postMessage(m,'*')};window.phonebox={data:data,
on:function(k,f){(subs[k]=subs[k]||[]).push(f);if(data[k]!==undefined)try{f(data[k])}catch(e){console.error(e)}},
run:function(id,v){id=String(id);if(v===undefined||v===null)return post({phonebox:'run',id:id});v=Number(v);if(!isFinite(v))return;
var now=performance.now(),q=vals[id]||(vals[id]={at:-1e9});q.v=v;q.asked=last=Math.max(performance.timeOrigin+now,last+0.001);if(q.timer)return;var wait=q.at+${VALUE_GAP}-now;
if(wait<=0){q.at=now;return post({phonebox:'run',id:id,value:v,asked:q.asked})}
q.timer=setTimeout(function(){q.timer=0;q.at=performance.now();post({phonebox:'run',id:id,value:q.v,asked:q.asked})},wait)},
goto:function(p){parent.postMessage({phonebox:'goto',page:p},'*')},
wake:function(){post({phonebox:'wake'})},
attention:function(on){asking=on===true;post({phonebox:'attention',on:asking})},
obs:{act:function(a,p){if(p===undefined||p===null)p={};else if(typeof p!=='object')p={id:p};
var ok=function(v){return /^(string|number|boolean)$/.test(typeof v)?v:undefined},n=actDoc+(++actNo);
return new Promise(function(done){acts[n]=done;post({phonebox:'obs',act:n,action:String(a),id:ok(p.id),value:ok(p.value),enabled:ok(p.enabled)})})}}};
// an answer to the page before a reload must not settle a call of the new one
var asking=false,acts={},actNo=0,actDoc=Math.random().toString(36).slice(2)+'-';
var touched=-1e9,touch=function(){var now=performance.now();if(now-touched<1000)return;touched=now;post({phonebox:'touch'})};
addEventListener('pointerdown',touch,{capture:true,passive:true});addEventListener('touchstart',touch,{capture:true,passive:true});
var sw=null,keeps=function(n){for(;n&&n.nodeType===1;n=n.parentElement){if(n.matches('input,textarea,select,[contenteditable]'))return true;var cs=getComputedStyle(n),ta=cs.touchAction;
if(ta!=='auto'&&ta!=='manipulation'&&!/pan-(x|left|right)/.test(ta))return true;if(/auto|scroll/.test(cs.overflowX)&&n.scrollWidth>n.clientWidth)return true}return false},
after=function(e,f){setTimeout(function(){f(e.defaultPrevented)},0)};
addEventListener('touchstart',function(e){var s=sw=e.touches.length===1&&!keeps(e.target)?{x:e.touches[0].screenX,y:e.touches[0].screenY,t:Date.now()}:null;
after(e,function(no){if(no&&s)s.no=1})},{capture:true,passive:true});
addEventListener('touchmove',function(e){var s=sw;if(e.touches.length!==1)sw=null;after(e,function(no){if(no&&s)s.no=1})},{capture:true,passive:true});
addEventListener('touchcancel',function(){sw=null},{capture:true,passive:true});
addEventListener('touchend',function(e){var s=sw,t=Date.now();sw=null;if(!s||e.changedTouches.length!==1)return;var dx=e.changedTouches[0].screenX-s.x,dy=e.changedTouches[0].screenY-s.y;
after(e,function(no){if(!no&&!s.no&&t-s.t<700&&Math.abs(dx)>=40&&Math.abs(dx)>Math.abs(dy)*1.3)post({phonebox:'swipe',dir:dx<0?1:-1})})},{capture:true,passive:true});
addEventListener('pagehide',function(){if(asking){asking=false;post({phonebox:'attention',on:false})}for(var id in vals){var q=vals[id];if(q.timer){clearTimeout(q.timer);q.timer=0;post({phonebox:'run',id:id,value:q.v,asked:q.asked})}}});
addEventListener('message',function(e){var m=e.data;if(e.source!==parent||!m)return;
if(m.phonebox==='acted'){var done=acts[m.act];delete acts[m.act];if(done)done(m.answer);return}
if(m.phonebox!=='data')return;
if(m.kind==='push'){
// The public map is mutable; the baseline must not share any of its objects or the message's objects.
// Push values are JSON trees. Preserve -0 and overflowed numbers even on older WebViews.
var copy=function clone(v){if(!v||typeof v!=='object')return v;
if(Array.isArray(v))return v.map(clone);
var out={};Object.keys(v).forEach(function(k){Object.defineProperty(out,k,{value:clone(v[k]),enumerable:true,writable:true,configurable:true})});return out};
if(!pushBase&&(m.delta||m.unchanged))return;
if(m.delta){var d=m.delta;
if(d.item===null)delete pushBase[d.key];else Object.defineProperty(pushBase,d.key,{value:copy(d.item),enumerable:true,writable:true,configurable:true})}
else if(!m.unchanged)pushBase=copy(m.value);
data.push=copy(pushBase)}
else data[m.kind]=m.value;
var value=data[m.kind];(subs[m.kind]||[]).forEach(function(f){try{f(value)}catch(err){console.error(err)}})});
post({phonebox:'ready'});})();<\/script>`;
export const HTML_KINDS = ['state', 'push', 'weather', 'work', 'quotas'];
// About 15 frames a second (~66.7 ms on the 30 fps live stream, with a few ms for timer jitter) so custom pages do not
// get flooded at 30 fps while staying smooth.
export const HTML_SPECTRUM_GAP = 62;
// phonebox.wake() counts only with a real tap in the widget, and the page's word is never enough. The browser tells the
// panel of a tap anywhere (user activation, for 5 s, frames included). A tap on the panel itself is seen here too, one inside
// a frame is not: so an activation without a tap of the panel's own in that time came from a frame. A tap on a Sleep key can't
// let a page that hears "away" wake the computer again. A call waits for a finger still down (a hold-to-confirm becomes a tap
// when it lifts) and for an earlier tap on the panel (the swipe to this page) to grow old. Without the API nothing is woken.
// The activation doesn't say which frame, so the widget's own touch message must be there too: a page's timer isn't answered
// because another widget was tapped. By itself that message proves nothing, a page could send it.
const HTML_WAKE_WAIT_MS = 6000, PANEL_TAP_MS = 5500, HTML_WAKE_TOUCH_MS = 15000;
let panelTap = -Infinity;
for (const type of ['pointerdown', 'pointerup', 'touchstart', 'touchend', 'click', 'keydown'])
  document.addEventListener(type, (e) => { if (e.isTrusted) panelTap = performance.now(); }, { capture: true, passive: true });
const frameTapped = () => navigator.userActivation?.isActive === true && performance.now() - panelTap > PANEL_TAP_MS;

const httpUrl = (v) => (typeof v === 'string' && /^https?:\/\/[^\s]+$/i.test(v.trim()) ? v.trim() : '');

// A web page by address (http or https), in a frame of its own: it loads in its own origin, so it keeps its storage and
// cookies (a sign-in) yet cannot reach the panel, and it may not navigate the panel away. No popups either: the app has
// no second window, so a link opening one would replace the panel.
// Android 5 and 6 do not read network_security_config, which keeps a redirect from bringing someone else's page to the
// panel's http address, so no web page is shown there.
const androidVersion = Number((/Android (\d+)/.exec(navigator.userAgent) || [])[1]);
export const webPagesAllowed = !(androidVersion < 7);

function webFrame(box, url) {
  if (!webPagesAllowed) {
    box.append(h('div', 'empty', tp('A web page needs Android 7 or later')));
    return null;
  }
  // In a browser panel (#41) a page on the panel's own address would load with the panel's session cookie and could
  // read and drive the panel: it is not shown. In the apps the panel has an address of its own, so this never matches.
  if (BROWSER && sameOriginFrame(url)) {
    box.append(h('div', 'empty', t('bp.frame')));
    return null;
  }
  const frame = h('iframe', 'html-frame');
  frame.setAttribute('sandbox', 'allow-scripts allow-same-origin allow-forms allow-modals allow-downloads');
  frame.setAttribute('allow', 'fullscreen; autoplay');
  frame.src = url;
  // Not clipped by the card's rounded corners: Android WebView then drops the page's own rounded clips (cards
  // of a Home Assistant dashboard draw their graphs and blurred art as plain rectangles).
  box.classList.add('url-html');
  box.append(frame);
  return frame;
}

// The value runs of each key, shared by every Custom HTML widget (two widgets can drive the same key). A value asked
// for before one already taken is dropped. One request at a time, at most one every VALUE_GAP ms whichever widget sent
// it, and only the newest waits, so the agent runs them in order and the key ends on the latest. A value the agent
// refused as too fast (429: another page or script used the key's 4 a second) is tried once more a second later, when
// that window has passed, unless a newer value came meanwhile; refused again, the panel says so instead of dropping it
// unseen. A widget that goes away leaves its last value to finish.
const valueRuns = new Map(); // shortcut id -> { asked, sent, busy, timer, next }
function runValue(id, value, asked) {
  let st = valueRuns.get(id);
  if (!st) valueRuns.set(id, st = { asked: -Infinity, sent: -Infinity, busy: false, timer: 0, next: null });
  // a tie (two widgets in the same clock tick) goes to the value already taken
  if (Number.isFinite(asked)) { if (asked <= st.asked) return; st.asked = asked; }
  st.next = { value };
  pumpValue(id, st);
}
function pumpValue(id, st) {
  if (st.busy || st.timer || !st.next) return;
  const wait = st.sent + VALUE_GAP - performance.now();
  if (wait > 0) { st.timer = setTimeout(() => { st.timer = 0; pumpValue(id, st); }, wait); return; }
  const { value, retry = false } = st.next;
  st.next = null;
  if (!retry && performance.now() - st.sent > 1000) haptic(); // once when a drag starts
  const sentAt = st.sent = performance.now();
  st.busy = true;
  // the page's arithmetic can leave 0.30000000000000004: twelve decimals are kept, as the agent takes
  api('/run/' + encodeURIComponent(id) + '?value=' + encodeURIComponent(String(+value.toFixed(12))), 'POST', 5000)
    .then(() => null, (err) => err?.status ?? 0)
    .then((status) => {
      st.busy = false;
      if (st.next) { pumpValue(id, st); return; }
      if (status === 429 && !retry) setTimeout(() => { if (st.sent === sentAt && !st.busy && !st.next) { st.next = { value, retry: true }; pumpValue(id, st); } }, 1000);
      else if (status === 400 || status === 429) toast(t('panel.valueRefused'), 'err');
      else if (status !== null) toast(t('panel.pcNoAnswer'), 'err');
    });
}

W.html = {
  needs: HTML_KINDS,
  create(box, { o, page, attention }) {
    if (o.transparent) box.classList.add('bare-html');
    const url = httpUrl(o.url);
    if (url) {
      webFrame(box, url);
      return { needs: [], update() {}, destroy() {} };
    }
    const frame = h('iframe', 'html-frame');
    frame.setAttribute('sandbox', 'allow-scripts');
    frame.setAttribute('referrerpolicy', 'no-referrer');
    // a token of this frame's own in its prelude: its messages are known by it even once the iframe is gone (a removed
    // frame has no contentWindow left to compare), and no other widget's page can read it
    const token = Array.from(crypto.getRandomValues(new Uint8Array(16)), (b) => b.toString(16).padStart(2, '0')).join('');
    frame.srcdoc = HTML_PRELUDE.replace('__PB_FRAME__', token) + (o.html || '');
    box.append(frame);
    const wantsSpectrum = o.spectrum === true;
    // Share Spectrum bars' capture keep-alive and visibility check so a Custom HTML widget counts only while on screen.
    const unwatchSpectrum = wantsSpectrum ? watchSpectrum(box, page) : null;
    const wantsObs = o.obs === true, controlsObs = wantsObs && o.obsControl === true;
    let lastObs = '', obsBusy = false, obsActs = 0;
    let loaded = false, lastSpecSent = -Infinity, lastSpecAt = null;
    let lastPush = null, lastOnline = null, wakeTimer = 0, touchedAt = -Infinity;
    const wake = (until) => {
      clearTimeout(wakeTimer);
      if (gone || pages[curPage] !== page) return;
      if (frameTapped() && performance.now() - touchedAt < HTML_WAKE_TOUCH_MS) wakeComputer();
      else if (performance.now() < until) wakeTimer = setTimeout(wake, 100, until);
    };
    const sendOnline = () => {
      if (online == null || online === lastOnline || !frame.contentWindow) return;
      frame.contentWindow.postMessage({ phonebox: 'data', kind: 'online', value: online }, '*');
      if (loaded) lastOnline = online;
    };
    const send = (kind) => {
      if (D[kind] == null) return;
      try {
        if (kind !== 'push') { frame.contentWindow?.postMessage({ phonebox: 'data', kind, value: D[kind] }, '*'); return; }
        if (!frame.contentWindow) return;
        // Scripts can listen before the frame's images finish loading. Do not retain a baseline
        // until load: a full snapshot repairs anything sent before the listener existed.
        if (!loaded) { frame.contentWindow.postMessage({ phonebox: 'data', kind, value: D.push }, '*'); return; }
        // Push events replace individual items in place. Remember the references, not their (possibly large)
        // data. A single changed/deleted item needs only that item; a reload or multi-key catch-up gets a snapshot.
        const next = new Map(Object.entries(D.push));
        let delta = null, changes = 0;
        if (lastPush) {
          for (const [key, item] of next) if (lastPush.get(key) !== item) { delta = { key, item }; changes++; }
          for (const key of lastPush.keys()) if (!next.has(key)) { delta = { key, item: null }; changes++; }
          if (changes === 0) {
            frame.contentWindow.postMessage({ phonebox: 'data', kind, unchanged: true }, '*');
            return;
          }
        }
        const msg = changes === 1 ? { phonebox: 'data', kind, delta } : { phonebox: 'data', kind, value: D.push };
        frame.contentWindow.postMessage(msg, '*');
        lastPush = next;
      } catch (_) {}
    };
    const sendSpectrum = () => {
      if (!wantsSpectrum || !loaded || !D.spectrum || !spectrumShown(box, page)) return;
      if (D.spectrumAt == null || Date.now() - D.spectrumAt > FRAME_GRACE || D.spectrumAt === lastSpecAt) return;
      const now = performance.now();
      if (now - lastSpecSent < HTML_SPECTRUM_GAP) return;
      lastSpecSent = now;
      lastSpecAt = D.spectrumAt;
      send('spectrum');
    };
    const sendObs = async () => {
      if (!wantsObs || !loaded || obsBusy || !spectrumShown(box, page)) return;
      obsBusy = true;
      let value;
      try { value = await api('/controls/obs', 'GET', 20000); }
      catch (_) { value = { connected: false, error: 'PhoneBox did not answer' }; }
      finally { obsBusy = false; }
      const text = JSON.stringify(value);
      if (gone || text === lastObs || !frame.contentWindow || !spectrumShown(box, page)) return;
      lastObs = text;
      frame.contentWindow.postMessage({ phonebox: 'data', kind: 'obs', value }, '*');
    };
    // The page gets an answer to every call, also one that was not allowed: its promise never stays open.
    const actObs = async (m) => {
      const answer = (value) => { if (!gone) frame.contentWindow?.postMessage({ phonebox: 'acted', act: m.act, answer: value }, '*'); };
      const refuse = (error) => answer({ ok: false, error });
      if (!controlsObs) return refuse('Control OBS is off in the widget\'s settings');
      if (!spectrumShown(box, page)) return refuse('The widget is not on screen');
      if (typeof m.action !== 'string' || !/^[a-z-]{1,20}$/.test(m.action)) return refuse('This OBS control is unavailable');
      if (obsActs >= HTML_OBS_ACTS) return refuse('Too many OBS actions at once');
      const args = {};
      if (typeof m.id === 'string' || typeof m.id === 'number') args.id = m.id;
      if (typeof m.value === 'number' && Number.isFinite(m.value)) args.value = Math.round(m.value);
      if (typeof m.enabled === 'boolean') args.enabled = m.enabled;
      obsActs++;
      try {
        const r = await api('/controls/obs/' + m.action + '?' + new URLSearchParams(args), 'POST', 20000);
        answer(r?.ok === true ? { ok: true } : { ok: false, error: r?.error || 'This OBS control is unavailable' });
      } catch (_) { refuse('PhoneBox did not answer'); }
      finally { obsActs--; sendObs(); }
    };
    frame.addEventListener('load', () => {
      loaded = true;
      lastObs = '';
      lastPush = null; // a new frame has no prior push data
      lastOnline = null;
      sendOnline();
      HTML_KINDS.forEach(send);
      sendSpectrum();
      sendObs();
    });
    let gone = false;
    const onMsg = (e) => {
      if (!e.data || (e.source !== frame.contentWindow && e.data.frame !== token)) return;
      const m = e.data;
      if (gone && !(m.phonebox === 'run' && 'value' in m)) return;
      // The WindowProxy survives a reload. Seed the new listener before images finish loading.
      // A ready message may itself arrive after load, so don't roll back the load flag.
      if (m.phonebox === 'ready' && e.source === frame.contentWindow && m.frame === token && loaded) {
        lastPush = null;
        lastOnline = null;
        lastObs = '';
        send('push');
        sendOnline();
      }
      if (m.phonebox === 'run' && (cfg.shortcuts || []).some((s) => s.id === m.id)) {
        if (!('value' in m)) { haptic(); api('/run/' + encodeURIComponent(m.id), 'POST', 5000).catch(() => toast(t('panel.pcNoAnswer'), 'err')); }
        else if (typeof m.value === 'number' && Number.isFinite(m.value)) runValue(m.id, m.value, m.asked);
      }
      if (m.phonebox === 'goto') gotoPageRef(m.page);
      if (m.phonebox === 'obs' && e.source === frame.contentWindow && m.frame === token) actObs(m);
      // in a Smart Stack: show this card while its page asks (#1491); anywhere else the call does nothing
      if (m.phonebox === 'attention' && !gone) attention?.(m.on === true);
      // a touch inside the frame (#1015), at most one a second: only while this widget's page is the one on screen
      if (m.phonebox === 'touch' && pages[curPage] === page) { touchedAt = performance.now(); noteFrameTouch(); }
      if (m.phonebox === 'wake' && o.wake === true) wake(performance.now() + HTML_WAKE_WAIT_MS);
      // a sideways swipe inside the frame, which the pager never sees: only with the widget's option on, and only from the
      // page on screen
      if (m.phonebox === 'swipe' && o.swipe === true && (m.dir === 1 || m.dir === -1) && pages[curPage] === page) frameSwipe(m.dir);
    };
    window.addEventListener('message', onMsg);
    return {
      needs: [...HTML_KINDS, ...(wantsSpectrum ? ['spectrum'] : []), ...(wantsObs ? ['tick'] : [])],
      update(kind) {
        if (kind === 'spectrum') sendSpectrum();
        else if (kind === 'tick') sendObs();
        else if (HTML_KINDS.includes(kind)) { if (kind === 'state') sendOnline(); send(kind); }
      },
      // a moment more for the value a removed frame sends as it unloads
      destroy() { gone = true; clearTimeout(wakeTimer); unwatchSpectrum?.(); setTimeout(() => window.removeEventListener('message', onMsg), 1000); },
    };
  },
};

// A Home Assistant dashboard as it is: the phone opens the server itself (the address in Settings › General, or the
// widget's own). Until the server answers, the widget says so and keeps trying; when it answers again after an outage,
// the page is reloaded. Without an address of its own the widget tries the one from Settings first, then the IP
// addresses the computer found for a .local name: the computer may be on another network than the phone, so the first
// one that answers is used.
// Sign-in is Home Assistant's own: its sign-in page shows in the frame once (or a trusted network skips it), and Home
// Assistant keeps the session in the frame's own storage. The token from Settings › General stays on the computer.
// "kiosk" adds ?kiosk, which kiosk-mode (a Home Assistant add-on) reads to hide the header and the sidebar in this
// frame only; without kiosk-mode it does nothing.
const HA_DASH_PATH = /^[\w.~-]+(\/[\w.~-]+)*$/;
// A dashboard that is open when the panel builds its pages again (the phone turned upright or back, a page or the
// language changed) moves to the new widget instead of loading and signing in again: destroy() parks its frame, and
// the widget built for the same place takes it. moveBefore() moves a frame without reloading it (Chromium 133 and
// later); a WebView without it loads the dashboard again, as before.
const haParked = new Map(); // "page id / widget id" -> { frame, shown, due, down }
let haParking = null;
const framesMove = typeof Element !== 'undefined' && typeof Element.prototype.moveBefore === 'function';

W.hadash = {
  needs: [],
  create(box, { o, page, w }) {
    if (o.transparent !== false) box.classList.add('bare-html');
    const own = httpUrl(o.address);
    // read on each check: the other addresses of a .local name may change without the page being built again
    const addresses = () => [...new Set((own ? [own] : [cfg.homeAssistant?.url, ...(cfg.homeAssistant?.alternatives || [])])
      .map(httpUrl).filter(Boolean).map((b) => b.replace(/\/+$/, '')))];
    const message = (text) => box.replaceChildren(h('div', 'empty', text));
    if (!addresses().length) { message(t('w.hadash.setup')); return { update() {}, destroy() {} }; }
    if (!webPagesAllowed) { message(tp('A web page needs Android 7 or later')); return { update() {}, destroy() {} }; }
    const path = String(o.dashboard || '').trim().replace(/^\/+|\/+$/g, '');
    const dashboard = '/' + (HA_DASH_PATH.test(path) ? path : 'lovelace');
    // ?kiosk asks kiosk-mode to hide Home Assistant's header and sidebar
    const query = o.kiosk !== false ? '?kiosk' : '';
    // a no-cors request: it fails only when the server cannot be reached, which is all this needs to know
    const answers = async (base) => {
      const abort = new AbortController();
      const stop = setTimeout(() => abort.abort(), 8000);
      try { await fetch(base + '/manifest.json', { mode: 'no-cors', cache: 'no-store', signal: abort.signal }); return true; } catch (_) { return false; } finally { clearTimeout(stop); }
    };
    let frame = null, shown = '', down = false, timer = 0, gone = false, due = 0;
    // Home Assistant is asked only while the widget is on screen (not on a neighbouring page, a Smart Stack card that
    // isn't showing or with the app in the background); it catches up within a second of showing. A dashboard
    // already open stays loaded, so that going back to the page does not sign in and load it again.
    const visible = () => box.isConnected && !document.hidden && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    const check = async () => {
      if (gone) return;
      if (!visible() || Date.now() < due) { timer = setTimeout(check, 1000); return; }
      // the address in use first while it is still one to try, then the others in order
      let up = '';
      const bases = addresses();
      for (const base of bases.includes(shown) ? [shown, ...bases.filter((b) => b !== shown)] : bases) {
        if (await answers(base)) { up = base; break; }
        if (gone) return;
      }
      if (gone) return;
      if (up && (!frame || down || up !== shown)) { box.replaceChildren(); frame = webFrame(box, up + dashboard + query); shown = up; }
      else if (!up && !frame) message(t('w.hadash.offline'));
      down = !up;
      due = Date.now() + (up ? 60000 : 15000);
      timer = setTimeout(check, 1000);
    };
    const parkKey = framesMove && page?.id != null && w?.id != null ? page.id + ' / ' + w.id : '';
    const parked = parkKey ? haParked.get(parkKey) : null;
    if (parked) {
      // after the build: the new box is in the page by then. The frame stays parked until a widget takes it, so a
      // widget built and destroyed again in the same build leaves it for the one that follows.
      queueMicrotask(() => {
        if (haParked.get(parkKey) !== parked || gone || frame || !box.isConnected) return;
        haParked.delete(parkKey);
        const same = parked.frame.getAttribute('src') === parked.shown + dashboard + query && addresses().includes(parked.shown);
        try {
          if (!same) throw new Error('not taken');
          box.replaceChildren();
          box.classList.add('url-html');
          box.moveBefore(parked.frame, null);
          // down too: a dashboard parked during an outage still loads again when its server answers
          frame = parked.frame; shown = parked.shown; due = parked.due; down = parked.down;
        } catch (_) { parked.frame.remove(); }
      });
    }
    check();
    return {
      update() {},
      destroy() {
        gone = true; clearTimeout(timer);
        if (!parkKey || !frame?.isConnected) return;
        if (!haParking?.isConnected) { haParking = h('div', 'ha-parking'); haParking.hidden = true; document.body.append(haParking); }
        try { haParking.moveBefore(frame, null); } catch (_) { return; }
        const entry = { frame, shown, due, down };
        haParked.set(parkKey, entry);
        // not taken by the build that follows (the widget or its page is gone): let it go
        setTimeout(() => { if (haParked.get(parkKey) === entry) { haParked.delete(parkKey); frame.remove(); } }, 0);
      },
    };
  },
};

// Battery levels of the PC's wireless devices (agent: BatteryMonitor) and, optionally, the panel phone itself.
export const BAT_ICONS = { headphones: '🎧', mouse: '🖱️', keyboard: '⌨️', controller: '🎮', laptop: '💻', pen: '🖊️', phone: '📱', other: '🔋' };
function panelBattery() {
  if (!bridge) return null;
  try {
    const b = JSON.parse(bridge.battery());
    if (b.level >= 0) return { name: tp('This phone'), level: b.level, kind: 'phone', charging: b.plugged };
  } catch (_) {}
  return null;
}

const batteryColor = (level, low) => level <= low ? '#ef4444' : level <= low * 2 ? '#f59e0b' : '#22c55e';

function batteryGauge(box, o, low) {
  const selected = o.device;
  const phone = selected === 'phone';
  if (!phone && (!selected?.id || !selected.name || !selected.kind)) {
    box.append(h('div', 'empty', t('s.batteries.choose')));
    return { update() {} };
  }
  const name = phone ? tp('This phone') : selected.name;
  const kind = phone ? 'phone' : selected.kind;
  const picture = h('div', 'bt-picture', emo(BAT_ICONS[kind] || '🔋'));
  const pct = h('b', 'bt-pct');
  const dial = h('div', 'g-dial', h('div', 'g-val', picture, pct));
  const label = h('div', 'bt-name', name);
  label.title = name;
  dial.setAttribute('role', 'img');
  box.append(h('div', 'bt-single', dial, label));
  if (typeof o.picture === 'string' && /^[a-f0-9]{64}$/.test(o.picture)) {
    loadPanelPicture(picture, API + '/shortcuts/icon?output=true&id=' + o.picture, img => {
      img.alt = '';
      picture.replaceChildren(img);
    });
  }
  let last;
  const render = device => {
    const level = device?.level;
    const available = Number.isFinite(level) && level >= 0 && level <= 100;
    const charging = available && device.charging;
    const key = available ? level + ':' + charging : 'missing';
    if (last === key) return;
    last = key;
    dial.classList.toggle('missing', !available);
    dial.style.setProperty('--qc', available ? batteryColor(level, low) : 'transparent');
    if (dial.firstElementChild.tagName === 'svg') dial.firstElementChild.remove();
    dial.insertAdjacentHTML('afterbegin', ringSvg(available ? level : 0)); // numbers only
    pct.replaceChildren(charging ? emo('⚡') : '', available ? level + '%' : '—');
    dial.setAttribute('aria-label', name + ' · ' + (available ? level + '%' : t('s.js.unavailable')));
  };
  render(null);
  const update = every(20_000, async () => {
    let devices;
    try { devices = (await api('/batteries?individual=true')).devices; } catch (_) {}
    // A sleeping device must not show another device's charge or a stale reading.
    const matches = devices?.filter(d => d.id === selected.id);
    render(matches?.length === 1 ? matches[0] : null);
  });
  return { update: phone ? () => render(panelBattery()) : update };
}

W.batteries = {
  needs: ['tick'],
  create(box, { o }) {
    const low = +o.low || 20;
    if (o.layout === 'single') return batteryGauge(box, o, low);
    let data = null, lastKey = '';
    const list = h('div', 'bt-list');
    box.append(h('div', 'w-title', o.title || en('Batteries')), list);
    const load = async () => { try { data = await api('/batteries'); } catch (_) {} };
    const render = () => {
      const devices = [...(data?.devices || [])];
      const phone = o.phone !== false && panelBattery();
      if (phone) devices.push(phone);
      const loading = !data && !devices.length;
      const key = JSON.stringify([loading, devices, box.clientHeight]);
      if (key === lastKey) return;
      lastKey = key;
      if (loading) { list.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!devices.length) { list.replaceChildren(h('div', 'empty', tp('No wireless devices report a battery level'))); return; }
      // Keep the bars aligned and reserve room for a bolt only while a displayed device is charging.
      list.classList.toggle('has-charging', devices.some(d => d.charging));
      list.replaceChildren(...devices.map((d) => {
        const col = batteryColor(d.level, low);
        const row = h('div', 'bt-row' + (d.level <= low ? ' low' : ''),
          h('span', 'bt-ico', emo(BAT_ICONS[d.kind] || '🔋')),
          h('span', 'bt-name', d.name),
          h('span', 'bt-bar', h('i')),
          h('b', 'bt-pct', d.charging ? emo('⚡') : '', d.level + '%'));
        row.style.setProperty('--c', col);
        row.style.setProperty('--v', d.level / 100);
        return row;
      }));
    };
    const tick = every(20_000, async () => { await load(); render(); });
    return { update: () => { tick(); render(); } };
  },
};

// OBS Studio: live / recording state with timers, the current scene, and (when allowed) buttons and scene switching.
W.obs = {
  needs: ['tick'],
  create(box, { o }) {
    let data = null, lastKey = '', fetchedAt = 0, busy = null;
    const load = async () => { try { data = await api('/obs'); fetchedAt = Date.now(); } catch (_) {} };
    const dur = (ms) => { const s = Math.floor(ms / 1000); return (s >= 3600 ? Math.floor(s / 3600) + ':' : '') + pad(Math.floor(s / 60) % 60) + ':' + pad(s % 60); };
    const act = async (action, scene) => {
      haptic();
      busy = action + (scene || ''); render(true);
      try {
        const r = await fetch(`${API}/obs/${action}` + (scene ? '?scene=' + encodeURIComponent(scene) : ''), { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
        if (!r.ok) toast((await r.json().catch(() => ({}))).error || tp('OBS did not do it'), 'err');
      } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); }
      setTimeout(async () => { await load(); busy = null; render(true); }, 600);
    };
    const render = (force = false) => {
      const s = data?.snapshot;
      const since = Date.now() - fetchedAt; // timers keep running between polls
      const key = JSON.stringify([data, busy, Math.floor(Date.now() / 1000), box.clientHeight]);
      if (!force && key === lastKey) return;
      lastKey = key;
      if (!data) { box.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!data.enabled) { box.replaceChildren(h('div', 'w-title', en('OBS')), h('div', 'empty', tp('Turn on OBS in Settings › General'))); return; }
      if (!s.connected) { box.replaceChildren(h('div', 'w-title', en('OBS')), h('div', 'empty', s.error || t('panel.connecting'))); return; }
      const ctl = data.control;
      const pill = (on, label, cls, time, action) => {
        const el = h('div', 'obs-pill ' + cls + (on ? ' on' : '') + (ctl ? ' can' : '') + (busy === action ? ' busy' : ''), h('span', 'obs-led'), h('b', null, label), h('span', 'obs-time', on ? dur(time + since) : 'off'));
        if (ctl) el.addEventListener('click', () => act(action));
        return el;
      };
      const recLabel = s.recordPaused ? tp('PAUSED') : 'REC';
      const kids = [
        h('div', 'obs-top', pill(s.streaming, 'LIVE', 'live', s.streamMs, 'stream'), pill(s.recording, recLabel, 'rec', s.recordPaused ? s.recordMs - since : s.recordMs, 'record')),
        h('div', 'obs-scene', h('span', null, tp('Scene')), h('b', null, s.scene || '—'),
          s.micMuted != null ? h('span', 'obs-mic' + (s.micMuted ? ' muted' : ''), emo(s.micMuted ? '🔇' : '🎙️')) : null),
      ];
      if (o.scenes !== false && s.scenes.length) {
        kids.push(h('div', 'obs-scenes', ...s.scenes.map((name) => {
          const b = h('button', 'obs-sc' + (name === s.scene ? ' cur' : '') + (busy === 'scene' + name ? ' busy' : ''), name);
          if (ctl && name !== s.scene) b.addEventListener('click', () => act('scene', name));
          return b;
        })));
      }
      box.replaceChildren(...kids);
      const mic = box.querySelector('.obs-mic');
      if (mic && ctl) mic.addEventListener('click', (e) => { e.stopPropagation(); act('mic'); });
    };
    const tick = every(2000, async () => { await load(); render(); });
    return { update: () => { tick(); render(); } };
  },
};

// ---- Discord "side by side" layout ----------------------------------------------------------------------------
const dcImg = (kind, id, hash) => `${API}/discord/img?kind=${kind}&id=${encodeURIComponent(id)}&hash=${encodeURIComponent(hash)}`;
// a round logo: the image once it has loaded, the first letter until then (and when there is no image)
const dcIco = (src, name, cls) => {
  const w = h('span', cls, (name || '?').trim().charAt(0).toUpperCase() || '?');
  if (src) { const im = new Image(); im.alt = ''; im.onload = () => w.replaceChildren(im); im.src = src; }
  return w;
};
const dcGid = (c) => c.guildId || c.guild || 'other';
// servers picked or joined lately, newest first: the focus layout shows them next to the server switcher
const dcRecent = (gid) => { if (gid) store.set('dc-recent', [gid, ...store.get('dc-recent', []).filter((g) => g !== gid)].slice(0, 6)); return store.get('dc-recent', []); };
// Discord mutes the microphone while you are deafened, so the mic shows off then too
const dcCall = (kind, s) => {
  const on = kind === 'mute' ? s.muted || s.deafened : kind === 'deafen' ? s.deafened : false;
  const ic = kind === 'mute' ? (on ? 'mic-off' : 'mic') : kind === 'deafen' ? (on ? 'headphone-off' : 'headphones') : 'log-out';
  const label = t(kind === 'mute' ? (on ? 'w.discord.micOff' : 'w.discord.mic') : kind === 'deafen' ? (on ? 'w.discord.soundOff' : 'w.discord.sound') : 'w.discord.leave');
  return { on, ic, label };
};
// A voice action, with a deadline over the request and its answer: a stalled one must not leave the buttons busy. It is
// never sent again by itself (it toggles); the caller reads the state afresh instead.
const dcPost = async (path) => {
  const ctl = new AbortController();
  let timer;
  const deadline = new Promise((_, fail) => { timer = setTimeout(() => { ctl.abort(); fail(new Error('timeout')); }, 8000); });
  try {
    await Promise.race([deadline, (async () => {
      const r = await fetch(`${API}/discord/${path}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS, signal: ctl.signal });
      if (!r.ok) toast((await r.json().catch(() => ({}))).error || t('w.discord.failed'), 'err');
    })()]);
  } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); } finally { clearTimeout(timer); }
};
// what the agent's share error codes mean (DiscordShareError.Code)
const DC_SHARE_ERRORS = { off: 'w.discord.shareOff', notAllowed: 'w.discord.shareApprove', unknown: 'w.discord.shareUnknown', noCall: 'w.discord.shareJoin',
  sharing: 'w.discord.shareAlready', gone: 'w.discord.shareGone', notDirect: 'w.discord.shareNotDirect' };
// Start ("app" with a pid, "pick" for Discord's own picker on the computer) or stop a share. Never sent twice by
// itself: the same command starts and stops.
const dcShareAct = async (action, pid) => {
  const ctl = new AbortController();
  let timer;
  const deadline = new Promise((_, fail) => { timer = setTimeout(() => { ctl.abort(); fail(new Error('timeout')); }, 12000); });
  try {
    await Promise.race([deadline, (async () => {
      const r = await fetch(`${API}/discord/share/${action}` + (pid ? '?pid=' + pid : ''), { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS, signal: ctl.signal });
      if (r.ok) return;
      const { code } = await r.json().catch(() => ({}));
      toast(t(DC_SHARE_ERRORS[code] || 'w.discord.failed'), 'err');
    })()]);
  } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); } finally { clearTimeout(timer); }
};
const dcLive = () => h('span', 'dcf-badge', t('w.discord.live'));
// what the agent's soundboard codes mean (PlaySoundAsync); 'refused' shows Discord's own words instead
const DC_SOUND_ERRORS = { off: 'w.discord.soundsControl', noCall: 'w.discord.soundsJoin', unknown: 'w.discord.failed', notConnected: 'panel.connecting' };
const dcVisible = (box, page) => box.isConnected && !document.hidden && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
// Tells the agent which servers' voice channels a widget shows (ids it listed), so it reads who is in them too
// (DiscordMonitor.Watch). Called only while the widget is on screen: sent on a change and renewed every 10 s, well
// within the 30 s the agent keeps a server, so a closed one (or a widget off screen) stops being read soon after.
// A failure costs only the counts on those channels.
const dcWatcher = () => {
  let last = '', at = 0;
  return (gids) => {
    // the agent keeps only ids it listed (a server without an id is grouped by name here and never asked for)
    const key = [...new Set(gids.filter(Boolean))].sort().map(encodeURIComponent).join(',');
    if (key === last && (!key || Date.now() - at < 10000)) return;
    last = key; at = Date.now();
    if (key) api('/discord/watch?guilds=' + key, 'POST', 5000).catch(() => {});
  };
};

// How many are in a voice channel: the people of a favourite, or the number the agent sends for a channel of a server
// that is only open here (DiscordFavorites.Shown). Null when nobody is in it or it was not read.
const dcCount = (c) => {
  const n = c.people?.length || c.count || 0;
  return n ? labelled(h('small', 'dc-count', '👥 ' + n), t('w.discord.inVoice', { n })) : null;
};

// The Discord widget's "side by side" layout (layout: focus), sized for a tablet or a large widget: on the left the server switcher (with the
// servers used lately), the channel you are in with who is there, and round call buttons (mic, sound, screen share,
// chat, leave); on the right tabs for the chosen server's voice channels, the chat and the screen share. Uses the same
// agent endpoints as the list layout.
const dcFocus = {
  create(box, { o, page }) {
    box.classList.add('dcf');
    let data = null, lastKey = '', busy = null;
    let sel = null, picking = false, seenChannel = null, lastView = '';
    let tab = 'chan', share = null, shareBusy = null, shareWaiting = 0, shareNext = 0;
    let chat = null, chatPick = false, pickGuild = null, chatAsked = 0, chatWaiting = 0, chatNext = 0;
    let sounds = null, soundBusy = null, soundsAsked = 0, soundsWaiting = 0, soundsNext = 0, soundsFor;
    const watch = dcWatcher();
    const load = async () => { try { data = await api('/discord'); } catch (_) {} };
    const act = async (action, channel) => {
      if (busy) return; // one press at a time: a double tap must not toggle twice
      haptic();
      busy = action + (channel || ''); render(true);
      await dcPost(action + (channel ? '?channel=' + encodeURIComponent(channel) : ''));
      await new Promise((done) => setTimeout(done, 600));
      await load(); busy = null; render(true);
    };
    // The state is asked for beside the window list: an answer older than one already used is dropped, and a state-only
    // answer keeps the list it doesn't carry.
    let shareAsked = 0, shareUsed = 0;
    const loadShare = async (apps) => {
      const n = ++shareAsked;
      shareWaiting++;
      try {
        const r = await api('/discord/share' + (apps ? '?apps=true' : ''), undefined, 8000);
        if (n > shareUsed) {
          shareUsed = n;
          // an app list that comes back after the share tab was left keeps only the state: no name, no apps
          share = apps && tab === 'share' ? r : { ...r, name: apps ? null : r.name, apps: apps ? null : share?.apps ?? null };
        }
      } catch (_) {} finally { shareWaiting--; }
    };
    const loadChat = async () => {
      const n = ++chatAsked; // only the newest answer counts: an older one may be for another server or channel
      const forGuild = chatPick ? pickGuild : null;
      chatWaiting++;
      try {
        const c = await api('/discord/chat' + (chatPick ? '?picker=true' + (pickGuild ? '&guild=' + encodeURIComponent(pickGuild) : '') : ''), undefined, 8000);
        if (n === chatAsked) chat = { ...c, forGuild };
      } catch (_) {} finally { chatWaiting--; }
    };
    // The soundboard: only asked for while its tab is on screen (the agent reads Discord only while you are in a voice
    // channel, and keeps the list a little while)
    const loadSounds = async () => {
      const n = ++soundsAsked;
      soundsWaiting++;
      try {
        const r = await api('/discord/sounds', undefined, 8000);
        if (n === soundsAsked && tab === 'sounds') sounds = r;
      } catch (_) {} finally { soundsWaiting--; }
    };
    const openTab = (to) => {
      // leaving the share view: the shared app's name and the window list are not kept around
      if (tab === 'share' && to !== 'share' && share) share = { ...share, name: null, apps: null };
      tab = to; picking = false; chatPick = false; pickGuild = null;
      if (to === 'sounds') { sounds = null; soundsNext = Date.now() + 10000; soundsFor = data?.snapshot?.channelId || null; loadSounds().then(() => render(true)); }
      if (to === 'chat') { chat = null; loadChat().then(() => render(true)); }
      if (to === 'share') loadShare(true).then(() => render(true));
      render(true);
    };
    const shareAct = async (action, pid) => {
      if (shareBusy) return;
      haptic();
      shareBusy = action + (pid || ''); render(true);
      await dcShareAct(action, pid);
      shareBusy = null;
      // the window list only while the share tab is on screen; off screen the next visit asks for it
      await loadShare(tab === 'share' && visible());
      render(true);
    };
    const chooseChat = async (channel) => {
      haptic();
      chatPick = false; pickGuild = null;
      try { await api('/discord/chat/choose?channel=' + encodeURIComponent(channel), 'POST', 5000); } catch (_) { toast(t('w.discord.failed'), 'err'); }
      // reading marks the messages seen: only while the chat is on screen; otherwise the poll reads it on return
      if (tab === 'chat' && visible()) await loadChat();
      render(true);
    };
    const when = (ms) => {
      if (!ms) return '';
      const d = wallTime(ms), now = wallNow();
      const time = d.toLocaleTimeString(LOCALE, { hour: '2-digit', minute: '2-digit' });
      return d.toDateString() === now.toDateString() ? time : d.toLocaleDateString(LOCALE, { day: 'numeric', month: 'short' }) + ' ' + time;
    };
    const note = (text) => h('div', 'dcf-note', text);
    // One sound at a time; Discord's own refusal (its cooldown, Nitro for another server's sound) is shown as it says it
    const playSound = async (snd) => {
      if (soundBusy) return;
      haptic();
      soundBusy = snd.id + ':' + (snd.guildId || ''); render(true);
      const ctl = new AbortController();
      const timer = setTimeout(() => ctl.abort(), 8000);
      try {
        const r = await fetch(`${API}/discord/sound?id=${encodeURIComponent(snd.id)}` + (snd.guildId ? '&guild=' + encodeURIComponent(snd.guildId) : ''),
          { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS, signal: ctl.signal });
        if (!r.ok) {
          const { code, error } = await r.json().catch(() => ({}));
          toast(code === 'refused' && error ? error : t(DC_SOUND_ERRORS[code] || 'w.discord.failed'), 'err');
          if (code === 'unknown' || code === 'noCall') await loadSounds();
        }
      } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); } finally { clearTimeout(timer); }
      soundBusy = null; render(true);
    };
    const visible = () => dcVisible(box, page);
    // Who is speaking changes several times a second: that only moves the ring on the chips already drawn.
    const rings = new Map();
    const ring = () => { for (const m of data?.snapshot?.members || []) rings.get(m.id)?.classList.toggle('speaking', !!m.speaking); };

    const chatPanel = () => {
      const c = chat;
      if (!c) return [note(t('w.loading'))];
      if (!c.enabled) return [note(t('w.discord.chatOff'))];
      if (!c.ready) return [note(c.error || t('w.discord.chatApprove'))];
      const head = h('button', 'dcf-pick' + (chatPick ? ' open' : ''), icon(c.voice ? 'volume-2' : 'hash'),
        h('span', null, c.channel ? (c.voice ? t('w.discord.voiceChat') + ' · ' : '') + (c.channel.name || '') : t('w.discord.pickChannel')), icon('chevron-down'));
      head.addEventListener('click', () => { haptic(); chatPick = !chatPick; pickGuild = null; loadChat().then(() => render(true)); render(true); });
      const bar = h('div', 'dcf-chatbar', head, h('span', 'dcf-ro', t('w.discord.readOnly')));
      if (data?.widgetControl && c.channel) {
        const open = labelled(h('button', 'dcf-open', icon('external-link'), h('span', null, t('w.discord.openInDiscord'))), t('w.discord.openInDiscord'));
        open.addEventListener('click', async () => { haptic(); try { await api('/discord/chat/open', 'POST', 5000); } catch (_) { toast(t('w.discord.failed'), 'err'); } });
        bar.append(open);
      }
      if (chatPick) {
        const rows = [];
        const dot = (on) => (on ? h('span', 'dcf-dot') : null);
        if (!pickGuild) {
          const v = h('button', 'dcf-prow' + (c.voice ? ' cur' : ''), icon('volume-2'), h('span', null, t('w.discord.voiceChat') + (c.callName ? ': ' + c.callName : '')));
          v.addEventListener('click', () => chooseChat('voice'));
          rows.push(v);
          for (const g of c.servers || []) {
            const b = h('button', 'dcf-prow', dcIco(g.icon && dcImg('guild', g.id, g.icon), g.name, 'dcf-av'), h('span', null, g.name), dot(g.unread), icon('chevron-right'));
            b.addEventListener('click', () => { haptic(); pickGuild = g.id; loadChat().then(() => render(true)); render(true); });
            rows.push(b);
          }
        } else {
          const back = h('button', 'dcf-prow back', icon('arrow-left'), h('span', null, (c.servers || []).find((g) => g.id === pickGuild)?.name || ''));
          back.addEventListener('click', () => { haptic(); pickGuild = null; render(true); });
          rows.push(back);
          // until the answer for this server is in, another server's channels must not show under its name
          const channels = c.forGuild === pickGuild ? c.channels : null;
          if (!channels) rows.push(note(t('w.loading')));
          for (const ch of channels || []) {
            const b = h('button', 'dcf-prow' + (!c.voice && c.channel?.id === ch.id ? ' cur' : ''), icon('hash'), h('span', null, ch.name), dot(ch.unread));
            b.addEventListener('click', () => chooseChat(ch.id));
            rows.push(b);
          }
        }
        return [bar, h('div', 'dcf-plist', ...rows)];
      }
      if (!c.channel) return [bar, note(t('w.discord.pickChannel'))];
      if (c.picker) return [bar, note(t('w.loading'))]; // the picker just closed: its answer holds no messages
      const msgs = c.messages || [];
      const list = h('div', 'dcf-msgs', ...msgs.map((m, i) => {
        const same = i > 0 && msgs[i - 1].authorId === m.authorId && m.ts - msgs[i - 1].ts < 5 * 60000;
        const name = h('b', null, m.author + (m.bot ? ' 🤖' : ''));
        if (m.color) name.style.color = m.color;
        const extra = [m.attachments ? '📎 ' + m.attachments : '', !m.text && m.embed ? '🔗 ' + m.embed : ''].filter(Boolean).join(' · ');
        return h('div', 'dcf-msg' + (same ? ' cont' : ''), same ? h('span', 'dcf-mgap') : dcIco(m.avatar && m.authorId && dcImg('user', m.authorId, m.avatar), m.author, 'dcf-mav'),
          h('div', 'dcf-mb', same ? null : h('div', 'dcf-who', name, h('small', null, when(m.ts))), m.text ? h('div', 'dcf-mt', m.text) : null, extra ? h('div', 'dcf-mx', extra) : null));
      }));
      if (!msgs.length) list.append(note(t('w.discord.noMessages')));
      return [bar, list];
    };

    const sharePanel = () => {
      const c = share;
      if (!c) return [note(t('w.loading'))];
      if (!c.enabled) return [note(t('w.discord.shareOff'))];
      if (!c.ready) return [note(c.refused ? t('w.discord.shareRefused') : c.error || t('w.discord.shareApprove'))];
      if (c.active === null) return [note(t('w.discord.shareUnknown'))];
      if (c.active) {
        const stop = h('button', 'dcf-stop' + (shareBusy === 'stop' ? ' busy' : ''), icon('screen-share-off'), h('span', null, t('w.discord.shareStop')));
        if (!shareBusy) stop.addEventListener('click', () => shareAct('stop')); else stop.disabled = true;
        return [h('div', 'dcf-livebox', dcLive(), h('div', 'dcf-lt', h('b', null, c.name ? t('w.discord.sharing', { name: c.name }) : t('w.discord.sharingNow'))), stop)];
      }
      const out = [];
      if (!c.inCall) out.push(note(t('w.discord.shareJoin')));
      const pick = h('button', 'dcf-pickpc' + (shareBusy === 'pick' ? ' busy' : ''), icon('monitor'), h('span', null, t('w.discord.sharePick')));
      if (c.inCall && !shareBusy) pick.addEventListener('click', () => shareAct('pick')); else pick.disabled = true;
      out.push(pick);
      if (c.apps?.length) {
        out.push(h('div', 'dcf-shint', t('w.discord.shareHint')));
        out.push(h('div', 'dcf-grid', ...c.apps.map((a) => {
          const b = h('button', 'dcf-app' + (shareBusy === 'app' + a.pid ? ' busy' : ''), h('span', 'dcf-appi', (a.name || '?').trim().charAt(0).toUpperCase()), h('span', null, a.name));
          if (c.inCall && !shareBusy) b.addEventListener('click', () => shareAct('app', a.pid)); else b.disabled = true;
          return b;
        })));
      }
      return out;
    };

    const soundsPanel = (servers, sname) => {
      const c = sounds;
      if (!c) return [note(t('w.loading'))];
      if (!c.ready) return [note(c.code === 'noCall' ? t('w.discord.soundsJoin') : c.code === 'unavailable' ? t('w.discord.soundsUnavailable') + (c.error ? ': ' + c.error : '')
        : c.code === 'off' ? t('w.discord.turnOn') : c.error || t('panel.connecting'))];
      if (!c.sounds?.length) return [note(t('w.discord.soundsNone'))];
      // Discord's own sounds first, then each server's, the server you are in before the others
      const here = data.snapshot?.channelId ? data.snapshot.channels.find((x) => x.id === data.snapshot.channelId)?.guildId : null;
      const groups = new Map();
      for (const snd of c.sounds) { const g = snd.guildId || ''; if (!groups.has(g)) groups.set(g, []); groups.get(g).push(snd); }
      const order = [...groups.keys()].sort((a, b) => (a !== '') - (b !== '') || (b === here) - (a === here));
      const out = c.control ? [] : [note(t('w.discord.soundsControl'))];
      for (const g of order) {
        out.push(h('div', 'dcf-cap', g ? (servers.has(g) ? sname(g) : t('w.discord.otherServer')) : 'Discord'));
        out.push(h('div', 'dcf-grid dcf-sounds', ...groups.get(g).map((snd) => {
          const key = snd.id + ':' + (snd.guildId || '');
          const b = h('button', 'dcf-snd' + (soundBusy === key ? ' busy' : ''), h('span', 'dcf-sndi', snd.emoji ? emo(snd.emoji) : icon('volume-2')), h('span', null, snd.name));
          if (c.control && !soundBusy) b.addEventListener('click', () => playSound(snd)); else b.disabled = true;
          return b;
        })));
      }
      return out;
    };

    const renderFocus = (s, ctl) => {
      const joinControl = data.joinControl ?? ctl;
      // screen share switched off (or the Discord widget's Control): nothing of it is kept, the shared app's name included
      if (!data.share) share = null;
      const servers = new Map();
      for (const c of s.channels) { const g = dcGid(c); if (!servers.has(g)) servers.set(g, []); servers.get(g).push(c); }
      const here = s.channelId ? s.channels.find((c) => c.id === s.channelId) : null;
      // Discord lists the channels one server at a time: until the one you are in has come in, it is looked for again
      if (s.channelId !== seenChannel && (here || !s.channelId)) {
        seenChannel = s.channelId;
        if (here) { sel = dcGid(here); dcRecent(sel); store.set('dc-last', { id: here.id }); }
      }
      if (!sel || !servers.has(sel)) sel = dcRecent().find((g) => servers.has(g)) || servers.keys().next().value || null;
      const sname = (gid) => servers.get(gid)?.[0]?.guild || t('w.discord.otherServer');
      const gico = (gid) => { const c = servers.get(gid)?.[0]; return dcIco(c?.guildIcon && c?.guildId && dcImg('guild', c.guildId, c.guildIcon), sname(gid), 'dcf-sico'); };
      const pick = (gid) => { haptic(); sel = gid; picking = false; dcRecent(gid); render(true); };
      const switcher = h('button', 'dcf-switch' + (picking ? ' open' : ''), sel ? gico(sel) : null, h('span', 'dcf-sname', sel ? sname(sel) : t('w.discord.servers')), icon('chevron-down'));
      // through openTab, so leaving the share tab for the server list drops the shared app's name and the app list too
      switcher.addEventListener('click', () => { haptic(); const open = !picking; openTab('chan'); picking = open; render(true); });
      const recents = dcRecent().filter((g) => g !== sel && servers.has(g)).slice(0, 3).map((g) => {
        const b = labelled(h('button', 'dcf-recent', gico(g)), sname(g));
        b.addEventListener('click', () => pick(g));
        return b;
      });
      const live = !!(s.channelId && share?.active);
      // Push to talk without a key in Discord: nobody hears you. Say so, as the list layout does, with the way back to
      // voice activity when the widget may switch the input mode.
      const ptt = () => {
        if (s.inputMode !== 'PUSH_TO_TALK' || s.pttKey) return null;
        const fix = joinControl ? h('button', 'dcf-warnbtn' + (busy === 'inputmode' ? ' busy' : ''), t('w.a.useVoiceActivity')) : null;
        if (fix) { if (!busy) fix.addEventListener('click', () => act('inputmode')); else fix.disabled = true; }
        return h('div', 'dcf-warn', h('span', null, t('w.discord.pttNoKey')), fix);
      };
      let mid;
      if (s.channelId) {
        mid = h('div', 'dcf-now', h('span', 'dcf-label', t('w.discord.voiceChannel'), live ? dcLive() : null), h('div', 'dcf-name', s.channelName || ''),
          h('div', 'dcf-chips', ...s.members.map((m) => {
            const chip = h('span', 'dcf-chip' + (m.speaking ? ' speaking' : '') + (m.deafened ? ' deaf' : m.muted ? ' muted' : ''),
              dcIco(m.avatar && dcImg('user', m.id, m.avatar), m.name, 'dcf-av'), h('span', null, m.name));
            rings.set(m.id, chip);
            return chip;
          })),
          live ? h('div', 'dcf-hint', share.name ? t('w.discord.sharing', { name: share.name }) : t('w.discord.sharingNow')) : null,
          ptt());
      } else {
        // only the id is kept on the phone; the name comes from the list Discord sends. Like the channel tiles, the way
        // back follows the Channels option.
        const lastId = store.get('dc-last', null)?.id;
        const last = o.channels !== false && lastId ? s.channels.find((c) => c.id === lastId) : null;
        const back = last ? h('button', 'dcf-back', icon('rotate-ccw'), h('span', null, t('w.discord.backTo', { name: last.name + (last.guild ? ' · ' + last.guild : '') }))) : null;
        if (back) { if (joinControl && !busy) back.addEventListener('click', () => act('join', last.id)); else back.disabled = true; }
        mid = h('div', 'dcf-empty', h('span', 'dcf-eico', icon('volume-x')), h('div', 'dcf-name', t('w.discord.notInChannel')),
          h('div', 'dcf-hint', t('w.discord.tapToJoin')), back);
      }
      const call = (kind) => {
        const { on, ic, label } = dcCall(kind, s);
        const b = labelled(h('button', `dcf-call ${kind}` + (on ? ' on' : '') + (busy === kind ? ' busy' : ''), h('span', 'dcf-disc', icon(ic)), h('span', 'dcf-cl', label)), label);
        if (ctl && !busy && (kind !== 'leave' || s.channelId)) b.addEventListener('click', () => act(kind)); else b.disabled = true;
        return b;
      };
      // Screen and Chat open their tab on the right; a second tap goes back to the channels
      const tabCall = (kind) => {
        const on = kind === 'share' && live;
        const label = t(kind === 'share' ? (on ? 'w.discord.live' : 'w.discord.screen') : 'w.discord.chat');
        const b = labelled(h('button', `dcf-call ${kind}` + (tab === kind ? ' sel' : '') + (on ? ' live' : ''),
          h('span', 'dcf-disc', icon(kind === 'share' ? 'screen-share' : 'message-square')), h('span', 'dcf-cl', label),
          kind === 'chat' && data.chatUnread && tab !== 'chat' ? h('span', 'dcf-dot') : null), kind === 'share' ? t('w.discord.share') : label);
        b.addEventListener('click', () => { haptic(); openTab(tab === kind ? 'chan' : kind); });
        return b;
      };
      const hasShare = !!data.share, hasChat = !!data.chat;
      if ((tab === 'share' && !hasShare) || (tab === 'chat' && !hasChat)) tab = 'chan';
      const calls = [call('mute'), call('deafen'), hasShare ? tabCall('share') : null, hasChat ? tabCall('chat') : null, call('leave')].filter(Boolean);
      // with the Channels option off there are no servers to pick, as in the list layout
      const showChannels = o.channels !== false;
      if (!showChannels) picking = false;
      const left = h('div', 'dcf-left', showChannels ? h('div', 'dcf-top', switcher, ...recents) : null, mid,
        h('div', 'dcf-calls' + (calls.length > 3 ? ' many' : ''), ...calls));
      // the soundboard plays in the voice channel you are in: its tab shows while you are in one
      const hasSounds = !!s.channelId;
      if (tab === 'sounds' && !hasSounds) tab = 'chan';
      const tabs = hasShare || hasChat || hasSounds ? h('div', 'dcf-tabs', ...[['chan', 'w.discord.channelsTab'], hasSounds && ['sounds', 'w.discord.soundsTab'], hasChat && ['chat', 'w.discord.chat'], hasShare && ['share', 'w.discord.share']]
        .filter(Boolean).map(([k, key]) => {
          const b = h('button', 'dcf-tab' + (tab === k ? ' on' : ''), t(key),
            (k === 'chat' && data.chatUnread && tab !== 'chat') || (k === 'share' && live) ? h('span', 'dcf-dot') : null);
          b.addEventListener('click', () => { haptic(); openTab(k); });
          return b;
        })) : null;
      let right;
      if (tab === 'chat') right = h('div', 'dcf-right chat', tabs, ...chatPanel());
      else if (tab === 'share') right = h('div', 'dcf-right', tabs, ...sharePanel());
      else if (tab === 'sounds') right = h('div', 'dcf-right', tabs, ...soundsPanel(servers, sname));
      else if (picking) {
        right = h('div', 'dcf-right', tabs, h('div', 'dcf-cap', t('w.discord.servers')), h('div', 'dcf-grid', ...[...servers.keys()].map((g) => {
          const b = h('button', 'dcf-srv' + (g === sel ? ' cur' : ''), gico(g), h('span', null, sname(g)));
          b.addEventListener('click', () => pick(g));
          return b;
        })));
      } else {
        // the channel you are in comes first
        const chans = showChannels ? [...(servers.get(sel) || [])].sort((a, b) => (b.id === s.channelId) - (a.id === s.channelId)) : [];
        right = h('div', 'dcf-right', tabs, showChannels ? h('div', 'dcf-cap', t('w.discord.channelsOf', { name: sel ? sname(sel) : '' })) : null,
          showChannels ? h('div', 'dcf-grid', ...chans.map((c) => {
            // how many are in it, when the agent read it (this server while it shows here, and the favourites)
            const b = h('button', 'dcf-chan' + (c.id === s.channelId ? ' cur' : '') + (busy === 'join' + c.id ? ' busy' : ''), icon('volume-2'), h('span', null, c.name),
              dcCount(c));
            if (joinControl && !busy && c.id !== s.channelId) b.addEventListener('click', () => act('join', c.id));
            return b;
          })) : null);
        if (o.notifications !== false && s.notifications?.length) {
          right.append(h('div', 'dcf-notes', ...s.notifications.slice(0, 4).map((n) => h('div', 'dcf-ntf', h('b', null, n.title), h('span', null, n.body)))));
        }
      }
      // keep the chat's place: follow new messages only when it was showing the newest ones
      const oldList = box.querySelector('.dcf-msgs');
      const stick = !oldList || oldList.scrollHeight - oldList.scrollTop - oldList.clientHeight < 40;
      const oldTop = oldList?.scrollTop ?? 0;
      // Almost any change redraws (a member muting, a notification): the scrolled places stay where they were, as long
      // as the same view is shown (another tab, or the server list, starts at the top).
      const view = tab + (picking ? ':servers' : '') + (chatPick ? ':picker:' + (pickGuild || '') : '');
      const places = view === lastView ? ['.dcf-wrap', '.dcf-right', '.dcf-plist'].map((q) => box.querySelector(q)?.scrollTop ?? 0) : [0, 0, 0];
      lastView = view;
      const wrap = h('div', 'dcf-wrap', left, right);
      box.replaceChildren(wrap);
      ['.dcf-wrap', '.dcf-right', '.dcf-plist'].forEach((q, i) => { const el = box.querySelector(q); if (el) el.scrollTop = places[i]; });
      const list = box.querySelector('.dcf-msgs');
      if (list) list.scrollTop = stick ? list.scrollHeight : oldTop;
    };

    const render = (force = false) => {
      const s0 = data?.snapshot;
      const quiet = s0?.members ? { ...data, snapshot: { ...s0, members: s0.members.map(({ speaking, ...m }) => m) } } : data;
      const key = JSON.stringify([quiet, busy, box.clientHeight, box.clientWidth, sel, picking, tab, share, shareBusy, tab === 'chat' ? chat : null, chatPick, pickGuild, tab === 'sounds' ? sounds : null, soundBusy]);
      if (!force && key === lastKey) { ring(); return; }
      lastKey = key;
      rings.clear();
      if (!data) { box.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!data.enabled) { box.replaceChildren(h('div', 'empty', t('w.discord.turnOn'))); return; }
      const s = data.snapshot;
      if (!s.connected) { box.replaceChildren(h('div', 'empty', s.error || t('panel.connecting'))); return; }
      renderFocus(s, data.control);
    };
    // In a channel the widget asks every 500 ms so the speaking ring follows the voice; otherwise every 2 s. Off screen
    // it doesn't ask at all, and catches up within 250 ms of showing.
    let next = 0, asking = false, shown = false;
    const poll = () => {
      const now = visible();
      if (now && !shown) next = 0;
      shown = now;
      if (asking || !now || Date.now() < next) return;
      asking = true;
      load().then(() => { asking = false; next = Date.now() + (data?.snapshot?.channelId ? 500 : 2000); render(); });
    };
    // the share state every 4 s while in a call (the Live badge), every 2 s with the window list while its tab is open
    const pollShare = () => {
      if (!data?.share || shareWaiting || shareBusy || !visible() || Date.now() < shareNext) return;
      if (tab !== 'share' && !data.snapshot?.channelId) { if (share?.active) { share = null; render(); } return; }
      shareNext = Date.now() + (tab === 'share' ? 2000 : 4000);
      loadShare(tab === 'share').then(() => render());
    };
    // the open chat every 2 s, only while its tab is on screen
    const pollChat = () => {
      if (tab !== 'chat' || chatWaiting || !visible() || Date.now() < chatNext) return;
      chatNext = Date.now() + 2000;
      loadChat().then(() => render());
    };
    // the sounds every 10 s while their tab is on screen (the agent keeps Discord's list for 30 s), and at once when the
    // channel you are in changes; off the tab nothing is asked and the list is dropped
    const pollSounds = () => {
      if (tab !== 'sounds') { sounds = null; return; }
      if (soundsWaiting || soundBusy || !visible()) return;
      const channel = data?.snapshot?.channelId || null;
      if (channel === soundsFor && Date.now() < soundsNext) return;
      soundsFor = channel; soundsNext = Date.now() + 10000;
      loadSounds().then(() => render());
    };
    // 'fast' (every 250 ms) drives the asking; 'tick' (every second) also redraws when the widget's size changes
    return { update: (kind) => {
      poll(); pollShare(); pollChat(); pollSounds();
      if (kind !== 'fast') render();
      if (!data?.snapshot?.connected) return;
      // the chosen server's voice channels are on screen: the agent reads who is in them too
      if (visible()) watch(tab === 'chan' && !picking && sel && o.channels !== false ? [sel] : []);
      // the request is for a Discord widget on the page itself, not a Smart Stack card (as in the list layout)
      const to = box.closest('.stack-item') ? null : dcTake(page, visible());
      if ((to === 'share' && data.share) || (to === 'chat' && data.chat)) openTab(to);
    } };

  },
};

// ---- Discord current-channel bar ---------------------------------------------------------------------------------
// The bar asks the Discord widget to open a tab: go to the first page that holds one; only a Discord widget on that
// page picks the request up, once it is on screen. A Discord widget inside a Smart Stack is not looked for: the stack
// shows one card at a time, so the request could not say which.
let dcWant = null;
const dcOpen = (tab) => {
  // the first page whose own Discord widget is built on this screen: one on a tablet-only row is not built on a phone
  const sections = [...document.querySelectorAll('#pager > .page')];
  const target = pages[sections.findIndex((sec) => [...sec.querySelectorAll('.w-discord')].some((el) => !el.closest('.stack-item')))];
  if (!target) { toast(t('w.discord.addWidget'), 'err'); return; }
  dcWant = { tab, page: target };
  gotoPageRef(pages.indexOf(target) + 1);
};
/** The tab the bar asked this widget to open, taken once: only on the page the request was for, and only once it shows. */
const dcTake = (page, shown) => {
  if (!dcWant || dcWant.page !== page || !shown) return null;
  const { tab } = dcWant;
  dcWant = null;
  return tab;
};

// The voice channel you are in as a bar any page can hold: the channel, who is there and mic / sound / screen / chat /
// leave. Its layout follows its size in the grid (style.css, container queries). Outside a voice channel it hides and
// the widgets next to it take its cells (reflowPage in main.js), unless "autoHide" is off. Screen and Chat open those
// tabs of the Discord widget; while you share, Screen stops the share.
W['discord-bar'] = {
  needs: ['tick', 'fast'],
  create(box, { o, page, reflow }) {
    const renderBackground = () => {
      const mode = o.backgroundMode;
      if (mode === 'custom' || mode === 'theme') box.dataset.discordBarBackground = mode;
      else delete box.dataset.discordBarBackground;
      if (mode === 'custom') {
        const colour = typeof o.backgroundColor === 'string' && /^#[0-9a-f]{6}$/i.test(o.backgroundColor)
          ? o.backgroundColor : '#20232b';
        const parts = colour.slice(1).match(/../g).map(hex => parseInt(hex, 16));
        box.style.setProperty('--discord-bar-bg-rgb', parts.join(', '));
        // the text follows the colour, not the theme: dark on a light colour, light on a dark one (relative luminance)
        // Only where the colour is what is behind the text: a borderless tile drops it, and at a low Widget fill the page
        // shows through, so the theme's own text colour stays there.
        const fill = parseFloat(getComputedStyle(box).getPropertyValue('--tile-fill'));
        if (box.dataset.widgetSurface === 'borderless' || (fill >= 0 && fill < 0.5)) delete box.dataset.discordBarInk;
        else {
          const lin = parts.map((c) => { c /= 255; return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4); });
          box.dataset.discordBarInk = 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2] > 0.179 ? 'dark' : 'light';
        }
      } else {
        box.style.removeProperty('--discord-bar-bg-rgb');
        delete box.dataset.discordBarInk;
      }
    };
    renderBackground();
    const callButtons = o.callButtons === true;
    let data = null, lastKey = '', busy = null;
    let share = null, shareBusy = false, shareWaiting = false, shareNext = 0;
    const rings = new Map();
    let overflowMenu = null, syncMore = () => {};
    const closeMore = () => {
      if (!overflowMenu) return;
      const menu = overflowMenu; overflowMenu = null;
      menu.close(); menu.remove();
    };
    const sizeObserver = new ResizeObserver(() => syncMore());
    sizeObserver.observe(box);
    const load = async () => { try { data = await api('/discord'); } catch (_) {} };
    const loadShare = async () => {
      shareWaiting = true;
      try { share = await api('/discord/share', undefined, 8000); } catch (_) {} finally { shareWaiting = false; }
    };
    const act = async (action) => {
      if (busy) return;
      haptic();
      busy = action; render(true);
      await dcPost(action);
      await new Promise((done) => setTimeout(done, 600));
      await load(); busy = null; render(true);
    };
    // after a rebuild (a rotation, a settings save) a late answer must not reflow the old page
    let destroyed = false;
    const hide = (v) => { if (!destroyed && box.hidden !== v) { if (v) closeMore(); box.hidden = v; reflow?.(); } };
    // It hides only on a page grid that can give its rows away (a Smart Stack card has no reflow), never in the
    // settings' live preview, and only once the agent has answered, so it doesn't blink away while the page loads.
    const canHide = o.autoHide !== false && !!reflow && !PREVIEW;
    // Out of a channel it was showing (or Discord reconnecting for a moment) it waits a little before it hides, so the
    // widgets around it don't jump for a blip.
    const GRACE = 3000;
    let shownIn = false, awaySince = 0;
    // Start hidden where it may hide, so the widgets around it don't jump when the first answer says you are not in a
    // channel; the page gives its rows away once every widget is in place.
    if (canHide) { box.hidden = true; queueMicrotask(() => { if (!destroyed) reflow(); }); }
    const renderCallButtons = (s, ctl, force) => {
      const key = JSON.stringify([s.channelId, s.channelName, !!s.muted, !!s.deafened, !!ctl, busy]);
      if (!force && key === lastKey) return;
      lastKey = key;
      const callBtn = (kind) => {
        const { on, ic, label } = dcCall(kind, s);
        const b = h('button', `dcb-btn ${kind}` + (on ? ' on' : '') + (busy === kind ? ' busy' : ''), icon(ic), h('span', 'dcb-l', label));
        b.setAttribute('aria-label', t(kind === 'mute' ? 'w.discord.mic' : 'w.discord.sound'));
        b.setAttribute('aria-pressed', String(on));
        b.title = label;
        if (ctl && !busy) b.addEventListener('click', () => act(kind)); else b.disabled = true;
        return b;
      };
      const controls = h('div', 'dcb-call-buttons', callBtn('mute'), callBtn('deafen'));
      controls.setAttribute('role', 'group');
      controls.setAttribute('aria-label', s.channelName || t('w.discord.mic') + ' / ' + t('w.discord.sound'));
      box.replaceChildren(controls);
    };
    const render = (force = false) => {
      if (destroyed) return;
      renderBackground();
      const s = data?.snapshot;
      if (!s?.channelId || !data.enabled || !s.connected) {
        if (canHide) {
          if (!data) return; // still hidden until the agent answers
          if (!shownIn) { lastKey = ''; hide(true); return; }
          awaySince = awaySince || Date.now(); // not ||= : that is Chromium 85, and the panel runs from 80
          if (Date.now() - awaySince < GRACE) return; // keep what is drawn for now
          shownIn = false; lastKey = ''; hide(true); return;
        }
        lastKey = '';
        hide(false);
        closeMore(); syncMore = () => {};
        box.replaceChildren(h('div', 'empty', !data ? t('w.loading') : !data.enabled ? t('w.discord.turnOn') : !s.connected ? (s.error || t('panel.connecting')) : t('w.discord.notInChannel')));
        return;
      }
      shownIn = true; awaySince = 0;
      hide(false);
      const ctl = data.control;
      if (callButtons) { renderCallButtons(s, ctl, force); return; }
      const live = !!share?.active;
      const quiet = { ...s, members: s.members.map(({ speaking, ...m }) => m), notifications: null };
      const key = JSON.stringify([quiet, data.control, data.share, data.shareState, data.chatTab, data.chatUnread, busy, live, share?.name, shareBusy]);
      if (!force && key === lastKey) { for (const m of s.members) rings.get(m.id)?.classList.toggle('speaking', !!m.speaking); return; }
      lastKey = key;
      closeMore();
      rings.clear();
      const btn = (kind) => {
        const { on, ic, label } = dcCall(kind, s);
        const b = labelled(h('button', `dcb-btn ${kind}` + (on ? ' on' : '') + (busy === kind ? ' busy' : ''), icon(ic), h('span', 'dcb-l', label)), label);
        if (ctl && !busy) b.addEventListener('click', () => act(kind)); else b.disabled = true;
        return b;
      };
      const here = s.channels.find((c) => c.id === s.channelId);
      const av = (m) => dcIco(m.avatar && dcImg('user', m.id, m.avatar), m.name, 'dcb-av');
      const chips = s.members.map((m) => h('span', 'dcb-chip' + (m.speaking ? ' speaking' : ''), av(m), h('span', null, m.name)));
      const stack = s.members.slice(0, 5).map((m) => { const a = av(m); if (m.speaking) a.classList.add('speaking'); return a; });
      // one ring entry per member: the chip (names shown) or the stacked avatar, whichever the size shows
      s.members.forEach((m, i) => rings.set(m.id, { classList: { toggle: (c, v) => { chips[i].classList.toggle(c, v); stack[i]?.classList.toggle(c, v); } } }));
      let screen = null;
      if (live) {
        screen = labelled(h('button', 'dcb-btn share live' + (shareBusy ? ' busy' : ''), icon('screen-share-off'), h('span', 'dcb-l', t('w.discord.shareStop'))), t('w.discord.shareStop'));
        if (!shareBusy) screen.addEventListener('click', async () => { haptic(); shareBusy = true; render(true); await dcShareAct('stop'); shareBusy = false; await loadShare(); render(true); });
        else screen.disabled = true;
      } else if (data.share) {
        screen = labelled(h('button', 'dcb-btn share', icon('screen-share'), h('span', 'dcb-l', t('w.discord.screen'))), t('w.discord.share'));
        screen.addEventListener('click', () => { haptic(); dcOpen('share'); });
      }
      let chatB = null;
      if (data.chatTab) {
        chatB = labelled(h('button', 'dcb-btn chat', icon('message-square'), h('span', 'dcb-l', t('w.discord.chat')), data.chatUnread ? h('span', 'dcb-dot') : null), t('w.discord.chat'));
        chatB.addEventListener('click', () => { haptic(); dcOpen('chat'); });
      }
      const btns = [btn('mute'), btn('deafen'), screen, chatB, btn('leave')].filter(Boolean);
      const more = labelled(h('button', 'dcb-btn dcb-overflow', '⋯'), t('panel.showMore'));
      more.hidden = true;
      more.setAttribute('aria-haspopup', 'dialog');
      const hidden = () => btns.filter(b => getComputedStyle(b).display === 'none');
      syncMore = () => {
        const actions = hidden();
        if (overflowMenu && (more.hidden || !visible() || actions.some((b, i) => b !== overflowMenu.actions[i])
            || actions.length !== overflowMenu.actions.length)) closeMore();
        more.hidden = !actions.length;
        more.classList.toggle('has-unread', actions.some(b => b.querySelector('.dcb-dot')));
      };
      more.onclick = () => {
        const actions = hidden();
        if (!actions.length) return;
        closeMore();
        // A modal makes the rest of the document inert, including time-limited prompt controls.
        const prompts = ['approval', 'otherPcAsk'].map(id => document.getElementById(id)).filter(Boolean);
        const promptVisible = () => prompts.some(el => !el.hidden);
        if (promptVisible()) return;
        const menu = h('dialog', 'dcb-menu');
        menu.setAttribute('aria-label', t('panel.showMore'));
        // The panel also handles Escape and arrow keys on document (overview and page navigation).
        // While this modal has focus, those keys belong to the dialog instead.
        menu.addEventListener('keydown', e => {
          e.stopPropagation();
          if (e.key === 'Escape') { e.preventDefault(); closeMore(); }
        });
        const close = labelled(h('button', 'dcb-menu-close', t('panel.close')), t('panel.close'));
        close.onclick = closeMore;
        for (const action of actions) {
          const item = action.cloneNode(true);
          item.onclick = () => { closeMore(); action.click(); };
          menu.append(item);
        }
        menu.append(close);
        menu.actions = actions;
        const watch = new MutationObserver(() => {
          if (overflowMenu === menu && promptVisible()) closeMore();
        });
        for (const el of prompts) watch.observe(el, { attributeFilter: ['hidden'] });
        menu.addEventListener('close', () => {
          watch.disconnect();
          if (overflowMenu === menu) overflowMenu = null;
          menu.remove();
        });
        overflowMenu = menu;
        document.body.append(menu);
        menu.showModal();
      };
      // a member list scrolled by hand (tall bars) stays where it was when someone joins or leaves
      const scrolled = box.querySelector('.dcb-chips')?.scrollTop || 0;
      box.replaceChildren(h('div', 'dcb' + (live ? ' live' : ''),
        h('div', 'dcb-info',
          h('div', 'dcb-head', icon('volume-2', 'dcb-vi'), h('b', 'dcb-name', s.channelName || ''), live ? h('span', 'dcb-badge', t('w.discord.live')) : null, here?.guild ? h('span', 'dcb-guild', here.guild) : null),
          h('div', 'dcb-chips', ...chips),
          h('div', 'dcb-stack', ...stack, s.members.length > 5 ? h('span', 'dcb-av dcb-more', '+' + (s.members.length - 5)) : null)),
        h('div', 'dcb-btns n' + btns.length, ...btns.slice(0, -1), more, btns[btns.length - 1])));
      syncMore();
      if (scrolled) { const list = box.querySelector('.dcb-chips'); if (list) list.scrollTop = scrolled; }
    };
    const visible = () => dcVisible(box, page);
    let next = 0, asking = false, shown = false;
    const poll = () => {
      const now = visible();
      if (now && !shown) next = 0;
      shown = now;
      if (asking || !now || Date.now() < next) return;
      asking = true;
      load().then(() => { asking = false; next = Date.now() + (data?.snapshot?.channelId ? 500 : 2000); render(); });
    };
    // the share state every 4 s while in a call, for the Live badge and the stop button
    const pollShare = () => {
      // shareState: the bar's own Control is enough to see whether you share and to stop it
      if (!(data?.shareState ?? data?.share) || !data.snapshot?.channelId) { share = null; return; }
      if (shareWaiting || shareBusy || !visible() || Date.now() < shareNext) return;
      shareNext = Date.now() + 4000;
      loadShare().then(() => render());
    };
    // 'fast' also counts down the grace period before hiding
    return { update: (kind) => { if (destroyed) return; if (!visible()) closeMore(); poll(); if (!callButtons) pollShare(); if (kind !== 'fast' || awaySince) render(); }, destroy: () => { destroyed = true; sizeObserver.disconnect(); closeMore(); } };
  },
};

const dcEsc = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
// Match @<name> as a whole word (not inside an email or as a prefix of a longer name like @al matching @alan).
const dcMentions = (text, name) => {
  if (!text || !name) return false;
  return new RegExp(`(?:^|[\\s([{"'“‘])@${dcEsc(String(name).trim())}(?=$|[^\\p{L}\\p{N}_])`, 'iu').test(String(text));
};
const dcBroadcastMention = (text) => /(?:^|[\s([{"'“‘])@(?:everyone|here)(?=$|[^\p{L}\p{N}_])/iu.test(String(text || ''));

// Parse a Discord desktop notification ({ title, body, ts }) into author, channel and mention/DM kind.
const dcParseNote = (n, me) => {
  const title = String(n.title || 'Discord').trim();
  const body = String(n.body || '').trim();
  const ts = Number(n.ts) || 0;
  let author = title, channel = '', mention = false;
  const m = /^(.+?)\s*\((.+)\)$/.exec(title);
  if (m) {
    author = m[1].trim();
    const inside = m[2].trim();
    const parts = inside.split(',').map((s) => s.trim()).filter(Boolean);
    if (parts.length >= 2) { channel = parts[0]; mention = true; }
    else if (inside.startsWith('#')) { channel = inside; mention = true; }
    else { channel = inside; mention = dcMentions(body, me) || dcBroadcastMention(body); }
  } else {
    mention = dcMentions(body, me) || dcBroadcastMention(body);
  }
  return { id: `${ts}:${title}`, author, channel, text: body, ts, mention };
};

// Per-widget clear timestamps kept in localStorage, page-qualified so identical widget IDs on different pages never collide.
const dcStoreKey = (prefix, page, w) => (!PREVIEW && w?.id
  ? `${prefix}:${encodeURIComponent(page?.id || '')}:${encodeURIComponent(w.id)}`
  : null);

// Discord quick view (discord-chat): read-only glanceable feed following the chat chosen in the Discord widget
// (or the active voice channel), polling with peek=true every 5 s so it does not suppress the Discord widget's dot.
W['discord-chat'] = {
  needs: ['tick', 'fast'],
  create(box, { page, w }) {
    const storeKey = dcStoreKey('dc-chat-clear', page, w);
    const savedMap = storeKey ? store.get(storeKey, null) : null;
    const clearedByChan = savedMap && typeof savedMap === 'object' ? { ...savedMap } : {};
    let data = null, chat = null, lastKey = '';
    let chatAsked = 0, chatWaiting = 0, seenChanId = null, seenTs = 0, destroyed = false;
    const clearedIds = new Set();
    let timeEls = [];
    const load = async () => { try { data = await api('/discord'); } catch (_) {} };
    const loadChat = async () => {
      const n = ++chatAsked;
      chatWaiting++;
      try {
        const c = await api('/discord/chat?peek=true', undefined, 8000);
        if (n === chatAsked) chat = c;
      } catch (_) {} finally { chatWaiting--; }
    };
    const openInDiscord = async () => {
      haptic();
      try { await api('/discord/chat/open', 'POST', 5000); } catch (_) { toast(t('w.discord.failed'), 'err'); }
    };
    const visible = () => dcVisible(box, page);
    const maxMsgs = () => {
      const ht = box.clientHeight || 180;
      if (ht >= 320) return 5;
      if (ht >= 240) return 4;
      if (ht >= 170) return 3;
      if (ht >= 120) return 2;
      return 1;
    };
    const saveCleared = (chanId, ts) => {
      clearedByChan[chanId] = ts;
      const entries = Object.entries(clearedByChan).sort((a, b) => (Number(b[1]) || 0) - (Number(a[1]) || 0)).slice(0, 25);
      for (const k of Object.keys(clearedByChan)) delete clearedByChan[k];
      for (const [k, v] of entries) clearedByChan[k] = v;
      if (storeKey) store.set(storeKey, clearedByChan);
    };
    const render = (force = false) => {
      if (destroyed) return;
      const s = data?.snapshot;
      const curChanId = chat?.channel?.id || null;
      const clearedAt = (curChanId && Number(clearedByChan[curChanId])) || 0;
      const key = JSON.stringify([data?.enabled, s?.connected, s?.error, s?.user, data?.chat, data?.chatControl, chat, clearedAt, clearedIds.size, seenChanId, seenTs, maxMsgs()]);
      if (!force && key === lastKey) {
        // Refresh relative ages as time advances without rebuilding the DOM.
        for (const [el, ts] of timeEls) el.textContent = ts ? ago(ts) : '';
        return;
      }
      lastKey = key;
      timeEls = [];
      box.classList.remove('dcq-unread', 'dcq-mention');
      if (!data) { box.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!data.enabled) { box.replaceChildren(h('div', 'empty', t('w.discord.turnOn'))); return; }
      if (!s?.connected) { box.replaceChildren(h('div', 'empty', s?.error || t('panel.connecting'))); return; }
      if (!data.chat || (chat && !chat.enabled)) { box.replaceChildren(h('div', 'empty', t('w.discord.chatOff'))); return; }
      if (!chat) { box.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!chat.ready) { box.replaceChildren(h('div', 'empty', chat.error || t('w.discord.chatApprove'))); return; }

      const me = String(s.user || '').trim();
      const rawMsgs = Array.isArray(chat.messages) ? chat.messages : [];
      if (curChanId && curChanId !== seenChanId) {
        seenChanId = curChanId;
        clearedIds.clear();
        seenTs = rawMsgs.reduce((mx, m) => Math.max(mx, Number(m.ts) || 0), 0);
      }
      const isSelf = (m) => m.self === true;
      const isRead = (m) => {
        const ts = Number(m.ts) || 0;
        return ts > 0 ? (clearedAt > 0 && ts <= clearedAt) : clearedIds.has(m.id);
      };
      const isMention = (m) => m.mention === true || (!isSelf(m) && !!me && dcMentions(m.text, me));

      const ordered = rawMsgs.slice().reverse();
      const visibleMsgs = ordered.slice(0, maxMsgs());
      const unreadCutoff = Math.max(clearedAt, seenTs);
      const unreadMsgs = ordered.filter((m) => (Number(m.ts) || 0) > unreadCutoff && !isSelf(m));
      const hasMention = unreadMsgs.some(isMention);
      const hasUnread = unreadMsgs.length > 0;
      const canMarkRead = ordered.some((m) => !isRead(m));
      if (hasUnread) box.classList.add(hasMention ? 'dcq-mention' : 'dcq-unread');

      const chLabel = chat.channel
        ? (chat.channel.name || '') + (chat.channel.guild ? ' · ' + chat.channel.guild : '')
        : t('w.discord.notInChannel');
      const titleEl = h('div', 'dcq-title',
        h('span', 'dcq-mark', icon(chat.channel?.voice ? 'volume-2' : 'message-square')),
        h('span', 'dcq-chan', chLabel));

      const actions = [];
      if (canMarkRead && curChanId) {
        const clr = labelled(h('button', 'dcq-act dcq-clear', icon('check')), t('w.discord.markRead'));
        clr.addEventListener('click', () => {
          haptic();
          // Use Discord's own message timestamps rather than the phone clock so clock skew cannot hide newer messages.
          const newestTs = rawMsgs.reduce((mx, m) => Math.max(mx, Number(m.ts) || 0), 0);
          if (newestTs > 0) {
            saveCleared(curChanId, Math.max(clearedAt, newestTs));
            seenTs = Math.max(seenTs, newestTs);
          }
          for (const m of rawMsgs) if (!(Number(m.ts) > 0) && m.id) clearedIds.add(m.id);
          render(true);
        });
        actions.push(clr);
      }
      if (data.chatControl && chat.channel) {
        const open = labelled(h('button', 'dcq-act dcq-open', icon('external-link')), t('w.discord.openInDiscord'));
        open.addEventListener('click', openInDiscord);
        actions.push(open);
      }
      const head = h('div', 'dcq-head', titleEl,
        hasUnread ? h('span', 'dcq-pill', t('w.discord.unread', { n: unreadMsgs.length })) : null,
        actions.length ? h('div', 'dcq-acts', ...actions) : null);

      if (!chat.channel) {
        box.replaceChildren(h('div', 'dcq', head, h('div', 'empty', t('w.discord.notInChannel'))));
        return;
      }

      const list = h('div', 'dcq-list');
      if (!visibleMsgs.length) {
        list.append(h('div', 'empty', t('w.discord.noMessages')));
      } else {
        visibleMsgs.forEach((m, i) => {
          const read = isRead(m);
          const mention = isMention(m);
          const author = h('span', 'dcq-author', m.author + (m.bot ? ' 🤖' : ''));
          if (m.color) author.style.color = m.color;
          const extra = [m.attachments ? '📎 ' + m.attachments : '', !m.text && m.embed ? '🔗 ' + m.embed : ''].filter(Boolean).join(' · ');
          const bodyText = m.text || extra;
          const tm = h('span', 'dcq-time', m.ts ? ago(m.ts) : '');
          timeEls.push([tm, m.ts]);
          const row = h('div', 'dcq-msg' + (i === 0 ? ' latest' : '') + (mention ? ' mention' : '') + (read ? ' read' : ''),
            dcIco(m.avatar && m.authorId && dcImg('user', m.authorId, m.avatar), m.author, 'dcq-av'),
            h('div', 'dcq-body',
              h('div', 'dcq-meta', author, tm),
              bodyText ? h('div', 'dcq-text', bodyText) : null));
          list.append(row);
        });
      }
      box.replaceChildren(h('div', 'dcq', head, list));
    };

    let next = 0, chatNext = 0, asking = false, shown = false;
    const poll = () => {
      const now = visible();
      if (now && !shown) { next = 0; chatNext = 0; }
      shown = now;
      if (!now) return;
      if (!asking && Date.now() >= next) {
        asking = true;
        load().then(() => { asking = false; next = Date.now() + 5000; render(); });
      }
      if (data?.chat && !chatWaiting && Date.now() >= chatNext) {
        chatNext = Date.now() + 5000;
        loadChat().then(() => render());
      }
    };
    return {
      update: (kind) => { if (destroyed) return; poll(); if (kind !== 'fast') render(); },
      destroy: () => { destroyed = true; },
    };
  },
};

// Discord ping ticker (discord-pings): a compact cycling strip for recent Discord DMs and @mentions from
// snapshot.notifications, with next and clear controls, persisted clear cutoff, optional message text (off by default),
// and optional autoHide reflow with a grace period.
const PING_MAX_AGE = 4 * 3600_000;
W['discord-pings'] = {
  needs: ['tick', 'fast'],
  create(box, { o, page, reflow, w }) {
    const storeKey = dcStoreKey('dc-pings-clear', page, w);
    const saved = storeKey ? store.get(storeKey, null) : null;
    let data = null, lastKey = '', idx = 0, clearedAt = Number(saved?.ts) || 0, lastCycle = Date.now(), destroyed = false;
    const clearedIds = new Set(Array.isArray(saved?.ids) ? saved.ids : []);
    const showText = o.text === true;
    const load = async () => { try { data = await api('/discord'); } catch (_) {} };
    const hide = (v) => { if (!destroyed && box.hidden !== v) { box.hidden = v; reflow?.(); } };
    const canHide = o.autoHide === true && !!reflow && !PREVIEW;
    const GRACE = 3000;
    let shownAny = false, awaySince = 0;
    if (canHide) { box.hidden = true; queueMicrotask(() => { if (!destroyed) reflow(); }); }

    const activeItems = () => {
      const raw = data?.snapshot?.notifications;
      if (!Array.isArray(raw)) return [];
      const now = agentClock();
      const me = data?.snapshot?.user || '';
      return raw.map((n) => dcParseNote(n, me)).filter((n) => {
        if (n.ts > 0) return n.ts > clearedAt && (now - n.ts <= PING_MAX_AGE);
        return !clearedIds.has(n.id);
      });
    };

    const renderQuiet = (force) => {
      const key = 'quiet';
      if (!force && key === lastKey) return;
      lastKey = key;
      hide(false);
      box.classList.remove('dcp-dm', 'dcp-mention');
      box.replaceChildren(h('div', 'dcp',
        h('span', 'dcp-badge', h('span', 'dcp-dot'), h('span', null, en('Discord'))),
        h('div', 'dcp-track', h('span', 'dcp-quiet', t('w.discord.allClear')))));
    };

    const render = (force = false) => {
      if (destroyed) return;
      const s = data?.snapshot;
      if (!data || !data.enabled || !s?.connected) {
        if (canHide) {
          if (!data) return; // still hidden until the agent answers
          if (!shownAny) { lastKey = ''; hide(true); return; }
          awaySince = awaySince || Date.now(); // not ||= : Chromium 80 compatibility
          if (Date.now() - awaySince < GRACE) return; // keep what is drawn during a short reconnect blip
          shownAny = false; awaySince = 0; lastKey = ''; hide(true); return;
        }
        const msg = !data ? t('w.loading') : !data.enabled ? t('w.discord.turnOn') : (s?.error || t('panel.connecting'));
        const key = 'empty:' + msg;
        if (!force && key === lastKey) return;
        lastKey = key;
        hide(false);
        box.classList.remove('dcp-dm', 'dcp-mention');
        box.replaceChildren(h('div', 'empty', msg));
        return;
      }

      const items = activeItems();
      if (!items.length) {
        if (canHide) {
          if (!shownAny) { lastKey = ''; hide(true); return; }
          awaySince = awaySince || Date.now();
          if (Date.now() - awaySince < GRACE) { renderQuiet(force); return; }
          shownAny = false; awaySince = 0; lastKey = ''; hide(true); return;
        }
        renderQuiet(force);
        return;
      }

      shownAny = true; awaySince = 0;
      hide(false);
      idx = ((idx % items.length) + items.length) % items.length;
      const cur = items[idx];
      const msgText = showText ? cur.text : '';
      const key = JSON.stringify([cur.id, idx, items.length, msgText]);
      if (!force && key === lastKey) return;
      lastKey = key;

      box.classList.toggle('dcp-mention', cur.mention);
      box.classList.toggle('dcp-dm', !cur.mention);

      const badgeLabel = cur.mention ? '@' + items.length : t('w.discord.dmCount', { n: items.length });
      const track = h('div', 'dcp-track' + (msgText ? ' dcp-has-text' : ''),
        h('span', 'dcp-who', cur.author),
        cur.channel ? h('span', 'dcp-where', cur.channel) : null,
        msgText ? h('span', 'dcp-msg', msgText) : null);

      const ctrls = [];
      if (items.length > 1) {
        ctrls.push(h('span', 'dcp-idx', `${idx + 1}/${items.length}`));
        const nextBtn = labelled(h('button', 'dcp-btn', icon('chevron-right')), t('w.discord.nextPing'));
        nextBtn.addEventListener('click', () => { haptic(); idx = (idx + 1) % items.length; lastCycle = Date.now(); render(true); });
        ctrls.push(nextBtn);
      }
      const clearBtn = labelled(h('button', 'dcp-btn dcp-clear', icon('check')), t('w.discord.clear'));
      clearBtn.addEventListener('click', () => {
        haptic();
        // Use the agent's notification receipt timestamps rather than the phone clock so clock skew cannot hide newer pings.
        const newestTs = items.reduce((mx, x) => Math.max(mx, x.ts), 0);
        if (newestTs > 0) clearedAt = Math.max(clearedAt, newestTs);
        for (const x of items) if (!(x.ts > 0)) clearedIds.add(x.id);
        if (storeKey) store.set(storeKey, { ts: clearedAt, ids: [...clearedIds].slice(-20) });
        idx = 0;
        render(true);
      });
      ctrls.push(clearBtn);

      box.replaceChildren(h('div', 'dcp',
        h('span', 'dcp-badge', h('span', 'dcp-dot'), h('span', null, badgeLabel)),
        track,
        h('div', 'dcp-ctrls', ...ctrls)));
    };

    const visible = () => dcVisible(box, page);
    let next = 0, asking = false, shown = false;
    const poll = () => {
      const now = visible();
      if (now && !shown) next = 0;
      shown = now;
      if (asking || !now || Date.now() < next) return;
      asking = true;
      load().then(() => { asking = false; next = Date.now() + 2000; render(); });
    };
    return {
      update: (kind) => {
        if (destroyed) return;
        poll();
        if (kind !== 'fast') {
          const items = activeItems();
          if (items.length > 1 && Date.now() - lastCycle >= 5000) {
            idx = (idx + 1) % items.length;
            lastCycle = Date.now();
          }
          render();
        } else if (awaySince) {
          render();
        }
      },
      destroy: () => { destroyed = true; },
    };
  },
};


// Discord through the desktop app on the PC: the voice channel / call you are in, who is there, mute / deafen / leave,
// voice channels to join and recent notifications. Buttons only work when the widget allows control.
W.discord = {
  needs: ['tick', 'fast'],
  create(box, ctx) {
    // "focus" (Side by side, a choice) is its own body above; "list", the default, is below
    if (ctx.o.layout === 'focus') return dcFocus.create(box, ctx);
    const { o, page, w } = ctx;
    let data = null, lastKey = '', busy = null;
    const open = new Set(); // servers whose channels are unfolded
    const watch = dcWatcher();
    let watching = []; // the servers unfolded in the last drawing: the agent reads who is in their channels
    // Favourite servers and voice channels, picked on the phone (★): saved in this widget's options on the computer.
    // A widget inside a Smart Stack or a preview has no saved place of its own to write to.
    let editing = false;
    const canEdit = !PREVIEW && !!w && !String(w.id).includes(':') && !!page?.id;
    // like the agent (DiscordFavorites.Read): text only, each id once, at most 30
    const favs = (key) => (Array.isArray(o[key]) ? [...new Set(o[key].filter((x) => typeof x === 'string' && x))].slice(0, 30) : []);
    let saving = false; // one save at a time: each one carries the settings version the previous one produced
    const fav = async (kind, id, on) => {
      if (saving) return;
      // without a settings version from the computer, what is on screen may be an old copy: nothing is written over it
      if (cfgVersion == null) { toast(t('w.discord.favFailed'), 'err'); return; }
      saving = true;
      const key = kind === 'guild' ? 'favGuilds' : 'favChannels';
      haptic(); render(true);
      try {
        const mark = configMark();
        const r = await api('/widget/' + encodeURIComponent(page.id) + '/' + encodeURIComponent(w.id) + '/discord-favorite?kind=' + kind
          + '&id=' + encodeURIComponent(id) + '&on=' + on + '&version=' + encodeURIComponent(cfgVersion), 'POST', 8000);
        const list = favs(key).filter((x) => x !== id);
        o[key] = on ? [...list, id] : list;
        // keep the panel's own copy of the settings in step, so the saved version doesn't rebuild the page (as Note does)
        if (!configReadSince(mark)) {
          const saved = (cfg.pages || []).find((p) => p.id === page.id)?.widgets?.find((x) => x.id === w.id);
          if (saved) { saved.options = { ...(saved.options || {}), [key]: o[key] }; store.set('cfg', cfg); }
          localWriteStored(r?.version);
        } else await loadConfig(); // a read applied during the save may be from before it: the next save needs the version of this one
      } catch (e) { toast(t(e?.status === 409 ? 'w.discord.favChanged' : 'w.discord.favFailed'), 'err'); }
      saving = false; render(true);
    };
    // a round logo: the image once it has loaded, the first letter until then (and when there is no image)
    const ico = (src, name) => {
      const w = h('span', 'dc-ico', (name || '?').trim().charAt(0).toUpperCase() || '?');
      if (src) { const im = new Image(); im.alt = ''; im.onload = () => w.replaceChildren(im); im.src = src; }
      return w;
    };
    const load = async () => { try { data = await api('/discord'); } catch (_) {} };
    // Chat (read-only, Settings › General › Discord): the widget switches between its usual view and the chat (💬).
    // The agent reads a channel only while the chat is open on screen here; the text is drawn with textContent.
    // With the channel picker open it asks for no messages, so none count as seen while the picker hides them.
    let chatOpen = false, chat = null, picking = false, pickGuild = null, chatAsked = 0, chatWaiting = 0;
    const loadChat = async () => {
      const n = ++chatAsked; // only the newest answer counts: an older one may be for another server or channel
      const forGuild = picking ? pickGuild : null; // the server whose channels the answer lists
      chatWaiting++;
      try {
        const c = await api('/discord/chat' + (picking ? '?picker=true' + (pickGuild ? '&guild=' + encodeURIComponent(pickGuild) : '') : ''), undefined, 8000);
        if (n === chatAsked) chat = { ...c, forGuild };
      } catch (_) {} finally { chatWaiting--; }
    };
    const chooseChat = async (channel) => {
      haptic();
      picking = false; pickGuild = null;
      try { await api('/discord/chat/choose?channel=' + encodeURIComponent(channel), 'POST', 5000); } catch (_) { toast(t('w.discord.failed'), 'err'); }
      // the share view may have taken its place meanwhile: then the poll reads the chosen chat when it shows again
      if (chatOpen && visible()) await loadChat();
      render(true);
    };
    const openInDiscord = async () => {
      haptic();
      try { await api('/discord/chat/open', 'POST', 5000); } catch (_) { toast(t('w.discord.failed'), 'err'); }
    };
    const when = (ms) => {
      if (!ms) return '';
      const d = wallTime(ms), now = wallNow();
      const time = d.toLocaleTimeString(LOCALE, { hour: '2-digit', minute: '2-digit' });
      return d.toDateString() === now.toDateString() ? time : d.toLocaleDateString(LOCALE, { day: 'numeric', month: 'short' }) + ' ' + time;
    };
    const chatView = () => {
      const c = chat;
      if (!c) return [h('div', 'empty', t('w.loading'))];
      if (!c.enabled) return [h('div', 'empty', t('w.discord.chatOff'))];
      if (!c.ready) return [h('div', 'empty', c.error || t('w.discord.chatApprove'))];
      const head = h('button', 'dc-pick', (picking ? '▾ ' : '▸ ') + (c.channel ? (c.voice ? '🔊 ' : '# ') + (c.channel.name || '') : t('w.discord.pickChannel')),
        c.channel?.guild ? h('small', null, c.channel.guild) : null);
      head.addEventListener('click', () => { haptic(); picking = !picking; pickGuild = null; loadChat().then(() => render(true)); });
      const bar = [head];
      if (data?.widgetControl && c.channel) {
        const open = labelled(h('button', 'dc-open', '↗'), t('w.discord.openInDiscord'));
        open.addEventListener('click', openInDiscord);
        bar.push(open);
      }
      const out = [h('div', 'dc-chatbar', ...bar)];
      if (picking) {
        const rows = [];
        const dot = (on) => (on ? h('span', 'dc-dot') : null);
        if (!pickGuild) {
          const v = h('button', 'dc-pickrow' + (c.voice ? ' cur' : ''), '🔊 ' + t('w.discord.voiceChat') + (c.callName ? ': ' + c.callName : ''));
          v.addEventListener('click', () => chooseChat('voice'));
          rows.push(v);
          for (const g of c.servers || []) {
            const b = h('button', 'dc-pickrow srv', ico(g.icon && img('guild', g.id, g.icon), g.name), h('span', 'dc-pname', g.name), dot(g.unread), h('small', null, '›'));
            b.addEventListener('click', () => { haptic(); pickGuild = g.id; loadChat().then(() => render(true)); });
            rows.push(b);
          }
        } else {
          const back = h('button', 'dc-pickrow back', '‹ ' + ((c.servers || []).find((g) => g.id === pickGuild)?.name || ''));
          back.addEventListener('click', () => { haptic(); pickGuild = null; render(true); });
          rows.push(back);
          // until the answer for this server is in, another server's channels must not show under its name
          const channels = c.forGuild === pickGuild ? c.channels : null;
          if (!channels) rows.push(h('div', 'empty', t('w.loading')));
          for (const ch of channels || []) {
            const b = h('button', 'dc-pickrow' + (!c.voice && c.channel?.id === ch.id ? ' cur' : ''), h('span', 'dc-pname', '# ' + ch.name), dot(ch.unread));
            b.addEventListener('click', () => chooseChat(ch.id));
            rows.push(b);
          }
        }
        out.push(h('div', 'dc-picklist', ...rows));
        return out;
      }
      if (!c.channel) { out.push(h('div', 'empty', t('w.discord.notInChannel'))); return out; }
      if (c.picker) { out.push(h('div', 'empty', t('w.loading'))); return out; } // the picker just closed: its answer holds no messages
      const list = h('div', 'dc-msgs', ...(c.messages || []).map((m, i, all) => {
        const same = i > 0 && all[i - 1].authorId === m.authorId && m.ts - all[i - 1].ts < 5 * 60000;
        const who = h('div', 'dc-who', m.author + (m.bot ? ' 🤖' : ''), h('small', null, when(m.ts)));
        if (m.color) who.style.color = m.color;
        const extra = [m.attachments ? '📎 ' + m.attachments : '', !m.text && m.embed ? '🔗 ' + m.embed : ''].filter(Boolean).join(' · ');
        return h('div', 'dc-msg' + (same ? ' cont' : ''), same ? h('span', 'dc-msgav') : ico(m.avatar && m.authorId && img('user', m.authorId, m.avatar), m.author),
          h('div', 'dc-msgb', same ? null : who, m.text ? h('div', 'dc-msgtext', m.text) : null, extra ? h('div', 'dc-extra', extra) : null));
      }));
      if (!(c.messages || []).length) list.append(h('div', 'empty', t('w.discord.noMessages')));
      out.push(list);
      return out;
    };
    const img = (kind, id, hash) => `${API}/discord/img?kind=${kind}&id=${encodeURIComponent(id)}&hash=${encodeURIComponent(hash)}`;
    const act = async (action, channel) => {
      if (busy) return; // one press at a time: a double tap must not toggle twice
      haptic();
      busy = action + (channel || ''); render(true);
      try {
        const r = await fetch(`${API}/discord/${action}` + (channel ? '?channel=' + encodeURIComponent(channel) : ''), { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
        if (!r.ok) toast((await r.json().catch(() => ({}))).error || t('w.discord.failed'), 'err');
      } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); }
      await new Promise((done) => setTimeout(done, 600));
      await load(); busy = null; render(true);
    };
    // Screen share (its own switch in Settings › General › Discord, and control): 🖥️ switches to the share view. The
    // running apps (names only) are asked for only while that view is open on screen.
    let shareOpen = false, share = null, shareBusy = null;
    let shareWaiting = 0;
    const loadShare = async () => {
      shareWaiting++;
      try { share = await api('/discord/share?apps=true', undefined, 8000); } catch (_) {} finally { shareWaiting--; }
    };
    // what the agent answers (DiscordShareError.Code), in the panel's language; anything else is "Discord didn't do it"
    const SHARE_ERRORS = { off: 'w.discord.shareOff', notAllowed: 'w.discord.shareApprove', unknown: 'w.discord.shareUnknown', noCall: 'w.discord.shareJoin',
      sharing: 'w.discord.shareAlready', gone: 'w.discord.shareGone', notDirect: 'w.discord.shareNotDirect' };
    const shareAct = async (action, pid) => {
      if (shareBusy) return;
      haptic();
      shareBusy = action + (pid || ''); render(true);
      // Longer than the agent waits for a share to start. Never sent again by itself: the same command starts and stops.
      const ctl = new AbortController();
      let timer;
      const deadline = new Promise((_, fail) => { timer = setTimeout(() => { ctl.abort(); fail(new Error('timeout')); }, 12000); });
      try {
        await Promise.race([deadline, (async () => {
          const r = await fetch(`${API}/discord/share/${action}` + (pid ? '?pid=' + pid : ''), { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS, signal: ctl.signal });
          if (r.ok) return;
          const { code } = await r.json().catch(() => ({}));
          toast(t(SHARE_ERRORS[code] || 'w.discord.failed'), 'err');
        })()]);
      } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); } finally { clearTimeout(timer); shareBusy = null; }
      if (shareOpen && visible()) await loadShare(); // closed or off screen meanwhile: the apps are not asked for
      render(true);
    };
    const shareView = () => {
      const c = share;
      if (!c) return [h('div', 'empty', t('w.loading'))];
      if (!c.enabled) return [h('div', 'empty', t('w.discord.shareOff'))];
      if (!c.ready) return [h('div', 'empty', c.refused ? t('w.discord.shareRefused') : c.error || t('w.discord.shareApprove'))];
      if (c.active === null) return [h('div', 'empty', t('w.discord.shareUnknown'))];
      const out = [];
      if (c.active) {
        const stop = h('button', 'dc-share stop' + (shareBusy === 'stop' ? ' busy' : ''), emo('⏹️'), ' ', t('w.discord.shareStop'));
        if (!shareBusy) stop.addEventListener('click', () => shareAct('stop')); else stop.disabled = true;
        out.push(h('div', 'dc-sharing', h('span', null, c.name ? t('w.discord.sharing', { name: c.name }) : t('w.discord.sharingNow'))), stop);
        return out;
      }
      if (!c.inCall) out.push(h('div', 'dc-hint', t('w.discord.shareJoin')));
      const pick = h('button', 'dc-share' + (shareBusy === 'pick' ? ' busy' : ''), emo('🖥️'), ' ', t('w.discord.sharePick'));
      if (c.inCall && !shareBusy) pick.addEventListener('click', () => shareAct('pick')); else pick.disabled = true;
      out.push(pick);
      if (c.apps?.length) {
        out.push(h('div', 'dc-hint', t('w.discord.shareHint')));
        out.push(h('div', 'dc-apps', ...c.apps.map((a) => {
          const b = h('button', 'dc-app' + (shareBusy === 'app' + a.pid ? ' busy' : ''), a.name);
          if (c.inCall && !shareBusy) b.addEventListener('click', () => shareAct('app', a.pid)); else b.disabled = true;
          return b;
        })));
      }
      return out;
    };
    // Who is speaking changes several times a second: that only moves the ring on the chips already drawn, since a full
    // redraw recreates every avatar and server icon and they flash while they load again.
    const rings = new Map();
    const ring = () => { for (const m of data?.snapshot?.members || []) rings.get(m.id)?.classList.toggle('speaking', !!m.speaking); };
    const render = (force = false) => {
      const s0 = data?.snapshot;
      const quiet = s0?.members ? { ...data, snapshot: { ...s0, members: s0.members.map(({ speaking, ...m }) => m) } } : data;
      const key = JSON.stringify([quiet, busy, [...open], box.clientHeight, editing, saving, o.favGuilds, o.favChannels, shareOpen, shareBusy, shareOpen ? share : null, chatOpen, picking, pickGuild, chatOpen ? chat : null]);
      if (!force && key === lastKey) { ring(); return; }
      lastKey = key;
      rings.clear();
      watching = [];
      // keep the chat's place: follow new messages only when it was showing the newest ones
      const oldList = box.querySelector('.dc-msgs');
      const stick = !oldList || oldList.scrollHeight - oldList.scrollTop - oldList.clientHeight < 40;
      const oldTop = oldList?.scrollTop ?? 0;
      queueMicrotask(() => {
        const list = box.querySelector('.dc-msgs');
        if (list) list.scrollTop = stick ? list.scrollHeight : oldTop;
      });
      if (!data) { box.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!data.enabled) { box.replaceChildren(h('div', 'w-title', en('Discord')), h('div', 'empty', t('w.discord.turnOn'))); return; }
      const s = data.snapshot;
      if (!s.connected) { box.replaceChildren(h('div', 'w-title', en('Discord')), h('div', 'empty', s.error || t('panel.connecting'))); return; }
      const ctl = data.control;
      // Push to talk counts as "on" for the input mode button: it is the mode where you are silent until you press a key.
      const ptt = s.inputMode === 'PUSH_TO_TALK';
      const shareBtn = () => {
        if (!data.share) { shareOpen = false; return null; }
        const b = labelled(h('button', 'dc-btn share' + (shareOpen ? ' on' : ''), emo('🖥️')), t(shareOpen ? 'w.discord.closeShare' : 'w.discord.share'));
        b.addEventListener('click', () => {
          haptic(); shareOpen = !shareOpen;
          // one view at a time: a chat hidden under the share view would still be read and marked as seen
          if (shareOpen) { chatOpen = false; picking = false; pickGuild = null; share = null; loadShare().then(() => render(true)); }
          render(true);
        });
        return b;
      };
      const btn = (cls, label, on, action) => {
        const b = labelled(h('button', 'dc-btn ' + cls + (on ? ' on' : '') + (busy === action ? ' busy' : ''), label),
          t({ mute: on ? 'w.a.unmuteMic' : 'w.a.muteMic', deafen: on ? 'w.a.undeafen' : 'w.a.deafen', leave: 'w.a.leave',
            inputmode: on ? 'w.a.useVoiceActivity' : 'w.a.usePushToTalk' }[action]));
        // joining and the input mode need more than the current-channel bar's option (mute, deafen and leave only)
        if ((action === 'inputmode' ? data.joinControl ?? ctl : ctl) && !busy) b.addEventListener('click', () => act(action)); else b.disabled = true;
        return b;
      };
      let chatBtn = null;
      if (data.chat) {
        // 💬 switches to the chat; the dot: a channel you opened here has a message you haven't seen
        chatBtn = labelled(h('button', 'dc-btn chat' + (chatOpen ? ' on' : ''), emo('💬'), data.chatUnread && !chatOpen ? h('span', 'dc-dot') : null),
          t(chatOpen ? 'w.discord.closeChat' : 'w.discord.chat'));
        chatBtn.addEventListener('click', () => {
          haptic(); chatOpen = !chatOpen; picking = false; pickGuild = null;
          if (chatOpen) { shareOpen = false; chat = null; loadChat().then(() => render(true)); }
          render(true);
        });
      } else chatOpen = false;
      const kids = [h('div', 'dc-top',
        h('span', 'dc-where', s.channelName ? `${s.channelName}` : t('w.discord.notInChannel')),
        s.channelKind ? h('span', 'dc-kind', s.channelKind) : null,
        btn('mute', emo(s.muted ? '🔇' : '🎙️'), s.muted, 'mute'), btn('deaf', emo(s.deafened ? '🔕' : '🎧'), s.deafened, 'deafen'),
        s.inputMode ? btn('mode', emo(ptt ? '✋' : '🗣️'), ptt, 'inputmode') : null,
        chatBtn,
        s.channelId ? btn('leave', emo('📞'), false, 'leave') : null,
        shareBtn())];
      // Push to talk without a key in Discord: nobody hears you, and nothing else on screen says so.
      if (ptt && !s.pttKey) kids.push(h('div', 'dc-warn', t('w.discord.pttNoKey')));
      if (shareOpen) { box.replaceChildren(...kids, ...shareView()); return; }
      if (chatOpen) { box.replaceChildren(...kids, ...chatView()); return; }
      if (s.channelId && s.members.length) {
        kids.push(h('div', 'dc-members', ...s.members.map((m) => {
          const chip = h('span', 'dc-member' + (m.deafened ? ' deaf' : m.muted ? ' muted' : '') + (m.speaking ? ' speaking' : ''), ico(m.avatar && img('user', m.id, m.avatar), m.name), rich((m.deafened ? '🔕 ' : m.muted ? '🔇 ' : '') + m.name));
          rings.set(m.id, chip);
          return chip;
        })));
      }
      if (o.channels !== false && s.channels.length) {
        // one block per server; tap it to unfold its voice channels (the server you are in starts unfolded)
        // grouped by server id, not by name: two servers can have the same name
        const favG = favs('favGuilds'), favC = favs('favChannels');
        // favourites Discord doesn't list (you left the server, or a hand-edited list) filter nothing: with only those, all show
        const filtered = !editing && s.channels.some((c) => favG.includes(c.guildId) || favC.includes(c.id));
        const servers = new Map();
        for (const c of s.channels) {
          const gid = c.guildId || c.guild || 'other';
          if (!servers.has(gid)) servers.set(gid, []);
          servers.get(gid).push(c);
        }
        // With favourites, only favourite servers (and servers holding a favourite channel, or the channel you are in)
        // show, and a server with favourite channels shows only those, plus the one you are in.
        const visibleServers = [...servers].filter(([gid, chans]) => !filtered || favG.includes(gid)
          || chans.some((c) => favC.includes(c.id) || c.id === s.channelId))
          .map(([gid, chans]) => {
            const starred = chans.filter((c) => favC.includes(c.id) || c.id === s.channelId);
            return [gid, filtered && chans.some((c) => favC.includes(c.id)) ? starred : chans];
          });
        if (canEdit) {
          const tgl = h('button', 'dc-favbtn' + (editing ? ' on' : ''), editing ? t('w.discord.done') : '★ ' + t('w.discord.favorites'));
          tgl.addEventListener('click', () => { haptic(); editing = !editing; render(true); });
          kids.push(h('div', 'dc-favbar', editing ? h('span', 'dc-favhint', t('w.discord.favHint')) : null, tgl));
        }
        const star = (kind, id, on) => {
          const b = labelled(h('button', 'dc-star' + (on ? ' on' : ''), on ? '★' : '☆'), t(on ? 'w.discord.removeFav' : 'w.discord.addFav'));
          if (saving) b.disabled = true;
          b.addEventListener('click', (e) => { e.stopPropagation(); fav(kind, id, !on); });
          return b;
        };
        // favourites Discord doesn't list right now have no row of their own below: here they can still be removed
        if (editing) {
          const gone = [...favG.filter((id) => s.channels.every((c) => c.guildId !== id)).map((id) => ['guild', id]),
            ...favC.filter((id) => s.channels.every((c) => c.id !== id)).map((id) => ['channel', id])];
          if (gone.length) {
            kids.push(h('div', 'dc-gone', ...gone.map(([kind, id]) =>
              h('div', 'dc-headrow', h('span', 'dc-goneid', id, h('small', null, t('w.discord.favMissing'))), star(kind, id, true)))));
          }
        }
        kids.push(h('div', 'dc-servers', ...visibleServers.map(([gid, chans]) => {
          const here = chans.some((c) => c.id === s.channelId);
          const isOpen = open.has(gid) || (here && !open.has('!' + gid));
          if (isOpen) watching.push(gid);
          const g = chans[0];
          const name = g.guild || t('w.discord.otherServer');
          // everyone the agent reported for this server, whichever of its channels this widget shows
          const inVoice = servers.get(gid).reduce((n, c) => n + (c.people?.length || c.count || 0), 0);
          const head = h('button', 'dc-server' + (isOpen ? ' open' : '') + (here ? ' here' : ''), ico(g.guildIcon && g.guildId && img('guild', g.guildId, g.guildIcon), name),
            h('span', 'dc-stext', h('b', null, name), h('small', null, t(chans.length === 1 ? 'w.discord.channel' : 'w.discord.channels', { n: chans.length }),
              inVoice ? h('span', 'dc-invoice', ' · 🔊 ' + inVoice) : null)));
          head.addEventListener('click', () => {
            haptic();
            if (isOpen) { open.delete(gid); if (here) open.add('!' + gid); } else { open.add(gid); open.delete('!' + gid); }
            render(true);
          });
          // the star sits next to the server's button, not inside it (a button can't hold another one)
          const block = h('div', 'dc-block' + (isOpen ? ' open' : '') + (editing ? ' editing' : ''),
            editing && g.guildId ? h('div', 'dc-headrow', head, star('guild', g.guildId, favG.includes(g.guildId))) : head);
          if (isOpen) {
            block.append(h('div', 'dc-chans', ...chans.map((c) => {
              // a channel of a server only open here shows how many are in it; a favourite shows who, below
              const b = h('button', 'dc-chan' + (c.id === s.channelId ? ' cur' : '') + (busy === 'join' + c.id ? ' busy' : ''), rich('🔊 ' + c.name),
                c.people?.length ? null : dcCount(c));
              if (!editing && (data.joinControl ?? ctl) && !busy && c.id !== s.channelId) b.addEventListener('click', () => act('join', c.id));
              else if (editing) b.disabled = true;
              // who is in the channel (the agent sends it for favourites only)
              const people = c.people?.length ? h('div', 'dc-people', ...c.people.map((m) =>
                h('span', 'dc-person' + (m.deafened ? ' deaf' : m.muted ? ' muted' : ''), ico(m.avatar && img('user', m.id, m.avatar), m.name),
                  rich((m.deafened ? '🔕 ' : m.muted ? '🔇 ' : '') + m.name)))) : null;
              return h('div', 'dc-room', editing ? h('div', 'dc-headrow', b, star('channel', c.id, favC.includes(c.id))) : b, people);
            })));
          }
          return block;
        })));
      }
      if (o.notifications !== false && s.notifications.length) {
        kids.push(h('div', 'dc-notes', ...s.notifications.slice(0, 6).map((n) => h('div', 'dc-note', h('b', null, n.title), h('span', null, n.body)))));
      }
      box.replaceChildren(...kids);
    };
    // In a channel the widget asks every 500 ms so the speaking ring follows the voice (a local request, answered
    // from the agent's memory); otherwise every 2 s as before. Off screen (a neighbouring page, a Smart Stack card
    // that isn't showing, the app in the background) it doesn't ask at all, and catches up within 250 ms of showing.
    const visible = () => box.isConnected && !document.hidden && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    let next = 0, asking = false, shown = false;
    const poll = () => {
      const now = visible();
      if (now && !shown) next = 0; // shown again: catch up at once instead of waiting out the old pace
      shown = now;
      if (asking || !now || Date.now() < next) return; // a slow answer is never overtaken by the next request
      asking = true;
      // the pace follows the answer just received, so joining or leaving a channel changes it at once
      load().then(() => { asking = false; next = Date.now() + (data?.snapshot?.channelId ? 500 : 2000); render(); });
    };
    // the open share view is asked every 2 s, only while it is open and on screen, beside the poll above
    let shareNext = 0;
    const pollShare = () => {
      if (!shareOpen || shareWaiting || shareBusy || !visible() || Date.now() < shareNext) return;
      shareNext = Date.now() + 2000;
      loadShare().then(() => render());
    };
    // the open chat is asked every 2 s, only while it is open and on screen, and beside the poll above, so a slow answer
    // from Discord doesn't hold that up
    let chatNext = 0;
    const pollChat = () => {
      if (!chatOpen || chatWaiting || !visible() || Date.now() < chatNext) return;
      chatNext = Date.now() + 2000;
      loadChat().then(() => render());
    };
    // 'fast' (every 250 ms) drives the asking; 'tick' (every second) also redraws when the widget's size changes
    // the current-channel bar's Screen and Chat buttons: open that view, one at a time as the buttons above do
    const wanted = () => {
      if (box.closest('.stack-item')) return; // the request is for a Discord widget on the page itself, not a stack card
      const to = data && dcTake(page, visible());
      if (to === 'share' && data.share) { shareOpen = true; chatOpen = false; picking = false; pickGuild = null; share = null; loadShare().then(() => render(true)); render(true); }
      if (to === 'chat' && data.chat) { chatOpen = true; shareOpen = false; picking = false; pickGuild = null; chat = null; loadChat().then(() => render(true)); render(true); }
    };
    return { update: (kind) => { poll(); pollShare(); pollChat(); wanted(); if (kind !== 'fast') render(); if (visible()) watch(watching); } };
  },
};

// Steam friends presence via the local agent's Web API connection. The API key never reaches the phone.
const steamAvatarUrls = new Map();
const steamAvatarPending = new Map();
const steamAvatarFailedUntil = new Map();
const steamAvatarTimers = new Map();
const STEAM_AVATAR_CACHE_LIMIT = 200;
const STEAM_AVATAR_REFRESH_MS = 24 * 60 * 60 * 1000;
const STEAM_AVATAR_RETRY_MS = 60_000;
let steamAvatarPortraitObserver = null;

function rememberSteamAvatar(id, url) {
  const previous = steamAvatarUrls.get(id);
  steamAvatarUrls.delete(id);
  steamAvatarUrls.set(id, { url, refreshedAt: Date.now() });
  while (steamAvatarUrls.size > STEAM_AVATAR_CACHE_LIMIT) {
    const [oldId, oldAvatar] = steamAvatarUrls.entries().next().value;
    steamAvatarUrls.delete(oldId);
    URL.revokeObjectURL(oldAvatar.url);
  }
  return previous;
}

function steamAvatarRoots(id) {
  return [...document.querySelectorAll('.st-portrait[data-steam-id]')]
    .filter((root) => root.dataset.steamId === id && root.isConnected);
}

function pruneSteamAvatarTimers() {
  const mounted = new Set([...document.querySelectorAll('.st-portrait[data-steam-id]')]
    .filter((root) => root.isConnected).map((root) => root.dataset.steamId));
  for (const [id, timer] of steamAvatarTimers) {
    if (mounted.has(id)) continue;
    clearTimeout(timer.handle);
    steamAvatarTimers.delete(id);
    steamAvatarFailedUntil.delete(id);
  }
  if (!steamAvatarTimers.size && steamAvatarPortraitObserver) {
    steamAvatarPortraitObserver.disconnect();
    steamAvatarPortraitObserver = null;
  }
}

function watchSteamAvatarPortraits() {
  if (steamAvatarPortraitObserver || !document.documentElement) return;
  steamAvatarPortraitObserver = new MutationObserver(pruneSteamAvatarTimers);
  steamAvatarPortraitObserver.observe(document.documentElement, { childList: true, subtree: true });
}

function scheduleSteamAvatarTimer(id, dueAt) {
  const existing = steamAvatarTimers.get(id);
  if (existing?.dueAt === dueAt) return;
  if (existing) clearTimeout(existing.handle);
  const timer = { dueAt, handle: setTimeout(() => {
    steamAvatarTimers.delete(id);
    if (steamAvatarRoots(id).length) loadSteamAvatar(id);
    else steamAvatarFailedUntil.delete(id);
  }, Math.max(0, dueAt - Date.now())) };
  steamAvatarTimers.set(id, timer);
  watchSteamAvatarPortraits();
  queueMicrotask(pruneSteamAvatarTimers);
}

function showSteamAvatar(root, url) {
  const image = root._steamAvatarImage;
  const fallback = root._steamAvatarFallback;
  const id = root.dataset.steamId;
  image.onerror = () => {
    if (steamAvatarUrls.get(id)?.url === url) {
      steamAvatarUrls.delete(id);
      URL.revokeObjectURL(url);
    }
    if (image.isConnected) image.replaceWith(fallback);
    const dueAt = Date.now() + STEAM_AVATAR_RETRY_MS;
    steamAvatarFailedUntil.set(id, dueAt);
    scheduleSteamAvatarTimer(id, dueAt);
  };
  image.src = url;
  if (fallback.parentNode === root) fallback.replaceWith(image);
  if (typeof image.decode === 'function') return image.decode().catch(() => {});
  if (image.complete) return Promise.resolve();
  return new Promise((resolve) => {
    image.addEventListener('load', resolve, { once: true });
    image.addEventListener('error', resolve, { once: true });
  });
}

function updateMountedSteamAvatars(id, url, previous) {
  const updates = steamAvatarRoots(id).map((root) => showSteamAvatar(root, url));
  Promise.all(updates).then(() => {
    if (previous && previous.url !== url) URL.revokeObjectURL(previous.url);
  });
}

function scheduleSteamAvatarRefresh(id, avatar) {
  const failedUntil = steamAvatarFailedUntil.get(id) || 0;
  const dueAt = failedUntil > Date.now() ? failedUntil : avatar.refreshedAt + STEAM_AVATAR_REFRESH_MS;
  scheduleSteamAvatarTimer(id, dueAt);
}

function loadSteamAvatar(id) {
  if (steamAvatarPending.has(id)) return steamAvatarPending.get(id);
  const failedUntil = steamAvatarFailedUntil.get(id) || 0;
  if (failedUntil > Date.now()) {
    scheduleSteamAvatarTimer(id, failedUntil);
    return Promise.resolve(null);
  }
  const pending = fetch(`${API}/steam/avatar?id=${encodeURIComponent(id)}`, { cache: 'no-store', headers: PANEL_HEADERS })
    .then((response) => { if (!response.ok) throw new Error('avatar unavailable'); return response.blob(); })
    .then((blob) => {
      const url = URL.createObjectURL(blob);
      const previous = rememberSteamAvatar(id, url);
      steamAvatarFailedUntil.delete(id);
      const timer = steamAvatarTimers.get(id);
      if (timer) { clearTimeout(timer.handle); steamAvatarTimers.delete(id); }
      updateMountedSteamAvatars(id, url, previous);
      scheduleSteamAvatarRefresh(id, steamAvatarUrls.get(id));
      return url;
    }).catch(() => {
      const dueAt = Date.now() + STEAM_AVATAR_RETRY_MS;
      steamAvatarFailedUntil.set(id, dueAt);
      scheduleSteamAvatarTimer(id, dueAt);
      return null;
    }).finally(() => steamAvatarPending.delete(id));
  steamAvatarPending.set(id, pending);
  return pending;
}

function steamPortrait(friend) {
  const name = friend.name || t('w.steam.user');
  const fallback = h('span', 'st-avatar-fallback', [...name.trim()][0]?.toLocaleUpperCase() || '🎮');
  const portrait = h('span', 'st-portrait', fallback);
  if (friend.hasAvatar) {
    portrait.dataset.steamId = friend.id;
    const image = h('img', 'st-avatar');
    image.alt = '';
    image.loading = 'lazy';
    image.decoding = 'async';
    image.referrerPolicy = 'no-referrer';
    portrait._steamAvatarImage = image;
    portrait._steamAvatarFallback = fallback;
    const cached = steamAvatarUrls.get(friend.id);
    if (cached) {
      steamAvatarUrls.delete(friend.id);
      steamAvatarUrls.set(friend.id, cached);
      showSteamAvatar(portrait, cached.url);
      scheduleSteamAvatarRefresh(friend.id, cached);
    } else {
      loadSteamAvatar(friend.id);
    }
  }
  if (Number.isInteger(friend.state)) portrait.append(h('i', `st-dot state-${friend.state}`));
  return portrait;
}

function refreshSteamTimes(box) {
  box.querySelectorAll('.st-sub[data-last-logoff]').forEach((label) => {
    const lastLogoff = Number(label.dataset.lastLogoff);
    if (lastLogoff > 0) label.textContent = t('w.steam.lastSeen', { time: shortDur(clockNow() - lastLogoff * 1000) });
  });
  box.querySelectorAll('.st-time[data-at]').forEach((label) => {
    const at = Number(label.dataset.at);
    const age = Math.max(0, clockNow() - at);
    label.textContent = age < 60_000 ? t('time.justNow') : t('time.ago', { dur: shortDur(age) });
  });
}

function steamFriendRow(friend, sub) {
  const classes = ['st-row'];
  if (Number.isInteger(friend.state)) classes.push(`state-${friend.state}`);
  if (friend.state > 0) classes.push('online');
  const detail = h('small', 'st-sub', sub);
  if (friend.state <= 0 && !friend.game && friend.lastLogoff) detail.dataset.lastLogoff = String(friend.lastLogoff);
  return h('div', classes.join(' '),
    steamPortrait(friend), h('span', 'st-info', h('b', 'st-name', friend.name || t('w.steam.user')), detail));
}

W.steam = {
  needs: ['tick'],
  create(box, { o }) {
    let data = null, lastKey = '', failed = false, settled = false;
    const load = async () => {
      try { data = await api('/steam', 'GET', 5000); failed = false; settled = true; return true; }
      catch (_) { failed = true; settled = true; return false; }
    };
    const stateLabel = (state) => ({
      1: t('w.steam.state.online'), 2: t('w.steam.state.busy'), 3: t('w.steam.state.away'),
      4: t('w.steam.state.snooze'), 5: t('w.steam.state.trade'), 6: t('w.steam.state.play'),
    }[state] || t('w.offline'));
    const render = () => {
      const key = JSON.stringify([data, o.offline, box.clientHeight, failed, settled]);
      if (key === lastKey) { refreshSteamTimes(box); return; }
      lastKey = key;
      if (!data) { box.replaceChildren(h('div', 'empty', t(failed ? 'w.unavailable' : 'w.loading'))); return; }
      if (!data.enabled) { box.replaceChildren(h('div', 'w-title', t('w.steam.title')), h('div', 'empty', t('w.steam.turnOn'))); return; }
      const s = data.snapshot || {};
      if (!s.connected && !s.friends?.length) {
        box.replaceChildren(h('div', 'w-title', t('w.steam.title')), h('div', 'empty', s.error || t('panel.connecting')));
        return;
      }
      const all = s.friends || [];
      const friends = (o.offline ? all : all.filter((f) => f.state > 0))
        .sort((a, b) => Number(!!b.game) - Number(!!a.game) || a.name.localeCompare(b.name));
      const body = [];
      if (failed || s.error) body.push(h('div', 'st-error', t('w.steam.stale')));
      if (s.error) body.push(h('div', 'st-error', s.error));
      if (!s.totalFriends) body.push(h('div', 'empty', t('w.steam.noFriends')));
      else if (!all.length) body.push(h('div', 'empty', t('w.steam.noVisibleFriends')));
      else if (!friends.length) body.push(h('div', 'empty', t('w.steam.noOnline')));
      else body.push(h('div', 'st-list', ...friends.map((f) => steamFriendRow(f,
        f.game ? t('w.steam.playing', { game: f.game })
          : f.state > 0 ? stateLabel(f.state)
            : f.lastLogoff ? t('w.steam.lastSeen', { time: shortDur(clockNow() - f.lastLogoff * 1000) })
              : Number.isInteger(f.state) ? stateLabel(f.state) : '?'))));
      box.replaceChildren(h('div', 'st-head', h('div', 'w-title', t('w.steam.title')),
        h('span', 'st-count', t('w.steam.onlineCount', { online: s.onlineCount || 0, total: s.totalFriends || 0 }))), ...body);
    };
    const tick = every(15000, async () => { await load(); render(); });
    return { update: () => { tick(); render(); } };
  },
};

// A short local history of public Steam presence changes (not private chat messages).
W['steam-activity'] = {
  needs: ['tick'],
  create(box) {
    let data = null, lastKey = '', failed = false, settled = false;
    const load = async () => {
      try { data = await api('/steam', 'GET', 5000); failed = false; settled = true; return true; }
      catch (_) { failed = true; settled = true; return false; }
    };
    const render = () => {
      const key = JSON.stringify([data, failed, settled]);
      if (key === lastKey) { refreshSteamTimes(box); return; }
      lastKey = key;
      if (!data) { box.replaceChildren(h('div', 'empty', t(failed ? 'w.unavailable' : 'w.loading'))); return; }
      if (!data.enabled) { box.replaceChildren(h('div', 'w-title', t('w.steam.activity.title')), h('div', 'empty', t('w.steam.turnOn'))); return; }
      const s = data.snapshot || {};
      if (!s.connected && !s.activity?.length) {
        box.replaceChildren(h('div', 'w-title', t('w.steam.activity.title')), h('div', 'empty', s.error || t('panel.connecting')));
        return;
      }
      const events = s.activity || [];
      const rows = events.map((e) => {
        const label = e.kind === 'playing' ? t('w.steam.activity.playing', { game: e.game || '' })
          : e.kind === 'offline' ? t('w.steam.activity.offline') : t('w.steam.activity.online');
        const age = e.at ? clockNow() - e.at : 0;
        const time = h('small', 'st-time', age < 60_000 ? t('time.justNow') : t('time.ago', { dur: shortDur(age) }));
        if (e.at) time.dataset.at = String(e.at);
        return h('div', 'st-event', steamPortrait(e),
          h('span', 'st-info', h('b', 'st-name', e.name || t('w.steam.user')), h('small', 'st-sub', label)),
          time);
      });
      // replaceChildren, unlike h(), writes a null child as the text "null": leave out the error rows that don't apply
      box.replaceChildren(...[h('div', 'st-head', h('div', 'w-title', t('w.steam.activity.title')),
        h('span', 'st-count', events.length)),
      failed || s.error ? h('div', 'st-error', t('w.steam.stale')) : null,
      s.error ? h('div', 'st-error', s.error) : null,
      events.length ? h('div', 'st-list st-activity-list', ...rows) : h('div', 'empty', t('w.steam.activity.empty'))].filter(Boolean));
    };
    const poll = every(30000, async () => { await load(); render(); });
    return { update: () => { poll(); render(); } };
  },
};

// Home Assistant entities through the agent (which holds the token). Tap a light, switch, scene… to switch it,
// when the widget allows it.
export const HA_ICONS = {
  light: '💡', switch: '🔌', fan: '🌀', cover: '🪟', media_player: '🎵', scene: '🎬', script: '📜', automation: '🤖',
  climate: '🌡️', person: '🧑', vacuum: '🧹', camera: '📷', input_boolean: '🔘', button: '🔘', input_button: '🔘', sun: '☀️', weather: '⛅',
};
export const HA_CLASS_ICONS = {
  temperature: '🌡️', humidity: '💧', power: '⚡', energy: '⚡', battery: '🔋', illuminance: '☀️', door: '🚪', garage_door: '🚪',
  window: '🪟', motion: '🏃', occupancy: '🧍', presence: '🧍', moisture: '💧', smoke: '🔥', gas: '🔥', co2: '🫧', carbon_dioxide: '🫧',
  pm25: '🌫️', connectivity: '📶', plug: '🔌', outlet: '🔌', lock: '🔒', sound: '🔊', vibration: '📳',
};
export const HA_SWITCHABLE = new Set(['light', 'switch', 'fan', 'input_boolean', 'automation', 'siren', 'humidifier', 'group', 'cover', 'media_player',
  'scene', 'script', 'button', 'input_button', 'lock', 'vacuum']);
const HA_MAX_ITEMS = 200; // keep in step with HomeAssistant.MaxItems in the agent
const HA_BATCH_CHARS = 6000; // encoded ids per /ha/states request, well under the agent's 16 KB request line
export const HA_ACTIVE = new Set(['on', 'open', 'opening', 'unlocked', 'playing', 'home', 'cleaning', 'heat', 'cool', 'heat_cool', 'auto', 'detected']);

export function haState(e) {
  const s = e.state, dom = e.id.split('.')[0], dc = e.deviceClass;
  if (s === 'unavailable' || s === 'unknown') return s === 'unknown' ? '—' : t('w.unavailable');
  if (dom === 'binary_sensor') {
    const on = s === 'on';
    if (['door', 'window', 'garage_door', 'opening'].includes(dc)) return on ? tp('Open') : tp('Closed');
    if (['motion', 'occupancy', 'presence'].includes(dc)) return on ? tp('Detected') : tp('No detection');
    if (dc === 'moisture') return on ? tp('Wet') : tp('Dry');
    return on ? tp('On') : tp('Off');
  }
  if (dom === 'scene' || dom === 'script' || dom === 'button' || dom === 'input_button') return tp('Run');
  if (/^-?\d+(\.\d+)?$/.test(s)) { const n = +s; return (Math.abs(n) >= 100 ? Math.round(n) : Math.round(n * 10) / 10) + (e.unit ? ' ' + e.unit : ''); }
  return s.replace(/_/g, ' ').replace(/^./, (c) => c.toUpperCase());
}

W.ha = {
  needs: ['tick'],
  create(box, { o }) {
    // "items" (the entity editor) wins over the older comma-separated "entities"; an item without its own
    // "control" follows the widget's. The agent checks the same rule before it switches anything.
    const items = [];
    const seenIds = new Set();
    const listed = Array.isArray(o.items) ? o.items : [];
    for (const it of listed) {
      const id = it && typeof it.id === 'string' ? it.id.trim() : '';
      if (!id.includes('.') || seenIds.has(id)) continue;
      if (seenIds.size >= HA_MAX_ITEMS) break; // the cap counts usable rows, like the agent's
      seenIds.add(id);
      items.push({ id, name: String(it.name || '').trim(), icon: String(it.icon || '').trim(), showName: it.showName !== false, showIcon: it.showIcon !== false,
        control: 'control' in it ? it.control === true : o.control === true }); // like the agent: not true or false is off
    }
    // like the agent: a non-empty "items" list is final, even when none of its rows is usable
    if (!listed.length) for (const id of String(o.entities || '').split(/[\s,;]+/).filter((x) => x.includes('.')).slice(0, HA_MAX_ITEMS)) items.push({ id, name: '', icon: '', showName: true, showIcon: true, control: o.control === true });
    const ids = items.map((i) => i.id);
    let data = null, lastKey = '', busy = new Set();
    const grid = h('div', 'ha-grid');
    if (o.title) box.append(h('div', 'w-title', o.title));
    box.append(grid);
    // 200 long ids would outgrow the agent's request line, so ask in batches and merge the answers
    const batches = [];
    for (let cur = [], len = 0, i = 0; i <= ids.length; i++) {
      const n = i < ids.length ? encodeURIComponent(ids[i]).length + 3 : 0;
      if (cur.length && (i === ids.length || len + n > HA_BATCH_CHARS)) { batches.push(cur); cur = []; len = 0; }
      if (i < ids.length) { cur.push(ids[i]); len += n; }
    }
    const load = async () => {
      try {
        const parts = await Promise.all(batches.map((b) => api('/ha/states?ids=' + encodeURIComponent(b.join(',')))));
        if (parts.length) data = { ...parts[0], entities: parts.flatMap((p) => p.entities || []) };
      } catch (_) {}
    };
    const toggle = async (e) => {
      if (busy.has(e.id)) return; // a second tap while a toggle is in flight would flip the light back
      haptic();
      busy.add(e.id); render(true);
      try {
        const r = await fetch(`${API}/ha/toggle/${encodeURIComponent(e.id)}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
        if (!r.ok) toast((await r.json().catch(() => ({}))).error || tp('Could not switch it'), 'err');
      } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); }
      setTimeout(async () => { await load(); busy.delete(e.id); render(true); }, 700);
    };
    const render = (force = false) => {
      const key = JSON.stringify([data, [...busy]]);
      if (!force && key === lastKey) return;
      lastKey = key;
      if (!ids.length) { grid.replaceChildren(h('div', 'empty', t('w.ha.empty'))); return; }
      if (!data) { grid.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!data.configured) { grid.replaceChildren(h('div', 'empty', data.error)); return; }
      const byId = new Map(data.entities.map((e) => [e.id, e]));
      grid.replaceChildren(...items.map((it) => {
        const e = byId.get(it.id) || { id: it.id, state: 'unknown', name: it.id };
        const dom = e.id.split('.')[0];
        const active = HA_ACTIVE.has(e.state);
        const icon = it.icon || (dom === 'lock' ? (e.state === 'unlocked' ? '🔓' : '🔒') : HA_CLASS_ICONS[e.deviceClass] || HA_ICONS[dom] || '◻️');
        const can = it.control && HA_SWITCHABLE.has(dom) && e.state !== 'unavailable';
        const tile = h('div', 'ha-tile' + (active ? ' on' : '') + (can ? ' can' : '') + (busy.has(e.id) ? ' busy' : '') + (e.state === 'unavailable' ? ' gone' : ''),
          ...(it.showIcon ? [h('span', 'ha-ico', rich(icon))] : []), ...(it.showName ? [h('span', 'ha-name', it.name || e.name)] : []), h('b', 'ha-state', haState(e)));
        if (can) tile.addEventListener('click', () => toggle(e));
        return tile;
      }), ...(data.error ? [h('div', 'ha-err', icon('warn', 'm'), data.error)] : []));
    };
    const tick = every(4000, async () => { await load(); render(); });
    return { update: () => { tick(); render(); } };
  },
};

// Docker / Podman containers on the PC. Tap one for start / stop / restart (when the widget allows it).
W.docker = {
  needs: ['tick'],
  create(box, { o }) {
    const filter = String(o.filter || '').toLowerCase();
    let data = null, open = null, busy = null, lastKey = '';
    const list = h('div', 'dk-list'), head = h('div', 'w-title', o.title || en('Docker'), h('span', 'dk-count'));
    box.append(head, list);
    const act = async (c, action) => {
      haptic();
      busy = c.id; render(true);
      try {
        const r = await fetch(`${API}/docker/${encodeURIComponent(c.id)}/${action}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
        const j = await r.json().catch(() => ({}));
        if (!r.ok) toast(j.error || tpv(action === 'stop' ? 'Could not stop {name}' : action === 'start' ? 'Could not start {name}' : 'Could not restart {name}', { name: c.name }), 'err');
        else toast(`${c.name}: ${tp(action === 'stop' ? 'stopped' : action === 'start' ? 'started' : 'restarted')}`, 'ok');
      } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); }
      busy = null; open = null;
      await load(); render(true);
    };
    const load = async () => { try { data = await api('/docker'); } catch (_) {} };
    const render = (force = false) => {
      const snap = data?.snapshot;
      const matched = (snap?.containers || []).filter((c) => !filter
        || c.name.toLowerCase().includes(filter) || (c.project || '').toLowerCase().includes(filter));
      const items = o.stopped === false ? matched.filter((c) => c.state === 'running') : matched;
      const key = JSON.stringify([!!data, snap?.available, snap?.error, snap?.updated === 0, matched.length, items, data?.control, open, busy, box.clientHeight]);
      if (!force && key === lastKey) return;
      lastKey = key;
      const running = items.filter((c) => c.state === 'running').length;
      head.querySelector('.dk-count').textContent = snap?.available && (!snap.error || matched.length) ? ` ${running}/${matched.length}` : '';
      if (!data || (!snap?.updated && !snap?.error)) { list.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!snap.available || (snap.error && !items.length)) { list.replaceChildren(h('div', 'empty', snap.error || tp('Docker is not running'))); return; }
      if (!items.length) {
        const msg = matched.length
          ? tpv('No running containers ({n} stopped)', { n: matched.length })
          : filter ? tpv('No containers match "{filter}"', { filter: o.filter }) : tp('No containers');
        list.replaceChildren(h('div', 'empty', msg));
        return;
      }
      list.replaceChildren(...items.map((c) => {
        const st = c.health === 'unhealthy' ? 'bad' : c.state === 'running' ? (c.health === 'starting' ? 'warn' : 'ok') : c.state === 'restarting' || c.state === 'paused' ? 'warn' : 'off';
        const row = h('div', 'dk-row ' + st + (open === c.id ? ' open' : ''),
          h('span', 'dk-dot'),
          h('span', 'dk-name', c.name, h('small', null, ' ' + (c.project ? c.project + ' · ' : '') + c.image.split('@')[0])),
          h('span', 'dk-stat', busy === c.id ? '…' : c.state === 'running' ? (c.cpu != null ? `${c.cpu.toFixed(1)}%` + (c.mem ? ` · ${c.mem}` : '') : c.status) : c.status.replace(/ ago$/, '')));
        row.addEventListener('click', () => {
          if (!data.control) { toast(tp('Turn on "Allow start / stop" in the widget settings on the PC')); return; }
          haptic(); open = open === c.id ? null : c.id; render(true);
        });
        if (open !== c.id) return row;
        const btn = (label, action, cls = '') => {
          const b = h('button', 'dk-btn ' + cls, label);
          b.addEventListener('click', (e) => { e.stopPropagation(); act(c, action); });
          return b;
        };
        return h('div', 'dk-wrap', row, h('div', 'dk-acts', ...(c.state === 'running' ? [btn('↻ ' + tp('Restart'), 'restart'), btn('■ ' + tp('Stop'), 'stop', 'danger')] : [btn('▶ ' + tp('Start'), 'start', 'go')])));
      }));
    };
    const tick = every(4000, async () => { await load(); render(); });
    return { update: () => { tick(); render(); } };
  },
};

// The computer's installed applications (macOS, Linux): search, tap one to open it (or bring it forward) on the computer.
// The phone only sends the app's id; the agent opens apps from its own scan.
// Widgets whose stars are being set (page/widget -> { editing, saving, pinned: the order on screen, show }):
// reading the settings again after a star, or turning the phone, can draw the widget anew. The new one then takes this
// over: it goes on choosing instead of opening the next app tapped, and waits for the save under way
const appsChoosing = new Map();
W.apps = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const names = () => String(o.pinned || '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
    // Favourites (★) are that same list, saved in this widget's options on the computer. A widget inside a Smart Stack
    // or a preview has no saved place of its own to write to.
    const canEdit = !PREVIEW && !!w && !String(w.id).includes(':') && !!page?.id;
    const place = canEdit ? page.id + '/' + w.id : '';
    const before = appsChoosing.get(place);
    // pinned is the order on screen: while stars are being set the tiles stay where they are
    const st = before && (before.saving || before.editing) ? before
      : { editing: false, saving: false, pinned: names() };
    if (canEdit) appsChoosing.set(place, st);
    // a save is settled: the widget on screen by then shows it, with the new list when there is one
    st.show = (list) => {
      if (list !== undefined) o.pinned = list;
      if (!st.editing) st.pinned = names(); // Done came before the answer
      render(true);
    };
    const confirm = o.confirm !== false; // first tap selects, a second tap within a few seconds opens
    let data = null, q = '', busy = null, armed = null, armTimer = 0, lastKey = '';
    const disarm = () => { clearTimeout(armTimer); if (armed) { armed = null; render(true); } };
    const favs = h('button', 'dc-favbtn ap-favs');
    favs.hidden = true;
    favs.addEventListener('click', () => {
      haptic();
      st.editing = !st.editing;
      clearTimeout(armTimer); armed = null;
      if (!st.editing) st.pinned = names();
      render(true);
    });
    const head = h('div', 'w-title', h('span', 'ap-title', o.title || en('Apps'), h('span', 'ap-count')), favs);
    const search = h('input', 'ap-search');
    search.type = 'search';
    search.placeholder = tp('Search apps');
    search.autocomplete = 'off';
    search.spellcheck = false;
    search.addEventListener('input', () => { q = search.value.trim().toLowerCase(); render(true); });
    const grid = h('div', 'ap-grid');
    box.append(head, ...(o.search === false ? [] : [search]), grid);

    const load = async () => { try { data = await api('/apps', 'GET', 10_000); } catch (_) { return false; } };
    const open = async (a) => {
      if (!data?.canOpen) { toast(tp('Opening apps needs an All apps widget saved on a page')); return; }
      haptic();
      busy = a.id; render(true);
      try {
        const r = await fetch(`${API}/apps/open?id=${encodeURIComponent(a.id)}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
        const j = await r.json().catch(() => ({}));
        if (r.ok) toast(tpv('Opening {name}', { name: a.name }), 'ok'); else toast(j.error || tpv('Could not open {name}', { name: a.name }), 'err');
      } catch (_) { toast(tp('The PC did not answer'), 'err'); }
      busy = null; render(true);
    };
    const starred = (a) => names().includes(a.name.trim().toLowerCase());
    const star = async (a) => {
      if (st.saving) return; // one save at a time: each one carries the settings version the previous one produced
      // without a settings version from the computer, what is on screen may be an old copy: nothing is written over it
      if (cfgVersion == null) { toast(t('w.discord.favFailed'), 'err'); return; }
      st.saving = true;
      haptic(); render(true);
      let list;
      const sent = cfgVersion;
      try {
        const mark = configMark();
        const r = await api('/widget/' + encodeURIComponent(page.id) + '/' + encodeURIComponent(w.id) + '/app-favorite?id=' + encodeURIComponent(a.id)
          + '&on=' + !starred(a) + '&version=' + encodeURIComponent(sent), 'POST', 8000);
        // settings read meanwhile may be newer than this answer: then they count, not its list. Where that read failed, the
        // panel still has the settings from before
        if (configReadSince(mark)) await loadConfig();
        // keep the panel's own copy of the settings in step, so the saved version doesn't rebuild the page (as Discord does)
        if (cfgVersion === sent) {
          list = r.pinned;
          const saved = (cfg.pages || []).find((p) => p.id === page.id)?.widgets?.find((x) => x.id === w.id);
          if (saved) { saved.options = { ...(saved.options || {}), pinned: r.pinned }; store.set('cfg', cfg); }
          localWriteStored(r.version);
        }
      } catch (e) {
        toast(t(e?.status === 409 ? 'w.discord.favChanged' : 'w.discord.favFailed'), 'err');
        await loadConfig(); // a save whose answer was lost shows, and the next star isn't refused over an old version
      }
      st.saving = false;
      st.show(list);
    };
    const rank = (a) => { const i = st.pinned.indexOf(a.name.toLowerCase()); return i < 0 ? st.pinned.length : i; };
    // Tiles keep their elements from one paint to the next (app id -> { el, label, icon, failed, a }): a new <img>
    // paints empty until it decodes again, so rebuilding the grid on a tap blanked every icon (#2052). The grid is put
    // together again only when the list or its order changes; a tap or a selection only touches the tile's class and label.
    const tiles = new Map();
    let listKey = '';
    const iconEl = (rec) => {
      const img = h('img', 'ap-ico');
      img.loading = 'lazy';
      img.decoding = 'async';
      img.alt = '';
      // Bump this once after an icon encoder/compositing fix: the endpoint intentionally caches icons for 24 hours,
      // and a changed URL prevents an older black-background PNG from being reused.
      const src = `${API}/apps/icon?id=${encodeURIComponent(rec.a.id)}&v=2`;
      img.src = src;
      // The first conversion of an icon can outlast the request on a busy computer; show the initial, try once more later.
      // The next change of the list also tries again (with a new element), as the rebuilt grid did before.
      img.addEventListener('error', () => {
        const letter = h('span', 'ap-ico ap-letter', rec.a.name.slice(0, 1).toUpperCase());
        img.replaceWith(letter);
        rec.icon = letter;
        rec.failed = true;
        setTimeout(() => {
          if (rec.icon !== letter || !letter.isConnected) return;
          const again = h('img', 'ap-ico');
          again.alt = '';
          again.addEventListener('load', () => {
            if (rec.icon !== letter) return;
            letter.replaceWith(again);
            rec.icon = again;
            rec.failed = false;
          }, { once: true });
          again.src = src + '&retry=1';
        }, 15_000);
      }, { once: true });
      return img;
    };
    const tileFor = (a) => {
      let rec = tiles.get(a.id);
      if (!rec) {
        rec = { a, failed: false };
        rec.icon = iconEl(rec);
        rec.label = h('span', 'ap-name');
        rec.star = h('span', 'ap-star');
        rec.star.setAttribute('aria-hidden', 'true');
        rec.el = h('button', 'ap-tile', rec.icon, rec.label, rec.star);
        // rec.a, not a: the same tile serves the app after a rename in a later scan
        rec.el.addEventListener('click', () => {
          const app = rec.a;
          if (st.editing) { star(app); return; }
          if (!confirm || armed === app.id) { clearTimeout(armTimer); armed = null; open(app); return; }
          haptic();
          armed = app.id;
          clearTimeout(armTimer);
          armTimer = setTimeout(disarm, 4000);
          render(true);
        });
        tiles.set(a.id, rec);
      } else if (rec.failed) {
        const img = iconEl(rec);
        rec.icon.replaceWith(img);
        rec.icon = img;
        rec.failed = false;
      }
      rec.a = a;
      rec.el.title = a.name;
      return rec.el;
    };
    const paint = (rec) => {
      const id = rec.a.id, isArmed = armed === id;
      rec.el.classList.toggle('busy', busy === id);
      rec.el.classList.toggle('armed', isArmed);
      const text = isArmed ? tp('Tap again to open') : rec.a.name;
      if (rec.label.textContent !== text) rec.label.textContent = text;
      const on = st.editing && starred(rec.a);
      rec.star.hidden = !st.editing;
      rec.star.textContent = on ? '★' : '☆';
      rec.star.classList.toggle('on', on);
      // a name with a comma can't stand in the comma-separated list
      rec.el.disabled = st.editing && (st.saving || rec.a.name.includes(','));
      if (st.editing) rec.el.setAttribute('aria-label', rec.a.name + ' · ' + t(on ? 'w.discord.removeFav' : 'w.discord.addFav'));
      else rec.el.removeAttribute('aria-label');
    };
    const render = (force = false) => {
      const all = data?.apps || [];
      favs.hidden = !canEdit || !all.length;
      const favsText = st.editing ? t('w.discord.done') : '★';
      if (favs.textContent !== favsText) favs.textContent = favsText;
      favs.classList.toggle('on', st.editing);
      favs.setAttribute('aria-label', st.editing ? t('w.discord.done') : t('w.discord.favorites'));
      const items = all.filter((a) => !q || a.name.toLowerCase().includes(q))
        .sort((x, y) => rank(x) - rank(y) || x.name.localeCompare(y.name));
      const key = JSON.stringify([items.map((a) => [a.id, a.name]), busy, armed, data?.supported, data?.canOpen]);
      if (!force && key === lastKey) return;
      lastKey = key;
      head.querySelector('.ap-count').textContent = all.length ? ` ${q ? items.length + '/' : ''}${all.length}` : '';
      const empty = !data ? tp('Loading…') : !data.supported ? tp('The apps list is available on Windows, macOS and Linux')
        : !items.length ? (q ? tpv('No apps match "{q}"', { q: search.value.trim() }) : tp('No apps found')) : '';
      if (empty) { listKey = ''; grid.replaceChildren(h('div', 'empty', empty)); return; }
      const nextList = JSON.stringify(items.map((a) => [a.id, a.name]));
      if (nextList !== listKey) {
        listKey = nextList;
        const known = new Set(all.map((a) => a.id));
        for (const id of tiles.keys()) if (!known.has(id)) tiles.delete(id);
        // the same nodes, moved: a focused tile that stays in the list keeps the keyboard focus
        const focused = document.activeElement;
        grid.replaceChildren(...items.map(tileFor));
        if (focused && focused !== document.activeElement && grid.contains(focused)) focused.focus({ preventScroll: true });
      }
      for (const a of items) paint(tiles.get(a.id));
    };
    const tick = every(60_000, async () => { const ok = await load(); render(); return ok; }, 5000);
    return { update: () => { tick(); render(); } };
  },
};

// A calendar's events in the time of day to show (wallTime), as `now` is there; an all-day event is a date already.
const wallEvents = (cal) => (cal?.events || []).map((e) => (e.allDay ? e : { ...e, start: wallTime(e.start).getTime(), end: wallTime(e.end).getTime() }));

// Tapping a calendar row (Agenda) or the title (Next up) opens that event's own page on the computer, by its
// opaque id; the agent refuses an id that is no longer in its list, so a stale tap cannot open a different event.
function openEvent(id) { openOnPc('/calendar/open?id=' + encodeURIComponent(id)).catch((e) => toast(e && e.message ? e.message : t('panel.pcNoAnswer'), 'err')); }

// Upcoming events from the calendars set up in the agent (ICS feeds). Small: the current / next event; larger: a
// list grouped by day, with the event that is happening now highlighted.
W.agenda = {
  needs: ['calendar', 'tick'],
  create(box, ctx) {
    const { o } = ctx;
    const hideWhenEmpty = emptyHider(ctx);
    const days = Math.max(1, Math.min(31, +o.days || 7));
    const showCountdown = o.showCountdown !== false;
    const showEndTime = o.showEndTime !== false;
    const only = String(o.calendars || '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
    let lastKey = '';
    const hm = (ms) => fmtHM(new Date(ms));
    const currentEventSubtitle = (event) => showEndTime
      ? tpv('Now · until {time}', { time: hm(event.end) })
      : `${tp('Now')} · ${hm(event.start)}`;
    const dayKey = (ms) => new Date(ms).toDateString();
    const dayName = (ms) => {
      const d = new Date(ms), now = wallNow();
      const diff = Math.round((new Date(d.toDateString()) - new Date(now.toDateString())) / 864e5);
      return diff === 0 ? t('time.today') : diff === 1 ? t('time.tomorrow') : d.toLocaleDateString(LOCALE, { weekday: 'short', day: 'numeric', month: 'short' });
    };
    const inMin = (ms) => {
      const left = ms - wallNow().getTime(), m = Math.round(left / 60000);
      return m < 1 ? t('time.now') : m < 60 ? t('time.inDur', { dur: t('time.min', { m }) }) : m < 24 * 60 ? t('time.inDur', { dur: fmtDur(left) }) : '';
    };
    const render = () => {
      const cal = D.calendar;
      const now = wallNow().getTime();
      const today = new Date(now);
      // Whole days follow the local calendar even when the clocks change, also where a day starts at 01:00 because
      // its midnight is skipped (Santiago): the end is built from the date, not moved on from today's start.
      const wholeDays = Math.floor(days);
      const until = new Date(today.getFullYear(), today.getMonth(), today.getDate() + wholeDays).getTime() + (days - wholeDays) * 864e5;
      const list = wallEvents(cal).filter((e) => e.end > now && e.start < until && (!only.length || only.includes(e.calendar.toLowerCase())));
      hideWhenEmpty(!!cal?.updated && !list.length);
      const small = box.clientHeight < 110;
      const key = JSON.stringify([list.map((e) => e.start + e.title), Math.floor(now / 30000), small, box.clientHeight]);
      if (key === lastKey) return;
      lastKey = key;
      box.classList.toggle('small', small);
      if (!cal) { box.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
      if (!cal.updated && !list.length) { box.replaceChildren(h('div', 'w-title', o.title || en('Agenda')), h('div', 'empty', tp('Add a calendar in Settings › General'))); return; }
      const timed = list.filter((e) => !e.allDay);
      const cur = timed.find((e) => e.start <= now);
      const next = timed.find((e) => e.start > now);
      if (small) {
        const e = cur || next || list[0];
        if (!e) { box.replaceChildren(h('div', 'ag-big-t', tp('No events')), h('div', 'ag-big-s', tpv('next {n} days', { n: days }))); return; }
        box.style.setProperty('--c', e.color);
        box.replaceChildren(
          h('div', 'ag-big-s', e === cur ? currentEventSubtitle(e) : e.allDay ? dayName(e.start) + tp(' · all day') : `${showCountdown && dayName(e.start) === t('time.today') ? inMin(e.start) || t('time.today') : dayName(e.start)} · ${hm(e.start)}`),
          h('div', 'ag-big-t', e.title));
        return;
      }
      const rows = [];
      let lastDay = '';
      for (const e of list) {
        // events that have already started (including today's all-day ones) belong to today
        const at = e.start < now ? now : e.start;
        const dk = dayKey(at);
        if (dk !== lastDay) { rows.push(h('div', 'ag-day', dayName(at))); lastDay = dk; }
        const isNow = e === cur;
        const row = h('div', 'ag-row' + (isNow ? ' now' : ''),
          h('span', 'ag-dot'),
          h('span', 'ag-time', e.allDay ? tp('all day') : hm(e.start)),
          h('span', 'ag-title', e.title, o.location !== false && e.location ? h('small', null, ' · ' + e.location) : null),
          h('span', 'ag-when', isNow && showEndTime ? tpv('until {time}', { time: hm(e.end) })
            : showCountdown && e === next ? inMin(e.start) : ''));
        row.style.setProperty('--c', e.color);
        // tapping a row opens the event's own page on the computer, by its opaque id, and only when this
        // widget's option and the event's own canOpen both allow it
        if (o.open === true && e.canOpen === true) {
          row.classList.add('link');
          row.onclick = () => { haptic(); openEvent(e.id); };
        }
        if (isNow) row.style.setProperty('--p', Math.min(1, (now - e.start) / Math.max(1, e.end - e.start)));
        rows.push(row);
      }
      const body = h('div', 'ag-list', ...(rows.length ? rows : [h('div', 'empty', tpv('Nothing in the next {n} days', { n: days }))]));
      box.replaceChildren(h('div', 'w-title', o.title || en('Agenda'), cal.errors?.length ? h('span', 'ag-err', ' ', icon('warn')) : null), body);
      // drop rows that do not fit, keeping the day headers tidy
      while (body.scrollHeight > body.clientHeight + 2 && body.childElementCount > 1) {
        body.lastElementChild.remove();
        if (body.lastElementChild?.classList.contains('ag-day')) body.lastElementChild.remove();
      }
    };
    return { update: render };
  },
};

// Lights up while the PC's microphone or camera is in use (agent: PrivacyMonitor) or while a pushed value is on.
W.onair = {
  needs: ['state', 'push'],
  create(box, { o }) {
    box.classList.add('w-onair');
    const sign = h('div', 'oa-sign', o.text || o.title || tp('ON AIR')), sub = h('div', 'oa-sub');
    box.append(sign, sub);
    const src = o.source || 'both';
    return {
      update() {
        const p = D.state?.privacy;
        const mic = (src === 'both' || src === 'mic') && !!p?.mic;
        const cam = (src === 'both' || src === 'camera') && !!p?.camera;
        const obs = D.state?.obs;
        const obsLive = (src === 'both' || src === 'obs') && !!obs && (obs.streaming || (obs.recording && !obs.recordPaused));
        const pushKey = o.key ?? 'onair'; // the catalog's default; an emptied field means no pushed value
        let pv = pushKey ? D.push?.[pushKey]?.data : null;
        if (pv && typeof pv === 'object' && 'value' in pv) pv = pv.value;
        const pushed = pv != null && pv !== false && pv !== 0 && !/^(|0|false|off|no)$/i.test(String(pv));
        const on = mic || cam || obsLive || pushed;
        box.classList.toggle('on', on);
        const apps = [...new Set([...(mic ? p.micApps || [] : []), ...(cam ? p.cameraApps || [] : [])])];
        sub.replaceChildren(rich(on
          ? [mic ? '🎙️' : '', cam ? '📷' : '', obsLive ? (obs.streaming ? tp('OBS live') : tp('OBS recording')) : '', apps.join(', ') || (pushed && typeof pv === 'string' ? pv : '')].filter(Boolean).join(' ')
          : (src === 'mic' || src === 'camera') && p && p.mic == null ? tp('Not detectable on this computer') : tp('Off air')));
      },
    };
  },
};
W['meeting-status'] = W.onair;

W.battery = {
  needs: ['tick'],
  always: true, // the pace needs every change of the level, also while another page is open
  create(box) {
    const dial = dialEl(), sub = h('div', 'g-sub'), time = h('div', 'g-sub bat-time');
    box.append(dial, h('div', 'g-label', tp('PHONE')), sub, time);
    let pace = store.get('batpace', null);
    const load = every(20_000, () => {
      if (!bridge) { dial.set(0, '—'); sub.textContent = tp('Only on the phone'); return; }
      try {
        const b = JSON.parse(bridge.battery());
        box.style.setProperty('--q', b.plugged ? '#22c55e' : b.level <= 20 ? '#ef4444' : b.level <= 40 ? '#f59e0b' : '#84cc16');
        dial.set(b.level, b.level, '%');
        sub.replaceChildren(rich((b.plugged ? '⚡ ' + tp('Charging') : tp('On battery')) + (b.temp ? ' · ' + degText(b.temp) : '')));
        const now = Date.now();
        const next = Number.isFinite(b.level) ? batteryStep(pace, b, now) : null;
        if (next !== pace) store.set('batpace', next);
        pace = next;
        const est = batteryTime(pace, now);
        box.classList.toggle('bat-est', !!est);
        setText(time, !est ? '' : est.kind === 'wait' ? t('w.battery.wait') : t('w.battery.' + est.kind, { dur: fmtDur(est.ms) }));
      } catch (_) {}
    });
    return { update: load };
  },
};

// The computers this phone is paired with, one tap to switch (as in the page overview). A USB cable always wins, so
// the buttons wait while one is plugged in.
W.pcswitch = {
  needs: ['state'],
  create(box, { o }) {
    const row = h('div', 'pcs-row'), sub = h('div', 'pcs-sub');
    box.append(o.title === '' ? '' : h('div', 'w-title', o.title || en('Computers')), row, sub);
    let shown = '';
    const render = () => {
      const pcs = pairedPcs(), usb = transport() === 'usb';
      const key = JSON.stringify([pcs, usb, !!bridge]);
      if (key === shown) return;
      shown = key;
      if (!bridge) { row.replaceChildren(h('div', 'empty', tp('Only on the phone'))); sub.textContent = ''; return; }
      if (pcs.length < 2) {
        row.replaceChildren(h('div', 'empty', pcs.length ? tp('Pair another computer over Wi-Fi to switch here') : tp('No computer paired over Wi-Fi')));
        sub.textContent = '';
        return;
      }
      row.replaceChildren(...pcs.map((pc) => {
        const b = h('button', 'ov-pc' + (pc.active && !usb ? ' on' : ''), icon('monitor', 'm'), pc.name || t('panel.computer'));
        b.disabled = usb;
        b.addEventListener('click', (e) => { e.stopPropagation(); switchPc(pc); });
        return b;
      }));
      sub.textContent = usb ? tp('USB cable connected: the panel uses that computer') : '';
    };
    render();
    return { update: render };
  },
};

W.topprocs = {
  needs: ['procs', 'state'],
  create(box, { o }) {
    const byMem = o.sort === 'mem';
    const list = h('div', 'tp-list');
    box.style.setProperty('--c', '#f472b6');
    const title = h('div', 'w-title', en(byMem ? 'Top memory' : 'Top CPU'));
    box.append(title, list);
    const rowMap = new Map();
    return {
      update() {
        const pc = D.state?.pc;
        if (byMem && pc?.ramTotalGb) {
          const pct = Math.round((pc.ramUsedGb / pc.ramTotalGb) * 100);
          title.replaceChildren(en('Top memory'), ` (${pct}% · ${Math.round(pc.ramUsedGb)}/${Math.round(pc.ramTotalGb)} GB)`);
        } else if (!byMem && pc?.cpu != null) {
          title.replaceChildren(en('Top CPU'), ` (${Math.round(pc.cpu)}%)`);
        }
        const data = D.procs;
        if (!data?.groups?.length) { rowMap.clear(); list.replaceChildren(h('div', 'empty', t('w.measuring'))); return; }
        if (list.querySelector('.empty')) list.replaceChildren();
        const n = Math.max(1, Math.floor((box.clientHeight - 30) / 24));
        const top = [...data.groups].sort((a, b) => (byMem ? b.memMb - a.memMb : b.cpu - a.cpu)).slice(0, n);
        const keep = new Set(top.map((g) => g.name));
        for (const [k, el] of rowMap) if (!keep.has(k)) { el.remove(); rowMap.delete(k); }
        for (const g of top) {
          let row = rowMap.get(g.name);
          if (!row) {
            const ico = h('div', 'p-ico');
            fillIcon(ico, g);
            row = h('div', 'tp-i', ico, h('span', 'tp-n'), h('b'));
            row.addEventListener('click', () => { haptic(); openSheet(row._g, canKillAnywhere()); });
            rowMap.set(g.name, row);
          }
          row._g = g;
          row.querySelector('.tp-n').textContent = g.title + (g.count > 1 ? ` ×${g.count}` : '');
          row.querySelector('b').textContent = byMem ? fmtMem(g.memMb) : g.cpu.toFixed(1) + '%';
          list.appendChild(row);
        }
      },
    };
  },
};

const parseQuotaLimit = (v) => (v === '' || v == null ? null : Number.isFinite(Number(v)) ? Number(v) : null);

// `base` is the ring's own tone (--q outer, --q2 inner); warning/critical override it on either ring.
const quotaLimitColor = (l, base = 'var(--q)') => (l.percent >= 95 || l.severity === 'critical'
  ? 'var(--err)'
  : l.percent >= 80 || l.severity === 'warning'
    ? 'var(--warn)'
    : base);

// Inner-ring tone of the outer ring's colour: lightness 60 % when that is clearly different from the colour's own,
// else 17 points darker on dark themes (22 lighter on white). A grey (Codex and Grok on White) has no hue to keep, so
// only its lightness moves; without that both rings, numbers and dots would be drawn in the same colour.
// Computed here so no CSS relative colour or color-mix is needed (Android WebView 87).
function innerTone(colour, white) {
  // `var(--muted)` and other theme colours are read from the theme; an rgb() value is taken as it is
  const ref = /^var\((--[\w-]+)\)$/.exec(colour);
  const v = ref ? cssVar(ref[1]) : colour;
  const m = /^#([0-9a-f]{6})$/i.exec(v) || /^#([0-9a-f]{3})$/i.exec(v);
  const rgb = /^rgba?\(\s*(\d+)[\s,]+(\d+)[\s,]+(\d+)/i.exec(v);
  // a colour that can't be read still needs a tone of its own: the theme's info colour stands in as its second one
  if (!m && !rgb) return 'var(--info)';
  const hex = m && (m[1].length === 3 ? m[1].replace(/./g, '$&$&') : m[1]);
  const [r, g, b] = hex ? [0, 2, 4].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255) : rgb.slice(1, 4).map((x) => Math.min(255, +x) / 255);
  const mx = Math.max(r, g, b), mn = Math.min(r, g, b), d = mx - mn, l = (mx + mn) / 2;
  const s = d ? d / (1 - Math.abs(2 * l - 1)) : 0;
  const hue = d ? (mx === r ? ((g - b) / d + 6) % 6 : mx === g ? (b - r) / d + 2 : (r - g) / d + 4) * 60 : 0;
  const tl = Math.abs(l - .6) >= .2 ? .6 : white ? Math.min(l + .22, .7) : l - .17;
  const k = (n) => (n + hue / 30) % 12;
  const a = s * Math.min(tl, 1 - tl);
  const ch = (n) => Math.round(255 * (tl - a * Math.max(-1, Math.min(k(n) - 3, 9 - k(n), 1)))).toString(16).padStart(2, '0');
  return `#${ch(0)}${ch(8)}${ch(4)}`;
}

// Concentric outer/inner rings with individual pace markers; SVG is rotated -90deg by CSS so 0 is 12 o'clock.
function dualRingSvg(pct1, el1, col1, pct2, el2, col2) {
  const layer = (r, pct, el, cls, style, t1, t2) => {
    const c = 2 * Math.PI * r;
    const off = c * (1 - Math.max(0, Math.min(100, pct)) / 100);
    let tick = '';
    if (el != null) {
      const a = el * 2 * Math.PI;
      const pt = (rad) => [50 + Math.cos(a) * rad, 50 + Math.sin(a) * rad].map((v) => v.toFixed(1));
      const [x1, y1] = pt(t1), [x2, y2] = pt(t2);
      const pts = `x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}"`;
      tick = `<line class="pace-outline" ${pts}/><line class="pace" ${pts}/>`;
    }
    return `<circle class="bg ${cls}" cx="50" cy="50" r="${r}"/>` +
      `<circle class="fg ${cls}" cx="50" cy="50" r="${r}" stroke-dasharray="${c.toFixed(1)}" stroke-dashoffset="${off.toFixed(1)}" style="${style}"/>${tick}`;
  };
  // Each pace marker stays on its own ring's track (stroke 7: outer 39.5-46.5, inner 27.5-34.5).
  return `<svg viewBox="0 0 100 100">${layer(43, pct1, el1, 'qr-out', `stroke:${col1}`, 39.5, 47)}${layer(31, pct2, el2, 'qr-in', `stroke:${col2}`, 27.5, 35)}</svg>`;
}

W.quotaring = {
  needs: ['quotas', 'tick'],
  create(box, { o, at }) {
    const prov = o.provider || 'claude';
    const baseProviderId = (id) => String(id || '').split('@')[0];
    const layoutOpt = ['single', 'dual', 'bars', 'auto'].includes(o.layout) ? o.layout : 'single';
    const idx1 = parseQuotaLimit(o.limit) ?? 0;
    // a layout uses only its own limits; the others stay saved for switching back
    const indices = layoutOpt === 'single'
      ? [idx1]
      : [idx1, parseQuotaLimit(o.limit2), layoutOpt === 'dual' ? null : parseQuotaLimit(o.limit3)].filter((v) => v != null);
    const st = Q_STYLE[baseProviderId(prov)] || { color: '#94a3b8', logo: '●' };
    const paint = () => {
      const white = document.body.dataset.theme === 'white';
      const base = white ? st.light || 'var(--muted)' : st.color;
      box.style.setProperty('--q', base);
      box.style.setProperty('--q2', innerTone(base, white));
    };
    paint();

    let last = 0, lastAuto = '', resolvedCount = indices.length;
    // Wide widgets suit stacked horizontal bars; compact/square widgets fit rings.
    const resolveMode = (count) => {
      if (layoutOpt !== 'auto') return layoutOpt;
      const w = box.clientWidth || at?.w || 1;
      const hh = box.clientHeight || at?.h || 1;
      if (w >= hh * 1.45) return 'bars';
      return count >= 2 ? 'dual' : 'single';
    };
    const showRemaining = o.showRemaining === true;
    const displayPct = (l) => showRemaining ? Math.max(0, Math.min(100, 100 - l.percent)) : l.percent;
    const displayElapsed = (pace) => pace?.elapsed != null ? (showRemaining ? 1 - pace.elapsed : pace.elapsed) : undefined;
    const resetTextOf = (p, l) => fmtReset(l.resetsAt, baseProviderId(p?.id || prov) === 'copilot' && p.source === 'local') || quotaText(l.resetDescription) || '';
    const emptyMsg = (p) => tp(baseProviderId(p?.id || prov) === 'copilot' && p?.error ? p.error : D.quotas ? 'No data' : 'Waiting…');

    const renderSingle = (p, l) => {
      box.classList.remove('qr-bars-mode', 'qr-dual-mode');
      const dial = dialEl(), label = h('div', 'g-label'), sub = h('div', 'g-sub');
      if (!l) {
        dial.set(0, '—');
        label.append(providerLogo(st), ' ', p?.name || prov);
        sub.textContent = emptyMsg(p);
      } else {
        const pace = paceInfo(l);
        const shown = displayPct(l);
        dial.style.setProperty('--qc', quotaLimitColor(l));
        dial.set(shown, Math.round(shown), '%', displayElapsed(pace));
        label.append(providerLogo(st), ` ${p.name} · ${quotaText(l.label)}`);
        sub.textContent = resetTextOf(p, l);
        if (pace?.cls === 'over') sub.className = 'g-sub hot';
      }
      box.replaceChildren(dial, label, sub);
    };

    const renderDual = (p, l1, l2) => {
      // Fall back to a single clean ring when only one limit is available.
      if (!l1 || !l2) { renderSingle(p, l1); return; }
      box.classList.remove('qr-bars-mode');
      box.classList.add('qr-dual-mode');
      const p1 = paceInfo(l1), p2 = paceInfo(l2);
      const dial = h('div', 'g-dial qr-dual-dial');
      const c1 = quotaLimitColor(l1), c2 = quotaLimitColor(l2, 'var(--q2)'); // one source for ring, number and dot
      dial.innerHTML = dualRingSvg(displayPct(l1), displayElapsed(p1), c1, displayPct(l2), displayElapsed(p2), c2); // numbers only
      const num = (cls, l, c) => {
        const n = h('span', cls, String(Math.round(displayPct(l))), h('small', null, '%'));
        n.style.color = c;
        return n;
      };
      dial.appendChild(h('div', 'g-val qr-dual-val', num('qr-v1', l1, c1), num('qr-v2', l2, c2)));
      const label = h('div', 'g-label', providerLogo(st), ' ', p.name);
      const subs = h('div', 'qr-dual-subs');
      for (const [l, pace, c] of [[l1, p1, c1], [l2, p2, c2]]) {
        const rst = resetTextOf(p, l);
        const row = h('div', 'g-sub qr-dual-sub' + (pace?.cls === 'over' ? ' hot' : '') + (rst ? ' has-rst' : ''));
        const dot = h('i', 'qr-dot');
        dot.style.background = c;
        row.appendChild(dot);
        row.appendChild(h('span', 'qr-lbl', quotaText(l.label)));
        if (rst) row.append(h('span', 'qr-sep', ' · '), h('span', 'qr-rst', rst));
        subs.appendChild(row);
      }
      box.replaceChildren(dial, label, subs);
      fitDualNames();
    };

    // A limit name cut short gives way to the reset time; the dot already ties the line to its ring. Measured again
    // on resize too, so a widget made wider gets its names back and one made narrower drops them.
    const fitDualNames = () => {
      for (const row of box.querySelectorAll('.qr-dual-sub.has-rst')) {
        row.classList.remove('no-lbl');
        const name = row.querySelector('.qr-lbl');
        if (name.scrollWidth > name.clientWidth + 1) row.classList.add('no-lbl');
      }
    };

    const renderBars = (p, items) => {
      box.classList.remove('qr-dual-mode');
      box.classList.add('qr-bars-mode');
      const head = h('div', 'qr-head', h('span', 'qr-logo', providerLogo(st)), h('span', 'qr-name', p?.name || prov));
      if (!items.length) {
        box.replaceChildren(head, h('div', 'qr-empty', emptyMsg(p)));
        return;
      }
      // Each new bar starts at the width its old one had and then moves to the new figure, so the width transition
      // plays instead of the bar jumping (the rows are built anew, but only when a figure changed).
      const was = [...box.querySelectorAll('.qr-bar-fill')].map((el) => el.style.width);
      const list = h('div', 'qr-bars'), fills = [];
      list.dataset.n = String(items.length);
      for (const l of items) {
        const pace = paceInfo(l);
        const rst = resetTextOf(p, l);
        const fill = h('i', 'qr-bar-fill');
        const shown = displayPct(l);
        const width = `${Math.max(0, Math.min(100, shown))}%`;
        fill.style.width = was[fills.length] || width;
        fills.push([fill, width]);
        fill.style.background = quotaLimitColor(l);
        const track = h('div', 'qr-bar-track', fill);
        const pacePos = displayElapsed(pace);
        if (pacePos != null) {
          const tick = h('i', 'qr-bar-pace');
          tick.style.left = `${(pacePos * 100).toFixed(1)}%`;
          track.appendChild(tick);
        }
        list.appendChild(h('div', 'qr-bar-row',
          h('span', 'qr-bar-lbl', quotaText(l.label)),
          rst ? h('span', 'qr-bar-reset' + (pace?.cls === 'over' ? ' hot' : ''), rst) : null,
          h('span', 'qr-bar-pct', `${Math.round(shown)}%`),
          track));
      }
      box.replaceChildren(head, list);
      if (fills.some(([fill, width]) => fill.style.width !== width)) {
        void list.offsetWidth; // lay out the start widths first, or the browser skips straight to the end
        for (const [fill, width] of fills) fill.style.width = width;
      }
    };

    // The figures last drawn. A push or 30 s tick that brings the same ones leaves the widget as it is (as the quota
    // list does since #1976): nothing flashes, Dual does not measure its lines again, and the bars can animate.
    let drawn = '';
    const signature = (p, mode, limits) => JSON.stringify([mode, showRemaining, p?.name || prov, limits.length ? '' : emptyMsg(p),
      limits.map((l) => {
        const pace = paceInfo(l);
        // the pace marker is drawn to a tenth of a per cent, so a smaller step changes nothing on screen
        return [l.percent, quotaText(l.label), pace?.cls, pace ? Math.round(pace.elapsed * 1000) : null, resetTextOf(p, l), quotaLimitColor(l)];
      })]);

    const render = () => {
      const providers = quotaProviders();
      const p = providers.find((x) => x.id === prov) ?? providers.find((x) => baseProviderId(x.id) === prov);
      const limits = indices.map((i) => p?.limits?.[i]).filter(Boolean).slice(0, 3);
      resolvedCount = limits.length || indices.length;
      const mode = resolveMode(limits.length);
      lastAuto = mode;
      const sig = signature(p, mode, limits);
      if (sig === drawn) return;
      drawn = sig;
      box.dataset.layout = mode;
      if (mode === 'bars') renderBars(p, limits);
      else if (mode === 'dual') renderDual(p, limits[0], limits[1]);
      else renderSingle(p, limits[0]);
    };

    // On resize Auto draws again only when its layout flips (the mode is part of the signature), so the observer
    // can't feed itself; Dual only measures its names again.
    const watch = (layoutOpt === 'auto' || layoutOpt === 'dual') && typeof ResizeObserver === 'function'
      ? new ResizeObserver(() => {
          if (!box.isConnected) return;
          if (layoutOpt === 'auto' && resolveMode(resolvedCount) !== lastAuto) render();
          else if (box.classList.contains('qr-dual-mode')) fitDualNames();
        })
      : null;
    if (watch) watch.observe(box);

    return {
      theme: paint,
      update(kind) { if (kind === 'tick' && Date.now() - last < 30_000) return; last = Date.now(); render(); },
      destroy() { watch?.disconnect(); },
    };
  },
};

W.volume = {
  needs: ['state'],
  create(box) {
    const fill = h('i'), bar = h('div', 'vb', fill), pct = h('div', 'vb-v', '--');
    const mute = labelled(h('button', 'pb', icon('volume-x')), t('w.a.mute')), down = labelled(h('button', 'pb', '−'), tp('Volume') + ' −'), up = labelled(h('button', 'pb', '+'), tp('Volume') + ' +');
    box.append(h('div', 'w-title', en('Volume')), h('div', 'vb-row', bar, pct), h('div', 'pomo-btns', mute, down, up));
    let dragging = false, timer = 0, dragEndTimer = 0, level = 0;
    const vertical = () => box.clientHeight > box.clientWidth * 1.15;
    const paint = (v, muted) => {
      level = v;
      box.classList.toggle('vert', vertical());
      fill.style[vertical() ? 'height' : 'width'] = v + '%';
      fill.style[vertical() ? 'width' : 'height'] = '100%';
      pct.textContent = muted ? 'muted' : v + '%';
      box.classList.toggle('muted', !!muted);
    };
    const fromPointer = (e) => {
      if ((!D.state?.audio || D.state.audio.canControl === false)) return;
      const r = bar.getBoundingClientRect();
      const f = vertical() ? 1 - (e.clientY - r.top) / r.height : (e.clientX - r.left) / r.width;
      const v = Math.round(Math.max(0, Math.min(1, f)) * 100);
      paint(v, false);
      clearTimeout(timer);
      timer = setTimeout(() => api('/volume?level=' + v, 'POST').catch(() => {}), 80);
    };
    bar.addEventListener('pointerdown', (e) => { clearTimeout(dragEndTimer); dragEndTimer = 0; dragging = true; try { bar.setPointerCapture(e.pointerId); } catch (_) {} fromPointer(e); });
    bar.addEventListener('pointermove', (e) => { if (dragging) fromPointer(e); });
    bar.addEventListener('pointerup', () => { clearTimeout(dragEndTimer); dragEndTimer = setTimeout(() => { dragEndTimer = 0; dragging = false; }, 400); });
    const cancelDrag = () => { clearTimeout(dragEndTimer); dragEndTimer = 0; clearTimeout(timer); dragging = false; };
    bar.addEventListener('pointercancel', cancelDrag);
    bar.addEventListener('lostpointercapture', () => { if (dragging && !dragEndTimer) dragging = false; });
    const op = (q) => async () => { haptic(); try { const a = await api('/volume?' + q, 'POST'); if (a && typeof a === 'object') paint(a.volume, a.muted); } catch (_) {} };
    mute.addEventListener('click', op('op=mute'));
    down.addEventListener('click', op('op=down'));
    up.addEventListener('click', op('op=up'));
    return { update() {
      const a = D.state?.audio;
      box.classList.toggle('unavailable', (!a || a.canControl === false));
      mute.disabled = down.disabled = up.disabled = (!a || a.canControl === false);
      if (a && !dragging) paint(a.volume, a.muted);
      else if (!a) { pct.textContent = 'n/a'; fill.style.width = fill.style.height = '0'; }
    } };
  },
};

// The agent's automation rules: which hold right now, and a button to pause them all for an hour.
const RULE_WHEN = { 'session-waiting': '✳️', 'session-busy': '⚙️', 'media-playing': '🎵', 'media-title': '🎵', 'process-running': '🪟', 'title-in-front': '🪟', 'url-in-front': '🌐', 'mic-in-use': '🎙️', 'camera-in-use': '📷',
  'obs-live': '🔴', 'calendar-event': '📆', 'calendar-soon': '⏰', 'cpu-above': '🔥', 'cpu-temp-above': '🌡️', 'phone-battery-temp-above': '🌡️', 'phone-battery-below': '🪫', 'phone-battery-above': '🔋', idle: '🌙', time: '🕙', push: '📡', 'quota-above': '🎯', 'quota-below': '🪫', 'quota-error': '⚠️', 'quota-stale': '⏳', 'review-requested': '👀',
  'ci-failed': '❌', 'battery-low': '🔋', 'ping-high': '📶', always: '📅' };
W.rules = {
  needs: ['state'],
  create(box, { o }) {
    const list = h('div', 'ru-list'), btn = h('button', 'ru-pause');
    box.append(h('div', 'w-title', o.title || t('s.nav.rules'), btn), list);
    btn.addEventListener('click', (e) => { e.stopPropagation(); toggleRulesPause(); });
    let key = '';
    return {
      update() {
        const rules = (cfg.rules || []).filter((r) => r.enabled !== false);
        const active = D.state?.rules || [];
        const paused = rulesPaused && rulesPaused > clockNow();
        const k = JSON.stringify([rules, active, paused]);
        if (k === key) return;
        key = k;
        btn.replaceChildren(icon(paused ? 'play' : 'pause', 'm'), paused ? tp('Resume') : tp('Pause'));
        btn.hidden = !D.state;
        box.classList.toggle('paused', !!paused);
        if (!rules.length) { list.replaceChildren(h('div', 'empty', tp('Add rules in Settings › Rules'))); return; }
        const sorted = [...rules].sort((a, b) => active.includes(b.id) - active.includes(a.id));
        list.replaceChildren(...(paused ? [h('div', 'ru-note', tpv('Paused until {time}', { time: fmtHM(wallTime(rulesPaused)) }))] : []),
          ...sorted.map((r) => h('div', 'ru-row' + (active.includes(r.id) && !paused ? ' on' : ''),
            h('span', 'ru-ico', emo(RULE_WHEN[r.when] || '⚡')), h('span', 'ru-name', r.name || r.when), h('i', 'ru-dot'))));
      },
    };
  },
};

// The phone's battery with the charge guard's band (Settings › General › Battery care).
W.chargecare = {
  needs: ['tick'],
  create(box) {
    const C = 2 * Math.PI * 42;
    box.innerHTML = '<div class="w-title"></div><div class="cc-body"><div class="cc-wrap"><svg viewBox="0 0 100 100" class="cc-ring">' +
      '<circle class="cc-bg" cx="50" cy="50" r="42"/><circle class="cc-band" cx="50" cy="50" r="42"/><circle class="cc-fg" cx="50" cy="50" r="42"/></svg>' +
      '<b class="cc-pct">—</b></div></div><div class="cc-sub"><span class="cc-state"></span> <span class="cc-text"></span></div>';
    const q = (s) => box.querySelector(s);
    q('.w-title').textContent = tp('Battery care');
    const load = every(15_000, () => {
      const ch = cfg.charge || {};
      const min = ch.min ?? 50, max = ch.max ?? 80;
      const band = q('.cc-band');
      band.style.strokeDasharray = `${(C * (max - min)) / 100} ${C}`;
      band.style.strokeDashoffset = String((-C * min) / 100);
      band.style.opacity = ch.enabled ? '' : '0';
      if (!bridge?.battery) { q('.cc-pct').textContent = '—'; q('.cc-text').textContent = tp('Only on the phone'); return; }
      let b;
      try { b = JSON.parse(bridge.battery()); } catch (_) { return; }
      if (!(b.level >= 0)) return;
      q('.cc-fg').style.strokeDasharray = `${(C * b.level) / 100} ${C}`;
      q('.cc-pct').textContent = b.level + '%';
      q('.cc-state').replaceChildren(emo(b.plugged ? '⚡' : '🔋'));
      const col = b.level <= 20 ? '#ef4444' : ch.enabled && b.level > max ? '#f59e0b' : b.plugged ? '#22c55e' : 'rgb(var(--ambient))';
      box.style.setProperty('--cc', col);
      q('.cc-text').textContent = !ch.enabled ? tp('Battery care is off') + (b.temp ? ' · ' + degText(b.temp, true) : '')
        : b.plugged ? tpv('Charges up to {n}%', { n: max }) + (b.level >= max ? tp(' · power off soon') : '') : tpv('Charges again at {n}%', { n: min });
    });
    return { update: load };
  },
};

// The next calendar event, big, with a countdown (or how much of the current one is left).
W.nextup = {
  needs: ['calendar', 'tick'],
  create(box, ctx) {
    const { o } = ctx;
    const hideWhenEmpty = emptyHider(ctx);
    const only = String(o.calendars || '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
    const when = h('div', 'nu-when'), title = h('div', 'nu-title'), meta = h('div', 'nu-meta'), bar = h('i'), track = h('div', 'track nu-track', bar);
    box.append(h('div', 'w-title', o.title || en('Next up')), when, title, meta, track);
    let key = '';
    const hm = (ms) => fmtHM(new Date(ms));
    return {
      update() {
        const cal = D.calendar, now = wallNow().getTime();
        const evs = wallEvents(cal).filter((e) => !e.allDay && e.end > now && (!only.length || only.includes(e.calendar.toLowerCase()))).sort((a, b) => a.start - b.start);
        const cur = evs.find((e) => e.start <= now), next = evs.find((e) => e.start > now);
        const ev = cur || next;
        hideWhenEmpty(!ev && !!(cal?.updated || evs.length));
        const k = JSON.stringify([ev?.start, ev?.title, Math.floor(now / 15000), !!cal]);
        if (k === key) return;
        key = k;
        box.classList.toggle('now', !!cur);
        track.hidden = !cur;
        const openable = !!ev && o.open === true && ev.canOpen === true;
        if (openable) {
          title.classList.add('link');
          title.onclick = () => { haptic(); openEvent(ev.id); };
        } else {
          // no event, or no opening here: the previous event's handler must not linger on the title
          title.onclick = null;
          title.classList.remove('link');
        }
        if (!ev) {
          when.textContent = ''; meta.textContent = '';
          title.textContent = !cal ? t('w.loading') : cal.updated || evs.length ? t('w.noEvents') : tp('Add a calendar in Settings › General');
          return;
        }
        const left = Math.round(((cur ? ev.end : ev.start) - now) / 60000);
        const dur = left < 60 ? t('time.min', { m: Math.max(1, left) }) : fmtDur((cur ? ev.end : ev.start) - now);
        const sameDay = new Date(ev.start).toDateString() === new Date(now).toDateString();
        when.textContent = cur ? t('w.nowLeft', { dur }) : sameDay || left < 12 * 60 ? t('time.inDur', { dur }) : new Date(ev.start).toLocaleDateString(LOCALE, { weekday: 'long' });
        title.textContent = ev.title;
        meta.textContent = [`${hm(ev.start)}–${hm(ev.end)}`, ev.location,
          cur && next ? tpv('then {title} at {time}', { title: next.title, time: hm(next.start) }) : ''].filter(Boolean).join(' · ');
        if (cur) bar.style.width = Math.min(100, ((now - ev.start) / (ev.end - ev.start)) * 100) + '%';
        box.style.setProperty('--nu', ev.color || 'rgb(var(--ambient))');
      },
    };
  },
};

// One GPU in detail: load, memory, temperatures, power, clocks and fan. NVIDIA comes from nvidia-smi; AMD and Intel
// from Windows' own GPU counters (temperature, VRAM, load), richer with LibreHardwareMonitor (hot spot, watts, fan, clocks).
const GPU_VENDOR = { nvidia: 'NVIDIA', amd: 'AMD', intel: 'Intel', apple: 'Apple', qualcomm: 'Qualcomm' };
const GPU_SOURCE = { 'nvidia-smi': 'nvidia-smi', lhm: 'LibreHardwareMonitor', windows: 'Windows', sysfs: 'sysfs', ioreg: 'ioreg' };

/** One bar of the CPU and GPU details: its name, its value as text and how full it is. */
const hwMeter = (title, txt, pct, c) => {
  const e = h('div', 'meter', h('div', 'm-row', h('span', null, title), h('span', null, txt)), h('div', 'track', h('i')));
  e.querySelector('i').style.width = Math.max(0, Math.min(100, pct || 0)) + '%';
  if (c) e.style.setProperty('--c', c);
  return e;
};
const hwHeat = (t, max) => (t >= max - 5 ? '#ef4444' : t >= max - 15 ? '#f59e0b' : '#f97316');

// The processor in detail (#1013). What the computer doesn't report is left out, never shown as 0: Windows gives the
// clock and the voltage only through LibreHardwareMonitor, macOS gives neither.
W.cpu = {
  needs: ['state'],
  create(box) {
    box.style.setProperty('--c', cssVar('--cpu'));
    const name = h('span', 's-name');
    const big = h('div', 'gd-big'), cores = h('div', 'cd-cores'), rows = h('div', 'meters gd-rows'), chips = h('div', 'chips gd-chips');
    box.append(h('div', 's-head', h('span', 's-label', 'CPU'), name), big, cores, rows, chips);
    cores.setAttribute('aria-hidden', 'true'); // a double tap opens the same readings as a table
    bindCpuDetails(box);
    return {
      theme() { box.style.setProperty('--c', cssVar('--cpu')); },
      update() {
        const pc = D.state?.pc;
        const loads = (pc?.cpuCores || []).filter((c) => c.load != null);
        cores.hidden = !loads.length;
        box.classList.toggle('cd-bars', loads.length > 0);
        if (!pc) {
          name.textContent = '';
          big.replaceChildren(h('div', 'empty', tp('Waiting…')));
          rows.replaceChildren();
          chips.replaceChildren();
          return;
        }
        name.textContent = cpuModel(pc.cpuName);
        name.title = pc.cpuName || '';
        const facts = [pc.cpuTemp != null ? degText(pc.cpuTemp) : null, pc.cpuPower != null ? `${Math.round(pc.cpuPower)} ${tp('W')}` : null].filter(Boolean);
        big.replaceChildren(h('b', null, pc.cpu != null ? String(Math.round(pc.cpu)) : '—'),
          h('small', 'gd-full', tp('% load')), h('small', 'gd-compact', '%'), h('span', 'cd-facts', facts.join(' · ')));
        cores.classList.toggle('dense', loads.length > 48); // a 64-thread workstation in a narrow card: no gaps
        while (cores.children.length > loads.length) cores.lastChild.remove();
        loads.forEach((core, i) => {
          const bar = cores.children[i] || cores.appendChild(h('i', null, h('b')));
          bar.firstChild.style.height = Math.max(3, Math.min(100, core.load)) + '%';
        });
        const list = [];
        if (pc.cpuCoreMaxLoad != null) list.push(hwMeter(tp('Highest core load'), `${Math.round(pc.cpuCoreMaxLoad)}%`, pc.cpuCoreMaxLoad));
        if (pc.cpuTemp != null) list.push(hwMeter(tp('Temperature'), degText(pc.cpuTemp), pc.cpuTemp, hwHeat(pc.cpuTemp, 100)));
        rows.replaceChildren(...list);
        // the fastest core: the others rest at a low clock whenever they have nothing to do
        const clock = Math.max(0, ...(pc.cpuCores || []).map((c) => c.clockMhz || 0));
        chips.replaceChildren(...[
          clock ? `${(clock / 1000).toFixed(2)} GHz` : null,
          pc.cpuCoreVoltage != null ? `${pc.cpuCoreVoltage.toFixed(3)} V` : null,
          pc.cpuCoresPower != null ? `${tp('CPU cores power')} ${pc.cpuCoresPower.toFixed(1)} ${tp('W')}` : null,
        ].filter(Boolean).map((x) => h('span', 'chip', x)));
      },
    };
  },
};

W.gpu = {
  needs: ['state'],
  create(box, { o }) {
    const idx = Math.max(0, Math.min(3, Number(o.adapter) || 0));
    box.style.setProperty('--c', cssVar('--gpu'));
    const label = h('span', 's-label', 'GPU'), name = h('span', 's-name');
    const big = h('div', 'gd-big'), rows = h('div', 'meters gd-rows'), chips = h('div', 'chips gd-chips');
    box.append(h('div', 's-head', label, name), big, rows, chips);
    const meter = hwMeter, heat = hwHeat;
    return {
      theme() { box.style.setProperty('--c', cssVar('--gpu')); },
      update() {
        const g = gpusOf(D.state)[idx];
        if (!g) {
          label.textContent = 'GPU';
          name.textContent = '';
          big.replaceChildren(h('div', 'empty', !D.state ? tp('Waiting…') : idx ? tp('No second GPU') : tp('No GPU data')));
          rows.replaceChildren();
          chips.replaceChildren();
          return;
        }
        label.textContent = (GPU_VENDOR[g.vendor] || 'GPU') + (g.integrated ? ' · iGPU' : '');
        name.textContent = shortGpu(g.name);
        name.title = g.name;

        const mem = gpuMem(g);
        const shared = !g.integrated && g.sharedTotal && g.sharedUsed != null;
        const temps = [g.temp != null ? degText(g.temp) : null, g.hotSpot != null ? tpv('hot spot {n}°', { n: pcDeg(g.hotSpot) }) : null,
          g.memTemp != null ? tpv('memory {n}°', { n: pcDeg(g.memTemp) }) : null].filter(Boolean);
        // A short card only shows the first meter. Keep watts next to the temperature when memory takes that slot.
        const watts = (mem || shared) && g.power != null ? `${Math.round(g.power)} ${tp('W')}` : null;
        const summary = [temps[0], watts].filter(Boolean);
        const readings = values => values.map(t => h('span', null, t));
        big.replaceChildren(h('b', null, g.util != null ? String(Math.round(g.util)) : '—'),
          h('small', 'gd-full', tp('% load')), h('small', 'gd-compact', '%'),
          h('span', 'gd-temp gd-full', readings(temps)),
          h('span', 'gd-temp gd-compact', g.temp != null ? summary.join(' · ') : readings(summary)));

        const list = [];
        if (mem) list.push(meter(tp(mem.label === 'VRAM' ? 'VRAM' : 'GPU memory'), `${r1(mem.used)} / ${Math.round(mem.total)} ${tp('GB')}`, (mem.used / mem.total) * 100));
        if (shared) list.push(meter(tp('Shared memory'), `${r1(g.sharedUsed)} ${tp('GB')}`, (g.sharedUsed / g.sharedTotal) * 100, '#64748b'));
        if (g.power != null) {
          list.push(meter(tp('Power'), g.powerLimit ? `${Math.round(g.power)} / ${Math.round(g.powerLimit)} ${tp("W")}` : `${Math.round(g.power)} ${tp("W")}`,
            g.powerLimit ? (g.power / g.powerLimit) * 100 : g.powerPct, '#facc15'));
        } else if (g.powerPct != null) list.push(meter(tp('Power'), tpv('{n}% of limit', { n: Math.round(g.powerPct) }), g.powerPct, '#facc15'));
        const hottest = Math.max(g.temp ?? -1, g.hotSpot ?? -1);
        if (hottest >= 0) {
          const max = g.tempMax || (g.hotSpot != null ? 110 : 100);
          list.push(meter(tp('Temperature'), `${pcDeg(hottest)} / ${degText(max)}`, (hottest / max) * 100, heat(hottest, max)));
        }
        rows.replaceChildren(...list);

        chips.replaceChildren(...[
          g.clock != null ? tpv('Core {n} MHz', { n: Math.round(g.clock) }) : null,
          g.memClock != null ? tpv('Memory {n} MHz', { n: Math.round(g.memClock) }) : null,
          g.fan != null ? tpv('Fan {n}%', { n: Math.round(g.fan) }) + (g.fanRpm != null ? ' · ' + tpv('{n} rpm', { n: Math.round(g.fanRpm) }) : '')
            : g.fanRpm != null ? tpv('Fan {n} rpm', { n: Math.round(g.fanRpm) }) : null,
          g.driver ? tpv('Driver {version}', { version: g.driver }) : null,
          g.source ? g.source.split('+').map((x) => GPU_SOURCE[x] || x).join(' + ') : null,
        ].filter(Boolean).map((t) => h('span', 'chip', t)));
      },
    };
  },
};
