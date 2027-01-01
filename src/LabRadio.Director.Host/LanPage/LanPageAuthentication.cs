// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Storage;
using LabRadio.ServiceDefaults.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.LanPage;

/// <summary>
/// The sign-in cookie of the LAN page: a persistent cookie scheme with a fixed lifetime and no sliding renewal, whose ticket holds one
/// claim, the hash of the LAN page token, checked in fixed time on each request, so a changed token refuses every earlier cookie. The
/// ticket is encrypted with the data-protection key ring kept in the state root, so a cookie outlives a restart. The page policy
/// names this scheme only, and the policy of the newsroom stream names it beside its own; the default and fallback policies stay on the
/// control token. So the cookie opens the page, the page of the newsroom with its files and the stream, and no other route.
/// </summary>
internal static class LanPageAuthentication
{
    /// <summary>The name of the cookie scheme.</summary>
    public const string SchemeName = "LanPage";

    /// <summary>The name of the authorization policy of the page routes.</summary>
    public const string PolicyName = "LanPage";

    /// <summary>The name of the sign-in cookie.</summary>
    private const string CookieName = "labradio-page";

    /// <summary>The claim type of the hash of the LAN page token.</summary>
    private const string TokenHashClaim = "lan_page_token_sha256";

    /// <summary>The data-protection application name, fixed so a deploy to another folder keeps the key ring.</summary>
    private const string ApplicationName = "labradio.director";

    /// <summary>Registers the cookie scheme, the page policy and the persisted key ring.</summary>
    /// <param name="services">The services.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddLanPageAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication().AddCookie(SchemeName);
        services.AddOptions<CookieAuthenticationOptions>(SchemeName)
            .Configure<IOptions<LanPageSettings>, TimeProvider, ILoggerFactory>((cookie, settings, time, loggers) =>
            {
                ILogger logger = loggers.CreateLogger(typeof(LanPageAuthentication));
                byte[] expected = Encoding.ASCII.GetBytes(TokenHash(settings.Value.Token));
                cookie.Cookie.Name = CookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Strict;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.None;
                cookie.ExpireTimeSpan = settings.Value.CookieLifetime;
                cookie.SlidingExpiration = false;
                cookie.LoginPath = LanPageRoutes.SignInRoute;
                cookie.TimeProvider = time;
                cookie.Events.OnValidatePrincipal = context =>
                {
                    string? presented = context.Principal?.FindFirst(TokenHashClaim)?.Value;
                    if (presented is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(presented), expected))
                    {
                        context.RejectPrincipal();
                    }

                    return Task.CompletedTask;
                };

                // Every challenge of the scheme comes here, also one that gets 401 in the place of the redirect. The newsroom stream challenges
                // the read-only scheme too, which writes the one line of that request.
                Func<RedirectContext<CookieAuthenticationOptions>, Task> answer = cookie.Events.OnRedirectToLogin;
                cookie.Events.OnRedirectToLogin = context =>
                {
                    if (!context.Request.Path.StartsWithSegments(NewsroomRoutes.StreamRoute))
                    {
                        PresentedCredential.LogRefused(logger, SchemeName, context.Request.Cookies.ContainsKey(CookieName));
                    }

                    return answer(context);
                };
            });
        services.AddAuthorizationBuilder()
            .AddPolicy(PolicyName, policy => policy.AddAuthenticationSchemes(SchemeName).RequireAuthenticatedUser());

        // An explicit key store turns off the key encryption at rest: the keys stay in the untracked state root with the other state.
        services.AddDataProtection().SetApplicationName(ApplicationName);
        services.AddOptions<KeyManagementOptions>()
            .Configure<StateRootPaths, ILoggerFactory>((keys, paths, loggers) => keys.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(paths.Keys), loggers));
        return services;
    }

    /// <summary>The principal of one sign-in: the hash of the token it signed in with.</summary>
    /// <param name="credential">The LAN page token.</param>
    /// <returns>The principal.</returns>
    public static ClaimsPrincipal Principal(string credential) =>
        new(new ClaimsIdentity([new Claim(TokenHashClaim, TokenHash(credential))], SchemeName));

    /// <summary>The base64 SHA-256 of a token.</summary>
    private static string TokenHash(string credential) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(credential)));
}
