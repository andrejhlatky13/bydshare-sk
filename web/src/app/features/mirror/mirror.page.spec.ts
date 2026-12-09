import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
import { ResolvedApp } from '../../core/apps/app-catalog';
import { AudioPlayer } from '../../core/audio/audio-player';
import { KeyCode, TouchAction } from '../../core/protocol/payloads';
import { MirrorSession } from '../../core/session/mirror-session';
import { SettingsService } from '../../core/settings/settings.service';
import { EMPTY_STATS } from '../../core/stats/stats-calculator';
import { VideoPipeline } from '../../core/video/video-pipeline';
import { MemorySettings } from '../../testing/memory-settings';
import { SettingsDialog } from '../dialogs/settings.dialog';
import { TextDialog } from '../dialogs/text.dialog';
import { MirrorPage } from './mirror.page';

function fakeSession() {
  return {
    config: signal<{ codecMime: string; width: number; height: number; rotation: number } | null>({
      codecMime: 'video/avc', width: 1000, height: 500, rotation: 0,
    }),
    apps: signal<ResolvedApp[]>([]),
    stats: signal({ ...EMPTY_STATS, fps: 59.6, bitrateKbps: 8200, rttMs: 12, decodeMs: 3.4, droppedFrames: 2 }),
    audioAvailable: signal(false),
    rendererKind: signal<'webcodecs' | 'mse' | ''>('webcodecs'),
    sendTouch: vi.fn(),
    sendKey: vi.fn(),
    sendText: vi.fn(),
    launchApp: vi.fn(),
    requestKeyFrame: vi.fn(),
  };
}

describe('MirrorPage', () => {
  let session: ReturnType<typeof fakeSession>;
  let audio: { enabled: ReturnType<typeof signal<boolean>>; enable: ReturnType<typeof vi.fn> };
  let pipeline: { attach: ReturnType<typeof vi.fn>; detach: ReturnType<typeof vi.fn> };
  let dialog: { open: ReturnType<typeof vi.fn> };
  let settings: SettingsService;
  let el: HTMLElement;
  let fixture: ReturnType<typeof TestBed.createComponent<MirrorPage>>;

  const stage = (): HTMLElement => el.querySelector('.stage')!;
  const button = (text: string): HTMLButtonElement =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes(text)) as HTMLButtonElement;
  const chrome = (): HTMLElement => el.querySelector('nav.chrome')!;
  const pointer = (type: string, x: number, y: number, id = 1): void => {
    stage().dispatchEvent(Object.assign(new MouseEvent(type, { clientX: x, clientY: y, bubbles: true }), { pointerId: id }));
  };

  async function render(): Promise<void> {
    fixture = TestBed.createComponent(MirrorPage);
    fixture.detectChanges();
    await fixture.whenStable();
    el = fixture.nativeElement;
    fixture.detectChanges();
  }

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    // The stage is 1000 x 500 CSS px in these tests.
    vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(1000);
    vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(500);

    session = fakeSession();
    audio = { enabled: signal(false), enable: vi.fn() };
    pipeline = { attach: vi.fn(), detach: vi.fn() };
    dialog = { open: vi.fn() };
    TestBed.configureTestingModule({
      providers: [
        { provide: MirrorSession, useValue: session },
        { provide: AudioPlayer, useValue: audio },
        { provide: VideoPipeline, useValue: pipeline },
        { provide: MatDialog, useValue: dialog },
        MemorySettings,
      ],
    });
    settings = TestBed.inject(SettingsService);
  });

  afterEach(() => {
    fixture?.destroy();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  describe('picture', () => {
    it('attaches the renderer to its canvas and video element', async () => {
      await render();
      expect(pipeline.attach).toHaveBeenCalledOnce();
      const [canvas, video] = pipeline.attach.mock.calls[0];
      expect(canvas).toBeInstanceOf(HTMLCanvasElement);
      expect(video).toBeInstanceOf(HTMLVideoElement);
    });

    it('fit: sizes the canvas to the video aspect inside the stage', async () => {
      settings.setDisplayMode('fit');
      session.config.set({ codecMime: 'video/avc', width: 480, height: 1000, rotation: 0 });
      await render();
      const canvas = el.querySelector('canvas')!;
      expect(canvas.style.height).toBe('500px');
      expect(canvas.style.width).toBe('240px');
      expect(canvas.style.left).toBe('380px');
    });

    it('fill and stretch change the placement', async () => {
      session.config.set({ codecMime: 'video/avc', width: 480, height: 1000, rotation: 0 });
      settings.setDisplayMode('stretch');
      await render();
      const canvas = el.querySelector('canvas')!;
      expect([canvas.style.width, canvas.style.height]).toEqual(['1000px', '500px']);

      settings.setDisplayMode('fill');
      fixture.detectChanges();
      expect(parseFloat(canvas.style.width)).toBeCloseTo(1000);
      expect(parseFloat(canvas.style.height)).toBeCloseTo(2083.33, 1);
    });

    it('shows the canvas for WebCodecs and the video element for MSE', async () => {
      await render();
      expect(el.querySelector('canvas')!.hidden).toBe(false);
      expect(el.querySelector('video')!.hidden).toBe(true);
      session.rendererKind.set('mse');
      fixture.detectChanges();
      expect(el.querySelector('canvas')!.hidden).toBe(true);
      expect(el.querySelector('video')!.hidden).toBe(false);
    });

    it('detaches the renderer when destroyed', async () => {
      await render();
      fixture.destroy();
      expect(pipeline.detach).toHaveBeenCalled();
    });
  });

  describe('controls auto-hide', () => {
    it('are hidden at first, so the picture is uncluttered', async () => {
      await render();
      expect(chrome().classList.contains('visible')).toBe(false);
    });

    it('a touch on the bottom edge reveals them; they hide again after 4 seconds', async () => {
      await render();
      el.querySelector('.edge')!.dispatchEvent(new MouseEvent('pointerdown', { bubbles: true }));
      fixture.detectChanges();
      expect(chrome().classList.contains('visible')).toBe(true);

      vi.advanceTimersByTime(3999);
      fixture.detectChanges();
      expect(chrome().classList.contains('visible')).toBe(true);
      vi.advanceTimersByTime(1);
      fixture.detectChanges();
      expect(chrome().classList.contains('visible')).toBe(false);
    });

    it('using a button keeps them open for another 4 seconds', async () => {
      await render();
      el.querySelector('.edge')!.dispatchEvent(new MouseEvent('pointerdown', { bubbles: true }));
      vi.advanceTimersByTime(3000);
      button('Späť').click();
      vi.advanceTimersByTime(3000);
      fixture.detectChanges();
      expect(chrome().classList.contains('visible')).toBe(true);
    });

    it('every control is a big touch target', async () => {
      session.apps.set([{ label: 'Waze', package: 'com.waze' }]);
      await render();
      for (const b of Array.from(chrome().querySelectorAll('button'))) expect(b.classList.contains('big')).toBe(true);
    });
  });

  describe('buttons', () => {
    it.each([
      ['Späť', KeyCode.Back],
      ['Domov', KeyCode.Home],
      ['Aplikácie', KeyCode.Recents],
      ['Zvuk −', KeyCode.VolumeDown],
      ['Zvuk +', KeyCode.VolumeUp],
    ])('%s sends the matching key', async (label, key) => {
      await render();
      button(label).click();
      expect(session.sendKey).toHaveBeenCalledWith(key);
    });

    it('lists only the apps the phone reported, and launches the clicked one', async () => {
      session.apps.set([{ label: 'Waze', package: 'com.waze' }, { label: 'YouTube', package: 'com.google.android.youtube' }]);
      await render();
      expect(el.querySelectorAll('.dock button').length).toBe(2);
      button('Waze').click();
      expect(session.launchApp).toHaveBeenCalledWith({ label: 'Waze', package: 'com.waze' });
    });

    it('has no dock when no known app is installed', async () => {
      await render();
      expect(el.querySelector('.dock')).toBeNull();
    });

    it('keyboard opens the text dialog and sends the typed text; cancelling sends nothing', async () => {
      dialog.open.mockReturnValueOnce({ afterClosed: () => of('مرحبا') });
      await render();
      button('Písať').click();
      expect(dialog.open).toHaveBeenCalledWith(TextDialog, expect.anything());
      expect(session.sendText).toHaveBeenCalledWith('مرحبا');

      dialog.open.mockReturnValueOnce({ afterClosed: () => of(undefined) });
      button('Písať').click();
      expect(session.sendText).toHaveBeenCalledOnce();
    });

    it('settings opens the settings dialog', async () => {
      dialog.open.mockReturnValue({ afterClosed: () => of(undefined) });
      await render();
      button('Nastavenia').click();
      expect(dialog.open).toHaveBeenCalledWith(SettingsDialog, expect.anything());
    });

    it('fullscreen requests it from the document', async () => {
      const request = vi.fn(async () => undefined);
      Object.defineProperty(document.documentElement, 'requestFullscreen', { value: request, configurable: true });
      await render();
      button('Celá obrazovka').click();
      expect(request).toHaveBeenCalledOnce();
    });
  });

  describe('audio', () => {
    it('shows one clear prompt only when the phone sends audio and playback is blocked', async () => {
      await render();
      expect(button('Zapnúť zvuk')).toBeUndefined();

      session.audioAvailable.set(true);
      fixture.detectChanges();
      expect(button('Zapnúť zvuk')).toBeDefined();

      audio.enabled.set(true);
      fixture.detectChanges();
      expect(button('Zapnúť zvuk')).toBeUndefined();
    });

    it('clicking the prompt enables audio', async () => {
      session.audioAvailable.set(true);
      await render();
      button('Zapnúť zvuk').click();
      expect(audio.enable).toHaveBeenCalled();
    });

    it('does not nag when audio is turned off in settings', async () => {
      settings.setAudio(false);
      session.audioAvailable.set(true);
      await render();
      expect(button('Zapnúť zvuk')).toBeUndefined();
    });

    it('the first touch anywhere also unlocks audio (browser autoplay rules)', async () => {
      session.audioAvailable.set(true);
      await render();
      pointer('pointerdown', 500, 250);
      expect(audio.enable).toHaveBeenCalled();
    });
  });

  describe('stats overlay', () => {
    it('is hidden by default and shows fps, bitrate, rtt, decode time and drops when enabled', async () => {
      await render();
      expect(el.querySelector('.stats')).toBeNull();

      settings.setShowStats(true);
      fixture.detectChanges();
      const text = el.querySelector('.stats')!.textContent!;
      expect(text).toContain('1000×500');
      expect(text).toContain('60 fps');
      expect(text).toContain('8.2 Mbps');
      expect(text).toContain('RTT 12 ms');
      expect(text).toContain('decode 3.4 ms');
      expect(text).toContain('drops 2');
      expect(text).toContain('webcodecs');
    });

    it('omits RTT until a pong has been measured', async () => {
      session.stats.set({ ...EMPTY_STATS });
      settings.setShowStats(true);
      await render();
      expect(el.querySelector('.stats')!.textContent).not.toContain('RTT');
    });
  });

  describe('touch', () => {
    it('forwards down / move / up with coordinates normalised to the picture', async () => {
      await render();
      pointer('pointerdown', 250, 125);
      pointer('pointermove', 500, 250);
      pointer('pointerup', 750, 375);
      expect(session.sendTouch.mock.calls).toEqual([
        [TouchAction.Down, 0, 0.25, 0.25],
        [TouchAction.Move, 0, 0.5, 0.5],
        [TouchAction.Up, 0, 0.75, 0.75],
      ]);
    });

    it('ignores touches on the black bars (fit mode with a narrower video)', async () => {
      settings.setDisplayMode('fit');
      session.config.set({ codecMime: 'video/avc', width: 480, height: 1000, rotation: 0 });
      await render();
      pointer('pointerdown', 100, 250); // left of the 380..620 picture
      expect(session.sendTouch).not.toHaveBeenCalled();
      pointer('pointerdown', 500, 250);
      expect(session.sendTouch).toHaveBeenCalledOnce();
      expect(session.sendTouch.mock.calls[0][2]).toBeCloseTo(0.5);
    });

    it('maps through the cropped region in fill mode', async () => {
      session.config.set({ codecMime: 'video/avc', width: 480, height: 1000, rotation: 0 });
      settings.setDisplayMode('fill');
      await render();
      pointer('pointerdown', 500, 0); // the screen top edge is 38% down the (cropped) video
      expect(session.sendTouch.mock.calls[0][3]).toBeCloseTo(0.38, 2);
    });

    it('tracks two fingers with separate pointer ids', async () => {
      await render();
      pointer('pointerdown', 100, 100, 7);
      pointer('pointerdown', 900, 400, 8);
      expect(session.sendTouch.mock.calls.map((c) => [c[0], c[1]])).toEqual([
        [TouchAction.Down, 0],
        [TouchAction.Down, 1],
      ]);
    });

    it('a cancelled gesture is forwarded as Cancel', async () => {
      await render();
      pointer('pointerdown', 100, 100);
      stage().dispatchEvent(new MouseEvent('pointercancel', { bubbles: true }));
      expect(session.sendTouch.mock.calls.at(-1)![0]).toBe(TouchAction.Cancel);
    });

    it('does nothing without a Config (not streaming yet)', async () => {
      session.config.set(null);
      await render();
      pointer('pointerdown', 100, 100);
      expect(session.sendTouch).not.toHaveBeenCalled();
    });

    it('the context menu is suppressed so a long press is a touch, not a menu', async () => {
      await render();
      const event = new MouseEvent('contextmenu', { bubbles: true, cancelable: true });
      stage().dispatchEvent(event);
      expect(event.defaultPrevented).toBe(true);
    });
  });
});
