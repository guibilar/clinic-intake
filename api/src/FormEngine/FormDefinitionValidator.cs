namespace ClinicIntake.FormEngine;

/// <summary>Checks the rules between items, for a definition that already has the right shape.</summary>
internal sealed class FormDefinitionValidator
{
    private const int MaxItems = 300;
    private const int MaxDepth = 4;
    private const int MaxOptions = 100;
    private const int MaxConditions = 10;

    private readonly List<DefinitionError> _errors = [];
    private readonly Dictionary<string, FormItem> _questions = [];
    private readonly HashSet<string> _earlier = [];
    private readonly HashSet<string> _seen = [];

    public static IReadOnlyList<DefinitionError> Validate(FormDefinition definition)
    {
        var validator = new FormDefinitionValidator();
        var items = Flatten(definition.Item).ToList();
        if (items.Count > MaxItems)
        {
            // Stop here: the limit exists to bound the work.
            return [new DefinitionError(DefinitionErrors.TooManyItems, null)];
        }
        foreach (var question in items.Where(item => Value.KindOf(item.Type) is not null))
        {
            validator._questions.TryAdd(question.LinkId, question);
        }
        if (validator._questions.Count == 0)
        {
            validator.Add(DefinitionErrors.NoQuestions, null);
        }
        foreach (var item in definition.Item)
        {
            validator.Check(item.Type != ItemType.Group, DefinitionErrors.TopLevelNotSection, item);
            validator.Visit(item, depth: 1);
        }
        return validator._errors;
    }

    /// <summary>All items in document order.</summary>
    public static IEnumerable<FormItem> Flatten(IEnumerable<FormItem> items) =>
        items.SelectMany(item => Flatten(item.Item ?? []).Prepend(item));

    private void Visit(FormItem item, int depth)
    {
        var kind = Value.KindOf(item.Type);
        Check(!_seen.Add(item.LinkId), DefinitionErrors.DuplicateLinkId, item);
        Check(depth > MaxDepth, DefinitionErrors.TooDeep, item);
        Check(item is { Type: ItemType.Group, Item: null }, DefinitionErrors.EmptySection, item);
        Check(item is { Type: not ItemType.Group, Item: not null }, DefinitionErrors.ChildrenNotAllowed, item);
        // FHIR rule que-6: a display item cannot have these fields, not even with the value false.
        var isDisplay = item.Type == ItemType.Display;
        Check((item.Required == true && kind is null) || (item.Required is not null && isDisplay),
            DefinitionErrors.RequiredNotAllowed, item);
        Check((item.Repeats == true && item.Type is not (ItemType.Choice or ItemType.OpenChoice))
            || (item.Repeats is not null && isDisplay),
            DefinitionErrors.RepeatsNotAllowed, item);
        CheckOptions(item);
        CheckLookup(item);
        CheckAutofill(item);
        CheckLimits(item, kind);
        CheckConditions(item);
        CheckFlags(item, kind);

        if (kind is not null)
        {
            _earlier.Add(item.LinkId);
        }
        foreach (var child in item.Item ?? [])
        {
            Visit(child, depth + 1);
        }
    }

    private void CheckOptions(FormItem item)
    {
        var options = item.AnswerOption ?? [];
        Check(item.Type == ItemType.Choice && options.Count == 0, DefinitionErrors.OptionMissing, item);
        Check(item.Type != ItemType.Choice && options.Count > 0, DefinitionErrors.OptionNotAllowed, item);
        Check(options.Count > MaxOptions, DefinitionErrors.OptionTooMany, item);
        Check(options.Select(option => Value.Of(option.ValueCoding)).Distinct().Count() < options.Count,
            DefinitionErrors.OptionDuplicate, item);
    }

    private void CheckLookup(FormItem item)
    {
        var sources = item.Extension?.Count(extension => extension.Url == ItemRules.LookupSourceUrl) ?? 0;
        var isSearch = item.Type == ItemType.OpenChoice;
        Check(isSearch && sources != 1, DefinitionErrors.LookupRequired, item);
        Check(!isSearch && sources > 0, DefinitionErrors.LookupNotAllowed, item);
    }

    private void CheckAutofill(FormItem item)
    {
        var count = item.Extension?.Count(extension => extension.Url == ItemRules.AutofillUrl) ?? 0;
        Check(count > (item.Type == ItemType.Date ? 1 : 0), DefinitionErrors.AutofillNotAllowed, item);
    }

    private void CheckLimits(FormItem item, ValueKind? kind)
    {
        var limits = item.Limits().ToList();
        var values = limits.Where(limit => limit.Url != ItemRules.NotInFutureUrl)
            .Select(limit => (limit.Url, Value: Value.Only(limit)!.Value)).ToList();
        var hasRange = kind is ValueKind.Integer or ValueKind.Decimal or ValueKind.Date;
        if ((limits.Count > 0 && !hasRange) || (limits.Count > values.Count && kind != ValueKind.Date)
            || (item.MaxLength is not null && !Value.Accepts(item.Type, ValueKind.Text)))
        {
            Add(DefinitionErrors.LimitNotAllowed, item);
        }
        else if (values.Any(limit => limit.Value.Kind != kind || !IsUsable(limit.Value)))
        {
            Add(DefinitionErrors.LimitWrongType, item);
        }
        else if (limits.DistinctBy(limit => limit.Url).Count() < limits.Count)
        {
            Add(DefinitionErrors.LimitDuplicate, item);
        }
        else if (values.Count == 2)
        {
            var minimum = values.Single(limit => limit.Url == ItemRules.MinValueUrl).Value;
            var maximum = values.Single(limit => limit.Url == ItemRules.MaxValueUrl).Value;
            Check(minimum.CompareTo(maximum) > 0, DefinitionErrors.LimitInconsistent, item);
        }
    }

    private void CheckConditions(FormItem item)
    {
        var conditions = item.EnableWhen ?? [];
        Check(conditions.Count > MaxConditions, DefinitionErrors.ConditionTooMany, item);
        Check(conditions.Count > 1 && item.EnableBehavior is null, DefinitionErrors.ConditionBehaviorMissing, item);
        foreach (var condition in conditions)
        {
            if (!_questions.TryGetValue(condition.Question, out var question))
            {
                Add(DefinitionErrors.ConditionUnknownQuestion, item);
            }
            else if (!_earlier.Contains(condition.Question))
            {
                Add(DefinitionErrors.ConditionNotEarlier, item);
            }
            else
            {
                CheckComparison(item, question, condition.Operator, Value.Only(condition)!.Value);
            }
        }
    }

    private void CheckFlags(FormItem item, ValueKind? kind)
    {
        var rules = item.FlagRules().ToList();
        if (kind is null)
        {
            Check(rules.Count > 0, DefinitionErrors.FlagNotAllowed, item);
            return;
        }
        foreach (var rule in rules)
        {
            CheckComparison(item, item, rule.Operator, rule.Expected);
        }
    }

    /// <summary>Checks one comparison with the answers to <paramref name="question"/>.</summary>
    private void CheckComparison(FormItem item, FormItem question, Operator @operator, Value expected)
    {
        var kind = @operator == Operator.Exists ? ValueKind.Boolean : Value.KindOf(question.Type);
        var isOrder = @operator is not (Operator.Exists or Operator.Equal or Operator.NotEqual);
        if (expected.Kind != kind || !IsUsable(expected))
        {
            Add(DefinitionErrors.ConditionWrongType, item);
        }
        else if (question.Type == ItemType.OpenChoice && @operator != Operator.Exists)
        {
            // The same medication can be a code or any spelling, so a comparison would miss answers.
            Add(DefinitionErrors.ConditionOperatorNotAllowed, item);
        }
        else if (isOrder && kind is not (ValueKind.Integer or ValueKind.Decimal or ValueKind.Date))
        {
            Add(DefinitionErrors.ConditionOperatorNotAllowed, item);
        }
        else if (kind == ValueKind.Coding
            && question.AnswerOption?.Any(option => Value.Of(option.ValueCoding) == expected) != true)
        {
            Add(DefinitionErrors.ConditionUnknownOption, item);
        }
    }

    private static bool IsUsable(Value value) =>
        value.UnreadableReason() is null && !(value.Kind == ValueKind.Decimal && value.HasTooManyDecimals);

    private void Check(bool isBroken, string code, FormItem item)
    {
        if (isBroken)
        {
            Add(code, item);
        }
    }

    private void Add(string code, FormItem? item) => _errors.Add(new DefinitionError(code, item?.LinkId));
}
