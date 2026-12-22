using System.Globalization;

namespace ClinicIntake.FormEngine;

internal enum ValueKind
{
    Boolean,
    Integer,
    Decimal,
    Date,
    Text,
    Coding,
}

/// <summary>
/// One value of a question, a condition, or a limit. Dates stay text, because <c>yyyy-MM-dd</c> has the right order.
/// </summary>
internal readonly record struct Value(ValueKind Kind, bool Flag = false, decimal Number = 0, string Text = "")
{
    /// <summary>With at most 9 digits before and 6 after the point, JavaScript compares the same number exactly.</summary>
    private const decimal MaxNumber = 999_999_999;
    private const int MaxDecimals = 6;

    /// <summary>JavaScript removes a byte order mark but keeps the next-line control character. So does this.</summary>
    private static bool IsSpace(char character) =>
        character == '\uFEFF' || (char.IsWhiteSpace(character) && character != '\u0085');

    public static string Trim(string text)
    {
        var start = 0;
        var end = text.Length;
        while (start < end && IsSpace(text[start]))
        {
            start++;
        }
        while (end > start && IsSpace(text[end - 1]))
        {
            end--;
        }
        return text[start..end];
    }

    public static ValueKind? KindOf(ItemType type) => type switch
    {
        ItemType.Boolean => ValueKind.Boolean,
        ItemType.Integer => ValueKind.Integer,
        ItemType.Decimal => ValueKind.Decimal,
        ItemType.Date => ValueKind.Date,
        ItemType.String or ItemType.Text => ValueKind.Text,
        ItemType.Choice or ItemType.OpenChoice => ValueKind.Coding,
        _ => null,
    };

    /// <summary>A search also accepts text, so that the patient can answer without a result.</summary>
    public static bool Accepts(ItemType type, ValueKind kind) =>
        KindOf(type) == kind || (type == ItemType.OpenChoice && kind == ValueKind.Text);

    public static Value Of(Coding coding) => new(ValueKind.Coding, Text: $"{coding.System}|{coding.Code}");

    /// <summary>The only value, or null when there is none or more than one.</summary>
    public static Value? Only(Answer from) => Only(
        from.ValueBoolean, from.ValueInteger, from.ValueDecimal, from.ValueDate, from.ValueString, from.ValueCoding);

    public static Value? Only(Condition from) => Only(
        from.AnswerBoolean, from.AnswerInteger, from.AnswerDecimal, from.AnswerDate, from.AnswerString, from.AnswerCoding);

    public static Value? Only(Extension from) => Only(
        from.ValueBoolean, from.ValueInteger, from.ValueDecimal, from.ValueDate, from.ValueString, from.ValueCoding);

    private static Value? Only(
        bool? boolean, decimal? integer, decimal? number, string? date, string? text, Coding? coding)
    {
        Value? found = null;
        var count = 0;
        void Add(Value value)
        {
            found = value;
            count++;
        }
        if (boolean is { } flag)
        {
            Add(new Value(ValueKind.Boolean, Flag: flag));
        }
        if (integer is { } whole)
        {
            Add(new Value(ValueKind.Integer, Number: whole));
        }
        if (number is { } fraction)
        {
            Add(new Value(ValueKind.Decimal, Number: fraction));
        }
        if (date is not null)
        {
            Add(new Value(ValueKind.Date, Text: date));
        }
        if (text is not null)
        {
            Add(new Value(ValueKind.Text, Text: Trim(text)));
        }
        if (coding is not null)
        {
            Add(Of(coding));
        }
        return count == 1 ? found : null;
    }

    /// <summary>Why this value cannot be read as a value of its kind, or null when it can.</summary>
    public string? UnreadableReason() => Kind switch
    {
        ValueKind.Integer when Number != decimal.Truncate(Number) => AnswerErrors.WrongType,
        ValueKind.Integer or ValueKind.Decimal when Math.Abs(Number) > MaxNumber => AnswerErrors.NumberTooLarge,
        ValueKind.Date when !DateOnly.TryParseExact(
            Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) => AnswerErrors.InvalidDate,
        _ => null,
    };

    public bool HasTooManyDecimals => decimal.Round(Number, MaxDecimals) != Number;

    public bool IsBlank => Kind == ValueKind.Text && Text.Length == 0;

    /// <summary>Compares two values of the same kind.</summary>
    public int CompareTo(Value other) => Kind is ValueKind.Integer or ValueKind.Decimal
        ? Number.CompareTo(other.Number)
        : string.CompareOrdinal(Text, other.Text);
}
