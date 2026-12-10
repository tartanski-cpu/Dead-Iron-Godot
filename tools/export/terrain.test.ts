import { it } from 'vitest';
import { writeFileSync, mkdirSync } from 'node:fs';
(globalThis as any).process.env.DEAD_IRON_PLACE = 'rubicon';
const OUT = process.env.EXPORT_OUT!;
it('exports a chunk of the Rubicon', async () => {
  const T = await import('/home/user/Dead-Iron/src/sim/terrain');
  const R = (await import('/home/user/Dead-Iron/src/world/region')).REGION;
  mkdirSync(OUT, { recursive: true });
  const cx = Number(process.env.CX), cz = Number(process.env.CZ);
  // Near: 1024 m square at 1 m (1025 points a side). Far: 4096 m at 8 m (513 a side).
  const grid = (size: number, step: number) => {
    const n = size / step + 1;
    const h = new Float32Array(n * n);
    const g = new Uint8Array(n * n * 2);
    for (let r = 0; r < n; r++) for (let c = 0; c < n; c++) {
      const x = cx - size / 2 + c * step, z = cz - size / 2 + r * step;
      const i = r * n + c;
      h[i] = T.surveyHeight(x, z);
      g[i * 2] = Math.round(Math.min(1, Math.max(0, T.softnessAt(x, z))) * 255);
      g[i * 2 + 1] = T.surfaceAt(x, z);
    }
    let lo = Infinity, hi = -Infinity;
    for (const v of h) { if (v < lo) lo = v; if (v > hi) hi = v; }
    const q = new Uint16Array(n * n);
    for (let i = 0; i < h.length; i++) q[i] = Math.round(((h[i] - lo) / (hi - lo)) * 65535);
    return { n, lo, hi, q, g };
  };
  const near = grid(1024, 1), far = grid(4096, 8);
  writeFileSync(`${OUT}/near_h.r16`, Buffer.from(near.q.buffer));
  writeFileSync(`${OUT}/near_ground.rg8`, Buffer.from(near.g.buffer));
  writeFileSync(`${OUT}/far_h.r16`, Buffer.from(far.q.buffer));
  const trees = R.trees.filter(([x, z]) => Math.abs(x - cx) < 2048 && Math.abs(z - cz) < 2048)
    .map(([x, z, s, hab]) => [+(x - cx).toFixed(2), +T.surveyHeight(x, z).toFixed(2), +(z - cz).toFixed(2), s, hab ?? 1]);
  writeFileSync(`${OUT}/chunk.json`, JSON.stringify({
    place: R.id, name: R.name, centre: [cx, cz],
    near: { size: 1024, step: 1, n: near.n, lo: near.lo, hi: near.hi },
    far: { size: 4096, step: 8, n: far.n, lo: far.lo, hi: far.hi },
    surfaces: '0 grass, 1 track, 2 gravel/rock, 3 other (game surfaceAt)',
    start: [R.start.x - cx, T.surveyHeight(R.start.x, R.start.z), R.start.z - cz, R.start.yaw],
    trees,
    route: (R.route ?? []).filter(([x, z]) => Math.abs(x - cx) < 2048 && Math.abs(z - cz) < 2048).map(([x, z]) => [+(x - cx).toFixed(1), +T.surveyHeight(x, z).toFixed(2), +(z - cz).toFixed(1)]),
  }));
  console.log('near', near.lo, near.hi, 'far', far.lo, far.hi, 'trees', trees.length);
}, 600000);
