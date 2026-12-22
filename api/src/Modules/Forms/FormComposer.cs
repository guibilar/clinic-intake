using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Forms.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Forms;

/// <summary>A complete form, or the reasons why there is none.</summary>
internal sealed record ComposedForm(
    FormDefinition? Definition, IReadOnlyList<DefinitionError> Errors, IReadOnlyList<SectionVersion> Sections);

/// <summary>Makes a complete definition from the items of a draft and the shared sections in it.</summary>
internal static class FormComposer
{
    private const string FormUrlPrefix = "https://example.org/clinic-intake/forms/";

    /// <summary>The section that stands around the questions while they are checked. No author can type this ID.</summary>
    private const string TemporaryLinkId = "shared-section-check";

    private const string HiddenCharacter = "text.hidden_character";

    /// <summary>A new draft has no items yet. Without this, its only problem is "wrong shape".</summary>
    private static readonly DefinitionError NoQuestions = new(DefinitionErrors.NoQuestions, null);

    public static async Task<ComposedForm> ComposeAsync(
        FormsDbContext database, Form form, int number, string title, JsonArray source, CancellationToken cancellationToken)
    {
        if (source.Count == 0)
        {
            return new ComposedForm(null, [NoQuestions], []);
        }
        var items = source.DeepClone().AsArray();
        var references = SharedSections.FindReferences(items)
            .Select(item => (Item: item, Pin: SharedSections.ReadPin(item))).ToList();
        var slugs = references.Select(reference => reference.Pin?.Slug).OfType<string>().Distinct().ToList();
        var versions = await (
            from version in database.SectionVersions.AsNoTracking()
            join section in database.Sections on version.SectionId equals section.Id
            where section.WorkspaceId == form.WorkspaceId && slugs.Contains(section.Slug)
            select new { section.Slug, version }).ToListAsync(cancellationToken);
        var known = versions.ToDictionary(row => new SectionPin(row.Slug, row.version.Number), row => row.version);

        var errors = new List<DefinitionError>();
        var used = new List<SectionVersion>();
        foreach (var (item, pin) in references)
        {
            if (pin is not { } wanted)
            {
                errors.Add(SharedSections.ErrorAt(item, SectionErrors.ReferenceInvalid));
            }
            else if (!known.TryGetValue(wanted, out var section))
            {
                errors.Add(SharedSections.ErrorAt(item, SectionErrors.UnknownVersion));
            }
            else
            {
                SharedSections.Insert(item, section);
                used.Add(section);
            }
        }
        if (errors.Count > 0)
        {
            return new ComposedForm(null, errors, []);
        }
        var result = Read(form.Slug, number, title, items);
        return new ComposedForm(result.Definition, result.Errors, [.. used.DistinctBy(section => section.Id)]);
    }

    /// <summary>Checks the questions of a shared section alone. A condition in it can use only its own questions.</summary>
    public static FormDefinitionResult ComposeSection(string title, JsonArray source)
    {
        if (source.Count == 0)
        {
            return new FormDefinitionResult(null, [NoQuestions]);
        }
        var nested = SharedSections.FindReferences(source)
            .Select(item => SharedSections.ErrorAt(item, SectionErrors.NotAllowedHere)).ToList();
        if (nested.Count > 0)
        {
            return new FormDefinitionResult(null, nested);
        }
        var result = Read("section", 1, title, [new JsonObject
        {
            ["linkId"] = TemporaryLinkId,
            ["type"] = "group",
            ["text"] = title,
            ["item"] = source.DeepClone(),
        }]);
        return result with
        {
            Errors = [.. result.Errors.Select(error =>
                error.LinkId == TemporaryLinkId ? error with { LinkId = null } : error)],
        };
    }

    /// <summary>The questions of a section as JSON.</summary>
    public static string ItemsOf(FormItem section) => JsonSerializer.Serialize(section.Item, FormJson.Options);

    public static byte[] ToJson(FormDefinition definition) =>
        JsonSerializer.SerializeToUtf8Bytes(definition, FormJson.Options);

    public static byte[] HashOf(FormDefinition definition) => SHA256.HashData(ToJson(definition));

    private static FormDefinitionResult Read(string slug, int number, string title, JsonArray items)
    {
        var result = FormDefinitionReader.Read(Encoding.UTF8.GetBytes(new JsonObject
        {
            ["resourceType"] = "Questionnaire",
            ["url"] = FormUrlPrefix + slug,
            ["version"] = number.ToString(CultureInfo.InvariantCulture),
            ["title"] = title,
            ["status"] = "active",
            ["extension"] = new JsonArray(JsonSerializer.SerializeToNode(FormDefinition.CurrentFormat, FormJson.Options)),
            ["item"] = items,
        }.ToJsonString()));
        return result.Definition is { } definition && FindHiddenCharacters(definition) is { Count: > 0 } errors
            ? new FormDefinitionResult(null, errors)
            : result;
    }

    /// <summary>
    /// FHIR forbids control characters, and an author cannot see them. This is a rule for new versions only: the reader
    /// does not have it, because a version that is published already must stay readable.
    /// </summary>
    private static List<DefinitionError> FindHiddenCharacters(FormDefinition definition)
    {
        var errors = new List<DefinitionError>();
        if (IsHidden(definition.Title))
        {
            errors.Add(new DefinitionError(HiddenCharacter, null));
        }
        Visit(definition.Item);
        return errors;

        void Visit(IReadOnlyList<FormItem> items)
        {
            foreach (var item in items)
            {
                if (IsHidden(item.Text)
                    || item.AnswerOption?.Any(option => IsHidden(option.ValueCoding.Display)) == true
                    || item.EnableWhen?.Any(condition => IsHidden(condition.AnswerString)) == true
                    || item.Extension?.Any(extension => extension.Parts?.Any(part => IsHidden(part.ValueString)) == true)
                        == true)
                {
                    errors.Add(new DefinitionError(HiddenCharacter, item.LinkId));
                }
                Visit(item.Item ?? []);
            }
        }

        static bool IsHidden(string? text) =>
            text?.Any(character => char.IsControl(character) && character is not ('\t' or '\r' or '\n')) == true;
    }
}
