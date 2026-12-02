// PleyCompanion · the drawing stage outside Windows (windows/docs/draw-explain.md).
// Serves Assets/DrawStage the way DrawStageWindow.PageFile does (the worker with its own CSP), then drives the page in
// headless Chromium (Playwright): `probe` runs programs that try to get out of the worker's sandbox and prints what each
// one reached (a request to /leak* would be a leak), `record` draws samples/fusee-fr-reply.md and saves screenshots and a
// video of it into <outDir>, and `annotate` plays samples/annotation-ventes-fr.js over a fake screen (light, then dark)
// with a stand-in for the app that finds each anchor in that screen, and saves screenshots and a video of it.
// `frames` draws samples/fusee-fr-reply.md on the page's virtual clock, one frame every 1/30 s (frameAt, as the app's
// video recorder does), saves each frame and an MP4 made of them at a fixed 30 fps, then plays the drawing back from its
// recording (exportRecording, playRecording: no program, no worker) and saves its last frame to compare. `realtime`
// records the same drawing the way the app did before (captures on the real clock 55 ms apart, a 15 fps video that
// repeats the latest capture), for a before/after.
// frames and realtime take another sample as a fourth argument (a reply .md or a program .js in samples/), and frames
// saves the drawing's recording (recording.json). `export` opens an exported animation (an HTML file built by
// DrawingAnimationExport, the fourth argument) straight from the disk, checks that nothing reaches the network and that
// the page logs no error, plays it with its own controls (pause, jump, restart) and saves screenshots of it.
// `follow` keeps an explanation up while the fake page scrolls, as UI Automation would report it (lot A2).
// Fonts and icons are Linux's, not Windows'. frames and realtime need ffmpeg.
// `traits` saves contact sheets of the pen at work and the end of its strokes (see strokeSheets).
// `followup` draws a sample (default samples/jet-engine-cutaway-3d.js) on the virtual clock, then sends continueStream and
// feeds a follow-up program (fifth argument, default samples/jet-engine-followup-reply.md) as DrawStageController.Continue
// does, saves its frames, screenshots and an MP4, and reports whether the first drawing stayed and the new beats were drawn.
// frames and followup also report what the stage holds (its SVG nodes, the words written) and every error the page sent.
// Usage: node drawstage-probe.mjs <assetsDir> <outDir> [probe|record|annotate|follow|traits|frames|realtime|export|followup] [sample | file.html] [follow-up sample]
/* global window, document, drawStage, NodeFilter, requestAnimationFrame, getComputedStyle -- code passed to page.evaluate runs in the browser page. */
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import { execFileSync } from 'node:child_process';
const require = createRequire(import.meta.url);
const { chromium } = require('playwright');

const [assets, out, mode = 'probe', extra] = process.argv.slice(2);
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
// For `annotate`, `follow`, `frames` and `realtime`: a stand-in for WebView2's host bridge, so the page talks to the fake
// app below (or to this script) as it does to the real one.
if (['annotate', 'follow', 'frames', 'realtime', 'followup'].includes(mode)) await context.addInitScript(() => {
  window.__sent = [];
  window.chrome = { webview: {
    postMessage: m => { window.__sent.push(m); if (window.__app) window.__app(m); },
    addEventListener: (type, fn) => { if (type === 'message') window.__host = fn; },
  } };
});
const page = await context.newPage();
const said = [];
page.on('console', msg => { const t = msg.text(); said.push(t); });
const pageErrors = [];
page.on('pageerror', error => pageErrors.push(error.message));
page.on('console', msg => { if (msg.type() === 'error') pageErrors.push('console: ' + msg.text().slice(0, 200)); });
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
} else if (mode === 'traits') {
  await strokeSheets();
} else if (mode === 'frames' || mode === 'realtime') {
  await recordVideo(mode);
} else if (mode === 'export') {
  await playExport(extra);
} else if (mode === 'followup') {
  await followUp();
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


// The sample's lines on the timeline the app uses (DrawingTimeline): a lead, then each line said in turn, a pause before
// each, and a tail. A line lasts as long as its words take at 2.6 a second (the voice's audio length in the app).
function timelineOf(lines) {
  const LEAD = 0.6, TAIL = 1.5, PAUSE = 0.25;
  const cues = [];
  let at = LEAD;
  lines.forEach((text, k) => {
    at += k === 0 ? 0 : PAUSE;
    cues.push({ at, k, starts: true });
    at += Math.max(0.8, text.trim().split(/\s+/).length / 2.6) + 0.3;
    cues.push({ at, k, starts: false });
  });
  return { cues, end: at + TAIL };
}

async function sent(type, count = 1) {
  await page.waitForFunction(([t, n]) => window.__sent.filter(m => m.type === t).length >= n, [type, count], { timeout: 20000 });
  return page.evaluate(t => window.__sent.filter(m => m.type === t), type);
}

async function recordVideo(how) {
  const sample = extra || 'fusee-fr-reply.md';
  const reply = fs.readFileSync(path.join(assets, 'samples', sample), 'utf8');
  const code = sample.endsWith('.md') ? reply.slice(reply.indexOf('```js') + 5, reply.lastIndexOf('```')) : reply;
  const name = path.basename(sample).replace(/\.(md|js)$/, '');
  const dir = path.join(out, how);
  fs.mkdirSync(dir, { recursive: true });
  await page.evaluate(() => { document.documentElement.style.background = '#3b4252'; });
  const frames = how === 'frames';
  await page.evaluate(([c, f]) => {
    drawStage.handle({ type: 'beginStream', w: 1280, h: 720, pace: 'speech', frames: f });
    drawStage.handle({ type: 'feed', code: c, done: true });
  }, [code, frames]);
  const ran = (await sent('programRan'))[0];
  const lines = (await sent('line', ran.lines)).map(m => m.text);
  const { cues, end } = timelineOf(lines);
  const report = { lines: lines.length, seconds: +end.toFixed(2) };
  const cueMessage = (cue, at) => ({ type: cue.starts ? 'lineStarted' : 'lineEnded', k: cue.k, ...(at === undefined ? {} : { at }) });
  if (frames) {
    // Each frame: the cues due by its time, the clock set to it, then a capture once the page says it is on screen.
    const FPS = 30, count = Math.ceil(end * FPS);
    let next = 0;
    const spent = [];
    for (let n = 0; n <= count; n++) {
      const t = n / FPS;
      const due = [];
      for (; next < cues.length && cues[next].at <= t; next++) due.push(cueMessage(cues[next], cues[next].at));
      const started = Date.now();
      await page.evaluate(([messages, at, seq]) => new Promise(resolve => {
        for (const m of messages) drawStage.handle(m);
        window.__app = m => { if (m.type === 'frameReady' && m.seq === seq) resolve(); };
        drawStage.handle({ type: 'frameAt', t: at, seq });
      }), [due, t, n]);
      await page.screenshot({ path: path.join(dir, `f${String(n).padStart(5, '0')}.jpg`), type: 'jpeg', quality: 90 });
      spent.push(Date.now() - started);
    }
    report.frames = count + 1;
    report.msPerFrame = { average: Math.round(spent.reduce((a, b) => a + b, 0) / spent.length), slowest: Math.max(...spent) };
    report.finished = (await page.evaluate(() => window.__sent.some(m => m.type === 'finished')));
    report.stage = await stageState();
    report.errors = await page.evaluate(() => window.__sent.filter(m => m.type === 'error').map(m => m.text));
    report.pageErrors = pageErrors.slice();
    execFileSync('ffmpeg', ['-y', '-loglevel', 'error', '-framerate', String(FPS), '-i', path.join(dir, 'f%05d.jpg'),
      '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-crf', '18', path.join(out, `${name}-30ips-image-par-image.mp4`)]);
    fs.copyFileSync(path.join(dir, `f${String(count).padStart(5, '0')}.jpg`), path.join(out, 'fin-dessin-direct.jpg'));
    // The same drawing played back from its recording, with no program: it must end the same.
    await page.evaluate(() => drawStage.handle({ type: 'exportRecording' }));
    const recording = (await sent('recordingData'))[0].data;
    fs.writeFileSync(path.join(out, 'recording.json'), JSON.stringify(recording));
    report.recording = { results: recording.results.length, bytes: JSON.stringify(recording).length, hasProgram: JSON.stringify(recording).includes('step(') };
    await page.evaluate(() => { window.__sent.length = 0; });
    hits = [];
    await page.evaluate(data => drawStage.handle({ type: 'playRecording', data, frames: true }), recording);
    const replayLines = (await sent('programRan'))[0].lines;
    next = 0;
    for (let n = 0; n <= count; n++) {
      const t = n / FPS;
      const due = [];
      for (; next < cues.length && cues[next].at <= t; next++) due.push(cueMessage(cues[next], cues[next].at));
      await page.evaluate(([messages, at]) => { for (const m of messages) drawStage.handle(m); drawStage.handle({ type: 'frameAt', t: at }); }, [due, t]);
    }
    await page.evaluate(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r))));
    await page.screenshot({ path: path.join(out, 'fin-dessin-rejoue.jpg'), type: 'jpeg', quality: 90 });
    report.replay = { lines: replayLines, finished: await page.evaluate(() => window.__sent.some(m => m.type === 'finished')),
      workerStarted: hits.includes('/stage-worker.js') };
  } else {
    // As before: the cues on the real clock, a capture, 55 ms, the next capture; then 15 fps from the latest capture.
    const started = Date.now();
    const shots = [];
    let next = 0;
    for (;;) {
      const t = (Date.now() - started) / 1000;
      const due = [];
      for (; next < cues.length && cues[next].at <= t; next++) due.push(cueMessage(cues[next]));
      if (due.length) await page.evaluate(messages => { for (const m of messages) drawStage.handle(m); }, due);
      const file = path.join(dir, `c${String(shots.length).padStart(5, '0')}.jpg`);
      await page.screenshot({ path: file, type: 'jpeg', quality: 90 });
      shots.push({ at: (Date.now() - started) / 1000, file });
      if (t >= end) break;
      await new Promise(r => setTimeout(r, 55));
    }
    const gaps = shots.slice(1).map((s, i) => s.at - shots[i].at);
    report.captures = shots.length;
    report.capturesPerSecond = +(shots.length / shots[shots.length - 1].at).toFixed(1);
    report.gapMs = { average: Math.round(1000 * gaps.reduce((a, b) => a + b, 0) / gaps.length), longest: Math.round(1000 * Math.max(...gaps)) };
    const FPS = 15, list = [];
    let shown = 0, repeated = 0;
    for (let n = 0; n * (1 / FPS) <= shots[shots.length - 1].at; n++) {
      while (shown + 1 < shots.length && shots[shown + 1].at <= n / FPS) shown++;
      if (list.length && list[list.length - 1] === shots[shown].file) repeated++;
      list.push(shots[shown].file);
    }
    report.videoFrames = list.length;
    report.repeatedFrames = repeated;
    fs.writeFileSync(path.join(dir, 'list.txt'), list.map(f => `file '${f}'\nduration ${1 / FPS}`).join('\n'));
    execFileSync('ffmpeg', ['-y', '-loglevel', 'error', '-f', 'concat', '-safe', '0', '-i', path.join(dir, 'list.txt'),
      '-r', String(FPS), '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-crf', '18', path.join(out, `${name}-avant-temps-reel-15ips.mp4`)]);
  }
  console.log(JSON.stringify(report, null, 2));
}


// An exported animation in a browser, from the disk: what it asks of the network (nothing may leave), what it logs, and
// how it plays with its own controls.
async function playExport(file) {
  const exported = await browser.newContext({ viewport: { width: 1280, height: 720 } });
  // The voice: Chromium headless plays it without a speaker once a click has started it.
  const tab = await exported.newPage();
  const requests = [], problems = [];
  tab.on('request', request => { if (!/^(data|file):/.test(request.url())) requests.push(request.url()); });
  const errorsOnly = [];
  tab.on('console', msg => { if (msg.type() === 'error' || msg.type() === 'warning') problems.push(msg.text().slice(0, 200)); if (msg.type() === 'error') errorsOnly.push(msg.text().slice(0, 200)); });
  tab.on('pageerror', error => { problems.push('page error: ' + error.message); errorsOnly.push('page error: ' + error.message); });
  await tab.goto('file://' + path.resolve(file));
  await tab.waitForFunction(() => window.pleyPlayer, null, { timeout: 20000 });
  const shot = name => tab.screenshot({ path: path.join(out, `export-${name}.png`) });
  await shot('0-affiche');
  const report = { end: await tab.evaluate(() => window.pleyPlayer.end) };
  await tab.click('#player .play');
  await tab.waitForTimeout(2500);
  await shot('1-lecture-2s');
  report.voiceWithTheFirstLine = await tab.evaluate(() => window.pleyPlayer.speaking);
  await tab.keyboard.press('Space');
  const pausedAt = await tab.evaluate(() => window.pleyPlayer.time);
  await tab.waitForTimeout(800);
  report.pauseHolds = Math.abs(await tab.evaluate(() => window.pleyPlayer.time) - pausedAt) < 0.001;
  report.voiceStopsOnPause = !(await tab.evaluate(() => window.pleyPlayer.speaking));
  await tab.evaluate(() => window.pleyPlayer.jumpTo(window.pleyPlayer.end * 0.6));
  await tab.waitForTimeout(300);
  await shot('2-saut-60pc');
  report.jumped = +(await tab.evaluate(() => window.pleyPlayer.time)).toFixed(2);
  await tab.click('#player .restart');
  report.restarted = await tab.evaluate(() => window.pleyPlayer.time);
  await tab.click('#player .play');
  // Five screenshots while it plays on (export-lecture-1 … 5), with the player's time at each, to compare.
  report.playing = [];
  for (let k = 1; k <= 5; k++) {
    await tab.waitForTimeout(report.end * 1000 / 6);
    report.playing.push(+(await tab.evaluate(() => window.pleyPlayer.time)).toFixed(2));
    await shot(`lecture-${k}`);
  }
  await tab.waitForTimeout(Math.max(0, report.end - await tab.evaluate(() => window.pleyPlayer.time) + 0.8) * 1000);
  await shot('3-fin');
  report.finishedAtEnd = await tab.evaluate(() => window.pleyPlayer.time >= window.pleyPlayer.end - 0.01);
  report.playLabel = await tab.textContent('#player .play .label');
  await tab.setViewportSize({ width: 820, height: 900 });
  await tab.waitForTimeout(400);
  await shot('4-fenetre-etroite');
  report.requests = requests;
  report.problems = problems;
  // Problems that are errors (console errors and page errors), apart from warnings such as headless WebGL's driver notes.
  report.errors = errorsOnly;
  console.log(JSON.stringify(report, null, 2));
  await exported.close();
}


// `traits`: how the pen's strokes look and move, to compare before and after a change of the stroke drawing. On the
// page's virtual clock (frameAt), so every run is the same: a gallery of the drawing's strokes (line, arrow, circle,
// rectangle, triangle, curve) on a card, then the annotation sample over the fake screen in the light and dark themes,
// Windows high contrast (forced colours) and « Réduire les animations ». For each: the end, and a contact sheet of the
// strokes being drawn (every 1/10 s for the gallery, 1/15 s for the annotations, while a stroke is under way, cropped round it). Needs ffmpeg for the sheets.
async function strokeSheets() {
  const bridge = () => {
    window.__sent = [];
    window.chrome = { webview: {
      postMessage: m => {
        window.__sent.push(m);
        if (m.type === 'frameReady' && window.__frame) { const done = window.__frame; window.__frame = null; done(); } else if (window.__app) window.__app(m);
      },
      addEventListener: (type, fn) => { if (type === 'message') window.__host = fn; },
    } };
  };
  const open = async options => {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 720 }, deviceScaleFactor: 2, ...options });
    await ctx.addInitScript(bridge);
    const tab = await ctx.newPage();
    await tab.goto(base + '/index.html');
    await tab.waitForFunction(() => window.drawStage);
    return { ctx, tab };
  };
  const frame = (tab, t) => tab.evaluate(at => new Promise(resolve => {
    window.__frame = resolve;
    drawStage.handle({ type: 'frameAt', t: at, seq: Math.round(at * 30) });
  }), t);
  const finished = tab => tab.evaluate(() => window.__sent.some(m => m.type === 'finished'));
  const errors = tab => tab.evaluate(() => window.__sent.filter(m => m.type === 'error').map(m => m.text));
  const dir = path.join(out, 'images');
  fs.mkdirSync(dir, { recursive: true });
  // Contact sheets of 24 crops (6 × 4), each crop fitted into 480 × 270 first (the crops differ in size).
  const sheet = (prefix, name) => {
    const files = fs.readdirSync(dir).filter(f => f.startsWith(prefix) && f.endsWith('.png')).sort();
    files.forEach((f, i) => execFileSync('ffmpeg', ['-y', '-loglevel', 'error', '-i', path.join(dir, f), '-vf',
      'scale=480:270:force_original_aspect_ratio=decrease,pad=480:270:(ow-iw)/2:(oh-ih)/2:white', path.join(dir, `fit-${prefix}${String(i).padStart(3, '0')}.png`)]));
    for (let k = 0; k * 24 < files.length; k++) {
      execFileSync('ffmpeg', ['-y', '-loglevel', 'error', '-start_number', String(k * 24), '-framerate', '1', '-i', path.join(dir, `fit-${prefix}%03d.png`),
        '-vf', 'tile=6x4:padding=4:color=white', '-frames:v', '1', path.join(out, name.replace('.png', `-${k + 1}.png`))]);
    }
  };
  // The box round the stroke being drawn now (a stage animation part way through), or null.
  const drawing = tab => tab.evaluate(() => {
    for (const animation of document.getAnimations()) {
      const target = animation.effect && animation.effect.target, progress = animation.effect && animation.effect.getComputedTiming().progress;
      if (!target || !target.closest || !target.closest('#stage') || !(progress > 0 && progress < 1)) continue;
      let group = target;
      while (group.parentNode && group.parentNode.id !== 'stage') group = group.parentNode;
      if (group.dataset && group.dataset.kind === 'card') continue;
      const r = group.getBoundingClientRect();
      const w = Math.max(320, r.width + 100), h = Math.max(180, r.height + 100);
      const x = Math.max(0, Math.min(1280 - w, r.left + r.width / 2 - w / 2)), y = Math.max(0, Math.min(720 - h, r.top + r.height / 2 - h / 2));
      return { x, y, width: Math.min(w, 1280), height: Math.min(h, 720) };
    }
    return null;
  });
  const capture = async (tab, file) => {
    const clip = await drawing(tab);
    if (!clip) return false;
    await tab.screenshot({ path: path.join(dir, file), clip, scale: 'css' });
    return true;
  };
  const report = {};

  // The drawing's strokes.
  const gallery = [
    "step(1); say('Un trait, une flèche courbe, un cercle et un cadre, tracés à la main devant vous.')",
    "card(40, 40, 1200, 640, {title: 'Traits'})",
    "line([[100, 170], [600, 190]], {color: 'ink', width: 4})",
    "arrow([[120, 330], [330, 250], [580, 300]], {color: 'blue', width: 4})",
    "circle(860, 230, 110, {color: 'red', width: 4})",
    "step(2); say('Puis un rectangle, un triangle, une courbe et une flèche droite.')",
    "rect(100, 420, 300, 180, {color: 'green', width: 4})",
    "poly([[520, 600], [640, 420], [760, 600]], {color: 'purple', width: 4})",
    "curve([[860, 600], [960, 430], [1060, 600], [1160, 450]], {color: 'orange', width: 5})",
    "arrow([[1130, 110], [1130, 330]], {color: 'teal'})",
  ].join('\n');
  {
    const { ctx, tab } = await open({});
    await tab.evaluate(c => {
      document.documentElement.style.background = '#3b4252';
      drawStage.handle({ type: 'beginStream', w: 1280, h: 720, pace: 'estimate', frames: true });
      drawStage.handle({ type: 'feed', code: c, done: true });
    }, gallery);
    await tab.waitForFunction(() => window.__sent.some(m => m.type === 'programRan'), null, { timeout: 20000 });
    let shot = 0, n = 0;
    for (; n <= 30 * 30; n++) {
      await frame(tab, n / 30);
      if (n % 3 === 0 && shot < 96 && await capture(tab, `g${String(shot).padStart(3, '0')}.png`)) shot++;
      if (await finished(tab)) break;
    }
    await tab.screenshot({ path: path.join(out, 'traits-galerie-fin.png') });
    // How heavy the drawing is once drawn: its SVG nodes, path data and masks still there.
    const weight = () => tab.evaluate(() => ({ nodes: document.querySelectorAll('#stage *').length, masks: document.querySelectorAll('#stage mask').length,
      pathData: [...document.querySelectorAll('#stage path')].reduce((sum, p) => sum + (p.getAttribute('d') || '').length, 0) }));
    report.gallery = { frames: n, finished: await finished(tab), errors: await errors(tab), onTheVirtualClock: await weight() };
    await tab.evaluate(() => drawStage.handle({ type: 'frameAt', t: null }));
    await tab.waitForTimeout(300);
    report.gallery.backOnTheRealClock = await weight();
    sheet('g', 'traits-galerie-planche.png');
    await ctx.close();
  }

  // The annotations over the fake screen.
  const program = fs.readFileSync(path.join(assets, 'samples', 'annotation-ventes-fr.js'), 'utf8');
  const runs = [['clair', 'light', {}, true], ['sombre', 'dark', {}, false],
    ['contraste', 'light', { forcedColors: 'active' }, false], ['sans-animation', 'light', { reducedMotion: 'reduce' }, true]];
  for (const [name, theme, options, withSheet] of runs) {
    const { ctx, tab } = await open(options);
    await tab.evaluate(fakeScreen, theme);
    await tab.evaluate(c => {
      drawStage.handle({ type: 'beginStream', w: 1280, h: 720, pace: 'estimate', frames: true });
      drawStage.handle({ type: 'feed', code: c, done: true });
    }, program);
    const prefix = `a-${name}-`;
    let shot = 0, n = 0;
    for (; n <= 40 * 30; n++) {
      await frame(tab, n / 30);
      // The anchors are found on the real clock (120 ms): the virtual one waits for them a little, as the voice would.
      if (n % 3 === 0) await tab.waitForTimeout(20);
      if (withSheet && n % 2 === 0 && shot < 72 && await capture(tab, `${prefix}${String(shot).padStart(3, '0')}.png`)) shot++;
      if (await finished(tab)) break;
    }
    await tab.screenshot({ path: path.join(out, `traits-annotation-${name}-fin.png`) });
    await tab.screenshot({ path: path.join(out, `traits-annotation-${name}-zoom.png`), clip: { x: 40, y: 80, width: 880, height: 300 } });
    report[name] = { frames: n, marks: await tab.evaluate(() => document.querySelectorAll('#stage .a-mark').length), finished: await finished(tab), errors: await errors(tab) };
    if (withSheet) sheet(prefix, `traits-annotation-${name}-planche.png`);
    await ctx.close();
  }
  console.log(JSON.stringify(report, null, 2));
}


// What the stage holds now: its SVG nodes, the 3D figures' canvases and every word written (texts and 3D tags).
function stageState() {
  return page.evaluate(() => ({
    nodes: document.querySelectorAll('#stage *').length,
    canvases: document.querySelectorAll('canvas').length,
    texts: [...document.querySelectorAll('svg text')].map(t => t.textContent.trim()).filter(Boolean),
  }));
}

// `followup`: a drawing, then a follow-up that keeps it (keep()), both on the virtual clock at 30 fps, as the app's
// DrawStageController.Continue sends it: continueStream, then the follow-up's program fed to the same page and worker.
async function followUp() {
  const read = sample => {
    const text = fs.readFileSync(path.join(assets, 'samples', sample), 'utf8');
    return sample.endsWith('.md') ? text.slice(text.indexOf('```js') + 5, text.lastIndexOf('```')) : text;
  };
  const first = read(extra || 'jet-engine-cutaway-3d.js');
  const second = read(process.argv[6] || 'jet-engine-followup-reply.md');
  const dir = path.join(out, 'followup');
  fs.mkdirSync(dir, { recursive: true });
  await page.evaluate(() => { document.documentElement.style.background = '#3b4252'; });
  const FPS = 30;
  let n = 0;
  // One program's beats on the frames from `from` seconds on: its lines' cues, a frame each 1/30 s, until it is finished.
  const play = async (from, beginMessage) => {
    await page.evaluate(() => { window.__sent.length = 0; });
    await page.evaluate(([b, c]) => { drawStage.handle(b); drawStage.handle({ type: 'feed', code: c, done: true }); }, [beginMessage, beginMessage.code]);
    const ran = (await sent('programRan'))[0];
    const lines = (await sent('line', ran.lines)).map(m => m.text);
    const { cues, end } = timelineOf(lines);
    let next = 0;
    const last = n + Math.ceil(end * FPS);
    for (; n <= last; n++) {
      const t = n / FPS, due = [];
      for (; next < cues.length && from + cues[next].at <= t; next++) due.push({ type: cues[next].starts ? 'lineStarted' : 'lineEnded', k: cues[next].k, at: from + cues[next].at });
      await page.evaluate(([messages, at, seq]) => new Promise(resolve => {
        for (const m of messages) drawStage.handle(m);
        window.__app = m => { if (m.type === 'frameReady' && m.seq === seq) resolve(); };
        drawStage.handle({ type: 'frameAt', t: at, seq });
      }), [due, t, n]);
      await page.screenshot({ path: path.join(dir, `f${String(n).padStart(5, '0')}.jpg`), type: 'jpeg', quality: 90 });
    }
    return { lines, seconds: +end.toFixed(2), finished: await page.evaluate(() => window.__sent.some(m => m.type === 'finished')),
      errors: await page.evaluate(() => window.__sent.filter(m => m.type === 'error').map(m => m.text)),
      logs: await page.evaluate(() => window.__sent.filter(m => m.type === 'log').map(m => m.text)) };
  };
  const report = {};
  report.first = await play(0, { type: 'beginStream', w: 1280, h: 720, pace: 'speech', frames: true, code: first });
  report.first.lastFrame = n - 1;
  report.first.stage = await stageState();
  await page.screenshot({ path: path.join(out, 'suite-1-premier-dessin.png') });
  const t0 = n / FPS;
  report.second = await play(t0, { type: 'continueStream', pace: 'speech', code: second });
  report.second.firstFrame = report.first.lastFrame + 1;
  report.second.lastFrame = n - 1;
  report.second.stage = await stageState();
  await page.screenshot({ path: path.join(out, 'suite-2-apres-suite.png') });
  const before = report.first.stage, after = report.second.stage;
  report.firstDrawingStays = after.nodes >= before.nodes && before.texts.every(t => after.texts.includes(t));
  report.newWords = after.texts.filter(t => !before.texts.includes(t));
  report.pageErrors = pageErrors.slice();
  execFileSync('ffmpeg', ['-y', '-loglevel', 'error', '-framerate', String(FPS), '-i', path.join(dir, 'f%05d.jpg'),
    '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-crf', '18', path.join(out, 'suite-30ips.mp4')]);
  console.log(JSON.stringify(report, null, 2));
}
