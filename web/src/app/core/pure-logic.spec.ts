import { BackoffPolicy } from './net/backoff';
import { mapTouch, MoveThrottle, NormalizedPoint, placeVideo, resolveMode } from './display/display-mode';
import { TouchTracker } from './input/touch-tracker';
import { ChunkPool, JitterBuffer } from './audio/jitter-buffer';
import { Ema, StatsCalculator } from './stats/stats-calculator';
import { KNOWN_APPS, resolveApps } from './apps/app-catalog';
import { TouchAction } from './protocol/payloads';

describe('BackoffPolicy', () => {
  it('grows and caps', () => {
    const b = new BackoffPolicy(500, 4000, 2);
    expect([b.next(), b.next(), b.next(), b.next(), b.next()]).toEqual([500, 1000, 2000, 4000, 4000]);
  });

  it('reset restarts from the initial delay', () => {
    const b = new BackoffPolicy(1000, 8000);
    b.next();
    b.next();
    b.reset();
    expect(b.next()).toBe(1000);
  });

  it('rejects invalid arguments', () => {
    expect(() => new BackoffPolicy(0)).toThrow(RangeError);
    expect(() => new BackoffPolicy(2000, 1000)).toThrow(RangeError);
    expect(() => new BackoffPolicy(100, 1000, 0.5)).toThrow(RangeError);
  });

  it('default policy caps at 5 seconds', () => {
    const b = new BackoffPolicy();
    let last = 0;
    for (let i = 0; i < 30; i++) last = b.next();
    expect(last).toBe(5000);
  });
});

describe('display placement', () => {
  it('fit pillar-boxes a portrait video in a landscape container', () => {
    expect(placeVideo('fit', 1920, 1080, 480, 1080)).toEqual({ x: 720, y: 0, width: 480, height: 1080 });
  });

  it('fit letter-boxes a wide video in a square container', () => {
    const r = placeVideo('fit', 1000, 1000, 1920, 1080);
    expect(r.width).toBeCloseTo(1000);
    expect(r.height).toBeCloseTo(562.5);
    expect(r.y).toBeCloseTo(218.75);
  });

  it('fill covers the container and crops with negative offsets', () => {
    const r = placeVideo('fill', 1920, 1080, 480, 1080);
    expect(r.width).toBeCloseTo(1920);
    expect(r.height).toBeCloseTo(4320);
    expect(r.y).toBeCloseTo(-1620);
  });

  it('stretch is the whole container', () => {
    expect(placeVideo('stretch', 800, 600, 16, 9)).toEqual({ x: 0, y: 0, width: 800, height: 600 });
  });

  it('auto fills when the shapes are close and fits when they are far apart (never distorts)', () => {
    // landscape phone (2712x1220 ~ 2.22) on a 16:9 car screen: ~20% crop -> fill, no bars
    expect(resolveMode('auto', 1920, 1080, 2712, 1220)).toBe('fill');
    const r = placeVideo('auto', 1920, 1080, 2712, 1220);
    expect(r.height).toBeCloseTo(1080);
    expect(r.width / r.height).toBeCloseTo(2712 / 1220);
    // portrait phone on a wide screen: filling would hide most of it -> fit
    expect(resolveMode('auto', 1920, 1080, 560, 1280)).toBe('fit');
    expect(placeVideo('auto', 1920, 1080, 560, 1280).height).toBeCloseTo(1080);
    // explicit modes are untouched
    expect(resolveMode('stretch', 1, 1, 9, 1)).toBe('stretch');
    // same shape: fills exactly
    expect(placeVideo('auto', 1280, 720, 1920, 1080)).toEqual({ x: 0, y: 0, width: 1280, height: 720 });
  });

  it('degenerate sizes return the container', () => {
    expect(placeVideo('fit', 800, 600, 0, 0)).toEqual({ x: 0, y: 0, width: 800, height: 600 });
    expect(placeVideo('fit', -5, 600, 10, 10)).toEqual({ x: 0, y: 0, width: 0, height: 600 });
  });
});

describe('mapTouch', () => {
  const out: NormalizedPoint = { x: 0, y: 0 };

  it('maps the centre to 0.5 in every mode', () => {
    for (const mode of ['fit', 'fill', 'stretch'] as const) {
      expect(mapTouch(960, 540, 1920, 1080, 480, 1080, mode, out)).toBe(true);
      expect(out.x).toBeCloseTo(0.5);
      expect(out.y).toBeCloseTo(0.5);
    }
  });

  it('fit: bars are outside and clamp to the edge', () => {
    expect(mapTouch(100, 540, 1920, 1080, 480, 1080, 'fit', out)).toBe(false);
    expect(out.x).toBe(0);
    expect(out.y).toBeCloseTo(0.5);
  });

  it('fit: video corners map to the unit square', () => {
    expect(mapTouch(720, 0, 1920, 1080, 480, 1080, 'fit', out)).toBe(true);
    expect([out.x, out.y]).toEqual([0, 0]);
    expect(mapTouch(1200, 1080, 1920, 1080, 480, 1080, 'fit', out)).toBe(true);
    expect([out.x, out.y]).toEqual([1, 1]);
  });

  it('fill: the container top edge maps below the video top (cropped)', () => {
    expect(mapTouch(960, 0, 1920, 1080, 480, 1080, 'fill', out)).toBe(true);
    expect(out.y).toBeCloseTo(0.375);
  });

  it('stretch is linear', () => {
    expect(mapTouch(480, 270, 1920, 1080, 480, 1080, 'stretch', out)).toBe(true);
    expect([out.x, out.y]).toEqual([0.25, 0.25]);
  });

  it('points outside the container are rejected in every mode', () => {
    for (const mode of ['fit', 'fill', 'stretch'] as const) {
      expect(mapTouch(-5, 10, 1920, 1080, 1280, 720, mode, out)).toBe(false);
      expect(mapTouch(10, 2000, 1920, 1080, 1280, 720, mode, out)).toBe(false);
    }
  });

  it('empty geometry yields false and zeros', () => {
    expect(mapTouch(1, 1, 0, 0, 10, 10, 'fit', out)).toBe(false);
    expect([out.x, out.y]).toEqual([0, 0]);
  });
});

describe('MoveThrottle', () => {
  it('allows the first event and rate-limits the rest', () => {
    const t = new MoveThrottle(8);
    expect(t.allow(0)).toBe(true);
    expect(t.allow(4)).toBe(false);
    expect(t.allow(8.5)).toBe(true);
  });

  it('reset allows immediately', () => {
    const t = new MoveThrottle(100);
    t.allow(0);
    t.reset();
    expect(t.allow(1)).toBe(true);
  });
});

describe('TouchTracker', () => {
  type Ev = [TouchAction, number, number, number];
  const make = () => {
    const events: Ev[] = [];
    return { events, tracker: new TouchTracker((a, id, x, y) => events.push([a, id, x, y])) };
  };

  it('assigns the smallest free slot and reuses it after release', () => {
    const { events, tracker } = make();
    tracker.down(100, 0, 0);
    tracker.down(200, 0, 0);
    tracker.up(100, 0, 0);
    tracker.down(300, 0, 0);
    expect(events.map((e) => [e[0], e[1]])).toEqual([
      [TouchAction.Down, 0], [TouchAction.Down, 1], [TouchAction.Up, 0], [TouchAction.Down, 0],
    ]);
  });

  it('ignores moves and ups for unknown pointers and duplicate downs', () => {
    const { events, tracker } = make();
    tracker.move(9, 0, 0, 0);
    tracker.up(9, 0, 0);
    tracker.down(1, 0.1, 0.2);
    tracker.down(1, 0.3, 0.4);
    expect(events.length).toBe(1);
    expect(tracker.activeCount).toBe(1);
  });

  it('throttles moves but never drops down/up', () => {
    const { events, tracker } = make();
    tracker.down(1, 0, 0);
    tracker.move(1, 0.1, 0, 100);
    tracker.move(1, 0.2, 0, 102); // < 8.3 ms later: dropped
    tracker.move(1, 0.3, 0, 110);
    tracker.up(1, 0.3, 0);
    expect(events.map((e) => e[0])).toEqual([TouchAction.Down, TouchAction.Move, TouchAction.Move, TouchAction.Up]);
  });

  it('a new gesture resets the throttle', () => {
    const { events, tracker } = make();
    tracker.down(1, 0, 0);
    tracker.move(1, 0, 0, 100);
    tracker.up(1, 0, 0);
    tracker.down(2, 0, 0);
    tracker.move(2, 0, 0, 101);
    expect(events.filter((e) => e[0] === TouchAction.Move).length).toBe(2);
  });

  it('supports at most 10 simultaneous pointers', () => {
    const { events, tracker } = make();
    for (let i = 0; i < 12; i++) tracker.down(i, 0, 0);
    expect(events.length).toBe(10);
    expect(tracker.activeCount).toBe(10);
  });

  it('cancel sends one Cancel and clears state; no-op when idle', () => {
    const { events, tracker } = make();
    tracker.cancel();
    expect(events.length).toBe(0);
    tracker.down(1, 0, 0);
    tracker.down(2, 0, 0);
    tracker.cancel();
    expect(events.at(-1)![0]).toBe(TouchAction.Cancel);
    expect(tracker.activeCount).toBe(0);
    tracker.up(1, 0, 0);
    expect(events.at(-1)![0]).toBe(TouchAction.Cancel);
  });
});

describe('JitterBuffer', () => {
  const chunk = (ms: number, value = 16384): Int16Array => new Int16Array(ms * 48 * 2).fill(value);
  const out = (ms: number) => [new Float32Array(ms * 48), new Float32Array(ms * 48)] as const;

  it('stays silent until primed', () => {
    const jb = new JitterBuffer();
    for (let i = 0; i < 4; i++) jb.push(chunk(10));
    const [l, r] = out(10);
    expect(jb.pull(l, r)).toBe(0);
    expect(l.every((v) => v === 0)).toBe(true);
    jb.push(chunk(10));
    expect(jb.pull(l, r)).toBe(480);
    expect(l[0]).toBeCloseTo(0.5);
    expect(r[479]).toBeCloseTo(0.5);
  });

  it('plays across chunk boundaries and returns consumed chunks', () => {
    const released: Int16Array[] = [];
    const jb = new JitterBuffer(48, 20, 150, (c) => released.push(c));
    jb.push(chunk(10, 100));
    jb.push(chunk(10, 200));
    const [l, r] = out(15);
    expect(jb.pull(l, r)).toBe(720);
    expect(l[0]).toBeCloseTo(100 / 32768);
    expect(l[719]).toBeCloseTo(200 / 32768);
    expect(released.length).toBe(1);
    expect(jb.bufferedMs).toBeCloseTo(5);
  });

  it('underrun zero-fills, counts, and re-primes', () => {
    const jb = new JitterBuffer(48, 20, 150);
    jb.push(chunk(20));
    const [l, r] = out(30);
    expect(jb.pull(l, r)).toBe(960);
    expect(l[1000]).toBe(0);
    expect(jb.underruns).toBe(1);
    jb.push(chunk(10));
    const [l2, r2] = out(5);
    expect(jb.pull(l2, r2)).toBe(0); // needs priming again
  });

  it('drops the oldest chunks when the maximum is exceeded and releases them', () => {
    const released: Int16Array[] = [];
    const jb = new JitterBuffer(48, 50, 150, (c) => released.push(c));
    const first = chunk(10, 1);
    jb.push(first);
    for (let i = 0; i < 16; i++) jb.push(chunk(10, 2));
    expect(jb.droppedChunks).toBeGreaterThan(0);
    expect(jb.bufferedMs).toBeLessThanOrEqual(60);
    expect(released[0]).toBe(first);
  });

  it('clear releases everything and resets priming', () => {
    let released = 0;
    const jb = new JitterBuffer(48, 20, 150, () => released++);
    jb.push(chunk(10));
    jb.push(chunk(10));
    jb.clear();
    expect(released).toBe(2);
    expect(jb.bufferedMs).toBe(0);
  });

  it('rejects maxMs below targetMs', () => {
    expect(() => new JitterBuffer(48, 100, 50)).toThrow(RangeError);
  });

  it('survives long runs without losing frame accounting (compaction)', () => {
    const jb = new JitterBuffer(48, 10, 150);
    const [l, r] = out(10);
    for (let i = 0; i < 500; i++) {
      jb.push(chunk(10));
      jb.pull(l, r);
    }
    expect(jb.bufferedMs).toBeLessThan(25);
  });
});

describe('ChunkPool', () => {
  it('reuses chunks of the same length and bounds its size', () => {
    const pool = new ChunkPool();
    const a = pool.rent(960);
    pool.giveBack(a);
    expect(pool.rent(960)).toBe(a);
    expect(pool.rent(960)).not.toBe(a);
    for (let i = 0; i < 100; i++) pool.giveBack(new Int16Array(10));
    let reused = 0;
    for (let i = 0; i < 100; i++) if (pool.rent(10).buffer.byteLength === 20) reused++;
    expect(reused).toBe(100);
  });
});

describe('StatsCalculator', () => {
  it('first update is a baseline', () => {
    const s = new StatsCalculator().update(1000, 100, 50000, 0, 12);
    expect([s.fps, s.bitrateKbps, s.rttMs]).toEqual([0, 0, 12]);
  });

  it('computes rates and passes decode time and drops through', () => {
    const c = new StatsCalculator();
    c.update(0, 0, 0, 0, 5);
    const s = c.update(1000, 60, 1_500_000, 3, 8, 4.5);
    expect(s.fps).toBeCloseTo(60);
    expect(s.bitrateKbps).toBe(12000);
    expect(s.droppedFrames).toBe(3);
    expect(s.decodeMs).toBe(4.5);
  });

  it('counter resets do not go negative', () => {
    const c = new StatsCalculator();
    c.update(0, 100, 10000, 0, 1);
    const s = c.update(1000, 5, 100, 0, 1);
    expect([s.fps, s.bitrateKbps]).toEqual([0, 0]);
  });

  it('scales for uneven intervals', () => {
    const c = new StatsCalculator();
    c.update(0, 0, 0, 0, 1);
    expect(c.update(500, 15, 0, 0, 1).fps).toBeCloseTo(30);
  });
});

describe('Ema', () => {
  it('seeds with the first sample then smooths', () => {
    const e = new Ema(0.5);
    expect(e.add(10)).toBe(10);
    expect(e.add(20)).toBe(15);
    e.reset();
    expect(e.add(4)).toBe(4);
    expect(e.current).toBe(4);
  });
});

describe('app catalog', () => {
  it('resolves only installed apps, in catalog order', () => {
    expect(resolveApps(['com.spotify.music', 'com.waze', 'x']).map((a) => a.label)).toEqual(['Waze', 'Spotify']);
  });

  it('dialer matches whichever package is installed', () => {
    expect(resolveApps(['com.samsung.android.dialer'])).toEqual([{ label: 'Telefón', package: 'com.samsung.android.dialer' }]);
  });

  it('nothing installed yields an empty list', () => {
    expect(resolveApps([])).toEqual([]);
    expect(KNOWN_APPS.length).toBe(5);
  });
});
