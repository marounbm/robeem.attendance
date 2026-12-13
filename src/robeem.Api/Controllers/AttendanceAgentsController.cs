using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using robeem.Api.Attendance.Agents;
using robeem.Api.Security;
using robeem.Application.Attendance;
using robeem.Application.Common;
using robeem.Application.Tenancy;
using robeem.Contracts.Attendance.Agent;
using robeem.Contracts.Common;

namespace robeem.Api.Controllers;

/// <summary>
/// The office agents of the tenant, as an integration administrator manages them. An agent's token is shown once, inside the package
/// that <c>POST {id}/package</c> makes; only its hash is stored.
/// </summary>
[ApiController]
[Authorize(Roles = AttendanceRoles.IntegrationAdministrator)]
[Route("api/attendance/agents")]
public sealed class AttendanceAgentsController : ControllerBase
{
    private readonly IAttendanceAgentService _agents;
    private readonly AgentPackageBuilder _packages;
    private readonly ITenantContext _tenant;

    public AttendanceAgentsController(IAttendanceAgentService agents, AgentPackageBuilder packages, ITenantContext tenant)
    {
        _agents = agents;
        _packages = packages;
        _tenant = tenant;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AgentItem>>> List(CancellationToken cancellationToken) =>
        Ok(await _agents.ListAsync(cancellationToken));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<AgentItem>> Get(int id, CancellationToken cancellationToken) =>
        await _agents.GetAsync(id, cancellationToken) is { } agent ? agent : NotFound();

    [HttpPost]
    public async Task<IActionResult> Create(AgentInput input, CancellationToken cancellationToken)
    {
        var result = await _agents.CreateAsync(input, cancellationToken);
        return result.Succeeded ? StatusCode(StatusCodes.Status201Created, new CreatedResponse { Id = result.Id!.Value }) : Failure(result);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, AgentInput input, CancellationToken cancellationToken)
    {
        var result = await _agents.UpdateAsync(id, input, cancellationToken);
        return result.Succeeded ? NoContent() : Failure(result);
    }

    /// <summary>
    /// Deletes an agent that nothing uses. 204 when deleted, 404 when there is no such agent, 409 with the reason when it is online or a
    /// connection still names it (nothing is changed then).
    /// </summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await _agents.DeleteAsync(id, cancellationToken);
        return result.Outcome switch
        {
            AgentDeleteOutcome.Deleted => NoContent(),
            AgentDeleteOutcome.NotFound => NotFound(),
            _ => Problem(statusCode: StatusCodes.Status409Conflict, title: "The agent cannot be deleted.", detail: result.Message),
        };
    }

    /// <summary>
    /// Makes the agent's package: the published agent with this tenant's configuration and a new token. The previous token stops working.
    /// 409 when this server has no published agent, or its address would not be https; nothing is changed then.
    /// </summary>
    [HttpPost("{id:int}/package")]
    public async Task<IActionResult> Package(int id, [FromQuery] string? platform, CancellationToken cancellationToken)
    {
        if (await _agents.GetAsync(id, cancellationToken) is null)
        {
            return NotFound();
        }

        var target = AgentPlatforms.Find(string.IsNullOrWhiteSpace(platform) ? AgentPlatforms.Default : platform);
        if (target is null)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "This platform is not one an agent is made for.", detail: $"Use one of: {string.Join(", ", AgentPlatforms.All.Select(p => p.Key))}.");
        }

        // Everything that can be wrong is checked before the token is replaced, so a refused package costs the agent nothing.
        if (_packages.FindInstaller(target) is not { } installer)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: $"This server has no published agent for {target.DisplayName}.", detail: "Run scripts/publish-agent.ps1 and set Agent:PackagesFolder, then try again.");
        }

        if (_packages.ApiBaseUrl(Request) is not { } baseUrl)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "The agent would call this server over plain http.", detail: "Set Agent:PublicApiBaseUrl to this server's https address.");
        }

        var credentials = await _agents.IssueTokenAsync(id, cancellationToken);
        if (credentials is null)
        {
            return NotFound();
        }

        var package = _packages.Build(target, installer, baseUrl, _tenant.TenantId!, credentials);
        return File(package.Bytes, package.ContentType, package.FileName);
    }

    /// <summary>The platforms an agent can be downloaded for, and which of them this server has published.</summary>
    [HttpGet("platforms")]
    public ActionResult<IReadOnlyList<AgentPlatformItem>> Platforms() =>
        Ok(AgentPlatforms.All
            .Select(p => new AgentPlatformItem { Key = p.Key, DisplayName = p.DisplayName, Kind = p.Kind.ToString(), Available = _packages.FindInstaller(p) is not null })
            .ToList());

    /// <summary>
    /// Asks the agent to read its machines and folders and send what it finds now. 202 when asked (the agent starts within one heartbeat),
    /// 404 when there is no such agent, 409 with the reason when it is switched off, offline, or a sync already waits.
    /// </summary>
    [HttpPost("{id:int}/sync-now")]
    public async Task<IActionResult> SyncNow(int id, CancellationToken cancellationToken)
    {
        var result = await _agents.RequestSyncAsync(id, cancellationToken);
        return result.Outcome switch
        {
            AgentSyncOutcome.Requested => Accepted(),
            AgentSyncOutcome.NotFound => NotFound(),
            _ => Problem(statusCode: StatusCodes.Status409Conflict, title: "The agent cannot sync now.", detail: result.Message),
        };
    }

    private ActionResult Failure(SaveResult result)
    {
        if (result.NotFound)
        {
            return NotFound();
        }

        foreach (var (field, message) in result.Errors)
        {
            ModelState.AddModelError(field, message);
        }

        return ValidationProblem(ModelState);
    }
}
