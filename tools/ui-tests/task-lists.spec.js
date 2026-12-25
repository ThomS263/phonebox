// The Task board with GitHub as its source: the lists from /api/task-lists (the demo makes up three), the title bar's
// arrows, swipe and list of issues, what each widget remembers, and what it says when there is nothing to show.
const { test, expect } = require('@playwright/test');

const config = (display = { language: 'en' }) => ({
  night: { enabled: false }, rules: [], shortcuts: [], display,
  pages: [{ id: 'one', title: 'One', widgets: [{ id: 'tb', type: 'trello', x: 0, y: 0, w: 6, h: 6, options: { source: 'github' } }] },
    { id: 'two', title: 'Two', widgets: [{ id: 'c', type: 'clock', x: 0, y: 0, w: 6, h: 3 }] }],
});
const list = (id, title, tasks = ['A task']) => ({ id, number: 1, title, done: 0, total: tasks.length, tasks: tasks.map((text) => ({ text, done: false })) });

async function open(page, { answer = null, cfg = config(), keep = false } = {}) {
  await page.goto('/panel/');
  await page.evaluate(([c, a, k]) => {
    if (!k) localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
    if (a) localStorage.setItem('pb-demo-tasks', JSON.stringify(a)); else localStorage.removeItem('pb-demo-tasks');
  }, [cfg, answer, keep]);
  await page.reload();
}
const name = (page) => page.locator('.tl-name');

async function swipe(page, target, dx) {
  const b = await target.boundingBox();
  const x = b.x + b.width / 2, y = b.y + b.height / 2;
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x + dx, y + 2, { steps: 5 });
  await page.mouse.up();
}

test('one issue shows with its tasks, and the arrows go round', async ({ page }) => {
  await open(page);
  await expect(name(page)).toHaveText('New sign-in page');
  await expect(page.locator('.tl-bar .tl-count')).toHaveText('2/5');
  await expect(page.locator('.tl-task')).toHaveCount(5);
  await expect(page.locator('.tl-task.done')).toHaveCount(2);
  await expect(page.locator('.tl-dots i')).toHaveCount(3);
  await page.getByRole('button', { name: 'Next issue' }).click();
  await expect(name(page)).toHaveText('Release 2.0');
  await page.getByRole('button', { name: 'Previous issue' }).click();
  await page.getByRole('button', { name: 'Previous issue' }).click();
  await expect(name(page)).toHaveText('Faster start-up');
});

test('a swipe on the title bar changes the issue; the bar keeps it from the page and the tasks do not', async ({ page }) => {
  await open(page);
  await swipe(page, page.locator('.tl-title'), -90);
  await expect(name(page)).toHaveText('Release 2.0');
  await expect(page.locator('.tl-pick')).toHaveCount(0); // the swipe is not a tap on the title
  await swipe(page, page.locator('.tl-title'), 90);
  await expect(name(page)).toHaveText('New sign-in page');
  await swipe(page, page.locator('.tl-task').first(), -90);
  await expect(name(page)).toHaveText('New sign-in page');
  expect(await page.locator('.tl-bar').evaluate((el) => getComputedStyle(el).touchAction)).toBe('pan-y');
  expect(await page.locator('.tl .tb-list').evaluate((el) => getComputedStyle(el).touchAction)).toContain('pan-x');
});

test('a tap on the title lists the issues to choose from', async ({ page }) => {
  await open(page);
  await page.locator('.tl-title').click();
  await expect(page.locator('.tl-pick .tl-text')).toHaveText(['New sign-in page', 'Release 2.0', 'Faster start-up']);
  await page.locator('.tl-pick').nth(2).click();
  await expect(name(page)).toHaveText('Faster start-up');
  await expect(page.locator('.tl-pick')).toHaveCount(0);
});

test('the chosen issue is remembered, and the next one shows once it is gone', async ({ page }) => {
  const [a, b, c] = [list('a', 'A'), list('b', 'B'), list('c', 'C')];
  await open(page, { answer: { state: 'ok', lists: [a, b, c] } });
  await page.getByRole('button', { name: 'Next issue' }).click();
  await open(page, { answer: { state: 'ok', lists: [c, a, b] }, keep: true });
  await expect(name(page)).toHaveText('B');
  await open(page, { answer: { state: 'ok', lists: [a, b, c] }, keep: true });
  await expect(name(page)).toHaveText('B');
  await open(page, { answer: { state: 'ok', lists: [a, c] }, keep: true });
  await expect(name(page)).toHaveText('C');
});

test('one issue has no arrows, and more than five have a counter instead of dots', async ({ page }) => {
  await open(page, { answer: { state: 'ok', lists: [list('a', 'Alone')] } });
  await expect(name(page)).toHaveText('Alone');
  await expect(page.locator('.tl-bar button, .tl-dots')).toHaveCount(0);
  await open(page, { answer: { state: 'ok', lists: 'abcdef'.split('').map((x) => list(x, x)) } });
  await expect(page.locator('.tl-place')).toHaveText('1 / 6');
  await expect(page.locator('.tl-dots')).toHaveCount(0);
});

test('a task is text, never HTML', async ({ page }) => {
  await open(page, { answer: { state: 'ok', lists: [list('a', '<i>T</i>', ['<img src=x onerror="window.bad = 1">'])] } });
  await expect(page.locator('.tl-task .tl-text')).toHaveText('<img src=x onerror="window.bad = 1">');
  await expect(page.locator('.tl img, .tl-name i')).toHaveCount(0);
});

test('it says why there is no list', async ({ page }) => {
  for (const [state, text] of [['setup', 'Choose a repository'], ['noGh', 'is not on the computer'], ['signedOut', 'gh auth login'],
    ['refused', 'refused access'], ['failed', 'did not answer'], ['ok', 'No open issue has this label']]) {
    await open(page, { answer: { state, lists: [] } });
    await expect(page.locator('.tl .empty')).toContainText(text);
  }
  await open(page, { answer: { state: 'ok', unreadable: 1, lists: [list('a', 'A')] } });
  await expect(page.locator('.tl-note')).toHaveText('Repositories GitHub did not show: 1');
  await expect(page.locator('.tl-task')).toHaveCount(1);
  await open(page, { answer: { state: 'ok', unreadable: 1, lists: [] } });
  await expect(page.locator('.tl-note')).toHaveText('Repositories GitHub did not show: 1');
  await expect(page.locator('.tl .empty')).toHaveText('No open issue has this label');
  await open(page, { answer: { state: 'failed', lists: [list('a', 'A')] } });
  await expect(page.locator('.tl-note')).toHaveText('GitHub did not answer');
  await expect(page.locator('.tl-task')).toHaveCount(1);
});

test('right to left, a swipe to the right shows the next issue', async ({ page }) => {
  await open(page, { cfg: config({ language: 'ar' }) });
  await expect(name(page)).toHaveText('New sign-in page');
  await swipe(page, page.locator('.tl-title'), 90);
  await expect(name(page)).toHaveText('Release 2.0');
});

const answer = (page, a) => page.evaluate((x) => localStorage.setItem('pb-demo-tasks', JSON.stringify(x)), a);
const refresh = (page) => page.evaluate(() => fetch('/api/refresh', { method: 'POST' }));

test('a refresh of the panel reads the lists again, until the new answer is there', async ({ page }) => {
  await open(page, { answer: { state: 'ok', lists: [list('a', 'Old')] } });
  await expect(name(page)).toHaveText('Old');
  await answer(page, { state: 'ok', updating: true, lists: [list('a', 'Still old')] });
  await refresh(page);
  await expect(name(page)).toHaveText('Still old');
  await answer(page, { state: 'ok', lists: [list('a', 'New')] });
  await expect(name(page)).toHaveText('New', { timeout: 10_000 }); // far sooner than the next minute's reading
});

test('new lists leave the focus where it is', async ({ page }) => {
  await open(page, { answer: { state: 'ok', lists: [list('a', 'A'), list('b', 'B')] } });
  await page.locator('.tl-title').click();
  await page.locator('.tl-pick').nth(1).focus();
  await answer(page, { state: 'ok', lists: [list('c', 'C'), list('a', 'A'), list('b', 'B')] });
  await refresh(page);
  await expect(page.locator('.tl-pick')).toHaveCount(3);
  await expect(page.locator('.tl-pick').nth(2)).toBeFocused();
  await answer(page, { state: 'ok', lists: [list('c', 'C'), list('a', 'A')] });
  await refresh(page);
  await expect(page.locator('.tl-title')).toBeFocused();
});

// A Task board of its own, whose readings are answered by hand: window.answers[n](lists), or with nothing to fail
const byHand = (page) => page.evaluate(async () => {
  const { createTaskLists } = await import('/panel/widgets/task-lists.js');
  const read = window.fetch;
  window.answers = [];
  window.fetch = (input, ...rest) => (String(input?.url || input).includes('/api/task-lists?widget=own')
    ? new Promise((ok, no) => window.answers.push((lists) => (lists ? ok(Response.json({ state: 'ok', lists })) : no(new Error('late'))))) : read(input, ...rest));
  window.own = document.body.appendChild(document.createElement('div'));
  window.board = createTaskLists(window.own, { w: { id: 'w' }, page: { id: 'own' } });
  window.board.update();
});
const own = (page) => page.evaluate(() => window.own.querySelector('.tl-name')?.textContent);

test('a slow reading from before a refresh does not replace the new lists', async ({ page }) => {
  await open(page);
  await byHand(page);
  await page.evaluate(() => window.dispatchEvent(new Event('phonebox-refresh')));
  expect(await page.evaluate(() => window.answers.length)).toBe(2);
  await page.evaluate((l) => window.answers[1]([l]), list('n', 'New'));
  await expect.poll(() => own(page)).toBe('New');
  await page.evaluate(() => window.answers[0]());
  await page.waitForTimeout(200);
  expect(await own(page)).toBe('New');
});

test('a widget that is gone stores nothing when its last reading ends', async ({ page }) => {
  await open(page);
  await byHand(page);
  await page.evaluate((l) => { window.board.destroy(); window.answers[0]([l]); }, list('n', 'New'));
  await page.waitForTimeout(200);
  expect(await own(page)).toBeUndefined();
  expect(await page.evaluate(() => Object.keys(localStorage).filter((k) => k.includes('own/w')))).toEqual([]);
});

const ticking = () => { const c = config(); c.pages[0].widgets[0].options.tick = true; return c; };
const boxes = (page) => page.getByRole('checkbox');

test('tasks cannot be tapped unless the widget allows it', async ({ page }) => {
  await open(page);
  await expect(page.locator('.tl-task')).toHaveCount(5);
  await expect(boxes(page)).toHaveCount(0);
});

test('a tap ticks a task and another one unticks it', async ({ page }) => {
  await open(page, { cfg: ticking() });
  const task = page.getByRole('checkbox', { name: 'Test on a small screen' });
  await expect(task).toHaveAttribute('aria-checked', 'false');
  await task.click();
  await expect(task).toHaveAttribute('aria-checked', 'true');
  await expect(page.locator('.tl-bar .tl-count')).toHaveText('3/5');
  await expect(task).toBeFocused();
  await task.click();
  await expect(task).toHaveAttribute('aria-checked', 'false');
  await expect(page.locator('.tl-bar .tl-count')).toHaveText('2/5');
});

test('a swipe over a task ticks nothing', async ({ page }) => {
  await open(page, { cfg: ticking() });
  let asked = 0;
  await page.exposeFunction('asked', () => { asked += 1; });
  await page.evaluate(() => { const f = window.fetch; window.fetch = (u, ...r) => { if (String(u?.url || u).includes('/tick')) window.asked(); return f(u, ...r); }; });
  // the pointer of a finger: a touch that moves sideways is a swipe of the page, which gives no click
  const cdp = await page.context().newCDPSession(page);
  const b = await boxes(page).nth(3).boundingBox(), y = b.y + b.height / 2;
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: b.x + 200, y }] });
  for (let i = 1; i <= 6; i++) await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: b.x + 200 - i * 25, y }] });
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  await page.waitForTimeout(400);
  expect(asked).toBe(0);
});

test('a tick that is refused leaves the task as it was and says why', async ({ page }) => {
  await open(page, { cfg: ticking() });
  for (const [result, text] of [['twice', 'more than once'], ['changed', 'nothing was ticked'], ['refused', 'did not allow'], ['off', 'Turn on ticking'], ['signedOut', 'gh auth login']]) {
    await page.evaluate((r) => localStorage.setItem('pb-demo-tick', JSON.stringify(r)), result);
    await boxes(page).nth(2).click();
    await expect(page.locator('#toast')).toContainText(text);
    await expect(boxes(page).nth(2)).toHaveAttribute('aria-checked', 'false');
  }
});
