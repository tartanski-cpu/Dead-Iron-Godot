// Exports the web game's printed paper map of each place, and the compasses' cards, for the Godot port.
// The web game draws them on a canvas as a place loads (src/view/paperMap.ts mapTexture, src/view/compass.ts);
// here its own page draws them and they are saved as pictures, so the Godot sheet is the web's to the pixel.
// Needs the web game's dev server running (cd Dead-Iron && npx vite --port 5173). Usage:
//   node tools/export/maps.cjs [place ...]        (default: every place in data/maps.json)
// Writes data/places/<id>/map.jpg + map.json (where the place falls on the sheet, for the "you are here"
// arrow), gps.u8.gzdata + gps.json (the dash GPS's chart of the place, a shade number a pixel) and data/compass/card.png, drum.png.
// ONLY=map or ONLY=gps writes only those.
const { chromium } = require(process.env.PLAYWRIGHT ?? '/opt/node22/lib/node_modules/playwright');
const fs = require('node:fs');
const path = require('node:path');
const ROOT = path.join(__dirname, '..', '..');
const URL = process.env.WEB_URL ?? 'https://localhost:5173/';
const maps = JSON.parse(fs.readFileSync(path.join(ROOT, 'data/maps.json'), 'utf8'));
const ids = process.argv.slice(2).length ? process.argv.slice(2) : (maps.maps ?? maps).map((m) => m.place ?? m.id).filter(Boolean);

(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  let compassDone = false;
  for (const id of ids) {
    const p = await b.newPage({ ignoreHTTPSErrors: true });
    await p.goto(`${URL}?place=${id}`, { waitUntil: 'load' });
    const r = await p.evaluate(async (wantCompass) => {
      const m = await import('/src/view/paperMap.ts');
      const { REGION: R } = await import('/src/world/region.ts');
      const { CONFIG } = await import('/src/config.ts');
      const t = m.mapTexture();
      const px = CONFIG.map.pixels;
      const margin = Math.round(px * 0.045);
      const scale = Math.max(R.sizeX, R.sizeZ) / px;
      const out = {
        id: R.id,
        jpg: t.image.toDataURL('image/jpeg', 0.92),
        layout: { size: t.image.width, pixels: px, margin, scale, offX: margin + (px - R.sizeX / scale) / 2, offZ: margin + (px - R.sizeZ / scale) / 2, sizeX: R.sizeX, sizeZ: R.sizeZ, mark: CONFIG.map.mark },
      };
      // The GPS's chart: the whole place in its screen's four shades, `gps.chartCell` m a pixel (view/gpsUnit.ts printChart).
      {
        const { GpsUnit } = await import('/src/view/gpsUnit.ts');
        const u = new GpsUnit();
        for (let i = 0; i < 100000 && (!u.chart || u.chartRows < u.chart.height); i++) u.printChart();
        // (As one byte a pixel, its shade's number 0..3: lightest first.)
        const px = u.chart.getContext('2d').getImageData(0, 0, u.chart.width, u.chart.height).data;
        const cols = CONFIG.gps.shades.map((c) => [(c >> 16) & 255, (c >> 8) & 255, c & 255]);
        const k = new Uint8Array(u.chart.width * u.chart.height);
        for (let i = 0; i < k.length; i++) {
          let best = 0, bd = 1e9;
          cols.forEach((c, j) => { const d = (px[i * 4] - c[0]) ** 2 + (px[i * 4 + 1] - c[1]) ** 2 + (px[i * 4 + 2] - c[2]) ** 2; if (d < bd) { bd = d; best = j; } });
          k[i] = best;
        }
        let bin = '';
        for (let i = 0; i < k.length; i += 8192) bin += String.fromCharCode(...k.subarray(i, i + 8192));
        out.gps = btoa(bin);
        out.gpsLayout = { cell: CONFIG.gps.chartCell, width: u.chart.width, height: u.chart.height, shades: CONFIG.gps.shades, ...CONFIG.gps };
      }
      if (wantCompass) {
        const c = await import('/src/view/compass.ts');
        out.card = new c.HandCompass(false).card.material.map.image.toDataURL('image/png');
        out.drum = new c.DashCompass().drum.material.map.image.toDataURL('image/png');
        out.compass = CONFIG.compass;
      }
      return out;
    }, !compassDone);
    if (r.id !== id) throw new Error(`asked for ${id}, the page made ${r.id}`);
    const dir = path.join(ROOT, 'data/places', id);
    if (!process.env.ONLY || process.env.ONLY === 'map') {
      fs.writeFileSync(path.join(dir, 'map.jpg'), Buffer.from(r.jpg.split(',')[1], 'base64'));
      fs.writeFileSync(path.join(dir, 'map.json'), JSON.stringify(r.layout, null, 1) + '\n');
    }
    if (!process.env.ONLY || process.env.ONLY === 'gps') {
      // (".gzdata", never ".gz": Android's packaging unpacks those.)
      fs.writeFileSync(path.join(dir, 'gps.u8.gzdata'), require('node:zlib').gzipSync(Buffer.from(r.gps, 'base64'), { level: 9 }));
      fs.writeFileSync(path.join(dir, 'gps.json'), JSON.stringify(r.gpsLayout, null, 1) + '\n');
    }
    if (r.card && !process.env.ONLY) {
      fs.writeFileSync(path.join(ROOT, 'data/compass/card.png'), Buffer.from(r.card.split(',')[1], 'base64'));
      fs.writeFileSync(path.join(ROOT, 'data/compass/drum.png'), Buffer.from(r.drum.split(',')[1], 'base64'));
      compassDone = true;
    }
    console.log(id, 'ok');
    await p.close();
  }
  await b.close();
})().catch((e) => { console.error(e); process.exit(1); });
