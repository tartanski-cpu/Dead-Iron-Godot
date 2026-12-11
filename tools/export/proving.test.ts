import { it } from 'vitest';
import { writeFileSync, mkdirSync } from 'node:fs';
// The proving ground, exactly as the web game's simulation reads it, for the C# model's golden
// checks (tests/Golden). Run from the web repository (copy this file into its tests/ folder):
//   EXPORT_OUT=<godot repo>/data/proving npx vitest run tests/proving.test.ts
(globalThis as any).process.env.DEAD_IRON_PLACE = 'proving';
const OUT = process.env.EXPORT_OUT!;
it('exports the proving ground', async () => {
  const R = (await import('../src/world/region')).REGION;
  const T = await import('../src/sim/terrain');
  mkdirSync(OUT, { recursive: true });
  // Heights as 32-bit floats (what the game holds), softness as its own bytes, surface as bytes.
  writeFileSync(`${OUT}/heights.f32`, Buffer.from(new Float32Array(R.heights).buffer));
  writeFileSync(`${OUT}/softness.u8`, Buffer.from(new Uint8Array(R.softness).buffer));
  writeFileSync(`${OUT}/surface.u8`, Buffer.from(new Uint8Array(R.surface).buffer));
  writeFileSync(`${OUT}/ground.json`, JSON.stringify({
    place: R.id, sizeX: R.sizeX, sizeZ: R.sizeZ, cell: R.cell, nx: R.nx, nz: R.nz,
    softCell: R.softCell, softNx: R.softNx, softNz: R.softNz,
    obstacles: T.OBSTACLES.map((o: any) => [o.x, o.z, o.r]),
    anchors: R.anchors,
    tarns: R.tarns,
    start: R.start,
  }));
  console.log('proving', R.nx, R.nz, R.softNx, T.OBSTACLES.length, (R as any).fine ? 'FINE!' : 'no fine');
});
