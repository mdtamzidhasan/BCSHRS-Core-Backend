using BCSHRS.Options;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

namespace BCSHRS.Data;

public static class AuthServiceExtensions
{
    /// <summary>Admin (desktop user) tokens only; the user pages of the legacy admin site needed an admin session.</summary>
    public const string DesktopAdminPolicy = "DesktopAdmin";
    /// <summary>Audit logging L5: a desktop user with an active TT_SuperAdmin row (see <see cref="BCSHRS.Security.SuperAdminHandler"/>).</summary>
    public const string SuperAdminPolicy = "SuperAdmin";

    /// <summary>Identity (BCSHRS_idp) + the member login, OTP, tokens, password rules, forgot-password and permission policy.</summary>
    public static IServiceCollection AddBcshrsAuth(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<JwtOptions>(config.GetSection("Jwt"));
        services.Configure<SecurityPolicyOptions>(config.GetSection("Security"));
        services.Configure<OtpOptions>(config.GetSection("Otp"));
        services.Configure<SmsOptions>(config.GetSection("Sms"));
        services.Configure<EmailOptions>(config.GetSection("Email"));
        services.Configure<EmailVerificationOptions>(config.GetSection("EmailVerification"));

        services.AddIdpIdentity(config.GetConnectionString("Idp") ?? throw new InvalidOperationException("ConnectionStrings:Idp is not configured."));

        // the activity log (audit logging L2): dbo.ActivityLog in BCSHRS_idp, written in the background; see Services/AuditLogManager/ActivityLogService.cs
        services.AddBcshrsActivityLog();

        // The e-mail verification and password reset tokens of Identity are signed/encrypted with the Data Protection keys. When the key ring is not
        // kept (IIS app pool without a user profile, a second server, a redeploy that wipes the folder) every link sent before becomes invalid.
        // Production: set DataProtection:KeysPath (environment variable DataProtection__KeysPath) to a folder the app can write and that is backed up.
        var dataProtection = services.AddDataProtection().SetApplicationName("BCSHRS");
        var keysPath = config["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath)) dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

        services.AddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.AddHttpClient("sms", c => c.Timeout = TimeSpan.FromSeconds(20));

        services.AddScoped<LegacySql>();
        services.AddScoped<ICompanyLookup>(sp => sp.GetRequiredService<LegacySql>());
        services.AddScoped<IEmployeeDirectory, HrpackEmployeeDirectory>();
        services.AddScoped<IDesktopDirectory, HrpackDesktopDirectory>();
        services.AddScoped<DesktopSessionService>();
        services.AddScoped<AdminAuthService>();
        services.AddScoped<AdminPasswordService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<EmployeeBasicInfoService>();
        services.AddScoped<EmployeeSetupService>();
        services.AddScoped<EmployeeSaveService>();
        services.AddScoped<EmployeeJobService>();
        services.AddScoped<EmployeeJobSaveService>();
        services.AddScoped<ReportFoundationService>();
        services.AddScoped<VerticalReportService>();
        services.AddScoped<SalarySheetService>();
        services.AddScoped<CostAnalysisService>();
        services.AddScoped<Section50Service>();
        services.AddScoped<Section50MappingService>();
        services.AddScoped<ComponentGroupService>();
        services.Configure<RobiSmsOptions>(config.GetSection("RobiSms"));              // RobiSms:Username / Password / From from user-secrets or environment
        services.AddScoped<InstantMessageService>();
        services.AddScoped<PfYearService>();
        services.AddScoped<MemberContactService>();
        services.AddScoped<QuickContactService>();
        services.AddScoped<MemberProfileService>();
        services.AddScoped<PfBalanceUploadService>();
        services.AddScoped<PfProfitUploadService>();
        // L8: every instant SMS is a Message row (AuditingRobiSmsSender wraps the gateway)
        if (config.GetSection("Otp").Get<OtpOptions>()?.UseLogSender == true) services.AddScoped<LogRobiSmsSender>();
        else services.AddScoped<RobiSmsSender>();
        services.AddScoped<IRobiSmsSender>(sp => new AuditingRobiSmsSender(
            config.GetSection("Otp").Get<OtpOptions>()?.UseLogSender == true ? sp.GetRequiredService<LogRobiSmsSender>() : sp.GetRequiredService<RobiSmsSender>(), sp.GetService<IActivityLog>()));
        services.AddScoped<SalaryComponentSetupService>();
        services.AddScoped<AuditLogReportService>();
        services.AddScoped<SalaryWorkflowService>();
        services.AddSingleton<UploadStore>();
        services.AddScoped<UploadExcelService>();
        services.AddScoped<MemberReportService>();
        services.AddScoped<AdminHomeReportService>();
        // L9: big scope PDF prints run as background jobs (one at a time, no rate limit; PrintJobs:* in appsettings)
        services.Configure<PrintJobOptions>(config.GetSection("PrintJobs"));
        services.AddSingleton<PrintJobService>();
        services.AddHostedService(sp => sp.GetRequiredService<PrintJobService>());
        services.AddScoped<OtpService>();
        services.AddScoped<TokenService>();
        services.AddScoped<PasswordService>();
        services.AddScoped<PermissionService>();
        services.AddScoped<AuthService>();
        services.AddScoped<MathCaptchaService>();
        services.AddScoped<IRegistrationService, RegistrationService>();

        // real providers (Sms:* / Email:* from user-secrets or environment); Otp:UseLogSender = true is a development switch only
        // L8: every e-mail / SMS is a Message row (AuditingMessageSender wraps the sender; the message text is never logged)
        if (config.GetSection("Otp").Get<OtpOptions>()?.UseLogSender == true) services.AddScoped<LogMessageSender>();
        else services.AddScoped<RealMessageSender>();
        services.AddScoped<IMessageSender>(sp => new AuditingMessageSender(
            config.GetSection("Otp").Get<OtpOptions>()?.UseLogSender == true ? sp.GetRequiredService<LogMessageSender>() : sp.GetRequiredService<RealMessageSender>(), sp.GetService<IActivityLog>()));

        var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;                           // keep the claim names of the token: sub, name, role, companyCode ...
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = jwt.Issuer,
                ValidateAudience = true, ValidAudience = jwt.Audience,
                ValidateIssuerSigningKey = true, IssuerSigningKey = TokenService.SigningKey(jwt),
                ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "name", RoleClaimType = "role"
            };
        });

        services.AddAuthorization(o =>
        {
            o.AddPolicy(DesktopAdminPolicy, p => p.RequireAuthenticatedUser().RequireClaim("userType", TokenService.Desktop));
            o.AddPolicy(SuperAdminPolicy, p => p.RequireAuthenticatedUser().RequireClaim("userType", TokenService.Desktop).AddRequirements(new BCSHRS.Security.SuperAdminRequirement()));
        });
        services.AddScoped<BCSHRS.Security.SuperAdminService>();
        services.AddScoped<IAuthorizationHandler, BCSHRS.Security.SuperAdminHandler>();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        return services;
    }
}
