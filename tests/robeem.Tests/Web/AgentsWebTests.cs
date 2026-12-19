using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using robeem.Contracts.Attendance.Agent;
using robeem.Web.ApiClients;
using robeem.Web.Controllers;
using robeem.Web.Models;

namespace robeem.Tests.Web;

/// <summary>The Agents screen: the platforms to download for, and the platform a package is made for.</summary>
public sealed class AgentsWebTests
{
    private readonly FakeAgentsApiClient _agents = new();

    [Fact]
    public async Task TheList_CarriesThePlatforms()
    {
        _agents.Agents.Add(new AgentItem { Id = 1, Name = "Office PC", IsActive = true, Online = true });
        var controller = Controller();

        var model = Assert.IsType<AgentsIndexViewModel>(Assert.IsType<ViewResult>(await controller.Index(CancellationToken.None)).Model);

        Assert.Equal(["win-x64", "linux-x64"], model.Platforms.Select(p => p.Key));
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
    public async Task TheConfigurationAlone_IsSentAsTheAgentBinTheApiMade()
    {
        _agents.Configuration = new AgentPackageResult([1, 2, 3], "agent.bin", null);

        var file = Assert.IsType<FileContentResult>(await Controller().Configuration(1, CancellationToken.None));

        Assert.Equal([1], _agents.ConfigurationRequests);
        Assert.Equal(("application/octet-stream", "agent.bin"), (file.ContentType, file.FileDownloadName));
    }

    [Fact]
    public async Task AConfigurationTheServerWillNotMake_ShowsItsReason_AndAMissingAgentIsNotFound()
    {
        _agents.Configuration = new AgentPackageResult(null, string.Empty, "The secret 'hr-share' of the folder 'HR exports' is not configured on the server.");
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.Configuration(1, CancellationToken.None));
        Assert.Equal("The secret 'hr-share' of the folder 'HR exports' is not configured on the server.", controller.TempData["ErrorMessage"]);

        _agents.Configuration = null;
        Assert.IsType<NotFoundResult>(await controller.Configuration(2, CancellationToken.None));
    }

    [Fact]
    public async Task Delete_AsksTheApi_AndSaysThatTheAgentWasDeleted()
    {
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.Delete(4, "Office PC", CancellationToken.None));

        Assert.Equal([4], _agents.DeleteRequests);
        Assert.Equal("Agent 'Office PC' was deleted.", controller.TempData["StatusMessage"]);
    }

    [Fact]
    public async Task ADeleteTheApiRefuses_ShowsItsReason_AndAMissingAgentIsNotFound()
    {
        _agents.DeleteResult = new AgentDeleteResult(true, "A connection of 'Office machines' uses this agent.");
        var controller = Controller();

        Assert.IsType<RedirectToActionResult>(await controller.Delete(4, "Office PC", CancellationToken.None));
        Assert.Equal("A connection of 'Office machines' uses this agent.", controller.TempData["ErrorMessage"]);
        Assert.False(controller.TempData.ContainsKey("StatusMessage"));

        _agents.DeleteResult = new AgentDeleteResult(false, null);
        Assert.IsType<NotFoundResult>(await controller.Delete(99, "x", CancellationToken.None));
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
