import * as acorn from 'acorn';
import vectors from '../core/protocol/testdata/protocol-vectors.json';

/**
 * Guards the lightweight client for old car browsers (web/public/legacy): it must stay strict ES5 (the whole point),
 * the index.html fallback scripts too, and its protocol helpers must stay byte-compatible with the shared vectors.
 * Files are read from disk (tests run with web/ as the working directory).
 */
// Node types are not part of the spec tsconfig; the runner is Node, so reach the module dynamically.
const nodeFs: any = await import(/* @vite-ignore */ 'node:fs' as string);
const read = (rel: string): string => nodeFs.readFileSync(`${(globalThis as any).process.cwd()}/${rel}`, 'utf8');

const LEGACY_JS = read('public/legacy/legacy.js');
const LEGACY_HTML = read('public/legacy/index.html');
const INDEX_HTML = read('src/index.html');
const MAIN_TS = read('src/main.ts');

/** Bodies of the inline <script> blocks (no src attribute). */
function inlineScripts(html: string): string[] {
  const out: string[] = [];
  const re = /<script(?![^>]*\bsrc=)[^>]*>([\s\S]*?)<\/script>/gi;
  let m: RegExpExecArray | null;
  while ((m = re.exec(html))) out.push(m[1]);
  return out;
}

const toHex = (b: Uint8Array): string => Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('');
const fromHex = (h: string): Uint8Array => Uint8Array.from(h.match(/../g) ?? [], (x) => parseInt(x, 16));

function loadLegacy(): any {
  const sandbox: any = {};
  new Function('window', LEGACY_JS)(sandbox);
  return sandbox.BydLegacy;
}

describe('legacy client is strict ES5', () => {
  it('legacy.js parses as ES5', () => {
    expect(() => acorn.parse(LEGACY_JS, { ecmaVersion: 5 })).not.toThrow();
  });

  it('vendored jmuxer copy parses as ES5', () => {
    expect(() => acorn.parse(read('public/legacy/jmuxer.min.js'), { ecmaVersion: 5 })).not.toThrow();
  });

  it('the jmuxer copy is identical to the Angular vendor file', () => {
    expect(read('public/legacy/jmuxer.min.js')).toBe(read('src/vendor/jmuxer.min.js'));
  });

  it('inline scripts of src/index.html parse as ES5 (and there are two)', () => {
    const scripts = inlineScripts(INDEX_HTML);
    expect(scripts.length).toBe(2);
    for (const s of scripts) expect(() => acorn.parse(s, { ecmaVersion: 5 })).not.toThrow();
  });

  it('inline scripts of legacy/index.html (if any) parse as ES5', () => {
    for (const s of inlineScripts(LEGACY_HTML)) expect(() => acorn.parse(s, { ecmaVersion: 5 })).not.toThrow();
  });

  it('the checker really rejects modern syntax', () => {
    expect(() => acorn.parse('const f = () => 1;', { ecmaVersion: 5 })).toThrow();
  });
});

describe('fallback wiring', () => {
  it('nomodule browsers go straight to legacy/index.html (relative to <base>)', () => {
    expect(INDEX_HTML).toMatch(/<script nomodule>\s*location\.replace\('legacy\/index\.html'\)/);
  });

  it('the timer is generous, honours ?full=1 / the session flag and only fires when the bundle never started', () => {
    expect(INDEX_HTML).toContain('setTimeout(toLegacy, 8000)');
    expect(INDEX_HTML).toContain('full=1');
    expect(INDEX_HTML).toContain('bydFull');
    expect(INDEX_HTML).toContain('!window.__bydStarted');
  });

  it('main.ts sets __bydStarted before bootstrapping and __bydBooted after', () => {
    const started = MAIN_TS.indexOf('__bydStarted');
    const bootstrap = MAIN_TS.indexOf('bootstrapApplication(App');
    expect(started).toBeGreaterThan(-1);
    expect(started).toBeLessThan(bootstrap);
    expect(MAIN_TS.indexOf('__bydBooted')).toBeGreaterThan(bootstrap);
  });

  it('the legacy page links back to the full app with ?full=1', () => {
    expect(LEGACY_HTML).toContain('href="../?full=1"');
    expect(LEGACY_HTML).toContain('Plná verzia (vyšší výkon)');
    expect(LEGACY_HTML).toContain('27185');
  });
});

describe('legacy protocol helpers match the shared C#/TS vectors', () => {
  const L = loadLegacy();

  it('exposes the helpers', () => {
    expect(L).toBeTruthy();
  });

  for (const v of vectors.payloads) {
    const value = v.value as Record<string, any>;
    if (v.kind === 'hello') {
      it(`hello ${v.name}`, () => {
        const bytes = L.encodeHello({
          screenWidth: value['screenWidth'],
          screenHeight: value['screenHeight'],
          densityDpi: value['densityDpi'],
          wantsAudio: value['wantsAudio'],
          codecs: value['codecs'],
          takeover: value['takeover'],
        });
        expect(toHex(bytes)).toBe(v.payloadHex);
      });
    } else if (v.kind === 'touch') {
      it(`touch ${v.name}`, () => {
        expect(toHex(L.encodeTouch(value['action'], value['pointerId'], value['x'], value['y']))).toBe(v.payloadHex);
      });
    } else if (v.kind === 'key') {
      it(`key ${v.name}`, () => {
        expect(toHex(L.encodeKey(value['key']))).toBe(v.payloadHex);
      });
    } else if (v.kind === 'config') {
      it(`config ${v.name} decodes`, () => {
        const c = L.decodeConfig(fromHex(v.payloadHex));
        expect([c.width, c.height, c.rotation]).toEqual([value['width'], value['height'], value['rotation']]);
      });
    }
  }

  for (const p of vectors.packets) {
    it(`packet ${p.name}: framing`, () => {
      expect(toHex(L.encodePacket(p.type, p.flags, p.ptsUs, fromHex(p.payloadHex)))).toBe(p.packetHex);
      const d = L.decodePacket(fromHex(p.packetHex));
      expect([d.type, d.flags, d.ptsUs, toHex(d.payload)]).toEqual([p.type, p.flags, p.ptsUs, p.payloadHex]);
    });
  }

  it('rejects truncated and mismatched packets', () => {
    expect(() => L.decodePacket(new Uint8Array(5))).toThrow();
    expect(() => L.decodePacket(fromHex('080000000005000000000000002a'))).toThrow();
  });

  it('utf8Encode matches the vector for Arabic + emoji', () => {
    expect(toHex(Uint8Array.from(L.utf8Encode('مرحبا 🚗')))).toBe('d985d8b1d8add8a8d8a720f09f9a97');
  });
});

describe('legacy pure logic', () => {
  const L = loadLegacy();

  it('fitBox is Auto: real pixels with a 1280 floor', () => {
    expect(L.fitBox(1920, 720, 1)).toEqual({ width: 1920, height: 1280 });
    expect(L.fitBox(416, 944, 1)).toEqual({ width: 1280, height: 1280 });
    expect(L.fitBox(1000, 700, 2)).toEqual({ width: 2000, height: 1400 });
  });

  it('maps touches inside the letterboxed video rect and clamps outside it', () => {
    const rect = L.containRect(1920, 720, 480, 1072); // portrait video centred in a wide container
    expect(rect.x).toBeGreaterThan(0);
    expect(rect.height).toBeCloseTo(720);
    const mid = L.mapPoint(rect.x + rect.width / 2, rect.y + rect.height / 4, rect);
    expect(mid.x).toBeCloseTo(0.5);
    expect(mid.y).toBeCloseTo(0.25);
    expect(L.mapPoint(0, 5000, rect)).toEqual({ x: 0, y: 1 });
  });

  it('display modes: fill covers the screen, fit letterboxes, stretch uses the whole container', () => {
    const fill = L.placeRect('fill', 1000, 1000, 1280, 560); // wide picture in a square window
    expect(fill.height).toBeCloseTo(1000);
    expect(fill.width).toBeGreaterThan(1000);
    expect(fill.x).toBeLessThan(0);
    const fit = L.placeRect('fit', 1000, 1000, 1280, 560);
    expect(fit.width).toBeCloseTo(1000);
    expect(fit.y).toBeGreaterThan(0);
    expect(L.placeRect('stretch', 1000, 1000, 1280, 560)).toEqual({ x: 0, y: 0, width: 1000, height: 1000 });
    // a touch in the middle of the window is the middle of the picture in every mode
    expect(L.mapPoint(500, 500, fill).x).toBeCloseTo(0.5);
  });

  it('display mode defaults to auto and cycles auto -> fill -> fit (stretch only if stored)', () => {
    expect(L.normalizeMode(null)).toBe('auto');
    expect(L.normalizeMode('zoom')).toBe('auto');
    expect(L.normalizeMode('stretch')).toBe('stretch');
    expect(L.nextMode('auto')).toBe('fill');
    expect(L.nextMode('fill')).toBe('fit');
    expect(L.nextMode('fit')).toBe('auto');
    expect(L.nextMode('stretch')).toBe('auto');
  });

  it('auto: fills a close shape without distortion, fits a very different one (same as the full version)', () => {
    expect(L.resolveMode('auto', 1920, 1080, 2712, 1220)).toBe('fill');
    expect(L.resolveMode('auto', 1920, 1080, 560, 1280)).toBe('fit');
    expect(L.resolveMode('fit', 1920, 1080, 2712, 1220)).toBe('fit');
    const r = L.placeRect('auto', 1920, 1080, 2712, 1220);
    expect(r.height).toBeCloseTo(1080);
    expect(r.width / r.height).toBeCloseTo(2712 / 1220);
  });

  it('frame duration uses real spacing, clamped, with fallback', () => {
    expect(L.frameDurationMs(null, 100, 33)).toBe(33);
    expect(L.frameDurationMs(0, 16000, 33)).toBe(16);
    expect(L.frameDurationMs(0, 5000000, 33)).toBe(200);
    expect(L.frameDurationMs(10, 5, 33)).toBe(33);
  });

  it('live edge jumps when lagging and leaves a healthy playhead alone', () => {
    expect(L.liveEdgeTarget(0, [], 4)).toBeNull();
    expect(L.liveEdgeTarget(1, [{ start: 0, end: 3 }], 4)).toBeCloseTo(2.95);
    expect(L.liveEdgeTarget(2.9, [{ start: 0, end: 3 }], 4)).toBeNull();
  });

  it('key frame gate requests a key frame once per loss', () => {
    const g = new L.KeyFrameGate();
    expect(g.accept(false)).toBe(false);
    expect(g.accept(true)).toBe(true);
    expect(g.accept(false)).toBe(true);
    expect(g.markLost()).toBe(true);
    expect(g.markLost()).toBe(false);
    expect(g.accept(false)).toBe(false);
    expect(g.accept(true)).toBe(true);
  });

  it('touch tracker assigns slots, throttles moves per pointer and cancels', () => {
    const events: number[][] = [];
    const t = new L.TouchTracker((a: number, id: number) => events.push([a, id]));
    t.down(7, 0, 0);
    t.down(9, 0, 0);
    t.move(7, 0, 0, 1000);
    t.move(7, 0, 0, 1005); // < 16.6 ms: dropped
    t.move(9, 0, 0, 1005); // the other pointer has its own throttle
    t.up(7, 0, 0);
    t.cancel();
    expect(events).toEqual([[0, 0], [0, 1], [1, 0], [1, 1], [2, 0], [3, 0]]);
  });

  it('jitter buffer primes, plays and zero-fills', () => {
    const jb = new L.JitterBuffer(48, 50, 150);
    const chunk = new Int16Array(2 * 48 * 60).fill(16384); // 60 ms
    const l = new Float32Array(100);
    const r = new Float32Array(100);
    expect(jb.pull(l, r)).toBe(0);
    jb.push(chunk);
    expect(jb.pull(l, r)).toBe(100);
    expect(l[0]).toBeCloseTo(0.5);
  });

  it('pcm is decoded little-endian and resampled when the context is not 48 kHz', () => {
    const pcm = Uint8Array.from([0x00, 0x40, 0xff, 0xff, 0x00, 0x40, 0xff, 0xff]); // 2 frames of (16384, -1)
    expect(Array.from(L.pcmToChunk(pcm, 48000))).toEqual([16384, -1, 16384, -1]);
    expect(L.pcmToChunk(pcm, 24000).length).toBe(2);
  });
});
