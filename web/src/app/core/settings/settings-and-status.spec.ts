import { TestBed } from '@angular/core/testing';
import { describeStatus, HINT_AFTER_FAILURES, RETRY_AFTER_FAILURES, StatusInput } from '../session/status';
import { KeyValueStorage, MemoryStorage, SETTINGS_STORAGE, SettingsService } from './settings.service';

function create(storage: KeyValueStorage = new MemoryStorage()): { service: SettingsService; storage: KeyValueStorage } {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({ providers: [{ provide: SETTINGS_STORAGE, useValue: storage }] });
  return { service: TestBed.inject(SettingsService), storage };
}

describe('SettingsService', () => {
  it('defaults are the zero-config experience', () => {
    const { service } = create();
    expect(service.displayMode()).toBe('auto');
    expect(service.audio()).toBe(true);
    expect(service.host()).toBe('');
    expect(service.showStats()).toBe(false);
  });

  it('persists every setting and reloads it', () => {
    const storage = new MemoryStorage();
    const first = create(storage).service;
    first.setDisplayMode('stretch');
    first.setAudio(false);
    first.setHost('  192.168.43.1:27184 ');
    first.setShowStats(true);

    const second = create(storage).service;
    expect(second.displayMode()).toBe('stretch');
    expect(second.audio()).toBe(false);
    expect(second.host()).toBe('192.168.43.1:27184');
    expect(second.showStats()).toBe(true);
  });

  it('ignores an invalid stored display mode', () => {
    const storage = new MemoryStorage();
    storage.setItem('byd.displayMode', 'zoom');
    expect(create(storage).service.displayMode()).toBe('auto');
  });

  it('keeps working when storage throws (private mode)', () => {
    const broken: KeyValueStorage = {
      getItem: () => { throw new Error('denied'); },
      setItem: () => { throw new Error('denied'); },
    };
    const { service } = create(broken);
    expect(service.audio()).toBe(true);
    service.setDisplayMode('stretch');
    expect(service.displayMode()).toBe('stretch');
  });

  it('MemoryStorage returns null for unknown keys', () => {
    expect(new MemoryStorage().getItem('x')).toBeNull();
  });
});

describe('describeStatus', () => {
  const base: StatusInput = { link: 'connecting', failures: 0, configured: false, supported: true };

  it('connecting: friendly, busy, no hint at first', () => {
    const s = describeStatus(base);
    expect(s.headline).toBe('Pripájam sa k mobilu…');
    expect(s.busy).toBe(true);
    expect(s.detail).toBe('');
    expect(s.canRetry).toBe(false);
    expect(s.tone).toBe('info');
  });

  it('connecting: hints after repeated failures', () => {
    const s = describeStatus({ ...base, failures: HINT_AFTER_FAILURES });
    expect(s.detail).toContain('hotspot');
    expect(s.tone).toBe('warn');
  });

  it('open without config: tells the user to tap the phone notification', () => {
    const s = describeStatus({ ...base, link: 'open' });
    expect(s.headline).toBe('Čakám na súhlas v mobile – ťukni na upozornenie v mobile');
    expect(s.detail).toContain('snímanie obrazovky');
    expect(s.busy).toBe(true);
  });

  it('waiting: offers retry only after a couple of failures; hints after more', () => {
    expect(describeStatus({ ...base, link: 'waiting', failures: 1 }).canRetry).toBe(false);
    expect(describeStatus({ ...base, link: 'waiting', failures: RETRY_AFTER_FAILURES }).canRetry).toBe(true);
    const hinted = describeStatus({ ...base, link: 'waiting', failures: HINT_AFTER_FAILURES });
    expect(hinted.tone).toBe('warn');
    expect(hinted.detail).toContain('BydShare');
    expect(describeStatus({ ...base, link: 'waiting', failures: 0 }).headline).toBe('Čakám na mobil…');
  });

  it('busy: says the phone shows elsewhere and offers takeover, not retry', () => {
    const s = describeStatus({ ...base, link: 'waiting', failures: 5, busy: true });
    expect(s.headline).toBe('Mobil sa zobrazuje na inej obrazovke');
    expect(s.canTakeOver).toBe(true);
    expect(s.canRetry).toBe(false);
  });

  it('other tab: says it is open in another window and offers takeover', () => {
    const s = describeStatus({ ...base, link: 'idle', otherTab: true });
    expect(s.headline).toBe('Otvorené v inom okne');
    expect(s.canTakeOver).toBe(true);
  });

  it('streaming wins over busy / other-tab leftovers', () => {
    expect(describeStatus({ ...base, link: 'open', configured: true, busy: true, otherTab: true }).headline).toBe('');
  });

  it('configured: nothing to say', () => {
    const s = describeStatus({ ...base, link: 'open', configured: true });
    expect(s.headline).toBe('');
    expect(s.tone).toBe('ok');
    expect(s.busy).toBe(false);
  });

  it('unsupported browser is a terminal error with no retry', () => {
    const s = describeStatus({ ...base, supported: false, configured: true });
    expect(s.tone).toBe('error');
    expect(s.canRetry).toBe(false);
    expect(s.busy).toBe(false);
  });

  it('idle: preparing', () => {
    expect(describeStatus({ ...base, link: 'idle' }).headline).toBe('Pripravuje sa…');
  });
});
