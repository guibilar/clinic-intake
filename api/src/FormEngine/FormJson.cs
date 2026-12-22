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
