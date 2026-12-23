using System.Net;
using System.Text.Json.Nodes;
using static ClinicIntake.Host.Tests.PatientClient;

namespace ClinicIntake.Host.Tests;

[Collection("forms")]
public sealed class PublishingTests(DatabaseFixture database)
{
    private const string Cardiology = "Cardiology intake";
    private const string Dermatology = "Dermatology intake";

    /// <summary>Steps 3, 4, and 6 of the demo story.</summary>
    [Fact]
    public async Task A_new_question_reaches_new_patients_and_a_rollback_takes_it_back()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "cardiology");
        var early = await StartedAsync(api, Cardiology);

        var published = await admin.ChangeAndPublishAsync(path, AddQuestion("latex-allergy"));
        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        Assert.Equal(SeededForms.Cardiology + 1, (int)(await JsonAsync(published))["number"]!);

        var late = await StartedAsync(api, Cardiology);
        Assert.DoesNotContain("latex-allergy", await DefinitionAsync(early), StringComparison.Ordinal);
        Assert.Contains("latex-allergy", await DefinitionAsync(late), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await early.SaveAsync("[]")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.ActivateAsync(path, SeededForms.Cardiology)).StatusCode);

        Assert.DoesNotContain(
            "latex-allergy", await DefinitionAsync(await StartedAsync(api, Cardiology)), StringComparison.Ordinal);
        Assert.Contains("latex-allergy", await DefinitionAsync(late), StringComparison.Ordinal);
        Assert.Equal(["form.published", "form.rolled_back"], EventsOf(api, "form."));
    }

    [Fact]
    public async Task A_published_form_is_complete_and_its_history_says_who_published_it()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "cardiology");

        await admin.ChangeAndPublishAsync(path, AddQuestion("extra"));

        var definition = JsonNode.Parse(await DefinitionAsync(await StartedAsync(api, Cardiology)))!;
        var medications = definition["item"]!.AsArray().Single(item => (string?)item!["linkId"] == "medications")!;
        Assert.Equal("Medications", (string?)medications["text"]);
        Assert.Equal(5, medications["item"]!.AsArray().Count);
        Assert.Null(medications["extension"]);
        Assert.Equal($"{SeededForms.Cardiology + 1}", (string?)definition["version"]);

        var history = (await admin.ReadAsync($"{path}/versions")).AsArray();
        Assert.Equal(Enumerable.Range(1, SeededForms.Cardiology + 1).Reverse(), history.Select(version => (int)version!["number"]!));
        Assert.Equal(Enumerable.Range(0, SeededForms.Cardiology + 1).Select(index => index == 0), history.Select(version => (bool)version!["active"]!));
        Assert.Equal("Demo admin", (string?)history[0]!["publishedBy"]);
        Assert.Null(history[1]!["publishedBy"]);
    }

    [Fact]
    public async Task An_admin_creates_a_form_that_patients_see_after_its_publication()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var created = await CreateAsync(admin, "forms", "eye-test", "Eye test");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = await admin.FindAsync("forms", "eye-test");

        var (_, revision) = await admin.DraftAsync(path);
        var empty = await admin.PublishAsync(path, revision);
        Assert.Equal("definition.no_questions", (string?)(await JsonAsync(empty))["errors"]![0]!["code"]);
        Assert.DoesNotContain("Eye test", await FormsAsync(api), StringComparison.Ordinal);

        await admin.ChangeAndPublishAsync(path, draft => draft["item"] = Section("eyes", Question("glasses")));
        Assert.Contains("Eye test", await FormsAsync(api), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cardiology", "Heart", HttpStatusCode.Conflict, "slug_taken")]
    [InlineData("Not a slug", "Heart", HttpStatusCode.UnprocessableEntity, "slug_rejected")]
    [InlineData("heart", " ", HttpStatusCode.UnprocessableEntity, "title_rejected")]
    public async Task A_new_form_needs_a_free_name_and_a_title(string slug, string title, HttpStatusCode status, string code)
    {
        await using var api = await ApiAsync();

        var response = await CreateAsync(await StaffClient.SignedInAsync(api), "forms", slug, title);

        Assert.Equal((status, code), (response.StatusCode, await CodeAsync(response)));
    }

    [Fact]
    public async Task A_broken_draft_can_be_saved_but_not_published()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "dermatology");
        var (draft, revision) = await admin.DraftAsync(path);
        draft["item"]!.AsArray().Add(new JsonObject { ["linkId"] = "empty", ["type"] = "group", ["text"] = "Empty" });

        var saved = await admin.SaveDraftAsync(path, draft, revision);
        var check = await admin.SendAsync(HttpMethod.Post, $"{path}/draft/validate", null);
        var publish = await admin.PublishAsync(path, saved.Headers.ETag!.ToString());

        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        Assert.Equal("""{"errors":[{"code":"item.empty_section","linkId":"empty"}]}""", (await JsonAsync(check)).ToJsonString());
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "definition_rejected"), (publish.StatusCode, await CodeAsync(publish)));
        Assert.Equal(SeededForms.Dermatology, (await admin.ReadAsync($"{path}/versions")).AsArray().Count);
    }

    [Theory]
    [InlineData("forms", "cardiology", "Cardiology intake")]
    [InlineData("sections", "medications", "Medications")]
    public async Task A_version_shows_the_content_that_the_admin_published(string kind, string slug, string title)
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync(kind, slug);
        var number = (int)(await admin.ReadAsync($"{path}/versions"))[0]!["number"]!;
        var (before, _) = await admin.DraftAsync(path);

        await admin.ChangeAndPublishAsync(path, content => content["title"] = "New title");

        var old = await admin.ReadAsync($"{path}/versions/{number}");
        Assert.Equal(title, (string?)old["title"]);
        Assert.True(JsonNode.DeepEquals(before, old), old.ToJsonString());
        Assert.Equal("New title", (string?)(await admin.ReadAsync($"{path}/versions/{number + 1}"))["title"]);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{path}/versions/{number + 2}")).StatusCode);
    }

    /// <summary>PostgreSQL refuses these. Without a check, the answer is an unexpected error.</summary>
    [Theory]
    [InlineData("""{"text":"a\u0000b"}""")]
    [InlineData("""{"a\u0000b":1}""")]
    [InlineData("""{"number":1e999999}""")]
    [InlineData("""{"number":1e-999999}""")]
    public async Task A_draft_with_a_value_that_no_database_stores_is_refused(string item)
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "dermatology");
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{path}/draft")
        {
            Content = new StringContent(
                $$"""{"title":"T","item":[{{item}}]}""", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("If-Match", (await admin.DraftAsync(path)).Revision);

        var response = await admin.Http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "draft_rejected"), (response.StatusCode, await CodeAsync(response)));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"title":"T"}""")]
    [InlineData("""{"title":null,"item":[]}""")]
    [InlineData("""{"title":"T","item":{}}""")]
    [InlineData("""{"title":"T","item":[],"version":"1"}""")]
    [InlineData("""{"title":"T","item":[{"text":"\ud800"}]}""")]
    [InlineData("""{"title":"T","item":[{"\ud800":1}]}""")]
    [InlineData("""{"title":"T","item":[{"a":1,"a":2}]}""")]
    [InlineData("""{"title":"T","item":[{"item":[{"a":1,"a":2}]}]}""")]
    public async Task A_draft_that_is_not_a_title_with_items_is_malformed(string json)
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "dermatology");
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        var response = await admin.Http.PutAsync($"{path}/draft", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Of_two_admins_who_edit_one_draft_only_the_first_can_save_and_publish()
    {
        await using var api = await ApiAsync();
        var first = await StaffClient.SignedInAsync(api);
        var second = await StaffClient.SignedInAsync(api);
        var path = await first.FindAsync("forms", "cardiology");
        var (draft, revision) = await first.DraftAsync(path);
        draft["title"] = "Changed";

        var saves = await Task.WhenAll(first.SaveDraftAsync(path, draft, revision), second.SaveDraftAsync(path, draft, revision));
        var publish = await second.PublishAsync(path, revision);
        var without = await second.SendAsync(HttpMethod.Post, $"{path}/versions", null);

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.PreconditionFailed], saves.Select(save => save.StatusCode).Order());
        Assert.Equal(HttpStatusCode.PreconditionFailed, publish.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, without.StatusCode);
    }

    [Fact]
    public async Task Concurrent_publications_of_one_draft_create_one_version()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "cardiology");
        var (draft, revision) = await admin.DraftAsync(path);
        AddQuestion("extra")(draft);
        revision = (await admin.SaveDraftAsync(path, draft, revision)).Headers.ETag!.ToString();

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => admin.PublishAsync(path, revision)));

        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, results.Count(result => result.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal("no_changes", await CodeAsync(results.First(result => result.StatusCode == HttpStatusCode.Conflict)));
        Assert.Equal(SeededForms.Cardiology + 1, (await admin.ReadAsync($"{path}/versions")).AsArray().Count);
    }

    [Fact]
    public async Task A_new_section_version_changes_no_form_until_all_are_published_in_one_action()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var section = await admin.FindAsync("sections", "medications");
        var form = await admin.FindAsync("forms", "cardiology");
        // Unfinished work in a draft must not reach patients with the new section.
        var (draft, revision) = await admin.DraftAsync(form);
        AddQuestion("unfinished")(draft);
        await admin.SaveDraftAsync(form, draft, revision);
        var openEditor = (await admin.DraftAsync(form)).Revision;

        var published = await admin.ChangeAndPublishAsync(section, content => content["item"]!.AsArray().Add(Question("herbal")));

        Assert.Equal(3, (int)(await JsonAsync(published))["number"]!);
        Assert.DoesNotContain("herbal", await DefinitionAsync(await StartedAsync(api, Cardiology)), StringComparison.Ordinal);
        var affected = (await admin.ReadAsync($"{section}/dependents")).AsArray();
        Assert.Equal(["cardiology", "dermatology"], affected.Select(row => (string?)row!["slug"]));
        Assert.All(affected, row => Assert.Equal(2, (int)row!["sectionVersion"]!));

        var updated = await PublishDependentsAsync(admin, section, 3);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal([SeededForms.Cardiology + 1, SeededForms.Dermatology + 1], (await JsonAsync(updated)).AsArray().Select(row => (int)row!["activeVersion"]!).OrderDescending());
        foreach (var title in new[] { Cardiology, Dermatology })
        {
            var definition = await DefinitionAsync(await StartedAsync(api, title));
            Assert.Contains("herbal", definition, StringComparison.Ordinal);
            Assert.DoesNotContain("unfinished", definition, StringComparison.Ordinal);
        }
        Assert.Empty((await admin.ReadAsync($"{section}/dependents")).AsArray());

        // The draft keeps its work and uses the new section. An editor that was open has to load it again.
        var after = await admin.DraftAsync(form);
        Assert.Contains("unfinished", after.Content.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("medications|3", after.Content.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await admin.SaveDraftAsync(form, draft, openEditor)).StatusCode);
    }

    [Fact]
    public async Task If_one_affected_form_is_invalid_no_form_is_published()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var section = await admin.FindAsync("sections", "medications");
        // Cardiology already has a question with this ID.
        await admin.ChangeAndPublishAsync(section, content => content["item"]!.AsArray().Add(Question("height")));

        var response = await PublishDependentsAsync(admin, section, 3);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var error = Assert.Single((await JsonAsync(response))["errors"]!.AsArray())!;
        Assert.Equal(("item.duplicate_link_id", "height"), ((string?)error["code"], (string?)error["linkId"]));
        Assert.EndsWith((string)error["formId"]!, await admin.FindAsync("forms", "cardiology"), StringComparison.Ordinal);
        foreach (var slug in new[] { "cardiology", "dermatology" })
        {
            var path = await admin.FindAsync("forms", slug);
            Assert.DoesNotContain((await admin.ReadAsync($"{path}/versions")).AsArray(), row => row!["publishedBy"] is not null);
            Assert.Contains("medications|2", (await admin.DraftAsync(path)).Content.ToJsonString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_bulk_publication_needs_the_latest_section_version_and_runs_once()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var section = await admin.FindAsync("sections", "medications");
        await admin.ChangeAndPublishAsync(section, content => content["item"]!.AsArray().Add(Question("herbal")));

        var old = await PublishDependentsAsync(admin, section, 2);
        Assert.Equal((HttpStatusCode.Conflict, "not_latest_version"), (old.StatusCode, await CodeAsync(old)));

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PublishDependentsAsync(admin, section, 3)));

        Assert.All(results, result => Assert.Equal(HttpStatusCode.OK, result.StatusCode));
        var path = await admin.FindAsync("forms", "cardiology");
        Assert.Equal(SeededForms.Cardiology + 1, (await admin.ReadAsync($"{path}/versions")).AsArray().Count);
    }

    [Theory]
    [InlineData("""{"linkId":"m","type":"group","extension":[{"url":"U","valueCanonical":"S/medications|9"}]}""", "section.unknown_version")]
    [InlineData("""{"linkId":"m","type":"group","extension":[{"url":"U","valueCanonical":"S/unknown|1"}]}""", "section.unknown_version")]
    [InlineData("""{"linkId":"m","type":"group","extension":[{"url":"U","valueCanonical":"S/medications"}]}""", "section.reference_invalid")]
    [InlineData("""{"linkId":"m","type":"group","text":"Mine","extension":[{"url":"U","valueCanonical":"S/medications|1"}]}""", "section.reference_invalid")]
    [InlineData("""{"linkId":"m","type":"string","extension":[{"url":"U","valueCanonical":"S/medications|1"}]}""", "section.reference_invalid")]
    [InlineData("""{"linkId":"m","type":"group","extension":[{"url":"U"},{"url":"U"}]}""", "section.reference_invalid")]
    public async Task A_wrong_reference_is_a_problem_at_its_item(string reference, string code)
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "cardiology");
        reference = reference
            .Replace("\"U\"", "\"https://example.org/clinic-intake/fhir/shared-section\"", StringComparison.Ordinal)
            .Replace("S/", "https://example.org/clinic-intake/sections/", StringComparison.Ordinal);

        var response = await admin.ChangeAndPublishAsync(path, draft => draft["item"] = new JsonArray(JsonNode.Parse(reference)));

        var error = Assert.Single((await JsonAsync(response))["errors"]!.AsArray())!;
        Assert.Equal((code, "m"), ((string?)error["code"], (string?)error["linkId"]));
    }

    /// <summary>The JSON has the escaped character, as a paste from a word processor can bring it.</summary>
    [Theory]
    [InlineData("title", null)]
    [InlineData("text", "about-you")]
    [InlineData("display", "problem-type")]
    public async Task A_text_with_a_hidden_character_is_not_published(string place, string? linkId)
    {
        await using var api = new ApiFactory(
            database.AppConnectionString, workspaceId: await database.CreateWorkspaceAsync());
        var admin = await StaffClient.SignedInAsync(api);
        var form = await admin.FindAsync("forms", "dermatology");

        var response = await admin.ChangeAndPublishAsync(form, draft =>
        {
            var type = draft["item"]!.AsArray().SelectMany(section => section!["item"]?.AsArray() ?? [])
                .First(item => (string?)item!["linkId"] == "problem-type")!;
            var (target, name) = place switch
            {
                "title" => (draft, "title"),
                "text" => (draft["item"]![0]!, "text"),
                _ => (type["answerOption"]![0]!["valueCoding"]!, "display"),
            };
            target[name] = "Two\u000blines";
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var error = Assert.Single((await PatientClient.JsonAsync(response))["errors"]!.AsArray())!;
        Assert.Equal(("text.hidden_character", linkId), ((string?)error["code"], (string?)error["linkId"]));
    }

    [Fact]
    public async Task A_section_stands_alone()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        await CreateAsync(admin, "sections", "family", "Family");
        var path = await admin.FindAsync("sections", "family");
        var reference = (await admin.DraftAsync(await admin.FindAsync("forms", "cardiology"))).Content["item"]!.AsArray()
            .Single(item => (string?)item!["linkId"] == "medications")!;
        var outside = Question("q");
        outside["enableWhen"] = JsonNode.Parse("""[{"question":"smokes","operator":"=","answerBoolean":true}]""");

        Assert.Equal(["definition.no_questions"], await ErrorsAsync(new JsonArray()));
        Assert.Equal(["section.not_allowed_here"], await ErrorsAsync(new JsonArray(reference.DeepClone())));
        Assert.Equal(["condition.unknown_question"], await ErrorsAsync(new JsonArray(outside)));

        async Task<IEnumerable<string?>> ErrorsAsync(JsonArray items)
        {
            var response = await admin.ChangeAndPublishAsync(path, content => content["item"] = items);
            return (await JsonAsync(response))["errors"]!.AsArray().Select(error => (string?)error!["code"]);
        }
    }

    [Fact]
    public async Task An_admin_reaches_nothing_of_another_workspace()
    {
        await using var api = await ApiAsync();
        await using var other = await ApiAsync();
        var owner = await StaffClient.SignedInAsync(api);
        var stranger = await StaffClient.SignedInAsync(other);
        var version = (string?)(await owner.ReadAsync($"{await owner.FindAsync("forms", "cardiology")}/versions"))[0]!["id"];

        foreach (var (kind, slug) in new[] { ("forms", "cardiology"), ("sections", "medications") })
        {
            var path = await owner.FindAsync(kind, slug);
            var (draft, revision) = await owner.DraftAsync(path);
            var replies = new List<HttpResponseMessage>
            {
                await stranger.GetAsync($"{path}/draft"),
                await stranger.GetAsync($"{path}/versions"),
                await stranger.GetAsync($"{path}/versions/1"),
                await stranger.SaveDraftAsync(path, draft, revision),
                await stranger.PublishAsync(path, revision),
                await stranger.SendAsync(HttpMethod.Post, $"{path}/draft/validate", null),
            };
            replies.AddRange(kind == "forms"
                ? [await stranger.SendAsync(HttpMethod.Put, $"{path}/active-version", new JsonObject { ["versionId"] = version })]
                : [await stranger.GetAsync($"{path}/dependents"), await PublishDependentsAsync(stranger, path, 1)]);
            Assert.All(replies, reply => Assert.Equal(HttpStatusCode.NotFound, reply.StatusCode));
        }

        // A version of another workspace cannot become active in this one either.
        var mine = await stranger.FindAsync("forms", "cardiology");
        var steal = await stranger.SendAsync(HttpMethod.Put, $"{mine}/active-version", new JsonObject { ["versionId"] = version });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "unknown_version"), (steal.StatusCode, await CodeAsync(steal)));
    }

    /// <summary>A release can contain a new seeded version. It must not replace the work of the clinic.</summary>
    [Fact]
    public async Task A_release_changes_no_form_that_an_admin_has_published()
    {
        var workspace = await database.CreateWorkspaceAsync();
        await using var api = new ApiFactory(database.AppConnectionString, workspaceId: workspace);
        var admin = await StaffClient.SignedInAsync(api);
        var form = await admin.FindAsync("forms", "cardiology");
        var section = await admin.FindAsync("sections", "medications");
        await admin.ChangeAndPublishAsync(form, AddQuestion("extra"));
        await admin.ActivateAsync(form, 1);
        await admin.ChangeAndPublishAsync(section, content => content["title"] = "Medicine");

        await database.SeedFormsAsync(workspace);

        var versions = (await admin.ReadAsync($"{form}/versions")).AsArray();
        Assert.Equal(Enumerable.Range(0, SeededForms.Cardiology + 1).Select(index => index == SeededForms.Cardiology), versions.Select(version => (bool)version!["active"]!));
        Assert.Contains("extra", (await admin.DraftAsync(form)).Content.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("Medicine", (string?)(await admin.DraftAsync(section)).Content["title"]);
    }

    [Fact]
    public async Task A_shared_section_can_replace_equal_questions_and_the_form_then_follows_it()
    {
        await using var api = await ApiAsync();
        var admin = await StaffClient.SignedInAsync(api);
        await CreateAsync(admin, "sections", "eyes", "Eyes");
        var section = await admin.FindAsync("sections", "eyes");
        await admin.ChangeAndPublishAsync(section, draft => draft["item"] = new JsonArray(Question("glasses")));
        await CreateAsync(admin, "forms", "eye-test", "Eye test");
        var form = await admin.FindAsync("forms", "eye-test");
        var typed = Section("eyes", Question("glasses"));
        typed[0]!["text"] = "Eyes";
        await admin.ChangeAndPublishAsync(form, draft => draft["item"] = typed);

        var linked = await admin.ChangeAndPublishAsync(form, draft => draft["item"] = JsonNode.Parse("""
            [{"linkId":"eyes","type":"group","extension":[{
              "url":"https://example.org/clinic-intake/fhir/shared-section",
              "valueCanonical":"https://example.org/clinic-intake/sections/eyes|1"}]}]
            """));
        await admin.ChangeAndPublishAsync(section, draft => draft["title"] = "Your eyes");

        Assert.Equal(HttpStatusCode.Created, linked.StatusCode);
        Assert.Single((await admin.ReadAsync($"{section}/dependents")).AsArray());
        var (_, revision) = await admin.DraftAsync(form);
        Assert.Equal("no_changes", await CodeAsync(await admin.PublishAsync(form, revision)));
    }

    /// <summary>An admin can take a version back because it has a problem. The next release must respect that.</summary>
    [Fact]
    public async Task A_release_does_not_replace_a_version_that_an_admin_made_active()
    {
        var workspace = await database.CreateWorkspaceAsync();
        await using var api = new ApiFactory(database.AppConnectionString, workspaceId: workspace);
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "cardiology");
        await admin.ActivateAsync(path, 1);
        await RemoveCardiologyAfterVersion2Async(workspace);

        await database.SeedFormsAsync(workspace);

        var versions = (await admin.ReadAsync($"{path}/versions")).AsArray();
        Assert.Equal(Enumerable.Range(1, SeededForms.Cardiology).Select(index => index == SeededForms.Cardiology), versions.Select(version => (bool)version!["active"]!));
    }

    /// <summary>A draft that nobody edited must not take the new rules of a release back at its next publication.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_release_updates_only_a_draft_that_nobody_edited(bool isEdited, bool hasNewRule)
    {
        var workspace = await database.CreateWorkspaceAsync();
        await using var api = new ApiFactory(database.AppConnectionString, workspaceId: workspace);
        var admin = await StaffClient.SignedInAsync(api);
        var path = await admin.FindAsync("forms", "cardiology");
        await database.SqlAsync($"""
            UPDATE forms.form f SET active_version_id = v.id FROM forms.form_version v
                WHERE f.workspace_id = '{workspace}' AND f.slug = 'cardiology' AND v.form_id = f.id AND v.number = 2;
            UPDATE forms.form_draft d SET item = v.source_item FROM forms.form f, forms.form_version v
                WHERE d.form_id = f.id AND f.active_version_id = v.id AND f.workspace_id = '{workspace}';
            """);
        await RemoveCardiologyAfterVersion2Async(workspace);
        var (draft, revision) = await admin.DraftAsync(path);
        Assert.DoesNotContain("not-in-future", draft.ToJsonString(), StringComparison.Ordinal);
        if (isEdited)
        {
            draft["title"] = "Edited";
            await admin.SaveDraftAsync(path, draft, revision);
        }

        await database.SeedFormsAsync(workspace);

        var after = (await admin.DraftAsync(path)).Content;
        Assert.Equal(hasNewRule, after.ToJsonString().Contains("not-in-future", StringComparison.Ordinal));
        Assert.Equal(isEdited ? "Edited" : "Cardiology intake", (string?)after["title"]);
    }

    [Fact]
    public async Task The_application_cannot_change_a_published_section()
    {
        await using var connection = new Npgsql.NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        foreach (var sql in new[]
        {
            "UPDATE forms.section_version SET title = 'x'",
            "DELETE FROM forms.section_version",
            "DELETE FROM forms.form_version_section",
        })
        {
            await using var command = new Npgsql.NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(
                () => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
            Assert.Equal(Npgsql.PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    /// <summary>Back to the release with version 2.</summary>
    private Task<object?> RemoveCardiologyAfterVersion2Async(Guid workspace) => database.SqlAsync($"""
            DELETE FROM forms.form_version_section l USING forms.form_version v, forms.form f
                WHERE l.form_version_id = v.id AND v.form_id = f.id AND v.number > 2 AND f.slug = 'cardiology'
                    AND f.workspace_id = '{workspace}';
            DELETE FROM forms.form_version v USING forms.form f
                WHERE v.form_id = f.id AND v.number > 2 AND f.slug = 'cardiology' AND f.workspace_id = '{workspace}';
            """);

    private async Task<ApiFactory> ApiAsync() =>
        new(database.AppConnectionString, workspaceId: await database.CreateWorkspaceAsync());

    private static JsonObject Question(string linkId) =>
        new() { ["linkId"] = linkId, ["type"] = "string", ["text"] = "Question" };

    private static JsonArray Section(string linkId, JsonObject question) =>
        [new JsonObject { ["linkId"] = linkId, ["type"] = "group", ["text"] = "Section", ["item"] = new JsonArray(question) }];

    private static Action<JsonNode> AddQuestion(string linkId) =>
        draft => draft["item"]![0]!["item"]!.AsArray().Add(Question(linkId));

    private static Task<HttpResponseMessage> CreateAsync(StaffClient admin, string kind, string slug, string title) =>
        admin.SendAsync(HttpMethod.Post, $"/api/admin/{kind}", new JsonObject { ["slug"] = slug, ["title"] = title });

    private static Task<HttpResponseMessage> PublishDependentsAsync(StaffClient admin, string section, int version) =>
        admin.SendAsync(HttpMethod.Post, $"{section}/publish-dependents", new JsonObject { ["sectionVersion"] = version });

    private static async Task<PatientClient> StartedAsync(ApiFactory api, string title)
    {
        var patient = new PatientClient(api.CreateClient());
        Assert.Equal(HttpStatusCode.Created, (await patient.StartAsync(title)).StatusCode);
        return patient;
    }

    private static async Task<string> DefinitionAsync(PatientClient patient)
    {
        var version = (string?)(await JsonAsync(await patient.GetAsync()))["formVersionId"];
        return await patient.Http.GetStringAsync($"/api/form-versions/{version}", TestContext.Current.CancellationToken);
    }

    private static Task<string> FormsAsync(ApiFactory api) =>
        api.CreateClient().GetStringAsync("/api/forms", TestContext.Current.CancellationToken);

    private static IEnumerable<string?> EventsOf(ApiFactory api, string prefix) => api.Logs.ToArray()
        .Select(entry => entry.EventId.Name)
        .Where(name => name?.StartsWith(prefix, StringComparison.Ordinal) == true);
}
