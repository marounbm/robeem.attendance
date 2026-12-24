namespace robeem.Web.ApiClients;

/// <summary>
/// What asking for an agent's package came to: the file, or the reason the server would not make it. The file is either <see cref="Content"/>
/// (held whole) or <see cref="Stream"/> (read from the server while it is sent on, so the browser starts receiving at once); a result with a
/// stream owns the server's response and is disposed when the response to the browser has been sent.
/// </summary>
public sealed record AgentPackageResult(byte[]? Content, string FileName, string? Problem) : IDisposable
{
    private readonly IDisposable? _owner;

    public AgentPackageResult(Stream stream, string fileName, long? length, IDisposable owner)
        : this(null, fileName, null)
    {
        Stream = stream;
        Length = length;
        _owner = owner;
    }

    public Stream? Stream { get; }

    public long? Length { get; }

    public bool Succeeded => Content is not null || Stream is not null;

    public void Dispose() => _owner?.Dispose();
}
