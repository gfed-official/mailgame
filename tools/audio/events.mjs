// node events.mjs music.js events.json : turns the Strudel patterns into a plain list of notes
import * as core from '@strudel/core'; import * as mini from '@strudel/mini'; import fs from 'fs'
mini.miniAllStrings?.(); Object.assign(globalThis, core, mini)
const { prep, delivery, raid, boss, payday, leadin, wardrums, relief, winddown } = new Function(fs.readFileSync(process.argv[2], 'utf8') + '\nreturn {prep,delivery,raid,boss,payday,leadin,wardrums,relief,winddown}')()
const out = {}
for (const [n, p] of Object.entries({ prep, delivery, raid, boss, payday, leadin, wardrums, relief, winddown })) {
  const N = p.bars ?? p.song.length * 8, bar = 240 / p.bpm, sw0 = (b, swing = p.swing) => { const q = b * 4, f = q - Math.floor(q); return (Math.floor(q) + (f < .5 ? f * (1 + swing) : (1 + swing) / 2 + (f - .5) * (1 - swing))) / 4 }
  // a piece with a 'to' tempo speeds up evenly over its bars and moves its swing to 'swingTo' (straight by default) on the way
  const sw = (b) => p.to ? N * p.bpm / (p.to - p.bpm) * Math.log(1 + (p.to / p.bpm - 1) * sw0(b, p.swing + ((p.swingTo ?? 0) - p.swing) * Math.min(1, b / N)) / N) : sw0(b)
  out[n] = { bpm: p.bpm, bars: N, seconds: sw(N) * bar, once: !!p.to, sections: p.song.map((s) => s.name), stages: p.song.map((s) => s.stage), stems: Object.fromEntries(Object.entries(p.stems).map(([k, pat]) => [k, pat.queryArc(0, N).filter((h) => h.hasOnset()).map((h) => { const v = h.value, a = +h.whole.begin, b = a + (+h.duration) * (v.clip ?? 1); return [v.s, +(sw(a) * bar).toFixed(4), +((sw(b) - sw(a)) * bar).toFixed(4), v.note === undefined ? null : typeof v.note === 'number' ? v.note : core.noteToMidi(v.note), v.gain ?? .8, v.pan ?? .5] })])) }
}
fs.writeFileSync(process.argv[3], JSON.stringify(out))
