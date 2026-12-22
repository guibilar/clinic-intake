using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClinicIntake.Simulator;

/// <summary>
/// Plays the two external services for tests, the demo, and local work. The caller names the failure with a header, so
/// the simulator keeps no modes, and each workspace has its own records.
/// </summary>
public static class SimulatorApp
{
    private const int MaxRecords = 100_000;
    private const string FhirJson = "application/fhir+json";

    /// <summary>Longer than the medication search waits, and shorter than a delivery does.</summary>
    private static readonly TimeSpan SlowTime = TimeSpan.FromSeconds(3);

    public static async Task Main(string[] args) => await Create(args).RunAsync();

    public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        // Its default logs contain addresses, and an address contains the search text of a patient.
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        configure?.Invoke(builder);
        var app = builder.Build();
        app.Use(PlayFailureAsync);
        app.MapGet("/health/live", () => TypedResults.Ok());
        app.MapGet("/REST/approximateTerm.json", Search);
        MapHealthRecord(app);
        return app;
    }

    private static async Task PlayFailureAsync(HttpContext context, RequestDelegate next)
    {
        switch (context.Request.Headers["Simulator-Mode"].ToString())
        {
            case "slow":
                await Task.Delay(SlowTime, context.RequestAborted);
                break;
            case "failing":
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            case "rejecting":
                context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
                return;
        }
        await next(context);
    }

    /// <summary>Like RxNorm: it finds whole words only, a candidate can come twice, and not each one has a name.</summary>
    private static JsonObject Search(string term, int maxEntries = 20)
    {
        var words = term.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var candidates = Medications.All
            .Where(medication => words.All(word =>
                medication.Name.Split(' ').Any(part => part.Equals(word, StringComparison.OrdinalIgnoreCase))))
            .SelectMany((medication, index) => new[]
            {
                CandidateOf(medication.Code, medication.Name, index + 1, "RXNORM"),
                CandidateOf(medication.Code, null, index + 1, "GS"),
            })
            .Take(maxEntries);
        return new JsonObject
        {
            ["approximateGroup"] = new JsonObject { ["inputTerm"] = null, ["candidate"] = new JsonArray([.. candidates]) },
        };
    }

    private static JsonObject CandidateOf(int code, string? name, int rank, string source)
    {
        var candidate = new JsonObject
        {
            ["rxcui"] = code.ToString(CultureInfo.InvariantCulture),
            ["rxaui"] = (code + 1_000_000).ToString(CultureInfo.InvariantCulture),
            ["score"] = (12.5 / rank).ToString("F4", CultureInfo.InvariantCulture),
            ["rank"] = rank.ToString(CultureInfo.InvariantCulture),
            ["source"] = source,
        };
        if (name is not null)
        {
            candidate["name"] = name;
        }
        return candidate;
    }

    /// <summary>Keeps only identifiers. A simulator does not need the answers of a patient.</summary>
    private static void MapHealthRecord(WebApplication app)
    {
        var records = new ConcurrentDictionary<(string Workspace, string Identifier), string>();
        var requests = new ConcurrentDictionary<(string Workspace, string Identifier), int>();

        app.MapPost("/fhir/QuestionnaireResponse", async (HttpContext context) =>
        {
            JsonNode? resource;
            try
            {
                resource = await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            }
            catch (JsonException)
            {
                return Refuse("structure");
            }
            var identifier = $"{(string?)resource?["identifier"]?["system"]}|{(string?)resource?["identifier"]?["value"]}";
            if ((string?)resource?["resourceType"] != "QuestionnaireResponse"
                || !context.Request.HasJsonContentType()
                || context.Request.Headers["If-None-Exist"].ToString() != $"identifier={identifier}")
            {
                return Refuse("invalid");
            }
            if (records.Count >= MaxRecords)
            {
                records.Clear();
                requests.Clear();
            }
            var key = (WorkspaceOf(context), identifier);
            requests.AddOrUpdate(key, 1, (_, count) => count + 1);
            var id = Guid.NewGuid().ToString();
            var stored = records.GetOrAdd(key, id);
            context.Response.Headers.Location = $"QuestionnaireResponse/{stored}/_history/1";
            return Results.StatusCode(stored == id ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        });

        // Lets a test count the records and the requests for one response.
        app.MapGet("/fhir/QuestionnaireResponse", (string identifier, HttpContext context) =>
        {
            var key = (WorkspaceOf(context), identifier);
            context.Response.Headers["Simulator-Requests"] =
                requests.GetValueOrDefault(key).ToString(CultureInfo.InvariantCulture);
            return Results.Json(
                new { resourceType = "Bundle", type = "searchset", total = records.ContainsKey(key) ? 1 : 0 },
                contentType: FhirJson);
        });
    }

    private static string WorkspaceOf(HttpContext context) => context.Request.Headers["Simulator-Workspace"].ToString();

    private static IResult Refuse(string code) => Results.Json(
        new { resourceType = "OperationOutcome", issue = new[] { new { severity = "error", code } } },
        statusCode: StatusCodes.Status400BadRequest, contentType: FhirJson);
}
