const { test, expect } = require('@playwright/test');

// One WorkBuddy task's usage in its details panel: which models answered it and what it cost
// today, this month and all time. The numbers come from the agent's /work/usage (read from that
// task's transcript, sent only while both WorkBuddy switches are on). An off / not-found answer
// draws no card at all, not an empty one — the panel still names the task above it.

async function load(page, language = 'en') {
  await page.goto('/panel/');
  await page.evaluate((lang) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: lang },
      workBuddy: { sessions: true, showUsage: true },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 7, h: 6, options: {} }] }],
    }));
  }, language);
  await page.reload();
}

// One WorkBuddy row, so the details panel can open on it. The row's id carries the sid the
// panel asks the agent about.
const setWork = (page) => page.evaluate(async () => {
  const { applyWork, agentClock } = await import('/panel/main.js');
  window.onAppPause(true);
  const now = agentClock();
  applyWork({
    sessions: [{ id: 'workbuddy:plan-1234', tool: 'workbuddy', name: 'plan', project: 'plan', status: 'busy', waitingFor: null,
      since: now - 60_000, startedAt: now - 120_000, heartbeat: now - 5_000, recent: true, outcome: null, pid: 100 }],
    github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
    workbuddy: { installed: true, approvals: false, sessions: true },
  });
});

const usage = {
  enabled: true, available: true, found: true,
  usage: {
    today: { calls: 876, tokens: 100371128, credit: 2.5 },
    month: { calls: 12854, tokens: 1204823119, credit: 28.4 },
    allTime: { calls: 42847, tokens: 6214832158, credit: 91.7 },
    models: [
      { name: 'glm-5.3-flash', calls: 22793, tokens: 3555574468, credit: 1.67 },
      { name: 'claude-sonnet-4-5', calls: 6102, tokens: 402118773, credit: 12.4 },
      { name: 'gpt-5.2-codex', calls: 3811, tokens: 187330412, credit: 9.9 },
    ],
  },
};

// Answer /work/usage inside the page: the demo replaces fetch with its own offline mock, so a
// Playwright route would never see the call. The real fetch is kept for everything else.
async function answer(page, body) {
  await page.evaluate((payload) => {
    const real = window.fetch;
    window.__usageIds = [];
    window.fetch = async (...args) => {
      const url = String(args[0]);
      if (!url.includes('/work/usage')) return real(...args);
      window.__usageIds.push(new URL(url, location.href).searchParams.get('id'));
      return new Response(JSON.stringify(payload), { headers: { 'Content-Type': 'application/json' } });
    };
  }, body);
}

test('the card shows the task today, month, all time and its models with units', async ({ page }) => {
  await load(page);
  await answer(page, usage);
  await setWork(page);
  await page.locator('button.sess').click();
  await expect(page.locator('.wb-usage')).toBeVisible();

  // the id goes to the agent with its edition prefix ("workbuddy:"),
  // and nothing else of the session row rides along
  expect(await page.evaluate(() => window.__usageIds)).toContain('workbuddy:plan-1234');

  const card = page.locator('.wb-usage');
  await expect(card).toBeVisible();
  await expect(card.locator('.conv-h').first()).toHaveText('WorkBuddy usage');
  const rows = card.locator('.wb-check-row');
  await expect(rows).toHaveCount(6); // three periods + three models
  await expect(rows.nth(0).locator('span')).toHaveText('Today');
  await expect(rows.nth(0).locator('strong')).toHaveText(/^100\.4m tokens · 2\.50 credits · 876 calls$/i);
  await expect(rows.nth(1).locator('span')).toHaveText('This month');
  await expect(rows.nth(1).locator('strong')).toHaveText(/^1\.2(b|bn) tokens · 28\.40 credits · 12,854 calls$/i);
  await expect(rows.nth(2).locator('span')).toHaveText('All time');
  await expect(rows.nth(2).locator('strong')).toHaveText(/^6\.2(b|bn) tokens · 91\.70 credits · 42,847 calls$/i);
  await expect(card.locator('.conv-h').nth(1)).toHaveText('Models in this task');
  await expect(rows.nth(3).locator('span')).toHaveText('glm-5.3-flash');
  await expect(rows.nth(3).locator('strong')).toHaveText(/^3\.6(b|bn) tokens · 1\.67 credits · 22,793 calls$/i);
});

test('off, not-found and unavailable answers draw no card', async ({ page }) => {
  await load(page);
  await answer(page, { enabled: false, available: false, found: false, usage: null });
  await setWork(page);
  await page.locator('button.sess').click();
  await expect(page.locator('.session-panel')).toBeVisible();
  const card = page.locator('.wb-usage');
  await expect(card).toBeHidden();
  await expect(card.locator('*')).toHaveCount(0);
  // the WorkBuddy check above it keeps its own five rows
  await expect(page.locator('.wb-check-row')).toHaveCount(5);
});

test('a not-found answer also draws no card', async ({ page }) => {
  await load(page);
  await answer(page, { enabled: true, available: true, found: false, usage: null });
  await setWork(page);
  await page.locator('button.sess').click();
  await expect(page.locator('.wb-usage')).toBeHidden();
});

test('labels and numbers follow the panel language', async ({ page }) => {
  await load(page, 'de');
  await answer(page, usage);
  await setWork(page);
  await page.locator('button.sess').click();
  const card = page.locator('.wb-usage');
  await expect(card.locator('.conv-h').first()).toHaveText('WorkBuddy-Nutzung');
  const rows = card.locator('.wb-check-row');
  await expect(rows.nth(0).locator('span')).toHaveText('Heute');
  await expect(rows.nth(1).locator('span')).toHaveText('Diesen Monat');
  await expect(rows.nth(2).locator('span')).toHaveText('Gesamt');
  await expect(card.locator('.conv-h').nth(1)).toHaveText('In dieser Aufgabe verwendete Modelle');
  // German groups with a dot and writes decimals with a comma
  await expect(rows.nth(0).locator('strong')).toContainText('2,50 Credits');
  await expect(rows.nth(1).locator('strong')).toContainText('12.854 Aufrufe');
});

test('a narrow screen wraps a long model name instead of overflowing', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 640 });
  await load(page);
  const long = 'a-very-long-custom-model-name-for-testing'.slice(0, 40) + '…';
  await answer(page, { ...usage, usage: { ...usage.usage, models: [{ name: long, calls: 1, tokens: 123456789012, credit: 12345.67 }] } });
  await setWork(page);
  await page.locator('button.sess').click();
  const panel = page.locator('.session-panel');
  const card = page.locator('.wb-usage');
  await expect(card).toBeVisible();
  const box = await panel.boundingBox();
  const fits = await card.evaluate((el) => [...el.querySelectorAll('.wb-check-row > *')].map((c) => c.getBoundingClientRect().right));
  for (const right of fits) expect(right).toBeLessThanOrEqual(box.x + box.width + 0.5);
  expect(await panel.evaluate((el) => el.scrollWidth <= el.clientWidth)).toBe(true);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
});

test('no models means no model heading', async ({ page }) => {
  await load(page);
  await answer(page, { ...usage, usage: { ...usage.usage, models: [] } });
  await setWork(page);
  await page.locator('button.sess').click();
  const card = page.locator('.wb-usage');
  await expect(card).toBeVisible();
  await expect(card.locator('.conv-h')).toHaveCount(1); // heading only
  await expect(card.locator('.wb-check-row')).toHaveCount(3); // the three periods
});

test('disabling usage clears an open card and ignores a late answer', async ({ page }) => {
  await load(page);
  await answer(page, usage);
  await setWork(page);
  await page.locator('button.sess').click();
  const card = page.locator('.wb-usage');
  await expect(card).toBeVisible();
  const setUsage = (value) => page.evaluate(async (on) => {
    const { cfg } = await import('/panel/main.js');
    cfg.workBuddy.showUsage = on;
  }, value);
  await setUsage(false);
  await expect(card).toBeHidden();
  await expect(card.locator('*')).toHaveCount(0);
  await page.evaluate(() => {
    const real = window.fetch;
    window.fetch = async (...args) => {
      if (!String(args[0]).includes('/work/usage')) return real(...args);
      const response = await real(...args);
      await new Promise(resolve => { window.releaseUsage = resolve; });
      return response;
    };
  });
  await setUsage(true);
  await page.waitForFunction(() => typeof window.releaseUsage === 'function');
  await setUsage(false);
  // Wait for the config follower to invalidate the in-flight response.
  await page.waitForTimeout(1200);
  await page.evaluate(() => window.releaseUsage());
  await expect(card).toBeHidden();
  await expect(card.locator('*')).toHaveCount(0);
});
