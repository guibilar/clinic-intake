using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClinicIntake.FormEngine;

/// <summary>Strict JSON: an unknown field, a wrong type, or a missing field is a <see cref="JsonException"/>.</summary>
public static class FormJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions();
        Configure(options);
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    /// <summary>Applies the strict rules to other options, such as those of the web framework.</summary>
    public static void Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PropertyNameCaseInsensitive = false;
        options.NumberHandling = JsonNumberHandling.Strict;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        options.AllowDuplicateProperties = false;
        options.RespectNullableAnnotations = true;
        options.RespectRequiredConstructorParameters = true;
        options.Converters.Add(new TextConverter());
        options.Converters.Add(new ListConverterFactory());
        options.Converters.Add(new NumberConverter());
        options.Converters.Add(new ArrayConverter());
        options.Converters.Add(new CodeConverter<ItemType>(new()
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
            ["open-choice"] = ItemType.OpenChoice,
        }));
        options.Converters.Add(
            new CodeConverter<EnableBehavior>(new() { ["all"] = EnableBehavior.All, ["any"] = EnableBehavior.Any }));
        options.Converters.Add(new CodeConverter<Operator>(Operators));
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

    /// <summary>PostgreSQL cannot store the character U+0000, and nobody types it.</summary>
    private sealed class TextConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.TokenType == JsonTokenType.String ? reader.GetString()! : throw new JsonException();
            return text.Contains('\0', StringComparison.Ordinal) ? throw new JsonException() : text;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }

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

    /// <summary>For JSON without a model. The framework reports a repeated field here with another exception.</summary>
    private sealed class ArrayConverter : JsonConverter<JsonArray>
    {
        private static readonly JsonSerializerOptions Strict = new() { AllowDuplicateProperties = false };

        public override JsonArray Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            try
            {
                return JsonSerializer.Deserialize<JsonNode>(ref reader, Strict) as JsonArray ?? throw new JsonException();
            }
            catch (ArgumentException exception)
            {
                throw new JsonException("A field appears twice.", exception);
            }
        }

        public override void Write(Utf8JsonWriter writer, JsonArray value, JsonSerializerOptions options) =>
            value.WriteTo(writer);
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
