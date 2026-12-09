import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MirrorSession } from '../../core/session/mirror-session';
import { describeStatus, StatusInput } from '../../core/session/status';
import { SettingsDialog } from '../dialogs/settings.dialog';
import { ConnectPage } from './connect.page';

describe('ConnectPage', () => {
  const input = signal<StatusInput>({ link: 'connecting', failures: 0, configured: false, supported: true });
  const session = { status: () => describeStatus(input()), retryNow: vi.fn(), takeOver: vi.fn() };
  const dialog = { open: vi.fn() };

  const render = async (state: Partial<StatusInput>) => {
    input.set({ link: 'connecting', failures: 0, configured: false, supported: true, ...state });
    const fixture = TestBed.createComponent(ConnectPage);
    fixture.detectChanges();
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  };

  beforeEach(() => {
    session.retryNow.mockClear();
    dialog.open.mockClear();
    TestBed.configureTestingModule({
      providers: [
        { provide: MirrorSession, useValue: session },
        { provide: MatDialog, useValue: dialog },
      ],
    });
  });

  describe('connecting', () => {
    it('shows one friendly line, a spinner, and no action', async () => {
      const el = await render({ link: 'connecting' });
      expect(el.querySelector('.headline')?.textContent).toContain('Pripájam sa k mobilu');
      expect(el.querySelector('.dots')).not.toBeNull();
      expect(el.querySelector('.retry')).toBeNull();
      expect(el.querySelector('.detail')).toBeNull();
    });
  });

  describe('connected, waiting for the phone to start casting', () => {
    it('tells the user the one thing to do', async () => {
      const el = await render({ link: 'open' });
      expect(el.querySelector('.headline')?.textContent).toContain('Čakám na súhlas v mobile – ťukni na upozornenie v mobile');
      expect(el.querySelector('.detail')?.textContent).toContain('snímanie obrazovky');
      expect(el.querySelector('.dots')).not.toBeNull();
      expect(el.querySelector('.retry')).toBeNull();
    });
  });

  describe('busy phone / other window', () => {
    it('busy: shows the message and an "Zobraziť tu" button that takes over', async () => {
      const el = await render({ link: 'waiting', busy: true });
      expect(el.querySelector('.headline')?.textContent).toContain('Mobil sa zobrazuje na inej obrazovke');
      const button = el.querySelector<HTMLButtonElement>('.takeover')!;
      expect(button.textContent).toContain('Zobraziť tu');
      button.click();
      expect(session.takeOver).toHaveBeenCalledOnce();
    });

    it('other window: shows the message and the same button', async () => {
      const el = await render({ link: 'idle', otherTab: true });
      expect(el.querySelector('.headline')?.textContent).toContain('Otvorené v inom okne');
      expect(el.querySelector('.takeover')).not.toBeNull();
    });

    it('no takeover button in the normal waiting state', async () => {
      const el = await render({ link: 'waiting', failures: 1 });
      expect(el.querySelector('.takeover')).toBeNull();
    });
  });

  describe('waiting / error', () => {
    it('first waits quietly, without a retry button', async () => {
      const el = await render({ link: 'waiting', failures: 1 });
      expect(el.querySelector('.headline')?.textContent).toContain('Čakám na mobil');
      expect(el.querySelector('.retry')).toBeNull();
    });

    it('after repeated failures offers retry and a hint; retry works', async () => {
      const el = await render({ link: 'waiting', failures: 4 });
      expect(el.querySelector('.detail')?.textContent).toContain('BydShare');
      expect(el.querySelector('main')?.getAttribute('data-tone')).toBe('warn');
      const retry = el.querySelector('.retry') as HTMLButtonElement;
      expect(retry.textContent).toContain('Skúsiť znova');
      retry.click();
      expect(session.retryNow).toHaveBeenCalledOnce();
    });

    it('an unsupported browser shows an error with no spinner and no retry', async () => {
      const el = await render({ supported: false });
      expect(el.querySelector('.headline')?.textContent).toContain('nepodporuje');
      expect(el.querySelector('main')?.getAttribute('data-tone')).toBe('error');
      expect(el.querySelector('.dots')).toBeNull();
      expect(el.querySelector('.retry')).toBeNull();
      expect(el.querySelector('.steps')).toBeNull();
    });
  });

  describe('accessibility and settings', () => {
    it('announces status changes politely', async () => {
      const el = await render({});
      const main = el.querySelector('main')!;
      expect(main.getAttribute('role')).toBe('status');
      expect(main.getAttribute('aria-live')).toBe('polite');
    });

    it('has exactly one settings entry which opens the settings dialog', async () => {
      const el = await render({});
      const buttons = Array.from(el.querySelectorAll('button')).filter((b) => b.textContent?.includes('Nastavenia'));
      expect(buttons.length).toBe(1);
      buttons[0].click();
      expect(dialog.open).toHaveBeenCalledWith(SettingsDialog, expect.anything());
    });

    it('buttons are big touch targets', async () => {
      const el = await render({ link: 'waiting', failures: 3 });
      for (const b of Array.from(el.querySelectorAll('button'))) expect(b.classList.contains('big')).toBe(true);
    });
  });
});

describe('ConnectPage visual language', () => {
  it('shows the three-step hint with icons while connecting', () => {
    TestBed.configureTestingModule({
      providers: [
        { provide: MirrorSession, useValue: { status: () => describeStatus({ link: 'connecting', failures: 0, configured: false, supported: true }), retryNow: () => undefined } },
        { provide: MatDialog, useValue: { open: () => undefined } },
      ],
    });
    const fixture = TestBed.createComponent(ConnectPage);
    fixture.detectChanges();
    const steps = fixture.nativeElement.querySelectorAll('.steps li');
    expect(steps.length).toBe(3);
    for (const li of Array.from(steps) as HTMLElement[]) expect(li.querySelector('app-icon svg')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('.credit')?.textContent).toContain('Ahmad Jarad');
  });
});
