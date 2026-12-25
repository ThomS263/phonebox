import { api, h, haptic, t, toast, store, PREVIEW } from '../main.js';
import { every } from './helpers.js';

// ---------------------------------------------------------------- Task board with GitHub as its source
// The task lists of the open issues that carry a label (docs/GITHUB-TASKS.md). The agent reads them with gh and answers
// /api/task-lists for this widget: each issue's number, title and tasks, as plain text. One issue shows at a time; a
// sideways swipe on the title bar or its arrows show the next one, and a tap on the title lists them all. Everywhere
// else on the card a swipe turns the page as usual. With the widget's own switch on, a tap on a task ticks it on GitHub.

const MAX_DOTS = 5; // more issues than this: "2 / 9" instead of dots
const PROBLEMS = { setup: 'w.tasks.setup', noGh: 'w.tasks.noGh', signedOut: 'w.tasks.signedOut', refused: 'w.tasks.refused', failed: 'w.tasks.failed' };
const TICK_PROBLEMS = { ...PROBLEMS, off: 'w.tasks.tickOff', changed: 'w.tasks.tickChanged', twice: 'w.tasks.tickTwice', refused: 'w.tasks.tickRefused' };

/**
 * Which list shows: the chosen one, or, once it is gone (its issue was closed or lost its label), the one that took its
 * place. saved is { id, at }, at being where the chosen one was.
 */
export function shownList(lists, saved) {
  const i = lists.findIndex((l) => l.id === saved?.id);
  if (i >= 0) return i;
  const at = Number.isInteger(saved?.at) ? saved.at : 0;
  return Math.max(0, Math.min(at, lists.length - 1));
}

export function createTaskLists(box, { o, w, page }) {
  const widget = `${page?.id || ''}/${w?.id || ''}`;
  const key = 'tl:' + widget;
  let saved = store.get(key, null);
  let data = null, failed = false, picking = false, lastKey = '', swiped = 0;
  let writing = null, gone = false; // the task being ticked, as { id, done }; the widget was taken away
  const canTick = o?.tick === true && !PREVIEW; // the agent checks the switch again
  const bar = h('div', 'tl-bar');
  const body = h('div', 'tb-body');
  box.classList.add('tl');
  box.append(bar, body);
  const lists = () => data?.lists || [];
  const rtl = () => getComputedStyle(box).direction === 'rtl';

  const choose = (i) => {
    saved = { id: lists()[i].id, at: i };
    if (!PREVIEW) store.set(key, saved);
    picking = false;
    haptic();
    render();
  };
  const step = (by) => {
    const n = lists().length;
    if (n > 1) choose((shownList(lists(), saved) + by + n) % n);
  };

  // The swipe belongs to the bar: its touch-action (style.css) keeps the page still
  let press = null;
  bar.addEventListener('pointerdown', (e) => { press = { x: e.clientX, y: e.clientY, id: e.pointerId }; });
  bar.addEventListener('pointercancel', () => { press = null; });
  bar.addEventListener('pointerup', (e) => {
    if (press?.id !== e.pointerId) return;
    const dx = e.clientX - press.x, dy = e.clientY - press.y;
    press = null;
    if (Math.abs(dx) < 40 || Math.abs(dx) < Math.abs(dy) * 1.5) return;
    swiped = Date.now(); // the click that may follow on the title is part of the swipe
    step((dx < 0) !== rtl() ? 1 : -1);
  });

  const button = (cls, name, label, act, ...content) => {
    const b = h('button', cls, ...content);
    b.type = 'button';
    b.dataset.do = name;
    b.setAttribute('aria-label', label);
    b.onclick = () => { if (Date.now() - swiped > 400) act(); };
    return b;
  };
  const drawBar = (all, i) => {
    const list = all[i], many = all.length > 1;
    const place = many ? t('w.tasks.place', { i: i + 1, n: all.length }) : '';
    const name = [h('span', 'tl-name', list.title), h('span', 'tl-count', `${list.done}/${list.total}`)];
    if (!many) { bar.replaceChildren(h('div', 'tl-title', h('span', 'tl-line', ...name))); return; }
    const where = all.length > MAX_DOTS ? h('span', 'tl-place', `${i + 1} / ${all.length}`)
      : h('span', 'tl-dots', ...all.map((_, n) => h('i', n === i ? 'on' : '')));
    const title = button('tl-title', 'pick', `${list.title}, ${list.done}/${list.total}, ${place}. ${t('w.tasks.pick')}`,
      () => { picking = !picking; render(); }, h('span', 'tl-line', ...name, h('span', 'tl-more', picking ? '▴' : '▾')), where);
    title.setAttribute('aria-expanded', String(picking));
    const back = rtl() ? '›' : '‹', on = rtl() ? '‹' : '›';
    bar.replaceChildren(button('tl-step', 'prev', t('w.tasks.prev'), () => step(-1), back), title,
      button('tl-step', 'next', t('w.tasks.next'), () => step(1), on));
  };
  const drawTasks = (list) => {
    const rows = list.tasks.map((task) => {
      const busy = canTick && writing?.id === task.id, done = busy ? writing.done : task.done;
      const cls = 'tl-task' + (done ? ' done' : '') + (busy ? ' busy' : '');
      const mark = h('span', 'tl-box', done ? '✓' : ''), text = h('span', 'tl-text', task.text);
      if (canTick) {
        const b = button(cls, 'task:' + task.id, task.text, () => setDone(list, task), mark, text);
        b.setAttribute('role', 'checkbox');
        b.setAttribute('aria-checked', String(done));
        b.setAttribute('aria-busy', String(busy));
        return b;
      }
      mark.setAttribute('role', 'img');
      mark.setAttribute('aria-label', t(done ? 'w.tasks.done' : 'w.tasks.open'));
      return h('div', cls, mark, text);
    });
    if (list.total > list.tasks.length) rows.push(h('div', 'tl-note', `+${list.total - list.tasks.length}`));
    return rows.length ? rows : [h('div', 'empty', t('w.tasks.noTasks'))];
  };
  // One at a time. The agent answers with the lists as GitHub has them now, whether the task was ticked or not
  const setDone = async (list, task) => {
    if (writing) return;
    writing = { id: task.id, done: !task.done };
    haptic();
    render();
    // the agent reads the issue, then writes it, and may be busy reading the others first
    const r = await api(`/task-lists/tick?widget=${encodeURIComponent(widget)}&list=${encodeURIComponent(list.id)}&task=${encodeURIComponent(task.id)}&done=${!task.done}`,
      'POST', 65_000).catch(() => null);
    writing = null;
    if (gone) return;
    if (r?.board) { newest++; data = r.board; failed = false; } // a reading still under way is older than this
    render();
    if (r?.result !== 'ok') toast(t(TICK_PROBLEMS[r?.result] || 'panel.pcNoAnswer'), 'err');
    if (!r) refresh(); // it may have been ticked all the same
  };
  const drawPicker = (all, i) => all.map((l, n) => {
    const b = button('tl-pick' + (n === i ? ' on' : ''), 'pick:' + l.id, `${l.title}, ${l.done}/${l.total}`, () => choose(n),
      h('span', 'tl-text', l.title), h('span', 'tl-count', `${l.done}/${l.total}`));
    if (n === i) b.setAttribute('aria-current', 'true');
    return b;
  });

  // lists that are not from now, or not all of them: said above the tasks
  const noteOf = (state) => (PROBLEMS[state] ? t(PROBLEMS[state]) : data?.unreadable ? t('w.tasks.unreadable', { n: data.unreadable }) : '');
  const noteEl = (text) => (text ? [h('div', 'tl-note', text)] : []);

  const render = () => {
    const state = failed || !data ? '' : data.state;
    const next = JSON.stringify([failed, data?.state, data?.lists, data?.unreadable, picking, saved, writing, rtl()]);
    if (next === lastKey) return;
    lastKey = next;
    const all = failed ? [] : lists();
    if (!all.length) {
      picking = false;
      bar.replaceChildren(h('div', 'w-title', t('w.trello.title')));
      const text = failed ? t('w.unavailable') : PROBLEMS[state] ? t(PROBLEMS[state]) : state === 'ok' ? t('w.tasks.none') : t('w.loading');
      body.replaceChildren(...noteEl(state === 'ok' ? noteOf(state) : ''), h('div', 'empty', text));
      return;
    }
    const i = shownList(all, saved);
    // where the chosen issue is now, so the next one shows if it goes away
    if (saved?.id !== all[i].id || saved.at !== i) { saved = { id: all[i].id, at: i }; if (!PREVIEW) store.set(key, saved); }
    if (all.length < 2) picking = false;
    const active = document.activeElement, held = box.contains(active) ? active.dataset.do : '';
    drawBar(all, i);
    const shown = picking ? 'pick' : all[i].id;
    const before = body.querySelector('.tb-list');
    const top = before?.dataset.shown === shown ? before.scrollTop : 0;
    const list = h('div', 'tb-list', ...(picking ? drawPicker(all, i) : drawTasks(all[i])));
    list.dataset.shown = shown;
    body.replaceChildren(...noteEl(noteOf(state)), list);
    list.scrollTop = top;
    // the same button again; an issue that was picked or is gone from the list gives the focus back to the title
    if (held) {
      const buttons = [...box.querySelectorAll('button')];
      (buttons.find((b) => b.dataset.do === held) || buttons.find((b) => b.dataset.do === 'pick'))?.focus({ preventScroll: true });
    }
  };

  // Only the newest reading counts: a slow one from before a refresh must not replace what the refresh brought, nor may
  // one that ends after the widget is gone draw it again and store its issue
  let newest = 0;
  const load = async () => {
    const mine = ++newest;
    const r = await api('/task-lists?widget=' + encodeURIComponent(widget), 'GET', 8000).catch(() => null);
    if (mine !== newest) return true;
    failed = !r;
    if (r) data = r;
    render();
    return !!r && r.state !== 'loading' && !r.updating;
  };
  const poll = () => every(60_000, load, 5_000);
  let tick = poll();
  // the panel was refreshed: read again now, and every 5 seconds until the agent has GitHub's new answer (updating)
  const refresh = () => { tick = poll(); tick(); };
  window.addEventListener('phonebox-refresh', refresh);
  return { update: () => { tick(); render(); }, destroy: () => { gone = true; newest++; window.removeEventListener('phonebox-refresh', refresh); } };
}
