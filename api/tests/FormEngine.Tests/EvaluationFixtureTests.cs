using System.Globalization;
using System.Text.Json.Nodes;

namespace ClinicIntake.FormEngine.Tests;

/// <summary>The TypeScript engine runs the same cases, in <c>web/packages/form-engine/test</c>.</summary>
public sealed class EvaluationFixtureTests
{
    /// <summary>For cases that do not name a day. The TypeScript tests use the same one.</summary>
    private const string DefaultToday = "2026-01-01";

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var path in Contracts.List("fixtures/evaluation"))
        {
            foreach (var item in Contracts.Read(path)["cases"]!.AsArray())
            {
                data.Add(path, (string)item!["name"]!);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Gives_the_expected_result(string path, string name)
    {
        var fixture = Contracts.Read(path);
        var item = fixture["cases"]!.AsArray().Single(candidate => (string)candidate!["name"]! == name)!;

        AssertResult(fixture["definition"]!, item);
    }

    [Fact]
    public void Gives_the_same_results_as_the_TypeScript_engine_for_generated_forms()
    {
        var forms = Contracts.Read("fixtures/generated.json")["forms"]!.AsArray();
        Assert.NotEmpty(forms);
        foreach (var form in forms)
        {
            var definition = Contracts.FormWith(form!["item"]!);
            foreach (var item in form["cases"]!.AsArray())
            {
                AssertResult(definition, item!);
            }
        }
    }

    private static void AssertResult(JsonNode definitionJson, JsonNode item)
    {
        var read = FormDefinitionReader.Read(definitionJson.Bytes());
        Assert.Empty(read.Errors);

        var result = FormEvaluator.Evaluate(
            read.Definition!,
            item["answers"].As<ResponseItem[]>(),
            Enum.Parse<EvaluationMode>((string)item["mode"]!, ignoreCase: true),
            DateOnly.ParseExact((string?)item["today"] ?? DefaultToday, "yyyy-MM-dd", CultureInfo.InvariantCulture));

        var expected = item["expected"]!;
        Assert.Equal(expected["enabled"].As<string[]>(), result.Enabled);
        Assert.Equal(expected["errors"].As<AnswerError[]>(), result.Errors);
        if (expected["flags"] is { } flags)
        {
            Assert.Equal(flags.As<Flag[]>(), result.Flags);
        }
    }
}
