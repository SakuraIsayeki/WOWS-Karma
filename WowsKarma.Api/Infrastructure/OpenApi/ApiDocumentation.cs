using WowsKarma.Common;
using Nodsoft.Wargaming.Api.Common;

namespace WowsKarma.Api.Infrastructure.OpenApi;

public static class ApiDocumentation
{
	public static string Description(IConfiguration configuration, Region region)
	{
		using var stream = typeof(ApiDocumentation).Assembly.GetManifestResourceStream("WowsKarma.Api.IntegrationGuide.md")!;
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd()
			.Replace("{{REGION}}", region.ToRegionString())
			.Replace("{{COOKIE_NAME}}", configuration[$"Api:{region.ToRegionString()}:CookieName"]!);
	}
}
