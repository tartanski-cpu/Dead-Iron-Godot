// Exports where a place's rumoured wrecks may lie (the web game's sim/rumours.ts wreckSites, worked out from the
// ground: a scan too slow for the Quest's loading) to data/places/<id>/wrecks.json, and golden deals and tips for
// the C# port's check (tests/Golden --rumours) to tests/golden/rumours/<id>.json. Run for each place, from the web repository:
//   PLACE=rubicon GODOT=/path/to/dead-iron-godot npx vitest run --config .../wrecks.config.mjs
import { it } from 'vitest';
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
const PLACE = process.env.PLACE!;
const WEB = process.env.WEB ?? '/home/user/Dead-Iron';
const GODOT = process.env.GODOT ?? '/home/user/dead-iron-godot';
(globalThis as any).process.env.DEAD_IRON_PLACE = PLACE;

it(`exports ${PLACE}'s wreck sites`, async () => {
  const { CONFIG } = await import(`${WEB}/src/config`);
  // (Dealt with the kinds this game has.)
  (CONFIG.rumours as any).kinds = JSON.parse(readFileSync(`${GODOT}/data/rumours.json`, 'utf8')).kinds;
  const R = (await import(`${WEB}/src/world/region`)).REGION;
  const M = await import(`${WEB}/src/sim/rumours`);
  const { dealDecay } = await import(`${WEB}/src/sim/decay`);
  const { SPECS } = await import(`${WEB}/src/sim/specs`);
  const { groundHeight } = await import(`${WEB}/src/sim/terrain`);
  const sites = M.wreckSites();
  const r3 = (v: number) => Math.round(v * 1000) / 1000;
  // [x, z, yaw, setting (0 track, 1 trees, 2 open), room for a shed]. The yaw whole: it is only read, never matched.
  const rows = sites.map((s: any) => [s.x, s.z, r3(s.yaw), ['track', 'trees', 'open'].indexOf(s.setting), s.room ? 1 : 0]);
  writeFileSync(`${GODOT}/data/places/${R.id}/wrecks.json`, `{"sites":[\n${rows.map((r: any) => JSON.stringify(r)).join(',\n')}\n]}\n`);
  const B = R.barn ?? R.start;
  const games = [1, 7, 20261222, 987654321, 1234.5].map((seed) => ({
    seed,
    wrecks: !sites.length ? [] : M.dealSites(seed).map((d: any, n: number) => {
      // (As the web game's parkTrucks: her decay, then whether she lies on her side.)
      const W = CONFIG.rumours;
      const decay = dealDecay(Math.floor(d.r() * 1e9), d.what === 'project' ? W.ages.project : W.ages.donor);
      const rolled = d.what === 'donor' && d.r() < W.donorRolled;
      const t: any = { id: d.id, spec: d.kind, pos: [d.site.x, 0, d.site.z], quat: rolled ? [0, Math.SQRT1_2, Math.SQRT1_2, 0] : [0, 0, 0, 1], wreck: d.what, wreckAt: d.shed ? 'shed' : d.site.setting };
      const tip = M.tipFor(t, M.stream(Math.round(t.pos[0] * 31 + t.pos[2] * 17 + (n + 1) * 7919)));
      return { id: d.id, what: d.what, kind: d.kind, name: SPECS[d.kind].name, x: d.site.x, z: d.site.z, shed: d.shed, rolled, decay, rise: groundHeight(d.site.x, d.site.z) - groundHeight(B.x, B.z), tip };
    }),
  }));
  mkdirSync(`${GODOT}/tests/golden/rumours`, { recursive: true });
  writeFileSync(`${GODOT}/tests/golden/rumours/${R.id}.json`, JSON.stringify({ barn: [B.x, B.z], gaps: [1, 2, 3, 4, 5].map((n) => M.tipGap(n)), games }) + '\n');
  console.log(`${R.id}: ${sites.length} sites, ${rows.filter((r: any) => r[4]).length} with room for a shed, by a track ${rows.filter((r: any) => !r[3]).length}, in trees ${rows.filter((r: any) => r[3] === 1).length}`);
});
