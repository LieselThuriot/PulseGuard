import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { PulseCheckType } from '../../../../models/admin.model';
import { resolvePulseCheckSample } from '../pulse-check-samples';

const COPY_RESET_MS = 1500;

@Component({
  selector: 'app-pulse-check-sample',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './pulse-check-sample.component.html',
  styleUrl: './pulse-check-sample.component.css',
})
export class PulseCheckSampleComponent {
  readonly checkType = input.required<PulseCheckType>();
  readonly comparisonValue = input<string | undefined | null>(undefined);

  readonly collapsed = signal(false);
  readonly mode = signal<'healthy' | 'failing'>('healthy');
  readonly copied = signal(false);

  readonly resolved = computed(() => resolvePulseCheckSample(this.checkType(), this.comparisonValue()));
  readonly activePayload = computed(() => (this.mode() === 'healthy' ? this.resolved().healthy : this.resolved().failing));

  private readonly destroyRef = inject(DestroyRef);
  private copyTimeoutId: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    this.destroyRef.onDestroy(() => this.clearCopyTimeout());
  }

  toggleCollapsed(): void {
    this.collapsed.update((value) => !value);
  }

  setMode(mode: 'healthy' | 'failing'): void {
    this.mode.set(mode);
  }

  async copyBody(): Promise<void> {
    const clipboard = typeof navigator !== 'undefined' ? navigator.clipboard : undefined;
    if (!clipboard?.writeText) {
      return;
    }

    try {
      await clipboard.writeText(this.activePayload().body);
      this.copied.set(true);
      this.clearCopyTimeout();
      this.copyTimeoutId = setTimeout(() => {
        this.copied.set(false);
        this.copyTimeoutId = null;
      }, COPY_RESET_MS);
    } catch {
      this.copied.set(false);
    }
  }

  private clearCopyTimeout(): void {
    if (this.copyTimeoutId !== null) {
      clearTimeout(this.copyTimeoutId);
      this.copyTimeoutId = null;
    }
  }
}
