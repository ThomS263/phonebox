import { API, BROWSER, D, PANEL_HEADERS, bridge, cfg, curPage, h, haptic, icon, loadConfig, pages, pushIsOn, t, toast, tp, tpv, transport } from '../main.js';
import { W } from '../registry.js';
import { trackpadLink } from './trackpad-link.js';
import { canPlayNative, canPlayVideo, nativeScreenVideo, screenVideo } from './screen-video.js';

// ---------------------------------------------------------------- camera
// The latest picture of an IP camera the computer pulls with ffmpeg (CameraFeeds.cs). Pictures come as blobs with the
// panel's headers, one request at a time, and each one's memory is released when the next is shown. The agent only
// pulls a camera while a widget keeps asking, so the widget asks only while it is really on screen: its page, its
// Smart Stack card, and no night screen. Two image layers: the next picture is decoded in the hidden one and only then
// swapped in, so the picture never goes blank between frames.
// With "Highlight while a pushed value is on" (#2480) a frame in the warning colour is drawn over the widget while that
// value is on, so anything that can push a value (a person detector, a door contact) can point at the camera.
// The camera can also be the computer's own screen (#1131): then a pulsing "Screen" sign is up while its picture is,
// because everything on that screen reaches this phone.
// With "Tap to enlarge" (#1628) a tap shows the camera over the whole page and a second tap (or Back, or Escape) puts it
// back. While one camera is enlarged the other Camera widgets stop asking for pictures, so the agent stops pulling them
// (the 4-camera limit and the computer's CPU stay as they were), and they start again when it is put back.
// With "Control this computer" on a camera of this computer's desktop, the enlarged picture is the computer's mouse and
// keyboard: a tap clicks the spot touched, a hold right-clicks, a drag drags, two fingers scroll, and the keyboard button
// types with the phone's own keyboard. Moves and clicks go the Trackpad widget's way, text and keys the Dictation
// widget's (both behind this widget's own switch on the computer). A computer with several displays shows one at a
// time, and a button goes through them.
const DEFAULT_FPS = 5; // CameraFeeds.DefaultFps
const STATES = {
  pick: 'w.camera.pick', starting: 'w.camera.starting', 'no-ffmpeg': 'w.camera.noFfmpeg', unreachable: 'w.camera.unreachable',
  login: 'w.camera.login', 'no-picture': 'w.camera.noPicture', busy: 'w.camera.busy', unknown: 'w.camera.save',
  'screen-off': 'w.camera.screenOff', 'screen-wifi': 'w.camera.screenWifi', 'screen-changed': 'w.camera.starting',
  'tab-waiting': 'w.camera.tabWaiting',
};
// states that only a change in the settings ends: asked again less often
const SETTLED = ['pick', 'unknown', 'screen-off', 'screen-wifi'];
let enlarged = null; // the Camera widget shown over the whole page, if any
// The app answers a paste through window.onClipboardPosted, by the number it was given
const pastes = new Map();
let lastPaste = 0;
const nativePaste = (path, text) => new Promise((done, fail) => {
  const id = ++lastPaste;
  const late = setTimeout(() => { pastes.delete(id); fail(new Error('timeout')); }, 15000);
  pastes.set(id, (answer) => { clearTimeout(late); pastes.delete(id); done(answer); });
  window.onClipboardPosted = (n, status, body) =>
    pastes.get(n)?.({ ok: status >= 200 && status < 300, status, json: async () => JSON.parse(body) });
  if (bridge.postClipboard(id, path, text) !== true) { clearTimeout(late); pastes.delete(id); fail(new Error('refused')); }
});
const resumes = new Set(); // each Camera widget's way to start asking again once no camera is enlarged

W.camera = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    box.classList.add('cam');
    const layers = [h('img', 'cam-img'), h('img', 'cam-img')];
    for (const img of layers) { img.alt = ''; img.style.objectFit = o.fit === 'contain' ? 'contain' : 'cover'; }
    const note = h('div', 'empty cam-note', t('w.camera.starting'));
    box.append(...layers);
    if (o.caption) box.append(h('div', 'cam-cap', String(o.caption)));
    const live = h('div', 'cam-live', [h('span', 'cam-dot'), h('span', null, t('w.camera.screenLive'))]);
    live.hidden = true;
    box.append(live, note);
    // the frame is its own layer over whatever shows (also an error text, as the value is not about the picture), so
    // nothing moves, and as a child of the box it goes into the enlarged view with the rest
    const alertKey = String(o.highlightKey || '').trim();
    const frame = alertKey ? h('div', 'cam-frame') : null;
    if (frame) {
      frame.hidden = true;
      frame.setAttribute('role', 'img');
      frame.setAttribute('aria-label', `${alertKey}: ${tp('On')}`); // the colour alone says nothing to a screen reader
      box.append(frame);
    }

    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    const desktop = () => !!source()?.desktop;
    // a browser's panel only looks: the agent keeps mouse, keys and clipboard from it (BrowserPanel.AllowedForBrowser)
    const control = () => o.control === true && desktop() && !BROWSER;
    // the display this widget shows, kept on this phone; with control one display is easier to work on than all of them
    const displayKey = `pb-cam-display:${page.id}/${w.id}`;
    let display = (() => { const v = localStorage.getItem(displayKey); return v === null ? (o.control === true ? 1 : 0) : Math.max(0, +v || 0); })();
    let displays = 0; // how many the computer has (0: not known yet)
    // the enlarged view's H.264 stream is up: no pictures are fetched meanwhile, and a display change restarts it
    let videoLive = false, onDisplay = null;
    let displayGen = 0; // bumped on a display switch: a picture asked for before it is not shown
    let alive = true, running = false, inflight = null, front = 0;
    const urls = [null, null]; // the picture in each layer
    const screens = [false, false]; // whether that picture is the computer's screen
    // this widget's camera in the public config: how often to ask (its own rate) and whether it is the screen
    const source = () => (Array.isArray(cfg.cameras) ? cfg.cameras : []).find((c) => c.id === o.camera);
    const every = () => 1000 / Math.max(1, Math.min(10, +source()?.fps || DEFAULT_FPS));
    // the screen's sign follows the picture on show: up while a picture of the screen is, gone with it. Each picture
    // carries what its source was when it was asked for, so a change of camera mid-download can't mislabel it
    const mark = () => {
      const on = videoLive || !!(screens[front] && urls[front]);
      live.hidden = !on;
      live.classList.toggle('on', on);
    };

    const self = {};
    // on its page and not under the night screen, whether or not the app is in the foreground
    const onPage = () => alive && box.isConnected && !document.body.classList.contains('night')
      && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    // document.hidden: the app went to the background (another app, screen off). Another camera enlarged: paused
    const visible = () => onPage() && !document.hidden && (!enlarged || enlarged === self);
    const say = (text) => { note.textContent = text || ''; note.hidden = !text; };
    const clear = () => {
      for (let i = 0; i < 2; i++) {
        layers[i].classList.remove('on');
        layers[i].removeAttribute('src');
        if (urls[i]) { URL.revokeObjectURL(urls[i]); urls[i] = null; }
        screens[i] = false;
      }
      mark();
    };
    // decoded before it is shown: swapping a src in place blanks the picture until the new one is ready
    const decoded = (img) => (img.decode ? img.decode() : new Promise((done, fail) => { img.onload = done; img.onerror = fail; }));

    const one = async () => {
      const ctl = new AbortController();
      inflight = ctl;
      const gen = displayGen;
      // aborting doesn't always settle a body that stalled half-way, so the read itself has a deadline that rejects
      let late;
      const deadline = new Promise((_, fail) => { late = setTimeout(() => { ctl.abort(); fail(new Error('timeout')); }, 8000); });
      deadline.catch(() => {});
      try {
        // nothing on screen (just shown again, or the last download failed): ask for the latest picture even if this widget
        // was sent it before, instead of an "unchanged" 204
        const fresh = urls[front] ? '' : '&fresh=true';
        // the agent sends the screen only to a widget that marks it, so a picture and its sign always match
        const screen = !!source()?.screen;
        const which = desktop() && display > 0 ? `&display=${display}` : '';
        const r = await Promise.race([fetch(`${API}/camera?${wq}${fresh}${screen ? '&screen=1' : ''}${which}`, { cache: 'no-store', headers: PANEL_HEADERS, signal: ctl.signal }), deadline]);
        if (gen !== displayGen) return 0;
        if (r.status === 204) return every(); // the agent has nothing newer than what is shown
        if (r.ok) {
          const url = URL.createObjectURL(await Promise.race([r.blob(), deadline]));
          if (gen !== displayGen) { URL.revokeObjectURL(url); return 0; }
          const back = 1 - front, next = layers[back];
          next.src = url;
          try { await Promise.race([decoded(next), deadline]); } catch (_) {
            URL.revokeObjectURL(url);
            if (gen !== displayGen) return 0;
            clear();
            say(t('w.camera.noPicture'));
            return every();
          }
          // out of sight while it loaded, or of the display shown before a switch: drop it
          if (!visible() || gen !== displayGen) { next.removeAttribute('src'); URL.revokeObjectURL(url); return 0; }
          if (urls[back]) URL.revokeObjectURL(urls[back]);
          urls[back] = url;
          screens[back] = screen;
          next.classList.add('on');
          layers[front].classList.remove('on');
          front = back;
          mark();
          say('');
          return every();
        }
        const body = await Promise.race([r.json().catch(() => ({})), deadline]);
        if (gen !== displayGen) return 0;
        // no fresh picture: never leave an old one up as if it were live
        clear();
        say(t(STATES[body.state] || 'w.camera.noPicture'));
        // this camera became the screen since the panel read the settings: read them again, then ask
        if (body.state === 'screen-changed') { await loadConfig().catch(() => {}); return 1500; }
        return SETTLED.includes(body.state) ? 5000 : 1500;
      } catch (_) {
        if (gen !== displayGen) return 0; // aborted by a display switch
        clear();
        say(t('w.offline'));
        return 3000;
      } finally { clearTimeout(late); if (inflight === ctl) inflight = null; }
    };

    const loop = async () => {
      if (running) return;
      running = true;
      try {
        while (visible()) {
          if (videoLive) { await new Promise((done) => setTimeout(done, 300)); continue; }
          const started = Date.now();
          const wait = await one();
          if (!visible()) break;
          // the time the request took counts toward the interval, so the rate holds on a slower link
          await new Promise((done) => setTimeout(done, Math.max(0, wait - (Date.now() - started))));
        }
      } finally {
        running = false;
        // out of sight: the agent stops the camera soon, so don't keep its last picture for when the widget comes back
        if (!visible()) { clear(); say(t('w.camera.starting')); }
      }
    };

    // Tap to enlarge: the picture, its caption and its signs move into a layer over the whole page and back, so the
    // widget keeps its place in the layout and the same two image layers go on showing the pictures
    let view = null, watch = null, steer = null;
    const shrink = () => {
      if (!view) return;
      clearInterval(watch);
      if (steer) { steer.stop(); steer = null; }
      while (view.firstChild) box.append(view.firstChild);
      view.remove();
      view = null;
      if (enlarged === self) enlarged = null;
      for (const resume of resumes) resume();
    };
    const enlarge = () => {
      if (view || enlarged || !onPage()) return;
      enlarged = self;
      view = h('div', 'cam cam-big');
      view.setAttribute('role', 'dialog');
      view.setAttribute('aria-modal', 'true');
      while (box.firstChild) view.append(box.firstChild);
      if (control()) steer = steering(view, shrink);
      else view.addEventListener('click', () => { haptic(); shrink(); });
      document.body.append(view);
      // another page, the night screen or a Smart Stack turning away puts it back; the page's updates don't reach a
      // widget whose page is gone, so this looks for itself
      watch = setInterval(() => { if (!onPage()) shrink(); }, 400);
    };

    const showDisplay = (n) => {
      display = n;
      displayGen++;
      inflight?.abort();
      try { localStorage.setItem(displayKey, String(n)); } catch (_) {}
      // the other display's last picture must not stay up as if it were this one
      clear();
      say(t('w.camera.starting'));
      if (visible()) loop();
      onDisplay?.();
    };
    const countDisplays = async () => {
      try {
        const r = await fetch(`${API}/camera/displays?${wq}`, { cache: 'no-store', headers: PANEL_HEADERS });
        if (r.ok) return ((await r.json()).displays || []).length;
      } catch (_) {}
      return 0;
    };

    // The enlarged picture as the computer's mouse and keyboard
    const steering = (view, close) => {
      const link = trackpadLink();
      view.classList.add('cam-ctl');
      // where this panel last put the pointer, drawn here at once: the picture comes back too late to steer by
      let aim = null, fit = () => {}, follow = () => {}, dropGesture = () => {};
      const aimDot = h('div', 'cam-aim');
      aimDot.hidden = true;

      // the screen as video when this phone can decode it; the pictures again if it stops, retried a few times
      // one element for every try: started inside the tap that enlarged the picture, it may play without another tap
      const movie = h('video', 'cam-img cam-video');
      movie.muted = true; movie.playsInline = true; movie.autoplay = true;
      layers[1].after(movie); // under the Screen sign and the notes, like the pictures
      // how the video is doing, next to the Screen sign: a tap leaves only the frame rate
      const meter = h('button', 'cam-meter');
      meter.type = 'button';
      meter.hidden = true;
      let meterShort = false;
      try { meterShort = localStorage.getItem('pb-cam-meter') === 'short'; } catch (_) {}
      const number = (n, digits = 0) => n.toLocaleString(undefined, { maximumFractionDigits: digits });
      let lastStats = null;
      const showStats = (st) => {
        lastStats = st;
        meter.hidden = !st;
        if (!st) return;
        const via = transport();
        const parts = [tpv('{fps} fps', { fps: st.fps })];
        if (!meterShort) {
          if (videoSize[1]) parts.push(`${videoSize[1]}p`);
          parts.push(tpv('{mbps} Mb/s', { mbps: number(st.kbps / 1000, 1) }));
          if (st.lagMs != null) parts.push(tpv('Delay {ms} ms', { ms: st.lagMs }));
          if (st.skipped) parts.push(`−${st.skipped}`);
          if (via === 'wifi') parts.push(t('status.wiFi')); else if (via === 'usb') parts.push(t('status.usb'));
        }
        meter.textContent = parts.join(' · ');
        meter.classList.toggle('slow', st.fps < 20 || st.lagMs > LAGGY_MS);
      };
      meter.addEventListener('pointerdown', (e) => e.stopPropagation());
      meter.addEventListener('click', (e) => {
        e.stopPropagation();
        meterShort = !meterShort;
        try { localStorage.setItem('pb-cam-meter', meterShort ? 'short' : 'full'); } catch (_) {}
        showStats(lastStats);
      });
      view.append(meter);
      let video = null, videoFails = 0, videoRetry = 0, restarting = false, switching = false, over = false, videoSize = [0, 0];
      let stale = false; // the video still shows the display picked before: nothing on it may be pointed at
      let nativeFails = 0, native = false; // the app's own decoder first; the WebView's player if it keeps failing
      // The link sets the picture: frames coming in later and later step down a level (ScreenVideo.Levels: smaller,
      // fewer bits), and a calm while tries the level above again, waiting twice as long after each try that failed
      const LEVELS = 4, LAGGY_MS = 250, LEVEL_KEY = 'pb-cam-level-' + (transport() || 'web');
      let level = 0, laggy = 0, calm = 0, settle = 2, upWait = 15, raisedAt = 0;
      try { level = Math.min(LEVELS - 1, Math.max(0, Math.trunc(+localStorage.getItem(LEVEL_KEY)) || 0)); } catch (_) {}
      const videoPath = () => `/camera/video?${wq}${source()?.screen ? '&screen=1' : ''}${display > 0 ? `&display=${display}` : ''}&quality=${level}`;
      const swap = () => {
        settle = 2;
        if (video?.restart?.('/api' + videoPath())) return;
        if (video) { switching = true; restarting = true; video.stop(); }
      };
      const setLevel = (n) => {
        level = n; laggy = 0; calm = 0;
        try { localStorage.setItem(LEVEL_KEY, String(n)); } catch (_) {}
        swap();
      };
      const adapt = (st) => {
        if (settle > 0) { settle--; return; } // a new stream's first seconds: still filling up
        if (st.lagMs == null) return;
        laggy = st.lagMs > LAGGY_MS ? laggy + 1 : 0;
        calm = st.lagMs < 80 ? calm + 1 : 0;
        if ((laggy >= 2 || st.lagMs > 1000) && level < LEVELS - 1) {
          if (Date.now() - raisedAt < 20000) upWait = Math.min(upWait * 2, 240);
          setLevel(level + 1);
        } else if (level > 0 && calm >= upWait) { raisedAt = Date.now(); setLevel(level - 1); }
      };
      const startVideo = () => {
        native = canPlayNative() && nativeFails < 2;
        if (over || document.hidden || (!native && !canPlayVideo()) || videoFails >= 3) return;
        settle = 2;
        const handlers = {
          onLive: (w, h) => {
            videoFails = 0; nativeFails = 0; videoSize = [w, h]; videoLive = true; stale = false; mark();
            movie.classList.add('on'); view.classList.add('cam-video-on'); say('');
          },
          onStats: (st) => { showStats(st); adapt(st); },
          onEnd: (wasLive) => {
            video = null;
            showStats(null);
            const quick = switching;
            switching = false;
            const showing = videoLive;
            videoLive = false; stale = false;
            mark();
            movie.classList.remove('on');
            view?.classList.remove('cam-video-on');
            if (!wasLive && !restarting) { if (native) nativeFails++; else videoFails++; }
            restarting = false;
            if (over || document.hidden) return; // picked up again when the panel is back in sight
            if (showing && visible() && !quick) loop();
            videoRetry = setTimeout(startVideo, quick ? 0 : wasLive ? 500 : 2000);
          },
        };
        video = native ? nativeScreenVideo('/api' + videoPath(), movie, handlers)
          : screenVideo(API + videoPath(), PANEL_HEADERS, movie, handlers);
      };
      onDisplay = () => {
        clearTimeout(videoRetry);
        videoFails = 0;
        dropGesture();
        stale = videoLive;
        if (video) swap(); else startVideo();
        aim = null;
        fit();
      };
      startVideo();
      // nobody sees the panel: no screen frames are fetched until it is back
      const onHidden = () => {
        if (over) return;
        clearTimeout(videoRetry);
        if (document.hidden) { if (video) { restarting = true; video.stop(); } }
        else if (!video) startVideo();
      };
      document.addEventListener('visibilitychange', onHidden);
      // where on the computer's display a finger is: x and y from 0 to 1 across the picture (contain leaves bars around it)
      const picture = () => {
        if (stale) return null;
        const img = videoLive ? movie : layers[front];
        const iw = videoLive ? videoSize[0] : img.naturalWidth, ih = videoLive ? videoSize[1] : img.naturalHeight;
        if ((!videoLive && !urls[front]) || !iw || !ih) return null;
        const r = img.getBoundingClientRect(), scale = Math.min(r.width / iw, r.height / ih);
        return { left: r.left + (r.width - iw * scale) / 2, top: r.top + (r.height - ih * scale) / 2, w: iw * scale, h: ih * scale };
      };
      const spot = (e) => {
        const p = picture();
        if (!p) return null;
        const x = (e.clientX - p.left) / p.w, y = (e.clientY - p.top) / p.h;
        return x < 0 || x > 1 || y < 0 || y > 1 ? null : { x, y };
      };
      const showAim = () => {
        const p = aim && !pad.hidden && picture();
        aimDot.hidden = !p;
        if (!p) return;
        const v = view.getBoundingClientRect();
        aimDot.style.transform = `translate(${p.left - v.left + aim.x * p.w}px, ${p.top - v.top + aim.y * p.h}px)`;
      };
      const moveTo = (p) => {
        aim = { x: p.x, y: p.y };
        showAim();
        link.send({ type: 'moveto', dx: p.x, dy: p.y, delta: display });
      };

      // keys and text go one after another, in the order they were typed
      let chain = Promise.resolve(), typing = 0;
      // one that failed: what follows it was worked out from text the computer may not have
      const lost = () => { typing++; reseed(); };
      const post = (query, explicit = false) => {
        const mine = typing;
        chain = chain.then(async () => {
          if (over || (!explicit && mine !== typing)) return;
          try {
            const r = await fetch(`${API}/dictate?${wq}&${query}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
            if (!r.ok) { if (!explicit) lost(); await failed(r); }
          } catch (_) { if (!explicit) lost(); toast(t('w.offline')); }
        });
      };
      const held = new Set(); // Ctrl, Alt, Shift, Win held for the next key
      const locked = new Set(); // Ctrl, Alt, Shift tapped twice: held for every key until tapped again or the row closes
      const modButtons = new Map();
      const paintMods = () => {
        for (const [m, b] of modButtons) {
          b.classList.toggle('on', held.has(m));
          b.classList.toggle('lock', locked.has(m));
          b.setAttribute('aria-pressed', held.has(m) ? 'true' : 'false');
        }
      };
      const release = () => { for (const m of [...held]) if (!locked.has(m)) held.delete(m); paintMods(); };
      const unlock = () => { locked.clear(); held.clear(); paintMods(); };
      const press = (key, explicit = false) => { if (held.size) jumped = true; post(`key=${encodeURIComponent(key)}${held.size ? '&mods=' + [...held].join(',') : ''}`, explicit); release(); };
      // split long input into whole-code-point chunks that fit both the agent's 1000-char cap and the URL query cap
      const MAX_TYPE_CHARS = 500, MAX_TYPE_QUERY = 2000;
      const typeChunks = (part) => {
        // strip control characters that Dictation.Raw() discards so no chunk reduces to empty text (HTTP 400)
        const clean = part.replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]/g, '');
        const out = [];
        let chunk = '', encodedLen = 0;
        for (const ch of clean) {
          const enc = encodeURIComponent(ch);
          if (chunk && (chunk.length + ch.length > MAX_TYPE_CHARS || encodedLen + enc.length > MAX_TYPE_QUERY)) {
            out.push(chunk);
            chunk = '';
            encodedLen = 0;
          }
          chunk += ch;
          encodedLen += enc.length;
        }
        if (chunk) out.push(chunk);
        return out;
      };
      const type = (text) => {
        for (const [i, part] of text.split('\n').entries()) {
          if (i > 0) press('enter');
          if (!part) continue;
          // a held modifier makes the next letter a shortcut (Ctrl and C), not text
          if (held.size && part.length === 1 && /[a-z0-9]/i.test(part)) press(part.toLowerCase());
          else {
            if (held.size) release();
            for (const chunk of typeChunks(part)) post('text=' + encodeURIComponent(chunk));
          }
        }
      };

      // The phone's keyboard types into a hidden field; what changed in it since the last look is sent, so the
      // keyboard's word suggestions and corrections reach the computer as the backspaces and text they amount to
      const SEED = '  ';
      const field = h('textarea', 'cam-type');
      field.setAttribute('autocapitalize', 'off');
      field.setAttribute('aria-label', tp('Keyboard'));
      let before = SEED, composing = false, jumped = false; // jumped: a shortcut, after which the cursor may be anywhere
      field.value = SEED;
      // forgets the text so far: a correction would erase whatever is before the cursor now
      const reseed = () => { field.value = SEED; before = SEED; jumped = false; };
      const typed = () => {
        const now = field.value;
        // compared by whole characters: an emoji is two UTF-16 units, and half of one cannot be sent
        const was = [...before], is = [...now];
        let same = 0;
        while (same < was.length && same < is.length && was[same] === is[same]) same++;
        const tail = is.slice(same).join(''), added = tail.toWellFormed?.() ?? tail;
        for (let i = same; i < was.length; i++) press('backspace');
        if (added) type(added);
        before = now;
        if (jumped || (!composing && (now.length < SEED.length || now.length > 40 || now.includes('\n')))) reseed();
      };
      field.addEventListener('input', typed);
      field.addEventListener('compositionstart', () => { composing = true; });
      field.addEventListener('compositionend', () => { composing = false; typed(); });

      // '' closed, 'type' the key row with the phone's keyboard, 'keys' the key rows alone (the keyboard would cover half
      // the picture, and a shortcut doesn't need it)
      let rowMode = '';
      const keyRow = h('div', 'cam-keys');
      keyRow.hidden = true;
      const keyButton = (label, act) => {
        const b = h('button', 'cam-key', label);
        b.type = 'button';
        // pressing a key mustn't take the focus from the field, or the phone's keyboard closes
        b.addEventListener('pointerdown', (e) => e.preventDefault());
        b.addEventListener('click', (e) => { e.stopPropagation(); haptic(); act(b); if (rowMode === 'type') field.focus(); });
        return b;
      };
      for (const [label, key] of [['Esc', 'esc'], ['Tab', 'tab']]) keyRow.append(keyButton(tp(label), () => { press(key, true); reseed(); }));
      for (const [label, mod] of [['Ctrl', 'ctrl'], ['Alt', 'alt'], ['Shift', 'shift'], ['Win', 'win']]) {
        const b = keyButton(tp(label), () => {
          // Win twice is the Win key on its own (the Start menu)
          if (mod === 'win' && held.has('win') && held.size === 1) { release(); post('key=win', true); reseed(); return; }
          // Ctrl, Alt and Shift: a tap for the next key, a second tap keeps it held (Shift and the arrows select), a third
          // lets go
          if (locked.has(mod)) { locked.delete(mod); held.delete(mod); } else if (held.has(mod) && mod !== 'win') locked.add(mod);
          else if (held.has(mod)) held.delete(mod);
          else held.add(mod);
          paintMods();
        });
        modButtons.set(mod, b);
        keyRow.append(b);
      }
      for (const [label, key] of [['←', 'left'], ['↑', 'up'], ['↓', 'down'], ['→', 'right'], ['Del', 'delete'], ['Enter', 'enter']])
        keyRow.append(keyButton(/^\w/.test(label) ? tp(label) : label, () => { press(key, true); reseed(); }));
      // With Keys, the computer's own shortcuts one tap away. A held Ctrl, Alt or Shift joins them (Shift and Alt+Tab
      // goes back). Win+D and the letters are the screen keyboard's (Dictation.ScreenKeys), not the Dictation widget's.
      const comboRow = h('div', 'cam-keys');
      comboRow.hidden = true;
      const pressWith = (key, extra) => { for (const m of extra) held.add(m); press(key, true); };
      for (const [label, key, extra] of [['\u232b', 'backspace', []], [`${tp('Alt')}+${tp('Tab')}`, 'tab', ['alt']],
        [`${tp('Win')}+${tp('Tab')}`, 'tab', ['win']], [`${tp('Win')}+D`, 'd', ['win']], [`${tp('Ctrl')}+C`, 'c', ['ctrl']],
        [`${tp('Ctrl')}+V`, 'v', ['ctrl']], [`${tp('Ctrl')}+Z`, 'z', ['ctrl']]])
        comboRow.append(keyButton(label, () => { pressWith(key, extra.filter((m) => !held.has(m))); reseed(); }));

      const barButton = (name, label, act) => {
        const b = h('button', 'cam-btn', icon(name), label ? h('span', null, label) : null);
        b.type = 'button';
        b.setAttribute('aria-label', label || t('panel.close'));
        b.addEventListener('pointerdown', (e) => e.preventDefault());
        b.addEventListener('click', (e) => { e.stopPropagation(); haptic(); act(b); });
        return b;
      };
      const displayLabel = () => (display === 0 ? tp('All displays') : tpv('Display {n} of {count}', { n: display, count: displays }));
      const displayButton = barButton('monitor', displayLabel(), () => {
        showDisplay(display >= displays ? (displays > 1 ? 0 : 1) : display + 1);
        displayButton.lastChild.textContent = displayLabel();
        displayButton.setAttribute('aria-label', displayLabel());
      });
      displayButton.hidden = true;
      countDisplays().then((n) => {
        if (over || !n) return;
        displays = n;
        // a display unplugged since it was picked: never leave taps aimed at one that is gone, however many are left
        if (display > n) showDisplay(1);
        if (n > 1) { displayButton.hidden = false; displayButton.lastChild.textContent = displayLabel(); displayButton.setAttribute('aria-label', displayLabel()); }
      });
      let right = false;
      const rightButton = barButton('mouse', tp('Right click'), (b) => { right = !right; b.classList.toggle('on', right); });
      const setRows = (mode) => {
        rowMode = mode;
        keyRow.hidden = !mode;
        comboRow.hidden = mode !== 'keys';
        keysButton.classList.toggle('on', mode === 'type');
        shortcutsButton.classList.toggle('on', mode === 'keys');
        view.classList.toggle('cam-keys-open', !!mode);
        view.classList.toggle('cam-combos-open', mode === 'keys');
        if (mode === 'type') field.focus(); else field.blur();
        if (!mode) unlock();
      };
      const keysButton = barButton('keyboard', tp('Keyboard'), () => setRows(rowMode === 'type' ? '' : 'type'));
      const shortcutsButton = barButton('app-window', tp('Keys'), () => setRows(rowMode === 'keys' ? '' : 'keys'));
      // The joystick moves the pointer drawn here, faster the further the stick leans, and the computer's follows it to
      // the pixel: steering by the picture overshoots, and pointer acceleration would make the speed unpredictable
      const PAD_KEY = 'pb-cam-pad', REACH = 56, DEAD = 0.12, TOP_SPEED = 0.35; // views wide per second at full tilt
      const knob = h('div', 'cam-knob');
      const stick = h('div', 'cam-stick', knob);
      let lean = null, leanId = null, last = 0, spin = 0, pressing = false;
      const clamp = (n) => Math.min(1, Math.max(0, n));
      const roll = (now) => {
        spin = 0;
        if (!lean) return;
        const dt = Math.min(0.05, last ? (now - last) / 1000 : 0);
        last = now;
        const d = Math.min(1, Math.hypot(lean.x, lean.y)), p = picture();
        if (d > DEAD && p && dt) {
          // cubed: small tilts for precision, the full one to cross the view; zoomed in, as fast across the view, so
          // slower across the computer's screen
          const step = TOP_SPEED * spotRect().w * ((d - DEAD) / (1 - DEAD)) ** 3 * dt;
          const from = aim || { x: 0.5, y: 0.5 };
          moveTo({ x: clamp(from.x + (lean.x / d) * step / p.w), y: clamp(from.y + (lean.y / d) * step / p.h) });
          follow();
        }
        spin = requestAnimationFrame(roll);
      };
      const tilt = (e) => {
        const r = stick.getBoundingClientRect();
        // the pad can be drawn smaller in a short view (fitBar): the finger's reach shrinks with it
        const reach = REACH * (r.width / (stick.offsetWidth || r.width));
        let x = (e.clientX - r.left - r.width / 2) / reach, y = (e.clientY - r.top - r.height / 2) / reach;
        const d = Math.hypot(x, y);
        if (d > 1) { x /= d; y /= d; }
        lean = { x, y };
        knob.style.transform = `translate(${x * REACH}px, ${y * REACH}px)`;
      };
      const upright = () => {
        lean = null; leanId = null; last = 0;
        knob.style.transform = '';
        if (spin) { cancelAnimationFrame(spin); spin = 0; }
      };
      const letGo = (e) => { if (e.pointerId === leanId) upright(); };
      stick.addEventListener('pointerdown', (e) => {
        if (leanId !== null || !picture()) return;
        leanId = e.pointerId;
        try { stick.setPointerCapture(e.pointerId); } catch (_) {}
        tilt(e);
        if (!aim) moveTo({ x: 0.5, y: 0.5 });
        if (!spin) spin = requestAnimationFrame(roll);
      });
      stick.addEventListener('pointermove', (e) => { if (e.pointerId === leanId) tilt(e); });
      stick.addEventListener('pointerup', letGo);
      stick.addEventListener('pointercancel', letGo);
      // a mouse with the pressed button filled in
      const mouseButton = (side) => {
        const t = document.createElement('template');
        const half = side === 'left' ? 'M12 3a6 6 0 0 0 -6 6v1h6z' : 'M12 3a6 6 0 0 1 6 6v1h-6z';
        t.innerHTML = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round" aria-hidden="true"><path d="${half}" fill="currentColor"/><path d="M12 3a6 6 0 0 1 6 6v6a6 6 0 0 1 -12 0v-6a6 6 0 0 1 6 -6z|M12 3v7|M6 10h12"/></svg>`.replace(/\|/g, '"/><path d="');
        return t.content.firstElementChild;
      };
      const padClear = [];
      const padButton = (side, label, down, up) => {
        const b = h('button', 'cam-pad-btn', mouseButton(side));
        b.type = 'button';
        b.setAttribute('aria-label', label);
        let owner = null;
        padClear.push(() => { owner = null; b.classList.remove('on'); });
        b.addEventListener('pointerdown', (e) => {
          e.preventDefault();
          if (owner !== null || !picture()) return;
          owner = e.pointerId;
          try { b.setPointerCapture(e.pointerId); } catch (_) {}
          b.classList.add('on'); haptic(); reseed(); down();
        });
        const end = (e) => { if (e.pointerId !== owner) return; owner = null; b.classList.remove('on'); up?.(); };
        b.addEventListener('pointerup', end);
        b.addEventListener('pointercancel', end);
        return b;
      };
      // held, the left button drags with the stick
      const leftPad = padButton('left', tp('Click'), () => { pressing = true; link.send({ type: 'mousedown' }); },
        () => { pressing = false; link.send({ type: 'mouseup' }); });
      const rightPad = padButton('right', tp('Right click'), () => link.send({ type: 'rightClick' }));
      const pad = h('div', 'cam-pad', h('div', 'cam-pad-keys', leftPad, rightPad), stick);
      let padOpen = false;
      try { padOpen = localStorage.getItem(PAD_KEY) === '1'; } catch (_) {}
      pad.hidden = !padOpen;
      const padToggle = barButton('gamepad-2', tp('Joystick'), (b) => {
        pad.hidden = !pad.hidden;
        b.classList.toggle('on', !pad.hidden);
        showAim();
        try { localStorage.setItem(PAD_KEY, pad.hidden ? '0' : '1'); } catch (_) {}
      });
      padToggle.classList.toggle('on', padOpen);
      // The clipboard both ways: this phone's text pasted where the computer's cursor is, or the computer's copied here
      const phoneClipboard = {
        async read() {
          if (bridge?.clipboardText) return bridge.clipboardText();
          return navigator.clipboard?.readText ? navigator.clipboard.readText() : null;
        },
        async write(text) {
          if (bridge?.setClipboardText) return bridge.setClipboardText(text);
          if (!navigator.clipboard?.writeText) return false;
          await navigator.clipboard.writeText(text);
          return true;
        },
      };
      const failed = async (r) => { let error = 'HTTP ' + r.status; try { error = (await r.json()).error || error; } catch (_) {} toast(error); };
      // the app's WebView doesn't hand a request's body to the app, so there the text goes through the bridge
      const sendText = (text) => bridge?.postClipboard ? nativePaste(`/api/dictate/clipboard?${wq}`, text)
        : fetch(`${API}/dictate/clipboard?${wq}`, { method: 'POST', cache: 'no-store',
          headers: { ...PANEL_HEADERS, 'Content-Type': 'application/json' }, body: JSON.stringify({ text }) });
      const pasteHere = () => {
        reseed();
        chain = chain.then(async () => {
          if (over) return;
          let text = null;
          try { text = await phoneClipboard.read(); } catch (_) {}
          if (over) return;
          if (text == null) { toast(tp("This phone doesn't let the panel read its clipboard")); return; }
          if (!text) { toast(tp('The clipboard is empty')); return; }
          if (text.length > 100000) { toast(tp('The text is too long to paste')); return; }
          try {
            const r = await sendText(text);
            if (r.ok) toast(tp('Pasted on the computer')); else await failed(r);
          } catch (_) { toast(t('w.offline')); }
        });
      };
      const copyHere = async () => {
        try {
          const r = await fetch(`${API}/dictate/clipboard?${wq}`, { cache: 'no-store', headers: PANEL_HEADERS });
          if (!r.ok) { await failed(r); return; }
          const { text } = await r.json();
          if (over) return;
          if (!text) { toast(tp("The computer's clipboard has no text")); return; }
          let ok = false;
          try { ok = await phoneClipboard.write(text); } catch (_) {}
          toast(ok ? tp('Copied to this phone') : tp("This phone doesn't let the panel write its clipboard"));
        } catch (_) { toast(t('w.offline')); }
      };
      const rowButton = (name, label, act) => {
        const b = h('button', 'cam-key', icon(name), h('span', null, label));
        b.type = 'button';
        b.addEventListener('pointerdown', (e) => e.preventDefault());
        b.addEventListener('click', (e) => { e.stopPropagation(); haptic(); act(); });
        return b;
      };
      const clipRow = h('div', 'cam-keys', rowButton('arrow-up', tp('Paste on the computer'), pasteHere),
        rowButton('arrow-left', tp('Copy from the computer'), copyHere));
      clipRow.hidden = true;
      const clipButton = barButton('clipboard', tp('Clipboard'), (b) => {
        const open = clipRow.hidden;
        if (open && rowMode) setRows('');
        clipRow.hidden = !open;
        b.classList.toggle('on', open);
        view.classList.toggle('cam-clip-open', open);
      });
      for (const b of [keysButton, shortcutsButton]) b.addEventListener('click', () => {
        if (!rowMode || clipRow.hidden) return;
        clipRow.hidden = true; clipButton.classList.remove('on'); view.classList.remove('cam-clip-open');
      });
      const fitButton = barButton('zoom-out', tp('Fit'), () => fit());
      fitButton.hidden = true;
      const closeButton = barButton('x', '', () => close());
      closeButton.classList.add('cam-close');
      const bar = h('div', 'cam-bar', displayButton, padToggle, rightButton, keysButton, shortcutsButton, clipButton, fitButton, closeButton);
      const tools = h('div', 'cam-tools', comboRow, keyRow, clipRow, bar);
      view.append(aimDot, field, pad, tools);
      addEventListener('resize', showAim);
      // a bar wider than the view shows its icons only (each keeps its label for screen readers), as on a phone held
      // upright: a label squeezed onto two lines, or a bar running off the view, is harder to use than none. Then the
      // rows' real height (they wrap on a narrow phone) keeps Keys' rows clear of the picture and the joystick.
      // Buttons and rows come and go (Fit, a second display, Keys), and the view is measured once it is on the page.
      const fitBar = () => {
        view.classList.remove('cam-bar-icons');
        const cs = getComputedStyle(tools);
        const room = tools.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight);
        if (bar.offsetWidth > room + 0.5 || bar.scrollWidth > bar.clientWidth + 0.5
          || [...bar.querySelectorAll('.cam-btn > span')].some((s) => s.offsetHeight > 26))
          view.classList.add('cam-bar-icons');
        view.style.setProperty('--cam-tools', tools.offsetHeight + 'px');
        // the joystick sits 20px above the rows; in a short view (landscape with Keys) it is drawn smaller, never above
        // the top of the view or over the rows
        const above = view.clientHeight - tools.offsetHeight - 20 - 8;
        view.style.setProperty('--cam-pad-scale', pad.hidden || !pad.offsetHeight ? '1'
          : String(Math.max(0.5, Math.min(1, above / pad.offsetHeight))));
      };
      const barWatch = new MutationObserver(fitBar);
      barWatch.observe(tools, { subtree: true, attributes: true, attributeFilter: ['hidden'] });
      barWatch.observe(pad, { attributes: true, attributeFilter: ['hidden'] });
      addEventListener('resize', fitBar);
      requestAnimationFrame(fitBar);

      // Zoom: the picture scaled around the fingers that spread it, moved with them, and kept over its own spot
      const ZOOM_MAX = 5;
      const zoom = { s: 1, x: 0, y: 0 };
      // the spot unzoomed, from where the zoomed picture is now (scaled from its top left corner)
      const spotRect = () => {
        const r = movie.getBoundingClientRect();
        return { left: r.left - zoom.x, top: r.top - zoom.y, w: r.width / zoom.s, h: r.height / zoom.s };
      };
      const applyZoom = (b = spotRect()) => {
        zoom.x = Math.min(0, Math.max(b.w - b.w * zoom.s, zoom.x));
        zoom.y = Math.min(0, Math.max(b.h - b.h * zoom.s, zoom.y));
        const transform = zoom.s === 1 ? '' : `translate(${zoom.x}px, ${zoom.y}px) scale(${zoom.s})`;
        for (const el of [layers[0], layers[1], movie]) { el.style.transformOrigin = '0 0'; el.style.transform = transform; }
        fitButton.hidden = zoom.s === 1;
        video?.place?.();
        showAim();
      };
      const zoomAt = (k, to, from) => {
        const b = spotRect();
        const s = Math.min(ZOOM_MAX, Math.max(1, zoom.s * k));
        const u = (from.x - b.left - zoom.x) / zoom.s, v = (from.y - b.top - zoom.y) / zoom.s;
        zoom.s = s < 1.04 ? 1 : s;
        zoom.x = zoom.s === 1 ? 0 : to.x - b.left - s * u;
        zoom.y = zoom.s === 1 ? 0 : to.y - b.top - s * v;
        applyZoom(b); // measured before the scale changed
      };
      fit = () => { zoom.s = 1; zoom.x = 0; zoom.y = 0; applyZoom(); };
      // the joystick's pointer leaving the zoomed part: the picture slides to keep it in sight
      follow = () => {
        const p = zoom.s > 1 && aim && picture();
        if (!p) return;
        const b = spotRect(), M = 48;
        const ax = p.left + aim.x * p.w, ay = p.top + aim.y * p.h;
        const dx = ax < b.left + M ? b.left + M - ax : ax > b.left + b.w - M ? b.left + b.w - M - ax : 0;
        const dy = ay < b.top + M ? b.top + M - ay : ay > b.top + b.h - M ? b.top + b.h - M - ay : 0;
        if (dx || dy) { zoom.x += dx; zoom.y += dy; applyZoom(); }
      };

      // Scrolling: the wheel sent once a frame, in fractions of a notch, and still turning for a moment after a flick
      const wheel = { x: 0, y: 0 }, flicks = [];
      let wheelFrame = 0, flingFrame = 0;
      const sendWheel = () => {
        wheelFrame = 0;
        const y = Math.trunc(wheel.y), x = Math.trunc(wheel.x);
        if (y) link.send({ type: 'scroll', delta: y });
        if (x) link.send({ type: 'hscroll', delta: x });
        wheel.y -= y; wheel.x -= x;
      };
      const addWheel = (x, y) => { wheel.x += x; wheel.y += y; if (!wheelFrame) wheelFrame = requestAnimationFrame(sendWheel); };
      const stopFling = () => { if (flingFrame) cancelAnimationFrame(flingFrame); flingFrame = 0; };
      const fling = (axis) => {
        const now = performance.now();
        const recent = flicks.filter((f) => now - f.at < 100);
        flicks.length = 0;
        if (recent.length < 2) return;
        let v = recent.reduce((sum, f) => sum + f.d, 0) / Math.max(16, now - recent[0].at); // notch units a millisecond
        if (Math.abs(v) < 0.3) return;
        let last = now;
        const turn = (at) => {
          const dt = at - last;
          last = at;
          v *= Math.exp(-dt / 325);
          if (Math.abs(v) < 0.05) { flingFrame = 0; return; }
          if (axis === 'x') addWheel(v * dt, 0); else addWheel(0, v * dt);
          flingFrame = requestAnimationFrame(turn);
        };
        flingFrame = requestAnimationFrame(turn);
      };

      // Fingers on the picture
      const fingers = new Map(); // pointerId -> { x, y } where it is now
      let start = null, moved = false, dragging = false, pair = false, cancelled = false, travel = 0, holdTimer = 0, pending = null, frame = 0;
      let gesture = null, axis = 'y', startDist = 0, shift = { x: 0, y: 0 };
      const SLOP = 10, HOLD_MS = 550;
      const flush = () => { frame = 0; if (pending) { moveTo(pending); pending = null; } };
      const queue = (p) => { pending = p; if (!frame) frame = requestAnimationFrame(flush); };
      const click = (p, rightClick) => { reseed(); moveTo(p); link.send({ type: rightClick ? 'rightClick' : 'click' }); };
      const stopHold = () => { clearTimeout(holdTimer); holdTimer = 0; };
      // another display: fingers still down were on the one before, so nothing they started goes on here
      dropGesture = () => {
        stopHold(); stopFling(); upright();
        start = null; pending = null; cancelled = true; gesture = 'done';
        flicks.length = 0; wheel.x = 0; wheel.y = 0;
        if (frame) { cancelAnimationFrame(frame); frame = 0; }
        if (wheelFrame) { cancelAnimationFrame(wheelFrame); wheelFrame = 0; }
        if (dragging || pressing) link.send({ type: 'mouseup' });
        dragging = false; pressing = false;
        for (const clear of padClear) clear();
      };
      // the field keeps the phone's keyboard up while the picture is used; a touch elsewhere would close it
      view.addEventListener('touchstart', (e) => { if (!e.target.closest('.cam-tools, .cam-pad, .cam-meter')) e.preventDefault(); }, { passive: false });
      view.addEventListener('pointerdown', (e) => {
        if (e.target.closest('.cam-tools, .cam-pad, .cam-meter')) return;
        stopFling();
        fingers.set(e.pointerId, { x: e.clientX, y: e.clientY });
        try { view.setPointerCapture(e.pointerId); } catch (_) {}
        if (fingers.size === 1) {
          start = { x: e.clientX, y: e.clientY, at: spot(e) };
          moved = false; dragging = false; pair = false; cancelled = false;
          stopHold();
          // held still: a right click there
          holdTimer = setTimeout(() => {
            holdTimer = 0;
            if (start?.at && !moved && fingers.size === 1) { haptic(); click(start.at, true); start = null; }
          }, HOLD_MS);
        } else if (fingers.size === 2) {
          pair = true; travel = 0; stopHold();
          const [a, b] = [...fingers.values()];
          startDist = Math.hypot(a.x - b.x, a.y - b.y);
          gesture = cancelled ? 'done' : null; shift = { x: 0, y: 0 }; flicks.length = 0;
          if (dragging) { link.send({ type: 'mouseup' }); dragging = false; }
        }
      });
      view.addEventListener('pointermove', (e) => {
        const f = fingers.get(e.pointerId);
        if (!f) return;
        const dx = e.clientX - f.x, dy = e.clientY - f.y;
        const was = { x: f.x, y: f.y };
        f.x = e.clientX; f.y = e.clientY;
        if (pair) {
          if (fingers.size !== 2) return;
          const other = [...fingers.entries()].find(([id]) => id !== e.pointerId)[1];
          const d0 = Math.hypot(was.x - other.x, was.y - other.y), d1 = Math.hypot(f.x - other.x, f.y - other.y);
          const m0 = { x: (was.x + other.x) / 2, y: (was.y + other.y) / 2 }, m1 = { x: (f.x + other.x) / 2, y: (f.y + other.y) / 2 };
          travel += Math.hypot(dx, dy);
          if (travel > SLOP) moved = true;
          // spreading or pinching zooms; both fingers going the same way scroll, along the way they started
          if (!gesture) {
            const spread = Math.abs(d1 - startDist);
            shift.x += m1.x - m0.x; shift.y += m1.y - m0.y;
            const along = Math.hypot(shift.x, shift.y);
            if (spread > 24 && spread > along) gesture = 'zoom';
            else if (along > 16) { gesture = 'scroll'; axis = Math.abs(shift.y) >= Math.abs(shift.x) ? 'y' : 'x'; }
          }
          if (gesture === 'zoom' && d0 > 0) zoomAt(d1 / d0, m1, m0);
          else if (gesture === 'scroll') {
            // a notch (120) for every 30 pixels, the page following the fingers
            const d = axis === 'y' ? (m1.y - m0.y) * 4 : -(m1.x - m0.x) * 4;
            flicks.push({ at: performance.now(), d });
            if (flicks.length > 20) flicks.shift();
            if (axis === 'y') addWheel(0, d); else addWheel(d, 0);
          }
          return;
        }
        if (!start) return;
        if (!moved && Math.hypot(e.clientX - start.x, e.clientY - start.y) < SLOP) return;
        moved = true; stopHold();
        const p = spot(e);
        if (!dragging && start.at) { reseed(); moveTo(start.at); link.send({ type: 'mousedown' }); dragging = true; }
        if (dragging && p) queue(p);
      });
      const lift = (e) => {
        if (!fingers.delete(e.pointerId)) return;
        if (e.type === 'pointercancel') cancelled = true;
        if (pair && fingers.size === 2 && !gesture) {
          // a third finger replaced one of the original pair: rebase distance so parallel motion stays a scroll
          const [a, b] = [...fingers.values()];
          startDist = Math.hypot(a.x - b.x, a.y - b.y);
          shift = { x: 0, y: 0 };
          flicks.length = 0;
        }
        if (pair && gesture === 'scroll' && fingers.size === 1) { gesture = 'done'; if (!cancelled) fling(axis); }
        if (fingers.size > 0) return;
        stopHold();
        if (dragging) {
          if (frame) { cancelAnimationFrame(frame); frame = 0; }
          const p = spot(e) || pending;
          pending = null;
          if (p) moveTo(p);
          link.send({ type: 'mouseup' });
          dragging = false;
        } else if (pair && !moved && !cancelled && start?.at) click(start.at, true);
        else if (!pair && start?.at && !moved && !cancelled) { click(start.at, right); if (right) { right = false; rightButton.classList.remove('on'); } }
        start = null; pair = false;
      };
      view.addEventListener('pointerup', lift);
      view.addEventListener('pointercancel', lift);

      return {
        stop() {
          over = true;
          onDisplay = null;
          document.removeEventListener('visibilitychange', onHidden);
          clearTimeout(videoRetry);
          video?.stop();
          videoLive = false;
          mark();
          movie.remove();
          meter.remove();
          aimDot.remove();
          removeEventListener('resize', showAim);
          removeEventListener('resize', fitBar);
          barWatch.disconnect();
          stopHold();
          stopFling();
          if (frame) cancelAnimationFrame(frame);
          if (wheelFrame) cancelAnimationFrame(wheelFrame);
          if (spin) cancelAnimationFrame(spin);
          for (const el of [layers[0], layers[1]]) el.style.transform = '';
          if (dragging || pressing) link.send({ type: 'mouseup' });
          link.close();
          field.blur();
          tools.remove();
          pad.remove();
          field.remove();
          view.classList.remove('cam-ctl', 'cam-keys-open', 'cam-combos-open', 'cam-clip-open', 'cam-video-on', 'cam-bar-icons');
        },
      };
    };
    if (control()) {
      box.classList.add('cam-tap');
      box.append(h('div', 'cam-hint', icon('mouse'), h('span', null, tp('Tap to control'))));
      box.addEventListener('click', () => { haptic(); enlarge(); });
    } else if (o.enlarge === true) {
      box.classList.add('cam-tap');
      box.addEventListener('click', () => { haptic(); enlarge(); });
    }
    const resume = () => { if (visible()) loop(); };
    resumes.add(resume);

    return {
      needs: frame ? ['tick', 'push'] : undefined, // without a key the widget does not hear of pushed values at all
      update(kind) {
        // own keys only: "__proto__" or "constructor" must not find something on every object
        if (kind === 'push') frame.hidden = !pushIsOn(Object.prototype.hasOwnProperty.call(D.push, alertKey) ? D.push[alertKey] : null);
        else if (visible()) loop();
      },
      destroy() {
        alive = false;
        resumes.delete(resume);
        if (inflight) inflight.abort();
        shrink();
        clear();
      },
    };
  },
};
