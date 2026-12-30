using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using NFA.Api.Authentication;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Logging;
using NFA.Api.Models;
using NFA.Api.Services;
using NFA.Api.Services.Agent;

if (SettingsEncryption.TryRunCommand(args)) return;   // dotnet NFA.Api.dll encrypt-config web.config

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
SettingsEncryption.AddDecrypted(config, builder.Environment.ContentRootPath);

// ---------------- Configuration (strongly typed, validated at start-up) ----------------
builder.Services.AddOptions<JwtOptions>().Bind(config.GetSection(JwtOptions.Section))
    .Validate(o => !string.IsNullOrWhiteSpace(o.SigningKey) && o.SigningKey.Length >= 32 && !o.SigningKey.StartsWith("__SET"), "Jwt:SigningKey must be set (32+ characters).")
    .Validate(o => o.AccessTokenMinutes is > 0 and <= 240, "Jwt:AccessTokenMinutes must be 1-240.")
    .ValidateOnStart();
builder.Services.AddOptions<LdapOptions>().Bind(config.GetSection(LdapOptions.Section))
    .Validate(o => !o.Enabled || (!string.IsNullOrWhiteSpace(o.Server) && !string.IsNullOrWhiteSpace(o.Domain)), "Ldap:Server and Ldap:Domain are required when LDAP is enabled.")
    .ValidateOnStart();
builder.Services.AddOptions<AzureAdOptions>().Bind(config.GetSection(AzureAdOptions.Section))
    .Validate(o => !o.Enabled || (Guid.TryParse(o.TenantId, out _) && Guid.TryParse(o.ClientId, out _)), "AzureAd:TenantId and ClientId must be GUIDs when SSO is enabled.")
    .ValidateOnStart();
builder.Services.Configure<CredentialStoreOptions>(config.GetSection(CredentialStoreOptions.Section));
builder.Services.Configure<ApplicationOptions>(config.GetSection(ApplicationOptions.Section));
builder.Services.Configure<AttachmentOptions>(config.GetSection(AttachmentOptions.Section));
builder.Services.Configure<NotificationOptions>(config.GetSection(NotificationOptions.Section));
builder.Services.Configure<FirebaseOptions>(config.GetSection(FirebaseOptions.Section));
builder.Services.Configure<AppLoggingOptions>(config.GetSection(AppLoggingOptions.Section));
builder.Services.Configure<RateLimitingOptions>(config.GetSection(RateLimitingOptions.Section));
builder.Services.Configure<AgentOptions>(config.GetSection(AgentOptions.Section));
builder.Services.Configure<OracleReportOptions>(config.GetSection(OracleReportOptions.Section));
builder.Services.Configure<EmployeeMasterOptions>(config.GetSection(EmployeeMasterOptions.Section));
builder.Services.Configure<ReleaseStrategyOptions>(config.GetSection(ReleaseStrategyOptions.Section));
builder.Services.Configure<MasterPasswordOptions>(config.GetSection(MasterPasswordOptions.Section));
// Break-glass password: a developer machine accepts any prefix, a server only a private one of 12+ characters.
builder.Services.PostConfigure<MasterPasswordOptions>(o => o.MinPrefixLength = builder.Environment.IsDevelopment() ? 1 : MasterPasswordOptions.ServerMinPrefixLength);
builder.Services.AddSingleton<LoginThrottle>();
if (string.IsNullOrWhiteSpace(config.GetConnectionString("NfaDb")) || config.GetConnectionString("NfaDb")!.Contains("__SET"))
    throw new InvalidOperationException("ConnectionStrings:NfaDb must be configured (environment variable ConnectionStrings__NfaDb or user-secrets).");

// ---------------- Logging: console + daily text files + ApplicationLogs table ----------------
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDailyFile();
builder.Services.AddSingleton<ISensitiveDataMasker, SensitiveDataMasker>();
builder.Services.AddSingleton<ApplicationLogQueue>();
builder.Services.AddSingleton<IApplicationLogQueue>(sp => sp.GetRequiredService<ApplicationLogQueue>());
builder.Services.AddHostedService<ApplicationLogWriter>();

// ---------------- Data access ----------------
builder.Services.AddSingleton<IDbConnectionFactory, SqlConnectionFactory>();
builder.Services.AddScoped<IDbExecutor, DbExecutor>();

// ---------------- Authentication / authorisation ----------------
builder.Services.AddNfaAuthentication(config);

// ---------------- Business services ----------------
builder.Services.AddScoped<IEmployeeMasterSource, EmployeeMasterSource>();
builder.Services.AddScoped<IEmployeeMirrorStore, EmployeeMirrorStore>();
builder.Services.AddScoped<IEmployeeSyncService, EmployeeSyncService>();
builder.Services.AddScoped<IEmployeeUserSyncService, EmployeeUserSyncService>();
builder.Services.AddSingleton<IHr4uIssueLog, Hr4uIssueLog>();
builder.Services.AddScoped<IHr4uDiscrepancyService, Hr4uDiscrepancyService>();
builder.Services.AddScoped<IEmployeeProvisioningService, EmployeeProvisioningService>();
builder.Services.AddScoped<IUserDirectory, UserDirectory>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ScreenResolver>();
builder.Services.AddScoped<NfaQueries>();
builder.Services.AddScoped<ILookupService, LookupService>();
builder.Services.AddScoped<IMenuService, MenuService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<INotificationFeedService, NotificationFeedService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IPushNotificationService, PushNotificationService>();
builder.Services.AddScoped<INfaDocumentService, NfaDocumentService>();
builder.Services.AddScoped<IAttachmentService, AttachmentService>();
builder.Services.AddScoped<IApprovalService, ApprovalService>();
builder.Services.AddScoped<IPeerReviewService, PeerReviewService>();
builder.Services.AddScoped<INfaLogService, NfaLogService>();
builder.Services.AddScoped<IUserAdminService, UserAdminService>();
builder.Services.AddScoped<IMasterDataService, MasterDataService>();
builder.Services.AddScoped<IMasterTableService, MasterTableService>();
builder.Services.AddScoped<IGroupAdminService, GroupAdminService>();
builder.Services.AddScoped<IRuleAdminService, RuleAdminService>();
builder.Services.AddScoped<IAccessAdminService, AccessAdminService>();
builder.Services.AddScoped<ITemplateService, TemplateService>();
builder.Services.AddScoped<IUserMasterReviewService, UserMasterReviewService>();
builder.Services.AddScoped<UnitScope>();
builder.Services.AddScoped<IRoutingAdminService, RoutingAdminService>();
builder.Services.AddScoped<IReleaseStrategyService, ReleaseStrategyService>();
builder.Services.AddScoped<IReleasePlanAdminService, ReleasePlanAdminService>();
builder.Services.AddScoped<ISeparationService, SeparationService>();
builder.Services.AddScoped<MailDispatcher>();
builder.Services.AddSingleton<NotificationStream>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<NotificationStream>());
builder.Services.AddSingleton<NFA.Api.Services.Scheduler.JobRunTracker>();
builder.Services.AddScoped<ISchedulerService, SchedulerService>();
builder.Services.AddSingleton<NFA.Api.Services.Scheduler.JobErrorFiles>();
builder.Services.AddSingleton<NFA.Api.Services.Scheduler.JobFailureMail>();
builder.Services.AddScoped<NFA.Api.Services.Scheduler.JobEndpoints>();
builder.Services.AddHostedService<NFA.Api.Services.Scheduler.SchedulerHostedService>();
builder.Services.AddHttpClient<IOracleEmployeeService, OracleEmployeeService>((sp, client) =>
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<OracleReportOptions>>().Value.TimeoutSeconds, 5, 600)));

// NAFA chat assistant
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<AgentQueryParser>();
builder.Services.AddHttpClient<AzureOpenAiInterpreter>();
builder.Services.AddHttpClient<IClarificationValidationService, ClarificationValidationService>();
builder.Services.AddSingleton<IAgentExportStore, AgentExportStore>();
builder.Services.AddScoped<AgentReadOnlyDb>();
builder.Services.AddScoped<AgentQueryRepository>();
builder.Services.AddScoped<INafaAgentService, NafaAgentService>();

// ---------------- MVC + JSON + validation envelope ----------------
builder.Services.AddControllers(o => o.Filters.Add<PlainTextInputFilter>())
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        o.JsonSerializerOptions.Converters.Add(new LenientIntConverter());
        o.JsonSerializerOptions.Converters.Add(new LenientNullableIntConverter());
        o.JsonSerializerOptions.Converters.Add(new LenientLongConverter());
        o.JsonSerializerOptions.Converters.Add(new LenientNullableLongConverter());
        o.JsonSerializerOptions.Converters.Add(new LenientDecimalConverter());
        o.JsonSerializerOptions.Converters.Add(new LenientStringConverter());
    })
    .ConfigureApiBehaviorOptions(o =>
    {
        o.InvalidModelStateResponseFactory = ctx =>
        {
            // Parser/converter messages can expose internals – replace them with a neutral text.
            static string Clean(string m) => string.IsNullOrWhiteSpace(m) || m.Contains("JSON", StringComparison.OrdinalIgnoreCase)
                || m.Contains("LineNumber", StringComparison.Ordinal) || m.Contains("could not be converted", StringComparison.OrdinalIgnoreCase)
                ? "Invalid value." : m;
            var malformed = ctx.ModelState.Values.SelectMany(v => v.Errors).Any(e => e.Exception is System.Text.Json.JsonException
                || (e.ErrorMessage ?? string.Empty).Contains("JSON", StringComparison.OrdinalIgnoreCase));
            var errors = ctx.ModelState.Where(kv => kv.Value?.Errors.Count > 0 && kv.Key is not ("request" or "$"))
                .ToDictionary(kv => string.IsNullOrEmpty(kv.Key) ? "body" : char.ToLowerInvariant(kv.Key.TrimStart('$', '.')[0]) + kv.Key.TrimStart('$', '.')[1..],
                    kv => kv.Value!.Errors.Select(e => Clean(e.ErrorMessage)).Distinct().ToArray());
            var first = malformed
                ? "The request body is not valid. Please check the data and try again."
                : errors.Values.SelectMany(v => v).FirstOrDefault() ?? "Please check the data and try again.";
            var body = ApiResponse<object>.Fail(StatusCodes.Status400BadRequest, first, errors.Count == 0 ? null : errors, CorrelationIdMiddleware.Get(ctx.HttpContext));
            return new BadRequestObjectResult(body);
        };
    });

// ---------------- CORS (only needed when the SPA is served from another origin) ----------------
var cors = config.GetSection(CorsSettings.Section).Get<CorsSettings>() ?? new CorsSettings();
var mobile = config.GetSection(MobileAppOptions.Section).Get<MobileAppOptions>() ?? new MobileAppOptions();
var origins = mobile.Enabled && !string.IsNullOrWhiteSpace(mobile.Origin) ? cors.AllowedOrigins.Append(mobile.Origin.TrimEnd('/')).Distinct().ToArray() : cors.AllowedOrigins;
builder.Services.AddCors(o => o.AddPolicy("spa", p => p.WithOrigins(origins)
    .WithMethods("GET", "POST", "PUT", "DELETE").WithHeaders("Authorization", "Content-Type", "X-Correlation-ID", "X-Requested-With", MethodOverrideMiddleware.HeaderName)
    .WithExposedHeaders("X-Correlation-ID", "Content-Disposition").AllowCredentials()));

// ---------------- Rate limiting ----------------
var rl = config.GetSection(RateLimitingOptions.Section).Get<RateLimitingOptions>() ?? new RateLimitingOptions();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(
            ApiResponse<object>.Fail(429, "Too many requests. Please wait a moment and try again.", null, CorrelationIdMiddleware.Get(ctx.HttpContext)),
            JsonDefaults.Options), ct);
    };
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = rl.AuthPermitLimit, Window = TimeSpan.FromSeconds(rl.AuthWindowSeconds), QueueLimit = 0 }));
    // Actions that send mail to other people.
    o.AddPolicy("mail", http => RateLimitPartition.GetFixedWindowLimiter(http.User.FindFirst(NfaClaims.UserId)?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("agent", http => RateLimitPartition.GetFixedWindowLimiter(http.User.FindFirst(NfaClaims.UserId)?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = rl.AgentPermitLimit, Window = TimeSpan.FromSeconds(rl.AgentWindowSeconds), QueueLimit = 0 }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirst(NfaClaims.UserId)?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = rl.ApiPermitLimit, Window = TimeSpan.FromSeconds(rl.ApiWindowSeconds), QueueLimit = 0 }));
});

// ---------------- Reverse proxy (IIS / Nginx) ----------------
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
    foreach (var proxy in config.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
        if (System.Net.IPAddress.TryParse(proxy, out var ip)) o.KnownProxies.Add(ip);
    if (o.KnownProxies.Count == 0) o.KnownProxies.Add(System.Net.IPAddress.Loopback);
});
builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Limits.MaxRequestBodySize = 12 * 1024 * 1024; });

// ---------------- Swagger ----------------
// API documentation is served on developer machines only.
var swaggerEnabled = builder.Environment.IsDevelopment() && config.GetValue("Swagger:Enabled", true);
builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(365));
if (swaggerEnabled)
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(c =>
    {
        c.SwaggerDoc("v1", new OpenApiInfo { Title = "NFA (Notes For Approval) API", Version = "v1", Description = "Dalmia Bharat – NFA module. All responses use the standard envelope." });
        c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
            Description = "Paste the accessToken returned by POST /api/auth/ldap/login.",
        });
        c.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            { new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }, Array.Empty<string>() },
        });
        var xml = Path.Combine(AppContext.BaseDirectory, "NFA.Api.xml");
        if (File.Exists(xml)) c.IncludeXmlComments(xml);
    });
}

var app = builder.Build();

// The state of the break-glass password is written at every start, so that nobody has to guess why it works or does not work.
foreach (var text in SettingsEncryption.Repaired) app.Logger.LogWarning("Configuration: {Text}", text);
var breakGlass = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MasterPasswordOptions>>().Value;
if (breakGlass.Usable) app.Logger.LogWarning("Break-glass password is ON: whoever knows it can sign in as any active user. Switch it off after use (Auth:MasterPassword:Enabled).");
else if (breakGlass.Enabled) app.Logger.LogWarning("Break-glass password is switched on but does not work: Auth:MasterPassword:Prefix needs at least {Min} characters in environment {Environment}.", breakGlass.MinPrefixLength, app.Environment.EnvironmentName);
else app.Logger.LogWarning("Break-glass password is OFF: Auth:MasterPassword:Enabled is not true in environment {Environment}.", app.Environment.EnvironmentName);

// ---------------- Pipeline (order matters) ----------------
app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<MethodOverrideMiddleware>();   // before the log and the routing, so both see the real method
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<RequestResponseLoggingMiddleware>();
app.UseMiddleware<GlobalExceptionMiddleware>();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();

//if (swaggerEnabled)
//{
//    app.UseSwagger();
//    app.UseSwaggerUI(c => { c.SwaggerEndpoint("/swagger/v1/swagger.json", "NFA API v1"); c.DocumentTitle = "NFA API"; });
//}
if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("v1/swagger.json", "NFA API V1 (QA) 1.0");
        c.RoutePrefix = "swagger";
        c.DocumentTitle = "NFA API QA";
    });
}

// Optional: host the built React app (Frontend/dist copied to wwwroot) from the same site.
// Cache rules: index.html / version.json are never cached (so a redeploy shows at once);
// files under /assets revalidate hourly (hashed bundles get a new name each build anyway).
var spaStaticOptions = new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var h = ctx.Context.Response.Headers;
        var path = ctx.Context.Request.Path.Value ?? string.Empty;
        if (path.Contains("/assets/", StringComparison.OrdinalIgnoreCase))
        {
            h.CacheControl = "public, max-age=3600";
        }
        else
        {
            h.CacheControl = "no-cache, no-store, must-revalidate";
            h.Pragma = "no-cache";
            h.Expires = "0";
        }
    },
};
app.UseDefaultFiles();
app.UseStaticFiles(spaStaticOptions);

app.UseRouting();
app.UseCors("spa");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();
// Unknown /api routes → JSON 404 envelope; everything else → SPA index.html (client-side routing).
app.Map("/api/{**path}", (HttpContext http) => Results.Json(
    ApiResponse<object>.Fail(404, "The requested API endpoint was not found.", null, CorrelationIdMiddleware.Get(http)), JsonDefaults.Options, statusCode: 404)).AllowAnonymous();
app.MapFallbackToFile("index.html", spaStaticOptions).AllowAnonymous();

// A missing database script would show up as an unclear error on many screens.
app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
{
    try
    {
        using var scope = app.Services.CreateScope();
        var ok = await scope.ServiceProvider.GetRequiredService<IDbExecutor>().ExecuteScalarAsync(
            "SELECT CASE WHEN COL_LENGTH('dbo.NFA_USER_MASTER', 'NUM_SUPER_USER') IS NOT NULL AND OBJECT_ID('dbo.NFA_RULE_USER_TYPE') IS NOT NULL AND OBJECT_ID('dbo.NFA_V_DEPARTMENT') IS NOT NULL THEN 1 ELSE 0 END");
        if (Convert.ToInt32(ok) == 1 && Convert.ToInt32(await scope.ServiceProvider.GetRequiredService<IDbExecutor>().ExecuteScalarAsync($"SELECT COUNT(1) FROM NFA_RULE_MASTER M WHERE NRM_CODE = '{RuleCodes.UniversalMdm}' AND EXISTS (SELECT 1 FROM NFA_RULE_ITEM I WHERE I.NRI_RULE_ID = M.NRM_ID)")) == 0)
            app.Logger.LogCritical("The database scripts 'NFA DB Change SQL8.sql' and 'SQL9.sql' have not been run on this database. Rules 12 and 13 (MDM users) give no access.");
        if (Convert.ToInt32(ok) != 1) app.Logger.LogCritical("The database script 'NFA DB Change SQL7.sql' has not been run on this database. Sign-in and most screens do not work until it is.");
    }
    catch (Exception ex) { app.Logger.LogError(ex, "The database could not be checked at the start"); }
}));

app.Run();

/// <summary>Entry point marker for integration tests (WebApplicationFactory).</summary>
public partial class Program;
