using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace ClinicIntake.Modules.Forms;

/// <summary>What admins do with forms and sections. IDs and numbers only, never a title or a question.</summary>
internal sealed partial class FormsEvents(ILogger<FormsEvents> logger)
{
    private static readonly Meter Meter = new("ClinicIntake.Forms");
    private static readonly Counter<long> Published = Meter.CreateCounter<long>("forms.published");
    private static readonly Counter<long> RolledBack = Meter.CreateCounter<long>("forms.rolled_back");

    public void FormPublished(Form form, int number, Guid staffId)
    {
        Published.Add(1);
        LogFormPublished(form.WorkspaceId, form.Id, number, staffId);
    }

    public void FormRolledBack(Form form, int number, Guid staffId)
    {
        RolledBack.Add(1);
        LogFormRolledBack(form.WorkspaceId, form.Id, number, staffId);
    }

    [LoggerMessage(EventName = "form.published", Level = LogLevel.Information,
        Message = "Staff {StaffId} published version {FormVersion} of form {FormId} in workspace {WorkspaceId}")]
    private partial void LogFormPublished(Guid workspaceId, Guid formId, int formVersion, Guid staffId);

    [LoggerMessage(EventName = "form.rolled_back", Level = LogLevel.Information,
        Message = "Staff {StaffId} rolled form {FormId} in workspace {WorkspaceId} back to version {FormVersion}")]
    private partial void LogFormRolledBack(Guid workspaceId, Guid formId, int formVersion, Guid staffId);

    [LoggerMessage(EventName = "form.activated", Level = LogLevel.Information,
        Message = "Staff {StaffId} activated version {FormVersion} of form {FormId} in workspace {WorkspaceId}")]
    public partial void FormActivated(Guid workspaceId, Guid formId, int formVersion, Guid staffId);

    [LoggerMessage(EventName = "section.published", Level = LogLevel.Information,
        Message = "Staff {StaffId} published version {SectionVersion} of section {SectionId} in workspace {WorkspaceId}")]
    public partial void SectionPublished(Guid workspaceId, Guid sectionId, int sectionVersion, Guid staffId);
}
