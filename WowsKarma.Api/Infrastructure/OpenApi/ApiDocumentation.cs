using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using WowsKarma.Common;
using Nodsoft.Wargaming.Api.Common;

namespace WowsKarma.Api.Infrastructure.OpenApi;

public static class ApiDocumentation
{
	public const string DocumentPath = "/openapi/v1.json";
	internal const string JwtScheme = "jwt_auth";
	internal const string CookieScheme = "cookie_auth";

	public static void Configure(OpenApiOptions options, IConfiguration configuration, Region region, string version)
	{
		// Keep the published contract readable by existing OpenAPI 3.0 clients.
		options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
		options.AddOperationTransformer<AuthenticationOperationTransformer>();
		options.AddDocumentTransformer((document, context, _) =>
		{
			document.Info = new()
			{
				Version = version,
				Title = $"WOWS Karma API ({region.ToRegionString()})",
				Description = Description(configuration, region),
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
			};

			document.Components ??= new();
			document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
			document.Components.SecuritySchemes[JwtScheme] = new OpenApiSecurityScheme
			{
				Type = SecuritySchemeType.Http,
				Scheme = "bearer",
				BearerFormat = "JWT",
				Description = "Paste a WOWS Karma JWT alone, without the Bearer prefix. Obtain it from GET /api/auth/refresh-token after signing in. Explicit Authorization takes priority over a session cookie. A Wargaming application ID or access token will not work."
			};
			document.Components.SecuritySchemes[CookieScheme] = new OpenApiSecurityScheme
			{
				Type = SecuritySchemeType.ApiKey,
				In = ParameterLocation.Cookie,
				Name = configuration[$"Api:{region.ToRegionString()}:CookieName"]!,
				Description = "Regional JWT session cookie issued by Wargaming sign-in. In a browser, sign in using Getting started; the browser sends this cookie automatically. Browser JavaScript cannot set Cookie headers manually. Scripts can use a cookie jar or bearer token."
			};

			if (context.ApplicationServices.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request is { } request)
			{
				document.Servers = [new OpenApiServer { Url = UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase).TrimEnd('/') }];
			}
			return Task.CompletedTask;
		});
	}

	public static string Description(IConfiguration configuration, Region region)
	{
		using var stream = typeof(ApiDocumentation).Assembly.GetManifestResourceStream("WowsKarma.Api.IntegrationGuide.md")!;
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd()
			.Replace("{{REGION}}", region.ToRegionString())
			.Replace("{{COOKIE_NAME}}", configuration[$"Api:{region.ToRegionString()}:CookieName"]!);
	}
}
