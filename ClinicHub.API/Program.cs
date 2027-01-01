using ClinicHub.Domain.Common;
using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using AspNetCoreRateLimit;
using ClinicHub.API.Filters;
using ClinicHub.API.Middleware;
using ClinicHub.API.Services;
using ClinicHub.API.Transformers;
using ClinicHub.Application;
using ClinicHub.Application.Common.Interfaces;
using ClinicHub.Application.Common.Options;
using ClinicHub.Application.HealthCheck;
using ClinicHub.Application.Localization;
using ClinicHub.Infrastructure;
using ClinicHub.Infrastructure.Services.BackgroundJobs;
using ClinicHub.Persistence;
using ClinicHub.Persistence.Seeders;
using Hangfire;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Localization;
using NET_Tracker.Extensions;
using Scalar.AspNetCore;
using Serilog;
using System.Globalization;
using System.Reflection;

namespace ClinicHub.API
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            try
            {
                var builder = WebApplication.CreateBuilder(args);

                // Root fix for shared-host port conflicts: when IIS/ANCM launches the
                // app it assigns a random port (ASPNETCORE_PORT) or hosts in-process (APP_POOL_ID)
                // and that always wins. Only when NO port or host context comes from the environment
                // (direct `dotnet *.dll` launch) fall back to this site's own loopback port.
                if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_PORT"))
                    && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"))
                    && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("APP_POOL_ID")))
                {
                    builder.WebHost.UseUrls("http://127.0.0.1:5001");
                }

                var env = builder.Environment;

                builder.Configuration.Sources.Clear();
                builder.Configuration.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
                    .AddJsonFile($"appsettings.{env.EnvironmentName}.json", optional: true, reloadOnChange: true);

                JsonLocalizationProvider.Initialize(env.ContentRootPath);

                if (env.IsDevelopment() || env.EnvironmentName == "Test")
                {
                    var appAssembly = Assembly.Load(new AssemblyName(env.ApplicationName));
                    if (appAssembly != null) builder.Configuration.AddUserSecrets(appAssembly, optional: true);
                }

                builder.Configuration.AddEnvironmentVariables().AddCommandLine(args);
                Log.Logger = new LoggerConfiguration()
                    .ReadFrom.Configuration(builder.Configuration)
                    .CreateBootstrapLogger();

                Log.Information("ClinicHub API is starting up and connecting to Seq at {Time}", EgyptTime.Now);

                builder.Host.UseSerilog();

                builder.Services.AddControllers(options =>
                {
                    options.Filters.Add<ApiExceptionFilterAttribute>();
                    options.Filters.Add(new RoleAuthorizeAttribute());
                    options.MaxModelValidationErrors = 50;

                    options.Conventions.Add(new HideNetTrackerControllersConvention());
                }).AddJsonOptions(json =>
                {
                    json.JsonSerializerOptions.Converters.Add(new Json.UnspecifiedDateTimeConverter());
                    json.JsonSerializerOptions.Converters.Add(new Json.UnspecifiedNullableDateTimeConverter());
                });

                builder.Services.AddApiVersioning(options =>
                {
                    options.DefaultApiVersion = new ApiVersion(2, 0);
                    options.AssumeDefaultVersionWhenUnspecified = false;
                    options.ReportApiVersions = true;
                    options.ApiVersionReader = new UrlSegmentApiVersionReader();
                })
                .AddMvc(options =>
                {
                    options.Conventions.Controller(typeof(NET_Tracker.Controllers.TrackerController)).IsApiVersionNeutral();
                    options.Conventions.Controller(typeof(NET_Tracker.Controllers.HealthController)).IsApiVersionNeutral();
                    options.Conventions.Controller(typeof(NET_Tracker.Controllers.HomeController)).IsApiVersionNeutral();
                    options.Conventions.Controller(typeof(NET_Tracker.Controllers.HttpTransactionsController)).IsApiVersionNeutral();
                    options.Conventions.Controller(typeof(NET_Tracker.Controllers.StatisticsController)).IsApiVersionNeutral();
                })
                .AddApiExplorer(options =>
                {
                    options.GroupNameFormat = "'v'VVV";
                    options.SubstituteApiVersionInUrl = true;
                });

                builder.Services.AddOpenApi("v1", options =>
                {
                    options.AddOperationTransformer<LanguageHeaderOperationTransformer>();
                    options.AddOperationTransformer<ClinicIdHeaderOperationTransformer>();
                    options.AddOperationTransformer<MultipartOperationTransformer>();
                    options.AddOperationTransformer<AuthorizeCheckOperationTransformer>();
                });
                builder.Services.AddOpenApi("v2", options =>
                {
                    options.AddOperationTransformer<LanguageHeaderOperationTransformer>();
                    options.AddOperationTransformer<ClinicIdHeaderOperationTransformer>();
                    options.AddOperationTransformer<MultipartOperationTransformer>();
                    options.AddOperationTransformer<AuthorizeCheckOperationTransformer>();
                });

                builder.Services.AddApplicationServices(builder.Configuration);
                builder.Services.AddPersistenceServices(builder.Configuration);
                builder.Services.AddInfrastructureServices(builder.Configuration);

                builder.Services.AddNetTracker(builder.Configuration);

                builder.Services.Configure<Microsoft.Extensions.Caching.Memory.MemoryCacheOptions>(options =>
                {
                    options.SizeLimit = null;
                });

                builder.Services.AddMemoryCache();

                builder.Services.AddInMemoryRateLimiting();

                builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("EmailSettings"));
                builder.Services.AddOptions<DeepLinkSettings>()
                    .Bind(builder.Configuration.GetSection("DeepLinkSettings"))
                    .Validate(s => !string.IsNullOrWhiteSpace(s.BaseUrl), "DeepLinkSettings.BaseUrl is required.")
                    .Validate(s => Uri.TryCreate(s.BaseUrl, UriKind.Absolute, out _), "DeepLinkSettings.BaseUrl must be an absolute URL.")
                    .ValidateOnStart();
                builder.Services.AddOptions<IdProtectionSettings>()
                    .Bind(builder.Configuration.GetSection("IdProtectionSettings"))
                    .Validate(s =>
                    {
                        if (string.IsNullOrWhiteSpace(s.Key)) return false;
                        try
                        {
                            var length = Convert.FromBase64String(s.Key).Length;
                            return length is 16 or 24 or 32;
                        }
                        catch (FormatException) { return false; }
                    }, "IdProtectionSettings.Key must be a base64-encoded AES key of 16, 24 or 32 bytes.")
                    .ValidateOnStart();
                builder.Services.AddOptions<PaymobSettings>()
                    .Bind(builder.Configuration.GetSection(nameof(PaymobSettings)))
                    .Validate(s => !string.IsNullOrWhiteSpace(s.SecretKey), "PaymobSettings.SecretKey is required.")
                    .Validate(s => !string.IsNullOrWhiteSpace(s.PublicKey), "PaymobSettings.PublicKey is required.")
                    .Validate(s => int.TryParse(s.IntegrationId, out _), "PaymobSettings.IntegrationId must be a numeric integration ID from Paymob dashboard (Developers → Payment Integrations).")
                    .Validate(s => string.IsNullOrWhiteSpace(s.WalletIntegrationId) || int.TryParse(s.WalletIntegrationId, out _), "PaymobSettings.WalletIntegrationId must be numeric when set.")
                    .ValidateOnStart();
                builder.Services.AddOptions<PayoutSettings>()
                    .Bind(builder.Configuration.GetSection(nameof(PayoutSettings)))
                    .Validate(s => !string.IsNullOrWhiteSpace(s.BaseUrl) && Uri.IsWellFormedUriString(s.BaseUrl, UriKind.Absolute),
                        "PayoutSettings.BaseUrl must be an absolute URL (https://payouts.paymobsolutions.com in production).")
                    .Validate(s => s.MinimumTransactionAmount >= 112m,
                        "PayoutSettings.MinimumTransactionAmount cannot be below Paymob's 112 EGP transaction floor.")
                    .Validate(s => s.MaxRetriesPerItem is >= 0 and <= 3,
                        "PayoutSettings.MaxRetriesPerItem must be between 0 and 3 — each retry risks sending the same money twice.")
                    .ValidateOnStart();
                builder.Services.Configure<JwtSettings>(builder.Configuration.GetSection("JwtSettings"));
                builder.Services.Configure<SeedingSettings>(builder.Configuration.GetSection("SeedingSettings"));
                builder.Services.Configure<IpRateLimitOptions>(builder.Configuration.GetSection("IpRateLimiting"));

                builder.Services.AddSingleton<IIpPolicyStore, MemoryCacheIpPolicyStore>();
                builder.Services.AddSingleton<IRateLimitCounterStore, MemoryCacheRateLimitCounterStore>();

                builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();
                builder.Services.AddSingleton<IProcessingStrategy, AsyncKeyLockProcessingStrategy>();

                builder.Services.AddEndpointsApiExplorer();
                builder.Services.AddLocalization();
                builder.Services.AddSingleton<IStringLocalizerFactory, JsonStringLocalizerFactory>();
                builder.Services.Configure<RequestLocalizationOptions>(options =>
                {
                    var supportedCultures = new[] { new CultureInfo("ar"), new CultureInfo("en") };
                    options.DefaultRequestCulture = new RequestCulture("ar");
                    options.SupportedCultures = supportedCultures;
                    options.SupportedUICultures = supportedCultures;

                    options.RequestCultureProviders = new List<IRequestCultureProvider>
                    {
                        new AcceptLanguageHeaderRequestCultureProvider(),
                        new QueryStringRequestCultureProvider(),
                        new CookieRequestCultureProvider()
                    };
                });
                builder.Services.AddControllersWithViews().AddViewLocalization();
                builder.Services.AddHttpContextAccessor();
                builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
                builder.Services.AddHsts(options =>
                {
                    options.Preload = true;
                    options.IncludeSubDomains = true;
                    options.MaxAge = TimeSpan.FromDays(365);
                });
                builder.Services.AddCors(options =>
                {
                    options.AddPolicy("CorsPolicy", cors => cors.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
                });

                var app = builder.Build();

                using (var scope = app.Services.CreateScope())
                {
                    var trackerDb = scope.ServiceProvider.GetRequiredService<NET_Tracker.Data.ApplicationDbContext>();
                    var dbCreator = trackerDb.Database.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalDatabaseCreator>();
                    try
                    {
                        if (dbCreator is Microsoft.EntityFrameworkCore.Storage.RelationalDatabaseCreator relationalCreator)
                        {
                            if (!await relationalCreator.HasTablesAsync())
                            {
                                await dbCreator.CreateTablesAsync();
                                Log.Information("NetTracker HttpTransactions table created successfully.");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "Failed to verify or create NetTracker tables.");
                    }
                }

                app.UseRequestLocalization();

                app.UseHsts();

                if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Test"))
                {
                    app.MapOpenApi("/openapi/{documentName}.json");

                    var apiVersionProvider = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();

                    foreach (var description in apiVersionProvider.ApiVersionDescriptions)
                    {
                        var name = description.GroupName;

                        app.MapScalarApiReference($"/scalar/{name}", options =>
                        {
                            options.WithTitle($"ClinicHub API {name}")
                                   .WithTheme(ScalarTheme.BluePlanet)
                                   .WithOpenApiRoutePattern($"/openapi/{name}.json");
                        });
                    }

                    app.MapGet("/", (IApiVersionDescriptionProvider provider) =>
                    {
                        var lastVersion = provider.ApiVersionDescriptions.Last().GroupName;
                        return Results.Redirect($"/scalar/{lastVersion}");
                    }).ExcludeFromDescription();
                }
                else
                {
                    // In Production: do not expose OpenAPI / Scalar API documentation.
                    // Directly display NetTracker logger dashboard.
                    app.MapGet("/", () => Results.Redirect("/net-tracker/dashboard")).ExcludeFromDescription();
                }

                if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Test"))
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await Task.Delay(TimeSpan.FromSeconds(5));
                            using var scope = app.Services.CreateScope();
                            var services = scope.ServiceProvider;
                            await services.SeedSpecializationsAsync();
                            await services.SeedRolesAsync();
                            await services.SeedPlansAsync();
                            await services.SeedSuperAdminAsync();
                            Log.Information("Database seeding completed successfully.");
                        }
                        catch (Exception ex)
                        {
                            Log.Error(ex, "An error occurred during the database seeding process.");
                        }
                    });
                }
                else
                {
                    Log.Information("Database seeding skipped (environment: {Environment}). Production is seeded via scripts/prod-seed only.", app.Environment.EnvironmentName);
                }

                app.UseXContentTypeOptions();
                app.UseXXssProtection(options => options.EnabledWithBlockMode());
                app.UseXfo(options => options.Deny());
                app.UseReferrerPolicy(options => options.NoReferrerWhenDowngrade());

                app.UseIpRateLimiting();
                app.UseHttpsRedirection();

                app.UseSerilogRequestLogging(options =>
                {
                    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
                    {
                        diagnosticContext.Set("ClientIP", httpContext.Connection.RemoteIpAddress);
                        diagnosticContext.Set("UserAgent", httpContext.Request.Headers["User-Agent"]);

                        var user = httpContext.User.Identity?.Name;
                        if (!string.IsNullOrEmpty(user)) diagnosticContext.Set("User", user);
                    };
                });

                app.UseWhen(context => !context.Request.Path.StartsWithSegments("/hangfire")
                                    && !context.Request.Path.StartsWithSegments("/scalar")
                                    && !context.Request.Path.StartsWithSegments("/openapi")
                                    && !context.Request.Path.StartsWithSegments("/files")
                                    && !context.Request.Path.StartsWithSegments("/net-tracker")
                                    && !context.Request.Path.StartsWithSegments("/go"),
                    subApp => subApp.UseNetTracker(app.Configuration));



                app.UseRouting();
                app.UseCors("CorsPolicy");
                app.UseAuthentication();
                app.Use(async (context, next) =>
                {
                    if (context.User.Identity?.IsAuthenticated == true)
                    {
                        var userId = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                                     ?? context.User.FindFirst("sub")?.Value;

                        if (!string.IsNullOrWhiteSpace(userId))
                        {
                            var userManager = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ClinicHub.Domain.Entities.ApplicationUser>>();
                            var user = await userManager.FindByIdAsync(userId);
                            if (user == null || user.IsDeleted || !user.IsActive)
                            {
                                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                                context.Response.ContentType = "application/json; charset=utf-8";
                                await context.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(new
                                {
                                    success = false,
                                    errors = new Dictionary<string, string[]>(),
                                    data = (object?)null,
                                    message = "تم حذف أو تعطيل هذا الحساب",
                                    statusCode = 401
                                }));
                                return;
                            }
                        }
                    }

                    await next();
                });
                app.UseAuthorization();

                // Hangfire dashboard — localhost-only in Development, SuperAdmin JWT otherwise
                app.UseHangfireDashboard("/hangfire", new DashboardOptions
                {
                    DashboardTitle = "ClinicHub Background Jobs",
                    Authorization = app.Environment.IsDevelopment()
                        ? new IDashboardAuthorizationFilter[] { new LocalRequestsOnlyAuthorizationFilter() }
                        : new IDashboardAuthorizationFilter[] { new HangfireDashboardAuthorizationFilter(allowAnonymous: false) },
                    StatsPollingInterval = 10000
                });

                // Recurring jobs — safety-net sweeps; exact-time jobs are scheduled per entity at creation
                try
                {
                    RecurringJob.AddOrUpdate<SubscriptionExpirationJob>("subscriptions-expiration",
                        job => job.SweepExpiredAsync(CancellationToken.None), Cron.Hourly);
                    RecurringJob.AddOrUpdate<AdExpirationJob>("ads-expiration",
                        job => job.SweepExpiredAsync(CancellationToken.None), Cron.Hourly);
                    RecurringJob.AddOrUpdate<AbandonedPaymentJob>("abandoned-payments",
                        job => job.SweepAsync(CancellationToken.None), Cron.Hourly);
                    RecurringJob.AddOrUpdate<PaymentAmountReconciliationJob>("payment-amount-reconciliation",
                        job => job.ReconcileAsync(CancellationToken.None), Cron.Daily);
                    // Run once on startup so amounts that drifted before this fix are corrected
                    // immediately instead of waiting for the next scheduled sweep.
                    BackgroundJob.Enqueue<PaymentAmountReconciliationJob>(job => job.ReconcileAsync(CancellationToken.None));
                    // Staff decides every reservation: the reservations-expiration sweep was
                    // removed. Also drop the recurring job if it was persisted by an older
                    // deployment (delayed per-reservation jobs must be deleted from the
                    // Hangfire dashboard/storage — their target type no longer exists).
                    RecurringJob.RemoveIfExists("reservations-expiration");
                    RecurringJob.AddOrUpdate<TokenCleanupJob>("token-cleanup",
                        job => job.CleanupAsync(CancellationToken.None), Cron.Daily);
                    RecurringJob.AddOrUpdate<ExpiryReminderJob>("expiry-reminders",
                        job => job.SendExpiryRemindersAsync(CancellationToken.None), Cron.Daily);
                    RecurringJob.AddOrUpdate<DoctorAvailabilityValidationJob>("doctor-availability-validation",
                        job => job.SweepAsync(CancellationToken.None), Cron.Hourly);
                    RecurringJob.AddOrUpdate<ClinicWorkingHoursValidationJob>("clinic-working-hours-validation",
                        job => job.SweepAsync(CancellationToken.None), Cron.Hourly);
                    RecurringJob.AddOrUpdate<NoShowSweepJob>("noshow-sweep",
                        job => job.SweepAsync(CancellationToken.None), Cron.Hourly);
                    // Paymob's payout callback is unsigned and wallets never call back at all,
                    // so the inquiry sweep — not the callback — is what settles disbursements.
                    // Bank settlement takes minutes, so an hourly sweep would leave runs showing
                    // Processing long after Paymob has an answer. The sweep only calls Paymob
                    // when a batch actually has unresolved items, so a short interval is cheap.
                    RecurringJob.AddOrUpdate<PayoutStatusReconciliationJob>("payout-status-reconciliation",
                        job => job.SweepAsync(CancellationToken.None), Cron.MinuteInterval(5));
                    Log.Information("Hangfire recurring jobs registered successfully.");
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to register Hangfire recurring jobs.");
                }

                app.UseStaticFiles();

                app.UseStaticFiles(new StaticFileOptions()
                {
                    FileProvider = new CustomFileProvider(app.Environment.WebRootPath),
                    RequestPath = "/files"
                }); ;

                app.MapHealthChecks("/health", new HealthCheckOptions
                {
                    ResponseWriter = HealthCheckResponseWriter.WriteResponse,
                    AllowCachingResponses = false
                });

                app.MapControllers();
                app.MapControllerRoute(
                    name: "netTrackerDashboard",
                    pattern: "net-tracker/dashboard",
                    defaults: new { controller = "Tracker", action = "Index" });
                app.MapControllerRoute(
                    name: "netTrackerHome",
                    pattern: "net-tracker",
                    defaults: new { controller = "Home", action = "Index" });
                app.MapControllerRoute(
                    name: "default",
                    pattern: "{controller=Tracker}/{action=Index}/{id?}");

                await app.RunAsync();
            }
            catch (Exception ex) when (ex is not HostAbortedException)
            {
                Log.Fatal(ex, "Application terminated unexpectedly");
            }
            finally
            {
                Log.CloseAndFlush();
            }
        }
    }

    public class HideNetTrackerControllersConvention : Microsoft.AspNetCore.Mvc.ApplicationModels.IControllerModelConvention
    {
        public void Apply(Microsoft.AspNetCore.Mvc.ApplicationModels.ControllerModel controller)
        {
            if (controller.ControllerType.Assembly.FullName != null && controller.ControllerType.Assembly.FullName.Contains("NetTracker", StringComparison.OrdinalIgnoreCase) ||
                (controller.ControllerType.Namespace != null && controller.ControllerType.Namespace.Contains("Tracker", StringComparison.OrdinalIgnoreCase)))
            {
                controller.ApiExplorer.IsVisible = false;
                foreach (var action in controller.Actions)
                {
                    action.ApiExplorer.IsVisible = false;
                }
            }
        }
    }
}
