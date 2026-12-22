using System.Text.Json.Nodes;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Forms;
using ClinicIntake.Modules.Intake.Persistence;
using ClinicIntake.Modules.Integrations;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Intake;

/// <summary>
/// The same resource that a clinician can export. The audit entry of the submission covers it, because each submitted
/// response goes to the health record.
/// </summary>
internal sealed class DeliveryContent(IntakeDbContext database, IFormCatalog catalog) : IDeliveryContent
{
    public async Task<JsonObject> ReadAsync(Guid workspaceId, Guid responseId, CancellationToken cancellationToken)
    {
        var response = await database.Responses.AsNoTracking().SingleAsync(
            candidate => candidate.Id == responseId && candidate.WorkspaceId == workspaceId
                && candidate.SubmittedAt != null,
            cancellationToken);
        var form = await catalog.FindVersionAsync(workspaceId, response.FormVersionId, cancellationToken)
            ?? throw new InvalidOperationException("The form version of a response is missing.");
        return FhirResponse.Write(
            form.Definition, response.Id, response.SubmittedAt!.Value, IntakeEndpoints.ReadAnswers(response));
    }
}
