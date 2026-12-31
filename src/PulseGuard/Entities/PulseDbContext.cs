using Microsoft.EntityFrameworkCore;
using TableStorage.Blobs.EntityFrameworkCore;
using TableStorage.EntityFrameworkCore;

namespace PulseGuard.Entities;

public sealed class PulseDbContext(DbContextOptions<PulseDbContext> options) : DbContext(options)
{
    internal const int RecentMinutes = 720;
    internal const string PulseCheckResultsContainer = "pulsecheckresults";
    internal const string ArchivedPulseCheckResultsContainer = "archivedpulsecheckresults";
    internal const string PulseAgentResultsContainer = "pulseagentresults";
    internal const string ArchivedPulseAgentResultsContainer = "archivedpulseagentresults";

    public DbSet<UniqueIdentifier> UniqueIdentifiers => Set<UniqueIdentifier>();
    public DbSet<User> Users => Set<User>();
    public DbSet<PulseApiKey> ApiKeys => Set<PulseApiKey>();
    public DbSet<FailCounter> FailCounters => Set<FailCounter>();
    public DbSet<IntervalClaim> IntervalClaims => Set<IntervalClaim>();
    public DbSet<ExternalCredential> Credentials => Set<ExternalCredential>();
    public DbSet<OAuth2Credentials> OAuth2Credentials => Set<OAuth2Credentials>();
    public DbSet<BasicCredentials> BasicCredentials => Set<BasicCredentials>();
    public DbSet<ApiKeyCredentials> ApiKeyCredentials => Set<ApiKeyCredentials>();
    public DbSet<PulseConfiguration> Configurations => Set<PulseConfiguration>();
    public DbSet<PulseAgentConfiguration> AgentConfigurations => Set<PulseAgentConfiguration>();
    public DbSet<Pulse> Pulses => Set<Pulse>();
    public DbSet<Webhook> Webhooks => Set<Webhook>();
    public DbSet<DeploymentResult> Deployments => Set<DeploymentResult>();
    public DbSet<Heatmap> Heatmaps => Set<Heatmap>();

    [AppendBlobContainer(PulseCheckResultsContainer)]
    public DbSet<PulseCheckResult> PulseCheckResults => Set<PulseCheckResult>();

    [BlobContainer(ArchivedPulseCheckResultsContainer)]
    public DbSet<ArchivedPulseCheckResult> ArchivedPulseCheckResults => Set<ArchivedPulseCheckResult>();

    [AppendBlobContainer(PulseAgentResultsContainer)]
    public DbSet<PulseAgentCheckResult> PulseAgentResults => Set<PulseAgentCheckResult>();

    [BlobContainer(ArchivedPulseAgentResultsContainer)]
    public DbSet<ArchivedPulseAgentCheckResult> ArchivedPulseAgentResults => Set<ArchivedPulseAgentCheckResult>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UniqueIdentifier>(entity =>
        {
            entity.ToTableStorage("Settings");
            entity.HasKey(x => new { x.PartitionKey, x.Id });
            entity.HasQueryFilter(x => x.PartitionKey == UniqueIdentifier.Partition);
        });
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTableStorage("Settings");
            entity.HasKey(x => new { x.PartitionKey, x.UserId });
            entity.HasQueryFilter(x => x.PartitionKey == User.Partition);
        });
        modelBuilder.Entity<PulseApiKey>(entity =>
        {
            entity.ToTableStorage("Settings");
            entity.HasKey(x => new { x.PartitionKey, x.KeyHash });
            entity.HasQueryFilter(x => x.PartitionKey == PulseApiKey.Partition);
        });
        modelBuilder.Entity<FailCounter>(entity =>
        {
            entity.ToTableStorage("State");
            entity.HasKey(x => new { x.PartitionKey, x.Sqid });
            entity.HasQueryFilter(x => x.PartitionKey == FailCounter.Partition);
        });
        modelBuilder.Entity<IntervalClaim>(entity =>
        {
            entity.ToTableStorage("State");
            entity.HasKey(x => new { x.PartitionKey, x.Name });
            entity.HasQueryFilter(x => x.PartitionKey == IntervalClaim.Partition);
        });
        modelBuilder.Entity<ExternalCredential>(entity =>
        {
            entity.ToTableStorage("Credentials");
            entity.HasKey(x => new { x.PartitionKey, x.Id });
            entity.HasDiscriminator(x => x.PartitionKey)
                .HasValue<OAuth2Credentials>(Entities.OAuth2Credentials.Partition)
                .HasValue<BasicCredentials>(Entities.BasicCredentials.Partition)
                .HasValue<ApiKeyCredentials>(Entities.ApiKeyCredentials.Partition);
        });
        modelBuilder.Entity<PulseConfiguration>().HasKey(x => new { x.Group, x.Name });
        modelBuilder.Entity<PulseAgentConfiguration>().HasKey(x => new { x.Sqid, x.Type });
        modelBuilder.Entity<Pulse>().HasKey(x => new { x.Sqid, x.ContinuationToken });
        modelBuilder.Entity<Webhook>().HasKey(x => new { x.Id, x.Secret });
        modelBuilder.Entity<DeploymentResult>().HasKey(x => new { x.Sqid, x.ContinuationToken });
        modelBuilder.Entity<Heatmap>().HasKey(x => new { x.Sqid, x.Day });
        modelBuilder.Entity<PulseCheckResult>().HasKey(x => new { x.Day, x.Sqid });
        modelBuilder.Entity<ArchivedPulseCheckResult>().HasKey(x => new { x.Year, x.Sqid });
        modelBuilder.Entity<PulseAgentCheckResult>().HasKey(x => new { x.Day, x.Sqid });
        modelBuilder.Entity<ArchivedPulseAgentCheckResult>().HasKey(x => new { x.Year, x.Sqid });
    }
}
