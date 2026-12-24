import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { NgbModal } from '@ng-bootstrap/ng-bootstrap';
import { signal } from '@angular/core';
import { BehaviorSubject, of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { AdminComponent } from './admin.component';
import { AdminService } from '../../services/admin.service';
import { AuthService } from '../../services/auth.service';
import { NotificationService } from '../../services/notification.service';
import { PulseEntry, PulseEntryType, UserEntry, WebhookEntry, WebhookType } from '../../models/admin.model';

describe('AdminComponent', () => {
  let fixture: ComponentFixture<AdminComponent>;
  let component: AdminComponent;
  let paramMap$: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  let adminService: Record<string, ReturnType<typeof vi.fn>>;
  let notifications: { success: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let modal: { open: ReturnType<typeof vi.fn> };
  let router: { navigate: ReturnType<typeof vi.fn> };
  let hasCredentials: ReturnType<typeof signal<boolean>>;
  let hasApiKeys: ReturnType<typeof signal<boolean>>;

  function pulseEntry(id: string, overrides: Partial<PulseEntry> = {}): PulseEntry {
    return {
      id,
      type: PulseEntryType.Normal,
      subType: 'HealthApi',
      group: 'Prod',
      name: id,
      enabled: true,
      ...overrides,
    };
  }

  function webhook(id: string): WebhookEntry {
    return { id, type: WebhookType.All, group: 'Ops', name: id, location: 'https://hook', enabled: true };
  }

  function user(id: string, nickname?: string): UserEntry {
    return { id, name: id, role: 'User', nickname, roles: [] };
  }

  function flushPromises(): Promise<void> {
    return new Promise((resolve) => setTimeout(resolve, 0));
  }

  function defaultResponses(): void {
    adminService['getConfigurations'].mockReturnValue(of([]));
    adminService['getWebhooks'].mockReturnValue(of([]));
    adminService['getUsers'].mockReturnValue(of([]));
    adminService['getCredentials'].mockReturnValue(of([]));
    adminService['getAdminApiKeys'].mockReturnValue(of([]));
  }

  function createComponent(tab = 'pulse'): void {
    paramMap$ = new BehaviorSubject(convertToParamMap({ tab }));
    fixture = TestBed.createComponent(AdminComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  }

  beforeEach(async () => {
    hasCredentials = signal(true);
    hasApiKeys = signal(true);
    adminService = {
      getConfigurations: vi.fn(),
      getWebhooks: vi.fn(),
      getUsers: vi.fn(),
      getCredentials: vi.fn(),
      getAdminApiKeys: vi.fn(),
      togglePulseEnabled: vi.fn(),
      toggleAgentConfig: vi.fn(),
      toggleWebhook: vi.fn(),
      renameConfig: vi.fn(),
      renameUser: vi.fn(),
      deletePulseConfig: vi.fn(),
      deleteAgentConfig: vi.fn(),
      deleteWebhook: vi.fn(),
      deleteUser: vi.fn(),
      deleteCredential: vi.fn(),
      deleteAdminApiKey: vi.fn(),
    };
    defaultResponses();
    notifications = { success: vi.fn(), error: vi.fn() };
    modal = { open: vi.fn() };
    router = { navigate: vi.fn() };

    await TestBed.configureTestingModule({
      providers: [
        { provide: AdminService, useValue: adminService },
        { provide: AuthService, useValue: { hasCredentials, hasApiKeys } },
        { provide: NotificationService, useValue: notifications },
        { provide: NgbModal, useValue: modal },
        { provide: Router, useValue: router },
        {
          provide: ActivatedRoute,
          useFactory: () => ({ paramMap: paramMap$.asObservable() }),
        },
      ],
    })
      .overrideComponent(AdminComponent, { set: { imports: [], template: '' } })
      .compileComponents();
  });

  afterEach(() => {
    fixture?.destroy();
  });

  describe('loadAll', () => {
    it('should split configurations by type and populate every list', async () => {
      adminService['getConfigurations'].mockReturnValue(of([
        pulseEntry('p1'),
        pulseEntry('a1', { type: PulseEntryType.Agent, subType: 'WebAppDeployment' }),
      ]));
      adminService['getWebhooks'].mockReturnValue(of([webhook('w1')]));
      adminService['getUsers'].mockReturnValue(of([user('u1')]));
      adminService['getCredentials'].mockReturnValue(of([]));
      adminService['getAdminApiKeys'].mockReturnValue(of([]));

      createComponent();
      await flushPromises();

      expect(component.loading()).toBe(false);
      expect(component.pulseConfigs().map((c) => c.id)).toEqual(['p1']);
      expect(component.agentConfigs().map((c) => c.id)).toEqual(['a1']);
      expect(component.webhooks().map((w) => w.id)).toEqual(['w1']);
      expect(component.users().map((u) => u.id)).toEqual(['u1']);
    });

    it('should keep other lists loaded and stop loading when one endpoint fails', async () => {
      adminService['getConfigurations'].mockReturnValue(of([pulseEntry('p1')]));
      adminService['getWebhooks'].mockReturnValue(throwError(() => new Error('webhooks down')));
      adminService['getUsers'].mockReturnValue(of([user('u1')]));

      createComponent();
      await flushPromises();

      expect(component.loading()).toBe(false);
      expect(component.webhooks()).toEqual([]);
      expect(component.pulseConfigs().map((c) => c.id)).toEqual(['p1']);
      expect(component.users().map((u) => u.id)).toEqual(['u1']);
    });

    it('should report API key load failures and still finish loading', async () => {
      adminService['getAdminApiKeys'].mockReturnValue(throwError(() => new Error('nope')));

      createComponent();
      await flushPromises();

      expect(component.loading()).toBe(false);
      expect(component.apiKeys()).toEqual([]);
      expect(notifications.error).toHaveBeenCalledWith('Failed to load API keys.');
    });

    it('should skip credential and API key requests when the user lacks those roles', async () => {
      hasCredentials.set(false);
      hasApiKeys.set(false);

      createComponent();
      await flushPromises();

      expect(adminService['getCredentials']).not.toHaveBeenCalled();
      expect(adminService['getAdminApiKeys']).not.toHaveBeenCalled();
      expect(component.credentials()).toEqual([]);
      expect(component.apiKeys()).toEqual([]);
      expect(component.loading()).toBe(false);
    });
  });

  describe('tab route syncing', () => {
    it('should follow the tab in the route', () => {
      createComponent('webhooks');
      expect(component.activeTab()).toBe('webhooks');
      expect(component.createEditorPath()).toBe('/admin/webhook-editor');

      paramMap$.next(convertToParamMap({ tab: 'users' }));
      expect(component.activeTab()).toBe('users');
      expect(component.createEditorParams()).toEqual({ mode: 'create', tab: 'users' });
    });

    it('should fall back to the pulse tab for unknown tabs', () => {
      createComponent('nonsense');
      expect(component.activeTab()).toBe('pulse');
    });

    it('should navigate to the selected tab', () => {
      createComponent();
      component.onTabChange('credentials');
      expect(router.navigate).toHaveBeenCalledWith(['/admin', 'credentials']);
    });
  });

  describe('filtering and sorting', () => {
    beforeEach(async () => {
      adminService['getConfigurations'].mockReturnValue(of([
        pulseEntry('a', { group: 'Zeta', name: 'Alpha' }),
        pulseEntry('b', { group: 'Beta', name: 'Charlie' }),
        pulseEntry('c', { group: 'Beta', name: 'Bravo', enabled: false }),
      ]));
      createComponent();
      await flushPromises();
    });

    it('should sort by group then name by default', () => {
      expect(component.filteredPulseConfigs().map((c) => c.id)).toEqual(['c', 'b', 'a']);
    });

    it('should sort by name and toggle direction on repeated clicks', () => {
      component.sort('name');
      expect(component.sortCol()).toBe('name');
      expect(component.filteredPulseConfigs().map((c) => c.id)).toEqual(['a', 'c', 'b']);

      component.sort('name');
      expect(component.sortDir()).toBe('desc');
      expect(component.filteredPulseConfigs().map((c) => c.id)).toEqual(['b', 'c', 'a']);
    });

    it('should filter by search query against group and name', () => {
      component.onSearchChange('ALPHA');
      expect(component.filteredPulseConfigs().map((c) => c.id)).toEqual(['a']);

      component.onSearchChange('beta');
      expect(component.filteredPulseConfigs().map((c) => c.id)).toEqual(['c', 'b']);
    });

    it('should show only disabled entries when the disabled filter is on', () => {
      component.toggleDisabledFilter();
      expect(component.showDisabledOnly()).toBe(true);
      expect(component.filteredPulseConfigs().map((c) => c.id)).toEqual(['c']);

      component.toggleDisabledFilter();
      expect(component.filteredPulseConfigs()).toHaveLength(3);
    });
  });

  describe('togglePulse', () => {
    beforeEach(async () => {
      adminService['getConfigurations'].mockReturnValue(of([pulseEntry('p1')]));
      createComponent();
      await flushPromises();
    });

    it('should update the enabled flag after the API succeeds', () => {
      adminService['togglePulseEnabled'].mockReturnValue(of(undefined));

      component.togglePulse(component.pulseConfigs()[0], false);

      expect(adminService['togglePulseEnabled']).toHaveBeenCalledWith('p1', false);
      expect(component.pulseConfigs()[0].enabled).toBe(false);
      expect(notifications.error).not.toHaveBeenCalled();
    });

    it('should keep the previous state and notify when the API fails', () => {
      adminService['togglePulseEnabled'].mockReturnValue(throwError(() => new Error('fail')));

      component.togglePulse(component.pulseConfigs()[0], false);

      expect(component.pulseConfigs()[0].enabled).toBe(true);
      expect(notifications.error).toHaveBeenCalledWith('Failed to update pulse check.');
    });
  });

  describe('toggleAgent', () => {
    beforeEach(async () => {
      adminService['getConfigurations'].mockReturnValue(of([
        pulseEntry('a1', { type: PulseEntryType.Agent, subType: 'ApplicationInsights' }),
        pulseEntry('a1', { type: PulseEntryType.Agent, subType: 'DevOpsDeployment' }),
        pulseEntry('a1', { type: PulseEntryType.Agent, subType: 'LogAnalyticsWorkspace' }),
      ]));
      createComponent();
      await flushPromises();
    });

    it('should update only the matching id and subType after the API succeeds', () => {
      adminService['toggleAgentConfig'].mockReturnValue(of(undefined));

      component.toggleAgent(component.agentConfigs()[1], false);

      expect(adminService['toggleAgentConfig']).toHaveBeenCalledWith('a1', 'DevOpsDeployment', false);
      expect(component.agentConfigs().map((c) => [c.subType, c.enabled])).toEqual([
        ['ApplicationInsights', true],
        ['DevOpsDeployment', false],
        ['LogAnalyticsWorkspace', true],
      ]);
      expect(notifications.error).not.toHaveBeenCalled();
    });

    it('should leave every agent unchanged and notify when the API fails', () => {
      adminService['toggleAgentConfig'].mockReturnValue(throwError(() => new Error('fail')));

      component.toggleAgent(component.agentConfigs()[1], false);

      expect(component.agentConfigs().map((c) => c.enabled)).toEqual([true, true, true]);
      expect(notifications.error).toHaveBeenCalledWith('Failed to update agent check.');
    });
  });

  describe('deleteAgentConfig', () => {
    beforeEach(async () => {
      adminService['getConfigurations'].mockReturnValue(of([
        pulseEntry('a1', { type: PulseEntryType.Agent, subType: 'ApplicationInsights' }),
        pulseEntry('a1', { type: PulseEntryType.Agent, subType: 'DevOpsDeployment' }),
        pulseEntry('a1', { type: PulseEntryType.Agent, subType: 'LogAnalyticsWorkspace' }),
      ]));
      createComponent();
      await flushPromises();
    });

    it('should remove only the matching id and subType after confirmation', async () => {
      modal.open.mockReturnValue({ result: Promise.resolve(true) });
      adminService['deleteAgentConfig'].mockReturnValue(of(undefined));

      component.deleteAgentConfig(component.agentConfigs()[1]);
      await flushPromises();

      expect(adminService['deleteAgentConfig']).toHaveBeenCalledWith('a1', 'DevOpsDeployment');
      expect(component.agentConfigs().map((c) => c.subType)).toEqual(['ApplicationInsights', 'LogAnalyticsWorkspace']);
      expect(notifications.success).toHaveBeenCalledWith('Agent configuration deleted.');
    });
  });

  describe('confirmDelete', () => {
    beforeEach(async () => {
      adminService['getConfigurations'].mockReturnValue(of([pulseEntry('p1'), pulseEntry('p2')]));
      createComponent();
      await flushPromises();
    });

    it('should delete the item after confirmation', async () => {
      modal.open.mockReturnValue({ result: Promise.resolve(true) });
      adminService['deletePulseConfig'].mockReturnValue(of(undefined));

      component.deletePulseConfig('p1');
      await flushPromises();

      expect(adminService['deletePulseConfig']).toHaveBeenCalledWith('p1');
      expect(component.pulseConfigs().map((c) => c.id)).toEqual(['p2']);
      expect(notifications.success).toHaveBeenCalledWith('Pulse configuration deleted.');
    });

    it('should not call the API when the dialog is dismissed', async () => {
      modal.open.mockReturnValue({ result: Promise.resolve(false) });

      component.deletePulseConfig('p1');
      await flushPromises();

      expect(adminService['deletePulseConfig']).not.toHaveBeenCalled();
      expect(component.pulseConfigs()).toHaveLength(2);
    });

    it('should notify and keep the item when deletion fails', async () => {
      modal.open.mockReturnValue({ result: Promise.resolve(true) });
      adminService['deletePulseConfig'].mockReturnValue(throwError(() => new Error('fail')));

      component.deletePulseConfig('p1');
      await flushPromises();

      expect(component.pulseConfigs()).toHaveLength(2);
      expect(notifications.error).toHaveBeenCalledWith('Failed to delete pulse configuration.');
    });
  });

  describe('renameUser', () => {
    it('should update the nickname on success', async () => {
      adminService['getUsers'].mockReturnValue(of([user('u1', 'old')]));
      createComponent();
      await flushPromises();

      adminService['renameUser'].mockReturnValue(of(undefined));
      modal.open.mockReturnValue({
        componentInstance: { name: signal(''), group: signal(''), isConfig: false, label: '' },
        result: Promise.resolve({ name: 'new' }),
      });

      component.renameUser(component.users()[0]);
      await flushPromises();

      expect(adminService['renameUser']).toHaveBeenCalledWith('u1', 'new');
      expect(component.users()[0].nickname).toBe('new');
    });
  });
});
