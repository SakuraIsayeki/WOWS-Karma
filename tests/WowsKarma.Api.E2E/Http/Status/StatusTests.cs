using System.Net;
using System.Reflection;
using System.Text.Json;
using TUnit.Core;
using WowsKarma.Api.E2E.Support;
using static WowsKarma.Api.E2E.Support.ApiAssert;

namespace WowsKarma.Api.E2E.Http.Status;

/// <summary>Readiness and published API documentation.</summary>
[ClassDataSource<ApiFixture>(Shared = SharedType.PerTestSession)]
[Category("Status")]
public sealed class StatusTests(ApiFixture fixture)
{
    [Test]
    [DisplayName("The running API responds to its health check and exposes the post contract and bearer authentication in OpenAPI.")]
    public async Task ExposesStatusAndOpenApi()
    {
        using var client = fixture.Client();
        await Expect(await client.GetAsync("/api/status"), HttpStatusCode.OK);
        var version = typeof(Startup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
        using var openApi = await client.GetAsync("/openapi/v1.json");
        openApi.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await openApi.Content.ReadAsStringAsync());
        Check(json.RootElement.GetProperty("openapi").GetString()!.StartsWith("3.0.", StringComparison.Ordinal),
            "The built-in generator must continue publishing OpenAPI 3.0");
        Check(json.RootElement.GetProperty("info").GetProperty("version").GetString() == version,
            "Document release version must match the running API");

        using var direct = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = client.BaseAddress };
        using var legacy = await direct.GetAsync($"/swagger/{version}/swagger.json");
        Check(legacy.StatusCode == HttpStatusCode.OK, "The legacy JSON URL must respond directly");
        using var legacyJson = JsonDocument.Parse(await legacy.Content.ReadAsStringAsync());
        Check(JsonElement.DeepEquals(json.RootElement, legacyJson.RootElement), "The versioned URL must serve the same document without redirecting");

        using var headRequest = new HttpRequestMessage(HttpMethod.Head, $"/swagger/{version}/swagger.json");
        using var head = await direct.SendAsync(headRequest);
        Check(head.StatusCode == HttpStatusCode.OK, $"Expected 200 from HEAD on the legacy JSON URL, got {(int)head.StatusCode}");
        Check(head.Content.Headers.ContentType?.MediaType == legacy.Content.Headers.ContentType?.MediaType,
            "HEAD must report the same media type as GET");
        Check((await head.Content.ReadAsByteArrayAsync()).Length == 0, "HEAD must not return a response body");

        Check(json.RootElement.GetProperty("paths").TryGetProperty("/api/Post", out _), "Post contract absent from OpenAPI");
        Check(json.RootElement.GetProperty("servers")[0].GetProperty("url").GetString() == client.BaseAddress!.GetLeftPart(UriPartial.Authority),
            "Document must give integrators an absolute regional API origin");

        var bearer = json.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("jwt_auth");
        Check(bearer.GetProperty("type").GetString() is "http" && bearer.GetProperty("scheme").GetString() is "bearer",
            "JWT bearer security scheme absent from OpenAPI");
        var cookie = json.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("cookie_auth");
        Check(cookie.GetProperty("type").GetString() == "apiKey" && cookie.GetProperty("in").GetString() == "cookie"
            && cookie.GetProperty("name").GetString() == "Auth_EU", "Regional cookie scheme incorrect");
        var paths = json.RootElement.GetProperty("paths");
        var protectedOperation = paths.GetProperty("/api/Auth").GetProperty("head");
        var requirements = protectedOperation.GetProperty("security").EnumerateArray().ToArray();
        Check(requirements.Length == 2 && requirements.All(requirement => requirement.EnumerateObject().Count() == 1)
            && requirements.Any(requirement => requirement.TryGetProperty("jwt_auth", out _))
            && requirements.Any(requirement => requirement.TryGetProperty("cookie_auth", out _)), "Protected operations require bearer OR cookie");
        foreach (var (path, method) in new[] { ("/api/Auth/login", "get"), ("/api/Auth/wg-callback", "get"),
                     ("/api/mod/bans/{userId}", "get"), ("/api/mod/action/{id}", "get"), ("/api/mod/action/list", "get") })
        {
            var operation = paths.GetProperty(path).GetProperty(method);
            Check(!operation.TryGetProperty("security", out var security) || security.GetArrayLength() == 0,
                $"Public operation {method} {path} incorrectly requires authentication");
        }
        var staff = paths.GetProperty("/api/Player/recalculate").GetProperty("patch");
        Check(staff.GetProperty("description").GetString()!.Contains("`admin`"), "Admin permission missing");
        Check(staff.GetProperty("responses").TryGetProperty("401", out _) && staff.GetProperty("responses").TryGetProperty("403", out _), "Permission responses absent");
        var replay = paths.GetProperty("/api/Replay/{postId}").GetProperty("post");
        Check(replay.GetProperty("security").GetArrayLength() == 2,
            "Replay upload must disclose authentication on its parameterized route");
        var uploadSchema = replay.GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data")
            .GetProperty("schema").GetProperty("properties").GetProperty("replay");
        if (uploadSchema.TryGetProperty("$ref", out var reference))
        {
            uploadSchema = json.RootElement.GetProperty("components").GetProperty("schemas")
                .GetProperty(reference.GetString()!.Split('/')[^1]);
        }
        Check(uploadSchema.GetProperty("type").GetString() == "string" && uploadSchema.GetProperty("format").GetString() == "binary",
            "Replay must be documented as a binary multipart upload");
        Check(paths.GetProperty("/api/Post").GetProperty("post").GetProperty("responses").TryGetProperty("201", out _)
            && paths.GetProperty("/api/Post/{postId}").GetProperty("delete").GetProperty("responses").TryGetProperty("205", out _)
            && staff.GetProperty("responses").TryGetProperty("202", out _)
            && paths.GetProperty("/api/Profile").GetProperty("put").GetProperty("responses").TryGetProperty("423", out _),
            "OpenAPI must publish controller responses previously supplied by XML comments");
        var login = paths.GetProperty("/api/Auth/login").GetProperty("get");
        Check(login.TryGetProperty("summary", out var loginSummary) && loginSummary.GetString()!.Contains("Wargaming"),
            "OpenAPI must retain the XML summary for the login operation");
        Check(login.GetProperty("parameters").EnumerateArray().Any(parameter =>
            parameter.GetProperty("name").GetString() == "redirectUri" && parameter.GetProperty("in").GetString() == "query"
            && parameter.TryGetProperty("description", out var description) && !string.IsNullOrWhiteSpace(description.GetString())),
            "OpenAPI login must expose the documented return-URL query parameter");
        Check(json.RootElement.GetProperty("info").GetProperty("description").GetString()!.Contains("**`Auth_EU`**"), "Live guide must use configured cookie name");
    }

    [Test]
    public async Task ServesScalarAndRedirectsLegacyUi()
    {
        using var client = fixture.Client();
        using var response = await client.GetAsync("/scalar");
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        Check(html.Contains("scalar", StringComparison.OrdinalIgnoreCase) && html.Contains("openapi/v1.json"), "Scalar must read the built-in generator's canonical route");
        Check(!html.Contains("cdn.jsdelivr.net"), "Docs must use bundled assets");
        Check(html.Contains("/scalar/request-config.js"), "Scalar session request configuration absent");
        using var module = await client.GetAsync("/scalar/request-config.js");
        module.EnsureSuccessStatusCode();
        Check(module.Content.Headers.ContentType?.MediaType == "text/javascript", "Scalar request configuration must be a JavaScript module");
        using var direct = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = client.BaseAddress };
        foreach (var path in new[] { "/swagger", "/swagger/", "/swagger/index.html" })
        {
            using var redirect = await direct.GetAsync(path);
            Check(redirect.StatusCode == HttpStatusCode.Redirect && redirect.Headers.Location!.OriginalString == "/scalar", $"Legacy UI {path} must redirect to Scalar");
        }
    }
}
