import { TestBed } from '@angular/core/testing';
import { PAGE_CONTEXT } from '../../core/net/secure-context';
import { SettingsService } from '../../core/settings/settings.service';
import { MemorySettings } from '../../testing/memory-settings';
import { SecureTip } from './secure-tip';

function render(opts: { secure: boolean; protocol?: string; hostname?: string }) {
  const page = {
    location: { protocol: opts.protocol ?? 'http:', hostname: opts.hostname ?? '192.168.43.1' },
    isSecureContext: opts.secure,
  };
  TestBed.configureTestingModule({ providers: [{ provide: PAGE_CONTEXT, useValue: page }, MemorySettings] });
  const fixture = TestBed.createComponent(SecureTip);
  fixture.detectChanges();
  return { fixture, el: fixture.nativeElement as HTMLElement, settings: TestBed.inject(SettingsService) };
}

describe('SecureTip', () => {
  it('suggests the https address on an insecure http page', () => {
    const { el } = render({ secure: false });
    expect(el.querySelector('.tip')).not.toBeNull();
    const link = el.querySelector('a')!;
    expect(link.getAttribute('href')).toBe('https://192.168.43.1:27185');
    expect(el.textContent).toContain('Pre najlepší výkon');
    expect(el.textContent).toContain('a raz prijmi upozornenie');
  });

  it('stays out of the way on secure pages', () => {
    expect(render({ secure: true }).el.querySelector('.tip')).toBeNull();
  });

  it('is not shown on https even if the context is reported insecure', () => {
    expect(render({ secure: false, protocol: 'https:' }).el.querySelector('.tip')).toBeNull();
  });

  it('can be dismissed with a big button, and stays dismissed', () => {
    const { fixture, el, settings } = render({ secure: false });
    const button = el.querySelector('button')!;
    expect(button.classList.contains('big')).toBe(true);
    button.click();
    fixture.detectChanges();
    expect(el.querySelector('.tip')).toBeNull();
    expect(settings.secureTipDismissed()).toBe(true);
  });

  it('a previous dismissal is remembered', () => {
    const page = { location: { protocol: 'http:', hostname: 'x' }, isSecureContext: false };
    TestBed.configureTestingModule({ providers: [{ provide: PAGE_CONTEXT, useValue: page }, MemorySettings] });
    TestBed.inject(SettingsService).dismissSecureTip();
    const fixture = TestBed.createComponent(SecureTip);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.tip')).toBeNull();
  });
});
