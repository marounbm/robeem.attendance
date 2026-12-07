using System.Buffers.Binary;
using System.Text;

namespace robeem.Agent.Drivers.ZkTeco;

/// <summary>
/// Reads a ZKTeco standalone terminal over its own TCP protocol (usually port 4370). It only reads: the machine's log is left as it was, so
/// the machine stays a second copy of everything the agent has sent.
/// </summary>
public sealed class ZkTecoDriver : IDeviceDriver
{
    public const string Key = "zkteco";

    /// <summary>The label a machine's punch state stands for; null for a state with no label the server reads.</summary>
    public static string? TypeOf(int state) => state switch
    {
        0 => "IN",
        1 => "OUT",
        2 => "BREAKOUT",
        3 => "BREAKIN",
        _ => null,
    };

    public async Task<DeviceReading> ReadAsync(DeviceTarget target, CancellationToken cancellationToken)
    {
        await using var client = new ZkTcpClient(target.Timeout);
        await client.ConnectAsync(target.Host, target.Port ?? ZkProtocol.DefaultPort, cancellationToken);
        var disabled = false;
        try
        {
            await OpenSessionAsync(client, target.CommKey, cancellationToken);
            var firmware = await ReadFirmwareAsync(client, cancellationToken);

            // The machine is told to stop taking punches for the moment the log is read, and always told to go on again.
            disabled = (await client.CommandAsync(ZkProtocol.CmdDisableDevice, new byte[4], cancellationToken)).Command == ZkProtocol.CmdAckOk;
            var dataset = await ReadDatasetAsync(client, cancellationToken);
            var punches = ZkProtocol.ParseAttendance(dataset)
                .Select(r => new DevicePunch(r.UserId, r.Time, TypeOf(r.State)))
                .Where(p => p.UserId.Length > 0)
                .ToList();
            return new DeviceReading(firmware, punches);
        }
        finally
        {
            await BestEffortAsync(client, disabled, cancellationToken);
        }
    }

    private static async Task OpenSessionAsync(ZkTcpClient client, int commKey, CancellationToken cancellationToken)
    {
        var answer = await client.CommandAsync(ZkProtocol.CmdConnect, [], cancellationToken);
        client.Session = answer.Session;
        if (answer.Command == ZkProtocol.CmdAckUnauth)
        {
            var proof = await client.CommandAsync(ZkProtocol.CmdAuth, ZkProtocol.CommKeyProof(commKey, client.Session), cancellationToken);
            if (proof.Command != ZkProtocol.CmdAckOk)
            {
                throw new DeviceReadException("Unauthorized", "The machine did not accept the communication key.");
            }
        }
        else if (answer.Command != ZkProtocol.CmdAckOk)
        {
            throw new DeviceReadException("Protocol", "The machine did not accept the connection.");
        }
    }

    private static async Task<string> ReadFirmwareAsync(ZkTcpClient client, CancellationToken cancellationToken)
    {
        var answer = await client.CommandAsync(ZkProtocol.CmdGetVersion, [], cancellationToken);
        return answer.Command == ZkProtocol.CmdAckOk ? AsciiText(answer.Payload) : string.Empty;
    }

    /// <summary>
    /// Asks for the attendance log and returns its data. A machine answers in one of three ways: the data at once; its size, then the
    /// data in chunks the agent asks for; or a preparation packet followed by the data. All three are read.
    /// </summary>
    private static async Task<byte[]> ReadDatasetAsync(ZkTcpClient client, CancellationToken cancellationToken)
    {
        var first = await client.CommandAsync(ZkProtocol.CmdDataWrite, ZkProtocol.AttendanceLogRequest, cancellationToken);
        switch (first.Command)
        {
            case ZkProtocol.CmdData:
                return first.Payload;

            case ZkProtocol.CmdPrepareData when first.Payload.Length >= 4:
                return await CollectAsync(client, (int)BinaryPrimitives.ReadUInt32LittleEndian(first.Payload), cancellationToken);

            case ZkProtocol.CmdAckOk when first.Payload.Length >= 5:
                return await ReadChunksAsync(client, (int)BinaryPrimitives.ReadUInt32LittleEndian(first.Payload.AsSpan(1, 4)), cancellationToken);

            default:
                throw new DeviceReadException("Protocol", "The machine would not give its attendance log.");
        }
    }

    private static async Task<byte[]> CollectAsync(ZkTcpClient client, int size, CancellationToken cancellationToken)
    {
        using var data = new MemoryStream(size);
        while (data.Length < size)
        {
            var packet = await client.ReadPacketAsync(cancellationToken);
            if (packet.Command == ZkProtocol.CmdData)
            {
                data.Write(packet.Payload);
            }
            else if (packet.Command == ZkProtocol.CmdAckOk)
            {
                break;
            }
            else if (packet.Command != ZkProtocol.CmdPrepareData)
            {
                throw new DeviceReadException("Protocol", "The machine sent something else than its log.");
            }
        }

        return data.ToArray();
    }

    private static async Task<byte[]> ReadChunksAsync(ZkTcpClient client, int size, CancellationToken cancellationToken)
    {
        var result = new byte[size];
        var position = 0;
        while (position < size)
        {
            var wanted = Math.Min(ZkProtocol.MaxChunk, size - position);
            var request = new byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(0, 4), (uint)position);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4, 4), (uint)wanted);
            await client.SendAsync(ZkProtocol.CmdDataReady, request, cancellationToken);

            var chunk = await CollectChunkAsync(client, wanted, cancellationToken);
            chunk.CopyTo(result.AsSpan(position));
            position += chunk.Length;
        }

        return result;
    }

    private static async Task<byte[]> CollectChunkAsync(ZkTcpClient client, int wanted, CancellationToken cancellationToken)
    {
        using var chunk = new MemoryStream(wanted);
        while (chunk.Length < wanted)
        {
            var packet = await client.ReadPacketAsync(cancellationToken);
            if (packet.Command == ZkProtocol.CmdData)
            {
                // Some machines put an 8-byte sub-header in front of a chunk's data.
                chunk.Write(packet.Payload.Length == wanted + 8 ? packet.Payload.AsSpan(8) : packet.Payload);
            }
            else if (packet.Command == ZkProtocol.CmdAckOk)
            {
                break;
            }
            else if (packet.Command != ZkProtocol.CmdPrepareData)
            {
                throw new DeviceReadException("Protocol", "The machine sent something else than its log.");
            }
        }

        if (chunk.Length != wanted)
        {
            throw new DeviceReadException("Protocol", "The machine gave less of its log than it said it had.");
        }

        return chunk.ToArray();
    }

    // Whatever happens here is not the read's business: the log was read or it was not.
    private static async Task BestEffortAsync(ZkTcpClient client, bool disabled, CancellationToken cancellationToken)
    {
        try
        {
            await client.CommandAsync(ZkProtocol.CmdFreeData, [], cancellationToken);
            if (disabled)
            {
                await client.CommandAsync(ZkProtocol.CmdEnableDevice, [], cancellationToken);
            }

            await client.SendAsync(ZkProtocol.CmdExit, [], cancellationToken);
        }
        catch (Exception ex) when (ex is DeviceReadException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            // The machine may already have closed the session.
        }
    }

    private static string AsciiText(byte[] bytes)
    {
        var end = Array.IndexOf(bytes, (byte)0);
        return Encoding.ASCII.GetString(bytes, 0, end < 0 ? bytes.Length : end).Trim();
    }
}
