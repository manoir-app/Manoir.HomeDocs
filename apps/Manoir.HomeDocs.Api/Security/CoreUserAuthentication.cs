using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using MaNoir.Core.Authorization;
using MaNoir.Core.Contracts.Models.Authorization;

namespace Manoir.HomeDocs.Api.Security;

/// <summary>
/// The users JWT issued by the Manoir Core at login. The signing key is shared with the Core through the same
/// settings (MaNoir:Authentication:UsersJwt, or HOMEAUTOMATION_AUTH_JWT_SIGNING_KEY); the token travels in the
/// cookie the Core sets, which reaches HomeDocs because it is served from the same origin.
/// </summary>
public sealed class CoreUserAuthenticationOptions
{
    public const string ConfigurationSectionName = "MaNoir:Authentication:UsersJwt";
    public const string DevelopmentSigningKey = "development-only-manoir-users-jwt-signing-key-2026";

    public string Issuer { get; set; } = "manoir.core";
    public string Audience { get; set; } = "manoir.core.users";
    public string? SigningKey { get; set; }
    public string CookieName { get; set; } = "manoir_users_access_token";
    /// <summary>Where a browser without a session goes to sign in: the Core administration.</summary>
    public string LoginPath { get; set; } = "/";

    public static CoreUserAuthenticationOptions Resolve(IConfiguration configuration, IHostEnvironment environment)
    {
        var options = new CoreUserAuthenticationOptions();
        configuration.GetSection(ConfigurationSectionName).Bind(options);
        if (string.IsNullOrWhiteSpace(options.SigningKey))
            options.SigningKey = Environment.GetEnvironmentVariable("HOMEAUTOMATION_AUTH_JWT_SIGNING_KEY");
        if (string.IsNullOrWhiteSpace(options.SigningKey) && environment.IsDevelopment())
            options.SigningKey = DevelopmentSigningKey;
        if (string.IsNullOrWhiteSpace(options.SigningKey) || options.SigningKey.Length < 32)
            throw new InvalidOperationException(
                "HomeDocs needs the signing key of the Manoir users JWT (at least 32 characters): set " +
                "MaNoir:Authentication:UsersJwt:SigningKey or HOMEAUTOMATION_AUTH_JWT_SIGNING_KEY, the same as the Core.");
        return options;
    }
}

/// <summary>Whether a Manoir user may administer the manual. Behind an interface so that the host can be tested.</summary>
public interface IHomeDocsAccess
{
    Task<bool> IsAdministratorAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);
}

/// <summary>A signed-in Manoir user with contribute access to the home-docs zone (platform administrators always have it).</summary>
public sealed class CoreHomeDocsAccess : IHomeDocsAccess
{
    public async Task<bool> IsAdministratorAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        if (user.Identity?.IsAuthenticated != true) return false;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return !string.IsNullOrWhiteSpace(userId) &&
            await new AuthorizationLogic().HasAccessAsync(
                userId, Plugin.HomeDocsPluginDescriptorProvider.AdminUiAccessZoneId, AccessLevel.Contribute, cancellationToken);
    }
}

public sealed class HomeDocsAdministratorRequirement : IAuthorizationRequirement;

public sealed class HomeDocsAdministratorHandler(IHomeDocsAccess access)
    : AuthorizationHandler<HomeDocsAdministratorRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, HomeDocsAdministratorRequirement requirement)
    {
        if (await access.IsAdministratorAsync(context.User)) context.Succeed(requirement);
    }
}

public static class CoreUserAuthenticationExtensions
{
    public static IServiceCollection AddCoreUserAuthentication(this IServiceCollection services)
    {
        // Resolved late: the host configuration (and the test settings) is complete only once the host is built.
        services.AddSingleton(provider => CoreUserAuthenticationOptions.Resolve(
            provider.GetRequiredService<IConfiguration>(), provider.GetRequiredService<IHostEnvironment>()));
        services.AddSingleton<IHomeDocsAccess, CoreHomeDocsAccess>();
        services.AddSingleton<IAuthorizationHandler, HomeDocsAdministratorHandler>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<CoreUserAuthenticationOptions>((jwt, options) =>
            {
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    ValidIssuer = options.Issuer,
                    ValidAudience = options.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey!)),
                    ClockSkew = TimeSpan.FromMinutes(1)
                };
                jwt.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (string.IsNullOrWhiteSpace(context.Token) &&
                            context.Request.Cookies.TryGetValue(options.CookieName, out var token) &&
                            !string.IsNullOrWhiteSpace(token))
                            context.Token = token;
                        return Task.CompletedTask;
                    },
                    // A page goes to the Core to sign in; the API only answers 401.
                    OnChallenge = context =>
                    {
                        if (context.Request.Path.StartsWithSegments("/api")) return Task.CompletedTask;
                        context.HandleResponse();
                        context.Response.Redirect(options.LoginPath);
                        return Task.CompletedTask;
                    },
                    OnForbidden = context =>
                    {
                        if (context.Request.Path.StartsWithSegments("/api")) return Task.CompletedTask;
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    }
                };
            });
        services.AddAuthorizationBuilder().SetDefaultPolicy(
            new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new HomeDocsAdministratorRequirement())
                .Build());
        return services;
    }
}
