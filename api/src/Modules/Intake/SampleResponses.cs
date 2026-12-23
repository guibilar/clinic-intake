using System.Reflection;
using System.Text.Json;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit;
using ClinicIntake.Modules.Forms;
using ClinicIntake.Modules.Intake.Persistence;
using ClinicIntake.Modules.Integrations;

namespace ClinicIntake.Modules.Intake;

/// <summary>
/// The responses of invented patients for the workspace of a visitor, so that the clinician has something to read. They
/// follow the same rules as a real submission, with its flags, audit entry, and delivery.
/// </summary>
internal sealed class SampleResponses(
    IntakeDbContext database, IFormCatalog catalog, IAuditLog audit, IDeliveryOutbox deliveries, TimeProvider time)
    : IWorkspaceSeed
{
    private static readonly IReadOnlyList<Sample> Samples = Read();

    public async Task SeedAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var forms = await catalog.ListActiveAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        foreach (var sample in Samples)
        {
            var form = forms.Single(form => form.Slug == sample.Form);
            var result = IntakeEndpoints.Evaluate(form, sample.Answers, EvaluationMode.Submit, time);
            if (result.Errors.Count > 0)
            {
                throw new InvalidOperationException($"A sample for {sample.Form} is not valid: {result.Errors[0]}");
            }
            var now = time.GetUtcNow();
            var response = new Response
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                FormVersionId = form.VersionId,
                Answers = JsonSerializer.Serialize(sample.Answers, FormJson.Options),
                Revision = 1,
                StartedAt = now,
            };
            response.Submit(result.Flags, now);
            database.Responses.Add(response);
            await database.SaveChangesAsync(cancellationToken);
            await IntakeEndpoints.RecordSubmissionAsync(database, audit, deliveries, response, form, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    /// <param name="Form">The slug of the form.</param>
    internal sealed record Sample(string Form, IReadOnlyList<ResponseItem> Answers);

    private static List<Sample> Read()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return [.. assembly.GetManifestResourceNames().Order(StringComparer.Ordinal).Select(name =>
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            return JsonSerializer.Deserialize<Sample>(stream, FormJson.Options)!;
        })];
    }
}
