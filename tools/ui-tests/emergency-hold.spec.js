// "Hold to activate" for Emergency mute and Mics off, camera off (#2686): off unless the widget's option
// says so, and a press let go early never mutes anything.
const { test, expect } = require('@playwright/test');

async function show(page, options) {
  await page.goto('/panel/style.css');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'controls', title: 'Controls', widgets: [
        { id: 'privacy', type: 'mics-camera-off', x: 0, y: 0, w: 6, h: 6, options },
      ] }] }));
  }, options);
  await page.goto('/panel/');
  await expect(page.locator('body')).not.toHaveClass(/night/);
  // the demo starts with this microphone muted, which would hide what a press does
  await page.evaluate(() => fetch('/agent/api/controls/command/device?id=mic&muted=false', { method: 'POST' }));
}

const muted = (page) => page.evaluate(async () => {
  const state = await (await fetch('/agent/api/controls/state')).json();
  return state.audio.devices.filter((d) => d.direction === 'input').every((d) => d.muted);
});

test('with the option off, one tap mutes as before and no caption is shown', async ({ page }) => {
  await show(page, {});
  await expect(page.locator('.deck-caption')).toHaveCount(0);
  await page.getByRole('button', { name: 'Mute microphones + stop OBS camera' }).click();
  await expect(page.locator('#toast')).toHaveClass(/\bon\b/);
  expect(await muted(page)).toBe(true);
});

// Every control command the panel sends, answered by the demo as usual.
const countCommands = (page) => page.evaluate(() => {
  window.sent = [];
  const original = window.fetch;
  window.fetch = (url, init) => {
    const path = new URL(url, location.href).pathname;
    if (path.includes('/controls/command/')) window.sent.push(path.split('/').pop());
    return original(url, init);
  };
});
const sent = (page) => page.evaluate(() => window.sent.length);

test('a short press does nothing, and a long one mutes exactly once', async ({ page }) => {
  await show(page, { longPress: true });
  await countCommands(page);
  const button = page.getByRole('button', { name: 'Mute microphones + stop OBS camera' });
  await expect(page.locator('.deck-caption')).toHaveText('Hold to activate');

  await button.dispatchEvent('pointerdown', { pointerId: 1 });
  await page.waitForTimeout(200);
  await button.dispatchEvent('pointerup', { pointerId: 1 });
  await page.waitForTimeout(700);
  expect(await sent(page)).toBe(0);
  expect(await muted(page)).toBe(false);

  await button.dispatchEvent('pointerdown', { pointerId: 1 });
  await expect.poll(() => muted(page)).toBe(true);
  const once = await sent(page);
  expect(once).toBeGreaterThan(0);
  // still held: it must not run a second time
  await page.waitForTimeout(900);
  await button.dispatchEvent('pointerup', { pointerId: 1 });
  await expect(button).toBeEnabled();
  expect(await sent(page)).toBe(once);
  // the state still reaches the widget: the way back is offered
  await expect(page.getByRole('button', { name: 'Unmute microphones' })).toBeVisible();
});

test('a second finger that lifts does not end the hold, and a lost focus does', async ({ page }) => {
  await show(page, { longPress: true });
  await countCommands(page);
  const button = page.getByRole('button', { name: 'Mute microphones + stop OBS camera' });
  await button.dispatchEvent('pointerdown', { pointerId: 1 });
  await page.evaluate(() => window.dispatchEvent(new Event('blur')));
  await expect(button).not.toHaveClass(/held/);
  await page.waitForTimeout(700);
  expect(await sent(page)).toBe(0);

  await button.dispatchEvent('pointerdown', { pointerId: 1 });
  await button.dispatchEvent('pointerdown', { pointerId: 2 });
  await button.dispatchEvent('pointerup', { pointerId: 2 });
  await expect.poll(() => muted(page)).toBe(true);
});

test('from the keyboard, another key that is let go does not end the hold', async ({ page }) => {
  await show(page, { longPress: true });
  await countCommands(page);
  await page.getByRole('button', { name: 'Mute microphones + stop OBS camera' }).focus();
  await page.keyboard.down('Shift');
  await page.keyboard.down(' ');
  await page.keyboard.up('Shift');
  await expect.poll(() => sent(page)).toBeGreaterThan(0);
  await page.keyboard.up(' ');
});

test('the caption follows the panel language', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'de' },
      pages: [{ id: 'controls', title: 'Controls', widgets: [
        { id: 'privacy', type: 'mics-camera-off', x: 0, y: 0, w: 6, h: 6, options: { longPress: true } },
      ] }] }));
  });
  await page.goto('/panel/');
  await expect(page.locator('.deck-caption')).toHaveText('Zum Auslösen gedrückt halten');
});
