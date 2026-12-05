using System.Globalization;
using System.Net.Http.Json;
using robeem.Contracts.Attendance;
using robeem.Contracts.Common;

namespace robeem.Web.ApiClients;

public sealed class CorrectionsApiClient : ICorrectionsApiClient
{
    private const string Path = "api/attendance/corrections";

    private readonly HttpClient _http;

    public CorrectionsApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<ApiCommandResult<CreatedResponse>> ProposeAsync(ProposeCorrectionRequest request, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(Path, request, cancellationToken);
        return await ApiResponses.CommandAsync<CreatedResponse>(response, cancellationToken);
    }

    public async Task<DayCorrectionView?> GetDayAsync(DateTime date, int? employeeId, CancellationToken cancellationToken)
    {
        var query = $"date={date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" + (employeeId is { } id ? $"&employeeId={id.ToString(CultureInfo.InvariantCulture)}" : string.Empty);
        using var response = await _http.GetAsync($"{Path}/day?{query}", cancellationToken);
        return response.StatusCode == System.Net.HttpStatusCode.NotFound ? null : await ApiResponses.ReadAsync<DayCorrectionView>(response, cancellationToken);
    }

    public async Task<ApiCommandResult<CreatedResponse>> ProposeDayAsync(DayCorrectionRequest request, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync($"{Path}/day", request, cancellationToken);
        return await ApiResponses.CommandAsync<CreatedResponse>(response, cancellationToken);
    }

    public async Task<ApiCommandResult<CreatedResponse>> SaveDayDraftAsync(DayCorrectionRequest request, CancellationToken cancellationToken)
    {
        using var response = await _http.PutAsJsonAsync($"{Path}/day/draft", request, cancellationToken);
        return await ApiResponses.CommandAsync<CreatedResponse>(response, cancellationToken);
    }
}
