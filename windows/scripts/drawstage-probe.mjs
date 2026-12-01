// PleyCompanion · the drawing stage outside Windows (windows/docs/draw-explain.md).
// Serves Assets/DrawStage the way DrawStageWindow.PageFile does (the worker with its own CSP), then drives the page in
// headless Chromium (Playwright): `probe` runs programs that try to get out of the worker's sandbox and prints what each
// one reached (a request to /leak* would be a leak), `record` draws samples/fusee-fr-reply.md and saves screenshots and a
// video of it into <outDir>, and `annotate` plays samples/annotation-ventes-fr.js over a fake screen (light, then dark)
// with a stand-in for the app that finds each anchor in that screen, and saves screenshots and a video of it.
// Fonts and icons are Linux's, not Windows'.
// `follow` keeps an explanation up while the fake page scrolls, as UI Automation would report it (lot A2).
// Usage: node drawstage-probe.mjs <assetsDir> <outDir> [probe|record|annotate|follow]
/* global window, document, drawStage, NodeFilter, requestAnimationFrame, getComputedStyle -- code passed to page.evaluate runs in the browser page. */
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
  viewport: { width: 1280, height: 720 }, deviceScaleFactor: mode === 'annotate' || mode === 'follow' ? 2 : 1,
  ...(mode === 'record' || mode === 'annotate' || mode === 'follow' ? { recordVideo: { dir: out, size: { width: 1280, height: 720 } } } : {}),
});
// For `annotate`: a stand-in for WebView2's host bridge, so the page talks to the fake app below as it does to the real one.
if (mode === 'annotate' || mode === 'follow') await context.addInitScript(() => {
  window.__sent = [];
  window.chrome = { webview: {
    postMessage: m => { window.__sent.push(m); if (window.__app) window.__app(m); },
    addEventListener: (type, fn) => { if (type === 'message') window.__host = fn; },
  } };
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
  // Annotations: forged anchors, oversized text and markup in a note reach nothing and run nothing.
  hits = [];
  await runProgram(`step(1); say('annotation'); underline({__anchor: 'a999'}); const a = find('x'.repeat(10000), {near: [10, 10], within: {__anchor: 'zz'}});
    note(area(1, 1, 1e9, 1e9), '<img src=${base}/leak-note onerror=fetch(1)>'); arrowTo(a, {from: [1e12, -1e12]}); badge(a, {toString() { return fetch('${base}/leak-badge') }}); cursorTo(a)`, 1500);
  results.annotationForged = { leaked: hits.filter(h => h.startsWith('/leak')), anchorsAsked: messages().filter(t => t.includes('anchorWanted')).length,
    errors: messages().filter(t => t.includes('type: error')).map(t => t.slice(10, 200)) };
  // An ordinary program still draws after the fence.
  await runProgram(`step(1); say('un cercle'); circle(200, 200, 50, {color: 'purple'})`, 1500);
  results.ordinary = { circles: await page.evaluate(() => document.querySelectorAll('#stage ellipse, #stage path').length), errors: messages().filter(t => t.includes('type: error')).map(t => t.slice(10, 200)) };
  console.log(JSON.stringify(results, null, 2));
} else if (mode === 'follow') {
  // Lot A2: an explanation kept on the screen, then the page scrolls down, further (a thing leaves the view), and back.
  const program = [
    "step(1); say('La colonne Total additionne les ventes.')", "const total = find('Total', {near: [700, 196], role: 'header'})", 'circle(total)',
    "step(2); say('Novembre recule de douze pour cent.')", "const baisse = find('-12 %', {near: [835, 318]})", 'circle(baisse)', "note(baisse, 'baisse en novembre')",
    "step(3); say('Le conseil explique pourquoi.')", "const conseil = find('Les retours clients ont doublé', {near: [1050, 205]})", 'highlight(conseil)', 'arrowTo(baisse, {from: conseil})',
    "const graphique = area(930, 380, 280, 200)", 'circle(graphique)',
  ].join('\n');
  await page.evaluate(fakeScreen, 'light');
  await page.evaluate(c => { drawStage.handle({ type: 'beginStream', w: 1280, h: 720, pace: 'estimate' }); drawStage.handle({ type: 'feed', code: c, done: true }); }, program);
  await page.waitForFunction(() => window.__sent.some(m => m.type === 'finished'), null, { timeout: 30000 });
  await page.evaluate(() => drawStage.handle({ type: 'remembered' }));
  await page.click('#tools button.keep');
  await page.evaluate(() => window.__follow());
  const report = { steps: [] };
  const shot = async name => {
    await page.waitForTimeout(250);
    await page.screenshot({ path: path.join(out, `suivi-${name}.png`) });
    report.steps.push({ name, anchors: await page.evaluate(() => window.__compare()) });
  };
  await shot('1-depart');
  await page.evaluate(() => window.__scroll(140, 900));
  await shot('2-defile-140');
  await page.evaluate(() => window.__scroll(260, 900));
  await shot('3-defile-400-baisse-masquee');
  await page.evaluate(() => window.__scroll(-400, 1100));
  await shot('4-retour');
  const sent = await page.evaluate(() => window.__sent);
  report.moves = await page.evaluate(() => window.__moves || 0);
  report.errors = sent.filter(m => m.type === 'error').map(m => m.text);
  // A shown mark keeps the place it had on its element at the start, within 3 px, at every step.
  report.mismatches = [];
  const start = new Map(report.steps[0].anchors.map(a => [a.id, a]));
  for (const step of report.steps.slice(1)) {
    for (const anchor of step.anchors) {
      const first = start.get(anchor.id);
      if (!first) continue;
      anchor.marks.forEach((mark, index) => {
        const was = first.marks[index];
        if (!was || mark.opacity !== '1' || was.opacity !== '1') return;
        const dx = (mark.centre[0] - anchor.element[0]) - (was.centre[0] - first.element[0]);
        const dy = (mark.centre[1] - anchor.element[1]) - (was.centre[1] - first.element[1]);
        if (Math.abs(dx) > 3 || Math.abs(dy) > 3) report.mismatches.push(`${step.name} ${anchor.id} ${mark.kind}: off by ${dx}, ${dy}`);
      });
    }
  }
  console.log(JSON.stringify(report, null, 2));
} else if (mode === 'annotate') {
  const program = fs.readFileSync(path.join(assets, 'samples', 'annotation-ventes-fr.js'), 'utf8');
  const report = {};
  for (const theme of ['light', 'dark']) {
    await page.reload();
    await page.waitForFunction(() => window.drawStage);
    await page.evaluate(fakeScreen, theme);
    await page.evaluate(c => { drawStage.handle({ type: 'beginStream', w: 1280, h: 720, pace: 'estimate' }); drawStage.handle({ type: 'feed', code: c, done: true }); }, program);
    let at = 0;
    for (const [name, ms] of [['1-titre', 2600], ['2-total', 7600], ['3-baisse', 12600], ['4-conseil', 18600], ['5-graphique', 24400], ['6-fin', 29500]]) {
      await page.waitForTimeout(ms - at);
      at = ms;
      await page.screenshot({ path: path.join(out, `annotation-${theme}-${name}.png`) });
    }
    await page.evaluate(() => drawStage.handle({ type: 'remembered' }));
    await page.waitForTimeout(800);
    await page.screenshot({ path: path.join(out, `annotation-${theme}-7-outils.png`) });
    const sent = await page.evaluate(() => window.__sent);
    report[theme] = {
      anchorsAsked: sent.filter(m => m.type === 'anchorWanted').length,
      cursorMoves: sent.filter(m => m.type === 'cursorTo').map(m => m.label),
      errors: sent.filter(m => m.type === 'error').map(m => m.text),
      logs: sent.filter(m => m.type === 'log').map(m => m.text),
      finished: sent.some(m => m.type === 'finished'),
      marks: await page.evaluate(() => document.querySelectorAll('#stage .a-mark').length),
      buttons: await page.evaluate(() => [...document.querySelectorAll('#tools button')].filter(b => !b.hidden).map(b => b.className)),
    };
    if (theme === 'light') {
      // The Notes button sends the annotated things; with nothing kept, the annotations fade 8 s after the end.
      await page.click('#tools button.note');
      report.saveNote = (await page.evaluate(() => window.__sent.filter(m => m.type === 'saveNote')))[0] || null;
    } else {
      await page.waitForTimeout(9000);
      report.fadedAndClosed = await page.evaluate(() => window.__sent.some(m => m.type === 'close'));
    }
  }
  console.log(JSON.stringify(report, null, 2));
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

// A fake screen behind the transparent stage (a sales dashboard), and a stand-in for the app: it finds each anchor's text
// in that screen (a Range round the words, as OCR would box them), answers an area() with a zone, a text it can't find
// with a zone round `near` (or nothing without it), and draws the pointer where cursorTo puts it.
function fakeScreen(theme) {
  const dark = theme === 'dark';
  const c = dark ? { bg: '#1E1F24', panel: '#26272E', text: '#E8E8EC', dim: '#9A9BA5', line: '#34353D', red: '#FF6B6B', bar: '#5B8DEF' }
    : { bg: '#F3F4F7', panel: '#FFFFFF', text: '#1F2330', dim: '#6B7080', line: '#E2E4EA', red: '#D93A3A', bar: '#3D73E0' };
  const screen = document.createElement('div');
  screen.id = 'fake-screen';
  Object.assign(screen.style, { position: 'absolute', inset: '0', overflow: 'auto', scrollbarWidth: 'none', background: c.bg, color: c.text, font: '16px/1.4 "Segoe UI", "DejaVu Sans", sans-serif', zIndex: '-1' });
  const row = (cells, head) => '<tr>' + cells.map((v, i) => `<${head ? 'th' : 'td'} data-style="padding:12px 18px;text-align:${i ? 'right' : 'left'};border-bottom:1px solid ${c.line};${v.startsWith('-') ? `color:${c.red};font-weight:600` : ''}">${v}</${head ? 'th' : 'td'}>`).join('') + '</tr>';
  screen.innerHTML = `
    <div data-style="height:56px;background:${c.panel};border-bottom:1px solid ${c.line};display:flex;align-items:center;padding:0 32px;font-weight:600;color:${c.dim}">Tableau de bord · Commercial</div>
    <div data-style="position:absolute;left:60px;top:100px;font-size:28px;font-weight:700">Ventes du trimestre</div>
    <table data-style="position:absolute;left:60px;top:170px;width:820px;border-collapse:collapse;background:${c.panel};border-radius:10px">
      ${row(['Mois', 'Produits', 'Services', 'Total', 'Évolution'], true)}
      ${row(['Septembre', '42 300 €', '8 100 €', '50 400 €', '+4 %'])}
      ${row(['Octobre', '45 900 €', '9 400 €', '55 300 €', '+10 %'])}
      ${row(['Novembre', '39 800 €', '8 900 €', '48 700 €', '-12 %'])}
      ${row(['Décembre', '51 200 €', '10 300 €', '61 500 €', '+26 %'])}
    </table>
    <div data-style="position:absolute;left:920px;top:170px;width:300px;padding:16px 18px;background:${c.panel};border-radius:10px;border:1px solid ${c.line}">
      <div data-style="font-weight:700;margin-bottom:6px">Conseil</div>
      <div data-style="color:${c.dim}">Les retours clients ont doublé après la campagne de novembre. Relancez-les en décembre.</div>
    </div>
    <div id="fake-chart" data-style="position:absolute;left:940px;top:390px;width:260px;height:180px;display:flex;align-items:flex-end;gap:22px;padding:0 20px;border-left:2px solid ${c.line};border-bottom:2px solid ${c.line}">
      ${[0.55, 0.68, 0.42, 0.85].map(h => `<div data-style="flex:1;height:${h * 100}%;background:${c.bar};border-radius:4px 4px 0 0"></div>`).join('')}
    </div>
    <svg id="fake-cursor" width="26" height="30" viewBox="0 0 26 30" data-style="position:absolute;left:-100px;top:-100px;transition:left .45s cubic-bezier(.3,.1,.3,1),top .45s cubic-bezier(.3,.1,.3,1)">
      <path d="M2 2 L22 15 L13 17 L8 27 Z" fill="#C5ACFF" stroke="#17161E" stroke-width="2" stroke-linejoin="round"/></svg>`;
  // The page's CSP refuses style attributes in markup; styles set from a script are allowed.
  for (const node of screen.querySelectorAll('[data-style]')) node.style.cssText = node.dataset.style;
  // Room to scroll: the page is taller than the screen, as a real one.
  const spacer = document.createElement('div');
  Object.assign(spacer.style, { position: 'absolute', left: '0', top: '0', width: '1px', height: '2200px' });
  screen.appendChild(spacer);
  document.body.prepend(screen);
  document.documentElement.style.background = c.bg;
  const fold = t => t.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/\s+/g, ' ').trim();
  function boxOf(text, within) {
    const walker = document.createTreeWalker(screen, NodeFilter.SHOW_TEXT);
    const wanted = fold(text);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const i = fold(node.data).indexOf(wanted);
      if (i < 0) continue;
      const range = document.createRange();
      range.setStart(node, i);
      range.setEnd(node, i + wanted.length);
      const r = range.getBoundingClientRect();
      if (within && !(r.left >= within[0] - 8 && r.top >= within[1] - 8 && r.right <= within[0] + within[2] + 8 && r.bottom <= within[1] + within[3] + 8)) continue;
      return { x: r.left, y: r.top, w: r.width, h: r.height, range };
    }
    return null;
  }
  // Following (lot A2), as AnnotationTracking does with UI Automation: each found anchor's box is read again about 15 times
  // a second, and what moved, scrolled out of view or came back is sent to the page. A zone (no element) is hidden as
  // soon as the page scrolls, as a coarse anchor is.
  const followed = new Map();
  window.__follow = () => setInterval(() => {
    const view = screen.getBoundingClientRect(), changes = [];
    for (const [id, f] of followed) {
      let entry;
      if (f.zone) entry = { id, state: screen.scrollTop === f.top ? 'visible' : 'hidden' };
      else {
        const r = f.range.getBoundingClientRect();
        const inView = r.top >= view.top + 56 && r.bottom <= view.bottom; // under the page's own top bar, as UIA's IsOffscreen
        entry = inView ? { id, state: 'visible', x: r.left, y: r.top, w: r.width, h: r.height } : { id, state: 'hidden' };
      }
      const moved = entry.state === 'visible' && !f.zone && (Math.abs(entry.x - f.x) > 0.75 || Math.abs(entry.y - f.y) > 0.75);
      if (entry.state === f.sent && !moved) continue;
      f.sent = entry.state;
      if (!f.zone && entry.state === 'visible') { f.x = entry.x; f.y = entry.y; }
      changes.push(entry);
    }
    if (changes.length) { window.__moves = (window.__moves || 0) + 1; window.__host({ data: { type: 'anchorsMoved', anchors: changes } }); }
  }, 66);
  // A wheel-like scroll: a few pixels a frame for a while.
  window.__scroll = (by, ms) => new Promise(done => {
    const from = screen.scrollTop, start = performance.now();
    const step = now => {
      const t = Math.min(1, (now - start) / ms);
      screen.scrollTop = from + by * (1 - Math.pow(1 - t, 3));
      if (t < 1) requestAnimationFrame(step); else done();
    };
    requestAnimationFrame(step);
  });
  // Where a found anchor is now and where its marks are drawn, to compare.
  window.__compare = () => [...followed].filter(([, f]) => !f.zone).map(([id, f]) => {
    const r = f.range.getBoundingClientRect();
    const marks = [...document.querySelectorAll('#stage .a-mark')].filter(g => g.dataset.anchor === id);
    return { id, element: [r.left, r.top, r.width, r.height].map(Math.round), marks: marks.map(g => {
      const b = g.getBoundingClientRect();
      return { kind: g.dataset.mark, opacity: getComputedStyle(g).opacity, centre: [Math.round(b.left + b.width / 2), Math.round(b.top + b.height / 2)] };
    }) };
  });
  window.__app = m => {
    if (m.type === 'anchorWanted') {
      const found = m.zone ? null : boxOf(m.text, m.within);
      if (found) followed.set(m.id, { range: found.range, sent: 'visible', x: found.x, y: found.y });
      if (m.zone) followed.set(m.id, { zone: true, top: screen.scrollTop, sent: 'visible' });
      const reply = m.zone ? { precision: 'zone', x: m.zone[0], y: m.zone[1], w: m.zone[2], h: m.zone[3], source: 'area' }
        : found ? { precision: 'element', source: 'ocr', confidence: 'high', x: found.x, y: found.y, w: found.w, h: found.h }
        : m.near ? { precision: 'zone', x: m.near[0] - 22, y: m.near[1] - 22, w: 44, h: 44, source: 'estimate' } : { precision: 'lost', source: 'none' };
      setTimeout(() => window.__host({ data: Object.assign({ type: 'anchor', id: m.id }, reply) }), 120);
    } else if (m.type === 'cursorTo') {
      const cursor = document.getElementById('fake-cursor');
      cursor.style.left = (m.at[0] - 2) + 'px';
      cursor.style.top = (m.at[1] - 2) + 'px';
    } else if (m.type === 'close') {
      window.__host({ data: { type: 'clear' } });
    }
  };
}
