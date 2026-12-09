import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { needsSecureTip, PAGE_CONTEXT, secureUrl } from '../../core/net/secure-context';
import { SettingsService } from '../../core/settings/settings.service';

/**
 * Small dismissible tip: on plain http the browser disables WebCodecs, so video falls back to the slower MSE
 * path. The phone also serves https (self-signed), where it works at full speed after accepting a one-time warning.
 */
@Component({
  selector: 'app-secure-tip',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (visible()) {
      <aside class="tip" role="note">
        <span class="text">
          Pre najlepší výkon otvor
          <a [href]="url()" dir="ltr">{{ url() }}</a>
          a raz prijmi upozornenie
        </span>
        <button class="btn big" (click)="settings.dismissSecureTip()">Zavrieť</button>
      </aside>
    }
  `,
  styles: `
    .tip {
      position: fixed;
      inset-block-start: 8px;
      inset-inline: 8px;
      z-index: 20;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      padding: 8px 8px 8px 16px;
      border-radius: var(--byd-radius);
      background: var(--mat-sys-secondary-container);
      color: var(--mat-sys-on-secondary-container);
      font-size: 16px;
    }
    a { color: inherit; font-weight: 600; }
  `,
})
export class SecureTip {
  protected readonly settings = inject(SettingsService);
  private readonly page = inject(PAGE_CONTEXT);

  protected readonly url = computed(() => secureUrl(this.page.location));
  protected readonly visible = computed(
    () => !this.settings.secureTipDismissed() && needsSecureTip(this.page.isSecureContext, this.page.location),
  );
}
