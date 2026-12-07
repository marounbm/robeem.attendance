using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using robeem.Api.Tenancy;
using robeem.Application.Attendance;
using robeem.Application.Tenancy;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Api.Controllers;

/// <summary>
/// What an office agent calls: its configuration, its heartbeat and the punches it took from a machine. The one attendance surface with
/// no signed-in user: the caller is a program on the customer's network and proves itself by its token (<c>Authorization: Bearer</c>).
/// </summary>
/// <remarks>
/// The tenant comes from the route, so each request runs in its own tenant scope. An unknown tenant, an unknown or switched-off agent
/// and a wrong token all answer the same 401, so the route can't be used to find out which tenants or agents exist. An agent sees and
/// changes only the devices its connections name.
/// </remarks>
[ApiController]
[AllowAnonymous]
[AllowWithoutTenant]
[RequestSizeLimit(AgentProtocol.MaxBodyBytes)]
[Route(AgentProtocol.RoutePrefix + "/{tenantId}")]
public sealed class AttendanceAgentController : ControllerBase
{
    private const string BearerPrefix = "Bearer ";

    private readonly ITenantRegistry _tenants;
    private readonly ITenantScopeFactory _scopes;

    public AttendanceAgentController(ITenantRegistry tenants, ITenantScopeFactory scopes)
    {
        _tenants = tenants;
        _scopes = scopes;
    }

    [HttpGet(AgentProtocol.ConfigPath)]
    public Task<IActionResult> Config(string tenantId, CancellationToken cancellationToken) =>
        InScopeAsync(
            tenantId,
            async (gateway, agent) => Ok(await gateway.GetConfigAsync(agent, RemoteAddress(), cancellationToken)),
            cancellationToken);

    [HttpPost(AgentProtocol.HeartbeatPath)]
    public Task<IActionResult> Heartbeat(string tenantId, AgentHeartbeatRequest request, CancellationToken cancellationToken) =>
        InScopeAsync(
            tenantId,
            async (gateway, agent) =>
            {
                await gateway.RecordHeartbeatAsync(agent, request, RemoteAddress(), cancellationToken);
                return NoContent();
            },
            cancellationToken);

    [HttpPost(AgentProtocol.PunchesPath)]
    public Task<IActionResult> Punches(string tenantId, AgentPunchBatch batch, CancellationToken cancellationToken) =>
        InScopeAsync(
            tenantId,
            async (gateway, agent) =>
            {
                var receipt = await gateway.ReceivePunchesAsync(agent, batch, RemoteAddress(), cancellationToken);
                return receipt.Outcome switch
                {
                    AgentPunchOutcome.Accepted => Accepted(receipt.Result),
                    AgentPunchOutcome.UnknownDevice => Problem(statusCode: StatusCodes.Status404NotFound, title: "The device is not one of this agent's."),
                    _ => Problem(statusCode: StatusCodes.Status400BadRequest, title: "The punches could not be stored.", detail: receipt.Message),
                };
            },
            cancellationToken);

    private async Task<IActionResult> InScopeAsync(string tenantId, Func<IAgentGateway, AgentIdentity, Task<IActionResult>> run, CancellationToken cancellationToken)
    {
        if (_tenants.Find(tenantId) is not { } tenant)
        {
            return NotAccepted();
        }

        await using var scope = _scopes.CreateScope(tenant.Id);
        var gateway = scope.ServiceProvider.GetRequiredService<IAgentGateway>();
        var agent = await gateway.AuthenticateAsync(PresentedToken(), cancellationToken);
        return agent is null ? NotAccepted() : await run(gateway, agent);
    }

    private string? PresentedToken() =>
        Request.Headers.Authorization.ToString() is { } header && header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? header[BearerPrefix.Length..].Trim()
            : null;

    private string? RemoteAddress() => HttpContext.Connection.RemoteIpAddress?.ToString();

    private ObjectResult NotAccepted() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "The agent request was not accepted.");
}
