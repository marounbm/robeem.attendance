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

    /// <summary>Deletes an agent that nothing uses. The server decides: an online agent, or one a connection names, is refused with the reason.</summary>
    [HttpPost]
    public async Task<IActionResult> Delete(int id, string? name, CancellationToken cancellationToken)
    {
        var result = await _agents.DeleteAsync(id, cancellationToken);
        if (!result.Found)
        {
            return NotFound();
        }

        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded
            ? $"Agent '{name}' was deleted."
            : result.Problem;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Makes the package and sends it. The agent gets a new token, so the package that was installed before stops working.</summary>
    [HttpPost]
    public async Task<IActionResult> Package(int id, string? platform, CancellationToken cancellationToken)
    {
        if (await _agents.DownloadPackageAsync(id, string.IsNullOrWhiteSpace(platform) ? AgentPlatforms.Default : platform, cancellationToken) is not { } package)
        {
            return NotFound();
        }

        var contentType = package.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? "application/zip" : "application/gzip";
        return Deliver(package, contentType);
    }

    /// <summary>
    /// Makes the configuration file alone (<c>agent.bin</c>) for an agent that is installed already: replace the installed file with it and
    /// restart the service. The agent gets a new token, so the configuration installed before stops working.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Configuration(int id, CancellationToken cancellationToken)
    {
        if (await _agents.DownloadConfigurationAsync(id, cancellationToken) is not { } configuration)
        {
            return NotFound();
        }

        return Deliver(configuration, "application/octet-stream");
    }

    private static ApiSaveResult Invalid() => ApiSaveResult.Invalid(new Dictionary<string, string> { [string.Empty] = "Give the agent a name." });

    // A file the server made is sent on as the browser takes it (the result owns the server's response and is disposed with ours);
    // a refusal goes back to the list with its reason.
    private IActionResult Deliver(AgentPackageResult result, string contentType)
    {
        if (result.Stream is { } stream)
        {
            Response.RegisterForDispose(result);
            if (result.Length is { } length)
            {
                Response.ContentLength = length;
            }

            return File(stream, contentType, result.FileName);
        }

        if (result.Content is { } content)
        {
            return File(content, contentType, result.FileName);
        }

        TempData["ErrorMessage"] = result.Problem;
        return RedirectToAction(nameof(Index));
    }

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
