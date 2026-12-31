using Azure.Core;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using PulseGuard;
using PulseGuard.Entities;
using PulseGuard.Infrastructure;
using PulseGuard.Models;
using PulseGuard.Routes;
using PulseGuard.Services;
using System.IO.Compression;
using System.Text.Json.Serialization;
using TableStorage;
using TableStorage.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<PulseOptions>()
                .BindConfiguration("pulse")
                .Validate(o => o.Interval > 0
                            && o.CleaningInterval > 0
                            && o.SimultaneousPulses > 0
                            && o.QueuePollingSeconds > 0
                            && o.AlertThreshold >= 0,
                          "Pulse options must have positive intervals, concurrency, and polling seconds, and a non-negative alert threshold.")
                .ValidateOnStart();

builder.Services.AddOptions<EncryptionOptions>()
                .BindConfiguration("encryption")
                .Validate(o => !string.IsNullOrEmpty(o.Password), "Encryption password must be provided.")
                .ValidateOnStart();

builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<ZstandardCompressionProviderOptions>(options => options.CompressionOptions = new ZstandardCompressionOptions { Quality = 1 });

builder.Services.ConfigurePulseTelemetry(builder.Configuration);

TokenCredential azureCredential = AzureCredential.Create(builder.Configuration);
builder.Services.AddSingleton(azureCredential);

bool createStorageIfNotExists = builder.Configuration.GetValue<bool>($"pulse:{nameof(PulseOptions.CreateStorageIfNotExists)}");
builder.Services.AddPulseStorage(builder.Configuration, azureCredential, createStorageIfNotExists ? CreateIfNotExistsMode.Once : CreateIfNotExistsMode.Disabled);

bool authorized = builder.Services.ConfigureAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddPulseDataProtection(builder.Configuration);
builder.Services.AddPulseHealthChecks();
builder.Services.AddProblemDetails();

builder.Services.ConfigureHttpJsonOptions(x =>
{
    x.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    x.SerializerOptions.TypeInfoResolverChain.Insert(0, PulseSerializerContext.Default);
});

builder.Services.ConfigurePulseHttpClients();
builder.Services.ConfigurePulseServices();

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi();
    builder.Services.AddHttpForwarder();
}

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.All;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<ZstandardCompressionProvider>();
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = [.. ResponseCompressionDefaults.MimeTypes, ProtoResult.ProtoContentType];
});

var app = builder.Build();

if (createStorageIfNotExists)
{
    await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
    IDbContextFactory<PulseDbContext> contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<PulseDbContext>>();
    await using PulseDbContext context = await contextFactory.CreateDbContextAsync();
    await context.Database.MigrateStorageAsync();
}

app.UseForwardedHeaders();

string? pathBase = app.Configuration["PathBase"];
if (!string.IsNullOrEmpty(pathBase))
{
    app.UsePathBase(pathBase);
}

app.UseExceptionHandler();

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseResponseCompression();

string formAction = "'self'";
if (authorized
    && Uri.TryCreate(app.Configuration["Authentication:Authority"], UriKind.Absolute, out Uri? authorityUri)
    && (authorityUri.Scheme is "https" or "http"))
{
    formAction = $"'self' {authorityUri.GetLeftPart(UriPartial.Authority)}";
}

string contentSecurityPolicy =
    "default-src 'self'; " +
    "script-src 'self' 'unsafe-inline'; " +
    "style-src 'self' 'unsafe-inline'; " +
    "font-src 'self'; " +
    "img-src 'self' data:; " +
    "connect-src 'self' ws: wss:; " +
    "object-src 'none'; " +
    "frame-ancestors 'none'; " +
    "base-uri 'self'; " +
    $"form-action {formAction}";

app.Use((context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy = contentSecurityPolicy;

    return next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseDefaultFiles();
}

app.UseRouting();

if (authorized)
{
    app.UseAuthentication();
    app.UseAuthorization();
}

app.MapRoutes(authorized);

app.Run();

public partial class Program;
