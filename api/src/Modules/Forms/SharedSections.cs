using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClinicIntake.FormEngine;

namespace ClinicIntake.Modules.Forms;

internal static class SectionErrors
{
    /// <summary>The item is not a correct reference, or it has content of its own.</summary>
    public const string ReferenceInvalid = "section.reference_invalid";
    public const string UnknownVersion = "section.unknown_version";
    public const string NotAllowedHere = "section.not_allowed_here";
}

/// <summary>One exact version of a shared section.</summary>
internal readonly record struct SectionPin(string Slug, int Number);

/// <summary>
/// The references to shared sections in a draft. A reference is a group with a link ID, an extension that names the
/// section and its version, and optional conditions. Its text and its questions come from the section.
/// </summary>
internal static partial class SharedSections
{
    public const string ExtensionUrl = "https://example.org/clinic-intake/fhir/shared-section";
    public const string UrlPrefix = "https://example.org/clinic-intake/sections/";

    private static readonly string[] AllowedFields = ["linkId", "type", "enableWhen", "enableBehavior", "extension"];

    /// <summary>All items with the extension, at any depth, in document order.</summary>
    public static IEnumerable<JsonObject> FindReferences(JsonNode? items)
    {
        foreach (var item in (items as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Extensions(item).Any(extension => TextOf(extension["url"]) == ExtensionUrl))
            {
                yield return item;
            }
            else
            {
                foreach (var reference in FindReferences(item["item"]))
                {
                    yield return reference;
                }
            }
        }
    }

    /// <summary>Null when the reference is not correct.</summary>
    public static SectionPin? ReadPin(JsonObject reference) =>
        reference.All(field => AllowedFields.Contains(field.Key))
        && TextOf(reference["type"]) == "group"
        && reference["extension"] is JsonArray { Count: 1 }
        && Extensions(reference).Single() is { Count: 2 } extension
        && CanonicalPattern().Match(TextOf(extension["valueCanonical"]) ?? "") is { Success: true } match
            ? new SectionPin(match.Groups[1].Value, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture))
            : null;

    public static void SetPin(JsonObject reference, SectionPin pin) => reference["extension"] = Extension(pin);

    public static JsonObject CreateReference(string linkId, SectionPin pin) =>
        new() { ["linkId"] = linkId, ["type"] = "group", ["extension"] = Extension(pin) };

    /// <summary>Replaces the reference by the content of the section.</summary>
    public static void Insert(JsonObject reference, SectionVersion section)
    {
        reference.Remove("extension");
        reference["text"] = section.Title;
        reference["item"] = JsonNode.Parse(section.Item);
    }

    /// <summary>The text of a node, or null when it is something else.</summary>
    public static string? TextOf(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    public static DefinitionError ErrorAt(JsonObject item, string code) => new(code, TextOf(item["linkId"]));

    private static JsonArray Extension(SectionPin pin) => [new JsonObject
    {
        ["url"] = ExtensionUrl,
        ["valueCanonical"] = string.Create(CultureInfo.InvariantCulture, $"{UrlPrefix}{pin.Slug}|{pin.Number}"),
    }];

    private static IEnumerable<JsonObject> Extensions(JsonObject item) =>
        (item["extension"] as JsonArray ?? []).OfType<JsonObject>();

    [GeneratedRegex(@"^https://example\.org/clinic-intake/sections/([a-z0-9]+(?:-[a-z0-9]+)*)\|([1-9][0-9]{0,8})\z")]
    private static partial Regex CanonicalPattern();
}
