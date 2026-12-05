using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using robeem.Contracts.Attendance;
using robeem.Contracts.Common;

namespace robeem.Web.ApiClients;

public sealed class RecordsApiClient : IRecordsApiClient
{
    private const string Path = "api/attendance/records";

    private readonly HttpClient _http;

    public RecordsApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<IReadOnlyList<EmployeeOption>> ListEmployeeOptionsAsync(CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync($"{Path}/employee-options", cancellationToken);
        return await ApiResponses.ReadAsync<List<EmployeeOption>>(response, cancellationToken);
    }

    public async Task<PagedResult<RecordDayListItem>> ListAsync(DateTime? from, DateTime? to, int? employeeId, string? status, bool onlyWithExceptions, int page, int pageSize, RecordSortField sort, bool descending, bool? underTime, bool? inferred, bool? overtime, int? minPunches, int? maxPunches, CancellationToken cancellationToken)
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

        if (employeeId is { } employee)
        {
            query["employeeId"] = employee.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query["status"] = status;
        }

        if (onlyWithExceptions)
        {
            query["onlyWithExceptions"] = "true";
        }

        if (sort != RecordSortField.Date)
        {
            query["sort"] = sort.ToString();
        }

        if (descending)
        {
            query["descending"] = "true";
        }

        if (underTime is { } under)
        {
            query["underTime"] = under ? "true" : "false";
        }

        if (inferred is { } infer)
        {
            query["inferred"] = infer ? "true" : "false";
        }

        if (overtime is { } over)
        {
            query["overtime"] = over ? "true" : "false";
        }

        if (minPunches is { } min)
        {
            query["minPunches"] = min.ToString(CultureInfo.InvariantCulture);
        }

        if (maxPunches is { } max)
        {
            query["maxPunches"] = max.ToString(CultureInfo.InvariantCulture);
        }

        using var response = await _http.GetAsync(QueryHelpers.AddQueryString(Path, query), cancellationToken);
        return await ApiResponses.ReadAsync<PagedResult<RecordDayListItem>>(response, cancellationToken);
    }

    public async Task<RecordDayDetail?> GetDayAsync(int employeeId, DateTime date, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(DayPath(employeeId, date), cancellationToken);
        return response.StatusCode == HttpStatusCode.NotFound ? null : await ApiResponses.ReadAsync<RecordDayDetail>(response, cancellationToken);
    }

    public async Task<CheckMissingDaysResponse> CheckMissingDaysAsync(DateTime from, DateTime to, int? employeeId, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync($"{Path}/check-missing", new CheckMissingDaysRequest { From = from.Date, To = to.Date, EmployeeId = employeeId }, cancellationToken);
        return await ApiResponses.ReadAsync<CheckMissingDaysResponse>(response, cancellationToken);
    }

    public async Task<ReprocessSinceResponse> ReprocessSinceAsync(DateTime from, int? employeeId, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync($"{Path}/reprocess-since", new ReprocessSinceRequest { From = from.Date, EmployeeId = employeeId }, cancellationToken);
        return await ApiResponses.ReadAsync<ReprocessSinceResponse>(response, cancellationToken);
    }

    public async Task<ReprocessResponse?> ReprocessAsync(int employeeId, DateTime date, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsync($"{DayPath(employeeId, date)}/reprocess", null, cancellationToken);
        return response.StatusCode == HttpStatusCode.NotFound ? null : await ApiResponses.ReadAsync<ReprocessResponse>(response, cancellationToken);
    }

    private static string DayPath(int employeeId, DateTime date) =>
        $"{Path}/{employeeId.ToString(CultureInfo.InvariantCulture)}/{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
}
