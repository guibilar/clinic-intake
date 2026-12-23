namespace ClinicIntake.FormEngine;

/// <summary>A rule that an answer breaks. The TypeScript engine has the same codes.</summary>
public sealed record AnswerError(string Code, string LinkId);

/// <summary>A rule that a definition breaks. The item is null when the problem is the form itself.</summary>
public sealed record DefinitionError(string Code, string? LinkId);

public static class AnswerErrors
{
    public const string AboveMaximum = "answer.above_maximum";
    public const string BelowMinimum = "answer.below_minimum";
    public const string Disabled = "answer.disabled";
    public const string DuplicateItem = "answer.duplicate_item";
    public const string DuplicateOption = "answer.duplicate_option";
    public const string InFuture = "answer.in_future";
    public const string InvalidCode = "answer.invalid_code";
    public const string InvalidDate = "answer.invalid_date";
    public const string NotAllowed = "answer.not_allowed";
    public const string NumberTooLarge = "answer.number_too_large";
    public const string Required = "answer.required";
    public const string TooLong = "answer.too_long";
    public const string TooMany = "answer.too_many";
    public const string TooManyDecimals = "answer.too_many_decimals";
    public const string UnknownItem = "answer.unknown_item";
    public const string UnknownOption = "answer.unknown_option";
    public const string WrongType = "answer.wrong_type";
}

public static class DefinitionErrors
{
    public const string AutofillNotAllowed = "autofill.not_allowed";
    public const string ConditionBehaviorMissing = "condition.behavior_missing";
    public const string ConditionNotEarlier = "condition.not_earlier";
    public const string ConditionOperatorNotAllowed = "condition.operator_not_allowed";
    public const string ConditionTooMany = "condition.too_many";
    public const string ConditionUnknownOption = "condition.unknown_option";
    public const string ConditionUnknownQuestion = "condition.unknown_question";
    public const string ConditionWrongType = "condition.wrong_type";
    public const string FlagNotAllowed = "flag.not_allowed";
    public const string ChildrenNotAllowed = "item.children_not_allowed";
    public const string DuplicateLinkId = "item.duplicate_link_id";
    public const string EmptySection = "item.empty_section";
    public const string RepeatsNotAllowed = "item.repeats_not_allowed";
    public const string RequiredNotAllowed = "item.required_not_allowed";
    public const string TopLevelNotSection = "item.top_level_not_section";
    public const string LimitDuplicate = "limit.duplicate";
    public const string LimitInconsistent = "limit.inconsistent";
    public const string LimitNotAllowed = "limit.not_allowed";
    public const string LimitWrongType = "limit.wrong_type";
    public const string LookupNotAllowed = "lookup.not_allowed";
    public const string LookupRequired = "lookup.required";
    public const string NoQuestions = "definition.no_questions";
    public const string Shape = "definition.shape";
    public const string TooDeep = "definition.too_deep";
    public const string TooLarge = "definition.too_large";
    public const string TooManyItems = "definition.too_many_items";
    public const string OptionDuplicate = "option.duplicate";
    public const string OptionMissing = "option.missing";
    public const string OptionNotAllowed = "option.not_allowed";
    public const string OptionTooMany = "option.too_many";
}
