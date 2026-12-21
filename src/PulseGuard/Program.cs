using Azure.Core;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using PulseGuard;
using PulseGuard.Infrastructure;
using PulseGuard.Models;
using PulseGuard.Routes;
using PulseGuard.Services;
using System.IO.Compression;
using System.Text.Json.Serialization;
using TableStorage;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<PulseOptions>(builder.Configuration.GetSection("pulse"));

builder.Services.Configure<EncryptionOptions>(builder.Configuration.GetSection("encryption"))
                .PostConfigure<EncryptionOptions>(options =>
                {
                    if (string.IsNullOrEmpty(options.Password))
                    {
                        throw new InvalidOperationException("Encryption password must be provided.");
                    }
                });

builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<ZstandardCompressionProviderOptions>(options => options.CompressionOptions = new ZstandardCompressionOptions { Quality = 1 });

builder.Services.ConfigurePulseTelemetry(builder.Configuration);

TokenCredential azureCredential = AzureCredential.Create(builder.Configuration);
builder.Services.AddSingleton(azureCredential);

bool createStorageIfNotExists = builder.Configuration.GetValue<bool>($"pulse:{nameof(PulseOptions.CreateStorageIfNotExists)}");
builder.Services.AddPulseStorage(builder.Configuration, azureCredential, createStorageIfNotExists ? CreateIfNotExistsMode.Once : CreateIfNotExistsMode.Disabled);

bool authorized = builder.Services.ConfigureAuthentication(builder.Configuration);
builder.Services.AddPulseDataProtection(builder.Configuration);
builder.Services.AddPulseHealthChecks();

builder.Services.ConfigureHttpJsonOptions(x =>
{
    x.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    x.SerializerOptions.TypeInfoResolverChain.Insert(0, PulseSerializerContext.Default);
});

builder.Services.ConfigurePulseHttpClients();
builder.Services.ConfigurePulseServices();

builder.Services.AddOpenApi();

if (builder.Environment.IsDevelopment())
{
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

app.UseResponseCompression();
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

string? pathBase = app.Configuration["PathBase"];
if (!string.IsNullOrEmpty(pathBase))
{
    app.UsePathBase(pathBase);
}

app.UseRouting();
app.MapRoutes(authorized);

app.Run();
