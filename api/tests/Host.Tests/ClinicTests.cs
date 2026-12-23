using System.Net;
using System.Text.Json.Nodes;
using static ClinicIntake.Host.Tests.PatientClient;

namespace ClinicIntake.Host.Tests;

/// <summary>What clinicians see of the submitted responses, and what the audit log keeps about it.</summary>
[Collection("forms")]
public sealed class ClinicTests(DatabaseFixture database)
{
    private const string Responses = "/api/clinic/responses";
    private const string Dermatology = "Dermatology intake";
    private const string Cardiology = "Cardiology intake";
    private const string Marker = "marker-77d1-must-not-leak";

    /// <summary>Raises an important flag for the mole and one for the family.</summary>
    private const string Flagged = $$$"""
        [
          {"linkId":"about-you","item":[{"linkId":"birth-date","answer":[{"valueDate":"1980-02-29"}]}]},
          {"linkId":"skin-problem","item":[
            {"linkId":"problem-type","answer":[{"valueCoding":{"code":"mole"}}]},
            {"linkId":"body-areas","answer":[{"valueCoding":{"code":"face"}}]},
            {"linkId":"mole-details","item":[
              {"linkId":"mole-changed","answer":[{"valueBoolean":true}]},
              {"linkId":"mole-size","answer":[{"valueDecimal":4.5}]}]}]},
          {"linkId":"history","item":[
            {"linkId":"family-skin-cancer","answer":[{"valueBoolean":true}]},
            {"linkId":"history-notes","answer":[{"valueString":"{{{Marker}}}"}]}]},
          {"linkId":"medications","item":[
            {"linkId":"takes-medication","answer":[{"valueBoolean":false}]},
            {"linkId":"has-allergy","answer":[{"valueBoolean":false}]}]}
        ]
        """;

    private static readonly string Plain = Flagged
        .Replace("""{"linkId":"mole-changed","answer":[{"valueBoolean":true}]}""", """{"linkId":"mole-changed","answer":[{"valueBoolean":false}]}""", StringComparison.Ordinal)
        .Replace("""{"linkId":"family-skin-cancer","answer":[{"valueBoolean":true}]}""", """{"linkId":"family-skin-cancer","answer":[{"valueBoolean":false}]}""", StringComparison.Ordinal);

    [Fact]
    public async Task A_clinician_finds_reads_and_reviews_a_response()
    {
        await using var api = await ApiAsync();
        await SubmitAsync(api, Flagged);
        await StartedAsync(api, Dermatology);
        var clinician = await StaffClient.SignedInAsync(api, "clinician");

        var row = Assert.Single((await clinician.ReadAsync(Responses))["items"]!.AsArray())!;
        Assert.Equal(Dermatology, (string?)row["formTitle"]);
        Assert.Equal(SeededForms.Dermatology, (int)row["formVersion"]!);
        Assert.Null(row["reviewedAt"]);
        Assert.Equal(2, (int)row["importantFlags"]! + (int)row["otherFlags"]!);

        var path = $"{Responses}/{row["id"]}";
        var response = await clinician.ReadAsync(path);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Flagged), response["answers"]));
        Assert.Equal(
            ["mole-changed", "family-skin-cancer"],
            response["flags"]!.AsArray().Select(flag => (string?)flag!["linkId"]));

        var review = await JsonAsync(await clinician.SendAsync(HttpMethod.Post, $"{path}/review", null));
        Assert.Equal("Demo clinician", (string?)review["reviewedBy"]);
        var after = await clinician.ReadAsync(path);
        Assert.Equal((string?)review["reviewedAt"], (string?)after["reviewedAt"]);
        Assert.Equal("Demo clinician", (string?)(await clinician.ReadAsync(Responses))["items"]![0]!["reviewedBy"]);
    }

    /// <summary>A flag message says what the patient answered, and opening a list creates no audit entry.</summary>
    [Fact]
    public async Task A_list_shows_no_answer_and_no_flag_message()
    {
        await using var api = await ApiAsync();
        await SubmitAsync(api, Flagged);
        var clinician = await StaffClient.SignedInAsync(api, "clinician");

        var row = (await clinician.ReadAsync(Responses))["items"]![0]!.AsObject();

        Assert.Equal(
            ["formTitle", "formVersion", "id", "importantFlags", "otherFlags", "submittedAt"],
            row.Select(field => field.Key).Order());
    }

    [Fact]
    public async Task An_old_response_shows_the_questions_of_its_own_version()
    {
        await using var api = await ApiAsync();
        await SubmitAsync(api, Plain);
        var admin = await StaffClient.SignedInAsync(api);
        var form = await admin.FindAsync("forms", "dermatology");
        var published = await admin.ChangeAndPublishAsync(form, draft =>
        {
            draft["title"] = "Skin visit";
            draft["item"]![0]!["item"]![0]!["text"] = "Another question?";
        });
        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        var clinician = await StaffClient.SignedInAsync(api, "clinician");

        var row = (await clinician.ReadAsync($"{Responses}?form={form.Split('/')[^1]}"))["items"]![0]!;
        var response = await clinician.ReadAsync($"{Responses}/{row["id"]}");
        var version = await clinician.ReadAsync($"/api/form-versions/{response["formVersionId"]}");
        var export = await clinician.ReadAsync($"{Responses}/{row["id"]}/fhir");

        Assert.Equal(Dermatology, (string?)row["formTitle"]);
        Assert.Equal(SeededForms.Dermatology, (int)response["formVersion"]!);
        var question = (string?)version["item"]![0]!["item"]![0]!["text"];
        Assert.NotEqual("Another question?", question);
        Assert.Equal(question, (string?)export["item"]![0]!["item"]![0]!["text"]);
        Assert.EndsWith($"|{SeededForms.Dermatology}", (string?)export["questionnaire"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_list_filters_by_form_time_and_flag()
    {
        // In the future, because the test client drops a cookie that has expired.
        var clock = new Clock { Now = new(2030, 3, 10, 12, 0, 0, TimeSpan.Zero) };
        await using var api = await ApiAsync(clock);
        await SubmitAsync(api, Flagged);
        clock.Now = clock.Now.AddDays(1);
        await SubmitAsync(api, Plain);
        var clinician = await StaffClient.SignedInAsync(api, "clinician");
        var patient = new PatientClient(api.CreateClient());

        Assert.Equal(["11", "10"], await DaysAsync(""));
        Assert.Equal(["11", "10"], await DaysAsync($"?form={await patient.FindFormAsync(Dermatology)}"));
        Assert.Empty(await DaysAsync($"?form={await patient.FindFormAsync(Cardiology)}"));
        Assert.Empty(await DaysAsync($"?form={Guid.NewGuid()}"));
        Assert.Equal(["10"], await DaysAsync("?flag=any"));
        Assert.Equal(["11"], await DaysAsync("?from=2030-03-11T12:00:00Z"));
        Assert.Equal(["10"], await DaysAsync("?before=2030-03-11T12:00:00Z"));
        // The same moment in the time zone of the clinic.
        Assert.Equal(["11"], await DaysAsync("?from=2030-03-11T14:00:00%2B02:00"));
        Assert.Empty(await DaysAsync("?flag=any&from=2030-03-11T00:00:00Z"));

        async Task<IEnumerable<string>> DaysAsync(string query) =>
            (await clinician.ReadAsync(Responses + query))["items"]!.AsArray()
                .Select(row => ((string)row!["submittedAt"]!)[8..10]);
    }

    [Theory]
    [InlineData("form=x")]
    [InlineData("from=yesterday")]
    [InlineData("flag=red")]
    [InlineData("cursor=x")]
    [InlineData("cursor=9999999999999999999-0193e2a0111170008000000000000001")]
    [InlineData("limit=many")]
    public async Task A_filter_that_nobody_can_read_is_a_malformed_request(string query)
    {
        await using var api = await ApiAsync();
        var clinician = await StaffClient.SignedInAsync(api, "clinician");

        var response = await clinician.GetAsync($"{Responses}?{query}");

        Assert.Equal((HttpStatusCode.BadRequest, "malformed_request"), (response.StatusCode, await CodeAsync(response)));
    }

    /// <summary>Several responses of one moment, because then the time alone does not give an order.</summary>
    [Fact]
    public async Task Pages_show_each_entry_once_also_when_new_ones_arrive()
    {
        var clock = new Clock { Now = new(2030, 3, 10, 12, 0, 0, TimeSpan.Zero) };
        await using var api = await ApiAsync(clock);
        for (var count = 0; count < 5; count++)
        {
            await SubmitAsync(api, Plain);
        }
        var clinician = await StaffClient.SignedInAsync(api, "clinician");
        var admin = await StaffClient.SignedInAsync(api);

        foreach (var (staff, path) in new[] { (clinician, Responses), (admin, "/api/admin/audit") })
        {
            var seen = new List<string?>();
            var next = "";
            do
            {
                var page = await staff.ReadAsync($"{path}?limit=2{next}");
                Assert.InRange(page["items"]!.AsArray().Count, 1, 2);
                seen.AddRange(page["items"]!.AsArray().Select(row => (string?)row!["id"]));
                next = (string?)page["next"] is { } cursor ? $"&cursor={cursor}" : null;
                if (seen.Count == 2)
                {
                    clock.Now = clock.Now.AddMinutes(1);
                    await SubmitAsync(api, Plain);
                }
            }
            while (next is not null);
            Assert.Equal(path == Responses ? 5 : 6, seen.Count);
            Assert.Equal(seen.Count, seen.Distinct().Count());
        }
        // A size outside the limits gets the nearest one.
        Assert.Single((await clinician.ReadAsync($"{Responses}?limit=0"))["items"]!.AsArray());
        Assert.Equal(7, (await clinician.ReadAsync($"{Responses}?limit=1000"))["items"]!.AsArray().Count);
    }

    [Fact]
    public async Task Each_audited_action_creates_exactly_one_entry_without_answers()
    {
        var workspace = await database.CreateWorkspaceAsync();
        await using var api = new ApiFactory(database.AppConnectionString, workspaceId: workspace);
        var admin = await StaffClient.SignedInAsync(api);
        var clinician = await StaffClient.SignedInAsync(api, "clinician");

        // The patient uses the browser of the admin, and still it is a patient who submits.
        var patient = new PatientClient(admin.Http);
        await patient.StartAsync(Dermatology);
        await patient.SaveAsync(Flagged);
        await patient.SubmitAsync();
        await patient.SubmitAsync();
        await patient.GetAsync();
        var id = (string)(await clinician.ReadAsync(Responses))["items"]![0]!["id"]!;
        var path = $"{Responses}/{id}";
        await clinician.GetAsync(path);
        await clinician.GetAsync($"{path}/fhir");
        await clinician.SendAsync(HttpMethod.Post, $"{path}/review", null);
        await clinician.SendAsync(HttpMethod.Post, $"{path}/review", null);
        await clinician.GetAsync($"{Responses}/{Guid.NewGuid()}");

        var form = await admin.FindAsync("forms", "dermatology");
        var published = await admin.ChangeAndPublishAsync(form, draft => draft["title"] = "Skin visit");
        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        var (_, revision) = await admin.DraftAsync(form);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PublishAsync(form, revision)).StatusCode);
        await admin.ActivateAsync(form, 1);
        await admin.ActivateAsync(form, 1);
        await admin.ActivateAsync(form, SeededForms.Dermatology + 1);
        var section = await admin.FindAsync("sections", "medications");
        await admin.ChangeAndPublishAsync(section, draft => draft["title"] = "Your medication");
        await admin.SendAsync(
            HttpMethod.Post, $"{section}/publish-dependents", new JsonObject { ["sectionVersion"] = 3 });

        var text = await (await admin.GetAsync("/api/admin/audit")).Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        var entries = JsonNode.Parse(text)!["items"]!.AsArray().Reverse().ToList();
        Assert.Equal(
            [
                $"response.submitted dermatology {SeededForms.Dermatology} ",
                $"response.read dermatology {SeededForms.Dermatology} Demo clinician",
                $"response.exported dermatology {SeededForms.Dermatology} Demo clinician",
                $"response.reviewed dermatology {SeededForms.Dermatology} Demo clinician",
                $"form.published dermatology {SeededForms.Dermatology + 1} Demo admin",
                "form.rolled_back dermatology 1 Demo admin",
                $"form.activated dermatology {SeededForms.Dermatology + 1} Demo admin",
                "section.published medications 3 Demo admin",
            ],
            entries.Take(8).Select(entry =>
                $"{entry!["action"]} {entry["slug"]} {entry["version"]} {entry["staffName"]}"));
        Assert.Equal(
            [$"form.published cardiology {SeededForms.Cardiology + 1}", $"form.published dermatology {SeededForms.Dermatology + 2}"],
            entries.Skip(8).Select(entry => $"{entry!["action"]} {entry["slug"]} {entry["version"]}").Order());
        Assert.All(entries.Take(4), entry => Assert.Equal(id, (string?)entry!["targetId"]));
        Assert.All(entries, entry => Assert.Matches("^[0-9a-f]{32}$", (string?)entry!["traceId"]));
        Assert.DoesNotContain(Marker, text);
        Assert.DoesNotContain("mole", text);
        Assert.DoesNotContain(Marker, string.Join('\n', ApiTests.TelemetryText(api)));
    }

    [Fact]
    public async Task Of_concurrent_reviews_and_submissions_only_one_counts()
    {
        await using var api = await ApiAsync();
        var patient = await StartedAsync(api, Dermatology);
        await patient.SaveAsync(Plain);
        var tabs = Enumerable.Range(0, 5).Select(_ => new PatientClient(patient.Http) { Revision = patient.Revision });
        await Task.WhenAll(tabs.Select(tab => tab.SubmitAsync()));
        var clinician = await StaffClient.SignedInAsync(api, "clinician");
        var id = (await clinician.ReadAsync(Responses))["items"]![0]!["id"];

        var reviews = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            clinician.SendAsync(HttpMethod.Post, $"{Responses}/{id}/review", null)));

        Assert.All(reviews, review => Assert.Equal(HttpStatusCode.OK, review.StatusCode));
        Assert.Single((await Task.WhenAll(reviews.Select(async review => (string?)(await JsonAsync(review))["reviewedAt"]))).Distinct());
        var admin = await StaffClient.SignedInAsync(api);
        Assert.Equal(
            ["response.reviewed", "response.submitted"],
            (await admin.ReadAsync("/api/admin/audit"))["items"]!.AsArray().Select(entry => (string?)entry!["action"]));
    }

    /// <summary>Without an entry, a change does not happen and nobody sees an answer.</summary>
    [Fact]
    public async Task Without_the_audit_log_nothing_is_changed_or_shown()
    {
        await using var api = await ApiAsync();
        await SubmitAsync(api, Flagged);
        var waiting = await StartedAsync(api, Dermatology);
        await waiting.SaveAsync(Plain);
        var clinician = await StaffClient.SignedInAsync(api, "clinician");
        var admin = await StaffClient.SignedInAsync(api);
        var id = (await clinician.ReadAsync(Responses))["items"]![0]!["id"];
        var form = await admin.FindAsync("forms", "dermatology");

        await database.SqlAsync("REVOKE INSERT ON audit.audit_entry FROM clinic_app");
        try
        {
            HttpResponseMessage[] replies =
            [
                await clinician.GetAsync($"{Responses}/{id}"),
                await clinician.GetAsync($"{Responses}/{id}/fhir"),
                await clinician.SendAsync(HttpMethod.Post, $"{Responses}/{id}/review", null),
                await waiting.SubmitAsync(),
                await admin.ActivateAsync(form, 1),
            ];
            foreach (var reply in replies)
            {
                Assert.Equal(HttpStatusCode.InternalServerError, reply.StatusCode);
                Assert.DoesNotContain(
                    Marker, await reply.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            }
        }
        finally
        {
            await database.SqlAsync("GRANT INSERT ON audit.audit_entry TO clinic_app");
        }

        var row = Assert.Single((await clinician.ReadAsync(Responses))["items"]!.AsArray())!;
        Assert.Null(row["reviewedAt"]);
        Assert.Equal(SeededForms.Dermatology, (int)(await admin.ReadAsync($"{form}/versions")).AsArray().Single(version => (bool)version!["active"]!)!["number"]!);
        Assert.Equal(HttpStatusCode.OK, (await waiting.SubmitAsync()).StatusCode);
    }

    [Fact]
    public async Task Another_workspace_sees_no_response_and_no_entry()
    {
        await using var api = await ApiAsync();
        await using var other = await ApiAsync();
        await SubmitAsync(api, Plain);
        var id = (await (await StaffClient.SignedInAsync(api, "clinician")).ReadAsync(Responses))["items"]![0]!["id"];
        var form = await new PatientClient(api.CreateClient()).FindFormAsync(Dermatology);
        var stranger = await StaffClient.SignedInAsync(other, "clinician");

        Assert.Empty((await stranger.ReadAsync(Responses))["items"]!.AsArray());
        Assert.Empty((await stranger.ReadAsync($"{Responses}?form={form}"))["items"]!.AsArray());
        foreach (var reply in new[]
        {
            await stranger.GetAsync($"{Responses}/{id}"),
            await stranger.GetAsync($"{Responses}/{id}/fhir"),
            await stranger.SendAsync(HttpMethod.Post, $"{Responses}/{id}/review", null),
        })
        {
            Assert.Equal((HttpStatusCode.NotFound, "not_found"), (reply.StatusCode, await CodeAsync(reply)));
        }
        var admin = await StaffClient.SignedInAsync(other);
        Assert.Empty((await admin.ReadAsync("/api/admin/audit"))["items"]!.AsArray());
    }

    [Fact]
    public async Task A_draft_cannot_be_read_exported_or_reviewed()
    {
        await using var api = await ApiAsync();
        var patient = await StartedAsync(api, Dermatology);
        var id = (await JsonAsync(await patient.GetAsync()))["id"];
        var clinician = await StaffClient.SignedInAsync(api, "clinician");

        Assert.Equal(HttpStatusCode.NotFound, (await clinician.GetAsync($"{Responses}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clinician.GetAsync($"{Responses}/{id}/fhir")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await clinician.SendAsync(HttpMethod.Post, $"{Responses}/{id}/review", null)).StatusCode);
    }

    [Fact]
    public async Task An_export_is_a_file_that_no_browser_stores()
    {
        await using var api = await ApiAsync();
        await SubmitAsync(api, Flagged);
        var clinician = await StaffClient.SignedInAsync(api, "clinician");
        var id = (await clinician.ReadAsync(Responses))["items"]![0]!["id"];

        var response = await clinician.GetAsync($"{Responses}/{id}/fhir");

        Assert.Equal("application/fhir+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal($"dermatology-{id}.json", response.Content.Headers.ContentDisposition!.FileName);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Contains("\"valueDecimal\":4.5", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("UPDATE audit.audit_entry SET action = 'x'")]
    [InlineData("DELETE FROM audit.audit_entry")]
    [InlineData("TRUNCATE audit.audit_entry")]
    public async Task The_application_cannot_change_the_audit_log(string sql)
    {
        await using var source = Npgsql.NpgsqlDataSource.Create(database.AppConnectionString);
        await using var command = source.CreateCommand(sql);

        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));

        Assert.Equal(Npgsql.PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    private async Task<ApiFactory> ApiAsync(TimeProvider? time = null) =>
        new(database.AppConnectionString, workspaceId: await database.CreateWorkspaceAsync(), time: time);

    private static async Task<PatientClient> StartedAsync(ApiFactory api, string title)
    {
        var patient = new PatientClient(api.CreateClient());
        Assert.Equal(HttpStatusCode.Created, (await patient.StartAsync(title)).StatusCode);
        return patient;
    }

    private static async Task SubmitAsync(ApiFactory api, string answers)
    {
        var patient = await StartedAsync(api, Dermatology);
        Assert.Equal(HttpStatusCode.NoContent, (await patient.SaveAsync(answers)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await patient.SubmitAsync()).StatusCode);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
