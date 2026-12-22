namespace ClinicIntake.FormEngine;

/// <summary>One item of a FHIR R4 QuestionnaireResponse.</summary>
public sealed record ResponseItem
{
    public required string LinkId { get; init; }
    public IReadOnlyList<ResponseItem>? Item { get; init; }
    public IReadOnlyList<Answer>? Answer { get; init; }
}

/// <summary>One answer. A valid one has exactly one value.</summary>
public sealed record Answer
{
    public bool? ValueBoolean { get; init; }
    public decimal? ValueInteger { get; init; }
    public decimal? ValueDecimal { get; init; }
    public string? ValueDate { get; init; }
    public string? ValueString { get; init; }
    public Coding? ValueCoding { get; init; }
}
