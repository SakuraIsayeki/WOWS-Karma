using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Nodsoft.WowsReplaysUnpack;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Reflection;
using System.Text; 
using Microsoft.AspNetCore.Authorization;
using Newtonsoft.Json;
using Nodsoft.Wargaming.Api.Client;
using Nodsoft.Wargaming.Api.Client.Clients;
using Nodsoft.Wargaming.Api.Client.Clients.Wows;
using Nodsoft.Wargaming.Api.Common;
using Nodsoft.WowsReplaysUnpack.ExtendedData;
using Npgsql;
using Quartz;
using Scalar.AspNetCore;
using WowsKarma.Api.Infrastructure.OpenApi;
using WowsKarma.Api.Data;
using WowsKarma.Api.Hubs;
using WowsKarma.Api.Infrastructure.Authorization;
using WowsKarma.Api.Infrastructure.Resilience;
using WowsKarma.Api.Infrastructure.Telemetry;
using WowsKarma.Api.Jobs;
using WowsKarma.Api.Middlewares;
using WowsKarma.Api.Minimap.Client;
using WowsKarma.Api.Services;
using WowsKarma.Api.Services.Authentication;
using WowsKarma.Api.Services.Authentication.Cookie;
using WowsKarma.Api.Services.Authentication.Jwt;
using WowsKarma.Api.Services.Discord;
using WowsKarma.Api.Services.Posts;
using WowsKarma.Api.Services.Replays;
using WowsKarma.Api.Utilities;
using WowsKarma.Common;

namespace WowsKarma.Api;

public sealed class Startup
{
	public WebApplicationBuilder Builder { get; }
	public static Region ApiRegion { get; private set; }
	public static string DisplayVersion { get; private set; } = "0.0.0";
	
	public IConfiguration Configuration { get; }


	public Startup(WebApplicationBuilder builder)
	{
		Builder = builder;
		Configuration = builder.Configuration;
		ApiRegion = Common.Utilities.GetRegionConfigString(Configuration["Api:CurrentRegion"] ?? "EU");

		if (typeof(Startup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion is { } fullVersion)
		{
			DisplayVersion = fullVersion.Split('+').First();
		}
	}


	// This method gets called by the runtime. Use this method to add services to the container.
	public void ConfigureServices(IServiceCollection services)
	{
		services.AddControllers();

		services.AddExceptionHandler(
			options =>
			{
				options.ExceptionHandlingPath = "/error";
				options.AllowStatusCode404Response = true;
			});
			
		services.AddSignalR()
			.AddNewtonsoftJsonProtocol(options =>
			{
				options.PayloadSerializerSettings.TypeNameHandling = TypeNameHandling.Auto;
			})
			.AddMessagePackProtocol();

		services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
			// Add JWT Bearer Authentication
			.AddScheme<JwtBearerOptions, ForwardCookieAuthenticationHandler>(JwtBearerDefaults.AuthenticationScheme,
				options =>
				{
					options.SaveToken = true;
					options.RequireHttpsMetadata = false;
					options.TokenValidationParameters = new()
					{
						ValidateIssuer = true,
						ValidateAudience = true,
						ValidAudience = Configuration["JWT:ValidAudience"],
						ValidIssuer = Configuration["JWT:ValidIssuer"],
						IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Configuration["JWT:Secret"]!)),
					};

					options.Events = new()
					{
						OnMessageReceived = context =>
						{
							StringValues accessToken = context.Request.Query["access_token"];

							// If the request is for our hub...
							if (!context.Request.Headers.ContainsKey("Authorization")
								&& accessToken != StringValues.Empty && context.Request.Path.StartsWithSegments("/api/hubs"))
							{
								// Read the token out of the query string
								context.Token = accessToken;
							}

							return Task.CompletedTask;
						}
					};
				}
			);



		services.AddAuthorization(options =>
		{
			options.AddPolicy(RequireNoPlatformBans, policy =>
			{
				policy.Requirements.Add(new PlatformBanRequirement());
			});
			options.AddPolicy(QuartzDashboardAccess, policy =>
				policy.RequireAuthenticatedUser().RequireRole(ApiRoles.Administrator, ApiRoles.CM));
			options.AddPolicy(QuartzDashboardOperations, policy => policy.RequireAuthenticatedUser().RequireSchedulerRoles(roles =>
			{
				roles.Viewers.Add(ApiRoles.CM);
				roles.Administrators.Add(ApiRoles.Administrator);
			}));
		});
			
			
		services.AddSwaggerGen(options =>
		{
			options.SwaggerDoc(DisplayVersion, new()
			{
				Version = DisplayVersion,
				Title = $"WOWS Karma API ({ApiRegion.ToRegionString()})",
				Description = ApiDocumentation.Description(Configuration, ApiRegion),
				Contact = new()
				{
					Name = "Sakura Isayeki",
					Email = "sakura.isayeki@nodsoft.net",
					Url = new("https://github.com/SakuraIsayeki"),
				},
				License = new()
				{
					Name = "GNU-GPL v3",
					Url = new("https://github.com/SakuraIsayeki/WoWS-Karma/blob/main/LICENSE"),
				}
			});

			// Set the comments path for the Swagger JSON and UI.
			string xmlFile = $"{typeof(Startup).Assembly.GetName().Name}.xml";
			string xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
			options.IncludeXmlComments(xmlPath);

			// Bearer token authentication
			const string securitySchemeName = "jwt_auth";
			options.AddSecurityDefinition(securitySchemeName, new OpenApiSecurityScheme
			{
				BearerFormat = "JWT",
				Scheme = "bearer",
				Description = "Paste a WOWS Karma JWT alone, without the Bearer prefix. Obtain it from GET /api/auth/refresh-token after signing in. Explicit Authorization takes priority over a session cookie. A Wargaming application ID or access token will not work.",
				Type = SecuritySchemeType.Http,
			});

			options.AddSecurityDefinition("cookie_auth", new OpenApiSecurityScheme
			{
				Type = SecuritySchemeType.ApiKey,
				In = ParameterLocation.Cookie,
				Name = Configuration[$"Api:{ApiRegion.ToRegionString()}:CookieName"]!,
				Description = "Regional JWT session cookie issued by Wargaming sign-in. In a browser, sign in using Getting started; the browser sends this cookie automatically. Browser JavaScript cannot set Cookie headers manually. Scripts can use a cookie jar or bearer token.",
			});
			options.OperationFilter<AuthenticationOperationFilter>();
		});



		if (!Configuration.GetValue<bool>("Aspire:DisableApplicationInsights"))
		{
			services.AddApplicationInsightsTelemetry(options =>
			{
#if DEBUG
				options.DeveloperMode = true;
#endif
			});
			services.AddSingleton<ITelemetryInitializer, TelemetryEnrichment>();
			services.AddApplicationInsightsTelemetryProcessor<HubTelemetryFilter>();
		}

		string dbConnectionName = $"ApiDbConnectionString:{ApiRegion.ToRegionString()}";
		string dbConnectionString = Configuration.GetConnectionString(dbConnectionName)
			?? throw new InvalidOperationException($"Connection string '{dbConnectionName}' is missing.");
		int dbPoolSize = Configuration.GetValue<int>("Database:PoolSize");

		NpgsqlDataSource apiDbDataSourceBuilder = new NpgsqlDataSourceBuilder(dbConnectionString)
			.ConfigureApiDbDataSourceBuilder()
			.Build();
		
		// Keep EF's SQL generation compatible with the PostgreSQL 14 baseline used before Npgsql 11.
		services.AddDbContextPool<ApiDbContext>(
			o => o.UseNpgsql(apiDbDataSourceBuilder,
				p =>
				{
					p.MapApplicationEnums();
					p.SetPostgresVersion(14, 0);
					p.EnableRetryOnFailure();
				}
			).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)), 
			dbPoolSize is 0 ? 64 : dbPoolSize);

		services.AddDbContextPool<AuthDbContext>(
			o => o.UseNpgsql(dbConnectionString,
				p =>
				{
					p.SetPostgresVersion(14, 0);
					p.EnableRetryOnFailure();
				}
			).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)), 
			dbPoolSize is 0 ? 64 : dbPoolSize);

		// Enrich existing registrations to preserve pooling, mappings and SQL compatibility.
		Builder.EnrichNpgsqlDbContext<ApiDbContext>();
		Builder.EnrichNpgsqlDbContext<AuthDbContext>();

		Builder.AddKeyedAzureBlobServiceClient("replays", settings =>
			settings.ConnectionString = Configuration[$"Api:{ApiRegion.ToRegionString()}:Azure:Storage:ConnectionString"]
				?? throw new InvalidOperationException("Missing API:Azure:Storage:ConnectionString in configuration."));

		services.AddThrottledApiClient<WowsPublicApiClient>((_, client) => client.BaseAddress = new(ApiHostUtilities.GetApiHost(Game.WOWS, ApiRegion)), 20);
		services.AddApiClient<WowsVortexApiClient>((_, client) => client.BaseAddress = new(WowsVortexApiClient.GetApiHost(ApiRegion)));
		services.AddApiClient<WowsClansApiClient>((_, client) => client.BaseAddress = new(WowsClansApiClient.GetApiHost(ApiRegion)));
			
		services.AddSingleton(s => new PublicApiOptions
		{
			AppId = s.GetRequiredService<IConfiguration>()[$"Api:{ApiRegion.ToRegionString()}:AppId"] 
			        ?? throw new InvalidOperationException("AppId not found in configuration"),
		});
		
		services.AddWowsReplayUnpacker(builder =>
		{
			builder.AddExtendedData();
		});

		services.AddMinimapApiClient(Configuration.GetSection("MinimapApi")); 
		
		services.AddQuartz(quartz =>
		{
			quartz.ConfigureScheduler(options => options.InstanceName = "WowsKarma.Api");
			quartz.UsePersistentStore(store =>
			{
				store.UsePostgres(dbConnectionString);
				store.ProvisionSchema();
				store.UseClustering();
			});
			quartz.UseDefaultRetryPolicy(RetryPolicy.Exponential(
				maxAttempts: 10,
				initialDelay: TimeSpan.FromSeconds(15),
				factor: 2,
				maxDelay: TimeSpan.FromHours(1),
				jitter: 0.2));
		});
		services.AddQuartzHostedService(options => options.WaitForJobsToComplete = true);
		services.AddQuartzDashboard(options =>
		{
			options.DashboardPath = QuartzDashboardRequest.DashboardPath;
			options.AuthorizationPolicy = QuartzDashboardAccess;
			options.OperationAuthorizationPolicy = QuartzDashboardOperations;
			// Background job definitions come from the API's typed queue.
			options.IsJobTypeAllowed = static _ => false;
		});
		services.AddSingleton<BackgroundJobQueue>();
			
		services.AddWargamingAuth();
		services.AddScoped<JwtAuthenticationHandler>();

		services.AddSingleton<JwtService>();
		services.AddSingleton<JwtSecurityTokenHandler>();
		services.AddSingleton<PostWebhookService>();
		services.AddSingleton<ModActionWebhookService>();

		services.AddTransient<PostHub>();

		services.AddScoped<ClanService>();
		services.AddScoped<UserService>();
		services.AddScoped<PlayerService>();
		services.AddScoped<PostService>();
		services.AddScoped<KarmaService>();
		services.AddScoped<ModService>();
		services.AddScoped<NotificationService>();
		services.AddScoped<ReplaysIngestService>();
		services.AddScoped<ReplaysProcessService>();
		services.AddScoped<RenderMinimapJob>();
		services.AddScoped<ReprocessReplayJob>();

		services.AddScoped<IAuthorizationHandler, PlatformBanAuthorizationHandler>();


		services.AddResponseCompression(opts =>
		{
			opts.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["application/octet-stream"]);
		});

		services.AddResiliencePolicies();

		services.AddSystemd();

		services.AddSingleton<UserAtomicLockMiddleware>();
	}

	// This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
	public void Configure(IApplicationBuilder app)
	{
		app.UseWhen(context => !QuartzDashboardRequest.Matches(context), api => api.UseETagger());
		app.UseResponseCompression();
		
		app.UseExceptionHandler();

		app.UseRouting();
			
		app.UseWhen(context => !QuartzDashboardRequest.Matches(context), api => api.UseCors(builder =>
		{
			builder.SetIsOriginAllowed(_ => true); // Allow all origins

			builder.AllowAnyHeader()
				.AllowAnyMethod()
				.WithExposedPaginationHeaders();

			builder.AllowCredentials();
		}));

		IPAddress[] allowedProxies = Configuration.GetSection("AllowedProxies").Get<string[]>()?.Select(IPAddress.Parse).ToArray() ?? [];

		// Nginx configuration step
		ForwardedHeadersOptions forwardedHeadersOptions = new()
		{
			ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
		};

		if (allowedProxies is { Length: not 0 })
		{
			forwardedHeadersOptions.KnownProxies.Clear();

			foreach (IPAddress address in allowedProxies)
			{
				forwardedHeadersOptions.KnownProxies.Add(address);
			}
		}

		app.UseForwardedHeaders(forwardedHeadersOptions);
		app.UseSwagger(options => options.PreSerializeFilters.Add((document, request) =>
		{
			document.Servers = [new OpenApiServer { Url = UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase).TrimEnd('/') }];
		}));
		app.UseWhen(QuartzDashboardRequest.Matches, dashboard => dashboard.Use(QuartzDashboardRequest.RequireSameOriginAsync));

		app.UseAuthentication();
		app.UseAuthorization();
		app.UseAntiforgery();

		app.UseMiddleware<RequestLoggingMiddleware>();
		app.UseMiddleware<UserAtomicLockMiddleware>();
		
		app.UseEndpoints(endpoints =>
		{
			endpoints.MapScalarApiReference("/scalar", (options, context) => options
				.WithTitle($"WOWS Karma API ({ApiRegion.ToRegionString()})")
				.AddDocument(DisplayVersion, $"WOWS Karma API v{DisplayVersion}", $"{context.Request.PathBase}/swagger/{DisplayVersion}/swagger.json")
				.WithJavaScriptConfiguration($"{context.Request.PathBase}/scalar/request-config.js")
				.WithDefaultHttpClient(ScalarTarget.Shell, ScalarClient.Curl)
				.DisableAgent());
			endpoints.MapGet("/scalar/request-config.js", () => Results.Stream(
				typeof(Startup).Assembly.GetManifestResourceStream("WowsKarma.Api.ScalarRequestConfig.js")!, "text/javascript"))
				.ExcludeFromDescription();
			foreach (string legacyPath in new[] { "/swagger", "/swagger/index.html" })
			{
				endpoints.MapGet(legacyPath, (HttpContext context) => Results.Redirect($"{context.Request.PathBase}/scalar"))
					.ExcludeFromDescription();
			}
			endpoints.MapDefaultControllerRoute();
			endpoints.MapStaticAssets().RequireAuthorization(QuartzDashboardAccess);
			endpoints.MapQuartzDashboard().Add(endpoint =>
			{
				foreach (HttpConnectionDispatcherOptions connection in endpoint.Metadata.OfType<HttpConnectionDispatcherOptions>())
				{
					connection.CloseOnAuthenticationExpiration = true;
				}
			});
				
			endpoints.MapHub<AuthHub>("/api/hubs/auth");
			endpoints.MapHub<PostHub>("/api/hubs/post");
			endpoints.MapHub<NotificationsHub>("/api/hubs/notifications");
		});
	}
}
