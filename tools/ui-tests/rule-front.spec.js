const { test, expect } = require('@playwright/test');

// The "window in front has a title" and "a website is open in front" conditions in Settings > Rules (#943).
test('the title and the website are two conditions of their own, and either can be enough', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(async () => {
    localStorage.clear();
    const config = await (await fetch('/api/settings')).json();
    config.display.language = 'en';
    config.rules = [{ id: 'nas', name: 'NAS', enabled: true, when: 'any', then: 'notify', whileActive: false,
      conditions: [{ when: 'title-in-front', match: 'Tower' }, { when: 'idle', value: 5 }] }];
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  });
  await page.goto('/settings/#rules');
  const card = page.locator('#ruleList > .rule').first();
  const line = card.locator('.rgroup > .line').nth(1);
  await line.locator('select').selectOption('url-in-front');
  const address = card.locator('.rgroup > .line').nth(1).locator('input.match, input[type="text"]').first();
  await expect(address).toHaveAttribute('placeholder', 'address, e.g. 192.168.1.50|github.com/pulls');
  await address.fill('192.168.1.50');
  await expect(card.locator(':scope > .rsentence')).toHaveText(
    'When the window in front has a title (matching Tower) or a website is open in front (matching 192.168.1.50), show a notification.');
});

test('what plays is a condition by title or artist', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(async () => {
    localStorage.clear();
    const config = await (await fetch('/api/settings')).json();
    config.display.language = 'en';
    config.rules = [{ id: 'm', name: 'M', enabled: true, when: 'media-playing', then: 'notify', whileActive: false }];
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  });
  await page.goto('/settings/#rules');
  const card = page.locator('#ruleList > .rule').first();
  await card.locator('select').first().selectOption('media-title');
  const names = page.getByPlaceholder('part of the title or artist, e.g. Lofi|Daft Punk');
  await names.fill('Lofi');
  await expect(card.locator(':scope > .rsentence')).toHaveText('When a certain title is playing (matching Lofi), show a notification.');
});

test('the website condition is offered on Windows only, and a saved one stays', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(async () => {
    localStorage.clear();
    const config = await (await fetch('/api/settings')).json();
    config.rules = [{ id: 'a', name: 'A', enabled: true, when: 'idle', value: 5, then: 'notify', whileActive: false },
      { id: 'b', name: 'B', enabled: true, when: 'url-in-front', match: 'example.com', then: 'notify', whileActive: false }];
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  });
  await page.goto('/settings/#rules');
  const cards = page.locator('#ruleList > .rule');
  const website = (i) => cards.nth(i).locator('select').first().locator('option[value="url-in-front"]');
  await expect(website(0)).toHaveCount(1);
  await page.evaluate(async () => {
    const real = window.fetch;
    window.fetch = async (input, init) => {
      const r = await real(input, init);
      if (!String(input).endsWith('/api/info')) return r;
      return new Response(JSON.stringify({ ...await r.json(), os: 'linux' }), { headers: { 'Content-Type': 'application/json' } });
    };
    await loadInfo();
  });
  await expect(website(0)).toHaveCount(0);
  await expect(cards.nth(0).locator('select').first().locator('option[value="title-in-front"]')).toHaveCount(1);
  await expect(cards.nth(1).locator('select').first()).toHaveValue('url-in-front');
});
