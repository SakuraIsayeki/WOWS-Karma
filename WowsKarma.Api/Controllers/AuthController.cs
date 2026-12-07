using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using WowsKarma.Api.Infrastructure.Attributes;
using WowsKarma.Api.Services.Authentication;
using WowsKarma.Api.Services.Authentication.Jwt;
using WowsKarma.Api.Services.Authentication.Wargaming;
using WowsKarma.Common;

namespace WowsKarma.Api.Controllers;

/// <summary>
/// Provides API Authentication endpoints.
/// </summary>
[ApiController, Route("api/[controller]"), ETag(false)]
public sealed class AuthController : ControllerBase
{
	private readonly IConfiguration _config;
	private readonly UserService _userService;
	private readonly WargamingAuthService _wargamingAuthService;
	private readonly JwtService _jwtService;

	
	public AuthController(IConfiguration config, UserService userService, WargamingAuthService wargamingAuthService, JwtService jwtService)
	{
		_config = config;
		_userService = userService;
		_wargamingAuthService = wargamingAuthService;
		_jwtService = jwtService;
	}

	/// <summary>
	/// Verifies current request's Authentication to API.
	/// </summary>
	/// <response code="200">Authentication successful.</response>
	/// <response code="401">Authentication failed.</response>
	[HttpHead, Authorize]
	public ActionResult ValidateAuth() => Ok();

	/// <summary>
	/// Provides redirection to Wargaming OpenID Authentication.
	/// </summary>
	/// <remarks>
	/// Open /api/auth/login?redirectUri=%2Fscalar as a browser navigation to sign in and return to the reference.
	/// The optional redirectUri is preserved through the provider callback. This is OpenID 2.0, not OAuth or OpenID Connect.
	/// An API client's fetch request cannot complete the provider's interactive login.
	/// </remarks>
	/// <param name="redirectUri">Optional return URL after sign-in. Use /scalar to return to the reference.</param>
	/// <response code="302">Redirection to Wargaming Auth</response>
	[HttpGet("login"), ProducesResponseType(302)]
	public IActionResult Login([FromQuery] string? redirectUri)
	{
		var parameters = Request.Query.ToDictionary(pair => pair.Key, pair => pair.Value.FirstOrDefault(), StringComparer.OrdinalIgnoreCase);
		// Older web builds encoded absolute return URLs before adding them to the query string.
		if (redirectUri is not null && (redirectUri.StartsWith("https%3A%2F%2F", StringComparison.OrdinalIgnoreCase)
			|| redirectUri.StartsWith("http%3A%2F%2F", StringComparison.OrdinalIgnoreCase)))
		{
			parameters["redirectUri"] = Uri.UnescapeDataString(redirectUri);
		}
		return WargamingAuthService.RedirectToLogin(parameters);
	}

	/// <summary>
	/// Provides a callback endpoint for Wargaming OpenID results, and stores all authentication information to relevant cookies.
	/// </summary>
	/// <remarks>Provider-facing endpoint. Verifies the OpenID assertion before issuing a regional JWT cookie; use the login endpoint rather than calling this directly.</remarks>
	/// <response code="302">Redirection after successful authentication (if redirectUri is set).</response>
	/// <response code="200">Authentication successful.</response>
	/// <response code="403">Invalid callback request.</response>
	[HttpGet("wg-callback"), ProducesResponseType(302), ProducesResponseType(200), ProducesResponseType(403)]
	[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
	public async Task<IActionResult> WgAuthCallbackAsync()
	{
		bool valid = await _wargamingAuthService.VerifyIdentity(Request);

		if (!valid)
		{
			return Forbid();
		}

		JwtSecurityToken token = await _userService.CreateTokenAsync(WargamingIdentity.FromUri(new(Request.Query["openid.identity"].FirstOrDefault()
			?? throw new BadHttpRequestException("Missing OpenID identity"))));

		Response.Cookies.Append(
			_config[$"Api:{Startup.ApiRegion.ToRegionString()}:CookieName"] ?? throw new ApplicationException("Missing Api:{region}:CookieName in configuration."),
			_jwtService.TokenHandler.WriteToken(token),
			new()
			{
				Domain = _config[$"Api:{Startup.ApiRegion.ToRegionString()}:CookieDomain"],
				HttpOnly = false,
				IsEssential = true,
				Secure = Request.IsHttps,
				SameSite = SameSiteMode.Lax,
				Expires = DateTime.UtcNow.AddDays(7)
			});

		return Request.Query["redirectUri"].FirstOrDefault() is { Length: > 0 } redirectUri
			? Redirect(redirectUri)
			: Ok();
	}

	/// <summary>
	/// Renews Seed-Token, invalidating all previously issued JWTs.
	/// </summary>
	/// <remarks>Revokes every existing bearer token and session cookie for this account, including refreshed tokens. Sign in with Wargaming again afterward. This operation signs out all sessions, rather than only this browser.</remarks>
	/// <response code="200">Seed Token successfully reset.</response>
	/// <response code="401">Authentication failed.</response>
	[HttpPost("renew-seed"), Authorize, ProducesResponseType(200), ProducesResponseType(401)]
	public async Task RenewSeed()
	{
		await _userService.RenewSeedTokenAsync(uint.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new BadHttpRequestException("Missing NameIdentifier claim.")));
	}

	/// <summary>
	/// Issues a new JWT with information mirrored to current token.
	/// </summary>
	/// <remarks>Requires a valid bearer token or session cookie. Returns the new JWT string with current server-side roles and an eight-day lifetime. Does not invalidate old tokens or update the browser cookie. In Scalar, select jwt_auth and paste the JWT into Token.</remarks>
	/// <response code="200">Token successfully refreshed.</response>
	/// <response code="401">Authentication failed.</response>
	[HttpGet("refresh-token"), Authorize, ProducesResponseType(typeof(string), 200), ProducesResponseType(401)]
	[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
	public async Task<string> RefreshToken()
	{
		JwtSecurityToken token = await _userService.CreateTokenAsync(new(User.Claims));
		return _jwtService.TokenHandler.WriteToken(token);
	}
}
