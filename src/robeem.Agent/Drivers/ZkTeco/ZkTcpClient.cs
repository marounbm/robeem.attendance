using System.Net.Sockets;

namespace robeem.Agent.Drivers.ZkTeco;

/// <summary>
/// One TCP session with a ZKTeco machine: sends a command and reads the answer packets. Every wait is bounded, and whatever goes
/// wrong is a <see cref="DeviceReadException"/> with one of the codes the server understands.
/// </summary>
internal sealed class ZkTcpClient : IAsyncDisposable
{
    private readonly TimeSpan _timeout;
    private readonly TcpClient _tcp = new();
    private NetworkStream? _stream;
    private ushort _reply = 65534;

    public ZkTcpClient(TimeSpan timeout)
    {
        _timeout = timeout;
    }

    public ushort Session { get; set; }

    private NetworkStream Stream => _stream ?? throw new InvalidOperationException("Not connected.");

    public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        await GuardAsync(
            async token =>
            {
                await _tcp.ConnectAsync(host, port, token);
                _stream = _tcp.GetStream();
                return true;
            },
            cancellationToken);
    }

    /// <summary>Sends a command and reads the one packet that answers it.</summary>
    public async Task<ZkProtocol.Packet> CommandAsync(ushort command, byte[] payload, CancellationToken cancellationToken)
    {
        await SendAsync(command, payload, cancellationToken);
        return await ReadPacketAsync(cancellationToken);
    }

    public Task SendAsync(ushort command, byte[] payload, CancellationToken cancellationToken) =>
        GuardAsync(
            async token =>
            {
                _reply = (ushort)((_reply + 1) % 65536);
                var packet = ZkProtocol.Encode(command, Session, _reply, payload);
                await Stream.WriteAsync(packet, token);
                return true;
            },
            cancellationToken);

    public Task<ZkProtocol.Packet> ReadPacketAsync(CancellationToken cancellationToken) =>
        GuardAsync(
            async token =>
            {
                var prefix = new byte[ZkProtocol.PrefixLength];
                await Stream.ReadExactlyAsync(prefix, token);
                var length = ZkProtocol.FrameLength(prefix);
                var frame = new byte[length];
                await Stream.ReadExactlyAsync(frame, token);
                return ZkProtocol.Decode(frame);
            },
            cancellationToken);

    public ValueTask DisposeAsync()
    {
        _tcp.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<T> GuardAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            return await action(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DeviceReadException("Timeout", "The machine did not answer in time.");
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionRefused or SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.HostNotFound or SocketError.TryAgain)
        {
            throw new DeviceReadException("Refused", $"The machine could not be reached ({ex.SocketErrorCode}).", ex);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut)
        {
            throw new DeviceReadException("Timeout", "The machine did not answer in time.", ex);
        }
        catch (EndOfStreamException ex)
        {
            throw new DeviceReadException("Protocol", "The machine closed the connection.", ex);
        }
        catch (InvalidDataException ex)
        {
            throw new DeviceReadException("Protocol", ex.Message, ex);
        }
        catch (IOException ex)
        {
            throw new DeviceReadException("Other", "The connection to the machine failed.", ex);
        }
    }
}
