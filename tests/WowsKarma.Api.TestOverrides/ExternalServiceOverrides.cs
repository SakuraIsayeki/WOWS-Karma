using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

[assembly: HostingStartup(typeof(WowsKarma.Api.TestOverrides.ExternalServiceOverrides))]

// Loading this test assembly as a startup hook makes it available to hosting startup
// discovery without adding a reference or a test switch to the production API.
internal static class StartupHook
{
    public static void Initialize() { }
}

namespace WowsKarma.Api.TestOverrides
{
    public sealed class ExternalServiceOverrides : IHostingStartup
    {
        public void Configure(IWebHostBuilder builder) => builder.ConfigureServices(services =>
            services.ConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(http => http.AdditionalHandlers.Insert(0, new WargamingFixtureHandler()))));
    }

    internal sealed class WargamingFixtureHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (!(uri.Host.EndsWith(".wargaming.net", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains(".worldofwarships.", StringComparison.OrdinalIgnoreCase)))
                return base.SendAsync(request, cancellationToken);

            var path = uri.AbsolutePath;
            if (path is "/id/openid" or "/id/openid/")
                return VerifyOpenIdAsync(request, cancellationToken);

            var query = QueryHelpers.ParseQuery(uri.Query);
            if (path.EndsWith("/account/list/", StringComparison.Ordinal))
                return Reply(request, query["search"] == "Fixture"
                    ? """{"status":"ok","meta":{"count":1},"data":[{"account_id":900001,"nickname":"FixtureSailor"}]}"""
                    : """{"status":"ok","meta":{"count":0},"data":[]}""");
            if (path.EndsWith("/search/clans/", StringComparison.Ordinal))
                return Reply(request, query["search"] == "Fixture" && query["limit"] != "0"
                    ? """{"clans":[{"id":900002,"tag":"FXT","name":"Fixture clan","hex_color":"#123456"}]}"""
                    : """{"clans":[]}""");

            // Explicitly absent resources exercise missing-player/clan responses. Any
            // additional upstream behavior must be given an intentional fixture here.
            if (path.Contains("/accounts/", StringComparison.Ordinal) || path.Contains("/clanbase/", StringComparison.Ordinal))
                return Reply(request, "{}", status: HttpStatusCode.NotFound);
            throw new InvalidOperationException($"No Wargaming fixture for {request.Method} {uri.AbsolutePath}");
        }

        private static async Task<HttpResponseMessage> VerifyOpenIdAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string provider = "https://eu.wargaming.net/id/openid/";
            if (request.RequestUri!.AbsoluteUri != provider || request.Method != HttpMethod.Post
                || request.Content?.Headers.ContentType?.MediaType != "application/x-www-form-urlencoded"
                || !request.Headers.Accept.Any(type => type.MediaType == "text/plain"))
                return await Reply(request, "Invalid OpenID verification request", "text/plain", HttpStatusCode.BadRequest);

            var reader = new FormReader(await request.Content.ReadAsStringAsync(cancellationToken));
            var fields = await reader.ReadFormAsync(cancellationToken);
            const string identity = "https://eu.wargaming.net/id/900001-FixtureSailor/";
            var valid = fields.GetValueOrDefault("openid.mode") == "check_authentication"
                && fields.GetValueOrDefault("openid.identity") == identity
                && fields.GetValueOrDefault("openid.claimed_id") == identity
                && fields.GetValueOrDefault("openid.op_endpoint") == provider
                && fields.GetValueOrDefault("openid.pape.auth_level.nist") == "0"
                && fields.GetValueOrDefault("openid.sig") == "fixture+signature="
                && fields.GetValueOrDefault("openid.signed").ToString().Split(',').All(name => fields.ContainsKey($"openid.{name}"))
                && fields.Keys.All(name => name.StartsWith("openid.", StringComparison.Ordinal));
            return await Reply(request, $"ns:http://specs.openid.net/auth/2.0\r\nis_valid:{(valid ? "true" : "false")}\r\n", "text/plain");
        }

        private static Task<HttpResponseMessage> Reply(HttpRequestMessage request, string content, string mediaType = "application/json", HttpStatusCode status = HttpStatusCode.OK)
            => Task.FromResult(new HttpResponseMessage(status)
            {
                RequestMessage = request, Content = new StringContent(content, Encoding.UTF8, mediaType)
            });
    }
}
