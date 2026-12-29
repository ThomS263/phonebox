// Settings > Display > Thick sliders (discussion 2703): off by default, one switch for the sliders of every widget.
const { test, expect } = require('@playwright/test');

async function open(page, display) {
  await page.goto('/panel/style.css');
  await page.evaluate((display) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display,
      pages: [{ id: 'one', title: 'One', widgets: [
        { id: 'm', type: 'media', x: 0, y: 0, w: 7, h: 5, options: {} },
        { id: 'd', type: 'device-volume', x: 7, y: 0, w: 5, h: 4, options: {} },
      ] }] }));
  }, display);
  await page.goto('/panel/');
  await expect(page.locator('.w-media .bar')).toBeVisible();
}
const barHeight = (page) => page.locator('.w-media .bar .fill').evaluate((e) => e.offsetHeight);

test('sliders stay thin until the switch in Settings is on', async ({ page }) => {
  await open(page, {});
  expect(await barHeight(page)).toBe(4);
  await page.goto('/settings/#general');
  const box = page.locator('input[data-bind="display.thickSliders"]');
  await expect(box).not.toBeChecked();
  await box.check({ force: true });
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  await page.goto('/panel/');
  await expect(page.locator('body')).toHaveClass(/thick-sliders/);
  await expect.poll(() => barHeight(page)).toBe(14);
});

test('a thick bar takes no more room, and a tap on it still seeks', async ({ page }) => {
  await open(page, {});
  const before = await page.locator('.w-media .bar').boundingBox();
  await open(page, { thickSliders: true });
  const after = await page.locator('.w-media .bar').boundingBox();
  expect(after).toEqual(before);
  await page.mouse.click(after.x + after.width * .75, after.y + after.height / 2);
  await expect.poll(async () => +(await page.locator('.w-media .bar').getAttribute('aria-valuenow'))).toBeGreaterThan(150);
});
