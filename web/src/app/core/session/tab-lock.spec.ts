import { FakeEndpoint, FakeHub } from '../../testing/fake-tab-channel';
import { LockState, TabLock } from './tab-lock';

interface Tab {
  lock: TabLock;
  changes: LockState[];
  visible: boolean;
  endpoint: FakeEndpoint;
}

describe('TabLock (one active tab per browser)', () => {
  let hub: FakeHub;

  const tab = (): Tab => {
    const t = { changes: [], visible: true } as unknown as Tab;
    t.lock = new TabLock(
      () => (t.endpoint = hub.endpoint()),
      (s) => t.changes.push(s),
      { canClaim: () => t.visible },
    );
    return t;
  };

  beforeEach(() => {
    vi.useFakeTimers();
    hub = new FakeHub();
  });

  afterEach(() => vi.useRealTimers());

  it('a lone tab becomes the owner after the short claim wait', () => {
    const a = tab();
    a.lock.acquire();
    expect(a.lock.state()).toBe('checking');
    vi.advanceTimersByTime(299);
    expect(a.lock.state()).toBe('checking');
    vi.advanceTimersByTime(2);
    expect(a.lock.state()).toBe('owner');
  });

  it('without any channel the tab owns immediately', () => {
    const changes: LockState[] = [];
    const lock = new TabLock(() => null, (s) => changes.push(s));
    lock.acquire();
    expect(lock.state()).toBe('owner');
    expect(changes).toEqual(['owner']);
  });

  it('a second tab learns the owner exists and stays quiet instead of connecting', () => {
    const a = tab();
    const b = tab();
    a.lock.acquire();
    vi.advanceTimersByTime(400);
    b.lock.acquire();
    vi.advanceTimersByTime(5000);
    expect(a.lock.state()).toBe('owner');
    expect(b.lock.state()).toBe('other');
    expect(b.changes).not.toContain('owner'); // never became owner: it never connected
  });

  it('two tabs started at the same moment end with exactly one owner', () => {
    const a = tab();
    const b = tab();
    a.lock.acquire();
    b.lock.acquire();
    vi.advanceTimersByTime(10_000);
    const owners = [a, b].filter((t) => t.lock.state() === 'owner');
    expect(owners).toHaveLength(1);
    expect([a, b].filter((t) => t.lock.state() === 'other')).toHaveLength(1);
    // and it stays that way
    vi.advanceTimersByTime(60_000);
    expect([a, b].filter((t) => t.lock.state() === 'owner')).toHaveLength(1);
  });

  it('three tabs: one owner, two others, stable for a minute', () => {
    const tabs = [tab(), tab(), tab()];
    tabs.forEach((t) => t.lock.acquire());
    vi.advanceTimersByTime(60_000);
    expect(tabs.filter((t) => t.lock.state() === 'owner')).toHaveLength(1);
    expect(tabs.filter((t) => t.lock.state() === 'other')).toHaveLength(2);
  });

  it('takeOver: the user taps "Zobraziť tu" in the quiet tab, it becomes owner and the old owner yields', () => {
    const a = tab();
    const b = tab();
    a.lock.acquire();
    vi.advanceTimersByTime(400);
    b.lock.acquire();
    vi.advanceTimersByTime(400);
    b.lock.takeOver();
    expect(b.lock.state()).toBe('owner');
    expect(a.lock.state()).toBe('other');
    vi.advanceTimersByTime(60_000);
    expect(b.lock.state()).toBe('owner'); // A does not fight back
    expect(a.lock.state()).toBe('other');
  });

  it('release: the owner closing hands the lock to a visible waiting tab immediately', () => {
    const a = tab();
    const b = tab();
    a.lock.acquire();
    vi.advanceTimersByTime(400);
    b.lock.acquire();
    vi.advanceTimersByTime(400);
    a.lock.release();
    expect(a.lock.state()).toBe('idle');
    vi.advanceTimersByTime(400);
    expect(b.lock.state()).toBe('owner');
  });

  it('release does not hand the lock to a hidden tab', () => {
    const a = tab();
    const b = tab();
    a.lock.acquire();
    vi.advanceTimersByTime(400);
    b.lock.acquire();
    vi.advanceTimersByTime(400);
    b.visible = false;
    a.lock.release();
    vi.advanceTimersByTime(20_000);
    expect(b.lock.state()).toBe('other');
  });

  it('a crashed owner (no goodbye, no heartbeat) is replaced once the heartbeat lapses', () => {
    const a = tab();
    const b = tab();
    a.lock.acquire();
    vi.advanceTimersByTime(400);
    b.lock.acquire();
    vi.advanceTimersByTime(400);
    // the owner vanishes without telling anyone: silence its channel
    a.endpoint.close();
    vi.advanceTimersByTime(10_000);
    expect(b.lock.state()).toBe('owner');
  });

  it('a hidden tab that lost the owner does not steal it', () => {
    const a = tab();
    const b = tab();
    a.lock.acquire();
    vi.advanceTimersByTime(400);
    b.lock.acquire();
    vi.advanceTimersByTime(400);
    b.visible = false;
    a.endpoint.close();
    vi.advanceTimersByTime(20_000);
    expect(b.lock.state()).toBe('other');
  });

  it('re-acquiring after a pause finds the new owner and does not fight it', () => {
    const a = tab();
    const b = tab();
    a.lock.acquire();
    vi.advanceTimersByTime(400);
    a.lock.release(); // A paused (hidden for long)
    b.lock.acquire();
    vi.advanceTimersByTime(400);
    expect(b.lock.state()).toBe('owner');
    a.lock.acquire(); // A visible again
    vi.advanceTimersByTime(5000);
    expect(a.lock.state()).toBe('other');
    expect(b.lock.state()).toBe('owner');
  });
});
