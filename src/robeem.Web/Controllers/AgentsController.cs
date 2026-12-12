using Microsoft.AspNetCore.Mvc;
using robeem.Contracts.Attendance.Agent;
using robeem.Web.ApiClients;
using robeem.Web.Models;

namespace robeem.Web.Controllers;

/// <summary>
/// The office agents: the program that reads the punch machines on a customer's network and sends their punches here. An agent is made
/// here, its machines are chosen on the Devices screen, and its package (the program with this tenant's configuration and its own token)
/// is downloaded from here.
/// </summary>
public sealed class AgentsController : Controller
{
    private readonly IAgentsApiClient _agents;

    public AgentsController(IAgentsApiClient agents)
    {
        _agents = agents;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
        => View(new AgentsIndexViewModel
        {
            Agents = await _agents.ListAsync(cancellationToken),
            Platforms = await _agents.ListPlatformsAsync(cancellationToken),
        });

    [HttpPost]
    public async Task<IActionResult> Create(AgentInput input, CancellationToken cancellationToken)
    {
        var result = ModelState.IsValid ? await _agents.CreateAsync(input, cancellationToken) : Invalid();
        return Done(result, $"Agent '{input.Name}' was made. Download its package to install it on the office computer.");
    }

    [HttpPost]
    public async Task<IActionResult> Update(int id, AgentInput input, CancellationToken cancellationToken)
    {
        var result = ModelState.IsValid ? await _agents.UpdateAsync(id, input, cancellationToken) : Invalid();
        return Done(result, $"Agent '{input.Name}' was saved.");
    }

    /// <summary>Makes the package and sends it. The agent gets a new token, so the package that was installed before stops working.</summary>
    [HttpPost]
    public async Task<IActionResult> Package(int id, string? platform, CancellationToken cancellationToken)
    {
        if (await _agents.DownloadPackageAsync(id, string.IsNullOrWhiteSpace(platform) ? AgentPlatforms.Default : platform, cancellationToken) is not { } package)
        {
            return NotFound();
        }

        if (package is not { Content: { } content })
        {
            TempData["ErrorMessage"] = package.Problem;
            return RedirectToAction(nameof(Index));
        }

        return File(content, package.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? "application/zip" : "application/gzip", package.FileName);
    }

    /// <summary>
    /// Asks the agent to read its machines and folders and send what it finds now. The agent only calls out, so it starts within about a
    /// heartbeat (30 seconds) of the click; the list shows the request waiting, then what the agent did.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> SyncNow(int id, CancellationToken cancellationToken)
    {
        var result = await _agents.SyncNowAsync(id, cancellationToken);
        if (!result.Found)
        {
            return NotFound();
        }

        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded
            ? "Sync requested. The agent picks it up within about 30 seconds, reads its machines and folders, and sends what it finds."
            : result.Problem;
        return RedirectToAction(nameof(Index));
    }

    private static ApiSaveResult Invalid() => ApiSaveResult.Invalid(new Dictionary<string, string> { [string.Empty] = "Give the agent a name." });

    private IActionResult Done(ApiSaveResult result, string success)
    {
        if (result.NotFound)
        {
            return NotFound();
        }

        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded ? success : result.MessageText;
        return RedirectToAction(nameof(Index));
    }
}
