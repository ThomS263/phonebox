const { test, expect } = require('@playwright/test');

// #852 D: a card on the AI sessions widget with what WorkBuddy did today — tasks finished, files touched, lines added
// and removed, and how many chats are working now. The agent sends five numbers and nothing else (no task subject, no
// file name, no path), so the card can only ever show counts; these tests hold it to that.
async function load(page, language = 'en') {
  await page.addInitScript((lang) => {
    const config = JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [],
      display: { language: lang }, pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 7, h: 6, options: {} }] }] });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  }, language);
  await page.goto('/panel/');
  await page.evaluate(() => import('/panel/main.js'));
}

// The agent's "work" frame with the given today card on it; `today: null` is what an agent with the switch off sends.
const setToday = (page, today) => page.evaluate(async (card) => {
  const { D, emit } = await import('/panel/main.js');
  let work = { sessions: [], github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
    workbuddy: { installed: true, approvals: false, sessions: true }, ...D.work, today: card };
  // the demo sends its own frames, without a card, whenever it likes: keep this one on them, or a slow run loses it halfway
  Object.defineProperty(D, 'work', { configurable: true, enumerable: true, get: () => work, set: (w) => { work = { ...w, today: card }; } });
  emit('work');
}, today);

const DAY = { tasksDone: 18, files: 21, additions: 11334, deletions: 882, live: 2 };

test('the today card shows the day\'s figures and the live count', async ({ page }) => {
  await load(page);
  // nothing has arrived yet: no card, and no empty box eating the list's space either
  await expect(page.locator('.wb-today')).toBeEmpty();

  await setToday(page, DAY);
  const card = page.locator('.wb-today');
  await expect(card).not.toBeEmpty();
  const items = card.locator('.wb-t-item');
  // four cells: task count, file count, and the two line counts each in its own cell
  await expect(items).toHaveCount(4);
  // tasks and files are plain counts
  await expect(items.nth(0)).toContainText('18');
  await expect(items.nth(0)).toContainText('Tasks');
  await expect(items.nth(1)).toContainText('21');
  await expect(items.nth(1)).toContainText('Files');
  // the line counts are the long ones and take the compact form: 11334 must not be spelled out in a widget
  await expect(items.nth(2)).toContainText('+11.3k');
  await expect(items.nth(2)).toContainText('Added');
  await expect(items.nth(3)).toContainText('−882');
  await expect(items.nth(3)).toContainText('Removed');
  await expect(card).not.toContainText('11334');
  // the live count sits in the head: it is a state, not one of the day's totals
  await expect(card.locator('.wb-t-live')).toHaveText('2 working');
});

test('a pass past its read limit marks the counts with a +', async ({ page }) => {
  await load(page);
  await setToday(page, { ...DAY, tasksDone: 45, files: 51, capped: true });
  const card = page.locator('.wb-today');
  await expect(card.locator('.wb-t-item').nth(0)).toContainText('45+');
  await expect(card.locator('.wb-t-item').nth(1)).toContainText('51+');
  // the line totals are exact whatever the cap: the agent counted what it read
  await expect(card.locator('.wb-t-item').nth(2)).toContainText('+11.3k');
  // with the cap not reached, the numbers stay plain
  await setToday(page, DAY);
  await expect(card.locator('.wb-t-item').nth(0)).toContainText('18');
  await expect(card.locator('.wb-t-item').nth(0)).not.toContainText('+');
});

test('a switched-off agent sends null, and the card is absent rather than a row of zeroes', async ({ page }) => {
  await load(page);
  await setToday(page, DAY);
  await expect(page.locator('.wb-today')).not.toBeEmpty();

  // null is the agent saying the feature is off. A card of 0/0/+0 −0 would read as "you did nothing today", which is
  // not what a switched-off setting means, so it has to disappear entirely.
  await setToday(page, null);
  await expect(page.locator('.wb-today')).toBeEmpty();
  await expect(page.locator('.wb-t-item')).toHaveCount(0);
  await expect(page.locator('.wb-t-live')).toHaveCount(0);
});

test('a real day with nothing done still draws its zeroes', async ({ page }) => {
  await load(page);
  // showProgress is on and today genuinely has no work: these zeroes are the truth, unlike the null above
  await setToday(page, { tasksDone: 0, files: 0, additions: 0, deletions: 0, live: 0 });
  const card = page.locator('.wb-today');
  await expect(card.locator('.wb-t-item')).toHaveCount(4);
  await expect(card.locator('.wb-t-item').nth(0)).toContainText('0');
  await expect(card.locator('.wb-t-item').nth(2)).toContainText('+0');
  await expect(card.locator('.wb-t-item').nth(3)).toContainText('−0');
  // no chat is working: the head says nothing rather than "0 working"
  await expect(card.locator('.wb-t-live')).toHaveCount(0);
});

test('the card carries counts only, never a name, a folder or a task subject', async ({ page }) => {
  await load(page);
  // the agent sends five numbers; even if a future agent slipped extra keys in, the card must not print them
  await setToday(page, { ...DAY, name: 'secret-plan.md', path: 'C:\\Users\\someone\\proj\\a.ts', task: 'Rewrite the billing flow' });
  const card = page.locator('.wb-today');
  await expect(card).not.toBeEmpty();
  const text = await card.textContent();
  for (const leak of ['secret-plan.md', 'someone', 'C:\\', 'billing', 'Rewrite']) expect(text).not.toContain(leak);
});

test('the card\'s labels are translated in every language', async ({ page }) => {
  await load(page);
  const bad = await page.evaluate(async () => {
    const I18n = window.PhoneBoxI18n;
    const out = [];
    for (const { code } of I18n.LANGUAGES) {
      if (code === 'en') continue;
      I18n.setLang(code);
      const dict = I18n.PANEL[code] || {};
      for (const k of ['Today', 'Tasks', 'Files', 'Added', 'Removed']) {
        const v = dict[k];
        if (typeof v !== 'string' || !v.trim()) out.push(`${code}: ${k} missing`);
      }
      // the live line reuses the widget headline's existing "{n} working", which is already in every language
      const live = I18n.tp('{n} working');
      if (live === '{n} working' || !live.includes('{n}')) out.push(`${code}: {n} working -> ${live}`);
    }
    return out;
  });
  expect(bad).toEqual([]);
});

test('the card is drawn in the chosen language, not left in English', async ({ page }) => {
  await load(page, 'de');
  await setToday(page, DAY);
  const card = page.locator('.wb-today');
  await expect(card.locator('.wb-t-label')).toHaveText('WorkBuddy · Heute');
  await expect(card.locator('.wb-t-item').nth(0)).toContainText('Aufgaben');
  await expect(card.locator('.wb-t-item').nth(1)).toContainText('Dateien');
  await expect(card.locator('.wb-t-item').nth(2)).toContainText('Hinzugefügt');
  await expect(card.locator('.wb-t-item').nth(3)).toContainText('Entfernt');
});

test('the card is a named region for screen readers', async ({ page }) => {
  await load(page);
  await setToday(page, DAY);
  const card = page.locator('.wb-today');
  await expect(card).toHaveAttribute('role', 'region');
  await expect(card).toHaveAttribute('aria-label', /WorkBuddy|Heute|Today/i);
  // no aria-live: the card is redrawn with every stream frame, and TalkBack would keep announcing it
  await expect(card).not.toHaveAttribute('aria-live', /.*/);
});

test('the card stays out of the way when the switch is off', async ({ page }) => {
  await load(page);
  await setToday(page, null);
  await expect(page.locator('.wb-today')).toBeEmpty();
  await expect(page.locator('.wb-today')).toBeHidden();
});
