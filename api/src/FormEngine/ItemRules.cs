namespace ClinicIntake.FormEngine;

/// <summary>What the extensions of an item mean.</summary>
internal static class ItemRules
{
    public const string FormatVersionUrl = "https://example.org/clinic-intake/fhir/format-version";
    public const string FlagRuleUrl = "https://example.org/clinic-intake/fhir/flag-rule";
    public const string MinValueUrl = "http://hl7.org/fhir/StructureDefinition/minValue";
    public const string MaxValueUrl = "http://hl7.org/fhir/StructureDefinition/maxValue";

    /// <summary>A date question accepts no day after today.</summary>
    public const string NotInFutureUrl = "https://example.org/clinic-intake/fhir/not-in-future";

    /// <summary>What a search question searches. See <see cref="LookupSource"/>.</summary>
    public const string LookupSourceUrl = "https://example.org/clinic-intake/fhir/lookup-source";

    /// <summary>
    /// What the question asks about the patient, as a value of the HTML attribute "autocomplete". A browser can then
    /// fill the field. Only the date of birth has one now.
    /// </summary>
    public const string AutofillUrl = "https://example.org/clinic-intake/fhir/autofill";
    public const string BirthDate = "bday";

    private static readonly Dictionary<string, Operator> Operators = FormJson.Operators;

    public static IEnumerable<Extension> Limits(this FormItem item) =>
        (item.Extension ?? []).Where(extension => extension.Url is MinValueUrl or MaxValueUrl or NotInFutureUrl);

    public static IEnumerable<FlagRule> FlagRules(this FormItem item) =>
        (item.Extension ?? [])
        .Where(extension => extension.Url == FlagRuleUrl)
        .Select(extension => ReadFlagRule(extension) ?? throw new InvalidOperationException("Unchecked definition."));

    /// <summary>The rule, or null when the extension does not have the exact shape of one.</summary>
    public static FlagRule? ReadFlagRule(Extension extension) =>
        extension.Parts is
        [
        { Url: "operator", ValueCode: { } code } operatorPart,
        { Url: "answer" } answerPart,
        { Url: "severity", ValueCode: "info" or "important" } severityPart,
        { Url: "message", ValueString: { } message } messagePart,
        ]
        && Operators.TryGetValue(code, out var @operator)
        && operatorPart == new Extension { Url = "operator", ValueCode = code }
        && answerPart is { ValueCode: null, Parts: null }
        && Value.Only(answerPart) is { } expected
        && severityPart == new Extension { Url = "severity", ValueCode = severityPart.ValueCode }
        && messagePart == new Extension { Url = "message", ValueString = message }
            ? new FlagRule(@operator, expected, severityPart.ValueCode!, message)
            : null;
}

internal sealed record FlagRule(Operator Operator, Value Expected, string Severity, string Message);
