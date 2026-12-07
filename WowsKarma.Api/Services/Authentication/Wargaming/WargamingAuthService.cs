using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using WowsKarma.Common;

namespace WowsKarma.Api.Services.Authentication.Wargaming;

public sealed class WargamingAuthService
{
	private const string OpenIdPath = "/id/openid/";
	private static readonly Uri _openIdDomain = new($"https://{Startup.ApiRegion.ToWargamingSubdomain()}.wargaming.net{OpenIdPath}");

	private static string? _callbackUrl;

	private readonly WargamingAuthClientFactory _authClientFactory;

	public WargamingAuthService(IConfiguration configuration, WargamingAuthClientFactory authClientFactory)
	{
		_callbackUrl ??= configuration[$"Api:{Startup.ApiRegion.ToRegionString()}:WgAuthCallback"];
		_authClientFactory = authClientFactory;
	}

	public static IActionResult RedirectToLogin(IReadOnlyDictionary<string, string?>? extraRedirectParams = null) => new RedirectResult(GetAuthUri(extraRedirectParams).ToString());

	public static Uri GetAuthUri(IReadOnlyDictionary<string, string?>? extraRedirectParams = null)
	{
		string verifyIdentityUri = _callbackUrl!;

		if (extraRedirectParams is { Count: not 0 })
		{
			verifyIdentityUri = QueryHelpers.AddQueryString(verifyIdentityUri,
				extraRedirectParams.Where(static entry => !string.IsNullOrEmpty(entry.Value)));
		}

		return new Uri(QueryHelpers.AddQueryString(_openIdDomain.AbsoluteUri, new Dictionary<string, string?>
		{
			["openid.ns"] = "http://specs.openid.net/auth/2.0",
			["openid.claimed_id"] = "http://specs.openid.net/auth/2.0/identifier_select",
			["openid.identity"] = "http://specs.openid.net/auth/2.0/identifier_select",
			["openid.return_to"] = verifyIdentityUri,
			["openid.mode"] = "checkid_setup"
		}));
	}


	public async Task<bool> VerifyIdentity(HttpRequest request)
	{
		var assertion = new Dictionary<string, string>();
		foreach (var (name, values) in request.Query)
		{
			if (!name.StartsWith("openid.", StringComparison.Ordinal))
				continue;
			if (values.Count != 1)
				return false;
			assertion.Add(name, values.ToString());
		}
		if (!assertion.TryGetValue("openid.mode", out var mode) || mode != "id_res")
			return false;

		// Forward the assertion, including signed extensions, in the OpenID direct request body.
		assertion["openid.mode"] = "check_authentication";
		using var content = new FormUrlEncodedContent(assertion);
		using HttpClient httpClient = _authClientFactory.GetClient(Startup.ApiRegion);
		var cancellationToken = request.HttpContext.RequestAborted;
		using HttpResponseMessage response = await httpClient.PostAsync(OpenIdPath, content, cancellationToken);
		if (!response.IsSuccessStatusCode)
		{
			return false;
		}
		string stringResponse = await response.Content.ReadAsStringAsync(cancellationToken);
		return stringResponse.Split('\n').Any(line => line.TrimEnd('\r') == "is_valid:true");
	}
}
