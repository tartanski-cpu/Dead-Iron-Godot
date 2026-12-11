// What tools/export/truck.cjs takes of a truck beyond her body, wheels and the hand-worked controls:
// the moving parts the Godot side moves from her state, for EVERY kind (no names of kinds here):
//   - her dials' needles (ndl<i>) and the inclinometer's two silhouettes (inc<i>), each in its own frame;
//   - the warning lamps' places on her dash (drawn lit by scripts/Dials.cs);
//   - the cab light's lens (a control, type DomeLamp, scripts/CabLamp.cs), and where its light is;
//   - a cab that tips (CONFIG.truck.cabTilt): all that is the cab's (cab_<k>, in the frame on its hinge);
//   - a crane (CONFIG.truck.crane): its head that slews (crn_<k>), the jib (jib_<k>), its inner section
//     (jbi_<k>), the cable along it (jbc_<k>), the ram (jbr_<k>), the two stabiliser legs' beams and
//     jacks (lgb<s>_<k>, lgr<s>_<k>);
//   - the winch's hook (hok_<k>), drawn where the model has it.
// Any control on her (cab or outside) the main list did not take goes out too (xct<i> / xou<i>),
// so a kind's own buttons (a crane's box, a cab tilt button, a tyre inflation lever) come with her.
//
// Used by truck.cjs: `await require('./extras.cjs').install(page)` before its export; the page's
// export then calls window.__exportExtras({ THREE, rig, g, inv, ctlOf, taken }) once its own
// controls are named, and writes what it returns into <kind>.controls.json (`extras`, and the extra
// `controls` / `outside` entries). Read by scripts/TruckParts.cs, Dials.cs, CabLamp.cs.

async function install(page) {
  await page.evaluate(() => {
    window.__exportExtras = ({ THREE, rig, g, inv, ctlOf, taken }) => {
      const view = rig.view;
      const vv = (v) => [v.x, v.y, v.z].map((x) => +x.toFixed(6));
      const mat = (m) => m.elements.map((x) => +x.toFixed(6));
      // A node's place in her body's frame, as a column-major matrix.
      const rel = (o) => { o.updateWorldMatrix(true, false); return new THREE.Matrix4().multiplyMatrices(inv, o.matrixWorld); };
      // Every mesh under `o` goes out in `o`'s own frame, named <name>_<k> (unless something else has it already).
      const named = new Set();
      const take = (o, name) => {
        if (!o) return false;
        let any = false;
        o.traverse((m) => { if (m.isMesh && !ctlOf.has(m)) { ctlOf.set(m, { mv: o, name }); any = true; } });
        if (any) named.add(name);
        return any;
      };
      const extras = {};

      // ---- the dials ----
      const READS = ['oil', 'temp', 'volts', 'fuel', 'rpm', 'tyres'];
      const needles = view.needles ?? [];
      const dials = [];
      needles.forEach((n, i) => {
        const was = n.rotation.z;
        n.rotation.z = 0;
        const root = rel(n);
        n.rotation.z = was;
        n.updateMatrixWorld(true);
        if (take(n, `ndl${i}`)) dials.push({ mesh: `ndl${i}`, read: READS[i] ?? 'none', root: mat(root) });
      });
      (view.inclineShapes ?? []).forEach((s, i) => {
        const was = s.rotation.z;
        s.rotation.z = 0;
        const root = rel(s);
        s.rotation.z = was;
        s.updateMatrixWorld(true);
        if (take(s, `inc${i}`)) dials.push({ mesh: `inc${i}`, read: i === 0 ? 'roll' : 'pitch', root: mat(root) });
      });
      extras.dials = dials;
      // The warning lamps: each one's middle on the dash (her body's frame), the dash's face (out of it), radius.
      const W = view.W ?? null;
      const G = W?.cab?.gauges;
      const dialsMesh = view.dials;
      if (G && dialsMesh) {
        dialsMesh.updateWorldMatrix(true, false);
        const m = rel(dialsMesh);
        const n = new THREE.Vector3(0, 0, 1).transformDirection(m);
        extras.lamps = ['oil', 'temp', 'charge'].map((id, i) => ({ id, at: vv(new THREE.Vector3(G.x[i], G.lampU, 0.0105).applyMatrix4(m)), out: vv(n), radius: G.lampRadius }));
        // (The panel itself stays in her merged body: lit as the day lights it.)
      }

      // ---- any control the main list did not take (a crane's buttons, a cab tilt button, the cab light...) ----
      const done = new Set(taken);
      const movingOf = (c) => c.spinner ?? c.arm ?? c.bat ?? c.cap ?? c.knob ?? c.lens ?? c.leaf ?? c.lid ?? c.stick ?? c.handle;
      const entry = (c, mesh) => {
        const mv = movingOf(c);
        const o = c.o ?? {};
        return {
          id: c.id, mesh, type: c.constructor.name, channel: c.channel, label: c.label,
          root: mat(rel(c.root)),
          moving: { position: vv(mv.position), quaternion: [mv.quaternion.x, mv.quaternion.y, mv.quaternion.z, mv.quaternion.w].map((x) => +x.toFixed(6)) },
          grip: c.grip ? vv(c.grip.position) : null,
          radius: c.radius, maxAngle: c.maxAngle,
          length: c.length ?? o.length, planeAngle: c.planeAngle, depthAngle: c.depthAngle, slots: c.slots,
          notches: o.notches, home: o.home,
          mode: c.mode, size: c.size,
          handle: c.handle?.isVector3 ? vv(c.handle) : null, otherHandles: (c.otherHandles ?? []).map(vv), openAngle: c.openAngle ?? null,
          aside: c.aside ? vv(c.aside) : null, max: o.max ?? null, deskRate: o.deskRate ?? null, pull: c.pull ?? null,
        };
      };
      const visible = (o) => { for (let p = o; p; p = p.parent) { if (!p.visible) return false; if (p === g) return true; } return true; };
      const more = { controls: [], outside: [] };
      const lists = [['controls', view.controls ?? [], 'xct'], ['outside', view.outside ?? [], 'xou']];
      for (const [list, cs, pre] of lists) {
        cs.forEach((c) => {
          if (done.has(c) || !movingOf(c) || !visible(c.root)) return;
          const name = `${pre}${more[list].length}`;
          if (take(movingOf(c), name)) more[list].push(entry(c, name));
        });
      }

      // ---- the cab light: where its light comes from ----
      const dome = (view.controls ?? []).find((c) => c.id === 'dome');
      if (dome?.lens) extras.dome = { at: vv(new THREE.Vector3().setFromMatrixPosition(rel(dome.lens))) };

      // ---- a crane ----
      const spec = view.spec;
      if (view.jibTurn && spec?.crane) {
        const C = spec.crane;
        take(view.jib && view.jibInner ? view.jibInner : null, 'jbi');
        take(view.jibCable, 'jbc');
        take(view.ram, 'jbr');
        take(view.jib, 'jib');
        take(view.jibTurn, 'crn');
        const legs = (view.legs ?? []).map((l, s) => { take(l.beam, `lgb${s}`); take(l.ram, `lgr${s}`); return { root: mat(rel(l.root)) }; });
        const jibRest = view.jib.position;
        extras.crane = {
          // The slewing head's place (body frame) at slew 0, the jib's hinge in the head, the inner
          // section's and the cable's rest places along the jib, the ram's foot and its lug on the jib.
          turn: mat(new THREE.Matrix4().multiplyMatrices(inv, view.jibTurn.parent.matrixWorld).multiply(new THREE.Matrix4().setPosition(view.jibTurn.position))),
          jib: vv(jibRest),
          inner: view.jibInner ? vv(view.jibInner.position) : null,
          cable: view.jibCable ? vv(view.jibCable.position) : null,
          cableLength: C.length + 0.15,
          ramFoot: view.ram ? vv(view.ram.position) : null,
          ramAt: view.ramAt ? { along: view.ramAt.along, drop: view.ramAt.drop } : null,
          legs,
        };
      }

      // ---- a cab that tips: what is left of the cab's (its shell, glass, seats, dash) ----
      if (spec?.cabTilt && view.cabTip) {
        // (Its controls, needles and lamps are named above; they are told they ride it, `inCab`.)
        const was = view.cabTip.rotation.x;
        view.cabTip.rotation.x = 0;
        view.cabTip.updateMatrixWorld(true);
        take(view.cabTip, 'cab');
        const inCab = [];
        const isIn = (o) => { for (let p = o; p; p = p.parent) if (p === view.cabTip) return true; return false; };
        for (const [m, v] of ctlOf) if (v.name !== 'cab' && isIn(m) && !inCab.includes(v.name)) inCab.push(v.name);
        extras.cab = { hinge: mat(rel(view.cabTip)), inCab, deg: spec.cabTilt.deg, rate: spec.cabTilt.rate };
        view.cabTip.rotation.x = was;
        view.cabTip.updateMatrixWorld(true);
      }

      // ---- the winch's hook ----
      if (view.hook && !spec?.noWinch) {
        // (It hangs in the world, not on her: taken in its own frame, set at rest each frame by the Godot side.)
        view.hook.visible = true;
        take(view.hook, 'hok');
        extras.hook = { mesh: 'hok' };
      }
      return { ...more, extras };
    };
  });
}

module.exports = { install };
