// Puts the voice and music on a finished picture, and writes the chapters, captions and contact sheets.
// Also used alone, to remake the sound without recording the screens again (record.mjs --audio).
import { spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { mix, silent } from './audio.mjs';

export const FADE = 0.3;
export const GAP = 0.5;   // after a spoken line
export const EDGE = 0.35; // before the first line of a scene, and after its last

function run(command, args) {
  const r = spawnSync(command, args, { encoding: 'utf8', maxBuffer: 1e8 });
  if (r.status !== 0) throw new Error(`${command} failed: ${r.error?.message ?? r.stderr}`);
  return r;
}
export const ffmpeg = (args) => run('ffmpeg', ['-v', 'error', '-y', '-threads', '4', ...args.slice(0, -1), '-threads', '4', args.at(-1)]);
const probe = (file, entries) => run('ffprobe', ['-v', 'error', '-show_entries', entries, '-of', 'default=noprint_wrappers=1', file]).stdout.trim();
export const lengthOf = (file) => Number(probe(file, 'format=duration').split('=')[1]);
const report = (args) => run('ffmpeg', ['-hide_banner', ...args, '-f', 'null', '-']).stderr;
const stamp = (s) => new Date(Math.round(s * 1000)).toISOString().slice(11, 23);

// timeline: { total, scenes: [{ id, chapter, title, start, length, at: [when each line starts] }] }, saved beside the video
export function deliver(out, name, picture, timeline, scenes, { whole, min, max }, problems = []) {
  mkdirSync(out, { recursive: true });
  const work = mkdtempSync(join(tmpdir(), 'tutorial-sound-'));
  const { total } = timeline;
  const lines = timeline.scenes.flatMap((t) => {
    const scene = scenes.find((s) => s.id === t.id);
    if (scene?.beats.length !== t.at.length) throw new Error(`Scene ${t.id} now has a different number of lines: record the screens again.`);
    return scene.beats.map((b, i) => ({ at: t.at[i], seconds: b.audio.seconds, samples: b.audio.samples, text: b.say, scene: t.id }));
  });
  const clash = lines.filter((l, i) => l.at + l.seconds > (lines[i + 1]?.at ?? total) - 0.1);
  if (clash.length) throw new Error(`These lines no longer fit the picture, so record the screens again:\n${clash.map((l) => `  ${l.scene}: ${l.text}`).join('\n')}`);

  // The chapters: where each one starts, in the order of the scenes
  const chapters = [];
  for (const s of timeline.scenes) if (s.chapter !== chapters.at(-1)?.id) chapters.push({ id: s.chapter, start: s.start ? s.start + FADE / 2 : 0 });
  for (const [i, c] of chapters.entries()) c.end = chapters[i + 1]?.start ?? total;
  const meta = join(work, 'chapters.txt');
  writeFileSync(meta, `;FFMETADATA1\n${chapters.map((c) => `[CHAPTER]\nTIMEBASE=1/1000\nSTART=${Math.round(c.start * 1000)}\nEND=${Math.round(c.end * 1000)}\ntitle=${c.id}`).join('\n')}\n`);

  let sound = [];
  if (!silent) {
    const wav = join(work, 'mix.wav');
    mix(lines, total, wav);
    // Two passes: measure, then set to -16 LUFS with a true peak under -1 dB
    const aim = 'loudnorm=I=-16:TP=-1.5:LRA=11';
    const first = report(['-i', wav, '-af', `${aim}:print_format=json`]);
    const m = JSON.parse(first.slice(first.lastIndexOf('{'), first.lastIndexOf('}') + 1));
    const loud = join(work, 'loud.wav');
    ffmpeg(['-i', wav, '-af', `${aim}:measured_I=${m.input_i}:measured_TP=${m.input_tp}:measured_LRA=${m.input_lra}:measured_thresh=${m.input_thresh}:offset=${m.target_offset}:linear=true`, '-ar', '48000', loud]);
    sound = ['-i', loud];
  }
  const video = join(out, `${name}.mp4`);
  const made = join(work, 'video.mp4');
  const metaAt = silent ? '1' : '2';
  ffmpeg(['-i', picture, ...sound, '-i', meta, '-map', '0:v', ...(silent ? [] : ['-map', '1:a', '-c:a', 'aac', '-b:a', '160k']),
    '-map_metadata', metaAt, '-map_chapters', metaAt, '-c:v', 'copy', '-movflags', '+faststart', made]);
  copyFileSync(made, video);
  if (silent) console.log('No TUTORIAL_VOICE_URL, so this video is SILENT, with a .vtt only.');
  writeFileSync(join(out, `${name}.timeline.json`), JSON.stringify(timeline));
  writeFileSync(join(out, `${name}.vtt`), `WEBVTT\n\n${lines.map((l) => `${stamp(l.at)} --> ${stamp(l.at + l.seconds)}\n${l.text}`).join('\n\n')}\n`);

  // One clip per chapter
  if (whole && chapters.length > 2) for (const [i, c] of chapters.entries()) {
    ffmpeg(['-ss', c.start.toFixed(3), '-i', video, '-t', (c.end - c.start).toFixed(3), '-map', '0:v', ...(silent ? [] : ['-map', '0:a', '-c:a', 'aac', '-b:a', '160k']),
      '-map_chapters', '-1', '-c:v', 'libx264', '-preset', 'medium', '-crf', '18', '-movflags', '+faststart', join(out, `${name.split('-')[0]}-${i + 1}-${c.id}.mp4`)]);
  }
  ffmpeg(['-i', video, '-vf', 'fps=1/2,scale=384:216,tile=5x6:padding=4:color=white', '-fps_mode', 'vfr', '-an', join(out, `${name}-stills-%d.png`)]);
  rmSync(work, { recursive: true, force: true });

  const info = probe(video, 'stream=codec_name,width,height,r_frame_rate,pix_fmt,bit_rate:format=duration,size');
  console.log(`${video}\n${info}\nScenes (start, length):`);
  for (const s of timeline.scenes) console.log(`  ${stamp(s.start)}  ${s.length.toFixed(1)}s  ${s.chapter}  ${s.title}`);
  // The longest time nobody is speaking
  const quiet = Math.max(...lines.map((l, i) => l.at - (i ? lines[i - 1].at + lines[i - 1].seconds : 0)), total - lines.at(-1).at - lines.at(-1).seconds);
  console.log(`Longest gap in the voice: ${quiet.toFixed(2)}s`);
  if (!silent) console.log(report(['-i', video, '-vn', '-af', 'ebur128=peak=true']).split('Summary:')[1]);
  const frozen = report(['-i', video, '-an', '-vf', 'freezedetect=n=0.0005:d=3']).match(/freeze_(start|duration): [\d.]+/g);
  console.log(`Pictures still for 3s or more: ${frozen?.join(' ') ?? 'none'}`);

  const wrong = [];
  if (!info.includes('width=1920') || !info.includes('height=1080')) wrong.push('not 1920x1080');
  if (whole && (total < min || total > max)) wrong.push(`${total.toFixed(0)}s long, it should be ${min} to ${max}`);
  if (!silent && quiet > 2.5) wrong.push(`a ${quiet.toFixed(1)}s gap in the voice`);
  const still = Math.max(0, ...(frozen ?? []).filter((f) => f.startsWith('freeze_duration')).map((f) => Number(f.split(' ')[1])));
  if (still > 6) wrong.push(`a picture still for ${still.toFixed(1)}s`);
  if (problems.length) wrong.push(`errors while recording:\n${problems.join('\n')}`);
  if (wrong.length) throw new Error(`${name}: ${wrong.join('; ')}`);
}

// Only the sound again: the picture of the video that's there, and the lines as the scripts now have them
export function remakeSound(out, name, scenes, rules) {
  const timeline = JSON.parse(readFileSync(join(out, `${name}.timeline.json`), 'utf8'));
  const picture = join(mkdtempSync(join(tmpdir(), 'tutorial-picture-')), 'picture.mp4');
  ffmpeg(['-i', join(out, `${name}.mp4`), '-map', '0:v', '-map_chapters', '-1', '-c:v', 'copy', picture]);
  deliver(out, name, picture, timeline, scenes, rules);
}
