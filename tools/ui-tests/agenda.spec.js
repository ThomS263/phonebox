const { test, expect } = require('@playwright/test');

test.use({ timezoneId: 'America/New_York' });

test('a one-day agenda ends at local midnight when clocks spring forward', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-03-09T01:00:00Z')); // Sunday 21:00 after the change
  await page.addInitScript(() => {
    const config = JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'agenda-test', title: 'Agenda', widgets: [
        { id: 'agenda', type: 'agenda', x: 0, y: 0, w: 12, h: 6, options: { days: 1 } },
      ] }],
    });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  });
  await page.goto('/panel/');
  const agenda = page.locator('[data-id="agenda-test"] .w-agenda');
  await expect(agenda).toBeVisible();
  await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    const event = (title, start) => ({
      title, start: Date.parse(start), end: Date.parse(start) + 30 * 60_000, calendar: 'Work',
    });
    D.calendar = { updated: Date.now(), events: [
      event('Late Sunday', '2026-03-09T03:00:00Z'),
      event('Early Monday', '2026-03-09T04:30:00Z'),
    ] };
    emit('calendar');
  });

  await expect(agenda).toContainText('Late Sunday');
  await expect(agenda).not.toContainText('Early Monday');
});

test('a 31-day agenda shows events after two weeks and respects its own end date', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-03-10T19:00:00Z'));
  await page.addInitScript(() => {
    const config = JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'agenda-test', title: 'Agenda', widgets: [
        { id: 'short', type: 'agenda', x: 0, y: 0, w: 6, h: 6, options: { days: 14 } },
        { id: 'long', type: 'agenda', x: 6, y: 0, w: 6, h: 6, options: { days: 31 } },
      ] }],
    });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  });
  await page.goto('/panel/');
  const agendas = page.locator('[data-id="agenda-test"] .w-agenda');
  await expect(agendas).toHaveCount(2);
  await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    const event = (title, start) => ({
      title, start: Date.parse(start), end: Date.parse(start) + 30 * 60_000, calendar: 'Work',
    });
    D.calendar = { updated: Date.now(), events: [
      event('In three weeks', '2026-03-31T14:00:00Z'),
      event('Last day', '2026-04-10T03:30:00Z'),
      event('Beyond 31 days', '2026-04-10T04:30:00Z'),
    ] };
    emit('calendar');
  });
  await expect(agendas.nth(0)).not.toContainText('In three weeks');
  await expect(agendas.nth(1)).toContainText('In three weeks');
  await expect(agendas.nth(1)).toContainText('Last day');
  await expect(agendas.nth(1)).not.toContainText('Beyond 31 days');
});

test.describe('where the clocks change at midnight', () => {
  test.use({ timezoneId: 'America/Santiago' });

  test('a one-day agenda ends at midnight on the day whose own midnight was skipped', async ({ page }) => {
    // Sunday 6 September 2026 starts at 01:00 in Santiago; it is 21:00 that Sunday, and the window ends at Monday 00:00
    await page.clock.setFixedTime(new Date('2026-09-07T00:00:00Z'));
    await page.addInitScript(() => {
      const config = JSON.stringify({
        night: { enabled: false }, rules: [], shortcuts: [],
        pages: [{ id: 'agenda-test', title: 'Agenda', widgets: [
          { id: 'agenda', type: 'agenda', x: 0, y: 0, w: 12, h: 6, options: { days: 1 } },
        ] }],
      });
      localStorage.setItem('cfg', config);
      localStorage.setItem('pb-demo-config', config);
    });
    await page.goto('/panel/');
    const agenda = page.locator('[data-id="agenda-test"] .w-agenda');
    await expect(agenda).toBeVisible();
    await page.evaluate(async () => {
      const { D, emit } = await import('/panel/main.js');
      const event = (title, start) => ({
        title, start: Date.parse(start), end: Date.parse(start) + 30 * 60_000, calendar: 'Work',
      });
      D.calendar = { updated: Date.now(), events: [
        event('Late Sunday', '2026-09-07T02:00:00Z'),
        event('Early Monday', '2026-09-07T03:30:00Z'),
      ] };
      emit('calendar');
    });

    await expect(agenda).toContainText('Late Sunday');
    await expect(agenda).not.toContainText('Early Monday');
  });
});


for (const { width, hour12 = false } of [{ width: 360 }, { width: 780 }, { width: 780, hour12: true }]) {
  const language = hour12 ? 'en' : 'de';
  test(`agenda time and title remain readable at 150% (${language}, ${width}px viewport)`, async ({ page }) => {
    await page.setViewportSize({ width, height: 420 });
    await page.clock.setFixedTime(new Date('2026-03-10T19:00:00Z'));
    await page.addInitScript(({ language, hour12 }) => {
      const w = hour12 ? 4 : 6;
      const config = JSON.stringify({
        night: { enabled: false }, rules: [], shortcuts: [],
        display: { language, hour12, appearance: { fontScale: 150 } },
        pages: [{ id: 'agenda-layout', title: 'Agenda', widgets: [
          { id: 'agenda', type: 'agenda', x: 0, y: 0, w, h: 6, options: {} },
          { id: 'stack', type: 'stack', x: w, y: 0, w, h: 6, options: {
            widgets: [{ id: 'stack-agenda', type: 'agenda', options: {} }],
          } },
        ] }],
      });
      localStorage.setItem('cfg', config);
      localStorage.setItem('pb-demo-config', config);
    }, { language, hour12 });
    await page.goto('/panel/');
    const agendas = [
      page.locator('[data-id="agenda-layout"] .w-agenda').first(),
      page.locator('[data-id="agenda-layout"] .w-stack .stack-item.active .w-agenda'),
    ];
    for (const agenda of agendas) await expect(agenda).toBeVisible();

    await page.evaluate(async (hour12) => {
      const { D, emit } = await import('/panel/main.js');
      const now = Date.now();
      const event = hour12
        ? { start: now + 3_600_000, end: now + 7_200_000 }
        : { allDay: true, start: new Date(2026, 2, 10).getTime(), end: new Date(2026, 2, 11).getTime() };
      D.calendar = { updated: now, events: [{
        ...event, title: 'Sample calendar event', calendar: 'Demo', color: '#60a5fa',
      }] };
      emit('calendar');
      await document.fonts.ready;
    }, hour12);

    for (const agenda of agendas) {
      const row = agenda.locator('.ag-row').filter({ hasText: 'Sample calendar event' });
      await expect(row.locator('.ag-time')).toHaveText(hour12 ? /4:00\s*PM/i : 'ganztägig');
      await expect(row.locator('.ag-time')).toHaveCSS('font-size', '19.5px');
      if (hour12) await expect(row.locator('.ag-when')).not.toBeEmpty();
      const layout = await row.evaluate(row => {
        const time = row.querySelector('.ag-time');
        const column = time.getBoundingClientRect();
        const title = row.querySelector('.ag-title').getBoundingClientRect();
        const range = document.createRange();
        range.selectNodeContents(time);
        const lines = [...range.getClientRects()];
        return {
          lineCount: lines.length,
          timeFits: lines.every(line => line.left >= column.left - 1 && line.right <= column.right + 1),
          titleWidth: title.width,
        };
      });
      expect.soft(layout.timeFits).toBe(true);
      expect(layout.titleWidth).toBeGreaterThan(30);
      if (width === 780) expect(layout.lineCount).toBe(1);
    }
  });
}


test('short time labels keep agenda titles aligned at the default font size', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-03-10T19:00:00Z'));
  await page.addInitScript(() => {
    const config = JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      display: { language: 'en', hour12: false, appearance: { fontScale: 100 } },
      pages: [{ id: 'agenda-layout', title: 'Agenda', widgets: [
        { id: 'agenda', type: 'agenda', x: 0, y: 0, w: 6, h: 6, options: {} },
      ] }],
    });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  });
  await page.goto('/panel/');
  const agenda = page.locator('[data-id="agenda-layout"] .w-agenda');
  await expect(agenda).toBeVisible();

  await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    const now = Date.now();
    const day = new Date(now);
    day.setHours(0, 0, 0, 0);
    D.calendar = { updated: now, events: [
      { title: 'All-day event', allDay: true, start: day.getTime(), end: day.getTime() + 86_400_000, calendar: 'Demo' },
      { title: 'Timed event', start: now + 3_600_000, end: now + 7_200_000, calendar: 'Demo' },
    ] };
    emit('calendar');
    await document.fonts.ready;
  });

  await expect(agenda.locator('.ag-row')).toHaveCount(2);
  const titleStarts = await agenda.locator('.ag-title').evaluateAll(titles =>
    titles.map(title => title.getBoundingClientRect().left));
  expect(titleStarts[0]).toBeCloseTo(titleStarts[1], 0);
});

for (const compact of [false, true]) {
  for (const showCountdown of [undefined, false]) {
    const mode = compact ? 'compact' : 'full';
    test('Agenda ' + mode + ' countdown ' + (showCountdown === false ? 'can be hidden' : 'is on by default'), async ({ page }) => {
      await page.clock.setFixedTime(new Date('2026-03-10T19:00:00Z'));
      await page.addInitScript(({ compact, showCountdown }) => {
        const height = compact ? 1 : 6;
        const options = { showCountdown };
        const config = JSON.stringify({
          night: { enabled: false }, rules: [], shortcuts: [],
          display: { language: 'en', hour12: false },
          pages: [{ id: 'agenda-countdown', title: 'Agenda', widgets: [
            { id: 'agenda', type: 'agenda', x: 0, y: 0, w: 6, h: height, options },
            { id: 'stack', type: 'stack', x: 6, y: 0, w: 6, h: height, options: {
              widgets: [{ id: 'stack-agenda', type: 'agenda', options }],
            } },
          ] }],
        });
        localStorage.setItem('cfg', config);
        localStorage.setItem('pb-demo-config', config);
      }, { compact, showCountdown });
      await page.goto('/panel/');
      const cards = page.locator('[data-id="agenda-countdown"] .w-agenda');
      await expect(cards).toHaveCount(2);
      await page.evaluate(async () => {
        const { D, emit } = await import('/panel/main.js');
        const now = Date.now();
        D.calendar = { updated: now, events: [
          { title: 'Test event', start: now + 3_600_000, end: now + 7_200_000, calendar: 'Demo', color: '#60a5fa' },
        ] };
        emit('calendar');
      });

      for (const card of await cards.all()) {
        await expect(card).toContainText('Test event');
        await expect(card).toContainText('16:00');
        if (showCountdown === false) {
          if (compact) await expect(card.locator('.ag-big-s')).toHaveText('Today · 16:00');
          else await expect(card.locator('.ag-when')).toBeEmpty();
        } else {
          await expect(card.locator(compact ? '.ag-big-s' : '.ag-when')).toContainText(/\bin 1 h/i);
        }
      }
    });
  }
}

for (const compact of [false, true]) {
  const size = compact ? 'compact' : 'full';
  for (const inStack of [false, true]) {
    test('Agenda ' + size + ' end time can be hidden per widget' + (inStack ? ' in a Smart Stack' : ''), async ({ page }) => {
      await page.clock.setFixedTime(new Date('2026-03-10T19:00:00Z'));
      await page.addInitScript(({ compact, inStack }) => {
        const height = compact ? 1 : 6;
        const defaultOptions = { showCountdown: false };
        const hiddenOptions = { showEndTime: false };
        const agenda = (id, x, options) => inStack
          ? { id, type: 'stack', x, y: 0, w: 6, h: height, options: {
            widgets: [{ id: id + '-child', type: 'agenda', options }],
          } }
          : { id, type: 'agenda', x, y: 0, w: 6, h: height, options };
        const config = JSON.stringify({
          night: { enabled: false }, rules: [], shortcuts: [],
          display: { language: 'de', hour12: false },
          pages: [{ id: 'agenda-end-time', title: 'Agenda', widgets: [
            agenda('default-agenda', 0, defaultOptions),
            agenda('hidden-agenda', 6, hiddenOptions),
          ] }],
        });
        localStorage.setItem('cfg', config);
        localStorage.setItem('pb-demo-config', config);
      }, { compact, inStack });
      await page.goto('/panel/');
      const cards = page.locator('[data-id="agenda-end-time"] .w-agenda');
      await expect(cards.first()).toBeVisible();
      await expect(cards).toHaveCount(2);
      await page.evaluate(async () => {
        const { D, emit } = await import('/panel/main.js');
        const now = Date.now();
        D.calendar = { updated: now, events: [
          { title: 'Running event', start: now - 1_800_000, end: now + 1_800_000, calendar: 'Demo', color: '#60a5fa' },
          { title: 'Next event', start: now + 3_600_000, end: now + 7_200_000, calendar: 'Demo', color: '#60a5fa' },
        ] };
        emit('calendar');
      });

      const [defaultCard, hiddenCard] = await cards.all();
      if (compact) {
        await expect(defaultCard.locator('.ag-big-s')).toHaveText('Jetzt · bis 15:30');
        await expect(hiddenCard.locator('.ag-big-s')).toHaveText('Jetzt · 14:30');
        await expect(hiddenCard.locator('.ag-big-t')).toHaveText('Running event');
        await expect(hiddenCard.locator('.ag-big-s')).toHaveCSS('color', 'rgb(96, 165, 250)');
      } else {
        const running = hiddenCard.locator('.ag-row.now');
        await expect(defaultCard.locator('.ag-row.now .ag-when')).toHaveText('bis 15:30');
        await expect(running.locator('.ag-title')).toHaveText('Running event');
        await expect(running.locator('.ag-time')).toHaveText('14:30');
        await expect(running.locator('.ag-when')).toBeEmpty();
        await expect(defaultCard.locator('.ag-row').filter({ hasText: 'Next event' }).locator('.ag-when')).toBeEmpty();
        await expect(hiddenCard.locator('.ag-row').filter({ hasText: 'Next event' }).locator('.ag-when')).not.toBeEmpty();
      }
    });
  }
}


test('Agenda end time labels are available in all interface languages', async ({ page }) => {
  await page.goto('/panel/');
  const { missing, english } = await page.evaluate(() => {
    const { LANGUAGES, CATALOG, PANEL, setLang, tc, tp } = window.PhoneBoxI18n;
    const label = 'Show end time for ongoing events';
    const missing = LANGUAGES.map(({ code }) => code).filter(code => code !== 'en' &&
      (!CATALOG[code]?.[label]?.trim()
       || !PANEL[code]?.Now?.trim()
       || !PANEL[code]?.['until {time}']?.includes('{time}')));
    setLang('en');
    return { missing, english: [tc(label), tp('Now'), tp('until {time}')] };
  });
  expect(missing).toEqual([]);
  expect(english).toEqual(['Show end time for ongoing events', 'Now', 'until {time}']);
});

test('an agenda row opens its event on the computer only when the widget allows it', async ({ page }) => {
  // a pinned clock keeps the demo's event ids stable between the list load and the tap
  await page.clock.setFixedTime(new Date('2026-06-15T10:00:00Z'));
  await page.addInitScript(() => { window.__pc = []; });
  // the demo answers the endpoint in the page, so the recorder goes in front of it after it loads
  const record = () => page.evaluate(() => {
    const demoFetch = window.fetch;
    window.fetch = (input, ...rest) => {
      const u = String(input);
      if (u.includes('/api/calendar/open')) window.__pc.push([(rest[0] && rest[0].method) || 'GET', u]);
      return demoFetch(input, ...rest);
    };
  });
  const config = (open) => JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts: [],
    pages: [{ id: 'cal', title: 'Cal', enabled: true, widgets: [
      { id: 'ag', type: 'agenda', x: 0, y: 0, w: 12, h: 6, options: { days: 7, open } },
    ] }],
  });
  // off by default: no row is tappable and nothing is asked of the computer
  await page.goto('/panel/style.css');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', c); }, config(false));
  await page.goto('/panel/');
  await record();
  await expect(page.locator('.w-agenda .ag-row').first()).toBeVisible();
  await expect(page.locator('.w-agenda .ag-row.link')).toHaveCount(0);
  await page.locator('.w-agenda .ag-row').first().click();
  expect(await page.evaluate(() => window.__pc)).toEqual([]);
  // the option on: the row carries the event's opaque id to the computer, and the agent can refuse a stale one
  await page.evaluate((c) => localStorage.setItem('pb-demo-config', c), config(true));
  await page.reload();
  await record();
  await expect(page.locator('.w-agenda .ag-row.link').first()).toBeVisible();
  await page.locator('.w-agenda .ag-row.link').first().click();
  await expect.poll(() => page.evaluate(() => window.__pc.length)).toBe(1);
  const [method, url] = await page.evaluate(() => window.__pc[0]);
  expect(method).toBe('POST');
  // the id the demo serves for the first row is the one the tap sends
  const served = await page.evaluate(async () => (await (await import('/panel/main.js')).api('/calendar')).events.filter((e) => e.canOpen).map((e) => e.id));
  expect(served).toContain(new URL(url, 'http://x').searchParams.get('id'));
});
