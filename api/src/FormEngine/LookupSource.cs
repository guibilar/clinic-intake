using System.Text.RegularExpressions;

namespace ClinicIntake.FormEngine;

/// <summary>
/// What a search question can search. A definition names one of these and never an address, so an admin cannot make the
/// server call another system.
/// </summary>
public static partial class LookupSource
{
    public const string Medications = "medications";
    public const string RxNormSystem = "http://www.nlm.nih.gov/research/umls/rxnorm";
    public const int MaxDisplayLength = 300;

    /// <summary>
    /// Checks the shape of a coded result only. The name comes from the patient's browser, so it is what the patient saw,
    /// and not a proof.
    /// </summary>
    public static bool IsResult(Coding coding) =>
        coding is { System: RxNormSystem, Display: { Length: <= MaxDisplayLength } display }
        && CodePattern().IsMatch(coding.Code)
        && Value.Trim(display).Length > 0;

    [GeneratedRegex(@"^[1-9][0-9]{0,8}\z")]
    private static partial Regex CodePattern();
}
