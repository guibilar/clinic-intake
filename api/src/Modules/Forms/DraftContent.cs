using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ClinicIntake.Modules.Forms;

/// <summary>The part of a form or a shared section that an admin edits.</summary>
/// <param name="Item">
/// Items of the form definition. An item can also be a reference to a shared section. A draft can be incomplete, so
/// only a publication checks the items.
/// </param>
public sealed record DraftContent(string Title, JsonArray Item)
{
    internal static DraftContent Of(Draft draft) => new(draft.Title, JsonNode.Parse(draft.Item)!.AsArray());
}

internal static partial class DraftJson
{
    /// <summary>
    /// False for text or a number that PostgreSQL cannot store as JSON. No correct definition contains one, so this
    /// limits no author.
    /// </summary>
    public static bool IsStorable(DraftContent content) =>
        content.Title.Length <= Draft.MaxTitleLength && IsStorable(JsonSerializer.SerializeToElement(content.Item));

    private static bool IsStorable(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => IsText(element.GetString()!),
        JsonValueKind.Number => NumberPattern().IsMatch(element.GetRawText()),
        JsonValueKind.Array => element.EnumerateArray().All(IsStorable),
        JsonValueKind.Object => element.EnumerateObject()
            .All(property => IsText(property.Name) && IsStorable(property.Value)),
        _ => true,
    };

    private static bool IsText(string text) => !text.Contains('\0', StringComparison.Ordinal);

    [GeneratedRegex(@"^-?[0-9]{1,30}(\.[0-9]{1,30})?([eE][+-]?[0-9]{1,2})?\z")]
    private static partial Regex NumberPattern();
}
