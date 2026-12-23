using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using PulseGuard.Infrastructure;
using PulseGuard.Models;

namespace PulseGuard.Tests;

public sealed class OptionsAndAuthSetupTests
{
    [Fact]
    public static void PulseAuthenticationSettings_HasExpectedDefaults()
    {
        PulseAuthenticationSettings settings = new();

        Assert.Equal("", settings.Authority);
        Assert.Equal("", settings.Id);
        Assert.Equal("", settings.Secret);
        Assert.Null(settings.Scopes);
        Assert.True(settings.UsePkce);
        Assert.Equal(OpenIdConnectResponseMode.FormPost, settings.ResponseMode);
        Assert.Equal(JwtRegisteredClaimNames.Sub, settings.UserIdClaim);
        Assert.True(settings.UpsertUnknownUsers);
    }

    [Fact]
    public static void PulseAuthenticationSettings_NormalizesEmptyResponseModeAndUserIdClaim()
    {
        PulseAuthenticationSettings settings = new()
        {
            ResponseMode = "query",
            UserIdClaim = "oid"
        };

        Assert.Equal("query", settings.ResponseMode);
        Assert.Equal("oid", settings.UserIdClaim);

        settings.ResponseMode = "";
        settings.UserIdClaim = "";

        Assert.Equal(OpenIdConnectResponseMode.FormPost, settings.ResponseMode);
        Assert.Equal(JwtRegisteredClaimNames.Sub, settings.UserIdClaim);
    }

    [Fact]
    public static void ConfigureAuthentication_ReturnsFalse_WhenSectionIsAbsent()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        FakeHostEnvironment environment = new(Environments.Development);

        bool result = services.ConfigureAuthentication(configuration, environment);

        Assert.False(result);
    }

    [Fact]
    public static void ConfigureAuthentication_ReturnsTrue_WhenSectionIsPresent()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Authority"] = "https://idp.example.com",
                ["Authentication:Id"] = "client-id",
                ["Authentication:Secret"] = "client-secret"
            })
            .Build();
        FakeHostEnvironment environment = new(Environments.Development);

        bool result = services.ConfigureAuthentication(configuration, environment);

        Assert.True(result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public static void PulseOptions_ClampsNonPositiveIntervalsToOne(int nonPositive)
    {
        PulseOptions options = new()
        {
            Interval = nonPositive,
            CleaningInterval = nonPositive,
            SimultaneousPulses = nonPositive,
            QueuePollingSeconds = nonPositive
        };

        Assert.Equal(1, options.Interval);
        Assert.Equal(1, options.CleaningInterval);
        Assert.Equal(1, options.SimultaneousPulses);
        Assert.Equal(1, options.QueuePollingSeconds);
    }

    [Fact]
    public static void StartupValidation_Fails_WhenEncryptionPasswordIsEmpty()
    {
        using OptionsValidationFactory factory = new(new Dictionary<string, string?>
        {
            ["ConnectionStrings:PulseStore"] = "UseDevelopmentStorage=true",
            ["encryption:Password"] = ""
        });

        OptionsValidationException ex = Assert.Throws<OptionsValidationException>(factory.CreateClient);
        Assert.Contains("Encryption password must be provided.", ex.Message);
    }

    [Fact]
    public static void StartupValidation_Fails_WhenPulseAlertThresholdIsNegative()
    {
        using OptionsValidationFactory factory = new(new Dictionary<string, string?>
        {
            ["ConnectionStrings:PulseStore"] = "UseDevelopmentStorage=true",
            ["encryption:Password"] = "test-secret",
            ["pulse:AlertThreshold"] = "-1"
        });

        OptionsValidationException ex = Assert.Throws<OptionsValidationException>(factory.CreateClient);
        Assert.Contains("non-negative alert threshold", ex.Message);
    }

    [Theory]
    [InlineData("", "client-id", "client-secret")]
    [InlineData("https://idp.example.com", "", "client-secret")]
    [InlineData("https://idp.example.com", "client-id", "")]
    public static void StartupValidation_Fails_WhenAuthenticationIsMissingRequiredFields(string authority, string id, string secret)
    {
        using OptionsValidationFactory factory = new(new Dictionary<string, string?>
        {
            ["ConnectionStrings:PulseStore"] = "UseDevelopmentStorage=true",
            ["encryption:Password"] = "test-secret",
            ["Authentication:Authority"] = authority,
            ["Authentication:Id"] = id,
            ["Authentication:Secret"] = secret
        });

        OptionsValidationException ex = Assert.Throws<OptionsValidationException>(factory.CreateClient);
        Assert.Contains("Authentication:Authority, Authentication:Id, and Authentication:Secret must be provided.", ex.Message);
    }

    private sealed class OptionsValidationFactory(Dictionary<string, string?> settings) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");

            foreach ((string key, string? value) in settings)
            {
                builder.UseSetting(key, value);
            }
        }
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "PulseGuard.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}