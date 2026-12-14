using AnalysisITC.Core.Interpretation;
using AnalysisITC.Core.Viewer;
using AnalysisITC.Core.DataReaders;
using AnalysisITC.Web;
using System.Globalization;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

const long MaxUploadBytes = 50L * 1024 * 1024;
const string ViewerBuild = "2026.09.11-preset-descriptions.1";
const string InterpretationRateLimitPolicy = "interpretation-generation";
const string RegistrationSubmissionRateLimitPolicy = "registration-submission";
const string RegistrationActivationRateLimitPolicy = "registration-activation";

// The scheduled report is independent of the web host and provider registration.
if (args.Length > 0 && args[0] is "status-email" or "download-counts")
{
    var commandConfiguration = StatusEmailConfigurationLoader.Build();
    var commandOptions = new InterpretationOptions();
    commandConfiguration.GetSection(InterpretationOptions.SectionName).Bind(commandOptions);
    if (args[0] == "download-counts")
    {
        Environment.ExitCode = await DownloadStatisticsCommands.RunAsync(args.Skip(1).ToArray(),
            commandOptions.DownloadStatistics, Console.Out, Console.Error);
        return;
    }
    var values = Options.Create(commandOptions);
    var commandAvailability = new RegistrationAvailability(values);
    var commandOperators = new OperatorCodeRegistry(values, NullLogger<OperatorCodeRegistry>.Instance);
    var commandInterpretationAvailability = new InterpretationServiceAvailability(values);
    var commandDiagnostic = new RegistrationPipelineDiagnostic(values.Value.Registration, values.Value.UsageLog.DatabasePath,
        commandAvailability, commandInterpretationAvailability);
    var commandSummary = new RegistrationSummaryService(values, commandAvailability, commandInterpretationAvailability);
    var commandStorage = new StorageCapacityService(values);
    var reporter = new DailyStatusEmail(
        new InterpretationUsageStore(values, NullLogger<InterpretationUsageStore>.Instance),
        commandInterpretationAvailability, values, commandOperators, commandDiagnostic, commandSummary, commandStorage);
    Environment.ExitCode = await DailyStatusEmail.RunAsync(args.Skip(1).ToArray(), reporter, Console.Out, Console.Error);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOptions<InterpretationOptions>()
    .Bind(builder.Configuration.GetSection(InterpretationOptions.SectionName))
    .Validate(options => options.RateLimit is not null, "Interpretation rate-limit settings are required.")
    .Validate(options => options.RateLimit?.PermitLimit > 0, "Interpretation rate-limit permit count must be positive.")
    .Validate(options => options.RateLimit?.WindowSeconds > 0, "Interpretation rate-limit window must be positive.")
    .Validate(options => options.Registration.ActivationLifetimeHours is > 0 and <= 168, "Registration activation lifetime must be between 1 and 168 hours.")
    .Validate(options => options.Registration.ResendCooldownMinutes is > 0 and <= 1440, "Registration resend cooldown must be between 1 and 1440 minutes.")
    .Validate(options => options.Registration.SubmissionPermitLimit > 0 && options.Registration.SubmissionWindowSeconds > 0,
        "Registration submission rate-limit settings must be positive.")
    .Validate(options => options.Registration.ActivationPermitLimit > 0 && options.Registration.ActivationWindowSeconds > 0,
        "Registration activation rate-limit settings must be positive.")
    .Validate(options => options.OpenAI is not null, "OpenAI interpretation settings are required.")
    .Validate(options => options.OpenAI?.TimeoutSeconds is > 0 and <= 600, "OpenAI timeout must be between 1 and 600 seconds.")
    .Validate(options => options.OpenAI?.MaxOutputTokens is > 0 and <= 100000, "OpenAI output-token limit must be positive and bounded.")
    .Validate(options => options.OpenAI?.MaxFileSearchResults is > 0 and <= 50, "OpenAI file-search result limit must be between 1 and 50.")
    .Validate(options => string.IsNullOrWhiteSpace(options.OpenAI?.VectorStoreId)
        || (options.OpenAI.VectorStoreId.StartsWith("vs_", StringComparison.Ordinal)
            && options.OpenAI.VectorStoreId.Length > 3), "The OpenAI vector-store ID must begin with 'vs_'.")
    .Validate(options => Uri.TryCreate(options.OpenAI?.Endpoint, UriKind.Absolute, out var endpoint)
        && endpoint.Scheme == Uri.UriSchemeHttps, "The OpenAI endpoint must be an absolute HTTPS URI.")
    .ValidateOnStart();
builder.Services.AddOptions<ViewerUploadOptions>()
    .Bind(builder.Configuration.GetSection(ViewerUploadOptions.SectionName))
    .Validate(options => options.ActiveUploads == 1, "ViewerUpload.ActiveUploads must be 1.")
    .Validate(options => options.QueueLimit >= 0, "ViewerUpload.QueueLimit must be nonnegative.")
    .Validate(options => options.QueueWaitTimeoutSeconds is > 0 and <= 4_294_967,
        "ViewerUpload.QueueWaitTimeoutSeconds must be between 1 and 4294967 seconds.")
    .Validate(options => options.TransferTimeoutSeconds is > 0 and <= 4_294_967,
        "ViewerUpload.TransferTimeoutSeconds must be between 1 and 4294967 seconds.")
    .Validate(options => options.ExpandedArchiveBytes > 0 && options.IndividualMaterializedPayloadBytes > 0
        && options.IndividualJsonPayloadBytes > 0 && options.CumulativeJsonBytes > 0 && options.CumulativeBinaryBytes > 0
        && options.TotalRestoredSamples > 0 && options.RootComponents > 0 && options.BootstrapReplicates > 0
        && options.InjectionRecords > 0 && options.ViewerArrayBytes > 0, "ViewerUpload resource limits must be positive.")
    .Validate(options => options.ExpandedArchiveBytes <= 2L * 1024 * 1024 * 1024
        && options.IndividualMaterializedPayloadBytes <= 512L * 1024 * 1024, "ViewerUpload resource limits exceed the absolute archive policy.")
    .ValidateOnStart();
builder.Services.AddSingleton<InterpretationRequestReader>();
builder.Services.AddScoped<InterpretationRelayService>();
builder.Services.AddSingleton<PublicAccessRegistry>();
builder.Services.AddSingleton<OperatorCodeRegistry>();
builder.Services.AddSingleton<GenerationPresetRegistry>();
builder.Services.AddSingleton<InterpretationUsageStore>();
builder.Services.AddSingleton<InterpretationQuotaService>();
builder.Services.AddSingleton<PublicQuotaService>();
builder.Services.AddSingleton<InterpretationServiceAvailability>();
builder.Services.AddSingleton<DailyStatusEmail>();
builder.Services.AddSingleton<HealthCheckService>();
builder.Services.AddSingleton<SelfRegistrationStore>();
builder.Services.AddSingleton<RegistrationRetentionService>();
builder.Services.AddSingleton<RegistrationAvailability>();
builder.Services.AddSingleton<RegistrationPipelineDiagnostic>();
builder.Services.AddSingleton<RegistrationSummaryService>();
builder.Services.AddSingleton<StorageCapacityService>();
builder.Services.AddSingleton<OperatorTombstoneRegistry>();
builder.Services.AddHttpClient("turnstile", client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHttpClient("resend-registration", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient(ProviderApiAccessCheck.ClientName, client => client.Timeout = TimeSpan.FromSeconds(8))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddSingleton<TurnstileVerifier>();
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("FT-ITC.PublicRegistration");
var registrationConfiguration = builder.Configuration.GetSection(InterpretationOptions.SectionName)
    .GetSection(nameof(InterpretationOptions.Registration)).Get<RegistrationOptions>() ?? new();
if (registrationConfiguration.Enabled && !string.IsNullOrWhiteSpace(registrationConfiguration.DataProtectionKeysPath))
{
    Directory.CreateDirectory(registrationConfiguration.DataProtectionKeysPath);
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(registrationConfiguration.DataProtectionKeysPath));
}
builder.Services.AddSingleton<RegistrationDeliveryOutbox>();
builder.Services.AddSingleton<RegistrationMailSender>();
builder.Services.AddHostedService<RegistrationDeliveryWorker>();
var openAIConfiguration = builder.Configuration
    .GetSection(InterpretationOptions.SectionName)
    .GetSection(nameof(InterpretationOptions.OpenAI))
    .Get<OpenAIInterpretationOptions>();
if (openAIConfiguration?.IsConfigured == true)
{
    builder.Services.AddHttpClient<OpenAIInterpretationProvider>((services, client) =>
    {
        var settings = services.GetRequiredService<IOptions<InterpretationOptions>>().Value.OpenAI;
        client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
    });
    builder.Services.AddScoped<IAnalysisInterpretationProvider>(services =>
        services.GetRequiredService<OpenAIInterpretationProvider>());
}
var mistralConfiguration = builder.Configuration.GetSection(InterpretationOptions.SectionName)
    .GetSection(nameof(InterpretationOptions.Mistral)).Get<MistralInterpretationOptions>();
if (mistralConfiguration?.IsConfigured == true)
{
    builder.Services.AddHttpClient<MistralInterpretationProvider>(client => client.Timeout = Timeout.InfiniteTimeSpan);
    builder.Services.AddScoped<IAnalysisInterpretationProvider>(services => services.GetRequiredService<MistralInterpretationProvider>());
}
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        }

        var registration = context.HttpContext.Request.Path.StartsWithSegments("/api/registration");
        await Problem(
            StatusCodes.Status429TooManyRequests,
            registration ? "registration_rate_limited" : "interpretation_rate_limited",
            registration
                ? "Too many registration requests were received from this network. Try again later."
                : "Too many interpretation requests were received from this network. Try again later.",
            registration ? "Registration rate limit reached" : "Interpretation rate limit reached")
            .ExecuteAsync(context.HttpContext);
    };
    options.AddPolicy(InterpretationRateLimitPolicy, context =>
    {
            var authentication = context.RequestServices
            .GetRequiredService<OperatorCodeRegistry>()
            .Authenticate(context.Request.Headers.Authorization.FirstOrDefault());
        if (authentication.IsAuthorized && authentication.AccessTier == InterpretationAccessTiers.Administrator)
            return RateLimitPartition.GetNoLimiter<string>("administrator:" + authentication.OperatorCodeId);

        var settings = context.RequestServices
            .GetRequiredService<IOptions<InterpretationOptions>>()
            .Value.RateLimit;
        return RateLimitPartition.GetFixedWindowLimiter(NetworkPartition(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = settings.PermitLimit,
            Window = TimeSpan.FromSeconds(settings.WindowSeconds),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true,
        });
    });
    options.AddPolicy(RegistrationSubmissionRateLimitPolicy, context =>
    {
        var settings = context.RequestServices.GetRequiredService<IOptions<InterpretationOptions>>().Value.Registration;
        return RateLimitPartition.GetFixedWindowLimiter(NetworkPartition(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = settings.SubmissionPermitLimit,
            Window = TimeSpan.FromSeconds(settings.SubmissionWindowSeconds),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true,
        });
    });
    options.AddPolicy(RegistrationActivationRateLimitPolicy, context =>
    {
        var settings = context.RequestServices.GetRequiredService<IOptions<InterpretationOptions>>().Value.Registration;
        return RateLimitPartition.GetFixedWindowLimiter(NetworkPartition(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = settings.ActivationPermitLimit,
            Window = TimeSpan.FromSeconds(settings.ActivationWindowSeconds),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true,
        });
    });
});
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
});
builder.Services.AddSingleton<ViewerDocumentReader>();
builder.Services.AddSingleton<ViewerUploadAdmission>();
builder.Services.AddSingleton(TimeProvider.System);
var desktopUsage = builder.Configuration.GetSection("DesktopUsage").Get<DesktopUsageOptions>() ?? new();
if (desktopUsage.Enabled)
{
    builder.Services.AddSingleton(services =>
        new DesktopUsageStore(desktopUsage.DatabasePath, services.GetRequiredService<TimeProvider>()));
    builder.Services.AddHostedService<DesktopUsageFinalizer>();
}
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = MaxUploadBytes + 1024 * 1024);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = MaxUploadBytes + 1024 * 1024);

var app = builder.Build();

if (args.Length > 0 && args[0] == "desktop-usage")
{
    if (!desktopUsage.Enabled)
    {
        Console.Error.WriteLine("Desktop usage collection is disabled.");
        Environment.ExitCode = 1;
        return;
    }
    Environment.ExitCode = await DesktopUsageCommands.RunAsync(args.Skip(1).ToArray(),
        app.Services.GetRequiredService<DesktopUsageStore>(), Console.Out, Console.Error);
    return;
}

if (args.Length > 0 && InterpretationAdminCommands.IsCommandMode(args[0]))
{
    Environment.ExitCode = args[0] == "admin"
        ? await InteractiveAdminTool.RunAsync(app.Services, Console.In, Console.Out)
        : await InterpretationAdminCommands.RunAsync(args, app.Services, Console.Out, Console.Error);
    return;
}

// Reconcile registrations created by older delivery flows without replacing their credentials.
// Keep disabled registration completely inert so normal viewer/test hosts do not need its storage paths.
if (registrationConfiguration.Enabled)
    app.Services.GetRequiredService<RegistrationDeliveryOutbox>()
        .ReconcileActiveAccounts(app.Services.GetRequiredService<OperatorCodeRegistry>().List());

// Caddy connects from loopback, which ForwardedHeadersMiddleware trusts by default.
// Apply these headers before middleware that depends on the public request scheme.
app.UseForwardedHeaders();
app.UseExceptionHandler("/error");
app.UseRouting();
app.UseMiddleware<ViewerUploadAdmissionMiddleware>();

app.Use(async (context, next) =>
{
    context.Response.Headers["X-FTITC-Viewer-Build"] = ViewerBuild;
    if (HttpMethods.IsGet(context.Request.Method) &&
        (context.Request.Path == "/" || context.Request.Path == "/index.html"))
    {
        context.Response.Headers.CacheControl = "no-store, max-age=0";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers.Expires = "0";
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        context.Context.Response.Headers.CacheControl = "no-store, max-age=0";
        context.Context.Response.Headers.Pragma = "no-cache";
        context.Context.Response.Headers.Expires = "0";
    },
});
app.UseRateLimiter();
app.UseAntiforgery();

if (desktopUsage.Enabled)
    app.MapPost("/api/usage/launch", DesktopUsageEndpoint.ReceiveAsync);

// These diagnostics are deliberately loopback-only. Caddy adds forwarded headers to public
// requests, so requiring their absence keeps the endpoint inaccessible through the public site.
app.MapGet("/api/internal/health", async (HttpContext context, HealthCheckService health,
    IOptions<InterpretationOptions> configured, IHttpClientFactory clients) =>
{
    if (!IsInternalHealthRequest(context)) return Results.NotFound();
    var report = health.RunNonBillable();
    using var client = clients.CreateClient(ProviderApiAccessCheck.ClientName);
    var providerAccess = await ProviderApiAccessCheck.RunAsync(configured.Value, client, context.RequestAborted);
    var groups = report.Groups.Append(providerAccess).ToArray();
    return Results.Ok(new
    {
        checkedAtUtc = report.CheckedAtUtc,
        overall = groups.SelectMany(group => group.Checks).Any(check => check.State is HealthCheckState.Warning or HealthCheckState.Fail)
            ? "attention" : "healthy",
        groups = groups.Select(group => new
        {
            name = group.Name,
            checks = group.Checks.Select(check => new { id = check.Id, name = check.Name, state = check.State.ToString().ToLowerInvariant(), reason = check.Reason })
        })
    });
}).DisableAntiforgery();

app.MapPost("/api/internal/health/provider-probe", (HttpContext context) =>
{
    if (!IsInternalHealthRequest(context)) return Results.NotFound();
    // The status-email process submits its live diagnostic through the normal public
    // generation endpoint and owns the daily claim; this route never dispatches a provider.
    return Results.Json(new { state = "skipped", reason = "provider probe is owned by the scheduled status-email process" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}).DisableAntiforgery();

app.MapGet("/assets/ft-itc-icon-32.png", (HttpContext context) => ViewerIcon(context, "ft-itc-icon-32.png"));
app.MapGet("/assets/ft-itc-icon-64.png", (HttpContext context) => ViewerIcon(context, "ft-itc-icon-64.png"));
app.MapGet("/assets/ft-itc-icon-256.png", (HttpContext context) => ViewerIcon(context, "ft-itc-icon-256.png"));

app.MapMethods("/api/viewer/token", ["GET", "HEAD"], (HttpContext context, IAntiforgery antiforgery) =>
{
    var tokens = antiforgery.GetAndStoreTokens(context);
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new { requestToken = tokens.RequestToken });
});

app.MapGet("/api/interpretation/status", (
    IOptions<InterpretationOptions> options,
    InterpretationRelayService relay, InterpretationServiceAvailability availability) =>
{
    var policy = availability.Read();
    var status = policy.Status == "retired" ? "retired" : policy.IsAvailable && options.Value.Enabled && relay.IsConfigured ? "available" : "temporarily_unavailable";
    var message = policy.Message ?? (status == "retired" ? "Hosted interpretation generation has ended." : status == "temporarily_unavailable" ? "Interpretation generation is temporarily unavailable." : null);
    return Results.Ok(new { available = status == "available", status, message, updatedAtUtc = policy.UpdatedAtUtc,
        requestSchemaVersion = FtItcInterpretationClient.RequestSchemaVersion, responseSchemaVersion = FtItcInterpretationClient.ResponseSchemaVersion,
        currentPackageSchemaVersion = AnalysisInterpretationPackageBuilder.PackageSchemaVersion,
        supportedPackageSchemaVersions = AnalysisInterpretationPackageBuilder.SupportedPackageSchemaVersions,
        supportedRequestSchemaVersions = new[] { FtItcInterpretationClient.RequestSchemaVersion, FtItcInterpretationClient.VersionSixRequestSchemaVersion, FtItcInterpretationClient.PreviousRequestSchemaVersion, FtItcInterpretationClient.TransitionalRequestSchemaVersion, FtItcInterpretationClient.LegacyRequestSchemaVersion } });
});

app.MapGet("/api/registration/status", (IOptions<InterpretationOptions> configured, InterpretationServiceAvailability availability, RegistrationAvailability registrationAvailability) =>
{
    var registration = configured.Value.Registration;
    var interpretationRetired = availability.Read().Status == "retired";
    var available = registration.Enabled && registrationAvailability.IsEnabled && !interpretationRetired && !string.IsNullOrWhiteSpace(registration.SiteKey);
    return Results.Ok(new
    {
        available,
        message = available ? null : interpretationRetired
            ? "Registration is unavailable because hosted interpretation has ended."
            : "Registration is temporarily unavailable.",
        siteKey = available ? registration.SiteKey : null,
        termsVersion = registration.TermsVersion,
        privacyVersion = registration.PrivacyVersion,
        termsPath = registration.TermsPath,
        privacyPath = registration.PrivacyPath,
    });
}).DisableAntiforgery();

// New submissions obey the independently managed registration availability policy.
// Activation below deliberately remains usable while that policy is paused.
app.MapPost("/api/registration", async (HttpRequest request, IOptions<InterpretationOptions> configured,
    InterpretationServiceAvailability availability, RegistrationAvailability registrationAvailability, TurnstileVerifier turnstile,
    RegistrationDeliveryOutbox outbox,
    CancellationToken cancellationToken) =>
{
    var registration = configured.Value.Registration;
    if (!registration.Enabled || !registrationAvailability.IsEnabled || availability.Read().Status == "retired")
        return Problem(StatusCodes.Status503ServiceUnavailable, "registration_unavailable",
            "Registration is temporarily unavailable.", "Registration unavailable");
    if (request.ContentLength is > 16 * 1024)
        return Problem(StatusCodes.Status413RequestEntityTooLarge, "registration_request_too_large",
            "The registration request is too large.", "Registration request too large");
    if (request.ContentType is null || !request.ContentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
        return Problem(StatusCodes.Status415UnsupportedMediaType, "invalid_registration_content_type",
            "Registration requires a JSON request.", "Invalid registration content type");

    RegistrationRequest? value;
    // Keep ASP.NET's configured JSON options while counting actual bytes, including chunked bodies.
    var originalBody = request.Body;
    using var limitedBody = new SizeLimitedReadStream(originalBody, 16 * 1024);
    try
    {
        request.Body = limitedBody;
        value = await request.ReadFromJsonAsync<RegistrationRequest>(cancellationToken: cancellationToken);
    }
    catch (RequestBodyTooLargeException)
    {
        return Problem(StatusCodes.Status413RequestEntityTooLarge, "registration_request_too_large",
            "The registration request is too large.", "Registration request too large");
    }
    catch (System.Text.Json.JsonException) { value = null; }
    finally { request.Body = originalBody; }
    if (value is null) return Problem(StatusCodes.Status400BadRequest, "invalid_registration_request",
        "The registration request is invalid.", "Invalid registration request");
    if (!RegistrationRequestValidator.TryValidate(value, registration, out _))
        return Problem(StatusCodes.Status400BadRequest, "invalid_registration_request",
            "The registration request is invalid.", "Invalid registration request");
    if (!await turnstile.VerifyAsync(value.TurnstileToken ?? "", request.HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken))
        return Problem(StatusCodes.Status403Forbidden, "registration_verification_failed", "Registration verification failed.", "Registration verification failed");
    try
    {
        var name = value.Name!.Trim();
        var email = value.Email!.Trim();
        var organization = value.Organisation?.Trim();
        _ = outbox.Submit(name, email, string.IsNullOrWhiteSpace(organization) ? null : organization,
            registration.TermsVersion, registration.PrivacyVersion, DateTime.UtcNow);
    }
    catch (Exception exception) when (exception is Microsoft.Data.Sqlite.SqliteException or IOException or CryptographicException)
    {
        return Problem(StatusCodes.Status503ServiceUnavailable, "registration_temporarily_unavailable",
            "Registration is temporarily unavailable.", "Registration unavailable");
    }
    return Results.Accepted(value: new { message = "If this address is eligible, check your email for an activation link or access code." });
}).RequireRateLimiting(RegistrationSubmissionRateLimitPolicy);

app.MapPost("/api/registration/activate", async (HttpRequest request, IOptions<InterpretationOptions> configured,
    InterpretationServiceAvailability availability, RegistrationDeliveryOutbox outbox,
    CancellationToken cancellationToken) =>
{
    var registration = configured.Value.Registration;
    if (!registration.Enabled || availability.Read().Status == "retired")
        return Problem(StatusCodes.Status410Gone, "registration_activation_unavailable", "This activation link is no longer available.", "Activation unavailable");
    if (request.ContentLength is > 4 * 1024
        || request.ContentType is null
        || !request.ContentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
        return Problem(StatusCodes.Status400BadRequest, "invalid_registration_activation", "The activation request is invalid.", "Invalid activation request");
    RegistrationActivationRequest? value;
    var originalBody = request.Body;
    using var limitedBody = new SizeLimitedReadStream(originalBody, 4 * 1024);
    try
    {
        request.Body = limitedBody;
        value = await request.ReadFromJsonAsync<RegistrationActivationRequest>(cancellationToken: cancellationToken);
    }
    catch (RequestBodyTooLargeException)
    {
        return Problem(StatusCodes.Status400BadRequest, "invalid_registration_activation", "The activation request is invalid.", "Invalid activation request");
    }
    catch (System.Text.Json.JsonException) { value = null; }
    finally { request.Body = originalBody; }
    if (value is null || string.IsNullOrWhiteSpace(value.Token) || !RegistrationDeliveryOutbox.IsActivationTokenShape(value.Token))
        return Problem(StatusCodes.Status400BadRequest, "invalid_registration_activation", "The activation request is invalid.", "Invalid activation request");
    PendingRegistrationDelivery? pending;
    try { pending = outbox.BeginActivation(value.Token, DateTime.UtcNow); }
    catch (Exception exception) when (exception is Microsoft.Data.Sqlite.SqliteException or IOException or CryptographicException)
    {
        return Problem(StatusCodes.Status503ServiceUnavailable, "registration_temporarily_unavailable",
            "Registration is temporarily unavailable.", "Registration unavailable");
    }
    if (pending is null) return Problem(StatusCodes.Status410Gone, "registration_activation_unavailable", "This activation link is no longer available.", "Activation unavailable");
    return Results.Ok(new { message = "Your email has been verified. Your FT-ITC access code will arrive separately." });
}).DisableAntiforgery().RequireRateLimiting(RegistrationActivationRateLimitPolicy);

app.MapPost("/api/interpretation/public-access", (HttpResponse response, PublicAccessRegistry publicAccess) =>
{
    try
    {
        var created = publicAccess.Create();
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
        return Results.Json(new { publicAccessCode = created.Code, publicClientId = created.Record.Id },
            contentType: "application/json", statusCode: StatusCodes.Status201Created,
            options: new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
    }
    catch (PublicAccessRegistryUnavailableException)
    {
        return Problem(StatusCodes.Status503ServiceUnavailable, "public_access_temporarily_unavailable",
            "Public access is temporarily unavailable.", "Public access unavailable");
    }
}).DisableAntiforgery().RequireRateLimiting(InterpretationRateLimitPolicy);

app.MapGet("/api/interpretation/options", (HttpRequest request, IOptions<InterpretationOptions> configured,
    OperatorCodeRegistry registry, GenerationPresetRegistry presets, InterpretationQuotaService quotas, PublicQuotaService publicQuotas) =>
{
    try
    {
    var hasAuthorization = request.Headers.ContainsKey("Authorization");
    if (!hasAuthorization)
        return Problem(401, "public_client_code_required", "A public installation access code is required.", "Public access required");
    var suppliedAuthorization = request.Headers.Authorization.FirstOrDefault();
    var authentication = registry.Authenticate(suppliedAuthorization);
    if (!authentication.IsAuthorized)
    {
        var publicBearer = suppliedAuthorization?.StartsWith("Bearer ftitc_pub_", StringComparison.Ordinal) == true;
        return publicBearer
            ? Problem(403, "public_client_access_denied", "The supplied public installation access code is invalid or revoked.", "Public access denied")
            : Problem(403, "operator_access_denied", "The supplied access code is invalid, expired, or revoked.", "Access denied");
    }
    var tier = authentication.IsAuthorized ? authentication.AccessTier : InterpretationAccessTiers.Public;
    var accessRecord = authentication.IsAuthorized
        ? registry.FindActive(request.Headers.Authorization.FirstOrDefault()![7..].Trim())
        : null;
    var publicStatus = authentication.IsPublicClient ? publicQuotas.GetStatus(authentication.OperatorCodeId!) : default;
    var value = configured.Value; var presetConfiguration = presets.Read();
    var requestedVersion = request.Query["requestSchemaVersion"].FirstOrDefault();
    var versionSeven = string.Equals(requestedVersion, FtItcInterpretationClient.RequestSchemaVersion, StringComparison.Ordinal);
    var versionSix = versionSeven || string.Equals(requestedVersion, FtItcInterpretationClient.VersionSixRequestSchemaVersion, StringComparison.Ordinal);
    var versionWithSummary = versionSix || string.Equals(requestedVersion, FtItcInterpretationClient.PreviousRequestSchemaVersion, StringComparison.Ordinal);
    var summaryQuota = quotas.GetStatus(authentication.OperatorCodeId, tier, "summary");
    var summaryChoices = versionWithSummary
        ? new[] { new { id = "summary", name = presetConfiguration.Summary.DisplayName,
            description = presetConfiguration.Summary.Description, taskType = "summary",
            quota = summaryQuota.IsLimited ? new { limited = true, remainingPercent = summaryQuota.RemainingPercent, resetsAtUtc = summaryQuota.ResetsAtUtc } : null } }.Cast<object>()
        : Enumerable.Empty<object>();
    var availablePresets = presetConfiguration.Presets
        .Where(item => GenerationPresetRegistry.PresetIdsForTier(presetConfiguration, tier).Contains(item.Id, StringComparer.Ordinal))
        .ToArray();
    var presetChoices = (versionWithSummary ? availablePresets.Select(item =>
        {
            var quota = quotas.GetStatus(authentication.OperatorCodeId, tier, item.Id);
            return new { id = item.Id, name = item.DisplayName, description = item.Description, taskType = "interpretation",
                quota = quota.IsLimited ? new { limited = true, remainingPercent = quota.RemainingPercent, resetsAtUtc = quota.ResetsAtUtc } : null };
        }).Cast<object>() : availablePresets.Select(item =>
        {
            var quota = quotas.GetStatus(authentication.OperatorCodeId, tier, item.Id);
            return new { id = item.Id, name = item.DisplayName, description = item.Description,
                quota = quota.IsLimited ? new { limited = true, remainingPercent = quota.RemainingPercent, resetsAtUtc = quota.ResetsAtUtc } : null };
        }).Cast<object>());
    var modelChoices = value.AllowedModels.Where(item => item.Value.Provider == "openai" || versionSeven && value.Mistral.IsConfigured).OrderBy(item => item.Key)
        .Select(item => new { id = item.Key, provider = item.Value.Provider, displayName = item.Key, selectionType = "model", description = (string?)null,
            reasoningEfforts = item.Value.ReasoningEfforts }).Cast<object>();
    return Results.Ok(new
    {
        providers = new[] { new { id = "openai", name = "OpenAI" } }
            .Where(_ => value.OpenAI.IsConfigured)
            .Concat(versionSeven && value.Mistral.IsConfigured ? new[] { new { id = "mistral", name = "Mistral" } } : []).ToArray(),
        accessTier = tier,
        accessTierName = InterpretationAccessTiers.DisplayName(tier),
        accessDetails = accessRecord is null ? null : new { name = accessRecord.Label, expiresAtUtc = accessRecord.ExpiresAtUtc },
        mode = tier == InterpretationAccessTiers.Administrator ? "custom" : "presets",
        presetRevision = presetConfiguration.Revision,
        maximumRequestBytes = presets.MaximumRequestBytes(tier),
        quota = authentication.IsPublicClient ? new { limited = true, requestsUsed = publicStatus.RequestsUsed, requestLimit = publicStatus.RequestLimit, costUsedUsd = publicStatus.CostUsed, costLimitUsd = publicStatus.CostLimit, requestResetAtUtc = publicStatus.RequestResetUtc, costResetAtUtc = publicStatus.CostResetUtc, accountingResolved = publicStatus.AccountingResolved } : null,
        defaultModel = tier == InterpretationAccessTiers.Administrator ? value.OpenAI.Model : null,
        defaultReasoningEffort = tier == InterpretationAccessTiers.Administrator ? value.OpenAI.ReasoningEffort : null,
        presets = tier == InterpretationAccessTiers.Administrator ? Array.Empty<object>()
            : summaryChoices.Concat(presetChoices).ToArray(),
        models = tier == InterpretationAccessTiers.Administrator
            ? (versionWithSummary
                    ? new[] { new { id = "summary", provider = "openai", displayName = "Summary", selectionType = "summary",
                        description = presetConfiguration.Summary.Description,
                        reasoningEfforts = new[] { presetConfiguration.Summary.ReasoningEffort } } }.Cast<object>()
                    : Enumerable.Empty<object>())
                .Concat(modelChoices).ToArray()
            : Array.Empty<object>(),
        guidanceVariants = tier == InterpretationAccessTiers.Administrator && versionWithSummary
            ? ScientificGuidance.Variants
                .Select(item => new { id = item.Id, displayName = item.DisplayName, revision = item.Revision }).ToArray()
            : Array.Empty<object>(),
        defaultGuidanceVariant = tier == InterpretationAccessTiers.Administrator && versionWithSummary
            ? presetConfiguration.DefaultGuidanceVariant : null,
        supportsGuidanceOmission = tier == InterpretationAccessTiers.Administrator && versionSix,
    });
    }
    catch (Exception exception) when (exception is AccountingUnavailableException
        || exception is Microsoft.Data.Sqlite.SqliteException || exception is IOException
        || exception is UnauthorizedAccessException)
    {
        AnalysisInterpretationLog.Write("accounting-read-failed", request.HttpContext.TraceIdentifier, $"type={exception.GetType().Name}");
        return Problem(StatusCodes.Status503ServiceUnavailable, "interpretation_accounting_unavailable",
            "Interpretation options are temporarily unavailable because usage accounting could not be read.", "Interpretation accounting unavailable");
    }
}).DisableAntiforgery();

app.MapGet("/api/interpretation/account", (HttpRequest request,
    OperatorCodeRegistry registry, GenerationPresetRegistry presets, InterpretationQuotaService quotas, InterpretationUsageStore usage) =>
{
    var authorization = request.Headers.Authorization.FirstOrDefault();
    var authentication = registry.Authenticate(authorization);
    if (!authentication.IsAuthorized)
        return Problem(403, "operator_access_denied", "A valid interpretation access code is required.", "Access denied");

    var code = authorization![7..].Trim();
    var account = registry.FindActive(code);
    if (account is null)
        return Problem(403, "operator_access_denied", "A valid interpretation access code is required.", "Access denied");

    InterpretationQuotaStatus quota;
    InterpretationAccountUsageSnapshot accountUsage;
    try
    {
        quota = quotas.GetStatus(account.Id, account.EffectiveAccessTier, "shared");
        accountUsage = usage.GetAccountSnapshot(account.Id);
    }
    catch (Exception exception) when (exception is AccountingUnavailableException
        || exception is Microsoft.Data.Sqlite.SqliteException || exception is IOException
        || exception is UnauthorizedAccessException)
    {
        AnalysisInterpretationLog.Write("accounting-read-failed", account.Id, $"type={exception.GetType().Name}");
        return Problem(StatusCodes.Status503ServiceUnavailable, "interpretation_accounting_unavailable",
            "Interpretation account usage is temporarily unavailable.", "Interpretation accounting unavailable");
    }
    var quotaJson = quota.IsLimited
        ? new
        {
            limited = true,
            remainingPercent = (int?)quota.RemainingPercent,
            spentUsd = (decimal?)quota.SpentUsd,
            limitUsd = (decimal?)quota.LimitUsd,
            resetsAtUtc = (DateTime?)quota.ResetsAtUtc,
        }
        : new
        {
            limited = false,
            remainingPercent = (int?)null,
            spentUsd = (decimal?)null,
            limitUsd = (decimal?)null,
            resetsAtUtc = (DateTime?)null,
        };
    object? mostRecentRequest = accountUsage.TotalRequests is > 0
        ? new
        {
            startedAtUtc = accountUsage.MostRecentStartedAtUtc,
            completedAtUtc = accountUsage.MostRecentCompletedAtUtc,
            outcome = accountUsage.MostRecentOutcome,
            httpStatus = accountUsage.MostRecentHttpStatus,
        }
        : null;
    return Results.Ok(new
    {
        status = "verified",
        label = account.Label,
        name = account.Name,
        email = account.Email,
        organization = account.Organization,
        accessTier = account.EffectiveAccessTier,
        accessTierName = InterpretationAccessTiers.DisplayName(account.EffectiveAccessTier),
        expiresAtUtc = account.ExpiresAtUtc,
        maximumRequestBytes = presets.MaximumRequestBytes(account.EffectiveAccessTier),
        usage = quotaJson,
        totalRequests = accountUsage.TotalRequests,
        mostRecentRequest,
    });
}).DisableAntiforgery();

app.MapGet("/api/interpretation/operator/options", (HttpRequest request, IOptions<InterpretationOptions> configured, OperatorCodeRegistry registry, GenerationPresetRegistry presets) =>
{
    var authentication = registry.Authenticate(request.Headers.Authorization.FirstOrDefault());
    if (!authentication.IsAuthorized || authentication.AccessTier != InterpretationAccessTiers.Administrator)
        return Problem(403, "operator_access_denied", "A valid operator code is required.", "Operator access denied");
    var value = configured.Value;
    return Results.Ok(new
    {
        defaultModel = value.OpenAI.Model,
        defaultReasoningEffort = value.OpenAI.ReasoningEffort,
        models = value.AllowedModels.Where(item => item.Value.Provider == "openai").OrderBy(item => item.Key)
            .Select(item => new { id = item.Key, reasoningEfforts = item.Value.ReasoningEfforts }),
        guidanceVariants = ScientificGuidance.Variants
            .Select(item => new { id = item.Id, displayName = item.DisplayName, revision = item.Revision }),
        defaultGuidanceVariant = presets.Read().DefaultGuidanceVariant,
    });
}).DisableAntiforgery();

app.MapPost("/api/interpretation/generate", async (
    HttpRequest request,
    InterpretationRequestReader reader,
    InterpretationRelayService relay,
    OperatorCodeRegistry operatorRegistry,
    GenerationPresetRegistry presetRegistry,
    InterpretationUsageStore usageStore,
    InterpretationQuotaService quotaService,
    PublicQuotaService publicQuotaService,
    IOptions<InterpretationOptions> options,
    InterpretationServiceAvailability availability,
    CancellationToken cancellationToken) =>
{
    // This identity is server-owned and is generated before any validation or
    // admission decision.  ClientRequestId remains the public correlation key.
    var serverExecutionId = Guid.NewGuid().ToString("N");
    var started = DateTime.UtcNow;
    var timer = System.Diagnostics.Stopwatch.StartNew();
    request.HttpContext.Response.Headers["X-FTITC-Server-Execution-Id"] = serverExecutionId;
    AnalysisInterpretationLog.Write("server-received", request.HttpContext.TraceIdentifier, $"bytes={request.ContentLength}");
    var initialAvailability = availability.Read();
    if (initialAvailability.Status == "retired")
    {
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, null, "rejected", 410, "interpretation_retired");
        return Problem(410, "interpretation_retired", initialAvailability.Message ?? "Hosted interpretation generation has ended.", "Interpretation retired");
    }
    if (!initialAvailability.IsAvailable)
    {
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, null, "rejected", 503, "interpretation_unavailable");
        return Problem(StatusCodes.Status503ServiceUnavailable, "interpretation_unavailable",
            initialAvailability.Message ?? "Interpretation generation is temporarily unavailable.", "Interpretation unavailable");
    }
    InterpretationRequestReadResult result;
    try
    {
        result = await reader.ReadAsync(request, cancellationToken);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, null,
            "cancelled", 499, "interpretation_cancelled");
        return Results.StatusCode(499);
    }

    if (result.Failure is { } failure)
    {
        AnalysisInterpretationLog.Write("server-rejected", request.HttpContext.TraceIdentifier,
            $"http={failure.StatusCode} code={AnalysisInterpretationLog.Token(failure.Code)} fields={string.Join(",", failure.Errors?.Keys.Select(AnalysisInterpretationLog.Token) ?? Enumerable.Empty<string>())}");
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, result.Request?.ClientRequestId,
            "rejected", failure.StatusCode, failure.Code);
        return Problem(
            failure.StatusCode,
            failure.Code,
            failure.Detail,
            failure.Title,
            failure.Errors);
    }

    if (!request.Headers.ContainsKey("Authorization"))
    {
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, result.Request?.ClientRequestId,
            "rejected", StatusCodes.Status401Unauthorized, "public_client_code_required");
        return Problem(401, "public_client_code_required", "A public installation access code is required.", "Public access required");
    }
    var suppliedAuthorization = request.Headers.Authorization.FirstOrDefault();
    var requestAuthentication = operatorRegistry.Authenticate(suppliedAuthorization);
    if (!requestAuthentication.IsAuthorized)
    {
        var publicBearer = suppliedAuthorization?.StartsWith("Bearer ftitc_pub_", StringComparison.Ordinal) == true;
        var accessCode = publicBearer ? "public_client_access_denied" : "operator_access_denied";
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, result.Request?.ClientRequestId,
            "rejected", StatusCodes.Status403Forbidden, accessCode);
        return publicBearer
            ? Problem(403, accessCode, "The supplied public installation access code is invalid or revoked.", "Public access denied")
            : Problem(403, accessCode, "The supplied access code is invalid, expired, or revoked.", "Access denied");
    }
    if (requestAuthentication.IsPublicClient && !app.Services.GetRequiredService<PublicAccessRegistry>().TryTouch(requestAuthentication.OperatorCodeId!))
    {
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, result.Request?.ClientRequestId,
            "rejected", StatusCodes.Status403Forbidden, "public_client_access_denied");
        return Problem(StatusCodes.Status403Forbidden, "public_client_access_denied", "The supplied public installation access code is invalid or revoked.", "Public access denied");
    }
    (int Status, string Code, string Detail) selectionError;
    InterpretationGenerationSelection selection;
    bool selected;
    try { selected = InterpretationGenerationSelector.TrySelect(request, result.Request!, options.Value, operatorRegistry, presetRegistry, out selection, out selectionError); }
    catch (Exception exception) when (exception is InvalidDataException || exception is IOException || exception is UnauthorizedAccessException || exception is System.Text.Json.JsonException)
    {
        var unavailableCode = requestAuthentication.IsPublicClient ? "interpretation_public_accounting_unavailable" : "interpretation_accounting_unavailable";
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, result.Request?.ClientRequestId,
            "rejected", StatusCodes.Status503ServiceUnavailable, unavailableCode);
        return Problem(StatusCodes.Status503ServiceUnavailable, unavailableCode,
            "Interpretation generation is temporarily unavailable because its configuration could not be read.", "Interpretation configuration unavailable");
    }
    if (!selected)
    {
        if (selectionError.Code is "invalid_interpretation_provider" or "interpretation_provider_unavailable")
            return Problem(selectionError.Status, selectionError.Code, selectionError.Detail, "Interpretation provider unavailable");
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, result.Request?.ClientRequestId,
            "rejected", selectionError.Status, selectionError.Code);
        return Problem(selectionError.Status, selectionError.Code, selectionError.Detail, selectionError.Code == "operator_access_denied" ? "Operator access denied" : "Invalid generation override");
    }

    if (relay.IsConfigured && !relay.HasProvider(selection.Provider))
        return Problem(503, "interpretation_provider_unavailable",
            "The selected interpretation provider is not available.", "Interpretation provider unavailable");

    var diagnosticAccount = options.Value.DailyProbe.IsProbeAccount(selection.OperatorCodeId);
    var diagnosticRequest = request.Headers[DailyInterpretationProbe.RequestHeader] == "1";
    if (diagnosticRequest && !diagnosticAccount)
    {
        RecordRejectedAdmission("daily_probe_not_configured", StatusCodes.Status403Forbidden);
        return Problem(403, "daily_probe_not_configured", "The supplied account is not the configured daily diagnostic account.", "Diagnostic account required");
    }
    if (diagnosticAccount)
    {
        // Classification is derived from a protected server-side account ID,
        // never a client-provided diagnostic flag. The ordinary authentication,
        // preset, quota, admission, relay and accounting paths still apply.
        selection = selection with { EffectivePreset = DailyInterpretationProbe.PresetId };
        if (selection.Provider != "openai" || !diagnosticRequest || result.Request!.TaskType != "interpretation" || result.Request.GenerationProfile != "instant"
            || result.Request.RequestSchemaVersion is not (FtItcInterpretationClient.RequestSchemaVersion or FtItcInterpretationClient.VersionSixRequestSchemaVersion)
            || result.Request.ClientRequestId != DailyInterpretationProbe.RequestId(selection.OperatorCodeId!, started))
        {
            RecordRejectedAdmission("invalid_daily_probe", StatusCodes.Status422UnprocessableEntity);
            return Problem(422, "invalid_daily_probe", "The diagnostic account accepts only its daily Instant interpretation request.", "Invalid daily diagnostic");
        }
        if (result.BytesRead > DailyInterpretationProbe.MaximumRequestBytes)
        {
            RecordRejectedAdmission("daily_probe_too_large", StatusCodes.Status413PayloadTooLarge);
            return Problem(413, "daily_probe_too_large", "The daily diagnostic request must be 4 KiB or smaller.", "Daily diagnostic request too large");
        }
        var efforts = options.Value.AllowedModels[selection.Model].ReasoningEfforts;
        var effort = new[] { "none", "minimal", "low" }.FirstOrDefault(value => efforts.Contains(value, StringComparer.Ordinal));
        if (effort is not null) selection = selection with { ReasoningEffort = effort };
    }

    long tierMaximumBytes;
    try { tierMaximumBytes = presetRegistry.MaximumRequestBytes(selection.AccessTier); }
    catch (Exception exception) when (exception is InvalidDataException || exception is IOException || exception is UnauthorizedAccessException || exception is System.Text.Json.JsonException)
    {
        var unavailableCode = requestAuthentication.IsPublicClient ? "interpretation_public_accounting_unavailable" : "interpretation_accounting_unavailable";
        RecordRejectedAdmission(unavailableCode, StatusCodes.Status503ServiceUnavailable);
        return Problem(StatusCodes.Status503ServiceUnavailable, unavailableCode,
            "Interpretation generation is temporarily unavailable because its configuration could not be read.", "Interpretation configuration unavailable");
    }
    if (result.BytesRead > tierMaximumBytes)
    {
        RecordRejectedAdmission("interpretation_tier_size_exceeded", StatusCodes.Status413PayloadTooLarge);
        return Problem(413, "interpretation_tier_size_exceeded",
            "The interpretation request exceeds the size allowance for this access level.",
            "Interpretation request too large for access level", extra: new Dictionary<string, object?>
            {
                ["maximumRequestBytes"] = tierMaximumBytes,
                ["requestBytes"] = result.BytesRead,
                ["accessTier"] = InterpretationAccessTiers.DisplayName(selection.AccessTier),
            });
    }

    var serviceAvailability = availability.Read();
    if (serviceAvailability.Status == "retired")
    {
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, result.Request?.ClientRequestId, "rejected", 410, "interpretation_retired");
        return Problem(410, "interpretation_retired", serviceAvailability.Message ?? "Hosted interpretation generation has ended.", "Interpretation retired");
    }
    if (!serviceAvailability.IsAvailable || !options.Value.Enabled || !relay.IsConfigured)
    {
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId, result.Request?.ClientRequestId,
            "rejected", 503, "interpretation_unavailable");
        return Problem(
            StatusCodes.Status503ServiceUnavailable,
            "interpretation_unavailable",
            "Interpretation generation is not available.",
            "Interpretation unavailable");
    }

    // Hosted provider work is only admitted when the durable accounting ledger
    // is enabled.  Viewer endpoints remain available when this prerequisite is
    // absent, but a generation must not proceed with an untracked charge.
    if (!usageStore.IsEnabled)
    {
        var unavailableCode = requestAuthentication.IsPublicClient ? "interpretation_public_accounting_unavailable" : "interpretation_accounting_unavailable";
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId,
            result.Request?.ClientRequestId, "rejected", StatusCodes.Status503ServiceUnavailable,
            unavailableCode);
        return Problem(StatusCodes.Status503ServiceUnavailable, unavailableCode,
            "Interpretation generation is temporarily unavailable because usage accounting is disabled.",
            "Interpretation accounting unavailable");
    }

    InterpretationAdmissionResult admission;
    InterpretationAdmissionPolicy admissionPolicy;
    try
    {
        if (requestAuthentication.IsPublicClient)
            admissionPolicy = publicQuotaService.GetAdmissionPolicy(requestAuthentication.OperatorCodeId!);
        else
        {
            var operatorPolicy = quotaService.GetAdmissionPolicy(selection);
            admissionPolicy = new(operatorPolicy.IsLimited, operatorPolicy.LimitUsd, operatorPolicy.SinceUtc, operatorPolicy.IsAvailable);
        }
        if (!admissionPolicy.IsAvailable)
        {
            var unavailableCode = requestAuthentication.IsPublicClient ? "interpretation_public_accounting_unavailable" : "interpretation_accounting_unavailable";
            RecordRejectedAdmission(unavailableCode, StatusCodes.Status503ServiceUnavailable);
            return Problem(StatusCodes.Status503ServiceUnavailable, unavailableCode,
                "Interpretation generation is temporarily unavailable because the authenticated account could not be read.",
                "Interpretation accounting unavailable");
        }
        admission = usageStore.TryAdmit(new InterpretationUsageRequest
        {
        RequestId = result.Request!.ClientRequestId,
        ClientRequestId = result.Request.ClientRequestId,
        ServerExecutionId = serverExecutionId,
        TraceId = request.HttpContext.TraceIdentifier,
        TaskType = selection.TaskType,
        StartedUtc = started,
        CompletedUtc = started,
        OperatorCodeId = selection.OperatorCodeId,
        RequestBytes = result.BytesRead,
        GenerationProfile = result.Request.GenerationProfile,
        RequestedPreset = selection.RequestedPreset,
        EffectivePreset = selection.EffectivePreset,
        AccessTier = selection.AccessTier,
        PresetRevision = selection.PresetRevision,
        RequestedModel = selection.RequestedModel,
        RequestedReasoning = selection.RequestedReasoningEffort,
        EffectiveModel = selection.Model,
        Provider = selection.Provider,
        EffectiveReasoning = selection.ReasoningEffort,
        Outcome = "admitted",
        RequestVersion = result.Request.RequestSchemaVersion,
            ResponseVersion = selection.ResponseSchemaVersion,
        }, admissionPolicy);
    }
    catch (Exception exception)
    {
        AnalysisInterpretationLog.Write("usage-admission-failed", serverExecutionId,
            $"type={exception.GetType().Name}");
        var unavailableCode = requestAuthentication.IsPublicClient ? "interpretation_public_accounting_unavailable" : "interpretation_accounting_unavailable";
        RecordRejectedAdmission(unavailableCode, StatusCodes.Status503ServiceUnavailable);
        return Problem(StatusCodes.Status503ServiceUnavailable, unavailableCode,
            "Interpretation generation is temporarily unavailable because usage accounting is unavailable.",
            "Interpretation accounting unavailable");
    }
    switch (admission.Status)
    {
        case InterpretationAdmissionStatus.Duplicate:
            RecordRejectedAdmission("interpretation_duplicate_request", StatusCodes.Status409Conflict);
            return Problem(StatusCodes.Status409Conflict, "interpretation_duplicate_request",
                "This generation request has already been submitted. Check whether an interpretation was returned before starting another generation.",
                "Interpretation request already used");
        case InterpretationAdmissionStatus.Busy when string.Equals(admission.Reason, "maintenance", StringComparison.Ordinal):
            RecordRejectedAdmission("interpretation_accounting_unavailable", StatusCodes.Status503ServiceUnavailable);
            return Problem(StatusCodes.Status503ServiceUnavailable, "interpretation_accounting_unavailable",
                "Interpretation generation is temporarily paused for accounting maintenance.",
                "Interpretation accounting unavailable");
        case InterpretationAdmissionStatus.Busy:
            if (string.Equals(admission.Reason, "public_concurrent", StringComparison.Ordinal))
            {
                RecordRejectedAdmission("interpretation_public_concurrent", StatusCodes.Status429TooManyRequests);
                return Problem(StatusCodes.Status429TooManyRequests, "interpretation_public_concurrent",
                    "Another interpretation is already running for this installation. Try again when it has completed.", "Interpretation already running");
            }
            RecordRejectedAdmission("interpretation_quota_busy", StatusCodes.Status429TooManyRequests);
            return Problem(StatusCodes.Status429TooManyRequests, "interpretation_quota_busy",
                "Another quota-limited interpretation is already running for this access code. Try again when it has completed.",
                "Interpretation already running");
        case InterpretationAdmissionStatus.Exhausted:
            if (admission.Reason is string publicLimitCode)
            {
                RecordRejectedAdmission(publicLimitCode, StatusCodes.Status429TooManyRequests);
                return Problem(StatusCodes.Status429TooManyRequests, publicLimitCode, "The public interpretation allowance has been reached. Try again later.", "Public interpretation allowance reached");
            }
            RecordRejectedAdmission("interpretation_quota_exhausted", StatusCodes.Status429TooManyRequests);
            return Problem(StatusCodes.Status429TooManyRequests, "interpretation_quota_exhausted",
                "The monthly allowance for this interpretation depth has been used.",
                "Monthly interpretation allowance used");
        case InterpretationAdmissionStatus.Unresolved:
            var unresolvedCode = requestAuthentication.IsPublicClient ? "interpretation_public_accounting_unresolved" : "interpretation_accounting_unresolved";
            var unresolvedStatus = requestAuthentication.IsPublicClient ? StatusCodes.Status429TooManyRequests : StatusCodes.Status503ServiceUnavailable;
            RecordRejectedAdmission(unresolvedCode, unresolvedStatus);
            return Problem(unresolvedStatus, unresolvedCode,
                "Interpretation generation is temporarily unavailable because usage accounting needs reconciliation.",
                "Interpretation accounting unresolved");
        case InterpretationAdmissionStatus.Unavailable:
            var unavailableCode = requestAuthentication.IsPublicClient ? "interpretation_public_accounting_unavailable" : "interpretation_accounting_unavailable";
            RecordRejectedAdmission(unavailableCode, StatusCodes.Status503ServiceUnavailable);
            return Problem(StatusCodes.Status503ServiceUnavailable, unavailableCode,
                "Interpretation generation is temporarily unavailable because usage accounting is unavailable.",
                "Interpretation accounting unavailable");
        case InterpretationAdmissionStatus.Admitted:
            break;
        default:
            throw new InvalidOperationException("The interpretation accounting store returned an unknown admission status.");
    }

    try
    {
        var response = await relay.GenerateAsync(result.Request!, selection, cancellationToken, serverExecutionId);
        cancellationToken.ThrowIfCancellationRequested();
        Record("success", 200, null, response);
        return Results.Ok(response);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        Record("cancelled", 499, null, null);
        return Results.StatusCode(499);
    }
    catch (InterpretationProviderResponseException)
    {
        Record("provider_error", 502, "interpretation_provider_invalid_response", null);
        return Problem(
            StatusCodes.Status502BadGateway,
            "interpretation_provider_invalid_response",
            "The interpretation provider returned an invalid response.",
            "Invalid interpretation provider response");
    }
    catch (AnalysisInterpretationProviderException exception)
    {
        AnalysisInterpretationLog.Write("server-failed", result.Request?.ClientRequestId, $"kind={exception.Kind}");
        if (exception.RetryAfter is { } retryAfter)
        {
            var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            request.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        }
        var providerFailure = exception.Kind switch
        {
            AnalysisInterpretationFailureKind.QuotaExceeded => (503,"interpretation_provider_quota","The model provider quota or billing limit has been reached.","Model provider quota exceeded"),
            AnalysisInterpretationFailureKind.RateLimited => (429,"interpretation_provider_rate_limited","The model provider rate limit was reached. Try again later.","Model provider rate limited"),
            AnalysisInterpretationFailureKind.Timeout => (504,"interpretation_provider_timeout","The model provider timed out.","Interpretation timed out"),
            AnalysisInterpretationFailureKind.PayloadRejected => (413,"interpretation_context_too_large","The report evidence exceeds the model context. Shorten background or select less evidence.","Interpretation evidence too large"),
            AnalysisInterpretationFailureKind.InvalidResponse => (502,"interpretation_provider_invalid_response","The interpretation provider returned an invalid response.","Invalid interpretation provider response"),
            AnalysisInterpretationFailureKind.Cancelled => (499,"interpretation_cancelled","Interpretation generation was cancelled.","Interpretation cancelled"),
            AnalysisInterpretationFailureKind.AccountingUnresolved => (503,"interpretation_accounting_unresolved","Interpretation generation is temporarily unavailable because usage accounting needs reconciliation.","Interpretation accounting unresolved"),
            AnalysisInterpretationFailureKind.AccountingUnavailable => (503,"interpretation_accounting_unavailable","Interpretation generation is temporarily unavailable because usage accounting is unavailable.","Interpretation accounting unavailable"),
            _ => (503,"interpretation_provider_unavailable","The interpretation provider is temporarily unavailable.","Interpretation provider unavailable"),
        };
        Record(exception.Kind == AnalysisInterpretationFailureKind.Timeout ? "timeout" : exception.Kind == AnalysisInterpretationFailureKind.Cancelled ? "cancelled" : "provider_error", providerFailure.Item1, providerFailure.Item2, null);
        return Problem(providerFailure.Item1, providerFailure.Item2, providerFailure.Item3, providerFailure.Item4);
    }
    catch (Exception exception)
    {
        AnalysisInterpretationLog.Write("server-failed", result.Request?.ClientRequestId, $"kind=Unexpected type={exception.GetType().Name}");
        Record("server_error", StatusCodes.Status500InternalServerError, "unexpected_error", null);
        throw;
    }


    void Record(string outcome, int status, string? code, InterpretationRelayResponse? response)
    {
        // Usage bookkeeping must never change the response for an accepted evidence package.
        if (!usageStore.IsEnabled) return;
        try
        {
            var aggregate = usageStore.Aggregate(serverExecutionId);
            var package = result.Request?.PackageJson;
            var reportId = package is { ValueKind: System.Text.Json.JsonValueKind.Object } root
                && root.TryGetProperty("report", out var report) && report.ValueKind == System.Text.Json.JsonValueKind.Object
                && report.TryGetProperty("reportId", out var reportValue) && reportValue.ValueKind == System.Text.Json.JsonValueKind.String
                ? RecordedMetadataId(reportValue.GetString()) ?? "" : "";
            var analysisIds = package is { ValueKind: System.Text.Json.JsonValueKind.Object } packageRoot
                && packageRoot.TryGetProperty("results", out var results) && results.ValueKind == System.Text.Json.JsonValueKind.Array
                ? string.Join(",", results.EnumerateArray()
                    .Where(value => value.ValueKind == System.Text.Json.JsonValueKind.Object && value.TryGetProperty("resultId", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String)
                    .Select(value => RecordedMetadataId(value.GetProperty("resultId").GetString()))
                    .Where(value => value is not null)) : "";
            var finalized = new InterpretationUsageRequest
            {
                RequestId = result.Request?.ClientRequestId ?? request.HttpContext.TraceIdentifier, ClientRequestId = result.Request?.ClientRequestId ?? "", ServerExecutionId = serverExecutionId, TraceId = request.HttpContext.TraceIdentifier,
                TaskType = selection.TaskType,
                StartedUtc = started, CompletedUtc = DateTime.UtcNow, OperatorCodeId = selection.OperatorCodeId, ReportId = reportId,
                AnalysisIds = analysisIds, RequestBytes = result.BytesRead, GenerationProfile = result.Request?.GenerationProfile ?? "",
                RequestedPreset = selection.RequestedPreset, EffectivePreset = selection.EffectivePreset,
                AccessTier = selection.AccessTier, PresetRevision = selection.PresetRevision,
                RequestedModel = selection.RequestedModel, RequestedReasoning = selection.RequestedReasoningEffort,
                EffectiveModel = selection.Model,
        Provider = selection.Provider, EffectiveReasoning = selection.ReasoningEffort,
                RequestedGuidanceVariant = result.Request?.OmitScientificGuidance == true
                    ? ScientificGuidance.NoGuidanceVariant : request.Headers["X-FTITC-Guidance-Variant"].FirstOrDefault(),
                EffectiveGuidanceVariant = selection.TaskType == "summary" ? null : selection.GuidanceVariant,
                GuidanceRevision = response?.ScientificGuidanceRevision
                    ?? (selection.TaskType == "summary" ? SummaryGuidance.Revision : ScientificGuidance.RevisionFor(selection.GuidanceVariant)),
                RequestVersion = result.Request?.RequestSchemaVersion ?? FtItcInterpretationClient.RequestSchemaVersion, ResponseVersion = selection.ResponseSchemaVersion,
                PackageVersion = result.Request?.PackageJson.TryGetProperty("packageSchemaVersion", out var packageVersionElement) == true
                    ? packageVersionElement.GetString() ?? "" : "", PromptVersion = AnalysisInterpretationPromptBuilder.PromptVersion,
                OutputVersion = result.Request?.OutputFormatVersion ?? "", KnowledgeBaseIds = string.Join(",", response?.KnowledgeBaseIds ?? Array.Empty<string>()),
                LatencyMs = timer.ElapsedMilliseconds, Outcome = outcome, HttpStatus = status, ErrorCode = code,
                ProviderAttempts = aggregate.Attempts, InputTokens = aggregate.Input, CachedInputTokens = aggregate.Cached,
                CacheWriteTokens = aggregate.CacheWrite, OutputTokens = aggregate.Output, ReasoningTokens = aggregate.Reasoning,
                VisibleOutputTokens = aggregate.Visible, TotalTokens = aggregate.Total, EstimatedCost = aggregate.Cost,
            };
            usageStore.FinalizeRequest(finalized);
        }
        catch (Exception exception)
        {
            AnalysisInterpretationLog.Write("usage-record-failed", serverExecutionId, $"type={exception.GetType().Name}");
        }
    }

    void RecordRejectedAdmission(string code, int status) =>
        RecordEarly(usageStore, request, started, timer.ElapsedMilliseconds, serverExecutionId,
            result.Request?.ClientRequestId, "rejected", status, code,
            selection.OperatorCodeId, selection.TaskType, selection.EffectivePreset);

    static string? RecordedMetadataId(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
})
    .RequireRateLimiting(InterpretationRateLimitPolicy)
    .DisableAntiforgery();

app.MapPost("/api/viewer/open", async (
    HttpRequest request,
    ViewerDocumentReader reader,
    IOptions<ViewerUploadOptions> viewerOptions,
    IAntiforgery antiforgery,
    CancellationToken cancellationToken) =>
{
    var transfer = request.HttpContext.Features.Get<ViewerUploadTransferDeadline>();
    try
    {
        await antiforgery.ValidateRequestAsync(request.HttpContext);
    }
    catch (AntiforgeryValidationException)
    {
        transfer?.ThrowIfExpired();
        return Problem(StatusCodes.Status400BadRequest, "antiforgery_validation_failed", "The upload security token is missing or expired. Refresh the page and try again.");
    }

    if (!request.HasFormContentType)
        return Problem(StatusCodes.Status415UnsupportedMediaType, "invalid_content_type", "Upload a file using multipart form data.");

    IFormCollection form;
    try
    {
        form = await request.ReadFormAsync(cancellationToken);
        transfer?.Complete();
    }
    catch (InvalidDataException)
    {
        transfer?.ThrowIfExpired();
        return Problem(StatusCodes.Status413PayloadTooLarge, "file_too_large", "The uploaded file must be 50 MB or smaller.");
    }

    var file = form.Files.GetFile("file");
    if (file is null || file.Length == 0)
        return Problem(StatusCodes.Status400BadRequest, "missing_file", "Choose a non-empty .ftxtc file.");
    if (file.Length > MaxUploadBytes)
        return Problem(StatusCodes.Status413PayloadTooLarge, "file_too_large", "The uploaded file must be 50 MB or smaller.");

    var extension = Path.GetExtension(file.FileName);
    ViewerFileFormat format;
    if (string.Equals(extension, ".ftxtc", StringComparison.OrdinalIgnoreCase))
        format = ViewerFileFormat.Ftxtc;
    else
        return Problem(StatusCodes.Status415UnsupportedMediaType, "unsupported_extension", "Only .ftxtc project files are supported.");

    try
    {
        await using var stream = file.OpenReadStream();
        var document = await reader.ReadAsync(stream, file.FileName, format, cancellationToken,
            viewerOptions.Value.ToReadLimits());
        return Results.Ok(document);
    }
    catch (FtxtcResourceLimitException exception)
    {
        return Problem(StatusCodes.Status413PayloadTooLarge, "project_resource_limit",
            "This project exceeds the web viewer resource limits. Open it in the desktop application instead.",
            "Project resource limit", extra: new Dictionary<string, object?> { ["budget"] = exception.Budget });
    }
    catch (ViewerFileException exception)
    {
        return Problem(StatusCodes.Status400BadRequest, exception.Code, exception.Message);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        return Results.StatusCode(499);
    }
}).WithMetadata(new ViewerUploadAdmissionMetadata());

app.Map("/error", () => Problem(
    StatusCodes.Status500InternalServerError,
    "unexpected_error",
    "The file could not be opened because of an unexpected server error."));

app.MapFallbackToFile("index.html");
app.Run();

static IResult Problem(
    int status,
    string code,
    string detail,
    string? title = null,
    IReadOnlyDictionary<string, string[]>? errors = null,
    IReadOnlyDictionary<string, object?>? extra = null)
{
    var extensions = new Dictionary<string, object?> { ["code"] = code };
    if (errors is { Count: > 0 })
        extensions["errors"] = errors;
    if (extra is not null)
        foreach (var item in extra) extensions[item.Key] = item.Value;

    return Results.Problem(
        statusCode: status,
        title: title ?? (status >= 500 ? "Unable to open file" : "File could not be opened"),
        detail: detail,
        extensions: extensions);
}

static string NetworkPartition(HttpContext context)
{
    var address = context.Connection.RemoteIpAddress;
    const int Ipv6PrefixLength = 64;
    if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
    if (address?.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
    {
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, Ipv6PrefixLength / 8, bytes.Length - Ipv6PrefixLength / 8);
        // Reconstructing from bytes also removes the interface scope ID.
        address = new System.Net.IPAddress(bytes);
    }
    return address?.ToString() ?? "unknown";
}

static bool IsInternalHealthRequest(HttpContext context)
{
    var address = context.Connection.RemoteIpAddress;
    var loopback = address is not null && (System.Net.IPAddress.IsLoopback(address)
        || address.IsIPv4MappedToIPv6 && System.Net.IPAddress.IsLoopback(address.MapToIPv4()));
    return loopback && !context.Request.Headers.ContainsKey("X-Forwarded-For")
        && !context.Request.Headers.ContainsKey("X-Forwarded-Proto");
}

static void RecordEarly(InterpretationUsageStore store, HttpRequest request, DateTime started, long latency,
    string serverExecutionId, string? requestId, string outcome, int status, string code,
    string? operatorCodeId = null, string? taskType = null, string? effectivePreset = null)
{
    var record = new InterpretationUsageRequest
    {
        RequestId=requestId ?? request.HttpContext.TraceIdentifier, ClientRequestId=requestId ?? "", ServerExecutionId=serverExecutionId, TraceId=request.HttpContext.TraceIdentifier,
        StartedUtc=started, CompletedUtc=DateTime.UtcNow, OperatorCodeId=operatorCodeId, TaskType=taskType ?? "interpretation",
        EffectivePreset=effectivePreset, RequestBytes=request.ContentLength ?? 0,
        Outcome=outcome, HttpStatus=status, ErrorCode=code, RequestVersion=FtItcInterpretationClient.RequestSchemaVersion,
        ResponseVersion=FtItcInterpretationClient.ResponseSchemaVersion, LatencyMs=latency,
    };
    try
    {
        store.RecordRejectedRequest(record);
    }
    catch (Exception exception)
    {
        AnalysisInterpretationLog.Write("usage-rejected-record-failed", serverExecutionId,
            $"type={exception.GetType().Name}");
    }
}

static IResult ViewerIcon(HttpContext context, string fileName)
{
    context.Response.Headers.CacheControl = "no-store, max-age=0";
    var path = Path.Combine(AppContext.BaseDirectory, "wwwroot", "assets", fileName);
    return Results.File(path, "image/png");
}

public partial class Program { }
