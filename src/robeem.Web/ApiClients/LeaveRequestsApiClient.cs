using System.Globalization;
using System.Net.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Employees;
using robeem.Contracts.HR.Leaves;

namespace robeem.Web.ApiClients;

public sealed class LeaveRequestsApiClient : ILeaveRequestsApiClient
{
    private const string Path = "api/leave-requests";

    private readonly HttpClient _http;

    public LeaveRequestsApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<PagedResult<LeaveRequestItem>> ListPendingAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>
        {
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = pageSize.ToString(CultureInfo.InvariantCulture),
        };
        using var response = await _http.GetAsync(QueryHelpers.AddQueryString($"{Path}/pending", query), cancellationToken);
        return await ApiResponses.ReadAsync<PagedResult<LeaveRequestItem>>(response, cancellationToken);
    }

    public async Task<PagedResult<LeaveBalanceItem>> ListTeamBalancesAsync(int year, string? search, int? employeeId, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>
        {
            ["year"] = year.ToString(CultureInfo.InvariantCulture),
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = pageSize.ToString(CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrWhiteSpace(search))
        {
            query["search"] = search;
        }

        if (employeeId is { } id)
        {
            query["employeeId"] = id.ToString(CultureInfo.InvariantCulture);
        }

        if (includeInactive)
        {
            query["includeInactive"] = "true";
        }

        using var response = await _http.GetAsync(QueryHelpers.AddQueryString($"{Path}/team-balances", query), cancellationToken);
        return await ApiResponses.ReadAsync<PagedResult<LeaveBalanceItem>>(response, cancellationToken);
    }

    public async Task<PagedResult<LeaveListItem>> ListTeamLeavesAsync(int? employeeId, int year, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>
        {
            ["year"] = year.ToString(CultureInfo.InvariantCulture),
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = pageSize.ToString(CultureInfo.InvariantCulture),
        };
        if (employeeId is { } id)
        {
            query["employeeId"] = id.ToString(CultureInfo.InvariantCulture);
        }

        using var response = await _http.GetAsync(QueryHelpers.AddQueryString($"{Path}/team-leaves", query), cancellationToken);
        return await ApiResponses.ReadAsync<PagedResult<LeaveListItem>>(response, cancellationToken);
    }

    public async Task<ApiSaveResult> ApplyOnBehalfAsync(LeaveInput input, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(Path, input, cancellationToken);
        return await ApiResponses.SaveAsync<LeaveInput>(response, null, cancellationToken);
    }

    public async Task<IReadOnlyList<EmployeeLookupItem>> FindApplicantsAsync(string? search, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            query["search"] = search;
        }

        using var response = await _http.GetAsync(QueryHelpers.AddQueryString($"{Path}/employees", query), cancellationToken);
        return await ApiResponses.ReadAsync<List<EmployeeLookupItem>>(response, cancellationToken);
    }

    public async Task<EmployeeLookupItem?> GetApplicantAsync(int employeeId, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync($"{Path}/employees/{employeeId.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
        return response.StatusCode == System.Net.HttpStatusCode.NotFound ? null : await ApiResponses.ReadAsync<EmployeeLookupItem>(response, cancellationToken);
    }

    public async Task<ApiSaveResult> DecideAsync(int id, LeaveRequestDecision decision, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync($"{Path}/{id.ToString(CultureInfo.InvariantCulture)}/decision", decision, cancellationToken);
        return await ApiResponses.SaveAsync<LeaveRequestDecision>(response, id, cancellationToken);
    }
}
