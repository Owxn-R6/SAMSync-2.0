// Records the Sync and ORBIT quick start videos (see README.md):
//   node tests/tutorials/record.mjs                       both videos
//   node tests/tutorials/record.mjs sync hot cases        only those scenes of one video
//   node tests/tutorials/record.mjs sync --walk           rehearse: every step, a picture after each, nothing recorded
//   node tests/tutorials/record.mjs --audio               only the sound again, over the videos already made
import { mkdirSync, mkdtempSync, rmSync } from 'node:fs';
import { homedir, tmpdir } from 'node:os';
import { join } from 'node:path';
import { remakeSound } from './deliver.mjs';
import { chromium, dropStack, orbit, startStack, sync } from './stack.mjs';
import { Studio } from './studio.mjs';
import orbitScenes from './orbit.mjs';
import syncScenes from './sync.mjs';

const flags = process.argv.slice(2).filter((a) => a.startsWith('--'));
const [app, ...only] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const walk = flags.includes('--walk');
const out = join(homedir(), 'Videos', 'Sync tutorials');
const walkDir = join(tmpdir(), 'tutorial-walk');
const videos = [
  { name: 'sync-quick-start', url: sync, script: syncScenes, min: 270, max: 420 },
  { name: 'orbit-quick-start', url: orbit, script: orbitScenes, min: 240, max: 300 },
].filter((v) => !app || v.name.startsWith(app));
// The number on screen is the chapter's, so it matches the chapter list
const scenesOf = (video, context) => {
  const all = video.script({ url: video.url, ...context });
  const chapters = [...new Set(all.map((s) => s.chapter))];
  return all.map((s) => ({ ...s, num: chapters.indexOf(s.chapter) + 1 })).filter((s) => !only.length || only.includes(s.id));
};

async function record() {
  let browser;
  let failed = 0;
  try {
    console.log('Building the demo databases and starting Sync and ORBIT...');
    const state = await startStack();
    // Without the flag the screencast is 1440x810 whatever the device scale says
    browser = await chromium.launch({ args: ['--force-device-scale-factor=1.3333333'] });
    const tab = async (signedIn) => {
      // The overlay is injected, so the pages' content security policy is bypassed
      const context = await browser.newContext({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: 4 / 3, colorScheme: 'light', bypassCSP: true, ...(signedIn && { storageState: state }) });
      await context.addInitScript(() => { if (location.protocol !== 'about:') localStorage.setItem('samsync_theme_v2', 'light'); });
      // Full screen changes the picture's size part way through a scene, so the slides fill the window instead
      await context.addInitScript(() => { delete Element.prototype.requestFullscreen; });
      // The logo menus' links to the other app (see stack.mjs)
      for (const [from, to] of [['https://orbit.example/**', orbit], ['https://sync.example/**', `${sync}/`]])
        await context.route(from, (route) => route.fulfill({ status: 302, headers: { location: to } }));
      return context.newPage();
    };
    if (walk) { rmSync(walkDir, { recursive: true, force: true }); mkdirSync(walkDir); }
    // One at a time
    for (const video of videos) {
      const studio = new Studio(walk ? walkDir : mkdtempSync(join(tmpdir(), 'tutorial-')), { walk });
      const pages = { signedOut: await tab(false), signedIn: await tab(true) };
      const scenes = scenesOf(video, { studio, ...pages });
      const planned = await Studio.voice(scenes);
      console.log(`${video.name}: ${scenes.length} scenes, about ${Math.floor(planned / 60)}:${String(Math.floor(planned % 60)).padStart(2, '0')} of speech and pauses`);
      for (const scene of scenes) {
        try {
          await studio.use(scene.signedOut ? pages.signedOut : pages.signedIn, scene.signedOut);
          if (scene.card) { if (!walk) await studio.card(scene); continue; }
          await scene.open();
          if (walk) { console.log(`  ${scene.id}`); await studio.rehearse(scene); }
          else await studio.record(scene);
        } catch (e) {
          if (!walk) throw e;
          // Rehearsing: note it, and carry on with the next scene
          failed++;
          console.log(`  FAILED ${scene.id}: ${e.message.split('\n').slice(0, 4).join(' | ')}`);
          await studio.page.screenshot({ path: join(walkDir, `${scene.id}-FAILED.png`) }).catch(() => {});
        }
      }
      if (!walk) studio.build(out, only.length ? `${video.name}-part` : video.name, scenes, { ...video, whole: !only.length });
      else if (studio.problems.length) console.log(`Console errors:\n${studio.problems.join('\n')}`);
    }
    if (walk) console.log(`${failed} scene(s) failed. Pictures: ${walkDir}`);
  } finally {
    await browser?.close();
    await dropStack();
  }
  if (failed) process.exitCode = 1;
}

if (flags.includes('--audio')) {
  for (const video of videos) {
    // The scripts only need their words here, not their pages
    const scenes = scenesOf(video, { studio: null, signedOut: null, signedIn: { locator: () => ({}) } });
    await Studio.voice(scenes);
    remakeSound(out, video.name, scenes, { ...video, whole: true });
  }
} else await record();
