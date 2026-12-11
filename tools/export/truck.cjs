const { chromium } = require('/opt/node22/lib/node_modules/playwright');
const fs = require('fs');
(async () => {
  const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-certificate-errors'] });
  const p = await b.newPage({ ignoreHTTPSErrors: true, viewport: { width: 800, height: 600 } });
  p.on('console', (m) => { if (m.type() === 'error') console.log('console:', m.text().slice(0, 200)); });
  await p.goto(`https://localhost:5173/?solo=1&name=Tester&place=proving&fault=none&wear=0`, { timeout: 120000 });
  await p.waitForFunction(() => window.app && window.app.rigs && window.app.rigs.size > 0, null, { timeout: 120000 });
  await p.waitForTimeout(3000);
  const kinds = process.argv.slice(2);
  const out = await p.evaluate(async () => {
    const { GLTFExporter } = await import('/node_modules/.vite/deps/three_examples_jsm_exporters_GLTFExporter__js.js').catch(() => import('/@id/three/examples/jsm/exporters/GLTFExporter.js'));
    const rigs = [...window.app.rigs.values()];
    const rig = rigs[0];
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
    const seen = (o) => { for (let p = o; p; p = p.parent) { if (!p.visible) return false; if (p === g) return true; } return true; };
    g.traverse((o) => {
      if (!o.isMesh || o.isInstancedMesh || !seen(o) || mergedOut.has(o)) return;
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
      const mm = new THREE.Matrix4().multiplyMatrices(wk >= 0 ? tyres[wk].matrixWorld.clone().invert() : inv, o.matrixWorld);
      geo.applyMatrix4(mm);
      if (mm.determinant() < 0) {
        if (!geo.index) geo.setIndex([...Array(geo.attributes.position.count).keys()]);
        const ix = geo.index.array.slice();
        for (let i = 0; i < ix.length; i += 3) { const t = ix[i + 1]; ix[i + 1] = ix[i + 2]; ix[i + 2] = t; }
        geo.setIndex(new THREE.BufferAttribute(ix, 1));
      }
      const mesh = new THREE.Mesh(geo, mats.get(src));
      // (Unique names, wheel<n>_<k>: an importer renames repeated ones its own way.)
      mesh.name = wk >= 0 ? `wheel${wk}_${(named[wk] = (named[wk] ?? -1) + 1)}` : 'body';
      copy.add(mesh);
    });
    info.exported = copy.children.length; info.hiddenLayer = 0; g.traverse((o) => { if (o.isMesh && seen(o) && !o.layers.test(new THREE.Layers())) info.hiddenLayer++; });
    const glb = await new GLTFExporter().parseAsync(copy, { binary: true, onlyVisible: true });
    return { info, b64: btoa(Array.from(new Uint8Array(glb), (c) => String.fromCharCode(c)).join('')) };
  });
  fs.writeFileSync(process.env.OUT ?? '/tmp/exp/out/ranger.glb', Buffer.from(out.b64, 'base64'));
  console.log(JSON.stringify(out.info));
  await b.close();
})();
