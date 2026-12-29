// Choosing which OBS mixer sources to show, and their order (#2685). Hiding one changes nothing in OBS.
const { test, expect } = require('@playwright/test');

const inputs = [
  { id: '1', name: 'Mic', volume: 0.5, muted: false },
  { id: '2', name: 'Desktop', volume: 1, muted: true },
  { id: '3', name: 'Music', volume: 0.2, muted: false },
];

test('no choice shows every input in OBS order, a choice filters and orders, and only missing names shows nothing', async ({ page }) => {
  await page.goto('/panel/');
  const seen = await page.evaluate(async (inputs) => {
    const { visibleObsInputs } = await import('/panel/widgets/controls.js');
    const before = JSON.stringify(inputs);
    const names = (list) => list.map((i) => i.name);
    const out = {
      all: names(visibleObsInputs(inputs)),
      empty: names(visibleObsInputs(inputs, [])),
      chosen: visibleObsInputs(inputs, ['Music', 'Mic']).map((i) => i.id),
      missing: names(visibleObsInputs(inputs, ['Music', 'Camera', 'Mic'])),
      none: names(visibleObsInputs(inputs, ['Camera'])),
      blank: names(visibleObsInputs(inputs, ['', '  ', 'Desktop'])),
      twice: visibleObsInputs(inputs, ['Mic', 'Mic']).map((i) => i.id),
      spaced: visibleObsInputs([{ id: '9', name: ' Mic ' }], ['Mic']).map((i) => i.id),
      sameName: visibleObsInputs([{ id: '9', name: 'Mic ' }, { id: '10', name: 'Mic' }], ['Mic']).map((i) => i.id),
      untouched: JSON.stringify(inputs) === before,
    };
    return out;
  }, inputs);
  expect(seen.all).toEqual(['Mic', 'Desktop', 'Music']);
  expect(seen.empty).toEqual(['Mic', 'Desktop', 'Music']);
  expect(seen.chosen).toEqual(['3', '1']);
  expect(seen.missing).toEqual(['Music', 'Mic']);
  expect(seen.none).toEqual([]);
  expect(seen.blank).toEqual(['Desktop']);
  expect(seen.twice).toEqual(['1']);
  expect(seen.spaced).toEqual(['9']);
  expect(seen.sameName).toEqual(['9', '10']);
  expect(seen.untouched).toBe(true);
});

test('a choice of only missing names shows the message, in the panel language', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'de' },
      pages: [{ id: 'controls', title: 'Controls', widgets: [
        { id: 'mix', type: 'obs-mixer', x: 0, y: 0, w: 6, h: 6, options: { sources: ['Not a real source'] } },
      ] }] }));
  });
  await page.goto('/panel/');
  await expect(page.locator('.deck-empty')).toHaveText('Keine der gewählten OBS-Eingänge ist verfügbar');
});
