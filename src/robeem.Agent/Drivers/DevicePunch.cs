namespace robeem.Agent.Drivers;

/// <summary>
/// One punch, as any machine reports it: whose, when (the machine's own clock, no offset) and, when the machine labels it, what kind
/// (<c>IN</c>, <c>OUT</c>, <c>BREAKOUT</c>, <c>BREAKIN</c>). Nothing biometric is ever in it.
/// </summary>
/// <param name="UserId">The employee's id on the machine.</param>
/// <param name="Time">When the machine says the punch happened (it keeps whole seconds).</param>
/// <param name="Type">The label the machine gave the punch; null when it gave none.</param>
/// <param name="Occurrence">
/// Which of the identical punches (same user, second and type) this one is, in the order of the machine's log: 1 for the first. A person who
/// punches twice in one second makes two punches, and both are sent, so the second one has an id of its own. Set by the agent, never by a driver.
/// </param>
public sealed record DevicePunch(string UserId, DateTime Time, string? Type, int Occurrence = 1)
{
    /// <summary>
    /// An id that is the same every time the same punch is read, so a punch read again is recognised. The first of several identical punches
    /// has the id every punch always had; the next ones add <c>#2</c>, <c>#3</c>, so none is mistaken for another.
    /// </summary>
    public string TransactionId => $"{UserId}-{Time:yyyyMMddHHmmss}-{Type ?? "-"}{(Occurrence > 1 ? $"#{Occurrence}" : string.Empty)}";
}
