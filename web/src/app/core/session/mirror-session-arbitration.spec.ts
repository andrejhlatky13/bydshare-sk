import { TestBed } from '@angular/core/testing';
import { AudioPlayer } from '../audio/audio-player';
import { PacketSocket, SOCKET_FACTORY } from '../net/packet-socket';
import { PacketType } from '../protocol/packet';
import { decodeHello, encodeConfig } from '../protocol/payloads';
import { SettingsService } from '../settings/settings.service';
import { VideoPipeline } from '../video/video-pipeline';
import { MemorySettings } from '../../testing/memory-settings';
import { FakeHub } from '../../testing/fake-tab-channel';
import { fakeAudioPlayer, fakeVideoPipeline, FakeSocket, parseSent, socketFactory } from '../../testing/fakes';
import { BUSY_RETRY_MS, HIDDEN_PAUSE_MS, MirrorSession } from './mirror-session';
import { TAB_CHANNEL_FACTORY, TabChannelFactory } from './tab-lock';

/**
 * The phone serves one receiver. These tests drive MirrorSession through the busy / takeover / other-tab /
 * hidden-tab state machine and assert it never hammers or fights.
 */
describe('MirrorSession: busy, takeover, tabs, visibility', () => {
  let factory: ReturnType<typeof socketFactory>;
  let session: MirrorSession;
  let hub: FakeHub;
  let channelFactory: TabChannelFactory;
  let visibility: 'visible' | 'hidden';

  const helloOf = (s: FakeSocket) => decodeHello(parseSent(s.sent[0]).payload);
  const last = (): FakeSocket => factory.sockets.at(-1)!;
  const configPayload = encodeConfig({ codecMime: 'video/avc', width: 480, height: 1072, rotation: 0 });

  /** Phone side of a refusal: Busy, then it closes the connection. */
  const refuse = (s: FakeSocket): void => {
    s.receivePacket(PacketType.Busy);
    s.remoteClose();
  };

  const setVisibility = (state: 'visible' | 'hidden'): void => {
    visibility = state;
    document.dispatchEvent(new Event('visibilitychange'));
  };

  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal('VideoDecoder', class {});
    vi.stubGlobal('EncodedVideoChunk', class {});
    visibility = 'visible';
    vi.spyOn(document, 'visibilityState', 'get').mockImplementation(() => visibility);
    factory = socketFactory();
    hub = new FakeHub();
    channelFactory = () => null;
    TestBed.configureTestingModule({
      providers: [
        { provide: SOCKET_FACTORY, useValue: factory.create },
        { provide: VideoPipeline, useValue: fakeVideoPipeline() },
        { provide: AudioPlayer, useValue: fakeAudioPlayer() },
        { provide: TAB_CHANNEL_FACTORY, useValue: () => channelFactory() },
        MemorySettings,
      ],
    });
    session = TestBed.inject(MirrorSession);
    TestBed.inject(SettingsService);
    TestBed.inject(PacketSocket);
  });

  afterEach(() => {
    session.stop();
    vi.useRealTimers();
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  describe('phone is busy with another screen', () => {
    it('shows "Mobil sa zobrazuje na inej obrazovke" with a takeover button', () => {
      session.start();
      refuse(last());
      expect(session.busy()).toBe(true);
      const status = session.status();
      expect(status.headline).toBe('Mobil sa zobrazuje na inej obrazovke');
      expect(status.canTakeOver).toBe(true);
    });

    it('retries slowly (every 5 s), never faster, however many times it is refused', () => {
      session.start();
      refuse(last());
      expect(factory.sockets).toHaveLength(1);
      vi.advanceTimersByTime(BUSY_RETRY_MS - 1);
      expect(factory.sockets).toHaveLength(1);
      vi.advanceTimersByTime(2);
      expect(factory.sockets).toHaveLength(2);

      // over a minute of refusals: one attempt per 5 s, not a storm
      for (let i = 0; i < 12; i++) {
        last().open();
        refuse(last());
        vi.advanceTimersByTime(BUSY_RETRY_MS + 1);
      }
      expect(factory.sockets.length).toBeLessThanOrEqual(2 + 12 + 1);
      expect(factory.sockets.length).toBeGreaterThanOrEqual(12);
    });

    it('keeps the busy screen between retries instead of flickering to "connecting"', () => {
      session.start();
      last().open();
      refuse(last());
      vi.advanceTimersByTime(BUSY_RETRY_MS + 1); // the retry socket is now connecting
      expect(session.busy()).toBe(true);
      expect(session.status().headline).toBe('Mobil sa zobrazuje na inej obrazovke');
    });

    it('a normal Hello carries no takeover flag', () => {
      session.start();
      last().open();
      expect(helloOf(last()).takeover).toBe(false);
    });

    it('takeOver(): reconnects at once and the Hello asks to take over; only that one Hello', () => {
      session.start();
      last().open();
      refuse(last());
      expect(factory.sockets).toHaveLength(1);

      session.takeOver();
      expect(factory.sockets).toHaveLength(2); // no waiting out the 5 s
      expect(session.busy()).toBe(false); // the busy screen goes away while we reconnect
      last().open();
      expect(helloOf(last()).takeover).toBe(true);

      // the takeover was spent: if the link drops and we reconnect, we do not take over again
      last().remoteClose();
      vi.advanceTimersByTime(600);
      last().open();
      expect(helloOf(last()).takeover).toBe(false);
    });

    it('once admitted (no Busy) the busy flag clears by itself', () => {
      session.start();
      last().open();
      refuse(last());
      vi.advanceTimersByTime(BUSY_RETRY_MS + 1);
      last().open(); // the other receiver left; we are waiting for consent now
      vi.advanceTimersByTime(1100);
      expect(session.busy()).toBe(false);
      expect(session.status().headline).toBe('Čakám na súhlas v mobile – ťukni na upozornenie v mobile');
    });

    it('a Config clears nothing it should not: streaming shows the video regardless', () => {
      session.start();
      last().open();
      last().receivePacket(PacketType.Config, 0, 0, configPayload);
      expect(session.streaming()).toBe(true);
      expect(session.busy()).toBe(false);
    });

    it('unreachable phone while busy: the busy screen yields to the normal waiting screen', () => {
      session.start();
      last().open();
      refuse(last());
      vi.advanceTimersByTime(BUSY_RETRY_MS + 1);
      last().remoteClose(); // retry never connected
      expect(session.busy()).toBe(false);
    });
  });

  describe('another tab of this browser', () => {
    const startTab = (): MirrorSession => {
      channelFactory = () => hub.endpoint();
      session.start();
      return session;
    };

    it('the first tab connects after the short claim wait', () => {
      startTab();
      expect(factory.sockets).toHaveLength(0);
      vi.advanceTimersByTime(350);
      expect(factory.sockets).toHaveLength(1);
      expect(session.otherTab()).toBe(false);
    });

    it('a second tab does not connect: it shows "Otvorené v inom okne" with a takeover button', () => {
      // tab 1 (simulated by a bare lock on the hub, i.e. another page)
      const peer = hub.endpoint();
      peer.onMessage = (m) => {
        if (m.t === 'who') peer.post({ t: 'active', id: 'peer' });
      };
      startTab();
      vi.advanceTimersByTime(5000);
      expect(factory.sockets).toHaveLength(0);
      expect(session.otherTab()).toBe(true);
      const status = session.status();
      expect(status.headline).toBe('Otvorené v inom okne');
      expect(status.canTakeOver).toBe(true);
    });

    it('takeOver() in the quiet tab connects it and the previous owner yields', () => {
      const peer = hub.endpoint();
      let peerYielded = false;
      peer.onMessage = (m) => {
        if (m.t === 'who') peer.post({ t: 'active', id: 'peer' });
        if (m.t === 'takeover') peerYielded = true;
      };
      startTab();
      vi.advanceTimersByTime(1000);
      expect(session.otherTab()).toBe(true);
      session.takeOver();
      expect(peerYielded).toBe(true);
      expect(session.otherTab()).toBe(false);
      expect(factory.sockets).toHaveLength(1);
    });

    it('yielding to another tab disconnects this one without leaving a reconnect loop behind', () => {
      const peer = hub.endpoint();
      const beat = setInterval(() => peer.post({ t: 'active', id: 'someone-else' }), 1000); // the new owner heartbeats
      startTab();
      vi.advanceTimersByTime(350);
      last().open();
      last().receivePacket(PacketType.Config, 0, 0, configPayload);
      const count = factory.sockets.length;
      peer.post({ t: 'takeover', id: 'someone-else' });
      expect(session.otherTab()).toBe(true);
      expect(session.streaming()).toBe(false);
      vi.advanceTimersByTime(30_000);
      expect(factory.sockets).toHaveLength(count); // quiet: no reconnect attempts
      clearInterval(beat);
    });
  });

  describe('hidden tab (timer throttling)', () => {
    it('a brief hide keeps the connection untouched', () => {
      session.start();
      last().open();
      setVisibility('hidden');
      vi.advanceTimersByTime(HIDDEN_PAUSE_MS - 6000); // shorter than the pause, and than the 6 s silence limit
      setVisibility('visible');
      expect(factory.sockets).toHaveLength(1);
      expect(last().closed).toBe(false);
    });

    it('hidden for long pauses (frees the phone); showing again reconnects cleanly with one new socket', () => {
      session.start();
      last().open();
      last().receivePacket(PacketType.Config, 0, 0, configPayload);
      setVisibility('hidden');
      vi.advanceTimersByTime(HIDDEN_PAUSE_MS + 1);
      expect(last().closed).toBe(true);
      expect(session.streaming()).toBe(false);
      const count = factory.sockets.length;
      vi.advanceTimersByTime(60_000);
      expect(factory.sockets).toHaveLength(count); // paused: no reconnect while hidden

      setVisibility('visible');
      expect(factory.sockets).toHaveLength(count + 1);
      last().open();
      expect(helloOf(last()).takeover).toBe(false); // resuming never takes over
    });

    it('timers throttled so hard that the pause never fired: resume still reconnects from scratch', () => {
      session.start();
      last().open();
      setVisibility('hidden');
      // no timer callbacks run (throttled), but wall time passes
      vi.setSystemTime(Date.now() + 5 * 60_000);
      vi.spyOn(performance, 'now').mockReturnValue(performance.now() + 5 * 60_000);
      const before = factory.sockets.length;
      setVisibility('visible');
      expect(factory.sockets.length).toBe(before + 1);
    });
  });

  describe('no flapping between two sessions sharing one phone', () => {
    it('a refused receiver sends at most one Hello per busy-retry period for 5 simulated minutes', () => {
      session.start();
      let hellos = 0;
      for (let t = 0; t < 300_000; t += 100) {
        const s = last();
        if (s.readyState === 0 && !s.closed) {
          s.open();
          hellos++;
          refuse(s);
        }
        vi.advanceTimersByTime(100);
      }
      // 300 s / 5 s = 60 attempts; allow slack for the first fast attempt
      expect(hellos).toBeLessThanOrEqual(62);
      expect(hellos).toBeGreaterThanOrEqual(50);
    });
  });
});
