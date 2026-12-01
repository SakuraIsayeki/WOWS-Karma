using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace WowsKarma.Api.Infrastructure.Authorization;

internal static class QuartzDashboardRequest
{
	public const string DashboardPath = "/quartz";

	public static bool Matches(HttpContext context) =>
		context.Request.Path.StartsWithSegments(DashboardPath)
		|| context.Request.Path.StartsWithSegments("/_blazor")
		|| context.Request.Path.StartsWithSegments("/_content/Quartz.Dashboard")
		|| context.Request.Path.StartsWithSegments("/_framework");

	public static Task RequireSameOriginAsync(HttpContext context, RequestDelegate next)
	{
		HttpRequest request = context.Request;
		if (request.Headers.TryGetValue(HeaderNames.Origin, out StringValues origin)
		    && (!Uri.TryCreate(UriHelper.BuildAbsolute(request.Scheme, request.Host), UriKind.Absolute, out Uri? requestUri)
		        || !string.Equals(origin.ToString(), requestUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)))
		{
			context.Response.StatusCode = StatusCodes.Status403Forbidden;
			return Task.CompletedTask;
		}

		context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'none'";
		return next(context);
	}
}
