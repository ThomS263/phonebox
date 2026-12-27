import { $, D, DEFAULT_CFG, LOCALE, cfg, fmtDur, fmtHM, h, en, t, tick, tp, tpv, safeFetch, radarLocation, pages, curPage } from '../main.js';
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

// RainViewer's last two hours around the configured place. Four radar tiles are fetched per frame,
// sequentially spaced to stay comfortably below the provider's 100-requests-per-minute limit.
W['rain-radar'] = {
  needs: ['tick'],
  create(box, { page }) {
    box.classList.add('rain-radar');
    const title = h('div', 'w-title', t('w.radar.title'), h('span', 'w-sub', ''));
    const map = h('div', 'rr-map');
    const tiles = h('div', 'rr-tiles');
    const marks = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    marks.setAttribute('class', 'rr-marks'); marks.setAttribute('viewBox', '0 0 512 512'); marks.setAttribute('aria-hidden', 'true');
    const ring1 = document.createElementNS('http://www.w3.org/2000/svg', 'circle');
    const ring2 = document.createElementNS('http://www.w3.org/2000/svg', 'circle');
    const dot = document.createElementNS('http://www.w3.org/2000/svg', 'circle');
    ring1.setAttribute('class', 'rr-ring'); ring2.setAttribute('class', 'rr-ring'); dot.setAttribute('class', 'rr-dot');
    marks.append(ring2, ring1, dot); map.append(tiles, marks);
    const controls = h('div', 'rr-controls');
    const play = h('button', 'rr-play', tp('Play'));
    const time = h('input', 'rr-time'); time.type = 'range'; time.min = '0'; time.max = '0'; time.value = '0'; time.setAttribute('aria-label', t('w.radar.time'));
    const attribution = h('a', 'rr-attribution', '© RainViewer');
    attribution.href = 'https://www.rainviewer.com/'; attribution.target = '_blank'; attribution.rel = 'noopener noreferrer';
    controls.append(play, time, attribution); box.append(title, map, controls);
    const loaded = new Map(), attempted = new Set(), queued = new Set();
    let frames = [], queue = [], selected = -1, running = false, timer = 0;
    let loadingMeta = false, loadingFrame = false, metaAt = -Infinity, nextMetaAt = 0, nextFrameAt = 0;
    let locationKey = '';
    const active = () => pages[curPage]?.id === page.id;
    const tileCoordinate = (lat, lon) => {
      const z = 7, n = 2 ** z, tx = (lon + 180) / 360 * n;
      const radians = lat * Math.PI / 180;
      const ty = (1 - Math.asinh(Math.tan(radians)) / Math.PI) / 2 * n;
      // Pick a 2×2 square that puts the selected place near its centre, including across tile edges.
      const x0 = Math.floor(tx - (tx % 1 < 0.5 ? 1 : 0));
      const y0 = Math.floor(ty - (ty % 1 < 0.5 ? 1 : 0));
      return { z, n, x0, y0, x: (tx - x0) * 256, y: (ty - y0) * 256, mpp: 40075016.686 * Math.cos(radians) / (n * 256) };
    };
    const render = () => {
      const place = radarLocation(), coord = tileCoordinate(place.lat, place.lon);
      locationKey = `${place.lat},${place.lon}`; title.lastChild.textContent = place.city;
      const cx = coord.x, cy = coord.y;
      for (const [ring, km] of [[ring1, 50], [ring2, 100]]) {
        ring.setAttribute('cx', String(cx)); ring.setAttribute('cy', String(cy));
        ring.setAttribute('r', String(km * 1000 / coord.mpp));
      }
      dot.setAttribute('cx', String(cx)); dot.setAttribute('cy', String(cy));
      const images = loaded.get(selected);
      tiles.replaceChildren();
      if (images) tiles.append(...images.map(({ x, y, image }) => {
        const cell = h('div', 'rr-cell'); cell.style.gridColumn = String(x + 1); cell.style.gridRow = String(y + 1);
        cell.append(image); return cell;
      }));
      else if (frames.length && attempted.has(selected)) tiles.append(h('div', 'rr-empty', t('w.weatherUnavailable')));
      else if (!frames.length && Number.isFinite(metaAt) && metaAt > 0) tiles.append(h('div', 'rr-empty', t('w.weatherUnavailable')));
      else if (frames.length) tiles.append(h('div', 'rr-empty', t('w.loading')));
      const ready = [...loaded.keys()].sort((a, b) => a - b);
      play.disabled = ready.length < 2;
      time.max = String(Math.max(0, frames.length - 1));
      time.value = String(Math.max(0, selected));
    };
    const image = (url) => new Promise((resolve, reject) => {
      const img = new Image(); img.onload = () => resolve(img); img.onerror = () => reject(new Error('Tile unavailable')); img.src = url;
    });
    const loadFrame = async (index, now) => {
      const frame = frames[index]; if (!frame || attempted.has(index) || loaded.has(index) || loadingFrame) return;
      loadingFrame = true; attempted.add(index); nextFrameAt = now + 4000;
      try {
        const place = radarLocation(), placeKey = `${place.lat},${place.lon}`, c = tileCoordinate(place.lat, place.lon), cells = [];
        for (let dy = 0; dy < 2; dy++) for (let dx = 0; dx < 2; dx++) {
          const x = (c.x0 + dx + c.n) % c.n, y = Math.max(0, Math.min(c.n - 1, c.y0 + dy));
          const url = `https://tilecache.rainviewer.com${frame.path}/256/${c.z}/${x}/${y}/2/1_1.png`;
          cells.push({ x: dx, y: dy, image: await image(url) });
        }
        if (`${radarLocation().lat},${radarLocation().lon}` === placeKey) loaded.set(index, cells);
      } catch (_) { /* Keep this frame marked attempted; don't retry it on every tick. */ }
      finally { loadingFrame = false; if (selected === index) render(); }
    };
    const loadMeta = async (now) => {
      if (loadingMeta || now < nextMetaAt) return;
      loadingMeta = true; metaAt = now; nextMetaAt = now + 5 * 60_000;
      try {
        const response = await safeFetch('https://api.rainviewer.com/public/weather-maps.json');
        if (!response.ok) throw new Error('HTTP ' + response.status);
        const data = await response.json();
        const list = (Array.isArray(data.radar?.past) ? data.radar.past : [])
          .filter(f => Number.isInteger(f?.time) && typeof f.path === 'string' && /^\/v2\/radar\/[A-Za-z0-9]+$/.test(f.path))
          .sort((a, b) => a.time - b.time);
        if (!list.length) throw new Error('No recent frames');
        frames = list; selected = frames.length - 1;
        queue = []; queued.clear(); attempted.clear(); loaded.clear();
        queue.push(selected); queued.add(selected);
        for (let i = selected - 1; i >= 0; i--) { queue.push(i); queued.add(i); }
      } catch (_) { frames = []; selected = -1; }
      finally { loadingMeta = false; render(); }
    };
    const stop = () => { running = false; clearInterval(timer); play.textContent = tp('Play'); };
    play.onclick = () => {
      const ready = [...loaded.keys()].sort((a, b) => a - b);
      if (running) { stop(); return; }
      if (ready.length < 2) return;
      running = true; play.textContent = tp('Pause');
      timer = setInterval(() => {
        if (!active()) { stop(); return; }
        const shown = [...loaded.keys()].sort((a, b) => a - b);
        const at = shown.indexOf(selected); selected = shown[(at + 1 + shown.length) % shown.length]; render();
      }, 700);
    };
    time.oninput = () => {
      stop(); selected = Number(time.value);
      if (!loaded.has(selected) && !attempted.has(selected)) { queue = queue.filter(index => index !== selected); queue.unshift(selected); queued.add(selected); }
      render();
    };
    render();
    return {
      update() {
        if (!active()) return; // No metadata or tile requests for a widget on another page.
        const place = radarLocation(), key = `${place.lat},${place.lon}`, now = Date.now();
        if (key !== locationKey) {
          loaded.clear(); attempted.clear(); queue = []; queued.clear();
          if (frames.length) for (let i = frames.length - 1; i >= 0; i--) { queue.push(i); queued.add(i); }
          nextFrameAt = now; render();
        }
        if (!frames.length) { void loadMeta(now); return; }
        if (now - metaAt >= 5 * 60_000) { void loadMeta(now); return; }
        if (!loadingFrame && now >= nextFrameAt && queue.length) {
          const index = queue.shift(); queued.delete(index); void loadFrame(index, now);
        }
      },
      destroy() { stop(); },
    };
  },
};
