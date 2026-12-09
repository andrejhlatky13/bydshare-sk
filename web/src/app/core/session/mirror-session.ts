import { DOCUMENT } from '@angular/common';
import { Injectable, computed, inject, signal } from '@angular/core';
import { ResolvedApp, resolveApps } from '../apps/app-catalog';
import { AudioPlayer } from '../audio/audio-player';
import { PacketSocket } from '../net/packet-socket';
import { StalenessTracker } from '../net/staleness';
import { Packet, PacketType, PROTOCOL_VERSION } from '../protocol/packet';
import {
  Codecs, ConfigPayload, decodeAppList, decodeConfig, encodeHello, encodeKey, encodeLaunchApp, encodeText,
  encodeTouch, KeyCode, TouchAction,
} from '../protocol/payloads';
import { SettingsService } from '../settings/settings.service';
import { EMPTY_STATS, SessionStats, StatsCalculator } from '../stats/stats-calculator';
import { RendererKind, VideoPipeline, videoSupported } from '../video/video-pipeline';
import { targetBox } from './resolution';
import { describeStatus } from './status';
import { LockState, TAB_CHANNEL_FACTORY, TabLock } from './tab-lock';

const PING_EVERY_TICKS = 2;
const TICK_MS = 1000;
/** The phone answers our pings; this much silence means the link is dead (phone or hotspot switched off). */
export const SILENCE_LIMIT_MS = 6000;
/** While the phone is busy with another screen, knock only this often. */
export const BUSY_RETRY_MS = 5000;
/** A tab hidden this long pauses (disconnects and frees the phone); becoming visible reconnects cleanly. */
export const HIDDEN_PAUSE_MS = 10_000;

/**
 * One streaming session with the phone: connects (by default to the host that served this page), says Hello,
 * routes every packet to video / audio / UI state, and sends input. Reconnection lives in {@link PacketSocket}.
 */
@Injectable({ providedIn: 'root' })
export class MirrorSession {
  private readonly socket = inject(PacketSocket);
  private readonly video = inject(VideoPipeline);
  private readonly audio = inject(AudioPlayer);
  private readonly settings = inject(SettingsService);
  private readonly document = inject(DOCUMENT);
  private readonly tabChannel = inject(TAB_CHANNEL_FACTORY);

  private readonly stats$ = new StatsCalculator();
  private timer: ReturnType<typeof setInterval> | undefined;
  private ticks = 0;
  private bytes = 0;
  private rttMs = -1;
  private readonly silence = new StalenessTracker(SILENCE_LIMIT_MS);
  private lock: TabLock | null = null;
  private running = false;
  private paused = false;
  private takeoverNext = false;
  private attemptBusy = false;
  private hiddenAt: number | null = null;
  private pauseTimer: ReturnType<typeof setTimeout> | undefined;

  /** Set once the phone sent its Config: it is streaming. */
  readonly config = signal<ConfigPayload | null>(null);
  readonly apps = signal<ResolvedApp[]>([]);
  readonly stats = signal<SessionStats>(EMPTY_STATS);
  readonly audioAvailable = signal(false);
  readonly rendererKind = signal<RendererKind | ''>('');
  readonly supported = videoSupported();
  /** The phone answered Busy: it is mirroring to another screen. */
  readonly busy = signal(false);
  /** Another tab of this browser owns the connection (this one stays quiet). */
  readonly otherTab = signal(false);

  readonly streaming = computed(() => this.config() !== null && this.socket.state() === 'open');
  readonly status = computed(() =>
    describeStatus({
      link: this.socket.state(),
      failures: this.socket.failures(),
      configured: this.config() !== null,
      supported: this.supported,
      busy: this.busy(),
      otherTab: this.otherTab(),
    }),
  );

  /** Joins the per-browser tab election; connects once this tab owns the connection (immediately when alone). */
  start(): void {
    this.socket.onOpen = () => this.handleOpen();
    this.socket.onClose = () => this.handleClose();
    this.socket.onPacket = (packet) => this.handlePacket(packet);
    this.running = true;
    this.paused = false;
    this.document.addEventListener('visibilitychange', this.onVisibility);
    this.document.defaultView?.addEventListener('pagehide', this.onPageHide);
    this.lock?.release();
    this.lock = new TabLock(this.tabChannel, (state) => this.onLock(state), { canClaim: () => this.visible() });
    this.lock.acquire();
  }

  /** Reconnect with the current settings (e.g. after the manual address changed). */
  restart(): void {
    this.handleClose();
    this.resetBusy();
    if (this.lock?.state() === 'owner') this.socket.connect(this.url());
  }

  stop(): void {
    this.running = false;
    clearTimeout(this.pauseTimer);
    this.document.removeEventListener('visibilitychange', this.onVisibility);
    this.document.defaultView?.removeEventListener('pagehide', this.onPageHide);
    this.lock?.release();
    this.lock = null;
    this.socket.disconnect();
    this.handleClose();
    this.resetBusy();
    this.otherTab.set(false);
  }

  /**
   * "Zobraziť tu": show the phone in this window. If another tab of this browser owns the connection it yields; if the
   * phone is busy with another receiver the next Hello carries the takeover flag so the phone switches to us.
   */
  takeOver(): void {
    if (!this.running) return;
    this.takeoverNext = true; // spent by the next Hello (also covers a phone that is busy with another browser)
    if (this.otherTab()) {
      this.lock?.takeOver();
      return;
    }
    this.resetBusy();
    this.socket.wake();
  }

  retryNow(): void {
    this.socket.wake();
  }

  // ---- tab ownership and visibility ----

  private visible(): boolean {
    return this.document.visibilityState !== 'hidden';
  }

  private onLock(state: LockState): void {
    if (!this.running) return;
    if (state === 'owner') {
      this.otherTab.set(false);
      if (!this.paused) this.socket.connect(this.url());
    } else if (state === 'other') {
      this.otherTab.set(true);
      this.socket.disconnect();
      this.handleClose();
      this.resetBusy();
    }
  }

  private readonly onVisibility = (): void => {
    if (!this.running) return;
    if (!this.visible()) {
      this.hiddenAt = performance.now();
      clearTimeout(this.pauseTimer);
      this.pauseTimer = setTimeout(() => this.pause(), HIDDEN_PAUSE_MS);
      return;
    }
    clearTimeout(this.pauseTimer);
    const away = this.hiddenAt === null ? 0 : performance.now() - this.hiddenAt;
    this.hiddenAt = null;
    if (this.paused || away >= HIDDEN_PAUSE_MS) {
      // Timers were throttled while hidden: do not trust the old link, reconnect from scratch.
      this.pause();
      this.resume();
    } else if (this.silence.isStale(performance.now())) {
      this.silence.stop();
      this.socket.drop();
    }
  };

  private readonly onPageHide = (): void => {
    this.lock?.release(); // let another tab take over at once instead of waiting for the heartbeat to lapse
  };

  /** Hidden for a while: free the phone and the lock. */
  private pause(): void {
    if (this.paused) return;
    this.paused = true;
    this.lock?.release();
    this.socket.disconnect();
    this.handleClose();
    this.resetBusy();
  }

  private resume(): void {
    this.paused = false;
    this.lock?.acquire();
  }

  private resetBusy(): void {
    this.busy.set(false);
    this.attemptBusy = false;
  }

  // ---- input ----

  sendTouch(action: TouchAction, pointerId: number, x: number, y: number): void {
    this.socket.send(PacketType.Touch, 0, 0, encodeTouch({ action, pointerId, x, y }));
  }

  sendKey(key: KeyCode): void {
    this.socket.send(PacketType.Key, 0, 0, encodeKey(key));
  }

  sendText(text: string): void {
    if (text.length > 0) this.socket.send(PacketType.Text, 0, 0, encodeText(text));
  }

  launchApp(app: ResolvedApp): void {
    this.socket.send(PacketType.LaunchApp, 0, 0, encodeLaunchApp(app.package));
  }

  requestKeyFrame(): void {
    this.socket.send(PacketType.RequestKeyframe);
  }

  // ---- socket events ----

  url(): string {
    const location = this.document.location;
    const scheme = location.protocol === 'https:' ? 'wss' : 'ws';
    const host = this.settings.host() || location.host;
    return `${scheme}://${host}/ws`;
  }

  private handleOpen(): void {
    const view = this.document.defaultView;
    const dpr = view?.devicePixelRatio ?? 1;
    const box = targetBox(this.settings.resolution(), (view?.innerWidth ?? 1280) * dpr, (view?.innerHeight ?? 720) * dpr);
    this.socket.send(
      PacketType.Hello,
      0,
      0,
      encodeHello({
        protocolVersion: PROTOCOL_VERSION,
        // Not only our screen: the box the phone fits its picture into, per the resolution setting.
        screenWidth: box.width,
        screenHeight: box.height,
        densityDpi: Math.round(96 * dpr),
        codecs: [Codecs.Avc], // browsers decode H.264 everywhere; HEVC support is patchy
        wantsAudio: this.settings.audio(),
        takeover: this.takeoverNext,
      }),
    );
    this.takeoverNext = false; // a takeover request is spent once the Hello carrying it went out
    this.attemptBusy = false;
    this.bytes = 0;
    this.ticks = 0;
    this.rttMs = -1;
    this.silence.touch(performance.now());
    clearInterval(this.timer);
    this.timer = setInterval(() => this.tick(), TICK_MS);
  }

  private handleClose(): void {
    // A refused attempt keeps the busy screen up between slow retries; any other end of an attempt clears it.
    if (!this.attemptBusy) this.busy.set(false);
    this.attemptBusy = false;
    this.silence.stop();
    clearInterval(this.timer);
    this.timer = undefined;
    this.config.set(null);
    this.apps.set([]);
    this.audioAvailable.set(false);
    this.stats.set(EMPTY_STATS);
    this.audio.flush();
  }

  /** Hot path: runs for every packet (~60 video + ~100 audio per second). */
  private handlePacket(packet: Packet): void {
    this.silence.touch(performance.now()); // any packet proves the phone is alive
    switch (packet.type) {
      case PacketType.Video:
        this.bytes += packet.payload.length;
        this.video.feed(packet);
        break;
      case PacketType.Audio:
        if (!this.settings.audio()) break;
        if (!this.audioAvailable()) this.audioAvailable.set(true);
        this.audio.push(packet.payload);
        break;
      case PacketType.Config: {
        const config = decodeConfig(packet.payload);
        this.audio.flush();
        this.video.configure(config.width, config.height);
        this.config.set(config);
        break;
      }
      case PacketType.Pong:
        this.rttMs = Math.max(0, Math.round((this.nowUs() - packet.ptsUs) / 1000));
        break;
      case PacketType.Busy:
        this.attemptBusy = true;
        this.busy.set(true);
        this.socket.retryAfter(BUSY_RETRY_MS);
        break;
      case PacketType.AppList:
        this.apps.set(resolveApps(decodeAppList(packet.payload)));
        break;
      default:
        break; // Bye and anything unknown: the socket closing is what matters
    }
  }

  private tick(): void {
    if (this.silence.isStale(performance.now())) {
      this.silence.stop();
      this.socket.drop(); // reconnect instead of waiting minutes for the OS to notice
      return;
    }
    if (this.busy() && !this.attemptBusy) this.busy.set(false); // admitted after all: the phone waits for consent, it is not busy
    if (this.ticks++ % PING_EVERY_TICKS === 0) this.socket.send(PacketType.Ping, 0, this.nowUs());
    const render = this.video.stats;
    this.stats.set(
      this.stats$.update(performance.now(), render.framesRendered, this.bytes, render.framesDropped, this.rttMs, render.decodeMs),
    );
    const kind = this.video.kind;
    if (kind && this.rendererKind() !== kind) this.rendererKind.set(kind);
  }

  private nowUs(): number {
    return Math.round(performance.now() * 1000);
  }
}
