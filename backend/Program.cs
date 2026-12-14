using BCSHRS.Data;
using BCSHRS.Security;

var builder = WebApplication.CreateBuilder(args);

// the legacy log file (log4net "BCSHRS_Log"): Logging:File:Path, empty = off
if (builder.Configuration["Logging:File:Path"] is { Length: > 0 } logPath)
    builder.Logging.AddProvider(new FileLoggerProvider(logPath,
        builder.Configuration.GetValue("Logging:File:MaxSizeKB", 500), builder.Configuration.GetValue("Logging:File:MaxBackups", 2), builder.Configuration.GetValue("Logging:File:DetailLog", true)));

// the technical log (NEW): one JSON line per log entry in a daily file, kept AppLog:RetainDays (90) days; see Services/Utility/AppLogging.cs
var appLogPath = builder.AddBcshrsAppLog();

builder.Services.AddControllers();

// ASP.NET Core Identity (BCSHRS_idp) + member login, OTP, JWT, password rules, forgot-password, permission policy
builder.Services.AddBcshrsAuth(builder.Configuration);

builder.Services.AddOpenApi();

// new security layer (see Security/RateLimiting.cs, Security/SecurityHeaders.cs): rate limits per account + a loose one per IP, HSTS, real client IP behind a known proxy, no Server header
builder.Services.AddBcshrsRateLimiting(builder.Configuration);
var behindProxy = builder.Services.AddBcshrsForwardedHeaders(builder.Configuration);
builder.Services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(builder.Configuration.GetValue("Security:HstsMaxAgeDays", 180)); o.IncludeSubDomains = false; o.Preload = false; });
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);

// CORS for the React front end (BCSHRS-REACT). Origins: Cors:AllowedOrigins (appsettings / environment); default = Vite dev server.
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:5173"];
builder.Services.AddCors(o => o.AddPolicy("react", p => p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

// first: behind a known proxy the client IP and scheme come from X-Forwarded-For / -Proto (login log, rate limits, HTTPS redirect)
if (behindProxy) app.UseForwardedHeaders();

// one log line per request (method, path without query, status, ms, user, company, IP) + the X-Correlation-Id header; before the error pages so it sees the final status
app.UseBcshrsRequestLog();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHsts();
}

// legacy Web.config: customErrors (500, 403, 404) and the header X-Frame-Options: SAMEORIGIN (see LegacyWebDefaults)
app.UseLegacyErrorPages();
app.UseLegacyHeaders();
app.UseSecurityHeaders();

app.UseHttpsRedirection();

app.UseCors("react");
app.UseRateLimiter();

// Company images saved by "Upload Header" (images/{code}_header.png ...) are served from the upload root (Upload:RootPath, default wwwroot).
var uploadRoot = BCSHRS.Controllers.AdminPages.AdminMiscController.UploadRoot(app.Configuration, app.Environment);
Directory.CreateDirectory(uploadRoot);
app.UseStaticFiles(new StaticFileOptions { FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(uploadRoot) });

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

AppLogging.LogStartup(app, appLogPath);

app.Run();
