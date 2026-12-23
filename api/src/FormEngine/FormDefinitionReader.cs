using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClinicIntake.FormEngine;

/// <param name="Definition">The definition, or null when there are errors.</param>
public sealed record FormDefinitionResult(FormDefinition? Definition, IReadOnlyList<DefinitionError> Errors);

/// <summary>
/// Reads a form definition from JSON. It accepts the same shapes as <c>contracts/form-definition.schema.json</c>, and
/// then checks the rules between items. Only a definition from here can be published or evaluated.
/// </summary>
public static partial class FormDefinitionReader
{
    public const int MaxBytes = 256 * 1024;

    private const int MaxTextLength = 1000;
    private const int MaxCodeLength = 64;
    private const int MaxAnswerLength = 10_000;
    internal const int FormatVersion = 1;

    public static FormDefinitionResult Read(ReadOnlyMemory<byte> json)
    {
        if (json.Length > MaxBytes)
        {
            return Failed(DefinitionErrors.TooLarge);
        }

        FormDefinition? definition;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (ContainsNull(document.RootElement))
            {
                return Failed(DefinitionErrors.Shape);
            }
            definition = document.RootElement.Deserialize<FormDefinition>(FormJson.Options);
        }
        catch (JsonException)
        {
            return Failed(DefinitionErrors.Shape);
        }
        if (definition is null || !HasFormShape(definition))
        {
            return Failed(DefinitionErrors.Shape);
        }
        var broken = FormDefinitionValidator.Flatten(definition.Item).Where(item => !HasShape(item)).ToList();
        if (broken.Count > 0)
        {
            return new FormDefinitionResult(
                null, [.. broken.Select(item => new DefinitionError(DefinitionErrors.Shape, item.LinkId))]);
        }

        var errors = FormDefinitionValidator.Validate(definition);
        return new FormDefinitionResult(errors.Count == 0 ? definition : null, errors);
    }

    private static FormDefinitionResult Failed(string code) => new(null, [new DefinitionError(code, null)]);

    /// <summary>The deserializer reads null as "missing" for an optional field, but the schema has no null.</summary>
    private static bool ContainsNull(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null => true,
        JsonValueKind.Object => element.EnumerateObject().Any(property => ContainsNull(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().Any(ContainsNull),
        _ => false,
    };

    private static bool HasFormShape(FormDefinition form) =>
        form.ResourceType == "Questionnaire"
        && form.Status == "active"
        && UrlPattern().IsMatch(form.Url)
        && VersionPattern().IsMatch(form.Version)
        && IsText(form.Title)
        && form.Extension is [var format]
        && format == new Extension { Url = ItemRules.FormatVersionUrl, ValueInteger = format.ValueInteger }
        && format.ValueInteger == FormatVersion
        && form.Item.Count > 0;

    /// <summary>Looks at the item alone, not at the items in it.</summary>
    private static bool HasShape(FormItem item) =>
        IsLinkId(item.LinkId)
        && IsText(item.Text)
        && item.MaxLength is null or (>= 1 and <= MaxAnswerLength)
        && AllOrMissing(item.AnswerOption, option => option.ValueCoding.Display is not null && HasShape(option.ValueCoding))
        && AllOrMissing(item.EnableWhen, HasShape)
        && AllOrMissing(item.Extension, HasShape)
        && item.Item is not { Count: 0 };

    private static bool AllOrMissing<T>(IReadOnlyList<T>? list, Func<T, bool> hasShape) =>
        list is null || (list.Count > 0 && list.All(hasShape));

    private static bool HasShape(Coding coding) =>
        coding.Code.Length <= MaxCodeLength
        && CodePattern().IsMatch(coding.Code)
        && (coding.System is null || SystemPattern().IsMatch(coding.System))
        && (coding.Display is null || IsText(coding.Display));

    private static bool HasShape(Condition condition) =>
        IsLinkId(condition.Question)
        && Value.Only(condition) is not null
        && HasShape(condition.AnswerInteger, condition.AnswerDate, condition.AnswerString, condition.AnswerCoding);

    private static bool HasShape(Extension extension) => extension.Url switch
    {
        ItemRules.MinValueUrl or ItemRules.MaxValueUrl =>
            extension is { ValueBoolean: null, ValueString: null, ValueCode: null, ValueCoding: null, Parts: null }
            && Value.Only(extension) is not null
            && HasShape(extension.ValueInteger, extension.ValueDate, null, null),
        ItemRules.NotInFutureUrl => extension == new Extension { Url = extension.Url, ValueBoolean = true },
        ItemRules.AutofillUrl => extension == new Extension { Url = extension.Url, ValueCode = ItemRules.BirthDate },
        ItemRules.LookupSourceUrl =>
            extension == new Extension { Url = extension.Url, ValueCode = LookupSource.Medications },
        ItemRules.FlagRuleUrl =>
            extension == new Extension { Url = extension.Url, Parts = extension.Parts }
            && ItemRules.ReadFlagRule(extension) is { } rule
            && IsText(rule.Message)
            && extension.Parts![1] is var answer
            && HasShape(answer.ValueInteger, answer.ValueDate, answer.ValueString, answer.ValueCoding),
        _ => false,
    };

    private static bool HasShape(decimal? integer, string? date, string? text, Coding? coding) =>
        (integer is null || integer == decimal.Truncate(integer.Value))
        && (date is null || DatePattern().IsMatch(date))
        && (text is null || IsText(text))
        && (coding is null || HasShape(coding));

    private static bool IsLinkId(string text) => text.Length <= MaxCodeLength && LinkIdPattern().IsMatch(text);

    /// <summary>JSON Schema counts code points, so an emoji is one character here.</summary>
    private static bool IsText(string text) => text.EnumerateRunes().Count() <= MaxTextLength && Value.Trim(text).Length > 0;

    [GeneratedRegex(@"^https://[!""$-{}~]+\z")]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"^[1-9][0-9]{0,8}\z")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex LinkIdPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*\z")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^[!-{}~]+\z")]
    private static partial Regex SystemPattern();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}\z")]
    private static partial Regex DatePattern();
}
