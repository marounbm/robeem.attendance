using robeem.DataModel;

namespace robeem.Application.Attendance.Seeding;

/// <summary>An additional connector of a built-in vendor, beside the one that carries the vendor's key.</summary>
internal sealed record SeedConnector(
    string Key,
    string VendorKey,
    string DisplayName,
    AttendanceTransport[] Transports,
    string AdapterKey);
