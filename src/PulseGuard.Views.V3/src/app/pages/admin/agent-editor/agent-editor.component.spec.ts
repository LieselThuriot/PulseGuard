import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { By } from '@angular/platform-browser';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { AgentCheckType, PulseAgentConfiguration } from '../../../models/admin.model';
import { AdminService } from '../../../services/admin.service';
import { NotificationService } from '../../../services/notification.service';
import { AgentDiscoveryComponent } from './agent-discovery/agent-discovery.component';
import { AgentEditorComponent } from './agent-editor.component';

describe('AgentEditorComponent', () => {
  let fixture: ComponentFixture<AgentEditorComponent>;
  let component: AgentEditorComponent;
  let routeQuery: Record<string, string>;

  const editConfig: PulseAgentConfiguration = {
    id: 'pulse-1',
    sqid: 'sq-1',
    group: 'group',
    name: 'Existing agent',
    type: AgentCheckType.DevOpsDeployment,
    location: 'my-org',
    applicationName: 'my-project',
    subscriptionId: '42',
    buildDefinitionId: 7,
    enabled: true,
  };

  beforeEach(async () => {
    routeQuery = {};
    const adminService = {
      getCredentialIds: vi.fn().mockReturnValue(of([])),
      getConfigurations: vi.fn().mockReturnValue(of([])),
      getAgentConfig: vi.fn().mockReturnValue(of(editConfig)),
      createAgentConfig: vi.fn(),
      updateAgentConfig: vi.fn(),
      getAzureSubscriptions: vi.fn().mockReturnValue(of([])),
      getLogAnalyticsWorkspaces: vi.fn().mockReturnValue(of([])),
      getWorkspaceApplications: vi.fn().mockReturnValue(of([])),
      getAzureWebApps: vi.fn().mockReturnValue(of([])),
      discoverDevOpsDeployments: vi.fn().mockReturnValue(of({ environments: [], buildDefinitions: [] })),
      discoverDevOpsReleases: vi.fn().mockReturnValue(of({ releaseDefinitions: [] })),
      getDevOpsOrganizations: vi.fn(() => of([])),
    };

    await TestBed.configureTestingModule({
      imports: [AgentEditorComponent],
      providers: [
        provideRouter([]),
        { provide: AdminService, useValue: adminService },
        { provide: NotificationService, useValue: { success: vi.fn(), error: vi.fn() } },
        {
          provide: ActivatedRoute,
          useValue: {
            get snapshot() {
              return { queryParamMap: convertToParamMap(routeQuery) };
            },
          },
        },
      ],
    }).compileComponents();

    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  });

  function createFixture(query: Record<string, string>): void {
    routeQuery = query;
    fixture = TestBed.createComponent(AgentEditorComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  }

  function setType(type: AgentCheckType): void {
    component.updateField('type', type);
    fixture.detectChanges();
  }

  function discoveryElement(): HTMLElement | null {
    return fixture.nativeElement.querySelector('app-agent-discovery');
  }

  function modeButton(label: 'Discover' | 'Manual'): HTMLButtonElement {
    const buttons = Array.from(fixture.nativeElement.querySelectorAll('button')) as HTMLButtonElement[];
    const match = buttons.find((btn) => btn.textContent?.trim() === label);
    if (!match) {
      throw new Error(`Mode button not found: ${label}`);
    }
    return match;
  }

  function clickMode(label: 'Discover' | 'Manual'): void {
    modeButton(label).click();
    fixture.detectChanges();
  }

  function submitButton(): HTMLButtonElement {
    return fixture.nativeElement.querySelector('button[type="submit"]') as HTMLButtonElement;
  }

  function discoveryFieldsSelected(): AgentDiscoveryComponent {
    return fixture.debugElement.query(By.directive(AgentDiscoveryComponent)).componentInstance as AgentDiscoveryComponent;
  }

  describe('create mode', () => {
    beforeEach(() => {
      createFixture({ mode: 'create', tab: 'agents' });
    });

    it('should hide app-agent-discovery for ApplicationInsights', () => {
      expect(discoveryElement()).toBeNull();
    });

    it.each([
      AgentCheckType.LogAnalyticsWorkspace,
      AgentCheckType.WebAppDeployment,
      AgentCheckType.DevOpsDeployment,
      AgentCheckType.DevOpsRelease,
    ])('should render app-agent-discovery when type is %s', (type) => {
      setType(type);
      expect(discoveryElement()).not.toBeNull();

      setType(AgentCheckType.ApplicationInsights);
      expect(discoveryElement()).toBeNull();
    });

    it('defaults to Discover mode and hides the manual inputs', () => {
      setType(AgentCheckType.LogAnalyticsWorkspace);

      expect(component.entryMode()).toBe('discover');
      expect(discoveryElement()).not.toBeNull();
      expect(fixture.nativeElement.querySelector('#location')).toBeNull();
      expect(fixture.nativeElement.querySelector('#applicationName')).toBeNull();
    });

    it('should apply fields emitted by app-agent-discovery to config()', async () => {
      setType(AgentCheckType.WebAppDeployment);
      const discovery = discoveryFieldsSelected();

      discovery.fieldsSelected.emit({
        subscriptionId: 'sub-1',
        location: 'rg-b',
        applicationName: 'app2',
      });
      fixture.detectChanges();

      expect(component.config()).toMatchObject({
        subscriptionId: 'sub-1',
        location: 'rg-b',
        applicationName: 'app2',
      });

      clickMode('Manual');
      await fixture.whenStable();
      fixture.detectChanges();
      const subInput = fixture.nativeElement.querySelector('#subscriptionId') as HTMLInputElement;
      expect(subInput.value).toBe('sub-1');
    });

    it('should still allow manual edits after discovery fields are applied', async () => {
      setType(AgentCheckType.DevOpsDeployment);
      discoveryFieldsSelected().fieldsSelected.emit({ subscriptionId: '42', buildDefinitionId: 7 });
      fixture.detectChanges();

      clickMode('Manual');
      await fixture.whenStable();
      fixture.detectChanges();

      const locationInput = fixture.nativeElement.querySelector('#location') as HTMLInputElement;
      locationInput.value = 'manual-org';
      locationInput.dispatchEvent(new Event('input'));
      fixture.detectChanges();

      expect(component.config()).toMatchObject({
        subscriptionId: '42',
        buildDefinitionId: 7,
        location: 'manual-org',
      });
    });

    it.each([AgentCheckType.DevOpsDeployment, AgentCheckType.DevOpsRelease])(
      'should label location as Organization and applicationName as Project for %s',
      async (type) => {
        setType(type);
        clickMode('Manual');
        await fixture.whenStable();
        fixture.detectChanges();

        const locationLabel = fixture.nativeElement.querySelector('label[for="location"]') as HTMLLabelElement;
        const appNameLabel = fixture.nativeElement.querySelector('label[for="applicationName"]') as HTMLLabelElement;

        expect(locationLabel.textContent?.trim()).toBe('Organization');
        expect(appNameLabel.textContent?.trim()).toBe('Project');
      },
    );

    it('toggles between Discover and Manual without duplicating fields and preserves config values', async () => {
      setType(AgentCheckType.LogAnalyticsWorkspace);
      component.applyDiscoveredFields({ location: 'ws-1', applicationName: 'AppA' });
      fixture.detectChanges();

      clickMode('Manual');
      await fixture.whenStable();
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelectorAll('#location').length).toBe(1);
      expect(fixture.nativeElement.querySelectorAll('#applicationName').length).toBe(1);
      expect((fixture.nativeElement.querySelector('#location') as HTMLInputElement).value).toBe('ws-1');
      expect((fixture.nativeElement.querySelector('#applicationName') as HTMLInputElement).value).toBe('AppA');
      expect(discoveryElement()).not.toBeNull();

      clickMode('Discover');
      expect(fixture.nativeElement.querySelector('#location')).toBeNull();
      expect(fixture.nativeElement.querySelector('#applicationName')).toBeNull();
      expect(discoveryElement()).not.toBeNull();
      expect(component.config()).toMatchObject({ location: 'ws-1', applicationName: 'AppA' });

      clickMode('Manual');
      await fixture.whenStable();
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelectorAll('#location').length).toBe(1);
      expect(component.config()).toMatchObject({ location: 'ws-1', applicationName: 'AppA' });
    });

    it('renders resolved summary chips in Discover mode once fields are populated', () => {
      setType(AgentCheckType.LogAnalyticsWorkspace);
      expect(fixture.nativeElement.textContent).toContain('Select resources above');

      component.applyDiscoveredFields({ location: 'ws-1', applicationName: 'AppA' });
      fixture.detectChanges();

      const chips = (Array.from(fixture.nativeElement.querySelectorAll('.d-inline-flex')) as HTMLElement[]).map(
        (chip) => (chip.textContent ?? '').replace(/\s+/g, ''),
      );
      expect(chips).toEqual(['WorkspaceID:ws-1', 'ApplicationName:AppA']);
      expect(fixture.nativeElement.textContent).not.toContain('Select resources above');
    });

    it('gates the submit button in Discover mode until required fields are filled', () => {
      setType(AgentCheckType.LogAnalyticsWorkspace);
      component.selectedCheckId.set('check-1');
      fixture.detectChanges();
      expect(submitButton().disabled).toBe(true);

      component.applyDiscoveredFields({ location: 'ws-1' });
      fixture.detectChanges();
      expect(component.canSubmit()).toBe(false);
      expect(submitButton().disabled).toBe(true);

      component.applyDiscoveredFields({ applicationName: 'AppA' });
      fixture.detectChanges();
      expect(component.canSubmit()).toBe(true);
      expect(submitButton().disabled).toBe(false);
    });

    it('requires a pulse check selection before submitting in create mode', () => {
      setType(AgentCheckType.LogAnalyticsWorkspace);
      component.applyDiscoveredFields({ location: 'ws-1', applicationName: 'AppA' });
      fixture.detectChanges();

      expect(component.canSubmit()).toBe(false);
      expect(submitButton().disabled).toBe(true);
    });

    it.each([AgentCheckType.DevOpsDeployment, AgentCheckType.DevOpsRelease])(
      'renders the Credential select before the Resource Configuration card for %s',
      (type) => {
        setType(type);

        const credentialSelect = fixture.nativeElement.querySelector('#authenticationId') as HTMLElement;
        const resourceCard = (Array.from(fixture.nativeElement.querySelectorAll('.card-header')) as HTMLElement[])
          .find((header) => header.textContent?.includes('Resource Configuration'))
          ?.closest('.card') as HTMLElement;

        expect(credentialSelect).not.toBeNull();
        expect(resourceCard).not.toBeUndefined();
        expect(credentialSelect.compareDocumentPosition(resourceCard) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      },
    );
  });

  describe('edit mode', () => {
    beforeEach(() => {
      createFixture({ mode: 'edit', id: 'sq-1', agentType: AgentCheckType.DevOpsDeployment, tab: 'agents' });
    });

    it('defaults to Manual mode and shows the manual inputs', () => {
      expect(component.isCreate()).toBe(false);
      expect(component.entryMode()).toBe('manual');
      expect((fixture.nativeElement.querySelector('#location') as HTMLInputElement).value).toBe('my-org');
      expect(fixture.nativeElement.querySelector('#applicationName')).not.toBeNull();
    });

    it('keeps the Credential select before the Resource Configuration card', () => {
      const credentialSelect = fixture.nativeElement.querySelector('#authenticationId') as HTMLElement;
      const resourceCard = (Array.from(fixture.nativeElement.querySelectorAll('.card-header')) as HTMLElement[])
        .find((header) => header.textContent?.includes('Resource Configuration'))
        ?.closest('.card') as HTMLElement;

      expect(credentialSelect.compareDocumentPosition(resourceCard) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });
  });
});
