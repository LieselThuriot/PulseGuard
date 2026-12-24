import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { AdminService } from './admin.service';
import {
  AgentCheckType,
  CredentialEntry,
  PulseAgentConfiguration,
  PulseConfiguration,
} from '../models/admin.model';

describe('AdminService', () => {
  let service: AdminService;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    httpTesting = TestBed.inject(HttpTestingController);
    service = TestBed.inject(AdminService);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  // ---------------------------------------------------------------------------
  // Pulse Configurations
  // ---------------------------------------------------------------------------
  describe('Pulse Configurations', () => {
    it('should GET all generic configurations', () => {
      service.getConfigurations().subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations');
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('should GET a single pulse config with the encoded ID', () => {
      service.getPulseConfig('my app/test').subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/pulse/my%20app%2Ftest');
      expect(req.request.method).toBe('GET');
      req.flush({});
    });

    it('should POST to create a pulse config (no id, server generates sqid)', () => {
      const config = { name: 'Example pulse' } satisfies Partial<PulseConfiguration>;
      service.createPulseConfig(config).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/pulse');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(config);
      req.flush(null);
    });

    it('should PUT to update a pulse config', () => {
      const config = { name: 'Updated pulse' } satisfies Partial<PulseConfiguration>;
      service.updatePulseConfig('my-id', config).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/pulse/my-id');
      expect(req.request.method).toBe('PUT');
      expect(req.request.body).toEqual(config);
      req.flush(null);
    });

    it('should DELETE a pulse config', () => {
      service.deletePulseConfig('my-id').subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/pulse/my-id');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });

    it('togglePulseEnabled should append the boolean to the URL with a null body', () => {
      service.togglePulseEnabled('my-id', false).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/pulse/my-id/false');
      expect(req.request.method).toBe('PUT');
      expect(req.request.body).toBeNull();
      req.flush(null);
    });

    it('renameConfig should PUT to the /name endpoint with the provided body', () => {
      service.renameConfig('my-id', { name: 'New Name', group: 'GroupA' }).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/my-id/name');
      expect(req.request.method).toBe('PUT');
      expect(req.request.body).toEqual({ name: 'New Name', group: 'GroupA' });
      req.flush(null);
    });
  });

  // ---------------------------------------------------------------------------
  // Agent Configurations
  // ---------------------------------------------------------------------------
  describe('Agent Configurations', () => {
    it('should GET an agent config with both id and type encoded', () => {
      service.getAgentConfig('my app', 'App/Insights').subscribe();
      const req = httpTesting.expectOne(
        'api/1.0/admin/configurations/agent/my%20app/App%2FInsights',
      );
      expect(req.request.method).toBe('GET');
      req.flush({});
    });

    it('should POST to create an agent config with both id and type in the URL', () => {
      const config = {
        type: AgentCheckType.ApplicationInsights,
      } satisfies Partial<PulseAgentConfiguration>;
      service.createAgentConfig('my-id', 'ApplicationInsights', config).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/agent/my-id/ApplicationInsights');
      expect(req.request.method).toBe('POST');
      req.flush(null);
    });

    it('should PUT to update an agent config with encoded id and type', () => {
      service.updateAgentConfig('my-id', 'MyType', {}).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/agent/my-id/MyType');
      expect(req.request.method).toBe('PUT');
      req.flush(null);
    });

    it('deleteAgentConfig should DELETE with both id and type in the URL', () => {
      service.deleteAgentConfig('my-id', 'MyType').subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/configurations/agent/my-id/MyType');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });

    it('toggleAgentConfig should include subType and boolean in the URL path with a null body', () => {
      service.toggleAgentConfig('my-id', 'SubType', true).subscribe();
      const req = httpTesting.expectOne(
        'api/1.0/admin/configurations/agent/my-id/SubType/true',
      );
      expect(req.request.method).toBe('PUT');
      expect(req.request.body).toBeNull();
      req.flush(null);
    });
  });

  // ---------------------------------------------------------------------------
  // Webhooks
  // ---------------------------------------------------------------------------
  describe('Webhooks', () => {
    it('should GET all webhooks', () => {
      service.getWebhooks().subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/webhooks');
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('should POST to create a webhook (no ID in URL)', () => {
      const webhook = { name: 'My Hook' };
      service.createWebhook(webhook).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/webhooks');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(webhook);
      req.flush(null);
    });

    it('should PUT to update a webhook', () => {
      service.updateWebhook('wh-1', { name: 'Updated' }).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/webhooks/wh-1');
      expect(req.request.method).toBe('PUT');
      req.flush(null);
    });

    it('toggleWebhook should append the boolean to the URL', () => {
      service.toggleWebhook('wh-1', false).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/webhooks/wh-1/false');
      expect(req.request.method).toBe('PUT');
      req.flush(null);
    });

    it('should DELETE a webhook', () => {
      service.deleteWebhook('wh-1').subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/webhooks/wh-1');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });
  });

  // ---------------------------------------------------------------------------
  // Users
  // ---------------------------------------------------------------------------
  describe('Users', () => {
    it('should GET all users', () => {
      service.getUsers().subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/users');
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('should POST to create a user with the encoded ID', () => {
      const user = { roles: ['Viewer'] };
      service.createUser('user@test.com', user).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/users/user%40test.com');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(user);
      req.flush(null);
    });

    it('should PUT to update a user', () => {
      service.updateUser('user-id', { roles: ['Administrator'] }).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/users/user-id');
      expect(req.request.method).toBe('PUT');
      req.flush(null);
    });

    it('renameUser should PUT to the /name endpoint with { nickname } body', () => {
      service.renameUser('user-id', 'New Name').subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/users/user-id/name');
      expect(req.request.method).toBe('PUT');
      expect(req.request.body).toEqual({ nickname: 'New Name' });
      req.flush(null);
    });

    it('should DELETE a user', () => {
      service.deleteUser('user-id').subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/users/user-id');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });
  });

  // ---------------------------------------------------------------------------
  // Credentials – one representative test per credential type path
  // ---------------------------------------------------------------------------
  describe('Credentials', () => {
    it('should GET credential IDs from the /ids endpoint', () => {
      service.getCredentialIds().subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/ids');
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('createOAuth2 should POST to the /oauth2/ path', () => {
      const cred = { id: 'cred-id', clientId: 'id', clientSecret: 'secret', tokenEndpoint: 'url', scopes: '' };
      service.createOAuth2('cred-id', cred).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/oauth2/cred-id');
      expect(req.request.method).toBe('POST');
      req.flush(null);
    });

    it('updateOAuth2 should PUT to the /oauth2/ path', () => {
      const cred = { id: 'cred-id', clientId: 'id', clientSecret: 'secret', tokenEndpoint: 'url', scopes: '' };
      service.updateOAuth2('cred-id', cred).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/oauth2/cred-id');
      expect(req.request.method).toBe('PUT');
      req.flush(null);
    });

    it('deleteOAuth2 should DELETE from the /oauth2/ path', () => {
      service.deleteOAuth2('cred-id').subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/oauth2/cred-id');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });

    it('createBasic should POST to the /basic/ path', () => {
      service.createBasic('cred-id', { id: 'cred-id', username: 'u', password: 'p' }).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/basic/cred-id');
      expect(req.request.method).toBe('POST');
      req.flush(null);
    });

    it('createApiKey should POST to the /apikey/ path', () => {
      service.createApiKey('cred-id', { id: 'cred-id', header: 'X-Key', apiKey: 'val' }).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/apikey/cred-id');
      expect(req.request.method).toBe('POST');
      req.flush(null);
    });

    it('deleteCredential should DELETE via the OAuth2 type-specific path', () => {
      const cred: CredentialEntry = { $type: 'OAuth2', id: 'cred-id', tokenEndpoint: 'url', clientId: 'id' };
      service.deleteCredential(cred).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/oauth2/cred-id');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });

    it('deleteCredential should DELETE via the Basic type-specific path', () => {
      const cred: CredentialEntry = { $type: 'Basic', id: 'cred-id' };
      service.deleteCredential(cred).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/basic/cred-id');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });

    it('deleteCredential should DELETE via the ApiKey type-specific path', () => {
      const cred: CredentialEntry = { $type: 'ApiKey', id: 'cred-id', header: 'X-Key' };
      service.deleteCredential(cred).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/apikey/cred-id');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });

    it('deleteCredential should encode special characters in credential IDs', () => {
      const cred: CredentialEntry = { $type: 'Basic', id: 'cred/id with spaces' };
      service.deleteCredential(cred).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/credentials/basic/cred%2Fid%20with%20spaces');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });
  });

  describe('Admin API keys', () => {
    it('should GET API key metadata', () => {
      service.getAdminApiKeys().subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/api-keys');
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('should POST to create an API key', () => {
      service.createAdminApiKey({ label: 'monitor', validForDays: 30 }).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/api-keys');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({ label: 'monitor', validForDays: 30 });
      req.flush({ id: 'key-id', key: 'secret' });
    });

    it('should DELETE an API key by its management ID', () => {
      service.deleteAdminApiKey('key/id').subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/api-keys/key%2Fid');
      expect(req.request.method).toBe('DELETE');
      req.flush(null);
    });
  });

  // ---------------------------------------------------------------------------
  // Discovery
  // ---------------------------------------------------------------------------
  describe('Discovery', () => {
    it('getAzureSubscriptions should GET the subscriptions endpoint', () => {
      service.getAzureSubscriptions().subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/discovery/azure/subscriptions');
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('getLogAnalyticsWorkspaces should GET workspaces with the encoded subscription ID', () => {
      service.getLogAnalyticsWorkspaces('sub/1').subscribe();
      const req = httpTesting.expectOne(
        'api/1.0/admin/discovery/azure/subscriptions/sub%2F1/workspaces',
      );
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('getWorkspaceApplications should GET applications with the encoded workspace ID', () => {
      service.getWorkspaceApplications('ws/1').subscribe();
      const req = httpTesting.expectOne(
        'api/1.0/admin/discovery/azure/workspaces/ws%2F1/applications',
      );
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('getAzureWebApps should GET web apps with the encoded subscription ID', () => {
      service.getAzureWebApps('sub/1').subscribe();
      const req = httpTesting.expectOne(
        'api/1.0/admin/discovery/azure/subscriptions/sub%2F1/webapps',
      );
      expect(req.request.method).toBe('GET');
      req.flush([]);
    });

    it('discoverDevOpsDeployments should POST the request body', () => {
      const request = { organization: 'org', project: 'proj' };
      service.discoverDevOpsDeployments(request).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/discovery/devops/deployments');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(request);
      req.flush({ environments: [], buildDefinitions: [] });
    });

    it('discoverDevOpsReleases should POST the request body', () => {
      const request = { organization: 'org', project: 'proj', headers: { Authorization: 'Bearer x' } };
      service.discoverDevOpsReleases(request).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/discovery/devops/releases');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(request);
      req.flush({ releaseDefinitions: [] });
    });

    it('discoverDevOpsOrganizations should POST the request body', () => {
      const request = { headers: { Authorization: 'Bearer x' } };
      service.discoverDevOpsOrganizations(request).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/discovery/devops/organizations');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(request);
      req.flush(['org-a']);
    });

    it('discoverDevOpsProjects should POST the request body', () => {
      const request = { organization: 'org', headers: { Authorization: 'Bearer x' } };
      service.discoverDevOpsProjects(request).subscribe();
      const req = httpTesting.expectOne('api/1.0/admin/discovery/devops/projects');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(request);
      req.flush(['proj-a']);
    });
  });
});
