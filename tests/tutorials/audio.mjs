// The spoken lines (from a local voice server), our own quiet music, and the mix of the two.
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

// The voice, its speed and where it comes from are all here, so another one can be tried (then: record.mjs --audio)
const VOICE = 'bf_lily(2)+bf_emma(1)';
const SPEED = 0.96;
const server = process.env.TUTORIAL_VOICE_URL;
const RATE = 48000;
export const silent = !server;

// Captions are written to be read; these are said differently
const spoken = (words) => words.replace(/\bQBR\b/g, 'Q B R').replace(/\bPDF\b/g, 'P D F').replace(/\bORBIT\b/g, 'Orbit').replace(/Ctrl\+K/g, 'Control K').replace(/\bHOT\b/g, 'hot');

// Makes (or reuses) the audio for one line. Without a voice server: no audio, and a reading time instead
export async function speak(text) {
  if (silent) return { seconds: 1 + 0.33 * text.split(/\s+/).length };
  const url = new URL('/v1/audio/speech', server);
  if (!['localhost', '127.0.0.1'].includes(url.hostname)) throw new Error('TUTORIAL_VOICE_URL must be on this machine.');
  const dir = join(tmpdir(), 'tutorial-voice');
  const file = join(dir, `${createHash('sha256').update(`${VOICE}|${SPEED}|${spoken(text)}`).digest('hex').slice(0, 20)}.wav`);
  if (!existsSync(file)) {
    const r = await fetch(url, {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ model: 'kokoro', voice: VOICE, input: spoken(text), response_format: 'wav', speed: SPEED }),
    });
    if (!r.ok) throw new Error(`The voice server said ${r.status}: ${await r.text()}`);
    mkdirSync(dir, { recursive: true });
    writeFileSync(file, Buffer.from(await r.arrayBuffer()));
  }
  const samples = trim(readWav(file));
  return { samples, seconds: samples.length / RATE };
}

// 16-bit mono WAV to floats at 48 kHz (the voice comes at 24 kHz)
function readWav(file) {
  const b = readFileSync(file);
  let at = 12;
  let rate = 24000;
  while (at + 8 <= b.length) {
    const id = b.toString('latin1', at, at + 4);
    const size = b.readUInt32LE(at + 4);
    if (id === 'fmt ') rate = b.readUInt32LE(at + 12);
    if (id === 'data') {
      // A streamed reply may not know its own length
      const end = Math.min(b.length, size === 0xffffffff || size === 0 ? b.length : at + 8 + size);
      const n = Math.floor((end - at - 8) / 2);
      const out = new Float32Array(Math.floor((n * RATE) / rate));
      const sample = (i) => b.readInt16LE(at + 8 + 2 * Math.min(i, n - 1)) / 32768;
      for (let i = 0; i < out.length; i++) {
        const x = (i * rate) / RATE;
        const k = Math.floor(x);
        out[i] = sample(k) + (sample(k + 1) - sample(k)) * (x - k);
      }
      return out;
    }
    at += 8 + size + (size & 1);
  }
  throw new Error(`${file} is not a WAV file.`);
}

// The voice pads each line with silence; the recorder does its own pauses
function trim(s) {
  let a = 0;
  let z = s.length - 1;
  while (a < z && Math.abs(s[a]) < 0.004) a++;
  while (z > a && Math.abs(s[z]) < 0.004) z--;
  return s.slice(Math.max(0, a - 1000), Math.min(s.length, z + 2400));
}

// Soft pads on slow chords: sine waves only, each chord fading into the next. Eight chords of 7 s, so nothing repeats within 56 s
function pads(n) {
  const chords = [[48, 55, 64, 71], [45, 52, 60, 67], [41, 48, 57, 64], [43, 50, 59, 64], [40, 47, 55, 62], [45, 52, 60, 64], [38, 45, 53, 60], [43, 50, 57, 62]];
  const L = new Float32Array(n);
  const R = new Float32Array(n);
  const step = 7 * RATE;
  const tail = 3 * RATE;
  for (let c = 0; c * step < n; c++) {
    for (const [v, midi] of chords[c % chords.length].entries()) {
      const f = 440 * 2 ** ((midi - 69) / 12);
      for (const [channel, detune] of [[L, 0.9985], [R, 1.0015]]) {
        const w = (2 * Math.PI * f * detune) / RATE;
        for (let i = 0; i < step + tail && c * step + i < n; i++) {
          // Raised-cosine in and out: no clicks
          const env = i < tail ? 0.5 - 0.5 * Math.cos((Math.PI * i) / tail) : i > step ? 0.5 + 0.5 * Math.cos((Math.PI * (i - step)) / tail) : 1;
          const t = c * step + i;
          channel[t] += env * (Math.sin(w * t) + 0.15 * Math.sin(2 * w * t)) * (v === 0 ? 0.8 : 0.55);
        }
      }
    }
  }
  return [L, R];
}

const rms = (s) => {
  let sum = 0;
  let count = 0;
  for (let i = 0; i < s.length; i++) if (Math.abs(s[i]) > 0.01) { sum += s[i] * s[i]; count++; }
  return Math.sqrt(sum / Math.max(1, count));
};

// lines: [{ at, samples }]. Music 22 dB under the voice, 4 dB lower again while it speaks, faded in and out. Writes a stereo WAV
export function mix(lines, seconds, file) {
  const n = Math.ceil(seconds * RATE);
  const voice = new Float32Array(n);
  const speaking = new Float32Array(n);
  for (const { at, samples } of lines) {
    const from = Math.round(at * RATE);
    for (let i = 0; i < samples.length && from + i < n; i++) { voice[from + i] += samples[i]; speaking[from + i] = 1; }
  }
  const level = rms(voice);
  const music = pads(n);
  const gain = (level * 10 ** (-22 / 20)) / Math.sqrt(music[0].reduce((s, x) => s + x * x, 0) / n);
  // Smoothed over about a quarter of a second, so the music never jumps
  const k = 1 - Math.exp(-1 / (0.25 * RATE));
  let duck = 0;
  const out = Buffer.alloc(44 + n * 4);
  out.write('RIFF', 0); out.writeUInt32LE(36 + n * 4, 4); out.write('WAVEfmt ', 8); out.writeUInt32LE(16, 16);
  out.writeUInt16LE(1, 20); out.writeUInt16LE(2, 22); out.writeUInt32LE(RATE, 24); out.writeUInt32LE(RATE * 4, 28);
  out.writeUInt16LE(4, 32); out.writeUInt16LE(16, 34); out.write('data', 36); out.writeUInt32LE(n * 4, 40);
  for (let i = 0; i < n; i++) {
    duck += k * (speaking[Math.min(n - 1, i + 4800)] - duck);
    const fade = Math.min(1, i / (2 * RATE), (n - i) / (3 * RATE));
    const g = gain * fade * 10 ** ((-4 * duck) / 20);
    for (const c of [0, 1]) out.writeInt16LE(Math.round(Math.max(-1, Math.min(1, voice[i] * 0.9 + music[c][i] * g * 0.9)) * 32767), 44 + i * 4 + c * 2);
  }
  writeFileSync(file, out);
}
