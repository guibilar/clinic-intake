using System.Text.Json.Nodes;
using Firely.Fhir.Validation;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using Hl7.Fhir.Specification.Source;
using Hl7.Fhir.Specification.Terminology;

namespace ClinicIntake.FormEngine.Tests;

/// <summary>The export is for other systems, so another FHIR implementation judges it: the one of Firely.</summary>
public sealed class FhirResponseTests
{
    private static readonly Guid Id = Guid.Parse("0193e2a0-1111-7000-8000-000000000001");
    private static readonly DateTimeOffset SubmittedAt = new(2026, 12, 22, 9, 30, 0, TimeSpan.FromHours(2));

    private static readonly Validator R4 = CreateValidator();

    private static Validator CreateValidator()
    {
        var definitions = new CachedResolver(ZipSource.CreateValidationSource());
        return new Validator(definitions, new LocalTerminologyService(definitions));
    }

    [Fact]
    public void Each_accepted_submission_of_the_fixtures_is_a_valid_R4_resource()
    {
        var count = 0;
        foreach (var path in Contracts.List("fixtures/evaluation"))
        {
            var fixture = Contracts.Read(path);
            count += AssertAllValid(fixture["definition"]!, fixture["cases"]!);
        }
        foreach (var form in Contracts.Read("fixtures/generated.json")["forms"]!.AsArray())
        {
            count += AssertAllValid(Contracts.FormWith(form!["item"]!), form["cases"]!);
        }
        Assert.True(count > 100, $"Only {count} submissions.");
    }

    [Fact]
    public void The_validator_finds_a_wrong_resource()
    {
        var resource = Write([Question("q", "string")], """[{"linkId":"q","answer":[{"valueString":"yes"}]}]""");
        Assert.Empty(ProblemsOf(resource));

        resource["status"] = "sent";
        Assert.NotEmpty(ProblemsOf(resource));
        resource["status"] = "completed";
        resource["item"]![0]!.AsObject().Remove("linkId");
        Assert.NotEmpty(ProblemsOf(resource));
    }

    [Fact]
    public void An_export_has_the_questions_and_labels_of_the_form_in_its_order()
    {
        var choice = Question("size", "choice");
        choice["answerOption"] = JsonNode.Parse(
            """[{"valueCoding":{"system":"urn:sizes","code":"s","display":"Small"}},{"valueCoding":{"code":"l","display":"Large"}}]""");
        choice["repeats"] = true;

        var resource = Write([Question("first", "integer"), choice, Question("empty", "string")], """
            [{"linkId":"empty","answer":[]},
             {"linkId":"size","answer":[{"valueCoding":{"code":"l"}},{"valueCoding":{"system":"urn:sizes","code":"s"}}]},
             {"linkId":"first","answer":[{"valueInteger":5}]}]
            """);

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""
                {
                  "resourceType": "QuestionnaireResponse",
                  "id": "0193e2a0-1111-7000-8000-000000000001",
                  "identifier": { "system": "https://example.org/clinic-intake/responses", "value": "0193e2a0-1111-7000-8000-000000000001" },
                  "questionnaire": "URL|1",
                  "status": "completed",
                  "authored": "2026-12-22T07:30:00.000000Z",
                  "item": [{"linkId": "section", "text": "Section", "item": [
                    {"linkId": "first", "text": "Ask first", "answer": [{"valueInteger": 5}]},
                    {"linkId": "size", "text": "Ask size", "answer": [
                      {"valueCoding": {"code": "l", "display": "Large"}},
                      {"valueCoding": {"system": "urn:sizes", "code": "s", "display": "Small"}}]}]}]
                }
                """.Replace("URL|1", (string?)resource["questionnaire"], StringComparison.Ordinal)),
            resource), resource.ToJsonString());
        Assert.EndsWith("|1", (string?)resource["questionnaire"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  two\u00a0words \u2028 more\u0007\t! ", "two words   more\t!")]
    [InlineData("\u0007 \u0001", null)]
    [InlineData("a\r\nb 😀 שלום", "a\r\nb 😀 שלום")]
    public void A_text_with_characters_that_fhir_forbids_stays_readable_and_valid(string given, string? expected)
    {
        var answers = new JsonArray(new JsonObject
        {
            ["linkId"] = "q",
            ["answer"] = new JsonArray(new JsonObject { ["valueString"] = given }),
        });

        var resource = Write([Question("q", "text")], answers.ToJsonString());

        Assert.Empty(ProblemsOf(resource));
        Assert.Equal(expected, (string?)resource["item"]?[0]!["item"]![0]!["answer"]![0]!["valueString"]);
    }

    /// <summary>A version from before the rule against hidden characters.</summary>
    [Fact]
    public void A_question_without_a_visible_text_is_exported_without_one()
    {
        var question = Question("q", "string");
        question["text"] = "\u0007";

        var resource = Write([question], """[{"linkId":"q","answer":[{"valueString":"yes"}]}]""");

        Assert.Empty(ProblemsOf(resource));
        Assert.False(resource["item"]![0]!["item"]![0]!.AsObject().ContainsKey("text"));
    }

    /// <summary>Returns the number of submissions.</summary>
    private static int AssertAllValid(JsonNode definitionJson, JsonNode cases)
    {
        var definition = FormDefinitionReader.Read(definitionJson.Bytes()).Definition!;
        var count = 0;
        foreach (var item in cases.AsArray())
        {
            var isAccepted = (string)item!["mode"]! == "submit" && item["expected"]!["errors"]!.AsArray().Count == 0;
            if (isAccepted)
            {
                var resource = FhirResponse.Write(definition, Id, SubmittedAt, item["answers"].As<ResponseItem[]>());
                Assert.True(ProblemsOf(resource) is [], $"{string.Join('\n', ProblemsOf(resource))}\n{resource}");
                count++;
            }
        }
        return count;
    }

    private static List<string> ProblemsOf(JsonObject resource)
    {
        try
        {
            var parsed = new FhirJsonDeserializer().DeserializeResource(resource.ToJsonString());
            return [.. R4.Validate(parsed).Issue
                .Where(issue => issue.Severity is OperationOutcome.IssueSeverity.Error or OperationOutcome.IssueSeverity.Fatal)
                .Select(issue => issue.ToString()!)];
        }
        catch (DeserializationFailedException exception)
        {
            return [exception.Message];
        }
    }

    private static JsonObject Question(string linkId, string type) =>
        new() { ["linkId"] = linkId, ["type"] = type, ["text"] = $"Ask {linkId}" };

    private static JsonObject Write(JsonArray questions, string answers)
    {
        var section = Question("section", "group");
        section["text"] = "Section";
        section["item"] = questions;
        var read = FormDefinitionReader.Read(Contracts.FormWith(new JsonArray(section)).Bytes());
        Assert.Empty(read.Errors);
        var given = JsonNode.Parse($$"""[{"linkId":"section","item":{{answers}}}]""").As<ResponseItem[]>();
        Assert.Empty(FormEvaluator.Evaluate(
            read.Definition!, given, EvaluationMode.Submit, DateOnly.MaxValue).Errors);
        return FhirResponse.Write(read.Definition!, Id, SubmittedAt, given);
    }
}
