// A TRACKED KIND'S RUNNING GEAR for the Godot side (scripts/TrackGear.cs): her road wheel's shape
// (one: every road wheel is the same) and her tracks' run, from the web game's own drawing
// (src/view/truck/tracks.ts, TrackGear; the run is her kind's CARS entry, e.g. BROCK_RUN).
// Her body, sprockets and idlers come out with the rest of her (tools/export/truck.cjs); the
// web game draws road wheels and plates as instances, which that export leaves out.
//
// Usage: with the web game's dev server running (npm run dev, https://localhost:5173):
//   node tools/export/tracks.cjs brock      -> $OUT_DIR/brock.tracks.glb and brock.tracks.json
const { chromium } = require('/opt/node22/lib/node_modules/playwright');
const fs = require('fs');
(async () => {
  const kind = process.argv[2] ?? 'brock';
  const dir = process.env.OUT_DIR ?? 'data';
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-certificate-errors'] });
  const p = await b.newPage({ ignoreHTTPSErrors: true, viewport: { width: 800, height: 600 } });
  p.on('console', (m) => { if (m.type() === 'error') console.log('console:', m.text().slice(0, 200)); });
  await p.goto(`https://localhost:5173/?solo=1&name=Tester&place=proving&fault=none&wear=0&with=${kind}`, { timeout: 120000 });
  await p.waitForFunction((k) => window.app && [...window.app.rigs.values()].some((r) => r.view.kind === k && r.view.trackGear), kind, { timeout: 120000 });
  await p.waitForTimeout(2000);
  const out = await p.evaluate(async (k) => {
    const { GLTFExporter } = await import('/@id/three/examples/jsm/exporters/GLTFExporter.js');
    const THREE = await import('/@id/three');
    const rig = [...window.app.rigs.values()].find((r) => r.view.kind === k);
    const tg = rig.view.trackGear;
    const spec = tg.spec;
    // The road wheel in its own frame: its axle along x, its outer face +x (a left one is drawn turned round).
    const geo = tg.wheels.geometry.clone();
    for (const n of Object.keys(geo.attributes)) if (!['position', 'normal', 'color'].includes(n)) geo.deleteAttribute(n);
    const src = tg.wheels.material;
    const mat = new THREE.MeshStandardMaterial({ color: src.color ? src.color.clone() : 0xffffff, vertexColors: !!geo.attributes.color, roughness: 0.8 });
    const mesh = new THREE.Mesh(geo, mat);
    mesh.name = 'roadwheel';
    const g = new THREE.Group();
    g.add(mesh);
    const glb = await new GLTFExporter().parseAsync(g, { binary: true });
    const c = tg.plateColour;
    const info = {
      note: 'A tracked kind\'s running gear (tools/export/tracks.cjs; the web game\'s view/truck/tracks.ts), read by scripts/TrackGear.cs. Design frame (x right, y up from the ground, -z forward). run: the idler, sprocket (z, y, r), the top run\'s height, a plate\'s size, the plates\' spacing.',
      kind: k,
      run: tg.R,
      halfTrack: spec.track.halfTrack, width: spec.track.width, stations: spec.track.stations, wheelRadius: spec.wheel.radius,
      plateColour: [c.r, c.g, c.b], mudColour: [tg.mud.r, tg.mud.g, tg.mud.b],
      plates: tg.count,
      wheelTris: (geo.index ? geo.index.count : geo.attributes.position.count) / 3,
    };
    return { info, b64: btoa(Array.from(new Uint8Array(glb), (x) => String.fromCharCode(x)).join('')) };
  }, kind);
  fs.writeFileSync(`${dir}/${kind}.tracks.glb`, Buffer.from(out.b64, 'base64'));
  fs.writeFileSync(`${dir}/${kind}.tracks.json`, JSON.stringify(out.info, null, 1) + '\n');
  console.log(JSON.stringify(out.info));
  await b.close();
})();
