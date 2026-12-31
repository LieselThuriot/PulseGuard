using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using PulseGuard.Entities;
using System.Security.Claims;
using TableStorage;

namespace PulseGuard.Infrastructure;

internal sealed class PulseAuthenticationSettings
{
    public string Authority { get; set; } = "";
    public string Id { get; set; } = "";
    public string Secret { get; set; } = "";
    public string? Scopes { get; set; }
    public bool UsePkce { get; set; } = true;
    public string ResponseMode { get; set => field = string.IsNullOrEmpty(value) ? OpenIdConnectResponseMode.FormPost : value; } = OpenIdConnectResponseMode.FormPost;
    public string UserIdClaim { get; set => field = string.IsNullOrEmpty(value) ? JwtRegisteredClaimNames.Sub : value; } = JwtRegisteredClaimNames.Sub;
    public bool UpsertUnknownUsers { get; set; } = true;
}

internal static class AuthSetup
{
    public const string CookieOrApiKeyScheme = "CookieOrApiKey";
    public const string AdministratorPolicy = "Administrator";
    public const string CredentialsPolicy = "Credentials";
    public const string ApiKeyPolicy = "ApiKeys";

    public static bool ConfigureAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        IConfigurationSection section = configuration.GetSection("Authentication");
        if (!section.Exists())
        {
            return false;
        }

        services.AddOptions<PulseAuthenticationSettings>()
                .BindConfiguration("Authentication")
                .Validate(o => !string.IsNullOrWhiteSpace(o.Authority)
                            && !string.IsNullOrWhiteSpace(o.Id)
                            && !string.IsNullOrWhiteSpace(o.Secret),
                          "Authentication:Authority, Authentication:Id, and Authentication:Secret must be provided.")
                .ValidateOnStart();

        PulseAuthenticationSettings settings = section.Get<PulseAuthenticationSettings>() ?? new();

        string? pathBase = configuration["PathBase"];
        const string accessDeniedPath = "/access-denied";
        bool upsertUnknownUsers = settings.UpsertUnknownUsers;

        services.AddAuthorization(options =>
                {
                    options.AddPolicy(AdministratorPolicy, policy => policy.RequireAuthenticatedUser().RequireRole(AdministratorPolicy));
                    options.AddPolicy(CredentialsPolicy, policy => policy.RequireAuthenticatedUser().RequireRole(AdministratorPolicy).RequireRole(CredentialsPolicy));
                    options.AddPolicy(ApiKeyPolicy, policy => policy.RequireAuthenticatedUser().RequireRole(AdministratorPolicy).RequireRole(ApiKeyPolicy));
                })
                .AddAuthentication(options =>
                {
                    options.DefaultScheme = CookieOrApiKeyScheme;
                    options.DefaultChallengeScheme = CookieOrApiKeyScheme;
                })
                .AddCookie(options =>
                {
                    options.AccessDeniedPath = accessDeniedPath;
                    options.Cookie.HttpOnly = true;

                    if (!environment.IsDevelopment())
                    {
                        options.Cookie.SameSite = SameSiteMode.Strict;
                        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    }

                    if (!string.IsNullOrEmpty(pathBase))
                    {
                        options.Cookie.Path = pathBase;
                    }
                })
                .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(CookieOrApiKeyScheme, _ => { })
                .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
                {
                    options.AccessDeniedPath = accessDeniedPath;

                    options.AuthenticationMethod = OpenIdConnectRedirectBehavior.FormPost;
                    options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;

                    options.Authority = settings.Authority;
                    options.ClientId = settings.Id;
                    options.ClientSecret = settings.Secret;

                    options.ResponseType = OpenIdConnectResponseType.Code;
                    options.UsePkce = settings.UsePkce;

                    options.ResponseMode = settings.ResponseMode;

                    options.MapInboundClaims = false;
                    options.ClaimActions.MapAll();

                    options.TokenValidationParameters.NameClaimType = settings.UserIdClaim;

                    options.SaveTokens = true;

                    if (settings.Scopes is not null)
                    {
                        foreach (string scope in settings.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            options.Scope.Add(scope);
                        }
                    }

                    options.Events = new()
                    {
                        OnRemoteFailure = context =>
                        {
                            context.HandleResponse();
                            context.Response.Redirect(options.AccessDeniedPath);
                            return Task.CompletedTask;
                        },
                        OnTokenValidated = ctx =>
                        {
                            if (ctx.Principal?.Identity is ClaimsIdentity identity && !string.IsNullOrEmpty(identity.Name))
                            {
                                return Enrich();

                                async Task Enrich()
                                {
                                    PulseDbContext db = ctx.HttpContext.RequestServices.GetRequiredService<PulseDbContext>();
                                    User? user = await db.Users.FindAsync([User.Partition, identity.Name]);

                                    if (user is null)
                                    {
                                        if (!upsertUnknownUsers)
                                        {
                                            ctx.Fail("User does not exist.");
                                            return;
                                        }

                                        string? firstname = identity.FindFirst("firstname")?.Value;
                                        string? lastname = identity.FindFirst("lastname")?.Value;
                                        string nickname = $"{firstname} {lastname}".Trim();

                                        user = new()
                                        {
                                            UserId = identity.Name,
                                            Nickname = nickname.Length is 0 ? null : nickname,
                                            LastVisited = DateTimeOffset.UtcNow
                                        };

                                        db.Users.Add(user);
                                        try
                                        {
                                            await db.SaveChangesAsync(ctx.HttpContext.RequestAborted);
                                            return;
                                        }
                                        catch (DbUpdateException ex) when (ex.InnerException is Azure.RequestFailedException { Status: 409 })
                                        {
                                            db.ChangeTracker.Clear();
                                        }
                                        catch (Azure.RequestFailedException ex) when (ex.Status is 409)
                                        {
                                            db.ChangeTracker.Clear();
                                        }

                                        user = await db.Users.FindAsync([User.Partition, identity.Name], ctx.HttpContext.RequestAborted) ?? new User { UserId = identity.Name };
                                        identity.AddClaims(user.GetRoles().Select(r => new Claim(identity.RoleClaimType, r)));
                                    }
                                    else
                                    {
                                        identity.AddClaims(user.GetRoles().Select(r => new Claim(identity.RoleClaimType, r)));
                                    }

                                    user.LastVisited = DateTimeOffset.UtcNow;
                                    db.Attach(user);
                                    db.Entry(user).Property(x => x.LastVisited).IsModified = true;
                                    await db.SaveChangesAsync(ctx.HttpContext.RequestAborted);
                                }
                            }

                            return Task.CompletedTask;
                        }
                    };
                });

        return true;
    }
}
