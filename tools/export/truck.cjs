const { chromium } = require('/opt/node22/lib/node_modules/playwright');
const fs = require('fs');
// One kind of truck out of the web game, for the Godot port (port goal 7: a vehicle is data + model):
//   node tools/export/truck.cjs <kind>      (the web game's dev server on https://localhost:5173)
// writes $OUT (default /tmp/exp/out/<kind>.glb) and <kind>.controls.json beside it; copy both into data/.
// Her numbers are data/sim/vehicles/<kind>.json (the web repo's `npm run golden`, docs/port/).
const KIND = process.argv[2] ?? 'ranger';
const OUT = process.env.OUT ?? `/tmp/exp/out/${KIND}.glb`;
// The register places worked off and on by hand in the Godot port so far (sim/Loose.cs).
const PARTS_APART = ['starter', 'radiator', 'bonnetTop'];
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-certificate-errors'] });
  const p = await b.newPage({ ignoreHTTPSErrors: true, viewport: { width: 800, height: 600 } });
  p.on('console', (m) => { if (m.type() === 'error') console.log('console:', m.text().slice(0, 200)); });
  // (Another kind than the start truck stands beside her: ?with=<kind>.)
  const withKind = KIND === 'ranger' ? '' : `&with=${KIND}`;
  await p.goto(`https://localhost:5173/?solo=1&name=Tester&place=proving&fault=none&wear=0${withKind}`, { timeout: 120000 });
  await p.waitForFunction((k) => window.app && window.app.rigs && [...window.app.rigs.keys()].some((id) => window.app.state.trucks[id]?.spec === k), KIND, { timeout: 120000 });
  await p.waitForTimeout(3000);
  // A whole truck, shut: a start truck comes with the decay of a used one (her bonnet, a wing, the
  // mirror... off her) and her bonnet open. Only what every truck of her kind comes without stays off:
  // her add-ons and the parts left off every truck (the web game's goneAtStart, sim/parts.ts).
  await p.evaluate(async ([k, PARTS_APART]) => {
    const id = [...window.app.rigs.keys()].find((i) => window.app.state.trucks[i].spec === k);
    const st = window.app.state.trucks[id];
    const { placesOf } = await import('/src/sim/parts.ts');
    const { CONFIG } = await import('/src/config.ts');
    const keep = placesOf(k).filter((q) => q.addon || CONFIG.parts.leftOff.includes(q.id)).map((q) => q.id);
    // STAGE 5 step 3: the parts that come off by hand so far are drawn by the Godot side on their own
    // (prt<i>_<k>, below), so her body goes out without them.
    const apart = (window.__exportParts = placesOf(k).filter((q) => PARTS_APART.includes(q.id)).map((q) => q.id));
    st.gone = [...st.gone.filter((g) => keep.includes(g)), ...apart];
    st.bonnet = [false, false];
    // (Her doors and tail door shut too: a start truck may stand with them open.)
    if (Array.isArray(st.doors)) st.doors = st.doors.map(() => false);
    if ('gate' in st) st.gate = false;
    if (st.bonnetUp) st.bonnetUp = [false, false];
  }, [KIND, PARTS_APART]);
  await p.waitForTimeout(2500);
  // The moving parts every kind may have beyond these (dials, cab light, a cab that tips, a crane, the hook): extras.cjs.
  await require('./extras.cjs').install(p);
  const out = await p.evaluate(async (KIND) => {
    const { GLTFExporter } = await import('/node_modules/.vite/deps/three_examples_jsm_exporters_GLTFExporter__js.js').catch(() => import('/@id/three/examples/jsm/exporters/GLTFExporter.js'));
    const rigId = [...window.app.rigs.keys()].find((i) => window.app.state.trucks[i].spec === KIND);
    const rig = window.app.rigs.get(rigId);
    const g = rig.view.group;
    // Her near shape in all its parts (not the far bake, not the web game's own merge): the Godot
    // side merges it its own way (scripts/TruckMerge.cs).
    rig.view.setFar(false, window.app.state.trucks[rig.id]);
    rig.view.mergeNear(false, false, performance.now() / 1000);
    const info = { id: rig.id, children: 0, meshes: 0, tris: 0 };
    g.traverse((o) => { if (o.isMesh && o.visible) { info.meshes++; const gg = o.geometry; info.tris += (gg.index ? gg.index.count : gg.attributes.position.count) / 3; } });
    // Only what a plain lit material needs: positions, normals, uv, colours. The web game's own
    // shader attributes (ink, paint, rust boxes) and shader materials stay behind.
    const THREE = await import('/@id/three');
    const copy = new THREE.Group();
    const mats = new Map();
    // The web game's own merged meshes are left out; the parts they stand for (on its hidden layer) go in.
    const mergedOut = new Set(rig.view.merge?.meshes ?? []);
    g.updateMatrixWorld(true);
    const inv = g.matrixWorld.clone().invert();
    // Her wheels (stage 2): each tyre's meshes go out on their own, named wheel<n>, in the tyre's own
    // frame, so the Godot side can hang, steer and turn them as the model says. All else is her body,
    // in her group's frame (origin at her centre of mass, as the model's position).
    const tyres = rig.view.tyres ?? [];
    const wheelOf = (o) => { for (let p = o; p && p !== g; p = p.parent) { const k = tyres.indexOf(p); if (k >= 0) return k; } return -1; };
    info.wheels = tyres.length;
    const named = [];
    // The cab's controls worked by hand (scripts/Controls.cs): each one's MOVING part (the wheel's
    // spinner, a lever's arm, a switch's bat, a button's cap, a knob) goes out on its own, named
    // ctl<i>_<k>, in that part's own frame; what stands still (a switch's plate, a knob's bezel)
    // stays in her body. Where each control is and how it works goes in <out>.controls.json.
    // (Named by number, ctl<i>_<k>: Godot's importer reads "_wheel" in a name as a vehicle wheel.)
    const CTL_IDS = ['wheel', 'gear', 'range', 'fourWD', 'diffLock', 'handbrake', 'handThrottle', 'winch', 'master', 'lights', 'starter', 'stop', 'leverL', 'leverR'];
    const ctls = (rig.view.controls ?? []).filter((c) => CTL_IDS.includes(c.id));
    const ctlOf = new Map();
    const movingOf = (c) => c.spinner ?? c.arm ?? c.bat ?? c.cap ?? c.knob;
    ctls.forEach((c, i) => {
      const mv = movingOf(c);
      mv.traverse((o) => { if (o.isMesh) ctlOf.set(o, { c, mv, name: `ctl${i}` }); });
    });
    // STAGE 5 (find and fix): what is worked by hand OUTSIDE her, on foot (the web game's
    // TruckView.outside): the bonnet's side panels, the battery locker's lid, the three caps, the
    // priming and stop levers, the dipstick and the drain tap. Each one's moving part (a panel's
    // leaf, a cap's lid, a lever's arm, the dipstick's blade, the tap's handle) goes out on its
    // own, named liv<i>_<k>, as the cab's are; how each works goes in <out>.controls.json's
    // `outside`. (The bonnet's fold about its centre hinge is not taken yet: its side panels only.)
    const vv = (v) => [v.x, v.y, v.z].map((x) => +x.toFixed(6));
    const OUT_IDS = ['bonnetLeft', 'bonnetRight', 'bonnetLid', 'winchBox-hoistIn', 'winchBox-hoistOut', 'spade', 'gate', 'locker', 'fuelCap', 'radCap', 'oilCap', 'primer', 'stopLever', 'dipstick', 'drainTap'];
    // (Not one hidden on her kind: a petrol engine's diesel stop lever is in her drawing but never shown.)
    const shown = (o) => { for (let q = o; q; q = q.parent) { if (!q.visible) return false; if (q === g) return true; } return true; };
    const outs = (rig.view.outside ?? []).filter((c) => OUT_IDS.includes(c.id) && shown(c.root));
    const outMoving = (c) => c.leaf ?? c.lid ?? c.arm ?? c.stick ?? c.handle ?? c.cap;
    // (The dipstick's oil film is drawn by the Godot side: its length is the oil in her sump.)
    const skip = new Set(outs.filter((c) => c.oil).map((c) => c.oil));
    outs.forEach((c, i) => {
      const mv = outMoving(c);
      mv.traverse((o) => { if (o.isMesh && !skip.has(o)) ctlOf.set(o, { c, mv, name: `liv${i}` }); });
    });
    // The readouts that change (the liquid in each neck, the glass bowl's layers, what runs out of
    // the bleed screw and the tap) are drawn by the Godot side from the places below: not taken.
    for (const o of rig.view.live?.small ?? []) o.traverse((m) => { if (m.isMesh) { const mt = Array.isArray(m.material) ? m.material[0] : m.material; if (mt?.transparent || mt?.isMeshBasicMaterial) skip.add(m); } });
    const designTo = new THREE.Matrix4().multiplyMatrices(inv, rig.view.art.matrixWorld);
    const at = (p) => p == null ? null : vv(new THREE.Vector3(p[0], p[1], p[2]).applyMatrix4(designTo));
    const { worksOf } = await import('/src/view/truck/works.ts');
    const W = worksOf(KIND);
    const E = W.engine ?? {};
    const places = { filler: at(W.filler), radiatorCap: at(E.radiatorCap), oilFiller: at(E.oilFiller), bleedScrew: at(E.bleedScrew), bowl: at(E.bowl), radiatorFoot: at(E.radiatorFoot), designToBody: at([0, 0, 0]) };
    const outside = outs.map((c, i) => {
      const mv = outMoving(c);
      const root = new THREE.Matrix4().multiplyMatrices(inv, c.root.matrixWorld);
      const o = c.o ?? {};
      return {
        id: c.id, mesh: `liv${i}`, type: c.constructor.name, channel: c.channel, label: c.label,
        root: root.elements.map((x) => +x.toFixed(6)),
        moving: { position: vv(mv.position), quaternion: [mv.quaternion.x, mv.quaternion.y, mv.quaternion.z, mv.quaternion.w].map((x) => +x.toFixed(6)) },
        handle: c.handle?.isVector3 ? vv(c.handle) : null, otherHandles: (c.otherHandles ?? []).map(vv), openAngle: c.openAngle ?? null,
        aside: c.aside ? vv(c.aside) : null,
        length: o.length ?? null, max: o.max ?? null, deskRate: o.deskRate ?? null, pull: c.pull ?? null,
      };
    });
    // Parts of her that move as one by the model's state, not by a hand (the Brock's spade, a crane's
    // slewing head and jib...): each of these TruckView fields, where she has it, goes out as
    // mov<field>_<k> in the group's own frame, its rest place in her body's frame under `movers`.
    // A control on one (a crane box's buttons) stays a control. A new kind's moving group: its field here.
    const MOVER_FIELDS = ['spade', 'aFrame'];
    const movers = {};
    const movOf = new Map();
    // (A crane's head and jib and a cab that tips: the Drover's tools/export/extras.cjs, to come.)
    for (const f of MOVER_FIELDS) {
      const grp = rig.view[f];
      if (!grp?.isObject3D) continue;
      const root = new THREE.Matrix4().multiplyMatrices(inv, grp.matrixWorld);
      movers[f] = { mesh: `mov${f}`, root: root.elements.map((x) => +x.toFixed(6)) };
      grp.traverse((o) => { if (o.isMesh && !ctlOf.has(o) && !movOf.has(o)) movOf.set(o, { grp, name: `mov${f}` }); });
    }
    const ctlNamed = {};
    const v3 = (v) => [v.x, v.y, v.z].map((x) => +x.toFixed(6));
    // (extras.cjs: after the lists above, so what they name stays theirs.)
    if (rig.view.hook) g.add(rig.view.hook);
    const more = window.__exportExtras ? window.__exportExtras({ THREE, rig, g, inv, ctlOf, taken: [...ctls, ...outs] }) : { controls: [], outside: [], extras: {} };
    const controls = ctls.map((c, i) => {
      const mv = movingOf(c);
      const root = new THREE.Matrix4().multiplyMatrices(inv, c.root.matrixWorld);
      const o = c.o ?? {};
      return {
        id: c.id, mesh: `ctl${i}`, type: c.constructor.name, channel: c.channel, label: c.label,
        root: root.elements.map((x) => +x.toFixed(6)),
        moving: { position: v3(mv.position), quaternion: [mv.quaternion.x, mv.quaternion.y, mv.quaternion.z, mv.quaternion.w].map((x) => +x.toFixed(6)) },
        grip: c.grip ? v3(c.grip.position) : null,
        radius: c.radius, maxAngle: c.maxAngle,
        length: c.length ?? o.length, planeAngle: c.planeAngle, depthAngle: c.depthAngle, slots: c.slots,
        notches: o.notches, home: o.home,
        mode: c.mode, size: c.size, side: c.side,
      };
    });
    info.controls = controls.length;
    // Her recovery kit stowed on her hangs in her group (the web game's app/kitHands.ts, each piece marked `userData.stowKey`), but the Godot side draws
    // it itself (scripts/BarnKit.cs, StrapHands.cs, RopeHands.cs ...), taken off her and put back: none of it goes
    // out in her body (only its holders, which are hers). Hidden here, just before the export's walk (with no wait between: the game's frames would show them again).
    let kitHidden = 0;
    g.traverse((o) => { if (o.userData.stowKey !== undefined && o.visible) { o.visible = false; kitHidden++; } });
    info.kitHidden = kitHidden;
    const seen = (o) => { for (let p = o; p; p = p.parent) { if (!p.visible) return false; if (p === g) return true; } return true; };
    g.traverse((o) => {
      // (Not the web game's own merged copies either, `userData.merged`, nor the cel look's ink twins, `userData.inkTwin`: her parts
      // go out instead. Taking them drew her parts twice over, a second steering wheel standing still behind the one that turns.)
      if (!o.isMesh || o.isInstancedMesh || !seen(o) || skip.has(o) || mergedOut.has(o) || o.userData.merged || o.userData.inkTwin || o.parent?.userData.merged) return;
      // (Not the controls' unseen grab shapes: drawn with no colour, or not at all.)
      const m0 = Array.isArray(o.material) ? o.material[0] : o.material;
      if (!m0 || m0.visible === false || m0.colorWrite === false || (m0.transparent && m0.opacity === 0)) { info.unseen = (info.unseen ?? 0) + 1; return; }
      const geo = o.geometry.clone();
      for (const k of Object.keys(geo.attributes)) if (!['position', 'normal', 'uv', 'color'].includes(k)) geo.deleteAttribute(k);
      geo.morphAttributes = {};
      const src = Array.isArray(o.material) ? o.material[0] : o.material;
      if (!mats.has(src)) {
        const c = src.color ?? src.uniforms?.diffuse?.value ?? src.uniforms?.color?.value ?? new THREE.Color(0.32, 0.36, 0.24);
        mats.set(src, new THREE.MeshStandardMaterial({ color: c.isColor ? c.clone() : new THREE.Color(0.32, 0.36, 0.24), roughness: src.roughness ?? 0.8, metalness: src.metalness ?? 0, vertexColors: !!geo.attributes.color, transparent: !!src.transparent, opacity: src.opacity ?? 1, map: src.map && src.map.image && !src.map.isDataArrayTexture ? src.map : null }));
      }
      // Her place on the truck baked into the points; a mirrored piece (a left wheel) has its
      // triangles turned back round so they still face out.
      const wk = wheelOf(o);
      const ctl = ctlOf.get(o);
      const mov = ctl ? null : movOf.get(o);
      const mm = new THREE.Matrix4().multiplyMatrices(ctl ? ctl.mv.matrixWorld.clone().invert() : mov ? mov.grp.matrixWorld.clone().invert() : wk >= 0 ? tyres[wk].matrixWorld.clone().invert() : inv, o.matrixWorld);
      geo.applyMatrix4(mm);
      if (mm.determinant() < 0) {
        if (!geo.index) geo.setIndex([...Array(geo.attributes.position.count).keys()]);
        const ix = geo.index.array.slice();
        for (let i = 0; i < ix.length; i += 3) { const t = ix[i + 1]; ix[i + 1] = ix[i + 2]; ix[i + 2] = t; }
        geo.setIndex(new THREE.BufferAttribute(ix, 1));
      }
      const mesh = new THREE.Mesh(geo, mats.get(src));
      // (Unique names, wheel<n>_<k>: an importer renames repeated ones its own way.)
      mesh.name = ctl ? `${ctl.name}_${(ctlNamed[ctl.name] = (ctlNamed[ctl.name] ?? -1) + 1)}` : mov ? `${mov.name}_${(ctlNamed[mov.name] = (ctlNamed[mov.name] ?? -1) + 1)}` : wk >= 0 ? `wheel${wk}_${(named[wk] = (named[wk] ?? -1) + 1)}` : 'body';
      copy.add(mesh);
    });
    // The parts apart (stage 5 step 3): each one's shape as the web game draws it loose (partShape:
    // her drawing's pieces named for it, merged, with its grip at the origin), named prt<i>_0; its grip
    // in her body's frame goes in <out>.controls.json's `parts`.
    const { partShape } = await import('/src/view/partsView.ts');
    const partMat = new Map();
    const parts = (window.__exportParts ?? []).map((pid, i) => {
      const src = partShape(KIND, pid);
      if (!src) return null;
      const geo = src.clone();
      for (const k of Object.keys(geo.attributes)) if (!['position', 'normal', 'uv', 'color'].includes(k)) geo.deleteAttribute(k);
      geo.morphAttributes = {};
      geo.clearGroups();
      const vc = !!geo.attributes.color;
      if (!partMat.has(vc)) partMat.set(vc, new THREE.MeshStandardMaterial({ color: vc ? 0xffffff : 0x525c3d, roughness: 0.8, vertexColors: vc }));
      const mesh = new THREE.Mesh(geo, partMat.get(vc));
      mesh.name = `prt${i}_0`;
      copy.add(mesh);
      return { id: pid, mesh: `prt${i}` };
    }).filter(Boolean);
    info.parts = parts.map((q) => q.id);
    info.exported = copy.children.length; info.hiddenLayer = 0; g.traverse((o) => { if (o.isMesh && seen(o) && !o.layers.test(new THREE.Layers())) info.hiddenLayer++; });
    const glb = await new GLTFExporter().parseAsync(copy, { binary: true, onlyVisible: true });
    info.kind = KIND;
    info.movers = Object.keys(movers);
    return { info, parts, controls: [...controls, ...more.controls], outside: [...outside, ...more.outside], places, movers, extras: more.extras, b64: btoa(Array.from(new Uint8Array(glb), (c) => String.fromCharCode(c)).join('')) };
  }, KIND);
  fs.writeFileSync(OUT, Buffer.from(out.b64, 'base64'));
  fs.writeFileSync(OUT.replace(/\.glb$/, '.controls.json'), JSON.stringify({ note: 'The cab controls worked by hand: tools/export/truck.cjs, read by scripts/Controls.cs. root: the control\'s place in her frame (centre of mass), column-major; moving: its moving part\'s rest place in the control.', controls: out.controls, outside: out.outside, places: out.places, movers: out.movers, parts: out.parts, extras: out.extras }, null, 1));
  console.log(JSON.stringify(out.info));
  await b.close();
})();
