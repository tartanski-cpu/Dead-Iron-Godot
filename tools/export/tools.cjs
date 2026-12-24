const { chromium } = require('/opt/node22/lib/node_modules/playwright');
const fs = require('fs');
const zlib = require('zlib');
// The hand tools and supplies out of the web game, for the Godot port (docs/RESTORE.md):
//   node tools/export/tools.cjs          (the web game's dev server on https://localhost:5173)
// writes $OUT (default data/tools/tools.gzdata): gzip of [u32 header length][JSON header][arrays], read by
// scripts/ToolModels.cs. Each thing's still shape is one piece and each part of it that moves (a needle, a disc,
// a treadle: named as the web game names it) another; per vertex: position f32x3, normal i8x3 + 0, colour sRGB u8x4.
const OUT = process.env.OUT ?? 'data/tools/tools.gzdata';
const KINDS = ['spanner', 'screwdriver', 'impact', 'oilcan', 'multimeter', 'gauge', 'tester', 'tyreGauge', 'pump', 'brush', 'hammer', 'grinder', 'welder', 'primer', 'paint',
  'booster', 'batteries', 'jerry', 'water', 'engineOil', 'jack', 'spray', 'drainPan', 'oilFilter', 'patchKit', 'kitStarter', 'kitCarb', 'kitDistributor', 'kitRadiator', 'kitEngine', 'link'];
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-certificate-errors'] });
  const p = await b.newPage({ ignoreHTTPSErrors: true, viewport: { width: 400, height: 300 } });
  // (The points a tool works at are the module's own: let out for this.)
  await p.route(/\/src\/view\/itemsView\.ts/, async (r) => {
    const res = await r.fetch();
    await r.fulfill({ response: res, body: (await res.text()) + '\nwindow.__tips = typeof POINTS === "undefined" ? null : POINTS;' });
  });
  await p.goto('https://localhost:5173/?solo=1&name=Tester&place=saddell&fault=none', { timeout: 180000 });
  await p.waitForFunction(() => window.app && window.app.state, null, { timeout: 180000 });
  const res = await p.evaluate(async (KINDS) => {
    const THREE = await import('/@id/three');
    const { itemModel, itemShape, ITEM_NAMES } = await import('/src/view/itemsView.ts');
    const srgb = (v) => Math.round(255 * Math.min(1, Math.max(0, v <= 0.0031308 ? v * 12.92 : 1.055 * Math.pow(v, 1 / 2.4) - 0.055)));
    const pos = [], nrm = [], col = [], tools = {};
    for (const kind of KINDS) {
      const g = itemModel(kind);
      g.updateMatrixWorld(true);
      const pieces = new Map(); // the named thing that moves (or the model itself) -> its meshes
      g.traverse((o) => {
        if (!o.isMesh || o.userData.inkTwin || !o.geometry.attributes.position) return;
        let top = o;
        while (top !== g && !top.name) top = top.parent;
        if (!pieces.has(top)) pieces.set(top, []);
        pieces.get(top).push(o);
      });
      const parts = [];
      for (const [top, meshes] of pieces) {
        const inv = top.matrixWorld.clone().invert();
        const start = pos.length / 3;
        for (const o of meshes) {
          const geo = o.geometry.index ? o.geometry.toNonIndexed() : o.geometry;
          const m = inv.clone().multiply(o.matrixWorld), P = geo.attributes.position, K = geo.attributes.color, mc = o.material.color ?? new THREE.Color(1, 1, 1);
          for (let i = 0; i + 2 < P.count; i += 3) {
            const v = [0, 1, 2].map((k) => new THREE.Vector3().fromBufferAttribute(P, i + k).applyMatrix4(m));
            const n = v[2].clone().sub(v[1]).cross(v[0].clone().sub(v[1]));
            if (n.lengthSq() < 1e-18) continue;
            n.normalize();
            for (let k = 0; k < 3; k++) {
              pos.push(v[k].x, v[k].y, v[k].z);
              nrm.push(Math.round(n.x * 127), Math.round(n.y * 127), Math.round(n.z * 127), 0);
              const c = K ? [K.getX(i + k), K.getY(i + k), K.getZ(i + k)] : [1, 1, 1];
              col.push(srgb(c[0] * mc.r), srgb(c[1] * mc.g), srgb(c[2] * mc.b), 255);
            }
          }
        }
        const at = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3();
        g.matrixWorld.clone().invert().multiply(top.matrixWorld).decompose(at, q, s);
        parts.push({ name: top === g ? '' : top.name, at: at.toArray(), q: q.toArray(), hidden: top.visible ? undefined : true, start, count: pos.length / 3 - start });
      }
      tools[kind] = { name: ITEM_NAMES[kind], tip: window.__tips?.[kind] ?? [0, 0, 0], bottom: itemShape(kind).bottom, parts };
    }
    return { tools, pos, nrm, col };
  }, KINDS);
  await b.close();
  const n = res.pos.length / 3;
  const head = Buffer.from(JSON.stringify({ note: 'tools/export/tools.cjs from the web game; read by scripts/ToolModels.cs', vertices: n, tools: res.tools }));
  const len = Buffer.alloc(4);
  len.writeUInt32LE(head.length);
  fs.mkdirSync(require('path').dirname(OUT), { recursive: true });
  fs.writeFileSync(OUT, zlib.gzipSync(Buffer.concat([len, head, Buffer.from(Float32Array.from(res.pos).buffer), Buffer.from(Int8Array.from(res.nrm).buffer), Buffer.from(Uint8Array.from(res.col).buffer)]), { level: 9 }));
  for (const [k, t] of Object.entries(res.tools)) console.log(k, JSON.stringify(t.tip), t.bottom.toFixed(3), t.parts.map((q) => `${q.name || '.'}:${q.count / 3}`).join(' '));
  console.log(fs.statSync(OUT).size, 'bytes');
})();
