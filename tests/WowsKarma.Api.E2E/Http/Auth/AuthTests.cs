using System.Net;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;
using TUnit.Core;
using WowsKarma.Api.E2E.Support;
using static WowsKarma.Api.E2E.Support.ApiAssert;

namespace WowsKarma.Api.E2E.Http.Auth;

/// <summary>JWT validation, token lifecycle, and regional OpenID authentication.</summary>
[ClassDataSource<ApiFixture>(Shared = SharedType.PerTestSession)]
[Category("Auth")]
public sealed class AuthTests(ApiFixture fixture)
{
    [Test]
    [DisplayName("Bearer and cookie tokens authenticate, and renewing the seed revokes both old and refreshed tokens.")]
    public async Task RefreshesAndRevokesTokens()
    {
        var account = await fixture.AccountAsync();
        using var client = fixture.Client(account);
        using var cookie = fixture.Client(account, cookie: true);
        await Expect(await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.OK);
        await Expect(await cookie.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.OK);
        using var refreshed = await client.GetAsync("/api/auth/refresh-token");
        refreshed.EnsureSuccessStatusCode();
        Check(refreshed.Headers.CacheControl?.NoStore == true, "JWT refresh response must not be cached");
        var token = (await refreshed.Content.ReadAsStringAsync()).Trim('"');
        using var newClient = fixture.Client(account with { Token = token });
        await Expect(await newClient.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.OK);

        // Refresh preserves the account seed, so renewing it must invalidate both tokens.
        await Expect(await client.PostAsync("/api/auth/renew-seed", null), HttpStatusCode.OK);
        await Expect(await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.Unauthorized);
        await Expect(await newClient.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.Unauthorized);
        await Expect(await cookie.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.Unauthorized);
    }

    [Test]
    [DisplayName("An invalid JWT does not authenticate.")]
    public async Task RejectsInvalidToken()
    {
        using var client = fixture.Client(new(1, "invalid.jwt.token"));
        await Expect(await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.Unauthorized);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [DisplayName("An explicit valid bearer wins over an invalid or different account cookie ($invalidCookie).")]
    public async Task PrefersBearerOverCookie(bool invalidCookie)
    {
        var account = await fixture.AccountAsync();
        var other = await fixture.AccountAsync();
        using var client = fixture.Client(account);
        client.DefaultRequestHeaders.Add("Cookie", $"Auth_EU={(invalidCookie ? "invalid.jwt.token" : other.Token)}");
        using var response = await client.GetAsync("/api/auth/refresh-token");
        response.EnsureSuccessStatusCode();
        var token = new JwtSecurityTokenHandler().ReadJwtToken((await response.Content.ReadAsStringAsync()).Trim('"'));
        Check(token.Claims.Any(claim => claim.Type.EndsWith("/nameidentifier", StringComparison.Ordinal) && claim.Value == account.Id.ToString()),
            "An ambient cookie replaced the explicitly selected bearer identity");
    }

    [Test]
    [Arguments("Bearer")]
    [Arguments("Basic")]
    [DisplayName("An invalid explicit $scheme credential cannot fall back to a valid cookie.")]
    public async Task RejectsExplicitInvalidCredential(string scheme)
    {
        using var client = fixture.Client(await fixture.AccountAsync(), cookie: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(scheme, "invalid.jwt.token");
        await Expect(await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.Unauthorized);
    }

    [Test]
    [Arguments("issuer", false)]
    [Arguments("audience", false)]
    [Arguments("signature", false)]
    [Arguments("expired", false)]
    [Arguments("issuer", true)]
    [Arguments("audience", true)]
    [Arguments("signature", true)]
    [Arguments("expired", true)]
    public async Task RejectsInvalidJwtProperties(string defect, bool cookie)
    {
        var account = await fixture.AccountAsync();
        var original = new JwtSecurityTokenHandler().ReadJwtToken(account.Token);
        var key = defect == "signature" ? new string('x', 64) : TestHostSettings.SigningKey;
        var jwt = new JwtSecurityToken(defect == "issuer" ? "another-region" : "e2e",
            defect == "audience" ? "another-region" : "e2e", original.Claims.Where(claim => claim.Type != "aud"),
            expires: DateTime.UtcNow.AddHours(defect == "expired" ? -1 : 1),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        using var client = fixture.Client(account with { Token = new JwtSecurityTokenHandler().WriteToken(jwt) }, cookie);
        await Expect(await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.Unauthorized);
    }

    [Test]
    [DisplayName("Hub query credentials work only on hubs and take priority over cookies, below explicit headers.")]
    public async Task ScopesAndPrioritizesQueryTokens()
    {
        var account = await fixture.AccountAsync();
        using var client = fixture.Client();
        await Expect(await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, $"/api/auth?access_token={account.Token}")), HttpStatusCode.Unauthorized);
        const string negotiate = "/api/hubs/notifications/negotiate?negotiateVersion=1";
        client.DefaultRequestHeaders.Add("Cookie", "Auth_EU=invalid.jwt.token");
        await Expect(await client.PostAsync($"{negotiate}&access_token={account.Token}", null), HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.jwt.token");
        await Expect(await client.PostAsync($"{negotiate}&access_token={account.Token}", null), HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", account.Token);
        await Expect(await client.PostAsync($"{negotiate}&access_token=invalid.jwt.token", null), HttpStatusCode.OK);
    }

    [Test]
    [Arguments("", false)]
    [Arguments("/scalar?section=auth&theme=dark#getting-started", false)]
    [Arguments("https://example.invalid/path?tab=profile&sort=recent#posts", true)]
    public async Task PreservesNestedLoginRedirect(string redirect, bool legacyEncoding)
    {
        using var address = fixture.Client();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = address.BaseAddress };
        var input = legacyEncoding ? Uri.EscapeDataString(redirect) : redirect;
        using var response = await client.GetAsync("/api/auth/login?redirectUri=" + Uri.EscapeDataString(input));
        Check(response.StatusCode == HttpStatusCode.Redirect, "Login must redirect");
        var providerQuery = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
        var callback = new Uri(providerQuery["openid.return_to"].ToString());
        var returnQuery = QueryHelpers.ParseQuery(callback.Query);
        if (redirect.Length == 0)
        {
            Check(!returnQuery.ContainsKey("redirectUri"), "Login must omit an empty redirectUri from the provider return URL");
            return;
        }
        Check(returnQuery["redirectUri"] == redirect,
            "Login lost or split the nested return URL query or fragment");
    }

    [Test]
    [DisplayName("Login redirects to the EU identity provider with the configured callback.")]
    public async Task RedirectsToRegionalOpenId()
    {
        using var addressClient = fixture.Client();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = addressClient.BaseAddress };
        using var response = await client.GetAsync("/api/auth/login?redirectUri=https%3A%2F%2Fexample.invalid%2Fafter-login");
        Check(response.StatusCode == HttpStatusCode.Redirect, "Login must redirect to OpenID");
        var location = response.Headers.Location!;
        Check(location.Host == "eu.wargaming.net" && location.AbsolutePath == "/id/openid/", "Wrong regional OpenID provider");
        Check(Uri.UnescapeDataString(location.Query).Contains("http://localhost/api/auth/wg-callback"), "Missing callback URL");
    }

    [Test]
    [NotInParallel("Wargaming fixture account")]
    [Arguments("")]
    [Arguments("/scalar")]
    [Arguments("https://localhost:53701/")]
    [DisplayName("A verified Wargaming callback handles redirectUri '$redirect' and issues a cookie accepted by the API.")]
    public async Task AuthenticatesOpenIdCallback(string redirect)
    {
        using var address = fixture.Client();
        // Read the original redirect and pass the issued cookie back explicitly.
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = address.BaseAddress };
        var loginPath = redirect.Length == 0 ? "/api/auth/login" : "/api/auth/login?redirectUri=" + Uri.EscapeDataString(redirect);
        using var login = await client.GetAsync(loginPath);
        Check(login.StatusCode == HttpStatusCode.Redirect, "Login must redirect to OpenID");
        var returnTo = new Uri(QueryHelpers.ParseQuery(login.Headers.Location!.Query)["openid.return_to"].ToString());
        if (redirect.Length == 0)
        {
            // Handle an in-flight sign-in that sent an explicit empty return URL to the provider.
            returnTo = new Uri(QueryHelpers.AddQueryString(returnTo.AbsoluteUri, "redirectUri", ""));
        }
        const string identity = "https://eu.wargaming.net/id/900001-FixtureSailor/";
        var callback = QueryHelpers.AddQueryString(returnTo.PathAndQuery, new Dictionary<string, string?>
        {
            ["openid.assoc_handle"] = "{HMAC-SHA1}{fixture}",
            ["openid.claimed_id"] = identity,
            ["openid.identity"] = identity,
            ["openid.mode"] = "id_res",
            ["openid.ns"] = "http://specs.openid.net/auth/2.0",
            ["openid.ns.pape"] = "http://specs.openid.net/extensions/pape/1.0",
            ["openid.op_endpoint"] = "https://eu.wargaming.net/id/openid/",
            ["openid.pape.auth_level.nist"] = "0",
            ["openid.response_nonce"] = $"{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ssZ}{Guid.NewGuid():N}",
            ["openid.return_to"] = returnTo.AbsoluteUri,
            ["openid.sig"] = "fixture+signature=",
            ["openid.signed"] = "assoc_handle,claimed_id,identity,mode,ns,ns.pape,op_endpoint,pape.auth_level.nist,response_nonce,return_to,signed"
        });
        using var response = await client.GetAsync(callback);
        if (redirect.Length == 0)
        {
            Check(response.StatusCode == HttpStatusCode.OK && response.Headers.Location is null,
                $"Expected 200 without a redirect for an empty return URL, got {(int)response.StatusCode}");
        }
        else
        {
            Check(response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location?.OriginalString == redirect,
                $"Expected verification to redirect to {redirect}, got {(int)response.StatusCode}");
        }
        Check(response.Headers.CacheControl?.NoStore == true, "Callback with a session cookie must not be cached");
        var setCookie = response.Headers.GetValues("Set-Cookie").Single();
        Check(setCookie.Contains("samesite=lax", StringComparison.OrdinalIgnoreCase), "Callback cookie lacks SameSite=Lax");
        var cookie = setCookie.Split(';')[0];
        Check(cookie.StartsWith("Auth_EU=", StringComparison.Ordinal), "Callback auth cookie missing");
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        await Expect(await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/auth")), HttpStatusCode.OK);
    }

    [Test]
    [Arguments("")]
    [Arguments("?openid.mode=id_res&openid.identity=https%3A%2F%2Feu.wargaming.net%2Fid%2F900001-FixtureSailor%2F")]
    [DisplayName("An unverified OpenID callback is forbidden.")]
    public async Task RejectsInvalidOpenIdCallback(string query)
    {
        using var client = fixture.Client();
        using var response = await client.GetAsync("/api/auth/wg-callback" + query);
        Check(response.StatusCode == HttpStatusCode.Forbidden, "Unverified callback must return 403");
        Check(!response.Headers.Contains("Set-Cookie"), "Unverified callback must not issue a session cookie");
    }

    [Test]
    [DisplayName("$method $path requires an authenticated account")]
    [Arguments("HEAD", "/api/auth")]
    [Arguments("POST", "/api/auth/renew-seed")]
    [Arguments("GET", "/api/auth/refresh-token")]
    public async Task RequiresAuthentication(string method, string path)
    {
        using var client = fixture.Client();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        await Expect(await client.SendAsync(request), HttpStatusCode.Unauthorized);
    }
}
