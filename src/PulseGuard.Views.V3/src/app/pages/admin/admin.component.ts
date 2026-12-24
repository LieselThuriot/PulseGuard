import { Component, ChangeDetectionStrategy, signal, WritableSignal, OnInit, computed, NgZone, DestroyRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, catchError, finalize, forkJoin, of } from 'rxjs';
import { NgbNav, NgbNavItem, NgbNavContent, NgbNavOutlet, NgbNavLinkButton, NgbModal } from '@ng-bootstrap/ng-bootstrap';
import { AdminService } from '../../services/admin.service';
import { AuthService } from '../../services/auth.service';
import { PulseEntry, PulseEntryType, WebhookEntry, UserEntry, CredentialEntry, AdminApiKeyEntry } from '../../models/admin.model';
import { SearchInputComponent } from '../../components/search-input/search-input.component';
import { LoadingSpinnerComponent } from '../../components/loading-spinner/loading-spinner.component';
import { ConfirmDialogComponent } from '../../components/confirm-dialog/confirm-dialog.component';
import { RenameDialogComponent } from '../../components/rename-dialog/rename-dialog.component';
import { NotificationService } from '../../services/notification.service';
import { PulseListComponent } from './components/pulse-list/pulse-list.component';
import { AgentListComponent } from './components/agent-list/agent-list.component';
import { WebhookListComponent } from './components/webhook-list/webhook-list.component';
import { UserListComponent } from './components/user-list/user-list.component';
import { CredentialListComponent } from './components/credential-list/credential-list.component';
import { ApiKeyListComponent } from './components/api-key-list/api-key-list.component';
import { SortColumn, SortDir } from './admin-table.util';

export type AdminTab = 'pulse' | 'agents' | 'webhooks' | 'users' | 'credentials' | 'api-keys';

const ADMIN_TAB_CONFIG: Record<AdminTab, { editorPath: string }> = {
  pulse: { editorPath: '/admin/pulse-editor' },
  agents: { editorPath: '/admin/agent-editor' },
  webhooks: { editorPath: '/admin/webhook-editor' },
  users: { editorPath: '/admin/user-editor' },
  credentials: { editorPath: '/admin/credential-editor' },
  'api-keys': { editorPath: '/admin/api-key-editor' },
};

function isAdminTab(value: string): value is AdminTab {
  return Object.prototype.hasOwnProperty.call(ADMIN_TAB_CONFIG, value);
}

@Component({
  selector: 'app-admin',
  imports: [RouterLink, NgbNav, NgbNavItem, NgbNavContent, NgbNavOutlet, NgbNavLinkButton, SearchInputComponent, LoadingSpinnerComponent, PulseListComponent, AgentListComponent, WebhookListComponent, UserListComponent, CredentialListComponent, ApiKeyListComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './admin.component.html',
  styleUrl: './admin.component.css',
})
export class AdminComponent implements OnInit {
  private readonly destroyRef = inject(DestroyRef);

  readonly loading = signal(true);
  readonly activeTab = signal<AdminTab>('pulse');
  readonly searchQuery = signal('');
  readonly showDisabledOnly = signal(false);

  readonly createEditorPath = computed(() => ADMIN_TAB_CONFIG[this.activeTab()].editorPath);
  readonly createEditorParams = computed(() => ({ mode: 'create', tab: this.activeTab() }));

  readonly sortCol = signal<SortColumn>('group');
  readonly sortDir = signal<SortDir>('asc');

  readonly pulseConfigs = signal<PulseEntry[]>([]);
  readonly agentConfigs = signal<PulseEntry[]>([]);
  readonly webhooks = signal<WebhookEntry[]>([]);
  readonly users = signal<UserEntry[]>([]);
  readonly credentials = signal<CredentialEntry[]>([]);
  readonly apiKeys = signal<AdminApiKeyEntry[]>([]);

  private sortByGroupName<T extends { group?: string; name: string }>(list: T[]): T[] {
    const col = this.sortCol();
    const dir = this.sortDir() === 'asc' ? 1 : -1;
    return [...list].sort((a, b) => {
      const ag = (a.group ?? '').toLowerCase();
      const bg = (b.group ?? '').toLowerCase();
      const an = a.name.toLowerCase();
      const bn = b.name.toLowerCase();
      if (col === 'group') {
        const c = ag.localeCompare(bg); return c !== 0 ? c * dir : an.localeCompare(bn);
      }
      const c = an.localeCompare(bn); return c !== 0 ? c * dir : ag.localeCompare(bg);
    });
  }

  private filterEnabled<T extends { group?: string; name: string; enabled?: boolean }>(list: T[]): T[] {
    const q = this.searchQuery().toLowerCase();
    const disabledOnly = this.showDisabledOnly();
    return list.filter((c) => {
      if (disabledOnly && c.enabled) return false;
      if (!q) return true;
      return (c.group ?? '').toLowerCase().includes(q) || c.name.toLowerCase().includes(q);
    });
  }

  readonly filteredPulseConfigs = computed(() => this.sortByGroupName(this.filterEnabled(this.pulseConfigs())));

  readonly filteredAgentConfigs = computed(() => this.sortByGroupName(this.filterEnabled(this.agentConfigs())));

  readonly filteredWebhooks = computed(() => this.sortByGroupName(this.filterEnabled(this.webhooks())));

  readonly filteredUsers = computed(() => {
    const q = this.searchQuery().toLowerCase();
    const list = this.users().filter((u) => {
      if (!q) return true;
      return u.id.toLowerCase().includes(q) || (u.nickname ?? '').toLowerCase().includes(q);
    });
    return [...list].sort((a, b) => a.id.localeCompare(b.id));
  });

  readonly filteredCredentials = computed(() => {
    const q = this.searchQuery().toLowerCase();
    const list = this.credentials().filter((c) => {
      if (!q) return true;
      return c.id.toLowerCase().includes(q);
    });
    return [...list].sort((a, b) => a.id.localeCompare(b.id));
  });

  readonly filteredApiKeys = computed(() => {
    const q = this.searchQuery().toLowerCase();
    return this.apiKeys().filter((key) => key.label.toLowerCase().includes(q));
  });

  private readonly authService = inject(AuthService);
  readonly hasCredentials = this.authService.hasCredentials;
  readonly hasApiKeys = this.authService.hasApiKeys;

  private readonly adminService = inject(AdminService);
  private readonly modal = inject(NgbModal);
  private readonly notifications = inject(NotificationService);
  private readonly zone = inject(NgZone);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  ngOnInit(): void {
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const tab = params.get('tab') ?? 'pulse';
      this.activeTab.set(isAdminTab(tab) ? tab : 'pulse');
    });
    this.loadAll();
  }

  onTabChange(tab: AdminTab): void {
    this.router.navigate(['/admin', tab]);
  }

  onSearchChange(query: string): void {
    this.searchQuery.set(query);
  }

  toggleDisabledFilter(): void {
    this.showDisabledOnly.update((v) => !v);
  }

  sort(col: SortColumn): void {
    if (this.sortCol() === col) {
      this.sortDir.update((d) => d === 'asc' ? 'desc' : 'asc');
    } else {
      this.sortCol.set(col);
      this.sortDir.set('asc');
    }
  }

  // ── Enable toggles ──────────────────────────────────────────────────────────

  togglePulse(config: PulseEntry, enabled: boolean): void {
    this.toggleEnabled(
      this.adminService.togglePulseEnabled(config.id, enabled),
      this.pulseConfigs,
      (item) => item.id === config.id,
      enabled,
      'Failed to update pulse check.',
    );
  }

  toggleAgent(config: PulseEntry, enabled: boolean): void {
    this.toggleEnabled(
      this.adminService.toggleAgentConfig(config.id, config.subType, enabled),
      this.agentConfigs,
      (item) => item.id === config.id && item.subType === config.subType,
      enabled,
      'Failed to update agent check.',
    );
  }

  toggleWebhook(webhook: WebhookEntry, enabled: boolean): void {
    this.toggleEnabled(
      this.adminService.toggleWebhook(webhook.id, enabled),
      this.webhooks,
      (item) => item.id === webhook.id,
      enabled,
      'Failed to update webhook.',
    );
  }

  private toggleEnabled<T extends { enabled?: boolean }>(
    request$: Observable<unknown>,
    target: WritableSignal<T[]>,
    matches: (item: T) => boolean,
    enabled: boolean,
    errorMessage: string,
  ): void {
    request$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => target.update((list) => list.map((item) => matches(item) ? { ...item, enabled } : item)),
      error: () => this.notifications.error(errorMessage),
    });
  }

  // ── Rename ──────────────────────────────────────────────────────────────────

  renameConfig(config: PulseEntry): void {
    const ref = this.modal.open(RenameDialogComponent);
    ref.componentInstance.isConfig = true;
    ref.componentInstance.label = config.type === PulseEntryType.Normal ? 'Pulse Check' : 'Agent Check';
    ref.componentInstance.group.set(config.group ?? '');
    ref.componentInstance.name.set(config.name);
    ref.result.then((result) => this.zone.run(() => {
      this.adminService.renameConfig(config.id, result).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: () => {
          const update = (list: PulseEntry[]) =>
            list.map((c) => c.id === config.id ? { ...c, group: result.group ?? c.group, name: result.name } : c);
          if (config.type === PulseEntryType.Normal) {
            this.pulseConfigs.update(update);
          } else {
            this.agentConfigs.update(update);
          }
          this.notifications.success('Renamed successfully.');
        },
        error: () => this.notifications.error('Failed to rename.'),
      });
    })).catch(() => {});
  }

  renameUser(user: UserEntry): void {
    const ref = this.modal.open(RenameDialogComponent);
    ref.componentInstance.isConfig = false;
    ref.componentInstance.label = 'User';
    ref.componentInstance.name.set(user.nickname ?? '');
    ref.result.then((result) => this.zone.run(() => {
      this.adminService.renameUser(user.id, result.name).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: () => {
          this.users.update((list) => list.map((u) => u.id === user.id ? { ...u, nickname: result.name } : u));
          this.notifications.success('User renamed successfully.');
        },
        error: () => this.notifications.error('Failed to rename user.'),
      });
    })).catch(() => {});
  }

  // ── Delete ──────────────────────────────────────────────────────────────────

  deletePulseConfig(id: string): void {
    this.confirmDelete(
      () => this.adminService.deletePulseConfig(id),
      this.pulseConfigs,
      (item) => item.id === id,
      'Pulse configuration deleted.',
      'Failed to delete pulse configuration.',
    );
  }

  deleteAgentConfig(config: PulseEntry): void {
    this.confirmDelete(
      () => this.adminService.deleteAgentConfig(config.id, config.subType),
      this.agentConfigs,
      (item) => item.id === config.id && item.subType === config.subType,
      'Agent configuration deleted.',
      'Failed to delete agent configuration.',
    );
  }

  deleteWebhook(id: string): void {
    this.confirmDelete(
      () => this.adminService.deleteWebhook(id),
      this.webhooks,
      (item) => item.id === id,
      'Webhook deleted.',
      'Failed to delete webhook.',
    );
  }

  deleteUser(id: string): void {
    this.confirmDelete(
      () => this.adminService.deleteUser(id),
      this.users,
      (item) => item.id === id,
      'User deleted.',
      'Failed to delete user.',
    );
  }

  deleteCredential(cred: CredentialEntry): void {
    this.confirmDelete(
      () => this.adminService.deleteCredential(cred),
      this.credentials,
      (item) => item.id === cred.id,
      'Credential deleted.',
      'Failed to delete credential.',
    );
  }

  deleteApiKey(apiKey: AdminApiKeyEntry): void {
    this.confirmDelete(
      () => this.adminService.deleteAdminApiKey(apiKey.id),
      this.apiKeys,
      (item) => item.id === apiKey.id,
      'API key revoked.',
      'Failed to revoke API key.',
    );
  }

  private confirmDelete<T>(
    requestFactory: () => Observable<unknown>,
    target: WritableSignal<T[]>,
    matches: (item: T) => boolean,
    successMessage: string,
    errorMessage: string,
  ): void {
    const ref = this.modal.open(ConfirmDialogComponent);
    ref.result.then((confirmed) => {
      if (confirmed) {
        requestFactory().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
          next: () => {
            target.update((list) => list.filter((item) => !matches(item)));
            this.notifications.success(successMessage);
          },
          error: () => this.notifications.error(errorMessage),
        });
      }
    }).catch(() => {});
  }

  private loadAll(): void {
    this.loading.set(true);
    forkJoin({
      configurations: this.adminService.getConfigurations().pipe(catchError(() => of([] as PulseEntry[]))),
      webhooks: this.adminService.getWebhooks().pipe(catchError(() => of([] as WebhookEntry[]))),
      users: this.adminService.getUsers().pipe(catchError(() => of([] as UserEntry[]))),
      credentials: this.hasCredentials()
        ? this.adminService.getCredentials().pipe(catchError(() => of([] as CredentialEntry[])))
        : of(null),
      apiKeys: this.hasApiKeys()
        ? this.adminService.getAdminApiKeys().pipe(
            catchError(() => {
              this.notifications.error('Failed to load API keys.');
              return of([] as AdminApiKeyEntry[]);
            }),
          )
        : of(null),
    })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe((result) => {
        this.pulseConfigs.set(result.configurations.filter((c) => c.type === PulseEntryType.Normal));
        this.agentConfigs.set(result.configurations.filter((c) => c.type === PulseEntryType.Agent));
        this.webhooks.set(result.webhooks);
        this.users.set(result.users);
        if (result.credentials !== null) {
          this.credentials.set(result.credentials);
        }
        if (result.apiKeys !== null) {
          this.apiKeys.set(result.apiKeys);
        }
      });
  }
}
