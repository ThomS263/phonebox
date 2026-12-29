// A Proxmox VE server in the NAS widget and in Settings: the overview of a cluster, its storages and its machines, a node
// that is down, and the row that asks for a whole token instead of a user and a key.
const { test, expect } = require('@playwright/test');

const server = { name: 'Lab', type: 'proxmox', host: '192.168.1.60', port: 8006, apiKeySet: true, fingerprint: 'a'.repeat(64) };
const config = (options, tile = { w: 6, h: 6 }, language = 'en') => ({
  night: { enabled: false }, rules: [], shortcuts: [], display: { language }, trueNas: { enabled: true, servers: [server] },
  pages: [{ id: 'one', title: 'One', widgets: options ? [{ id: 'tn', type: 'truenas', x: 0, y: 0, ...tile, options }] : [] }],
});

async function open(page, cfg, answer) {
  if (answer) await page.addInitScript((a) => {
    // the demo puts its own fetch in place when it loads: this answer stays in front of it
    let real = window.fetch.bind(window);
    const mine = (url, init) => (/\/api\/truenas(\?|$)/.test(String(url?.url || url))
      ? Promise.resolve(new Response(JSON.stringify({ enabled: true, at: Date.now(), servers: [a] }), { headers: { 'Content-Type': 'application/json' } })) : real(url, init));
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => mine, set: (f) => { real = f; } });
  }, answer);
  await page.goto('/panel/style.css');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, cfg);
  await page.goto('/panel/');
}
const GB = 2 ** 30;
const node = (name, up, more) => ({ name, up, cpu: up ? 10 : null, mem: up ? GB : null, memTotal: up ? 4 * GB : null, uptimeSec: up ? 3600 : null, uptimeAt: 1000, ...more });
const answer = (more) => ({ name: 'Lab', type: 'proxmox', state: 'connected', errorKind: null, updated: 1000, version: '9.1.2',
  nodes: [node('pve1', true)], guests: [], guestCount: 0, guestsRunning: 0, storages: [],
  totals: { cpu: 10, cpuNode: 'pve1', mem: GB, memTotal: 4 * GB, used: 0, size: 0, nodes: 1, storages: 0 }, ...more });

test('the overview: the machines, the busiest node, the memory and space of the cluster, and each node', async ({ page }) => {
  await open(page, config({}));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.kp-name')).toHaveText('Lab');
  await expect(card.locator('.kp-status')).toHaveText('Proxmox VE 9.1.2');
  await expect(card.locator('.tn-health')).toHaveClass(/\bok\b/);
  await expect(card.locator('.tn-health')).toHaveText('All nodes are up');
  await expect(card.locator('.tn-meter.nodes .tn-v')).toHaveText('2 / 2');
  await expect(card.locator('.tn-meter.guests .tn-v')).toHaveText('5 / 7');
  await expect(card.locator('.tn-meter.guests .tn-pips > i')).toHaveCount(7);
  await expect(card.locator('.tn-meter.cpu .tn-v')).toHaveText('24%');
  await expect(card.locator('.tn-meter.cpu .tn-s')).toHaveText('pve1 (busiest) · 16 CPUs');
  await expect(card.locator('.tn-meter.ram .tn-v')).toHaveText('52%');
  await expect(card.locator('.tn-meter.ram .tn-s')).toHaveText('49.6 GB of 96.0 GB');
  await expect(card.locator('.tn-meter.space .tn-v')).toHaveText('57%'); // the shared storage once, and each node's own
  await expect(card.locator('.tn-store .tn-name')).toHaveText(['pve1', 'pve2']);
  await expect(card.locator('.tn-store').first().locator('.tn-meta')).toHaveText(['Memory 60%', 'Up 25 d 0 h']);
  await expect(page.locator('.w-truenas')).not.toContainText('192.168');
});

test('the CPU of a server alone names no node, and an agent that counts no CPUs says only the node', async ({ page }) => {
  const cpu = page.locator('.w-truenas .tn-meter.cpu .tn-s');
  await open(page, config({}), answer({ totals: { ...answer().totals, cpus: 4 } }));
  await expect(cpu).toHaveText('4 CPUs');
  await open(page, config({}), answer({ nodes: [node('pve1', true), node('pve2', true)], totals: { ...answer().totals, nodes: 2 } }));
  await expect(cpu).toHaveText('pve1 (busiest)');
});

test('a node that is down is named and shown as offline, without figures', async ({ page }) => {
  await open(page, config({}), answer({ nodes: [node('pve1', true), node('pve2', false), node('pve3', null)] }));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.tn-health')).toHaveClass(/\berr\b/);
  await expect(card.locator('.tn-health')).toHaveText('Needs attention: pve2');
  const down = card.locator('.tn-store').nth(1);
  await expect(down).toHaveClass(/\berr\b/);
  await expect(down.locator('.tn-tag')).toHaveText('Offline');
  await expect(down.locator('.tn-gauge, .tn-foot')).toHaveCount(0);
  await expect(card.locator('.tn-store').nth(2).locator('.tn-tag')).toHaveText('?');
  await expect(card.locator('.tn-meter.guests, .tn-meter.space')).toHaveCount(0); // it has none
});

test('a cluster says how many of its nodes are up, from the agent or from a whole list', async ({ page }) => {
  const nodes = [node('pve1', true), node('pve2', false), node('pve3', null)];
  const totals = (more) => ({ totals: { cpu: 10, cpuNode: 'pve1', mem: GB, memTotal: 4 * GB, used: 0, size: 0, storages: 0, ...more } });
  const meter = page.locator('.w-truenas .tn-meter.nodes');
  await open(page, config({}), answer({ nodes, ...totals({ nodes: 3, nodesUp: 1 }) }));
  await expect(meter.locator('.tn-v')).toHaveText('1 / 3');
  await expect(meter).toHaveClass(/\berr\b/);
  for (const [i, tone] of ['ok', 'err', 'unk'].entries()) await expect(meter.locator('.tn-pips > i').nth(i)).toHaveClass(tone);
  await open(page, config({}), answer({ nodes, ...totals({ nodes: 40, nodesUp: 37 }) })); // the list is cut
  await expect(meter.locator('.tn-v')).toHaveText('37 / 40');
  await open(page, config({}), answer({ nodes, ...totals({ nodes: 3 }) })); // an older agent
  await expect(meter.locator('.tn-v')).toHaveText('1 / 3');
  await open(page, config({}), answer({ nodes, ...totals({ nodes: 40 }) }));
  await expect(page.locator('.w-truenas .tn-meter.cpu')).toBeVisible();
  await expect(meter).toHaveCount(0);
  await open(page, config({}), answer({})); // a single server
  await expect(page.locator('.w-truenas .tn-meter.cpu')).toBeVisible();
  await expect(meter).toHaveCount(0);
});

test('the figures of the overview are the whole cluster\'s, also when the lists are cut', async ({ page }) => {
  await open(page, config({}), answer({ nodes: [node('pve1', true), node('pve2', true)], storages: [{ name: 'local', node: 'pve1', shared: false, used: 10e9, size: 100e9 }],
    totals: { cpu: 97, cpuNode: 'pve40', mem: 30 * GB, memTotal: 40 * GB, used: 600e9, size: 1000e9, nodes: 40, storages: 41 } }));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.tn-meter.cpu .tn-v')).toHaveText('97%');
  await expect(card.locator('.tn-meter.cpu .tn-s')).toHaveText('pve40 (busiest)');
  await expect(card.locator('.tn-meter.ram .tn-v')).toHaveText('75%');
  await expect(card.locator('.tn-meter.space .tn-v')).toHaveText('60%');
  await expect(card.locator('.tn-note')).toHaveText(['+38 more', 'Space: +40 more']);
  await open(page, config({ show: 'pools' }), answer({ storages: [{ name: 'nas', node: null, shared: true, used: 1e9, size: 2e9 }], totals: { nodes: 1, storages: 41 } }));
  await expect(card.locator('.tn-note')).toHaveText('+40 more');
});

test('a single server says how long it is up, and a storage that is almost full needs a look', async ({ page }) => {
  await open(page, config({}), answer({ storages: [{ name: 'local', node: 'pve1', shared: false, used: 95e9, size: 100e9 }] }));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.tn-up')).toHaveText(/^Up /);
  await expect(card.locator('.tn-health')).toHaveClass(/\bwarn\b/);
  await expect(card.locator('.tn-health')).toHaveText('Needs attention: local');
  await expect(card.locator('.tn-store')).toHaveCount(0);
});

test('a server that does not answer shows why, and nothing it said before', async ({ page }) => {
  for (const show of ['overview', 'pools', 'docker']) {
    await open(page, config({ show }), answer({ state: 'error', errorKind: 'role', version: null, nodes: null, guests: null, guestCount: null, guestsRunning: null, storages: null, totals: null }));
    const card = page.locator('.w-truenas .tn-card');
    await expect(card.locator('.st-error')).toContainText('PVEAuditor');
    await expect(card.locator('.tn-meter, .tn-pool, .tn-app')).toHaveCount(0);
  }
});

test('the storages, a local one with its node, one of unknown size grey', async ({ page }) => {
  await open(page, config({ show: 'pools' }));
  const stores = page.locator('.w-truenas .tn-pool');
  await expect(stores.locator('.tn-pool-name b')).toHaveText(['backup', 'local · pve1', 'local · pve2']);
  await expect(stores.first().locator('.tn-ring > b')).toHaveText('64%');
  await expect(stores.first().locator('.tn-l1')).toHaveText('5.10 TB of 8.00 TB');
  await open(page, config({ show: 'pools' }), answer({ storages: [{ name: 'nas', node: null, shared: true, used: null, size: null }] }));
  await expect(page.locator('.w-truenas .tn-pool .tn-tag')).toHaveText('?');
  await expect(page.locator('.w-truenas .tn-pool .tn-tag')).toHaveClass(/\bunk\b/);
});

test('the machines, running ones first, and how many are not in the list', async ({ page }) => {
  await open(page, config({ show: 'docker' }));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.kp-status')).toHaveText('5/7');
  const rows = card.locator('.tn-app');
  await expect(rows.locator('.tn-msg')).toHaveText(['database', 'dns', 'git', 'home', 'web', 'desktop', 'test']);
  await expect(card.locator('.tn-sum > span')).toHaveText(['5Running', '2Stopped']);
  await expect(rows.first().locator('.kp-info')).toHaveText('CPU 18% · Memory 65% · pve1');
  await expect(rows.first().locator('.tn-face svg')).toBeVisible();
  await expect(rows.nth(5)).toHaveClass(/\boff\b/);
  await expect(rows.nth(5).locator('.kp-info')).toHaveText('Stopped · pve1');
  await open(page, config({ show: 'docker' }), answer({ guestCount: 70, guestsRunning: 1, guests: [
    { name: 'web', kind: 'vm', node: 'pve1', state: 'RUNNING', cpu: 5, mem: null, memTotal: null, uptimeSec: 60 }, { name: 'old', kind: 'vm', node: 'pve2', state: 'UNKNOWN', cpu: null, mem: null, memTotal: null, uptimeSec: null }] }));
  await expect(rows.nth(1).locator('.kp-info')).toHaveText('State unknown');
  await expect(card.locator('.tn-grid .tn-note')).toHaveText('+68 more');
  await expect(card.locator('.tn-sum > span')).toHaveText(['1Running']); // what the other 69 are is not in the answer
  // a paused one and one of unknown state are not counted as stopped
  await open(page, config({ show: 'docker' }), answer({ guestCount: 4, guestsRunning: 1,
    guests: ['RUNNING', 'PAUSED', 'UNKNOWN', 'STOPPED'].map((state) => ({ name: state, kind: 'ct', node: 'pve1', state })) }));
  await expect(card.locator('.tn-sum > span')).toHaveText(['1Running', '1Paused', '1Stopped', '1State unknown']);
});

test('a small tile cuts nothing in half, and the views are translated', async ({ page }) => {
  await open(page, config({}, { w: 3, h: 2 }, 'de'));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.tn-health')).toHaveText('Alle Knoten laufen');
  await expect(card.locator('.tn-meter.guests .tn-v')).toBeVisible();
  expect(await card.evaluate((el) => el.scrollHeight <= el.clientHeight + 1)).toBe(true);
});

test('Settings: a Proxmox VE row asks for the whole token and no user, on port 8006, and offers its own views', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate((c) => localStorage.setItem('pb-demo-config', JSON.stringify(c)),
    { ...config(null), trueNas: { enabled: true, servers: [{ name: 'Lab', type: 'truenas', host: '192.168.1.60', username: 'u', apiKeySet: true }] } });
  await page.goto('/settings/#general');
  await page.waitForFunction(() => cfg && cfg.pages);
  const row = page.locator('.truenas-server');
  await row.getByRole('combobox', { name: 'Server type' }).selectOption('proxmox');
  await expect(row.getByRole('spinbutton')).toHaveValue('8006');
  await expect(row.getByRole('textbox', { name: 'User', exact: true })).toHaveCount(0);
  await expect(row.getByLabel('API token (user@realm!name=secret)')).toHaveValue('');
  await expect(row).toContainText('PVEAuditor');
  expect(await page.evaluate(() => cfg.trueNas.servers[0])).toEqual({ name: 'Lab', type: 'proxmox', host: '192.168.1.60', port: 8006 }); // the TrueNAS key and user are gone
  await row.getByRole('button', { name: 'Test' }).click();
  await expect(row.locator('.truenas-state')).toHaveText('Connected: pve1, pve2, Proxmox VE 9.1.2. Save to keep the certificate.');
  // back again: the port still at a type's default follows
  await row.getByRole('combobox', { name: 'Server type' }).selectOption('synology');
  await expect(row.getByRole('spinbutton')).toHaveValue('5001');
  await row.getByRole('combobox', { name: 'Server type' }).selectOption('proxmox');

  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'nas-test', type: 'truenas', x: 0, y: 0, w: 6, h: 3, options: {} });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  await expect(page.locator('#inspector .field', { has: page.getByText('Show', { exact: true }) }).locator('select option')).toHaveText(['Overview', 'Space', 'VMs and containers']);
});
