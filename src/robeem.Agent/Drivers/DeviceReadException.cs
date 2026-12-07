using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Drivers;

/// <summary>
/// A machine could not be read. The code is one of <see cref="AgentProtocol.ErrorCodes"/>: it is all the server is told. The message is for
/// this computer's log and status page only, and never holds a key.
/// </summary>
public sealed class DeviceReadException : Exception
{
    public DeviceReadException(string code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
    }

    public string Code { get; }
}
