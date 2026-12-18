namespace robeem.DataModel;

/// <summary>How a condition compares a fact with its value. Stored as its name.</summary>
public enum RuleOperator
{
    Equals,
    NotEquals,
    LessThan,
    LessOrEqual,
    GreaterThan,
    GreaterOrEqual,
}
