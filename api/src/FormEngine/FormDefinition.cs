using System.Text.Json.Serialization;

namespace ClinicIntake.FormEngine;

/// <summary>
/// A published form: the subset of the FHIR R4 Questionnaire in <c>contracts/form-definition.schema.json</c>.
/// Read one with <see cref="FormDefinitionReader"/>, which checks its shape and its rules.
/// </summary>
public sealed record FormDefinition
{
    public required string ResourceType { get; init; }
    public required string Url { get; init; }
    public required string Version { get; init; }
    public required string Title { get; init; }
    public required string Status { get; init; }
    public required IReadOnlyList<Extension> Extension { get; init; }
    public required IReadOnlyList<FormItem> Item { get; init; }

    /// <summary>The extension that each form of the current format has.</summary>
    public static Extension CurrentFormat { get; } =
        new() { Url = ItemRules.FormatVersionUrl, ValueInteger = FormDefinitionReader.FormatVersion };

    /// <summary>The definition for a patient, who must not see which answers raise a flag.</summary>
    public FormDefinition WithoutFlagRules() => this with { Item = [.. Item.Select(item => item.WithoutFlagRules())] };
}

public enum ItemType
{
    Group,
    Display,
    Boolean,
    Integer,
    Decimal,
    Date,
    String,
    Text,
    Choice,

    /// <summary>A search: the answer is a coded result, or text.</summary>
    OpenChoice,
}

public sealed record FormItem
{
    public required string LinkId { get; init; }
    public required ItemType Type { get; init; }
    public required string Text { get; init; }
    public bool? Required { get; init; }
    public bool? Repeats { get; init; }
    public int? MaxLength { get; init; }
    public IReadOnlyList<AnswerOption>? AnswerOption { get; init; }
    public IReadOnlyList<Condition>? EnableWhen { get; init; }
    public EnableBehavior? EnableBehavior { get; init; }
    public IReadOnlyList<FormItem>? Item { get; init; }
    public IReadOnlyList<Extension>? Extension { get; init; }

    internal FormItem WithoutFlagRules()
    {
        var kept = Extension?.Where(extension => extension.Url != ItemRules.FlagRuleUrl).ToList();
        return this with
        {
            Extension = kept is { Count: > 0 } ? kept : null,
            Item = Item is null ? null : [.. Item.Select(child => child.WithoutFlagRules())],
        };
    }
}

public sealed record AnswerOption
{
    public required Coding ValueCoding { get; init; }
}

public sealed record Coding
{
    public string? System { get; init; }
    public required string Code { get; init; }
    public string? Display { get; init; }
}

public enum EnableBehavior
{
    All,
    Any,
}

public enum Operator
{
    Exists,
    Equal,
    NotEqual,
    Greater,
    Less,
    GreaterOrEqual,
    LessOrEqual,
}

public sealed record Condition
{
    public required string Question { get; init; }
    public required Operator Operator { get; init; }
    public bool? AnswerBoolean { get; init; }
    public decimal? AnswerInteger { get; init; }
    public decimal? AnswerDecimal { get; init; }
    public string? AnswerDate { get; init; }
    public string? AnswerString { get; init; }
    public Coding? AnswerCoding { get; init; }
}

public sealed record Extension
{
    public required string Url { get; init; }
    public bool? ValueBoolean { get; init; }
    public decimal? ValueInteger { get; init; }
    public decimal? ValueDecimal { get; init; }
    public string? ValueDate { get; init; }
    public string? ValueString { get; init; }
    public string? ValueCode { get; init; }
    public Coding? ValueCoding { get; init; }

    /// <summary>The parts of a complex extension. In C#, a member cannot have the name of its type.</summary>
    [JsonPropertyName("extension")]
    public IReadOnlyList<Extension>? Parts { get; init; }
}
