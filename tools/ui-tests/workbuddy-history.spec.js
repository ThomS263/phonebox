const { test, expect } = require('@playwright/test');

// The WorkBuddy history fold-out (#1693): expand, paginate without leaving a stray "Load more" behind, and retry
// after a failed read. /api/work/history is not served by the web demo, so each test installs a page-side fetch
// mock answering from a scripted list. The mock's `now` is the agent's clock set an hour behind the phone's, so a
// row dated "5m ago" could only have been measured on the agent's clock — not on Date.now() of the phone.

async function load(page) {
  await page.goto('/panel/');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      workBuddy: { sessions: true, showProgress: false },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 7, h: 6, options: {} }] }],
    }));
  });
  await page.reload();
}

// One live WorkBuddy row makes update() run and reveals the fold's toggle (cfg.workBuddy.sessions is on).
const setWork = (page) => page.evaluate(async () => {
  const { D, emit, agentClock } = await import('/panel/main.js');
  window.onAppPause(true);
  const now = agentClock();
  D.work = {
    sessions: [{ id: 'workbuddy:live', tool: 'workbuddy', name: 'live', project: 'live', status: 'completed',
      waitingFor: null, since: now - 60_000, startedAt: now - 120_000, heartbeat: now - 5_000,
      recent: true, outcome: 'completed', pid: 100 }],
    github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
    workbuddy: { installed: true, approvals: false, sessions: true },
  };
  emit('work');
});

// Each page: { items: [{ id, status, title, agoMin }], next, status }. Requests are answered in order; the last
// page is repeated once exhausted, so a retry after the scripted failure still gets its answer.
async function history(page, pages) {
  await page.evaluate((pages) => {
    const demoFetch = window.fetch;
    const agentNow = Date.now() - 3_600_000; // the agent's clock is an hour behind the phone's
    window.__histUrls = [];
    const answers = pages.map((p) => ({
      status: p.status || 200,
      body: {
        enabled: p.enabled !== false, available: p.available !== false, now: agentNow, total: p.total ?? 99,
        items: (p.items || []).map((it) => ({ id: it.id, status: it.status, title: it.title, since: agentNow - it.agoMin * 60_000 })),
        next: p.next || null,
      },
    }));
    let i = 0;
    window.fetch = async (input, init) => {
      const url = String(input);
      if (!url.includes('/api/work/history')) return demoFetch(input, init);
      window.__histUrls.push(url);
      const r = answers[Math.min(i++, answers.length - 1)];
      return r.status >= 400 ? new Response('', { status: r.status })
        : new Response(JSON.stringify(r.body), { status: 200, headers: { 'content-type': 'application/json' } });
    };
  }, pages);
}

test('unfinished rows read as neutral and every row is dated on the agent clock', async ({ page }) => {
  await load(page);
  await setWork(page);
  await history(page, [{ items: [
    { id: 'h1', status: 'unfinished', title: 'Alpha', agoMin: 5 },
    { id: 'h2', status: 'completed', title: 'Beta', agoMin: 0.1 },
  ], next: null }]);
  await page.locator('.wb-history-toggle').click();
  const rows = page.locator('.wb-hist-row');
  await expect(rows).toHaveCount(2);
  const first = rows.nth(0).locator('.sess-meta');
  await expect(first).toContainText('Not marked ended');
  await expect(first).toContainText('5m ago');
  await expect(first).not.toContainText(/working/i);
  await expect(first).not.toContainText('1h'); // the phone's clock would have said "1h 5m ago"
  await expect(rows.nth(1).locator('.sess-meta')).toContainText('just now');

  // the body scrolls within the widget instead of pushing the live session list away
  const scroll = await page.locator('.wb-history-body').evaluate((el) => {
    const cs = getComputedStyle(el);
    return { overflowY: cs.overflowY, maxHeight: cs.maxHeight };
  });
  expect(scroll.overflowY).toBe('auto');
  expect(scroll.maxHeight).not.toBe('none');
});

test('Load more appends pages through the cursor and leaves at most one button, at the end', async ({ page }) => {
  await load(page);
  await setWork(page);
  await history(page, [
    { items: [{ id: 'a', status: 'completed', title: 'A', agoMin: 1 }, { id: 'b', status: 'failed', title: 'B', agoMin: 2 }], next: 'c:2000:b' },
    { items: [{ id: 'c', status: 'stopped', title: 'C', agoMin: 3 }, { id: 'd', status: 'completed', title: 'D', agoMin: 4 }], next: 'c:1000:d' },
    { items: [{ id: 'e', status: 'completed', title: 'E', agoMin: 5 }], next: null },
  ]);
  const toggle = page.locator('.wb-history-toggle');
  const more = page.locator('.wb-history-more');
  await toggle.click();
  await expect(page.locator('.wb-hist-row')).toHaveCount(2);
  await expect(more).toHaveCount(1);
  await expect(more).toHaveText('Load more');

  await more.click();
  await expect(page.locator('.wb-hist-row')).toHaveCount(4);
  await expect(more).toHaveCount(1); // no stale button left between page one and page two
  await expect(page.locator('.wb-history-body > :last-child')).toHaveClass(/wb-history-more/);

  await more.click();
  await expect(page.locator('.wb-hist-row')).toHaveCount(5);
  await expect(more).toHaveCount(0); // the last page drops the button entirely

  const urls = await page.evaluate(() => window.__histUrls);
  expect(urls).toHaveLength(3);
  expect(urls[1]).toContain('beforeMs=2000');
  expect(urls[1]).toContain('beforeId=b');
  expect(urls[2]).toContain('beforeMs=1000');
  expect(urls[2]).toContain('beforeId=d');
});

test('a failed first read shows an error and Retry, which loads the history', async ({ page }) => {
  await load(page);
  await setWork(page);
  await history(page, [
    { status: 503 }, // the first request fails
    { items: [{ id: 'r1', status: 'completed', title: 'Recovered', agoMin: 2 }], next: null },
  ]);
  await page.locator('.wb-history-toggle').click();
  await expect(page.locator('.wb-history-body .empty')).toContainText('The computer did not answer');
  const retry = page.locator('.wb-history-more');
  await expect(retry).toHaveText('Retry');
  await retry.click();
  await expect(page.locator('.wb-hist-row')).toHaveCount(1);
  await expect(retry).toHaveCount(0);
});

test('an available:false first read stays retryable: closing and reopening the fold loads the history', async ({ page }) => {
  await load(page);
  await setWork(page);
  await history(page, [
    { available: false }, // the first read answers but the history is not there yet
    { items: [{ id: 'u1', status: 'completed', title: 'Recovered', agoMin: 2 }], next: null },
  ]);
  const toggle = page.locator('.wb-history-toggle');
  await toggle.click();
  await expect(page.locator('.wb-history-body .empty')).toContainText('WorkBuddy history is not available on this computer.');
  await expect(page.locator('.wb-hist-row')).toHaveCount(0);

  // available:false must not have marked the fold loaded: reopening asks again instead of staying empty (#1693)
  await toggle.click(); // close
  await toggle.click(); // reopen
  await expect(page.locator('.wb-hist-row')).toHaveCount(1);
  await expect(page.locator('.wb-hist-row .nm')).toHaveText('Recovered');
  const urls = await page.evaluate(() => window.__histUrls);
  expect(urls).toHaveLength(2);
});

test('an available:false first read is retried by a later poll while the fold stays open', async ({ page }) => {
  await load(page);
  await setWork(page);
  await history(page, [
    { available: false },
    { items: [{ id: 'u2', status: 'completed', title: 'Polled', agoMin: 2 }], next: null },
  ]);
  // Control Date.now() so we can assert both the idle guard and the 5s retry throttle deterministically.
  await page.evaluate(() => {
    const realNow = Date.now;
    window.__clockShift = 0;
    Date.now = () => realNow() + window.__clockShift;
  });
  await page.locator('.wb-history-toggle').click();
  await expect.poll(() => page.evaluate(() => window.__histUrls.length)).toBe(1);
  // While paused (idle() === true), polls must not retry even past the 5s window.
  await page.evaluate(async () => {
    const { emit } = await import('/panel/main.js');
    window.__clockShift = 6000;
    emit('tick');
  });
  expect(await page.evaluate(() => window.__histUrls.length)).toBe(1);
  // Once active, ticks inside the 5s throttle window still must not retry.
  await page.evaluate(async () => {
    const { emit } = await import('/panel/main.js');
    window.__clockShift = 4000;
    window.onAppPause(false);
    emit('tick');
    window.onAppPause(true);
  });
  expect(await page.evaluate(() => window.__histUrls.length)).toBe(1);
  // Past the 5s window while active, the next tick retries automatically without close/reopen (#1693).
  await page.evaluate(async () => {
    const { emit } = await import('/panel/main.js');
    window.__clockShift = 5100;
    window.onAppPause(false);
    emit('tick');
    window.onAppPause(true);
  });
  await expect(page.locator('.wb-hist-row')).toHaveCount(1);
  await expect(page.locator('.wb-hist-row .nm')).toHaveText('Polled');
  const urls = await page.evaluate(() => window.__histUrls);
  expect(urls).toHaveLength(2);
});

test('a failed page keeps the rows already read and retries that same page', async ({ page }) => {
  await load(page);
  await setWork(page);
  await history(page, [
    { items: [{ id: 'p1', status: 'completed', title: 'First', agoMin: 1 }], next: 'c:2000:p1' },
    { status: 503 }, // page two fails
    { items: [{ id: 'p2', status: 'completed', title: 'Second', agoMin: 2 }], next: null },
  ]);
  await page.locator('.wb-history-toggle').click();
  await page.locator('.wb-history-more').click(); // Load more -> failure
  await expect(page.locator('.wb-hist-row')).toHaveCount(1); // page one survives the failure
  await expect(page.locator('.wb-history-body .empty')).toContainText('The computer did not answer');
  await expect(page.locator('.wb-history-more')).toHaveText('Retry');
  // the next work frame repaints the rows: the note stays with its button
  await page.evaluate(async () => (await import('/panel/main.js')).emit('work'));
  await expect(page.locator('.wb-history-body .empty')).toContainText('The computer did not answer');
  await page.locator('.wb-history-more').click();
  await expect(page.locator('.wb-hist-row')).toHaveCount(2);
  await expect(page.locator('.wb-history-body .empty')).toHaveCount(0);
  await expect(page.locator('.wb-history-more')).toHaveCount(0);
  const urls = await page.evaluate(() => window.__histUrls);
  expect(urls[2]).toContain('beforeMs=2000'); // retry used the same cursor as page two
  expect(urls[2]).toContain('beforeId=p1');
});

test('turning title sharing off forgets loaded rows and discards the in-flight answer', async ({ page }) => {
  await load(page);
  await setWork(page);
  // Defer every history answer so we can settle the stale one after the fresh one.
  await page.evaluate(() => {
    const demoFetch = window.fetch;
    window.__histDefers = [];
    window.fetch = (input, init) => {
      const url = String(input);
      if (!url.includes('/api/work/history')) return demoFetch(input, init);
      return new Promise((resolve) => window.__histDefers.push(resolve));
    };
  });
  const body = (title, id) => ({ enabled: true, available: true, now: Date.now(), total: 1,
    items: [{ id, status: 'completed', title, since: Date.now() - 60_000 }], next: null });
  const reply = (index, title, id) => page.evaluate(({ i, b }) => {
    window.__histDefers[i](new Response(JSON.stringify(b), { status: 200, headers: { 'content-type': 'application/json' } }));
  }, { i: index, b: body(title, id) });

  // Seed histTitlesOn = true while the fold is closed, so the flip below is a real on -> off.
  await page.evaluate(async () => {
    const { cfg, emit } = await import('/panel/main.js');
    cfg.workBuddy = cfg.workBuddy || {};
    cfg.workBuddy.shareSessionTitles = true;
    emit('tick');
  });
  await page.locator('.wb-history-toggle').click(); // request #1, under "titles on"
  await expect.poll(() => page.evaluate(() => window.__histDefers.length)).toBe(1);

  // Flip the switch off: the fold forgets its rows and refetches under the new setting.
  await page.evaluate(async () => {
    const { cfg, emit } = await import('/panel/main.js');
    cfg.workBuddy.shareSessionTitles = false;
    emit('tick');
  });
  await expect.poll(() => page.evaluate(() => window.__histDefers.length)).toBe(2); // a fresh #2 was issued
  await expect(page.locator('.wb-hist-row')).toHaveCount(0);

  // The fresh answer (#2) settles with no title; the stale titled one (#1) settles afterwards and must be ignored.
  await reply(1, null, 'new-row');
  await reply(0, 'Stale title', 'old-row');
  await expect(page.locator('.wb-hist-row')).toHaveCount(1);
  await expect(page.locator('.wb-hist-row .nm')).toHaveText('Untitled session');
});

test('a live WorkBuddy id returned in history is not drawn twice, and returns once it leaves the live list', async ({ page }) => {
  await load(page);
  await setWork(page); // the live session is id 'workbuddy:live', tool 'workbuddy'
  await history(page, [{ items: [
    { id: 'workbuddy:live', status: 'completed', title: 'Live', agoMin: 1 },
    { id: 'workbuddy:past', status: 'failed', title: 'Past', agoMin: 2 },
  ], next: null }]);
  await page.locator('.wb-history-toggle').click();
  const rows = page.locator('.wb-hist-row');
  await expect(rows).toHaveCount(1); // only the past chat is drawn in the fold
  await expect(rows.locator('.nm')).toHaveText('Past');

  // the live id was filtered, not dropped: once the chat leaves the live list — without any
  // settings change or refetch — its kept row must reappear in the fold. #1693
  await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    D.work.sessions = []; // the chat is no longer live; the fold keeps its loaded rows
    emit('tick');
  });
  await expect(rows).toHaveCount(2);
  await expect(rows.locator('.nm')).toHaveText(['Live', 'Past']);

  // and back live again, the row hides once more without a refetch
  await page.evaluate(async () => {
    const { D, emit, agentClock } = await import('/panel/main.js');
    D.work.sessions = [{ id: 'workbuddy:live', tool: 'workbuddy', name: 'live', project: 'live', status: 'busy',
      waitingFor: null, since: agentClock() - 60_000, startedAt: agentClock() - 120_000, heartbeat: agentClock() - 5_000,
      recent: true, outcome: null, pid: 100 }];
    emit('tick');
  });
  await expect(rows).toHaveCount(1);
  await expect(rows.locator('.nm')).toHaveText('Past');
});

test('a request left pending by a title flip is replaced when the fold reopens', async ({ page }) => {
  await load(page);
  await setWork(page);
  // Seed histTitlesOn = true while the fold is closed, so the flip below is a real on -> off.
  await page.evaluate(async () => {
    const { cfg, emit } = await import('/panel/main.js');
    cfg.workBuddy = cfg.workBuddy || {};
    cfg.workBuddy.shareSessionTitles = true;
    emit('tick');
  });
  // Every history answer is deferred: the first read stays pending across the whole flip.
  await page.evaluate(() => {
    const demoFetch = window.fetch;
    window.__histCount = 0;
    window.__histDefers = [];
    window.fetch = (input, init) => {
      const url = String(input);
      if (!url.includes('/api/work/history')) return demoFetch(input, init);
      ++window.__histCount;
      if (window.__histCount === 1) return new Promise((resolve) => window.__histDefers.push({ n: 1, resolve }));
      return Promise.resolve(new Response(JSON.stringify({
        enabled: true, available: true, now: Date.now() - 3_600_000, total: 1,
        items: [{ id: 'fresh', status: 'completed', title: 'Fresh', since: Date.now() - 3_600_000 - 60_000 }],
        next: null,
      }), { status: 200, headers: { 'content-type': 'application/json' } }));
    };
  });

  await page.locator('.wb-history-toggle').click(); // request #1, pending forever for now
  await expect.poll(() => page.evaluate(() => window.__histCount)).toBe(1);
  await page.locator('.wb-history-toggle').click(); // close the fold while #1 is still in flight

  // the title flip bumps the generation and does not refetch while closed
  await page.evaluate(async () => {
    const { cfg, emit } = await import('/panel/main.js');
    cfg.workBuddy.shareSessionTitles = false;
    emit('tick');
  });

  // reopening must issue a fresh request (#2), not be blocked by the obsolete pending #1
  await page.locator('.wb-history-toggle').click();
  await expect.poll(() => page.evaluate(() => window.__histCount)).toBe(2);
  await expect(page.locator('.wb-hist-row')).toHaveCount(1);
  await expect(page.locator('.wb-hist-row .nm')).toHaveText('Fresh');

  // the stale #1 settles last and must repaint nothing
  await page.evaluate(() => window.__histDefers[0].resolve(new Response(JSON.stringify({
    enabled: true, available: true, now: Date.now() - 3_600_000, total: 1,
    items: [{ id: 'stale', status: 'failed', title: 'Stale', since: Date.now() - 3_600_000 - 120_000 }],
    next: null,
  }), { status: 200, headers: { 'content-type': 'application/json' } })));
  await expect(page.locator('.wb-hist-row')).toHaveCount(1);
  await expect(page.locator('.wb-hist-row .nm')).toHaveText('Fresh');
});

test('rapid Retry clicks issue one request, disable the button, and re-enable it after settling', async ({ page }) => {
  await load(page);
  await setWork(page);
  // first read fails so a Retry appears; the retry read is held open so two clicks overlap
  await page.evaluate(() => {
    const demoFetch = window.fetch;
    window.__histCount = 0;
    window.__histDefers = [];
    window.fetch = (input, init) => {
      const url = String(input);
      if (!url.includes('/api/work/history')) return demoFetch(input, init);
      const n = ++window.__histCount;
      if (n === 1) return Promise.resolve(new Response('', { status: 503 }));
      return new Promise((resolve) => window.__histDefers.push(resolve));
    };
  });
  await page.locator('.wb-history-toggle').click();
  const retry = page.locator('.wb-history-more');
  await expect(retry).toHaveText('Retry');
  await expect(retry).toBeEnabled();

  // two clicks land before the retry settles. dispatchEvent reaches the handler even once the button is
  // disabled, so the handler's own guard is exercised, not just the DOM disabled attribute.
  await page.evaluate(() => {
    const b = document.querySelector('.wb-history-more');
    b.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    b.dispatchEvent(new MouseEvent('click', { bubbles: true }));
  });
  await expect(retry).toBeDisabled();
  await expect.poll(() => page.evaluate(() => window.__histCount)).toBe(2); // one initial failure + one retry

  // settle the retry with another failure: a fresh Retry comes back, clickable again
  await page.evaluate(() => window.__histDefers[0](new Response('', { status: 503 })));
  await expect(retry).toHaveText('Retry');
  await expect(retry).toBeEnabled();
  await retry.click();
  await expect.poll(() => page.evaluate(() => window.__histCount)).toBe(3);
});

test('a live-frame repaint keeps the focus on Load more', async ({ page }) => {
  await load(page);
  await setWork(page);
  await history(page, [
    { items: [{ id: 'f1', status: 'completed', title: 'F', agoMin: 1 }], next: 'c:2000:f1' },
  ]);
  await page.locator('.wb-history-toggle').click();
  const more = page.locator('.wb-history-more');
  await expect(more).toHaveText('Load more');

  // a keyboard user holds the focus on the Load more control, then a live
  // frame reconciles the fold: update() repaints through histPaint on every
  // frame the fold has rows, and even a reused node loses focus through
  // replaceChildren's DOM removal steps. #1693
  await more.focus();
  await expect(more).toBeFocused();
  await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    D.work.sessions = []; // membership changes, so the reconciliation repaint runs
    emit('tick');
  });
  await expect(page.locator('.wb-hist-row')).toHaveCount(1);
  await expect(more).toBeFocused(); // Enter must still reach Load more
});

test('workBuddyHistory option off hides the fold-out entirely', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      workBuddy: { sessions: true, showProgress: false },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 7, h: 6,
        options: { workBuddyHistory: false } }] }],
    }));
  });
  await page.reload();
  await page.evaluate(async () => {
    const { D, emit, agentClock } = await import('/panel/main.js');
    D.work = {
      sessions: [{ id: 'workbuddy:live', tool: 'workbuddy', name: 'live', project: 'live', status: 'completed',
        waitingFor: null, since: agentClock() - 60_000, startedAt: agentClock() - 120_000, heartbeat: agentClock() - 5_000,
        recent: true, outcome: 'completed', pid: 100 }],
      github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
      workbuddy: { installed: true, approvals: false, sessions: true },
    };
    emit('work');
  });
  await expect(page.locator('.wb-history')).toHaveCount(0);
});
