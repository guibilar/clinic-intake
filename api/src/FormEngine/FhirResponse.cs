using System.Globalization;
using System.Text.Json.Nodes;

namespace ClinicIntake.FormEngine;

/// <summary>Writes a submitted response as a FHIR R4 QuestionnaireResponse, for another system.</summary>
public static class FhirResponse
{
    /// <summary>
    /// Each question has the text, and each option the label, that the patient saw. The order is that of the form, as
    /// FHIR requires. Questions without an answer are left out.
    /// </summary>
    /// <param name="definition">The version of the form that the patient answered.</param>
    /// <param name="id">Of the response.</param>
    /// <param name="submittedAt">When the patient sent the answers.</param>
    /// <param name="answers">Answers that <see cref="FormEvaluator"/> accepted as a submission.</param>
    public static JsonObject Write(
        FormDefinition definition, Guid id, DateTimeOffset submittedAt, IReadOnlyList<ResponseItem> answers)
    {
        var given = new Dictionary<string, IReadOnlyList<Answer>>();
        Collect(answers, given);
        var resource = new JsonObject
        {
            ["resourceType"] = "QuestionnaireResponse",
            ["id"] = id.ToString(),
            ["questionnaire"] = $"{definition.Url}|{definition.Version}",
            ["status"] = "completed",
            ["authored"] = submittedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture),
        };
        if (WriteItems(definition.Item, given) is { Count: > 0 } items)
        {
            resource["item"] = items;
        }
        return resource;
    }

    private static void Collect(IReadOnlyList<ResponseItem> items, Dictionary<string, IReadOnlyList<Answer>> given)
    {
        foreach (var item in items)
        {
            if (item.Answer is { } answer)
            {
                given[item.LinkId] = answer;
            }
            Collect(item.Item ?? [], given);
        }
    }

    /// <summary>FHIR forbids an empty list, so a section without an answer is left out too.</summary>
    private static JsonArray WriteItems(
        IReadOnlyList<FormItem> items, Dictionary<string, IReadOnlyList<Answer>> given)
    {
        var written = new JsonArray();
        foreach (var item in items)
        {
            var (name, content) = item.Type == ItemType.Group
                ? ("item", WriteItems(item.Item ?? [], given))
                : ("answer", WriteAnswers(item, given.GetValueOrDefault(item.LinkId) ?? []));
            if (content.Count > 0)
            {
                written.Add((JsonNode)new JsonObject
                {
                    ["linkId"] = item.LinkId,
                    ["text"] = ToFhirText(item.Text),
                    [name] = content,
                });
            }
        }
        return written;
    }

    private static JsonArray WriteAnswers(FormItem item, IReadOnlyList<Answer> answers) =>
        [.. answers.Select(answer => WriteAnswer(item, answer)).OfType<JsonNode>()];

    /// <summary>Null for a text without a visible character, which is the same as no answer.</summary>
    private static JsonObject? WriteAnswer(FormItem item, Answer answer) => answer switch
    {
        { ValueBoolean: { } flag } => new() { ["valueBoolean"] = flag },
        { ValueInteger: { } whole } => new() { ["valueInteger"] = (int)whole },
        { ValueDecimal: { } number } => new() { ["valueDecimal"] = number },
        { ValueDate: { } date } => new() { ["valueDate"] = date },
        { ValueString: { } text } => ToFhirText(text) is { Length: > 0 } shown ? new() { ["valueString"] = shown } : null,
        { ValueCoding: { } coding } => new() { ["valueCoding"] = WriteCoding(item, coding) },
        _ => null,
    };

    private static JsonObject WriteCoding(FormItem item, Coding given)
    {
        var option = item.AnswerOption?.FirstOrDefault(option => Value.Of(option.ValueCoding) == Value.Of(given));
        var coding = new JsonObject();
        if (given.System is { Length: > 0 } system)
        {
            coding["system"] = system;
        }
        coding["code"] = given.Code;
        if (option?.ValueCoding.Display is { } display)
        {
            coding["display"] = ToFhirText(display);
        }
        return coding;
    }

    /// <summary>
    /// A FHIR string has no control characters, and as white space only spaces, tabs, and line ends. A patient can
    /// paste others, such as the narrow space of a word processor.
    /// </summary>
    private static string ToFhirText(string text) => Value.Trim(string.Concat(text.Select(character => character switch
    {
        '\t' or '\r' or '\n' => character.ToString(),
        _ when char.IsWhiteSpace(character) => " ",
        _ when char.IsControl(character) => "",
        _ => character.ToString(),
    })));
}
