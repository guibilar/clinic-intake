using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using static ClinicIntake.Host.Tests.PatientClient;

namespace ClinicIntake.Host.Tests;

/// <summary>One browser of a member of staff.</summary>
internal sealed class StaffClient(HttpClient http)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public HttpClient Http => http;

    public static async Task<StaffClient> SignedInAsync(ApiFactory api, string role = "admin")
    {
        var staff = new StaffClient(api.CreateClient());
        Assert.Equal(HttpStatusCode.OK, (await staff.SignInAsync($"{role}@example.org")).StatusCode);
        return staff;
    }

    public Task<HttpResponseMessage> SignInAsync(string email, string password = DatabaseFixture.StaffPassword) =>
        http.PostAsJsonAsync("/api/staff/session", new { email, password }, Cancel);

    public Task<HttpResponseMessage> GetAsync(string path) => http.GetAsync(path, Cancel);

    public async Task<JsonNode> ReadAsync(string path) => await JsonAsync(await GetAsync(path));

    /// <summary>The path of a form or a section, such as <c>/api/admin/forms/id</c>.</summary>
    public async Task<string> FindAsync(string kind, string slug)
    {
        var all = (await ReadAsync($"/api/admin/{kind}")).AsArray();
        return $"/api/admin/{kind}/{all.Single(item => (string?)item!["slug"] == slug)!["id"]}";
    }

    public async Task<(JsonNode Content, string Revision)> DraftAsync(string path)
    {
        var response = await GetAsync($"{path}/draft");
        return (await JsonAsync(response), response.Headers.ETag!.ToString());
    }

    public Task<HttpResponseMessage> SaveDraftAsync(string path, JsonNode content, string revision) =>
        SendAsync(HttpMethod.Put, $"{path}/draft", content, revision);

    public Task<HttpResponseMessage> PublishAsync(string path, string revision) =>
        SendAsync(HttpMethod.Post, $"{path}/versions", body: null, revision);

    /// <summary>Changes the draft, saves it, and publishes it.</summary>
    public async Task<HttpResponseMessage> ChangeAndPublishAsync(string path, Action<JsonNode> change)
    {
        var (content, revision) = await DraftAsync(path);
        change(content);
        var saved = await SaveDraftAsync(path, content, revision);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        return await PublishAsync(path, saved.Headers.ETag!.ToString());
    }

    public async Task<HttpResponseMessage> ActivateAsync(string path, int number)
    {
        var versions = (await ReadAsync($"{path}/versions")).AsArray();
        var id = (string?)versions.Single(version => (int)version!["number"]! == number)!["id"];
        return await SendAsync(HttpMethod.Put, $"{path}/active-version", new JsonObject { ["versionId"] = id });
    }

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, JsonNode? body, string? revision = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        if (revision is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", revision);
        }
        return await http.SendAsync(request, Cancel);
    }
}
