using Microsoft.Extensions.Options;
using robeem.Web.Actors;
using robeem.Web.Tenancy;

namespace robeem.Web.ApiClients;

public static class ApiClientServiceCollectionExtensions
{
    // A package is 40 to 50 MB, which the Web reads whole before it hands it to the browser; the default 100 seconds is not enough on a slow link.
    private static readonly TimeSpan AgentsTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Registers the typed robeem.Api clients. Every request carries the tenant picked in the
    /// front end (<see cref="TenantHeaderHandler"/>). A missing or relative base URL fails at startup.
    /// </summary>
    public static IServiceCollection AddRobeemApiClients(this IServiceCollection services)
    {
        services.AddOptions<RobeemApiOptions>()
            .BindConfiguration(RobeemApiOptions.SectionName)
            .Validate(
                o => Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps),
                $"'{RobeemApiOptions.SectionName}:{nameof(RobeemApiOptions.BaseUrl)}' must be an absolute http(s) URL.")
            .ValidateOnStart();

        services.AddHttpContextAccessor();
        services.AddTransient<TenantHeaderHandler>();
        services.AddTransient<ActorHeaderHandler>();

        AddClient<IEmployeesApiClient, EmployeesApiClient>(services);
        AddClient<IRulesApiClient, RulesApiClient>(services);
        AddClient<IHolidaysApiClient, HolidaysApiClient>(services);
        AddClient<ILeavesApiClient, LeavesApiClient>(services);
        AddClient<IMyApiClient, MyApiClient>(services);
        AddClient<ILeaveRequestsApiClient, LeaveRequestsApiClient>(services);
        AddClient<ITenantsApiClient, TenantsApiClient>(services);
        AddClient<IActorsApiClient, ActorsApiClient>(services);
        AddClient<IStandInApiClient, StandInApiClient>(services);
        AddClient<IExceptionsApiClient, ExceptionsApiClient>(services);
        AddClient<ICorrectionsApiClient, CorrectionsApiClient>(services);
        AddClient<IApprovalsApiClient, ApprovalsApiClient>(services);
        AddClient<IIntegrationsApiClient, IntegrationsApiClient>(services);
        AddClient<IUploadsApiClient, UploadsApiClient>(services);
        AddClient<IJobsApiClient, JobsApiClient>(services);
        AddClient<IDataResetApiClient, DataResetApiClient>(services);
        AddClient<ITestEmployeesApiClient, TestEmployeesApiClient>(services);
        AddClient<IPayloadFormatsApiClient, PayloadFormatsApiClient>(services);
        AddClient<IVendorsApiClient, VendorsApiClient>(services);
        AddClient<IConnectorsApiClient, ConnectorsApiClient>(services);
        AddClient<IConnectionsApiClient, ConnectionsApiClient>(services);
        AddClient<IAgentsApiClient, AgentsApiClient>(services, AgentsTimeout);
        AddClient<IDeviceTypesApiClient, DeviceTypesApiClient>(services);
        AddClient<ITransportsApiClient, TransportsApiClient>(services);
        AddClient<IPayPeriodsApiClient, PayPeriodsApiClient>(services);
        AddClient<ICompensationApiClient, CompensationApiClient>(services);
        AddClient<IPayCyclesApiClient, PayCyclesApiClient>(services);
        AddClient<IAttendanceSettingsApiClient, AttendanceSettingsApiClient>(services);
        AddClient<IPayrollApiClient, PayrollApiClient>(services);
        AddClient<IPoliciesApiClient, PoliciesApiClient>(services);
        AddClient<IAuditApiClient, AuditApiClient>(services);
        AddClient<IRecordsApiClient, RecordsApiClient>(services);
        AddClient<ITimeSchedulesApiClient, TimeSchedulesApiClient>(services);
        AddClient<ITransactionsApiClient, TransactionsApiClient>(services);

        return services;
    }

    /// <summary>
    /// Registers one typed client. Every client carries the picked tenant and, in Development, the
    /// "act as" choice. A new area's client is one line in <see cref="AddRobeemApiClients"/>.
    /// </summary>
    private static void AddClient<TClient, TImplementation>(IServiceCollection services, TimeSpan? timeout = null)
        where TClient : class
        where TImplementation : class, TClient
        => services.AddHttpClient<TClient, TImplementation>((provider, client) => ConfigureClient(provider, client, timeout))
            .AddHttpMessageHandler<TenantHeaderHandler>()
            .AddHttpMessageHandler<ActorHeaderHandler>();

    // The default timeout (100 seconds) is kept unless a client asks for another: a call that moves a large file needs more.
    private static void ConfigureClient(IServiceProvider services, HttpClient client, TimeSpan? timeout)
    {
        client.BaseAddress = services.GetRequiredService<IOptions<RobeemApiOptions>>().Value.BaseUri;
        if (timeout is { } value)
        {
            client.Timeout = value;
        }
    }
}
