using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using static ClinicIntake.Host.Tests.PatientClient;

namespace ClinicIntake.Host.Tests;

[Collection("forms")]
public sealed class IntakeTests(DatabaseFixture database)
{
    private const string Dermatology = "Dermatology intake";
    private const string Cardiology = "Cardiology intake";
    private const string Marker = "marker-91c4-must-not-leak";

    /// <summary>A complete Dermatology form that raises two flags.</summary>
    private const string Complete = $$$"""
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

    private static string History(string notes) =>
        $$"""[{"linkId":"history","item":[{"linkId":"history-notes","answer":[{"valueString":"{{notes}}"}]}]}]""";

    [Fact]
    public async Task A_patient_saves_returns_and_submits()
    {
        await using var api = Api();
        var patient = new PatientClient(api.CreateClient());

        Assert.Equal(HttpStatusCode.NoContent, (await patient.GetAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await patient.StartAsync(Dermatology)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await patient.SaveAsync(Complete)).StatusCode);

        var saved = await JsonAsync(await patient.GetAsync());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Complete), saved["answers"]));
        Assert.Null(saved["submittedAt"]);

        var submitted = await patient.SubmitAsync();
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        Assert.NotNull((await JsonAsync(submitted))["submittedAt"]);
        Assert.Equal(2L, await FlagsAsync(api));
    }

    [Fact]
    public async Task A_submitted_response_is_read_only_and_a_second_submission_gets_the_first_result()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);
        await patient.SaveAsync(Complete);
        var first = await JsonAsync(await patient.SubmitAsync());

        patient.Revision = null;
        var second = await patient.SubmitAsync();
        var save = await patient.SaveAsync("[]");

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal((string?)first["submittedAt"], (string?)(await JsonAsync(second))["submittedAt"]);
        Assert.Equal(HttpStatusCode.Conflict, save.StatusCode);
        Assert.Equal("response_submitted", await CodeAsync(save));
    }

    [Fact]
    public async Task A_tab_with_an_old_form_cannot_save_into_the_new_one()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);
        var oldTab = new PatientClient(patient.Http) { Revision = patient.Revision };
        await patient.StartAsync(Cardiology);

        var birthDate = """[{"linkId":"about-you","item":[{"linkId":"birth-date","answer":[{"valueDate":"1980-02-29"}]}]}]""";

        Assert.Equal(HttpStatusCode.PreconditionFailed, (await oldTab.SaveAsync(birthDate)).StatusCode);
    }

    [Fact]
    public async Task Of_two_saves_with_one_revision_only_one_succeeds()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);
        var otherTab = new PatientClient(patient.Http) { Revision = patient.Revision };

        var results = await Task.WhenAll(patient.SaveAsync(History("one")), otherTab.SaveAsync(History("two")));

        Assert.Equal(
            [HttpStatusCode.NoContent, HttpStatusCode.PreconditionFailed],
            results.Select(result => result.StatusCode).Order());
        var old = results.Single(result => result.StatusCode == HttpStatusCode.PreconditionFailed);
        Assert.Equal("old_revision", await CodeAsync(old));
    }

    [Fact]
    public async Task Concurrent_submissions_create_one_submission_and_one_set_of_flags()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);
        await patient.SaveAsync(Complete);
        var tabs = Enumerable.Range(0, 5).Select(_ => new PatientClient(patient.Http) { Revision = patient.Revision });

        var results = await Task.WhenAll(tabs.Select(tab => tab.SubmitAsync()));

        Assert.All(results, result => Assert.Equal(HttpStatusCode.OK, result.StatusCode));
        Assert.Equal(2L, await FlagsAsync(api));
        Assert.Single(api.Logs.ToArray(), entry => entry.EventId.Name == "response.submitted");
    }

    [Fact]
    public async Task A_change_needs_a_session_and_a_revision()
    {
        await using var api = Api();
        var stranger = new PatientClient(api.CreateClient()) { Revision = "\"1\"" };
        var patient = await StartedAsync(api);
        patient.Revision = null;

        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.SaveAsync("[]")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.SubmitAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await patient.SaveAsync("[]")).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await patient.SubmitAsync()).StatusCode);
    }

    /// <summary>nginx marks the tag of a compressed response as weak.</summary>
    [Fact]
    public async Task A_weak_tag_from_a_proxy_is_the_same_revision()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);
        patient.Revision = $"W/{patient.Revision}";

        Assert.Equal(HttpStatusCode.NoContent, (await patient.SaveAsync("[]")).StatusCode);
    }

    [Theory]
    [InlineData("""{"linkId":"skin-problem","item":[{"linkId":"problem-other","answer":[{"valueString":"x"}]}]}""", "answer.disabled")]
    [InlineData("""{"linkId":"skin-problem","item":[{"linkId":"itch-level","answer":[{"valueString":"x"}]}]}""", "answer.wrong_type")]
    [InlineData("""{"linkId":"skin-problem","item":[{"linkId":"problem-type","answer":[{"valueCoding":{"code":"x"}}]}]}""", "answer.unknown_option")]
    [InlineData("""{"linkId":"other"}""", "answer.unknown_item")]
    public async Task A_save_with_a_wrong_answer_is_refused(string item, string rule)
    {
        await using var api = Api();
        var patient = await StartedAsync(api);

        var result = await patient.SaveAsync($"[{item}]");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, result.StatusCode);
        var problem = await JsonAsync(result);
        Assert.Equal("answers_rejected", (string?)problem["code"]);
        Assert.Equal(rule, (string?)problem["errors"]![0]!["code"]);
    }

    [Fact]
    public async Task A_draft_can_break_a_limit_but_a_submission_cannot()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);

        var save = await patient.SaveAsync(
            """[{"linkId":"skin-problem","item":[{"linkId":"itch-level","answer":[{"valueInteger":11}]}]}]""");
        var submit = await patient.SubmitAsync();

        Assert.Equal(HttpStatusCode.NoContent, save.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, submit.StatusCode);
        var rules = (await JsonAsync(submit))["errors"]!.AsArray().Select(error => (string?)error!["code"]).ToList();
        Assert.Contains("answer.above_maximum", rules);
        Assert.Contains("answer.required", rules);
    }

    [Theory]
    [InlineData("""[null]""")]
    [InlineData("""null""")]
    [InlineData("""[{"linkId":"history","extra":1}]""")]
    [InlineData("""[{"linkId":"history\u0000"}]""")]
    [InlineData("""[""")]
    public async Task Broken_json_is_a_malformed_request(string answers)
    {
        await using var api = Api();
        var patient = await StartedAsync(api);

        var result = await patient.SaveAsync(answers);

        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal("malformed_request", await CodeAsync(result));
    }

    [Fact]
    public async Task A_response_keeps_its_version_after_a_new_one_is_active()
    {
        await using var api = Api();
        await ActivateCardiologyAsync(1);
        var early = new PatientClient(api.CreateClient());
        await early.StartAsync(Cardiology);
        await ActivateCardiologyAsync(2);
        var late = new PatientClient(api.CreateClient());
        await late.StartAsync(Cardiology);

        Assert.Equal("1", await VersionAsync(early));
        Assert.Equal("2", await VersionAsync(late));

        // "None" exists only in version 1, and "any-symptoms" only in version 2.
        var save = await early.SaveAsync("""
            [
              {"linkId":"about-you","item":[{"linkId":"birth-date","answer":[{"valueDate":"1970-01-01"}]}]},
              {"linkId":"symptoms","item":[
                {"linkId":"visit-reason","answer":[{"valueString":"Check"}]},
                {"linkId":"symptom-list","answer":[{"valueCoding":{"code":"none"}}]}]},
              {"linkId":"lifestyle","item":[{"linkId":"smokes","answer":[{"valueBoolean":false}]}]},
              {"linkId":"medications","item":[
                {"linkId":"takes-medication","answer":[{"valueBoolean":false}]},
                {"linkId":"has-allergy","answer":[{"valueBoolean":false}]}]}
            ]
            """);
        Assert.Equal(HttpStatusCode.NoContent, save.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await early.SubmitAsync()).StatusCode);
    }

    [Fact]
    public async Task A_definition_can_be_cached_and_does_not_show_flag_rules()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);
        var id = (string?)(await JsonAsync(await patient.GetAsync()))["formVersionId"];

        var response = await patient.Http.GetAsync($"/api/form-versions/{id}", TestContext.Current.CancellationToken);

        Assert.Equal("max-age=31536000, private, immutable", response.Headers.CacheControl!.ToString());
        var text = (await JsonAsync(response)).ToJsonString();
        Assert.Contains("mole-changed", text);
        Assert.DoesNotContain("flag-rule", text);
        Assert.DoesNotContain("Patient reports", text);
    }

    [Fact]
    public async Task Another_workspace_sees_nothing()
    {
        await using var api = Api();
        await using var other = new ApiFactory(database.AppConnectionString, workspaceId: Guid.NewGuid());
        var patient = new PatientClient(api.CreateClient());
        var started = await patient.StartAsync(Dermatology);
        var form = await patient.FindFormAsync(Dermatology);
        var version = (string?)(await JsonAsync(started))["formVersionId"];
        var intruder = new PatientClient(other.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false }))
        {
            Revision = patient.Revision,
        };
        intruder.Http.DefaultRequestHeaders.Add("Cookie", started.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal("[]", await intruder.Http.GetStringAsync("/api/forms", cancel));
        Assert.Equal(HttpStatusCode.NoContent, (await intruder.Http.GetAsync("/api/workspace", cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.Http.GetAsync($"/api/form-versions/{version}", cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await intruder.GetAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await intruder.SaveAsync("[]")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await intruder.SubmitAsync()).StatusCode);
        using var start = new StringContent($$"""{"formId":"{{form}}"}""", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.Http.PostAsync("/api/responses", start, cancel)).StatusCode);
    }

    [Fact]
    public async Task A_session_ends_after_24_hours_and_when_another_form_starts()
    {
        var time = new ManualTime();
        await using var api = new ApiFactory(database.AppConnectionString, time: time);
        var client = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var patient = new PatientClient(client);
        var cookie = (await patient.StartAsync(Dermatology)).Headers.GetValues("Set-Cookie").Single();
        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);

        time.Now += TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.OK, (await patient.GetAsync()).StatusCode);
        time.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.NoContent, (await patient.GetAsync()).StatusCode);

        time.Now -= TimeSpan.FromHours(1);
        Assert.Equal(HttpStatusCode.OK, (await patient.GetAsync()).StatusCode);
        await patient.StartAsync(Dermatology);
        Assert.Equal(HttpStatusCode.NoContent, (await patient.GetAsync()).StatusCode);
    }

    [Fact]
    public async Task Two_tabs_can_start_a_form_at_the_same_time()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => patient.StartAsync(Dermatology)));

        Assert.All(results, result => Assert.Equal(HttpStatusCode.Created, result.StatusCode));
    }

    [Theory]
    [InlineData("%%%")]
    [InlineData("AAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task A_damaged_cookie_is_no_session(string value)
    {
        await using var api = Api();
        var client = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"clinic-intake-session={value}");

        Assert.Equal(HttpStatusCode.NoContent, (await new PatientClient(client).GetAsync()).StatusCode);
    }

    [Fact]
    public async Task The_cookie_is_protected_and_the_database_has_only_its_hash()
    {
        await using var api = Api();
        await using var secure = api.WithWebHostBuilder(builder => builder.UseSetting("SecureCookies", "true"));

        var cookie = (await new PatientClient(secure.CreateClient()).StartAsync(Dermatology))
            .Headers.GetValues("Set-Cookie").Single();

        Assert.Contains("; secure; samesite=lax; httponly", cookie, StringComparison.OrdinalIgnoreCase);
        var token = cookie.Split('=', ';')[1];
        Assert.Equal(0L, await database.SqlAsync(
            $"SELECT count(*) FROM intake.patient_session WHERE encode(token_hash, 'escape') LIKE '%{token}%'"));
    }

    [Fact]
    public async Task Answers_and_tokens_do_not_reach_logs_traces_or_metrics()
    {
        await using var api = Api();
        var patient = new PatientClient(api.CreateClient());
        var token = (await patient.StartAsync(Dermatology)).Headers.GetValues("Set-Cookie").Single().Split('=', ';')[1];
        await patient.SaveAsync(Complete);
        await patient.SaveAsync($$"""[{"linkId":"{{Marker}}"}]""");
        await patient.SaveAsync($$"""[{"linkId":"history","{{Marker}}":1}]""");
        await patient.SubmitAsync();
        await ApiTests.WaitUntilAsync(() => api.Spans.ToArray().Any(span => span.DisplayName.Contains("submit")));
        api.Services.GetRequiredService<MeterProvider>().ForceFlush();

        var telemetry = string.Join('\n', ApiTests.TelemetryText(api).Concat(api.Metrics.ToArray().SelectMany(MetricText)));

        Assert.Contains("response.submitted", telemetry);
        Assert.Contains("intake.responses.submitted form=dermatology", telemetry);
        Assert.Contains("intake.save.failures reason=answers_rejected", telemetry);
        Assert.Contains("intake.validation.failures rule=answer.unknown_item", telemetry);
        Assert.DoesNotContain(Marker, telemetry);
        Assert.DoesNotContain(token, telemetry);
    }

    [Fact]
    public async Task A_published_version_cannot_be_changed()
    {
        await using var source = Npgsql.NpgsqlDataSource.Create(database.AppConnectionString);
        await using var update = source.CreateCommand("UPDATE forms.form_version SET number = 9");
        await using var delete = source.CreateCommand("DELETE FROM forms.form_version");

        var cancel = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => update.ExecuteNonQueryAsync(cancel));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => delete.ExecuteNonQueryAsync(cancel));
    }

    [Fact]
    public async Task A_second_migration_changes_nothing()
    {
        const string versions = "SELECT string_agg(id::text, ',' ORDER BY id) FROM forms.form_version";
        var before = await database.SqlAsync(versions);

        await database.MigrateAsync();

        Assert.Equal(before, await database.SqlAsync(versions));
    }

    [Fact]
    public async Task Instances_can_migrate_at_the_same_time()
    {
        await database.SqlAsync("DROP SCHEMA IF EXISTS intake CASCADE; DROP SCHEMA forms CASCADE");

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => database.MigrateAsync()));

        Assert.Equal((long)(SeededForms.Cardiology + SeededForms.Dermatology), await database.SqlAsync("SELECT count(*) FROM forms.form_version"));
        Assert.Equal(2L, await database.SqlAsync("SELECT count(*) FROM forms.section_version"));
    }

    [Fact]
    public async Task Durations_are_measured_in_buckets_that_tell_fast_from_slow()
    {
        await using var api = Api();
        await (await StartedAsync(api)).SaveAsync("[]");
        api.Services.GetRequiredService<MeterProvider>().ForceFlush();

        foreach (var name in new[] { "intake.save.duration", "rules.evaluation.duration" })
        {
            var bounds = new List<double>();
            foreach (ref readonly var point in api.Metrics.ToArray().Last(metric => metric.Name == name).GetMetricPoints())
            {
                foreach (var bucket in point.GetHistogramBuckets())
                {
                    bounds.Add(bucket.ExplicitBound);
                }
            }
            Assert.InRange(bounds.Count(bound => bound is > 0 and < 1), 5, 20);
        }
    }

    /// <summary>It is already tomorrow for some patients, so the server accepts any date that has started somewhere.</summary>
    [Theory]
    [InlineData("2027-03-01T09:59:59Z", "2027-03-01", false)]
    [InlineData("2027-03-01T09:59:59Z", "2027-03-02", true)]
    [InlineData("2027-03-01T10:00:00Z", "2027-03-02", false)]
    [InlineData("2027-03-01T10:00:00Z", "2027-03-03", true)]
    public async Task A_birth_date_cannot_be_in_the_future(string now, string date, bool isRefused)
    {
        var time = new ManualTime { Now = DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture) };
        await using var api = new ApiFactory(database.AppConnectionString, time: time);
        var patient = await StartedAsync(api);

        var save = await patient.SaveAsync(
            $$"""[{"linkId":"about-you","item":[{"linkId":"birth-date","answer":[{"valueDate":"{{date}}"}]}]}]""");
        var submit = await patient.SubmitAsync();

        Assert.Equal(HttpStatusCode.NoContent, save.StatusCode);
        var rules = (await JsonAsync(submit))["errors"]!.AsArray().Select(error => (string?)error!["code"]);
        Assert.Equal(isRefused, rules.Contains("answer.in_future"));
    }

    [Fact]
    public async Task A_draft_can_break_every_limit()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);

        var result = await patient.SaveAsync($$$"""
            [
              {"linkId":"about-you","item":[{"linkId":"birth-date","answer":[{"valueDate":"1800-01-01"}]}]},
              {"linkId":"skin-problem","item":[
                {"linkId":"problem-type","answer":[{"valueCoding":{"code":"mole"}}]},
                {"linkId":"mole-details","item":[{"linkId":"mole-size","answer":[{"valueDecimal":0.12345678901}]}]},
                {"linkId":"itch-level","answer":[{"valueInteger":11}]}]},
              {"linkId":"history","item":[
                {"linkId":"history-notes","answer":[{"valueString":"{{{new string('x', 2001)}}}"}]}]}
            ]
            """);

        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
    }

    [Fact]
    public async Task A_problem_lists_at_most_100_errors()
    {
        await using var api = Api();
        var patient = await StartedAsync(api);

        var result = await patient.SaveAsync($"[{string.Join(',', Enumerable.Repeat("""{"linkId":"x"}""", 150))}]");

        Assert.Equal(100, (await JsonAsync(result))["errors"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_changed_seed_is_refused()
    {
        const string flip = "UPDATE forms.form_version SET content_hash = set_byte(content_hash, 0, 255 - get_byte(content_hash, 0)) WHERE number = 1";
        await database.SqlAsync(flip);

        await Assert.ThrowsAsync<InvalidOperationException>(database.MigrateAsync);

        await database.SqlAsync(flip);
        await database.MigrateAsync();
    }

    private ApiFactory Api() => new(database.AppConnectionString);

    private static async Task<PatientClient> StartedAsync(ApiFactory api)
    {
        var patient = new PatientClient(api.CreateClient());
        await patient.StartAsync(Dermatology);
        return patient;
    }

    /// <summary>The log has the ID of the response.</summary>
    private async Task<object?> FlagsAsync(ApiFactory api)
    {
        var entry = api.Logs.ToArray().Single(entry => entry.EventId.Name == "response.submitted");
        var id = entry.Attributes!.Single(field => field.Key == "ResponseId").Value;
        return await database.SqlAsync($"SELECT count(*) FROM intake.flag WHERE response_id = '{id}'");
    }

    private Task<object?> ActivateCardiologyAsync(int number) => database.SqlAsync($"""
        UPDATE forms.form SET active_version_id =
          (SELECT id FROM forms.form_version WHERE form_id = form.id AND number = {number})
        WHERE slug = 'cardiology'
        """);

    private static async Task<string?> VersionAsync(PatientClient patient)
    {
        var id = (string?)(await JsonAsync(await patient.GetAsync()))["formVersionId"];
        var response = await patient.Http.GetAsync($"/api/form-versions/{id}", TestContext.Current.CancellationToken);
        return (string?)(await JsonAsync(response))["version"];
    }

    internal static IEnumerable<string> MetricText(Metric metric)
    {
        foreach (ref readonly var point in metric.GetMetricPoints())
        {
            var text = metric.Name;
            foreach (var tag in point.Tags)
            {
                text += $" {tag.Key}={tag.Value}";
            }
            yield return text;
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
