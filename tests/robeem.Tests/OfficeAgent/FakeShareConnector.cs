using robeem.Agent.Sync;

namespace robeem.Tests.OfficeAgent;

/// <summary>Records the sign-ins instead of making them, and answers as told.</summary>
internal sealed class FakeShareConnector : IShareConnector
{
    private readonly ShareConnectOutcome _outcome;
    private readonly int _code;

    public FakeShareConnector(ShareConnectOutcome outcome, int code = 0)
    {
        _outcome = outcome;
        _code = code;
    }

    public List<(string Root, string UserName, string Password)> Connected { get; } = [];

    public List<string> Disconnected { get; } = [];

    public ShareConnectResult Connect(string shareRoot, ShareCredentials credentials)
    {
        if (_outcome == ShareConnectOutcome.Connected)
        {
            Connected.Add((shareRoot, credentials.UserName, credentials.Password));
        }

        return new ShareConnectResult(_outcome, _code);
    }

    public void Disconnect(string shareRoot) => Disconnected.Add(shareRoot);
}
