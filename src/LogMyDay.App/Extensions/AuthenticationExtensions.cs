using System.Security.Claims;
using LogMyDay.Api.Application.Interfaces;
using LogMyDay.Api.Authentication;
using LogMyDay.Mcp;
using LogMyDay.App.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace LogMyDay.App.Extensions;

internal static class AuthenticationExtensions
{
    internal static IServiceCollection AddAppAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = "smart-auth";
                options.DefaultChallengeScheme = "smart-auth";
            })
            .AddPolicyScheme("smart-auth", "Smart Authentication", options =>
            {
                options.ForwardDefaultSelector = context =>
                {
                    var authHeader = context.Request.Headers.Authorization.FirstOrDefault();

                    if (authHeader?.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        return "basic";
                    }

                    // Only our own token shape. Any other bearer value falls through to the cookie
                    // scheme and fails there, exactly as it did before keys existed.
                    if (authHeader?.StartsWith(ApiKeyAuthDefaults.BearerTokenPrefix, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        return ApiKeyAuthDefaults.SchemeName;
                    }

                    // The MCP endpoint is API-key only: never consult the browser cookie there, and
                    // challenge with Bearer instead of redirecting an agent to the login page.
                    if (context.Request.Path.StartsWithSegments(McpSchemaVersion.EndpointPath))
                    {
                        return ApiKeyAuthDefaults.SchemeName;
                    }

                    return "lmd-cookie";
                };
            })
            .AddCookie("lmd-cookie", options =>
            {
                options.Cookie.Name = CookieSession.CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.SlidingExpiration = true;
                options.ExpireTimeSpan = TimeSpan.FromDays(30);
                options.LoginPath = "/login";
                options.LogoutPath = "/api/auth/logout";
                options.AccessDeniedPath = "/access-denied";
                options.Events.OnRedirectToLogin = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                    {
                        context.Response.StatusCode = 401;
                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                    {
                        context.Response.StatusCode = 403;
                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                };
                options.Events.OnSigningIn = context =>
                {
                    Log.Information("Cookie authentication: User signing in - {Principal}", context.Principal?.Identity?.Name);
                    return Task.CompletedTask;
                };
                options.Events.OnSignedIn = context =>
                {
                    Log.Information("Cookie authentication: User signed in successfully - {Principal}", context.Principal?.Identity?.Name);
                    return Task.CompletedTask;
                };
                options.Events.OnSigningOut = context =>
                {
                    Log.Information("Cookie authentication: User signing out - {User}", context.HttpContext.User?.Identity?.Name);
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = async context =>
                {
                    Log.Debug("Cookie authentication: Validating principal - {Principal}, IsAuthenticated: {IsAuthenticated}",
                        context.Principal?.Identity?.Name, context.Principal?.Identity?.IsAuthenticated);

                    // The cookie lasts for weeks, so the account is looked up on every request. A
                    // deleted account is signed out, and so is a sign-in made with a password the
                    // account no longer has or before a logout. Otherwise the request gets the
                    // account's current name, email and admin right, not those of the sign-in.
                    var claim = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                    var users = context.HttpContext.RequestServices.GetRequiredService<IUserDirectory>();
                    if (!Guid.TryParse(claim, out var userId))
                    {
                        Log.Warning("Cookie authentication: the cookie holds no valid user id, signing out");
                    }
                    else if (await users.Find(userId, context.HttpContext.RequestAborted) is not { } user)
                    {
                        Log.Information("Cookie authentication: the account {UserId} no longer exists, signing out", userId);
                    }
                    else if (!CookieSession.IsCurrent(context.Principal!, user))
                    {
                        Log.Information("Cookie authentication: account {UserId} changed its password or logged out since the sign-in, refusing the cookie", userId);

                        // Not deleted: this can be an earlier request of the browser that has just
                        // got the new cookie, and the deletion would reach it after that one.
                        context.RejectPrincipal();

                        return;
                    }
                    else
                    {
                        context.ReplacePrincipal(CookieSession.Create(user));

                        return;
                    }

                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync("lmd-cookie");
                };
                options.Events.OnCheckSlidingExpiration = async context =>
                {
                    // The renewal of a cookie past half of its life is decided before
                    // OnValidatePrincipal, and refusing the cookie there doesn't take it back. A
                    // cookie of an old password or from before a logout would come back renewed,
                    // possibly over the new cookie of the same browser, so only a cookie the
                    // account accepts is renewed.
                    if (context.ShouldRenew)
                    {
                        var users = context.HttpContext.RequestServices.GetRequiredService<IUserDirectory>();
                        context.ShouldRenew = Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                            && await users.Find(userId, context.HttpContext.RequestAborted) is { } user
                            && CookieSession.IsCurrent(context.Principal!, user);
                    }
                };
            })
            .AddScheme<AuthenticationSchemeOptions, BasicAuthHandler>("basic", _ => { })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthHandler>(ApiKeyAuthDefaults.SchemeName, _ => { });

        // A read-only key may read through REST, never change anything.
        services.Configure<MvcOptions>(options => options.Filters.Add<ReadOnlyApiKeyFilter>());

        services.AddSingleton<LogMyDay.Api.Authentication.AuthAttemptTracker>();
        services.AddSingleton<LogMyDay.Api.Authentication.PasswordVerificationCache>();

        services.AddAuthorization(options =>
        {
            // An admin's read-only key passes no admin endpoint, reads included. The endpoints
            // that reach database files also pin "lmd-cookie,basic", so no key passes them.
            options.AddPolicy("AdminOnly", policy =>
                policy.RequireAuthenticatedUser()
                      .RequireClaim("is_admin", "true")
                      .RequireAssertion(context => !ApiKeyAuthDefaults.IsReadOnlyKey(context.User)));

            // MCP policies. All three insist the request was authenticated by an API key, so a
            // browser session can never drive the MCP endpoint (see McpPolicies for why).
            options.AddPolicy(McpPolicies.Read, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireClaim(ApiKeyAuthDefaults.AuthSourceClaim, ApiKeyAuthDefaults.AuthSourceValue));

            options.AddPolicy(McpPolicies.Write, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireClaim(ApiKeyAuthDefaults.AuthSourceClaim, ApiKeyAuthDefaults.AuthSourceValue)
                      .RequireClaim(ApiKeyAuthDefaults.ScopeClaim, ApiKeyAuthDefaults.ScopeWrite));

            options.AddPolicy(McpPolicies.Admin, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireClaim(ApiKeyAuthDefaults.AuthSourceClaim, ApiKeyAuthDefaults.AuthSourceValue)
                      .RequireClaim(ApiKeyAuthDefaults.ScopeClaim, ApiKeyAuthDefaults.ScopeWrite)
                      .RequireClaim("is_admin", "true"));
        });

        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "lmd.csrf";
            options.Cookie.HttpOnly = false;
            options.HeaderName = "X-CSRF-Token";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });

        services.AddScoped<CircuitRequestOrigin>();

        return services;
    }
}
