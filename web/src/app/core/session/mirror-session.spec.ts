import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AudioPlayer } from '../audio/audio-player';
import { PacketSocket, SOCKET_FACTORY } from '../net/packet-socket';
import { PacketType, PacketFlags } from '../protocol/packet';
import {
  decodeHello, decodeKey, decodeLaunchApp, decodeText, decodeTouch, encodeAppList, encodeConfig, KeyCode, TouchAction,
} from '../protocol/payloads';
import { MemorySettings } from '../../testing/memory-settings';
import { SettingsService } from '../settings/settings.service';
import { VideoPipeline } from '../video/video-pipeline';
import { fakeAudioPlayer, fakeVideoPipeline, FakeSocket, parseSent, socketFactory } from '../../testing/fakes';
import { MirrorSession } from './mirror-session';
import { TAB_CHANNEL_FACTORY } from './tab-lock';

describe('MirrorSession', () => {
  let factory: ReturnType<typeof socketFactory>;
  let video: ReturnType<typeof fakeVideoPipeline>;
  let audio: ReturnType<typeof fakeAudioPlayer>;
  let session: MirrorSession;
  let settings: SettingsService;
  let socket: PacketSocket;

  const connect = (): FakeSocket => {
    session.start();
    const s = factory.sockets.at(-1)!;
    s.open();
    return s;
  };
  const configPayload = encodeConfig({ codecMime: 'video/avc', width: 480, height: 1072, rotation: 0 });

  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal("VideoDecoder", class {});
    vi.stubGlobal("EncodedVideoChunk", class {});
    factory = socketFactory();
    video = fakeVideoPipeline();
    audio = fakeAudioPlayer();
    TestBed.configureTestingModule({
      providers: [
        { provide: SOCKET_FACTORY, useValue: factory.create },
        { provide: TAB_CHANNEL_FACTORY, useValue: () => null },
        { provide: VideoPipeline, useValue: video },
        { provide: AudioPlayer, useValue: audio },
        MemorySettings,
      ],
    });
    session = TestBed.inject(MirrorSession);
    settings = TestBed.inject(SettingsService);
    socket = TestBed.inject(PacketSocket);
  });

  afterEach(() => {
    session.stop();
    vi.useRealTimers();
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  describe('connecting', () => {
    it('defaults to the host that served the page', () => {
      expect(session.url()).toMatch(/^ws:\/\/[^/]+\/ws$/);
    });

    it('uses the manual host from settings when set', () => {
      settings.setHost('192.168.43.1:27184');
      expect(session.url()).toBe('ws://192.168.43.1:27184/ws');
    });

    it('sends Hello on open: protocol 2, H.264 only, audio per setting', () => {
      const s = connect();
      const hello = parseSent(s.sent[0]);
      expect(hello.type).toBe(PacketType.Hello);
      const payload = decodeHello(hello.payload);
      expect(payload.protocolVersion).toBe(2);
      expect(payload.codecs).toEqual(['video/avc']);
      expect(payload.wantsAudio).toBe(true);
      expect(payload.screenWidth).toBeGreaterThan(0);
    });

    it('announces the Auto box (at least 1280 on both axes) by default', () => {
      const s = connect();
      const hello = decodeHello(parseSent(s.sent[0]).payload);
      expect(hello.screenWidth).toBeGreaterThanOrEqual(1280);
      expect(hello.screenHeight).toBeGreaterThanOrEqual(1280);
    });

    it('announces the box of the chosen resolution', () => {
      settings.setResolution('1080p');
      let s = connect();
      let hello = decodeHello(parseSent(s.sent[0]).payload);
      expect([hello.screenWidth, hello.screenHeight]).toEqual([1920, 1920]);

      session.stop();
      settings.setResolution('native');
      s = connect();
      hello = decodeHello(parseSent(s.sent[0]).payload);
      expect([hello.screenWidth, hello.screenHeight]).toEqual([16384, 16384]);
    });

    it('declares wantsAudio=false when audio is off', () => {
      settings.setAudio(false);
      const s = connect();
      expect(decodeHello(parseSent(s.sent[0]).payload).wantsAudio).toBe(false);
    });
  });

  describe('receiving', () => {
    it('Config configures the video and marks the session as streaming', () => {
      const s = connect();
      expect(session.streaming()).toBe(false);
      s.receivePacket(PacketType.Config, 0, 0, configPayload);
      expect(video.configure).toHaveBeenCalledWith(480, 1072);
      expect(session.config()).toEqual({ codecMime: 'video/avc', width: 480, height: 1072, rotation: 0 });
      expect(session.streaming()).toBe(true);
      expect(audio.flush).toHaveBeenCalled();
    });

    it('Video packets go to the pipeline', () => {
      const s = connect();
      s.receivePacket(PacketType.Video, PacketFlags.KeyFrame, 7, Uint8Array.of(1, 2, 3));
      expect(video.feed).toHaveBeenCalledOnce();
      expect(video.feed.mock.calls[0][0].ptsUs).toBe(7);
    });

    it('Audio packets are played and flag audio as available; ignored when audio is off', () => {
      const s = connect();
      s.receivePacket(PacketType.Audio, 0, 0, new Uint8Array(8));
      expect(audio.push).toHaveBeenCalledOnce();
      expect(session.audioAvailable()).toBe(true);

      settings.setAudio(false);
      s.receivePacket(PacketType.Audio, 0, 0, new Uint8Array(8));
      expect(audio.push).toHaveBeenCalledOnce();
    });

    it('AppList resolves to the known apps that are installed', () => {
      const s = connect();
      s.receivePacket(PacketType.AppList, 0, 0, encodeAppList(['com.waze', 'com.unknown', 'com.spotify.music']));
      expect(session.apps().map((a) => a.label)).toEqual(['Waze', 'Spotify']);
    });

    it('Pong computes the round trip from the echoed timestamp', () => {
      let now = 5_000;
      vi.spyOn(performance, 'now').mockImplementation(() => now);
      const s = connect();
      vi.advanceTimersByTime(1000); // first tick sends a ping carrying now*1000 microseconds
      const ping = s.sent.map(parseSent).find((p) => p.type === PacketType.Ping)!;
      expect(ping.ptsUs).toBe(5_000_000);
      now = 5_023;
      s.receivePacket(PacketType.Pong, 0, ping.ptsUs);
      vi.advanceTimersByTime(1000);
      expect(session.stats().rttMs).toBe(23);
    });

    it('unknown packets (Bye, etc.) are ignored without side effects', () => {
      const s = connect();
      s.receivePacket(PacketType.Bye);
      expect(session.streaming()).toBe(false);
    });
  });

  describe('stats tick', () => {
    it('pings every other second and publishes rates + renderer info', () => {
      let now = 0;
      vi.spyOn(performance, 'now').mockImplementation(() => now);
      const s = connect();

      vi.advanceTimersByTime(1000);
      now = 1000;
      video.stats.framesRendered = 60;
      video.stats.framesDropped = 2;
      video.stats.decodeMs = 3.5;
      s.receivePacket(PacketType.Video, 0, 0, new Uint8Array(125_000));
      vi.advanceTimersByTime(1000);

      const pings = s.sent.map(parseSent).filter((p) => p.type === PacketType.Ping);
      expect(pings.length).toBe(1);
      const stats = session.stats();
      expect(stats.fps).toBeCloseTo(60);
      expect(stats.bitrateKbps).toBe(1000);
      expect(stats.droppedFrames).toBe(2);
      expect(stats.decodeMs).toBe(3.5);
      expect(session.rendererKind()).toBe('webcodecs');
    });
  });

  describe('input', () => {
    it('touch, key, text and launch packets carry the right payloads', () => {
      const s = connect();
      session.sendTouch(TouchAction.Down, 3, 0.25, 0.75);
      session.sendKey(KeyCode.VolumeUp);
      session.sendText('مرحبا');
      session.launchApp({ label: 'Waze', package: 'com.waze' });
      session.requestKeyFrame();

      const sent = s.sent.slice(1).map(parseSent);
      expect(sent.map((p) => p.type)).toEqual([PacketType.Touch, PacketType.Key, PacketType.Text, PacketType.LaunchApp, PacketType.RequestKeyframe]);
      expect(decodeTouch(sent[0].payload)).toEqual({ action: TouchAction.Down, pointerId: 3, x: 0.25, y: 0.75 });
      expect(decodeKey(sent[1].payload)).toBe(KeyCode.VolumeUp);
      expect(decodeText(sent[2].payload)).toBe('مرحبا');
      expect(decodeLaunchApp(sent[3].payload)).toBe('com.waze');
    });

    it('empty text is not sent', () => {
      const s = connect();
      session.sendText('');
      expect(s.sent.length).toBe(1); // only Hello
    });

    it('input before the link is open is dropped silently', () => {
      session.start();
      expect(() => session.sendKey(KeyCode.Back)).not.toThrow();
      expect(factory.sockets[0].sent.length).toBe(0);
    });
  });

  describe('dead link detection', () => {
    it('reconnects when the phone goes silent for more than 6 seconds (car switched off, no FIN)', () => {
      let now = 0;
      vi.spyOn(performance, 'now').mockImplementation(() => now);
      const first = connect();
      now = 5900;
      vi.advanceTimersByTime(1000); // tick: not stale yet
      expect(socket.state()).toBe('open');
      now = 6100;
      vi.advanceTimersByTime(1000); // tick: stale -> drop
      expect(first.closed).toBe(true);
      expect(socket.state()).toBe('waiting');
      vi.advanceTimersByTime(500);
      expect(factory.sockets.length).toBe(2);
    });

    it('any packet counts as proof of life', () => {
      let now = 0;
      vi.spyOn(performance, 'now').mockImplementation(() => now);
      const s = connect();
      now = 5000;
      s.receivePacket(PacketType.Pong, 0, 0);
      now = 10_000; // 5 s after the pong
      vi.advanceTimersByTime(1000);
      expect(socket.state()).toBe('open');
    });

    it('no false alarm after a normal close', () => {
      let now = 0;
      vi.spyOn(performance, 'now').mockImplementation(() => now);
      const s = connect();
      s.remoteClose();
      now = 60_000;
      vi.advanceTimersByTime(5000);
      expect(factory.sockets.length).toBeLessThanOrEqual(2);
    });
  });

  describe('lifecycle', () => {
    it('closing the link clears streaming state and stops ticking', () => {
      const s = connect();
      s.receivePacket(PacketType.Config, 0, 0, configPayload);
      s.receivePacket(PacketType.AppList, 0, 0, encodeAppList(['com.waze']));
      s.receivePacket(PacketType.Audio, 0, 0, new Uint8Array(8));
      s.remoteClose();

      expect(session.config()).toBeNull();
      expect(session.streaming()).toBe(false);
      expect(session.apps()).toEqual([]);
      expect(session.audioAvailable()).toBe(false);
      const sentBefore = s.sent.length;
      vi.advanceTimersByTime(5000);
      expect(s.sent.length).toBe(sentBefore);
    });

    it('reconnecting sends a fresh Hello', () => {
      const first = connect();
      first.remoteClose();
      vi.advanceTimersByTime(500);
      const second = factory.sockets[1];
      second.open();
      expect(parseSent(second.sent[0]).type).toBe(PacketType.Hello);
    });

    it('restart reconnects with the current settings', () => {
      connect();
      settings.setHost('10.0.0.5:27184');
      session.restart();
      expect(factory.sockets.at(-1)!.url).toBe('ws://10.0.0.5:27184/ws');
    });

    it('retryNow skips the backoff wait', () => {
      const s = connect();
      s.remoteClose();
      expect(socket.state()).toBe('waiting');
      session.retryNow();
      expect(factory.sockets.length).toBe(2);
    });
  });

  describe('status', () => {
    it('reports an unsupported browser when neither WebCodecs nor MediaSource exist', () => {
      vi.unstubAllGlobals();
      vi.stubGlobal('VideoDecoder', undefined);
      vi.stubGlobal('MediaSource', undefined);
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [{ provide: SOCKET_FACTORY, useValue: factory.create }, { provide: VideoPipeline, useValue: video }, { provide: AudioPlayer, useValue: audio }, MemorySettings] });
      const fresh = TestBed.inject(MirrorSession);
      expect(fresh.supported).toBe(false);
      expect(fresh.status().tone).toBe('error');
    });

    it('follows the link: connecting, then waiting for consent, then streaming', () => {
      session.start();
      expect(session.status().headline).toBe('Pripájam sa k mobilu…');
      factory.sockets[0].open();
      expect(session.status().headline).toBe('Čakám na súhlas v mobile – ťukni na upozornenie v mobile');
      factory.sockets[0].receivePacket(PacketType.Config, 0, 0, configPayload);
      expect(session.status().tone).toBe('ok');
    });

    it('after the phone goes away it says it is waiting', () => {
      const s = connect();
      s.remoteClose();
      expect(session.status().headline).toBe('Čakám na mobil…');
    });
  });
});

// keep the import used even if signal() is not needed directly
void signal;
