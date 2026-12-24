import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  PulseEntry, PulseConfiguration, PulseAgentConfiguration,
  WebhookEntry, Webhook, UserEntry, CredentialEntry, CredentialOverview,
  OAuth2CredentialForm, BasicCredentialForm, ApiKeyCredentialForm,
  AdminApiKeyEntry, ApiKeyCreationRequest, ApiKeyCreatedResponse,
  AzureSubscriptionOption, LogAnalyticsWorkspaceOption, AzureWebAppOption,
  DevOpsOrganizationDiscoveryRequest, DevOpsProjectsDiscoveryRequest,
  DevOpsDiscoveryRequest, DevOpsDeploymentDiscoveryResult, DevOpsReleaseDiscoveryResult,
} from '../models/admin.model';

@Injectable({ providedIn: 'root' })
export class AdminService {
  private readonly http = inject(HttpClient);

  // Configurations
  getConfigurations(): Observable<PulseEntry[]> {
    return this.http.get<PulseEntry[]>('api/1.0/admin/configurations');
  }

  getPulseConfig(id: string): Observable<PulseConfiguration> {
    return this.http.get<PulseConfiguration>(`api/1.0/admin/configurations/pulse/${encodeURIComponent(id)}`);
  }

  createPulseConfig(config: Partial<PulseConfiguration>): Observable<void> {
    return this.http.post<void>('api/1.0/admin/configurations/pulse', config);
  }

  updatePulseConfig(id: string, config: Partial<PulseConfiguration>): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/configurations/pulse/${encodeURIComponent(id)}`, config);
  }

  deletePulseConfig(id: string): Observable<void> {
    return this.http.delete<void>(`api/1.0/admin/configurations/pulse/${encodeURIComponent(id)}`);
  }

  getAgentConfig(id: string, type: string): Observable<PulseAgentConfiguration> {
    return this.http.get<PulseAgentConfiguration>(`api/1.0/admin/configurations/agent/${encodeURIComponent(id)}/${encodeURIComponent(type)}`);
  }

  createAgentConfig(id: string, type: string, config: Partial<PulseAgentConfiguration>): Observable<void> {
    return this.http.post<void>(`api/1.0/admin/configurations/agent/${encodeURIComponent(id)}/${encodeURIComponent(type)}`, config);
  }

  updateAgentConfig(id: string, type: string, config: Partial<PulseAgentConfiguration>): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/configurations/agent/${encodeURIComponent(id)}/${encodeURIComponent(type)}`, config);
  }

  deleteAgentConfig(id: string, type: string): Observable<void> {
    return this.http.delete<void>(`api/1.0/admin/configurations/agent/${encodeURIComponent(id)}/${encodeURIComponent(type)}`);
  }

  toggleAgentConfig(id: string, subType: string, enabled: boolean): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/configurations/agent/${encodeURIComponent(id)}/${encodeURIComponent(subType)}/${enabled}`, null);
  }

  togglePulseEnabled(id: string, enabled: boolean): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/configurations/pulse/${encodeURIComponent(id)}/${enabled}`, null);
  }

  renameConfig(id: string, body: { name?: string; group?: string }): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/configurations/${encodeURIComponent(id)}/name`, body);
  }

  // Webhooks
  getWebhooks(): Observable<WebhookEntry[]> {
    return this.http.get<WebhookEntry[]>('api/1.0/admin/webhooks');
  }

  getWebhook(id: string): Observable<Webhook> {
    return this.http.get<Webhook>(`api/1.0/admin/webhooks/${encodeURIComponent(id)}`);
  }

  createWebhook(webhook: Partial<Webhook>): Observable<void> {
    return this.http.post<void>('api/1.0/admin/webhooks', webhook);
  }

  updateWebhook(id: string, webhook: Partial<Webhook>): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/webhooks/${encodeURIComponent(id)}`, webhook);
  }

  toggleWebhook(id: string, enabled: boolean): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/webhooks/${encodeURIComponent(id)}/${enabled}`, null);
  }

  deleteWebhook(id: string): Observable<void> {
    return this.http.delete<void>(`api/1.0/admin/webhooks/${encodeURIComponent(id)}`);
  }

  // Users
  getUsers(): Observable<UserEntry[]> {
    return this.http.get<UserEntry[]>('api/1.0/admin/users');
  }

  getUser(id: string): Observable<UserEntry> {
    return this.http.get<UserEntry>(`api/1.0/admin/users/${encodeURIComponent(id)}`);
  }

  createUser(id: string, user: { nickname?: string; roles: string[] }): Observable<void> {
    return this.http.post<void>(`api/1.0/admin/users/${encodeURIComponent(id)}`, user);
  }

  updateUser(id: string, user: { nickname?: string; roles: string[] }): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/users/${encodeURIComponent(id)}`, user);
  }

  renameUser(id: string, nickname: string): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/users/${encodeURIComponent(id)}/name`, { nickname });
  }

  deleteUser(id: string): Observable<void> {
    return this.http.delete<void>(`api/1.0/admin/users/${encodeURIComponent(id)}`);
  }

  // Credentials
  getCredentialIds(): Observable<CredentialOverview[]> {
    return this.http.get<CredentialOverview[]>('api/1.0/admin/credentials/ids');
  }

  getCredentials(): Observable<CredentialEntry[]> {
    return this.http.get<CredentialEntry[]>('api/1.0/admin/credentials');
  }

  createOAuth2(id: string, cred: OAuth2CredentialForm): Observable<void> {
    return this.http.post<void>(`api/1.0/admin/credentials/oauth2/${encodeURIComponent(id)}`, cred);
  }

  updateOAuth2(id: string, cred: OAuth2CredentialForm): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/credentials/oauth2/${encodeURIComponent(id)}`, cred);
  }

  deleteOAuth2(id: string): Observable<void> {
    return this.http.delete<void>(`api/1.0/admin/credentials/oauth2/${encodeURIComponent(id)}`);
  }

  createBasic(id: string, cred: BasicCredentialForm): Observable<void> {
    return this.http.post<void>(`api/1.0/admin/credentials/basic/${encodeURIComponent(id)}`, cred);
  }

  updateBasic(id: string, cred: BasicCredentialForm): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/credentials/basic/${encodeURIComponent(id)}`, cred);
  }

  deleteBasic(id: string): Observable<void> {
    return this.http.delete<void>(`api/1.0/admin/credentials/basic/${encodeURIComponent(id)}`);
  }

  createApiKey(id: string, cred: ApiKeyCredentialForm): Observable<void> {
    return this.http.post<void>(`api/1.0/admin/credentials/apikey/${encodeURIComponent(id)}`, cred);
  }

  updateApiKey(id: string, cred: ApiKeyCredentialForm): Observable<void> {
    return this.http.put<void>(`api/1.0/admin/credentials/apikey/${encodeURIComponent(id)}`, cred);
  }

  deleteApiKey(id: string): Observable<void> {
    return this.http.delete<void>(`api/1.0/admin/credentials/apikey/${encodeURIComponent(id)}`);
  }

  deleteCredential(cred: CredentialEntry): Observable<void> {
    switch (cred.$type) {
      case 'OAuth2': return this.deleteOAuth2(cred.id);
      case 'Basic':  return this.deleteBasic(cred.id);
      case 'ApiKey': return this.deleteApiKey(cred.id);
    }
  }

  // API keys used to authenticate to PulseGuard
  getAdminApiKeys(): Observable<AdminApiKeyEntry[]> {
    return this.http.get<AdminApiKeyEntry[]>('api/1.0/admin/api-keys');
  }

  createAdminApiKey(request: ApiKeyCreationRequest): Observable<ApiKeyCreatedResponse> {
    return this.http.post<ApiKeyCreatedResponse>('api/1.0/admin/api-keys', request);
  }

  deleteAdminApiKey(id: string): Observable<void> {
    return this.http.delete<void>(`api/1.0/admin/api-keys/${encodeURIComponent(id)}`);
  }

  // Discovery
  getAzureSubscriptions(): Observable<AzureSubscriptionOption[]> {
    return this.http.get<AzureSubscriptionOption[]>('api/1.0/admin/discovery/azure/subscriptions');
  }

  getLogAnalyticsWorkspaces(subscriptionId: string): Observable<LogAnalyticsWorkspaceOption[]> {
    return this.http.get<LogAnalyticsWorkspaceOption[]>(
      `api/1.0/admin/discovery/azure/subscriptions/${encodeURIComponent(subscriptionId)}/workspaces`,
    );
  }

  getWorkspaceApplications(workspaceId: string): Observable<string[]> {
    return this.http.get<string[]>(
      `api/1.0/admin/discovery/azure/workspaces/${encodeURIComponent(workspaceId)}/applications`,
    );
  }

  getAzureWebApps(subscriptionId: string): Observable<AzureWebAppOption[]> {
    return this.http.get<AzureWebAppOption[]>(
      `api/1.0/admin/discovery/azure/subscriptions/${encodeURIComponent(subscriptionId)}/webapps`,
    );
  }

  discoverDevOpsOrganizations(request: DevOpsOrganizationDiscoveryRequest): Observable<string[]> {
    return this.http.post<string[]>(
      'api/1.0/admin/discovery/devops/organizations',
      request,
    );
  }

  discoverDevOpsProjects(request: DevOpsProjectsDiscoveryRequest): Observable<string[]> {
    return this.http.post<string[]>(
      'api/1.0/admin/discovery/devops/projects',
      request,
    );
  }

  discoverDevOpsDeployments(request: DevOpsDiscoveryRequest): Observable<DevOpsDeploymentDiscoveryResult> {
    return this.http.post<DevOpsDeploymentDiscoveryResult>(
      'api/1.0/admin/discovery/devops/deployments',
      request,
    );
  }

  discoverDevOpsReleases(request: DevOpsDiscoveryRequest): Observable<DevOpsReleaseDiscoveryResult> {
    return this.http.post<DevOpsReleaseDiscoveryResult>(
      'api/1.0/admin/discovery/devops/releases',
      request,
    );
  }
}
