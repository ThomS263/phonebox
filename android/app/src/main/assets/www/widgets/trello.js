import { API, I18n, LOCALE, PANEL_HEADERS, api, h, pulseShown, t, toast, clockNow, wallNow, wallShift, wallTime } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';
import { createTaskLists } from './task-lists.js';

// ---------------------------------------------------------------- Task board: Trello, GitHub or Microsoft To Do
// Microsoft boards fetch only their chosen view while visible. Dates are calendar days, not Trello timestamps.
const VIEWS = new Map([['all', 'All tasks'], ['today', 'Due today'], ['important', 'Important'],
  ['planned', 'Planned'], ['completed', 'Completed']]);

// The agent reads the open cards assigned to the user (Settings › General › Trello, docs/TRELLO.md), read-only, every five
// minutes while a widget or a rule uses them, so the widget reads /api/trello: each card's id, title, due date, whether
// it is done, its board, list and labels. Never a description, a comment, a member or a link. With "open" on, a tap asks
// the agent to open the card on the computer by its id; the agent opens only the link it read itself.

// Trello's label colours (its own names; "_dark" and "_light" share the base colour here)
const COLORS = { green: '#4bce97', yellow: '#e2b203', orange: '#fea362', red: '#f87168', purple: '#9f8fef', blue: '#579dff',
  sky: '#6cc3e0', lime: '#94c748', pink: '#e774bb', black: '#8590a2' };

export function labelColor(name) {
  return COLORS[String(name || '').replace(/_(dark|light)$/, '')] || null;
}

/** The boards a widget lists (its "boards" option), lower case; empty = every board. */
export function listedBoards(text) {
  return String(text ?? '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
}

/** Which group a card goes in, on the panel's clock: overdue, today, soon (the next 7 days), later or none (no due date). */
export function dueGroup(card, now = clockNow()) {
  if (card.due == null) return 'none';
  const due = wallTime(card.due).getTime(), end = wallTime(now); end.setHours(24, 0, 0, 0);
  if (card.due < now && !card.done) return 'overdue';
  if (due < end.getTime()) return 'today';
  end.setDate(end.getDate() + 6); // days, not hours: the clocks may change in between
  return due < end.getTime() ? 'soon' : 'later';
}

/** The cards a widget shows, in the agent's order (soonest first): its boards, done ones and undated ones only if asked. */
export function shownCards(cards, o, listed = listedBoards(o.boards)) {
  return (Array.isArray(cards) ? cards : []).filter((c) =>
    (o.showDone === true || !c.done) && (o.noDue !== false || c.due != null)
    && (!listed.length || listed.some((b) => String(c.board || '').toLowerCase().includes(b))));
}

/** The time for a card due today (also one already past today), else the day and month. */
function when(card) {
  if (card.due == null) return '';
  if (card.date) return new Date(card.date + 'T12:00').toLocaleDateString(LOCALE, { day: 'numeric', month: 'short' });
  const d = wallTime(card.due);
  return d.toDateString() === wallNow().toDateString()
    ? d.toLocaleTimeString(LOCALE, { hour: '2-digit', minute: '2-digit' })
    : d.toLocaleDateString(LOCALE, { day: 'numeric', month: 'short' });
}

function row(card, canOpen, open) {
  const group = dueGroup(card);
  const labels = h('span', 'tb-labels', ...(card.labels || []).slice(0, 4).map((l) => {
    const dot = h('span', 'tb-label');
    const c = labelColor(l.color);
    if (c) dot.style.background = c;
    if (l.name) dot.title = l.name;
    return dot;
  }));
  const el = h(canOpen ? 'button' : 'div', `tb-row tb-${group}${card.done ? ' tb-done' : ''}`,
    labels,
    h('span', 'tb-main', h('span', 'tb-name', card.star ? '★ ' + card.name : card.name), h('span', 'tb-where', card.board ? `${card.board} · ${card.list}` : card.list)),
    h('span', 'tb-due', card.done ? '✓' : when(card)));
  if (card.id) el.dataset.card = card.id;
  if (canOpen) { el.type = 'button'; el.onclick = () => open(card); }
  return el;
}

W.trello = {
  needs: ['tick'],
  create(box, { o, w, page }) {
    if (o.source === 'github') return createTaskLists(box, { o, w, page });
    const todo = o.source === 'todo';
    const path = todo ? '/todo?widget=' + encodeURIComponent(page.id + '/' + w.id) : '/trello';
    const listed = listedBoards(o.boards);
    let data = null, failed = false, lastKey = '', busy = false;
    const heading = todo ? I18n.tc(VIEWS.get(o.view) || 'All tasks') : t('w.trello.title');
    const title = h('div', 'w-title', heading, h('span', 'w-sub', ''));
    const body = h('div', 'tb-body');
    box.append(title, body);
    const load = () => api(path, 'GET', todo ? 20000 : 8000).then((r) => { data = r; failed = false; }, () => { failed = true; return false; });
    const open = async (card) => {
      if (busy) return;
      busy = true;
      const ctl = new AbortController();
      const timer = setTimeout(() => ctl.abort(), 8000);
      try {
        const r = await fetch(`${API}/trello/open?id=${encodeURIComponent(card.id)}&page=${encodeURIComponent(page?.id || '')}&widget=${encodeURIComponent(w?.id || '')}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS, signal: ctl.signal });
        const j = await r.json().catch(() => ({}));
        if (r.ok) toast(t('w.trello.opening'), 'ok');
        else toast(j.error || t('w.trello.openFailed'), 'err');
      } catch (_) { toast(t('panel.pcNoAnswer'), 'err'); }
      finally { clearTimeout(timer); busy = false; }
    };
    const render = () => {
      // the minute in the key, so "today" becomes "overdue" without a new answer, and the time zone, known only after the first state
      const key = JSON.stringify([data, failed, Math.floor(Date.now() / 60_000), wallShift()]);
      if (key === lastKey) return;
      lastKey = key;
      const sub = title.querySelector('.w-sub');
      const empty = (text) => { sub.textContent = ''; box.classList.remove('tb-alert'); body.replaceChildren(h('div', 'empty', text)); };
      // a failed refresh never leaves the last cards up as if they were current
      if (failed || !data) { empty(t(failed ? 'w.unavailable' : 'w.loading')); return; }
      if (!data.enabled) { empty(todo ? t('s.idx.nav') + ' → Microsoft To Do → ' + t('todo.connect') : t('w.trello.turnOn')); return; }
      const s = data.snapshot || {};
      if (!s.connected && !(s.cards || []).length) { empty(s.error || t('w.loading')); return; }
      // A To Do due date has no time. Keep it in today's group until the end of the day the panel shows
      // (the computer's with "Use the computer's time zone", which wallShift is the difference to).
      const shown = todo ? s.cards.map(c => ({ ...c, due: c.date ? new Date(c.date + 'T23:59:59.999').getTime() - wallShift() * 60_000 : null }))
        : shownCards(s.cards, o, listed);
      const overdue = shown.filter((c) => dueGroup(c) === 'overdue').length;
      sub.textContent = overdue ? t('w.trello.overdue', { n: overdue }) : shown.length ? String(shown.length) : '';
      box.classList.toggle('tb-alert', overdue > 0);
      box.title = s.connected ? '' : s.error || '';
      if (!shown.length) { empty(t(todo ? 'todo.empty' : 'w.trello.none')); return; }
      // this widget's own option: the agent checks it again for the widget that asks
      const canOpen = !todo && o.open === true && !!data.canOpen;
      // the list is drawn again each minute (today becomes overdue): keep where it was scrolled to and the focused card
      const before = body.querySelector('.tb-list');
      const top = before?.scrollTop || 0;
      const focused = before?.contains(document.activeElement) ? document.activeElement.dataset.card : null;
      const list = h('div', 'tb-list', ...shown.map((c) => row(c, canOpen, open)));
      body.replaceChildren(list);
      list.scrollTop = top;
      if (focused) [...list.children].find((r) => r.dataset.card === focused)?.focus({ preventScroll: true }); // not scrolled back to it
    };
    const tick = every(60_000, async () => { const ok = await load(); render(); return ok; }, 15_000);
    return { update: () => {
      if (todo && (document.hidden || !pulseShown(box))) return;
      tick();
      render();
    } };
  },
};
