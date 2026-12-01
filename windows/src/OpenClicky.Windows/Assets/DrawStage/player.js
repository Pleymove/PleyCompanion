// PleyCompanion · the player of an exported animation (export.html, built by DrawingAnimationExport.cs).
//
// The page holds the drawing's recording (what the worker drew, statement by statement: plain data, never the program),
// its timeline (when each spoken line starts and ends) and, when it was kept, each line's voice. stage.js draws the
// recording again (playRecording) on its virtual clock, which this player moves: frameAt every frame while it plays,
// the lines started and ended at their times, each line's voice started with its line. Lire / Pause, Recommencer, a
// progress bar to jump to a moment, and the voice on or off. Keys: Espace (lire / pause), R (recommencer), M (voix).
// Nothing here reaches the network (the page's own policy forbids it) and no code from the drawing runs.
'use strict';

(function () {
  const STEP = 1 / 30;              // a jump is drawn in steps this long, so strokes start where they would have
  const MARGIN = 24;                // room around the drawing

  const data = JSON.parse(document.getElementById('pley-drawing').textContent);
  const stage = window.drawStage;
  const timeline = data.timeline || { lines: [], end: 1 };
  const end = Math.max(0.5, Number(timeline.end) || 1);
  const cues = [];
  (timeline.lines || []).forEach((line, k) => {
    cues.push({ at: Number(line.start) || 0, k, starts: true });
    cues.push({ at: Number(line.end) || 0, k, starts: false });
  });
  cues.sort((a, b) => a.at - b.at || (a.starts ? 1 : -1));
  const voices = (data.voice || []).map(source => {
    if (typeof source !== 'string' || !source.startsWith('data:audio/')) return null;
    const audio = new Audio(source);
    audio.preload = 'auto';
    return audio;
  });
  const hasVoice = voices.some(Boolean);
  // Under the drawing: the controls, and the caption above them when it says something.
  const BAR = (timeline.lines || []).length ? 170 : 76;
  // A drawing on a card is on paper already; marks drawn straight on the screen get a sheet behind them.
  const onCard = ((data.recording || {}).results || []).some(result => (result.marks || []).some(mark => mark && mark.do === 'card'));

  const player = document.getElementById('player');
  const playButton = player.querySelector('.play');
  const restartButton = player.querySelector('.restart');
  const voiceButton = player.querySelector('.voice');
  const track = player.querySelector('.track');
  const fill = player.querySelector('.track .fill');
  const clock = player.querySelector('.clock');
  const paper = document.getElementById('paper');

  let t = 0, nextCue = 0, playing = false, base = 0, frame = 0, voiceOn = hasVoice;
  voiceButton.hidden = !hasVoice;

  // ------------------------------------------------------------------ the drawing on its clock
  function restart() {
    stopVoices();
    stage.handle({ type: 'playRecording', data: data.recording, frames: true, keepPlace: true });
    t = 0;
    nextCue = 0;
    deliverCues(false);
    stage.handle({ type: 'frameAt', t: 0 });
  }

  // The cues due by t: each line started or ended at its own time (the voice of a line that starts while playing).
  function deliverCues(speak) {
    for (; nextCue < cues.length && cues[nextCue].at <= t; nextCue++) {
      const cue = cues[nextCue];
      stage.handle({ type: cue.starts ? 'lineStarted' : 'lineEnded', k: cue.k, at: cue.at });
      if (speak && cue.starts) startVoice(cue.k, t - cue.at);
    }
  }

  function stepTo(target, speak) {
    target = Math.min(end, Math.max(0, target));
    if (target < t) { restart(); speak = false; }
    while (t < target) {
      t = Math.min(target, t + STEP);
      deliverCues(speak);
      // The 3D figures are drawn on the last step only (each step still moves them on).
      stage.handle({ type: 'frameAt', t, draw: t >= target });
    }
    showProgress();
  }

  function loop(now) {
    frame = 0;
    if (!playing) return;
    stepTo((now - base) / 1000, true);
    if (t >= end) { pause(); return; }
    frame = requestAnimationFrame(loop);
  }

  function play() {
    if (t >= end) restart();
    playing = true;
    base = performance.now() - t * 1000;
    resumeVoice();
    playButton.classList.add('playing');
    playButton.querySelector('.label').textContent = 'Pause';
    playButton.title = 'Mettre en pause (Espace)';
    if (!frame) frame = requestAnimationFrame(loop);
  }

  function pause() {
    playing = false;
    stopVoices();
    playButton.classList.remove('playing');
    playButton.querySelector('.label').textContent = t >= end ? 'Revoir' : 'Lire';
    playButton.title = t >= end ? 'Revoir l’animation depuis le début (Espace)' : 'Lire l’animation (Espace)';
    showProgress();
  }

  function jumpTo(target) {
    const wasPlaying = playing;
    if (wasPlaying) { playing = false; stopVoices(); }
    stepTo(target, false);
    if (wasPlaying && t < end) play(); else pause();
  }

  // ------------------------------------------------------------------ the voice
  let speaking = null;
  function startVoice(k, offset) {
    stopVoices();
    const audio = voices[k];
    if (!voiceOn || !audio) return;
    speaking = audio;
    try { audio.currentTime = Math.max(0, offset); } catch { /* not loaded yet: from its start */ }
    audio.play().catch(() => { /* the browser wants a click first: the drawing goes on silent */ });
  }

  // On play, the line being said at t (if any) goes on from where it is.
  function resumeVoice() {
    const lines = timeline.lines || [];
    for (let k = 0; k < lines.length; k++) {
      if (lines[k].start <= t && t < lines[k].end) { startVoice(k, t - lines[k].start); return; }
    }
  }

  function stopVoices() {
    if (speaking) speaking.pause();
    speaking = null;
  }

  // ------------------------------------------------------------------ the page
  const time = seconds => {
    const s = Math.max(0, Math.round(seconds));
    return Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0');
  };

  function showProgress() {
    fill.style.width = (100 * Math.min(1, t / end)).toFixed(2) + '%';
    clock.textContent = time(t) + ' / ' + time(end);
    track.setAttribute('aria-valuenow', String(Math.round(100 * t / end)));
  }

  // The drawing's box (recorded on its canvas) scaled into the window, on paper.
  function fitToWindow() {
    const recording = data.recording || {};
    const box = recording.box;
    const W = recording.w || 1280, H = recording.h || 720;
    const k = Math.min(window.innerWidth / W, window.innerHeight / H);
    const ox = (window.innerWidth - W * k) / 2, oy = (window.innerHeight - H * k) / 2;
    const fitted = box ? { x: ox + box.x * k, y: oy + box.y * k, w: box.w * k, h: box.h * k } : { x: ox, y: oy, w: W * k, h: H * k };
    stage.fit(fitted, MARGIN, BAR);
    const p = stage.place;
    paper.hidden = onCard;
    Object.assign(paper.style, {
      left: (p.x + p.s * fitted.x) + 'px', top: (p.y + p.s * fitted.y) + 'px',
      width: (p.s * fitted.w) + 'px', height: (p.s * fitted.h) + 'px',
    });
  }

  playButton.addEventListener('click', () => (playing ? pause() : play()));
  restartButton.addEventListener('click', () => {
    const wasPlaying = playing;
    playing = false;
    restart();
    if (wasPlaying) play(); else pause();
  });
  voiceButton.addEventListener('click', () => {
    voiceOn = !voiceOn;
    voiceButton.classList.toggle('off', !voiceOn);
    voiceButton.querySelector('.label').textContent = voiceOn ? 'Voix' : 'Muet';
    voiceButton.title = voiceOn ? 'Couper la voix (M)' : 'Remettre la voix (M)';
    if (!voiceOn) stopVoices(); else if (playing) resumeVoice();
  });
  track.addEventListener('pointerdown', event => {
    const r = track.getBoundingClientRect();
    jumpTo(end * Math.min(1, Math.max(0, (event.clientX - r.left) / r.width)));
  });
  track.addEventListener('keydown', event => {
    if (event.key === 'ArrowRight' || event.key === 'ArrowLeft') {
      event.preventDefault();
      jumpTo(t + (event.key === 'ArrowRight' ? 5 : -5));
    }
  });
  document.addEventListener('keydown', event => {
    if (event.target && event.target.closest && event.target.closest('button') && (event.key === ' ' || event.key === 'Enter')) return;
    if (event.key === ' ') { event.preventDefault(); if (playing) pause(); else play(); }
    else if (event.key === 'r' || event.key === 'R') restartButton.click();
    else if ((event.key === 'm' || event.key === 'M') && hasVoice) voiceButton.click();
  });
  let resizeTimer = 0;
  // A new window size draws the drawing again at that size (the 3D figures are laid out in page pixels when they appear).
  window.addEventListener('resize', () => {
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(() => {
      const at = t, wasPlaying = playing;
      if (wasPlaying) { playing = false; stopVoices(); }
      restart();
      fitToWindow();
      stepTo(at, false);
      if (wasPlaying) play(); else pause();
    }, 120);
  });

  // Ready once the 3D module has run: the finished drawing is shown first (a poster), Lire plays it from the start.
  window.addEventListener('load', () => {
    document.title = data.title || document.title;
    restart();
    fitToWindow();
    stepTo(end, false);
    pause();
    player.hidden = false;
    window.pleyPlayer = { play, pause, restart, jumpTo, get time() { return t; }, get speaking() { return !!speaking && !speaking.paused; }, end };
  });
})();
