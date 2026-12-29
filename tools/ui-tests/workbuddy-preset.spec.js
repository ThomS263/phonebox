const { test, expect } = require('@playwright/test');

// The preset tier picker (WB-14): one pick writes every switch the tier covers,
// including the ones it turns off, and the pick itself is never stored — it is
// derived from the switches on every load. Always allow and chat titles are
// never touched by a tier: they are set by hand only.

const sel = '#workBuddyPreset';
const bind = (b) => `[data-bind="workBuddy.${b}"]`;
const switches = ['phoneApprovals', 'answerElicitations', 'onlyWhenAway', 'sessions', 'showProgress', 'showToday', 'showUsage'];

const checked = async (page, b) => await page.locator(bind(b)).isChecked();

test('the picker writes every switch a tier covers, also to off', async ({ page }) => {
  await page.goto('/settings/#general');

  // Everything on: the seven controlled switches read on, the two manual ones stay off
  await page.locator(sel).selectOption('everything');
  for (const k of switches) expect(await checked(page, k)).toBe(true);
  expect(await checked(page, 'alwaysAllow')).toBe(false);
  expect(await checked(page, 'shareSessionTitles')).toBe(false);
  await expect(page.locator(sel)).toHaveValue('everything');

  // from Everything to Watch only: the approval switches and "only when away"
  // go off — a tier must set every switch it covers, also to off
  await page.locator(sel).selectOption('watch');
  await expect(checked(page, 'phoneApprovals')).resolves.toBe(false);
  await expect(checked(page, 'answerElicitations')).resolves.toBe(false);
  await expect(checked(page, 'onlyWhenAway')).resolves.toBe(false);
  await expect(checked(page, 'sessions')).resolves.toBe(true);
  // Always allow and chat titles are no tier's business: they stay as they were
  expect(await checked(page, 'alwaysAllow')).toBe(false);
  expect(await checked(page, 'shareSessionTitles')).toBe(false);
  await expect(page.locator(sel)).toHaveValue('watch');
});

test('a set of switches that fits no tier reads Custom; the picker keeps showing the tier the switches match', async ({ page }) => {
  await page.goto('/settings/#general');

  // Watch on, then a hand edit: one switch moved off the tier's pattern
  await page.locator(sel).selectOption('watch');
  await page.locator(bind('showUsage')).uncheck();
  await expect(page.locator(sel)).toHaveValue('custom');
  // an <option> inside a closed <select> has no rendered box, so visibility
  // cannot be asserted; the picker instead removes the hidden attribute from
  // the Custom option only while Custom is the answer
  await expect(page.locator(`${sel} option[value="custom"]`)).not.toHaveAttribute('hidden');

  // putting the switch back returns the picker to the tier the switches match
  await page.locator(bind('showUsage')).check();
  await expect(page.locator(sel)).toHaveValue('watch');
  await expect(page.locator(`${sel} option[value="custom"]`)).toHaveAttribute('hidden', '');
});

test('the Everything label no longer claims to share titles, in every language', async ({ page }) => {
  await page.goto('/settings/#general');
  const { langs, claiming } = await page.evaluate(() => {
    const I = window.PhoneBoxI18n;
    const claim = (s) => /titles|标题|タイトル|제목|tilte|titel|titre|título|titulos|tytu|назва|загол|τιτλ|ज़ेन|ชื่อเรื่อง|judul|عناوين|adresy|titul|názvy|başlık|cím/i.test(s);
    const langs = Object.keys(I.STRINGS).length;
    const claiming = Object.entries(I.STRINGS)
      .filter(([lang, s]) => s['s.workbuddy.preset.everything'] && claim(s['s.workbuddy.preset.everything']))
      .map(([lang]) => lang);
    return { langs, claiming };
  });
  expect(langs).toBeGreaterThanOrEqual(24);
  expect(claiming).toEqual([]);
});
