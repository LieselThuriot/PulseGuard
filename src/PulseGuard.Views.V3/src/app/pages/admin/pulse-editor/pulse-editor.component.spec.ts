import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { PulseCheckType } from '../../../models/admin.model';
import { AdminService } from '../../../services/admin.service';
import { NotificationService } from '../../../services/notification.service';
import { PulseEditorComponent } from './pulse-editor.component';

describe('PulseEditorComponent', () => {
  let fixture: ComponentFixture<PulseEditorComponent>;
  let component: PulseEditorComponent;
  let adminService: {
    getCredentialIds: ReturnType<typeof vi.fn>;
    getPulseConfig: ReturnType<typeof vi.fn>;
    createPulseConfig: ReturnType<typeof vi.fn>;
    updatePulseConfig: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    adminService = {
      getCredentialIds: vi.fn().mockReturnValue(of([])),
      getPulseConfig: vi.fn(),
      createPulseConfig: vi.fn(),
      updatePulseConfig: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [PulseEditorComponent],
      providers: [
        provideRouter([]),
        { provide: AdminService, useValue: adminService },
        { provide: NotificationService, useValue: { success: vi.fn(), error: vi.fn() } },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              queryParamMap: convertToParamMap({ mode: 'create', tab: 'pulse' }),
            },
          },
        },
      ],
    }).compileComponents();

    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    fixture = TestBed.createComponent(PulseEditorComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should render app-pulse-check-sample with default HealthApi type', () => {
    const sampleEl = fixture.nativeElement.querySelector('app-pulse-check-sample') as HTMLElement | null;
    expect(sampleEl).not.toBeNull();
    expect(sampleEl?.textContent).toContain('HealthApi');
    expect(sampleEl?.textContent).toContain('Sample Response');
  });

  it('should render the form beside the sticky sample in a side-by-side layout', () => {
    expect(fixture.nativeElement.querySelector('.col-lg-7 form')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('.col-lg-5 .pulse-sample-sticky app-pulse-check-sample')).not.toBeNull();
  });

  it('should update app-pulse-check-sample when type changes', () => {
    component.updateField('type', PulseCheckType.StatusCode);
    fixture.detectChanges();

    const sampleEl = fixture.nativeElement.querySelector('app-pulse-check-sample') as HTMLElement;
    expect(sampleEl.textContent).toContain('StatusCode');
    expect(sampleEl.querySelector('pre code')?.textContent).toBe('OK');

    component.updateField('type', PulseCheckType.HealthCheck);
    fixture.detectChanges();

    expect(sampleEl.textContent).toContain('HealthCheck');
    expect(sampleEl.querySelector('pre code')?.textContent).toBe('Healthy');
  });

  it('should pass comparisonValue to app-pulse-check-sample for Json and Contains', () => {
    component.updateField('type', PulseCheckType.Json);
    component.updateField('comparisonValue', '{"ready":true}');
    fixture.detectChanges();

    const sampleEl = fixture.nativeElement.querySelector('app-pulse-check-sample') as HTMLElement;
    expect(sampleEl.textContent).toContain('Json');
    expect(sampleEl.textContent).toContain('Using your Comparison Value');
    expect(sampleEl.querySelector('pre code')?.textContent).toContain('"ready": true');

    component.updateField('type', PulseCheckType.Contains);
    component.updateField('comparisonValue', 'ALL_GREEN');
    fixture.detectChanges();

    expect(sampleEl.textContent).toContain('Contains');
    expect(sampleEl.textContent).toContain('Using your Comparison Value');
    expect(sampleEl.querySelector('pre code')?.textContent).toContain('ALL_GREEN');
  });
});
