import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { PulseCheckType } from '../../../../models/admin.model';
import { PULSE_CHECK_SAMPLES } from '../pulse-check-samples';
import { PulseCheckSampleComponent } from './pulse-check-sample.component';

describe('PulseCheckSampleComponent', () => {
  let fixture: ComponentFixture<PulseCheckSampleComponent>;
  let component: PulseCheckSampleComponent;

  const query = <T extends HTMLElement = HTMLElement>(selector: string): T | null =>
    fixture.nativeElement.querySelector(selector);

  const queryAll = <T extends HTMLElement = HTMLElement>(selector: string): T[] =>
    Array.from(fixture.nativeElement.querySelectorAll(selector));

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PulseCheckSampleComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(PulseCheckSampleComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('checkType', PulseCheckType.HealthApi);
    fixture.detectChanges();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('should create and render HealthApi sample expanded by default', () => {
    expect(component).toBeTruthy();
    expect(component.collapsed()).toBe(false);
    expect(component.mode()).toBe('healthy');

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('HealthApi');
    expect(text).toContain('Sample Response');
    expect(text).toContain(PULSE_CHECK_SAMPLES[PulseCheckType.HealthApi].summary);
    expect(text).toContain('HTTP 200 OK');
    expect(text).toContain('application/json');
    expect(text).toContain('Valid states:');
    expect(text).toContain('Degraded');
    expect(query('pre code')?.textContent).toBe(PULSE_CHECK_SAMPLES[PulseCheckType.HealthApi].healthy.body);
  });

  it('should render different check types and omit valid states when not applicable', () => {
    fixture.componentRef.setInput('checkType', PulseCheckType.StatusCode);
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('StatusCode');
    expect(text).toContain(PULSE_CHECK_SAMPLES[PulseCheckType.StatusCode].passRule);
    expect(text).not.toContain('Valid states:');
    expect(query('pre code')?.textContent).toBe('OK');

    fixture.componentRef.setInput('checkType', PulseCheckType.StatusApi);
    fixture.detectChanges();

    const statusApiText = fixture.nativeElement.textContent as string;
    expect(statusApiText).toContain('StatusApi');
    expect(statusApiText).toContain('Valid states:');
    expect(query('pre code')?.textContent).toBe(PULSE_CHECK_SAMPLES[PulseCheckType.StatusApi].healthy.body);
  });

  it('should toggle between Healthy and Failing sample payloads', () => {
    const modeButtons = queryAll<HTMLButtonElement>('[aria-label="Sample response mode"] button');
    expect(modeButtons).toHaveLength(2);

    const [healthyBtn, failingBtn] = modeButtons;
    expect(healthyBtn.classList.contains('btn-success')).toBe(true);
    expect(failingBtn.classList.contains('btn-outline-danger')).toBe(true);

    failingBtn.click();
    fixture.detectChanges();

    expect(component.mode()).toBe('failing');
    expect(failingBtn.classList.contains('btn-danger')).toBe(true);
    expect(healthyBtn.classList.contains('btn-outline-success')).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('HTTP 503 Service Unavailable');
    expect(query('pre code')?.textContent).toBe(PULSE_CHECK_SAMPLES[PulseCheckType.HealthApi].failing.body);

    healthyBtn.click();
    fixture.detectChanges();

    expect(component.mode()).toBe('healthy');
    expect(fixture.nativeElement.textContent).toContain('HTTP 200 OK');
    expect(query('pre code')?.textContent).toBe(PULSE_CHECK_SAMPLES[PulseCheckType.HealthApi].healthy.body);
  });

  it('should collapse and expand the sample body via the header button', () => {
    const toggleBtn = query<HTMLButtonElement>('.card-header button');
    expect(toggleBtn).not.toBeNull();
    expect(toggleBtn?.getAttribute('aria-expanded')).toBe('true');
    expect(query('.card-body')).not.toBeNull();

    toggleBtn?.click();
    fixture.detectChanges();

    expect(component.collapsed()).toBe(true);
    expect(toggleBtn?.getAttribute('aria-expanded')).toBe('false');
    expect(query('.card-body')).toBeNull();

    toggleBtn?.click();
    fixture.detectChanges();

    expect(component.collapsed()).toBe(false);
    expect(toggleBtn?.getAttribute('aria-expanded')).toBe('true');
    expect(query('.card-body')).not.toBeNull();
  });

  describe('Json comparisonValue', () => {
    beforeEach(() => {
      fixture.componentRef.setInput('checkType', PulseCheckType.Json);
      fixture.detectChanges();
    });

    it('should show hint when comparisonValue is empty', () => {
      expect(query('[role="alert"]')).toBeNull();
      expect(fixture.nativeElement.textContent).toContain('Enter a JSON object');
      expect(fixture.nativeElement.textContent).not.toContain('Using your Comparison Value');
    });

    it('should reflect valid JSON comparisonValue in healthy and failing previews', () => {
      fixture.componentRef.setInput('comparisonValue', '{"service":"billing","ok":true}');
      fixture.detectChanges();

      expect(query('[role="alert"]')).toBeNull();
      expect(fixture.nativeElement.textContent).toContain('Using your Comparison Value');
      const healthyBody = query('pre code')?.textContent ?? '';
      expect(healthyBody).toContain('"service": "billing"');
      expect(healthyBody).toContain('"ok": true');

      component.setMode('failing');
      fixture.detectChanges();

      const failingBody = query('pre code')?.textContent ?? '';
      expect(failingBody).toContain('"service": "billing-mismatch"');
      expect(fixture.nativeElement.textContent).toContain('"service" differs from Comparison Value');
    });

    it('should show warning alert when comparisonValue is invalid JSON', () => {
      fixture.componentRef.setInput('comparisonValue', '{invalid');
      fixture.detectChanges();

      const alert = query('[role="alert"]');
      expect(alert).not.toBeNull();
      expect(alert?.textContent).toContain('Preview requires a valid JSON object');
    });
  });

  describe('Contains comparisonValue', () => {
    beforeEach(() => {
      fixture.componentRef.setInput('checkType', PulseCheckType.Contains);
      fixture.detectChanges();
    });

    it('should reflect custom substring in healthy preview and omit it in failing preview', () => {
      fixture.componentRef.setInput('comparisonValue', 'BUILD_OK_42');
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Using your Comparison Value');
      expect(query('pre code')?.textContent).toContain('BUILD_OK_42');

      component.setMode('failing');
      fixture.detectChanges();

      expect(query('pre code')?.textContent).not.toContain('BUILD_OK_42');
    });
  });

  describe('copy to clipboard', () => {
    it('should copy active payload body and reset copied state after 1500ms', async () => {
      vi.useFakeTimers();
      const writeText = vi.fn().mockResolvedValue(undefined);
      Object.defineProperty(navigator, 'clipboard', {
        value: { writeText },
        configurable: true,
      });

      const copyBtn = queryAll<HTMLButtonElement>('button').find((b) => b.textContent?.includes('Copy'));
      expect(copyBtn).toBeDefined();

      copyBtn?.click();
      await Promise.resolve();
      fixture.detectChanges();

      expect(writeText).toHaveBeenCalledWith(PULSE_CHECK_SAMPLES[PulseCheckType.HealthApi].healthy.body);
      expect(component.copied()).toBe(true);
      expect(copyBtn?.textContent).toContain('Copied');

      vi.advanceTimersByTime(1500);
      fixture.detectChanges();

      expect(component.copied()).toBe(false);
      expect(copyBtn?.textContent).toContain('Copy');
    });

    it('should handle missing clipboard API gracefully', async () => {
      Object.defineProperty(navigator, 'clipboard', {
        value: undefined,
        configurable: true,
      });

      await expect(component.copyBody()).resolves.toBeUndefined();
      expect(component.copied()).toBe(false);
    });
  });
});
