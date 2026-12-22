using System.Text.Json.Nodes;

namespace ClinicIntake.FormEngine.Tests;

public sealed class DefinitionTests
{
    public static TheoryData<string> RuleCases() => Names("fixtures/definitions/rules.json");
    public static TheoryData<string> ShapeCases() => Names("fixtures/definitions/shape.json");
    public static TheoryData<string> Forms() => new(Contracts.List("forms"));

    [Theory]
    [MemberData(nameof(RuleCases))]
    public void Finds_the_broken_rules(string name)
    {
        var item = Case("fixtures/definitions/rules.json", name);

        var result = FormDefinitionReader.Read(Contracts.FormWith(item["item"]!).Bytes());

        Assert.Equal(item["errors"].As<DefinitionError[]>(), result.Errors);
        Assert.Equal(result.Errors.Count == 0, result.Definition is not null);
    }

    [Theory]
    [MemberData(nameof(ShapeCases))]
    public void Rejects_the_same_shapes_as_the_schema(string name)
    {
        var json = Case("fixtures/definitions/shape.json", name)["definition"];

        var result = FormDefinitionReader.Read(json.Bytes());

        Assert.Equal(DefinitionErrors.Shape, Assert.Single(result.Errors).Code);
        Assert.Null(result.Definition);
    }

    /// <summary>An unfinished item is common in the studio, so its error must be beside it.</summary>
    [Fact]
    public void Names_each_item_with_a_wrong_shape()
    {
        var unfinished = Question("unfinished");
        unfinished["enableWhen"] = new JsonArray(new JsonObject { ["question"] = "first", ["operator"] = "=" });
        var blank = Question("blank");
        blank["text"] = " ";
        var sections = Section([Question("first"), unfinished, blank]);
        var section = sections[0]!;
        section["text"] = "";

        var result = FormDefinitionReader.Read(Contracts.FormWith(sections).Bytes());

        Assert.Equal(
            new[] { (string?)section["linkId"], "unfinished", "blank" }
                .Select(linkId => new DefinitionError(DefinitionErrors.Shape, linkId)),
            result.Errors);
    }

    [Fact]
    public void Accepts_the_same_limits_as_the_schema() =>
        Assert.All(
            Contracts.Read("fixtures/definitions/shape.json")["accepted"]!.AsArray(),
            item => Assert.Empty(FormDefinitionReader.Read(item!["definition"].Bytes()).Errors));

    [Fact]
    public void Rejects_a_field_that_appears_twice()
    {
        var json = System.Text.Encoding.UTF8.GetString(Contracts.FormWith(Section([Question("q")])).Bytes());
        var twice = json.Replace("\"title\":", "\"title\":\"First\",\"title\":", StringComparison.Ordinal);
        Assert.NotEqual(json, twice);

        AssertError(DefinitionErrors.Shape, null, FormDefinitionReader.Read(System.Text.Encoding.UTF8.GetBytes(twice)));
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void Seeded_forms_are_valid(string path) =>
        Assert.Empty(FormDefinitionReader.Read(Contracts.Read(path).Bytes()).Errors);

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"title":"a","title":"b"}""")]
    public void Text_that_is_not_a_form_is_an_error_and_not_an_exception(string json) =>
        AssertError(DefinitionErrors.Shape, null, FormDefinitionReader.Read(System.Text.Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Very_deep_json_is_an_error_and_not_a_crash()
    {
        var json = new string('[', 50_000) + new string(']', 50_000);

        AssertError(DefinitionErrors.Shape, null, FormDefinitionReader.Read(System.Text.Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData(299, null)]
    [InlineData(300, DefinitionErrors.TooManyItems)]
    public void Limits_the_number_of_items(int questions, string? expected)
    {
        var items = Enumerable.Range(0, questions).Select(number => Question($"q{number}"));

        var result = FormDefinitionReader.Read(Contracts.FormWith(Section(items)).Bytes());

        Assert.Equal(expected, result.Errors.SingleOrDefault()?.Code);
    }

    [Theory]
    [InlineData(100, null)]
    [InlineData(101, DefinitionErrors.OptionTooMany)]
    public void Limits_the_number_of_options(int count, string? expected)
    {
        var question = Question("q");
        question["type"] = "choice";
        question["answerOption"] = new JsonArray([.. Enumerable.Range(0, count).Select(number => new JsonObject
        {
            ["valueCoding"] = new JsonObject { ["code"] = $"c{number}", ["display"] = "Option" },
        })]);

        var result = FormDefinitionReader.Read(Contracts.FormWith(Section([question])).Bytes());

        Assert.Equal(expected, result.Errors.SingleOrDefault()?.Code);
    }

    [Fact]
    public void Counts_characters_as_the_schema_does()
    {
        var form = Contracts.FormWith(Section([Question("q")]));
        form["title"] = string.Concat(Enumerable.Repeat("😀", 1000));

        Assert.Empty(FormDefinitionReader.Read(form.Bytes()).Errors);
    }

    [Fact]
    public void Limits_the_size()
    {
        const int maxBytes = 256 * 1024;
        var form = Contracts.FormWith(Section([Question("q")])).Bytes();
        var largest = new byte[maxBytes];
        Array.Fill(largest, (byte)' ');
        form.CopyTo(largest, 0);

        Assert.Empty(FormDefinitionReader.Read(largest).Errors);
        AssertError(DefinitionErrors.TooLarge, null, FormDefinitionReader.Read(new byte[maxBytes + 1]));
    }

    private static JsonObject Question(string linkId) =>
        new() { ["linkId"] = linkId, ["type"] = "string", ["text"] = "Question" };

    private static JsonArray Section(IEnumerable<JsonObject> items) =>
        [new JsonObject { ["linkId"] = "s", ["type"] = "group", ["text"] = "Section", ["item"] = new JsonArray([.. items]) }];

    private static void AssertError(string code, string? linkId, FormDefinitionResult result)
    {
        Assert.Null(result.Definition);
        Assert.Equal([new DefinitionError(code, linkId)], result.Errors);
    }

    private static TheoryData<string> Names(string path) =>
        new(Contracts.Read(path)["cases"]!.AsArray().Select(item => (string)item!["name"]!));

    private static JsonNode Case(string path, string name) =>
        Contracts.Read(path)["cases"]!.AsArray().Single(item => (string)item!["name"]! == name)!;
}
