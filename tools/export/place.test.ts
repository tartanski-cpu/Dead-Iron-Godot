// Exports a whole place of the web game, as its page makes it, for the Godot port (data/places/<id>/).
// Run with a vitest config whose root is the web repository (tools/export/place.config.mjs):
//   PLACE=rubicon EXPORT_OUT=/path/to/dead-iron-godot/data/places npx vitest run --config .../place.config.mjs
// Writes place.json (everything that is lines, points and numbers) and gzipped binary grids:
//   heights.d16.gzdata  the grid's heights (nx * nz, row by row from -z: the web's REGION.heights), as centimetre steps
//   fine.d16.gzdata     the fine squares' heights the same way, one square after another in the order of place.json fine.list
//   soft.u8.gzdata      softness 0..255 (softNx * softNz); surface.u8.gzdata the surface on the same grid
//   plants.u8.gzdata    the plant mask's bits (as the web's REGION.plantMask.bits), when the place has one
//   trees.f32.gzdata    each tree x, z, size, habitat, kind; trees.json the kinds' shapes; bushes.f32.gzdata each bush x, z, size, kind
import { it } from 'vitest';
import { writeFileSync, mkdirSync } from 'node:fs';
import { gzipSync } from 'node:zlib';
const PLACE = process.env.PLACE!;
const WEB = process.env.WEB ?? '/home/user/Dead-Iron';
(globalThis as any).process.env.DEAD_IRON_PLACE = PLACE;

it(`exports ${PLACE}`, async () => {
  const R = (await import(`${WEB}/src/world/region`)).REGION;
  const { CONFIG } = await import(`${WEB}/src/config`);
  const T = await import(`${WEB}/src/sim/terrain`);
  const B = await import(`${WEB}/src/sim/boulders`);
  const L = await import(`${WEB}/src/sim/logs`);
  const OUT = `${process.env.EXPORT_OUT}/${R.id}`;
  mkdirSync(OUT, { recursive: true });
  // (".gzdata", not ".gz": Android's packaging unzips and renames .gz files in an APK, so the Quest could not find them.)
  const gz = (name: string, a: ArrayBufferView) => writeFileSync(`${OUT}/${name}.gzdata`, gzipSync(Buffer.from(a.buffer, a.byteOffset, a.byteLength), { level: 9 }));
  const r2 = (v: number) => Math.round(v * 100) / 100;
  const line = (pts: [number, number][]) => pts.map(([x, z]) => [r2(x), r2(z)]);

  // Heights in whole centimetres, each the step from the point before it along its row (a row's first
  // from the first of the row before): small numbers, so they pack small. Undone by PlaceData.cs.
  // (The first point's step is from `base` cm, kept in place.json.)
  const deltas = (h: Float32Array, nx: number, base: number): Int16Array => {
    const d = new Int16Array(h.length);
    for (let i = 0; i < h.length; i++) {
      const prev = i === 0 ? base : i % nx === 0 ? Math.round(h[i - nx] * 100) : Math.round(h[i - 1] * 100);
      const v = Math.round(h[i] * 100) - prev;
      if (v > 32767 || v < -32768) throw new Error(`height step too big at ${i}`);
      d[i] = v;
    }
    return d;
  };
  const base = Math.round(R.heights[0] * 100);
  gz('heights.d16', deltas(R.heights, R.nx, base));
  let fine: any = null;
  let bases: number[] = [];
  if (R.fine) {
    const list: number[] = [];
    const parts: Float32Array[] = [];
    R.fine.tiles.forEach((t: Float32Array | null, i: number) => { if (t) { list.push(i); parts.push(t); } });
    const side = Math.round(Math.sqrt(parts[0]?.length ?? 1));
    const all = new Int16Array(parts.reduce((s, p) => s + p.length, 0));
    let o = 0;
    for (const p of parts) { bases.push(Math.round(p[0] * 100)); all.set(deltas(p, side, bases[bases.length - 1]), o); o += p.length; }
    gz('fine.d16', all);
    fine = { cell: R.fine.cell, tile: R.fine.tile, across: R.fine.across, count: R.fine.tiles.length, list, bases };
  }
  gz('soft.u8', R.softness);
  gz('surface.u8', R.surface);
  if (R.plantMask) gz('plants.u8', R.plantMask.bits);
  // Each tree: x, z, size, habitat, and its kind (an index into treeKinds below), as the web game's
  // view/treeField.ts picks it (a hash of its place, by its habitat's mix); the kinds' shapes are the
  // web game's own (its 'simple' and 'far' shapes, colours in the points).
  const TF = await import(`${WEB}/src/view/treeField.ts`);
  const trees = new Float32Array(R.trees.length * 5);
  const used = new Set<number>();
  const mixes: Record<number, number[]> = {};
  R.trees.forEach(([x, z, s, h]: number[], i: number) => {
    const hab = h ?? 1;
    const k = TF.kindAt(x, z, (mixes[hab] ??= TF.kindMix(hab)));
    used.add(k);
    trees.set([x, z, s, hab, k], i * 5);
  });
  gz('trees.f32', trees);
  const flat = (g: any) => {
    const n = g.index ? g.toNonIndexed() : g;
    const a = (name: string) => n.getAttribute(name) ? Array.from(n.getAttribute(name).array as Float32Array, (v: number) => Math.round(v * 1000) / 1000) : null;
    return { pos: a('position'), nor: a('normal'), col: a('color') };
  };
  const treeKinds = TF.KINDS.map((k: string, i: number) => {
    if (!used.has(i)) return { name: k };
    const [, simple, far] = TF.treeShapes(k);
    return { name: k, simple: flat(simple), far: flat(far) };
  });
  writeFileSync(`${OUT}/trees.json`, JSON.stringify({ kinds: treeKinds }));
  const bushes = new Float32Array(R.bushes.length * 4);
  R.bushes.forEach(([x, z, s, k]: number[], i: number) => bushes.set([x, z, s, k], i * 4));
  gz('bushes.f32', bushes);

  // The rock gardens' stones and slabs (sim/boulders.ts: made from the route, the same every game).
  B.makeBoulders();
  const boulders = B.BX.map((x: number, i: number) => [r2(x), r2(B.BY[i]), r2(B.BZ[i]), r2(B.BR[i])]);
  const slabs = B.SX.map((x: number, i: number) => ({ x: r2(x), z: r2(B.SZ[i]), c: B.SC[i], s: B.SS[i], a: B.SA[i], b: B.SB[i], t: B.ST[i], gx: B.SGX[i], gz: B.SGZ[i], e: B.SE[i], cr: B.SCR[i], d: B.SD[i], bot: (B as any).SBOT?.[i] }));
  // A game's fallen trees as game number 1 deals them (sim/logs.ts: each game deals its own).
  const logs = Object.values(L.dealLogs(1).logs);

  const meta = {
    id: R.id, name: R.name, credits: R.credits,
    sizeX: R.sizeX, sizeZ: R.sizeZ, cell: R.cell, nx: R.nx, nz: R.nz, base, fine,
    softCell: R.softCell, softNx: R.softNx, softNz: R.softNz, bareSoft: R.bareSoft,
    plantMask: R.plantMask ? { cell: R.plantMask.cell, nx: R.plantMask.nx, nz: R.plantMask.nz } : null,
    seaLevel: R.seaLevel, datum: R.datum ?? null,
    start: R.start, bench: R.bench, barn: R.barn ?? null, shed: R.shed, finish: R.finish,
    route: line(R.route ?? []),
    ways: (R.ways ?? []).map(line), trails: (R.trails ?? []).map((t: any) => ({ ...t, pts: line(t.pts) })),
    footpaths: (R.footpaths ?? []).map(line),
    streams: R.streams.map((s: any) => ({ ...s, pts: line(s.pts) })),
    lakes: (R.lakes ?? []).map((l: any) => ({ y: l.y, rings: l.rings.map(line) })),
    tarns: R.tarns, fords: R.fords ?? [], bridges: R.bridges ?? [],
    rocks: R.rocks, buildings: R.buildings, names: R.names ?? [], places: R.places,
    anchors: R.anchors, gates: R.gates, signs: R.signs,
    boulders, slabs, logs,
    colours: CONFIG.terrain.colours, scenery: Object.fromEntries(['treeMix', 'forestMix', 'scrubMix', 'flatRoofs', 'walls', 'stone', 'slate', 'wood', 'tin', 'steel', 'door', 'slab', 'spoil', 'bush', 'bushFlower', 'reed', 'plinth'].map((k) => [k, (CONFIG.scenery as any)[k] ?? null])),
    barnSize: { width: CONFIG.made.barn.width, depth: CONFIG.made.barn.depth, eaves: CONFIG.made.barn.eaves, ridge: CONFIG.made.barn.ridge },
    water: { look: (CONFIG as any).waterLook ?? null },
    cover: CONFIG.weather.cover,
    clutter: CONFIG.terrain.clutter,
    rockGardens: { mu: CONFIG.rockGardens.mu, deepest: CONFIG.rockGardens.deepest },
    fallen: { barkMu: CONFIG.fallen.barkMu, camber: CONFIG.fallen.camber, postGap: CONFIG.fallen.postGap },
    trackTex: { track: CONFIG.terrain.trackTex, verge: CONFIG.terrain.vergeTex },
    plantAnchorSize: CONFIG.scenery.plantAnchorSize, plantTrunk: CONFIG.scenery.plantTrunk,
  };
  writeFileSync(`${OUT}/place.json`, JSON.stringify(meta));
  console.log(R.id, R.nx, R.nz, R.cell, 'fine', fine?.list.length ?? 0, 'trees', R.trees.length, 'boulders', boulders.length, 'logs', logs.length);
  void T;
}, 600000);
