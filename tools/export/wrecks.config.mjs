// vitest config for tools/export/wrecks.test.ts: rooted at the web repository (WEB, default the sibling checkout).
const web = process.env.WEB ?? '/home/user/Dead-Iron';
export default { root: web, test: { include: [new URL('./wrecks.test.ts', import.meta.url).pathname], testTimeout: 600000 }, server: { fs: { allow: ['/'] } } };
