const { test, expect } = require('@playwright/test');

async function instrumentPushGets(page) {
  await page.evaluate(() => {
    window.__pushGets = 0;
    const original = window.fetch;
    window.fetch = (input, init = {}) => {
      const url = new URL(typeof input === 'string' ? input : input.url, location.href);
      if (url.pathname.endsWith('/api/push') && (init.method || 'GET').toUpperCase() === 'GET') window.__pushGets++;
      return original(input, init);
    };
  });
}

test.beforeEach(async ({ page }) => {
  await page.goto('/panel/');
  await expect(page.locator('.w').first()).toBeVisible();
  await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).pushVersion)).not.toBeNull();
});

test('a pushed value applies from its change event without refetching every value', async ({ page }) => {
  await instrumentPushGets(page);
  await page.evaluate(async () => { await fetch('/api/push/fps', { method: 'POST', body: '61' }); });
  await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).D.push.fps?.data)).toBe(61);
  await page.waitForTimeout(1200);
  expect(await page.evaluate(() => window.__pushGets)).toBe(0);
});

test('a break in the pushed-value version chain refetches the list', async ({ page }) => {
  await instrumentPushGets(page);
  await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    window.PhoneBoxDemo.emit('push', { baseVersion: main.pushVersion + 5, version: main.pushVersion + 6, key: 'lost', item: { data: 1, at: Date.now(), expiresAt: null } });
  });
  await expect.poll(async () => page.evaluate(() => window.__pushGets)).toBeGreaterThan(0);
  await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).D.push.lost)).toBeUndefined();
});

/** Opens a page holding Push widgets for these keys (titled by key) next to each other. */
async function showPushWidgets(page, keys, style) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ keys, style }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en', idleReturnSec: 0 },
      pages: [{ id: 'one', title: 'One', enabled: true, widgets: keys.map((key, i) => (
        { id: 'p' + i, type: 'push', x: i * 6, y: 0, w: 6, h: 4, options: { key, style, title: 'Key ' + key } })) }],
    }));
  }, { keys, style });
  await page.goto('/panel/');
  await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).pushVersion)).not.toBeNull();
  return keys.map((key) => page.locator('.w-push', { hasText: 'Key ' + key }));
}

test('"__proto__" is an ordinary pushed key: it shows, goes away when deleted and leaves the other values alone', async ({ page }) => {
  const [proto, temp] = await showPushWidgets(page, ['__proto__', 'temperature']);
  await expect(proto.locator('.push-empty')).toBeVisible();
  await expect(temp.locator('.pv')).toContainText('21.5');
  await instrumentPushGets(page);
  const store = () => page.evaluate(async () => {
    const { D } = await import('/panel/main.js');
    return { own: Object.prototype.hasOwnProperty.call(D.push, '__proto__'), plain: Object.getPrototypeOf(D.push) === Object.prototype,
      inherited: D.push.data === undefined, temperature: D.push.temperature?.data };
  });

  await page.evaluate(async () => { await fetch('/api/push/__proto__', { method: 'POST', body: '42' }); });
  await expect(proto.locator('.pv')).toHaveText('42');
  expect(await store()).toEqual({ own: true, plain: true, inherited: true, temperature: 21.5 });

  await page.evaluate(async () => { await fetch('/api/push/__proto__', { method: 'DELETE' }); });
  await expect(proto.locator('.push-empty')).toBeVisible();
  expect(await store()).toEqual({ own: false, plain: true, inherited: true, temperature: 21.5 });
  await expect(temp.locator('.pv')).toContainText('21.5');
  expect(await page.evaluate(() => window.__pushGets)).toBe(0); // both changes came from events, not a refetch
});

test('a second value pushed in the same millisecond replaces the first on the widget', async ({ page }) => {
  const [fps] = await showPushWidgets(page, ['fps']);
  await expect(fps.locator('.push-empty')).toBeVisible();
  await page.evaluate(async () => {
    window.__realNow = Date.now;
    const frozen = Date.now();
    Date.now = () => frozen; // both values get the same "at"
    await fetch('/api/push/fps', { method: 'POST', body: '1' });
  });
  try {
    await expect(fps.locator('.pv')).toHaveText('1');
    await page.evaluate(async () => { await fetch('/api/push/fps', { method: 'POST', body: '2' }); });
    await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).D.push.fps?.data)).toBe(2);
    await expect(fps.locator('.pv')).toHaveText('2');
  } finally {
    await page.evaluate(() => { Date.now = window.__realNow; });
  }
});

test('an older /push answer does not undo an event applied while it was on its way, and a restart still applies', async ({ page }) => {
  const out = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    const original = window.fetch;
    const gates = [];
    window.fetch = (input, init = {}) => {
      const url = new URL(typeof input === 'string' ? input : input.url, location.href);
      if (url.pathname.endsWith('/api/push') && (init.method || 'GET').toUpperCase() === 'GET') return new Promise((r) => gates.push(r));
      return original(input, init);
    };
    try {
      const v = m.pushVersion, before = { ...m.D.push };
      const stale = m.loadPush(); // asks at v
      m.applyPushChange({ baseVersion: v, version: v + 1, key: 'fps', item: { data: 99, at: Date.now(), expiresAt: null } });
      gates[0](Response.json({ version: v, items: before }));
      await stale;
      const kept = { fps: m.D.push.fps?.data, step: m.pushVersion - v };

      // a lower version with no event during the request is the agent starting over: it replaces the list
      const restart = m.loadPush();
      gates[gates.length - 1](Response.json({ version: 1, items: { fresh: { data: 'r', at: Date.now(), expiresAt: null } } }));
      await restart;
      return { kept, restarted: { fresh: m.D.push.fresh?.data, fps: m.D.push.fps?.data ?? null, version: m.pushVersion } };
    } finally {
      window.fetch = original;
    }
  });
  expect(out).toEqual({ kept: { fps: 99, step: 1 }, restarted: { fresh: 'r', fps: null, version: 1 } });
});

test('a saved initial value of zero is shown until a value arrives for that key', async ({ page }) => {
  const [empty] = await showPushWidgets(page, ['initial-value', 'temperature']);
  await expect(empty.locator('.push-empty')).toContainText('No data yet');
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    selWidget = 0;
    renderInspector();
  });
  const input = page.locator('#inspector .field', { hasText: 'Initial value (shown when no data is available)' }).locator('input');
  await expect(input).toHaveValue('');
  await input.fill('0');
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  const saved = await page.evaluate(async () => {
    const config = await (await fetch('/api/settings')).json();
    return config.pages[0].widgets[0].options.initialValue;
  });
  expect(saved).toBe('0');

  await page.goto('/panel/');
  const widget = page.locator('.w-push', { hasText: 'Key initial-value' });
  await expect(widget.locator('.pv')).toHaveText('0');
  await expect(widget.locator('.push-age')).toHaveCount(0);
  await expect(page.locator('.w-push', { hasText: 'Key temperature' }).locator('.pv')).toContainText('21.5');

  const push = (method, body) => page.evaluate(async ({ method, body }) => {
    const response = await fetch('/api/push/initial-value', { method, body });
    return response.ok;
  }, { method, body });
  expect(await push('POST', '{"value":42,"unit":"kg"}')).toBe(true);
  await expect(widget.locator('.pv')).toHaveText('42kg');
  await expect(widget.locator('.push-age')).toBeVisible();
  expect(await push('DELETE')).toBe(true);
  await expect(widget.locator('.pv')).toHaveText('0');
  await expect(widget.locator('.push-age')).toHaveCount(0);
});

async function showVideoWidget(page, style) {
  await page.addInitScript(() => {
    window.__phoneboxKey = 'test-key';
    window.__videos = [];
    window.Android = {
      openYouTubeVideo: (key, id) => window.__videos.push([key, id]),
      haptic: () => {},
    };
  });
  const [card] = await showPushWidgets(page, ['video'], style);
  const push = (data) => page.evaluate(async (data) => {
    await fetch('/api/push/video', { method: 'POST', body: JSON.stringify(data) });
  }, data);
  return { card, push };
}

test('a pushed YouTube ID opens only on an Android tap and follows the current value', async ({ page }) => {
  const { card, push } = await showVideoWidget(page);
  await push({ value: 'Watch', youtubeVideoId: 'aB3_-678901' });
  const button = card.getByRole('button');
  await expect(button).toHaveText('Watch');
  await button.evaluate((el) => el.click());
  expect(await page.evaluate(() => window.__videos)).toEqual([]);
  await button.click();
  await button.focus();
  await push({ value: 'Watch again', youtubeVideoId: 'aB3_-678901' });
  await expect(button).toHaveText('Watch again');
  await expect(button).toBeFocused();
  await push({ items: [
    { label: 'Next', youtubeVideoId: '1234567890_' },
    { label: 'Invalid', youtubeVideoId: '1234567890&' },
    { label: 'URL', youtubeVideoId: 'https://youtu.be/1234567890_' },
  ] });
  await expect(button).toHaveText('Next');
  await expect(button).not.toBeFocused();
  await button.press('Enter');
  expect(await page.evaluate(() => window.__videos)).toEqual([['test-key', 'aB3_-678901'], ['test-key', '1234567890_']]);
});

test('explicit list links a single value and follows the focused video when rows move', async ({ page }) => {
  const { card, push } = await showVideoWidget(page, 'list');
  const youtubeVideoId = 'aB3_-678901';
  await push({ value: 'Watch', youtubeVideoId });
  const row = card.locator('.pl-i[role=button]');
  await expect(row).toHaveText('Watch');
  await row.click();
  const video = { value: 'Replay', youtubeVideoId };
  const other = { label: 'Other', youtubeVideoId: '1234567890_' };
  await push({ youtubeVideoId, items: [video, other, { label: 'Plain' }] });
  await expect(row).toHaveCount(2);
  await expect(row.first().locator('.pl-v')).toHaveCSS('text-decoration-line', 'underline');
  await row.first().focus();
  await push({ items: [other, video] });
  await expect(row.last()).toHaveText('Replay');
  await expect(row.last()).toBeFocused();
  await page.keyboard.press('Space');
  expect(await page.evaluate(() => window.__videos)).toEqual([['test-key', youtubeVideoId], ['test-key', youtubeVideoId]]);
});

test('a pushed YouTube ID stays plain text without the Android method', async ({ page }) => {
  const [card] = await showPushWidgets(page, ['video']);
  await page.evaluate(async () => {
    await fetch('/api/push/video', { method: 'POST', body: JSON.stringify({ value: 'Watch', youtubeVideoId: 'aB3_-678901' }) });
  });
  await expect(card).toContainText('Watch');
  await expect(card.getByRole('button')).toHaveCount(0);
});
