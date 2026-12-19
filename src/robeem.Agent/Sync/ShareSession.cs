namespace robeem.Agent.Sync;

/// <summary>A sign-in that lasts one round. Disposing it ends the connection it made, if any.</summary>
public sealed class ShareSession : IDisposable
{
    private readonly Action? _end;

    internal ShareSession(Action? end, ShareFailure? failure, int osCode = 0)
    {
        _end = end;
        Failure = failure;
        OsCode = osCode;
    }

    /// <summary>Gets a session that signed in to nothing: the folder is opened as the service is.</summary>
    public static ShareSession Plain => new(null, null);

    /// <summary>Gets why the share could not be opened; null when the folder may be read.</summary>
    public ShareFailure? Failure { get; }

    /// <summary>Gets the operating system's error number, for the log only (never the password).</summary>
    public int OsCode { get; }

    public void Dispose() => _end?.Invoke();

    internal static ShareSession Failed(ShareFailure failure, int osCode = 0) => new(null, failure, osCode);
}
