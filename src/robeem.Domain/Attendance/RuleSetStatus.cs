namespace robeem.DataModel;

/// <summary>Where an attendance rule set stands. A published set is never edited; a change is a new draft, then a new published set. Stored as its name.</summary>
public enum RuleSetStatus
{
    Draft,
    Published,
    Retired,
}
