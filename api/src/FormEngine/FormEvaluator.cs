using System.Globalization;

namespace ClinicIntake.FormEngine;

/// <summary>A draft can be incomplete. A submission needs an answer to each required question that is enabled.</summary>
public enum EvaluationMode
{
    Draft,
    Submit,
}

/// <param name="Enabled">The linkIds of all enabled items, in form order.</param>
/// <param name="Errors">Structure errors first, then at most one error for each question, in form order.</param>
/// <param name="Flags">What a clinician must notice. Empty for a draft and for answers with errors.</param>
public sealed record Evaluation(
    IReadOnlyList<string> Enabled, IReadOnlyList<AnswerError> Errors, IReadOnlyList<Flag> Flags);

public sealed record Flag(string LinkId, string Severity, string Message);

/// <summary>
/// Finds the enabled items, the errors, and the flags of a set of answers. The rules are in
/// <c>docs/04-form-definition.md</c>, and the TypeScript engine must give the same result.
/// </summary>
public sealed class FormEvaluator
{
    private readonly EvaluationMode _mode;
    private readonly Value _today;
    private readonly List<string> _enabled = [];
    private readonly List<AnswerError> _errors = [];
    private readonly List<Flag> _flags = [];
    private readonly Dictionary<string, IReadOnlyList<Answer>> _given = [];

    /// <summary>The readable answers of each enabled question so far. A disabled question has none.</summary>
    private readonly Dictionary<string, List<Value>> _known = [];

    private FormEvaluator(EvaluationMode mode, DateOnly today)
    {
        _mode = mode;
        _today = new Value(ValueKind.Date, Text: today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <param name="definition">A definition that <see cref="FormDefinitionReader"/> accepted.</param>
    /// <param name="answers">What the patient sent.</param>
    /// <param name="mode">Whether answers can still be missing.</param>
    /// <param name="today">The last day that is not in the future.</param>
    public static Evaluation Evaluate(
        FormDefinition definition, IReadOnlyList<ResponseItem> answers, EvaluationMode mode, DateOnly today)
    {
        var evaluator = new FormEvaluator(mode, today);
        evaluator.ReadStructure(definition.Item, answers, seen: []);
        foreach (var item in definition.Item)
        {
            evaluator.Visit(item, parentEnabled: true);
        }
        var raisesFlags = mode == EvaluationMode.Submit && evaluator._errors.Count == 0;
        return new Evaluation(evaluator._enabled, evaluator._errors, raisesFlags ? evaluator._flags : []);
    }

    /// <summary>Matches the answers with the structure of the form.</summary>
    private void ReadStructure(
        IReadOnlyList<FormItem> allowed, IReadOnlyList<ResponseItem> given, HashSet<string> seen)
    {
        foreach (var response in given)
        {
            var linkId = response.LinkId;
            var item = allowed.FirstOrDefault(candidate => candidate.LinkId == linkId);
            if (item is null)
            {
                AddError(AnswerErrors.UnknownItem, linkId);
                continue;
            }
            if (!seen.Add(linkId))
            {
                AddError(AnswerErrors.DuplicateItem, linkId);
                continue;
            }

            var isQuestion = Value.KindOf(item.Type) is not null;
            var isSection = item.Type == ItemType.Group;
            if ((response.Answer is { Count: > 0 } && !isQuestion) || (response.Item is { Count: > 0 } && !isSection))
            {
                AddError(AnswerErrors.NotAllowed, linkId);
            }
            if (isQuestion)
            {
                _given[linkId] = response.Answer ?? [];
            }
            if (isSection)
            {
                ReadStructure(item.Item ?? [], response.Item ?? [], seen);
            }
        }
    }

    private void Visit(FormItem item, bool parentEnabled)
    {
        var isEnabled = parentEnabled && ConditionsHold(item);
        if (isEnabled)
        {
            _enabled.Add(item.LinkId);
        }
        if (Value.KindOf(item.Type) is not null)
        {
            var given = _given.GetValueOrDefault(item.LinkId) ?? [];
            if (isEnabled)
            {
                ReadAnswers(item, given);
            }
            else if (given.Count > 0)
            {
                AddError(AnswerErrors.Disabled, item.LinkId);
            }
        }
        foreach (var child in item.Item ?? [])
        {
            Visit(child, isEnabled);
        }
    }

    private bool ConditionsHold(FormItem item)
    {
        if (item.EnableWhen is not { Count: > 0 } conditions)
        {
            return true;
        }
        return item.EnableBehavior == EnableBehavior.Any ? conditions.Any(Holds) : conditions.All(Holds);

        bool Holds(Condition condition) =>
            Value.Only(condition) is { } expected
            && Compare(condition.Operator, expected, _known.GetValueOrDefault(condition.Question) ?? []);
    }

    private static bool Compare(Operator @operator, Value expected, List<Value> answers) => @operator switch
    {
        Operator.Exists => answers.Count > 0 == expected.Flag,
        Operator.Equal => answers.Contains(expected),
        // As in FHIR R4: true when no answer is equal, so also when there is no answer.
        Operator.NotEqual => !answers.Contains(expected),
        Operator.Greater => answers.Any(answer => answer.CompareTo(expected) > 0),
        Operator.Less => answers.Any(answer => answer.CompareTo(expected) < 0),
        Operator.GreaterOrEqual => answers.Any(answer => answer.CompareTo(expected) >= 0),
        Operator.LessOrEqual => answers.Any(answer => answer.CompareTo(expected) <= 0),
        _ => throw new ArgumentOutOfRangeException(nameof(@operator)),
    };

    private void ReadAnswers(FormItem item, IReadOnlyList<Answer> given)
    {
        var readable = new List<Value>();
        var error = given.Count > 1 && item.Repeats != true ? AnswerErrors.TooMany : null;
        foreach (var answer in given)
        {
            if (Value.Only(answer) is not { } value || !Value.Accepts(item.Type, value.Kind))
            {
                error ??= AnswerErrors.WrongType;
            }
            else if (value.UnreadableReason() is { } reason)
            {
                error ??= reason;
            }
            else if (!value.IsBlank)
            {
                readable.Add(value);
                error ??= BrokenLimit(item, answer, value);
            }
        }
        if (readable.Distinct().Count() < readable.Count)
        {
            error ??= AnswerErrors.DuplicateOption;
        }
        if (_mode == EvaluationMode.Submit && item.Required == true && readable.Count == 0)
        {
            error ??= AnswerErrors.Required;
        }

        _known[item.LinkId] = readable;
        if (error is not null)
        {
            AddError(error, item.LinkId);
        }
        _flags.AddRange(item.FlagRules()
            .Where(rule => Compare(rule.Operator, rule.Expected, readable))
            .Select(rule => new Flag(item.LinkId, rule.Severity, rule.Message)));
    }

    private string? BrokenLimit(FormItem item, Answer answer, Value value)
    {
        switch (value.Kind)
        {
            case ValueKind.Text:
                return value.Text.Length > item.MaxLength ? AnswerErrors.TooLong : null;
            case ValueKind.Coding when item.Type == ItemType.OpenChoice:
                return LookupSource.IsResult(answer.ValueCoding!) ? null : AnswerErrors.InvalidCode;
            case ValueKind.Coding:
                return item.AnswerOption?.Any(option => Value.Of(option.ValueCoding) == value) == true
                    ? null
                    : AnswerErrors.UnknownOption;
            case ValueKind.Decimal when value.HasTooManyDecimals:
                return AnswerErrors.TooManyDecimals;
        }
        foreach (var extension in item.Limits())
        {
            if (extension.Url == ItemRules.NotInFutureUrl)
            {
                if (value.CompareTo(_today) > 0)
                {
                    return AnswerErrors.InFuture;
                }
                continue;
            }
            var order = value.CompareTo(Value.Only(extension)!.Value);
            if (extension.Url == ItemRules.MinValueUrl && order < 0)
            {
                return AnswerErrors.BelowMinimum;
            }
            if (extension.Url == ItemRules.MaxValueUrl && order > 0)
            {
                return AnswerErrors.AboveMaximum;
            }
        }
        return null;
    }

    private void AddError(string code, string linkId) => _errors.Add(new AnswerError(code, linkId));
}
