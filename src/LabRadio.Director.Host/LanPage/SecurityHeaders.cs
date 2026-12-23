// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.LanPage;

/// <summary>
/// Sets the strict headers on every reply under the page path: resources from the page's own origin only, no inline script, no
/// framing, form posts to the own origin, no content sniffing and no referrer. It runs before authentication, so the redirect to
/// sign-in and every refusal carry them too, which an endpoint filter would miss.
/// </summary>
internal static class SecurityHeaders
{
    /// <summary>The Content Security Policy of the page.</summary>
    private const string ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; media-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";

    /// <summary>The value of <c>X-Content-Type-Options</c>.</summary>
    private const string NoSniff = "nosniff";

    /// <summary>The value of <c>Referrer-Policy</c>.</summary>
    private const string NoReferrer = "no-referrer";

    private const string ReferrerPolicyHeader = "Referrer-Policy";

    /// <summary>Adds the headers to each reply under the page path.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The application.</returns>
    public static IApplicationBuilder UseLanPageHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(LanPageRoutes.PageRoute))
            {
                IHeaderDictionary headers = context.Response.Headers;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                headers.XContentTypeOptions = NoSniff;
                headers[ReferrerPolicyHeader] = NoReferrer;
            }

            return next(context);
        });
}
