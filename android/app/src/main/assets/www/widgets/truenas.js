import { LOCALE, agentClock, ago, api, curPage, degUnit, fmtDur, fmtRate, h, icon, pages, pcDeg, t, tp } from '../main.js';
import { W } from '../registry.js';
import { agentPictures, every } from './helpers.js';

// ---------------------------------------------------------------- NAS: a TrueNAS or Unraid server's overview or its pools
// The agent reads each server (Settings › General › NAS servers) through its API, read-only, only while this widget shows
// it, and the widget reads /api/truenas: the servers' names and types, the connections' states and what each server last
// said, never an address, a user, a key or a serial number. The type picks the drawing. Show picks the view: the overview
// (uptime and health; a TrueNAS server's CPU, memory and network, an Unraid server's space, alerts and disks), the pools
// (space, layout, errors, the last scrub or parity check), the alerts, the disks (their temperatures as the server keeps
// them: nothing here wakes a disk) or, for Unraid, the Docker containers. A Proxmox VE server has an overview, its storages
// (as the pools) and its virtual machines and containers (in Docker's place).

const ERRORS = ['network', 'notLocal', 'auth', 'expired', 'session', 'role', 'pinChanged', 'tls', 'notTrueNas', 'version', 'config', 'blocked'];
/** An Unraid server has its own words where the two differ (its key, its role, its API, its Strict mode). */
const UNRAID_ERRORS = ['network', 'auth', 'role', 'notUnraid', 'strict', 'config'];
/** So has a Proxmox VE one (its token, its role, its port, which a failed secure connection is about too). */
const PVE_ERRORS = ['auth', 'role', 'notProxmox'];
const err = (kind, type) => {
  const k = ['dns', 'refused', 'timeout'].includes(kind) ? 'network' : kind;
  if (type === 'proxmox' && (PVE_ERRORS.includes(k) || k === 'tls')) return t('w.truenas.pve.err.' + (k === 'tls' ? 'notProxmox' : k));
  if (type === 'proxmox' && k === 'config') return t('w.truenas.unraid.err.config'); // a key and no user, as for Unraid
  if (type === 'unraid' && UNRAID_ERRORS.includes(k)) return t('w.truenas.unraid.err.' + k);
  // a version error on a Synology server is the agent and DSM disagreeing, not a TrueNAS
  // version's: the generic words would point a DSM user at a version they have not got
  if (type === 'synology' && k === 'version') return t('w.truenas.err.blockedSynVersion');
  // DSM signs in with an account's password, not with an API key and its role
  if (type === 'synology' && k === 'auth') return t('w.truenas.err.synAuth');
  if (type === 'synology' && k === 'expired') return t('w.truenas.err.synExpired');
  if (type === 'synology' && k === 'role') return t('w.truenas.err.synRole');
  return t('w.truenas.err.' + (ERRORS.includes(k) ? k : 'other'));
};

/** Bytes as TrueNAS shows them, in powers of 1024. */
function size(b) {
  if (b == null) return '—';
  const units = [['TB', 2 ** 40], ['GB', 2 ** 30], ['MB', 2 ** 20]];
  for (const [unit, n] of units) if (b >= n) return (b / n).toFixed(b / n >= 100 ? 0 : 1) + ' ' + tp(unit);
  return Math.round(b / 1024) + ' ' + tp('KB');
}

const pct = (used, total) => (used != null && total > 0 ? Math.max(0, Math.min(100, Math.round(used / total * 100))) : null);
/** A pool that needs a look: not ONLINE, unhealthy or warned about. */
const trouble = (p) => p.healthy === false || p.warning === true || (p.status && p.status !== 'ONLINE');
/** A pool with no status and no health: neither healthy nor in trouble (warning: false says nothing of its health). */
const unknown = (p) => !p.status && p.healthy == null && p.warning !== true;
const tone = (p) => (unknown(p) ? 'unk' : !trouble(p) ? 'ok' : p.status === 'DEGRADED' || p.warning ? 'warn' : 'err');

/** A ring with the used share in its middle, built element by element. */
function ring(value, cls) {
  const NS = 'http://www.w3.org/2000/svg', r = 15.5, c = 2 * Math.PI * r, v = value ?? 0;
  const svg = document.createElementNS(NS, 'svg');
  svg.setAttribute('viewBox', '0 0 36 36');
  for (const [part, dash] of [['tn-track', null], ['tn-fill', (c * v / 100).toFixed(2) + ' ' + c.toFixed(2)]]) {
    const circle = document.createElementNS(NS, 'circle');
    for (const [k, x] of [['cx', 18], ['cy', 18], ['r', r], ['class', part]]) circle.setAttribute(k, String(x));
    if (dash) circle.setAttribute('stroke-dasharray', dash);
    svg.append(circle);
  }
  const el = h('div', 'tn-ring ' + cls);
  el.append(svg, h('b', null, value == null ? '—' : value + '%'));
  return el;
}

function head(s, title, status) {
  const el = h('div', 'kp-head', h('span', 'mq-dot'), h('b', 'kp-name', title),
    h('span', 'kp-status', s.state === 'connected' ? status : s.state === 'error' ? t('w.offline')
      : s.state === 'connecting' ? t('panel.connecting') : t('w.klipper.off')));
  el.classList.add(s.state);
  return el;
}

/** The scan's line: a scrub or resilver under way, else when the last scrub finished. */
function scan(x) {
  if (!x) return null;
  if (x.state === 'SCANNING') return t(x.function === 'RESILVER' ? 'w.truenas.resilvering' : 'w.truenas.scrubbing', { pct: x.percent ?? 0 });
  if (x.function === 'SCRUB' && x.end) return t('w.truenas.scrubbed', { when: ago(x.end) });
  return null;
}

/** A thin bar filled to a share, coloured by a state (run: a scrub or check under way). */
function gauge(value, cls) {
  return stack([[value, cls || 'ok']]);
}

/** A bar of parts side by side, each [share, class]: the memory in use and the ZFS cache, for one. */
function stack(parts) {
  return h('div', 'tn-gauge ' + (parts[0][1] || 'ok'), ...parts.filter(([v]) => v > 0).map(([v, c]) => {
    const fill = h('i', c);
    fill.style.width = Math.min(100, v) + '%';
    return fill;
  }));
}

/** A figure in large type with its units smaller: "48%", "1.2 TB", "Up 19 d 20 h". */
function big(text, cls = 'tn-v') {
  return h('b', cls, ...String(text).split(/(\d+(?:[.,]\d+)?)/).filter(Boolean).map((x) => (/\d/.test(x) ? x : h('small', null, x))));
}

/**
 * A panel of the overview, on its own background. p says how soon it goes when the tile has no room for all of them: 0
 * never, the highest first (see fit), a part of a panel given its own p on its own. In the order they go: a processor's
 * model and a pool's layout (30-40), the pools (20 on), the lines (8), the load (7), the legends (6), the uptime (5).
 */
function blk(cls, p, ...kids) {
  const el = h('div', 'tn-blk ' + cls, ...kids);
  el.dataset.p = p;
  return el;
}
const opt = (el, p) => { if (el) el.dataset.p = p; return el; };

/** A panel's top line: its icon, its grey label (or a name), and a figure or a chip on the right. */
const top = (ico, label, right, cls = 'tn-k') => h('div', 'tn-top', icon(ico, 'tn-ico'), h('span', cls, label), right ?? null);

/** How long a line goes back, and the longest wait between two readings it still joins, in ms:
 * a TrueNAS server answers every 5 s, a Synology one every 60 s (its poll is the agent's round). */
const HISTORY = 300_000, GAP = 30_000, SYN_GAP = 120_000; // 60 s wait plus three 20 s DSM calls

/**
 * Adds a reading to a server's last ones: those older than five minutes go, and after a gap (the
 * widget was on another page, or the server did not answer past its poll's wait) the line starts
 * again rather than join what it did not see.
 */
export function addReading(list, reading, gap = GAP) {
  const last = list.at(-1)?.at;
  if (last === reading.at) return list;
  if (last != null && (reading.at < last || reading.at - last > gap)) return [reading];
  return [...list.filter((x) => reading.at - x.at <= HISTORY), reading];
}

/**
 * The last readings of a figure (key) as a line over a faint area, each placed by its time, the newest on the right; max
 * scales it (else its peak). Where the figure itself was missing for longer than the gap the line breaks.
 */
export function spark(past, key, max, cls, gap = GAP) {
  const v = past.filter((x) => x[key] != null);
  if (v.length < 2) return null;
  const NS = 'http://www.w3.org/2000/svg', peak = max || Math.max(...v.map((x) => x[key])) || 1, now = past.at(-1).at;
  const pts = v.map((x) => [100 - (now - x.at) / HISTORY * 100, 29 - Math.max(0, Math.min(1, x[key] / peak)) * 27]);
  const runs = [];
  pts.forEach((p, i) => { if (i && v[i].at - v[i - 1].at <= gap) runs.at(-1).push(p); else runs.push([p]); });
  const joined = (run) => run.map(([x, y], i) => (i ? 'L' : 'M') + x.toFixed(1) + ' ' + y.toFixed(1)).join('');
  const area = (run) => joined(run) + 'L' + run.at(-1)[0].toFixed(1) + ' 30L' + run[0][0].toFixed(1) + ' 30Z';
  const svg = document.createElementNS(NS, 'svg');
  svg.setAttribute('viewBox', '0 0 100 30');
  svg.setAttribute('preserveAspectRatio', 'none');
  svg.setAttribute('class', 'tn-spark ' + (cls || 'ok'));
  for (const [c, d] of [['tn-area', runs.map(area).join('')], ['tn-line', runs.map(joined).join('')]]) {
    const path = document.createElementNS(NS, 'path');
    path.setAttribute('d', d);
    path.setAttribute('class', c);
    svg.append(path);
  }
  return svg;
}

/** One dot per disk, coloured by its state: the count and a disk in trouble are seen without reading. */
const pips = (classes) => (classes.length > 1 ? h('div', 'tn-pips', ...classes.map((c) => h('i', c))) : null);

/** The uptime, counted on from when the agent read it, on the agent's clock. */
const uptime = (info) => (info?.uptimeSec != null ? info.uptimeSec * 1000 + Math.max(0, agentClock() - (info.uptimeAt || agentClock())) : null);

/** The first panel: the verdict ([class, text], or none without pools) and how long the server has been up. */
function state(verdict, up) {
  return blk('tn-state wide', 0,
    verdict ? h('div', 'tn-health ' + verdict[0], h('span', 'mq-dot'), h('span', null, verdict[1])) : null,
    up != null ? opt(h('div', 'tn-up', icon('clock', 'tn-ico'), big(t('w.truenas.up', { dur: fmtDur(up) }), 'tn-upv')), 5) : null);
}

/** The hottest disk among these as a chip with a thermometer, warm or hot by each disk's own limits; none without any. */
function hotChip(list, heatOf) {
  const warm = list.filter((d) => d.temp != null);
  if (!warm.length) return null;
  const hottest = warm.reduce((a, b) => (b.temp > a.temp ? b : a));
  const all = warm.map(heatOf);
  return h('span', 'tn-chip ' + (all.includes('err') ? 'err' : all.includes('warn') ? 'warn' : ''), icon('thermometer', 'tn-ico'), deg(hottest.temp));
}

/**
 * Fits a card to its tile. A list of disks or pools that does not fit turns compact, smaller and with what needs a look
 * first (see lookFirst), and scrolls only if even that is too long. The overview's parts with a priority go, the least
 * needed first, until nothing is cut. A bigger tile gets everything back (as the printers' cards do, klipper.js). A
 * hidden page has no height: it waits to show.
 */
function fit(cardEl) {
  if (!cardEl?.clientHeight) return;
  for (const list of cardEl.querySelectorAll('.tn-disks, .tn-pools')) {
    list.classList.remove('compact');
    if (list.scrollHeight > list.clientHeight + 1) list.classList.add('compact');
  }
  const parts = [...cardEl.querySelectorAll('[data-p]')].map((el, i) => ({ el, p: +el.dataset.p, i }));
  for (const { el } of parts) el.classList.remove('tn-cut');
  for (const { el, p } of parts.sort((a, b) => b.p - a.p || b.i - a.i)) {
    if (cardEl.scrollHeight <= cardEl.clientHeight + 1 || !p) return;
    el.classList.add('tn-cut');
  }
}

/**
 * Where each item of a list goes once it is compact: first what needs a look, the worst first (sev 0) and the hottest
 * first among the same; the rest after, in their own order. Set as --o on each element, which only a compact list
 * uses, so the full list keeps its order.
 */
function lookFirst(els, sev, temp = () => -1) {
  const look = els.map((_, i) => i).filter((i) => sev(i) != null).sort((a, b) => sev(a) - sev(b) || temp(b) - temp(a) || a - b);
  els.forEach((el, i) => { const k = look.indexOf(i); el.style.setProperty('--o', String(k >= 0 ? k : look.length + i)); });
  return els;
}
const SEV = { err: 0, warn: 1 };

function overview(s, past = []) {
  const info = s.info || {};
  // the server's own wait joins its readings: a Synology line spans its 60 s poll (SYN_GAP),
  // a TrueNAS one its 5 s one (GAP)
  const gap = s.type === 'synology' ? SYN_GAP : GAP;
  const rows = [head(s, info.hostname || s.name, tVersion(s))];
  if (s.state === 'error') rows.push(h('div', 'st-error', err(s.errorKind, s.type)));
  if (s.state !== 'connected' && !s.info) return h('div', 'kp-card tn-card', ...rows);
  // the boot pool counts too: a degraded boot disk needs a look as much as a data pool, also on a server with no other
  // a pool whose state is unknown is named as such: the verdict says healthy only when every pool is
  const all = [...(s.pools || []), ...(s.boot ? [{ ...s.boot, name: t('w.truenas.boot') }] : [])];
  let verdict = null;
  if (all.length) {
    const bad = all.filter((p) => !unknown(p) && trouble(p)), unk = all.filter(unknown);
    const names = (list) => list.map((p) => p.name).join(', ');
    verdict = [bad.length ? (bad.some((p) => tone(p) === 'err') ? 'err' : 'warn') : unk.length ? 'unk' : 'ok',
      bad.length ? t('w.truenas.attention', { names: names(bad) }) : unk.length ? t('w.truenas.unknown', { names: names(unk) }) : t('w.truenas.healthy')];
  }
  const live = s.live || {};
  const inUse = live.memTotal && live.memAvailable != null ? live.memTotal - live.memAvailable : null;
  const mem = pct(inUse, live.memTotal), arc = inUse != null && live.arc != null ? Math.min(live.arc, inUse) : 0;
  const [rx, rxUnit] = fmtRate(live.rx), [tx, txUnit] = fmtRate(live.tx);
  // a busy CPU is worth a look; a full memory is not, ZFS keeps its cache there
  const busy = live.cpu != null && live.cpu >= 90 ? 'warn' : 'ok';
  const load = Array.isArray(info.load) ? info.load.slice(0, 3) : null;
  const cpu = blk('tn-meter cpu' + (busy === 'warn' ? ' warn' : ''), 1,
    top('cpu', t('w.truenas.cpu'), live.cpuTemp != null ? h('span', 'tn-chip tn-s', icon('thermometer', 'tn-ico'), pcDeg(live.cpuTemp) + '°') : null),
    big(live.cpu != null ? Math.round(live.cpu) + '%' : '—'),
    opt(spark(past, 'cpu', 100, busy, gap), 8),
    // the load over 1, 5 and 15 minutes, each against the number of cores
    load?.length === 3 ? opt(h('div', 'tn-load', h('span', 'tn-k', tp('Load')), ...load.map((x) => h('span', 'tn-lv', h('b', null, x.toFixed(2)),
      info.cores ? gauge(x / info.cores * 100, x >= info.cores ? 'warn' : 'ok') : null))), 7) : null,
    info.model ? opt(h('div', 'kp-info', info.model), 40) : null);
  const ram = blk('tn-meter ram', 1, top('memory-stick', t('w.truenas.memory')), big(mem != null ? mem + '%' : '—'),
    // the memory in use, the ZFS cache within it lighter
    mem != null ? stack([[(inUse - arc) / live.memTotal * 100, 'ok'], [arc / live.memTotal * 100, 'cache']]) : null,
    mem != null ? opt(h('div', 'tn-legend', h('span', 'tn-s ok', t('w.truenas.usedOf', { used: size(inUse), total: size(live.memTotal) })),
      live.arc != null ? h('span', 'tn-s cache', t('w.truenas.arc', { size: size(live.arc) })) : null), 6) : null,
    opt(spark(past, 'mem', 100, 'ok', gap), 8));
  const net = blk('tn-meter net', 1, top('network', t('w.truenas.network')),
    h('div', 'tn-rates', h('div', 'tn-rate', icon('arrow-down', 'tn-ico'), big(live.rx != null ? rx + ' ' + rxUnit : '—')),
      h('div', 'tn-rate', icon('arrow-up', 'tn-ico'), big(live.tx != null ? tx + ' ' + txUnit : '—'))),
    opt(spark(past, 'rx', 0, 'run', gap), 8));
  // a tall tile shows each pool too, the first ones to go when it is not
  const pools = (s.pools || []).map((p, i) => {
    const used = pct(p.used, p.size);
    return blk('tn-store ' + tone(p), 20 + i, top('hard-drive', p.name, h('span', 'tn-pc', trouble(p) && !unknown(p) ? h('span', 'tn-tag ' + tone(p), p.status || '?') : null,
      big(used != null ? used + '%' : '—')), 'tn-name'), gauge(used, tone(p)),
      h('div', 'tn-foot', h('span', 'tn-meta', t('w.truenas.usedOf', { used: size(p.used), total: size(p.size) })),
        opt(h('span', 'tn-meta', layoutOf(p)), 30)));
  });
  // the same three panels as an Unraid server's, first, so both overviews start alike: the space across the pools, the
  // alerts that need a look (the notices only counted), the hottest disk with a dot per disk
  const known = (s.pools || []).filter((p) => p.used != null && p.size > 0);
  const used = known.reduce((n, p) => n + p.used, 0), total = known.reduce((n, p) => n + p.size, 0);
  const space = total ? pct(used, total) : null, full = space != null && space >= FULL;
  // the agent counts every alert; its list stops at 20 (an older agent sends only the list)
  const look = s.alerts ? s.alerts.filter((a) => LEVEL[a.level]) : null;
  const looks = s.alertCount?.look ?? look?.length, notices = s.alertCount?.notices ?? (look ? s.alerts.length - look.length : 0);
  const disks = s.disks || [], heats = disks.map((d) => tClass(d, s.type));
  const temps = disks.map((d) => d.temp).filter((c) => c != null), hottest = temps.length ? Math.max(...temps) : null;
  const shared = [
    blk('tn-meter space' + (full ? ' warn' : ''), 1, top('hard-drive', t('w.truenas.unraid.space')), big(space != null ? space + '%' : '—'),
      // in a small tile the bar goes after the line under it, so the share itself still shows
      space != null ? opt(gauge(space, full ? 'warn' : 'ok'), 6) : null,
      opt(h('span', 'tn-s', total ? t('w.truenas.usedOf', { used: size(used), total: size(total) }) : '\u00a0'), 6)),
    blk('tn-meter alerts' + (look?.some((a) => LEVEL[a.level] === 'err') ? ' err' : look?.length ? ' warn' : ''), 1, top('bell', t('w.truenas.unraid.alerts')),
      big(looks != null ? String(looks) : '—'), opt(h('span', 'tn-s', notices ? t('w.truenas.unraid.info', { n: notices }) : '\u00a0'), 6)),
    blk('tn-meter disks' + (heats.includes('err') ? ' err' : heats.includes('warn') ? ' warn' : ''), 1, top('thermometer', t('w.truenas.unraid.disks')),
      big(deg(hottest)), opt(h('span', 'tn-s', disks.length ? t('w.truenas.unraid.diskCount', { n: disks.length }) : '\u00a0'), 6), opt(pips(heats), 7)),
  ];
  rows.push(h('div', 'tn-dash', state(verdict, uptime(info)), ...shared, cpu, ram, net, ...pools));
  return h('div', 'kp-card tn-card', ...rows);
}

/** A pool's layout: "RAIDZ1, 4 disks", or a single disk. */
const layoutOf = (p) => (p.disks > 1 ? t('w.truenas.disks', { layout: p.layout || '', n: p.disks }) : p.layout === 'DISK' || p.disks === 1 ? t('w.truenas.single') : p.layout);

/** "TrueNAS 25.04.2.6", as the Unraid views say "Unraid 7.2.0"; DSM's version already says "DSM". */
const tVersion = (s) => (s.info?.version ? (s.type === 'synology' ? '' : 'TrueNAS ') + s.info.version : '');

function pool(p, small, chip) {
  const used = pct(p.used, p.size), layout = layoutOf(p);
  const tag = h('span', 'tn-tag ' + tone(p), p.status || '?');
  const lines = small
    ? [h('div', 'tn-pool-name', h('b', null, p.name), tag), h('div', 'kp-info', t('w.truenas.usedOf', { used: size(p.used), total: size(p.size) }))]
    : [h('div', 'tn-pool-name', h('b', null, p.name), tag, chip),
      h('div', 'tn-l1', t('w.truenas.usedOf', { used: size(p.used), total: size(p.size) })),
      h('div', 'kp-info', [layout, scan(p.scan)].filter(Boolean).join(' · ')),
      // the disks as dots, in the pool's colour: TrueNAS says how many, not how each one is
      pips(Array(Math.min(p.disks || 0, 24)).fill(tone(p))),
      p.scan?.state === 'SCANNING' ? gauge(p.scan.percent, 'run') : null];
  if (p.errors > 0) lines.push(h('div', 'st-error', t('w.truenas.errors', { n: p.errors })));
  return h('div', 'tn-pool' + (small ? ' small' : ''), ring(used, tone(p)), h('div', 'tn-pool-text', ...lines.filter(Boolean)));
}

function pools(s) {
  const info = s.info || {};
  const rows = [head(s, info.hostname || s.name, tVersion(s))];
  if (s.state === 'error') rows.push(h('div', 'st-error', err(s.errorKind, s.type)));
  // the hottest of each pool's disks, when the server gave their temperatures
  const tHeat = (d) => ({ err: 'err', warn: 'warn' })[tClass(d, s.type)] || '';
  const all = [...(s.pools || []).map((p) => [p, false]), ...(s.boot ? [[{ ...s.boot, name: t('w.truenas.boot') }, true]] : [])];
  const list = all.map(([p, small]) => pool(p, small, small ? null : hotChip((s.disks || []).filter((d) => d.pool === p.name), tHeat)));
  if (list.length) rows.push(h('div', 'tn-pools', ...lookFirst(list, (i) => SEV[tone(all[i][0])])));
  return h('div', 'kp-card tn-card', ...rows);
}

/** The head and the connection's error; the card itself when the server has not answered yet. */
function frame(s, status) {
  const info = s.info || {};
  const rows = [head(s, info.hostname || s.name, status)];
  if (s.state === 'error') rows.push(h('div', 'st-error', err(s.errorKind, s.type)));
  return rows;
}

const LEVEL = { EMERGENCY: 'err', ALERT: 'err', CRITICAL: 'err', ERROR: 'err', WARNING: 'warn' };

function alerts(s) {
  const list = s.alerts;
  const rows = frame(s, list?.length ? String(list.length) : '');
  if (s.state !== 'connected') return h('div', 'kp-card tn-card', ...rows);
  // connected without alerts: the key's role may not read them
  if (!list) rows.push(h('div', 'tn-note', t('w.truenas.err.role')));
  else if (!list.length) rows.push(h('div', 'tn-health ok', h('span', 'mq-dot'), h('span', null, t('w.truenas.noAlerts'))));
  else rows.push(h('div', 'tn-list', ...list.map((a) => h('div', 'tn-alert ' + (LEVEL[a.level] || 'info'), h('span', 'mq-dot'),
    h('div', 'tn-alert-text', h('span', 'tn-msg', a.text || a.klass || '?')), a.at ? h('span', 'tn-age', ago(a.at)) : null))));
  return h('div', 'kp-card tn-card', ...rows);
}

/** Warm and hot for a disk of this type, in °C: spinning disks run cooler than SSDs, NVMe drives hotter. */
const LIMITS = { HDD: [45, 55], SSD: [60, 70], NVME: [70, 80] };

/** How warm a disk runs for its kind on this server: 'ok', 'warn', 'err', or 'unk' with no reading.
 *  A Synology disk's type is its DSM class (e.g. SATA), unknown to the limits: DSM's own disks are
 *  spinning ones, so they get the HDD limits. A TrueNAS disk of an unknown type is treated as an SSD:
 *  its list names only what needs the cooler HDD numbers, so the warmer SSD ones are the safe guess. */
const tClass = (d, type) => {
  // TrueNAS calls an NVMe drive an SSD: its device name tells it apart
  const [warm, hot] = LIMITS[/^nvme/.test(d.name) ? 'NVME' : String(d.type || '').toUpperCase()]
    || (type === 'synology' ? LIMITS.HDD : LIMITS.SSD);
  return d.temp == null ? 'unk' : d.temp >= hot ? 'err' : d.temp >= warm ? 'warn' : 'ok';
};

function disks(s) {
  const list = s.disks;
  const rows = frame(s, '');
  if (s.state !== 'connected') return h('div', 'kp-card tn-card', ...rows);
  if (!list) { rows.push(h('div', 'tn-note', t('w.truenas.err.role'))); return h('div', 'kp-card tn-card', ...rows); }
  if (!list.length) { rows.push(h('div', 'tn-note', t('w.truenas.noDisks'))); return h('div', 'kp-card tn-card', ...rows); }
  const deg = (c) => (c == null ? '—' : pcDeg(c) + degUnit());
  const clsOf = (d) => tClass(d, s.type);
  rows.push(h('div', 'tn-grid tn-disks', ...lookFirst(list.map((d) => {
    const cls = clsOf(d);
    const sub = [d.model, d.size ? size(d.size) : null].filter(Boolean).join(' · ');
    return h('div', 'tn-disk ' + cls,
      h('div', 'tn-disk-text', h('div', 'tn-pool-name', h('b', null, d.name), d.pool ? h('span', 'tn-tag unk', d.pool) : null),
        sub ? h('div', 'kp-info', sub) : null),
      h('div', 'tn-temp ' + cls, h('b', null, deg(d.temp)),
        d.min != null && d.max != null ? h('span', 'kp-info', t('w.truenas.lastHour', { min: pcDeg(d.min), max: deg(d.max) })) : null));
  }), (i) => SEV[clsOf(list[i])], (i) => list[i].temp ?? -1)));
  return h('div', 'kp-card tn-card', ...rows);
}

// ---------------------------------------------------------------- Unraid
// The array (when it has data disks: an Unraid 7 server can keep everything in pools), the pools, every disk, the unread
// warnings and alerts and the Docker containers. Sizes as Unraid shows them, in powers of 1000.

/** Bytes as Unraid shows them, in powers of 1000. */
function usize(b) {
  if (b == null) return '—';
  for (const [unit, n] of [['TB', 1e12], ['GB', 1e9], ['MB', 1e6]]) if (b >= n) return (b / n).toFixed(b / n >= 100 ? 0 : b / n >= 10 ? 1 : 2) + ' ' + tp(unit);
  return Math.round(b / 1000) + ' ' + tp('KB');
}

/** A share of a disk or pool that Unraid's own default calls critical. */
const FULL = 90;
const deg = (c) => (c == null ? '—' : pcDeg(c) + degUnit());
const DISK_WORDS = { DISK_DSBL: 'disabled', DISK_NP_DSBL: 'disabled', DISK_DSBL_NEW: 'disabled', DISK_NP_MISSING: 'missing', DISK_INVALID: 'invalid', DISK_WRONG: 'invalid' };
/** A disk's status in words when it needs a look; nothing for a healthy one. */
const diskWord = (status) => (DISK_WORDS[status] ? t('w.truenas.unraid.' + DISK_WORDS[status]) : status && status !== 'DISK_OK' && status !== 'DISK_NEW' ? status.replace(/^DISK_/, '') : null);

/**
 * The array's health from its parity and data disks: false when one is in trouble, null (unknown) when Unraid gave no
 * status for one, else true. They come first in the list, which never cuts them: an array has 30 disks at most.
 */
function arrayHealth(s) {
  const own = (s.disks || []).filter((d) => d.role !== 'pool');
  return own.some((d) => d.healthy === false) ? false : own.some((d) => d.healthy == null) ? null : true;
}

/** The array (only when it has data disks) and the pools, each with its space. */
function stores(s) {
  const a = s.array, list = [];
  if (a && a.disks > 0) list.push({ name: t('w.truenas.unraid.array'), used: a.used, size: a.size, healthy: arrayHealth(s) });
  return [...list, ...(s.pools || [])];
}

/**
 * What needs a look: a stopped array, a disk or a pool in trouble, a failed parity check (bad); a store almost full (warn).
 * Also the disks and pools whose health Unraid did not give (unk), which the Pools view shows grey: only a health that is
 * fully known reads as healthy.
 */
function unraidTrouble(s) {
  const a = s.array, disks = s.disks || [], bad = [], warn = [];
  if (a?.state && a.state !== 'STARTED' && !(a.state === 'NO_DATA_DISKS' && !a.disks)) bad.push(t('w.truenas.unraid.array'));
  for (const d of disks) if (d.healthy === false) bad.push(d.name);
  // a pool in trouble is named when none of its disks is: the list stops at 40 disks, the pools' disks coming last
  for (const p of s.pools || []) if (p.healthy === false && !disks.some((d) => d.pool === p.name && d.healthy === false)) bad.push(p.name);
  if (a?.parities > 0 && a.check && (a.check.status === 'FAILED' || a.check.errors > 0)) bad.push(t('w.truenas.unraid.parity'));
  for (const x of stores(s)) if ((pct(x.used, x.size) ?? 0) >= FULL) warn.push(x.name);
  // the same for an unknown health: each disk, and a pool when none of its disks is named
  const unk = disks.filter((d) => d.healthy == null).map((d) => d.name);
  for (const p of s.pools || []) if (p.healthy == null && !disks.some((d) => d.pool === p.name && d.healthy == null)) unk.push(p.name);
  return { bad, warn, unk };
}

const uHead = (s, status) => head(s, s.info?.hostname || s.name, status);
const uVersion = (s) => (s.info?.version ? 'Unraid ' + s.info.version : '');
function uFrame(s, status) {
  const rows = [uHead(s, status)];
  if (s.state === 'error') rows.push(h('div', 'st-error', err(s.errorKind, s.type)));
  return rows;
}
const card = (rows) => h('div', 'kp-card tn-card', ...rows);

/** How warm a disk runs for its kind (an SSD or NVMe drive runs hotter than a spinning disk): '', 'warn' or 'err'. */
const heat = (d) => { const [warm, hot] = d.rotational === false ? LIMITS.SSD : LIMITS.HDD; return d.temp == null ? '' : d.temp >= hot ? 'err' : d.temp >= warm ? 'warn' : ''; };
/** The warmest state among the disks, as a class to add. */
const warmth = (disks) => { const all = disks.map(heat); return all.includes('err') ? ' err' : all.includes('warn') ? ' warn' : ''; };

function uOverview(s) {
  const rows = uFrame(s, uVersion(s));
  if (s.state !== 'connected' && !s.array) return card(rows);
  let verdict = null;
  if (s.array || s.pools?.length) {
    // as for TrueNAS, the verdict says healthy only when the health of every disk and pool is known
    const { bad, warn, unk } = unraidTrouble(s);
    verdict = [bad.length ? 'err' : warn.length ? 'warn' : unk.length ? 'unk' : 'ok',
      bad.length || warn.length ? t('w.truenas.attention', { names: [...bad, ...warn].join(', ') })
        : unk.length ? t('w.truenas.unknown', { names: unk.join(', ') })
        : t(s.array?.disks > 0 ? 'w.truenas.unraid.healthy' : 'w.truenas.healthy')];
  }
  const all = stores(s), known = all.filter((x) => x.used != null && x.size > 0);
  const used = known.reduce((n, x) => n + x.used, 0), total = known.reduce((n, x) => n + x.size, 0);
  const space = total ? pct(used, total) : null, full = space != null && space >= FULL;
  const n = s.notices, alerts = n ? n.warning + n.alert : null;
  const disks = s.disks || [], down = disks.filter((d) => d.spinning === false).length;
  const temps = disks.map((d) => d.temp).filter((c) => c != null), hottest = temps.length ? Math.max(...temps) : null;
  const a = s.array;
  // a tall tile shows the array and each pool too, the first ones to go when it is not
  const panels = all.map((x, i) => {
    const isArray = a && i === 0 && a.disks > 0, share = pct(x.used, x.size);
    const cls = isArray && (a.check?.status === 'FAILED' || a.check?.errors > 0) ? 'err' : fullTone(x.used, x.size, isArray && a.state !== 'STARTED' ? false : x.healthy);
    const running = isArray && a.parities > 0 && (a.check?.status === 'RUNNING' || a.check?.status === 'PAUSED');
    const info = isArray ? [t('w.truenas.unraid.layout', { n: a.disks, p: a.parities }), a.parities > 0 ? checkLine(a.check) : null].filter(Boolean).join(' · ')
      : x.disks > 1 ? t('w.truenas.unraid.diskCount', { n: x.disks }) : t('w.truenas.single');
    return blk('tn-store ' + cls, 20 + i, top('hard-drive', x.name, h('span', 'tn-pc', big(share != null ? share + '%' : '—')), 'tn-name'),
      gauge(share, cls), running ? gauge(a.check.progress, a.check.status === 'RUNNING' ? 'run' : 'off') : null,
      h('div', 'tn-foot', h('span', 'tn-meta', t('w.truenas.usedOf', { used: usize(x.used), total: usize(x.size) })), opt(h('span', 'tn-meta', info), 30)));
  });
  rows.push(h('div', 'tn-dash', state(verdict, uptime(s.info)),
    blk('tn-meter space' + (full ? ' warn' : ''), 1, top('hard-drive', t('w.truenas.unraid.space')), big(space != null ? space + '%' : '—'),
      // in a small tile the bar goes after the line under it, so the share itself still shows
      space != null ? opt(gauge(space, full ? 'warn' : 'ok'), 6) : null,
      opt(h('span', 'tn-s', total ? t('w.truenas.usedOf', { used: usize(used), total: usize(total) }) : '\u00a0'), 6)),
    blk('tn-meter alerts' + (n?.alert ? ' err' : n?.warning ? ' warn' : ''), 1, top('bell', t('w.truenas.unraid.alerts')),
      big(alerts != null ? String(alerts) : '—'), opt(h('span', 'tn-s', n?.info ? t('w.truenas.unraid.info', { n: n.info }) : '\u00a0'), 6)),
    blk('tn-meter disks' + warmth(disks), 1, top('thermometer', t('w.truenas.unraid.disks')), big(deg(hottest)),
      opt(h('span', 'tn-s', !disks.length ? '\u00a0' : down ? t('w.truenas.unraid.spunDownOf', { n: down, total: disks.length }) : t('w.truenas.unraid.diskCount', { n: disks.length })), 6),
      opt(pips(disks.map(pip)), 7)),
    dockerPanel(s.docker, s.unanswered?.docker),
    ...panels));
  return card(rows);
}

/** The parity check's line: under way, paused, or how the last one ended. */
function checkLine(c) {
  if (!c) return null;
  if (c.status === 'RUNNING') return t('w.truenas.unraid.checking', { pct: c.progress ?? 0 });
  if (c.status === 'PAUSED') return t('w.truenas.unraid.paused', { pct: c.progress ?? 0 });
  if (c.status === 'NEVER_RUN') return t('w.truenas.unraid.never');
  if (c.status === 'FAILED') return t('w.truenas.unraid.failed');
  if (c.ended) return t(c.status === 'CANCELLED' ? 'w.truenas.unraid.cancelled' : 'w.truenas.unraid.checked', { when: ago(c.ended) });
  return null;
}

/** A disk's dot: in trouble, unknown, asleep or fine. */
const pip = (d) => (d.healthy === false ? 'err' : d.healthy == null ? 'unk' : d.spinning === false ? 'sleep' : 'ok');

/** One store's row: its ring, its name and tag, its space, what it is made of, its disks as dots, a check under way. */
function store(name, used, size, tag, tone, info, errors, dots, progress, chip) {
  const lines = [h('div', 'tn-pool-name', h('b', null, name), h('span', 'tn-tag ' + tone, tag), chip),
    h('div', 'tn-l1', t('w.truenas.usedOf', { used: usize(used), total: usize(size) })),
    info ? h('div', 'kp-info', info) : null, pips(dots || []), progress];
  if (errors > 0) lines.push(h('div', 'st-error', t('w.truenas.errors', { n: errors })));
  return h('div', 'tn-pool', ring(pct(used, size), tone), h('div', 'tn-pool-text', ...lines.filter(Boolean)));
}

const fullTone = (used, size, healthy) => (healthy === false ? 'err' : healthy == null ? 'unk' : (pct(used, size) ?? 0) >= FULL ? 'warn' : 'ok');

function uPools(s) {
  const rows = uFrame(s, uVersion(s));
  const a = s.array, list = [], tones = [];
  if (a && a.disks > 0) {
    const healthy = a.state === 'STARTED' ? arrayHealth(s) : false;
    const tone = a.check?.status === 'FAILED' || a.check?.errors > 0 ? 'err' : fullTone(a.used, a.size, healthy);
    const info = [t('w.truenas.unraid.layout', { n: a.disks, p: a.parities }), a.parities > 0 ? checkLine(a.check) : null].filter(Boolean).join(' · ');
    const running = a.parities > 0 && (a.check?.status === 'RUNNING' || a.check?.status === 'PAUSED');
    tones.push(tone);
    list.push(store(t('w.truenas.unraid.array'), a.used, a.size, a.state || '?', tone, info, a.parities > 0 ? a.check?.errors : null,
      (s.disks || []).filter((d) => d.role !== 'pool').map(pip), running ? gauge(a.check.progress, a.check.status === 'RUNNING' ? 'run' : 'off') : null,
      hotChip((s.disks || []).filter((d) => d.role !== 'pool'), heat)));
  }
  for (const p of s.pools || []) {
    const tag = p.healthy === false ? diskWord(p.status) || '!' : p.healthy ? 'OK' : '?';
    tones.push(p.errors > 0 ? 'err' : fullTone(p.used, p.size, p.healthy));
    list.push(store(p.name, p.used, p.size, tag, fullTone(p.used, p.size, p.healthy),
      p.disks > 1 ? t('w.truenas.unraid.diskCount', { n: p.disks }) : t('w.truenas.single'), p.errors,
      (s.disks || []).filter((d) => d.pool === p.name).map(pip), null, hotChip((s.disks || []).filter((d) => d.pool === p.name), heat)));
  }
  if (list.length) rows.push(h('div', 'tn-pools', ...lookFirst(list, (i) => SEV[tones[i]])));
  else if (s.state === 'connected') rows.push(h('div', 'tn-note', t('w.truenas.noDisks')));
  return card(rows);
}

function uAlerts(s) {
  const list = s.alerts;
  const rows = uFrame(s, list?.length ? String(list.length) : '');
  if (s.state !== 'connected') return card(rows);
  // connected without the alerts: the notifications did not answer. The role is named only when the agent says it was
  // the cause; any other failure gets the general text
  if (!list) rows.push(h('div', 'tn-note', err(s.unanswered?.notifications === 'role' ? 'role' : 'other', 'unraid')));
  else if (!list.length) rows.push(h('div', 'tn-health ok', h('span', 'mq-dot'), h('span', null, t('w.truenas.noAlerts'))));
  else rows.push(h('div', 'tn-list', ...list.map((a) => h('div', 'tn-alert ' + (a.level === 'ALERT' ? 'err' : 'warn'), h('span', 'mq-dot'),
    h('div', 'tn-alert-text', h('span', 'tn-msg', a.subject || a.text || '?'), a.subject && a.text ? h('span', 'kp-info', a.text) : null),
    a.at ? h('span', 'tn-age', ago(a.at)) : null))));
  return card(rows);
}

function uDisks(s) {
  const list = s.disks;
  const rows = uFrame(s, '');
  if (s.state !== 'connected') return card(rows);
  if (!list?.length) { rows.push(h('div', 'tn-note', t('w.truenas.noDisks'))); return card(rows); }
  // a disk in trouble before a hot one, then the warm ones
  const sev = (d) => (d.healthy === false || diskWord(d.status) || d.errors > 0 ? 0 : { err: 1, warn: 2 }[heat(d)]);
  rows.push(h('div', 'tn-grid tn-disks', ...lookFirst(list.map((d) => {
    const cls = d.healthy === false ? 'err' : d.temp == null ? 'unk' : heat(d) || 'ok';
    const word = diskWord(d.status);
    // a pool's other devices carry its name ("cache2" in "cache"); a device that is the whole pool needs no tag
    const tag = word ? h('span', 'tn-tag err', word) : d.pool && d.pool !== d.name ? h('span', 'tn-tag unk', d.pool) : null;
    const sub = [d.size ? usize(d.size) : null, d.spinning === false ? t('w.truenas.unraid.spunDown') : null,
      d.errors > 0 ? t('w.truenas.errors', { n: d.errors }) : null].filter(Boolean).join(' · ');
    const asleep = d.spinning === false && d.temp == null;
    return h('div', 'tn-disk ' + (asleep ? 'unk' : cls),
      h('div', 'tn-disk-text', h('div', 'tn-pool-name', h('b', null, d.name), tag), sub ? h('div', 'kp-info', sub) : null),
      h('div', 'tn-temp ' + cls, asleep ? h('b', 'tn-moon') : h('b', null, deg(d.temp))));
  }), (i) => sev(list[i]), (i) => list[i].temp ?? -1)));
  return card(rows);
}

/**
 * The overview's count of the containers: how many run of how many there are, then how many are unhealthy, in red under
 * the count (beside the title it would push the title out of a narrow panel), and one dot each in the order and colours
 * of the Docker view. When the agent says Docker did not answer, the panel says so; with no container there is none.
 */
function dockerPanel(list, why) {
  if (!list && why) {
    return blk('tn-meter docker', 2, top('container', 'Docker'), h('b', 'tn-v', '—'),
      opt(h('span', 'tn-s tn-why', why === 'role' ? err('role', 'unraid') : t('w.truenas.unraid.noDocker')), 6));
  }
  if (!list?.length) return null;
  const sick = list.filter((c) => c.healthy === false).length, run = list.filter((c) => c.state === 'RUNNING').length;
  const cls = sick ? ' err' : list.some((c) => rank(c) === 1) ? ' warn' : '';
  return blk('tn-meter docker' + cls, 2, top('container', 'Docker'),
    h('b', 'tn-v', String(run), h('small', null, ' / ' + list.length)),
    sick ? opt(h('span', 'tn-s err', icon('warn', 'tn-ico'), h('span', null, sick + ' · ' + t('w.truenas.unraid.unhealthy'))), 6) : null,
    opt(h('div', 'tn-pips', ...[...list].sort((a, b) => rank(a) - rank(b)).map((c) => h('i', ['err', 'warn', 'warn', 'ok', 'unk'][rank(c)]))), 7));
}

/**
 * A time Docker gave rounded to one unit, said in that same unit in the panel's language ("47h", "2j", "3 mths"). The
 * steps are Docker's own: hours up to two days, days up to two weeks, weeks up to two months, months up to two years. The
 * long units are not in their narrow form, where a month reads as a minute ("3m").
 */
const DOCKER_UNITS = [[60, 1, 'second'], [3600, 60, 'minute'], [172_800, 3600, 'hour'], [1_209_600, 86_400, 'day'],
  [5_184_000, 604_800, 'week'], [63_072_000, 2_592_000, 'month'], [Infinity, 31_536_000, 'year']];
function rough(sec) {
  const [, size, unit] = DOCKER_UNITS.find(([under]) => sec < under), n = Math.round(sec / size);
  try { return new Intl.NumberFormat(LOCALE, { style: 'unit', unit, unitDisplay: size > 86_400 ? 'short' : 'narrow' }).format(n); } catch { return n + ' ' + unit; }
}

/** Trouble first: unhealthy, then stopped though set to start on its own, then paused; then running, then stopped. */
const rank = (c) => (c.healthy === false ? 0 : c.state === 'EXITED' && c.autoStart ? 1 : c.state === 'PAUSED' ? 2 : c.state === 'RUNNING' ? 3 : 4);

// the containers' pictures, asked of the agent by the id it gave (four servers of 64 containers at most)
const icons = agentPictures(256);

/** A container's face: its picture, or its name's first letter while there is none; its state is a dot on it.
 *  `loadIcon` asks for the picture, once the widget is on screen, and again for one that failed. */
function containerFace(c) {
  const letter = h('span', 'tn-letter', [...c.name][0]?.toUpperCase() || '?');
  const face = h('span', 'tn-face', letter, h('span', 'mq-dot'));
  if (!c.icon) return face;
  const show = (url) => {
    if (!url) return;
    const img = h('img');
    img.alt = '';
    // the letter goes only once the picture is drawn: many are see-through, and one the browser can't read shows nothing
    img.addEventListener('load', () => { letter.remove(); face.classList.add('pic'); }, { once: true });
    img.addEventListener('error', () => img.remove(), { once: true });
    img.src = url;
    face.prepend(img);
  };
  let asked = null;
  face.loadIcon = () => {
    if (asked && !asked.failedAt) return; // shown or on its way
    const entry = icons(c.icon, '/truenas/icon?id=' + encodeURIComponent(c.icon)); // the same failed one until it is time to retry
    if (entry === asked) return;
    asked = entry;
    if (entry.url) show(entry.url); else entry.ready.then(show);
  };
  return face;
}

function uDocker(s) {
  const list = s.docker;
  const rows = uFrame(s, list ? list.filter((c) => c.state === 'RUNNING').length + '/' + list.length : '');
  if (s.state !== 'connected') return card(rows);
  // the same for Docker: the role when the agent says so, else Docker did not answer (or is off)
  if (!list) { rows.push(h('div', 'tn-note', s.unanswered?.docker === 'role' ? err('role', 'unraid') : t('w.truenas.unraid.noDocker'))); return card(rows); }
  if (!list.length) { rows.push(h('div', 'tn-note', t('w.truenas.unraid.noContainers'))); return card(rows); }
  const count = (f) => list.filter(f).length;
  const sick = count((c) => c.healthy === false);
  rows.push(h('div', 'tn-sum',
    h('span', 'ok', h('b', null, String(count((c) => c.state === 'RUNNING'))), h('span', 'tn-meta', t('w.truenas.unraid.running'))),
    h('span', count((c) => c.state === 'EXITED' && c.autoStart) ? 'warn' : '', h('b', null, String(count((c) => c.state !== 'RUNNING'))), h('span', 'tn-meta', t('w.truenas.unraid.stopped'))),
    sick ? h('span', 'err', h('b', null, String(sick)), h('span', 'tn-meta', t('w.truenas.unraid.unhealthy'))) : null));
  rows.push(h('div', 'tn-grid', ...[...list].sort((a, b) => rank(a) - rank(b) || a.name.localeCompare(b.name)).map((c) => {
    const cls = ['err', 'warn', 'warn', 'ok', 'off'][rank(c)];
    // how long it has been up, or how long ago it stopped and how (an exit code other than 0 is a failure)
    const word = c.state === 'RUNNING' ? (c.upSec != null ? t('w.truenas.up', { dur: rough(c.upSec) }) : t('w.truenas.unraid.running'))
      : c.state === 'PAUSED' ? t('w.truenas.unraid.pausedState') : t('w.truenas.unraid.stopped') + (c.exitCode ? ' (' + c.exitCode + ')' : '');
    const sub = [word, c.state === 'EXITED' && c.stoppedSec != null ? t('time.ago', { dur: rough(c.stoppedSec) }) : null,
      c.healthy === false ? t('w.truenas.unraid.unhealthy') : null, c.state === 'EXITED' && c.autoStart ? t('w.truenas.unraid.autostart') : null];
    return h('div', 'tn-app ' + cls, containerFace(c),
      h('div', 'tn-alert-text', h('span', 'tn-msg', c.name), h('span', 'kp-info', sub.filter(Boolean).join(' · '))));
  })));
  return card(rows);
}

// ---------------------------------------------------------------- Proxmox VE
// A whole cluster at once: its nodes, its virtual machines and containers, and its storages. The agent sends the lists only
// while the server answers, and no figures for a node that is down or for what runs on it. Memory in powers of 1024 and
// storages in powers of 1000, as Proxmox shows them.

const pVersion = (s) => (s.version ? 'Proxmox VE ' + s.version : '');
function pFrame(s, status) {
  const rows = [head(s, s.name, status)];
  if (s.state === 'error') rows.push(h('div', 'st-error', err(s.errorKind, s.type)));
  return rows;
}
/** How many are not in a list the agent cut (in the overview, the storages after the nodes). */
const notShown = (all, list) => (all > list.length ? h('div', 'tn-note', t('w.hermes.more', { n: all - list.length })) : null);
const nodeTone = (n) => (n.up === false ? 'err' : n.up == null ? 'unk' : 'ok');
/** A storage's name, with its node where the same name can be on several. */
const storageName = (s, x) => (x.node && s.nodes.length > 1 ? x.name + ' · ' + x.node : x.name);
const storageTone = (x) => fullTone(x.used, x.size, x.size == null ? null : true);
const guestTone = (g) => ({ RUNNING: 'ok', PAUSED: 'warn', STOPPED: 'off' })[g.state] || 'unk';
const busyTone = (pc) => (pc >= FULL ? 'warn' : 'ok');

function pOverview(s) {
  const rows = pFrame(s, pVersion(s));
  if (!s.nodes) return card(rows);
  const { nodes, storages, totals } = s; // the lists may be cut (what needs a look is in them), the totals cover all
  const bad = nodes.filter((n) => n.up === false).map((n) => n.name), unk = nodes.filter((n) => n.up == null).map((n) => n.name);
  const warn = storages.filter((x) => storageTone(x) === 'warn').map((x) => storageName(s, x));
  const verdict = [bad.length ? 'err' : warn.length ? 'warn' : unk.length ? 'unk' : 'ok',
    bad.length || warn.length ? t('w.truenas.attention', { names: [...bad, ...warn].join(', ') })
      : unk.length ? t('w.truenas.unknown', { names: unk.join(', ') }) : t('w.truenas.pve.healthy')];
  const { used, size: total, mem, memTotal } = totals;
  const space = pct(used, total), full = space != null && space >= FULL;
  // a cluster's CPU is its busiest node's: an average would hide the one that is full
  const busiest = totals.cpu != null ? { cpu: totals.cpu, name: totals.cpuNode, cpus: totals.cpus ?? null } : null, memPct = pct(mem, memTotal);
  // how many of a cluster's nodes are up; an older agent doesn't count them, and then only a whole list can say it
  const nodesUp = totals.nodesUp ?? (totals.nodes === nodes.length ? nodes.filter((n) => n.up).length : null);
  const line = (text) => opt(h('span', 'tn-s', text || '\u00a0'), 6);
  const panels = nodes.length < 2 ? [] : nodes.map((n, i) => {
    const share = pct(n.mem, n.memTotal);
    return blk('tn-store ' + nodeTone(n), 20 + i,
      top('cpu', n.name, h('span', 'tn-pc', n.up ? big(n.cpu != null ? n.cpu + '%' : '—') : h('span', 'tn-tag ' + nodeTone(n), n.up === false ? t('w.offline') : '?')), 'tn-name'),
      n.up ? gauge(n.cpu, busyTone(n.cpu)) : null,
      n.up ? h('div', 'tn-foot', h('span', 'tn-meta', t('w.truenas.memory') + ' ' + (share != null ? share + '%' : '—')),
        n.uptimeSec != null ? opt(h('span', 'tn-meta', t('w.truenas.up', { dur: fmtDur(uptime(n)) })), 30) : null) : null);
  });
  rows.push(h('div', 'tn-dash', state(verdict, nodes.length === 1 ? uptime(nodes[0]) : null),
    totals.nodes > 1 && nodesUp != null ? blk('tn-meter nodes' + (bad.length ? ' err' : ''), 2, top('network', t('w.truenas.pve.nodes')),
      h('b', 'tn-v', String(nodesUp), h('small', null, ' / ' + totals.nodes)), opt(pips(nodes.map(nodeTone)), 7)) : null,
    s.guestCount ? blk('tn-meter guests', 1, top('monitor', t('w.truenas.pve.guests')), h('b', 'tn-v', String(s.guestsRunning), h('small', null, ' / ' + s.guestCount)),
      opt(pips(s.guests.map((g) => (g.state === 'STOPPED' ? 'unk' : guestTone(g)))), 7)) : null,
    blk('tn-meter cpu' + (busiest?.cpu >= FULL ? ' warn' : ''), 1, top('cpu', t('w.truenas.cpu')), big(busiest ? busiest.cpu + '%' : '—'),
      busiest ? opt(gauge(busiest.cpu, busyTone(busiest.cpu)), 6) : null, line(busiest && [totals.nodes > 1 && t('w.truenas.pve.busiest', { name: busiest.name }),
        busiest.cpus && t('w.truenas.pve.cpus', { n: busiest.cpus })].filter(Boolean).join(' · '))),
    blk('tn-meter ram' + (memPct >= FULL ? ' warn' : ''), 1, top('memory-stick', t('w.truenas.memory')), big(memPct != null ? memPct + '%' : '—'),
      memPct != null ? opt(gauge(memPct, busyTone(memPct)), 6) : null, line(memTotal && t('w.truenas.usedOf', { used: size(mem), total: size(memTotal) }))),
    storages.length ? blk('tn-meter space' + (full ? ' warn' : ''), 1, top('hard-drive', t('w.truenas.unraid.space')), big(space != null ? space + '%' : '—'),
      space != null ? opt(gauge(space, busyTone(space)), 6) : null, line(total && t('w.truenas.usedOf', { used: usize(used), total: usize(total) }))) : null,
    ...panels, notShown(totals.nodes, nodes),
    totals.storages > storages.length ? h('div', 'tn-note', t('w.truenas.unraid.space') + ': ' + t('w.hermes.more', { n: totals.storages - storages.length })) : null));
  return card(rows);
}

function pStorages(s) {
  const rows = pFrame(s, pVersion(s)), list = s.storages;
  if (!list) return card(rows);
  if (!list.length) { rows.push(h('div', 'tn-note', t('w.truenas.pve.noStorages'))); return card(rows); }
  const tones = list.map(storageTone);
  rows.push(h('div', 'tn-pools', ...lookFirst(list.map((x, i) => store(storageName(s, x), x.used, x.size, x.size == null ? '?' : 'OK', tones[i])), (i) => SEV[tones[i]]), notShown(s.totals.storages, list)));
  return card(rows);
}

function pGuests(s) {
  const list = s.guests, rows = pFrame(s, list ? s.guestsRunning + '/' + s.guestCount : '');
  if (!list) return card(rows);
  if (!list.length) { rows.push(h('div', 'tn-note', t('w.truenas.pve.noGuests'))); return card(rows); }
  const word = { RUNNING: 'unraid.running', PAUSED: 'unraid.pausedState', STOPPED: 'unraid.stopped', UNKNOWN: 'pve.unknownState' };
  // counted from the list only when all are in it: what the others are is not known here
  const count = (state) => (state === 'RUNNING' ? s.guestsRunning : s.guestCount > list.length ? 0 : list.filter((g) => g.state === state).length);
  rows.push(h('div', 'tn-sum', ...Object.keys(word).filter((k) => k === 'RUNNING' || count(k)).map((k) =>
    h('span', { RUNNING: 'ok', PAUSED: 'warn' }[k] || '', h('b', null, String(count(k))), h('span', 'tn-meta', t('w.truenas.' + word[k]))))));
  rows.push(h('div', 'tn-grid', ...list.map((g) => {
    const share = pct(g.mem, g.memTotal);
    const sub = [g.state !== 'RUNNING' || g.cpu == null ? t('w.truenas.' + (word[g.state] || word.UNKNOWN)) : null,
      g.cpu != null ? t('w.truenas.cpu') + ' ' + g.cpu + '%' : null, share != null ? t('w.truenas.memory') + ' ' + share + '%' : null, s.nodes.length > 1 ? g.node : null];
    return h('div', 'tn-app ' + guestTone(g), h('span', 'tn-face', icon(g.kind === 'ct' ? 'container' : 'monitor', 'tn-ico'), h('span', 'mq-dot')),
      h('div', 'tn-alert-text', h('span', 'tn-msg', g.name), h('span', 'kp-info', sub.filter(Boolean).join(' · '))));
  }), notShown(s.guestCount, list)));
  return card(rows);
}

W.truenas = {
  needs: ['tick'],
  create(box, { o, page }) {
    let data = null, failed = false, okAt = 0, lastKey = '', view = null;
    const load = () => api('/truenas', 'GET', 5000).then((r) => { data = r; failed = false; }, () => { failed = true; });
    // each server's last readings, for the overview's lines: only what this widget saw, kept while it shows
    const past = new Map();
    const remember = () => {
      for (const s of data?.servers || []) {
        const l = s.live;
        if (!l?.at) { past.delete(s.name); continue; } // the live figures stopped: so do their lines
        past.set(s.name, addReading(past.get(s.name) || [], { at: l.at, cpu: l.cpu, rx: l.rx,
          mem: l.memTotal && l.memAvailable != null ? pct(l.memTotal - l.memAvailable, l.memTotal) : null },
          s.type === 'synology' ? SYN_GAP : GAP));
      }
    };
    const render = () => {
      // the times of the answer and of each read change on every poll: the minute stands in for them, so an unchanged
      // server is not rebuilt every 5 s, and the uptime and the scrub's age still move on
      const servers = data?.servers || [];
      const want = String(o.server || '').trim().toLowerCase();
      const s = want ? servers.find((x) => x.name.toLowerCase() === want) : servers[0];
      // a TrueNAS overview's lines move on with each reading, also one with the same figures;
      // a Synology alerts view draws the overview too (its API has no alerts), so its lines move the same way
      const seen = s && (!['pools', 'alerts', 'disks'].includes(o.show) || (s.type === 'synology' && o.show === 'alerts'))
        ? past.get(s.name)?.at(-1)?.at : null;
      const key = JSON.stringify([data, failed, o.show, o.server, seen, Math.floor(Date.now() / 60000)],
        (k, v) => (k === 'at' || k === 'updated' || k === 'uptimeAt' ? undefined : v));
      if (key === lastKey) return;
      lastKey = key;
      if (!data) { box.replaceChildren(h('div', 'empty', t(failed ? 'w.unavailable' : 'w.loading'))); return; }
      if (!data.enabled) { box.replaceChildren(h('div', 'empty', t('w.truenas.turnOn'))); return; }
      if (!s) { box.replaceChildren(h('div', 'empty', t(want ? 'w.truenas.notFound' : 'w.truenas.none'))); return; }
      // the type picks the drawing; Docker is an Unraid and a Proxmox view, and anything else a view does not know
      // is the overview — an alerts view on a Synology server too: its API has no alerts, so an
      // empty list (or a "role" note) would read like a permissions problem when none can fix it
      view = s.type === 'unraid'
        ? { pools: uPools, alerts: uAlerts, disks: uDisks, docker: uDocker }[o.show]?.(s) || uOverview(s)
        : s.type === 'proxmox' ? ({ pools: pStorages, docker: pGuests }[o.show] || pOverview)(s)
        : s.type === 'synology' && o.show === 'alerts' ? overview(s, past.get(s.name))
        : { pools, alerts, disks }[o.show]?.(s) || overview(s, past.get(s.name));
      // a request that failed keeps the last answer on screen, and says how old it is
      box.replaceChildren(...[failed && okAt ? h('div', 'st-error', t('w.klipper.stale', { age: ago(okAt, Date.now()) })) : null, view].filter(Boolean));
      fit(view);
    };
    // ticks also reach the neighbouring pages and the Smart Stack cards that aren't showing: the servers' state is kept ready
    // there, but the containers' pictures come from the internet, so they wait until the widget is on screen
    const visible = () => box.isConnected && !document.hidden && !document.body.classList.contains('night')
      && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    const draw = () => {
      render();
      if (visible()) for (const face of box.querySelectorAll('.tn-face')) face.loadIcon?.();
    };
    const watch = typeof ResizeObserver === 'function' ? new ResizeObserver(() => { if (view?.isConnected) fit(view); }) : null;
    watch?.observe(box);
    const tick = every(5000, async () => { await load(); if (data && !failed) { okAt = Date.now(); remember(); } draw(); });
    return { update: () => { tick(); draw(); }, destroy() { watch?.disconnect(); } };
  },
};
