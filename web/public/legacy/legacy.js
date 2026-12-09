/*
 * BydShare lightweight client for old browsers (car head-units with Chrome ~40 era WebViews).
 * STRICT ES5: no let/const/arrows/classes/templates/for-of/async; no fetch/TextEncoder.
 * Port of the Angular client logic (packet.ts, payloads.ts, mirror-session.ts, mse-renderer.ts, frame-timing.ts,
 * keyframe-gate.ts, audio-player.ts, jitter-buffer.ts, touch-tracker.ts, resolution.ts).
 * Pure helpers are exposed on window.BydLegacy so they can be unit-tested; the UI boots only when the page has #stage.
 */
(function (root) {
  'use strict';

  // Old WebViews lack Object.assign, which the vendored jmuxer calls unguarded.
  if (typeof Object.assign !== 'function') {
    Object.assign = function (target) {
      for (var i = 1; i < arguments.length; i++) {
        var src = arguments[i];
        if (src) for (var k in src) if (Object.prototype.hasOwnProperty.call(src, k)) target[k] = src[k];
      }
      return target;
    };
  }

  // ======================= protocol (pure helpers) =======================

  var HEADER_SIZE = 14;
  var MAX_PAYLOAD = 8 * 1024 * 1024;
  var PROTOCOL_VERSION = 2;
  var TWO_32 = 4294967296;

  var T = { Hello: 1, Config: 2, Video: 3, Audio: 4, Touch: 5, Key: 6, RequestKeyframe: 7, Ping: 8, Pong: 9, Bye: 10, Busy: 14 };
  var F_KEY = 1, F_CONFIG = 2;
  var TOUCH = { Down: 0, Move: 1, Up: 2, Cancel: 3 };
  var KEY = { Back: 1, Home: 2, Recents: 3, VolumeUp: 4, VolumeDown: 5 };

  /** UTF-8 bytes of a JS string (handles surrogate pairs) as a plain array. */
  function utf8Encode(s) {
    var out = [];
    for (var i = 0; i < s.length; i++) {
      var c = s.charCodeAt(i);
      if (c >= 0xd800 && c <= 0xdbff && i + 1 < s.length) {
        var d = s.charCodeAt(i + 1);
        if (d >= 0xdc00 && d <= 0xdfff) { c = 0x10000 + ((c - 0xd800) << 10) + (d - 0xdc00); i++; }
      }
      if (c < 0x80) out.push(c);
      else if (c < 0x800) out.push(0xc0 | (c >> 6), 0x80 | (c & 63));
      else if (c < 0x10000) out.push(0xe0 | (c >> 12), 0x80 | ((c >> 6) & 63), 0x80 | (c & 63));
      else out.push(0xf0 | (c >> 18), 0x80 | ((c >> 12) & 63), 0x80 | ((c >> 6) & 63), 0x80 | (c & 63));
    }
    return out;
  }

  function pushInt(arr, v) { arr.push((v >>> 24) & 255, (v >>> 16) & 255, (v >>> 8) & 255, v & 255); }

  function pushFloat(arr, v) {
    var dv = new DataView(new ArrayBuffer(4));
    dv.setFloat32(0, v, false);
    for (var i = 0; i < 4; i++) arr.push(dv.getUint8(i));
  }

  function toBytes(arr) {
    var out = new Uint8Array(arr.length);
    for (var i = 0; i < arr.length; i++) out[i] = arr[i];
    return out;
  }

  /** Builds one WebSocket message: [type][flags][len:4 BE][pts_us:8 BE][payload]. */
  function encodePacket(type, flags, ptsUs, payload) {
    var len = payload ? payload.length : 0;
    var out = new Uint8Array(HEADER_SIZE + len);
    var dv = new DataView(out.buffer);
    out[0] = type;
    out[1] = flags || 0;
    dv.setInt32(2, len, false);
    var pts = ptsUs || 0;
    var hi = Math.floor(pts / TWO_32);
    dv.setInt32(6, hi, false);
    dv.setUint32(10, pts - hi * TWO_32, false);
    if (len) out.set(payload, HEADER_SIZE);
    return out;
  }

  /** Parses one message (Uint8Array). Returns {type, flags, ptsUs, payload} or throws. */
  function decodePacket(bytes) {
    if (bytes.length < HEADER_SIZE) throw new Error('Message too short');
    var dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    var length = dv.getInt32(2, false);
    if (length < 0 || length > MAX_PAYLOAD || HEADER_SIZE + length !== bytes.length) throw new Error('Bad payload length');
    return {
      type: bytes[0],
      flags: bytes[1],
      ptsUs: dv.getInt32(6, false) * TWO_32 + dv.getUint32(10, false),
      payload: bytes.subarray(HEADER_SIZE)
    };
  }

  /** Hello payload; o: {screenWidth, screenHeight, densityDpi, wantsAudio, codecs, takeover}. */
  function encodeHello(o) {
    var a = [];
    pushInt(a, PROTOCOL_VERSION);
    pushInt(a, o.screenWidth);
    pushInt(a, o.screenHeight);
    pushInt(a, o.densityDpi);
    a.push(o.wantsAudio ? 1 : 0);
    var codecs = o.codecs || ['video/avc'];
    a.push(codecs.length);
    for (var i = 0; i < codecs.length; i++) {
      var b = utf8Encode(codecs[i]);
      a.push(b.length);
      for (var j = 0; j < b.length; j++) a.push(b[j]);
    }
    if (o.takeover) a.push(1); // optional trailing flag, only written when set (matches C#)
    return toBytes(a);
  }

  function encodeTouch(action, pointerId, x, y) {
    var a = [action & 255, pointerId & 255];
    pushFloat(a, x);
    pushFloat(a, y);
    return toBytes(a);
  }

  function encodeKey(key) { return toBytes([key & 255]); }

  /** Config payload: [w:4][h:4][rotation:4][codecMime string]. */
  function decodeConfig(p) {
    var dv = new DataView(p.buffer, p.byteOffset, p.byteLength);
    return { width: dv.getInt32(0, false), height: dv.getInt32(4, false), rotation: dv.getInt32(8, false) };
  }

  /** Resolution "Auto": our real pixels, never below 1280 on either axis (port of resolution.ts). */
  function fitBox(cssW, cssH, dpr) {
    var pos = function (n) { return isFinite(n) && n > 0 ? Math.round(n) : 0; };
    return { width: Math.max(pos(cssW * dpr), 1280), height: Math.max(pos(cssH * dpr), 1280) };
  }

  /** Display modes, shared with the full version through localStorage 'byd.displayMode'. */
  // The button cycles auto -> fill -> fit; 'stretch' (distorts) is honoured if chosen in the full version.
  var DISPLAY_MODES = ['auto', 'fill', 'fit'];
  var KNOWN_MODES = ['auto', 'fill', 'fit', 'stretch'];
  var MODE_LABELS = { auto: 'Zobrazenie: automaticky', fill: 'Zobrazenie: vyplniť', fit: 'Zobrazenie: prispôsobiť', stretch: 'Zobrazenie: roztiahnuť' };
  var AUTO_MAX_CROP = 0.25;

  /** Port of display-mode.ts resolveMode: 'auto' fills when at most 25% would be cropped, otherwise fits. */
  function resolveMode(mode, cw, ch, vw, vh) {
    if (mode !== 'auto') return mode;
    if (!(cw > 0) || !(ch > 0) || !(vw > 0) || !(vh > 0)) return 'fill';
    var screen = cw / ch, picture = vw / vh;
    var crop = 1 - Math.min(screen, picture) / Math.max(screen, picture);
    return crop <= AUTO_MAX_CROP ? 'fill' : 'fit';
  }
  var MODE_FIT = { fill: 'cover', fit: 'contain', stretch: 'fill' };

  /**
   * Where the picture sits inside a container (container coordinates) for a display mode:
   * fit = whole picture with bars, fill = no bars (edges cropped, rect may extend past the container),
   * stretch = whole container.
   */
  function placeRect(mode, cw, ch, vw, vh) {
    mode = resolveMode(mode, cw, ch, vw, vh);
    if (mode === 'stretch' || !(vw > 0) || !(vh > 0)) return { x: 0, y: 0, width: cw, height: ch };
    var sx = cw / vw, sy = ch / vh;
    var scale = mode === 'fit' ? Math.min(sx, sy) : Math.max(sx, sy);
    var w = vw * scale, h = vh * scale;
    return { x: (cw - w) / 2, y: (ch - h) / 2, width: w, height: h };
  }

  /** The 'fit' placement (whole picture, letterboxed). */
  function containRect(cw, ch, vw, vh) { return placeRect('fit', cw, ch, vw, vh); }

  /** Stored mode, defaulting to 'auto' (adapts to the screen). */
  function normalizeMode(stored) {
    for (var i = 0; i < KNOWN_MODES.length; i++) if (KNOWN_MODES[i] === stored) return stored;
    return 'auto';
  }

  function nextMode(mode) {
    var i = DISPLAY_MODES.indexOf(normalizeMode(mode)); // stretch (-1) goes back to auto
    return DISPLAY_MODES[(i + 1) % DISPLAY_MODES.length];
  }

  function clamp01(v) { return v < 0 ? 0 : v > 1 ? 1 : v; }

  /** Normalised 0..1 position of a point inside the letterboxed video rect. */
  function mapPoint(px, py, rect) {
    if (!(rect.width > 0) || !(rect.height > 0)) return { x: 0, y: 0 };
    return { x: clamp01((px - rect.x) / rect.width), y: clamp01((py - rect.y) / rect.height) };
  }

  function prependConfig(config, frame) {
    var out = new Uint8Array(config.length + frame.length);
    out.set(config, 0);
    out.set(frame, config.length);
    return out;
  }

  function copyBytes(src) {
    var out = new Uint8Array(src.length);
    out.set(src, 0);
    return out;
  }

  // ---- frame timing (frame-timing.ts) ----
  var DEFAULT_FRAME_MS = 33, MIN_FRAME_MS = 1, MAX_FRAME_MS = 200, MAX_LAG_SECONDS = 0.4, EDGE_MARGIN = 0.05, STALL_MIN_AHEAD = 0.1;

  function frameDurationMs(prevPtsUs, ptsUs, fallbackMs) {
    var fb = fallbackMs || DEFAULT_FRAME_MS;
    if (prevPtsUs === null || prevPtsUs === undefined) return fb;
    var delta = (ptsUs - prevPtsUs) / 1000;
    if (!(delta > 0)) return fb;
    return Math.min(MAX_FRAME_MS, Math.max(MIN_FRAME_MS, delta));
  }

  /** ranges: [{start,end}]. Returns the time to seek to, or null to leave the playhead alone. */
  function liveEdgeTarget(currentTime, ranges, readyState) {
    if (ranges.length === 0) return null;
    var last = ranges[ranges.length - 1];
    var edge = last.end - EDGE_MARGIN;
    if (currentTime > last.end) return edge;
    if (last.end - currentTime > MAX_LAG_SECONDS) return edge;
    var inside = false;
    for (var i = 0; i < ranges.length; i++) if (currentTime >= ranges[i].start && currentTime <= ranges[i].end) inside = true;
    if (!inside) return last.start;
    if (readyState < 3 && last.end - currentTime > STALL_MIN_AHEAD) return edge;
    return null;
  }

  // ---- key frame gate (keyframe-gate.ts) ----
  function KeyFrameGate() { this.needKey = true; this.requested = false; }
  KeyFrameGate.prototype.reset = function () { this.needKey = true; this.requested = false; };
  KeyFrameGate.prototype.accept = function (isKey) {
    if (isKey) { this.needKey = false; this.requested = false; return true; }
    return !this.needKey;
  };
  KeyFrameGate.prototype.markLost = function () {
    this.needKey = true;
    if (this.requested) return false;
    this.requested = true;
    return true;
  };

  // ---- touch tracker (touch-tracker.ts, moves throttled to ~60 Hz per pointer) ----
  var MAX_POINTERS = 10, MOVE_INTERVAL_MS = 1000 / 60;

  function TouchTracker(sink) {
    this.sink = sink;
    this.ids = [];   // protocol slot -> DOM id (or null)
    this.last = [];  // protocol slot -> time of last sent move
    for (var i = 0; i < MAX_POINTERS; i++) { this.ids.push(null); this.last.push(-1e9); }
  }
  TouchTracker.prototype.slotOf = function (domId) {
    for (var i = 0; i < MAX_POINTERS; i++) if (this.ids[i] === domId) return i;
    return -1;
  };
  TouchTracker.prototype.down = function (domId, x, y) {
    if (this.slotOf(domId) >= 0) return;
    var slot = this.slotOf(null);
    if (slot < 0) return;
    this.ids[slot] = domId;
    this.last[slot] = -1e9;
    this.sink(TOUCH.Down, slot, x, y);
  };
  TouchTracker.prototype.move = function (domId, x, y, nowMs) {
    var slot = this.slotOf(domId);
    if (slot < 0 || nowMs - this.last[slot] < MOVE_INTERVAL_MS) return;
    this.last[slot] = nowMs;
    this.sink(TOUCH.Move, slot, x, y);
  };
  TouchTracker.prototype.up = function (domId, x, y) {
    var slot = this.slotOf(domId);
    if (slot < 0) return;
    this.ids[slot] = null;
    this.sink(TOUCH.Up, slot, x, y);
  };
  TouchTracker.prototype.cancel = function () {
    var any = false;
    for (var i = 0; i < MAX_POINTERS; i++) if (this.ids[i] !== null) { any = true; this.ids[i] = null; }
    if (any) this.sink(TOUCH.Cancel, 0, 0, 0);
  };

  // ---- audio jitter buffer (jitter-buffer.ts): chunks are interleaved stereo Int16Array ----
  function JitterBuffer(framesPerMs, targetMs, maxMs) {
    this.framesPerMs = framesPerMs; this.targetMs = targetMs; this.maxMs = maxMs;
    this.chunks = []; this.head = 0; this.offset = 0; this.frames = 0; this.primed = false;
  }
  JitterBuffer.prototype.bufferedMs = function () { return this.frames / this.framesPerMs; };
  JitterBuffer.prototype.live = function () { return this.chunks.length - this.head; };
  JitterBuffer.prototype.push = function (chunk) {
    this.chunks.push(chunk);
    this.frames += chunk.length / 2;
    if (this.bufferedMs() <= this.maxMs) return;
    // Too much queued: drop the oldest audio down to the target so latency stays bounded.
    while (this.bufferedMs() > this.targetMs && this.live() > 1) {
      var old = this.chunks[this.head++];
      this.frames -= (old.length - this.offset) / 2;
      this.offset = 0;
    }
    this.compact();
  };
  JitterBuffer.prototype.compact = function () {
    if (this.head > 32 || this.head === this.chunks.length) { this.chunks.splice(0, this.head); this.head = 0; }
  };
  /** Fills left/right (Float32Array) and returns the number of real frames produced; the rest is silence. */
  JitterBuffer.prototype.pull = function (left, right) {
    var wanted = left.length, produced = 0, i;
    if (!this.primed) {
      if (this.bufferedMs() < this.targetMs) { for (i = 0; i < wanted; i++) { left[i] = 0; right[i] = 0; } return 0; }
      this.primed = true;
    }
    while (produced < wanted && this.live() > 0) {
      var chunk = this.chunks[this.head];
      var available = (chunk.length - this.offset) / 2;
      var n = Math.min(available, wanted - produced);
      for (i = 0; i < n; i++) {
        var s = this.offset + i * 2;
        left[produced + i] = chunk[s] / 32768;
        right[produced + i] = chunk[s + 1] / 32768;
      }
      produced += n;
      this.offset += n * 2;
      this.frames -= n;
      if (this.offset >= chunk.length) { this.head++; this.offset = 0; }
    }
    this.compact();
    if (produced < wanted) this.primed = false; // underrun: re-prime before playing again
    for (i = produced; i < wanted; i++) { left[i] = 0; right[i] = 0; }
    return produced;
  };
  JitterBuffer.prototype.clear = function () {
    this.chunks.length = 0; this.head = 0; this.offset = 0; this.frames = 0; this.primed = false;
  };

  /** PCM16 little-endian bytes -> interleaved Int16Array, resampled (nearest) from 48 kHz to `rate` if needed. */
  function pcmToChunk(pcm, rate) {
    var samples = pcm.length >> 1;
    samples -= samples % 2; // whole stereo frames only
    var frames = samples >> 1;
    var src = new Int16Array(samples);
    for (var i = 0; i < samples; i++) src[i] = (pcm[2 * i + 1] << 8) | pcm[2 * i];
    if (rate === 48000) return src;
    var outFrames = Math.floor(frames * rate / 48000);
    var out = new Int16Array(outFrames * 2);
    for (var f = 0; f < outFrames; f++) {
      var sf = Math.min(frames - 1, Math.floor(f * 48000 / rate));
      out[2 * f] = src[2 * sf];
      out[2 * f + 1] = src[2 * sf + 1];
    }
    return out;
  }

  root.BydLegacy = {
    T: T, TOUCH: TOUCH, KEY: KEY, HEADER_SIZE: HEADER_SIZE,
    utf8Encode: utf8Encode, encodePacket: encodePacket, decodePacket: decodePacket, decodeHeader: decodePacket,
    encodeHello: encodeHello, encodeTouch: encodeTouch, encodeKey: encodeKey, decodeConfig: decodeConfig,
    fitBox: fitBox, containRect: containRect, placeRect: placeRect, resolveMode: resolveMode, normalizeMode: normalizeMode, nextMode: nextMode, mapPoint: mapPoint, prependConfig: prependConfig,
    frameDurationMs: frameDurationMs, liveEdgeTarget: liveEdgeTarget, KeyFrameGate: KeyFrameGate,
    TouchTracker: TouchTracker, JitterBuffer: JitterBuffer, pcmToChunk: pcmToChunk
  };

  // ======================= UI / session (browser only) =======================

  var doc = root.document;
  if (!doc || !doc.getElementById || !doc.getElementById('stage')) return;

  function $(id) { return doc.getElementById(id); }
  function now() { return new Date().getTime(); }

  var SILENCE_LIMIT_MS = 6000, BUSY_RETRY_MS = 5000, PING_EVERY_TICKS = 2, BACKOFF = [1000, 2000, 4000, 5000];

  var video = $('video'), stage = $('stage'), bar = $('bar'), status = $('status'), statusTitle = $('statusTitle');
  var statusDetail = $('statusDetail'), takeoverBtn = $('takeover'), diag = $('diag');

  var MSE_TYPE = 'video/mp4; codecs="avc1.42E01E"';
  var hasWS = !!(root.WebSocket);
  var hasMSE = false;
  try { hasMSE = !!(root.MediaSource && root.MediaSource.isTypeSupported && root.MediaSource.isTypeSupported(MSE_TYPE)); } catch (e0) { hasMSE = false; }
  var hasMuxer = typeof root.JMuxer === 'function';

  var ws = null, connected = false, configured = false, busy = false, attemptBusy = false, failures = 0, takeoverNext = false;
  var lastPacketAt = 0, ticks = 0, rttMs = -1, retryTimer = null, tickTimer = null, liveTimer = null;
  var muxer = null, csd = null, lastPtsUs = null, lastDurMs = DEFAULT_FRAME_MS;
  var gate = new KeyFrameGate();
  var framesFed = 0, framesLastTick = 0, fps = 0, videoW = 0, videoH = 0;
  var audioCtx = null, audioProc = null, audioOn = false, jitter = null, audioRate = 48000;
  var barTimer = null, diagOn = false, lastError = '';

  // ---- status overlay ----
  function setText(el, text) { el.innerHTML = ''; el.appendChild(doc.createTextNode(text || '')); }

  function showStatus(title, detail, withTakeover) {
    setText(statusTitle, title);
    setText(statusDetail, detail);
    takeoverBtn.style.display = withTakeover ? 'inline-block' : 'none';
    status.style.display = 'flex';
  }
  function hideStatus() { status.style.display = 'none'; }

  function refreshStatus() {
    if (!hasWS || !hasMSE || !hasMuxer) {
      showStatus('Tento prehliadač nedokáže prehrať video',
        'Nainštaluj do auta aplikáciu BYD Share Screen (súbor APK), alebo skús novší prehliadač.', false);
    } else if (busy) {
      showStatus('Mobil sa zobrazuje na inej obrazovke', 'Ťukni „Zobraziť tu“, aby sa obraz preniesol sem.', true);
    } else if (!connected) {
      showStatus(failures > 2 ? 'Nepodarilo sa pripojiť k mobilu' : 'Pripájam sa k mobilu…',
        failures > 2 ? 'Skontroluj, či je v mobile zapnutý hotspot a otvorená aplikácia.' : '', false);
    } else if (!configured) {
      showStatus('Čakám, kým mobil začne zrkadliť', 'Ťukni na upozornenie v mobile a povoľ zdieľanie.', false);
    } else {
      hideStatus();
    }
  }

  // ---- diagnostics (tap the logo) ----
  function updateDiag() {
    if (!diagOn) { diag.style.display = 'none'; return; }
    diag.style.display = 'block';
    setText(diag,
      (root.navigator ? root.navigator.userAgent : '?') + ' | MSE: ' + (hasMSE ? 'yes' : 'no') +
      ' | jmuxer: ' + (hasMuxer ? 'yes' : 'no') + ' | WS: ' + (hasWS ? 'yes' : 'no') +
      ' | audio: ' + (root.AudioContext || root.webkitAudioContext ? 'yes' : 'no') +
      ' | fps: ' + fps + ' | RTT: ' + (rttMs >= 0 ? rttMs + 'ms' : '-') + (lastError ? ' | ' + lastError : ''));
  }
  function toggleDiag() { diagOn = !diagOn; updateDiag(); }

  // ---- sending ----
  function send(type, flags, ptsUs, payload) {
    if (!ws || ws.readyState !== 1) return;
    try { ws.send(encodePacket(type, flags, ptsUs, payload).buffer); } catch (e) { /* socket closing */ }
  }
  function requestKeyFrame() { send(T.RequestKeyframe, 0, 0, null); }

  // ---- video (MSE through jmuxer) ----
  function destroyMuxer() {
    if (liveTimer) { clearInterval(liveTimer); liveTimer = null; }
    try { if (muxer) muxer.destroy(); } catch (e) { /* already torn down */ }
    muxer = null;
  }

  function configureVideo(w, h) {
    videoW = w; videoH = h;
    destroyMuxer();
    csd = null; lastPtsUs = null; gate.reset();
    video.muted = true;
    video.autoplay = true;
    video.setAttribute('playsinline', '');
    video.setAttribute('webkit-playsinline', '');
    try {
      muxer = new root.JMuxer({ node: video, mode: 'video', flushingTime: 0, fps: 60, debug: false, clearBuffer: true });
    } catch (e) {
      lastError = 'jmuxer: ' + e; muxer = null; updateDiag();
      return;
    }
    liveTimer = setInterval(keepLive, 1000);
    requestKeyFrame(); // frames sent before the muxer existed were lost
  }

  function feedVideo(pkt) {
    if (pkt.flags & F_CONFIG) { csd = copyBytes(pkt.payload); return; }
    if (!muxer) return;
    var key = (pkt.flags & F_KEY) !== 0;
    if (!gate.accept(key)) return;
    var data = key && csd ? prependConfig(csd, pkt.payload) : pkt.payload;
    // The phone's frame rate varies (60 fps scrolling, ~10 fps static): use the real spacing.
    var dur = frameDurationMs(lastPtsUs, pkt.ptsUs, lastDurMs);
    lastPtsUs = pkt.ptsUs; lastDurMs = dur;
    try {
      muxer.feed({ video: data, duration: dur });
      framesFed++;
    } catch (e) {
      lastError = 'feed: ' + e;
      if (gate.markLost()) requestKeyFrame();
    }
  }

  /** Keep the playhead at the live edge and make sure playback is running. */
  function keepLive() {
    var ranges = [], b = video.buffered, i;
    if (b) for (i = 0; i < b.length; i++) ranges.push({ start: b.start(i), end: b.end(i) });
    var target = liveEdgeTarget(video.currentTime, ranges, video.readyState);
    if (target !== null) { try { video.currentTime = target; } catch (e) { /* not seekable yet */ } }
    if (video.paused) { try { var p = video.play(); if (p && p['catch']) p['catch'](function () {}); } catch (e2) { /* needs gesture */ } }
  }

  // ---- audio (Web Audio, ScriptProcessor) ----
  var AC = root.AudioContext || root.webkitAudioContext;

  function enableAudio() {
    if (!AC) return false;
    try {
      if (!audioCtx) {
        audioCtx = new AC();
        audioRate = audioCtx.sampleRate || 48000;
        jitter = new JitterBuffer(audioRate / 1000, 60, 150);
        var create = audioCtx.createScriptProcessor || audioCtx.createJavaScriptNode;
        try { audioProc = create.call(audioCtx, 1024, 0, 2); } catch (e1) { audioProc = create.call(audioCtx, 1024, 2, 2); }
        audioProc.onaudioprocess = function (ev) {
          jitter.pull(ev.outputBuffer.getChannelData(0), ev.outputBuffer.getChannelData(1));
        };
        audioProc.connect(audioCtx.destination);
      }
      if (audioCtx.resume) audioCtx.resume();
      jitter.clear();
      audioOn = true;
    } catch (e) {
      lastError = 'audio: ' + e; audioOn = false;
    }
    return audioOn;
  }
  function disableAudio() { audioOn = false; if (jitter) jitter.clear(); }

  // ---- touch input ----
  var tracker = new TouchTracker(function (action, id, x, y) { send(T.Touch, 0, 0, encodeTouch(action, id, x, y)); });

  // ---- display mode ----
  var displayMode = 'auto';
  try { displayMode = normalizeMode(root.localStorage.getItem('byd.displayMode')); } catch (e) { /* storage blocked */ }
  /** Re-evaluated on every resize, rotation and new picture size, so 'auto' always matches the screen. */
  function applyMode() {
    var r = video.getBoundingClientRect();
    var fit = MODE_FIT[resolveMode(displayMode, r.width, r.height, video.videoWidth || videoW, video.videoHeight || videoH)];
    video.style.objectFit = fit;
    video.style.OObjectFit = fit;
    var b = $('kMode');
    if (b) setText(b, MODE_LABELS[displayMode]);
  }

  /** The video's actual picture rect (per display mode) in client coordinates. */
  function videoRect() {
    var r = video.getBoundingClientRect();
    var c = placeRect(displayMode, r.width, r.height, video.videoWidth || videoW, video.videoHeight || videoH);
    return { x: r.left + c.x, y: r.top + c.y, width: c.width, height: c.height };
  }
  function mapEvent(cx, cy) { return mapPoint(cx, cy, videoRect()); }

  var barVisible = false;
  function barZone(y) { return y > (root.innerHeight || 0) - 56; }

  function onTouchStart(ev) {
    ev.preventDefault();
    var list = ev.changedTouches;
    for (var i = 0; i < list.length; i++) {
      var t = list[i];
      if (!barVisible && barZone(t.clientY)) { showBar(); continue; } // bottom-edge tap only reveals the bar
      var p = mapEvent(t.clientX, t.clientY);
      tracker.down(t.identifier, p.x, p.y);
    }
  }
  function onTouchMove(ev) {
    ev.preventDefault();
    var list = ev.changedTouches, ms = now();
    for (var i = 0; i < list.length; i++) {
      var p = mapEvent(list[i].clientX, list[i].clientY);
      tracker.move(list[i].identifier, p.x, p.y, ms);
    }
  }
  function onTouchEnd(ev) {
    ev.preventDefault();
    var list = ev.changedTouches;
    for (var i = 0; i < list.length; i++) {
      var p = mapEvent(list[i].clientX, list[i].clientY);
      tracker.up(list[i].identifier, p.x, p.y);
    }
  }
  function onTouchCancel(ev) { ev.preventDefault(); tracker.cancel(); }

  var mouseDown = false;
  function onMouseDown(ev) {
    if (!barVisible && barZone(ev.clientY)) { showBar(); return; }
    mouseDown = true;
    var p = mapEvent(ev.clientX, ev.clientY);
    tracker.down(-1, p.x, p.y);
  }
  function onMouseMove(ev) {
    if (!mouseDown) return;
    var p = mapEvent(ev.clientX, ev.clientY);
    tracker.move(-1, p.x, p.y, now());
  }
  function onMouseUp(ev) {
    if (!mouseDown) return;
    mouseDown = false;
    var p = mapEvent(ev.clientX, ev.clientY);
    tracker.up(-1, p.x, p.y);
  }

  stage.addEventListener('touchstart', onTouchStart, false);
  stage.addEventListener('touchmove', onTouchMove, false);
  stage.addEventListener('touchend', onTouchEnd, false);
  stage.addEventListener('touchcancel', onTouchCancel, false);
  stage.addEventListener('mousedown', onMouseDown, false);
  doc.addEventListener('mousemove', onMouseMove, false);
  doc.addEventListener('mouseup', onMouseUp, false);

  // ---- bottom bar (the bar is a sibling of the stage, so its touches never reach the phone) ----
  function showBar() {
    bar.style.display = 'block';
    barVisible = true;
    if (barTimer) clearTimeout(barTimer);
    barTimer = setTimeout(hideBar, 3000);
  }
  function hideBar() { bar.style.display = 'none'; barVisible = false; }
  bar.addEventListener('click', function () { showBar(); }, false); // any press keeps it open a little longer

  function wire(id, fn) { var el = $(id); if (el) el.addEventListener('click', fn, false); }
  function keyButton(id, key) { wire(id, function () { send(T.Key, 0, 0, encodeKey(key)); }); }
  keyButton('kBack', KEY.Back); keyButton('kHome', KEY.Home); keyButton('kRecents', KEY.Recents);
  keyButton('kVolDown', KEY.VolumeDown); keyButton('kVolUp', KEY.VolumeUp);

  var soundBtn = $('kSound');
  if (!AC) soundBtn.style.display = 'none';
  wire('kSound', function () {
    // Must run inside the tap: browsers only allow audio after a user gesture.
    if (audioOn) { disableAudio(); setText(soundBtn, 'Zvuk: vypnutý'); }
    else if (enableAudio()) setText(soundBtn, 'Zvuk: zapnutý');
  });

  applyMode();
  root.addEventListener('resize', applyMode, false);
  root.addEventListener('orientationchange', applyMode, false);
  video.addEventListener('resize', applyMode, false); // the phone rotated: new picture size
  video.addEventListener('loadedmetadata', applyMode, false);
  wire('kMode', function () {
    displayMode = nextMode(displayMode);
    try { root.localStorage.setItem('byd.displayMode', displayMode); } catch (e) { /* not persisted */ }
    applyMode();
  });

  var fsBtn = $('kFull');
  var fsEl = doc.documentElement;
  var reqFs = fsEl.requestFullscreen || fsEl.webkitRequestFullscreen || fsEl.mozRequestFullScreen || fsEl.msRequestFullscreen;
  if (!reqFs) fsBtn.style.display = 'none';
  wire('kFull', function () { try { reqFs.call(fsEl); } catch (e) { /* refused */ } });

  var logos = doc.getElementsByClassName('logo');
  for (var li = 0; li < logos.length; li++) logos[li].addEventListener('click', toggleDiag, false);
  takeoverBtn.addEventListener('click', function () {
    takeoverNext = true; busy = false; attemptBusy = false;
    if (retryTimer) { clearTimeout(retryTimer); retryTimer = null; }
    connect();
  }, false);

  // "Full version" link: remember the choice so index.html does not bounce a modern browser back here.
  var fullLink = $('fullLink');
  if (fullLink) fullLink.addEventListener('click', function () {
    try { root.sessionStorage.setItem('bydFull', '1'); } catch (e) { /* private mode: ?full=1 still works */ }
  }, false);
  var hostNote = $('httpsHost');
  if (hostNote) setText(hostNote, 'https://' + root.location.hostname + ':27185');

  // ---- connection ----
  function wsUrl() { return (root.location.protocol === 'https:' ? 'wss' : 'ws') + '://' + root.location.host + '/ws'; }

  function scheduleRetry(ms) {
    if (retryTimer) clearTimeout(retryTimer);
    retryTimer = setTimeout(function () { retryTimer = null; connect(); }, ms);
  }
  function backoff() { return BACKOFF[Math.min(failures, BACKOFF.length) - 1]; }

  function connect() {
    if (!hasWS || !hasMSE || !hasMuxer) return;
    if (ws) { try { ws.onopen = ws.onclose = ws.onmessage = ws.onerror = null; ws.close(); } catch (e) { /* ignore */ } ws = null; }
    refreshStatus();
    try { ws = new root.WebSocket(wsUrl()); } catch (e2) { failures++; lastError = 'ws: ' + e2; scheduleRetry(backoff()); return; }
    try { ws.binaryType = 'arraybuffer'; } catch (e3) { /* ignore */ }
    ws.onopen = onOpen;
    ws.onmessage = onMessage;
    ws.onclose = onClose;
    ws.onerror = function () { /* onclose follows */ };
  }

  function onOpen() {
    connected = true; configured = false; attemptBusy = false; ticks = 0; rttMs = -1; framesFed = 0; framesLastTick = 0;
    lastPacketAt = now();
    var dpr = root.devicePixelRatio || 1;
    var box = fitBox(root.innerWidth || 1280, root.innerHeight || 720, dpr);
    send(T.Hello, 0, 0, encodeHello({
      screenWidth: box.width, screenHeight: box.height, densityDpi: Math.round(96 * dpr),
      wantsAudio: !!AC, codecs: ['video/avc'], takeover: takeoverNext
    }));
    takeoverNext = false; // spent once the Hello carrying it went out
    refreshStatus();
    showBar();
    if (tickTimer) clearInterval(tickTimer);
    tickTimer = setInterval(tick, 1000);
  }

  function onClose() {
    var refused = attemptBusy;
    connected = false; configured = false; attemptBusy = false;
    tracker.cancel();
    if (tickTimer) { clearInterval(tickTimer); tickTimer = null; }
    if (jitter) jitter.clear();
    if (ws) { try { ws.onopen = ws.onclose = ws.onmessage = ws.onerror = null; ws.close(); } catch (e) { /* ignore */ } }
    ws = null;
    if (!refused) busy = false; // a refused attempt keeps the busy screen up between slow retries
    if (refused) scheduleRetry(BUSY_RETRY_MS);
    else { failures++; scheduleRetry(backoff()); }
    refreshStatus();
    updateDiag();
  }

  function onMessage(ev) {
    var pkt;
    try { pkt = decodePacket(new Uint8Array(ev.data)); } catch (e) { return; }
    lastPacketAt = now(); // any packet proves the phone is alive
    failures = 0;
    switch (pkt.type) {
      case T.Video: feedVideo(pkt); break;
      case T.Audio: if (audioOn && jitter && pkt.payload.length >= 4) jitter.push(pcmToChunk(pkt.payload, audioRate)); break;
      case T.Config:
        try {
          var cfg = decodeConfig(pkt.payload);
          if (jitter) jitter.clear();
          configureVideo(cfg.width, cfg.height);
          configured = true; busy = false;
          refreshStatus();
        } catch (e2) { lastError = 'config: ' + e2; }
        break;
      case T.Pong: rttMs = Math.max(0, Math.round((now() * 1000 - pkt.ptsUs) / 1000)); break;
      case T.Busy: attemptBusy = true; busy = true; refreshStatus(); break;
      default: break; // Bye / unknown: the socket closing is what matters
    }
  }

  /** Once a second: silence watchdog, ping, fps. */
  function tick() {
    if (now() - lastPacketAt > SILENCE_LIMIT_MS) { // phone or hotspot gone: reconnect instead of waiting for the OS
      onClose();
      return;
    }
    if (busy && !attemptBusy) { busy = false; refreshStatus(); } // admitted after all: it is waiting for consent, not busy
    if (ticks++ % PING_EVERY_TICKS === 0) send(T.Ping, 0, now() * 1000, null);
    fps = framesFed - framesLastTick; framesLastTick = framesFed;
    updateDiag();
  }

  // ---- go ----
  refreshStatus();
  updateDiag();
  connect();
})(typeof window !== 'undefined' ? window : this);
