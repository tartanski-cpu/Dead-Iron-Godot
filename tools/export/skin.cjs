// A kind's SKIN for the Godot port (docs/RESTORE.md): every painted piece of her, in ONE mesh, each
// point knowing which PLACE of the parts register it belongs to and which hinge it turns on, so that
// parts come off, doors open, rust and restoration work are all drawn without a draw call more.
// Used by truck.cjs: `await require('./skin.cjs').install(page)`, then window.__exportSkin(...) in its
// export, which says what meshes it took (left out of the glb). Written to $OUT's folder as
// <kind>.skin.gzdata: gzip of [u32 header length][JSON header][arrays], read by scripts/TruckSkin.cs.
//
// Everything is in her DESIGN frame, shut and at rest. Places: 0 her shell (the painted metal of her
// that never comes off, sim/restore.ts SHELL), 1..n the register's places in order, n + 1 all the rest.
// Per vertex: position f32x3, normal i8x3 + hinge u8, colour sRGB u8x3 + paint u8 (the paint's number,
// +128 on a sheet that may rust through), rustBox f32x4 (view/geometry.ts), place u8.

async function install(page) {
  await page.evaluate(() => {
    window.__exportSkin = async ({ THREE, KIND, rig, hinged, skip }) => {
      const view = rig.view;
      const { placesOf } = await import('/src/sim/parts.ts');
      const { shellPieces, piecesOf } = await import('/src/view/partsView.ts');
      const { mergeParts } = await import('/src/view/geometry.ts');
      const { worksOf } = await import('/src/view/truck/works.ts');
      const { coilParts, damperParts } = await import('/src/view/truck/running.ts');
      const { liveOffset } = await import('/src/sim/parts.ts');
      const { CONFIG } = await import('/src/config.ts');
      const { SPECS } = await import('/src/sim/specs.ts');
      const t = window.app.state.trucks[rig.id];
      const all = placesOf(KIND);
      const idx = new Map(all.map((p, i) => [p.id, i + 1]));
      const REST = all.length + 1;
      // (Accessories and what is left off every truck are not in her skin: nothing in the port fits them yet.)
      const off = new Set(all.filter((p) => p.addon || CONFIG.parts.leftOff.includes(p.id)).map((p) => p.id));
      const design = view.art.matrixWorld.clone().invert();
      const inDesign = (o) => { o.updateWorldMatrix(true, false); return new THREE.Matrix4().multiplyMatrices(design, o.matrixWorld); };
      const hinges = [{ id: 'none' }];
      const cabTip = view.spec.cabTilt ? hinges.push({ id: 'cab' }) - 1 : 0;
      const isIn = (o, top) => { for (let p = o; p; p = p.parent) if (p === top) return true; return false; };
      const shellNames = new Set(shellPieces(KIND).map((g) => g.userData.panel).filter(Boolean));
      const taken = new Set();
      const groups = new Map(); // place|mode|glass -> geometries (design frame)
      const add = (g, place, hinge, mode = 'both', glass = false) => {
        if (!g.attributes.position?.count) return;
        const key = `${place}|${mode}|${glass ? 1 : 0}`;
        if (!groups.has(key)) groups.set(key, []);
        groups.get(key).push({ g, hinge });
      };
      const piece = (g, m) => {
        // (Its rust box from its own frame before it is moved, as mergeParts gives it.)
        const one = mergeParts([g.clone()]);
        one.applyMatrix4(m);
        return one;
      };
      const army = 1;
      const paintOf = (g) => (g.attributes.paint?.count ? Math.round(g.attributes.paint.getX(0)) : 0);
      const isShell = (g) => paintOf(g) === army && (!g.userData.panel || shellNames.has(g.userData.panel));
      const bodies = [[view.body, view.bodyParts(new Set(), false), 0]];
      if (view.cabShell) bodies.push([view.cabShell, view.shellParts(new Set()), cabTip]);
      for (const [mesh, parts, hinge] of bodies) {
        const m = inDesign(mesh);
        taken.add(mesh);
        for (const g of parts) {
          const name = g.userData.panel;
          if (off.has(name)) continue;
          add(piece(g, m), idx.get(name) ?? (isShell(g) ? 0 : REST), hinge);
        }
      }
      // Her glass, pane by pane.
      const gm = inDesign(view.glass);
      taken.add(view.glass);
      for (const g of view.cabParts().glass.filter((g) => !view.hingedGlass(g))) add(piece(g, gm), idx.get(g.userData.panel) ?? REST, isIn(view.glass, view.cabTip) ? cabTip : 0, 'both', true);
      // What turns on a hinge: its leaf's meshes, painted and glass.
      const PLACE = { doorLeft: 'doorL', doorRight: 'doorR', bonnetLeft: 'bonnetL', bonnetRight: 'bonnetR', bonnetLid: 'lid', gate: 'tailgate' };
      for (const c of hinged) {
        const n = hinges.push({ id: c.id, mesh: c.mesh, cab: cabTip > 0 && isIn(c.c.root, view.cabTip) }) - 1;
        const window2 = c.c === view.tailWindowControl;
        const lk = /^locker(\d+)$/.exec(c.id);
        const id = window2 ? 'tailWindow' : lk ? view.spec.lockers?.[+lk[1]]?.place : PLACE[c.id];
        const place = idx.get(id) ?? REST;
        hinges[n].place = id ?? null;
        c.c.leaf.traverse((o) => {
          if (!o.isMesh || o.userData.inkTwin || o.userData.merged || taken.has(o)) return;
          const mat = Array.isArray(o.material) ? o.material[0] : o.material;
          const glass = !!mat.transparent && !mat.map;
          if (!glass && !mat.userData.paint) return;
          taken.add(o);
          const g = o.geometry.index ? o.geometry.toNonIndexed() : o.geometry.clone();
          if (!g.attributes.paint) return add(piece(g, inDesign(o)), place, n, 'both', glass);
          g.applyMatrix4(inDesign(o));
          add(g, place, n, 'both', glass);
        });
      }
      // Coil springs and dampers: on her as they stand at rest (one mesh a corner in the web), and as they lie loose.
      const C = worksOf(KIND).coil;
      if (C) {
        for (const s of view.springs) taken.add(s);
        for (const p of all.filter((p) => p.drawn === 'coil' || p.drawn === 'damper')) {
          const foot = (p.drawn === 'coil' ? p.bolts[0][1] - 0.008 : p.bolts[1][1] - 0.022);
          const now = C.top - foot - liveOffset(t, p);
          const z = p.drawn === 'coil' ? (p.bolts[0][2] + p.bolts[1][2]) / 2 : p.grip[2];
          const x = Math.sign(p.grip[0]) * C.x;
          for (const g of p.drawn === 'coil' ? coilParts(C, now) : damperParts(C, now, 0)) add(piece(g, new THREE.Matrix4().makeTranslation(x, C.top, z)), idx.get(p.id), 0, 'truck');
          for (const g of piecesOf(KIND, p)) add(piece(g, new THREE.Matrix4()), idx.get(p.id), 0, 'loose');
        }
      }
      // Her wheels: drawn on her by the wheels' own mesh and shader (scripts/Drive.cs); loose, from here
      // (one of them: they are all alike, scripts/TruckSkin.cs draws the others from it).
      for (const p of all.filter((p) => p.drawn === 'wheel' && p.side !== 0 && !SPECS[KIND].track).slice(0, 1)) for (const g of piecesOf(KIND, p)) add(piece(g, new THREE.Matrix4()), idx.get(p.id), 0, 'loose');
      // Whatever else of hers is painted and stands still on her (axles, leaf springs, shafts, the fan, a filler's cap).
      const seen = (o) => { for (let p = o; p; p = p.parent) { if (!p.visible) return false; if (p === view.group) return true; } return true; };
      view.group.traverse((o) => {
        if (!o.isMesh || taken.has(o) || skip(o) || o.userData.inkTwin || o.userData.merged || !seen(o)) return;
        const mat = Array.isArray(o.material) ? o.material[0] : o.material;
        if (!mat?.userData?.paint) return;
        taken.add(o);
        const g = o.geometry.index ? o.geometry.toNonIndexed() : o.geometry.clone();
        const m = inDesign(o);
        g.applyMatrix4(m);
        if (m.determinant() < 0) for (const a of Object.values(g.attributes)) {
          const n = a.itemSize, s = a.array;
          for (let i = 0; i < a.count; i += 3) for (let k = 0; k < n; k++) { const x = s[(i + 1) * n + k]; s[(i + 1) * n + k] = s[(i + 2) * n + k]; s[(i + 2) * n + k] = x; }
        }
        // (A stores locker's lid that is not worked in the port stands shut, and goes with the panel it is in.)
        const lid = (view.outside ?? []).find((c) => /^locker\d+$/.test(c.id) && isIn(o, c.root));
        const lidPlace = lid ? view.spec.lockers?.[+lid.id.slice(6)]?.place : null;
        add(g, o === view.fan ? idx.get('engine') ?? REST : idx.get(lidPlace) ?? REST, isIn(o, view.cabTip) ? cabTip : 0);
      });

      // One set of vertices (the same point drawn the same way once), the triangles sorted by group.
      const pos = [], nrm = [], col = [], rb = [], plc = [], ix = [], out = [];
      const at = new Map();
      const srgb = (v) => Math.round(255 * Math.min(1, Math.max(0, v <= 0.0031308 ? v * 12.92 : 1.055 * Math.pow(v, 1 / 2.4) - 0.055)));
      const glassC = new THREE.Color(0x9fc0c8);
      for (const [key, list] of groups) {
        const [place, mode, glass] = key.split('|');
        const start = ix.length;
        for (const { g, hinge } of list) {
          const P = g.attributes.position, Nn = g.attributes.normal, K = g.attributes.color, Q = g.attributes.paint, R = g.attributes.rustBox;
          for (let i = 0; i + 2 < P.count; i += 3) {
            // (Flat: each face's own normal, and no sliver.)
            const a = new THREE.Vector3().fromBufferAttribute(P, i), b = new THREE.Vector3().fromBufferAttribute(P, i + 1), c = new THREE.Vector3().fromBufferAttribute(P, i + 2);
            const fn = c.clone().sub(b).cross(a.clone().sub(b));
            if (fn.lengthSq() < 1e-16) continue;
            fn.normalize();
            for (let k = 0; k < 3; k++) {
              const j = i + k;
              const v = [P.getX(j), P.getY(j), P.getZ(j)].map((x) => Math.round(x * 1e5) / 1e5);
              const n = [fn.x, fn.y, fn.z].map((x) => Math.round(x * 127));
              const paint = Q ? Q.getX(j) : 0;
              const layer = Math.round(paint) + (Math.abs(paint - Math.round(paint)) > 0.1 ? 128 : 0);
              const co = K ? [srgb(K.getX(j)), srgb(K.getY(j)), srgb(K.getZ(j)), layer] : [srgb(glassC.r), srgb(glassC.g), srgb(glassC.b), layer];
              const r = R ? [R.getX(j), R.getY(j), R.getZ(j), R.getW(j)].map((x) => Math.round(x * 1e4) / 1e4) : [0, 0, 0, 0];
              const id = `${v}|${n}|${co}|${r}|${place}|${hinge}`;
              let q = at.get(id);
              if (q === undefined) {
                at.set(id, (q = plc.length));
                pos.push(...v); nrm.push(...n, hinge); col.push(...co); rb.push(...r); plc.push(+place);
              }
              ix.push(q);
            }
          }
        }
        out.push({ place: +place, mode, glass: glass === '1', start, count: ix.length - start });
      }
      const head = { kind: KIND, places: all.map((p) => p.id), off: [...off], hinges, groups: out, vertices: plc.length, indices: ix.length };
      // (Its length a whole number of fours, so the arrays after it are aligned.)
      let text = JSON.stringify(head);
      while ((new TextEncoder().encode(text).length + 4) % 4) text += ' ';
      const h = new TextEncoder().encode(text);
      const bufs = [new Uint8Array(new Uint32Array([h.length]).buffer), h, new Uint8Array(new Float32Array(pos).buffer), new Uint8Array(new Int8Array(nrm).buffer), new Uint8Array(col), new Uint8Array(new Float32Array(rb).buffer), new Uint8Array(new Uint32Array(ix).buffer), new Uint8Array(plc)];
      const whole = new Uint8Array(bufs.reduce((n, b) => n + b.length, 0));
      let o = 0;
      for (const b of bufs) { whole.set(b, o); o += b.length; }
      let s = '';
      for (let i = 0; i < whole.length; i += 32768) s += String.fromCharCode(...whole.subarray(i, i + 32768));
      return { taken, b64: btoa(s), info: { vertices: plc.length, tris: ix.length / 3, onHer: out.filter((g) => g.mode !== 'loose').reduce((n, g) => n + g.count / 3, 0), groups: out.length, hinges: hinges.map((h) => `${h.id}:${h.place ?? ''}`).join() } };
    };
  });
}

module.exports = { install };
