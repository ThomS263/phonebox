// The computer's screen as live H.264 in fragmented MP4 (ScreenVideo.cs), played through Media Source Extensions: the
// phone's video hardware decodes it. WebCodecs would need https, and the app's panel is served over http.
import { bridge } from '../main.js';

// Not in the iOS app, although an iPad has MediaSource: its bridge hands over whole answers only, and this one never ends
export const canPlayVideo = () => window.__phoneboxIOS !== true && typeof MediaSource === 'function';
export const canPlayNative = () => !!(bridge && bridge.screenVideo && bridge.screenVideoStop);

// In the Android app the app itself decodes the stream onto a layer under the panel, inside box's spot: no player in
// between, so each frame shows as soon as it is decoded. The panel lets that spot through (html.pb-native-video).
// (FLV sends a frame at once, an MP4 fragment only with the next one.)
// restart(path) swaps the stream on the same layer, the last frame staying until the new one: no black between levels
export function nativeScreenVideo(path, box, { onLive, onEnd, onStats }) {
  let stopped = false, ended = false, live = false, run = 0;
  const rect = () => { const r = box.getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; };
  const place = () => { if (!stopped) bridge.screenVideoPlace?.(...rect()); };
  const watch = typeof ResizeObserver === 'function' ? new ResizeObserver(place) : null;
  const handler = (json) => {
    if (stopped) return;
    let e = null;
    try { e = JSON.parse(json); } catch (_) { return; }
    if (e.run !== run) return; // late news of the stream shown before this one
    if (e.state === 'live') {
      document.documentElement.classList.add('pb-native-video');
      live = true;
      onLive(e.width, e.height);
    } else if (e.state === 'stats') onStats?.(e);
    else if (e.state === 'end') finish();
  };
  const finish = () => {
    if (ended) return;
    ended = true; stopped = true;
    watch?.disconnect();
    removeEventListener('resize', place);
    if (window.onScreenVideo === handler) window.onScreenVideo = null;
    document.documentElement.classList.remove('pb-native-video');
    try { bridge.screenVideoStop(); } catch (_) {}
    onEnd(live);
  };
  window.onScreenVideo = handler;
  watch?.observe(box);
  addEventListener('resize', place);
  const play = (from) => {
    let n = 0;
    try { n = bridge.screenVideo(from + '&format=flv', ...rect()); } catch (_) {}
    if (n) run = n;
    return !!n;
  };
  if (!play(path)) setTimeout(finish);
  const restart = (next) => !stopped && play(next);
  return { stop: finish, restart, place };
}

// The stream's boxes walked as the bytes come, for each fragment's decode time ('tfdt') against its arrival: the
// smallest gap is the link at its best, and how far a fragment comes in beyond it is lag
function fragmentClock() {
  let skip = 0, head = [], keep = null, kept = 0, keepType = '', timescale = 0, best = Infinity, lagSum = 0, lagCount = 0;
  const find = (b, name) => {
    for (let i = 0; i + 4 <= b.length; i++)
      if (b[i] === name.charCodeAt(0) && b[i + 1] === name.charCodeAt(1) && b[i + 2] === name.charCodeAt(2) && b[i + 3] === name.charCodeAt(3)) return i;
    return -1;
  };
  const u32 = (b, i) => ((b[i] << 24) >>> 0) + (b[i + 1] << 16) + (b[i + 2] << 8) + b[i + 3];
  const box = (type, b) => {
    if (type === 'moov') {
      const m = find(b, 'mdhd');
      if (m >= 0 && m + 28 <= b.length) timescale = b[m + 4] === 1 ? u32(b, m + 24) : u32(b, m + 16);
    } else if (type === 'moof' && timescale) {
      const t = find(b, 'tfdt');
      if (t < 0 || t + 16 > b.length) return;
      const time = b[t + 4] === 1 ? u32(b, t + 8) * 2 ** 32 + u32(b, t + 12) : u32(b, t + 8);
      const gap = performance.now() - time * 1000 / timescale;
      if (gap < best) best = gap;
      lagSum += gap - best; lagCount++;
    }
  };
  return {
    feed(chunk) {
      let i = 0;
      while (i < chunk.length) {
        if (skip) { const n = Math.min(skip, chunk.length - i); skip -= n; i += n; continue; }
        if (keep) {
          const n = Math.min(keep.length - kept, chunk.length - i);
          keep.set(chunk.subarray(i, i + n), kept); kept += n; i += n;
          if (kept === keep.length) { box(keepType, keep); keep = null; }
          continue;
        }
        head.push(chunk[i++]);
        if (head.length < 8) continue;
        const size = u32(head, 0), type = String.fromCharCode(head[4], head[5], head[6], head[7]);
        head = [];
        if (size < 8) { skip = Infinity; continue; } // not a stream this walker knows: it stops measuring
        // only the small boxes are read: the header ('moov') and each fragment's ('moof'); the pictures are skipped
        if ((type === 'moov' || type === 'moof') && size < 1 << 20) { keep = new Uint8Array(size - 8); kept = 0; keepType = type; }
        else skip = size - 8;
      }
    },
    lag() { const v = lagCount ? Math.round(lagSum / lagCount) : null; lagSum = 0; lagCount = 0; return v; },
  };
}

const hex = (b) => b.toString(16).padStart(2, '0');

// the codec string MSE wants, from the avcC box of the stream's first bytes (profile, compatibility, level)
function codecOf(bytes) {
  for (let i = 0; i + 8 < bytes.length; i++) {
    if (bytes[i] === 0x61 && bytes[i + 1] === 0x76 && bytes[i + 2] === 0x63 && bytes[i + 3] === 0x43) {
      return `avc1.${hex(bytes[i + 5])}${hex(bytes[i + 6])}${hex(bytes[i + 7])}`;
    }
  }
  return null;
}

// onLive(width, height): the first frame shows; onEnd(wasLive): the stream is over, for whatever reason;
// onStats({ fps, skipped, kbps, decodeMs, lagMs }) every second
export function screenVideo(url, headers, video, { onLive, onEnd, onStats, maxQueueBytes: cap = 4 << 20 }) {
  const maxQueueBytes = Number.isFinite(cap) && cap > 0 ? cap : 4 << 20;
  const ctl = new AbortController();
  const source = new MediaSource();
  const src = URL.createObjectURL(source);
  let stopped = false, live = false, ended = false, buffer = null, trim = 0, queuedBytes = 0, wake = null;
  const queue = [];
  const release = () => { if (wake) { const fn = wake; wake = null; fn(); } };
  const enqueue = (chunk) => { queue.push(chunk); queuedBytes += chunk.length; };
  const stop = () => {
    if (stopped) return;
    stopped = true;
    queue.length = 0;
    queuedBytes = 0;
    release();
    ctl.abort();
    video.removeEventListener('loadeddata', shown);
    video.removeAttribute('src');
    video.load();
    URL.revokeObjectURL(src);
  };
  let received = 0, counted = null;
  const clock = fragmentClock();
  const meter = setInterval(() => {
    const q = video.getVideoPlaybackQuality?.();
    if (!q || !live) return;
    const now = { at: performance.now(), shown: q.totalVideoFrames - q.droppedVideoFrames, dropped: q.droppedVideoFrames, bytes: received };
    if (counted) {
      const s = (now.at - counted.at) / 1000;
      onStats?.({ fps: Math.round((now.shown - counted.shown) / s), skipped: now.dropped - counted.dropped,
        kbps: Math.round((now.bytes - counted.bytes) * 8 / 1000 / s), decodeMs: null, lagMs: clock.lag() });
    }
    counted = now;
  }, 1000);
  const finish = () => { clearInterval(meter); stop(); if (!ended) { ended = true; onEnd(live); } };
  const shown = () => { if (!live && !stopped && video.videoWidth) { live = true; onLive(video.videoWidth, video.videoHeight); } };
  video.addEventListener('loadeddata', shown);
  const pump = () => {
    if (stopped || !buffer || buffer.updating) return;
    const b = video.buffered;
    if (b.length) {
      const end = b.end(b.length - 1);
      // live, not a recording: a little behind plays faster to catch up, far behind jumps to the newest frame
      const behind = end - video.currentTime;
      if (behind > 0.5) video.currentTime = Math.max(b.start(b.length - 1), end - 0.05);
      else video.playbackRate = behind > 0.1 ? 1.15 : 1;
      if (video.currentTime - b.start(0) > 20 && Date.now() - trim > 5000) {
        trim = Date.now();
        buffer.remove(0, video.currentTime - 5);
        return;
      }
    }
    if (queue.length) {
      const next = queue.shift();
      queuedBytes -= next.length;
      if (queuedBytes < maxQueueBytes) release();
      try { buffer.appendBuffer(next); } catch (_) { finish(); }
    }
  };

  video.src = src;
  video.play().catch(() => {});
  source.addEventListener('sourceopen', async () => {
    try {
      const r = await fetch(url, { cache: 'no-store', headers, signal: ctl.signal });
      if (!r.ok || !r.body) throw new Error('HTTP ' + r.status);
      const reader = r.body.getReader();
      let head = new Uint8Array(0);
      for (;;) {
        // pause reading while the decoder falls behind so the in-memory queue never grows without bound
        while (!stopped && queuedBytes >= maxQueueBytes) {
          await new Promise((resume) => { wake = resume; });
        }
        if (stopped) break;
        const { done, value } = await reader.read();
        if (done || stopped) break;
        received += value.length;
        clock.feed(value);
        if (!buffer) {
          const joined = new Uint8Array(head.length + value.length);
          joined.set(head); joined.set(value, head.length);
          head = joined;
          const codec = codecOf(head);
          if (!codec) { if (head.length > 1 << 20) throw new Error('no codec'); continue; }
          const type = `video/mp4; codecs="${codec}"`;
          if (!MediaSource.isTypeSupported(type)) throw new Error('unsupported');
          buffer = source.addSourceBuffer(type);
          buffer.addEventListener('updateend', pump);
          buffer.addEventListener('error', finish);
          enqueue(head);
          head = null;
        } else enqueue(value);
        pump();
        if (video.paused && live) video.play().catch(() => {});
      }
    } catch (_) {
      // aborted, refused, or a format this phone can't play: the pictures take over
    } finally { finish(); }
  }, { once: true });
  return { stop: finish };
}
