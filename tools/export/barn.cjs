const { chromium } = require('/opt/node22/lib/node_modules/playwright');
const fs = require('fs');
// The barn and its workshop out of the web game, for the Godot port (docs/BARN.md):
//   node tools/export/barn.cjs          (the web game's dev server on https://localhost:5173)
// writes $OUT (default /tmp/exp/out/barn.glb) and barn.json beside it; copy both into data/barn/.
// Everything the web game draws under the barn's roof, in the barn's own frame (floor at y 0 in its
// middle, x across, +z to the back wall, the open front at -depth / 2): the building, its racks and
// their stock, the signs and tags, the bench, washer, board, radio, maps, photo wall, work stands,
// the lights and the overhead crane. The barn is the same on every map, so it is taken from Saddell's.
// What moves is named apart (gantryBridge, gantryTrolley, gantryHook, gantryWires, gantryPendant,
// tubes, rocker); the rest is `static_<k>`, merged by material on the Godot side (scripts/Barn.cs).
const OUT = process.env.OUT ?? '/tmp/exp/out/barn.glb';
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-certificate-errors'] });
  const p = await b.newPage({ ignoreHTTPSErrors: true, viewport: { width: 800, height: 600 } });
  p.on('console', (m) => { if (m.type() === 'error') console.log('console:', m.text().slice(0, 200)); });
  // (The signs' and sheets' canvases are let go once on the graphics card, view/freeCanvas.ts: kept here, to be written out.)
  await p.route(/\/src\/view\/freeCanvas\.ts/, async (r) => {
    const res = await r.fetch();
    const body = (await res.text()).replace('c.width = c.height = 1', 'void c');
    await r.fulfill({ response: res, body });
  });
  await p.goto('https://localhost:5173/?solo=1&name=Tester&place=saddell&fault=none', { timeout: 180000 });
  await p.waitForFunction(() => window.app && window.app.state, null, { timeout: 180000 });
  await p.waitForTimeout(5000);
  const out = await p.evaluate(async () => {
    const { GLTFExporter } = await import('/node_modules/.vite/deps/three_examples_jsm_exporters_GLTFExporter__js.js').catch(() => import('/@id/three/examples/jsm/exporters/GLTFExporter.js'));
    const THREE = await import('/@id/three');
    const { REGION } = await import('/src/world/region.ts');
    const { CONFIG } = await import('/src/config.ts');
    const { BARN_FLOOR } = await import('/src/sim/terrain.ts');
    const { pitPlan } = await import('/src/world/pit.ts');
    const plan = await import('/src/world/barnPlan.ts');
    const sc = window.app.scene;
    const bn = REGION.barn;
    const BN = CONFIG.made.barn;
    sc.updateMatrixWorld(true);
    const toB = new THREE.Matrix4().makeRotationY(bn.yaw).setPosition(bn.x, BARN_FLOOR, bn.z).invert();
    // (A little beyond the walls: the sign over the front, the roof's overhang.)
    const hw = BN.width / 2 + 0.9, hd = BN.depth / 2 + 0.9;
    const inBox = (v) => Math.abs(v.x) < hw && Math.abs(v.z) < hd && v.y > -2.5 && v.y < BN.ridge + 1;
    const path = (o) => { const n = []; for (let q = o; q && q !== sc; q = q.parent) n.unshift(q.name || q.type); return n.join('/'); };
    const seen = (o) => { for (let q = o; q; q = q.parent) if (!q.visible) return false; return true; };
    // What to take, by its place in the web game's scene; the merged scenery and the labels hold every
    // building and sign on the map, so only their triangles inside the barn's box go.
    const TAKE = [/^Group\/scenery$/, /^Group\/labels$/, /^Group\/workbench/, /^Group\/partsWasher/, /^Group\/item:/, /^Group\/shopBoard/, /^Group\/Group\/gantry/, /^Group\/photoWall/, /^Group\/barn-radio/, /^Group\/barn-lights/, /^Group\/colourCard/, /^Group\/map\//, /^Group\/guides/, /^Group\/stands/];
    const CLIP = [/^Group\/scenery$/, /^Group\/labels$/];
    // The bench's things the port's toolkit takes in hand (scripts/Toolkit.cs): each named apart, `item-<kind>`,
    // and where it stands written into the plan (`homes`), so the port draws it there and only while it is home.
    const TOOLKIT = ['booster', 'batteries', 'jerry', 'water', 'engineOil'];
    const homes = {};
    const nameOf = (o, pth) => {
      const n = o.name;
      const k = /^Group\/item:([A-Za-z]+)/.exec(pth)?.[1];
      if (k && TOOLKIT.includes(k)) return `item-${k}`;
      if (n.startsWith('gantry')) return n;
      if (n === 'barn-lights-tubes') return 'tubes';
      if (n === 'barn-lights-switch') return 'rocker';
      return 'static';
    };
    const copy = new THREE.Group();
    const mats = new Map();
    const count = {};
    const info = { meshes: 0, tris: 0, skipped: [] };
    const im = new THREE.Matrix4();
    sc.traverse((o) => {
      if (!o.isMesh || o.userData.inkTwin || o.userData.merged || !seen(o)) return;
      const pth = path(o);
      if (!TAKE.some((r) => r.test(pth))) return;
      const m0 = Array.isArray(o.material) ? o.material[0] : o.material;
      if (!m0 || m0.visible === false || m0.colorWrite === false || (m0.transparent && m0.opacity === 0)) { info.skipped.push(pth); return; }
      const src = m0;
      const inst = o.isInstancedMesh ? o.count : 1;
      for (let k = 0; k < inst; k++) {
        let geo = o.geometry.clone();
        for (const a of Object.keys(geo.attributes)) if (!['position', 'normal', 'uv', 'color'].includes(a)) geo.deleteAttribute(a);
        geo.morphAttributes = {};
        const mm = toB.clone().multiply(o.matrixWorld);
        if (o.isInstancedMesh) { o.getMatrixAt(k, im); mm.multiply(im); }
        geo.applyMatrix4(mm);
        if (geo.index) geo = geo.toNonIndexed();
        if (mm.determinant() < 0) {
          const P = geo.attributes;
          for (const a of Object.values(P)) for (let t = 0; t < a.count; t += 3) for (let c = 0; c < a.itemSize; c++) { const x = a.array[(t + 1) * a.itemSize + c]; a.array[(t + 1) * a.itemSize + c] = a.array[(t + 2) * a.itemSize + c]; a.array[(t + 2) * a.itemSize + c] = x; }
        }
        if (CLIP.some((r) => r.test(pth))) {
          // Only the triangles whose middle is in the barn's box.
          const P = geo.attributes.position, v = new THREE.Vector3(), keep = [];
          for (let t = 0; t < P.count; t += 3) {
            v.set(0, 0, 0);
            for (let c = 0; c < 3; c++) v.x += P.getX(t + c) / 3, v.y += P.getY(t + c) / 3, v.z += P.getZ(t + c) / 3;
            if (inBox(v)) keep.push(t);
          }
          if (!keep.length) continue;
          const g2 = new THREE.BufferGeometry();
          for (const [a, attr] of Object.entries(geo.attributes)) {
            const arr = new attr.array.constructor(keep.length * 3 * attr.itemSize);
            keep.forEach((t, i) => arr.set(attr.array.subarray(t * attr.itemSize, (t + 3) * attr.itemSize), i * 3 * attr.itemSize));
            g2.setAttribute(a, new THREE.BufferAttribute(arr, attr.itemSize, attr.normalized));
          }
          geo = g2;
        }
        if (!mats.has(src)) {
          const c = src.color ?? src.uniforms?.diffuse?.value ?? new THREE.Color(0.5, 0.5, 0.5);
          mats.set(src, new THREE.MeshStandardMaterial({ color: c.isColor ? c.clone() : new THREE.Color(0.5, 0.5, 0.5), roughness: 0.85, metalness: 0, vertexColors: !!geo.attributes.color, map: src.map && src.map.image && !src.map.isDataArrayTexture ? src.map : null, transparent: !!src.transparent, alphaTest: src.alphaTest ?? 0 }));
        }
        const mesh = new THREE.Mesh(geo, mats.get(src));
        const nm = nameOf(o, pth);
        mesh.name = `${nm}_${(count[nm] = (count[nm] ?? -1) + 1)}`;
        mesh.userData.from = pth;
        copy.add(mesh);
        if (nm.startsWith('item-')) {
          // (Its foot, middle and turn in the barn's frame: the lowest point of its shape, under its origin.)
          geo.computeBoundingBox();
          const grp = (() => { let q = o; while (q.parent && !/^item:/.test(q.name)) q = q.parent; return q; })();
          const at = new THREE.Vector3().setFromMatrixPosition(grp.matrixWorld).applyMatrix4(toB);
          const q = new THREE.Quaternion();
          grp.matrixWorld.decompose(new THREE.Vector3(), q, new THREE.Vector3());
          const yaw = new THREE.Euler().setFromQuaternion(q, 'YXZ').y - bn.yaw;
          homes[nm.slice(5)] = { x: +at.x.toFixed(3), y: +geo.boundingBox.min.y.toFixed(3), z: +at.z.toFixed(3), yaw: +yaw.toFixed(4) };
        }
        info.meshes++;
        info.tris += geo.attributes.position.count / 3;
      }
    });
    const glb = await new GLTFExporter().parseAsync(copy, { binary: true });
    // The plan: the web game's numbers for the barn (config.ts made.barn, barnLights, gantry; world/barnPlan.ts, pit.ts),
    // all in the barn's frame.
    const local = (w) => { const v = new THREE.Vector3(w.x, BARN_FLOOR, w.z).applyMatrix4(toB); return { x: +v.x.toFixed(3), z: +v.z.toFixed(3), yaw: +(((w.yaw ?? bn.yaw) - bn.yaw)).toFixed(4) }; };
    const json = {
      note: 'The barn in its own frame (x across, +z to the back wall, open front at -depth/2, floor y 0): tools/export/barn.cjs from the web game; read by scripts/Barn.cs.',
      barn: BN,
      pit: pitPlan(),
      lights: CONFIG.barnLights,
      gantry: { runway: CONFIG.gantry.runway, trolley: CONFIG.gantry.trolley, pendant: CONFIG.gantry.pendant },
      start: local(plan.barnStart(bn)),
      bench: local(plan.barnBench(bn)),
      bays: [...Array(BN.bays).keys()].map((k) => local(plan.bayAt(bn, k))),
      sockets: plan.wallSockets(),
      homes,
      info,
    };
    return { json, b64: btoa(Array.from(new Uint8Array(glb), (c) => String.fromCharCode(c)).join('')) };
  });
  fs.mkdirSync(require('path').dirname(OUT), { recursive: true });
  fs.writeFileSync(OUT, Buffer.from(out.b64, 'base64'));
  fs.writeFileSync(OUT.replace(/\.glb$/, '.json'), JSON.stringify(out.json, null, 1));
  console.log(JSON.stringify(out.json.info));
  await b.close();
})();
