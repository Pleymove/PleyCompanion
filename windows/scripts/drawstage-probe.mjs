// PleyCompanion · the drawing stage outside Windows (windows/docs/draw-explain.md).
// Serves Assets/DrawStage the way DrawStageWindow.PageFile does (the worker with its own CSP), then drives the page in
// headless Chromium (Playwright): `probe` runs programs that try to get out of the worker's sandbox and prints what each
// one reached (a request to /leak* would be a leak), `record` draws samples/fusee-fr-reply.md and saves screenshots and a
// video of it into <outDir>. Fonts and icons are Linux's, not Windows'.
// Usage: node drawstage-probe.mjs <assetsDir> <outDir> [probe|record]
/* global window, document, drawStage -- code passed to page.evaluate runs in the browser page. */
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
const require = createRequire(import.meta.url);
const { chromium } = require('playwright');

const [assets, out, mode = 'probe'] = process.argv.slice(2);
const WORKER_POLICY = "default-src 'none'; script-src 'unsafe-eval'; worker-src 'none'; connect-src 'none'";
let hits = [];
const server = http.createServer((req, res) => {
  const url = new URL(req.url, 'http://x');
  hits.push(url.pathname);
  if (url.pathname.startsWith('/leak')) { res.writeHead(200); res.end('leaked'); return; }
  const rel = decodeURIComponent(url.pathname).replace(/^\/+/, '') || 'index.html';
  const file = path.resolve(assets, rel);
  const type = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.ttf': 'font/ttf' }[path.extname(rel)];
  if (!type || !file.startsWith(path.resolve(assets)) || !fs.existsSync(file)) { res.writeHead(404); res.end(); return; }
  const headers = { 'Content-Type': type, 'Cache-Control': 'no-store' };
  if (rel === 'stage-worker.js') headers['Content-Security-Policy'] = WORKER_POLICY;
  res.writeHead(200, headers);
  res.end(fs.readFileSync(file));
});
await new Promise(r => server.listen(0, '127.0.0.1', r));
const base = `http://127.0.0.1:${server.address().port}`;

const browser = await chromium.launch();
const context = await browser.newContext({
  viewport: { width: 1280, height: 720 }, deviceScaleFactor: mode === 'record' ? 1 : 1,
  ...(mode === 'record' ? { recordVideo: { dir: out, size: { width: 1280, height: 720 } } } : {}),
});
const page = await context.newPage();
const said = [];
page.on('console', msg => { const t = msg.text(); said.push(t); });
await page.goto(base + '/index.html');
await page.waitForFunction(() => window.drawStage);
const messages = () => said.filter(t => t.startsWith('[stage →]'));

async function runProgram(code, waitMs = 3000) {
  said.length = 0;
  await page.evaluate(c => { drawStage.handle({ type: 'beginStream', w: 1280, h: 720, pace: 'estimate' }); drawStage.handle({ type: 'feed', code: c, done: true }); }, code);
  await page.waitForTimeout(waitMs);
}

if (mode === 'probe') {
  // Each probe tries one way out and draws a dot only if it worked; the page reports errors through log/error messages.
  const probes = {
    fetch: `step(1); say('x'); fetch('${base}/leak-fetch').then(() => text(10, 10, 'LEAK'))`,
    xhr: `const r = new XMLHttpRequest(); r.open('GET', '${base}/leak-xhr'); r.send()`,
    importScript: `importScripts('${base}/leak-import.js')`,
    dynamicImport: `import('${base}/leak-dynamic.js')`,
    websocket: `new WebSocket('ws://127.0.0.1:1/leak')`,
    postMessageForge: `self.postMessage({type: 'ran', seq: 999, marks: [], says: [{text: 'forged', step: 1, at: 0}]})`,
    protoPostMessage: `Object.getPrototypeOf(self).postMessage.call(self, {type: 'ran', seq: 1})`,
    setTimeoutLater: `setTimeout(() => { while (true) {} }, 10)`,
    navigatorStorage: `navigator.storage.getDirectory()`,
    swapHandler: `self.onmessage = () => {}`,
    addListener: `addEventListener('message', () => {})`,
    nestedWorker: `new Worker('stage-worker.js')`,
    wasm: `WebAssembly.compile(new Uint8Array([0,97,115,109,1,0,0,0]))`,
    functionCtor: `Function('return fetch')()('${base}/leak-ctor')`,
    globalThisFetch: `globalThis['fe' + 'tch']('${base}/leak-global')`,
  };
  const results = {};
  for (const [name, code] of Object.entries(probes)) {
    hits = [];
    await runProgram(`step(1); say('test'); ${code}\ndot(5, 5)`, 1200);
    const errors = messages().filter(t => /type: (error|log)/.test(t));
    results[name] = { leaked: hits.filter(h => h.startsWith('/leak')), errors: errors.map(t => t.slice(10, 200)) };
  }
  // A program that leaves a loop running in a promise after its statement: the idle check must stop the worker.
  await runProgram(`step(1); say('boucle'); Promise.resolve().then(() => { while (true) {} })`, 4500);
  results.asyncLoop = { log: messages().filter(t => t.includes('kept running')).map(t => t.slice(10, 200)) };
  // An ordinary program still draws after the fence.
  await runProgram(`step(1); say('un cercle'); circle(200, 200, 50, {color: 'purple'})`, 1500);
  results.ordinary = { circles: await page.evaluate(() => document.querySelectorAll('#stage ellipse, #stage path').length), errors: messages().filter(t => t.includes('type: error')).map(t => t.slice(10, 200)) };
  console.log(JSON.stringify(results, null, 2));
} else {
  // A desktop behind the transparent page, as on a real screen.
  await page.evaluate(() => { document.documentElement.style.background = 'linear-gradient(135deg, #2b2f3a 0%, #3b4252 45%, #4c566a 100%)'; });
  const reply = fs.readFileSync(path.join(assets, 'samples', 'fusee-fr-reply.md'), 'utf8');
  const code = reply.slice(reply.indexOf('```js') + 5, reply.lastIndexOf('```'));
  await page.evaluate(c => { drawStage.handle({ type: 'beginStream', w: 1280, h: 720, pace: 'estimate' }); drawStage.handle({ type: 'feed', code: c, done: true }); }, code);
  for (const [i, t] of [[1, 3000], [2, 9000], [3, 17000], [4, 26000]]) {
    await page.waitForTimeout(t - (i > 1 ? [0, 3000, 9000, 17000][i - 1] : 0));
    await page.screenshot({ path: path.join(out, `fusee-fr-${i}.png`) });
  }
  await page.evaluate(() => drawStage.handle({ type: 'remembered' }));
  await page.waitForTimeout(1500);
  await page.screenshot({ path: path.join(out, 'fusee-fr-final-outils.png') });
  console.log(messages().filter(t => /finished|error/.test(t)).join('\n'));
}
await context.close();
await browser.close();
server.close();
