// Records scenes of a real page as frames (CDP screencast), draws the cursor, outline and titles, and builds the video.
import { mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { speak } from './audio.mjs';
import { deliver, EDGE, FADE, ffmpeg, GAP, lengthOf } from './deliver.mjs';

// Never on screen: the Admin group and console, and the names of real people
const BANNED = /\bAdmins?\b|\bRobin\b|\bRob\b|\bOwen\b|People & access/i;
const sleep = (s) => new Promise((f) => setTimeout(f, Math.max(0, s * 1000)));

// Runs in the page. Draws the whole overlay from `state`, above everything (the top layer, so also above dialogs)
function overlay(state) {
  let o = document.getElementById('tut');
  if (!o) {
    o = document.createElement('div');
    o.id = 'tut';
    o.popover = 'manual';
    o.setAttribute('aria-hidden', 'true');
    o.style.cssText = 'position:fixed;inset:0;width:100vw;height:100vh;max-width:none;max-height:none;margin:0;padding:0;border:0;background:none;overflow:hidden;pointer-events:none;';
    o.innerHTML = `
      <div data-box style="position:absolute;border:3px solid #e0218a;border-radius:12px;box-shadow:0 0 0 4px rgba(224,33,138,.22);opacity:0;transition:opacity .35s"></div>
      <div data-cap style="position:absolute;left:50%;transform:translateX(-50%);box-sizing:border-box;width:max-content;max-width:1100px;padding:10px 22px 11px;border-radius:14px;background:rgba(17,12,28,.95);border:1px solid rgba(255,255,255,.22);box-shadow:0 8px 30px rgba(0,0,0,.35);color:#fff;text-align:center;font-family:'Segoe UI',system-ui,sans-serif">
        <div style="font-size:19px;font-weight:700;line-height:1.35;color:#fff"><span data-num style="display:inline-block;min-width:24px;margin-right:10px;padding:0 4px;border-radius:12px;background:#e0218a;font-size:15px"></span><span data-title></span></div>
      </div>
      <div data-ring style="position:absolute;width:44px;height:44px;margin:-22px 0 0 -22px;border-radius:50%;border:3px solid #e0218a;opacity:0"></div>
      <svg data-mouse width="26" height="30" viewBox="0 0 26 30" style="position:absolute;left:0;top:0;filter:drop-shadow(0 2px 3px rgba(0,0,0,.45))"><path d="M3 2 L3 24 L9 18.5 L13 28 L17.5 26 L13.5 17 L22 17 Z" fill="#fff" stroke="#111" stroke-width="1.8" stroke-linejoin="round"/></svg>`;
    document.documentElement.appendChild(o);
  }
  o.hidePopover?.();
  o.showPopover();
  const q = (n) => o.querySelector(`[data-${n}]`);
  const [x, y] = state.mouse;
  q('mouse').style.transform = `translate(${x - 3}px, ${y - 2}px)`;
  const box = q('box');
  if (state.box) {
    Object.assign(box.style, { left: `${state.box.x - 6}px`, top: `${state.box.y - 6}px`, width: `${state.box.width + 6}px`, height: `${state.box.height + 6}px` });
    requestAnimationFrame(() => { box.style.opacity = 1; });
  } else box.style.opacity = 0;
  const cap = q('cap');
  cap.style.display = state.cap ? 'block' : 'none';
  if (state.cap) {
    q('num').textContent = state.cap.num;
    q('title').textContent = state.cap.title;
    Object.assign(cap.style, state.cap.top ? { top: '38px', bottom: 'auto' } : { top: 'auto', bottom: '14px' });
  }
}

export class Studio {
  constructor(dir, { walk }) {
    this.dir = dir;
    this.walk = walk;
    this.segments = [];
    this.problems = [];
    mkdirSync(dir, { recursive: true });
  }

  // Which tab the next scene is filmed in. signedOut: a sign-in page, where "who am I?" is rightly refused
  async use(page, signedOut = false) {
    this.page = page;
    if (!page.studio) {
      const studio = page.studio = { pending: new Set() };
      // Not the 10-second health check: it never stops, so it says nothing about the page being ready
      const isApi = (r) => { const path = new URL(r.url()).pathname; return path.startsWith('/api') && path !== '/api/health' && r.resourceType() !== 'eventsource'; };
      page.on('request', (r) => {
        // A new document: what the old one was still asking for no longer matters
        if (r.isNavigationRequest() && r.frame() === page.mainFrame()) studio.pending.clear();
        if (isApi(r)) studio.pending.add(r);
      });
      for (const done of ['requestfinished', 'requestfailed']) page.on(done, (r) => studio.pending.delete(r));
      page.on('console', (m) => { if (m.type() === 'error' && !(signedOut && m.text().startsWith('Failed to load resource'))) this.problems.push(`${page.url()}: ${m.text()}`); });
      page.on('pageerror', (e) => this.problems.push(`${page.url()}: ${e.message}`));
      studio.cdp = await page.context().newCDPSession(page);
      studio.cdp.on('Page.screencastFrame', (f) => {
        studio.cdp.send('Page.screencastFrameAck', { sessionId: f.sessionId }).catch(() => {});
        this.latest = Buffer.from(f.data, 'base64');
        if (this.rec && !this.rec.pausedAt) this.keep();
      });
    }
    this.pending = page.studio.pending;
    this.cdp = page.studio.cdp;
    this.mouse = [760, 420];
    this.cap = this.box = null;
  }

  keep() {
    const file = `f${String(++this.rec.count).padStart(6, '0')}.jpg`;
    writeFileSync(`${this.rec.dir}/${file}`, this.latest);
    this.rec.frames.push({ file, at: this.now() });
  }
  // Seconds of video so far in this scene: time spent paused (loading) doesn't count
  now() { return ((this.rec.pausedAt ?? Date.now()) - this.rec.start - this.rec.paused) / 1000; }

  async draw() {
    await this.page.evaluate(overlay, { mouse: this.mouse, box: this.box, cap: this.cap });
    // Settings is never shown in these videos, and ORBIT's customer page has a button for it
    await this.page.evaluate(() => { for (const b of document.querySelectorAll('.page button')) if (b.textContent.trim() === 'Settings') b.style.visibility = 'hidden'; });
  }

  // The page has its data and has stopped drawing placeholders
  async ready() {
    await this.page.waitForLoadState('load');
    await sleep(0.3);
    const busy = this.page.locator('.skeleton:visible, .page-skeleton:visible, [aria-busy="true"]:visible').or(this.page.getByText(/^Loading/));
    // Counted before the check: a request can start while the placeholders are being counted
    for (let i = 0, loading = 1; i < 300; i++) {
      loading = await busy.count();
      if (!loading && !this.pending.size) break;
      await sleep(0.2);
    }
    if (this.pending.size) throw new Error(`Still loading after a minute: ${[...this.pending].map((r) => r.url()).join(', ')}`);
    await this.page.evaluate(() => document.fonts.ready);
    await sleep(0.4);
  }

  // Stops everything if something that must never be shown is on the page
  async check() {
    const found = await this.page.evaluate((source) => {
      const tut = document.getElementById('tut');
      tut?.hidePopover();
      const words = document.body.innerText;
      tut?.showPopover();
      const match = words.match(new RegExp(source, 'i'));
      return match && words.slice(Math.max(0, match.index - 40), match.index + 40);
    }, BANNED.source);
    if (found) throw new Error(`Something that must not be shown is on ${this.page.url()}: "${found}"`);
  }

  // Makes every line's audio first: the lines' lengths are the scene's length. Returns about how long the video will be
  static async voice(scenes) {
    let total = 0;
    for (const scene of scenes) {
      for (const beat of scene.beats) {
        beat.audio = await speak(beat.say);
        if (beat.audio.seconds > 6.5) throw new Error(`Line too long (${beat.audio.seconds.toFixed(1)}s), split it: ${beat.say}`);
        total += beat.audio.seconds + GAP;
      }
      total += 2 * EDGE - GAP - FADE;
    }
    return total;
  }

  async start(scene) {
    this.box = null;
    this.cap = scene.card ? null : { num: scene.num, title: scene.title, top: false };
    await this.ready();
    await this.draw();
    await this.check();
  }

  // Without recording: does every step of the scene, and keeps a picture after each one, to look at
  async rehearse(scene) {
    await this.start(scene);
    for (const [i, beat] of scene.beats.entries()) {
      const from = Date.now();
      await beat.do?.();
      const took = (Date.now() - from) / 1000;
      await this.check();
      if (took > beat.audio.seconds + 2) console.log(`    line ${i + 1}: the actions take ${took.toFixed(1)}s, the voice ${beat.audio.seconds.toFixed(1)}s`);
      await this.page.screenshot({ path: `${this.dir}/${scene.id}-${String(i + 1).padStart(2, '0')}.png` });
    }
  }

  // A scene. Anything run through load() is cut out of the video
  async record(scene) {
    const dir = `${this.dir}/${scene.id}`;
    mkdirSync(dir, { recursive: true });
    await this.start(scene);
    this.latest = null;
    await this.cdp.send('Page.startScreencast', { format: 'jpeg', quality: 95, maxWidth: 1920, maxHeight: 1080 });
    // A still page sends one frame and then nothing until it changes
    for (let i = 0; !this.latest && i < 50; i++) await sleep(0.1);
    this.rec = { dir, frames: [], count: 0, start: Date.now(), paused: 0, pausedAt: null };
    this.keep();
    const at = [];
    let next = EDGE;
    for (const beat of scene.beats) {
      await sleep(next - this.now());
      at.push(this.now());
      await beat.do?.();
      await this.check();
      next = Math.max(this.now() + 0.1, at.at(-1) + beat.audio.seconds + GAP);
    }
    await sleep(next - GAP + EDGE - this.now());
    const length = this.now();
    await this.cdp.send('Page.stopScreencast');
    const { frames } = this.rec;
    this.rec = null;
    const list = frames.map((f, i) => `file '${f.file}'\nduration ${Math.max(0.001, (frames[i + 1]?.at ?? length) - f.at).toFixed(3)}`);
    writeFileSync(`${dir}/frames.txt`, `${list.join('\n')}\nfile '${frames.at(-1).file}'\n`);
    console.log(`  ${scene.id} "${scene.title}": ${length.toFixed(1)}s`);
    this.encode(['-f', 'concat', '-safe', '0', '-i', `${dir}/frames.txt`], length, scene, at);
  }

  // A still card with one spoken line
  async card(scene) {
    await this.page.goto('about:blank');
    await this.page.setContent(scene.card);
    const picture = `${this.dir}/${scene.id}.png`;
    await this.page.screenshot({ path: picture });
    const length = Math.max(3, scene.beats[0].audio.seconds + 2 * EDGE + 0.3);
    console.log(`  ${scene.id} "${scene.title}": ${length.toFixed(1)}s`);
    this.encode(['-loop', '1', '-i', picture], length, scene, [EDGE + 0.2]);
  }

  // at: when each of the scene's lines starts
  encode(input, seconds, { id, chapter, title }, at) {
    const file = `${this.dir}/seg${this.segments.length}.mp4`;
    ffmpeg([...input, '-vf', 'fps=30,scale=1920:1080:out_color_matrix=bt709:out_range=tv,format=yuv420p', '-t', seconds.toFixed(3), '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '12', file]);
    this.segments.push({ file, id, chapter, title, at, length: lengthOf(file) });
  }

  // Cuts the loading out: nothing inside is recorded, and the video resumes on the finished page
  async load(run) {
    if (this.rec) this.rec.pausedAt = Date.now();
    await run();
    await this.ready();
    await this.draw();
    if (!this.rec) return;
    await sleep(0.2);
    this.rec.paused += Date.now() - this.rec.pausedAt;
    this.rec.pausedAt = null;
    this.keep();
  }

  // Where an element is, having brought it into view. The caption moves to the top when it would cover it
  async place(target) {
    const el = target.first();
    await el.waitFor();
    if (await el.evaluate((e) => { const r = e.getBoundingClientRect(); return r.top < 40 || r.bottom > innerHeight - 110; })) {
      // The outline is drawn at a fixed place, so it goes before anything scrolls
      await this.clear();
      await sleep(0.4);
      await el.evaluate((e) => e.scrollIntoView({ behavior: 'smooth', block: 'center' }));
      await sleep(0.8);
    }
    const r = await el.boundingBox();
    const top = r.y + r.height > 810 - 108 && r.y > 130;
    if (this.cap && this.cap.top !== top) { this.cap = { ...this.cap, top }; await this.draw(); }
    return r;
  }

  async moveTo(x, y) {
    const [fx, fy] = this.mouse;
    const ms = Math.min(900, 500 + Math.hypot(x - fx, y - fy) / 2);
    this.mouse = [x, y];
    await this.draw();
    await this.page.evaluate(([from, to, ms]) => {
      document.querySelector('#tut [data-mouse]').animate(
        [{ transform: `translate(${from[0] - 3}px, ${from[1] - 2}px)` }, { transform: `translate(${to[0] - 3}px, ${to[1] - 2}px)` }],
        { duration: ms, easing: 'cubic-bezier(.45,.05,.25,1)' });
    }, [[fx, fy], [x, y], ms]);
    await sleep(ms / 1000);
    await this.page.mouse.move(x, y);
  }

  // Point at something with the outline round it, and give the viewer a moment
  async point(target, hold = 0.3) {
    this.box = null;
    const r = await this.place(target);
    await this.moveTo(r.x + Math.min(r.width - 8, Math.max(8, r.width * 0.7)), r.y + r.height * 0.65);
    this.box = r;
    await this.draw();
    await sleep(hold);
  }

  // until: what shows the click's page has arrived. Whatever loads after a click is cut out
  async click(target, until) {
    this.box = null;
    const r = await this.place(target);
    // A link that wraps: its first line, as the middle of the whole box can be empty space
    const line = await target.first().evaluate((e) => { const { x, y, width, height } = e.getClientRects()[0]; return { x, y, width, height }; });
    const x = line.x + Math.min(line.width / 2, 120);
    const y = line.y + line.height / 2;
    await this.moveTo(x, y);
    await this.page.evaluate(([x, y]) => {
      const ring = document.querySelector('#tut [data-ring]');
      Object.assign(ring.style, { left: `${x}px`, top: `${y}px` });
      ring.animate([{ opacity: 0.95, transform: 'scale(.3)' }, { opacity: 0, transform: 'scale(1.15)' }], { duration: 450, easing: 'ease-out' });
    }, [x, y]);
    await sleep(0.45);
    // load() draws again afterwards, back on top of anything the click opened
    await this.load(async () => {
      await this.page.mouse.click(x, y);
      await until?.waitFor();
    });
  }

  async type(text) { await this.page.keyboard.type(text, { delay: 60 }); await sleep(0.2); }
  async press(key) { await this.clear(); await this.load(async () => { await this.page.keyboard.press(key); }); }
  async clear() { this.box = null; await this.draw(); }
  wait(seconds) { return sleep(seconds); }
  // A smooth scroll with the mouse over the middle of the page, so a long one is read rather than jumped to
  async scroll(pixels) {
    await this.clear();
    await this.page.mouse.move(900, 450);
    for (let i = 0; i < 12; i++) { await this.page.mouse.wheel(0, pixels / 12); await sleep(0.05); }
    await this.page.mouse.move(...this.mouse);
    await sleep(0.4);
  }

  // Joins the segments with short cross-fades, then adds the sound and everything that goes with it
  build(out, name, scenes, rules) {
    let start = 0;
    for (const s of this.segments) { s.start = start; start += s.length - FADE; }
    const total = start + FADE;
    const picture = `${this.dir}/picture.mp4`;
    let last = '[0]';
    const chain = this.segments.slice(1).map((s, i) => { const link = `${last}[${i + 1}]xfade=transition=fade:duration=${FADE}:offset=${s.start.toFixed(3)}[x${i}]`; last = `[x${i}]`; return link; });
    ffmpeg([...this.segments.flatMap((s) => ['-i', s.file]), ...(chain.length ? ['-filter_complex', chain.join(';'), '-map', last] : []), '-an',
      '-c:v', 'libx264', '-preset', 'medium', '-crf', '18', '-r', '30', '-pix_fmt', 'yuv420p', '-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709', picture]);
    const timeline = { total, scenes: this.segments.map(({ id, chapter, title, start: s, length, at }) => ({ id, chapter, title, start: s, length, at: at.map((a) => s + a) })) };
    deliver(out, name, picture, timeline, scenes, rules, this.problems);
    rmSync(this.dir, { recursive: true, force: true });
  }
}
