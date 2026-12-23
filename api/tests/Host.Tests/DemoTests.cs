using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClinicIntake.Host.Telemetry;
using ClinicIntake.Modules.Access;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static ClinicIntake.Host.Tests.PatientClient;

namespace ClinicIntake.Host.Tests;

/// <summary>The cleanup of a test with a moved clock would delete the sessions of all other tests.</summary>
public sealed class DemoDatabase : DatabaseFixture;

/// <summary>The public demo: each visitor has a workspace of their own for one day.</summary>
public sealed class DemoTests(DemoDatabase database) : IClassFixture<DemoDatabase>
{
    private const string Workspace = "/api/demo/workspace";
    private const string Responses = "/api/clinic/responses";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_workspace_a_visitor_can_only_start_one()
    {
        await using var api = Demo();
        using var http = api.CreateClient();

        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync("/api/workspace", Cancel)).StatusCode);
        var open = new[] { "/api/workspace", "/api/client-errors", "/api/diagnostics/error" };
        foreach (var endpoint in api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var path = "/" + endpoint.RoutePattern.RawText!.TrimStart('/')
                .Replace("{id:guid}", Guid.NewGuid().ToString(), StringComparison.Ordinal)
                .Replace("{number:int}", "1", StringComparison.Ordinal)
                .Replace("{name}", "health-record", StringComparison.Ordinal);
            if (!path.StartsWith("/api/", StringComparison.Ordinal) || path.StartsWith("/api/demo/", StringComparison.Ordinal)
                || open.Contains(path))
            {
                continue;
            }
            using var request = new HttpRequestMessage(
                new HttpMethod(endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods[0]), path);

            var response = await http.SendAsync(request, Cancel);

            Assert.Equal((path, HttpStatusCode.Unauthorized, "no_workspace"), (path, response.StatusCode, await CodeAsync(response)));
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await SwitchAsync(http, "admin")).StatusCode);
    }

    [Fact]
    public async Task A_visitor_gets_a_complete_clinic_and_every_role()
    {
        await using var api = Demo();
        using var http = api.CreateClient();

        var created = await http.PostAsync(Workspace, null, Cancel);
        var again = await http.PostAsync(Workspace, null, Cancel);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (created.StatusCode, again.StatusCode));
        var workspace = await JsonAsync(created);
        Assert.Equal("Harbor Clinic", (string?)workspace["name"]);
        // The guide knows its clinic by this time, so each answer must show it with the same digits.
        Assert.Equal(workspace.ToJsonString(), (await JsonAsync(await http.GetAsync("/api/workspace", Cancel))).ToJsonString());
        var expected = DateTimeOffset.UtcNow.AddHours(24);
        Assert.InRange((DateTimeOffset)workspace["expiresAt"]!, expected.AddMinutes(-1), expected);
        Assert.Contains("httponly", Assert.Single(created.Headers.GetValues("Set-Cookie")), StringComparison.Ordinal);
        var forms = await JsonAsync(await http.GetAsync("/api/forms", Cancel));
        Assert.Equal(["Cardiology intake", "Dermatology intake"], forms.AsArray().Select(form => (string?)form!["title"]));

        var staff = new StaffClient(http);
        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync(Responses)).StatusCode);
        Assert.Equal("clinician", (string?)(await JsonAsync(await SwitchAsync(http, "clinician")))["role"]);
        var samples = (await staff.ReadAsync(Responses))["items"]!.AsArray();
        Assert.Equal(3, samples.Count);
        Assert.Equal([2, 0, 3], samples.Select(sample => (int)sample!["importantFlags"]! + (int)sample["otherFlags"]!));
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/admin/forms")).StatusCode);

        Assert.Equal("admin", (string?)(await JsonAsync(await SwitchAsync(http, "admin")))["role"]);
        var path = await staff.FindAsync("forms", "cardiology");
        Assert.Equal(SeededForms.Cardiology, (await staff.ReadAsync($"{path}/versions")).AsArray().Count);
        var published = await staff.ChangeAndPublishAsync(path, draft => draft["title"] = "Heart intake");
        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        Assert.Equal(3, (await staff.ReadAsync("/api/admin/audit?limit=100"))["items"]!.AsArray()
            .Count(entry => (string?)entry!["action"] == "response.submitted"));
        Assert.Equal(3, (await staff.ReadAsync("/api/admin/deliveries"))["items"]!.AsArray().Count);

        await http.DeleteAsync("/api/staff/session", Cancel);
        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync("/api/admin/forms")).StatusCode);
        Assert.Equal("unknown_role", await CodeAsync(await SwitchAsync(http, "owner")));
    }

    [Fact]
    public async Task A_visitor_sees_and_changes_nothing_of_another_one()
    {
        await using var api = Demo();
        using var anna = await StartAsync(api);
        using var ben = await StartAsync(api);
        await SwitchAsync(anna, "clinician");
        var response = $"{Responses}/{(await new StaffClient(anna).ReadAsync(Responses))["items"]![0]!["id"]}";
        await SwitchAsync(anna, "admin");
        var admin = new StaffClient(anna);
        var form = await admin.FindAsync("forms", "dermatology");
        var section = await admin.FindAsync("sections", "medications");
        var version = $"/api/form-versions/{(await admin.ReadAsync($"{form}/versions"))[0]!["id"]}";
        var delivery = $"/api/admin/deliveries/{(await admin.ReadAsync("/api/admin/deliveries"))["items"]![0]!["id"]}/retry";
        await admin.ActivateAsync(form, 1);

        var other = new StaffClient(ben);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(version)).StatusCode);
        await SwitchAsync(ben, "clinician");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(response)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{response}/fhir")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Post, $"{response}/review", null)).StatusCode);
        await SwitchAsync(ben, "admin");
        foreach (var path in new[] { $"{form}/draft", $"{form}/versions/1", $"{section}/draft", $"{section}/dependents" })
        {
            Assert.Equal((path, HttpStatusCode.NotFound), (path, (await other.GetAsync(path)).StatusCode));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await other.PublishAsync(form, "\"x\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Post, delivery, null)).StatusCode);
        Assert.Equal(3, (await other.ReadAsync("/api/admin/audit"))["items"]!.AsArray().Count);
        var active = (await other.ReadAsync($"{await other.FindAsync("forms", "dermatology")}/versions")).AsArray()
            .Single(row => (bool)row!["active"]!);
        Assert.Equal(SeededForms.Dermatology, (int)active!["number"]!);
    }

    [Fact]
    public async Task The_staff_cookie_of_one_workspace_opens_no_other_one()
    {
        await using var api = Demo();
        using var anna = await StartAsync(api);
        using var ben = await StartAsync(api);
        var staff = CookieOf(await SwitchAsync(anna, "admin"));
        var workspace = CookieOf(await ben.PostAsync("/api/demo/staff-session", JsonContent.Create(new { role = "admin" }), Cancel));
        Assert.NotEqual(staff, workspace);

        using var mixed = api.CreateDefaultClient();
        var demo = await mixed.PostAsync(Workspace, null, Cancel);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/forms");
        request.Headers.Add("Cookie", $"{CookieOf(demo)}; {staff}");

        Assert.Equal("not_signed_in", await CodeAsync(await mixed.SendAsync(request, Cancel)));
    }

    [Fact]
    public async Task Nobody_can_sign_in_to_a_visitors_workspace_with_a_password()
    {
        await using var api = Demo();
        using var http = await StartAsync(api);

        foreach (var password in new[] { "", "local-staff", DatabaseFixture.StaffPassword })
        {
            var response = await new StaffClient(http).SignInAsync("admin@example.org", password);
            Assert.Equal("wrong_credentials", await CodeAsync(response));
        }
    }

    [Fact]
    public async Task An_expired_workspace_is_closed_and_then_deleted_with_everything_in_it()
    {
        var time = new MovedTime();
        await using var api = Demo(time: time);
        var (http, id) = await StartKnownAsync(api);
        await new PatientClient(http).StartAsync("Cardiology intake");
        await SwitchAsync(http, "admin");
        var admin = new StaffClient(http);
        await admin.SendAsync(
            HttpMethod.Put, "/api/admin/integrations/health-record/simulator-mode", new JsonObject { ["mode"] = "down" });
        time.Move(TimeSpan.FromHours(23));
        var (later, other) = await StartKnownAsync(api);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/forms", Cancel)).StatusCode);
        var before = await RowsAsync(other);

        time.Move(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(30));
        Assert.Equal("no_workspace", await CodeAsync(await http.GetAsync("/api/forms", Cancel)));
        Assert.True(await CleanAsync(time));
        Assert.NotEmpty(await RowsAsync(id));

        time.Move(TimeSpan.FromMinutes(1));
        Assert.True(await CleanAsync(time));

        Assert.Empty(await RowsAsync(id));
        Assert.Equal(before, await RowsAsync(other));
        Assert.Equal(HttpStatusCode.OK, (await later.GetAsync("/api/forms", Cancel)).StatusCode);
        Assert.Equal(1L, await database.SqlAsync(
            $"SELECT count(*) FROM access.workspace WHERE id = '{AccessModule.SeededWorkspaceId}'"));
    }

    [Fact]
    public async Task A_visitor_can_end_the_demo_and_start_again()
    {
        await using var api = Demo();
        var (http, first) = await StartKnownAsync(api);

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync(Workspace, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync("/api/workspace", Cancel)).StatusCode);
        Assert.NotEqual(first, await IdOfAsync(await http.PostAsync(Workspace, null, Cancel)));
        Assert.True((bool)(await database.SqlAsync($"SELECT expires_at <= now() FROM access.workspace WHERE id = '{first}'"))!);
    }

    [Fact]
    public async Task The_cleanup_deletes_only_what_nobody_can_open()
    {
        var workspace = await database.CreateWorkspaceAsync();
        var time = new MovedTime();
        await using var api = new ApiFactory(database.AppConnectionString, workspaceId: workspace, time: time);
        await new PatientClient(api.CreateClient()).StartAsync("Cardiology intake");
        await StaffClient.SignedInAsync(api);
        time.Move(TimeSpan.FromHours(2));
        var patient = new PatientClient(api.CreateClient());
        await patient.StartAsync("Cardiology intake");
        await database.SqlAsync($"""
            INSERT INTO intake.response (id, workspace_id, form_version_id, answers, revision, started_at, submitted_at)
            VALUES ('{Guid.NewGuid()}', '{workspace}', '{Guid.NewGuid()}', '[]', 2, now() - interval '2 days', now() - interval '2 days');
            """);

        time.Move(TimeSpan.FromHours(22) + TimeSpan.FromMinutes(2));
        Assert.True(await CleanAsync(time));

        Assert.Equal(HttpStatusCode.OK, (await patient.GetAsync()).StatusCode);
        Assert.Equal(2L, await database.SqlAsync($"SELECT count(*) FROM intake.response WHERE workspace_id = '{workspace}'"));
        Assert.Equal(0L, await database.SqlAsync($"""
            SELECT count(*) FROM access.staff_session s JOIN access.staff m ON m.id = s.staff_id
            WHERE m.workspace_id = '{workspace}'
            """));
    }

    [Theory]
    [InlineData("clinic_cleanup", "SELECT answers FROM intake.response")]
    [InlineData("clinic_cleanup", "SELECT token_hash FROM access.workspace")]
    [InlineData("clinic_cleanup", "UPDATE access.workspace SET expires_at = now()")]
    [InlineData("clinic_cleanup", "SELECT * FROM access.staff")]
    [InlineData("clinic_app", "DELETE FROM forms.form")]
    [InlineData("clinic_app", "DELETE FROM forms.form_version")]
    [InlineData("clinic_app", "DELETE FROM audit.audit_entry")]
    [InlineData("clinic_app", "DELETE FROM intake.response")]
    [InlineData("clinic_app", "DELETE FROM access.workspace")]
    public async Task Each_role_can_do_only_its_own_work(string role, string sql)
    {
        var problem = await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => database.SqlAsync($"BEGIN; SET LOCAL ROLE {role}; {sql}; ROLLBACK;"));

        Assert.Equal(Npgsql.PostgresErrorCodes.InsufficientPrivilege, problem.SqlState);
    }

    [Fact]
    public async Task One_address_gets_only_a_few_workspaces_in_an_hour()
    {
        await using var api = Demo(("WorkspacesPerClientPerHour", "2"));

        Assert.Equal(StatusCodes.Status201Created, await FromAsync(api, "203.0.113.5"));
        Assert.Equal(StatusCodes.Status201Created, await FromAsync(api, "203.0.113.5"));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await FromAsync(api, "203.0.113.5"));
        // One customer with IPv6 has all addresses of a network.
        Assert.Equal(StatusCodes.Status201Created, await FromAsync(api, "2001:db8:0:1::1"));
        Assert.Equal(StatusCodes.Status201Created, await FromAsync(api, "2001:db8:0:1::2"));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await FromAsync(api, "2001:db8:0:1:ffff::3"));
        Assert.Equal(StatusCodes.Status201Created, await FromAsync(api, "2001:db8:0:2::1"));
        // Only the proxy, which is in a private network, can name another address.
        Assert.Equal(StatusCodes.Status201Created, await FromAsync(api, "172.20.0.3", forwardedFor: "198.51.100.1"));
        Assert.Equal(StatusCodes.Status201Created, await FromAsync(api, "172.20.0.3", forwardedFor: "198.51.100.1"));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await FromAsync(api, "172.20.0.3", forwardedFor: "198.51.100.1"));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await FromAsync(api, "203.0.113.5", forwardedFor: "198.51.100.9"));
    }

    [Fact]
    public async Task The_number_of_workspaces_is_limited()
    {
        await using var api = Demo(("MaxWorkspaces", "0"));
        using var http = api.CreateClient();

        var response = await http.PostAsync(Workspace, null, Cancel);

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "demo_full"), (response.StatusCode, await CodeAsync(response)));
    }

    [Fact]
    public async Task Trying_again_while_the_demo_is_full_does_not_use_up_the_budget_of_the_visitor()
    {
        await using var api = Demo(("MaxWorkspaces", "0"), ("WorkspacesPerClientPerHour", "1"));
        using var http = api.CreateClient();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("demo_full", await CodeAsync(await http.PostAsync(Workspace, null, Cancel)));
        }
    }

    [Fact]
    public void The_cleanup_opens_no_port_and_has_a_name_of_its_own()
    {
        using var host = CleanupWorker.CreateHost(["--ConnectionStrings:Cleanup=Host=localhost"]);

        // A proxy with an old address would send it the requests of patients.
        Assert.Null(host.Services.GetService<Microsoft.AspNetCore.Hosting.Server.IServer>());
        // Metrics with the name of the API would hide that the API is down.
        Assert.Equal("clinic-intake-cleanup", host.Services.GetRequiredService<ServiceIdentity>().Name);
    }

    [Fact]
    public async Task Too_many_requests_are_refused_for_one_workspace_only()
    {
        await using var api = Demo(("RequestsPerWorkspacePerSecond", "1"), ("BurstSeconds", "5"), ("RequestsPerClientPerSecond", "1000"));
        using var http = await StartAsync(api);
        using var other = await StartAsync(api);

        var responses = new List<HttpResponseMessage>();
        for (var count = 0; count < 12; count++)
        {
            responses.Add(await http.GetAsync("/api/forms", Cancel));
        }

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        var refused = responses.Last(response => response.StatusCode == HttpStatusCode.TooManyRequests);
        Assert.Equal("too_many_requests", await CodeAsync(refused));
        Assert.NotNull(refused.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/forms", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/live", Cancel)).StatusCode);
    }

    [Fact]
    public async Task Too_many_requests_without_a_workspace_are_refused()
    {
        await using var api = Demo(("RequestsPerClientPerSecond", "1"), ("BurstSeconds", "3"));
        using var http = api.CreateClient();

        var codes = new List<HttpStatusCode>();
        for (var count = 0; count < 10; count++)
        {
            codes.Add((await http.GetAsync("/api/workspace", Cancel)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, codes[0]);
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
    }

    [Fact]
    public async Task One_workspace_can_hold_only_so_much()
    {
        // A new workspace has 2 forms and 1 section, with 11 versions, and 3 responses.
        var versions = 0;
        await using (var counting = Demo())
        {
            var (_, id) = await StartKnownAsync(counting);
            versions = (int)(long)(await database.SqlAsync($"""
                SELECT (SELECT count(*) FROM forms.form_version v JOIN forms.form f ON f.id = v.form_id WHERE f.workspace_id = '{id}')
                     + (SELECT count(*) FROM forms.section_version v JOIN forms.section s ON s.id = v.section_id WHERE s.workspace_id = '{id}')
                """))!;
        }
        await using var api = Demo(
            ("MaxResponses", "4"), ("MaxDefinitions", "4"), ("MaxVersions", $"{versions + 1}"));
        using var http = await StartAsync(api);
        var patient = new PatientClient(http);
        Assert.Equal(HttpStatusCode.Created, (await patient.StartAsync("Cardiology intake")).StatusCode);
        Assert.Equal("workspace_full", await CodeAsync(await patient.StartAsync("Cardiology intake")));

        await SwitchAsync(http, "admin");
        var admin = new StaffClient(http);
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync("forms", "one")).StatusCode);
        Assert.Equal("workspace_full", await CodeAsync(await CreateAsync("forms", "two")));
        Assert.Equal("workspace_full", await CodeAsync(await CreateAsync("sections", "three")));

        var form = await admin.FindAsync("forms", "cardiology");
        Assert.Equal(HttpStatusCode.Created, (await admin.ChangeAndPublishAsync(form, draft => draft["title"] = "A")).StatusCode);
        Assert.Equal("workspace_full", await CodeAsync(await admin.ChangeAndPublishAsync(form, draft => draft["title"] = "B")));
        var section = await admin.FindAsync("sections", "medications");
        Assert.Equal("workspace_full", await CodeAsync(await admin.ChangeAndPublishAsync(section, draft => draft["title"] = "C")));

        Task<HttpResponseMessage> CreateAsync(string kind, string slug) => admin.SendAsync(
            HttpMethod.Post, $"/api/admin/{kind}", new JsonObject { ["slug"] = slug, ["title"] = slug });
    }

    [Fact]
    public async Task A_workspace_that_is_not_complete_is_closed_at_once()
    {
        await using var api = Demo(configure: builder => builder.ConfigureTestServices(
            services => services.AddScoped<IWorkspaceSeed, BrokenSeed>()));
        using var http = api.CreateClient();

        var response = await http.PostAsync(Workspace, null, Cancel);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(true, await database.SqlAsync(
            $"SELECT expires_at <= now() FROM access.workspace WHERE id = '{BrokenSeed.WorkspaceId}'"));
    }

    [Fact]
    public async Task Without_the_public_demo_its_endpoints_do_not_exist()
    {
        await using var api = new ApiFactory(database.AppConnectionString);
        using var http = api.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync(Workspace, null, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.DeleteAsync(Workspace, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SwitchAsync(http, "admin")).StatusCode);
        var workspace = await http.GetFromJsonAsync<JsonObject>("/api/workspace", Cancel);
        Assert.Equal("""{"name":"Harbor Clinic"}""", workspace!.ToJsonString());
    }

    private sealed class BrokenSeed : IWorkspaceSeed
    {
        public static Guid WorkspaceId { get; private set; }

        public Task SeedAsync(Guid workspaceId, CancellationToken cancellationToken)
        {
            WorkspaceId = workspaceId;
            throw new InvalidOperationException("This seed always fails.");
        }
    }

    private ApiFactory Demo(params (string Name, string Value)[] settings) => Demo(null, null, settings);

    private ApiFactory Demo(
        TimeProvider? time = null, Action<IWebHostBuilder>? configure = null, params (string Name, string Value)[] settings) =>
        new(database.AppConnectionString, time: time, configure: builder =>
        {
            builder.UseSetting("Demo:Workspaces", "true");
            // The tests share one database, and their visitors have no address.
            builder.UseSetting("Demo:MaxWorkspaces", "100000");
            builder.UseSetting("Demo:WorkspacesPerClientPerHour", "1000");
            foreach (var (name, value) in settings)
            {
                builder.UseSetting($"Demo:{name}", value);
            }
            configure?.Invoke(builder);
        });

    private static async Task<HttpClient> StartAsync(ApiFactory api)
    {
        var http = api.CreateClient();
        Assert.Equal(HttpStatusCode.Created, (await http.PostAsync(Workspace, null, Cancel)).StatusCode);
        return http;
    }

    private async Task<(HttpClient Http, Guid Id)> StartKnownAsync(ApiFactory api)
    {
        var http = api.CreateClient();
        return (http, await IdOfAsync(await http.PostAsync(Workspace, null, Cancel)));
    }

    private static Task<HttpResponseMessage> SwitchAsync(HttpClient http, string role) =>
        http.PostAsJsonAsync("/api/demo/staff-session", new { role }, Cancel);

    private static string CookieOf(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

    private static async Task<int> FromAsync(ApiFactory api, string address, string? forwardedFor = null)
    {
        var context = await api.Server.SendAsync(
            context =>
            {
                context.Request.Method = "POST";
                context.Request.Path = Workspace;
                context.Connection.RemoteIpAddress = IPAddress.Parse(address);
                if (forwardedFor is not null)
                {
                    context.Request.Headers["X-Forwarded-For"] = forwardedFor;
                }
            },
            Cancel);
        return context.Response.StatusCode;
    }

    private async Task<bool> CleanAsync(TimeProvider time)
    {
        using var worker = new CleanupWorker(
            database.CleanupConnectionString, time, NullLogger<CleanupWorker>.Instance);
        return await worker.RunAsync(Cancel);
    }

    private async Task<Guid> IdOfAsync(HttpResponseMessage created)
    {
        var token = Base64Url.DecodeFromChars(CookieOf(created).Split('=')[1]);
        return (Guid)(await database.SqlAsync(
            $"SELECT id FROM access.workspace WHERE token_hash = '\\x{Convert.ToHexString(SHA256.HashData(token))}'"))!;
    }

    /// <summary>
    /// The number of rows in each table that has any for this workspace. It reads the names of the tables from the
    /// database, so a new table with a workspace cannot be forgotten.
    /// </summary>
    private async Task<Dictionary<string, long>> RowsAsync(Guid workspace)
    {
        var tables = JsonSerializer.Deserialize<string[]>((string)(await database.SqlAsync("""
            SELECT json_agg(table_schema || '.' || table_name)::text FROM information_schema.columns
            WHERE column_name = 'workspace_id'
            """))!)!;
        Assert.True(tables.Length >= 9);
        var sources = tables.Select(table => (table, sql: $"SELECT count(*) FROM {table} WHERE workspace_id = '{workspace}'"))
            .Append(("access.workspace", $"SELECT count(*) FROM access.workspace WHERE id = '{workspace}'"));
        var rows = new Dictionary<string, long>();
        foreach (var (table, sql) in sources)
        {
            if ((long)(await database.SqlAsync(sql))! is var count and > 0)
            {
                rows[table] = count;
            }
        }
        // The tables below these have no workspace of their own, and none of their rows can stay alone.
        foreach (var (table, column, parent) in new[]
        {
            ("forms.form_version", "form_id", "forms.form"), ("forms.section_version", "section_id", "forms.section"),
            ("forms.form_version_section", "form_version_id", "forms.form_version"),
            ("intake.flag", "response_id", "intake.response"), ("access.staff_session", "staff_id", "access.staff"),
        })
        {
            Assert.Equal(0L, await database.SqlAsync(
                $"SELECT count(*) FROM {table} t WHERE NOT EXISTS (SELECT 1 FROM {parent} p WHERE p.id = t.{column})"));
        }
        return rows;
    }
}
