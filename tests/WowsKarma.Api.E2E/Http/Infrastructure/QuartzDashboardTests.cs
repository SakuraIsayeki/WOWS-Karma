using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Quartz;
using TUnit.Core;
using WowsKarma.Api.E2E.Support;
using WowsKarma.Common;
using static WowsKarma.Api.E2E.Support.ApiAssert;

namespace WowsKarma.Api.E2E.Http.Infrastructure;

[ClassDataSource<ApiFixture>(Shared = SharedType.PerTestSession)]
[Category("Infrastructure")]
public sealed class QuartzDashboardTests(ApiFixture fixture)
{
    private const string Dashboard = "/quartz/";
    private const string DashboardHub = "/quartz/hub/negotiate?negotiateVersion=1";
    private const string BlazorCircuit = "/_blazor/negotiate?negotiateVersion=1";
    private const string DashboardStylesheet = "/_content/Quartz.Dashboard/css/quartz-dashboard.css";
    private const string SchedulerName = "WowsKarma.Api";

    [Test]
    [DisplayName("Only staff can open the Quartz dashboard and connect to its hubs.")]
    public async Task RequiresStaffForDashboardAndHubs()
    {
        using var anonymous = fixture.Client();
        using var player = fixture.Client(await fixture.AccountAsync(), cookie: true);

        await Expect(await anonymous.GetAsync(Dashboard), HttpStatusCode.Unauthorized);
        await Expect(await anonymous.GetAsync(DashboardStylesheet), HttpStatusCode.Unauthorized);
        await Expect(await anonymous.PostAsync(DashboardHub, null), HttpStatusCode.Unauthorized);
        await Expect(await anonymous.PostAsync(BlazorCircuit, null), HttpStatusCode.Unauthorized);
        await Expect(await player.GetAsync(Dashboard), HttpStatusCode.Forbidden);
        await Expect(await player.PostAsync(DashboardHub, null), HttpStatusCode.Forbidden);
        await Expect(await player.PostAsync(BlazorCircuit, null), HttpStatusCode.Forbidden);
    }

    [Test]
    [DisplayName("Staff can read Quartz using their browser cookie, with controls reserved for administrators.")]
    public async Task ProtectsQuartzControls()
    {
        using var manager = fixture.Client(await fixture.AccountAsync(false, ApiRoles.CM), cookie: true);
        using var administrator = fixture.Client(await fixture.AccountAsync(false, ApiRoles.Administrator), cookie: true);

        await Expect(await manager.PostAsync(DashboardHub, null), HttpStatusCode.OK);
        await Expect(await manager.PostAsync(BlazorCircuit, null), HttpStatusCode.OK);
        string view = await manager.GetStringAsync(Dashboard);
        string manage = await administrator.GetStringAsync(Dashboard);

        Check(view.Contains(SchedulerName, StringComparison.Ordinal), "The CM dashboard could not read the API scheduler.");
        Check(manage.Contains(SchedulerName, StringComparison.Ordinal), "The administrator dashboard could not read the API scheduler.");
        Check(!view.Contains("Pause All", StringComparison.OrdinalIgnoreCase), "The CM dashboard exposed a scheduler mutation control.");
        Check(manage.Contains("Pause All", StringComparison.OrdinalIgnoreCase), "The administrator dashboard did not render scheduler controls.");
    }

    [Test]
    [DisplayName("Quartz assets and connections work on the API origin while cross-origin credentialed traffic is rejected.")]
    public async Task KeepsQuartzBrowserTrafficOnOrigin()
    {
        using var manager = fixture.Client(await fixture.AccountAsync(false, ApiRoles.CM), cookie: true);
        using var page = await manager.GetAsync(Dashboard);
        page.EnsureSuccessStatusCode();
        Check(page.Headers.TryGetValues("Content-Security-Policy", out var policies) &&
            policies.Any(policy => policy.Contains("frame-ancestors 'none'", StringComparison.Ordinal)), "The Quartz dashboard is missing frame protection.");

        using var stylesheet = await manager.GetAsync(DashboardStylesheet);
        stylesheet.EnsureSuccessStatusCode();
        Check(stylesheet.Content.Headers.ContentType?.MediaType == "text/css" &&
            (await stylesheet.Content.ReadAsByteArrayAsync()).Length > 0, "The Quartz stylesheet did not load.");

        using var sameOrigin = new HttpRequestMessage(HttpMethod.Post, BlazorCircuit);
        sameOrigin.Headers.Add("Origin", manager.BaseAddress!.GetLeftPart(UriPartial.Authority));
        await Expect(await manager.SendAsync(sameOrigin), HttpStatusCode.OK);

        using var crossOrigin = new HttpRequestMessage(HttpMethod.Post, BlazorCircuit);
        crossOrigin.Headers.Add("Origin", "https://foreign-origin.example.invalid");
        using var response = await manager.SendAsync(crossOrigin);
        Check(response.StatusCode == HttpStatusCode.Forbidden && !response.Headers.Contains("Access-Control-Allow-Origin"),
            $"A cross-origin request reached the Quartz circuit or was granted CORS access ({(int)response.StatusCode}).");
    }
}

[Category("Infrastructure")]
public sealed class QuartzDashboardOperationPolicyTests
{
    [Test]
    [DisplayName("The Quartz operation policy denies both operating and administering to community managers.")]
    public async Task EnforcesReadOnlyPolicyOnSchedulerOperations()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Startup).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Configuration["Api:CurrentRegion"] = "EU";
        builder.Configuration["ConnectionStrings:ApiDbConnectionString:EU"] = "Host=localhost;Database=policy_check;Username=policy_check";
        builder.Configuration["Api:EU:Azure:Storage:ConnectionString"] = "UseDevelopmentStorage=true";
        builder.Configuration["Aspire:DisableApplicationInsights"] = "true";
        new Startup(builder).ConfigureServices(builder.Services);
        await using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        string policy = scope.ServiceProvider.GetRequiredService<IOptions<QuartzDashboardOptions>>().Value.OperationAuthorizationPolicy
            ?? throw new InvalidOperationException("The Quartz dashboard has no operation authorization policy.");
        var manager = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, ApiRoles.CM)], "test"));
        var administrator = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, ApiRoles.Administrator)], "test"));
        var dualRole = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.Role, ApiRoles.CM), new Claim(ClaimTypes.Role, ApiRoles.Administrator)
        ], "test"));
        var view = new SchedulerResource("WowsKarma.Api") { Access = SchedulerAccess.View };
        var operate = view with { Operation = "PauseAll", Access = SchedulerAccess.Operate };
        var administer = view with { Operation = "DeleteJob", Access = SchedulerAccess.Administer };

        Check((await authorization.AuthorizeAsync(manager, view, policy)).Succeeded, "The CM policy refused a scheduler read.");
        Check(!(await authorization.AuthorizeAsync(manager, operate, policy)).Succeeded, "The CM policy allowed operating the scheduler.");
        Check(!(await authorization.AuthorizeAsync(manager, administer, policy)).Succeeded, "The CM policy allowed administering the scheduler.");
        Check((await authorization.AuthorizeAsync(administrator, view, policy)).Succeeded, "The administrator policy refused a scheduler read.");
        Check((await authorization.AuthorizeAsync(administrator, operate, policy)).Succeeded, "The administrator policy refused operating the scheduler.");
        Check((await authorization.AuthorizeAsync(administrator, administer, policy)).Succeeded, "The administrator policy refused administering the scheduler.");
        Check((await authorization.AuthorizeAsync(dualRole, administer, policy)).Succeeded, "The CM role overrode the administrator role on a dual-role account.");
    }
}
