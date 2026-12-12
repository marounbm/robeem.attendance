using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using robeem.Contracts.Attendance.Agent;
using robeem.Web.ApiClients;
using robeem.Web.Controllers;
using robeem.Web.Models;

namespace robeem.Tests.Web;

/// <summary>The Agents screen: the platforms to download for, the platform a package is made for, and Sync now.</summary>
public sealed class AgentsWebTests
{
    private readonly FakeAgentsApiClient _agents = new();

    [Fact]
    public async Task TheList_CarriesThePlatforms_AndKnowsWhenASyncIsWaiting()
    {
        _agents.Agents.Add(new AgentItem { Id = 1, Name = "Office PC", IsActive = true, Online = true, SyncPending = true });
        var controller = Controller();

        var model = Assert.IsType<AgentsIndexViewModel>(Assert.IsType<ViewResult>(await controller.Index(CancellationToken.None)).Model);

        Assert.Equal(["win-x64", "linux-x64"], model.Platforms.Select(p => p.Key));
        Assert.True(model.AnySyncPending);
    }

    [Fact]
    public async Task APackage_IsAskedForForThePlatformChosen_AndIsNamedByWhatTheApiSent()
    {
        _agents.Package = new AgentPackageResult([1, 2, 3], "robeem-agent-demo-key1-linux-x64.tar.gz", null);
        var controller = Controller();

        var file = Assert.IsType<FileContentResult>(await controller.Package(1, "linux-x64", CancellationToken.None));

        Assert.Equal("linux-x64", _agents.LastPlatform);
        Assert.Equal(("application/gzip", "robeem-agent-demo-key1-linux-x64.tar.gz"), (file.ContentType, file.FileDownloadName));
    }

    [Fact]
    public async Task WithNoPlatformChosen_APackageIsMadeForWindows64()
    {
        _agents.Package = new AgentPackageResult([1], "robeem-agent-demo-key1-win-x64.zip", null);

        var file = Assert.IsType<FileContentResult>(await Controller().Package(1, null, CancellationToken.None));

        Assert.Equal("win-x64", _agents.LastPlatform);
        Assert.Equal("application/zip", file.ContentType);
    }

    [Fact]
    public async Task APackageTheServerWillNotMake_ShowsItsReason()
    {
        _agents.Package = new AgentPackageResult(null, string.Empty, "This server has no published agent for macOS Intel.");
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.Package(1, "osx-x64", CancellationToken.None));

        Assert.Equal("This server has no published agent for macOS Intel.", controller.TempData["ErrorMessage"]);
    }

    [Fact]
    public async Task SyncNow_AsksTheApi_AndSaysThatTheAgentStartsWithinAboutAHeartbeat()
    {
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.SyncNow(4, CancellationToken.None));

        Assert.Equal([4], _agents.SyncRequests);
        Assert.Contains("within about 30 seconds", (string)controller.TempData["StatusMessage"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASyncTheApiRefuses_ShowsItsReason_AndAMissingAgentIsNotFound()
    {
        _agents.SyncNowResult = new AgentSyncNowResult(true, "The agent is not online: it cannot hear the request.");
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.SyncNow(4, CancellationToken.None));
        Assert.Equal("The agent is not online: it cannot hear the request.", controller.TempData["ErrorMessage"]);

        _agents.SyncNowResult = new AgentSyncNowResult(false, null);
        Assert.IsType<NotFoundResult>(await controller.SyncNow(99, CancellationToken.None));
    }

    private AgentsController Controller() => new(_agents)
    {
        TempData = new TempDataDictionary(new DefaultHttpContext(), new NullTempDataProvider()),
    };

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
