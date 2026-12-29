import { $, dayReady, dayTime, dayToday, API, D, LEVEL_COLOR, alarmWake, isWorkBuddyApproval, approvals, lightOf, phoneMediaArt, phoneMediaControl, phoneMediaPlayers, phoneMediaPlayerIcon, selectPhoneMediaPlayer, openPhoneMediaPlayer, setPhoneMediaPlayerOrder, phoneAudio, phoneMute, phoneVolume, resolveMedia, setMediaChoice, LOCALE, mediaHtml, METRICS, metricOf, PANEL_HEADERS, PREVIEW, Q_STYLE, providerLogo, S_ORDER, scrollBehavior, agentClock, ago, api, bridge, averageColor, buildLayout, buzz, cfg, chime, cfgVersion, chart, whiteChartDash, color, cssVar, currentProcessesSort, emit, fillIcon, fmtClock, clockPeriod, fmtDur, fmtHM, fmtMem, fmtReset, fmtTime, fmtValue, gotoProcesses, gpuMem, gpusOf, h, en, haptic, hasProcessesPage, hist, hour12, icon, idle, keyButton, setKeyFace, labelled, levelOf, linkGitHubPullRequest, mediaPosMs, metricText, online, openSheet, paceInfo, pad, prRow, pushIsOn, pushView, quotaProviders, quotaWanted, hiddenAccountsFor, r1, swapGb, registerProcessesSorter, renderStatus, ringSvg, setArtColor, releaseArt, configMark, configReadSince, loadConfig, localWriteStored, setMediaState, setVolDragging, shortDur, shortGpu, cpuModel, cpuSensors, degText, gpuFan, gpuPower, store, t, tick, toast, toolTitle, volDragging, wxBlock, wxDeg, wxIcon, emo, rich, tp, tpv, quotaText, providersFor, pages, curPage, mainCount, gotoPageRef, tapPlayPause, endPlayHold, seekMedia, notePic, wallNow, clockNow, noteColour, noteTellers, notesChanged, markNotesRead, nightOn, dimmed, setText, boxOf, refreshQuotas } from '../main.js';
import { W } from '../registry.js';
import { weatherCity } from '../main.js';
import { weekStartDay } from './time.js';
import { invalidateDeckState, deckState, listenToggleButton, isSilencingSpeakers } from './controls.js';
import { lyricAt, lyricKeyOf, createLyricFetcher } from './lyrics.js';
import { parseWidgets } from './stack.js';
import { every, emptyHider, wholeTitle } from './helpers.js';

function bindProcessLink(box, sortTarget) {
  if (!hasProcessesPage()) return;
  box.style.cursor = 'pointer';
  box.addEventListener('click', () => {
    if (!hasProcessesPage()) return;
    haptic();
    gotoProcesses(sortTarget);
  });
}

export function bindCpuDetails(box) {
  box.style.cursor = 'zoom-in';
  box.title = tp('Double-click for CPU hardware details');
  box.addEventListener('dblclick', (event) => {
    event.preventDefault();
    event.stopPropagation();
    const pc = D.state?.pc;
    if (!pc) return;
    haptic();
    const backdrop = h('div', 'session-backdrop');
    const panel = h('div', 'session-panel');
    panel.setAttribute('role', 'dialog');
    panel.setAttribute('aria-modal', 'true');
    const close = h('button', 'session-close', icon('x'));
    close.setAttribute('aria-label', tp('Close CPU details'));
    const dismiss = () => {
      backdrop.remove();
      document.removeEventListener('keydown', onKey);
      window.removeEventListener('phonebox-state', onState);
    };
    const onKey = (e) => { if (e.key === 'Escape') dismiss(); };
    close.addEventListener('click', dismiss);
    backdrop.addEventListener('click', (e) => { if (e.target === backdrop) dismiss(); });
    const heading = h('h2', null);
    const readings = h('div', 'cpu-detail-content');
    const render = (current) => {
      if (!current) return;
      heading.textContent = current.cpuName || tp('CPU');
      const rows = [
        [tp('CPU load'), current.cpu != null ? `${Math.round(current.cpu)}%` : tp('Not reported')],
        [tp('CPU temperature'), current.cpuTemp != null ? degText(current.cpuTemp) : tp('Unavailable')],
        [tp('CPU package power'), current.cpuPower != null ? `${Math.round(current.cpuPower)} W` : tp('Unavailable')],
        [tp('CPU cores power'), current.cpuCoresPower != null ? `${current.cpuCoresPower.toFixed(1)} W` : tp('Unavailable')],
        [tp('CPU core voltage'), current.cpuCoreVoltage != null ? `${current.cpuCoreVoltage.toFixed(3)} V` : tp('Unavailable')],
        [tp('Highest core load'), current.cpuCoreMaxLoad != null ? `${Math.round(current.cpuCoreMaxLoad)}%` : tp('Unavailable')],
      ];
      const content = [h('div', 'session-grid cpu-detail-grid', ...rows.map(([label, value]) => h('div', 'session-cell', h('span', null, label), h('strong', null, value))))];
      if (Array.isArray(current.cpuCores) && current.cpuCores.length) {
        content.push(h('h3', 'cpu-cores-title', tp('Per-core readings')));
        const header = h('div', 'cpu-core-row cpu-core-header', h('span', null, tp('Core')), h('span', null, tp('Temperature')), h('span', null, tp('Clock')), h('span', null, tp('Load')));
        const cores = current.cpuCores.map((core) => h('div', 'cpu-core-row',
          h('span', null, `#${core.number}`),
          h('span', null, core.temperature != null ? degText(core.temperature) : '—'),
          h('span', null, core.clockMhz != null ? `${(core.clockMhz / 1000).toFixed(2)} GHz` : '—'),
          h('span', null, core.load != null ? `${Math.round(core.load)}%` : '—')));
        content.push(h('div', 'cpu-core-list', header, ...cores));
      }
      readings.replaceChildren(...content);
    };
    const onState = (e) => render(e.detail?.pc);
    panel.append(h('div', 'session-panel-head', h('span', null, tp('CPU hardware')), close), heading, readings);
    render(pc);
    window.addEventListener('phonebox-state', onState);
    backdrop.append(panel);
    document.body.append(backdrop);
    close.focus();
    document.addEventListener('keydown', onKey);
  });
}

// ================================================================= widgets
// Each widget: { needs: [data kinds], bare?: no card background, create(box, ctx) -> { update(kind) } }
// Data kinds: tick (every second), fast (4×/s), state, weather, quotas, work, procs, push, notes.

/**
 * The clock's date and weather lines in a narrow card (#2201): a line that would be cut takes a second one while the card
 * has the height for it, the date first, and is cut as before when it hasn't. Returns the function that decides again; the
 * clock calls it when the card, one of its parts or a text changes, not every second, since it measures.
 */
function fitClockLines(box, date, wx) {
  const meta = wx?.querySelector('.wx-meta');
  const lines = [date, ...(meta ? meta.children : [])].filter(Boolean);
  const wrap = (d, w) => { box.classList.toggle('date-wrap', d); box.classList.toggle('wx-wrap', w); };
  const fits = () => {
    const room = box.getBoundingClientRect();
    const parts = [...box.querySelectorAll('.status, .clock, .date, .wx, .wx-meta')].map((e) => e.getBoundingClientRect()).filter((r) => r.height > 0);
    return parts.every((r) => r.top >= room.top - 0.5 && r.bottom <= room.bottom + 0.5);
  };
  // cut on its line, or past its two lines once wrapped
  const cut = (e) => e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 1;
  // Side by side with the weather in its own column (#2276): a weather line that still doesn't fit gives up its last
  // " · " part whole (the city, then "feels like"), never half a word. The full text comes back when there is room.
  const shortened = new Map(); // span -> [full text, shown text]
  const restore = () => {
    for (const [e, [full, shown]] of shortened) if (e.textContent === shown) e.textContent = full;
    shortened.clear();
  };
  const dropPart = () => {
    for (const e of lines) {
      if (e === date || !cut(e)) continue;
      const parts = e.textContent.split(' · ');
      if (parts.length < 2) continue;
      const full = shortened.get(e)?.[0] ?? e.textContent;
      e.textContent = parts.slice(0, -1).join(' · ');
      shortened.set(e, [full, e.textContent]);
      return true;
    }
    return false;
  };
  // strict: a line left cut on one line doesn't count as placed (side by side tries a shorter text first)
  const place = (strict) => {
    wrap(false, false);
    const d = !!date && cut(date), w = lines.some((e) => e !== date && cut(e));
    if (!d && !w) return true;
    for (const [dd, ww] of [[d, w], [d, false], [false, w]]) {
      if (!dd && !ww) continue;
      wrap(dd, ww);
      if (fits() && (!strict || !lines.some((e) => cut(e)))) return true;
    }
    wrap(false, false);
    return false;
  };
  return () => {
    restore();
    wrap(false, false);
    if (!box.clientWidth || !box.clientHeight) return;
    if (!box.classList.contains('clock-side-wx')) { place(false); return; }
    if (place(true)) return;
    while (dropPart()) if (place(true)) return;
    place(false);
  };
}

/**
 * A clock's status line still too long for the card once renderStatus has dropped its quota readings gives up the phone's
 * battery too, whole (#2276), so that what it ends with (an agent waiting, an update) is read instead of cut in half. A
 * line that fits is left as it is. The computer's name stays; what is still too long is cut as before.
 */
function fitClockStatus(status) {
  const bat = status.children[3]; // renderStatus: the dot, the name, then "·" and the battery
  if (status.scrollWidth > status.clientWidth + 1 && bat && !bat.className && status.children[2]?.classList.contains('sep')) {
    status.children[2].remove();
    bat.remove();
  }
}

/** A text in its own direction (a <bdi>), replaced only when it is another one. */
const setBdi = (el, text) => { if (el.firstChild?.nodeName !== 'BDI') el.replaceChildren(h('bdi', null, text)); else setText(el.firstChild, text); };

W.clock = {
  bare: true, needs: ['tick', 'state', 'weather', 'quotas', 'work'],
  create(box, { o }) {
    const status = o.status !== false ? h('div', 'status') : null;
    const hh = h('span', 'hh', '--'), colon = h('span', 'colon', ':'), mm = h('span', 'mm', '--'), ss = h('span', 'sec'), ap = h('span', 'ap');
    const date = o.date !== false ? h('div', 'date') : null;
    const wx = o.weather !== false ? wxBlock() : null;
    box.classList.toggle('clock-centered', o.align === 'center');
    box.classList.toggle('no-colon-blink', o.blinkColon === false);
    const time = h('div', 'clock', hh, colon, mm, ss, ap);
    // Side by side: the time on one side, the date and the weather on the other; with neither there is nothing to put there.
    // With the weather, the date sits above the time and the weather has its column to itself (#2276): a narrow card gives
    // the weather's lines the whole column, not what is left beside the date.
    const side = o.layout === 'side' && !!(date || wx);
    box.classList.toggle('clock-side', side);
    box.classList.toggle('clock-side-wx', side && !!wx);
    if (status) status.pbStatusFit = fitClockStatus;
    if (side && wx) box.append(status || '', h('div', 'clock-row', h('div', 'clock-main', date || '', time), h('div', 'clock-info', wx)));
    else if (side) box.append(status || '', h('div', 'clock-row', time, h('div', 'clock-info', date)));
    else box.append(status || '', time, date || '', wx || '');
    // the date above the time side by side takes its height from the time, as in the stacked layout
    box.style.setProperty('--tf', (0.84 - (status ? 0.1 : 0) - (date && (!side || wx) ? 0.11 : 0) - (wx && !side ? 0.2 : 0)).toFixed(2));
    const fit = date || wx ? fitClockLines(box, date, wx) : () => {};
    // a card that changes width draws its status line again, the quota readings first: what it gave up may fit now, or
    // more may have to go (renderStatus, then fitClockStatus)
    let statusWidth = 0;
    const refit = () => {
      fit();
      if (status && box.clientWidth !== statusWidth) { statusWidth = box.clientWidth; status.pbStatusMark = null; renderStatus(status, o); }
    };
    const watch = (date || wx || status) && typeof ResizeObserver === 'function' ? new ResizeObserver(() => refit()) : null;
    // the parts too: a font that arrives late, the sizes filled in for a WebView without container units (cq-units.js), a
    // longer hour or a status line's first text all change the room without changing the card. fit() decides from scratch,
    // so the size it leaves is the same the next time and this settles. Not the seconds: they would measure every second.
    if (watch) for (const part of [box, status, hh, ap, date, wx?.querySelector('.wx-temp'), wx?.querySelector('.wx-meta')]) if (part) watch.observe(part);
    return {
      // without the weather line the clock must not make the panel fetch the weather
      needs: wx ? W.clock.needs : W.clock.needs.filter((k) => k !== 'weather'),
      update(kind) {
        if (kind === 'tick') {
          const now = wallNow();
          const H = now.getHours(), h12 = hour12();
          setText(hh, h12 ? String(H % 12 || 12) : pad(H));
          setText(ap, h12 ? clockPeriod(now) : '');
          mm.textContent = pad(now.getMinutes());
          ss.textContent = cfg.display?.showSeconds === false ? '' : pad(now.getSeconds());
          // the colon blinks once a second from here, not from a CSS animation: a running animation makes the browser draw a frame
          // on every display refresh (120 a second on some phones) for something that changes once a second.
          // Blinking colon off leaves it steady; no-colon-blink also stops the Terminal theme's animation
          colon.classList.toggle('dim', o.blinkColon !== false && now.getSeconds() % 2 === 1);
          const today = date ? now.toLocaleDateString(LOCALE, { weekday: 'long', day: 'numeric', month: 'long' }) : '';
          if (date && date.textContent !== today) { date.textContent = today; fit(); }
          if (status && now.getSeconds() % 30 === 0) renderStatus(status, o); // battery
        } else if (kind === 'weather') { if (wx) { wx.update(); fit(); } }
        else if (status) renderStatus(status, o);
      },
      theme: () => fit(),   // another font or theme has other widths
      destroy: () => watch?.disconnect(),
    };
  },
};

W.weather = {
  needs: ['weather'],
  create(box, { o }) {
    const wx = wxBlock({ humidity: o.humidity === true });
    box.append(wx);
    return { update: () => wx.update() };
  },
};

W.forecast = {
  needs: ['weather'],
  create(box, { o }) {
    const daily = o.mode === 'daily';
    const row = h('div', 'fc');
    const title = h('div', 'w-title', en(daily ? '7-day forecast' : 'Next hours'), h('span', 'w-sub', ''));
    let shownTitle = daily ? '7-day forecast' : 'Next hours';
    box.append(title, row);
    return {
      update() {
        const w = D.weather;
        if (!w?.hourly || !w?.daily) { row.replaceChildren(h('div', 'empty', D.weather === null ? t('w.loading') : t('w.weatherUnavailable'))); return; }
        box.querySelector('.w-sub').textContent = weatherCity();
        const vertical = box.clientHeight > box.clientWidth * 0.9;
        const room = vertical ? box.clientHeight - 30 : box.clientWidth - 16;
        const n = Math.max(3, Math.min(daily ? 7 : 12, Math.floor(room / (vertical ? 30 : 50))));
        row.classList.toggle('vert', vertical);
        const cells = [];
        if (daily) {
          const d = w.daily;
          for (let i = 0; i < Math.min(n, d.time.length); i++) {
            // some models (Météo-France, CMA) forecast fewer than 7 days and send null for the rest: stop there, not at "0°"
            if (d.temperature_2m_max?.[i] == null) break;
            const day = i === 0 ? t('time.today') : new Date(d.time[i] + 'T12:00').toLocaleDateString(LOCALE, { weekday: 'short' });
            const rain = d.precipitation_probability_max?.[i];
            cells.push(h('div', 'fc-i', h('span', 'fc-t', day), h('span', 'fc-ic', emo(wxIcon(d.weather_code[i]))),
              h('span', 'fc-v', wxDeg(d.temperature_2m_max[i]) + '°', h('small', null, ' ' + wxDeg(d.temperature_2m_min[i]) + '°')),
              h('span', 'fc-r', rain >= 20 ? rich(`💧${rain}%`) : '')));
          }
        } else {
          const hr = w.hourly;
          let start = hr.time.indexOf((w.current?.time || '').slice(0, 13) + ':00');
          if (start < 0) start = 0;
          const step = n >= 10 ? 1 : 2;
          for (let k = 0; k < n; k++) {
            const i = start + k * step;
            if (i >= hr.time.length || hr.temperature_2m?.[i] == null) break;
            const rain = hr.precipitation_probability?.[i];
            cells.push(h('div', 'fc-i', h('span', 'fc-t', k === 0 ? tp('Now') : hr.time[i].slice(11, 13)), h('span', 'fc-ic', emo(wxIcon(hr.weather_code[i], hr.is_day?.[i]))),
              h('span', 'fc-v', wxDeg(hr.temperature_2m[i]) + '°'), h('span', 'fc-r', rain >= 20 ? rich(`💧${rain}%`) : '')));
          }
        }
        row.replaceChildren(...cells);
        // a narrow widget (or a model with a shorter forecast) shows fewer than 7 days: the title must not promise 7
        const want = !daily ? 'Next hours' : cells.length >= 7 ? '7-day forecast' : 'Forecast';
        if (want !== shownTitle) { shownTitle = want; title.firstChild.replaceWith(en(want)); }
      },
    };
  },
};

// A press on a slider that becomes a drag only once it has been held still for about 300 ms (#881): a quick sideways swipe
// that starts on the slider turns the page instead of seeking or changing the volume (the element lets the browser pan,
// so the pager scrolls and the press ends in a pointercancel). A mouse drags at once. A tap that does not move counts as
// a press at that point. Once armed, the drag keeps the finger: the page does not scroll under it.
const HOLD_MS = 300, HOLD_SLOP = 8;
function holdDrag(el, { start, move, end, cancel, instant = false }) {
  let p = null; // { id, x, y, armed, timer } while pressed
  const drop = () => { if (p) clearTimeout(p.timer); p = null; };
  const arm = () => {
    if (!p || p.armed) return;
    if (!el.isConnected) { drop(); return; } // the layout was rebuilt under the finger: this slider is gone
    if (start(p.x) === false) { drop(); return; }
    p.armed = true;
    haptic();
    try { el.setPointerCapture(p.id); } catch (_) {}
  };
  el.addEventListener('pointerdown', (e) => {
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    if (p?.armed) return; // a second finger leaves the first one's drag alone
    drop();
    p = { id: e.pointerId, x: e.clientX, y: e.clientY, armed: false, timer: 0 };
    if (instant || e.pointerType === 'mouse') arm(); else p.timer = setTimeout(arm, HOLD_MS);
  });
  el.addEventListener('pointermove', (e) => {
    if (!p || e.pointerId !== p.id) return;
    if (p.armed) { move(e.clientX); return; }
    if (Math.abs(e.clientX - p.x) > HOLD_SLOP || Math.abs(e.clientY - p.y) > HOLD_SLOP) drop(); // a swipe: the page takes it
  });
  el.addEventListener('pointerup', (e) => {
    if (!p || e.pointerId !== p.id) return;
    const { armed, x } = p;
    drop();
    if (armed) end();
    else if (start(x) !== false) end(); // a tap
  });
  el.addEventListener('pointercancel', (e) => {
    if (!p || e.pointerId !== p.id) return;
    const { armed } = p;
    drop();
    if (armed) cancel();
  });
  el.addEventListener('lostpointercapture', (e) => { if (p?.armed && e.pointerId === p.id) { drop(); cancel(); } });
  el.addEventListener('touchmove', (e) => { if (p?.armed && e.cancelable) e.preventDefault(); }, { passive: false });
  return drop; // for destroy(): a press still waiting to arm must not arm on a slider that is gone
}

W.media = {
  needs: ['state', 'fast', 'media'], // 'media': the agent reads the players every second while this is on screen
  create(box, { o, page, w, attention }) {
    // In a Smart Stack, marked "only while something plays": ask to be shown, and stay a minute after it stops, so a pause
    // or the gap between two songs doesn't take the card (and its play button) away.
    let asking = false, letGo = 0;
    const askWhile = attention ? (plays) => {
      if (plays) { clearTimeout(letGo); letGo = 0; if (!asking) attention(asking = true); }
      else if (asking && !letGo) letGo = setTimeout(() => { letGo = 0; attention(asking = false); }, 60_000);
    } : () => {};
    box.innerHTML = mediaHtml();
    for (const [part, text] of [['[data-media=prev]', tp('Previous track')], ['[data-media=playpause]', tp('Play or pause')], ['[data-media=next]', tp('Next track')], ['.mute', t('w.a.mute')], ['.volr', tp('Volume')]])
      box.querySelector(part).setAttribute('aria-label', text);
    const wifi = box.querySelector('[data-wifi]');
    if (wifi) wifi.textContent = t('status.wiFi');
    for (const name of ['aria-label', 'title']) box.querySelector('.m-swap').setAttribute(name, t('w.mediaSwitch'));
    box.classList.toggle('media-centered', o.align === 'center');
    box.classList.toggle('media-artwork-fit', o.artworkFit === 'fit');
    for (const size of ['large', 'xlarge', 'none']) box.classList.toggle('media-btn-' + size, o.buttonSize === size);
    box.classList.toggle('media-no-volume', o.showVolume === false); // the volume row and its mute button stay out
    const q = (s) => box.querySelector(s);
    const perApp = o.volume === true; // the app's own volume only when this widget opts in (off by default: master volume)
    const source = ['auto', 'auto-phone', 'phone', 'pc'].includes(o.source) ? o.source : 'auto';
    box.classList.toggle('phone-song', source === 'phone');
    const widgetKey = page?.id && w?.id ? `${page.id}/${w.id}` : '';
    const resolved = () => resolveMedia(source, widgetKey);
    const current = () => resolved().media;
    const img = q('.art'), vol = q('.volr');
    const showTitle = wholeTitle(q('.m-title'), box);
    const sourceIcon = q('.m-source-icon');
    const sourceIcons = {
      YouTube: '<svg viewBox="0 0 24 24" aria-hidden="true"><rect x="1" y="4" width="22" height="16" rx="5" fill="#ff0033"/><path d="m10 8 6 4-6 4z" fill="#fff"/></svg>',
      'YouTube Music': '<svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="11" fill="#ff0033"/><circle cx="12" cy="12" r="6.5" fill="none" stroke="#fff" stroke-width="1.4"/><path d="m10 8.5 5.5 3.5-5.5 3.5z" fill="#fff"/></svg>',
      'Internet Radio': '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M6.2 6.8 18.5 2a1 1 0 0 1 .7 1.9L10.8 7H20a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V9a2 2 0 0 1 2-2h2.2zm1.8 5.2a3 3 0 1 0 0 6 3 3 0 0 0 0-6zm6 1.5v1.8h4v-1.8h-4zm0 3.2v1.8h4v-1.8h-4z" fill="#38bdf8"/></svg>',
    };
    let artKey = '', volTimer = 0, volumeRelease = 0, stateGen = 0;
    // a cover that finishes loading after the media went idle (empty artKey) stays hidden, under the placeholder; after
    // the widget was taken away (destroy() empties artKey, and lets go of the colours of its cover) it does not colour
    // the page either
    img.addEventListener('load', () => { if (!artKey) return; img.classList.add('on'); setArtColor(averageColor(img), img); });
    // a cover that fails to load counts as none: the previous song's colours go too (after the album tint's wait)
    img.addEventListener('error', () => { img.classList.remove('on'); if (artKey) setArtColor(null); });
    const onPhoneSide = (sw = resolved(), m = sw.media) => !!m?.phone || source === 'phone' || sw.swapPhone;
    const usePhoneVolume = (sw = resolved(), m = sw.media) => onPhoneSide(sw, m) || isSilencingSpeakers();
    const mediaBtns = [...box.querySelectorAll('[data-media]')];
    mediaBtns.forEach((btn) => btn.addEventListener('click', async () => {
      haptic();
      const action = btn.dataset.media;
      const sw = resolved(), m = sw.media;
      let hold = 0;
      if (action === 'playpause' && m && !m.idle) {
        // optimistic update: the player can report its old state for a moment after the toggle (Windows hears from
        // Spotify or a browser a little later), and the readings until then must not switch the button back
        hold = tapPlayPause(m);
        box.classList.toggle('playing', m.playing);
      }
      if (onPhoneSide(sw, m)) {
        if (m?.phone || action === 'playpause') phoneMediaControl(action);
        return;
      } // the phone's own song (or phone side with standby/discovered players): never send to the computer
      try {
        const res = await api('/media/' + action, 'POST');
        if (res && typeof res === 'object' && 'media' in res) setMediaState(res.media);
        invalidateDeckState();
        emit('tick');
      } catch (_) {
        // the computer did not get it: show the state it last reported instead of holding the tapped one (unless a
        // newer tap holds its own state by now)
        endPlayHold(hold);
      }
    }));
    // Several players on the computer (Chrome and Spotify, ...): swipe the cover and title sideways, or tap the "1 / 2"
    // next to the app name, to show the next one. The swipe stays on the widget: it does not turn the page.
    const top = q('.m-top'), appRow = q('.m-app');
    const counter = h('button', 'm-players');
    counter.type = 'button';
    counter.setAttribute('aria-label', t('w.upNext'));
    counter.style.cssText = 'margin-left:6px;opacity:.7;font-weight:600;cursor:pointer;padding:0 4px;background:none;border:0;color:inherit;font:inherit';
    appRow.append(counter);
    // the card follows the finger, slides out on release and the next player's card slides in from the other side
    const EASE = 'cubic-bezier(.22,.8,.3,1)';
    const setTop = (x, alpha, ms) => {
      top.style.transition = ms ? `transform ${ms}ms ${EASE}, opacity ${ms}ms ${EASE}` : 'none';
      top.style.transform = x ? `translateX(${x}px)` : '';
      top.style.opacity = alpha === 1 ? '' : String(alpha);
    };
    const wait = (ms) => new Promise((r) => setTimeout(r, ms));
    let switching = false;
    const selectPlayer = async (step) => {
      const m = current();
      if (switching || !perApp || !m || m.phone || !(m.players > 1)) { setTop(0, 1, 220); return; }
      switching = true;
      haptic();
      const w = Math.max(120, top.getBoundingClientRect().width);
      setTop(-step * w, 0, 180);
      const asked = api('/media/select?step=' + step, 'POST').catch(() => null);
      await wait(180);
      const res = await asked;
      if (res && typeof res === 'object' && 'media' in res) setMediaState(res.media);
      invalidateDeckState();
      emit('tick');
      setTop(step * w * 0.6, 0, 0);
      void top.offsetWidth; // start the slide-in from the other side
      setTop(0, 1, 260);
      await wait(260);
      switching = false;
    };
    counter.addEventListener('click', (e) => { e.stopPropagation(); selectPlayer(1); });
    // optional 🎧 at the end of the controls row: the same shared Listen player as the pc-listen widget (#1661),
    // started by this widget (the agent authorizes a media widget only with its "listen" option on) and kept
    // across pages only with its own keepPlaying option. Outside .vol so a narrow card (which hides the volume
    // row) still shows it
    let listenParts = null;
    if (o.listen === true && widgetKey) {
      listenParts = listenToggleButton(widgetKey, o, box, true, () => emit('state'), { canSilence: true });
      listenParts.toggle.classList.add('m-listen');
      q('.m-controls').appendChild(listenParts.toggle);
    }
    // optional synced lyric line under the title (#945 follow-up): the same agent lookup the lyrics widget
    // uses (authorized for a media widget only with this option on), showing just the line being sung
    const lyricEl = o.lyrics === true ? q('.m-lyric') : null;
    let lyricLines = [];
    let lyricTrack = '';
    const lyricFetcher = lyricEl ? createLyricFetcher(`widget=${encodeURIComponent(widgetKey)}`, true) : null;
    const paintLyric = (m) => {
      if (!lyricEl) return;
      const at = lyricLines.length && m ? lyricAt(lyricLines, mediaPosMs(m)) : -1;
      const line = at >= 0 ? lyricLines[at].text : '';
      lyricEl.hidden = !line;
      if (line) { if (lyricEl.textContent !== line) lyricEl.textContent = line; }
      else if (lyricEl.textContent) lyricEl.textContent = '';
    };
    // timed lines only: a plain-lyrics first line is not "the line being sung", so it stays hidden here
    const fetchLyrics = async (m) => {
      if (!lyricFetcher) return;
      const key = lyricKeyOf(m);
      if (key !== lyricTrack) {
        // a new song: drop the previous song's lines before awaiting its lookup, so a delayed answer cannot
        // repaint them at this song's position (the fetcher clears its own copy, this widget held another)
        lyricTrack = key;
        lyricLines = [];
        paintLyric(m);
      }
      const snap = await lyricFetcher.load(m);
      if (key !== lyricKeyOf(current())) return; // a newer track superseded this lookup while it was in flight
      lyricLines = snap.status === 'ok' && !snap.instrumental ? snap.lines : [];
      paintLyric(current());
    };
    let swipe = null;
    top.addEventListener('pointerdown', (e) => { if (!switching) swipe = { x: e.clientX, y: e.clientY, id: e.pointerId, dragging: false }; });
    top.addEventListener('pointermove', (e) => {
      const m = current();
      if (!swipe || swipe.id !== e.pointerId || !perApp || !(m?.players > 1) || m?.phone) return;
      const dx = e.clientX - swipe.x, dy = e.clientY - swipe.y;
      if (!swipe.dragging && Math.abs(dx) > 8 && Math.abs(dx) > Math.abs(dy)) swipe.dragging = true;
      if (swipe.dragging) setTop(dx, Math.max(.35, 1 - Math.abs(dx) / 300), 0);
    });
    top.addEventListener('pointerup', (e) => {
      if (!swipe || swipe.id !== e.pointerId) return;
      const dx = e.clientX - swipe.x, dy = e.clientY - swipe.y;
      swipe = null;
      if (Math.abs(dx) > 40 && Math.abs(dx) > Math.abs(dy) * 1.5) selectPlayer(dx < 0 ? 1 : -1);
      else setTop(0, 1, 220); // not far enough: spring back
    });
    top.addEventListener('pointercancel', () => { swipe = null; setTop(0, 1, 220); });
    // both the computer and the phone play: a two-sided switch shows which one the widget follows
    q('.m-swap').addEventListener('click', () => { haptic(); setMediaChoice(resolved().swapPhone ? 'mac' : 'phone', widgetKey); });
    // tapping the album cover while showing a phone player opens that player so the user can change playlists
    const artWrap = q('.art-wrap');
    let artTap = null;
    artWrap.addEventListener('pointerdown', (e) => { artTap = { x: e.clientX, y: e.clientY, id: e.pointerId }; });
    artWrap.addEventListener('pointercancel', () => { artTap = null; });
    artWrap.addEventListener('pointerup', (e) => {
      if (!artTap || artTap.id !== e.pointerId) return;
      const dx = Math.abs(e.clientX - artTap.x), dy = Math.abs(e.clientY - artTap.y);
      artTap = null;
      if (dx > 10 || dy > 10) return;
      const sw = resolved(), m = sw.media;
      if (!(m?.phone || source === 'phone' || sw.swapPhone)) return;
      const pkg = m?.phone ? (m.pkg || '') : (phoneMediaPlayers().find((p) => p.selected)?.pkg || '');
      if (!pkg) return;
      e.stopPropagation();
      haptic();
      openPhoneMediaPlayer(pkg);
    });
    const playersBar = q('.m-phone-players');
    let playersSig = '';
    // Hold an icon (300 ms on touch, or hold / drag on mouse) and slide sideways to reorder the phone player bar.
    let playerDrag = null; // { id, btn, x, y, armed, origOrder, timer }
    let suppressPlayerClick = false;
    const onWindowReleasePending = (e) => {
      if (!playerDrag || playerDrag.armed) return;
      if (e.type === 'blur' || e.pointerId === playerDrag.id) cancelPlayerDrag(false);
    };
    const detachPendingRelease = () => {
      window.removeEventListener('pointerup', onWindowReleasePending, true);
      window.removeEventListener('pointercancel', onWindowReleasePending, true);
      window.removeEventListener('blur', onWindowReleasePending);
    };
    const cancelPlayerDrag = (restore = true) => {
      detachPendingRelease();
      if (!playerDrag) return;
      const d = playerDrag;
      playerDrag = null;
      clearTimeout(d.timer);
      if (d.armed) {
        playersBar.classList.remove('reordering');
        d.btn.classList.remove('dragging');
        if (restore) {
          const byPkg = new Map([...playersBar.querySelectorAll('.m-pbtn')].map((el) => [el.dataset.pkg, el]));
          const restored = d.origOrder.map((pkg) => byPkg.get(pkg)).filter(Boolean);
          if (restored.length) playersBar.replaceChildren(...restored);
        }
      }
    };
    const armPlayerDrag = () => {
      if (!playerDrag || playerDrag.armed) return;
      if (!playersBar.isConnected || !playerDrag.btn.isConnected || playersBar.querySelectorAll('.m-pbtn').length < 2) {
        cancelPlayerDrag(false);
        return;
      }
      detachPendingRelease();
      playerDrag.armed = true;
      playersBar.classList.add('reordering');
      playerDrag.btn.classList.add('dragging');
      haptic();
      try { playersBar.setPointerCapture(playerDrag.id); } catch (_) {}
    };
    const moveDraggedPlayer = (clientX) => {
      if (!playerDrag?.armed) return;
      const btn = playerDrag.btn;
      const others = [...playersBar.querySelectorAll('.m-pbtn')].filter((el) => el !== btn);
      if (!others.length) return;
      const rtl = getComputedStyle(playersBar).direction === 'rtl';
      let before = null;
      for (const el of others) {
        const r = el.getBoundingClientRect();
        const mid = r.left + r.width / 2;
        if (rtl ? clientX > mid : clientX < mid) { before = el; break; }
      }
      if (before) {
        if (btn.nextSibling !== before) { playersBar.insertBefore(btn, before); haptic(); }
      } else if (btn.nextSibling !== null) {
        playersBar.append(btn);
        haptic();
      }
    };
    playersBar.addEventListener('contextmenu', (e) => { e.preventDefault(); });
    playersBar.addEventListener('keydown', () => { suppressPlayerClick = false; });
    playersBar.addEventListener('pointerdown', (e) => {
      suppressPlayerClick = false;
      if (e.pointerType === 'mouse' && e.button !== 0) return;
      if (playerDrag?.armed) return;
      const btn = e.target.closest?.('.m-pbtn');
      if (!btn || !playersBar.contains(btn)) return;
      cancelPlayerDrag(false);
      const origOrder = [...playersBar.querySelectorAll('.m-pbtn')].map((el) => el.dataset.pkg);
      if (origOrder.length < 2) return;
      playerDrag = { id: e.pointerId, btn, x: e.clientX, y: e.clientY, armed: false, origOrder, timer: 0 };
      // Catch releases outside the bar (e.g. mouse leaving before arming) so the hold timer never arms after release.
      window.addEventListener('pointerup', onWindowReleasePending, true);
      window.addEventListener('pointercancel', onWindowReleasePending, true);
      window.addEventListener('blur', onWindowReleasePending);
      playerDrag.timer = setTimeout(armPlayerDrag, HOLD_MS);
    });
    playersBar.addEventListener('pointermove', (e) => {
      if (!playerDrag || e.pointerId !== playerDrag.id) return;
      if (playerDrag.armed) { moveDraggedPlayer(e.clientX); return; }
      const dx = Math.abs(e.clientX - playerDrag.x), dy = Math.abs(e.clientY - playerDrag.y);
      if (e.pointerType === 'mouse' && dx > 6 && dx >= dy) {
        clearTimeout(playerDrag.timer);
        armPlayerDrag();
        moveDraggedPlayer(e.clientX);
        return;
      }
      if (dx > HOLD_SLOP || dy > HOLD_SLOP) cancelPlayerDrag(false);
    });
    playersBar.addEventListener('pointerup', (e) => {
      if (!playerDrag || e.pointerId !== playerDrag.id) return;
      detachPendingRelease();
      const d = playerDrag;
      playerDrag = null;
      clearTimeout(d.timer);
      if (!d.armed) return;
      suppressPlayerClick = true;
      playersBar.classList.remove('reordering');
      d.btn.classList.remove('dragging');
      try { if (playersBar.hasPointerCapture?.(d.id)) playersBar.releasePointerCapture(d.id); } catch (_) {}
      const nextOrder = [...playersBar.querySelectorAll('.m-pbtn')].map((el) => el.dataset.pkg);
      const changed = nextOrder.length === d.origOrder.length && nextOrder.some((pkg, i) => pkg !== d.origOrder[i]);
      if (changed) {
        haptic();
        playersSig = '';
        setPhoneMediaPlayerOrder(nextOrder);
        emit('state');
      }
    });
    playersBar.addEventListener('pointercancel', (e) => {
      if (playerDrag && e.pointerId === playerDrag.id) cancelPlayerDrag(true);
    });
    playersBar.addEventListener('lostpointercapture', (e) => {
      // Ignore lostpointercapture bubbling up from the child icon button when capture transfers to playersBar.
      if (e.target === playersBar && playerDrag?.armed && e.pointerId === playerDrag.id) cancelPlayerDrag(true);
    });
    playersBar.addEventListener('touchmove', (e) => {
      if (playerDrag?.armed && e.cancelable) e.preventDefault();
    }, { passive: false });
    const renderPhonePlayers = (sw, m) => {
      if (playerDrag?.armed) return;
      const players = source === 'pc' ? [] : phoneMediaPlayers();
      const show = players.length > 0 && (source === 'phone' || sw.swapPhone);
      playersBar.hidden = !show;
      if (!show) return;
      const activePkg = m?.phone && m.pkg ? m.pkg : (players.find((p) => p.selected)?.pkg || '');
      const sig = players.map((p) => `${p.pkg}:${p.pkg === activePkg ? 1 : 0}:${p.pinned ? 1 : 0}:${p.playing ? 1 : 0}`).join('|');
      if (sig === playersSig) return;
      playersSig = sig;
      playersBar.replaceChildren(...players.map((p) => {
        const b = h('button', 'm-pbtn');
        b.type = 'button';
        b.dataset.pkg = p.pkg;
        b.setAttribute('aria-label', p.name);
        b.title = p.name;
        const isSelected = p.pkg === activePkg;
        b.classList.toggle('active', isSelected);
        b.classList.toggle('pinned', !!p.pinned);
        b.classList.toggle('playing', !!p.playing);
        b.setAttribute('aria-pressed', String(isSelected));
        const ico = phoneMediaPlayerIcon(p.pkg);
        if (ico) {
          const im = h('img', 'm-pbtn-img');
          im.src = ico;
          im.alt = '';
          im.draggable = false;
          b.append(im);
        } else {
          const tx = h('span', 'm-pbtn-txt');
          tx.textContent = (p.name || '?').slice(0, 1).toUpperCase();
          b.append(tx);
        }
        b.addEventListener('click', (e) => {
          e.stopPropagation();
          if (suppressPlayerClick) { suppressPlayerClick = false; e.preventDefault(); return; }
          haptic();
          selectPhoneMediaPlayer(p.pkg);
          if (source === 'auto' || source === 'auto-phone') setMediaChoice('phone', widgetKey);
          else emit('state');
        });
        return b;
      }));
    };
    // The position bar is a slider. Holding it (touch, mouse) or moving it with the arrow keys shows a bubble with the time
    // the song will continue from; it seeks on release, not while moving. Meanwhile the once-a-second state and the 250 ms
    // refresh leave the bar alone (see update()).
    const bar = q('.bar'), tip = q('.scrub-tip');
    let scrub = null, seekTimer = 0, ariaSec = -1; // scrub: { id, ms, key } while held
    const canScrub = (m = current()) => !!(m && m.durMs > 0 && m.canSeek);
    // which song a held bar belongs to: a different one underneath (next track) cancels the scrub instead of seeking it
    const trackKey = (m = current()) => (m ? [m.phone ? 'phone' : 'computer', m.app, m.title, m.durMs].join('\n') : ''); // the source too: a pending seek must not follow a switch to the other one
    const paintAria = (ms) => {
      bar.setAttribute('aria-valuenow', Math.round(ms / 1000));
      bar.setAttribute('aria-valuetext', fmtTime(ms));
    };
    const nowMs = (m = current()) => mediaPosMs(m);
    const msFrom = (clientX, m = current()) => {
      const r = bar.getBoundingClientRect();
      return Math.round(Math.min(1, Math.max(0, (clientX - r.left) / r.width)) * m.durMs);
    };
    const paintScrub = (ms, m = current()) => {
      const pct = (ms / m.durMs) * 100;
      q('.fill').style.width = pct + '%';
      q('.m-pos').textContent = tip.textContent = fmtTime(ms);
      bar.style.setProperty('--tip', pct + '%');
      paintAria(ms);
    };
    const endScrub = (commit) => {
      clearTimeout(seekTimer);
      if (!scrub) return;
      const { key } = scrub;
      // whole milliseconds: the agent refuses a fraction, and a time counted on from the playing song has one
      const ms = Math.round(scrub.ms);
      scrub = null;
      bar.classList.remove('scrubbing');
      const m = current();
      if (!commit || !canScrub(m) || key !== trackKey(m)) return; // checked again: the song may have changed since it was held
      haptic();
      // the bar stays where it was put until the agent has caught up: its next samples still hold the old position (and
      // a play/pause hold that is still pending ends at this position, not at the one reported before the seek)
      seekMedia(ms, m);
      if (m.phone) phoneMediaControl('seek', ms);
      else api('/media/seek?ms=' + ms, 'POST').catch(() => {});
    };
    const startScrub = (id, ms, m = current()) => { scrub = { id, ms, key: trackKey(m) }; bar.classList.add('scrubbing'); paintScrub(ms, m); };
    const dropBar = holdDrag(bar, {
      start: (x) => {
        const m = current();
        if (!canScrub(m)) return false;
        clearTimeout(seekTimer);
        startScrub(0, msFrom(x, m), m);
      },
      move: (x) => { const m = current(); if (scrub && m) { scrub.ms = msFrom(x, m); paintScrub(scrub.ms, m); } },
      end: () => endScrub(true),
      cancel: () => endScrub(false),
    });
    bar.addEventListener('keydown', (e) => {
      const step = { ArrowRight: 5000, ArrowUp: 5000, ArrowLeft: -5000, ArrowDown: -5000, PageUp: 30000, PageDown: -30000 }[e.key];
      if (step === undefined && e.key !== 'Home' && e.key !== 'End') return;
      const m = current();
      if (!canScrub(m)) return;
      e.preventDefault();
      const base = scrub ? scrub.ms : nowMs(m);
      const ms = e.key === 'Home' ? 0 : e.key === 'End' ? Math.max(0, m.durMs - 1000) : Math.min(m.durMs, Math.max(0, base + step));
      startScrub(-1, ms, m);
      clearTimeout(seekTimer);
      seekTimer = setTimeout(() => endScrub(true), 350); // a run of key presses seeks once
    });
    // optional skip buttons (#945): the bar's arrow-key steps as tap targets, clamped to the track
    let skipBtns = [];
    if (o.skipButtons === true) {
      const row = h('div', 'm-skips');
      for (const sec of [-30, -10, 10, 30]) {
        const label = `${sec > 0 ? '+' : '−'}${Math.abs(sec)}s`;
        const b = h('button', 'm-skip', label);
        b.type = 'button';
        b.setAttribute('aria-label', label);
        b.addEventListener('click', (e) => {
          e.stopPropagation();
          const m = current();
          if (!canScrub(m)) return;
          endScrub(false);   // a queued arrow-key seek must not land after this one
          const ms = Math.min(m.durMs, Math.max(0, Math.round(nowMs(m) + sec * 1000)));
          haptic();
          seekMedia(ms, m);
          if (m.phone) phoneMediaControl('seek', ms);
          else api('/media/seek?ms=' + ms, 'POST').catch(() => {});
        });
        skipBtns.push(b);
        row.append(b);
      }
      q('.m-progress').after(row);
    }
    const paintVol = (v) => { vol.style.setProperty('--p', v + '%'); q('.vol-val').textContent = v; };
    let volSend = null, prevVolSend = null;
    const cancelVolumeDrag = () => {
      clearTimeout(volTimer);
      volSend = null;
      if (prevVolSend) { const f = prevVolSend; prevVolSend = null; f(); }
      clearTimeout(volumeRelease);
      setVolDragging(vol, false);
    };
    vol.addEventListener('input', () => {
      clearTimeout(volumeRelease);
      setVolDragging(vol, true);
      paintVol(vol.value);
      clearTimeout(volTimer);
      const sw = resolved(), m = sw.media;
      const toPhone = usePhoneVolume(sw, m), level = vol.value, player = m?.app ?? ''; // bound to what the slider showed when it moved
      volSend = () => {
        volSend = null;
        const curSw = resolved(), cur = curSw.media;
        const curPhone = usePhoneVolume(curSw, cur);
        if (curPhone !== toPhone) return; // the source changed meanwhile: this level was not meant for the other device
        // the computer player changed meanwhile (Chrome -> Spotify): this level was meant for the one shown, not the new one
        if (perApp && !toPhone && (cur?.app ?? '') !== player) return; // only an app-volume write is tied to the player; a master write is not
        prevVolSend = null;
        if (toPhone) phoneVolume(Number(level)); else api((perApp ? '/media/volume' : '/volume') + '?level=' + level, 'POST').catch(() => {});
      };
      volTimer = setTimeout(volSend, 120);
    });
    const releaseVolumeDrag = () => {
      clearTimeout(volumeRelease);
      volumeRelease = setTimeout(() => setVolDragging(vol, false), 600);
    };
    // 'change' only comes when the drag ends on another value than it began on: a drag that ends where it began must
    // release on the lift as well, or the slider stops following the computer's volume and no swipe wraps any more
    vol.addEventListener('change', releaseVolumeDrag);
    vol.addEventListener('pointerup', releaseVolumeDrag);
    vol.addEventListener('touchend', releaseVolumeDrag);
    // a new press within the release delay keeps the drag until that press lifts
    const holdVolumeDrag = () => clearTimeout(volumeRelease);
    vol.addEventListener('pointerdown', holdVolumeDrag);
    vol.addEventListener('touchstart', holdVolumeDrag, { passive: true });
    vol.addEventListener('pointercancel', cancelVolumeDrag);
    // Touch and mouse reach the slider through a cover over it, held like the position bar (#881); the slider itself
    // keeps the keyboard. The cover sets the slider and fires its own input / change events, so the code above runs.
    const volAt = (x) => {
      const r = vol.getBoundingClientRect(), thumb = 16;
      const f = Math.min(1, Math.max(0, (x - r.left - thumb / 2) / Math.max(1, r.width - thumb)));
      vol.value = String(Math.round(f * 100));
      vol.dispatchEvent(new Event('input', { bubbles: true }));
    };
    const dropVol = holdDrag(q('.vol-guard'), {
      instant: true,
      start: (x) => { if (vol.closest('.volume-unavailable')) return false; const pending = volSend; volAt(x); prevVolSend = pending; },
      move: volAt,
      end: () => vol.dispatchEvent(new Event('change', { bubbles: true })),
      cancel: cancelVolumeDrag,
    });
    q('.mute').addEventListener('click', async () => {
      haptic();
      if (usePhoneVolume()) { phoneMute(); setTimeout(() => emit('state'), 150); return; } // the phone's own media volume
      const cur = D.state?.mediaAudio || D.state?.audio;
      if (!cur || cur.canControl === false) return;
      try {
        const gen = stateGen;
        const a = await api(perApp ? '/media/volume?op=mute' : '/volume?op=mute', 'POST');
        if (stateGen !== gen) return; // a newer state replaced the player this mute was for: its reply is not this widget's
        if (!a || typeof a !== 'object') return; // done, but the computer could not read it back: the next state frame says
        if (!perApp) D.state.audio = a; // a master mute says nothing about the app's own volume
        else if (a.perApp) D.state.mediaAudio = a;
        else { D.state.mediaAudio = null; D.state.audio = a; } // the app had no session: the endpoint used master
        emit('state');
      } catch (_) {}
    });

    return {
      update(kind) {
        const sw = resolved();
        const m = sw.media;
        if (scrub && scrub.key !== trackKey(m)) endScrub(false); // the song changed under the finger
        if (kind === 'fast') {
          if (!m || scrub) return; // while the bar is held it shows the chosen time, not the song's
          if (m.durMs > 0) {
            const pos = mediaPosMs(m);
            // to the next whole pixel: four times a second a hair's breadth would lay the page out for nothing to see
            const px = boxOf(q('.bar'))[0], at = pos / m.durMs, width = +((px ? Math.round(at * px) / px : at) * 100).toFixed(2) + '%';
            if (q('.fill').style.width !== width) q('.fill').style.width = width;
            setText(q('.m-pos'), fmtTime(pos));
            if (Math.floor(pos / 1000) !== ariaSec) { ariaSec = Math.floor(pos / 1000); paintAria(pos); } // once a second, not every 250 ms
            paintLyric(m);
          } else if (m.app === 'Internet Radio') {
            const pos = mediaPosMs(m);
            q('.fill').style.width = m.playing ? '100%' : '0';
            setText(q('.m-pos'), fmtTime(pos));
          }
          return;
        }
        askWhile(!!m && m.playing === true && !m.idle && (!!m.phone || online !== false));
        if (kind === 'state') stateGen++;
        if (listenParts) deckState().then((data) => listenParts.render(data)).catch(() => {});
        if (lyricEl) { fetchLyrics(m); paintLyric(m); }
        const usePhoneAudio = usePhoneVolume(sw, m);
        // a player elsewhere (Kodi) has no volume here: the row that follows the player is off, the computer's own row stays
        const a = usePhoneAudio ? phoneAudio() : perApp && m?.readOnly ? null : (perApp ? (D.state?.mediaAudio || D.state?.audio) : D.state?.audio); // the row follows the song shown: the app's own volume only when opted in
        vol.disabled = (!a || a.canControl === false);
        box.classList.toggle('volume-unavailable', (!a || a.canControl === false));
        q('.mute').disabled = (!a || a.canControl === false);
        for (const b of skipBtns) b.disabled = !canScrub(m);
        box.classList.toggle('muted-on', !!a?.muted);
        if (a) {
          if (!volDragging) { vol.value = a.volume; paintVol(a.volume); }
        } else q('.vol-val').textContent = 'n/a';
        box.classList.toggle('idle', !m || !!m.idle);
        for (const b of mediaBtns) b.disabled = m?.readOnly === true; // shown only (Kodi): the agent takes no command for it
        // a player that gives no length (Firefox's own MPRIS player on Linux, #932): an empty bar and no times, not a
        // "0:00 / 0:00" that reads as the start of the video; a radio stream keeps its LIVE
        box.classList.toggle('no-length', !!m && !(m.durMs > 0) && m.app !== 'Internet Radio');
        box.classList.toggle('phone-song', !!m?.phone || source === 'phone' || sw.swapPhone); // phone-only / phone tracks need no computer: the offline message stays off
        q('.m-swap').hidden = !sw.swapOn; // while the phone has a song in an Auto mode, also when the computer shows nothing
        q('.m-swap').classList.toggle('phone', sw.swapPhone);
        renderPhonePlayers(sw, m);
        const canOpenArt = !!(m?.phone && m.pkg) || ((source === 'phone' || sw.swapPhone) && phoneMediaPlayers().some((p) => p.selected));
        artWrap.classList.toggle('art-openable', canOpenArt);
        if (!m) {
          endScrub(false);
          box.classList.remove('playing');
          q('.m-app-name').textContent = tp('Media');
          counter.textContent = '';
          counter.hidden = true;
          top.style.touchAction = '';
          sourceIcon.replaceChildren();
          showTitle(t('w.nothingPlaying'));
          q('.m-artist').textContent = t('w.pressToResume');
          q('.fill').style.width = '0';
          q('.m-pos').textContent = q('.m-dur').textContent = '0:00';
          ariaSec = -1; paintAria(0); bar.setAttribute('aria-disabled', 'true');
          if (artKey !== '') { artKey = ''; img.classList.remove('on'); setArtColor(null); }
          return;
        }
        box.classList.toggle('playing', m.playing);
        q('.m-app-name').textContent = m.app || tp('Media');
        const canSwitch = perApp && !m.phone && m.players > 1;
        counter.textContent = canSwitch ? `‹ ${(m.playerIndex || 0) + 1} / ${m.players} ›` : '';
        counter.hidden = !canSwitch;
        top.style.touchAction = canSwitch ? 'pan-y' : '';
        sourceIcon.innerHTML = sourceIcons[m.app] || '';
        showTitle(m.idle ? t('w.nothingPlaying') : (m.title || tp('Unknown track')));
        q('.m-artist').textContent = m.idle ? t('w.pressToResume') : ([m.artist, m.album].filter(Boolean).join(' · ') || '—');
        if (m.app === 'Internet Radio' && !(m.durMs > 0)) {
          q('.fill').style.width = m.playing ? '100%' : '0';
          q('.m-pos').textContent = fmtTime(m.posMs || 0);
          q('.m-dur').textContent = m.playing ? tp('LIVE') : '0:00';
        } else {
          q('.m-dur').textContent = fmtTime(m.durMs);
          if (!(m.durMs > 0)) { q('.fill').style.width = '0'; q('.m-pos').textContent = '0:00'; } // nothing left from the song before
        }
        // the slider's range and value for assistive technology (its maximum defaults to 100 without this)
        if (m.durMs > 0) {
          bar.setAttribute('aria-valuemax', Math.max(1, Math.round(m.durMs / 1000)));
          bar.setAttribute('aria-disabled', String(!m.canSeek));
          if (!scrub) {
            const pos = nowMs(m);
            q('.fill').style.width = (pos / m.durMs) * 100 + '%';
            q('.m-pos').textContent = fmtTime(pos);
            ariaSec = Math.floor(pos / 1000);
            paintAria(pos);
          }
        } else {
          // no known length (a live stream): no range to move on, and nothing left over from the song before
          bar.setAttribute('aria-valuemax', '0');
          bar.setAttribute('aria-disabled', 'true');
          ariaSec = -1; paintAria(0);
        }
        const nextArtKey = m.artId ? `${m.phone ? 'p' : 'c'}:${m.artId}` : '';
        if (nextArtKey !== artKey) {
          artKey = nextArtKey;
          const phoneArt = m.artId && m.phone ? phoneMediaArt(m.artId) : '';
          if (phoneArt || (m.artId && !m.phone)) img.src = phoneArt || `${API}/art?id=${m.artId}`;
          else { img.classList.remove('on'); setArtColor(null); }
        }
      },
      destroy() { clearTimeout(letGo); artKey = ''; showTitle.stop(); releaseArt(img); dropBar(); dropVol(); endScrub(false); cancelVolumeDrag(); cancelPlayerDrag(false); listenParts?.destroy(); lyricFetcher?.invalidate(); },
    };
  },
};

function networkScaleFloor(kilobytesPerSec) {
  // The setting is stored in decimal KB/s regardless of the display units. Zero leaves the scale automatic.
  const bps = Number.isFinite(kilobytesPerSec) ? kilobytesPerSec * 1000 : 0;
  return Number.isFinite(bps) && bps > 0 ? bps : 0;
}

function metricLabel(m, key = 'label') {
  return tp(m[key]) + (m.suffix || '');
}

W.stat = {
  needs: ['state'],
  create(box, { o }) {
    const m = metricOf(o.metric, o) || METRICS.cpu;
    const floor = m.rate ? networkScaleFloor(o.netMinKBps) : 0;
    const ram = o.metric === 'ram';
    if (ram) box.classList.add('stat-ram');
    let c = color(m.color);
    box.style.setProperty('--c', c);
    const canvas = h('canvas');
    const lbl = h('div', 't-label', metricLabel(m));
    const val = h('b', null, '—'), unit = h('small'), sub = h('div', 't-sub', ' ');
    box.append(canvas, lbl, h('div', 't-val', val, unit), sub);
    // "Show the model and more sensors": a CPU or GPU tile carries the model in the label, so the line below can hold
    // the sensors; the GPU tile has a second line for memory and clock. Off, the tile is the plain one. The metric is
    // the one the tile shows: CPU too when none is set, as in METRICS' fallback above.
    const shown = METRICS[o.metric] ? o.metric : 'cpu';
    const cpuTile = o.details === true && shown === 'cpu', gpuTile = o.details === true && shown === 'gpu';
    if (cpuTile || gpuTile) box.classList.add('stat-named');
    const sub2 = gpuTile ? h('div', 't-sub t-sub2', ' ') : null;
    if (sub2) box.append(sub2);
    if (o.metric === 'cpu') bindCpuDetails(box);
    else if (ram) bindProcessLink(box, 'mem');
    return {
      theme() { c = color(m.color); box.style.setProperty('--c', c); },
      update() {
        const s = D.state;
        if (!s) return;
        const load = m.pct?.(s);
        const [v, u] = ram ? [load == null ? '—' : String(Math.round(load)), tp('%')] : metricText(m, s);
        setText(val, v);
        setText(unit, u);
        if (o.metric === 'swap') setText(lbl, load == null ? tp(m.label) : `${tp(m.label)} (${Math.round(load)}%)`);
        else if (['disk', 'diskread', 'diskwrite', 'disktemp'].includes(o.metric)) { const name = m.title(s); setText(lbl, name ? `${tp(m.label)} · ${name}` : tp(m.label)); }
        else if (o.metric === 'sensor') setText(lbl, m.title(s) || tp(m.label)); // the sensor's own name says it all
        let line = m.sub?.(s);
        if (cpuTile) {
          const name = cpuModel(s.pc?.cpuName);
          setText(lbl, name ? `${tp(m.label)} · ${name}` : tp(m.label));
          line = cpuSensors(s.pc); // without sensors the line stays empty: the name is in the label already
        } else if (gpuTile) {
          const g = s.pc?.gpu;
          const name = g?.name ? shortGpu(g.name).replace(/^GeForce\s+/i, '') : '';
          setText(lbl, name ? `${tp(m.label)} · ${name}` : tp(m.label));
          const sensors = [g?.temp != null ? degText(g.temp) : null, gpuPower(g), gpuFan(g)].filter(Boolean);
          if (g && sensors.length) line = sensors.join(' · ');
          // without any sensor the first line keeps METRICS' fallback, which already names the memory (Apple GPUs)
          const mem = sensors.length ? gpuMem(g) : null;
          const more = [mem ? `${r1(mem.used)}/${Math.round(mem.total)} ${tp('GB')}` : null,
            g?.clock != null ? `${Math.round(g.clock)} MHz` : null].filter(Boolean);
          setBdi(sub2, more.join(' · ') || ' ');
        }
        setBdi(sub, line || ' ');
        chart(canvas, [{ data: hist[m.hist || o.metric] || (m.hist ? [] : hist.cpu), color: c, max: Math.max(floor, m.max(s)) }]);
      },
    };
  },
};

W.gauge = {
  needs: ['state'],
  create(box, { o }) {
    const m = metricOf(o.metric, o) || METRICS.cpu;
    box.style.setProperty('--q', color(m.color));
    const dial = h('div', 'g-dial'), pct = h('div', 'g-val'), sub = h('div', 'g-sub'), lbl = h('div', 'g-label', metricLabel(m));
    box.append(dial, lbl, sub);
    dial.append(pct);
    if (o.metric === 'cpu') bindCpuDetails(box);
    else if (o.metric === 'ram') bindProcessLink(box, 'mem');
    let svg = null, ring = '';
    return {
      theme() { box.style.setProperty('--q', color(m.color)); },
      update() {
        const s = D.state;
        if (!s) return;
        const raw = m.pct ? m.pct(s) : m.val(s);
        const p = raw == null ? 0 : (raw / (m.pct ? 100 : m.max(s))) * 100;
        const warn = m.highIsGood ? '' : m.hot ? (raw > m.hot[1] ? 'var(--err)' : raw > m.hot[0] ? 'var(--warn)' : '') : (p >= 95 ? 'var(--err)' : p >= 85 ? 'var(--warn)' : '');
        dial.style.setProperty('--qc', warn || 'var(--q)');
        // the ring is rebuilt only when it changes: a state frame arrives every second, and most leave it as it was
        const next = ringSvg(p);
        if (next !== ring) {
          if (svg) svg.remove();
          dial.insertAdjacentHTML('afterbegin', next);
          svg = dial.firstElementChild;
          ring = next;
        }
        const [v, u] = metricText(m, s);
        if (pct.pbText !== v + '|' + u) { pct.pbText = v + '|' + u; pct.replaceChildren(v, h('small', null, u)); if (o.metric === 'sensor') pct.classList.toggle('g-long', (v + u).length > 5); }
        if (o.metric === 'disk' || o.metric === 'disktemp') { const name = m.title(s); setText(lbl, name ? `${tp(m.label)} · ${name}` : tp(m.label)); }
        else if (o.metric === 'sensor') setText(lbl, m.title(s) || tp(m.label));
        setBdi(sub, m.sub?.(s) || '');
      },
    };
  },
};

W.chart = {
  needs: ['state'],
  create(box, { o }) {
    const requested = Array.isArray(o.metrics) && o.metrics.length ? o.metrics : ['cpu'];
    const known = k => Object.prototype.hasOwnProperty.call(METRICS, k);
    const keys = requested.filter(known);
    const missing = [...new Set(requested.filter(k => typeof k === 'string' && !known(k)))].join(', ');
    if (!keys.length) keys.push('cpu');
    const metrics = Object.fromEntries(keys.map((k) => [k, metricOf(k, o)]));
    const single = keys.length === 1 ? metrics[keys[0]] : null;
    const isNet = keys.every((k) => k === 'down' || k === 'up');
    const floor = networkScaleFloor(o.netMinKBps);
    const hideTitle = o.hideTitle === true;
    // a title of your own (#2617): with several chart widgets for different drives or sensors the metric names
    // alone do not say which is which, so the typed title replaces the computed label; empty keeps it
    const ownTitle = typeof o.title === 'string' && o.title.trim() ? o.title : '';
    const label = ownTitle || (single ? metricLabel(single, 'name') : isNet ? tp('Network') : keys.map((k) => metricLabel(metrics[k], 'name')).join(' · '));
    // a colour of your own for a single-series chart (#2617): two disk or sensor charts can look different;
    // validated as 6-digit hex because chart() appends alpha digits directly to the stroke colour
    const ownColor = single && o.customColor === true
      ? (typeof o.color === 'string' && /^#[0-9a-f]{6}$/i.test(o.color) ? o.color : '#38bdf8') : '';
    const seriesColor = (m) => ownColor || color(m.color);
    box.style.setProperty('--c', seriesColor(single || metrics[keys[0]]));
    const head = hideTitle ? null : h('div', 's-head', h('span', 's-label', label), h('span', 's-name', ''));
    const main = h('div', 's-main');
    const canvas = h('canvas');
    if (head) box.append(head, main, canvas);
    else box.append(main, canvas);
    if (missing) {
      const message = t('w.chartUnknownMetrics', { metrics: missing });
      const note = h('div', 'chart-missing', message);
      note.title = message;
      box.append(note);
    }
    if (keys.includes('cpu')) bindCpuDetails(box);
    else if (keys.includes('ram')) bindProcessLink(box, 'mem');
    return {
      theme() { box.style.setProperty('--c', seriesColor(single || metrics[keys[0]])); },
      update() {
        const s = D.state;
        if (!s) return;
        if (single) {
          const [v, u] = metricText(single, s);
          main.replaceChildren(h('b', null, v), h('small', null, u), h('span', 'chips', single.sub?.(s) ? h('span', 'chip', h('bdi', null, single.sub(s))) : ''));
          if (head) head.lastChild.textContent = single.title?.(s) || '';
        } else {
          const white = document.body.dataset.theme === 'white';
          main.replaceChildren(...keys.map((k, i) => {
            const mm = metrics[k];
            const [v, u] = metricText(mm, s);
            const e = h('span', 'multi', (k === 'down' ? '↓ ' : k === 'up' ? '↑ ' : (k === 'sensor' && mm.title(s) || metricLabel(mm)) + ' '), h('b', null, v + ' ' + u));
            if (white) {
              const dash = whiteChartDash(i);
              const ns = 'http://www.w3.org/2000/svg';
              const swatch = document.createElementNS(ns, 'svg');
              swatch.setAttribute('class', 'chart-swatch');
              swatch.setAttribute('aria-hidden', 'true');
              swatch.setAttribute('viewBox', '0 0 28 8');
              const line = document.createElementNS(ns, 'path');
              line.setAttribute('d', 'M0 4H28');
              line.setAttribute('stroke', color(mm.color));
              line.setAttribute('stroke-width', '2');
              if (dash.length) line.setAttribute('stroke-dasharray', dash.join(' '));
              swatch.append(line);
              e.prepend(swatch);
            } else {
              e.style.color = color(mm.color);
            }
            return e;
          }));
          if (head) {
            head.lastChild.textContent = isNet && s.ping ? tpv('Ping {ms} · loss {loss}%', { ms: s.ping.ms != null ? Math.round(s.ping.ms) + ' ' + tp('ms') : '—', loss: s.ping.lossPct })
              : metrics.pcbattery?.sub(s) || '';
          }
        }
        chart(canvas, keys.map((k) => {
          const m = metrics[k];
          return { data: hist[m.hist || k] || [], color: seriesColor(m), max: Math.max(m.rate ? floor : 0, m.max(s)) };
        }), { grid: true });
      },
    };
  },
};

W.meters = {
  needs: ['state'],
  create(box) {
    box.style.setProperty('--c', cssVar('--ram'));
    const up = h('span', 's-name');
    const gpuPicker = h('select', 'meters-gpu-picker');
    let gpuPickerOptionsKey = null;
    gpuPicker.setAttribute('aria-label', tp('GPU memory card'));
    gpuPicker.addEventListener('click', (event) => event.stopPropagation());
    gpuPicker.addEventListener('change', (event) => {
      event.stopPropagation();
      const gpu = gpusOf(D.state)[Number(gpuPicker.value)];
      if (gpu) store.set('meters-gpu', gpu.name);
      render(D.state?.pc);
    });
    const list = h('div', 'meters');
    const head = h('div', 's-head', h('span', 's-label', t('w.memory')), up);
    head.append(gpuPicker);
    box.append(head, list);
    bindProcessLink(box, 'mem');
    const meter = (name, txt, pct, c) => {
      const e = h('div', 'meter', h('div', 'm-row', h('span', null, name), h('span', null, txt)), h('div', 'track', h('i')));
      e.querySelector('i').style.width = Math.min(100, pct) + '%';
      if (c) e.style.setProperty('--c', c);
      return e;
    };
    let drawn = '';
    const render = (pc) => {
        if (!pc) return;
        const s = pc.uptimeSec, d = Math.floor(s / 86400), hr = Math.floor((s % 86400) / 3600), m = Math.floor((s % 3600) / 60);
        setText(up, tp('Up ') + (d ? t('time.dH', { d, h: hr }) : hr ? t('time.hMin', { h: hr, m }) : t('time.min', { m })));
        const rows = [meter(tp('RAM'), `${r1(pc.ramUsedGb)} / ${Math.round(pc.ramTotalGb)} ${tp('GB')}`, (pc.ramUsedGb / pc.ramTotalGb) * 100)];
        if (pc.swapTotalGb) rows.push(meter(tp('SWAP'), `${swapGb(pc.swapUsedGb)} / ${swapGb(pc.swapTotalGb)} ${tp('GB')}`, (pc.swapUsedGb / pc.swapTotalGb) * 100, cssVar('--swap')));
        const gpus = gpusOf(D.state);
        const storedName = store.get('meters-gpu', null);
        let selectedIndex = gpus.findIndex((gpu) => gpu.name === storedName);
        if (selectedIndex < 0) selectedIndex = Math.max(0, gpus.findIndex((gpu) => /P2200/i.test(gpu.name)));
        if (selectedIndex === 0 && !/P2200/i.test(gpus[0]?.name || '')) {
          const discreteIndex = gpus.findIndex((gpu) => !gpu.integrated);
          if (discreteIndex >= 0) selectedIndex = discreteIndex;
        }
        const optionsKey = JSON.stringify(gpus.map((gpu) => gpu.name));
        if (optionsKey !== gpuPickerOptionsKey) {
          gpuPicker.replaceChildren(...gpus.map((gpu, index) => {
            const option = h('option', null, shortGpu(gpu.name));
            option.value = String(index);
            return option;
          }));
          gpuPickerOptionsKey = optionsKey;
        }
        const pickerHidden = gpus.length < 2;
        if (gpuPicker.hidden !== pickerHidden) gpuPicker.hidden = pickerHidden;
        if (gpus.length && gpuPicker.value !== String(selectedIndex)) gpuPicker.value = String(selectedIndex);
        const selected = gpus[selectedIndex], gpuMemory = gpuMem(selected);
        if (gpuMemory) rows.push(meter(`${gpuMemory.label === 'VRAM' ? 'VRAM' : 'GPU'} · ${shortGpu(selected.name)}`,
          `${r1(gpuMemory.used)} / ${Math.round(gpuMemory.total)} ${tp('GB')}`, (gpuMemory.used / gpuMemory.total) * 100, cssVar('--gpu')));
        const disks = h('div', 'disks', ...(pc.disks || []).map((dk) => meter(dk.name === '/' ? tp('DISK') : dk.name, Math.round((dk.usedGb / dk.totalGb) * 100) + '%', (dk.usedGb / dk.totalGb) * 100, '#94a3b8')));
        const next = [...rows, disks], mark = next.map((e) => e.outerHTML).join('');
        if (mark !== drawn) { drawn = mark; list.replaceChildren(...next); }
    };
    return {
      theme() { box.style.setProperty('--c', cssVar('--ram')); },
      update() {
        render(D.state?.pc);
      },
    };
  },
};

// A token count, short: 1.2M, 3.4k.
const quotaTokens = (n) => n == null ? '—' : n >= 1e6 ? (n / 1e6).toFixed(1) + 'M' : n >= 1e3 ? (n / 1e3).toFixed(1) + 'k' : String(n);
const baseProviderId = (id) => String(id || '').split('@')[0];

// The agent's fixed Copilot errors (QuotaMonitor.Copilot.cs); other providers' errors are shown as they come.
const COPILOT_ERRORS = new Set([
  'Run gh auth login to sign in to GitHub.',
  'GitHub did not report usable Copilot quotas.',
  'GitHub refused the Copilot quota request.',
  'Could not reach GitHub for Copilot quotas.',
]);

// Filter only the card copy. Other widgets (including Quota ring) still see the full feed.
function visibleQuotaLimits(p, hidden) {
  const labels = hidden?.[p.id];
  if (!Array.isArray(labels) || !labels.length || !Array.isArray(p.limits) || !p.limits.length) return p;
  const omit = new Set(labels.filter((s) => typeof s === 'string' && s));
  const limits = p.limits.filter((l) => !omit.has(l.label));
  return { ...p, limits, allLimitsHidden: !limits.length };
}

// A 2×2 card has room for one short name under each ring: 5h, 7d, or the model a window belongs to.
function shortQuotaLabel(label) {
  const s = String(label || '');
  const scoped = /^(.*?) · (.+)$/.exec(s) || /^(.*) \((.+)\)$/.exec(s);
  if (scoped && /hour|day|weekly|session/i.test(scoped[1])) return scoped[2];
  const hours = /^(\d+(?:\.\d+)?)[- ]hour(?: session)?$/i.exec(s);
  if (hours) return hours[1] + 'h';
  if (/^weekly$/i.test(s)) return '7d';
  const days = /^(\d+(?:\.\d+)?)-day$/i.exec(s);
  if (days) return days[1] + 'd';
  return quotaText(s);
}

// ↻ on a Claude card whose numbers are old or that shows an error (#1121): the agent looks at the sign-in and, when a
// request is due, at the usage again now. A healthy card is read every 3 minutes and reaches the panel within one more.
const CLAUDE_OLD_MS = 5 * 60_000;
let claudeReading = false; // one read for every Claude card on the panel, as the agent does it
const claudeCanReread = (p) => baseProviderId(p.id) === 'claude' && (p.source || 'local') === 'local'
  && (claudeReading || !!p.error || !p.updatedAt || clockNow() - p.updatedAt > CLAUDE_OLD_MS);
async function readClaudeAgain() {
  if (claudeReading) return;
  haptic();
  claudeReading = true;
  emit('quotas');
  await refreshQuotas();
  claudeReading = false;
  emit('quotas');
}
function claudeRefreshButton() {
  const button = h('button', 'sl-refresh q-refresh' + (claudeReading ? ' busy' : ''), h('span', null, '↻'));
  button.type = 'button';
  button.disabled = claudeReading;
  button.setAttribute('aria-label', t('w.slack.refresh'));
  button.addEventListener('click', (e) => { e.stopPropagation(); readClaudeAgain(); }); // a tap on the grid turns its page
  return button;
}

// The card of one provider, shared by the quotas and CodexBar widgets in both layouts: the layout only changes how the
// cards are placed, not what a card looks like.
function quotaCard(p, { flex, sessionDetails, showRemaining = false, shortLabels = false }) {
  const limits = Array.isArray(p.limits) ? p.limits : [];
  const st = Q_STYLE[baseProviderId(p.id)] || { color: '#94a3b8', logo: '●' };
  const card = h('div', 'q-card' + (limits.length >= 4 ? ' q-card-compact' : '') + (shortLabels ? ' q-short' : ''));
  card.style.setProperty('--q', document.body.dataset.theme === 'white' ? st.light || 'var(--muted)' : st.color);
  if (flex) card.style.flex = flex;
  if (p.allLimitsHidden) {
    card.append(h('div', 'q-head', h('span', 'q-name', p.name)),
      h('div', 'q-hidden-note', t('w.quotas.allHidden')));
    return card;
  }
  card.appendChild(h('div', 'q-head', h('span', 'q-logo', providerLogo(st)), h('span', 'q-name', p.name), h('span', 'q-plan', p.id === 'ollama' ? quotaText(p.plan) : p.plan),
    p.updatedAt ? h('span', 'q-upd', fmtDur(clockNow() - p.updatedAt) + ' ago') : null,
    claudeCanReread(p) ? claudeRefreshButton() : null));
  const compact = limits.length >= 4;
  const rings = h('div', 'q-rings' + (compact ? ' q-rings-grid' : ''));
  rings.style.setProperty('--n', String(Math.max(1, limits.length)));
  for (const l of limits) {
    const pace = paceInfo(l);
    const remPct = Math.max(0, Math.min(100, 100 - l.percent));
    const shownPct = showRemaining ? remPct : l.percent;
    const pacePos = pace?.elapsed != null ? (showRemaining ? 1 - pace.elapsed : pace.elapsed) : undefined;
    const dial = h('div', 'q-dial');
    if (l.percent >= 95 || l.severity === 'critical') dial.style.setProperty('--qc', 'var(--err)');
    else if (l.percent >= 80 || l.severity === 'warning') dial.style.setProperty('--qc', 'var(--warn)');
    dial.innerHTML = ringSvg(shownPct, pacePos); // numbers only
    dial.appendChild(h('div', 'q-pct', String(Math.round(shownPct)), h('small', null, '%')));
    const fullLabel = quotaText(l.label);
    const label = h('div', 'q-label', shortLabels ? shortQuotaLabel(l.label) : fullLabel);
    if (shortLabels) { label.setAttribute('role', 'img'); label.setAttribute('aria-label', fullLabel); } // a plain div takes no name
    rings.appendChild(h('div', 'q-ring', dial, h('div', 'q-meta', label, p.id === 'codex' || showRemaining ? h('div', 'q-left', tpv('{n}% left', { n: Math.round(remPct) })) : null, h('div', 'q-reset', fmtReset(l.resetsAt, baseProviderId(p.id) === 'copilot' && p.source === 'local') || quotaText(l.resetDescription) || ''),
      pace ? h('div', 'q-pace ' + pace.cls, pace.text) : null)));
  }
  if (!limits.length) rings.appendChild(h('div', 'q-reset', tp('No data')));
  card.append(rings);
  if (p.id === 'codex' && p.codex && sessionDetails) {
    const c = p.codex;
    const details = h('div', 'q-details');
    if (c.model) details.append(h('div', 'q-detail', h('span', null, tp('Latest local session')), h('strong', null, c.model + (c.effort ? ` · ${c.effort}` : ''))));
    if (c.totalTokens != null) details.append(h('div', 'q-detail', h('span', null, tp('Session tokens')), h('strong', null, quotaTokens(c.totalTokens))));
    if (c.totalInput != null || c.totalOutput != null) details.append(h('div', 'q-detail q-breakdown', tpv('In {in} · Out {out} · Cached {cached} · Reasoning {reasoning}', { in: quotaTokens(c.totalInput), out: quotaTokens(c.totalOutput), cached: quotaTokens(c.totalCached), reasoning: quotaTokens(c.totalReasoning) })));
    if (c.lastInput != null && c.contextWindow) details.append(h('div', 'q-detail q-breakdown', tpv('Last input {n} / {max} context window', { n: quotaTokens(c.lastInput), max: quotaTokens(c.contextWindow) })));
    if (details.childNodes.length) card.append(details);
  }
  card.append(h('div', 'q-foot', h('span', p.extra?.startsWith('Limit reached') ? 'q-alert' : null, quotaText(p.extra) || ''), p.error ? h('span', 'q-err', baseProviderId(p.id) === 'copilot' && COPILOT_ERRORS.has(p.error) ? tp(p.error) : p.error) : h('span')));
  if (p.error) card.classList.add('q-card-error');
  return card;
}

W.quotas = {
  needs: ['quotas', 'tick'],
  /**
   * Creates the AI Quotas widget instance: a grid of rotating cards, or (layout: list) one scrolling list of every card.
   */
  create(box, { o, w, at }) {
    // "list" puts every card in one scrolling list instead of the rotating grid of cards
    const isList = o.layout === 'list';
    // A 2×2 tile cannot hold the usual two cards. One card at a time still fits, and a tap turns the page.
    const compactTile = () => !isList && (at?.w ?? w?.w) <= 2 && (at?.h ?? w?.h) <= 2;
    const grid = h('div', isList ? 'q-list' : 'q-grid', h('div', 'empty', tp('Quota data arrives once the computer is connected.')));
    box.append(grid);
    let last = 0;
    let offset = 0;
    let lastRotate = Date.now();

    const isRotateEnabled = () => {
      if (o.rotate !== undefined && o.rotate !== null) return !!o.rotate;
      if (cfg.codexBar?.rotate !== undefined && cfg.codexBar?.rotate !== null) return !!cfg.codexBar.rotate;
      return true;
    };

    const getPageSize = () => {
      if (compactTile()) return 1;
      if (o.pageSize !== undefined && o.pageSize !== null && o.pageSize !== '') {
        const n = Number(o.pageSize);
        return Number.isFinite(n) ? Math.max(0, Math.min(6, Math.floor(n))) : 2;
      }
      return cfg.codexBar?.pageSize ?? 2;
    };

    const getRotateInterval = () => {
      if (!isRotateEnabled()) return 0;
      if (o.rotateInterval !== undefined && o.rotateInterval !== null && o.rotateInterval !== '') {
        const n = Number(o.rotateInterval);
        return Number.isFinite(n) ? Math.max(2, Math.min(300, n)) : 8;
      }
      return cfg.codexBar?.rotateInterval ?? 8;
    };

    const getProviders = () => providersFor(o);

    const isOverviewEnabled = () => o.showOverview === true;

    // on unless the widget turns it off: older layouts have no such option
    const isSessionDetailsEnabled = () => o.sessionDetails !== false;
    const isShowRemaining = () => o.showRemaining === true;

    const getItems = () => {
      const want = getProviders();
      const hidden = hiddenAccountsFor(o);
      const items = quotaProviders().filter((p) => quotaWanted(want, p.id, hidden))
        .map((p) => visibleQuotaLimits(p, o.hiddenLimits));
      if (isOverviewEnabled() && D.quotas?.overview) {
        return [{ id: '__overview__', isOverview: true, overview: D.quotas.overview }, ...items];
      }
      return items;
    };

    const fmtCurrency = (amount, code = 'USD') => {
      const n = Number(amount || 0);
      const cur = (code || 'USD').toUpperCase();
      try { return new Intl.NumberFormat(LOCALE, { style: 'currency', currency: cur }).format(n); }
      catch (_) { return `${cur === 'USD' ? '$' : cur + ' '}${n.toFixed(2)}`; }
    };

    const renderOverviewCard = (ov, flexVal) => {
      const card = h('div', 'q-card q-overview-card');
      card.style.setProperty('--q', '#f97316');
      card.style.flex = flexVal;
      const days = ov.windowDays || 30;
      const age = ov.updatedAt ? Math.max(0, clockNow() - ov.updatedAt) : null;
      const updStr = age != null ? `checked ${age < 60_000 ? 'just now' : fmtDur(age) + ' ago'}` : '';
      card.appendChild(h('div', 'q-head',
        h('span', 'q-logo', emo('📊')),
        h('span', 'q-name', tp('Overview')),
        h('span', 'q-plan', tpv('{n}-day spend', { n: days })),
        updStr ? h('span', 'q-upd', updStr) : null
      ));
      const summary = h('div', 'q-ov-hero',
        h('div', 'q-ov-stat', h('span', 'q-ov-lbl', tp('Estimated spend')), h('strong', 'q-ov-val', fmtCurrency(ov.totalCost, ov.currencyCode))),
        h('div', 'q-ov-stat', h('span', 'q-ov-lbl', tp('Recorded tokens')), h('strong', 'q-ov-val', quotaTokens(ov.totalTokens || 0)))
      );
      card.appendChild(summary);
      const details = h('div', 'q-details q-ov-details');
      for (const s of (ov.subscriptions || []).slice(0, 3)) {
        details.appendChild(h('div', 'q-detail',
          h('span', null, s.name),
          h('strong', null, `${quotaTokens(s.tokens)} · ${fmtCurrency(s.cost, s.currencyCode || ov.currencyCode)}`)
        ));
      }
      for (const m of (ov.topModels || []).slice(0, 2)) {
        details.appendChild(h('div', 'q-detail q-breakdown',
          h('span', null, m.modelName || m.name),
          h('strong', null, fmtCurrency(m.cost, m.currencyCode || ov.currencyCode))
        ));
      }
      if (details.childNodes.length) card.appendChild(details);
      const count = ov.providerCount ?? (ov.subscriptions || []).length;
      card.appendChild(h('div', 'q-foot', h('span', null, `${count} ${count === 1 ? 'provider' : 'providers'}`), h('span')));
      return card;
    };

    // The cards are built off-screen and swapped in only when they differ: the 30 s tick and every quota poll draw the
    // same cards most of the time, and replacing them anyway made the card flash (#1976, Safari on an iPad). The
    // comparison is with what was drawn last, not with the live grid: the cq-units.js fallback adds attributes there.
    let lastHtml = null;
    const render = () => {
      if (!D.quotas) return;
      const out = h('div');
      build(out);
      const html = out.innerHTML;
      if (html === lastHtml && grid.childNodes.length) return;
      lastHtml = html;
      const top = isList ? grid.scrollTop : 0; // a list redraw keeps the place in it
      grid.replaceChildren(...out.childNodes);
      if (isList) grid.scrollTop = top;
    };
    const build = (grid) => {
      const want = getProviders();
      const list = getItems();
      if (!list.length) { grid.appendChild(h('div', 'empty', want.length ? tp('Quota data is unavailable for the selected providers') : tp('No quota providers enabled'))); return; }

      if (isList) {
        // the list never rotates and never pages: every card is in it, in the providers' order
        for (const p of list) {
          if (p.isOverview) grid.appendChild(renderOverviewCard(p.overview, '0 0 auto'));
          else grid.appendChild(quotaCard(p, { sessionDetails: isSessionDetailsEnabled(), showRemaining: isShowRemaining() }));
        }
        return;
      }

      const ps = getPageSize();
      const needsPaging = (compactTile() || isRotateEnabled()) && ps > 0 && list.length > ps;
      if (offset >= list.length) offset = 0;

      let visible = list;
      if (needsPaging) {
        visible = [];
        for (let i = 0; i < ps; i++) {
          visible.push(list[(offset + i) % list.length]);
        }
      }

      for (const p of visible) {
        if (p.isOverview) {
          grid.appendChild(renderOverviewCard(p.overview, needsPaging && ps === 2 ? '1 1 0' : '1.5'));
          continue;
        }
        const card = quotaCard(p, { flex: needsPaging && ps === 2 ? '1 1 0' : String(Math.max(1, (p.limits || []).length) + 0.3), sessionDetails: isSessionDetailsEnabled(), showRemaining: isShowRemaining(), shortLabels: compactTile() });
        if (needsPaging && compactTile()) { // the one card lies under the dots
          card.classList.add('q-paged');
          card.style.setProperty('--q-dots', String(Math.min(3, list.length)));
        }
        grid.appendChild(card);
      }

      if (needsPaging) {
        const dots = h('div', 'q-dots');
        // more than three dots would take the name's place on the smallest tile: a tap there still shows the next one
        if (compactTile() && list.length > 3) dots.append(h('span', 'q-place', `${offset + 1}/${list.length}`));
        else for (let i = 0; i < list.length; i++) {
          const dot = h('span', 'q-dot' + (i === offset ? ' active' : ''));
          dot.onclick = (e) => {
            e.stopPropagation();
            offset = i;
            lastRotate = Date.now();
            render();
            haptic();
          };
          dots.appendChild(dot);
        }
        grid.appendChild(dots);
      }
    };

    grid.onclick = () => {
      if (isList) return;
      const ps = getPageSize();
      const list = getItems();
      if (ps > 0 && list.length > ps) {
        offset = (offset + 1) % list.length;
        lastRotate = Date.now();
        render();
        haptic();
      }
    };

    /**
     * Checks whether an enclosing Smart Stack widget has paused rotation.
     */
    const isStackPaused = () => box.closest('.w-stack')?.dataset.stackPaused === '1';

    return {
      /**
       * Updates quota display and advances paged provider rotation on ticks.
       */
      update(kind) {
        if (kind === 'tick') {
          const sec = isList ? 0 : getRotateInterval();
          if (isStackPaused()) {
            lastRotate = Date.now();
          } else if (sec > 0 && Date.now() - lastRotate >= sec * 1000) {
            const ps = getPageSize();
            const list = getItems();
            if (ps > 0 && list.length > ps) {
              offset = (offset + 1) % list.length;
              lastRotate = Date.now();
              render();
            }
          }
          if (Date.now() - last > 30_000) { last = Date.now(); render(); }
          return;
        }
        last = Date.now();
        render();
      },
    };
  },
};

W.codexbar = W.quotas;

// OpenCode chat inside an OpenCode session's details panel: the native request bookkeeping mirrors ha-voice's bridge flow.
// The app answers window.onOpencodeChatResult({requestId, status, body}); the matching entry is resolved here.
// The POST only hands the prompt over: the agent answers one JSON body, {ok:true} or {error:"code"} — no stream.
const ocChatNativeRequests = new Map();
// The ids start from the clock, below the app's limit of 1,000,000,000: the panel reloads when the computer changes,
// and a request still in flight must not answer a new one with the same id. (main.js's store isn't ready here yet.)
let ocChatNativeRequestId = Date.now() % 900_000_000;
window.onOpencodeChatResult = (result) => {
  const requestId = Number(result?.requestId) || 0;
  const entry = ocChatNativeRequests.get(requestId);
  if (!entry) return;
  ocChatNativeRequests.delete(requestId);
  entry.resolve({ status: Number(result?.status) || 0, body: String(result?.body || '') });
};
// The agent's own error codes, in the panel's words (OpenCodeChat.cs emits one code per refusal).
const OC_ERRORS = {
  'missing': 'Nothing to send.',
  'too-long': 'That message is too long (about 16 KB at most).',
  'bad-id': 'That session id is not valid.',
  'no-session': 'That OpenCode session is no longer listed.',
  'not-found': 'That OpenCode session was not found.',
  'http': 'OpenCode answered with an error.',
  'send-fail': 'The prompt could not be sent.',
};
// The prompt POST is short — the agent answers as soon as it has the text; matched by X-PhoneBox-Timeout.
const OC_CHAT_TIMEOUT_MS = 20_000;

W.sessions = {
  needs: ['work', 'tick'],
  create(box, ctx) {
    const { o } = ctx;
    const hideWhenEmpty = emptyHider(ctx);
    // The WorkBuddy light lives in this widget's own header and only exists while WorkBuddy sessions and task
    // progress are both shared. A grey dot would say "nothing to report", not "this is turned off".
    // Nothing is judged before the first work frame, so the dot is hidden until one arrives: a green dot on a phone
    // that cannot see the computer would claim "all clear" about work it knows nothing about.
    const light = cfg.workBuddy?.sessions === true && cfg.workBuddy.showProgress === true ? h('span', 'wb-light') : null;
    let openDetail = null;
    if (light) light.hidden = true;
    // The last colour written, not the dataset's: the first paint must name itself to a screen reader even when it is
    // green, which is also the colour a fresh span would carry — a comparison against the DOM would skip that write.
    let painted = null;
    const sum = h('span', 'w-sum');
    const head = h('div', 'w-head', h('span', 's-label', t('w.sessions')), light, sum);
    // Grid (the default): as many sessions side by side as fit; List: one per row, with room for the whole title (#1147)
    // Summary (#1580): how many run, are finished and need input; then by name only the last two
    const summary = o.layout === 'summary';
    const list = h('div', 's-list' + (o.layout === 'list' || summary ? ' s-rows' : ''), h('div', 'empty', t('sess.waitingData')));
    const countCell = (kind, label) => {
      const n = h('b', null, '–');
      const cell = h('div', 's-count ' + kind, n, h('span', null, label));
      return { cell, set: (v) => { n.textContent = String(v); cell.classList.toggle('zero', !v); } };
    };
    const counters = summary ? { running: countCell('busy', tp('Running')), finished: countCell('completed', tp('Finished')), waiting: countCell('waiting', tp('Needs input')) } : null;
    if (summary) box.classList.add('sess-summary');
    // Edition filter, between the headline and the list (Step 3). The agent names the editions
    // it runs in D.work.workbuddy.editions; the bar shows only on a machine with both
    // (a single-edition user sees no new UI, per #1979), judged per frame in update().
    // "all" keeps the row order the feed already chose; "cn"/"global" filter by the id prefix
    // the row itself carries (workbuddy: / workbuddy-ai:), so no extra state is read.
    const wbFilter = h('div', 'wb-editions', [
      ['all', tp('All')],
      ['cn', tp('China Edition')],
      ['global', tp('Global Edition')],
    ].map(([id, label]) => {
      const b = h('button', 'wb-edition', label);
      b.type = 'button';
      b.dataset.edition = id;
      b.setAttribute('aria-pressed', 'false');
      b.addEventListener('click', () => { haptic(); edition = id; paintEditions(); update(); });
      return b;
    }));
    wbFilter.hidden = true;
    // the edition the filter shows; "all" until a button is tapped, reset when the frame stops carrying both
    let edition = 'all';
    const paintEditions = () => {
      for (const b of wbFilter.children) b.setAttribute('aria-pressed', String(b.dataset.edition === edition));
    };
    paintEditions();
    const todayCard = h('div', 'wb-today');
    // Screen readers get a named region; the card is a status summary, not an interactive control, so no
    // role=button or tabindex is added (TalkBack reads its text directly). aria-live is left out because
    // the card is redrawn with every stream frame and TalkBack would keep announcing it.
    todayCard.setAttribute('role', 'region');
    todayCard.setAttribute('aria-label', tp('WorkBuddy activity today'));
    // Thousands are rounded, not spelled out: the agent's real figure is 11334 lines, and five digits in a widget is
    // a number nobody reads at a glance. A count of lines is never exact in this card's purpose, so 11.3k is the whole
    // of what it needs to say — unlike the token counts, which use the same shape for the same reason.
    const shortNum = (n) => n >= 1e6 ? (n / 1e6).toFixed(1) + 'M' : n >= 1e3 ? (n / 1e3).toFixed(1) + 'k' : String(n);
    // One figure under its label. The value can be a node (the two line counts share a cell), so it is appended rather
    // than stringified — a caller passing both additions and deletions is not a caller passing a class name.
    const todayStat = (label, ...values) => h('div', 'wb-t-item',
      h('strong', null, ...values), h('span', null, label));
    box.append(head, wbFilter, todayCard, ...(counters ? [h('div', 's-counts', ...Object.values(counters).map((c) => c.cell))] : []), list);
    box.style.setProperty('--c', '#d97757');
    // WorkBuddy history fold-out: the time the user was away. Lives on its own path, keeps its own store,
    // and is never handed to notifyTransitions — a history row is not a live session and must not trip a
    // toast or the status dot. The toggle is only shown while the WorkBuddy sessions switch is on: the
    // server refuses the read while it is off, so offering the button then would only promise an error.
    // A widget option (workBuddyHistory, default on) lets a sessions widget drop the fold-out entirely.
    const histOn = o.workBuddyHistory !== false;
    const histWrap = h('div', 'wb-history');
    const histToggle = h('button', 'wb-history-toggle', tp('WorkBuddy history'));
    histToggle.type = 'button';
    histToggle.setAttribute('aria-expanded', 'false'); // the fold starts closed; updated on every toggle and reset (#1693)
    const histBody = h('div', 'wb-history-body');
    histBody.hidden = true;
    histWrap.append(histToggle, histBody);
    if (histOn) box.append(histWrap);
    let histOpen = false;
    let histLoaded = false;
    let histCursor = null;
    let histBeforeMs = null;
    let histNowMs = 0; // the agent's clock from the last answer: the phone's own clock may be wrong (#1693)
    let histNowAt = 0; // phone's Date.now() when histNowMs was set, so ages advance between frames (#1693)
    let histUnavailableAt = 0; // phone's Date.now() of the last available:false answer, 0 when none is pending: such a read is not final (#1693)
    let histGen = 0; // bumped when the title switch moves, so an answer in flight cannot repaint stale rows
    let histPending = false; // synchronous in-flight guard: a rapid second click cannot start a parallel read
    let histFetchSeq = 0; // only the newest in-flight fetch may clear the guard (#1693)
    let histPendingGen = 0; // the generation the in-flight request belongs to: an obsolete one can be replaced (#1693)
    let histTitlesOn = cfg.workBuddy?.shareSessionTitles === true;
    // Fetched rows are kept by id separate from what is on screen: a row filtered out
    // because its chat is still live must come back when the chat leaves the live list,
    // without refetching. Live ids never enter this map — only rows read from a page do. #1693
    const histRows = new Map(); // id -> row data as the server returned it
    const histIds = new Set(); // dedupe by id: a row may appear both live and in history, or across overlapping pages
    const histStatus = (s) => s === 'completed' ? t('sess.completed')
      : s === 'failed' ? t('sess.failed')
      : s === 'stopped' ? t('sess.stopped')
      : s === 'unfinished' ? tp('Not marked ended') // a turn left open is not "working": no verdict was given
      : tp('unknown');
    const histRow = (r) => {
      // The row's age is measured against the agent's clock from this answer's `now`, never against the phone's:
      // a clock the user set wrong must not turn a fresh chat into "2h ago". Elapsed phone time is added so the
      // age advances between frames without relying on the agent's clock being polled again. #1693
      const elapsed = histNowAt ? Date.now() - histNowAt : 0;
      const diff = Math.max(0, (histNowMs + elapsed) - (r.since || 0));
      const when = !r.since ? '' : diff < 60_000 ? t('time.justNow') : t('time.ago', { dur: shortDur(diff) });
      const row = h('div', 'sess ' + r.status + ' wb-hist-row',
        h('span', 'st'),
        h('span', 'tl workbuddy', '❖'),
        h('span', 'sess-main',
          h('span', 'nm', r.title || tp('Untitled session')),
          h('span', 'sess-meta', histStatus(r.status) + (when ? ' · ' + when : ''))));
      return row;
    };
    // A WorkBuddy chat still live is already drawn in the session list above; the same id in
    // history must not be drawn a second time below. Rebuilt from the current live frame on
    // every paint: once a chat leaves the live list it is history again, and its kept row
    // comes back without a refetch. Only WorkBuddy rows are live candidates — match on the
    // tool when present, and fall back to the id prefix when a frame has no tool field. #1693
    // Both editions' prefixes count: a Global chat (workbuddy-ai:) is live too, and a row
    // matched by the shorter prefix alone would strip its id wrongly elsewhere.
    const liveIds = () => new Set((D.work?.sessions || [])
      .filter((s) => (s.tool === 'workbuddy' || !s.tool) && /^(workbuddy|workbuddy-ai):/.test(String(s.id || '')))
      .map((s) => s.id));
    // One paint for the fold: rows in server order minus the ones currently live, then at
    // most one trailing control (Load more when a page follows, Retry after a failure, an
    // empty note when there is nothing). Called by every path that can change visibility.
    const histPaint = (more, retry, note) => {
      const live = liveIds();
      const kids = [];
      for (const [id, r] of histRows) {
        if (live.has(id)) continue; // hidden while live, kept so it returns when the chat ends
        kids.push(histRow(r));
      }
      if (note) kids.push(note); // why the last page is missing, above its Retry
      if (more) kids.push(more);
      else if (retry) kids.push(retry);
      else if (!kids.length) kids.push(h('div', 'empty', tp('No history yet')));
      // A keyboard or switch user may hold the trailing control's focus. Even though the node
      // is reused, replaceChildren's DOM removal steps reset focus, and Enter would no longer
      // reach Load more — so give the focus back when it was there before the repaint. #1693
      const hadFocus = more && document.activeElement === more;
      histBody.replaceChildren(...kids);
      if (hadFocus) more.focus();
    };
    const histRender = (data, append, gen) => {
      if (gen !== histGen) return; // a title-switch change made this answer stale while it was in flight (#1693)
      if (Number(data.now)) { histNowMs = Number(data.now); histNowAt = Date.now(); } // set before the rows are built: they read it for their age
      if (!data.enabled) { histLoaded = false; histUnavailableAt = 0; histBody.replaceChildren(h('div', 'empty', tp('WorkBuddy history is off. Turn on WorkBuddy sessions in Settings.'))); return; }
      // An available:false answer is not a loaded history: clearing histLoaded keeps the fold retryable, so
      // the next poll (update below) or a close/reopen asks again instead of never asking (#1693).
      if (!data.available) { histLoaded = false; histUnavailableAt = Date.now(); histBody.replaceChildren(h('div', 'empty', tp('WorkBuddy history is not available on this computer.'))); return; }
      histLoaded = true; histUnavailableAt = 0;
      if (!append) histRows.clear(); // a fresh first page replaces everything read before
      for (const r of data.items || []) if (!histIds.has(r.id)) { histIds.add(r.id); histRows.set(r.id, r); }
      // The cursor alone decides whether another page exists. `total` is from a snapshot that drifts while pages
      // are read, so total-loaded can neither reliably show nor hide the button. #1693
      let more = null;
      if (data.next) {
        more = h('button', 'wb-history-more', tp('Load more'));
        more.type = 'button';
        more.addEventListener('click', () => { if (!histPending) histFetch(true, more); });
      }
      histPaint(more, null);
      // the cursor rides on the response, never built from a number the phone guesses
      histCursor = data.next;
      if (data.next) { const parts = data.next.split(':'); histBeforeMs = Number(parts[1]); }
      else histBeforeMs = null;
    };
    const histFail = (append, gen) => {
      if (gen !== histGen) return; // superseded by a newer setting or request
      // A failed page must not strand the fold in a "loaded" state with no way back. Keep rows already read,
      // drop the stale button, and offer a Retry for the same page; clearing histLoaded also lets a close/reopen
      // start over — and an unavailable answer stops being final the same way. #1693
      histLoaded = false;
      histUnavailableAt = 0; // a failed read retries only from its Retry button, never from the poll
      const retry = h('button', 'wb-history-more', tp('Retry'));
      retry.type = 'button';
      // the click handler re-checks the guard too: dispatchEvent can fire on a disabled button, and a second
      // click landing before this one's fetch settles must not start a parallel first-page read. #1693
      retry.addEventListener('click', () => {
        if (histPending) return;
        histLoaded = true;
        histFetch(append, retry);
      });
      if (append) {
        // rows already read stay; the note rides beside them and the Retry replaces the
        // old trailing control (a Load more of the page that failed). #1693
        const kept = Array.from(histBody.children).filter((el) => el.classList.contains('wb-hist-row'));
        histBody.replaceChildren(...kept, h('div', 'empty', tp('The computer did not answer')), retry);
      } else {
        // a failed first page has no rows: the note plus Retry is the whole body
        histRows.clear();
        histBody.replaceChildren(h('div', 'empty', tp('The computer did not answer')), retry);
      }
    };
    // `btn` is the button that triggered this fetch, disabled synchronously until it settles. `force` is only
    // for the title-switch refetch, which deliberately supersedes an older in-flight answer.
    const histFetch = (append, btn, force) => {
      // A request still in flight belongs to a generation: in its own generation it is a
      // guard (rapid clicks must not stack), but a request left over from an older generation
      // is obsolete — reopening after a title flip must be allowed to replace it, or the
      // fold would stay empty until a settings reset. #1693
      const obsolete = histPending && histPendingGen !== histGen;
      if (histPending && !obsolete && !force) return;
      if (histPending && obsolete) histPending = false; // the old answer can no longer repaint: drop it here
      const seq = ++histFetchSeq;
      histPending = true;
      histPendingGen = histGen;
      if (btn) btn.disabled = true;
      if (!append) { histIds.clear(); histCursor = null; histBeforeMs = null; }
      const q = '?window=d7' + (append && histCursor ? '&beforeMs=' + histBeforeMs + '&beforeId=' + encodeURIComponent(histCursor.split(':')[2]) : '');
      const gen = histGen;
      api('/work/history' + q, 'GET', 5000).then((data) => histRender(data, append, gen), () => histFail(append, gen))
        .finally(() => {
          // a newer fetch (the title-switch refetch) owns the guard now; its predecessor must not free it
          if (seq !== histFetchSeq) return;
          histPending = false;
          if (btn) btn.disabled = false;
        });
    };
    histToggle.addEventListener('click', () => {
      histOpen = !histOpen;
      histBody.hidden = !histOpen;
      histWrap.classList.toggle('open', histOpen);
      histToggle.setAttribute('aria-expanded', String(histOpen)); // screen-reader users can tell whether the section is open (#1693)
      if (histOpen && !histLoaded) { histLoaded = true; histFetch(false); }
    });
    histWrap.hidden = true; // revealed in update() only while WorkBuddy sessions are on
    // The native request that may still be in flight when the widget is destroyed: destroy() cancels it.
    let pendingNative = 0;
    const tokens = (n) => n == null ? '—' : n >= 1e6 ? (n / 1e6).toFixed(1) + 'M' : n >= 1e3 ? (n / 1e3).toFixed(1) + 'k' : String(n);
    const statusText = (s) => s.status === 'busy' ? t('sess.working') : s.status === 'waiting' ? t('sess.waiting') : s.status === 'shell' ? t('sess.shell') : s.status === 'completed' ? t('sess.completed') : s.status === 'failed' ? t('sess.failed') : s.status === 'stopped' ? t('sess.stopped') : s.status === 'unknown' ? tp('unknown') : s.outcome === 'completed' ? t('sess.completed') : s.outcome === 'failed' ? t('sess.failed') : s.outcome === 'aborted' ? t('sess.aborted') : t('sess.idle');
    // The tool each session comes from: one glyph in the list, a glyph and a name in the details panel.
    const toolIcon = (tool) => tool === 'copilot' ? '✦' : tool === 'claude' || tool === 'codex' ? providerLogo(Q_STYLE[tool]) : tool === 'cursor' ? '◆' : tool === 'opencode' ? '◈' : tool === 'antigravity' ? Q_STYLE.antigravity.logo : tool === 'grok' ? Q_STYLE.grok.logo : tool === 'workbuddy' ? '❖' : tool === 'pi' ? 'π' : tool === 'gentle-shell' ? '❯' : tool === 'vibe' ? '◇' : tool === 'zcode' ? '⬡' : tool === 'minimax-code' ? '✻' : tool === 'commandcode' ? '⌘' : tool === 'hermes' ? '☿' : tool === 'cline' ? '⌬' : tool === 'kiro' ? Q_STYLE.kiro.logo : tool === 'dsh' ? '✦' : '◎';
    const ageText = (since) => clockNow() - since < 60_000 ? 'just now' : shortDur(clockNow() - since) + ' ago';
    // A session's title is the main label and the project folder goes under it: Claude Code sends it only while
    // Settings › Claude Code › "Show session titles on the phone" is on, OpenCode only while "Show OpenCode session
    // titles" is on, Antigravity only while "Show Antigravity chat titles on the phone" is on, and Hermes only while
    // "Show Hermes session titles" is on; without a title the folder is the label, as before.
    const titleOf = (s) => s.title || (s.tool === 'dsh' ? s.name : s.project) || s.name;
    const folderOf = (s) => (s.title ? s.project : '');
    // A Claude Code or Kiro chat's recent steps, last exchange and message list. The agent sends them only when "Show the
    // conversation on the phone" is on (Settings › Claude Code, or Settings › Kiro sessions). Returns the function that
    // stops the refresh.
    const conversationSection = (panel, s) => {
      const box = h('div', 'session-conv');
      panel.append(box);
      let data = null, expanded = false, gone = false, asked = 0, applied = 0;
      let labels = []; // the time label of each step on screen, so they can move on without drawing everything again
      const stepAge = (st) => (st.running ? (st.at ? 'running ' + shortDur(clockNow() - st.at) : 'running') : st.at ? ageText(st.at) : '');
      const refreshLabels = () => { for (const [el, st] of labels) el.textContent = stepAge(st); };
      const toolName = (n) => n.startsWith('mcp__') ? n.slice(5).replace(/__/g, ' › ') : n;
      const clip = (text, n) => text.length > n ? text.slice(0, n) + '…' : text;
      const assistantLabel = () => s.tool === 'dsh' ? toolTitle(s.tool) : s.tool === 'kiro' ? 'Kiro' : s.tool === 'opencode' ? 'OpenCode' : 'Claude';
      const offNote = () => s.tool === 'dsh'
        ? tp('The conversation is off. Turn on Show DSH sessions and Show the conversation on the phone in Settings › General › DeepSeek Harness.')
        : s.tool === 'kiro'
        ? tp('The conversation is off. Turn it on in Settings › General › Kiro sessions › Show the conversation on the phone.')
        : s.tool === 'opencode'
          ? tp('The conversation is off. Turn it on in Settings › General › OpenCode › Show the conversation on the phone.')
          : tp('The conversation is off. Turn it on in Settings › Claude Code › Show the conversation on the phone.');
      const message = (m, full) => h('div', 'conv-msg ' + m.role,
        h('span', 'conv-who', m.role === 'user' ? tp('You') : assistantLabel()),
        h('div', full ? 'conv-text' : 'conv-text clamp', full ? m.text : clip(m.text, 500)));
      const render = () => {
        const prevList = box.querySelector('.conv-list');
        // a list read to its end follows the chat as new messages come in; one scrolled back stays where it is (#460)
        const atEnd = !prevList || prevList.scrollHeight - prevList.scrollTop - prevList.clientHeight < 24;
        const top = prevList && !atEnd ? prevList.scrollTop : null;
        labels = [];
        if (!data.enabled) {
          box.replaceChildren(h('p', 'session-note', offNote()));
          return;
        }
        if (data.unavailable) {
          box.replaceChildren(h('p', 'session-note', tp('Could not read the conversation.')));
          return;
        }
        const messages = data.messages || [], steps = data.steps || [];
        const kids = [];
        if (steps.length) {
          kids.push(h('div', 'conv-h', tp('Recent steps')));
          for (const st of [...steps].reverse().slice(0, 6)) {
            const age = h('span', 'cs-a', stepAge(st));
            labels.push([age, st]);
            kids.push(h('div', 'conv-step' + (st.running ? ' on' : ''), h('span', 'cs-t', toolName(st.tool)), h('span', 'cs-d', st.detail || ''), age));
          }
        }
        if (!messages.length) kids.push(h('p', 'session-note', tp('No messages yet.')));
        else if (expanded) {
          kids.push(h('div', 'conv-h', tp('Conversation')), h('div', 'conv-list', messages.map((m) => message(m, true))));
        } else {
          const lastOf = (role) => [...messages].reverse().find((m) => m.role === role);
          kids.push(h('div', 'conv-h', tp('Last exchange')));
          for (const m of [lastOf('user'), lastOf('assistant')]) if (m) kids.push(message(m, false));
        }
        if (messages.length) {
          const toggle = h('button', 'conv-toggle', expanded ? tp('Hide the conversation') : tpv('Show the conversation ({n})', { n: messages.length }));
          toggle.type = 'button';
          toggle.addEventListener('click', () => { haptic(); expanded = !expanded; render(); });
          kids.push(toggle);
        }
        box.replaceChildren(...kids);
        const list = box.querySelector('.conv-list');
        if (list) list.scrollTop = top ?? list.scrollHeight; // a new view starts at the newest message, and keeps up with it
      };
      const load = async () => {
        const mine = ++asked;
        try {
          const d = await api('/work/conversation?id=' + encodeURIComponent(s.id), 'GET', 5000);
          // A slower earlier request can finish after a newer one: its answer is older, and must not replace it (for
          // example a "turned off" answer that has already been shown).
          if (gone || mine < applied) return;
          applied = mine;
          // the messages are drawn again only when they changed, to keep the scroll position and the focus; the ages
          // of the steps move on with the clock either way
          if (JSON.stringify(d) !== JSON.stringify(data)) { data = d; render(); } else refreshLabels();
        } catch (_) {
          if (!gone && !data) box.replaceChildren(h('p', 'session-note', tp('Could not read the conversation.')));
        }
      };
      load();
      const timer = setInterval(load, 3000);
      return () => { gone = true; clearInterval(timer); };
    };
    // WorkBuddy's setup check: four lines — the hook, the approval switch, the port match and
    // the heartbeat's age. All of them come from the agent's own "work" frame (D.work.workbuddy:
    // booleans the agent judged — the hook's settings path names the user's home folder and never
    // travels), so the card also works over Wi-Fi and USB and never phones home for the path.
    // Anything that cannot be read says "unknown" rather than "on": a check that fails must not
    // pass itself (fail-loud). Values go in with textContent only. The card follows the latest
    // "work" frame every second while it is open, so the heartbeat's age keeps counting and
    // turns stale when the agent says so; it returns the function that stops that.
    const workbuddyCheck = (panel, first) => {
      const box = h('div', 'session-conv wb-check');
      panel.append(box);
      const render = () => {
        // a session the latest frame no longer lists (its process exited) has no heartbeat to report: unknown
        const live = D.work?.sessions ? D.work.sessions.find((x) => x.id === first.id) : first;
        const s = live || { id: first.id };
        const wb = D.work?.workbuddy || null; // the agent's booleans; null when the agent is older
        // the heartbeat the row's own freshness is judged on; since is a status-change time and can differ.
        // Its age is counted on the computer's clock (agentClock), never the phone's. 0 means the file
        // had no time at all: there is nothing to judge, so it reads unknown, not stale.
        const beat = s.heartbeat > 0 ? s.heartbeat : s.since > 0 ? s.since : null;
        const beatAge = beat != null ? Math.max(0, Math.round((agentClock() - beat) / 1000)) : null;
        const skip = wb?.skipped;
        const skipAge = skip != null && typeof skip === 'object' ? Math.max(0, Math.round((agentClock() - skip.at) / 1000)) : null;
        const rows = [
          [tp('Hook'), wb == null ? null : wb.installed === true ? tp('installed') : wb.installed === false ? tp('not installed') : null],
          [tp('Agent setting'), wb == null ? null : wb.approvals === true ? tp('on') : wb.approvals === false ? tp('off') : null],
          // whether the hook commands in the settings files point at this agent's port:
          // true when a match is found, false when a file was read but none matched,
          // null (unknown) when no file could be read — a check that fails must not pass
          [tp('Port'), wb == null ? null : wb.hookPortMatches === true ? tp('matches') : wb.hookPortMatches === false ? tp('does not match') : null],
          // A quiet heartbeat is a long silence, not a finished session — the row's own status
          // (drawn above) still says "working". Calling it "stale" reads as if the chat had ended,
          // so show how long ago the last beat was instead, in the panel's own words. Both spellings
          // use keys every locale already carries: seconds under a minute, minutes/hours/days past
          // it through the shared shortDur() formatter, so a silent session says "1h 26m ago" rather
          // than a verdict it cannot back up.
          [tp('Last heartbeat'), beatAge == null ? null
            : beatAge < 60 ? tpv('{n}s ago', { n: beatAge })
            : t('time.ago', { dur: shortDur(beatAge * 1000) })],
          // the latest silent-path receipt: why a WorkBuddy prompt was left to the computer
          // instead of the phone, as a stable code and how long ago it happened. The code is
          // a short ASCII enum — no question text, no chat words, no path — so it is safe to
          // show on the phone. Undefined (an older agent that does not send the field) reads
          // unknown; null (newer agent, nothing skipped) reads None.
          [tp('Last not delivered'), skip === undefined ? null
            : skip === null ? tp('None')
            : skip.code + ' · ' + (skipAge < 60 ? tpv('{n}s ago', { n: skipAge }) : t('time.ago', { dur: shortDur(skipAge * 1000) }))],
        ];
        box.replaceChildren(h('div', 'conv-h', tp('WorkBuddy check')), ...rows.map(([label, text]) => {
          const strong = h('strong', null, text ?? tp('unknown'));
          // only an unreadable value is grey now: a long silence is reported as an age, not a verdict
          if (text == null) strong.classList.add('wb-unknown');
          return h('div', 'wb-check-row', h('span', null, label), strong);
        }));
      };
      render();
      const timer = setInterval(render, 1000);
      return () => clearInterval(timer);
    };
    // One WorkBuddy task's usage, for the details panel this block lives in. Unlike the whole-home
    // card this replaces, it is about the task whose row was opened: which models answered it and
    // what it cost today, this month and all time. It comes from the agent's own /work/usage, read
    // read-only from that task's transcript and sent only while both WorkBuddy switches are on —
    // the phone never reads WorkBuddy's files itself. A null answer means off / not found / an older
    // agent: the block says nothing rather than claiming "you used nothing".
    // Values go in with textContent only. The block is drawn empty until the first answer arrives.
    const workbuddyUsage = (panel, s) => {
      const box = h('div', 'session-conv wb-check wb-usage');
      box.hidden = true;
      panel.append(box);
      // numbers in the panel's language: grouped counts, compact token totals ("100 M", "1,2 Mrd."), and credit with two
      // decimals and no currency sign — WorkBuddy reports it as a bare credit figure, so the word "credits" is the unit.
      // An old WebView without compact notation ignores the option and prints the whole grouped number instead.
      const fmt = (opts) => { try { return new Intl.NumberFormat(LOCALE, opts); } catch (e) { return new Intl.NumberFormat('en', opts); } };
      const count = fmt({ maximumFractionDigits: 0 });
      const compact = fmt({ notation: 'compact', maximumFractionDigits: 1 });
      const decimal = fmt({ minimumFractionDigits: 2, maximumFractionDigits: 2 });
      const num = (n) => (typeof n === 'number' && Number.isFinite(n) ? n : 0);
      const tokenText = (n) => tpv('{n} tokens', { n: compact.format(num(n)) });
      const creditText = (n) => tpv('{n} credits', { n: decimal.format(num(n)) });
      // The row's id is sent as it is, edition prefix included
      // ("workbuddy:" or "workbuddy-ai:"): the agent strips the prefix it
      // recognizes and reads that edition's files, so a Global chat's usage
      // comes from the Global edition's transcript. Nothing else from the row is sent.
      const sid = s.id || '';
      let data = null;
      let gone = false;
      // Older agents don't advertise ShowUsage: let their endpoint decide, as before.
      const usageAllowed = () => cfg.workBuddy?.showUsage !== false && cfg.workBuddy?.sessions !== false;
      let allowed = usageAllowed();
      let generation = 0;
      const period = (label, p) => h('div', 'wb-check-row', h('span', null, label),
        h('strong', null, p == null ? '—' : `${tokenText(p.tokens)} · ${creditText(p.credit)} · ${tpv('{n} calls', { n: count.format(num(p.calls)) })}`));
      const render = () => {
        // an answer that is off, not found or from an older agent leaves no card at all — the
        // panel already says what the task is, so an empty "you used nothing" would only mislead.
        if (!data || !data.enabled || !data.found || !data.usage) { box.hidden = true; box.replaceChildren(); return; }
        box.hidden = false;
        const u = data.usage;
        const kids = [
          h('div', 'conv-h', tp('WorkBuddy usage')),
          period(tp('Today'), u.today),
          period(tp('This month'), u.month),
          period(tp('All time'), u.allTime),
        ];
        const models = Array.isArray(u.models) ? u.models : [];
        if (models.length > 0) kids.push(h('div', 'conv-h', tp('Models in this task')));
        for (const m of models) {
          kids.push(h('div', 'wb-check-row wb-usage-model', h('span', null, m.name || '—'),
            h('strong', null, `${tokenText(m.tokens)} · ${creditText(m.credit)} · ${tpv('{n} calls', { n: count.format(num(m.calls)) })}`)));
        }
        box.replaceChildren(...kids);
      };
      // fetch once when the panel opens and again every 2 min while a live task keeps spending.
      // A task-level read parses the whole transcript, so poll sparingly; a dismissed panel stops
      // asking and a late answer after dismissal is dropped.
      const refresh = () => {
        if (gone || !sid || !allowed || !usageAllowed()) return;
        const requestGeneration = generation;
        api('/work/usage?id=' + encodeURIComponent(sid), 'GET', 8000).then((d) => {
          if (!gone && requestGeneration === generation && usageAllowed()) { data = d; render(); }
        }, () => { /* an unanswered poll keeps the last answer, if any */ });
      };
      render();
      refresh();
      // Follow config changes while the dialog is open, without polling the transcript.
      const settingsTimer = setInterval(() => {
        const next = usageAllowed();
        if (next === allowed) return;
        allowed = next;
        generation++;
        data = null;
        render();
        if (allowed) refresh();
      }, 1000);
      const timer = setInterval(refresh, 120000);
      return () => { gone = true; clearInterval(timer); clearInterval(settingsTimer); };
    };
    const openDetails = (s) => {
      haptic();
      if (openDetail) { const prev = openDetail; openDetail = null; prev.dismiss(); }
      const backdrop = h('div', 'session-backdrop');
      const panel = h('div', 'session-panel');
      panel.setAttribute('role', 'dialog');
      panel.setAttribute('aria-modal', 'true');
      const title = h('h2', null, titleOf(s));
      const close = h('button', 'session-close', icon('x'));
      close.setAttribute('aria-label', tp('Close session details'));
      let stopConversation = () => {};
      let stopUsage = () => {}; // the usage block's frame follower, stopped with the panel
      const onKey = (e) => { if (e.key === 'Escape') dismiss(); };
      const dismiss = () => { stopConversation(); stopUsage(); backdrop.remove(); document.removeEventListener('keydown', onKey); if (openDetail && openDetail.dismiss === dismiss) openDetail = null; };
      close.addEventListener('click', dismiss);
      backdrop.addEventListener('click', (e) => { if (e.target === backdrop) dismiss(); });
      panel.append(h('div', 'session-panel-head', h('span', null, toolIcon(s.tool), ' ', toolTitle(s.tool)), close), title);
      const rows = [
        ['Folder', folderOf(s) || null],
        ['Status', statusText(s)],
        ['Started', s.startedAt ? ageText(s.startedAt) : null],
        ['Last activity', s.since ? ageText(s.since) : null],
        ['Current turn', s.status === 'busy' && s.turnStartedAt ? shortDur(clockNow() - s.turnStartedAt) : null],
        ['Model', s.model], ['Reasoning', s.effort],
        ['Session tokens', s.totalTokens != null ? tokens(s.totalTokens) : null],
        ['Input / output', s.inputTokens != null || s.outputTokens != null ? `${tokens(s.inputTokens)} / ${tokens(s.outputTokens)}` : null],
        ['Cached input', s.cachedInputTokens != null ? tokens(s.cachedInputTokens) : null],
        ['Reasoning output', s.reasoningTokens != null ? tokens(s.reasoningTokens) : null],
        ['Last input / context window', s.lastInputTokens != null && s.contextWindow ? `${tokens(s.lastInputTokens)} / ${tokens(s.contextWindow)}` : null],
        // Pi (and friends) without a known context window: the current context size on its own
        ['Context', s.lastInputTokens != null && s.contextWindow == null ? tokens(s.lastInputTokens) : null],
        // Vibe reports the context window without a last-input figure
        ['Context window', s.lastInputTokens == null && s.contextWindow != null ? tokens(s.contextWindow) : null],
        // Kiro bills in credits and reports how full its context is as a share, not in tokens
        ['Session credits', s.credits != null ? (Math.round(s.credits * 100) / 100).toString() : null],
        ['Context used', s.contextPercent != null ? Math.round(s.contextPercent) + '%' : null],
        ['Recent tool', s.lastTool],
      ];
      // a small label over each value, four to a row: the facts take one line instead of four
      panel.append(h('div', 'session-grid', rows.filter(([, value]) => value != null)
        .map(([label, value]) => h('div', 'session-cell', h('span', null, tp(label)), h('strong', null, value)))));
      if (s.tool === 'codex' || s.tool === 'grok' || s.tool === 'vibe' || s.tool === 'dsh' || (s.tool === 'antigravity' && s.totalTokens != null) || ((s.tool === 'pi' || s.tool === 'gentle-shell' || s.tool === 'hermes') && s.totalTokens != null)) panel.append(h('p', 'session-note', tp('Token totals are for this local session, not your account allowance.')));
      if (s.tool === 'workbuddy') {
        stopConversation = workbuddyCheck(panel, s);
        // this task's own usage under the check card, fetched from that task's transcript
        stopUsage = workbuddyUsage(panel, s);
      }
      // WorkBuddy step list: each step's name and status, shown when titles are shared
      const prog = D.work?.progress?.[s.id];
      if (prog && prog.steps && prog.steps.length > 0) {
        panel.append(h('div', 'session-section', tp('Steps')));
        const list = h('div', 'session-steps');
        for (const step of prog.steps) {
          const mark = step.status === 'completed' ? '✓' : step.status === 'in_progress' ? '◌' : '○';
          const cls = 'step-row step-' + step.status;
          const sub = step.subject || '—';
          list.append(h('div', cls, h('span', 'step-mark', mark), h('span', 'step-subject', sub)));
        }
        panel.append(list);
      }
      if (s.tool === 'kiro' && s.credits != null) panel.append(h('p', 'session-note', tp('Credits are for this session; the plan\'s usage is on the AI quotas widget.')));
      if (s.tool === 'claude' || s.tool === 'kiro' || s.tool === 'opencode' || s.tool === 'dsh') stopConversation = conversationSection(panel, s);
      // The OpenCode chat field lives in this panel, only while the switch is on, and always targets THIS
      // session's id (no fallback). The native bridge only; the reply appears in the conversation above on
      // its own poll, so nothing here needs to refresh it.
      if (s.tool === 'opencode' && cfg.opencode?.chat === true && bridge?.postOpencodeChat) {
        const sessionId = s.id.startsWith('opencode:') ? s.id.slice('opencode:'.length) : s.id;
        const field = h('textarea', 'oc-field');
        field.rows = 1;
        field.placeholder = tp('Message…');
        field.setAttribute('aria-label', tp('Message…'));
        const sendBtn = h('button', 'oc-send', tp('Send'));
        sendBtn.type = 'button';
        const note = h('div', 'oc-note');
        panel.append(h('div', 'oc-chat-row', field, sendBtn), note);
        let sending = false;
        const say = (text, bad = false) => { note.textContent = text || ''; note.hidden = !text; note.classList.toggle('bad', bad); };
        const send = async () => {
          const text = field.value.trim();
          if (sending || !text) return;
          haptic();
          sending = true;
          sendBtn.disabled = true;
          say('');
          let delivered = false;
          const body = JSON.stringify({ sessionId, text });
          try {
            if (!bridge?.postOpencodeChat) throw new Error('Native bridge unavailable');
            // one JSON answer: {ok:true} when the prompt was handed over, {error:"code"} on a refusal
            const requestId = ++ocChatNativeRequestId;
            pendingNative = requestId;
            const native = await new Promise((resolve, reject) => {
              ocChatNativeRequests.set(requestId, { resolve, reject });
              let accepted = false;
              try { accepted = bridge.postOpencodeChat(requestId, '/api/opencode/chat', body, OC_CHAT_TIMEOUT_MS) === true; } catch (_) { accepted = false; }
              if (!accepted) { ocChatNativeRequests.delete(requestId); pendingNative = 0; reject(new Error('Native request could not be started')); }
            });
            pendingNative = 0;
            if (native.status && native.status >= 400) throw new Error('HTTP ' + native.status);
            const data = JSON.parse(native.body || '');
            if (data?.ok === true) { delivered = true; say(tp('Done')); }
            else say(tp(OC_ERRORS[data?.error] || 'Chat failed'), true);
          } catch (_) {
            say(tp('Chat failed'), true);
          } finally {
            sending = false;
            sendBtn.disabled = false;
            // the draft is cleared only on a delivered turn (ok:true); a refusal or a failure keeps it
            if (delivered && field.value.trim() === text) field.value = '';
          }
        };
        sendBtn.onclick = send;
        field.addEventListener('keydown', (e) => {
          if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') { e.preventDefault(); send(); }
        });
      }
      backdrop.append(panel);
      document.body.append(backdrop);
      close.focus();
      document.addEventListener('keydown', onKey);
      openDetail = { id: s.id, titleEl: title, hadTitle: !!s.title, dismiss };
    };
    // The edition filter's buttons repaint the list through this (#2027): the method
    // form below is not in scope where the buttons are built, so a named function
    // carries it (a click on a chip would otherwise throw ReferenceError).
    const update = () => {
        const sessions = D.work?.sessions;
        // The history fold-out is offered only while the WorkBuddy sessions switch is on. Turning the switch
        // off closes it and drops what it had read, so a later turn-on fetches fresh instead of showing a
        // list from before the switch went off ("off means forgotten"). A widget with the history option
        // off never built the fold, so none of this runs there.
        if (histOn) {
        const wbOn = cfg.workBuddy?.sessions === true;
        if (!wbOn && histLoaded) {
          histLoaded = false; histUnavailableAt = 0; histOpen = false; histBody.hidden = true; histWrap.classList.remove('open'); histIds.clear(); histRows.clear();
          histToggle.setAttribute('aria-expanded', 'false');
        }
        // Title sharing governs whether the agent sends chat titles at all. A flip invalidates everything read
        // under the old switch: bump the generation so an in-flight answer is dropped, forget the rows (which may
        // carry titles), and refetch if the fold is open so the next read uses the new setting. #1693
        const titlesOn = cfg.workBuddy?.shareSessionTitles === true;
        if (titlesOn !== histTitlesOn) {
          histTitlesOn = titlesOn;
          histGen++;
          histIds.clear();
          histRows.clear();
          histCursor = null;
          histBeforeMs = null;
          histLoaded = false;
          histUnavailableAt = 0;
          histBody.replaceChildren();
          // a title flip supersedes the older answer on purpose: force past the in-flight guard (#1693)
          if (histOpen) { histLoaded = true; histFetch(false, null, true); }
        } else if (histOpen && histUnavailableAt && !histPending && !idle() && Date.now() - histUnavailableAt >= 5000) {
          // The last answer said available:false, which no longer counts as loaded: a later poll asks
          // again (throttled, so a computer that stays unavailable is not probed every tick). A
          // close/reopen in between retries immediately through the toggle. #1693
          histLoaded = true;
          histFetch(false);
        } else if (histOpen && histRows.size && !histUnavailableAt) {
          // A live chat's row is hidden, not dropped: when it leaves the live list its kept
          // history row must come back without a refetch. Nothing else repaints the fold on a
          // frame, so this is the one place visibility is reconciled — the rows are already
          // in the map, so the repaint only rebuilds a handful of DOM nodes and carries the
          // trailing button over. This runs even when histLoaded is false (e.g. after a failed
          // append): the rows already read stay visible and their live/hidden state stays current. #1693
          const trailing = histBody.querySelector('.wb-history-more');
          // a note beside the button says that the last page failed: it stays until Retry gets an answer
          histPaint(trailing, null, trailing && histBody.querySelector('.empty'));
        }
        histWrap.hidden = !wbOn;
        }
        // Without a work frame there is nothing to judge: the dot goes away instead of keeping the colour of a frame
        // the phone no longer has. A green one there would claim "all clear" about a computer it cannot see.
        if (!sessions) { if (light) light.hidden = true; wbFilter.hidden = true; edition = 'all'; paintEditions(); return; }
        // no session at all is nothing to show (a finished or unknown one is still a session)
        hideWhenEmpty(sessions.length === 0);
        // The edition filter exists only on a machine running both editions (#1979): the agent
        // sends the ids of the folders it found, and anything short of both hides the bar and
        // resets the view to all. An older agent sends no editions and nothing changes here.
        const bothEditions = Array.isArray(D.work?.workbuddy?.editions)
          && D.work.workbuddy.editions.includes('cn') && D.work.workbuddy.editions.includes('global');
        wbFilter.hidden = !bothEditions;
        if (!bothEditions && edition !== 'all') { edition = 'all'; paintEditions(); }
        // Which edition a row belongs to, read off the id's own prefix — no new field.
        // A non-WorkBuddy row (Claude, Codex…) carries no edition at all: nothing
        // badges it, so under a named edition it would read as that edition's
        // chat — it answers only to All, the view that loses no row.
        const editionOf = (s) => !bothEditions ? 'all'
          : String(s.id || '').startsWith('workbuddy-ai:') ? 'global'
          : s.tool === 'workbuddy' ? 'cn' : 'all';
        // The rows the selected edition shows; "all" keeps every row the feed sent. The headline
        // above the filter names the same set the list below it draws, so switching editions
        // recounts it instead of leaving the other edition's numbers on screen.
        const listed = edition === 'all' ? sessions : sessions.filter((s) => editionOf(s) === edition);
        // The light follows only WorkBuddy's rows and its own prompts (lightOf decides); the headline and the list below
        // keep describing every tool. Written only when the colour changes: the dot is meant to be ignored until it
        // moves, so nothing here may cause a repaint for its own sake. The count is taken here rather than passed in as
        // approvals.length, because a Claude prompt must not paint this dot red for a chat that is not on it.
        if (light) {
          const verdict = lightOf(sessions, approvals.filter(isWorkBuddyApproval).length, agentClock());
          light.hidden = false;
          if (verdict !== painted) {
            painted = verdict;
            light.dataset.light = verdict;
            // the dot is decorative to a screen reader, but the answer itself is worth naming
            light.setAttribute('role', 'img');
            light.setAttribute('aria-label', tp(verdict === 'red' ? 'Needs attention' : verdict === 'amber' ? 'Work in progress' : 'All clear'));
          }
        }
        // The day's totals, or nothing at all: null is the agent saying the feature is off, so the card is not drawn
        // rather than drawn with zeroes (see SessionMonitor.Today). Four figures and the live count, never a fifth for
        // failures — a WorkBuddy task file has only pending | in_progress | completed, so a failure count would be a
        // number nothing on disk supports. No name, no folder, no task subject: the agent sends none of those on
        // purpose, and this card is the one place that would put someone's work on a screen without being asked.
        // Under a named edition the card counts that edition's folders only: the agent splits the day per edition
        // (today.cn / today.global), because one merged object under a "Global Edition" chip would show the China
        // edition's work on a machine with no global chat at all. "all", a single-edition machine and an older
        // agent that sends no per-edition figure (undefined, not a zeroed object) keep the merged card as before.
        const daySource = D.work?.today || null;
        const split = daySource && bothEditions && edition !== 'all' ? daySource[edition] : undefined;
        const today = split !== undefined ? split : daySource;
        if (!today) { if (todayCard.childElementCount) todayCard.replaceChildren(); }
        else {
          // the agent reads a bounded number of files per pass; when a pass had more than that,
          // the "+" says the day kept going — real numbers otherwise, no rounding of its own
          const cap = (n, more) => more ? n + '+' : String(n);
          const t0 = today.tasksDone | 0, files = today.files | 0;
          todayCard.replaceChildren(
            h('div', 'wb-t-head', h('span', 'wb-t-label', 'WorkBuddy · ' + tp('Today')),
              // the live count is the one figure that moves with the list under it, so it sits in the head next to the
              // word "working" rather than in the grid: it is a state, not a total of what the day produced
              today.live > 0 ? h('span', 'wb-t-live', tpv('{n} working', { n: today.live | 0 })) : null),
            h('div', 'wb-t-grid',
              todayStat(tp('Tasks'), cap(t0, today.capped)),
              todayStat(tp('Files'), cap(files, today.capped)),
              // added and removed are their own cells, not one "Lines" cell holding two figures: side by side each
              // keeps its own label and neither can be clipped away to make room for the other on a narrow card
              todayStat(tp('Added'), h('b', 'add', '+' + shortNum(today.additions))),
              todayStat(tp('Removed'), h('b', 'del', '−' + shortNum(today.deletions)))));
        }
        const counts = { waiting: 0, busy: 0, shell: 0, idle: 0 };
        listed.forEach((s) => (counts[s.status] = (counts[s.status] || 0) + 1));
        // the statuses that mean a turn is over count together as finished; unknown gets its own
        // fragment so a list of rows never reads as "no open sessions"
        const done = (counts.completed || 0) + (counts.failed || 0) + (counts.stopped || 0);
        sum.textContent = [
          counts.busy + counts.shell ? tpv('{n} working', { n: counts.busy + counts.shell }) : '',
          counts.waiting ? tpv('{n} waiting', { n: counts.waiting }) : '',
          counts.idle ? tpv('{n} idle', { n: counts.idle }) : '',
          done ? tpv('{n} finished', { n: done }) : '',
          counts.unknown ? tpv('{n} unknown', { n: counts.unknown }) : '',
        ].filter(Boolean).join(' · ')
          // rows that are all terminal or unknown are still sessions: the headline
          // names them instead of contradicting the list with "no open sessions"
          || (listed.length ? tpv('{n} sessions', { n: listed.length }) : t('w.noOpenSessions'));
        const sorted = [...sessions].sort((a, b) => (S_ORDER[a.status] ?? 9) - (S_ORDER[b.status] ?? 9) || b.since - a.since);
        // How far a session row itself draws a chat's step list: the agent's switch (a "compact"
        // or "full" row needs its per-step data). An older agent sends no field, which reads as
        // off here — the row stays as it was, and the steps keep living in the details panel.
        const detail = D.work?.workbuddy?.progressDetail === 'compact' ? 'compact'
          : D.work?.workbuddy?.progressDetail === 'full' ? 'full' : 'off';
        const inEdition = edition === 'all' ? sorted
          : sorted.filter((s) => editionOf(s) === edition);
        let shown = inEdition;
        let emptyText = counters && inEdition.length ? tp('Nothing needs you') : t('w.noAiSessions');
        if (counters) {
          // idle is a turn that is over in a session still open (Claude Code, Codex): for its user that is finished
          // A WorkBuddy or OpenCode session still reads busy while its prompt waits on the phone. A finished turn's card
          // that only offers a reply is no prompt.
          // (Codex rows are named after their file, rollout-<time>-<session>.jsonl.)
          const isOf = (s, a) => !!a.session && (String(s.id).endsWith(':' + a.session) || (s.tool === 'codex' && String(s.id).endsWith('-' + a.session + '.jsonl')));
          const asks = (s) => approvals.some((a) => a.reply !== true && isOf(s, a));
          const all = inEdition.map((s) => (s.status !== 'waiting' && asks(s) ? { ...s, status: 'waiting' } : s));
          // WorkBuddy's question cards name no session: counted, without a row
          const unnamed = edition === 'all' ? approvals.filter(isWorkBuddyApproval).filter((a) => !sessions.some((s) => isOf(s, a))).length : 0;
          const waiting = all.filter((s) => s.status === 'waiting').sort((a, b) => b.since - a.since);
          const finished = all.filter((s) => ['completed', 'failed', 'stopped', 'idle'].includes(s.status)).sort((a, b) => b.since - a.since);
          counters.running.set(all.filter((s) => s.status === 'busy' || s.status === 'shell').length);
          counters.finished.set(finished.length);
          counters.waiting.set(waiting.length + unnamed);
          // a session whose feed went quiet is in no count, but it is not calm either: it stays in sight, last
          shown = [...waiting, ...finished, ...all.filter((s) => s.status === 'unknown')];
          if (unnamed) emptyText = tp('Needs input');
        }
        const rows = shown.length ? shown.map((s) => {
          // a stale row is one the agent itself judged not recent (WorkBuddy's flag, judged on the
          // computer's clock — the phone never compares its own clock to the computer's): it dims
          // and gets the badge, because the dot it shows is only as fresh as the feed. Other tools
          // (Claude, Codex…) send no such flag and never go stale — a since that records the last
          // status change grows on its own while a busy session keeps working.
          // The flag rides the status files only: a row built from a transcript carries no process
          // and no flag (its write time is the row's own clock), so a quiet chat never wears the
          // badge a dead heartbeat earns.
          const stale = s.tool === 'workbuddy' && s.pid != null && s.recent === false;
          // How far a WorkBuddy chat's own task list has got, keyed by the row's id. The agent sends an entry only
          // for a chat that has a list, so a row without one draws nothing rather than an empty "0/0" — a chat with
          // no plan is the ordinary case, not a state worth a line.
          const prog = s.tool === 'workbuddy' ? (D.work?.progress?.[s.id] || null) : null;
          // compact: a per-step segment bar under the meta line, one segment per step in its state (the agent
          // sends the states without the names when names are not shared); an older agent's frame has no list,
          // and the bar then draws plain blocks
          const bar = prog && detail === 'compact' && prog.total > 0 ? h('span', 'sess-steps sess-steps-bar',
            prog.steps?.length ? prog.steps.map((st) => h('i', 'step-seg ' + st.status)) : Array.from({ length: Math.min(prog.total, 50) }, () => h('i', 'step-seg'))) : null;
          // full: every step's name and status expanded under the meta line, in the list's own order
          const list = prog && detail === 'full' && prog.steps?.length ? h('span', 'sess-steps sess-steps-list',
            prog.steps.map((st) => h('span', 'sess-step ' + st.status,
              h('span', 'sess-step-mark', st.status === 'completed' ? '✓' : st.status === 'in_progress' ? '◌' : '○'),
              h('span', 'sess-step-subject', st.subject || '—')))) : null;
          const row = h('button', 'sess ' + s.status + (stale ? ' stale' : ''),
            h('span', 'st'), h('span', 'tl ' + s.tool, toolIcon(s.tool)),
            // inside the name's column, so the bar and the list sit under the meta line across its width
            h('span', 'sess-main', h('span', 'nm', titleOf(s)), h('span', 'sess-meta', [
              folderOf(s),
              [s.model, s.effort].filter(Boolean).join(' · ') || statusText(s),
              // the running step's name, unless the full list below already shows it (past the 50 steps sent, it doesn't)
              prog ? tpv('{done}/{total} steps', { done: prog.done, total: prog.total })
                + (prog.current && (detail !== 'full' || !prog.steps?.some((st) => st.status === 'in_progress')) ? ' · ' + prog.current : '') : '',
            ].filter(Boolean).join(' · ')), bar, list),
            h('span', 'ds', shortDur(clockNow() - s.since)),
            stale ? h('span', 'stale-badge', tp('stale')) : null);
          // Each edition's chat wears its badge where the stale badge sits, in the
          // edition's own colour (Global blue, CN red): with both editions running,
          // a chat's edition is what the filter chips answer about, and a CN chat
          // now names itself too (it used to read as the default and stay
          // unbadged; Claude and friends carry no edition at all). The stale
          // badge and this one can co-occur.
          if (editionOf(s) === 'global') row.append(h('span', 'edition-badge', tp('Global Edition')));
          else if (editionOf(s) === 'cn') row.append(h('span', 'edition-badge edition-cn', tp('China Edition')));
          row.type = 'button';
          row.addEventListener('click', () => openDetails(s));
          return row;
        }) : [h('div', 'empty', emptyText)];
        list.replaceChildren(...rows);
        // keep an open details dialog's heading in sync with the latest frame: a title that was shared and is now
        // removed (title sharing turned off) closes the dialog instead of keeping the stale title. A session missing
        // from a frame leaves the dialog open, as before: it may have just ended while it is being read.
        if (openDetail) {
          const s = sessions.find((x) => x.id === openDetail.id);
          if (s && openDetail.hadTitle && !s.title) { const d = openDetail; openDetail = null; d.dismiss(); }
          else if (s) { openDetail.titleEl.textContent = titleOf(s); openDetail.hadTitle = !!s.title; }
        }
    };
    const destroy = () => {
      // a native request still in flight is cancelled with the widget; its promise is released so the turn ends
      if (pendingNative) {
        const id = pendingNative;
        pendingNative = 0;
        const entry = ocChatNativeRequests.get(id);
        if (entry) { ocChatNativeRequests.delete(id); entry.resolve({ status: 0, body: '' }); }
        try { bridge?.cancelOpencodeChat(id); } catch (_) {}
      }
    };
    return { update, destroy };
  },
};

// A poll gap this long can hide a request ending and its id being reused: the widget must not carry the old
// request's timer across it. The fast poll is 5 s while requests are in flight, so three missed polls is a gap.
const LLAMA_POLL_GAP_MS = 15_000;
// The agent measures each request's elapsed time live, so between two polls the local count and the server's value
// differ only by the request's latency. A larger difference means the id now belongs to another request.
const LLAMA_DRIFT_MS = 2_000;

W['llama-swap'] = {
  needs: ['llamaswap', 'tick'],
  create(box) {
    const tok = (n) => n == null ? '—' : n >= 1e6 ? (n / 1e6).toFixed(1) + 'M' : n >= 1e3 ? (n / 1e3).toFixed(1) + 'k' : String(n);
    box.style.setProperty('--c', '#7d9c85');
    // head: name + version, the status dot pulses while requests are in flight (beat-2 from main.js, not a CSS animation)
    const dot = h('span', 'ls-dot');
    const sum = h('span', 'w-sum', dot);
    const head = h('div', 'w-head', h('span', 's-label', 'llama-swap'), sum);
    const models = h('div', 'ls-models');
    const heroN = h('b', null, '0');
    const heroT = h('span', 'ls-hero-t');
    const hero = h('div', 'ls-hero', h('span', 't-label', tp('In flight')), h('span', 'ls-hero-n', heroN, heroT));
    const flight = h('div', 'ls-reqs');
    // when each in-flight request first appeared, so the seconds grow between polls; seeded by the server's elapsed
    const seen = new Map();
    // the server's elapsed for each id at the last poll: the same id reappearing with a lower value is a request
    // that the router renumbered after a restart, not the one the local seed belongs to
    const prevEl = new Map();
    let lastData = null; // last rendered data object: a tick with the same data only updates the seconds labels
    let lastDataAt = 0; // when that data arrived, to notice a poll gap the phone did not observe
    let flightRefs = []; // the seconds span of each request row, so a tick advances them without a re-render
    const row = (k, v) => h('div', 'ls-stat', h('span', 'ls-k', k), h('span', 'ls-v', v));
    const stats = h('div', 'ls-stats');
    const spd = h('span', null, '—'), last = h('span', null, '—');
    const foot = h('div', 'ls-foot',
      h('div', 'ls-mini ls-spd', h('span', 'ls-k', tp('Speed')), spd),
      h('div', 'ls-mini', h('span', 'ls-k', tp('Last request')), last));
    // The today numbers and the speed are pinned to the bottom of the card: when the queue grows, the scrolling
    // middle (the models, the in-flight rows) is what gives way, never what the glance is for
    stats.style.display = 'none';
    foot.style.display = 'none';
    const list = h('div', 'ls-list', models, hero, flight);
    box.append(head, list, stats, foot);
    return {
      needs: W['llama-swap'].needs,
      update() {
        const d = D.llamaswap;
        // A card that is not connected must not keep an in-flight display: a pulsing dot would keep the beat
        // timer drawing, and the version label would stay stale.
        const reset = () => { seen.clear(); prevEl.clear(); lastData = null; lastDataAt = 0; sum.replaceChildren(dot); dot.className = 'ls-dot'; flightRefs = []; flight.replaceChildren(); flight.style.display = 'none'; stats.style.display = 'none'; foot.style.display = 'none'; };
        if (!d) { list.replaceChildren(h('div', 'empty', t('w.loading'))); reset(); return; }
        if (d.configured === false) { list.replaceChildren(h('div', 'empty', tp('Set the server address in Settings › General › llama-swap.'))); reset(); return; }
        if (!d.connected) { // error: the address is set but the server is down. No error: the first refresh has not finished yet.
          list.replaceChildren(h('div', 'empty', d.error ? tp('llama-swap is offline.') : t('w.loading'))); reset(); return;
        }
        if (list.firstChild !== models) list.replaceChildren(models, hero, flight);
        if (d === lastData) { // the data did not change: only the seconds of the in-flight requests move
          const n = performance.now(); let o = 0;
          for (const t0 of seen.values()) o = Math.max(o, n - t0);
          heroT.textContent = seen.size ? Math.floor(o / 1000) + 's' : '';
          for (const q of flightRefs) q.t.textContent = Math.floor((n - seen.get(q.id)) / 1000) + 's';
          return;
        }
        // elapsed times run on the monotonic clock: a phone clock set back between polls must not show -5s
        const now = performance.now();
        // A gap since the last poll can contain a request ending and another reusing its id: the old local
        // start belongs to a request the widget no longer saw, so the new one is seeded from its own elapsed.
        if (lastDataAt && now - lastDataAt > LLAMA_POLL_GAP_MS) { seen.clear(); prevEl.clear(); }
        lastDataAt = now;
        lastData = d;
        const n = d.inflight || 0;
        sum.replaceChildren(dot, d.version || '');
        dot.className = 'ls-dot' + (n ? ' on' : '');
        heroN.textContent = String(n);
        // the seconds are how long the oldest request in flight has been going
        const reqs = d.inflightRequests || [];
        for (const r of reqs) {
          if (!r.id) continue;
          const el = typeof r.elapsedMs === 'number' ? r.elapsedMs : 0;
          // the router renumbers its ids from 1 on a restart: for one request the server's elapsed only grows,
          // so the same id with a lower value than the last poll is a renumbered id - re-seed it
          const prev = prevEl.get(r.id);
          // ... and an id whose local count has drifted from the server's elapsed by more than latency can explain
          // is another request too (a restart between two polls can bring the same id back with a larger value)
          const drift = prev === undefined ? 0 : Math.abs((now - seen.get(r.id)) - el);
          if (prev === undefined || el < prev || drift > LLAMA_DRIFT_MS) seen.set(r.id, now - el);
          prevEl.set(r.id, el);
        }
        for (const id of [...seen.keys()]) if (!reqs.some(r => r.id === id)) { seen.delete(id); prevEl.delete(id); }
        let oldest = 0;
        for (const t0 of seen.values()) oldest = Math.max(oldest, now - t0);
        heroT.textContent = seen.size ? Math.floor(oldest / 1000) + 's' : '';
        // one row per in-flight request, oldest first: its model and its own seconds. Three rows at most - the card
        // has a floor, and the hero number is the one that tells the truth
        const ordered = reqs.filter(r => r.id).sort((a, b) => (b.elapsedMs || 0) - (a.elapsedMs || 0));
        flightRefs = [];
        const rows = ordered.slice(0, 3).map((r) => {
          const s = h('span', 'ls-rs', Math.floor((now - seen.get(r.id)) / 1000) + 's');
          flightRefs.push({ id: r.id, t: s });
          return h('div', 'ls-req', h('span', 'ls-rm', r.model || r.id), s);
        });
        if (ordered.length > 3) rows.push(h('div', 'ls-more', '+' + (ordered.length - 3)));
        flight.replaceChildren(...rows);
        flight.style.display = rows.length ? '' : 'none';
        const ms = d.loadedModels || [];
        models.style.display = ms.length ? '' : 'none';
        models.replaceChildren(...ms.map((m) => h('div', 'ls-model', m)));
        // today's numbers come from the router's day range, so they are exact totals, not a lower bound
        const tv = (v) => v == null ? '—' : tok(v);
        stats.style.display = '';
        foot.style.display = '';
        stats.replaceChildren(
          row(tp('Today'), `${d.todayRequests == null ? '—' : d.todayRequests} · ${tpv('{a} in / {b} out', { a: tv(d.todayInputTokens), b: tv(d.todayOutputTokens) })}`));
        spd.textContent = d.genTps != null ? d.genTps.toFixed(1) + ' tok/s' : '—';
        const at = d.lastRequestAt ? Date.parse(d.lastRequestAt) : NaN;
        last.textContent = !d.lastRequestAt || Number.isNaN(at) ? '—' : ago(at); // the shared helper: every language orders the duration and the word as it wants
      },
    };
  },
};

W.github = {
  needs: ['work'],
  create(box, { o }) {
    box.style.setProperty('--c', '#c9d1d9');
    const user = h('span', 'w-sum'), bell = h('span', 'gh-bell');
    const rc = h('b'), mc = h('b'), rev = h('div', 'gh-list'), mine = h('div', 'gh-list'), err = h('div', 'gh-err', tp('Waiting for GitHub data…'));
    // the unread notifications themselves (the bell only counts them)
    const nc = h('b'), notes = h('div', 'gh-list'), noteSec = h('div', 'gh-sec', h('span', null, t('w.gh.notifications')), nc);
    noteSec.style.display = notes.style.display = 'none'; // until an update has notification rows to show
    const noteIcon = { PullRequest: '⤴', Issue: '◉', Release: '🏷', CheckSuite: '⚙', Discussion: '💬', Commit: '•' };
    // GitHub's reason codes, each with its own label; a reason GitHub adds later shows nothing rather than English
    const noteReason = { assign: 'assign', author: 'author', comment: 'comment', ci_activity: 'ci', invitation: 'invitation',
      manual: 'manual', mention: 'mention', team_mention: 'teamMention', review_requested: 'review', approval_requested: 'approval',
      security_alert: 'security', state_change: 'stateChange', subscribed: 'subscribed' };
    const noteRow = (n, multi) => {
      const prefix = multi && n.host ? `${n.host} · ` : '';
      const row = h('div', 'gh-pr', h('span', 'ci none', noteIcon[n.type] || '•'),
        h('span', 'rp', prefix + (n.repo.split('/')[1] || n.repo) + (n.number > 0 ? '#' + n.number : '')), h('span', 'tt', n.title));
      if (noteReason[n.reason]) row.appendChild(h('span', 'rv', t('w.gh.reason.' + noteReason[n.reason])));
      if (n.updated > 0) { // when it last changed; nothing without a valid time
        const at = new Date(n.updated);
        const time = h('time', 'gh-ago', shortDur(Math.max(0, clockNow() - n.updated)));
        time.dateTime = at.toISOString();
        row.appendChild(time);
      }
      if (n.type === 'PullRequest') linkGitHubPullRequest(row, n);
      return row;
    };
    // Counter row elements
    const counterRow = h('div', 'gh-counters');
    const toReviewCounter = h('span', 'gh-counter', h('span', 'gh-c-label', t('w.gh.toReview')), h('span', 'gh-c-value'));
    const myPrsCounter = h('span', 'gh-counter', h('span', 'gh-c-label', t('w.gh.myPrs')), h('span', 'gh-c-value'));
    const needsMeCounter = h('span', 'gh-counter', h('span', 'gh-c-label', t('w.gh.needsMe')), h('span', 'gh-c-value'));
    const ciFailedCounter = h('span', 'gh-counter', h('span', 'gh-c-label', t('w.gh.ciFailed')), h('span', 'gh-c-value'));
    const mentionsCounter = h('span', 'gh-counter', h('span', 'gh-c-label', t('w.gh.mentions')), h('span', 'gh-c-value'));
    counterRow.append(toReviewCounter, myPrsCounter, needsMeCounter, ciFailedCounter, mentionsCounter);
    counterRow.style.display = 'none';

    // Container for lists
    const listsContainer = h('div', 'gh-lists');
    listsContainer.append(
      noteSec, notes,
      h('div', 'gh-sec', h('span', null, tp('Review requests')), rc), rev,
      h('div', 'gh-sec', h('span', null, tp('My pull requests')), mc), mine
    );

    box.append(h('div', 'w-head', h('span', 's-label', 'GitHub'), user, bell),
      counterRow, listsContainer, err);
    return {
      update() {
        const g = D.work?.github;
        if (!g) return;
        const multi = (g.hosts?.length || 0) > 1;
        err.replaceChildren(!g.errors?.length && g.error ? 'GitHub: ' + tp(g.error) : '',
          ...(g.errors || []).map(({ host, error }) => h('div', null, `${host}: ${tp(error)}`)));
        // the list is the widget's own option (off by default); the agent sends no titles while no widget asks for them
        const items = o?.notifications === true ? g.notificationItems || [] : [];
        
        // Check if any counter option is enabled
        const hasCounters = o?.countToReview === true || o?.countMyPrs === true || o?.countNeedsMe === true || o?.countCiFailed === true || o?.countMentions === true;
        const layout = o?.layout || 'lists';
        
        // If counters is null (all options off) render exactly today's card
        const counters = g.counters;
        
        // Determine effective layout: if layout is 'counters' but no counter option is on, fall back to 'lists'
        const effectiveLayout = layout === 'counters' && !hasCounters ? 'lists' : layout;
        
        // notifications get up to half the rows, and only rows the two pull request lists (one row each at least) leave
        // over: a short widget shows no notification rows rather than clipping its pull requests
        // When the counter row is shown (any layout that also shows the lists), its height comes off the lists
        const counterRowHeight = counterRow.offsetHeight || 25;
        const countersShownAboveLists = hasCounters && effectiveLayout !== 'counters';
        const availableHeight = box.clientHeight - err.offsetHeight;
        const listAvailableHeight = countersShownAboveLists ? availableHeight - counterRowHeight - 40 : null;
        
        const withNotes = listAvailableHeight !== null ? Math.floor(listAvailableHeight / 25) : Math.floor((availableHeight - 118) / 25);
        const nNotes = items.length ? Math.max(0, Math.min(items.length, Math.floor(withNotes / 2), withNotes - 2)) : 0;
        noteSec.style.display = notes.style.display = nNotes ? '' : 'none';
        const rows = listAvailableHeight !== null 
          ? (nNotes ? withNotes - nNotes : Math.max(1, Math.floor((listAvailableHeight - 20) / 25)))
          : (nNotes ? withNotes - nNotes : Math.max(1, Math.floor((availableHeight - 90) / 25)));
        nc.textContent = g.notifications >= 50 ? '50+' : g.notifications;
        notes.replaceChildren(...items.slice(0, nNotes).map((n) => noteRow(n, multi)));
        user.textContent = multi
          ? g.hosts.map(({ host, user }) => user ? `${host} @${user}` : host).join(' · ')
          : g.user ? '@' + g.user : '';
        bell.replaceChildren(rich(`🔔 ${g.notifications >= 50 ? '50+' : g.notifications}`));
        rc.textContent = g.reviewRequests.length;
        mc.textContent = g.myPrs.length;
        const nRev = Math.min(g.reviewRequests.length || 1, Math.max(1, Math.floor(rows / 2)));
        rev.replaceChildren(...(g.reviewRequests.length ? g.reviewRequests.slice(0, nRev).map((p) => prRow(p, false, multi)) : [h('div', 'gh-pr', t('w.noReviews'))]));
        mine.replaceChildren(...(g.myPrs.length ? g.myPrs.slice(0, Math.max(1, rows - nRev)).map((p) => prRow(p, true, multi)) : [h('div', 'gh-pr', t('w.noPrs'))]));

        // Handle counters
        if (hasCounters) {
          // To review counter: me / team
          if (o.countToReview === true) {
            const tr = counters?.toReview;
            const trEl = toReviewCounter.querySelector('.gh-c-value');
            if (tr === null || tr === undefined || tr.available === false) {
              trEl.textContent = t('w.gh.unavailable');
            } else if (tr && (tr.me > 0 || tr.team > 0)) {
              const parts = [];
              if (tr.me > 0) parts.push(tr.me + ' ' + t('w.gh.me'));
              if (tr.team > 0) parts.push(tr.team + ' ' + t('w.gh.team'));
              trEl.textContent = parts.join(' / ');
            } else {
              trEl.textContent = '0';
            }
            toReviewCounter.style.display = '';
          } else {
            toReviewCounter.style.display = 'none';
          }

          // My PRs counter
          if (o.countMyPrs === true) {
            const mp = counters?.myPrs;
            const mpEl = myPrsCounter.querySelector('.gh-c-value');
            if (mp === null || mp === undefined) {
              mpEl.textContent = t('w.gh.unavailable');
            } else {
              mpEl.textContent = mp >= 50 ? '50+' : mp;
            }
            myPrsCounter.style.display = '';
          } else {
            myPrsCounter.style.display = 'none';
          }

          // Needs me counter: sum of changesRequested + unansweredThreads
          if (o.countNeedsMe === true) {
            const nm = counters?.needsMe;
            const nmEl = needsMeCounter.querySelector('.gh-c-value');
            if (nm === null || nm === undefined || nm.changesRequested == null) {
              nmEl.textContent = t('w.gh.unavailable');
            } else {
              const sum = nm.changesRequested + (nm.unansweredThreads || 0);
              nmEl.textContent = sum >= 50 ? '50+' : sum;
            }
            needsMeCounter.style.display = '';
          } else {
            needsMeCounter.style.display = 'none';
          }

          // CI failed counter
          if (o.countCiFailed === true) {
            const cf = counters?.ciFailed;
            const cfEl = ciFailedCounter.querySelector('.gh-c-value');
            if (cf === null || cf === undefined) {
              cfEl.textContent = t('w.gh.unavailable');
            } else {
              cfEl.textContent = cf >= 50 ? '50+' : cf;
            }
            ciFailedCounter.style.display = '';
          } else {
            ciFailedCounter.style.display = 'none';
          }

          // Mentions counter
          if (o.countMentions === true) {
            const mt = counters?.mentions;
            const mtEl = mentionsCounter.querySelector('.gh-c-value');
            if (mt === null || mt === undefined) {
              mtEl.textContent = t('w.gh.unavailable');
            } else {
              mtEl.textContent = mt >= 50 ? '50+' : mt;
            }
            mentionsCounter.style.display = '';
          } else {
            mentionsCounter.style.display = 'none';
          }

          // Show counter row if any counter is visible
          const visibleCounters = [...counterRow.children].filter(c => c.style.display !== 'none');
          counterRow.style.display = visibleCounters.length > 0 ? '' : 'none';
        } else {
          counterRow.style.display = 'none';
        }

        // Handle layout
        if (effectiveLayout === 'counters') {
          listsContainer.style.display = 'none';
        } else if (effectiveLayout === 'counters+lists') {
          listsContainer.style.display = '';
        } else {
          listsContainer.style.display = '';
        }
      },
    };
  },
};

W.processes = {
  needs: ['procs', 'state'],
  create(box, { o }) {
    const canKill = o.allowKill === undefined || o.allowKill === true; // like the agent: a value that isn't true or false is off
    const byApp = o.groupByApp === true; // one row per app; the sheet lists its processes (#1659)
    let sort = currentProcessesSort();
    const sum = h('span', 'p-sum');
    const seg = h('div', 'seg', h('button', sort === 'cpu' ? 'on' : null, 'CPU'), h('button', sort === 'mem' ? 'on' : null, 'RAM'));
    const grid = h('div', 'p-grid', h('div', 'empty', t('w.procsWait')));
    box.style.setProperty('--c', '#f472b6');
    box.append(h('div', 'p-head', h('span', 's-label', t('w.processes')), sum, seg), grid);
    const els = new Map();
    const rowEl = (g) => {
      let e = els.get(g.name);
      if (e) return e;
      e = h('div', 'proc');
      e.innerHTML = '<div class="p-ico"></div><div class="p-info"><div class="p-title"><span class="p-t"></span><span class="p-count"></span><span class="p-lock"></span></div>' +
        '<div class="p-bar"><i></i></div></div><div class="p-nums"><b></b><small></small></div>';
      fillIcon(e.querySelector('.p-ico'), g);
      e.addEventListener('click', () => { haptic(); openSheet(e._g, canKill, byApp); });
      els.set(g.name, e);
      return e;
    };
    const render = () => {
      const data = byApp ? D.procsApp : D.procs;
      if (!data) return;
      if (!data.groups.length) { sum.textContent = ''; grid.replaceChildren(h('div', 'empty', t('w.measuring'))); return; }
      const cols = box.clientWidth > 460 ? 2 : 1;
      const rows = Math.max(1, Math.floor((box.clientHeight - 46) / 40));
      grid.style.gridTemplateColumns = `repeat(${cols}, minmax(0, 1fr))`;
      grid.style.gridTemplateRows = `repeat(${rows}, 1fr)`;
      const list = [...data.groups].sort((a, b) => (sort === 'cpu' ? b.cpu - a.cpu || b.memMb - a.memMb : b.memMb - a.memMb)).slice(0, cols * rows);
      const max = Math.max(0.1, ...list.map((g) => (sort === 'cpu' ? g.cpu : g.memMb)));
      const pc = D.state?.pc;
      const cpuPct = pc && pc.cpu != null ? Math.round(pc.cpu) : null;
      const ramPct = pc && pc.ramTotalGb ? Math.round((pc.ramUsedGb / pc.ramTotalGb) * 100) : null;
      const ramStr = ramPct != null && pc.ramUsedGb != null && pc.ramTotalGb != null
        ? tpv('Total RAM {pct}% ({used}/{total} GB) · ', { pct: ramPct, used: Math.round(pc.ramUsedGb), total: Math.round(pc.ramTotalGb) })
        : (ramPct != null ? tpv('Total RAM {pct}% · ', { pct: ramPct }) : '');
      const loadPart = sort === 'cpu'
        ? (cpuPct != null ? tpv('Total CPU {pct}% · ', { pct: cpuPct }) : '')
        : ramStr;
      sum.textContent = box.clientWidth > 380 ? loadPart + t('w.procsSummary', { n: data.total, apps: data.groupCount ?? data.groups.length }) : loadPart + t('w.procsSummaryShort', { n: data.total });
      if (grid.querySelector('.empty')) grid.replaceChildren();
      const keep = new Set(list.map((g) => g.name));
      for (const [n, e] of els) if (!keep.has(n)) { e.remove(); els.delete(n); }
      for (const g of list) {
        const e = rowEl(g);
        e._g = g;
        e.querySelector('.p-t').textContent = g.title;
        e.querySelector('.p-count').textContent = g.count > 1 ? '×' + g.count : '';
        e.querySelector('.p-lock').replaceChildren(...(g.locked ? [emo('🔒')] : []));
        e.querySelector('.p-bar i').style.width = ((sort === 'cpu' ? g.cpu : g.memMb) / max) * 100 + '%';
        e.querySelector('.p-nums b').textContent = sort === 'cpu' ? g.cpu.toFixed(1) + '%' : fmtMem(g.memMb);
        e.querySelector('.p-nums small').textContent = sort === 'cpu' ? fmtMem(g.memMb) : g.cpu.toFixed(1) + '%';
        grid.appendChild(e); // keeps the order
      }
    };
    const setSort = (s) => {
      sort = s === 'mem' ? 'mem' : 'cpu';
      [...seg.children].forEach((x, i) => x.classList.toggle('on', (i === 0 ? 'cpu' : 'mem') === sort));
      render();
    };
    registerProcessesSorter(setSort);
    [...seg.children].forEach((b, i) => b.addEventListener('click', () => {
      haptic();
      setSort(i === 0 ? 'cpu' : 'mem');
    }));
    // 'procsApp' tells loadProcs to fetch the per-app list too, also from inside a Smart Stack
    return byApp ? { update: render, needs: ['procs', 'procsApp', 'state'] } : { update: render };
  },
};

// On / off keys light up from the agent's state (D.state.toggles: { id: true | false }).
export function applyToggles(root) {
  const t = D.state?.toggles || {};
  root.querySelectorAll('.key.toggle').forEach((b) => b.classList.toggle('on', t[b.dataset.id] === true));
  applyCycles(root);
}

// A key that cycles through other keys shows the one that ran last (D.state.cycles: { id: the id of that key }); before the
// first tap, and after the agent restarted, it shows its own icon and name. The agent sends the id, not a position, so
// the face never depends on which version of the list the phone has loaded.
function applyCycles(root) {
  const at = D.state?.cycles || {}, all = cfg.shortcuts || [];
  root.querySelectorAll('.key.cycle').forEach((b) => {
    const id = b.dataset.id, own = all.find((x) => x.id === id);
    if (!own) return;
    const want = at[id] != null ? all.find((x) => x.id === at[id]) : (b.dataset.face ? own : null);
    // a key the phone has not loaded yet leaves the face as it is: not the key's own, which did not run
    if (!want || (b.dataset.face || '') === (want.id === id ? '' : want.id)) return;
    setKeyFace(b, want, b._cover === true);
  });
}

W.shortcuts = {
  needs: ['state'],
  create(box, { o }) {
    const all = cfg.shortcuts || [];
    const ids = Array.isArray(o.ids) && o.ids.length ? o.ids : null;
    const list = ids ? ids.map((id) => all.find((s) => s.id === id)).filter(Boolean) : all;
    if (!list.length) {
      box.append(h('div', 'empty', all.length ? t('w.shortcutsMissing') : t('w.shortcutsWait')));
      return {};
    }
    const cols = Math.min(8, Math.max(1, o.columns || 4));
    const grid = h('div', 'deck-grid', ...list.map(keyButton));
    grid.style.gridTemplateColumns = `repeat(${Math.min(cols, list.length)}, 1fr)`;
    grid.style.gridTemplateRows = `repeat(${Math.ceil(list.length / cols)}, 1fr)`;
    box.append(grid);
    return { update: () => applyToggles(box) };
  },
};

W.button = {
  bare: true, needs: ['state'],
  create(box, { o }) {
    const s = (cfg.shortcuts || []).find((x) => x.id === o.id) || (cfg.shortcuts || [])[0];
    box.append(s ? keyButton(s, { cover: o.cover === true, label: o.showLabel !== false }) : h('div', 'empty', t('w.pickShortcut')));
    return { update: () => applyToggles(box) };
  },
};

W.worldclock = {
  needs: ['tick'],
  create(box, { o }) {
    const zones = (Array.isArray(o.zones) && o.zones.length ? o.zones : ['Tallinn=Europe/Tallinn', 'Istanbul=Europe/Istanbul', 'London=Europe/London', 'New York=America/New_York', 'Tokyo=Asia/Tokyo'])
      .map((z) => { const i = z.indexOf('='); return i > 0 ? [z.slice(0, i).trim(), z.slice(i + 1).trim()] : [z.split('/').pop().replace(/_/g, ' '), z.trim()]; });
    const items = zones.map(([name, tz]) => {
      let fmt = null;
      try { fmt = new Intl.DateTimeFormat('en-GB', { timeZone: tz, year: 'numeric', month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }); } catch (_) {}
      const t = h('div', 'wc-t', fmt ? '--:--' : '??'), s = h('div', 'wc-s', fmt ? '' : 'unknown zone');
      return { fmt, t, s, el: h('div', 'wc', h('div', 'wc-n', name), t, s) };
    });
    const row = h('div', 'wc-row', items.map((i) => i.el));
    box.append(row);
    let shown = -1;
    return {
      update() {
        // once a minute, and at once after ticks were missed (the page was not visible, the night screen was on)
        const minute = Math.floor(clockNow() / 60000);
        if (minute === shown) return;
        shown = minute;
        const now = new Date(clockNow()), wall = wallNow();
        const localUtc = Date.UTC(wall.getFullYear(), wall.getMonth(), wall.getDate(), wall.getHours(), wall.getMinutes());
        row.classList.toggle('vert', box.clientHeight > box.clientWidth * 1.1);
        row.classList.toggle('h12', hour12());
        for (const it of items) {
          if (!it.fmt) continue;
          const p = Object.fromEntries(it.fmt.formatToParts(now).map((x) => [x.type, x.value]));
          const [hm, ap] = fmtClock(+p.hour % 24, +p.minute).split(' ');
          it.t.replaceChildren(hm, ap ? h('span', 'wc-ap', ' ' + ap) : '');
          const zoneUtc = Date.UTC(+p.year, +p.month - 1, +p.day, +p.hour, +p.minute);
          const diffH = (zoneUtc - localUtc) / 3600000;
          const dayDiff = Math.round((Date.UTC(+p.year, +p.month - 1, +p.day) - Date.UTC(wall.getFullYear(), wall.getMonth(), wall.getDate())) / 86400000);
          const day = dayDiff > 0 ? t('time.tomorrow') : dayDiff < 0 ? t('time.yesterday') : t('time.today');
          it.s.textContent = diffH === 0 ? day : `${day}, ${diffH > 0 ? '+' : '−'}${Math.abs(diffH)}h`;
        }
      },
    };
  },
};

// How long a month other than the current one stays on screen without a touch before the widget goes back to today
const CAL_BROWSE_MS = 60_000;

W.calendar = {
  needs: ['tick'],
  create(box) {
    let shown = '', offset = 0, back = 0;
    // ‹ and › show the previous and next months; tapping the month's name, or a minute without a touch, comes back
    const browse = (to) => {
      haptic();
      offset = to;
      clearTimeout(back);
      if (offset) back = setTimeout(() => { offset = 0; self.update(); }, CAL_BROWSE_MS);
      self.update();
    };
    const self = {
      update() {
        const now = wallNow();
        const firstDay = weekStartDay();
        const key = now.toDateString() + '/' + firstDay + '/' + offset;
        if (key === shown) return;
        shown = key;
        const month = new Date(now.getFullYear(), now.getMonth() + offset, 1);
        const y = month.getFullYear(), m = month.getMonth();
        const first = new Date(y, m, 1), days = new Date(y, m + 1, 0).getDate();
        const lead = (first.getDay() - firstDay + 7) % 7;
        const weekday = new Intl.DateTimeFormat(LOCALE, { weekday: 'narrow' });
        const weekend = (day) => day === 0 || day === 6;
        const cells = Array.from({ length: 7 }, (_, i) => {
          const day = (firstDay + i) % 7;
          return h('span', 'cal-h' + (weekend(day) ? ' we' : ''), weekday.format(new Date(2024, 0, 7 + day)));
        });
        const prevDays = new Date(y, m, 0).getDate();
        for (let i = 0; i < lead; i++) cells.push(h('span', 'cal-d out', prevDays - lead + 1 + i));
        for (let d = 1; d <= days; d++) {
          const wd = (first.getDay() + d - 1) % 7;
          cells.push(h('span', 'cal-d' + (!offset && d === now.getDate() ? ' today' : '') + (weekend(wd) ? ' we' : ''), d));
        }
        const total = Math.ceil(cells.length / 7) * 7;
        for (let d = 1; cells.length < total; d++) cells.push(h('span', 'cal-d out', d));
        const grid = h('div', 'cal', cells);
        grid.style.gridTemplateRows = `auto repeat(${total / 7 - 1}, 1fr)`;
        const prev = h('button', 'cal-nav', '‹'), next = h('button', 'cal-nav', '›');
        // Each arrow is named by the month it shows, which Intl words in every language.
        // Locales whose default calendar uses non-Gregorian month boundaries (e.g. Persian Solar Hijri)
        // must use the Gregorian month name to match the Gregorian day grid above.
        const defaultCal = new Intl.DateTimeFormat(LOCALE).resolvedOptions().calendar;
        const calOpt = /^(?:persian|islamic|hebrew|chinese|dangi)/.test(defaultCal) ? { calendar: 'gregory' } : {};
        const monthName = (d) => new Date(y, m + d, 1).toLocaleDateString(LOCALE, { ...calOpt, month: 'long', year: 'numeric' });
        prev.setAttribute('aria-label', monthName(-1));
        next.setAttribute('aria-label', monthName(1));
        const name = h('span', 'cal-month' + (offset ? ' away' : ''), monthName(0));
        prev.addEventListener('click', (e) => { e.stopPropagation(); browse(offset - 1); });
        next.addEventListener('click', (e) => { e.stopPropagation(); browse(offset + 1); });
        name.addEventListener('click', (e) => { if (offset) { e.stopPropagation(); browse(0); } });
        box.replaceChildren(h('div', 'w-title', prev, name, next,
          h('span', 'w-sub', tp('Week ') + weekNumber(now, firstDay))), grid);
      },
      destroy() { clearTimeout(back); },
    };
    return self;
  },
};

function weekNumber(d, firstDay) {
  if (firstDay === 1) return isoWeek(d);
  const start = Date.UTC(d.getFullYear(), 0, 1);
  const leadingDays = (new Date(start).getUTCDay() - firstDay + 7) % 7;
  const elapsed = (Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()) - start) / 86400000;
  return 1 + Math.floor((elapsed + leadingDays) / 7);
}

export function isoWeek(d) {
  const t = new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()));
  t.setUTCDate(t.getUTCDate() + 4 - (t.getUTCDay() || 7));
  return Math.ceil(((t - Date.UTC(t.getUTCFullYear(), 0, 1)) / 86400000 + 1) / 7);
}

/**
 * A Pomodoro sequence from text such as "25 focus, 5 break, 25 focus, 15 long" ("focus 25", "25 min long break" and
 * "f / b / l" work too). Returns { steps, bad }: steps is null when the text is empty or not understood.
 */
export function parsePomodoro(text) {
  const kindOf = (k) => (/^l/i.test(k) ? 'long' : /^(b|s)/i.test(k) ? 'break' : 'focus');
  const KIND = '(focus|work|f|short\\s*break|break|b|long\\s*break|long|l)';
  const re = new RegExp(`^(?:${KIND}\\s*(\\d{1,3})\\s*(?:m|min|minutes?)?|(\\d{1,3})\\s*(?:m|min|minutes?)?\\s*${KIND})$`, 'i');
  const steps = [];
  for (const raw of String(text || '').split(/[,;\n]+/)) {
    const part = raw.trim();
    if (!part) continue;
    const m = part.match(re);
    const min = m ? +(m[2] || m[3]) : 0;
    if (!m || min < 1 || min > 600) return { steps: null, bad: part };
    steps.push({ kind: kindOf(m[1] || m[4]), ms: min * 60_000 });
    if (steps.length > 48) return { steps: null, bad: 'more than 48 steps' };
  }
  return { steps: steps.length ? steps : null, bad: null };
}

// ---------------------------------------------------------------- focus history (#350)
// Finished Pomodoro focus minutes per local day, shared by every timer on the panel and shown by the Focus history
// widget. Kept only while that widget is on the panel, and only for the last seven days.
const FOCUS_KEY = 'focus-history';
const dayKey = (d) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
/** The last seven days, oldest first, today last (at noon, so a daylight-saving change can't skip or repeat a day). */
function lastWeek() {
  const noon = dayTime(); noon.setHours(12, 0, 0, 0);
  return Array.from({ length: 7 }, (_, i) => { const d = new Date(noon); d.setDate(noon.getDate() - 6 + i); return d; });
}
/** A Focus history widget the panel shows: on a page that is on, on its own or as a card of a Smart Stack that is on. */
function focusHistoryShown() {
  return (cfg.pages || []).some((p) => p.enabled !== false && (p.widgets || []).some((w) => w.type === 'focushistory'
    || (w.type === 'stack' && parseWidgets(w.options?.widgets).some((c) => c.type === 'focushistory'))));
}
/** The stored minutes of the last seven days only; days before them are dropped from storage too, once today is known. */
function focusWeek() {
  const keep = new Set(lastWeek().map(dayKey)), all = !dayReady(), old = store.get(FOCUS_KEY, null), hist = {};
  if (!old || typeof old !== 'object') return hist;
  for (const [k, v] of Object.entries(old)) if (all || keep.has(k)) hist[k] = +v || 0;
  if (Object.keys(hist).length !== Object.keys(old).length) store.set(FOCUS_KEY, hist);
  return hist;
}
/** Adds a finished focus step to the day it ended, by the computer's clock. */
function addFocusMinutes(endedAt, minutes) {
  const hist = focusWeek(), k = dayKey(dayTime(endedAt));
  if (dayReady() && !new Set(lastWeek().map(dayKey)).has(k)) return;
  hist[k] = (hist[k] || 0) + minutes;
  store.set(FOCUS_KEY, hist);
}

/**
 * The timers of the Pomodoro widgets, one per sequence (#741): widgets with the same sequence share one timer, so
 * starting, pausing, restarting or skipping on one page does the same on the others. owners counts the widgets on it.
 */
const POMO = new Map();
/**
 * Focus minutes of the focus steps that are running or paused, not yet in the history: the Focus history shows them as
 * they go, and they drop out again when the step is restarted or skipped (#741).
 */
function liveFocusMinutes(now = Date.now()) {
  let ms = 0;
  for (const { st } of POMO.values()) {
    if (st.phase !== 'focus' || !(st.stepMs > 0)) continue;
    const left = st.endsAt ? Math.max(0, st.endsAt - now) : +st.left || 0;
    ms += Math.min(st.stepMs, Math.max(0, st.stepMs - left));
  }
  return ms / 60_000;
}

W.pomodoro = {
  needs: ['tick'],
  always: true, // the alarm goes off on whatever page is showing
  create(box, { o, page, w }) {
    const key = `pomo:${page.id}/${w.id}`;
    const minutes = (v, d, max) => Math.min(max, Math.max(1, +v || d)) * 60_000;
    const focus = { kind: 'focus', ms: minutes(o.focus, 25, 180) }, brk = { kind: 'break', ms: minutes(o.break, 5, 60) };
    const long = { kind: 'long', ms: minutes(o.longBreak, 15, 120) };
    const every = Math.min(12, Math.max(0, Math.floor(+o.longEvery || 0)));
    const rounds = Math.min(99, Math.max(0, Math.floor(+o.rounds || 0)));
    const custom = parsePomodoro(o.sequence);
    // the plan: the own sequence, or focus / break with a long break after every N focus sessions
    let plan = custom.steps;
    if (!plan) {
      plan = [];
      if (!every) plan.push(focus, brk);
      else for (let i = 0; i < every; i++) plan.push(focus, i === every - 1 ? long : brk);
    }
    // "Start each step with a tap" (#1072): a finished step waits on the next one until ▶ is tapped
    const tap = o.tapToStart === true;
    // a timer that waits for a tap is not shared with one that doesn't; without the option the key stays as before
    const sig = plan.map((s) => `${s.kind[0]}${s.ms / 60_000}`).join(' ') + `/${rounds}` + (tap ? '/tap' : '');
    const focusTotal = plan.filter((s) => s.kind === 'focus').length;
    const today = dayToday();
    let st = store.get(key, null);
    if (!st || typeof st !== 'object') st = { phase: 'focus', endsAt: null, left: plan[0].ms, count: 0, day: today };
    if (st.sig === undefined) {
      // state from before sequences (focus / break only): keep a running timer where it is
      st.step = st.phase === 'break' && plan.length > 1 ? 1 : 0;
      st.round = 0;
      st.sig = sig;
    } else if (st.sig !== sig) {
      // the sequence was changed in the settings: start it from the beginning
      // saved: 0, so a reset state never replaces a timer that already runs this sequence on another widget
      Object.assign(st, { step: 0, round: 0, endsAt: null, left: plan[0].ms, sig, saved: 0 });
    }
    if (!(st.step >= 0 && st.step < plan.length)) st.step = 0;
    if (today && st.day !== today) { if (st.day) st.count = 0; st.day = today; }
    // one timer per sequence: the first widget brings its state; after a reload the state saved last wins
    let shared = POMO.get(sig);
    if (!shared) POMO.set(sig, shared = { st, owners: 0 });
    else if ((st.saved || 0) > (shared.st.saved || 0)) Object.assign(shared.st, st);
    shared.owners++;
    st = shared.st;
    const save = (changed = true) => {
      st.phase = plan[st.step].kind;
      st.stepMs = plan[st.step].ms;
      if (changed) st.saved = Date.now();
      store.set(key, st);
    };
    save(false);
    const dial = h('div', 'g-dial'), time = h('div', 'g-val'), phase = h('div', 'g-label'), count = h('div', 'g-sub');
    const play = labelled(h('button', 'pb main', icon('play')), t('w.a.start')), reset = labelled(h('button', 'pb', icon('rotate-ccw')), t('w.a.restart')), skip = labelled(h('button', 'pb', icon('skip-forward')), t('w.a.skip'));
    dial.append(time);
    box.append(h('div', 'timer-layout', dial, phase, count, h('div', 'pomo-btns', reset, play, skip)));
    let svg = null;
    const total = () => plan[st.step].ms;
    const remaining = () => (st.endsAt ? Math.max(0, st.endsAt - Date.now()) : st.left);
    /** Moves to the next step; returns true when the last round of the sequence is over (the timer then stops). */
    const advance = (manual) => {
      if (plan[st.step].kind === 'focus' && !manual) {
        st.count++;
        // for the Focus history widget: the day the step ended, so one across midnight, or one that ended while the panel
        // was closed, counts on the day it finished
        if (focusHistoryShown()) addFocusMinutes(st.endsAt || Date.now(), plan[st.step].ms / 60_000);
      }
      st.step++;
      if (st.step >= plan.length) { st.step = 0; st.round = (st.round || 0) + 1; }
      st.left = total();
      const finished = rounds > 0 && st.round >= rounds;
      if (finished) st.round = 0;
      st.endsAt = manual || finished || tap ? null : Date.now() + st.left;
      save();
      return finished;
    };
    const label = () => {
      const s = plan[st.step];
      if (s.kind === 'long') return t('w.longBreak');
      if (s.kind === 'break') return t('w.break');
      const n = plan.slice(0, st.step + 1).filter((x) => x.kind === 'focus').length;
      return focusTotal > 1 ? `${t('w.focus')} ${n}/${focusTotal}` : t('w.focus');
    };
    const render = () => {
      // "today" starts over at midnight also while the panel stays open
      const day = dayToday();
      if (day && st.day !== day) { if (st.day) st.count = 0; st.day = day; save(); }
      if (st.endsAt && remaining() <= 0) {
        const was = plan[st.step].kind;
        const finished = advance(false);
        alarmWake();
        buzz(finished ? '0,200,120,200,120,200,120,600' : '0,200,120,200,120,400');
        if (o.sound === true) chime(o.soundVolume, finished);
        const next = plan[st.step].kind;
        toast(finished ? tp('Sequence finished, well done')
          : next === 'long' ? tp('Time for a long break') : next === 'break' ? tp('Time for a break')
            : was === 'focus' ? tp('Next focus session') : tp('Back to focus'), 'ok', '🍅 Pomodoro', 5);
      }
      const left = remaining();
      const kind = plan[st.step].kind;
      box.classList.toggle('brk', kind !== 'focus');
      box.classList.toggle('long', kind === 'long');
      box.classList.toggle('run', !!st.endsAt);
      if (svg) svg.remove();
      dial.insertAdjacentHTML('afterbegin', ringSvg(100 * (1 - left / total())));
      svg = dial.firstElementChild;
      time.textContent = fmtTime(left + 999);
      phase.textContent = label();
      const tomatoes = st.count ? '🍅'.repeat(Math.min(st.count, 6)) + (st.count > 6 ? ` ×${st.count}` : '') : t('w.noSessionsToday');
      count.replaceChildren(rich(custom.bad ? tpv('Sequence not understood: "{seq}"', { seq: custom.bad })
        : rounds > 1 ? tpv('Round {n}/{total}', { n: (st.round || 0) + 1, total: rounds }) + ` · ${tomatoes}` : tomatoes));
      // the tomato icons are decorative (aria-hidden), so say the count in words for screen readers
      if (st.count && !custom.bad) count.append(h('span', 'sr-only', ' ' + t('w.a.sessionsToday', { n: st.count })));
      play.replaceChildren(icon(st.endsAt ? 'pause' : 'play'));
      labelled(play, t(st.endsAt ? 'w.a.pause' : 'w.a.start'));
    };
    play.addEventListener('click', () => {
      haptic();
      if (st.endsAt && remaining() <= 0) {
        render();
        if (!st.endsAt) return;
      }
      if (st.endsAt) { st.left = remaining(); st.endsAt = null; } else st.endsAt = Date.now() + st.left;
      save(); render();
    });
    // ↺ restarts this step; pressed again on a step that has not started, it goes back to the start of the sequence
    reset.addEventListener('click', () => {
      haptic();
      if (!st.endsAt && st.left === total()) { st.step = 0; st.round = 0; }
      st.endsAt = null; st.left = total(); save(); render();
    });
    skip.addEventListener('click', () => { haptic(); advance(true); render(); });
    return {
      update: render,
      destroy() {
        // the widget's own key gets the shared state, so a widget that stays after a rebuild doesn't bring back an older one
        store.set(key, st);
        if (--shared.owners <= 0 && POMO.get(sig) === shared) POMO.delete(sig);
      },
    };
  },
};

W.focushistory = {
  needs: ['tick'],
  create(box) {
    const total = h('span', 'fh-total'), line = h('div', 'fh-line'), plot = h('div', 'fh-plot'), days = h('div', 'fh-days');
    const guide = h('div', 'fh-guide'), tip = h('div', 'fh-tip');
    guide.hidden = tip.hidden = true;
    line.setAttribute('role', 'img');
    line.append(plot, guide, tip);
    box.append(h('div', 'w-title', h('span', 'fh-name', t('w.focusHistTitle')), total), line, days);
    let shown = '', week = [], mins = [], sel = -1, timer = null;
    const weekday = (d) => new Intl.DateTimeFormat(LOCALE, { weekday: 'short' }).format(d);
    /** Marks one day with a line through its point and its minutes on top; -1 clears the mark. */
    const select = (i) => {
      sel = i;
      guide.hidden = tip.hidden = i < 0;
      [...days.children].forEach((s, j) => { s.classList.toggle('sel', j === i); s.setAttribute('aria-pressed', String(j === i)); });
      if (i < 0) return;
      const x = ((i + 0.5) / 7) * 100;
      guide.style.left = `${x}%`;
      tip.style.left = `clamp(48px, ${x}%, calc(100% - 48px))`; // the label stays inside the card at either end
      tip.textContent = `${weekday(week[i])} · ${t('w.focusMin', { n: mins[i] })}`;
    };
    // a tap or a hold on the line or a weekday shows that day; a hold keeps it while the finger stays, and it clears a
    // moment after the finger lifts. A second tap on the same day closes it. A finger that moves is a swipe: nothing is
    // marked and nothing is prevented, so the page still turns.
    let down = null, holdTimer = null;
    const release = () => { clearTimeout(timer); timer = setTimeout(() => select(-1), 4000); };
    const end = (e) => {
      if (!down) return;
      const p = down;
      down = null;
      clearTimeout(holdTimer);
      document.removeEventListener('pointermove', move);
      if (e.type === 'pointercancel') { if (p.held) select(-1); return; } // the browser took the touch for a swipe
      if (!p.held) { if (p.i === sel) { clearTimeout(timer); select(-1); return; } haptic(); select(p.i); }
      release();
    };
    const move = (e) => {
      if (down && Math.hypot(e.clientX - down.x, e.clientY - down.y) > 10) {
        if (down.held) select(-1);
        down = null;
        clearTimeout(holdTimer);
        document.removeEventListener('pointermove', move);
      }
    };
    const press = (e) => {
      const r = line.getBoundingClientRect();
      const i = Math.min(6, Math.max(0, Math.floor(((e.clientX - r.left) / r.width) * 7)));
      down = { x: e.clientX, y: e.clientY, i, held: false };
      clearTimeout(holdTimer);
      holdTimer = setTimeout(() => { if (down) { down.held = true; clearTimeout(timer); haptic(); select(i); } }, 250);
      document.addEventListener('pointermove', move);
      document.addEventListener('pointerup', end, { once: true });
      document.addEventListener('pointercancel', end, { once: true });
    };
    line.addEventListener('pointerdown', press);
    days.addEventListener('pointerdown', press);
    // a keyboard (Enter or Space on a weekday) does what a tap does; a finger's click is handled on pointerdown above
    days.addEventListener('click', (e) => {
      const b = e.target.closest('button');
      if (!b || e.detail !== 0) return;
      const i = [...days.children].indexOf(b);
      if (i === sel) { clearTimeout(timer); select(-1); } else { select(i); release(); }
    });
    return {
      update() {
        week = lastWeek();
        const keys = week.map(dayKey), hist = keys[6] === shown.slice(0, 10) ? store.get(FOCUS_KEY, {}) || {} : focusWeek();
        // today also shows the focus step that is still going
        const live = liveFocusMinutes();
        mins = keys.map((k, i) => Math.round((+hist[k] || 0) + (i === 6 ? live : 0)));
        const sig = keys[6] + '|' + mins.join(',') + '|' + LOCALE;
        if (sig === shown) return;
        shown = sig;
        // 0 at the bottom, so a quiet week stays low; each point sits above its weekday, today last with a dot
        const max = Math.max(...mins, 1);
        const pts = mins.map((m, i) => [r1(((i + 0.5) / 7) * 100), r1(37 - (m / max) * 34)]);
        // numbers only, as with ringSvg; vector-effect keeps the line and the dot round when the box is stretched
        plot.innerHTML = '<svg viewBox="0 0 100 40" preserveAspectRatio="none" aria-hidden="true">'
          + `<polyline points="${pts.map((p) => p.join(',')).join(' ')}" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round" vector-effect="non-scaling-stroke"/>`
          + `<path d="M${pts[6][0]} ${pts[6][1]}h0" stroke="currentColor" stroke-width="8" stroke-linecap="round" vector-effect="non-scaling-stroke"/></svg>`;
        line.dataset.minutes = mins.join(',');
        line.setAttribute('aria-label', t('w.a.focusWeek', { list: week.map((d, i) => `${weekday(d)} ${mins[i]}`).join(', ') }));
        days.replaceChildren(...week.map((d, i) => {
          const b = h('button', i === 6 ? 'today' : null, weekday(d));
          b.type = 'button';
          b.setAttribute('aria-label', `${weekday(d)} · ${t('w.focusMin', { n: mins[i] })}`);
          return b;
        }));
        total.textContent = t('w.focusMin', { n: mins.reduce((a, b) => a + b, 0) });
        select(sel); // a marked day keeps its mark, with the new minutes
      },
    };
  },
};

W.countdown = {
  needs: ['tick'],
  create(box, { o }) {
    const m = String(o.target || '').trim().match(/^(\d{4})-(\d{2})-(\d{2})(?:[ T](\d{1,2}):(\d{2})(?::(\d{2}))?)?$/);
    let target = NaN;
    if (m) {
      const [, year, month, day, hour = '0', minute = '0', second = '0'] = m;
      const date = new Date(0);
      date.setFullYear(+year, +month - 1, +day);
      date.setHours(+hour, +minute, +second, 0);
      if (date.getFullYear() === +year && date.getMonth() === +month - 1 &&
          date.getDate() === +day && +hour < 24 && +minute < 60 && +second < 60) {
        // the time is checked as numbers: one the clocks skip (spring forward) still counts, moved on like before
        target = date.getTime();
      }
    }
    const big = h('div', 'cd-v'), sub = h('div', 'cd-s');
    box.append(h('div', 'cd-l', o.label || tp('Countdown')), big, sub);
    if (Number.isNaN(target)) { big.textContent = '—'; sub.textContent = t('w.setDateFormat'); return {}; }
    sub.textContent = new Date(target).toLocaleDateString(LOCALE, { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' }) + ', ' + fmtHM(new Date(target));
    return {
      update() {
        let d = target - wallNow().getTime();
        const past = d < 0;
        d = Math.abs(d);
        const days = Math.floor(d / 86400000), hrs = Math.floor((d % 86400000) / 3600000), mins = Math.floor((d % 3600000) / 60000), secs = Math.floor((d % 60000) / 1000);
        big.textContent = (past ? '+' : '') + (days ? `${days}d ${hrs}h` : hrs ? `${hrs}h ${pad(mins)}m` : `${mins}:${pad(secs)}`);
        box.classList.toggle('past', past);
      },
    };
  },
};

const NOTE_MAX = 500;

W.note = {
  bare: true, needs: [],
  create(box, { o, page, w }) {
    const paint = () => {
      const text = String(o.text ?? '');
      box.style.setProperty('--n', o.color || '#fbbf24');
      box.style.setProperty('--nf', text.length < 25 ? 15 : text.length < 70 ? 10.5 : text.length < 160 ? 8 : 6.5);
      box.replaceChildren(h('div', 'note-t', text));
    };
    paint();
    if (PREVIEW || String(w.id).includes(':')) return {};
    box.addEventListener('click', () => {
      if (!$('overview').hidden) return;
      haptic();
      const wrap = h('div', 'note-edit');
      // where the browser makes the visible area shorter for the keyboard, the editor stays inside it
      const vv = window.visualViewport;
      const fit = () => {
        if (!wrap.isConnected) { vv.removeEventListener('resize', fit); return; } // removed some other way
        wrap.style.top = vv.offsetTop + 'px';
        wrap.style.height = vv.height + 'px';
        wrap.style.bottom = 'auto';
      };
      vv?.addEventListener('resize', fit);
      // every way out closes through here, so no resize listener outlives the editor
      const close = () => { vv?.removeEventListener('resize', fit); wrap.remove(); };
      wrap.close = close; // Escape and Back (main.js) close through it too
      wrap.onclick = (e) => { if (e.target === wrap) close(); };
      const card = h('div', 'note-card');
      const ta = document.createElement('textarea');
      ta.className = 'note-ta';
      ta.value = String(o.text ?? '');
      let opened = cfgVersion;
      let unsure = null; // the text of a save that timed out: the agent may have stored it anyway
      ta.maxLength = NOTE_MAX;
      ta.rows = 6;
      const row = h('div', 'note-actions');
      const cancel = h('button', 'btn sm', t('w.note.cancel'));
      cancel.onclick = () => close();
      const save = h('button', 'btn primary sm', t('w.note.save'));
      save.onclick = async () => {
        const submitted = ta.value;
        save.disabled = true;
        ta.disabled = true;
        try {
          const path = '/widget/' + encodeURIComponent(page.id) + '/' + encodeURIComponent(w.id)
            + '/note?text=' + encodeURIComponent(submitted) + '&version=' + encodeURIComponent(opened ?? '');
          const mark = configMark();
          const result = await api(path, 'POST', 8000);
          o.text = submitted;
          // A read issued during the POST may have observed either side of the write.
          // Without an intervening read, the config the panel holds gets the text first, then the version, so an identical refresh keeps
          // it and a rebuild doesn't bring the old text back; reads that started before the save can't apply over it
          if (!configReadSince(mark)) {
            const saved = (cfg.pages || []).find((p) => p.id === page.id)?.widgets?.find((x) => x.id === w.id);
            if (saved) { saved.options = { ...(saved.options || {}), text: submitted }; store.set('cfg', cfg); }
            localWriteStored(result?.version);
          } else {
            // Preserve an already-applied version, fence off pending pre-ack reads and reconcile
            // with a fresh read in case the applied one still contained the old note.
            localWriteStored();
            void loadConfig();
          }
          paint();
          // a refresh while the editor was open rebuilt the page under it: draw the new widget from the updated config
          if (!box.isConnected) buildLayout();
          close();
        } catch (error) {
          if (error?.status === 409) {
            // a save that timed out may have been stored: then this conflict is our own, so save again on top of it
            if (unsure != null) {
              const earlier = unsure;
              unsure = null;
              // read the agent's config without applying it: a rebuild now would replace this widget under the editor
              const current = await api('/config').catch(() => null);
              if (!wrap.isConnected) return; // the editor was closed meanwhile: nothing to save
              const now = (current?.config?.pages || []).find((p) => p.id === page.id)?.widgets?.find((x) => x.id === w.id)?.options?.text;
              if (now === earlier && current?.version != null) {
                opened = current.version;
                return save.onclick();
              }
            }
            close();
            toast(t('w.note.changed'));
            return;
          }
          // no HTTP answer (a timeout or a dropped connection): the agent may still have stored it
          if (error?.status == null) unsure = submitted;
          save.disabled = false;
          ta.disabled = false;
          toast(t('w.note.failed'));
        }
      };
      row.append(cancel, save);
      card.append(ta, row);
      wrap.append(card);
      document.body.append(wrap);
      ta.focus();
    });
    return {};
  },
};

// Page buttons: one button per page (the ticked ones, or all), the page you are on highlighted. A tap goes there the
// same way a rule or a webhook does.
W.pagebuttons = {
  bare: true, needs: ['tick'],
  create(box, { o }) {
    const list = h('div', 'pgb');
    if (o.title) box.append(h('div', 'w-title', o.title));
    box.append(list);
    let shown = '';
    // Own button texts: lines of "page=title", where the page is its name, its number or its id (#1710).
    const names = new Map();
    for (const line of Array.isArray(o.labels) ? o.labels : []) {
      const at = String(line).indexOf('=');
      if (at > 0 && String(line).slice(at + 1).trim()) names.set(String(line).slice(0, at).trim().toLowerCase(), String(line).slice(at + 1).trim());
    }
    const nameOf = (p, i) => names.get(String(p.title || '').trim().toLowerCase()) || names.get(String(i + 1)) || names.get(String(p.id || '').toLowerCase()) || p.title || `${i + 1}`;
    const render = () => {
      const ids = Array.isArray(o.ids) ? o.ids : [];
      const all = pages.map((p, i) => ({ p, i }));
      let items = all.filter(({ p, i }) => (ids.length ? ids.includes(p.id) : i < mainCount)); // a sub page only when ticked
      if (!items.length) items = all.slice(0, mainCount); // the ticked pages are gone: show them all
      const key = items.map(({ p, i }) => `${i}:${p.id}:${p.icon || ''}:${p.title}:${nameOf(p, i)}`).join('|');
      if (key !== shown) {
        shown = key;
        list.replaceChildren(...items.map(({ p, i }) => {
          const b = h('button', 'pgb-b', p.icon ? h('span', 'pgb-i', rich(p.icon)) : null, h('span', 'pgb-t', nameOf(p, i)));
          b.type = 'button';
          b.dataset.i = i;
          b.setAttribute('aria-label', `${i + 1} · ${nameOf(p, i)}`);
          b.onclick = (e) => { e.stopPropagation(); haptic(); gotoPageRef(i + 1); };
          return b;
        }));
      }
      list.querySelectorAll('.pgb-b').forEach((b) => b.classList.toggle('on', +b.dataset.i === curPage));
      fit();
    };
    // columns for the widget's shape: buttons about twice as wide as tall, with few empty cells
    let fitted = '';
    const fit = () => {
      const n = list.children.length, W = list.clientWidth, H = list.clientHeight;
      if (!n || !W || !H) return;
      let best = 1, score = Infinity;
      for (let cols = 1; cols <= n; cols++) {
        const rows = Math.ceil(n / cols);
        const s = Math.abs(Math.log((W / cols) / (H / rows) / 2)) + 0.15 * (cols * rows - n);
        if (s < score) { score = s; best = cols; }
      }
      const value = `repeat(${best}, minmax(0, 1fr))`;
      if (value !== fitted) { fitted = value; list.style.gridTemplateColumns = value; }
    };
    const watch = typeof ResizeObserver === 'function' ? new ResizeObserver(fit) : null;
    watch?.observe(list);
    render();
    return { update: render, destroy() { watch?.disconnect(); } };
  },
};

W.label = {
  bare: true, needs: [],
  create(box, { o }) {
    box.append(h('div', 'lbl-t', o.text || ''));
    return {};
  },
};

W.command = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const out = h('div', 'cmd-o', '…'), foot = h('div', 'cmd-f', '');
    box.append(h('div', 'w-title', o.title || en('Command')), out, foot);
    let last = 0, busy = false, res = null;
    const load = async (force) => {
      if (busy) return;
      busy = true;
      try {
        res = await api(`/widget/${encodeURIComponent(page.id)}/${encodeURIComponent(w.id)}${force ? '?force=true' : ''}`, 'GET', 4000);
        const text = res.output ?? '';
        out.textContent = text || (res.running ? t('w.running') : t('w.noOutput'));
        const short = text.length <= 14 && !text.includes('\n');
        out.classList.toggle('big', short);
        box.classList.toggle('bad', res.ok === false);
      } catch (_) { if (!res) out.textContent = online ? t('w.unavailable') : '—'; }
      busy = false;
    };
    box.addEventListener('click', () => { haptic(); last = Date.now(); load(true).then(() => setTimeout(() => load(false), 1500)); });
    return {
      update() {
        if (res?.at) foot.textContent = (res.running ? 'refreshing · ' : '') + ago(res.at) + (res.durationMs ? ` · ${Math.round(res.durationMs)} ms` : '');
        if (!online || Date.now() - last < (res?.running || !res?.at ? 2000 : 5000)) return;
        last = Date.now();
        load(false);
      },
    };
  },
};

function linkYouTubeVideo(row, id) {
  if (PREVIEW || !bridge?.openYouTubeVideo || typeof id !== 'string' || !/^[A-Za-z0-9_-]{11}$/.test(id)) return;
  row.setAttribute('role', 'button');
  row.tabIndex = 0;
  row.classList.add('push-video');
  row.dataset.videoId = id;
  const open = (event) => {
    if (!event.isTrusted) return;
    haptic();
    bridge.openYouTubeVideo(id);
  };
  row.addEventListener('click', open);
  row.addEventListener('keydown', (event) => {
    if (event.key !== 'Enter' && event.key !== ' ') return;
    event.preventDefault();
    if (!event.repeat) open(event);
  });
}

W.push = {
  needs: ['push', 'tick'],
  create(box, { o }) {
    const key = o.key || '';
    const initialValue = typeof o.initialValue === 'string' || typeof o.initialValue === 'number'
      ? String(o.initialValue).trim() : '';
    let shown; // the item drawn last, or null while missing; two values can share a millisecond, so not its time
    const render = () => {
      const item = Object.prototype.hasOwnProperty.call(D.push, key) ? (D.push[key] ?? null) : null; // not Object.prototype for "__proto__"
      if (item === shown) {
        const ageEl = box.querySelector('.push-age');
        if (item && ageEl) ageEl.textContent = ago(item.at);
        return;
      }
      shown = item;
      if (!item && initialValue === '') {
        box.style.removeProperty('--c');
        box.replaceChildren(h('div', 'w-title', o.title || key), h('div', 'push-empty', t('w.noDataYet'), h('code', null, `POST /api/push/${key}`)));
        return;
      }
      const v = item ? pushView(item) : { value: initialValue };
      const lvl = levelOf(v);
      const c = v.color || LEVEL_COLOR[lvl] || '';
      if (c) box.style.setProperty('--c', c); else box.style.removeProperty('--c');
      const unit = v.unit ?? o.unit ?? '';
      const style = o.style && o.style !== 'auto' ? o.style : v.items ? 'list' : 'big';
      const title = h('div', 'w-title', v.icon ? rich(v.icon + ' ') : '', o.title || v.title || key,
        item ? h('span', 'push-age w-sub', ago(item.at)) : null);
      let body;
      if (style === 'list') {
        const items = v.items || (v.value != null ? [v.value] : []);
        body = h('div', 'push-list', items.slice(0, 30).map((x) => {
          if (x && typeof x === 'object') {
            const li = h('div', 'pl-i', h('span', 'pl-l', x.label ?? x.title ?? x.name ?? ''), h('span', 'pl-v', fmtValue(x.value ?? x.status ?? '')));
            linkYouTubeVideo(li, v.items ? x.youtubeVideoId : item?.data?.youtubeVideoId);
            const lc = LEVEL_COLOR[x.level || levelOf({ value: x.value ?? x.status })];
            if (lc) li.style.setProperty('--lc', lc);
            return li;
          }
          const li = h('div', 'pl-i', h('span', 'pl-l', fmtValue(x)));
          if (!v.items) linkYouTubeVideo(li, item?.data?.youtubeVideoId);
          return li;
        }));
      } else if (style === 'gauge') {
        const min = v.min ?? (typeof o.min === 'number' ? o.min : 0), max = v.max ?? (typeof o.max === 'number' ? o.max : 100);
        const num = typeof v.value === 'number' ? v.value : parseFloat(v.value);
        const pct = v.progress != null ? v.progress * 100 : Number.isFinite(num) ? ((num - min) / (max - min || 1)) * 100 : 0;
        const dial = h('div', 'g-dial');
        dial.innerHTML = ringSvg(pct);
        dial.appendChild(h('div', 'g-val', fmtValue(v.value ?? Math.round(pct)), h('small', null, unit)));
        box.style.setProperty('--q', c || 'var(--cpu)');
        body = h('div', 'push-gauge', dial, v.sub ? h('div', 'g-sub', v.sub) : null);
      } else {
        body = h('div', 'push-big', h('div', 'pv', fmtValue(v.value), unit ? h('small', null, unit) : null),
          v.sub ? h('div', 'ps', String(v.sub)) : null,
          v.progress != null ? h('div', 'track', h('i')) : null);
        const bar = body.querySelector('.track i');
        if (bar) bar.style.width = Math.max(0, Math.min(100, v.progress * 100)) + '%';
      }
      if (style !== 'list') linkYouTubeVideo(body, item?.data?.youtubeVideoId);
      box.className = box.className.replace(/\bps-\w+/g, '') + ' ps-' + style;
      // Follow the focused video across refreshes and reordering, never a different video in its slot.
      const active = document.activeElement;
      const videoId = box.contains(active) && active?.dataset?.videoId;
      box.replaceChildren(title, body);
      if (videoId) {
        const target = body.dataset.videoId === videoId ? body
          : Array.from(body.querySelectorAll('.push-video')).find((row) => row.dataset.videoId === videoId);
        target?.focus({ preventScroll: true });
      }
    };
    return { update: render };
  },
};

// MQTT: the connection's state from /api/mqtt/status (only a kind of error: the phone never gets the broker, the user name or a
// topic), the values of the keys it lists, read from the pushed values as a Pushed value widget reads them, and, with its
// control option on (off by default), the actions it lists: buttons, toggles and sliders defined in Settings › General ›
// MQTT › Actions. The phone sends an action's id, and for a slider a number; the topic and the message stay on the computer.
const MQTT_ERR = (kind) => 's.mqtt.err.' + (['dns', 'refused', 'timeout'].includes(kind) ? 'network' : ['tls', 'auth', 'config'].includes(kind) ? kind : 'other');
const MQTT_ARM_MS = 4000;
// the agent's refusals by their code, in the panel's language (the agent's own English words when the code is not known)
const MQTT_REFUSED = {
  'not-allowed': () => tp('This widget may not send this action.'),
  'not-connected': () => tp('MQTT is not connected.'),
  'state-unknown': () => tp('The state of this toggle is not known yet.'),
  rate: () => tp('Too many taps. Try again in a moment.'),
  refused: () => tp('The broker did not take the message.'),
  value: () => t('panel.valueRefused'),
};
W.mqtt = {
  needs: ['push', 'tick'],
  create(box, { o, page, w }) {
    // the subscriptions allow 32 keys, and a key is what a subscription row names
    const keys = [...new Set(String(o.keys || '').split(',').map((k) => k.trim()).filter(Boolean))].slice(0, 32);
    const actionIds = [...new Set(String(o.actions || '').split(',').map((k) => k.trim()).filter(Boolean))].slice(0, 32);
    let status = null, failed = false, lastKey = '';
    const load = async () => {
      try { status = await api('/mqtt/status'); failed = false; return true; } catch (_) { failed = true; return false; }
    };
    // a failed request wins over an answer kept from before: the agent may be gone, so its last state no longer holds
    // (the values stay: they are the push store's, and the next answer brings the state back)
    const stateText = () => {
      if (failed) return t('w.offline');
      if (!status) return t('w.loading');
      if (status.state === 'connected') return t('s.cd.connected');
      if (status.state === 'connecting') return t('panel.connecting');
      if (status.state === 'error') return t(MQTT_ERR(status.errorKind));
      return tp('Turn on MQTT in Settings › General › MQTT.');
    };
    // the parts that are drawn anew when something changes; the actions are built once and only updated, so a redraw
    // never ends a drag on a slider or forgets a tap waiting for its second
    const title = h('div', 'w-title'), state = h('div', 'mq-state'), body = h('div', 'mq-body'), acts = h('div', 'mq-acts');
    box.append(title, state, body, acts);

    // ---- actions: only with the widget's control option on, and only those the agent sent for it (cfg.mqttActions)
    let armed = null, armTimer = 0, actsKey = null;
    const busy = new Set(), parts = new Map();
    const disarm = () => { clearTimeout(armTimer); armed = null; refresh(); };
    const arm = (id) => { clearTimeout(armTimer); armed = id; armTimer = setTimeout(disarm, MQTT_ARM_MS); refresh(); };
    const send = async (a, value) => {
      haptic();
      clearTimeout(armTimer); armed = null;
      busy.add(a.id); refresh();
      try {
        // the agent checks this widget (and this phone's pages), not any other one that lists the action
        const q = '?widget=' + encodeURIComponent(`${page.id}/${w.id}`) + (value == null ? '' : '&value=' + encodeURIComponent(String(+(+value).toFixed(12))));
        const r = await fetch(`${API}/mqtt/action/${encodeURIComponent(a.id)}${q}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
        if (!r.ok) { const j = await r.json().catch(() => ({})); toast(MQTT_REFUSED[j.code]?.() || j.error || tp('Could not send it'), 'err'); }
      } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); }
      busy.delete(a.id); refresh();
    };
    // a tap that may need a second one: "ask first" (on by default) arms the action, and a second tap within 4 s sends it
    const tap = (a, value) => { if (busy.has(a.id)) return; if (a.askFirst !== false && armed !== a.id) { arm(a.id); return; } send(a, value); };
    const build = (defs) => {
      parts.clear();
      acts.replaceChildren(...defs.map((a) => {
        if (a.kind === 'slider') {
          const r = a.range || { min: 0, max: 100, step: 1 };
          // as many decimals as the lowest value or the step has: a 0.01 step shows 0.04, not 0, and a 0.25 minimum with a
          // 0.5 step shows 1.25, not 1.3 (what is shown is what is sent)
          const decimalsOf = (x) => Math.min(6, (String(x).split('.')[1] || '').length);
          const decimals = Math.max(decimalsOf(r.min), decimalsOf(r.step));
          const shown = (x) => x.toFixed(decimals);
          const input = h('input', 'mq-range');
          Object.assign(input, { type: 'range', min: r.min, max: r.max, step: r.step });
          input.setAttribute('aria-label', a.name);
          const val = h('b', 'mq-sv'), go = h('button', 'mq-go');
          const row = h('div', 'mq-slider', h('span', 'mq-an', a.name), input, val, go);
          const p = { row, input, val, go, dragging: false, pending: null, shown };
          input.addEventListener('pointerdown', () => { p.dragging = true; });
          // a tap that does not move the thumb fires no change: the slider follows its state again when the finger lifts
          for (const end of ['pointerup', 'pointercancel']) input.addEventListener(end, () => { p.dragging = false; });
          input.addEventListener('input', () => { val.textContent = shown(+input.value); });
          input.addEventListener('change', () => {
            p.dragging = false;
            if (a.askFirst !== false) { p.pending = +input.value; arm(a.id); } else send(a, +input.value);
          });
          go.addEventListener('click', () => { if (armed === a.id && p.pending != null) send(a, p.pending); });
          parts.set(a.id, p);
          return row;
        }
        const btn = h('button', 'mq-btn ' + (a.kind === 'toggle' ? 'toggle' : 'button'), h('span', 'mq-an', a.name), h('span', 'mq-as'));
        btn.addEventListener('click', () => tap(a));
        parts.set(a.id, { row: btn });
        return btn;
      }));
    };
    const refresh = () => {
      const all = o.control === true && Array.isArray(cfg?.mqttActions) ? cfg.mqttActions : [];
      const byId = new Map(all.map((a) => [a.id, a]));
      const defs = actionIds.map((id) => byId.get(id)).filter(Boolean);
      const key = JSON.stringify(defs);
      if (key !== actsKey) { actsKey = key; build(defs); }
      acts.hidden = !defs.length;
      for (const a of defs) {
        const p = parts.get(a.id);
        const item = a.stateKey && Object.prototype.hasOwnProperty.call(D.push, a.stateKey) ? D.push[a.stateKey] : null;
        p.row.classList.toggle('armed', armed === a.id);
        p.row.classList.toggle('busy', busy.has(a.id));
        if (a.kind === 'slider') {
          // the stored value shows where the slider stands, unless a finger is on it or a value waits to be sent
          const num = item ? +pushView(item).value : NaN;
          if (!p.dragging && armed !== a.id && Number.isFinite(num)) p.input.value = num;
          if (armed !== a.id) p.pending = null;
          p.val.textContent = p.shown(+p.input.value);
          p.go.hidden = armed !== a.id;
          p.go.textContent = tpv('Send {value}', { value: p.shown(p.pending ?? +p.input.value) });
          continue;
        }
        const on = a.kind === 'toggle' ? pushIsOn(item) : null;
        p.row.classList.toggle('on', on === true);
        p.row.querySelector('.mq-as').textContent = armed === a.id ? tp('Tap again to send') : a.kind === 'toggle' ? (on == null ? '—' : fmtValue(on)) : '';
      }
    };

    const render = () => {
      refresh();
      const items = keys.map((k) => [k, Object.prototype.hasOwnProperty.call(D.push, k) ? D.push[k] : null]); // not Object.prototype for "__proto__"
      const at = status?.lastMessageAt;
      const key = JSON.stringify([status, failed, at ? ago(at) : '', items.map(([k, it]) => [k, it ? [it.at, ago(it.at)] : null]), box.clientHeight]);
      if (key === lastKey) return;
      lastKey = key;
      const rows = items.map(([k, it]) => {
        if (!it) return h('div', 'mq-row none', h('span', 'mq-k', k), h('span', 'mq-v', t('w.noDataYet')), h('span', 'mq-age'));
        const v = pushView(it), unit = v.unit ?? '';
        const row = h('div', 'mq-row', h('span', 'mq-k', v.title || k), h('b', 'mq-v', String(v.value === undefined && Array.isArray(v.items) ? v.items.map((x) => (x && typeof x === 'object' ? JSON.stringify(x) : fmtValue(x))).join(', ') : fmtValue(v.value)).slice(0, 200), unit ? h('small', null, unit) : null), h('span', 'mq-age', ago(it.at)));
        const c = v.color || LEVEL_COLOR[levelOf(v)];
        if (c) row.style.setProperty('--c', c);
        return row;
      });
      title.replaceChildren(o.title || 'MQTT', h('span', 'w-sub mq-last', tp('Last message') + ' ' + (at ? ago(at) : '—')));
      state.className = 'mq-state ' + (failed ? 'error' : status ? status.state : 'connecting');
      state.replaceChildren(h('span', 'mq-dot'), h('span', 'mq-text', stateText()));
      // the list is drawn anew: a list scrolled down to later keys stays where it was
      const top = body.querySelector('.mq-list')?.scrollTop || 0;
      body.replaceChildren(...(rows.length ? [h('div', 'mq-list', ...rows)] : []));
      const list = body.querySelector('.mq-list');
      if (list) list.scrollTop = top;
    };
    const tick = every(5000, async () => { const ok = await load(); render(); return ok; }, 15_000);
    return { update: () => { tick(); render(); }, destroy() { clearTimeout(armTimer); } };
  },
};

W.inbox = {
  needs: ['notes', 'tick'],
  create(box, ctx) {
    const hideWhenEmpty = emptyHider(ctx);
    const list = h('div', 'inbox');
    const clear = h('button', 'mini-btn', tp('Clear'));
    clear.addEventListener('click', () => { haptic(); D.notes = []; notesChanged(); });
    const count = h('span', 'ib-n');
    box.append(h('div', 'w-title', h('span', null, en('Notifications'), count), clear), list);
    const me = {};
    if (ctx.o.tellUnread === true && ctx.page) noteTellers.set(me, ctx.page);
    list.addEventListener('click', () => { if (!PREVIEW) markNotesRead(); });
    // a new one counts as read once it has been in sight here for about three seconds: the ticks it was seen at are
    // counted, one a second, so neither the time behind the night screen nor the next notification changes its count
    const seenTicks = new WeakMap();
    let lastSeen = -Infinity; // a page or a card that comes into view gets a tick of its own, which is no second in sight
    const readInSight = () => {
      const seen = !PREVIEW && !idle() && !nightOn && !dimmed && $('overview').hidden && $('approval').hidden && pages[curPage] === ctx.page && !box.closest('.stack-item:not(.active)');
      if (!seen || performance.now() - lastSeen < 700) return;
      lastSeen = performance.now();
      const fresh = D.notes.filter((n) => n.isNew);
      for (const n of fresh) seenTicks.set(n, (seenTicks.get(n) || 0) + 1);
      markNotesRead(fresh.filter((n) => seenTicks.get(n) >= 4));
    };
    const paintNew = () => {
      const n = PREVIEW ? 0 : D.notes.filter((x) => x.isNew).length;
      count.textContent = n || '';
      if (n) count.setAttribute('aria-label', t('w.notesUnread', { n })); else count.removeAttribute('aria-label');
      for (const w of list.children) w.classList.toggle('ib-new', !!owner.get(w)?.isNew);
    };
    // the notes whose text is shown in full; kept here, as the list is drawn anew on every change
    const expanded = new WeakSet();
    // which notification each row belongs to, so that a list drawn anew can find it again
    const owner = new WeakMap();
    // one notification leaves the list and the saved ones are written again, as Clear does
    const removeNote = (n) => {
      D.notes = D.notes.filter((x) => x !== n);
      notesChanged();
    };
    const shade = (n) => noteColour(n) || 'var(--dim)';
    // the rows that are sliding out: drawn again at their end position until they are removed, never back in place
    const leaving = new WeakMap();
    // the row (with its dismiss button) slides out and is then removed; with reduced motion it is removed at once
    const leave = (n, wrap, dir) => {
      if (wrap.dataset.gone) return;
      wrap.dataset.gone = '1';
      leaving.set(n, dir);
      if (scrollBehavior() === 'auto') { removeNote(n); return; }
      wrap.classList.remove('dragging');
      wrap.style.transform = `translateX(${dir * 110}%)`;
      wrap.style.opacity = '0';
      setTimeout(() => removeNote(n), 200);
    };
    // a row expands when the text it shows is cut off: the text under its title, or a title or text on one line
    // that is ellipsized. Text that fits, and a title-only row with nothing hidden, do not expand.
    const cutOff = (e) => {
      const t2 = e.querySelector('.ib-t');
      if (t2) return t2.scrollHeight > t2.clientHeight + 1;
      const b = e.querySelector('.ib-h b');
      return !!b && b.scrollWidth > b.clientWidth + 1;
    };
    // a note with no text has nothing to show in full, whatever its title does: only text can expand
    const canExpand = (e, n) => expanded.has(n) || (!!n.text && cutOff(e));
    const row = (n) => {
      const pic = n.icon ? notePic(n.icon) : null;
      // with a title the text is in a line of its own; without one, the text is the heading
      const body = n.title && n.text ? h('div', 'ib-t', n.text) : null;
      const e = h('div', 'ib-i', h('div', 'ib-h', h('b', null, ...(pic ? [pic] : []), n.title || n.text), h('span', null, ago(n.at))), body);
      e.style.setProperty('--lc', shade(n));
      if (!body) e.classList.add('ib-only');
      if (PREVIEW) return e; // the settings preview is not interactive
      const wrap = h('div', 'ib-wrap', e);
      wrap.style.setProperty('--lc', shade(n)); // the dismiss button is a sibling of the row, so it needs the colour too
      owner.set(wrap, n);
      e.tabIndex = 0;
      e.setAttribute('role', 'button');
      const expand = (on) => {
        if (on) expanded.add(n); else expanded.delete(n);
        e.classList.toggle('open', on);
        if (canExpand(e, n)) e.setAttribute('aria-expanded', String(on));
      };
      if (leaving.has(n)) {
        // already on its way out: it stays where it is going, and takes no more touches or keys
        wrap.dataset.gone = '1';
        wrap.style.transform = `translateX(${leaving.get(n) * 110}%)`;
        wrap.style.opacity = '0';
      }
      expand(expanded.has(n));
      // the dismiss button: a real button, shown on hover and focus (and always on a touch screen), outside the row
      // so that a tap on it neither expands the row nor starts a swipe
      const x = h('button', 'ib-x', '\u00d7');
      x.type = 'button';
      x.setAttribute('aria-label', t('panel.dismiss'));
      x.title = t('panel.dismiss');
      x.addEventListener('click', () => { haptic(); leave(n, wrap, -1); });
      wrap.append(x);
      // a touch or mouse drag: a sideways one moves the row, anything more up or down is left to the list's scroll
      // (touch-action on the row is pan-y, so the browser never pans the pager from here)
      let g = null; // { id, x, y, at, mode: 'wait' | 'drag' | 'scroll', dx }
      const onWindowEnd = (ev) => end(ev, ev.type === 'pointercancel');
      const stopWatching = () => {
        window.removeEventListener('pointerup', onWindowEnd, true);
        window.removeEventListener('pointercancel', onWindowEnd, true);
      };
      e.addEventListener('pointerdown', (ev) => {
        if (g || wrap.dataset.gone || (ev.pointerType === 'mouse' && ev.button !== 0)) return;
        g = { id: ev.pointerId, x: ev.clientX, y: ev.clientY, at: Date.now(), mode: 'wait', dx: 0 };
        // the release may land anywhere on the page, not only on this row: the press is watched from the window
        window.addEventListener('pointerup', onWindowEnd, true);
        window.addEventListener('pointercancel', onWindowEnd, true);
      });
      e.addEventListener('pointermove', (ev) => {
        if (!g || ev.pointerId !== g.id || g.mode === 'scroll') return;
        const dx = ev.clientX - g.x, dy = ev.clientY - g.y;
        if (g.mode === 'wait') {
          if (Math.max(Math.abs(dx), Math.abs(dy)) < 12) return;
          if (Math.abs(dx) < 2 * Math.abs(dy)) { g.mode = 'scroll'; return; }
          g.mode = 'drag';
          // a mouse drag keeps the row's events when the pointer leaves it; a touch already has its implicit capture
          if (ev.pointerType === 'mouse') try { e.setPointerCapture(ev.pointerId); } catch (_) {}
          window.getSelection?.()?.removeAllRanges?.(); // a mouse drag does not select the text it runs over
          wrap.classList.add('dragging');
        }
        g.dx = dx;
        wrap.style.transform = `translateX(${dx}px)`;
        wrap.style.opacity = String(Math.max(0.4, 1 - Math.abs(dx) / (wrap.offsetWidth || 1)));
      });
      function end(ev, cancelled) {
        if (!g || ev.pointerId !== g.id) return;
        const s = g;
        g = null;
        stopWatching();
        // the list was drawn anew under the press (a notification arrived): this row is gone and its replacement
        // already shows the stored state, so the release changes nothing
        if (!e.isConnected) return;
        if (s.mode === 'wait') { if (!cancelled && canExpand(e, n)) expand(!expanded.has(n)); return; }
        if (s.mode !== 'drag') return;
        wrap.classList.remove('dragging');
        const dx = cancelled ? 0 : s.dx;
        const quick = Math.abs(dx) >= 40 && Math.abs(dx) >= 0.5 * (Date.now() - s.at);
        if (!cancelled && (Math.abs(dx) >= (wrap.offsetWidth || 1) * 0.4 || quick)) {
          haptic();
          leave(n, wrap, dx < 0 ? -1 : 1);
        } else {
          wrap.style.transform = '';   // springs back
          wrap.style.opacity = '';
        }
      }
      e.addEventListener('pointerup', (ev) => end(ev, false));
      e.addEventListener('pointercancel', (ev) => end(ev, true));
      // the capture was taken away (the list scrolled or the widget was redrawn under the finger): the press is over
      e.addEventListener('lostpointercapture', (ev) => end(ev, true));
      // a press that is not captured (a wait or a scroll) is forgotten when the pointer leaves; a captured drag goes on
      e.addEventListener('pointerleave', (ev) => { if (g && g.mode !== 'drag' && ev.pointerId === g.id) { g = null; stopWatching(); } });
      // keyboard: Enter or Space shows or hides the text, Delete or Backspace removes the row (Tab reaches the button)
      e.addEventListener('keydown', (ev) => {
        if (ev.key === 'Enter' || ev.key === ' ') {
          if (!canExpand(e, n)) return;
          ev.preventDefault();
          expand(!expanded.has(n));
        } else if (ev.key === 'Delete' || ev.key === 'Backspace') {
          ev.preventDefault();
          leave(n, wrap, -1);
        }
      });
      return wrap;
    };
    let shown = '', drawn = null;
    return {
      destroy: () => noteTellers.delete(me),
      update(kind) {
        if (kind === 'tick') readInSight();
        const key = D.notes.length + ':' + (D.notes[0]?.at || 0) + ':' + Math.floor(Date.now() / 60000);
        if (key === shown && kind === 'tick') return;
        // only read now: the rows stay as they are, also under a finger
        if (key === shown && D.notes === drawn) { paintNew(); return; }
        shown = key;
        drawn = D.notes;
        hideWhenEmpty(!D.notes.length);
        // keyboard focus: where it is now, by notification and by control (the row or its dismiss button)
        const cur = document.activeElement;
        const at = cur && list.contains(cur) ? Array.prototype.indexOf.call(list.children, cur.closest('.ib-wrap') || cur) : -1;
        const note = at >= 0 ? owner.get(list.children[at]) : undefined;
        const onDismiss = !!cur && cur.classList.contains('ib-x');
        list.replaceChildren(...(D.notes.length ? D.notes.map(row) : [h('div', 'empty', t('w.notifyEmpty'))]));
        paintNew();
        // now that the rows are laid out, a row says whether it can expand
        for (const w of list.children) {
          const n = owner.get(w), e = w.querySelector?.('.ib-i');
          if (!n || !e) continue;
          if (canExpand(e, n)) e.setAttribute('aria-expanded', String(expanded.has(n))); else e.removeAttribute('aria-expanded');
        }
        if (at < 0) return;
        // the same notification if it is still listed, else the one that took the removed row's place
        const same = note && Array.prototype.find.call(list.children, (w) => owner.get(w) === note);
        const target = same || list.children[Math.min(at, list.children.length - 1)];
        const el = same && onDismiss ? target.querySelector('.ib-x') : target?.querySelector?.('.ib-i') || target;
        el?.focus?.({ preventScroll: true });
      },
    };
  },
};
