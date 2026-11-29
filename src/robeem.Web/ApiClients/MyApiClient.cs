using System.Globalization;
using System.Net.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using robeem.Contracts.Common;
using robeem.Contracts.HR.Holidays;
using robeem.Contracts.HR.Leaves;

namespace robeem.Web.ApiClients;

public sealed class MyApiClient : IMyApiClient
{
    private const string Path = "api/me";

    private readonly HttpClient _http;

    public MyApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<PagedResult<LeaveListItem>> ListLeavesAsync(DateTime? from, DateTime? to, string? type, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>
        {
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = pageSize.ToString(CultureInfo.InvariantCulture),
        };
        if (from is { } first)
        {
            query["from"] = first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (to is { } last)
        {
            query["to"] = last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            query["type"] = type;
        }

        using var response = await _http.GetAsync(QueryHelpers.AddQueryString($"{Path}/leaves", query), cancellationToken);
        return await ApiResponses.ReadAsync<PagedResult<LeaveListItem>>(response, cancellationToken);
    }

    public async Task<LeaveBalanceItem> GetLeaveBalanceAsync(int year, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?> { ["year"] = year.ToString(CultureInfo.InvariantCulture) };
        using var response = await _http.GetAsync(QueryHelpers.AddQueryString($"{Path}/leave-balance", query), cancellationToken);
        return await ApiResponses.ReadAsync<LeaveBalanceItem>(response, cancellationToken);
    }

    public async Task<ApiSaveResult> RequestLeaveAsync(LeaveInput input, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync($"{Path}/leave-requests", input, cancellationToken);
        return await ApiResponses.SaveAsync<LeaveInput>(response, null, cancellationToken);
    }

    public async Task<PagedResult<LeaveRequestItem>> ListLeaveRequestsAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>
        {
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = pageSize.ToString(CultureInfo.InvariantCulture),
        };
        using var response = await _http.GetAsync(QueryHelpers.AddQueryString($"{Path}/leave-requests", query), cancellationToken);
        return await ApiResponses.ReadAsync<PagedResult<LeaveRequestItem>>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<HolidayItem>> ListHolidaysAsync(int year, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?> { ["year"] = year.ToString(CultureInfo.InvariantCulture) };
        using var response = await _http.GetAsync(QueryHelpers.AddQueryString($"{Path}/holidays", query), cancellationToken);
        return await ApiResponses.ReadAsync<List<HolidayItem>>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<int>> ListHolidayYearsAsync(CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync($"{Path}/holidays/years", cancellationToken);
        return await ApiResponses.ReadAsync<List<int>>(response, cancellationToken);
    }
}
