using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using static ClinicIntake.Host.Tests.PatientClient;

namespace ClinicIntake.Host.Tests;

[Collection("forms")]
public sealed class StaffTests(DatabaseFixture database)
{
    private const string Session = "/api/staff/session";
    private const string AdminForms = "/api/admin/forms";

    [Fact]
    public async Task Staff_sign_in_and_out()
    {
        await using var api = await ApiAsync();
        var staff = new StaffClient(api.CreateClient());
        Assert.Equal(HttpStatusCode.NoContent, (await staff.GetAsync(Session)).StatusCode);

        var signedIn = await staff.SignInAsync(" Admin@Example.org ");
        Assert.Equal("""{"name":"Demo admin","role":"admin"}""", (await JsonAsync(signedIn)).ToJsonString());
        Assert.Equal("admin", (string?)(await staff.ReadAsync(Session))["role"]);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(AdminForms)).StatusCode);

        // The server ends the session too, so a copy of the cookie is worth nothing.
        var cookie = signedIn.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        Assert.Equal(HttpStatusCode.NoContent, (await staff.SendAsync(HttpMethod.Delete, Session, null)).StatusCode);
        var thief = new StaffClient(api.CreateDefaultClient());
        thief.Http.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await thief.GetAsync(AdminForms)).StatusCode);
    }

    [Fact]
    public async Task The_cookie_is_out_of_reach_for_scripts_and_other_sites()
    {
        await using var api = await ApiAsync();
        await using var secure = api.WithWebHostBuilder(builder => builder.UseSetting("SecureCookies", "true"));

        var response = await new StaffClient(secure.CreateClient()).SignInAsync("admin@example.org");

        var cookie = response.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant();
        Assert.All(["httponly", "secure", "samesite=strict", "path=/api"], part => Assert.Contains(part, cookie));
    }

    [Theory]
    [InlineData("admin@example.org", "wrong")]
    [InlineData("nobody@example.org", DatabaseFixture.StaffPassword)]
    [InlineData("admin@example.org", "")]
    public async Task Wrong_credentials_all_get_the_same_answer(string email, string password)
    {
        await using var api = await ApiAsync();

        var response = await new StaffClient(api.CreateClient()).SignInAsync(email, password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("wrong_credentials", await CodeAsync(response));
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Somebody_who_guesses_passwords_has_to_wait()
    {
        await using var api = await ApiAsync();
        var staff = new StaffClient(api.CreateClient());
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await staff.SignInAsync("admin@example.org", "wrong");
        }

        var response = await staff.SignInAsync("ADMIN@example.org");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("too_many_attempts", await CodeAsync(response));
        Assert.NotNull(response.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, (await staff.SignInAsync("clinician@example.org")).StatusCode);
    }

    [Fact]
    public async Task A_session_ends_after_one_working_day()
    {
        var workspace = await database.CreateWorkspaceAsync();
        await using var api = new ApiFactory(database.AppConnectionString, workspaceId: workspace);
        var staff = await StaffClient.SignedInAsync(api);

        await database.SqlAsync(
            "UPDATE access.staff_session SET expires_at = now() WHERE staff_id IN " +
            $"(SELECT id FROM access.staff WHERE workspace_id = '{workspace}')");

        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync(AdminForms)).StatusCode);
    }

    [Fact]
    public async Task A_session_works_only_in_its_own_workspace()
    {
        await using var api = await ApiAsync();
        await using var other = await ApiAsync();
        var response = await new StaffClient(api.CreateClient()).SignInAsync("admin@example.org");
        var stranger = new StaffClient(other.CreateDefaultClient());
        stranger.Http.DefaultRequestHeaders.Add("Cookie", response.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(AdminForms)).StatusCode);
    }

    /// <summary>All staff endpoints, also the ones that a later phase adds. An admin cannot read answers.</summary>
    [Theory]
    [InlineData("/api/admin/", "clinician")]
    [InlineData("/api/clinic/", "admin")]
    public async Task Staff_reach_only_the_endpoints_of_their_role(string prefix, string otherRole)
    {
        await using var api = await ApiAsync();
        var nobody = new StaffClient(api.CreateClient());
        var other = await StaffClient.SignedInAsync(api, otherRole);
        var endpoints = Endpoints(api).Where(endpoint => PathOf(endpoint).StartsWith(prefix, StringComparison.Ordinal));

        Assert.NotEmpty(endpoints);
        foreach (var endpoint in endpoints)
        {
            var method = new HttpMethod(endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods[0]);
            var path = PathOf(endpoint).Replace("{id:guid}", Guid.NewGuid().ToString(), StringComparison.Ordinal)
                .Replace("{number:int}", "1", StringComparison.Ordinal);
            var body = new JsonObject();

            var unknown = await nobody.SendAsync(method, path, body);
            var wrongRole = await other.SendAsync(method, path, body);

            Assert.Equal((HttpStatusCode.Unauthorized, "not_signed_in"), (unknown.StatusCode, await CodeAsync(unknown)));
            Assert.Equal((HttpStatusCode.Forbidden, "role_not_allowed"), (wrongRole.StatusCode, await CodeAsync(wrongRole)));
        }
    }

    [Fact]
    public async Task Each_endpoint_says_who_can_use_it()
    {
        await using var api = await ApiAsync();

        Assert.All(
            Endpoints(api).Where(endpoint => !PathOf(endpoint).StartsWith("/health/", StringComparison.Ordinal)
                && !PathOf(endpoint).StartsWith("/api/diagnostics/", StringComparison.Ordinal)),
            endpoint => Assert.True(
                endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
                    || endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null,
                PathOf(endpoint)));
    }

    [Fact]
    public async Task A_new_seeded_password_ends_the_sessions_of_the_old_one()
    {
        var workspace = await database.CreateWorkspaceAsync();
        await using var api = new ApiFactory(database.AppConnectionString, workspaceId: workspace);
        var staff = await StaffClient.SignedInAsync(api);

        await database.SeedStaffAsync(workspace, DatabaseFixture.StaffPassword);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(AdminForms)).StatusCode);
        await database.SeedStaffAsync(workspace, "another");

        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync(AdminForms)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.SignInAsync("admin@example.org", "another")).StatusCode);
    }

    private static IEnumerable<RouteEndpoint> Endpoints(ApiFactory api) =>
        api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();

    private static string PathOf(RouteEndpoint endpoint) => "/" + endpoint.RoutePattern.RawText!.TrimStart('/');

    private async Task<ApiFactory> ApiAsync() =>
        new(database.AppConnectionString, workspaceId: await database.CreateWorkspaceAsync());
}
