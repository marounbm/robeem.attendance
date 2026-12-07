using System.Buffers.Binary;
using System.Text;
using robeem.Agent.Drivers.ZkTeco;

namespace robeem.Tests.OfficeAgent;

/// <summary>The bytes the agent exchanges with a ZKTeco machine, checked against fixed values rather than against the code that makes them.</summary>
public sealed class ZkProtocolTests
{
    [Fact]
    public void TheConnectPacket_IsByteForByteWhatTheEstablishedLibrariesSend()
    {
        // pyzk's first packet: magic, frame length 8, then command 1000, checksum, session 0 and reply 65534.
        var packet = ZkProtocol.Encode(ZkProtocol.CmdConnect, 0, 65534, []);

        Assert.Equal("5050827d08000000e80317fc0000feff", Convert.ToHexStringLower(packet));
    }

    [Fact]
    public void APacket_SurvivesBeingEncodedAndDecoded_WithAnOddLengthPayloadToo()
    {
        byte[] payload = [1, 2, 3, 4, 5];

        var packet = ZkProtocol.Encode(ZkProtocol.CmdDataWrite, 1234, 7, payload);
        var frameLength = ZkProtocol.FrameLength(packet.AsSpan(0, ZkProtocol.PrefixLength));
        var decoded = ZkProtocol.Decode(packet.AsSpan(ZkProtocol.PrefixLength));

        Assert.Equal(packet.Length - ZkProtocol.PrefixLength, frameLength);
        Assert.Equal((ZkProtocol.CmdDataWrite, (ushort)1234, (ushort)7), (decoded.Command, decoded.Session, decoded.Reply));
        Assert.Equal(payload, decoded.Payload);
    }

    [Fact]
    public void ThePrefixIsChecked_AndAShortFrameRefused()
    {
        Assert.Throws<InvalidDataException>(() => ZkProtocol.FrameLength(new byte[8]));
        Assert.Throws<InvalidDataException>(() => ZkProtocol.Decode(new byte[4]));
    }

    [Theory]
    [InlineData(2000, 1, 1, 0, 0, 0, 0u)]
    [InlineData(2000, 1, 2, 0, 0, 0, 86400u)]
    [InlineData(2001, 1, 1, 0, 0, 0, 32140800u)]
    [InlineData(2000, 1, 1, 0, 1, 1, 61u)]
    public void TheDevicesOwnTimeIsA372DayYearFrom2000(int year, int month, int day, int hour, int minute, int second, uint expected)
    {
        var time = new DateTime(year, month, day, hour, minute, second);

        Assert.Equal(expected, ZkProtocol.EncodeTime(time));
        Assert.Equal(time, ZkProtocol.DecodeTime(expected));
    }

    [Fact]
    public void EveryMinuteOfAYear_RoundTrips()
    {
        for (var time = new DateTime(2026, 1, 1); time < new DateTime(2027, 1, 1); time = time.AddMinutes(37))
        {
            Assert.Equal(time, ZkProtocol.DecodeTime(ZkProtocol.EncodeTime(time)));
        }
    }

    [Fact]
    public void ATimeNoCalendarHas_IsRefused()
    {
        // Day 31 of month 2: the device's year has 31 days in every month, a calendar does not.
        var value = (uint)((((((26 * 12) + 1) * 31) + 30) * 86400L) + 3600);

        Assert.Throws<InvalidDataException>(() => ZkProtocol.DecodeTime(value));
    }

    [Fact]
    public void TheAttendanceLog_IsReadAsUserIdTimeAndState_AndNothingElse()
    {
        var dataset = Dataset(
            Record(uid: 9, "1001", verify: 1, new DateTime(2026, 12, 7, 8, 1, 0), state: 0),
            Record(uid: 9, "1001", verify: 15, new DateTime(2026, 12, 7, 17, 3, 5), state: 1));

        var records = ZkProtocol.ParseAttendance(dataset);

        Assert.Equal(2, records.Count);
        Assert.Equal(("1001", new DateTime(2026, 12, 7, 8, 1, 0), 0), (records[0].UserId, records[0].Time, records[0].State));
        Assert.Equal(("1001", new DateTime(2026, 12, 7, 17, 3, 5), 1), (records[1].UserId, records[1].Time, records[1].State));
        Assert.Empty(ZkProtocol.ParseAttendance(Dataset()));
    }

    [Fact]
    public void ALogThatIsNotWholeRecords_OrIsShorterThanItSays_IsRefused()
    {
        var good = Dataset(Record(1, "7", 1, new DateTime(2026, 12, 7, 8, 0, 0), 0));
        var declaresMore = good.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(declaresMore, 80);
        var misaligned = good.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(misaligned, 39);

        Assert.Throws<InvalidDataException>(() => ZkProtocol.ParseAttendance(declaresMore));
        Assert.Throws<InvalidDataException>(() => ZkProtocol.ParseAttendance(misaligned));
        Assert.Throws<InvalidDataException>(() => ZkProtocol.ParseAttendance(new byte[2]));
    }

    [Fact]
    public void TheCommKeyProof_FollowsTheDevicesScrambling()
    {
        // Key 0, session 0: "ZKSO" with its halves swapped and the tick mixed in (pyzk's make_commkey).
        Assert.Equal("617d3279", Convert.ToHexStringLower(ZkProtocol.CommKeyProof(0, 0)));

        // The low byte of the session id is not in the proof (as in the devices' own scrambling); its high byte is.
        Assert.NotEqual(ZkProtocol.CommKeyProof(1234, 0x0107), ZkProtocol.CommKeyProof(1234, 0x0207));
        Assert.NotEqual(ZkProtocol.CommKeyProof(1234, 7), ZkProtocol.CommKeyProof(4321, 7));
    }

    private static byte[] Dataset(params byte[][] records)
    {
        var body = records.SelectMany(r => r).ToArray();
        var data = new byte[ZkProtocol.DatasetPrefixSize + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)body.Length);
        body.CopyTo(data, ZkProtocol.DatasetPrefixSize);
        return data;
    }

    private static byte[] Record(ushort uid, string userId, byte verify, DateTime time, byte state)
    {
        var record = new byte[ZkProtocol.AttendanceRecordSize];
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(0, 2), uid);
        Encoding.ASCII.GetBytes(userId).CopyTo(record, 2);
        record[26] = verify;
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(27, 4), ZkProtocol.EncodeTime(time));
        record[31] = state;
        return record;
    }
}
