using robeem.DataModel;

namespace robeem.Application.Attendance.Seeding;

/// <summary>
/// An additional connector of a built-in vendor, beside the one that carries the vendor's key. Read by a code adapter
/// (<paramref name="AdapterKey"/>) or, for exported files, by the payload format named <paramref name="DefaultFormat"/>.
/// </summary>
internal sealed record SeedConnector(
    string Key,
    string VendorKey,
    string DisplayName,
    AttendanceTransport[] Transports,
    string? AdapterKey = null,
    string? DefaultFormat = null);
