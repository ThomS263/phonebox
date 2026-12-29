import { $, D, DEFAULT_CFG, LOCALE, cfg, fmtDur, fmtHM, h, en, t, tick, tp, tpv, safeFetch, radarLocation, pages, curPage, icon, setText } from '../main.js';
import { W } from '../registry.js';
import { cached, every, fresh } from './helpers.js';

// ---------------------------------------------------------------- sky & air
export function moonPhase(date) {
  const syn = 29.530588853;
  const age = ((((date - Date.UTC(2000, 0, 6, 18, 14)) / 864e5) % syn) + syn) % syn;
  const names = ['New moon', 'Waxing crescent', 'First quarter', 'Waxing gibbous', 'Full moon', 'Waning gibbous', 'Last quarter', 'Waning crescent'];
  const i = Math.floor(((age + syn / 16) % syn) / (syn / 8));
  return { name: names[i], age, illum: (1 - Math.cos((2 * Math.PI * age) / syn)) / 2 };
}

// The lit part of the moon in a 100 × 100 box (outer edge on the lit side, back along the terminator, an ellipse).
export function moonLitPath({ age, illum }, r = 44) {
  const syn = 29.530588853;
  const rx = Math.abs(Math.cos((2 * Math.PI * age) / syn)) * r, waxing = age < syn / 2, gibbous = illum > 0.5;
  return waxing ? `M50 ${50 - r} A${r} ${r} 0 0 1 50 ${50 + r} A${rx.toFixed(2)} ${r} 0 0 ${gibbous ? 1 : 0} 50 ${50 - r}Z`
    : `M50 ${50 - r} A${r} ${r} 0 0 0 50 ${50 + r} A${rx.toFixed(2)} ${r} 0 0 ${gibbous ? 0 : 1} 50 ${50 - r}Z`;
}
// A small inline moon icon drawn to the phase, in the same line style as the other icons.
function moonIcon(m) {
  const t = document.createElement('template');
  t.innerHTML = `<svg class="ico m" viewBox="0 0 100 100" aria-hidden="true"><circle cx="50" cy="50" r="44" fill="none" stroke="currentColor" stroke-width="8"/><path d="${moonLitPath(m, 44)}" fill="currentColor"/></svg>`;
  return t.content.firstElementChild;
}

W.sun = {
  needs: ['weather', 'tick'],
  create(box) {
    box.innerHTML = '<div class="w-title"><span class="w-sub"></span></div>' +
      '<svg class="sun-arc" viewBox="0 0 200 80" preserveAspectRatio="xMidYMax meet"><path class="sa-bg" d="M10 75 A90 70 0 0 1 190 75"/><path class="sa-fg" d="M10 75 A90 70 0 0 1 190 75"/><line class="sa-h" x1="2" y1="75" x2="198" y2="75"/><circle class="sa-sun" r="7" cx="10" cy="75"/></svg>' +
      '<div class="sun-row"><span class="sr"></span><span class="sl"></span><span class="ss"></span></div><div class="moon"></div>';
    const q = (s) => box.querySelector(s);
    q('.w-title').prepend(tp('Sun & moon'));
    const fg = q('.sa-fg'), sun = q('.sa-sun');
    const len = fg.getTotalLength();
    fg.style.strokeDasharray = len;
    let shown = '';
    return {
      update() {
        const d = D.weather?.daily;
        const rise = new Date(d?.sunrise?.[0] ?? NaN), set = new Date(d?.sunset?.[0] ?? NaN);
        if (!(set > rise)) {
          if (shown) {
            shown = '';
            fg.style.strokeDashoffset = len;
            box.classList.remove('night');
            for (const selector of ['.sr', '.ss', '.w-sub', '.moon']) q(selector).textContent = '';
          }
          sun.style.display = 'none';
          q('.sl').textContent = D.weather === null ? t('w.loading') : t('w.weatherUnavailable');
          return;
        }
        const now = new Date();
        const key = [Math.floor(now.getTime() / 60_000), rise.getTime(), set.getTime(),
          d.daylight_duration?.[0], d.uv_index_max?.[0]].join(':');
        if (key === shown) return;
        shown = key;
        sun.style.display = '';
        const f = Math.max(0, Math.min(1, (now - rise) / (set - rise)));
        fg.style.strokeDashoffset = len * (1 - f);
        const pt = fg.getPointAtLength(len * f);
        sun.setAttribute('cx', pt.x.toFixed(1)); sun.setAttribute('cy', pt.y.toFixed(1));
        box.classList.toggle('night', now < rise || now > set);
        const hm = fmtHM;
        q('.sr').textContent = '↑ ' + hm(rise);
        q('.ss').textContent = hm(set) + ' ↓';
        q('.sl').textContent = now < rise ? t('w.risesIn', { dur: fmtDur(rise - now) }) : now > set ? t('w.afterSunset') : t('w.lightLeft', { dur: fmtDur(set - now) });
        q('.w-sub').textContent = t('w.day') + ' ' + fmtDur((d.daylight_duration?.[0] ?? (set - rise) / 1000) * 1000) + (d.uv_index_max?.[0] != null ? ` · UV ${Math.round(d.uv_index_max[0])}` : '');
        const m = moonPhase(now);
        q('.moon').replaceChildren(moonIcon(m), `${tp(m.name)} · ${Math.round(m.illum * 100)}%`);
      },
    };
  },
};

export const AQI_BANDS = [[20, 'Good', '#22c55e'], [40, 'Fair', '#84cc16'], [60, 'Moderate', '#eab308'], [80, 'Poor', '#f97316'], [100, 'Very poor', '#ef4444'], [1e9, 'Extremely poor', '#a855f7']];
W.air = {
  needs: ['tick'],
  create(box) {
    const city = h('span', 'w-sub');
    const v = h('div', 'aq-v', '—'), cat = h('div', 'aq-c', t('w.loading')), chips = h('div', 'aq-chips');
    box.append(h('div', 'w-title', en('Air quality'), city), h('div', 'aq-main', v, cat), chips);
    let coordinates, load;
    const clearIndex = (message) => {
      box.style.removeProperty('--c');
      v.textContent = '—';
      cat.textContent = message;
    };

    function loader(lat, lon, location) {
      return every(30 * 60_000, async () => {
        try {
          const d = await cached(`air:${location}`, `https://air-quality-api.open-meteo.com/v1/air-quality?latitude=${lat}&longitude=${lon}` +
            '&current=european_aqi,pm2_5,pm10,ozone,nitrogen_dioxide&timezone=auto', 30 * 60_000);
          if (coordinates !== location) return;
          const c = d.current || {};
          const aqi = c.european_aqi;
          const band = Number.isFinite(aqi) && aqi >= 0 ? AQI_BANDS.find((b) => aqi <= b[0]) : null;
          if (band) {
            box.style.setProperty('--c', band[2]);
            v.textContent = Math.round(aqi);
            cat.textContent = tp(band[1]) + ' · ' + t('w.euroAqi');
          } else clearIndex(t('w.unavailable'));
          chips.replaceChildren(...[['PM2.5', c.pm2_5], ['PM10', c.pm10], ['O₃', c.ozone], ['NO₂', c.nitrogen_dioxide]]
            .filter((x) => x[1] != null).map(([n, x]) => h('span', 'chip', `${n} ${Math.round(x)}`)));
          return fresh(d);
        } catch (_) {
          if (coordinates === location) cat.textContent = t('w.unavailable');
          return false;
        }
      });
    }

    return {
      update() {
        const { city: name, lat, lon } = cfg.weather || DEFAULT_CFG.weather;
        if (city.textContent !== (name || '')) city.textContent = name || '';
        const location = `${lat},${lon}`;
        if (coordinates !== location) {
          coordinates = location;
          clearIndex(t('w.loading'));
          chips.replaceChildren();
          load = loader(lat, lon, location);
        }
        load();
      },
    };
  },
};

// The moon tonight, drawn to its phase, with the next full and new moon.
W.moon = {
  needs: ['tick'],
  create(box) {
    box.innerHTML = '<div class="w-title"></div><div class="mo-body"><svg viewBox="0 0 100 100" class="mo-disc"><circle class="mo-dark" cx="50" cy="50" r="44"/><path class="mo-lit"/></svg>' +
      '<div class="mo-text"><b class="mo-name"></b><span class="mo-ill"></span><small class="mo-next"></small></div></div>';
    const q = (s) => box.querySelector(s);
    q('.w-title').textContent = tp('Moon');
    let shown = -1;
    return {
      update() {
        const now = new Date();
        const hour = Math.floor(now / 36e5);
        if (hour === shown) return;
        shown = hour;
        const syn = 29.530588853;
        const age = ((((now - Date.UTC(2000, 0, 6, 18, 14)) / 864e5) % syn) + syn) % syn;
        const m = moonPhase(now);
        q('.mo-lit').setAttribute('d', moonLitPath(m));
        q('.mo-name').textContent = tp(m.name);
        q('.mo-ill').textContent = tpv('{n}% lit', { n: Math.round(m.illum * 100) });
        const next = (target, which) => {
          const dd = ((target - age) % syn + syn) % syn;
          return dd < 0.5 ? tp(`${which} tonight`) : dd < 1.5 ? tp(`${which} tomorrow`) : tpv(`${which} in {n} days`, { n: Math.round(dd) });
        };
        q('.mo-next').textContent = age < syn / 2 ? next(syn / 2, 'Full moon') : next(syn, 'New moon');
      },
    };
  },
};

// RainViewer's last two hours around the configured place. Four tiles make a frame, and a frame is asked for every four
// seconds at most, which stays far below the provider's 100 requests a minute. The place is always at least 128 pixels
// from the edge of the four tiles' 512, so the 256 x 256 around it are shown and the place is in the middle.
const RADAR_META_MS = 5 * 60_000, RADAR_FRAME_MS = 4000;
function radarView(lat, lon) {
  const rad = Math.max(-85, Math.min(85, lat)) * Math.PI / 180, meters = (z) => 40075016.686 * Math.cos(rad) / (2 ** z * 256);
  // the closest picture (the provider has 7 levels) whose 128 pixels still reach past the 100 km ring
  let zoom = 7;
  while (zoom > 2 && meters(zoom) * 122 < 100_000) zoom--;
  const n = 2 ** zoom;
  const tx = (lon + 180) / 360 * n, ty = (1 - Math.asinh(Math.tan(rad)) / Math.PI) / 2 * n;
  const x0 = Math.round(tx) - 1, y0 = Math.round(ty) - 1;
  const cells = [];
  for (let dy = 0; dy < 2; dy++) for (let dx = 0; dx < 2; dx++)
    cells.push({ x: dx, y: dy, tile: `${(x0 + dx + n) % n}/${Math.max(0, Math.min(n - 1, y0 + dy))}` });
  return { zoom, cells, left: (tx - x0) * 256 - 128, top: (ty - y0) * 256 - 128, metersPerPixel: meters(zoom) };
}

W['rain-radar'] = {
  needs: ['tick'],
  create(box, { page }) {
    const svg = (tag, cls) => { const e = document.createElementNS('http://www.w3.org/2000/svg', tag); e.setAttribute('class', cls); return e; };
    const title = h('div', 'w-title', t('w.radar.title'), h('span', 'w-sub', ''));
    const tiles = h('div', 'rr-tiles'), note = h('div', 'rr-empty');
    const marks = svg('svg', 'rr-marks'); marks.setAttribute('viewBox', '0 0 256 256'); marks.setAttribute('aria-hidden', 'true');
    const rings = [50, 100].map((km) => ({ km, el: svg('circle', 'rr-ring') })), dot = svg('circle', 'rr-dot');
    for (const c of [...rings.map((r) => r.el), dot]) { c.setAttribute('cx', '128'); c.setAttribute('cy', '128'); }
    dot.setAttribute('r', '4');
    marks.append(...rings.map((r) => r.el), dot);
    const map = h('div', 'rr-map', tiles, marks, note);
    const play = h('button', 'rr-play', icon('play')); play.type = 'button';
    play.setAttribute('aria-label', tp('Play or pause')); play.setAttribute('aria-pressed', 'false');
    const time = h('input', 'rr-time'); time.type = 'range'; time.min = '0'; time.max = '0'; time.value = '0'; time.setAttribute('aria-label', t('w.radar.time'));
    const when = h('span', 'rr-when', '');
    const attribution = h('a', 'rr-attribution', '© RainViewer');
    attribution.href = 'https://www.rainviewer.com/'; attribution.target = '_blank'; attribution.rel = 'noopener noreferrer';
    box.append(title, map, h('div', 'rr-controls', play, time, when, attribution));

    // loaded and failed go by the frame's own path: most frames of a new list are the ones already here
    const loaded = new Map(), failed = new Set();
    let frames = [], selected = '', view = null, place = '', shown = null, shownAt = 0;
    let running = 0, loadingMeta = false, loadingFrame = false, nextMetaAt = 0, nextFrameAt = 0, asked = false, alive = true;
    const active = () => pages[curPage]?.id === page.id;
    const ready = () => frames.filter((f) => loaded.has(f.path));

    const render = () => {
      const cells = loaded.get(selected);
      // the picture before stays up until the chosen one is here
      if (cells && cells !== shown) { shown = cells; tiles.replaceChildren(...cells); }
      if (cells) shownAt = frames.find((f) => f.path === selected)?.time || shownAt;
      note.textContent = shown ? '' : !asked || (frames.length && !frames.every((f) => failed.has(f.path))) ? t('w.loading') : t('w.weatherUnavailable');
      note.hidden = !!shown;
      const at = frames.findIndex((f) => f.path === selected);
      time.max = String(Math.max(0, frames.length - 1)); time.value = String(Math.max(0, at)); time.disabled = frames.length < 2;
      time.style.setProperty('--p', frames.length > 1 ? Math.max(0, at) / (frames.length - 1) * 100 + '%' : '0%');
      setText(when, shown && shownAt ? fmtHM(new Date(shownAt * 1000)) : ''); // of the picture that is up, not of one still loading
      time.setAttribute('aria-valuetext', when.textContent);
      play.disabled = ready().length < 2;
    };
    const follow = () => {
      const p = radarLocation(), key = `${p.lat},${p.lon}`;
      setText(title.lastChild, p.city);
      if (key === place) return;
      place = key; view = radarView(p.lat, p.lon);
      stop(); loaded.clear(); failed.clear(); shown = null; tiles.replaceChildren();
      tiles.style.left = `${-view.left / 2.56}%`; tiles.style.top = `${-view.top / 2.56}%`;
      for (const { km, el } of rings) el.setAttribute('r', String(km * 1000 / view.metersPerPixel));
      nextFrameAt = 0;
      render();
    };
    // as large a circle as the card has room for: an old web view knows neither aspect-ratio nor cqh
    const fit = () => {
      const side = Math.max(60, Math.min(box.clientWidth - 24, box.clientHeight - 84)) + 'px';
      if (map.style.width !== side) map.style.width = map.style.height = side;
    };
    const image = (url) => new Promise((resolve, reject) => {
      const img = new Image(); img.alt = '';
      const late = setTimeout(() => { img.src = ''; reject(new Error('timeout')); }, 15_000);
      img.onload = () => { clearTimeout(late); resolve(img); }; img.onerror = () => { clearTimeout(late); reject(new Error('no tile')); };
      img.src = url;
    });
    const loadFrame = async (path, now) => {
      loadingFrame = true; nextFrameAt = now + RADAR_FRAME_MS;
      const forPlace = place;
      try {
        const cells = await Promise.all(view.cells.map(async ({ x, y, tile }) => {
          const img = await image(`https://tilecache.rainviewer.com${path}/256/${view.zoom}/${tile}/2/1_1.png`);
          img.className = 'rr-cell'; img.style.left = x * 50 + '%'; img.style.top = y * 50 + '%';
          return img;
        }));
        if (forPlace === place) loaded.set(path, cells);
      } catch (_) { if (forPlace === place) failed.add(path); } // not asked for again with each tick
      loadingFrame = false;
      if (alive) render();
    };
    const loadMeta = async (now) => {
      loadingMeta = true; nextMetaAt = now + RADAR_META_MS;
      const ctl = new AbortController(), late = setTimeout(() => ctl.abort(), 10_000);
      try {
        const response = await safeFetch('https://api.rainviewer.com/public/weather-maps.json', { signal: ctl.signal });
        if (!response.ok) throw new Error('HTTP ' + response.status);
        const past = (await response.json()).radar?.past;
        const list = (Array.isArray(past) ? past : [])
          .filter((f) => Number.isInteger(f?.time) && typeof f.path === 'string' && /^\/v2\/radar\/[A-Za-z0-9]+$/.test(f.path))
          .sort((a, b) => a.time - b.time);
        if (!list.length) throw new Error('no frames');
        const newest = !frames.length || selected === frames[frames.length - 1].path;
        frames = list;
        const kept = new Set(list.map((f) => f.path));
        for (const path of [...loaded.keys()]) if (!kept.has(path)) loaded.delete(path);
        failed.clear();
        if (newest || !kept.has(selected)) selected = list[list.length - 1].path;
      } catch (_) { /* the frames that are here stay; asked again in five minutes */ }
      clearTimeout(late);
      asked = true; loadingMeta = false;
      if (alive) render();
    };
    const stop = () => { clearInterval(running); running = 0; play.replaceChildren(icon('play')); play.setAttribute('aria-pressed', 'false'); };
    play.onclick = () => {
      if (running) { stop(); return; }
      if (ready().length < 2) return;
      play.replaceChildren(icon('pause')); play.setAttribute('aria-pressed', 'true');
      running = setInterval(() => {
        const list = ready();
        if (!active() || list.length < 2) { stop(); return; }
        selected = list[(list.findIndex((f) => f.path === selected) + 1) % list.length].path;
        render();
      }, 700);
    };
    time.oninput = () => { stop(); selected = frames[Number(time.value)]?.path || selected; render(); };
    return {
      update() {
        fit(); follow();
        if (!active()) return; // nothing is asked for a widget on another page
        const now = Date.now();
        if (!loadingMeta && now >= nextMetaAt) void loadMeta(now);
        if (loadingFrame || now < nextFrameAt) return;
        const wanted = (path) => path && !loaded.has(path) && !failed.has(path);
        const next = wanted(selected) ? selected : [...frames].reverse().find((f) => wanted(f.path))?.path;
        if (next) void loadFrame(next, now);
      },
      destroy() { alive = false; stop(); },
    };
  },
};
