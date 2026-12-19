using System.Runtime.InteropServices;

namespace robeem.Agent.Sync;

/// <summary>
/// Signs in to a share with the Windows network-connection API (<c>WNetAddConnection2</c>), without a drive letter: the connection lives in the
/// service's own logon session, which is where the folder is then opened. It is ended again after each round, so a changed password is used at
/// the next one.
/// </summary>
public sealed class WindowsShareConnector : IShareConnector
{
    private const int ResourceTypeDisk = 1;
    private const int NoError = 0;
    private const int AccessDenied = 5;
    private const int BadNetPath = 53;
    private const int NetworkAccessDenied = 65;
    private const int BadNetName = 67;
    private const int InvalidPassword = 86;
    private const int NetworkUnreachable = 1231;
    private const int NoNetwork = 1222;
    private const int DuplicateConnection = 1219;
    private const int LogonFailure = 1326;
    private const int AccountRestriction = 1327;
    private const int AccountDisabled = 1331;
    private const int AccountLockedOut = 1909;
    private const int PasswordMustChange = 1907;

    /// <summary>Which of the outcomes a Windows error number is. Public so the mapping is tested without a share.</summary>
    public static ShareConnectOutcome Classify(int code) => code switch
    {
        NoError => ShareConnectOutcome.Connected,
        AccessDenied or NetworkAccessDenied or InvalidPassword or DuplicateConnection or LogonFailure or AccountRestriction
            or AccountDisabled or AccountLockedOut or PasswordMustChange => ShareConnectOutcome.AccessDenied,
        BadNetPath or BadNetName or NetworkUnreachable or NoNetwork => ShareConnectOutcome.NotFound,
        _ => ShareConnectOutcome.Failed,
    };

    public ShareConnectResult Connect(string shareRoot, ShareCredentials credentials)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ShareConnectResult(ShareConnectOutcome.Unsupported);
        }

        var resource = new NetResource { Type = ResourceTypeDisk, RemoteName = shareRoot };
        var code = WNetAddConnection2(ref resource, credentials.Password, credentials.UserName, 0);
        return new ShareConnectResult(Classify(code), code);
    }

    public void Disconnect(string shareRoot)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            WNetCancelConnection2(shareRoot, 0, false);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Nothing to end where the API does not exist.
        }
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WNetAddConnection2(ref NetResource resource, string? password, string? userName, int flags);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WNetCancelConnection2(string name, int flags, [MarshalAs(UnmanagedType.Bool)] bool force);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public int Scope;
        public int Type;
        public int DisplayType;
        public int Usage;
        public string? LocalName;
        public string? RemoteName;
        public string? Comment;
        public string? Provider;
    }
}
