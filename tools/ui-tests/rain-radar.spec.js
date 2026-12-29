// Rain radar: RainViewer's last two hours around the weather location. No request leaves the test.
const { test, expect } = require('@playwright/test');

const frame = (n) => ({ time: 1700000000 + n * 600, path: '/v2/radar/f' + n });
async function open(page, pages) {
  const net = { meta: 0, tiles: [], past: [1, 2, 3].map(frame), fail: false };
  await page.route('**/public/weather-maps.json', (route) => { net.meta++; return net.fail ? route.fulfill({ status: 503, body: 'offline' })
    : route.fulfill({ json: { host: 'https://evil.example', radar: { past: [...net.past, { time: 9, path: 'https://evil.example/x' }], nowcast: [frame(99)] } } }); });
  await page.route('https://tilecache.rainviewer.com/**', (route) => { net.tiles.push(new URL(route.request().url()).pathname);
    return route.fulfill({ contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256"><rect width="256" height="256" fill="#287bca"/></svg>' }); });
  await page.clock.install();
  await page.goto('/panel/style.css');
  await page.evaluate((pages) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], rules: [], pages })); },
    pages || [{ id: 'radar', title: 'Radar', widgets: [{ id: 'r', type: 'rain-radar', x: 0, y: 0, w: 8, h: 6, options: {} }] }]);
  await page.goto('/panel/');
  return net;
}
const frames = (net) => [...new Set(net.tiles.map((t) => t.split('/')[3]))];
const seconds = async (page, n) => { for (let i = 0; i < n; i++) await page.clock.runFor(1000); };

test('the newest frame comes first, the place is in the middle, and only the two hosts are asked', async ({ page }) => {
  const other = []; page.on('request', (r) => { if (/evil|openstreetmap/.test(r.url())) other.push(r.url()); });
  const net = await open(page);
  await expect(page.locator('.rr-cell')).toHaveCount(4);
  expect(frames(net)).toEqual(['f3']);
  expect(net.tiles).toHaveLength(4);
  await seconds(page, 12);
  await expect.poll(() => frames(net)).toEqual(['f3', 'f2', 'f1']);
  expect(net.tiles).toHaveLength(12);
  expect(other).toEqual([]);
  await expect(page.getByRole('link', { name: '© RainViewer' })).toHaveAttribute('href', 'https://www.rainviewer.com/');
  // both rings are inside the window here (Tallinn, 59° north) too
  expect(await page.locator('.rr-ring').evaluateAll((l) => l.map((c) => +c.getAttribute('r')).every((r) => r > 10 && r < 126))).toBe(true);
  // the tiles cover the whole round window, wherever the place lies in them
  const covered = await page.evaluate(() => { const m = document.querySelector('.rr-map').getBoundingClientRect(), t = document.querySelector('.rr-tiles').getBoundingClientRect();
    return [t.left <= m.left + 2, t.top <= m.top + 2, t.right >= m.right - 2, t.bottom >= m.bottom - 2, Math.abs(m.width - m.height) < 1]; });
  expect(covered).toEqual([true, true, true, true, true]);
});

test('time and play go through the frames that are here', async ({ page }) => {
  const net = await open(page);
  const time = page.getByRole('slider', { name: 'Radar time' }), play = page.getByRole('button', { name: 'Play or pause' });
  await expect(page.locator('.rr-cell')).toHaveCount(4);
  await expect(time).toHaveValue('2');
  await expect(play).toBeDisabled();
  // a frame that isn't here yet: the picture before stays, and so does its time
  const when = page.locator('.rr-when'), newest = await when.textContent();
  await time.fill('0');
  await expect(when).toHaveText(newest);
  await expect(page.locator('.rr-cell')).toHaveCount(4);
  await time.fill('2');
  await seconds(page, 10);
  await expect.poll(() => frames(net).length).toBe(3);
  await play.click();
  await expect(play).toHaveAttribute('aria-pressed', 'true');
  await page.clock.runFor(750);
  await expect(time).toHaveValue('0');
  await time.fill('1');
  await expect(play).toHaveAttribute('aria-pressed', 'false');
});

test('a new list keeps the frames that are still in it, and a failed one keeps the picture', async ({ page }) => {
  const net = await open(page);
  await seconds(page, 12);
  await expect.poll(() => frames(net).length).toBe(3);
  net.past = [2, 3, 4].map(frame);
  await page.clock.fastForward(5 * 60_000);
  await seconds(page, 12);
  await expect.poll(() => net.meta).toBe(2);
  expect(net.tiles).toHaveLength(16); // only the new frame's four
  expect(frames(net)).toEqual(['f3', 'f2', 'f1', 'f4']);
  net.fail = true;
  await page.clock.fastForward(5 * 60_000);
  await seconds(page, 5);
  expect(net.meta).toBe(3);
  await expect(page.locator('.rr-cell')).toHaveCount(4);
  await expect(page.locator('.rr-empty')).toBeHidden();
});

test('nothing is asked for a widget on another page', async ({ page }) => {
  const net = await open(page, [{ id: 'one', title: 'One', widgets: [{ id: 'c', type: 'clock', x: 0, y: 0, w: 6, h: 4, options: { weather: false } }] },
    { id: 'radar', title: 'Radar', widgets: [{ id: 'r', type: 'rain-radar', x: 0, y: 0, w: 8, h: 6, options: {} }] }]);
  await seconds(page, 20);
  expect(net.meta).toBe(0);
  await page.evaluate(async () => (await import('/panel/main.js')).gotoPageRef('radar'));
  await seconds(page, 3);
  await expect.poll(() => net.meta).toBe(1);
});
