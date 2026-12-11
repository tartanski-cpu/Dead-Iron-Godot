// Usage: node tools/audio/decode.cjs <web repo>/public/audio data/audio [name...]   (needs Playwright's Chromium)
// (No names: the engine's. The ground's: <web>/public/audio/ground data/audio/ground gravel-D earth-A ...)
// Decode the mp3s exactly as Chromium does for a 48 kHz context; write 16-bit mono PCM.
const { chromium } = require('/opt/node22/lib/node_modules/playwright');
const fs = require('fs');
const [src, out, ...named] = process.argv.slice(2);
(async () => {
  const b = await chromium.launch();
  const p = await b.newPage();
  for (const n of named.length ? named : ['idle','low','mid','high','load','starter','starterOff','gear1','gear2','gear3','gear4']) {
    const b64 = fs.readFileSync(`${src}/${n}.mp3`).toString('base64');
    const r = await p.evaluate(async (b64) => {
      const bin = atob(b64); const u = new Uint8Array(bin.length); for (let i=0;i<bin.length;i++) u[i]=bin.charCodeAt(i);
      const ctx = new OfflineAudioContext(1, 1, 48000);
      const buf = await ctx.decodeAudioData(u.buffer);
      const d = buf.getChannelData(0); const o = new Int16Array(d.length);
      let peak = 0;
      for (let i=0;i<d.length;i++){ const v=Math.max(-1,Math.min(1,d[i])); peak=Math.max(peak,Math.abs(v)); o[i]=Math.round(v*32767);} 
      let s=''; const u8=new Uint8Array(o.buffer); for(let i=0;i<u8.length;i+=0x8000) s+=String.fromCharCode(...u8.subarray(i,i+0x8000));
      return { b64: btoa(s), ch: buf.numberOfChannels, len: buf.length, rate: buf.sampleRate, peak };
    }, b64);
    fs.writeFileSync(`${out}/${n}.pcm16`, Buffer.from(r.b64, 'base64'));
    console.log(n, r.ch, r.len, r.rate, r.peak.toFixed(3));
  }
  await b.close();
})();
