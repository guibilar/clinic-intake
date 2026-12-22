using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClinicIntake.Host.Tests;

/// <summary>One patient's browser: it keeps the session cookie and the last revision.</summary>
internal sealed class PatientClient(HttpClient http)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public HttpClient Http => http;
    public string? Revision { get; set; }

    public async Task<Guid> FindFormAsync(string title)
    {
        var forms = await http.GetFromJsonAsync<JsonElement[]>("/api/forms", Cancel);
        return forms!.Single(form => form.GetProperty("title").GetString() == title).GetProperty("id").GetGuid();
    }

    public async Task<HttpResponseMessage> StartAsync(string title) =>
        Remember(await http.PostAsJsonAsync("/api/responses", new { formId = await FindFormAsync(title) }, Cancel));

    public async Task<HttpResponseMessage> GetAsync() =>
        Remember(await http.GetAsync("/api/responses/current", Cancel));

    public async Task<HttpResponseMessage> SaveAsync(string answers) =>
        Remember(await SendAsync(HttpMethod.Put, "/api/responses/current/answers", $$"""{"answers":{{answers}}}"""));

    public async Task<HttpResponseMessage> SubmitAsync() =>
        Remember(await SendAsync(HttpMethod.Post, "/api/responses/current/submit", body: null));

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }
        if (Revision is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", Revision);
        }
        return await http.SendAsync(request, Cancel);
    }

    private HttpResponseMessage Remember(HttpResponseMessage response)
    {
        Revision = response.Headers.ETag?.ToString() ?? Revision;
        return response;
    }

    public static async Task<JsonNode> JsonAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancel))!;

    public static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (string?)(await JsonAsync(response))["code"];
}
