// PleyCompanion drawing stage: anchored annotations (lot A1 of docs/etudes/annotation-contextuelle.md).
//
// The model names what it talks about ("find('Total', {near: [x, y]})") and the app finds it on the real screen
// (Core/Annotations). This file asks the app for each anchor (anchorWanted), waits for its reply (anchor) before the
// marks on it are drawn, and draws them by hand in PleyCompanion's violet, as a person beside you would with a pen:
// a wobbly underline, a loose loop, a marker sweep, a curved arrow, a short note in a graphite bubble, a numbered dot.
// It never draws more precision than the app found: an element gets its real outline, a point a small ring, an
// estimate a dashed loop "environ ici", and a thing not found nothing at all. The pointer moves to what each line
// talks about (cursorTo). An annotation fades 8 s after it is done unless it is kept, and can be saved to Pley Notes.
//
// stage.js owns the program, the lines and the timing; it hands this file the anchored marks (do: 'anchor' and 'a.*')
// through window.PleyAnnotate. Nothing here runs model code: marks are plain data from stage-worker.js.
'use strict';

window.PleyAnnotate = (function () {
  // Pley.Cursor.Light / Pley.Accent → Pley.Cursor.Deep, over a graphite halo (Pley.Cursor.Outline); Pley.Bubble.*.
  const INK_FROM = '#C5ACFF', INK_TO = '#8E6BF2', HALO = '#17161E', HALO_OPACITY = 0.35;
  const SWEEP = '#C5ACFF', SWEEP_OPACITY = 0.28;
  const BUBBLE = '#17161E', BUBBLE_OPACITY = 0.9, BUBBLE_BORDER = '#454050', BUBBLE_TEXT = '#F5F2FC'; // as the written answers' bubbles
  const HOLD_SECONDS = 1.0;       // how long a due mark waits for its anchor before it is left out
  const CURSOR_GAP_SECONDS = 1.2; // the pointer moves on its own at most this often
  const FADE_AFTER_SECONDS = 8;   // AnnotationIntent.FadeAfterSeconds
  const FADE_MS = 600;
  const MAX_ANCHORS = 40;         // AnnotationSession.MaximumAnchors

  let kit = null;
  let anchors = new Map();        // id → {id, text, role, near, parent, nth, zone, state: 'waiting'|'asked'|'done', reply}
  let cursorLines = new Set();    // lines that move the pointer themselves (an explicit cursorTo)
  let cursorDoneLines = new Set();// lines where the pointer has moved
  let lastCursorAt = -Infinity;
  let notes = [];                 // the note bubbles' boxes, kept apart
  let annotated = [];             // {text, kind} for Pley Notes
  let placed = [];                // drawn marks that follow their anchors: {group, kind, anchor, from, origin, fromOrigin, to}
  let asked = 0, uid = 0;
  let kept = false, fadeTimer = 0, closeTimer = 0;

  const reducedMotion = () => !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
  const finite = v => typeof v === 'number' && isFinite(v);

  // Page pixels → canvas units (the canvas is the screenshot, fitted to the page): a note is the same size on any screen.
  function px(n) {
    const { W, H } = kit.size();
    const k = Math.min(window.innerWidth / W, window.innerHeight / H);
    return n / (k > 0 && isFinite(k) ? k : 1);
  }

  function bind(stageKit) { kit = stageKit; }

  function reset() {
    anchors = new Map();
    cursorLines = new Set();
    cursorDoneLines = new Set();
    lastCursorAt = -Infinity;
    notes = [];
    annotated = [];
    placed = [];
    asked = 0;
    kept = false;
    clearTimeout(fadeTimer);
    clearTimeout(closeTimer);
    if (kit) kit.svg.classList.remove('a-fading');
    document.body.classList.remove('annotating');
  }

  const active = () => anchors.size > 0;
  const owns = mark => !!mark && typeof mark.do === 'string' && mark.do.startsWith('a.');

  // ------------------------------------------------------------------ anchors
  function addAnchor(mark) {
    if (!kit || typeof mark.id !== 'string' || anchors.has(mark.id)) return;
    document.body.classList.add('annotating');
    const anchor = {
      id: mark.id, text: typeof mark.text === 'string' ? mark.text.slice(0, 80) : '', role: typeof mark.role === 'string' ? mark.role : null,
      near: Array.isArray(mark.near) ? mark.near : null, parent: typeof mark.within === 'string' ? mark.within : null,
      nth: finite(mark.nth) ? mark.nth : 0, zone: Array.isArray(mark.zone) ? mark.zone : null, state: 'waiting', reply: null,
    };
    anchors.set(anchor.id, anchor);
    if (++asked > MAX_ANCHORS) { settle(anchor, { precision: 'lost', source: 'limit' }); return; }
    ask(anchor);
  }

  // A word inside another anchor is looked for inside the other's real box, so it waits for that one first.
  function ask(anchor) {
    if (anchor.state !== 'waiting') return;
    const message = { type: 'anchorWanted', id: anchor.id, text: anchor.text };
    if (anchor.zone) message.zone = anchor.zone;
    if (anchor.role) message.role = anchor.role;
    if (anchor.near) message.near = anchor.near;
    if (anchor.nth) message.nth = anchor.nth;
    if (anchor.parent) {
      const parent = anchors.get(anchor.parent);
      if (!parent) { settle(anchor, { precision: 'lost', source: 'parent' }); return; }
      if (parent.state !== 'done') return; // asked when the parent settles
      const r = parent.reply;
      if (r.precision === 'lost') { settle(anchor, { precision: 'lost', source: 'parent' }); return; }
      if (r.precision === 'element') message.within = [r.x, r.y, r.w, r.h];
      else if (!message.near) message.near = [r.x + r.w / 2, r.y + r.h / 2];
    }
    anchor.state = 'asked';
    kit.send(message);
  }

  function settle(anchor, reply) {
    anchor.state = 'done';
    anchor.reply = reply;
    for (const child of anchors.values()) if (child.parent === anchor.id && child.state === 'waiting') ask(child);
  }

  // The app's reply: {id, precision: element|point|zone|lost, x, y, w, h, source, confidence}.
  function received(message) {
    const anchor = anchors.get(message.id);
    if (!anchor || anchor.state === 'done') return;
    const precision = ['element', 'point', 'zone', 'lost'].includes(message.precision) ? message.precision : 'lost';
    const boxed = [message.x, message.y, message.w, message.h].every(finite) && message.w > 0 && message.h > 0;
    settle(anchor, boxed || precision === 'lost'
      ? { precision: boxed ? precision : 'lost', x: message.x, y: message.y, w: message.w, h: message.h, source: String(message.source || '') }
      : { precision: 'lost', source: 'no box' });
    if (anchor.reply.precision === 'lost') kit.log(`annotation: anchor ${anchor.id} not found; its marks are left out`);
  }

  // Whether a due mark can be drawn now: 'paint', 'wait' (its anchor is still being found) or 'skip'.
  function gate(mark, t, finishing) {
    const ids = [mark.anchor, mark.from].filter(id => typeof id === 'string');
    let waiting = false;
    for (const id of ids) {
      const anchor = anchors.get(id);
      if (!anchor) { if (id === mark.anchor) return 'skip'; continue; }
      if (anchor.state !== 'done') waiting = true;
    }
    const target = anchors.get(mark.anchor);
    if (!waiting) return target.reply.precision === 'lost' ? 'skip' : 'paint';
    if (finishing) return target.state === 'done' && target.reply.precision !== 'lost' && target.sight !== 'lost' ? 'paint' : 'skip';
    if (mark.heldSince == null) mark.heldSince = t;
    if (t - mark.heldSince < HOLD_SECONDS) return 'wait';
    kit.log(`annotation: a ${mark.do.slice(2)} mark waited ${HOLD_SECONDS} s for its anchor and was left out`);
    return target.state === 'done' && target.reply.precision !== 'lost' && target.sight !== 'lost' ? 'paint' : 'skip';
  }

  // ------------------------------------------------------------------ timing
  function seconds(mark) {
    switch (mark.do) {
      case 'a.underline': return 0.55;
      case 'a.circle': return 0.75;
      case 'a.highlight': return 0.5;
      case 'a.arrow': return 0.7;
      case 'a.note': return 0.8;
      case 'a.badge': return 0.3;
      case 'a.cursor': return 0.05;
      default: return 0.2;
    }
  }

  // Marks are known before they are drawn: a line that moves the pointer itself isn't given an automatic move.
  function added(mark, line) {
    if (mark.do === 'a.cursor') cursorLines.add(line);
  }

  // ------------------------------------------------------------------ drawing by hand
  function inkFor(group, box) {
    const id = 'ink' + (++uid);
    const gradient = kit.el('linearGradient', { id, gradientUnits: 'userSpaceOnUse', x1: box.x, y1: box.y, x2: box.x + Math.max(1, box.w), y2: box.y + box.h });
    gradient.appendChild(kit.el('stop', { offset: 0, 'stop-color': INK_FROM }));
    gradient.appendChild(kit.el('stop', { offset: 1, 'stop-color': INK_TO }));
    const defs = kit.el('defs');
    defs.appendChild(gradient);
    group.appendChild(defs);
    return `url(#${id})`;
  }

  // One pen stroke through pts: a graphite halo under the violet line, drawn by hand from start to end (stage.js
  // inkStroke: thinner where the pen lands and lifts, slower in the bends), or faded in with « Réduire les animations ».
  // A dashed stroke (an estimate) stays an even line, faded in.
  function pen(group, pts, ink, width, seconds, delay, dashed, shape) {
    if (!dashed) {
      return kit.inkStroke(group, pts, Object.assign({ width, color: ink, halo: HALO, haloOpacity: HALO_OPACITY, haloWidth: px(3), seconds, delay,
        penClass: 'a-ink', haloClass: 'a-ink-halo', fade: reducedMotion() }, shape || {}));
    }
    const d = kit.smoothPath(pts);
    const halo = kit.el('path', { d, class: 'a-halo', stroke: HALO, 'stroke-opacity': HALO_OPACITY, 'stroke-width': width + px(3) });
    const line = kit.el('path', { d, class: 'a-pen', stroke: ink, 'stroke-width': width });
    for (const path of [halo, line]) path.setAttribute('stroke-dasharray', `${px(7)} ${px(6)}`);
    group.appendChild(halo);
    group.appendChild(line);
    for (const path of [halo, line]) path.animate([{ opacity: 0 }, { opacity: 0.6 }],
      { duration: Math.max(120, seconds * 1000), delay: (delay || 0) * 1000, fill: 'both' });
    return null;
  }

  const penWidth = r => clamp(r ? r.h * 0.11 : px(3.4), px(2.6), px(4.6));

  // A hand's underline: a little longer than the words (more past their end than before their start), a slight slant,
  // a slow wave rather than a ruler's line, and a small lift where the pen leaves the screen.
  function underlinePoints(r, rnd) {
    const over = Math.min(px(8), r.w * 0.06), y = r.y + r.h + Math.max(px(3), r.h * 0.12);
    const x0 = r.x - over * (0.5 + rnd() * 0.5), x1 = r.x + r.w + over * (0.9 + rnd() * 0.5);
    const slant = (rnd() - 0.5) * Math.min(px(5), r.w * 0.02), sag = (rnd() - 0.3) * Math.min(px(2.2), r.w * 0.01);
    const amp = Math.min(px(1.3), r.h * 0.06), waves = Math.max(1, Math.round((x1 - x0) / px(150))) + rnd() * 0.5, phase = rnd() * 6.3;
    const n = Math.max(4, Math.round((x1 - x0) / px(22))), pts = [];
    for (let i = 0; i <= n; i++) {
      const t = i / n;
      pts.push([x0 + (x1 - x0) * t, y + slant * (2 * t - 1) + sag * Math.sin(Math.PI * t) + amp * Math.sin(6.283 * waves * t + phase) * Math.sin(Math.PI * t)]);
    }
    const last = pts[pts.length - 1];
    pts.push([last[0] + px(4), last[1] - px(2.5)]);
    return pts;
  }

  // A loose loop round a box: started at its upper left as a hand would, a little tilted and egg-shaped, going on past
  // its start and wider on the way back, so its ends cross and overlap a little instead of closing neatly.
  function loopPoints(r, rnd, padding) {
    const cx = r.x + r.w / 2, cy = r.y + r.h / 2;
    const pad = padding != null ? padding : Math.max(px(7), r.h * 0.45);
    const rx = r.w / 2 + pad * 1.2, ry = r.h / 2 + pad;
    const start = -2.3 + (rnd() - 0.5) * 0.4, overshoot = 0.13 + rnd() * 0.07, p1 = rnd() * 6, p2 = rnd() * 6;
    const tilt = (rnd() - 0.5) * Math.min(0.12, 18 / Math.max(rx, 1)), drift = 0.05 + rnd() * 0.04;
    const cos = Math.cos(tilt), sin = Math.sin(tilt);
    const n = 56, out = [];
    for (let i = 0; i <= n * (1 + overshoot); i++) {
      const f = i / n, a = start + f * Math.PI * 2;
      const wobble = 1 + 0.03 * Math.sin(2 * a + p1) + 0.018 * Math.sin(3 * a + p2);
      const grow = 1 - drift * 0.4 + drift * smooth((f - 0.6) / 0.55);
      const x = Math.cos(a) * rx * wobble * grow, y = Math.sin(a) * ry * wobble * grow;
      out.push([cx + x * cos - y * sin, cy + x * sin + y * cos]);
    }
    return out;
  }
  const smooth = x => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

  // The point on box r's edge (plus a gap) on the way from p to its centre.
  function edgeToward(r, p, gap) {
    const cx = r.x + r.w / 2, cy = r.y + r.h / 2, dx = p[0] - cx, dy = p[1] - cy;
    if (!dx && !dy) return [cx, r.y - gap];
    const sx = dx ? (r.w / 2 + gap) / Math.abs(dx) : Infinity, sy = dy ? (r.h / 2 + gap) / Math.abs(dy) : Infinity;
    const s = Math.min(sx, sy, 1);
    return [cx + dx * s, cy + dy * s];
  }

  const boxOf = reply => ({ x: reply.x, y: reply.y, w: reply.w, h: reply.h });
  const centreOf = r => [r.x + r.w / 2, r.y + r.h / 2];
  const overlaps = (a, b) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
  const insideCanvas = (b, margin) => { const { W, H } = kit.size(); return b.x >= margin && b.y >= margin && b.x + b.w <= W - margin && b.y + b.h <= H - margin; };
  const otherBoxes = except => [...anchors.values()].filter(a => a.id !== except && a.reply && a.reply.precision !== 'lost').map(a => boxOf(a.reply));

  // Where an arrow with no "from" starts: a free spot a short way off, up-left first (a hand comes from there).
  function freeStart(r, id) {
    const reach = Math.max(px(90), Math.min(px(140), r.h * 3));
    const others = otherBoxes(id).concat(notes);
    const [cx, cy] = centreOf(r);
    for (const angle of [-2.4, 2.5, -0.75, 0.7, -1.57, 1.57, Math.PI, 0]) {
      const p = [cx + Math.cos(angle) * (r.w / 2 + reach), cy + Math.sin(angle) * (r.h / 2 + reach * 0.7)];
      const spot = { x: p[0] - px(20), y: p[1] - px(20), w: px(40), h: px(40) };
      if (insideCanvas(spot, px(6)) && !others.some(o => overlaps(o, spot))) return p;
    }
    return [cx - r.w / 2 - reach, cy - reach * 0.7];
  }

  // A hand's arrow: one curved stroke, bent more near its start than its end (a wrist's arc), then the head in two
  // gestures, a barb drawn into the tip and the other drawn out of it.
  function curvedArrow(group, from, to, ink, width, seconds, rnd) {
    const dx = to[0] - from[0], dy = to[1] - from[1], d = Math.hypot(dx, dy) || 1;
    const bend = (rnd() < 0.5 ? -1 : 1) * Math.min(px(60), d * 0.22);
    const nx = -dy / d, ny = dx / d, b1 = bend * (1.05 + rnd() * 0.25), b2 = bend * (0.55 + rnd() * 0.25);
    const c1 = [from[0] + dx / 3 + nx * b1, from[1] + dy / 3 + ny * b1], c2 = [from[0] + dx * 2 / 3 + nx * b2, from[1] + dy * 2 / 3 + ny * b2];
    const pts = [];
    for (let i = 0; i <= 10; i++) {
      const t = i / 10, u = 1 - t, a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, e = t * t * t;
      pts.push([a * from[0] + b * c1[0] + c * c2[0] + e * to[0], a * from[1] + b * c1[1] + c * c2[1] + e * to[1]]);
    }
    const head = 0.085, shaft = Math.max(0.1, seconds - 2 * head - 0.03);
    const drawn = pen(group, pts, ink, width, shaft, 0, false, kit.SHAFT);
    const angle = drawn ? drawn.angle : Math.atan2(to[1] - c2[1], to[0] - c2[0]), size = clamp(d * 0.16, px(10), px(17));
    kit.arrowHead(to, angle, size, rnd).forEach((barb, k) =>
      pen(group, barb, ink, width * 0.92, head, shaft + 0.015 + k * (head + 0.015), false, Object.assign({ into: drawn }, k ? kit.HEAD_OUT : kit.HEAD_INTO)));
  }

  // A soft marker sweep behind a phrase, wiped on from left to right: a band with slightly wavy edges and slanted,
  // chisel-like ends, a touch higher at its end than at its start, as a felt pen pulled across.
  function sweep(group, r, seconds, rnd) {
    const top = r.y + r.h * 0.08, bottom = r.y + r.h * 1.02, l = r.x - px(4), rr = r.x + r.w + px(4);
    const rise = (rnd() - 0.35) * Math.min(px(3), r.w * 0.012), amp = Math.min(px(1), r.h * 0.05), phase = rnd() * 6.3;
    const n = Math.max(3, Math.round((rr - l) / px(24))), upper = [], lower = [];
    for (let i = 0; i <= n; i++) {
      const t = i / n, x = l + (rr - l) * t, lift = -rise * t;
      upper.push([x + (i === 0 ? px(3) : i === n ? -px(1) : 0), top + lift + amp * Math.sin(9 * t + phase)]);
      lower.push([x + (i === 0 ? -px(1) : i === n ? px(3) : 0), bottom + lift + amp * Math.sin(7 * t + phase + 2)]);
    }
    const f = p => p[0].toFixed(1) + ' ' + p[1].toFixed(1);
    const d = 'M' + upper.map(f).join('L') + 'L' + lower.reverse().map(f).join('L') + 'Z';
    const band = kit.el('path', { d, class: 'a-sweep', fill: SWEEP, 'fill-opacity': SWEEP_OPACITY, stroke: 'none' });
    group.appendChild(band);
    if (reducedMotion()) {
      band.animate([{ opacity: 0 }, { opacity: 1 }], { duration: Math.max(120, seconds * 1000), fill: 'both' });
      return;
    }
    const id = 'sweep' + (++uid), clip = kit.el('clipPath', { id });
    const wipe = kit.el('rect', { x: l - px(4), y: top - px(6), width: 0, height: bottom - top + px(12) });
    clip.appendChild(wipe);
    group.appendChild(clip);
    band.setAttribute('clip-path', `url(#${id})`);
    wipe.animate([{ width: '0px' }, { width: `${rr - l + px(8)}px` }],
      { duration: seconds * 1000, easing: 'cubic-bezier(.45,.05,.35,1)', fill: 'forwards' });
  }

  // A short note in a graphite bubble beside the thing, a thin violet line to it.
  function note(group, r, words, side, ink, seconds, anchorId) {
    const size = px(13), padX = px(10), padY = px(6), gap = Math.max(px(22), r.h * 0.55 + px(14)); // clear of a loop round it
    const probe = kit.el('text', { class: 'a-note-text', 'font-size': size, visibility: 'hidden' });
    probe.textContent = words;
    kit.svg.appendChild(probe);
    const measured = probe.getBBox();
    probe.remove();
    const w = measured.width + 2 * padX, h = Math.max(measured.height, size * 1.2) + 2 * padY;
    const [cx, cy] = centreOf(r);
    const spots = {
      right: { x: r.x + r.w + gap, y: cy - h / 2 }, left: { x: r.x - gap - w, y: cy - h / 2 },
      above: { x: cx - w / 2, y: r.y - gap - h }, below: { x: cx - w / 2, y: r.y + r.h + gap },
    };
    const order = [side, 'right', 'left', 'below', 'above'].filter((s, i, all) => spots[s] && all.indexOf(s) === i);
    const others = otherBoxes(anchorId).concat(notes);
    const fits = s => { const b = Object.assign({ w, h }, spots[s]); return insideCanvas(b, px(4)) && !others.some(o => overlaps(o, b)); };
    const chosen = order.find(fits) || order.find(s => insideCanvas(Object.assign({ w, h }, spots[s]), px(4))) || 'right';
    const box = Object.assign({ w, h }, spots[chosen]);
    const { W, H } = kit.size();
    box.x = clamp(box.x, px(4), Math.max(px(4), W - w - px(4)));
    box.y = clamp(box.y, px(4), Math.max(px(4), H - h - px(4)));
    notes.push(box);

    const leaderFrom = edgeToward(box, centreOf(r), px(2)), leaderTo = edgeToward(r, centreOf(box), px(4));
    const leaderSeconds = Math.min(0.3, seconds * 0.35);
    // The line to the thing: a short hand stroke with a slight sag, from the bubble to a dot.
    const lx = leaderTo[0] - leaderFrom[0], ly = leaderTo[1] - leaderFrom[1], ld = Math.hypot(lx, ly) || 1, sag = Math.min(px(4), ld * 0.06);
    const leaderMid = [(leaderFrom[0] + leaderTo[0]) / 2 + (-ly / ld) * sag * (lx >= 0 ? 1 : -1), (leaderFrom[1] + leaderTo[1]) / 2 + (lx / ld) * sag * (lx >= 0 ? 1 : -1)];
    pen(group, [leaderFrom, leaderMid, leaderTo], ink, px(2.2), leaderSeconds, 0, false, { landing: 0.6, lifting: 0.7 });
    const dot = kit.el('circle', { cx: leaderTo[0], cy: leaderTo[1], r: px(3), class: 'a-dot', fill: INK_TO, stroke: HALO, 'stroke-opacity': HALO_OPACITY, 'stroke-width': px(1) });
    group.appendChild(dot);

    const bubble = kit.el('g', { class: 'a-note' });
    bubble.appendChild(kit.el('rect', { x: box.x, y: box.y, width: w, height: h, rx: px(8), fill: BUBBLE, 'fill-opacity': BUBBLE_OPACITY, stroke: BUBBLE_BORDER, 'stroke-width': px(1) }));
    bubble.appendChild(kit.el('rect', { x: box.x + px(1), y: box.y + px(5), width: px(3), height: h - px(10), rx: px(1.5), fill: INK_FROM, class: 'a-note-accent' }));
    const text = kit.el('text', { class: 'a-note-text', x: box.x + padX, y: box.y + h / 2, 'font-size': size, 'dominant-baseline': 'central', fill: BUBBLE_TEXT });
    text.textContent = words;
    bubble.appendChild(text);
    group.appendChild(bubble);
    const lift = reducedMotion() ? [{ opacity: 0 }, { opacity: 1 }] : [{ opacity: 0, transform: `translateY(${px(4)}px)` }, { opacity: 1, transform: 'translateY(0)' }];
    bubble.animate(lift, { duration: Math.max(150, (seconds - leaderSeconds) * 1000), delay: leaderSeconds * 1000, easing: 'ease-out', fill: 'both' });
  }

  function badge(group, r, label, seconds) {
    const radius = px(11), { W, H } = kit.size();
    const at = [clamp(r.x - radius * 0.6, radius + px(2), W - radius - px(2)), clamp(r.y - radius * 0.6, radius + px(2), H - radius - px(2))];
    const node = kit.el('g', { class: 'a-badge' });
    node.appendChild(kit.el('circle', { cx: at[0], cy: at[1], r: radius, fill: INK_TO, stroke: HALO, 'stroke-opacity': 0.6, 'stroke-width': px(1.5) }));
    const text = kit.el('text', { class: 'a-badge-text', x: at[0], y: at[1], 'font-size': px(13), 'text-anchor': 'middle', 'dominant-baseline': 'central', fill: '#FFFFFF' });
    text.textContent = label;
    node.appendChild(text);
    group.appendChild(node);
    node.style.transformBox = 'fill-box';
    node.style.transformOrigin = 'center';
    node.animate(reducedMotion() ? [{ opacity: 0 }, { opacity: 1 }] : [{ transform: 'scale(0)' }, { transform: 'scale(1.18)' }, { transform: 'scale(1)' }],
      { duration: Math.max(150, seconds * 1000), easing: 'ease-out', fill: 'both' });
  }

  // Where the pointer goes for a box: just past its lower right corner, so its arrow points at the thing without
  // covering the words.
  const cursorPoint = r => [r.x + r.w + px(4), r.y + r.h * 0.7];

  function moveCursor(anchor, t) {
    const r = anchor.now || boxOf(anchor.reply);
    const label = anchor.text ? (anchor.text.length > 32 ? anchor.text.slice(0, 31) + '…' : anchor.text) : '';
    const at = anchor.reply.precision === 'element' ? cursorPoint(r) : centreOf(r);
    kit.send({ type: 'cursorTo', at: [Math.round(at[0]), Math.round(at[1])], label });
    lastCursorAt = t;
  }

  function remember(anchor, kind, extra) {
    const precise = anchor.reply.precision !== 'zone';
    const base = anchor.text || 'zone de l’écran';
    const text = (extra ? `${base} : ${extra}` : base).slice(0, 120);
    const entry = { text, kind: precise ? kind : 'zone' };
    if (!annotated.some(a => a.text === entry.text && a.kind === entry.kind) && annotated.length < 40) annotated.push(entry);
  }

  // ------------------------------------------------------------------ painting one mark
  function paint(m, seconds, group, rnd, line) {
    const anchor = anchors.get(m.anchor);
    if (!anchor || !anchor.reply || anchor.reply.precision === 'lost') return;
    const t = kit.now();
    // Where the thing is now: it may have moved (the page scrolled) since the app found it.
    const reply = anchor.reply, r = anchor.now || boxOf(reply), precision = reply.precision;
    group.setAttribute('data-kind', 'annotation');
    group.setAttribute('class', 'a-mark');

    // The pointer goes with the first mark of each line, unless the line moves it itself.
    if (m.do !== 'a.cursor' && !cursorLines.has(line) && !cursorDoneLines.has(line) && t - lastCursorAt >= CURSOR_GAP_SECONDS) {
      cursorDoneLines.add(line);
      moveCursor(anchor, t);
    }

    if (m.do === 'a.cursor') {
      cursorDoneLines.add(line);
      if (anchor.sight !== 'hidden') moveCursor(anchor, t);
      return;
    }
    const follow = { group, kind: m.do, anchor: anchor.id, origin: r };
    group.dataset.anchor = anchor.id;
    group.dataset.mark = m.do;
    placed.push(follow);
    if (anchor.sight === 'hidden') group.style.opacity = '0';
    const ink = inkFor(group, { x: r.x - px(20), y: r.y - px(20), w: r.w + px(40), h: r.h + px(40) });
    const width = penWidth(precision === 'element' ? r : null);
    switch (m.do) {
      case 'a.underline': case 'a.circle': case 'a.highlight': {
        if (precision === 'zone' || precision === 'point') {
          // Only a point or a guess: a small ring or a dashed loop "about here", once per anchor.
          if (anchor.outlined) return;
          anchor.outlined = true;
          if (precision === 'zone') pen(group, loopPoints(r, rnd, px(4)), ink, px(2.6), seconds, 0, true);
          else pen(group, loopPoints(r, rnd, px(6)), ink, width, seconds, 0);
          remember(anchor, 'circle');
          return;
        }
        if (m.do === 'a.underline') { pen(group, underlinePoints(r, rnd), ink, width, seconds, 0, false, { landing: 0.4, lifting: 0.25 }); remember(anchor, 'underline'); }
        else if (m.do === 'a.circle') { pen(group, loopPoints(r, rnd), ink, width, seconds, 0, false, { landing: 0.5, lifting: 0.35 }); remember(anchor, 'circle'); }
        else { sweep(group, r, seconds, rnd); remember(anchor, 'highlight'); }
        return;
      }
      case 'a.arrow': {
        const fromAnchor = typeof m.from === 'string' ? anchors.get(m.from) : null;
        let from = null;
        if (fromAnchor && fromAnchor.reply && fromAnchor.reply.precision !== 'lost') from = edgeToward(fromAnchor.now || boxOf(fromAnchor.reply), centreOf(r), px(6));
        else if (Array.isArray(m.fromAt) && finite(m.fromAt[0]) && finite(m.fromAt[1])) from = m.fromAt;
        if (!from) from = freeStart(r, anchor.id);
        const to = edgeToward(r, from, px(precision === 'element' ? 6 : 2));
        if (fromAnchor && fromAnchor.reply && fromAnchor.reply.precision !== 'lost') {
          follow.from = fromAnchor.id;
          follow.fromOrigin = fromAnchor.now || boxOf(fromAnchor.reply);
        }
        follow.ends = [from, to];
        curvedArrow(group, from, to, ink, width, seconds, rnd);
        remember(anchor, 'arrow');
        return;
      }
      case 'a.note': {
        let words = String(m.text || '').trim().slice(0, 48);
        if (!words) return;
        if (precision === 'zone') words += ' · environ ici';
        note(group, r, words, typeof m.side === 'string' ? m.side : 'right', ink, seconds, anchor.id);
        remember(anchor, 'note', String(m.text || '').trim().slice(0, 48));
        return;
      }
      case 'a.badge': {
        badge(group, r, String(m.label == null ? '' : m.label).slice(0, 3), seconds);
        remember(anchor, 'badge');
        return;
      }
      default:
        kit.log('annotation: unknown mark ' + m.do);
    }
  }

  // ------------------------------------------------------------------ following the things on the screen (lot A2)
  // The app follows each anchor's element (UI Automation, no capture) and says where it went: {id, state: visible |
  // hidden | lost, x, y, w, h}. Every mark on it moves with it (a short glide between two readings), fades out while the
  // thing is scrolled away, covered or unsure, and comes back with it; a thing gone for good takes its marks with it.
  function moved(message) {
    if (!kit || !Array.isArray(message.anchors)) return;
    for (const entry of message.anchors) {
      const anchor = anchors.get(entry && entry.id);
      if (!anchor || !anchor.reply || anchor.reply.precision === 'lost') continue;
      // Kept apart from anchor.state (its search: waiting, asked, done), which gates the marks still to draw.
      const state = ['visible', 'hidden', 'lost'].includes(entry.state) ? entry.state : 'hidden';
      anchor.sight = state;
      if (state === 'visible' && [entry.x, entry.y, entry.w, entry.h].every(finite) && entry.w > 0 && entry.h > 0)
        anchor.now = { x: entry.x, y: entry.y, w: entry.w, h: entry.h };
    }
    for (const follow of placed) place(follow);
  }

  // The transform that takes a mark from where it was drawn to where its anchor is now.
  function place(follow) {
    const target = anchors.get(follow.anchor), source = follow.from ? anchors.get(follow.from) : null;
    const states = [target, source].filter(Boolean).map(a => a.sight || 'visible');
    if (states.includes('lost')) { follow.group.remove(); follow.gone = true; return; }
    const shown = !states.includes('hidden');
    follow.group.style.opacity = shown ? '' : '0';
    if (!shown || follow.gone) return;
    const o = follow.origin, n = target.now || o;
    let matrix;
    if (follow.kind === 'a.arrow' && follow.ends) {
      // Each end goes with its own anchor; the arrow turns and stretches between them.
      const [f0, t0] = follow.ends;
      const shift = (p, from, to) => [p[0] + (to.x + to.w / 2) - (from.x + from.w / 2), p[1] + (to.y + to.h / 2) - (from.y + from.h / 2)];
      const t1 = shift(t0, o, n);
      const f1 = source && follow.fromOrigin ? shift(f0, follow.fromOrigin, source.now || follow.fromOrigin) : shift(f0, o, n);
      const ax = t0[0] - f0[0], ay = t0[1] - f0[1], bx = t1[0] - f1[0], by = t1[1] - f1[1];
      const d = ax * ax + ay * ay || 1;
      const a = (ax * bx + ay * by) / d, b = (ax * by - ay * bx) / d; // rotation and scale
      matrix = [a, b, -b, a, f1[0] - (a * f0[0] - b * f0[1]), f1[1] - (b * f0[0] + a * f0[1])];
    } else if (follow.kind === 'a.note' || follow.kind === 'a.badge') {
      // A note or a numbered dot keeps its size: it moves with the thing's centre (a badge with its corner).
      const dx = follow.kind === 'a.badge' ? n.x - o.x : (n.x + n.w / 2) - (o.x + o.w / 2);
      const dy = follow.kind === 'a.badge' ? n.y - o.y : (n.y + n.h / 2) - (o.y + o.h / 2);
      matrix = [1, 0, 0, 1, dx, dy];
    } else {
      const sx = o.w > 0 ? n.w / o.w : 1, sy = o.h > 0 ? n.h / o.h : 1;
      matrix = [sx, 0, 0, sy, n.x - o.x * sx, n.y - o.y * sy];
    }
    const still = Math.abs(matrix[0] - 1) < 1e-3 && Math.abs(matrix[3] - 1) < 1e-3 && Math.abs(matrix[1]) < 1e-3 && Math.abs(matrix[4]) < 0.05 && Math.abs(matrix[5]) < 0.05;
    follow.group.style.transform = still ? '' : `matrix(${matrix.map(v => +v.toFixed(4)).join(',')})`;
  }

  // ------------------------------------------------------------------ after the explanation: fade, keep, note
  function finished() {
    if (!active() || kept) return;
    clearTimeout(fadeTimer);
    fadeTimer = setTimeout(fadeOut, FADE_AFTER_SECONDS * 1000);
  }

  function fadeOut() {
    if (kept || !kit) return;
    kit.svg.classList.add('a-fading');
    closeTimer = setTimeout(() => { if (!kept) kit.send({ type: 'close' }); }, reducedMotion() ? 0 : FADE_MS + 50);
  }

  function keep() {
    kept = true;
    clearTimeout(fadeTimer);
    clearTimeout(closeTimer);
    if (kit) kit.svg.classList.remove('a-fading');
  }

  function saveNote() {
    keep();
    kit.send({ type: 'saveNote', items: annotated.slice() });
  }

  return { bind, reset, active, owns, addAnchor, received, moved, gate, seconds, added, paint, finished, keep, saveNote, isKept: () => kept };
})();
