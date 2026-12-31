using ClinicHub.Application.Common.Interfaces;
using ClinicHub.Application.Common.Models;
using ClinicHub.Application.Common.Options;
using ClinicHub.Application.Localization;
using ClinicHub.Domain.Entities;
using ClinicHub.Domain.Repositories.Interfaces;
using ClinicHub.Domain.Repositories.Interfaces.Base;
using ClinicHub.Domain.Repositories;
using ClinicHub.Infrastructure.Repositories.Implementations;
using ClinicHub.Infrastructure.Repositories.Implementations.Base;
using ClinicHub.Infrastructure.Services;
using ClinicHub.Infrastructure.Services.Attachements;
using ClinicHub.Infrastructure.Services.Interfaces;
using ClinicHub.Infrastructure.UnitOfWork.Interfaces;
using ClinicHub.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using ClinicHub.Infrastructure.Services.Paymob;
using Hangfire;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.DataProtection;

namespace ClinicHub.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
        {

            services.AddHttpClient();
            services.Configure<PaymobSettings>(configuration.GetSection(nameof(PaymobSettings)));
            services.Configure<GoogleMapsSettings>(configuration.GetSection("GoogleMaps"));
            services.AddHttpClient<IPaymobService, PaymobService>(client =>
            {
                client.DefaultRequestHeaders.Add("User-Agent", "ClinicHub-API/1.0");
                client.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            });

            services.AddHttpClient<IPayoutService, PaymobPayoutService>(client =>
            {
                // Paymob settles disbursements slowly; a transport timeout here is handled as
                // "outcome unknown" and proved by inquiry, so it is worth waiting a bit longer.
                client.Timeout = TimeSpan.FromSeconds(60);
                client.DefaultRequestHeaders.Add("User-Agent", "ClinicHub-API/1.0");
                client.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            });

            services.AddScoped<IUnitOfWork, Repositories.Implementations.Base.UnitOfWork>();
            services.AddScoped(typeof(IGenericRepository<,>), typeof(GenericRepository<,>));
            services.AddScoped<IPostRepository, PostRepository>();
            services.AddScoped<ICommentRepository, CommentRepository>();
            services.AddScoped<IClinicRepository, ClinicRepository>();
            services.AddScoped<ISpecializationRepository, SpecializationRepository>();
            services.AddScoped<IConversationRepository, ConversationRepository>();
            services.AddScoped<IMessageRepository, MessageRepository>();
            services.AddScoped<IMessageReactionRepository, MessageReactionRepository>();
            services.AddScoped<IMessageMediaRepository, MessageMediaRepository>();
            services.AddScoped<IReadReceiptRepository, ReadReceiptRepository>();
            services.AddScoped<IConversationParticipantRepository, ConversationParticipantRepository>();
            services.AddScoped<IPaymentRepository, PaymentRepository>();
            services.AddScoped<IBookingConfigurationRepository, BookingConfigurationRepository>();
            services.AddScoped<IRatingRepository, RatingRepository>();
            services.AddScoped<IUserVerificationRepository, UserVerificationRepository>();
            services.AddScoped<IUserFbTokenRepository, UserFbTokenRepository>();
            services.AddScoped<INotificationRepository, NotificationRepository>();
            services.AddScoped<IJwtTokenService, JwtTokenService>();
            services.AddScoped<IEmailService, EmailService>();
            services.AddScoped<IDeepLinkService, DeepLinkService>();
            services.AddSingleton<IIdProtectorService, IdProtectorService>();
            services.AddScoped<IFacebookAuth, FacebookAuth>();
            services.AddScoped<IGoogleAuth, GoogleAuth>();
            services.AddScoped<IPusherService, PusherService>();
            services.AddSingleton<IChatConnectionManager, ChatConnectionManager>();
            services.Configure<PusherSettings>(configuration.GetSection(nameof(PusherSettings)));

            services.AddScoped<IFcmService, FcmService>();
            services.AddScoped<INotificationBuilder, NotificationBuilderService>();
            services.Configure<FirebaseSettings>(configuration.GetSection(nameof(FirebaseSettings)));

            // Payout account numbers and national ids are encrypted with these keys. The ring
            // lives in the database, not the deployment folder: a recycled app pool or a second
            // instance otherwise generates a fresh ring, and every stored destination becomes
            // undecryptable (PO-2026-10-30-04 failed exactly that way).
            services.Configure<PayoutSettings>(configuration.GetSection(nameof(PayoutSettings)));
            services.AddDataProtection()
                .SetApplicationName("ClinicHub")
                .PersistKeysToDbContext<ClinicHubContext>();

            services.AddSingleton<IPayoutAccountProtector, Services.Payouts.DataProtectionPayoutAccountProtector>();

            // Hangfire — isolated database when configured; falls back to the main DB so
            // background scheduling never breaks payments (see docs/HANGFIRE_README_AR.md).
            var hangfireConnectionString = configuration.GetConnectionString("HangfireDb")
                ?? configuration.GetConnectionString("CareClinicHubDb");

            services.AddHangfire(config =>
            {
                config.UseSqlServerStorage(hangfireConnectionString, new SqlServerStorageOptions
                {
                    SchemaName = "HangFire",
                    PrepareSchemaIfNecessary = true,
                    CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
                    SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
                    QueuePollInterval = TimeSpan.FromSeconds(15),
                    UseRecommendedIsolationLevel = true,
                    DisableGlobalLocks = true
                });
                config.UseColouredConsoleLogProvider();
            });
            services.AddHangfireServer(options =>
            {
                options.WorkerCount = 2;
                options.Queues = new[] { "default" };
            });

            services.AddScoped<IBackgroundJobScheduler, ClinicHub.Infrastructure.Services.BackgroundJobs.BackgroundJobScheduler>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.AdExpirationJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.SubscriptionExpirationJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.AbandonedPaymentJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.PaymentAmountReconciliationJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.TokenCleanupJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.CancellationWindowJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.ExpiryReminderJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.NoShowJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.NoShowSweepJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.RefundRetryJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.PayoutExecutionJob>();
            services.AddScoped<ClinicHub.Infrastructure.Services.BackgroundJobs.PayoutStatusReconciliationJob>();

            //File Services
            services.AddScoped<IBaseFileService, BaseFileService>();
            services.AddScoped<IFileValidator, FileValidator>();
            services.AddScoped<IImageValidator, ImageValidator>();
            services.AddScoped<IAudioValidator, AudioValidator>();
            services.AddScoped<IVideoValidator, VideoValidator>();

            services.AddHttpClient<IMapService, GoogleMapService>(client =>
            {
                client.DefaultRequestHeaders.Add("User-Agent", "ClinicHub-API");
            });

            var identityOptionsConfig = new IdentityModel();
            configuration.Bind("IdentityOptions", identityOptionsConfig);   

            services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
            {
                options.Password.RequireNonAlphanumeric = identityOptionsConfig.RequireNonAlphanumeric;
                options.Password.RequiredLength = identityOptionsConfig.RequiredLength;
                options.Password.RequireDigit = identityOptionsConfig.RequiredDigit;
                options.Password.RequireLowercase = identityOptionsConfig.RequireLowercase;
                options.Password.RequiredUniqueChars = identityOptionsConfig.RequiredUniqueChars;
                options.Password.RequireUppercase = identityOptionsConfig.RequireUppercase;
                options.Lockout.MaxFailedAccessAttempts = identityOptionsConfig.MaxFailedAttempts;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromDays(identityOptionsConfig.LockoutTimeSpanInDays);
                options.SignIn.RequireConfirmedEmail = identityOptionsConfig.RequireConfirmedEmail;
                options.User.AllowedUserNameCharacters = identityOptionsConfig.AllowedUserNameCharacters;
                options.User.RequireUniqueEmail = identityOptionsConfig.RequireUniqueEmail;
            })
           .AddEntityFrameworkStores<ClinicHubContext>()
           .AddDefaultTokenProviders();

            var jwtSettings = new JwtSettings();
            configuration.Bind(nameof(JwtSettings), jwtSettings);
            services.AddSingleton(jwtSettings);

            services.Configure<FacebookAuthSettings>(configuration.GetSection(nameof(FacebookAuthSettings)));

            var tokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(jwtSettings.Secret)),
                ValidateIssuer = false,
                ValidIssuer = jwtSettings.Issuer,
                ValidateAudience = false,
                ValidAudience = jwtSettings.Audience,
                RequireExpirationTime = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero,
            };
            services.AddSingleton(tokenValidationParameters);

            var facebookSection = configuration.GetSection("FacebookAuthSettings");
            var googleSection = configuration.GetSection("GoogleAuthSettings");

            services.AddAuthentication(x =>
            {
                x.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                x.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
                x.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddFacebook(options =>
            {
                options.AppId = facebookSection["AppId"];
                options.AppSecret = facebookSection["AppSecret"];
            })
            .AddGoogle(options =>
            {
                options.ClientId = googleSection["WebClientId"];
                options.ClientSecret = googleSection["WebClientSecret"];
                options.CallbackPath = "/signin-google";
                options.SaveTokens = true;
                options.AccessType = "offline";
            })
            .AddJwtBearer(options =>
            {
                options.SaveToken = true;
                options.TokenValidationParameters = tokenValidationParameters;
                options.Events = new JwtBearerEvents
                {
                    OnAuthenticationFailed = context =>
                    {
                        var logger = context.HttpContext.RequestServices
                            .GetService<Microsoft.Extensions.Logging.ILoggerFactory>()
                            ?.CreateLogger("JwtBearerEvents");
                        logger?.LogWarning(context.Exception, "JWT authentication failed: {Message}", context.Exception.Message);
                        context.Response.Headers["X-Auth-Fail-Reason"] = context.Exception.GetType().Name;
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var logger = context.HttpContext.RequestServices
                            .GetService<Microsoft.Extensions.Logging.ILoggerFactory>()
                            ?.CreateLogger("JwtBearerEvents");

                        var userId = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                                     ?? context.Principal?.FindFirst("sub")?.Value
                                     ?? context.Principal?.FindFirst("nameid")?.Value
                                     ?? context.Principal?.FindFirst("uid")?.Value;

                        if (string.IsNullOrWhiteSpace(userId))
                        {
                            logger?.LogWarning("JWT validation failed: user identifier claim is missing.");
                            context.Response.Headers["X-Auth-Fail-Reason"] = "missing_uid";
                            context.Fail("User identifier claim is missing.");
                            return;
                        }

                        var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                        var user = await userManager.FindByIdAsync(userId);
                        if (user == null)
                        {
                            logger?.LogWarning("JWT validation failed for user {UserId}: user not found.", userId);
                            context.Response.Headers["X-Auth-Fail-Reason"] = "user_not_found";
                            context.Fail("User account not found.");
                            return;
                        }

                        if (user.IsDeleted)
                        {
                            logger?.LogWarning("JWT validation failed for user {UserId}: user is deleted.", userId);
                            context.Response.Headers["X-Auth-Fail-Reason"] = "user_deleted";
                            context.Fail("User account is deleted.");
                            return;
                        }

                        if (!user.IsActive)
                        {
                            logger?.LogWarning("JWT validation failed for user {UserId}: user is inactive.", userId);
                            context.Response.Headers["X-Auth-Fail-Reason"] = "user_inactive";
                            context.Fail("User account is inactive.");
                        }
                    },
                    OnChallenge = context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.ContentType = "application/json";

                        var localizedMessage = JsonLocalizationProvider.GetLocalizedString(LocalizationKeys.ExceptionMessages.Unauthorized.Value);
                        var result = System.Text.Json.JsonSerializer.Serialize(new
                        {
                            succeeded = false,
                            message = localizedMessage,
                            errors = new Dictionary<string, string[]>(),
                            code = 401
                        });

                        return context.Response.WriteAsync(result);
                    }
                };
            });






            return services;
        }
    }
}
