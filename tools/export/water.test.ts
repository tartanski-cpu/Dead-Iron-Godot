import { it } from 'vitest';
import { writeFileSync, mkdirSync } from 'node:fs';
// The place's water (its lakes and rivers as the web game lays them, sim/water.ts's data), the
// ripple and foam picture (view/waterShade.ts), and spot checks of waterAt, for the Godot port's
// sim/Water.cs and scripts/Water.cs. Run from the web repository (copy this file into tests/):
//   EXPORT_OUT=<godot repo>/data CX=-3500 CZ=2650 npx vitest run tests/water.test.ts
// writes data/rubicon/water.json (the stage 1 square: its water within 2.1 km of CX, CZ);
//   EXPORT_OUT=<godot repo>/data PLACE=<id> CX=<Ox> CZ=<Oz> WHOLE=1 npx vitest run tests/water.test.ts
// writes data/places/<id>/water.json (a whole place, in its scene's frame: CX, CZ are its Ox, Oz, scripts/Place.cs).
const PLACE = process.env.PLACE ?? 'rubicon';
const WHOLE = process.env.WHOLE === '1';
(globalThis as any).process.env.DEAD_IRON_PLACE = PLACE;
const OUT = process.env.EXPORT_OUT!;
it('exports the water', async () => {
  const THREE = await import('three');
  const R = (await import('../src/world/region')).REGION;
  const T = await import('../src/sim/terrain');
  const W = await import('../src/sim/water');
  const { ripples } = await import('../src/view/waterShade');
  const cx = Number(process.env.CX), cz = Number(process.env.CZ);
  const REACH = WHOLE ? 1e9 : 2100;
  const near = (x: number, z: number) => Math.abs(x - cx) < REACH && Math.abs(z - cz) < REACH;
  const r2 = (v: number) => Math.round(v * 100) / 100;
  const r3 = (v: number) => Math.round(v * 1000) / 1000;
  const streams = R.streams
    .filter((s) => s.pts.some(([x, z]) => near(x, z)))
    .map((s) => ({
      pts: s.pts.map(([x, z]) => [r2(x - cx), r2(z - cz)]),
      width: s.width,
      surface: s.surface?.map(r3) ?? null,
      // (Where the place gives none: the ground at the line plus BURN_SURFACE, as sim/water.ts.)
      level: s.pts.map(([x, z], k) => r3(s.surface?.[k] ?? T.groundHeight(x, z) + W.BURN_SURFACE)),
      current: s.current ?? 0,
    }));
  const HX = R.sizeX / 2, HZ = R.sizeZ / 2;
  const lakes = (R.lakes ?? [])
    .filter((L) => L.rings[0].some(([x, z]) => near(x, z)))
    .map((L) => {
      const ring = (r: [number, number][]) => r.map(([x, z]) => new THREE.Vector2(x, z));
      const [shore, ...islands] = L.rings;
      const verts: number[] = [];
      for (const r of L.rings) for (const [x, z] of r) verts.push(r2(x - cx), r2(z - cz));
      const tris: number[] = [];
      for (const [a, b, c] of THREE.ShapeUtils.triangulateShape(ring(shore), islands.map(ring))) tris.push(a, c, b);
      return {
        y: r3(L.y),
        // Its grid mask (sim/water.ts inLake: by the nearest grid point), local to the square.
        x0: r3(L.c0 * R.cell - HX - cx), z0: r3(L.r0 * R.cell - HZ - cz), cell: R.cell, w: L.w, h: L.h,
        mask: Array.from(L.mask).join(''),
        verts, tris,
      };
    });
  // Spot checks: waterAt over the near square every 4 m where there is water, and a few where there is not.
  const checks: number[][] = [];
  let dry = 0;
  for (let z = -510; z <= 510; z += 4) for (let x = -510; x <= 510; x += 4) {
    const w = W.waterAt(cx + x, cz + z);
    if (w) checks.push([x, z, r3(w.surface), r3(w.depth), r3(w.current[0]), r3(w.current[1])]);
    else if ((x * 7 + z * 13) % 1000 === 0 && dry++ < 200) checks.push([x, z]);
  }
  mkdirSync(`${OUT}/water`, { recursive: true });
  writeFileSync(WHOLE ? `${OUT}/places/${PLACE}/water.json` : `${OUT}/rubicon/water.json`, JSON.stringify({ place: R.id, centre: [cx, cz], sea: R.seaLevel === null ? null : R.seaLevel, burnSurface: W.BURN_SURFACE, streams, lakes, checks }));
  const tex = ripples();
  writeFileSync(`${OUT}/water/ripples.rgba`, Buffer.from((tex.image.data as Uint8Array).buffer));
  console.log('streams', streams.length, 'lakes', lakes.length, 'checks', checks.length, 'wet', checks.filter((c) => c.length > 2).length, 'tex', tex.image.width);
}, 600000);
