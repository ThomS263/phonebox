const { test, expect } = require('@playwright/test');

async function open(page, { scrcpy, phones, mirrorResponse }) {
  await page.goto('/settings/#general');
  await expect(page.locator('#phoneList')).toBeVisible();
  await page.evaluate(([scrcpy, phones, mirrorResponse]) => {
    const original = window.fetch;
    window.mirrorCalls = [];
    window.scrcpyState = { scrcpy, phones, mirrorResponse };
    window.fetch = (url, options) => {
      const path = String(url);
      if (path === '/api/info') {
        return original(url, options).then(async (r) => {
          const data = await r.json();
          return Response.json({ ...data, scrcpy: window.scrcpyState.scrcpy });
        });
      }
      if (path === '/api/phones') {
        return Promise.resolve(Response.json(window.scrcpyState.phones));
      }
      if (path === '/api/adb/mirror') {
        const body = JSON.parse(options?.body || '{}');
        window.mirrorCalls.push(body);
        const resp = window.scrcpyState.mirrorResponse || { ok: true };
        return Promise.resolve(Response.json(resp, { status: resp.ok ? 200 : 400 }));
      }
      return original(url, options);
    };
    return Promise.all([loadInfo(), loadPhones()]);
  }, [scrcpy, phones, mirrorResponse]);
}

const phone = (id, model, adbConnected) => ({
  id,
  model,
  lastSeen: Date.now(),
  via: adbConnected ? 'USB' : 'Wi-Fi',
  adbConnected,
});

test('no scrcpy installed, no Mirror with scrcpy button', async ({ page }) => {
  await open(page, {
    scrcpy: false,
    phones: [phone('p1', 'Pixel 8', true)],
  });
  await expect(page.locator('#phoneList .phone-row')).toHaveCount(1);
  await expect(page.locator('#phoneList [data-role="mirror"]')).toHaveCount(0);
});

test('shows Mirror with scrcpy only for phones connected over ADB', async ({ page }) => {
  await open(page, {
    scrcpy: true,
    phones: [phone('p1', 'Pixel 8', true), phone('p2', 'Galaxy S23', false)],
  });
  const rows = page.locator('#phoneList .phone-row');
  await expect(rows).toHaveCount(2);
  await expect(rows.nth(0).locator('[data-role="mirror"]')).toHaveText('Mirror with scrcpy');
  await expect(rows.nth(1).locator('[data-role="mirror"]')).toHaveCount(0);
});

test('shows the error line when scrcpy fails to start', async ({ page }) => {
  await open(page, {
    scrcpy: true,
    phones: [phone('p1', 'Pixel 8', true)],
    mirrorResponse: { ok: false, errorKind: 'failed', error: 'ERROR: Device unauthorized' },
  });
  const row = page.locator('#phoneList .phone-row').first();
  await row.locator('[data-role="mirror"]').click();
  await expect.poll(() => page.evaluate(() => window.mirrorCalls)).toEqual([{ id: 'p1' }]);
  await expect(row).toContainText('ERROR: Device unauthorized');
});

test('loadPhones(false) redraws when adbConnected changes', async ({ page }) => {
  await open(page, {
    scrcpy: true,
    phones: [phone('p1', 'Pixel 8', false)],
  });
  await expect(page.locator('#phoneList [data-role="mirror"]')).toHaveCount(0);
  await page.evaluate(() => {
    window.scrcpyState.phones = [{ ...window.scrcpyState.phones[0], adbConnected: true, via: 'USB' }];
    return loadPhones(false);
  });
  await expect(page.locator('#phoneList [data-role="mirror"]')).toHaveCount(1);
});

test('keeps mirror error visible across loadPhones(false) redraws', async ({ page }) => {
  await open(page, {
    scrcpy: true,
    phones: [phone('p1', 'Pixel 8', true), phone('p2', 'Galaxy S23', false)],
    mirrorResponse: { ok: false, errorKind: 'failed', error: 'ERROR: Device unauthorized' },
  });
  const firstRow = page.locator('#phoneList .phone-row').first();
  await firstRow.locator('[data-role="mirror"]').click();
  await expect(firstRow).toContainText('ERROR: Device unauthorized');
  await page.evaluate(() => {
    window.scrcpyState.phones = [window.scrcpyState.phones[0], { ...window.scrcpyState.phones[1], adbConnected: true, via: 'USB' }];
    return loadPhones(false);
  });
  await expect(page.locator('#phoneList .phone-row').first()).toContainText('ERROR: Device unauthorized');
});
