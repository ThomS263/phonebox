const { test, expect } = require('@playwright/test');

// #2029: what starts again every day (checklist, counter, water, Pomodoro's count) changes days by the computer's clock,
// and waits for it: a phone whose own clock is days off must not start over on every reload.
const DAY = 86_400_000;
const PHONE = new Date('2026-12-24T12:00:00');
const text = (ms) => new Date(ms).toDateString();

async function open(page, { skew, day }) {
  await page.clock.install({ time: PHONE });
  await page.addInitScript(({ skew, day }) => {
    window.__demoClockSkew = skew;
    if (sessionStorage.getItem('seeded')) return;
    sessionStorage.setItem('seeded', '1');
    localStorage.setItem('pb-demo-config', JSON.stringify({
      display: { idleReturnSec: 0 }, night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'p', title: 'P', widgets: [
        { id: 'l', type: 'checklist', x: 0, y: 0, w: 4, h: 3, options: { items: ['One', 'Two'] } },
        { id: 'c', type: 'counter', x: 4, y: 0, w: 4, h: 3 }, { id: 'w', type: 'water-intake', x: 8, y: 0, w: 4, h: 3 },
        { id: 'o', type: 'pomodoro', x: 0, y: 3, w: 4, h: 3 }] }],
    }));
    localStorage.setItem('cl:p/l', JSON.stringify({ day, done: [0], items: ['One', 'Two'] }));
    localStorage.setItem('ct:p/c', JSON.stringify({ day, n: 7 }));
    localStorage.setItem('water:p/w', JSON.stringify({ day, total: 750, interval: 0, due: null }));
    localStorage.setItem('pomo:p/o', JSON.stringify({ day, phase: 'focus', endsAt: null, left: 1_500_000, count: 2 }));
  }, { skew, day });
  await page.addInitScript(() => {
    if (!sessionStorage.getItem('down')) return;
    // the demo installs its own fetch; the state is refused on top of it
    let demo = window.fetch;
    Object.defineProperty(window, 'fetch', { configurable: true, set: (f) => { demo = f; },
      get: () => (url, init) => (/\/api\/(state|stream)/.test(String(url?.url || url)) ? Promise.reject(new TypeError('no computer')) : demo.call(window, url, init)) });
  });
  await page.goto('/panel/');
  await expect(page.locator('.w')).toHaveCount(4);
}

const kept = async (page) => {
  await expect(page.locator('.w-checklist .cl-i.done')).toHaveCount(1);
  await expect(page.locator('.ct-n')).toHaveText('7');
  await expect(page.locator('.water-total')).toContainText('750');
  await expect(page.locator('.w-pomodoro .sr-only')).toContainText('2');
};
const startedOver = async (page) => {
  await expect(page.locator('.w-checklist .cl-i.done')).toHaveCount(0);
  await expect(page.locator('.ct-n')).toHaveText('0');
  await expect(page.locator('.water-total')).toContainText(/^0 ml/);
  await expect(page.locator('.w-pomodoro .sr-only')).toHaveCount(0);
};

test('a phone clock three days off keeps today\'s ticks and counts, also right after a reload', async ({ page }) => {
  await open(page, { skew: -3 * DAY, day: text(+PHONE - 3 * DAY) });
  await kept(page);
  await page.clock.runFor(15_000); // two states: the computer's day is known
  await kept(page);
  await page.reload();
  await expect(page.locator('.w')).toHaveCount(4);
  await kept(page);
  await page.locator('.w-counter .pb.main').click();
  await page.clock.runFor(30_000);
  await expect(page.locator('.ct-n')).toHaveText('8');
});

test('a new day on the computer starts them over, whatever the phone says', async ({ page }) => {
  await open(page, { skew: DAY, day: text(+PHONE) });
  await kept(page);
  await page.clock.runFor(15_000);
  await startedOver(page);
});

test('without a computer the day changes too, after a short wait', async ({ page }) => {
  await open(page, { skew: 0, day: text(+PHONE) });
  await page.clock.runFor(15_000); // the pages are kept for a start without the computer
  await page.evaluate((day) => {
    for (const k of ['cl:p/l', 'ct:p/c', 'water:p/w', 'pomo:p/o']) localStorage.setItem(k, JSON.stringify({ ...JSON.parse(localStorage.getItem(k)), day }));
    sessionStorage.setItem('down', '1');
  }, text(+PHONE - DAY));
  await page.reload();
  await expect(page.locator('.w')).toHaveCount(4);
  await page.clock.runFor(5000);
  await kept(page);
  await page.clock.runFor(20_000);
  await startedOver(page);
});

test('a count made before the day is known keeps the day it gets', async ({ page }) => {
  await open(page, { skew: DAY, day: null });
  await page.locator('.w-counter .pb.main').click();
  await page.clock.runFor(15_000);
  await expect(page.locator('.ct-n')).toHaveText('8');
  const stored = await page.evaluate(() => ['ct:p/c', 'cl:p/l', 'water:p/w', 'pomo:p/o'].map((k) => JSON.parse(localStorage.getItem(k)).day));
  expect(stored).toEqual(Array(4).fill(text(+PHONE + DAY)));
});
