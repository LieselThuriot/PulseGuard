import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { Subject, of, throwError } from 'rxjs';
import { vi } from 'vitest';
import {
  AgentCheckType,
  AzureSubscriptionOption,
  AzureWebAppOption,
  CredentialOverview,
  DevOpsDeploymentDiscoveryResult,
  DevOpsReleaseDiscoveryResult,
  LogAnalyticsWorkspaceOption,
} from '../../../../models/admin.model';
import { AdminService } from '../../../../services/admin.service';
import { AgentDiscoveryComponent } from './agent-discovery.component';

describe('AgentDiscoveryComponent', () => {
  let fixture: ComponentFixture<AgentDiscoveryComponent>;
  let component: AgentDiscoveryComponent;
  let adminService: {
    getAzureSubscriptions: ReturnType<typeof vi.fn>;
    getLogAnalyticsWorkspaces: ReturnType<typeof vi.fn>;
    getWorkspaceApplications: ReturnType<typeof vi.fn>;
    getAzureWebApps: ReturnType<typeof vi.fn>;
    discoverDevOpsDeployments: ReturnType<typeof vi.fn>;
    discoverDevOpsReleases: ReturnType<typeof vi.fn>;
    getDevOpsOrganizations: ReturnType<typeof vi.fn>;
    discoverDevOpsProjects: ReturnType<typeof vi.fn>;
  };

  const subscriptions: AzureSubscriptionOption[] = [
    { subscriptionId: 'sub-1', displayName: 'Subscription One' },
    { subscriptionId: 'sub-2', displayName: 'Subscription Two' },
  ];
  const workspaces: LogAnalyticsWorkspaceOption[] = [
    { workspaceId: 'ws-1', name: 'Workspace One', resourceGroup: 'rg-a' },
  ];
  const webApps: AzureWebAppOption[] = [
    { name: 'app1', resourceGroup: 'rg-a', subscriptionId: 'sub-1' },
    { name: 'app2', resourceGroup: 'rg-b', subscriptionId: 'sub-1' },
  ];
  const deployments: DevOpsDeploymentDiscoveryResult = {
    environments: [{ id: 42, name: 'Production' }],
    buildDefinitions: [{ id: 7, name: 'Build CI' }],
  };
  const releases: DevOpsReleaseDiscoveryResult = {
    releaseDefinitions: [{ id: 5, name: 'Release Main', stages: ['Dev', 'Prod'] }],
  };
  const credential: CredentialOverview = { type: 'OAuth2', id: 'cred-1', name: 'Cred One' } as CredentialOverview;

  beforeEach(async () => {
    adminService = {
      getAzureSubscriptions: vi.fn().mockReturnValue(of(subscriptions)),
      getLogAnalyticsWorkspaces: vi.fn().mockReturnValue(of(workspaces)),
      getWorkspaceApplications: vi.fn().mockReturnValue(of(['AppA', 'AppB'])),
      getAzureWebApps: vi.fn().mockReturnValue(of(webApps)),
      discoverDevOpsDeployments: vi.fn().mockReturnValue(of(deployments)),
      discoverDevOpsReleases: vi.fn().mockReturnValue(of(releases)),
      getDevOpsOrganizations: vi.fn(() => of(['my-org', 'other-org'])),
      discoverDevOpsProjects: vi.fn().mockReturnValue(of(['my-project', 'other-project'])),
    };

    await TestBed.configureTestingModule({
      imports: [AgentDiscoveryComponent],
      providers: [{ provide: AdminService, useValue: adminService }],
    }).compileComponents();

    fixture = TestBed.createComponent(AgentDiscoveryComponent);
    component = fixture.componentInstance;
    setAgentType(AgentCheckType.LogAnalyticsWorkspace);
  });

  function setAgentType(type: AgentCheckType): void {
    fixture.componentRef.setInput('agentType', type);
    fixture.detectChanges();
  }

  function query<T extends Element>(selector: string): T {
    const found = fixture.nativeElement.querySelector(selector) as T | null;
    if (!found) {
      throw new Error(`Element not found: ${selector}`);
    }
    return found;
  }

  function buttonByText(text: string): HTMLButtonElement {
    const buttons = Array.from(fixture.nativeElement.querySelectorAll('button')) as HTMLButtonElement[];
    const match = buttons.find((btn) => btn.textContent?.includes(text));
    if (!match) {
      throw new Error(`Button not found: ${text}`);
    }
    return match;
  }

  function buttonsContaining(text: string): HTMLButtonElement[] {
    const buttons = Array.from(fixture.nativeElement.querySelectorAll('button')) as HTMLButtonElement[];
    return buttons.filter((btn) => btn.textContent?.includes(text));
  }

  function click(btn: HTMLElement): void {
    btn.click();
    fixture.detectChanges();
  }

  function choose(selector: string, value: string): void {
    const select = query<HTMLSelectElement>(selector);
    select.value = value;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  function captureFieldsSelected(): ReturnType<typeof vi.fn> {
    const spy = vi.fn();
    component.fieldsSelected.subscribe(spy);
    return spy;
  }

  it('should not render the card for ApplicationInsights', () => {
    setAgentType(AgentCheckType.ApplicationInsights);
    expect(fixture.nativeElement.querySelector('.card')).toBeNull();
  });

  it('should omit the card header and Hide button when embedded but still render the controls', () => {
    fixture.componentRef.setInput('embedded', true);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.card-header')).toBeNull();
    expect(fixture.nativeElement.querySelector('button[aria-expanded]')).toBeNull();
    expect(buttonsContaining('Hide')).toHaveLength(0);
    expect(buttonByText('Load Subscriptions')).toBeTruthy();
  });

  it('should render the collapsible card header and Hide button when not embedded', () => {
    fixture.componentRef.setInput('embedded', false);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.card-header')).not.toBeNull();
    expect(buttonsContaining('Hide')).toHaveLength(1);
    expect(query<HTMLButtonElement>('button[aria-expanded]').getAttribute('aria-expanded')).toBe('true');
    expect(buttonByText('Load Subscriptions')).toBeTruthy();
  });

  it('should toggle the body visibility with aria-expanded and preserve select values', () => {
    click(buttonByText('Load Subscriptions'));
    choose('#discovery-la-subscription', 'sub-1');
    choose('#discovery-la-workspace', 'ws-1');
    choose('#discovery-la-app', 'AppA');

    const toggle = query<HTMLButtonElement>('button[aria-expanded]');
    const body = query<HTMLElement>('.card-body');
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(body.hidden).toBe(false);

    click(toggle);
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(body.hidden).toBe(true);

    click(toggle);
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(body.hidden).toBe(false);
    expect(query<HTMLSelectElement>('#discovery-la-subscription').value).toBe('sub-1');
    expect(query<HTMLSelectElement>('#discovery-la-workspace').value).toBe('ws-1');
    expect(query<HTMLSelectElement>('#discovery-la-app').value).toBe('AppA');
  });

  describe('LogAnalyticsWorkspace flow', () => {
    it('loads subscriptions, workspaces, and applications and emits the selections', () => {
      const fieldsSelected = captureFieldsSelected();

      click(buttonByText('Load Subscriptions'));
      expect(adminService.getAzureSubscriptions).toHaveBeenCalledTimes(1);

      choose('#discovery-la-subscription', 'sub-1');
      expect(adminService.getLogAnalyticsWorkspaces).toHaveBeenCalledWith('sub-1');

      choose('#discovery-la-workspace', 'ws-1');
      expect(fieldsSelected).toHaveBeenCalledWith({ location: 'ws-1', applicationName: undefined });
      expect(adminService.getWorkspaceApplications).toHaveBeenCalledWith('ws-1');

      choose('#discovery-la-app', 'AppA');
      expect(fieldsSelected).toHaveBeenLastCalledWith({ applicationName: 'AppA' });
    });

    it('shows an info message when the workspace has no applications', () => {
      adminService.getWorkspaceApplications.mockReturnValue(of([]));

      click(buttonByText('Load Subscriptions'));
      choose('#discovery-la-subscription', 'sub-1');
      choose('#discovery-la-workspace', 'ws-1');

      expect(fixture.nativeElement.textContent).toContain('No applications were reported');
    });

    it('cancels pending workspace and application requests when clearing parent dropdowns', () => {
      const workspaces$ = new Subject<LogAnalyticsWorkspaceOption[]>();
      adminService.getLogAnalyticsWorkspaces.mockReturnValue(workspaces$);

      click(buttonByText('Load Subscriptions'));
      choose('#discovery-la-subscription', 'sub-1');
      expect(component.loadingWorkspaces()).toBe(true);
      expect(workspaces$.observed).toBe(true);

      choose('#discovery-la-subscription', '');
      expect(component.loadingWorkspaces()).toBe(false);
      expect(workspaces$.observed).toBe(false);

      const apps$ = new Subject<string[]>();
      adminService.getLogAnalyticsWorkspaces.mockReturnValue(of(workspaces));
      adminService.getWorkspaceApplications.mockReturnValue(apps$);

      choose('#discovery-la-subscription', 'sub-1');
      choose('#discovery-la-workspace', 'ws-1');
      expect(component.loadingApplications()).toBe(true);
      expect(apps$.observed).toBe(true);

      choose('#discovery-la-workspace', '');
      expect(component.loadingApplications()).toBe(false);
      expect(apps$.observed).toBe(false);
    });
  });

  describe('WebAppDeployment flow', () => {
    it('loads web apps, filters by resource group, and emits the selected web app', () => {
      setAgentType(AgentCheckType.WebAppDeployment);
      const fieldsSelected = captureFieldsSelected();

      click(buttonByText('Load Subscriptions'));
      choose('#discovery-wa-subscription', 'sub-1');
      expect(fieldsSelected).toHaveBeenCalledWith({
        subscriptionId: 'sub-1',
        location: '',
        applicationName: undefined,
      });
      expect(adminService.getAzureWebApps).toHaveBeenCalledWith('sub-1');

      choose('#discovery-wa-rg', 'rg-b');
      const appSelect = query<HTMLSelectElement>('#discovery-wa-app');
      expect(appSelect.options.length).toBe(2);

      choose('#discovery-wa-app', 'rg-b::app2');
      expect(fieldsSelected).toHaveBeenLastCalledWith({
        subscriptionId: 'sub-1',
        location: 'rg-b',
        applicationName: 'app2',
      });
    });

    it('cancels pending web app request when clearing subscription', () => {
      setAgentType(AgentCheckType.WebAppDeployment);
      const webApps$ = new Subject<AzureWebAppOption[]>();
      adminService.getAzureWebApps.mockReturnValue(webApps$);

      click(buttonByText('Load Subscriptions'));
      choose('#discovery-wa-subscription', 'sub-1');
      expect(component.loadingWebApps()).toBe(true);
      expect(webApps$.observed).toBe(true);

      choose('#discovery-wa-subscription', '');
      expect(component.loadingWebApps()).toBe(false);
      expect(webApps$.observed).toBe(false);
    });
  });

  describe('DevOpsDeployment flow', () => {
    beforeEach(() => {
      setAgentType(AgentCheckType.DevOpsDeployment);
    });

    it('hides the load button until organization and project are set', () => {
      expect(buttonsContaining('Load Environments')).toHaveLength(0);

      fixture.componentRef.setInput('organization', 'my-org');
      fixture.componentRef.setInput('project', 'my-project');
      fixture.detectChanges();

      expect(buttonByText('Load Environments').disabled).toBe(false);
    });

    it('calls discoverDevOpsDeployments and emits environment and build pipeline selections', () => {
      const headers = { Authorization: 'Bearer token' };
      fixture.componentRef.setInput('organization', 'my-org');
      fixture.componentRef.setInput('project', 'my-project');
      fixture.componentRef.setInput('credential', credential);
      fixture.componentRef.setInput('headers', headers);
      fixture.detectChanges();
      const fieldsSelected = captureFieldsSelected();

      click(buttonByText('Load Environments'));
      expect(adminService.discoverDevOpsDeployments).toHaveBeenCalledWith({
        organization: 'my-org',
        project: 'my-project',
        credential,
        headers,
      });

      choose('#discovery-devops-env', '42');
      expect(fieldsSelected).toHaveBeenCalledWith({ subscriptionId: '42' });

      choose('#discovery-devops-build', '7');
      expect(fieldsSelected).toHaveBeenLastCalledWith({ buildDefinitionId: 7 });
    });

    it('clears loaded DevOps results and cancels in-flight requests when organization or project changes', () => {
      fixture.componentRef.setInput('organization', 'my-org');
      fixture.componentRef.setInput('project', 'my-project');
      fixture.detectChanges();

      click(buttonByText('Load Environments'));
      expect(component.devOpsDeploymentsLoaded()).toBe(true);
      expect(component.devOpsEnvironments().length).toBe(1);

      fixture.componentRef.setInput('organization', 'other-org');
      fixture.detectChanges();

      expect(component.devOpsDeploymentsLoaded()).toBe(false);
      expect(component.devOpsEnvironments()).toEqual([]);
      expect(component.devOpsBuildDefinitions()).toEqual([]);

      const pending$ = new Subject<DevOpsDeploymentDiscoveryResult>();
      adminService.discoverDevOpsDeployments.mockReturnValue(pending$);

      click(buttonByText('Load Environments'));
      expect(component.loadingDevOps()).toBe(true);
      expect(pending$.observed).toBe(true);

      fixture.componentRef.setInput('project', 'other-project');
      fixture.detectChanges();

      expect(component.loadingDevOps()).toBe(false);
      expect(pending$.observed).toBe(false);
    });
  });

  describe('DevOpsRelease flow', () => {
    beforeEach(() => {
      setAgentType(AgentCheckType.DevOpsRelease);
      fixture.componentRef.setInput('organization', 'my-org');
      fixture.componentRef.setInput('project', 'my-project');
      fixture.detectChanges();
    });

    it('calls discoverDevOpsReleases, populates stages, and emits selections', () => {
      const fieldsSelected = captureFieldsSelected();

      click(buttonByText('Load Release Pipelines'));
      expect(adminService.discoverDevOpsReleases).toHaveBeenCalledWith({
        organization: 'my-org',
        project: 'my-project',
        credential: undefined,
        headers: undefined,
      });

      choose('#discovery-devops-release', '5');
      expect(fieldsSelected).toHaveBeenCalledWith({ subscriptionId: '5', stageName: undefined });

      const stageOptions = Array.from(query<HTMLSelectElement>('#discovery-devops-stage').options).map(
        (opt) => opt.value,
      );
      expect(stageOptions).toEqual(['', 'Dev', 'Prod']);

      choose('#discovery-devops-stage', 'Prod');
      expect(fieldsSelected).toHaveBeenLastCalledWith({ stageName: 'Prod' });
    });
  });

  describe('Azure DevOps organization & project discovery', () => {
    const devOpsProjectsRequest = { organization: 'my-org', credential, headers: undefined };

    function setCredential(): void {
      fixture.componentRef.setInput('credential', credential);
      fixture.detectChanges();
    }

    function typeOrganization(value: string): void {
      const input = query<HTMLInputElement>('#devops-org-input');
      input.value = value;
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    }

    function pressEnterInOrganization(): void {
      const input = query<HTMLInputElement>('#devops-org-input');
      input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
      fixture.detectChanges();
    }

    function orgChip(org: string): HTMLButtonElement {
      return buttonByText(org);
    }

    describe('known organizations', () => {
      it('auto-loads organizations when entering a DevOps type and renders chips and datalist options', () => {
        setAgentType(AgentCheckType.DevOpsDeployment);

        expect(adminService.getDevOpsOrganizations).toHaveBeenCalledTimes(1);
        expect(orgChip('my-org').textContent?.trim()).toBe('my-org');
        expect(orgChip('other-org')).toBeTruthy();

        const options = Array.from(query<HTMLDataListElement>('#devops-org-suggestions').options).map(
          (opt) => opt.value,
        );
        expect(options).toEqual(['my-org', 'other-org']);
      });

      it('does not load organizations for non-DevOps types', () => {
        setAgentType(AgentCheckType.WebAppDeployment);
        expect(adminService.getDevOpsOrganizations).not.toHaveBeenCalled();
      });

      it('silently ignores errors from getDevOpsOrganizations', () => {
        adminService.getDevOpsOrganizations.mockReturnValue(
          throwError(() => new HttpErrorResponse({ error: 'Orgs unavailable', status: 500 })),
        );

        setAgentType(AgentCheckType.DevOpsDeployment);

        expect(component.devOpsOrgs()).toEqual([]);
        expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
        expect(fixture.nativeElement.querySelector('#devops-org-suggestions option')).toBeNull();
      });
    });

    describe('manual organization entry', () => {
      beforeEach(() => {
        setAgentType(AgentCheckType.DevOpsDeployment);
        setCredential();
      });

      it('emits the typed organization without calling discoverDevOpsProjects', () => {
        const fieldsSelected = captureFieldsSelected();

        typeOrganization('typed-org');

        expect(fieldsSelected).toHaveBeenCalledWith({
          location: 'typed-org',
          applicationName: '',
          subscriptionId: undefined,
          buildDefinitionId: undefined,
        });
        expect(adminService.discoverDevOpsProjects).not.toHaveBeenCalled();
      });

      it('loads projects when Load Projects is clicked', () => {
        fixture.componentRef.setInput('organization', 'typed-org');
        fixture.detectChanges();
        typeOrganization('typed-org');

        click(buttonByText('Load Projects'));

        expect(adminService.discoverDevOpsProjects).toHaveBeenCalledWith({
          organization: 'typed-org',
          credential,
          headers: undefined,
        });
      });

      it('loads projects when Enter is pressed in the organization input', () => {
        fixture.componentRef.setInput('organization', 'typed-org');
        fixture.detectChanges();
        typeOrganization('typed-org');

        pressEnterInOrganization();

        expect(adminService.discoverDevOpsProjects).toHaveBeenCalledWith({
          organization: 'typed-org',
          credential,
          headers: undefined,
        });
      });

      it('cancels an in-flight project request when the organization is edited', () => {
        const projects$ = new Subject<string[]>();
        adminService.discoverDevOpsProjects.mockReturnValue(projects$);

        click(orgChip('my-org'));
        expect(component.loadingDevOpsProjects()).toBe(true);
        expect(projects$.observed).toBe(true);

        typeOrganization('x');
        expect(component.loadingDevOpsProjects()).toBe(false);
        expect(projects$.observed).toBe(false);
      });

      it('loads projects only when the Load Projects button is enabled (auth and organization present)', () => {
        fixture.componentRef.setInput('organization', 'typed-org');
        fixture.detectChanges();

        expect(buttonByText('Load Projects').disabled).toBe(false);
      });
    });

    describe('known organization chips', () => {
      beforeEach(() => {
        setAgentType(AgentCheckType.DevOpsDeployment);
      });

      it('emits the organization, clears stale child fields, and auto-loads projects when authorized', () => {
        setCredential();
        const fieldsSelected = captureFieldsSelected();

        click(orgChip('my-org'));

        expect(fieldsSelected).toHaveBeenCalledWith({
          location: 'my-org',
          applicationName: '',
          subscriptionId: undefined,
          buildDefinitionId: undefined,
        });
        expect(adminService.discoverDevOpsProjects).toHaveBeenCalledWith(devOpsProjectsRequest);
        expect(query<HTMLSelectElement>('#discovery-devops-project').options.length).toBe(3);
      });

      it('emits the organization but does not load projects when there is no auth', () => {
        const fieldsSelected = captureFieldsSelected();

        click(orgChip('my-org'));

        expect(fieldsSelected).toHaveBeenCalledWith({
          location: 'my-org',
          applicationName: '',
          subscriptionId: undefined,
          buildDefinitionId: undefined,
        });
        expect(adminService.discoverDevOpsProjects).not.toHaveBeenCalled();
      });

      it('marks the selected organization chip as active', () => {
        setCredential();
        click(orgChip('my-org'));
        fixture.componentRef.setInput('organization', 'my-org');
        fixture.detectChanges();

        expect(orgChip('my-org').classList).toContain('btn-primary');
        expect(orgChip('other-org').classList).toContain('btn-outline-secondary');
      });
    });

    describe('DevOpsDeployment cascade', () => {
      beforeEach(() => {
        setAgentType(AgentCheckType.DevOpsDeployment);
        setCredential();
      });

      it('loads projects from a chip, then auto-loads environments and build pipelines and emits selections', () => {
        const fieldsSelected = captureFieldsSelected();

        click(orgChip('my-org'));
        choose('#discovery-devops-project', 'my-project');

        expect(fieldsSelected).toHaveBeenCalledWith({
          applicationName: 'my-project',
          subscriptionId: undefined,
          buildDefinitionId: undefined,
        });
        expect(adminService.discoverDevOpsDeployments).toHaveBeenCalledWith({
          organization: 'my-org',
          project: 'my-project',
          credential,
          headers: undefined,
        });
        expect(query<HTMLSelectElement>('#discovery-devops-env').options.length).toBe(2);

        choose('#discovery-devops-env', '42');
        expect(fieldsSelected).toHaveBeenLastCalledWith({ subscriptionId: '42' });

        choose('#discovery-devops-build', '7');
        expect(fieldsSelected).toHaveBeenLastCalledWith({ buildDefinitionId: 7 });
      });

      it('loads projects from a typed organization via Load Projects, then cascades', () => {
        fixture.componentRef.setInput('organization', 'typed-org');
        fixture.detectChanges();
        typeOrganization('typed-org');

        click(buttonByText('Load Projects'));
        choose('#discovery-devops-project', 'my-project');

        expect(adminService.discoverDevOpsDeployments).toHaveBeenCalledWith({
          organization: 'typed-org',
          project: 'my-project',
          credential,
          headers: undefined,
        });
        expect(query<HTMLSelectElement>('#discovery-devops-env').options.length).toBe(2);
      });

      it('clears projects and pipelines but keeps organization suggestions when the credential changes', () => {
        click(orgChip('my-org'));
        choose('#discovery-devops-project', 'my-project');
        expect(component.devOpsDeploymentsLoaded()).toBe(true);

        fixture.componentRef.setInput('credential', { ...credential, id: 'cred-2' } as CredentialOverview);
        fixture.detectChanges();

        expect(component.devOpsProjects()).toEqual([]);
        expect(component.devOpsProjectsLoaded()).toBe(false);
        expect(component.devOpsDeploymentsLoaded()).toBe(false);
        expect(component.devOpsEnvironments()).toEqual([]);
        expect(component.devOpsBuildDefinitions()).toEqual([]);
        expect(component.devOpsOrgs()).toEqual(['my-org', 'other-org']);
      });

      it('clears projects and pipelines but keeps organization suggestions when the headers change', () => {
        click(orgChip('my-org'));
        choose('#discovery-devops-project', 'my-project');
        expect(component.devOpsDeploymentsLoaded()).toBe(true);

        fixture.componentRef.setInput('headers', { Authorization: 'Bearer new' });
        fixture.detectChanges();

        expect(component.devOpsProjects()).toEqual([]);
        expect(component.devOpsDeploymentsLoaded()).toBe(false);
        expect(component.devOpsOrgs()).toEqual(['my-org', 'other-org']);
      });

      it('clears pipelines but keeps organizations and projects when the project input is edited manually', () => {
        click(orgChip('my-org'));
        choose('#discovery-devops-project', 'my-project');
        expect(component.devOpsDeploymentsLoaded()).toBe(true);

        fixture.componentRef.setInput('project', 'typed-project');
        fixture.detectChanges();

        expect(component.devOpsDeploymentsLoaded()).toBe(false);
        expect(component.devOpsEnvironments()).toEqual([]);
        expect(component.devOpsBuildDefinitions()).toEqual([]);
        expect(component.devOpsOrgs()).toEqual(['my-org', 'other-org']);
        expect(component.devOpsProjects()).toEqual(['my-project', 'other-project']);
      });
    });

    describe('DevOpsRelease cascade', () => {
      beforeEach(() => {
        setAgentType(AgentCheckType.DevOpsRelease);
        setCredential();
      });

      it('loads projects from a chip, then auto-loads release pipelines and emits release and stage selections', () => {
        const fieldsSelected = captureFieldsSelected();

        click(orgChip('my-org'));
        choose('#discovery-devops-project', 'my-project');

        expect(fieldsSelected).toHaveBeenCalledWith({
          applicationName: 'my-project',
          subscriptionId: undefined,
          stageName: undefined,
        });
        expect(adminService.discoverDevOpsReleases).toHaveBeenCalledWith({
          organization: 'my-org',
          project: 'my-project',
          credential,
          headers: undefined,
        });

        choose('#discovery-devops-release', '5');
        expect(fieldsSelected).toHaveBeenLastCalledWith({ subscriptionId: '5', stageName: undefined });

        choose('#discovery-devops-stage', 'Prod');
        expect(fieldsSelected).toHaveBeenLastCalledWith({ stageName: 'Prod' });
      });

      it('clears projects and pipelines but keeps organization suggestions when the credential changes', () => {
        click(orgChip('my-org'));
        choose('#discovery-devops-project', 'my-project');
        expect(component.devOpsReleasesLoaded()).toBe(true);

        fixture.componentRef.setInput('credential', { ...credential, id: 'cred-2' } as CredentialOverview);
        fixture.detectChanges();

        expect(component.devOpsProjects()).toEqual([]);
        expect(component.devOpsReleasesLoaded()).toBe(false);
        expect(component.devOpsReleaseDefinitions()).toEqual([]);
        expect(component.devOpsOrgs()).toEqual(['my-org', 'other-org']);
      });
    });

    it('clears projects and pipelines but keeps organizations when the organization input is edited manually', () => {
      setAgentType(AgentCheckType.DevOpsDeployment);
      setCredential();

      click(orgChip('my-org'));
      choose('#discovery-devops-project', 'my-project');
      expect(component.devOpsDeploymentsLoaded()).toBe(true);

      fixture.componentRef.setInput('organization', 'typed-org');
      fixture.detectChanges();

      expect(component.devOpsProjects()).toEqual([]);
      expect(component.devOpsProjectsLoaded()).toBe(false);
      expect(component.devOpsDeploymentsLoaded()).toBe(false);
      expect(component.devOpsOrgs()).toEqual(['my-org', 'other-org']);
    });
  });

  describe('error handling', () => {
    it('displays the server message and clears it on dismiss', () => {
      adminService.getAzureSubscriptions.mockReturnValue(
        throwError(() => new HttpErrorResponse({ error: 'Subscriptions unavailable', status: 500 })),
      );

      click(buttonByText('Load Subscriptions'));

      const alert = query<HTMLElement>('[role="alert"]');
      expect(alert.textContent).toContain('Subscriptions unavailable');

      click(query<HTMLButtonElement>('button[aria-label="Dismiss error"]'));
      expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
    });

    it('resets transient state and the error message when agentType changes', () => {
      adminService.getAzureSubscriptions.mockReturnValue(
        throwError(() => new HttpErrorResponse({ error: 'Subscriptions unavailable', status: 500 })),
      );
      click(buttonByText('Load Subscriptions'));
      expect(fixture.nativeElement.querySelector('[role="alert"]')).not.toBeNull();

      setAgentType(AgentCheckType.WebAppDeployment);

      expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
      expect(component.errorMessage()).toBeNull();
      expect(component.subscriptionsLoaded()).toBe(false);
    });
  });
});
