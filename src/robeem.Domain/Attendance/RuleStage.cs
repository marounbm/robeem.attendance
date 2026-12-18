namespace robeem.DataModel;

/// <summary>When in the calculation a rule is looked at. Stored as its name.</summary>
public enum RuleStage
{
    /// <summary>While the punches are read: whether a gap between a check-out and a check-in is the break.</summary>
    Interpretation,

    /// <summary>After the day is calculated: whether a finding becomes an exception.</summary>
    Exception,
}
