using System.Reflection;

namespace ClinicIntake.FormEngine.Tests;

/// <summary>A new rule, type, or operator needs a fixture, so that the two engines cannot differ on it.</summary>
public sealed class FixtureCoverageTests
{
    /// <summary>These need a large document. <see cref="DefinitionTests"/> builds them in code.</summary>
    private static readonly string[] TestedInCode =
    [
        DefinitionErrors.OptionTooMany,
        DefinitionErrors.Shape,
        DefinitionErrors.TooLarge,
        DefinitionErrors.TooManyItems,
    ];

    [Fact]
    public void Every_error_code_has_a_fixture()
    {
        var evaluation = Contracts.List("fixtures/evaluation")
            .SelectMany(path => Contracts.Read(path)["cases"]!.AsArray())
            .SelectMany(item => item!["expected"]!["errors"]!.AsArray());
        var definitions = Contracts.Read("fixtures/definitions/rules.json")["cases"]!.AsArray()
            .SelectMany(item => item!["errors"]!.AsArray());
        var covered = evaluation.Concat(definitions).Select(error => (string)error!["code"]!).ToHashSet();

        Assert.Equal([], Codes(typeof(AnswerErrors)).Concat(Codes(typeof(DefinitionErrors)))
            .Except(TestedInCode).Except(covered));
    }

    [Fact]
    public void Every_type_and_operator_has_a_fixture()
    {
        var items = Contracts.List("fixtures/evaluation")
            .SelectMany(path => Flatten(Contracts.Read(path)["definition"].As<FormDefinition>().Item))
            .ToList();

        Assert.Equal([], Enum.GetValues<ItemType>().Except(items.Select(item => item.Type)));
        Assert.Equal([], Enum.GetValues<Operator>()
            .Except(items.SelectMany(item => item.EnableWhen ?? []).Select(condition => condition.Operator)));
    }

    private static IEnumerable<string> Codes(Type type) => type
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (string)field.GetRawConstantValue()!);

    private static IEnumerable<FormItem> Flatten(IEnumerable<FormItem> items) =>
        items.SelectMany(item => Flatten(item.Item ?? []).Prepend(item));
}
