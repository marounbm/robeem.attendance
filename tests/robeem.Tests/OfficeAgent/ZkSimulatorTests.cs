using System.Globalization;
using System.Net.Http.Json;
using robeem.Agent.Drivers;
using robeem.Agent.Drivers.ZkTeco;

namespace robeem.Tests.OfficeAgent;

/// <summary>
/// The driver against a running machine. Opt in with <c>ROBEEM_TEST_ZK=localhost:4370</c>; the second test also needs the simulator's
/// own address, <c>ROBEEM_TEST_ZK_HTTP=http://localhost:3030</c>, to make a punch on it. It only reads: it never clears a machine's log.
/// </summary>
public sealed class ZkSimulatorTests
{
    [ZkMachineFact]
    public async Task TheDriver_ReadsTheLogOfARunningMachine_WithoutChangingIt()
    {
        var driver = new ZkTecoDriver();

        var first = await driver.ReadAsync(Target(), CancellationToken.None);
        var second = await driver.ReadAsync(Target(), CancellationToken.None);

        Assert.NotEmpty(first.Firmware);
        Assert.All(first.Punches, p => Assert.NotEmpty(p.UserId));
        Assert.All(first.Punches, p => Assert.InRange(p.Time.Year, 2000, 2100));
        Assert.Equal(first.Punches.Count, second.Punches.Count);
    }

    [ZkMachineFact]
    public async Task APunchMadeOnTheMachine_AppearsInTheNextRead_ExactlyOnce()
    {
        var http = Environment.GetEnvironmentVariable("ROBEEM_TEST_ZK_HTTP");
        if (string.IsNullOrWhiteSpace(http))
        {
            return;
        }

        var driver = new ZkTecoDriver();
        var before = await driver.ReadAsync(Target(), CancellationToken.None);

        using var client = new HttpClient();
        var response = await client.PostAsJsonAsync($"{http.TrimEnd('/')}/api/punch", new { userId = "1001", verifyType = 1, state = 0 });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        var after = await driver.ReadAsync(Target(), CancellationToken.None);
        Assert.Equal(before.Punches.Count + 1, after.Punches.Count);
        var newest = after.Punches.OrderBy(p => p.Time).Last();
        Assert.Equal(("1001", "IN"), (newest.UserId, newest.Type));
    }

    [Fact]
    public async Task AMachineNobodyAnswersFor_IsAnUnreachableMachine_NotAnException()
    {
        var error = await Assert.ThrowsAsync<DeviceReadException>(() =>
            new ZkTecoDriver().ReadAsync(new DeviceTarget("127.0.0.1", 1, 0, TimeSpan.FromSeconds(2)), CancellationToken.None));

        Assert.Contains(error.Code, new[] { "Refused", "Timeout" });
    }

    private static DeviceTarget Target()
    {
        var parts = Environment.GetEnvironmentVariable(ZkMachineFactAttribute.Variable)!.Split(':');
        return new DeviceTarget(parts[0], parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : null, 0, TimeSpan.FromSeconds(10));
    }
}
