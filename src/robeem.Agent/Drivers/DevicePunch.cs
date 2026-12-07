namespace robeem.Agent.Drivers;

/// <summary>
/// One punch, as any machine reports it: whose, when (the machine's own clock, no offset) and, when the machine labels it, what kind
/// (<c>IN</c>, <c>OUT</c>, <c>BREAKOUT</c>, <c>BREAKIN</c>). Nothing biometric is ever in it.
/// </summary>
public sealed record DevicePunch(string UserId, DateTime Time, string? Type)
{
    /// <summary>An id that is the same every time the same punch is read, so a punch read again is recognised.</summary>
    public string TransactionId => $"{UserId}-{Time:yyyyMMddHHmmss}-{Type ?? "-"}";
}
