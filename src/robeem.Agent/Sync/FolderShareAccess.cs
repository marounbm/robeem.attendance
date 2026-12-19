using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Sync;

/// <summary>
/// Opens the network share a watched folder lives on. A folder that has a sign-in in the agent's sealed configuration
/// (<see cref="ShareCredentialSet"/>) is signed in to for the length of a round; a folder with none is opened as the service itself, as
/// before. The sign-in comes from the platform and stays on this computer.
/// </summary>
public sealed class FolderShareAccess
{
    private readonly ShareCredentialSet _credentials;
    private readonly IShareConnector _connector;

    public FolderShareAccess(ShareCredentialSet credentials, IShareConnector connector)
    {
        _credentials = credentials;
        _connector = connector;
    }

    /// <summary>Signs in for one folder. Dispose the answer when the round is over; its <see cref="ShareSession.Failure"/> says why not.</summary>
    public ShareSession Open(string externalDeviceId, string path)
    {
        var credentials = _credentials.Find(externalDeviceId);
        if (credentials is null)
        {
            return ShareSession.Plain;
        }

        var root = ShareRoots.Of(path);
        if (root is null)
        {
            return ShareSession.Failed(new ShareFailure("Other", "This folder has a share sign-in in the agent's configuration, but its address is not a network share (\\\\server\\share\\folder)."));
        }

        var result = _connector.Connect(root, credentials);
        return result.Outcome switch
        {
            ShareConnectOutcome.Connected => new ShareSession(() => _connector.Disconnect(root), null, result.Code),
            ShareConnectOutcome.AccessDenied => ShareSession.Failed(new ShareFailure("FolderAccessDenied", "The share did not accept the user name and password in the agent's configuration, or the user may not open it."), result.Code),
            ShareConnectOutcome.NotFound => ShareSession.Failed(new ShareFailure("FolderNotFound", "The share was not found from this computer."), result.Code),
            ShareConnectOutcome.Unsupported => ShareSession.Failed(new ShareFailure("Other", "Signing in to a share with a user name and password works on Windows only."), result.Code),
            _ => ShareSession.Failed(new ShareFailure("Other", "The share could not be opened."), result.Code),
        };
    }
}
