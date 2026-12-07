using System.Buffers.Binary;
using System.Text;

namespace robeem.Agent.Drivers.ZkTeco;

/// <summary>
/// The byte-level parts of the ZKTeco standalone protocol over TCP: packet framing, the checksum, the device's own time encoding, the
/// comm-key proof and the attendance record. Pure functions, so every one of them is tested against fixed bytes.
/// </summary>
public static class ZkProtocol
{
    public const int DefaultPort = 4370;

    public const int PrefixLength = 8;

    public const int FrameHeaderLength = 8;

    public const int MaxChunk = 65472;

    public const int AttendanceRecordSize = 40;

    public const int DatasetPrefixSize = 4;

    // Commands and replies (the ones the agent uses).
    public const ushort CmdConnect = 1000;

    public const ushort CmdExit = 1001;

    public const ushort CmdEnableDevice = 1002;

    public const ushort CmdDisableDevice = 1003;

    public const ushort CmdGetVersion = 1100;

    public const ushort CmdAuth = 1102;

    public const ushort CmdPrepareData = 1500;

    public const ushort CmdData = 1501;

    public const ushort CmdFreeData = 1502;

    public const ushort CmdDataWrite = 1503;

    public const ushort CmdDataReady = 1504;

    public const ushort CmdAckOk = 2000;

    public const ushort CmdAckError = 2001;

    public const ushort CmdAckUnauth = 2005;

    /// <summary>The first four bytes of every packet, both ways.</summary>
    public static readonly byte[] Magic = [0x50, 0x50, 0x82, 0x7D];

    /// <summary>The request that asks for the attendance log, as the device's own protocol words it.</summary>
    public static readonly byte[] AttendanceLogRequest = [0x01, 0x0D, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    /// <summary>Wraps a command in the TCP prefix and the 8-byte frame header, with its checksum.</summary>
    public static byte[] Encode(ushort command, ushort session, ushort reply, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[FrameHeaderLength + payload.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(0, 2), command);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), session);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), reply);
        payload.CopyTo(frame.AsSpan(FrameHeaderLength));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2, 2), Checksum(frame));

        var packet = new byte[PrefixLength + frame.Length];
        Magic.CopyTo(packet, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), checked((ushort)frame.Length));
        frame.CopyTo(packet, PrefixLength);
        return packet;
    }

    /// <summary>
    /// The frame's checksum, as the libraries that talk to real machines (pyzk, node-zklib) compute it: the sum of the 16-bit little-endian
    /// words (a trailing odd byte on its own), taken with the checksum field itself as zero and reduced by 65535 while it is above that,
    /// then subtracted from 65534. (A plain one's complement would be one more; machines and the simulator accept either.)
    /// </summary>
    public static ushort Checksum(ReadOnlySpan<byte> frame)
    {
        long sum = 0;
        for (var i = 0; i + 1 < frame.Length; i += 2)
        {
            sum += i == 2 ? 0 : BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(i, 2));
        }

        if (frame.Length % 2 == 1)
        {
            sum += frame[^1];
        }

        while (sum > ushort.MaxValue)
        {
            sum -= ushort.MaxValue;
        }

        var checksum = ushort.MaxValue - 1 - sum;
        return (ushort)(checksum < 0 ? checksum + ushort.MaxValue : checksum);
    }

    /// <summary>Reads a packet's frame (the bytes after the 8-byte prefix). Whether the checksum is right is not checked: devices differ by one.</summary>
    public static Packet Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < FrameHeaderLength)
        {
            throw new InvalidDataException("A packet shorter than its header.");
        }

        return new Packet(
            BinaryPrimitives.ReadUInt16LittleEndian(frame[..2]),
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(6, 2)),
            frame[FrameHeaderLength..].ToArray());
    }

    /// <summary>The length of the frame that follows a prefix, or an error when the prefix is not a ZKTeco one.</summary>
    public static int FrameLength(ReadOnlySpan<byte> prefix)
    {
        if (prefix.Length < PrefixLength || !prefix[..4].SequenceEqual(Magic))
        {
            throw new InvalidDataException("Not a ZKTeco packet.");
        }

        return BinaryPrimitives.ReadUInt16LittleEndian(prefix.Slice(4, 2));
    }

    /// <summary>
    /// The device's time: not Unix time but a year of 12 months of 31 days, from 2000.
    /// </summary>
    public static DateTime DecodeTime(uint value)
    {
        var seconds = (int)(value % 60);
        var rest = value / 60;
        var minutes = (int)(rest % 60);
        rest /= 60;
        var hours = (int)(rest % 24);
        rest /= 24;
        var day = (int)(rest % 31) + 1;
        rest /= 31;
        var month = (int)(rest % 12) + 1;
        var year = (int)(rest / 12) + 2000;
        try
        {
            return new DateTime(year, month, day, hours, minutes, seconds, DateTimeKind.Unspecified);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("A time the device could not have written.");
        }
    }

    public static uint EncodeTime(DateTime time) =>
        (uint)((((((time.Year - 2000) * 12) + (time.Month - 1)) * 31) + (time.Day - 1)) * 86400L)
        + (uint)((((time.Hour * 60) + time.Minute) * 60) + time.Second);

    /// <summary>
    /// What a device that has a comm key (a password) wants to see after <c>CMD_CONNECT</c> answered unauthorised: the key and the
    /// session id, scrambled the way the device does.
    /// </summary>
    public static byte[] CommKeyProof(int commKey, ushort session, byte ticks = 50)
    {
        uint reversed = 0;
        var source = (uint)commKey;
        for (var i = 0; i < 32; i++)
        {
            if ((source & (1u << i)) != 0)
            {
                reversed |= 1u << (31 - i);
            }
        }

        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, unchecked(reversed + session));
        byte[] zkso = [0x5A, 0x4B, 0x53, 0x4F];
        for (var i = 0; i < 4; i++)
        {
            bytes[i] ^= zkso[i];
        }

        // The two 16-bit halves swap places, then the tick value is mixed in.
        return [(byte)(bytes[2] ^ ticks), (byte)(bytes[3] ^ ticks), ticks, (byte)(bytes[1] ^ ticks)];
    }

    /// <summary>
    /// Reads the data of an attendance-log answer: a 4-byte count of the bytes that follow, then 40-byte records
    /// (<c>uid u16, user id 24 ASCII, verify u8, time u32, state u8</c>, the rest padding). Only the user id, the time and the state are read: nothing
    /// else of a record leaves the machine.
    /// </summary>
    public static IReadOnlyList<AttendanceRecord> ParseAttendance(ReadOnlySpan<byte> dataset)
    {
        if (dataset.Length < DatasetPrefixSize)
        {
            throw new InvalidDataException("An attendance answer shorter than its length prefix.");
        }

        var declared = (int)BinaryPrimitives.ReadUInt32LittleEndian(dataset[..DatasetPrefixSize]);
        var body = dataset[DatasetPrefixSize..];
        if (declared < 0 || declared > body.Length || declared % AttendanceRecordSize != 0)
        {
            throw new InvalidDataException("An attendance answer whose length is not a whole number of records.");
        }

        var records = new List<AttendanceRecord>(declared / AttendanceRecordSize);
        for (var offset = 0; offset < declared; offset += AttendanceRecordSize)
        {
            var record = body.Slice(offset, AttendanceRecordSize);
            var idBytes = record.Slice(2, 24);
            var end = idBytes.IndexOf((byte)0);
            var userId = Encoding.ASCII.GetString(end < 0 ? idBytes : idBytes[..end]).Trim();
            records.Add(new AttendanceRecord(userId, DecodeTime(BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(27, 4))), record[31]));
        }

        return records;
    }

    /// <summary>One packet: the command, the session and reply ids the device echoes, and the data.</summary>
    public sealed record Packet(ushort Command, ushort Session, ushort Reply, byte[] Payload);

    /// <summary>One punch as the device holds it: the user's id, when, and the state the machine was in (check-in, check-out, ...).</summary>
    public sealed record AttendanceRecord(string UserId, DateTime Time, int State);
}
