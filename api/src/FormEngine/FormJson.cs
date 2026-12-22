using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClinicIntake.FormEngine;

/// <summary>Strict JSON: an unknown field, a wrong type, or a missing field is a <see cref="JsonException"/>.</summary>
public static class FormJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            RespectNullableAnnotations = true,
            Converters =
            {
                new ListConverterFactory(),
                new NumberConverter(),
                new CodeConverter<ItemType>(new()
                {
                    ["group"] = ItemType.Group,
                    ["display"] = ItemType.Display,
                    ["boolean"] = ItemType.Boolean,
                    ["integer"] = ItemType.Integer,
                    ["decimal"] = ItemType.Decimal,
                    ["date"] = ItemType.Date,
                    ["string"] = ItemType.String,
                    ["text"] = ItemType.Text,
                    ["choice"] = ItemType.Choice,
                }),
                new CodeConverter<EnableBehavior>(new() { ["all"] = EnableBehavior.All, ["any"] = EnableBehavior.Any }),
                new CodeConverter<Operator>(Operators),
            },
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    internal static Dictionary<string, Operator> Operators => new()
    {
        ["exists"] = Operator.Exists,
        ["="] = Operator.Equal,
        ["!="] = Operator.NotEqual,
        [">"] = Operator.Greater,
        ["<"] = Operator.Less,
        [">="] = Operator.GreaterOrEqual,
        ["<="] = Operator.LessOrEqual,
    };

    /// <summary>
    /// Reads a number as JavaScript does, so that both engines see the same value. Without this, a digit beyond the
    /// precision of a double counts only here, and 1e-30 becomes 0.
    /// </summary>
    private sealed class NumberConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.Number || !reader.TryGetDouble(out var number))
            {
                throw new JsonException();
            }
            var isInRange = decimal.TryParse(
                number.ToString("R", CultureInfo.InvariantCulture),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var value);
            return isInRange && (value != 0 || number == 0) ? value : throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    /// <summary>The framework accepts null inside a list, also when the element type does not allow it.</summary>
    private sealed class ListConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(IReadOnlyList<>);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(
                typeof(ListConverter<>).MakeGenericType(typeToConvert.GenericTypeArguments))!;
    }

    private sealed class ListConverter<T> : JsonConverter<IReadOnlyList<T>>
    {
        public override IReadOnlyList<T> Read(
            ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var items = JsonSerializer.Deserialize<T[]>(ref reader, options)!;
            return Array.TrueForAll(items, item => item is not null) ? items : throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<T> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ToArray(), options);
    }

    /// <summary>Exact codes only. The converter of the framework also accepts another letter case.</summary>
    private sealed class CodeConverter<T>(Dictionary<string, T> values) : JsonConverter<T>
        where T : struct, Enum
    {
        private readonly Dictionary<T, string> _codes = values.ToDictionary(pair => pair.Value, pair => pair.Key);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && values.TryGetValue(reader.GetString()!, out var value)
                ? value
                : throw new JsonException();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(_codes[value]);
    }
}
