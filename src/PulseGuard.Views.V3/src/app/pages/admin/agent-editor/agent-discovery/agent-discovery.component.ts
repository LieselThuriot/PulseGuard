import { NgTemplateOutlet } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { Subscription } from 'rxjs';
import {
  AgentCheckType,
  AzureSubscriptionOption,
  AzureWebAppOption,
  CredentialOverview,
  DevOpsOption,
  DevOpsReleaseDefinitionOption,
  LogAnalyticsWorkspaceOption,
  PulseAgentConfiguration,
} from '../../../../models/admin.model';
import { AdminService } from '../../../../services/admin.service';

const DISCOVERABLE_TYPES = new Set<AgentCheckType>([
  AgentCheckType.LogAnalyticsWorkspace,
  AgentCheckType.WebAppDeployment,
  AgentCheckType.DevOpsDeployment,
  AgentCheckType.DevOpsRelease,
]);

function hasAuthorizationHeader(headers: Record<string, string> | undefined): boolean {
  if (!headers) {
    return false;
  }
  return Object.entries(headers).some(
    ([key, value]) => key.trim().toLowerCase() === 'authorization' && value.trim().length > 0,
  );
}

@Component({
  selector: 'app-agent-discovery',
  imports: [NgTemplateOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './agent-discovery.component.html',
  styleUrl: './agent-discovery.component.css',
})
export class AgentDiscoveryComponent {
  readonly AgentCheckType = AgentCheckType;

  readonly agentType = input.required<AgentCheckType>();
  readonly embedded = input(false);
  readonly organization = input<string | undefined>('');
  readonly project = input<string | undefined>('');
  readonly workspaceId = input<string | undefined>('');
  readonly subscriptionId = input<string | undefined>('');
  readonly credential = input<CredentialOverview | undefined>(undefined);
  readonly headers = input<Record<string, string> | undefined>(undefined);

  readonly fieldsSelected = output<Partial<PulseAgentConfiguration>>();

  readonly collapsed = signal(false);
  readonly errorMessage = signal<string | null>(null);

  // Azure shared state
  readonly loadingSubscriptions = signal(false);
  readonly subscriptions = signal<AzureSubscriptionOption[]>([]);
  readonly subscriptionsLoaded = signal(false);
  readonly selectedSubscriptionId = signal('');

  // Log Analytics Workspace state
  readonly loadingWorkspaces = signal(false);
  readonly workspaces = signal<LogAnalyticsWorkspaceOption[]>([]);
  readonly workspacesLoaded = signal(false);
  readonly selectedWorkspaceId = signal('');

  readonly loadingApplications = signal(false);
  readonly applications = signal<string[]>([]);
  readonly appsLoaded = signal(false);
  readonly selectedApplication = signal('');

  // Web App Deployment state
  readonly loadingWebApps = signal(false);
  readonly webApps = signal<AzureWebAppOption[]>([]);
  readonly webAppsLoaded = signal(false);
  readonly selectedResourceGroup = signal('');
  readonly selectedWebAppKey = signal('');

  readonly resourceGroups = computed(() =>
    Array.from(new Set(this.webApps().map((app) => app.resourceGroup))).sort((a, b) =>
      a.localeCompare(b),
    ),
  );

  readonly filteredWebApps = computed(() => {
    const rg = this.selectedResourceGroup();
    const apps = this.webApps();
    return rg ? apps.filter((app) => app.resourceGroup === rg) : apps;
  });

  // Azure DevOps state
  readonly loadingDevOpsOrgs = signal(false);
  readonly devOpsOrgs = signal<string[]>([]);
  readonly devOpsOrgsLoaded = signal(false);
  readonly selectedDevOpsOrg = signal('');

  readonly loadingDevOpsProjects = signal(false);
  readonly devOpsProjects = signal<string[]>([]);
  readonly devOpsProjectsLoaded = signal(false);
  readonly selectedDevOpsProject = signal('');

  readonly loadingDevOps = signal(false);
  readonly devOpsEnvironments = signal<DevOpsOption[]>([]);
  readonly devOpsBuildDefinitions = signal<DevOpsOption[]>([]);
  readonly devOpsDeploymentsLoaded = signal(false);
  readonly selectedEnvironmentId = signal('');
  readonly selectedBuildDefinitionId = signal('');

  readonly devOpsReleaseDefinitions = signal<DevOpsReleaseDefinitionOption[]>([]);
  readonly devOpsReleasesLoaded = signal(false);
  readonly selectedReleaseDefinitionId = signal('');
  readonly selectedStage = signal('');

  readonly selectedReleaseStages = computed(() => {
    const id = Number(this.selectedReleaseDefinitionId());
    if (!id) {
      return [];
    }
    return this.devOpsReleaseDefinitions().find((def) => def.id === id)?.stages ?? [];
  });

  // Type & precondition computeds
  readonly isDiscoverable = computed(() => DISCOVERABLE_TYPES.has(this.agentType()));
  readonly isDevOpsType = computed(
    () =>
      this.agentType() === AgentCheckType.DevOpsDeployment ||
      this.agentType() === AgentCheckType.DevOpsRelease,
  );
  readonly headerTitle = computed(() =>
    this.isDevOpsType() ? 'Discover from Azure DevOps' : 'Discover from Azure',
  );
  readonly badgeIcon = computed(() =>
    this.isDevOpsType() ? 'bi-git' : 'bi-cloud',
  );
  readonly badgeLabel = computed(() =>
    this.isDevOpsType() ? 'Azure DevOps' : 'Azure',
  );

  readonly trimmedWorkspaceId = computed(() => (this.workspaceId() ?? '').trim());
  readonly trimmedSubscriptionId = computed(() => (this.subscriptionId() ?? '').trim());
  readonly trimmedOrg = computed(() => (this.organization() ?? '').trim());
  readonly trimmedProject = computed(() => (this.project() ?? '').trim());
  readonly hasDevOpsAuth = computed(
    () => Boolean(this.credential()) || hasAuthorizationHeader(this.headers()),
  );
  readonly canLoadDevOps = computed(
    () => Boolean(this.trimmedOrg() && this.trimmedProject()),
  );

  private readonly adminService = inject(AdminService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly activeSubs = new Map<string, Subscription>();
  private lastDevOpsOrg = '';
  private lastDevOpsProject = '';

  constructor() {
    effect(() => {
      this.agentType();
      this.resetTransientState();
    });

    effect(() => {
      this.credential();
      this.headers();
      if (untracked(() => this.isDevOpsType())) {
        this.resetDevOpsState();
      }
    });

    effect(() => {
      const org = this.trimmedOrg();
      if (org === this.lastDevOpsOrg) {
        return;
      }
      this.lastDevOpsOrg = org;
      if (!untracked(() => this.isDevOpsType())) {
        return;
      }
      const selected = untracked(() => this.selectedDevOpsOrg());
      if (!org || org !== selected) {
        const knownOrgs = untracked(() => this.devOpsOrgs());
        this.selectedDevOpsOrg.set(org && knownOrgs.includes(org) ? org : '');
        this.resetDevOpsProjectsAndPipelines();
        this.errorMessage.set(null);
      }
    });

    effect(() => {
      const project = this.trimmedProject();
      if (project === this.lastDevOpsProject) {
        return;
      }
      this.lastDevOpsProject = project;
      if (!untracked(() => this.isDevOpsType())) {
        return;
      }
      const selected = untracked(() => this.selectedDevOpsProject());
      if (!project || project !== selected) {
        const knownProjects = untracked(() => this.devOpsProjects());
        this.selectedDevOpsProject.set(project && knownProjects.includes(project) ? project : '');
        this.resetDevOpsPipelinesState();
      }
    });

    this.destroyRef.onDestroy(() => this.cancelAllRequests());
  }

  toggleCollapsed(): void {
    this.collapsed.update((value) => !value);
  }

  dismissError(): void {
    this.errorMessage.set(null);
  }

  loadSubscriptions(): void {
    this.errorMessage.set(null);
    this.loadingSubscriptions.set(true);
    this.cancelSlot('subscriptions');

    const sub = this.adminService.getAzureSubscriptions().subscribe({
      next: (items) => {
        this.subscriptions.set(items);
        this.subscriptionsLoaded.set(true);
        this.loadingSubscriptions.set(false);
        this.activeSubs.delete('subscriptions');
      },
      error: (err: unknown) => {
        this.loadingSubscriptions.set(false);
        this.activeSubs.delete('subscriptions');
        this.errorMessage.set(
          this.extractErrorMessage(err, 'Failed to load Azure subscriptions.'),
        );
      },
    });
    this.trackSlot('subscriptions', sub);
  }

  onSubscriptionSelected(event: Event): void {
    const subId = this.readSelectValue(event);
    this.selectedSubscriptionId.set(subId);
    this.errorMessage.set(null);

    if (this.agentType() === AgentCheckType.LogAnalyticsWorkspace) {
      this.cancelSlot('workspaces');
      this.cancelSlot('apps');
      this.loadingWorkspaces.set(false);
      this.loadingApplications.set(false);
      this.workspaces.set([]);
      this.workspacesLoaded.set(false);
      this.selectedWorkspaceId.set('');
      this.applications.set([]);
      this.appsLoaded.set(false);
      this.selectedApplication.set('');

      if (subId) {
        this.loadWorkspaces(subId);
      }
    } else if (this.agentType() === AgentCheckType.WebAppDeployment) {
      this.cancelSlot('webapps');
      this.loadingWebApps.set(false);
      this.webApps.set([]);
      this.webAppsLoaded.set(false);
      this.selectedResourceGroup.set('');
      this.selectedWebAppKey.set('');

      if (subId) {
        this.fieldsSelected.emit({
          subscriptionId: subId,
          location: '',
          applicationName: undefined,
        });
        this.loadWebApps(subId);
      }
    }
  }

  onWorkspaceSelected(event: Event): void {
    const wsId = this.readSelectValue(event);
    this.selectedWorkspaceId.set(wsId);
    this.cancelSlot('apps');
    this.loadingApplications.set(false);
    this.applications.set([]);
    this.appsLoaded.set(false);
    this.selectedApplication.set('');
    this.errorMessage.set(null);

    if (!wsId) {
      return;
    }

    this.fieldsSelected.emit({ location: wsId, applicationName: undefined });
    this.loadWorkspaceApplications(wsId);
  }

  loadAppsForCurrentWorkspace(): void {
    const wsId = this.trimmedWorkspaceId();
    if (!wsId) {
      return;
    }
    this.selectedWorkspaceId.set(wsId);
    this.loadWorkspaceApplications(wsId);
  }

  onApplicationSelected(event: Event): void {
    const app = this.readSelectValue(event);
    this.selectedApplication.set(app);
    if (app) {
      this.fieldsSelected.emit({ applicationName: app });
    }
  }

  loadWebAppsForCurrentSubscription(): void {
    const subId = this.trimmedSubscriptionId();
    if (!subId) {
      return;
    }
    this.selectedSubscriptionId.set(subId);
    this.loadWebApps(subId);
  }

  onResourceGroupFilterChanged(event: Event): void {
    this.selectedResourceGroup.set(this.readSelectValue(event));
    this.selectedWebAppKey.set('');
  }

  onWebAppSelected(event: Event): void {
    const key = this.readSelectValue(event);
    this.selectedWebAppKey.set(key);
    if (!key) {
      return;
    }

    const app = this.filteredWebApps().find((item) => this.webAppKey(item) === key);
    if (app) {
      this.fieldsSelected.emit({
        subscriptionId: app.subscriptionId,
        location: app.resourceGroup,
        applicationName: app.name,
      });
    }
  }

  webAppKey(app: AzureWebAppOption): string {
    return `${app.resourceGroup}::${app.name}`;
  }

  loadDevOpsOrganizations(): void {
    this.errorMessage.set(null);
    this.loadingDevOpsOrgs.set(true);
    this.cancelSlot('devops-orgs');

    const sub = this.adminService
      .discoverDevOpsOrganizations({
        credential: this.credential(),
        headers: this.headers(),
      })
      .subscribe({
        next: (orgs) => {
          const list = orgs ?? [];
          this.devOpsOrgs.set(list);
          this.devOpsOrgsLoaded.set(true);
          const currentOrg = this.selectedDevOpsOrg() || this.trimmedOrg();
          this.selectedDevOpsOrg.set(currentOrg && list.includes(currentOrg) ? currentOrg : '');
          this.loadingDevOpsOrgs.set(false);
          this.activeSubs.delete('devops-orgs');
        },
        error: (err: unknown) => {
          this.loadingDevOpsOrgs.set(false);
          this.activeSubs.delete('devops-orgs');
          this.errorMessage.set(
            this.extractErrorMessage(err, 'Failed to load Azure DevOps organizations.'),
          );
        },
      });
    this.trackSlot('devops-orgs', sub);
  }

  onDevOpsOrgSelected(event: Event): void {
    const org = this.readSelectValue(event);
    this.selectedDevOpsOrg.set(org);
    this.errorMessage.set(null);
    this.resetDevOpsProjectsAndPipelines();

    if (!org) {
      return;
    }

    if (this.agentType() === AgentCheckType.DevOpsDeployment) {
      this.fieldsSelected.emit({
        location: org,
        applicationName: '',
        subscriptionId: undefined,
        buildDefinitionId: undefined,
      });
    } else if (this.agentType() === AgentCheckType.DevOpsRelease) {
      this.fieldsSelected.emit({
        location: org,
        applicationName: '',
        subscriptionId: undefined,
        stageName: undefined,
      });
    }

    if (this.hasDevOpsAuth()) {
      this.loadDevOpsProjects(org);
    }
  }

  loadDevOpsProjects(organizationOverride?: string): void {
    const org = (organizationOverride ?? this.trimmedOrg()).trim();
    if (!org) {
      return;
    }

    this.errorMessage.set(null);
    this.loadingDevOpsProjects.set(true);
    this.devOpsProjects.set([]);
    this.devOpsProjectsLoaded.set(false);
    this.selectedDevOpsProject.set('');
    this.cancelSlot('devops-projects');
    this.resetDevOpsPipelinesState();

    const sub = this.adminService
      .discoverDevOpsProjects({
        organization: org,
        credential: this.credential(),
        headers: this.headers(),
      })
      .subscribe({
        next: (projects) => {
          const list = projects ?? [];
          this.devOpsProjects.set(list);
          this.devOpsProjectsLoaded.set(true);
          const currentProject = this.trimmedProject();
          this.selectedDevOpsProject.set(
            !organizationOverride && currentProject && list.includes(currentProject)
              ? currentProject
              : '',
          );
          this.loadingDevOpsProjects.set(false);
          this.activeSubs.delete('devops-projects');
        },
        error: (err: unknown) => {
          this.loadingDevOpsProjects.set(false);
          this.activeSubs.delete('devops-projects');
          this.errorMessage.set(
            this.extractErrorMessage(err, 'Failed to load Azure DevOps projects.'),
          );
        },
      });
    this.trackSlot('devops-projects', sub);
  }

  onDevOpsProjectSelected(event: Event): void {
    const project = this.readSelectValue(event);
    this.selectedDevOpsProject.set(project);
    this.errorMessage.set(null);
    this.resetDevOpsPipelinesState();

    if (!project) {
      return;
    }

    const org = this.selectedDevOpsOrg() || this.trimmedOrg();
    if (this.agentType() === AgentCheckType.DevOpsDeployment) {
      this.fieldsSelected.emit({
        applicationName: project,
        subscriptionId: undefined,
        buildDefinitionId: undefined,
      });
      if (this.hasDevOpsAuth() && org) {
        this.loadDevOpsDeployments(org, project);
      }
    } else if (this.agentType() === AgentCheckType.DevOpsRelease) {
      this.fieldsSelected.emit({
        applicationName: project,
        subscriptionId: undefined,
        stageName: undefined,
      });
      if (this.hasDevOpsAuth() && org) {
        this.loadDevOpsReleases(org, project);
      }
    }
  }

  loadDevOpsDeployments(organizationOverride?: string, projectOverride?: string): void {
    const org = (organizationOverride ?? this.trimmedOrg()).trim();
    const project = (projectOverride ?? this.trimmedProject()).trim();
    if (!org || !project) {
      return;
    }

    this.errorMessage.set(null);
    this.loadingDevOps.set(true);
    this.selectedEnvironmentId.set('');
    this.selectedBuildDefinitionId.set('');
    this.cancelSlot('devops');

    const sub = this.adminService
      .discoverDevOpsDeployments({
        organization: org,
        project,
        credential: this.credential(),
        headers: this.headers(),
      })
      .subscribe({
        next: (result) => {
          this.devOpsEnvironments.set(result.environments ?? []);
          this.devOpsBuildDefinitions.set(result.buildDefinitions ?? []);
          this.devOpsDeploymentsLoaded.set(true);
          this.loadingDevOps.set(false);
          this.activeSubs.delete('devops');
        },
        error: (err: unknown) => {
          this.loadingDevOps.set(false);
          this.activeSubs.delete('devops');
          this.errorMessage.set(
            this.extractErrorMessage(
              err,
              'Failed to load Azure DevOps environments and build pipelines.',
            ),
          );
        },
      });
    this.trackSlot('devops', sub);
  }

  onEnvironmentSelected(event: Event): void {
    const value = this.readSelectValue(event);
    this.selectedEnvironmentId.set(value);
    if (value) {
      this.fieldsSelected.emit({ subscriptionId: value });
    }
  }

  onBuildDefinitionSelected(event: Event): void {
    const value = this.readSelectValue(event);
    this.selectedBuildDefinitionId.set(value);
    if (value) {
      this.fieldsSelected.emit({ buildDefinitionId: Number(value) });
    }
  }

  loadDevOpsReleases(organizationOverride?: string, projectOverride?: string): void {
    const org = (organizationOverride ?? this.trimmedOrg()).trim();
    const project = (projectOverride ?? this.trimmedProject()).trim();
    if (!org || !project) {
      return;
    }

    this.errorMessage.set(null);
    this.loadingDevOps.set(true);
    this.selectedReleaseDefinitionId.set('');
    this.selectedStage.set('');
    this.cancelSlot('devops');

    const sub = this.adminService
      .discoverDevOpsReleases({
        organization: org,
        project,
        credential: this.credential(),
        headers: this.headers(),
      })
      .subscribe({
        next: (result) => {
          this.devOpsReleaseDefinitions.set(result.releaseDefinitions ?? []);
          this.devOpsReleasesLoaded.set(true);
          this.loadingDevOps.set(false);
          this.activeSubs.delete('devops');
        },
        error: (err: unknown) => {
          this.loadingDevOps.set(false);
          this.activeSubs.delete('devops');
          this.errorMessage.set(
            this.extractErrorMessage(err, 'Failed to load Azure DevOps release pipelines.'),
          );
        },
      });
    this.trackSlot('devops', sub);
  }

  onReleaseDefinitionSelected(event: Event): void {
    const value = this.readSelectValue(event);
    this.selectedReleaseDefinitionId.set(value);
    this.selectedStage.set('');
    if (value) {
      this.fieldsSelected.emit({ subscriptionId: value, stageName: undefined });
    }
  }

  onStageSelected(event: Event): void {
    const value = this.readSelectValue(event);
    this.selectedStage.set(value);
    if (value) {
      this.fieldsSelected.emit({ stageName: value });
    }
  }

  private loadWorkspaces(subscriptionId: string): void {
    this.errorMessage.set(null);
    this.loadingWorkspaces.set(true);
    this.cancelSlot('workspaces');
    this.cancelSlot('apps');
    this.loadingApplications.set(false);

    const sub = this.adminService.getLogAnalyticsWorkspaces(subscriptionId).subscribe({
      next: (items) => {
        this.workspaces.set(items);
        this.workspacesLoaded.set(true);
        this.loadingWorkspaces.set(false);
        this.activeSubs.delete('workspaces');
      },
      error: (err: unknown) => {
        this.loadingWorkspaces.set(false);
        this.activeSubs.delete('workspaces');
        this.errorMessage.set(
          this.extractErrorMessage(err, 'Failed to load Log Analytics workspaces.'),
        );
      },
    });
    this.trackSlot('workspaces', sub);
  }

  private loadWorkspaceApplications(workspaceId: string): void {
    this.errorMessage.set(null);
    this.loadingApplications.set(true);
    this.applications.set([]);
    this.appsLoaded.set(false);
    this.selectedApplication.set('');
    this.cancelSlot('apps');

    const sub = this.adminService.getWorkspaceApplications(workspaceId).subscribe({
      next: (apps) => {
        this.applications.set(apps);
        this.appsLoaded.set(true);
        this.loadingApplications.set(false);
        this.activeSubs.delete('apps');
      },
      error: (err: unknown) => {
        this.loadingApplications.set(false);
        this.activeSubs.delete('apps');
        this.errorMessage.set(
          this.extractErrorMessage(err, 'Failed to load workspace applications.'),
        );
      },
    });
    this.trackSlot('apps', sub);
  }

  private loadWebApps(subscriptionId: string): void {
    this.errorMessage.set(null);
    this.loadingWebApps.set(true);
    this.webApps.set([]);
    this.webAppsLoaded.set(false);
    this.selectedResourceGroup.set('');
    this.selectedWebAppKey.set('');
    this.cancelSlot('webapps');

    const sub = this.adminService.getAzureWebApps(subscriptionId).subscribe({
      next: (apps) => {
        this.webApps.set(apps);
        this.webAppsLoaded.set(true);
        this.loadingWebApps.set(false);
        this.activeSubs.delete('webapps');
      },
      error: (err: unknown) => {
        this.loadingWebApps.set(false);
        this.activeSubs.delete('webapps');
        this.errorMessage.set(this.extractErrorMessage(err, 'Failed to load Azure Web Apps.'));
      },
    });
    this.trackSlot('webapps', sub);
  }

  private resetTransientState(): void {
    this.cancelAllRequests();
    this.errorMessage.set(null);

    this.loadingSubscriptions.set(false);
    this.selectedSubscriptionId.set('');

    this.loadingWorkspaces.set(false);
    this.workspaces.set([]);
    this.workspacesLoaded.set(false);
    this.selectedWorkspaceId.set('');

    this.loadingApplications.set(false);
    this.applications.set([]);
    this.appsLoaded.set(false);
    this.selectedApplication.set('');

    this.loadingWebApps.set(false);
    this.webApps.set([]);
    this.webAppsLoaded.set(false);
    this.selectedResourceGroup.set('');
    this.selectedWebAppKey.set('');

    this.resetDevOpsState();
  }

  private resetDevOpsState(): void {
    this.cancelSlot('devops-orgs');
    this.loadingDevOpsOrgs.set(false);
    this.devOpsOrgs.set([]);
    this.devOpsOrgsLoaded.set(false);
    this.selectedDevOpsOrg.set('');
    this.resetDevOpsProjectsAndPipelines();
    this.errorMessage.set(null);
  }

  private resetDevOpsProjectsAndPipelines(): void {
    this.cancelSlot('devops-projects');
    this.loadingDevOpsProjects.set(false);
    this.devOpsProjects.set([]);
    this.devOpsProjectsLoaded.set(false);
    this.selectedDevOpsProject.set('');
    this.resetDevOpsPipelinesState();
  }

  private resetDevOpsPipelinesState(): void {
    this.cancelSlot('devops');
    this.loadingDevOps.set(false);
    this.devOpsEnvironments.set([]);
    this.devOpsBuildDefinitions.set([]);
    this.devOpsDeploymentsLoaded.set(false);
    this.selectedEnvironmentId.set('');
    this.selectedBuildDefinitionId.set('');

    this.devOpsReleaseDefinitions.set([]);
    this.devOpsReleasesLoaded.set(false);
    this.selectedReleaseDefinitionId.set('');
    this.selectedStage.set('');
  }

  private cancelSlot(key: string): void {
    this.activeSubs.get(key)?.unsubscribe();
    this.activeSubs.delete(key);
  }

  private trackSlot(key: string, sub: Subscription): void {
    if (!sub.closed) {
      this.activeSubs.set(key, sub);
    }
  }

  private cancelAllRequests(): void {
    for (const sub of this.activeSubs.values()) {
      sub.unsubscribe();
    }
    this.activeSubs.clear();
  }

  private readSelectValue(event: Event): string {
    return (event.target as HTMLSelectElement).value;
  }

  private extractErrorMessage(err: unknown, fallback: string): string {
    if (err instanceof HttpErrorResponse) {
      if (typeof err.error === 'string' && err.error.trim()) {
        return err.error.trim();
      }
      if (err.error && typeof err.error === 'object' && 'message' in err.error) {
        const msg = (err.error as { message?: unknown }).message;
        if (typeof msg === 'string' && msg.trim()) {
          return msg.trim();
        }
      }
      if (err.status === 0) {
        return 'Unable to reach the server. Please check your connection.';
      }
      if (err.message) {
        return err.message;
      }
    }
    return fallback;
  }
}
