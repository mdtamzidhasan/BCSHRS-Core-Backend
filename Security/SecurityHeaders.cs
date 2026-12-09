using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace BCSHRS.Security;

/// <summary>
/// New (OWASP-AUDIT F19, F22, F23): browser security headers, HSTS and the real client IP behind a proxy. All of it is safe for local development:
///   - the headers only tell a browser what it may do with an API answer (JSON, PDF, image, HTML report). Every client (React, the app) fetches these with JavaScript and builds its own page, so no
///     page of React or the app is limited by them;
///   - HSTS is sent only outside Development and only over HTTPS (browsers ignore it on http:// and on localhost / IP addresses);
///   - forwarded headers are used only when ForwardedHeaders:KnownProxies / KnownNetworks lists the proxy; empty = off (the direct connection's IP is the client).
/// </summary>
public static class SecurityHeaders
{
    /// <summary>The API never serves a page that runs a script: nothing may run, only inline styles and images of the HTML reports; framing only by the same site (as the legacy X-Frame-Options).</summary>
    public const string ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'self'; base-uri 'none'; form-action 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var h = context.Response.Headers;
                h["X-Content-Type-Options"] = "nosniff";                 // an uploaded image or a JSON answer is never run as HTML/script
                h["Referrer-Policy"] = "no-referrer";
                h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
                h["Content-Security-Policy"] = ContentSecurityPolicy;
                h.Remove("Server");                                       // what server software answers is nobody's business (Kestrel; IIS: web.config removeServerHeader)
                h.Remove("X-Powered-By");
                return Task.CompletedTask;
            });
            await next();
        });

    /// <summary>ForwardedHeaders:KnownProxies (IPs) / KnownNetworks (CIDR, e.g. "10.0.0.0/8"): the proxy / load balancer / tunnel in front of the API. Returns false when none is set.</summary>
    public static bool AddBcshrsForwardedHeaders(this IServiceCollection services, IConfiguration config)
    {
        var proxies = config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        var networks = config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
        if (proxies.Length == 0 && networks.Length == 0) return false;

        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = config.GetValue("ForwardedHeaders:ForwardLimit", 1);
            o.KnownProxies.Clear();
            o.KnownIPNetworks.Clear();
            foreach (var p in proxies) o.KnownProxies.Add(IPAddress.Parse(p.Trim()));
            foreach (var n in networks) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(n.Trim()));
        });
        return true;
    }
}
