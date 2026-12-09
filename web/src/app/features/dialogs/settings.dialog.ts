import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { DisplayMode } from '../../core/display/display-mode';
import { RESOLUTION_LABELS, RESOLUTION_MODES, ResolutionMode } from '../../core/session/resolution';
import { MirrorSession } from '../../core/session/mirror-session';
import { SettingsService } from '../../core/settings/settings.service';

/** The single place for everything that is not "just watch": kept short, advanced options are folded away. */
@Component({
  selector: 'app-settings-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatDialogModule, MatButtonModule, MatButtonToggleModule, MatSlideToggleModule, MatFormFieldModule, MatInputModule],
  template: `
    <h2 mat-dialog-title>Nastavenia</h2>
    <mat-dialog-content>
      <section>
        <div class="label">Rozlíšenie</div>
        <mat-button-toggle-group
          aria-label="Rozlíšenie"
          hideSingleSelectionIndicator
          [value]="settings.resolution()"
          (change)="setResolution($event.value)"
        >
          @for (mode of resolutions; track mode.value) {
            <mat-button-toggle class="big-toggle" [value]="mode.value">{{ mode.label }}</mat-button-toggle>
          }
        </mat-button-toggle-group>
        <div class="hint">Pôvodné = najvyššia kvalita (potrebuje rýchlejšiu sieť a obrazovku). Zmena sa prejaví hneď.</div>
      </section>

      <section>
        <div class="label">Režim zobrazenia</div>
        <mat-button-toggle-group
          aria-label="Režim zobrazenia"
          hideSingleSelectionIndicator
          [value]="settings.displayMode()"
          (change)="settings.setDisplayMode($event.value)"
        >
          @for (mode of modes; track mode.value) {
            <mat-button-toggle class="big-toggle" [value]="mode.value">{{ mode.label }}</mat-button-toggle>
          }
        </mat-button-toggle-group>
      </section>

      <section>
        <mat-slide-toggle [checked]="settings.audio()" (change)="settings.setAudio($event.checked)">Zvuk z mobilu</mat-slide-toggle>
      </section>

      <section>
        <mat-slide-toggle [checked]="settings.showStats()" (change)="settings.setShowStats($event.checked)">Štatistika pripojenia</mat-slide-toggle>
      </section>

      <details class="advanced">
        <summary>Rozšírené možnosti</summary>
        <mat-form-field class="full">
          <mat-label>Adresa mobilu (nepovinné)</mat-label>
          <input #host matInput dir="ltr" inputmode="url" placeholder="192.168.43.1:27184" [value]="settings.host()" />
          <mat-hint>Nechaj prázdne: pripojí sa k zariadeniu, z ktorého si otvoril túto stránku</mat-hint>
        </mat-form-field>
        <button mat-stroked-button class="big" (click)="applyHost(host.value)">Uložiť a znova pripojiť</button>
      </details>
    </mat-dialog-content>
    <mat-dialog-actions>
      <button mat-flat-button class="big" mat-dialog-close>Hotovo</button>
    </mat-dialog-actions>
  `,
  styles: `
    section { margin-block: 20px; }
    .label { margin-bottom: 8px; color: var(--mat-sys-on-surface-variant); }
    .hint { margin-top: 6px; font-size: 12px; color: var(--mat-sys-on-surface-variant); }
    .full { width: 100%; }
    .advanced summary { cursor: pointer; padding-block: 12px; min-height: 48px; }
    .big-toggle { min-width: 96px; }
  `,
})
export class SettingsDialog {
  protected readonly settings = inject(SettingsService);
  private readonly session = inject(MirrorSession);

  protected readonly modes: { value: DisplayMode; label: string }[] = [
    { value: 'auto', label: 'Automaticky' },
    { value: 'fit', label: 'Prispôsobiť' },
    { value: 'fill', label: 'Vyplniť' },
    { value: 'stretch', label: 'Roztiahnuť' },
  ];

  protected readonly resolutions = RESOLUTION_MODES.map((value) => ({ value, label: RESOLUTION_LABELS[value] }));

  /** Reconnects so the phone re-plans the picture size; the capture approval on the phone stays valid. */
  protected setResolution(mode: ResolutionMode): void {
    if (mode === this.settings.resolution()) return;
    this.settings.setResolution(mode);
    this.session.restart();
  }

  protected applyHost(value: string): void {
    this.settings.setHost(value);
    this.session.restart();
  }
}
