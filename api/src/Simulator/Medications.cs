namespace ClinicIntake.Simulator;

/// <summary>The codes are invented. Only the names look like the ones of RxNorm.</summary>
internal static class Medications
{
    private static readonly string[] Ingredients =
    [
        "atorvastatin", "simvastatin", "rosuvastatin", "amlodipine", "lisinopril", "losartan",
        "metoprolol", "bisoprolol", "furosemide", "hydrochlorothiazide", "metformin", "omeprazole",
        "pantoprazole", "levothyroxine", "ibuprofen", "naproxen", "aspirin", "acetaminophen",
        "amoxicillin", "doxycycline", "cetirizine", "loratadine", "prednisone", "sertraline",
        "citalopram", "salbutamol", "warfarin", "apixaban", "clopidogrel", "isotretinoin",
    ];
    private static readonly string[] Strengths = ["10 MG", "20 MG", "40 MG"];

    public static IReadOnlyList<(int Code, string Name)> All { get; } =
    [
        .. Ingredients.SelectMany((ingredient, index) => Strengths
            .Select((strength, position) => (CodeOf(index) + position + 1, $"{ingredient} {strength} Oral Tablet"))
            .Prepend((CodeOf(index), ingredient))),
    ];

    private static int CodeOf(int index) => 9_100_000 + (index * 10);
}
