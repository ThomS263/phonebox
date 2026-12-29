const { test, expect } = require('@playwright/test');

// The Camera widget as this computer's mouse and keyboard: the enlarged picture of the screen with its bar, taps and
// gestures sent through the app's bridge (faked here), the clipboard both ways, pinch zoom and two-finger scrolling.
const SCREEN = { id: 'screen00001', kind: 'desktop', name: '', url: '', transport: 'tcp', fps: 5 };

async function control(page, { width = 780, height = 360, native = false } = {}) {
  await page.setViewportSize({ width, height });
  await page.addInitScript((native) => {
    window.__pad = [];
    window.__dropped = 0;
    window.__copied = null;
    window.__pasted = [];
    window.Android = {
      trackpad: (key, type, dx, dy, delta) => { window.__pad.push({ type, dx, dy, delta }); },
      clipboardText: () => 'from the phone',
      setClipboardText: (key, text) => { window.__copied = text; return true; },
      postClipboard: (key, id, path, text) => {
        window.__pasted.push({ path, text });
        setTimeout(() => window.onClipboardPosted(id, 200, '{"ok":true}'));
        return true;
      },
      trackpadDrop: () => { window.__dropped++; },
      haptic() {},
    };
    // the app's own decoder: each request answers with the run its events will carry
    if (native) Object.assign(window.Android, { screenVideo: () => { window.__run = (window.__run || 0) + 1; return window.__run; },
      screenVideoPlace() {}, screenVideoStop() {} });
    const wrap = () => {
      const f = window.fetch;
      if (!f || f.__ctl) return;
      const g = (input, init) => {
        const url = typeof input === 'string' ? input : input.url;
        // the app's WebView keeps a request's body to itself, so a paste sent this way would arrive empty
        if (url.includes('/dictate/clipboard') && init?.method === 'POST') window.__pasted.push('no body');
        else if (url.includes('/dictate?') && init?.method === 'POST') {
          (window.__typed ||= []).push(decodeURIComponent(url.replace(/^.*\/dictate\?[^&]*&/, '')));
          // a slow computer: the text stays on its way until the test opens the gate, with a failure if it says so
          if (window.__gate) return window.__gate.then((fails) => (fails ? new Response('{"error":"no"}', { status: 500 }) : f(input, init)))
            .finally(() => setTimeout(() => { window.__answered = (window.__answered || 0) + 1; }));
        }
        return f(input, init);
      };
      g.__ctl = true;
      window.fetch = g;
    };
    setInterval(wrap, 10);
  }, native);
  await page.goto('/panel/style.css');
  await page.evaluate((screen) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [],
      cameras: { ffmpeg: '', desktop: true, sources: [screen] },
      pages: [{ id: 'cams', title: 'Cams', enabled: true, widgets: [{ id: 'cam', type: 'camera', x: 0, y: 0, w: 6, h: 4,
        options: { camera: screen.id, control: true } }] }] }));
  }, SCREEN);
  await page.goto('/panel/');
  await page.locator('.w.cam-tap').click();
  const view = page.locator('.cam-big.cam-ctl');
  await expect(view).toBeVisible();
  // a picture of the screen to aim at
  await expect.poll(() => view.evaluate((v) => [...v.querySelectorAll('img.cam-img')].some((i) => i.naturalWidth > 0))).toBe(true);
  return view;
}

// one finger or two on the picture, as the pointer events a touch screen sends
async function touch(view, steps) {
  await view.evaluate(async (v, steps) => {
    const r = v.getBoundingClientRect();
    for (const [type, id, x, y] of steps) {
      v.dispatchEvent(new PointerEvent(type, { pointerId: id, pointerType: 'touch', isPrimary: id === 1, bubbles: true,
        clientX: r.left + x, clientY: r.top + y }));
      await new Promise((done) => requestAnimationFrame(done));
    }
  }, steps);
}

test('a tap on the picture moves the pointer there and clicks', async ({ page }) => {
  const view = await control(page);
  await touch(view, [['pointerdown', 1, 390, 150], ['pointerup', 1, 390, 150]]);
  const pad = await page.evaluate(() => window.__pad);
  const to = pad.find((m) => m.type === 'moveto');
  expect(to.dx).toBeGreaterThan(0.3);
  expect(to.dx).toBeLessThan(0.7);
  expect(pad.at(-1).type).toBe('click');
});

test('on a phone held upright the bar keeps its icons and stays on the screen', async ({ page }) => {
  const view = await control(page, { width: 360, height: 740 });
  const bar = view.locator('.cam-bar');
  const box = await bar.boundingBox();
  expect(box.x).toBeGreaterThanOrEqual(0);
  expect(box.x + box.width).toBeLessThanOrEqual(360);
  await expect(bar.locator('.cam-btn > span').first()).toBeHidden();
  await expect(bar.getByRole('button', { name: 'Clipboard' })).toBeVisible();
});

test('the clipboard: the phone\'s text is pasted on the computer, the computer\'s copied to the phone', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Clipboard' }).click();
  await expect(view).toHaveClass(/cam-clip-open/);
  await view.getByRole('button', { name: 'Paste on the computer' }).click();
  await expect.poll(() => page.evaluate(() => window.__pasted)).toEqual([{ path: '/api/dictate/clipboard?widget=cams%2Fcam', text: 'from the phone' }]);
  await expect(page.locator('#toast, .toast').filter({ hasText: 'Pasted on the computer' })).toBeVisible();
  await view.getByRole('button', { name: 'Copy from the computer' }).click();
  await expect.poll(() => page.evaluate(() => window.__copied)).toBe('Copied on the demo computer');
  // the keyboard's row and the clipboard's take turns
  await view.getByRole('button', { name: 'Keyboard' }).click();
  await expect(view).not.toHaveClass(/cam-clip-open/);
  await expect(view).toHaveClass(/cam-keys-open/);
});

test('Keys opens the key rows without the phone\'s keyboard: shortcuts, and a modifier tapped twice stays held', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Keys' }).click();
  await expect(view).toHaveClass(/cam-combos-open/);
  // the phone's keyboard stays closed: nothing types, so the picture keeps its room
  await expect(view.locator('textarea.cam-type')).not.toBeFocused();
  const keys = view.locator('.cam-keys').first();
  await keys.getByRole('button', { name: 'Alt+Tab' }).click();
  await keys.getByRole('button', { name: 'Ctrl+C' }).click();
  await expect(view.locator('textarea.cam-type')).not.toBeFocused();
  // Shift twice: held for every arrow until it is tapped again
  const shift = view.locator('.cam-keys').getByRole('button', { name: 'Shift' });
  await shift.click();
  await shift.click();
  await expect(shift).toHaveClass(/lock/);
  await view.locator('.cam-keys').getByRole('button', { name: '→' }).click();
  await view.locator('.cam-keys').getByRole('button', { name: '→' }).click();
  // a held Shift joins a shortcut: Shift and Alt+Tab goes back
  await keys.getByRole('button', { name: 'Alt+Tab' }).click();
  await shift.click();
  await expect(shift).not.toHaveClass(/on|lock/);
  await view.locator('.cam-keys').getByRole('button', { name: '→' }).click();
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['key=tab&mods=alt', 'key=c&mods=ctrl',
    'key=right&mods=shift', 'key=right&mods=shift', 'key=tab&mods=shift,alt', 'key=right']);
  // Keyboard takes the same row over with the phone's keyboard; closing it lets a locked key go
  await shift.click();
  await shift.click();
  await view.getByRole('button', { name: 'Keyboard' }).click();
  await expect(view).not.toHaveClass(/cam-combos-open/);
  await expect(view.locator('textarea.cam-type')).toBeFocused();
  await view.getByRole('button', { name: 'Keyboard' }).click();
  await expect(view).not.toHaveClass(/cam-keys-open/);
  // a closed row is hidden, so it is opened again to see that nothing is held any more
  await view.getByRole('button', { name: 'Keys' }).click();
  await expect(shift).not.toHaveClass(/on|lock/);
});

test('the rows, the joystick and the picture keep clear of each other, also in a short view with Keys', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('pb-cam-pad', '1'));
  for (const [width, height] of [[640, 360], [360, 740]]) {
    const view = await control(page, { width, height });
    await view.getByRole('button', { name: 'Keys' }).click();
    const box = await view.boundingBox(), tools = await view.locator('.cam-tools').boundingBox();
    const pad = await view.locator('.cam-pad').boundingBox();
    // the joystick is inside the view and above the rows, drawn smaller when it has to be
    expect(pad.y).toBeGreaterThanOrEqual(box.y);
    expect(pad.y + pad.height).toBeLessThanOrEqual(tools.y + 1);
    // the picture's room ends where the rows begin
    const bottom = await view.locator('.cam-img').first().evaluate((i) => parseFloat(getComputedStyle(i).bottom));
    expect(Math.abs(bottom - tools.height)).toBeLessThanOrEqual(1);
  }
});

test('two fingers spread zoom the picture, and Fit puts it back', async ({ page }) => {
  const view = await control(page);
  const fit = view.getByRole('button', { name: 'Fit' });
  await expect(fit).toBeHidden();
  await touch(view, [['pointerdown', 1, 300, 150], ['pointerdown', 2, 400, 150],
    ['pointermove', 2, 450, 150], ['pointermove', 2, 520, 150], ['pointermove', 1, 260, 150],
    ['pointerup', 2, 520, 150], ['pointerup', 1, 260, 150]]);
  const scale = () => view.locator('img.cam-img').first().evaluate((i) => new DOMMatrix(getComputedStyle(i).transform).a);
  expect(await scale()).toBeGreaterThan(1.5);
  await expect(fit).toBeVisible();
  // zooming is not scrolling, and no click either
  expect((await page.evaluate(() => window.__pad)).filter((m) => m.type !== 'moveto')).toEqual([]);
  await fit.click();
  expect(await scale()).toBe(1);
  await expect(fit).toBeHidden();
});

// keeps performance.now() and requestAnimationFrame timestamps 16 ms apart per real frame so runner load cannot space flick samples >= 100 ms apart
async function steadyClock(page) {
  await page.evaluate(() => {
    const realRaf = window.requestAnimationFrame.bind(window);
    let now = performance.now(), lastReal = -1;
    performance.now = () => now;
    window.requestAnimationFrame = (cb) => realRaf((realAt) => {
      if (realAt !== lastReal) { lastReal = realAt; now += 16; }
      cb(now);
    });
  });
}

test('two fingers moving together scroll the computer\'s page smoothly, and keep going after a flick', async ({ page }) => {
  const view = await control(page);
  await steadyClock(page);
  const steps = [['pointerdown', 1, 300, 80], ['pointerdown', 2, 400, 80]];
  for (let y = 90; y <= 200; y += 10) steps.push(['pointermove', 1, 300, y], ['pointermove', 2, 400, y]);
  steps.push(['pointerup', 1, 300, 200]);
  await touch(view, steps);
  const during = (await page.evaluate(() => window.__pad)).filter((m) => m.type === 'scroll');
  // fingers down: the wheel up (positive), a notch (120) for every 30 pixels, in steps smaller than a notch
  expect(during.reduce((sum, m) => sum + m.delta, 0)).toBeGreaterThan(300);
  expect(Math.max(...during.map((m) => m.delta))).toBeLessThan(120);
  await touch(view, [['pointerup', 2, 400, 200]]);
  await expect.poll(async () => (await page.evaluate(() => window.__pad)).filter((m) => m.type === 'scroll').length)
    .toBeGreaterThan(during.length);
  expect((await page.evaluate(() => window.__pad)).some((m) => m.type === 'hscroll' || m.type === 'click' || m.type === 'rightClick')).toBe(false);
});

// what the phone's keyboard leaves in the hidden field, as an input event
async function keyboard(view, value) {
  await view.locator('textarea.cam-type').evaluate((f, value) => {
    f.value = value;
    f.dispatchEvent(new Event('input', { bubbles: true }));
  }, value);
}

const holdTyping = (page) => page.evaluate(() => { window.__answered = 0; window.__gate = new Promise((open) => { window.__open = open; }); });
// answers the request on its way and waits until the panel has seen the answer
async function answerTyping(page, fails) {
  await page.evaluate((fails) => window.__open(fails), fails);
  await expect.poll(() => page.evaluate(() => window.__answered)).toBeGreaterThan(0);
  await page.evaluate(() => new Promise((done) => setTimeout(done, 50)));
}

test('a keyboard swapping one emoji for another sends one backspace and the new emoji', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Keyboard' }).click();
  await keyboard(view, '  hi \u{1F600}');
  await keyboard(view, '  hi \u{1F601}');
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=hi \u{1F600}', 'key=backspace', 'text=\u{1F601}']);
});

test('text still waiting for the computer is dropped when the view closes', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Keyboard' }).click();
  await holdTyping(page);
  await keyboard(view, '  a');
  await keyboard(view, '  ab');
  await keyboard(view, '  abc');
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=a']);
  await page.keyboard.press('Escape');
  await expect(page.locator('.cam-big')).toHaveCount(0);
  await answerTyping(page, false);
  expect(await page.evaluate(() => window.__typed)).toEqual(['text=a']);
});

test('after text that failed, the corrections that counted on it are dropped', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Keyboard' }).click();
  await holdTyping(page);
  await keyboard(view, '  a');
  await keyboard(view, '  ab');
  await keyboard(view, '  x');
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=a']);
  await answerTyping(page, true);
  await expect(view.locator('textarea.cam-type')).toHaveValue('  ');
  await page.evaluate(() => { window.__gate = null; });
  await keyboard(view, '  new');
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=a', 'text=new']);
});

test('after a tap or a key that moves the cursor, what was typed before is not corrected any more', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Keyboard' }).click();
  const field = view.locator('textarea.cam-type');
  await keyboard(view, '  one');
  await touch(view, [['pointerdown', 1, 390, 100], ['pointerup', 1, 390, 100]]);
  await expect(field).toHaveValue('  ');
  await keyboard(view, '  two');
  await view.locator('.cam-keys').getByRole('button', { name: '←' }).click();
  await expect(field).toHaveValue('  ');
  await keyboard(view, '  three');
  await view.locator('.cam-keys').getByRole('button', { name: 'Ctrl' }).click();
  await keyboard(view, '  threea');
  await expect(field).toHaveValue('  ');
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=one', 'text=two', 'key=left', 'text=three', 'key=a&mods=ctrl']);
});

test('long typed input is split into ordered chunks that fit the agent and query limits', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Keyboard' }).click();
  const longText = 'a'.repeat(1200);
  await keyboard(view, '  ' + longText);
  await expect.poll(() => page.evaluate(() => (window.__typed || []).length)).toBe(3);
  const sent = await page.evaluate(() => window.__typed);
  expect(sent.every((q) => q.startsWith('text=') && q.length - 5 <= 500)).toBe(true);
  expect(sent.map((q) => q.slice(5)).join('')).toBe(longText);

  await page.evaluate(() => { window.__typed.length = 0; });
  const emojis = '\u{1F600}'.repeat(250);
  await keyboard(view, '  ' + emojis);
  await expect.poll(() => page.evaluate(() => (window.__typed || []).length)).toBeGreaterThan(1);
  const emojiSent = await page.evaluate(() => window.__typed);
  expect(emojiSent.every((q) => encodeURIComponent(q.slice(5)).length <= 2000)).toBe(true);
  expect(emojiSent.map((q) => q.slice(5)).join('')).toBe(emojis);

  // trailing control characters discarded by Dictation.Raw() do not emit an empty chunk that would drop follow-up typing
  await page.evaluate(() => { window.__typed.length = 0; });
  await keyboard(view, '  ' + 'a'.repeat(500) + '\t');
  await keyboard(view, '  b');
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=' + 'a'.repeat(500), 'text=b']);
});

test('pasting resets the keyboard baseline immediately without wiping text typed while the paste runs', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Keyboard' }).click();
  const field = view.locator('textarea.cam-type');
  await keyboard(view, '  hello');
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=hello']);

  // hold bridge.clipboardText as a deferred promise so we can type while the clipboard read is still pending
  await page.evaluate(() => {
    window.Android.clipboardText = () => new Promise((resolve) => { window.__resolveClipboard = resolve; });
  });
  await view.getByRole('button', { name: 'Clipboard' }).click();
  await view.getByRole('button', { name: 'Paste on the computer' }).click();
  // baseline is cleared right away, before the clipboard read finishes
  await expect(field).toHaveValue('  ');
  await expect.poll(() => page.evaluate(() => typeof window.__resolveClipboard)).toBe('function');

  // typing while the clipboard read is pending stays in the field and is sent once the paste completes
  await keyboard(view, '  after');
  await page.evaluate(() => window.__resolveClipboard('from the phone'));
  await expect.poll(() => page.evaluate(() => window.__pasted)).toEqual([{ path: '/api/dictate/clipboard?widget=cams%2Fcam', text: 'from the phone' }]);
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=hello', 'text=after']);
  await expect(field).toHaveValue('  after');
});

test('explicit key buttons still run after a queued text edit fails', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Keyboard' }).click();
  await holdTyping(page);
  await keyboard(view, '  a');
  await keyboard(view, '  ab');
  await view.locator('.cam-keys').getByRole('button', { name: 'Esc' }).click();
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=a']);
  await answerTyping(page, true);
  // the dependent diff edit ('b') was dropped, but the explicit Esc button still ran
  await expect.poll(() => page.evaluate(() => window.__typed)).toEqual(['text=a', 'key=esc']);
});

test('without the app, a click waits for the move before it while the socket is still down', async ({ page }) => {
  await page.goto('/panel/');
  const seen = await page.evaluate(async () => {
    const seen = [];
    const f = window.fetch;
    window.fetch = async (input, init) => {
      if (String(input).endsWith('/api/trackpad')) {
        const { type } = JSON.parse(init.body);
        seen.push('start ' + type);
        // a slow first POST: the click must not overtake it
        await new Promise((done) => setTimeout(done, type === 'moveto' ? 300 : 0));
        seen.push('end ' + type);
        return new Response('{}');
      }
      return f(input, init);
    };
    const { trackpadLink } = await import('/panel/widgets/trackpad-link.js');
    const link = trackpadLink();
    link.send({ type: 'moveto', dx: 0.5, dy: 0.5, delta: 0 });
    link.send({ type: 'click' });
    await new Promise((done) => setTimeout(done, 800));
    link.close();
    return seen;
  });
  expect(seen).toEqual(['start moveto', 'end moveto', 'start click', 'end click']);
});

test('without the app, what still waits when the view closes is not clicked, but a held button is let go', async ({ page }) => {
  await page.goto('/panel/');
  const sent = await page.evaluate(async () => {
    const run = async (before, after) => {
      const sent = [];
      const f = window.fetch;
      window.fetch = async (input, init) => {
        if (!String(input).endsWith('/api/trackpad')) return f(input, init);
        sent.push(JSON.parse(init.body).type);
        await new Promise((done) => setTimeout(done, 150));
        return new Response('{}');
      };
      const { trackpadLink } = await import('/panel/widgets/trackpad-link.js');
      const link = trackpadLink();
      for (const type of before) { link.send({ type }); await new Promise((done) => setTimeout(done, 400)); }
      for (const type of after) link.send({ type });
      link.close();
      link.send({ type: 'click' });
      await new Promise((done) => setTimeout(done, 800));
      window.fetch = f;
      return sent;
    };
    return [await run([], ['moveto', 'click']), await run([], ['moveto', 'mousedown', 'mouseup']), await run(['mousedown'], ['moveto', 'click', 'mouseup'])];
  });
  // the first one was already on its way
  expect(sent).toEqual([['moveto'], ['moveto'], ['mousedown', 'moveto', 'mouseup']]);
});

test('two fingers taken away by the phone do not right-click', async ({ page }) => {
  const view = await control(page);
  const clicks = async () => (await page.evaluate(() => window.__pad)).filter((m) => m.type === 'rightClick').length;
  await touch(view, [['pointerdown', 1, 300, 150], ['pointerdown', 2, 400, 150], ['pointercancel', 1, 300, 150], ['pointerup', 2, 400, 150]]);
  expect(await clicks()).toBe(0);
  await touch(view, [['pointerdown', 1, 300, 150], ['pointerdown', 2, 400, 150], ['pointerup', 1, 300, 150], ['pointerup', 2, 400, 150]]);
  expect(await clicks()).toBe(1);
});

test('a finger down while the display changes neither clicks nor drags on the new one', async ({ page }) => {
  const view = await control(page);
  const button = view.getByRole('button', { name: /^Display 1 of/ });
  await expect(button).toBeVisible();
  await touch(view, [['pointerdown', 1, 300, 150], ['pointermove', 1, 340, 150]]);
  await button.evaluate((b) => b.click());
  await page.evaluate(() => { window.__before = window.__pad.length; });
  expect((await page.evaluate(() => window.__pad)).at(-1).type).toBe('mouseup');
  await touch(view, [['pointermove', 1, 380, 150], ['pointerup', 1, 380, 150]]);
  expect(await page.evaluate(() => window.__pad.slice(window.__before))).toEqual([]);
});

// a press on the joystick's parts, or the stick leaned to the right
const padEvent = (locator, type, dx = 0) => locator.evaluate((el, [type, dx]) => {
  const r = el.getBoundingClientRect();
  el.dispatchEvent(new PointerEvent(type, { pointerId: 9, pointerType: 'touch', bubbles: true, clientX: r.left + r.width / 2 + dx, clientY: r.top + r.height / 2 }));
}, [type, dx]);
const sent = (page) => page.evaluate(() => window.__pad.map((m) => m.type));
const frames = (page, n) => page.evaluate(async (n) => { for (let i = 0; i < n; i++) await new Promise((done) => requestAnimationFrame(done)); }, n);

test('the joystick, its held button and a scroll all end when the display changes', async ({ page }) => {
  const view = await control(page);
  const button = view.getByRole('button', { name: /^Display 1 of/ });
  await expect(button).toBeVisible();
  await view.getByRole('button', { name: 'Joystick' }).click();
  await padEvent(view.locator('.cam-pad-btn').first(), 'pointerdown');
  await padEvent(view.locator('.cam-stick'), 'pointerdown', 50);
  await expect.poll(async () => (await sent(page)).filter((t) => t === 'moveto').length).toBeGreaterThan(2);
  await touch(view, [['pointerdown', 1, 300, 80], ['pointerdown', 2, 400, 80], ['pointermove', 1, 300, 120], ['pointermove', 2, 400, 120]]);
  await button.evaluate((b) => b.click());
  expect((await sent(page)).filter((t) => t === 'mouseup')).toHaveLength(1);
  await page.evaluate(() => { window.__pad.length = 0; });
  await touch(view, [['pointermove', 1, 300, 170], ['pointermove', 2, 400, 170], ['pointerup', 1, 300, 170], ['pointerup', 2, 400, 170]]);
  await padEvent(view.locator('.cam-stick'), 'pointermove', 50);
  await padEvent(view.locator('.cam-pad-btn').first(), 'pointerup');
  await frames(page, 10);
  expect(await sent(page)).toEqual([]);
});

test('two fingers moving sideways in parallel scroll horizontally instead of zooming', async ({ page }) => {
  const view = await control(page);
  const steps = [['pointerdown', 1, 300, 150], ['pointerdown', 2, 400, 150]];
  for (let dx = 10; dx <= 80; dx += 10) steps.push(['pointermove', 1, 300 + dx, 150], ['pointermove', 2, 400 + dx, 150]);
  steps.push(['pointerup', 1, 380, 150], ['pointerup', 2, 480, 150]);
  await touch(view, steps);
  const scale = await view.locator('img.cam-img').first().evaluate((i) => new DOMMatrix(getComputedStyle(i).transform).a);
  expect(scale).toBe(1);
  expect((await sent(page)).filter((t) => t === 'hscroll').length).toBeGreaterThan(0);

  // if a third finger replaces one of the original pair before moving, parallel motion still scrolls instead of zooming
  await page.evaluate(() => { window.__pad.length = 0; });
  const swapSteps = [
    ['pointerdown', 1, 300, 150],
    ['pointerdown', 2, 400, 150],
    ['pointerdown', 3, 500, 150],
    ['pointerup', 2, 400, 150],
  ];
  for (let dy = 10; dy <= 80; dy += 10) swapSteps.push(['pointermove', 1, 300, 150 + dy], ['pointermove', 3, 500, 150 + dy]);
  swapSteps.push(['pointerup', 1, 300, 230], ['pointerup', 3, 500, 230]);
  await touch(view, swapSteps);
  const scaleAfterSwap = await view.locator('img.cam-img').first().evaluate((i) => new DOMMatrix(getComputedStyle(i).transform).a);
  expect(scaleAfterSwap).toBe(1);
  expect((await sent(page)).filter((t) => t === 'scroll').length).toBeGreaterThan(0);
});

test('a second finger on a joystick button neither re-presses nor releases the first finger\'s hold', async ({ page }) => {
  const view = await control(page);
  await view.getByRole('button', { name: 'Joystick' }).click();
  const leftBtn = view.locator('.cam-pad-btn').first();
  const sendPad = (type, pointerId) => leftBtn.evaluate((el, [type, pointerId]) => {
    const r = el.getBoundingClientRect();
    el.dispatchEvent(new PointerEvent(type, { pointerId, pointerType: 'touch', bubbles: true, clientX: r.left + r.width / 2, clientY: r.top + r.height / 2 }));
  }, [type, pointerId]);

  await sendPad('pointerdown', 1);
  await sendPad('pointerdown', 2);
  await sendPad('pointerup', 2);
  await sendPad('pointercancel', 2);
  expect(await sent(page)).toEqual(['mousedown']);
  await expect(leftBtn).toHaveClass(/on/);

  await sendPad('pointerup', 1);
  expect(await sent(page)).toEqual(['mousedown', 'mouseup']);
  await expect(leftBtn).not.toHaveClass(/on/);
});

test('a scroll the phone takes away does not keep turning', async ({ page }) => {
  const view = await control(page);
  await steadyClock(page);
  const steps = [['pointerdown', 1, 300, 80], ['pointerdown', 2, 400, 80]];
  for (let y = 90; y <= 200; y += 10) steps.push(['pointermove', 1, 300, y], ['pointermove', 2, 400, y]);
  steps.push(['pointercancel', 1, 300, 200], ['pointercancel', 2, 400, 200]);
  await touch(view, steps);
  await frames(page, 2);
  const before = (await sent(page)).length;
  await frames(page, 15);
  expect(await sent(page)).toHaveLength(before);
});

test('closing the view drops what the app still has waiting for the computer', async ({ page }) => {
  await control(page);
  await page.keyboard.press('Escape');
  await expect(page.locator('.cam-big')).toHaveCount(0);
  expect(await page.evaluate(() => window.__dropped)).toBe(1);
});

test('the video of the display shown before does not make the new one tappable', async ({ page }) => {
  const view = await control(page, { native: true });
  const event = (run, state) => page.evaluate(([run, state]) => window.onScreenVideo(JSON.stringify({ run, state, width: 1920, height: 1080 })), [run, state]);
  const tap = () => touch(view, [['pointerdown', 1, 390, 150], ['pointerup', 1, 390, 150]]);
  const button = view.getByRole('button', { name: /^Display 1 of/ });
  await expect(button).toBeVisible();
  await event(1, 'live');
  await expect(view).toHaveClass(/cam-video-on/);
  await button.click();
  expect(await page.evaluate(() => window.__run)).toBe(2);
  await event(1, 'live');
  await view.getByRole('button', { name: 'Joystick' }).click();
  await padEvent(view.locator('.cam-stick'), 'pointerdown', 50);
  await padEvent(view.locator('.cam-pad-btn').first(), 'pointerdown');
  await tap();
  await event(1, 'end');
  await tap();
  expect(await sent(page)).toEqual([]);
  await event(2, 'live');
  await tap();
  expect(await page.evaluate(() => window.__pad.map((m) => [m.type, m.delta]))).toEqual([['moveto', 2], ['click', 0]]);
});

test('the iOS app never asks for the video, which its bridge could not hand over', async ({ page }) => {
  await page.addInitScript(() => {
    window.__phoneboxIOS = true;
    window.__sources = 0;
    const Real = window.MediaSource;
    window.MediaSource = class extends Real { constructor() { super(); window.__sources++; } };
  });
  const view = await control(page);
  await page.waitForTimeout(500);
  expect(await page.evaluate(() => window.__sources)).toBe(0);
  await touch(view, [['pointerdown', 1, 390, 150], ['pointerup', 1, 390, 150]]);
  expect((await page.evaluate(() => window.__pad)).at(-1).type).toBe('click');
});

test('browser screen video pauses reading when its queue hits the byte cap and resumes on updateend', async ({ page }) => {
  await page.goto('/panel/');
  const result = await page.evaluate(async () => {
    const realMS = window.MediaSource;
    const realFetch = window.fetch;
    const realCreateURL = URL.createObjectURL;
    const realRevokeURL = URL.revokeObjectURL;
    let sb = null;
    const appended = [];
    class FakeSourceBuffer extends EventTarget {
      constructor() { super(); this.updating = false; }
      appendBuffer(buf) {
        this.updating = true;
        appended.push(buf.length);
      }
      finishOne() {
        this.updating = false;
        this.dispatchEvent(new Event('updateend'));
      }
    }
    let sourceOpenDone = null;
    class FakeMediaSource extends EventTarget {
      static isTypeSupported() { return true; }
      constructor() {
        super();
        this._openHandlers = [];
        setTimeout(() => {
          const ev = new Event('sourceopen');
          sourceOpenDone = Promise.all(this._openHandlers.map((fn) => fn(ev)));
        }, 0);
      }
      addEventListener(type, fn, opts) {
        if (type === 'sourceopen') this._openHandlers.push(fn);
        else super.addEventListener(type, fn, opts);
      }
      addSourceBuffer() { sb = new FakeSourceBuffer(); return sb; }
    }
    window.MediaSource = FakeMediaSource;
    URL.createObjectURL = () => 'blob:fake-screen-video';
    URL.revokeObjectURL = () => {};

    // init chunk with an avcC box header (avc1.42e01e) and trailing byte for codecOf()'s i + 8 < length check
    const init = new Uint8Array([0, 0, 0, 13, 0x61, 0x76, 0x63, 0x43, 1, 0x42, 0xe0, 0x1e, 0]);
    let pulls = 0;
    const stream = new ReadableStream({
      pull(controller) {
        pulls++;
        if (pulls === 1) controller.enqueue(init);
        else if (pulls <= 50) controller.enqueue(new Uint8Array(64));
        else controller.close();
      },
    }, new CountQueuingStrategy({ highWaterMark: 0 }));
    window.fetch = async () => ({ ok: true, status: 200, body: stream });

    try {
      const { screenVideo } = await import('/panel/widgets/screen-video.js');
      const video = document.createElement('video');
      video.play = () => Promise.resolve();
      let ended = false;
      const ctl = screenVideo('/api/screen-video', {}, video, {
        onLive() {},
        onEnd() { ended = true; },
        maxQueueBytes: 128,
      });
      await new Promise((r) => setTimeout(r, 60));
      const pullsWhileBlocked = pulls;
      const appendedWhileBlocked = appended.length;

      // draining buffered updates brings queuedBytes below maxQueueBytes and resumes reading
      sb.finishOne();
      sb.finishOne();
      await new Promise((r) => setTimeout(r, 60));
      const pullsAfterDrain = pulls;

      // stopping while paused releases the wait and settles the sourceopen read loop
      let loopSettled = false;
      ctl.stop();
      await Promise.race([
        sourceOpenDone.then(() => { loopSettled = true; }),
        new Promise((r) => setTimeout(r, 200)),
      ]);
      return { pullsWhileBlocked, appendedWhileBlocked, pullsAfterDrain, ended, loopSettled };
    } finally {
      window.MediaSource = realMS;
      window.fetch = realFetch;
      URL.createObjectURL = realCreateURL;
      URL.revokeObjectURL = realRevokeURL;
    }
  });
  expect(result.appendedWhileBlocked).toBe(1);
  // 1 init chunk appended + 2 queued chunks (128 bytes) before reader.read() pauses
  expect(result.pullsWhileBlocked).toBe(3);
  expect(result.pullsAfterDrain).toBeGreaterThan(result.pullsWhileBlocked);
  expect(result.pullsAfterDrain).toBeLessThan(50);
  expect(result.ended).toBe(true);
  expect(result.loopSettled).toBe(true);
});
