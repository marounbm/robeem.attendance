using robeem.Web.Actors;

namespace robeem.Web.Navigation;

/// <summary>
/// The one list the navbar and the start page both read. A screen is shown when the acting roles
/// include one of its roles; the Api stays the authority and refuses the rest. A new screen is one
/// <see cref="NavItem"/> here.
/// </summary>
public static class NavigationMenu
{
    public const string Employee = "Employee";
    public const string Manager = "Manager";
    public const string Hr = "HRAdministrator";
    public const string Payroll = "PayrollAdministrator";
    public const string Integration = "IntegrationAdministrator";
    public const string Platform = "PlatformAdministrator";

    // What an employee sees of their own record, read only: their attendance, their leaves and the company's holidays. Only for the Employee role.
    private static readonly NavSection Me = new(
        "Me",
        [
            new NavItem("My attendance", "MyAttendance", "Index", "Your own days and exceptions for a period, with the totals. To read only.", Employee) { NeedsEmployee = true },
            new NavItem("My leaves", "MyLeaves", "Index", "Your own leaves, newest first. To read only; HR adds and changes them.", Employee) { NeedsEmployee = true },
            new NavItem("Holidays", "HolidayCalendar", "Index", "The days the whole company does not work. To read only; HR keeps them.", Employee) { NeedsEmployee = true },
        ]);

    private static readonly NavSection People = new(
        "People",
        [
            new NavItem("Employees", "Employees", "Index", "Add and edit employees, their time schedule and their manager.", Hr),
            new NavItem("Time schedules", "TimeSchedules", "Index", "Define the shifts, the weekly pattern and the teams that every day is calculated against.", Hr),
            new NavItem("Holidays", "Holidays", "Index", "The days the whole company does not work; the Lebanese 2026 calendar is there to start with.", Hr),
            new NavItem("Leaves", "Leaves", "Index", "Each employee's leave balance for the working year (allowed, taken, left), and the leaves themselves: whole days or part of a day.", Hr),
        ]);

    // For managers and HR: an employee has no Attendance or My work menu and reads their own days under Me.
    // Attendance is one screen with two tabs: the calculated days (which can be narrowed to the days with an open exception), and one employee's days.
    // There is no Exceptions list: the Exceptions entry is kept only so that its Correct and Accept actions are held to the Attendance roles.
    private static readonly NavSection MyWork = new(
        "My work",
        [
            new NavItem("Attendance", "Records", "Index", "Calculated days: hours worked, overtime, status and how each was worked out, and the exceptions to settle.", Manager, Hr) { NeedsEmployee = true },
            new NavItem("Exceptions", "Exceptions", "Correct", "Put a day with exceptions right: correct its punches, or accept an exception as it is.", Employee, Manager, Hr) { NeedsEmployee = true, TabOf = "Records" },
            new NavItem("Leave requests", "LeaveRequests", "Index", "Decide the leaves employees asked for: approving adds the leave to their leaves.", Manager, Hr) { NeedsEmployee = true },
            new NavItem("Approvals", "Approvals", "Index", "Decide the corrections employees asked for, and approve or reject overtime, unscheduled work and incomplete days: one queue.", Manager, Hr) { NeedsEmployee = true },
        ]);

    // Getting attendance in, and what came in before it becomes a day: a file uploaded, then every punch as received, then as normalized.
    private static readonly NavSection Transactions = new(
        "Attendance data",
        [
            new NavItem("Upload attendance", "Uploads", "Index", "Upload a file exported from the time clock, in the format and layout of its integration.", Hr),
            new NavItem("Raw transactions", "RawTransactions", "Index", "Every punch exactly as the time clock or file sent it, with its status and the normalized punch it became.", Integration, Hr),
            new NavItem("Normalized transactions", "NormalizedTransactions", "Index", "Every punch after normalization: employee, device, event type, certainty, duplicates and flags.", Integration, Hr),
        ]);

    // What an integration is built from, in the order it is built: the company, its software, how its files are read, how data arrives, the kinds of device.
    // It is robeem's offering to every tenant and lives in the prime tenant: any integration administrator reads the payload formats and downloads
    // example files; only a platform administrator in the prime tenant maintains the catalog.
    private static readonly NavSection Catalog = new(
        "Vendor catalog",
        [
            new NavItem("Vendors", "Vendors", "Index", "The companies attendance can be received from.", Platform) { PrimeTenantOnly = true },
            new NavItem("Connectors", "Connectors", "Index", "The software and protocols of each vendor: their transports, the payload format their uploads are read by, and the code adapter, if any.", Platform) { PrimeTenantOnly = true },
            new NavItem("Payload formats", "PayloadFormats", "Index", "The layouts of the files an integration reads on manual upload: columns, date patterns and type labels. View them and download an example file; the prime tenant maintains them.", Integration, Platform),
            new NavItem("Transports", "Transports", "Index", "Rename the ways attendance reaches robeem, or switch one off for new integrations.", Platform) { PrimeTenantOnly = true },
            new NavItem("Device types", "DeviceTypes", "Index", "The kinds of punch device a device can be given.", Platform) { PrimeTenantOnly = true },
        ]);

    private static readonly NavSection PayrollSection = new(
        "Payroll",
        [
            new NavItem("Approved days", "Payroll", "Index", "The approved days payroll may pay for, before any decision, over the dates you give, with a CSV export. Compensation has the same days for each employee's own pay period, with the decisions.", Payroll) { TabOf = "Compensation" },
            new NavItem("Compensation", "Compensation", "Index", "Each employee's overtime, under time and penalties for their own pay period: decide each line (ignore, leave, overtime), see the balance, close the period.", Payroll),
            new NavItem("Pay cycles", "PayCycles", "Index", "How often each employee is paid, which gives their pay periods: a default and each employee's own.", Payroll),
            new NavItem("Company pay periods", "PayPeriods", "Index", "Pay periods that apply to every employee at once: create, close and reopen; closing ends payroll extraction of a period for all.", Payroll) { TabOf = "Compensation" },
        ]);

    // Devices are the machines: set one up from the vendor down, see them all, and map their employee ids. The integration is made for a device and has no screen.
    private static readonly NavSection Settings = new(
        "Settings",
        [
            new NavItem("Start date", "AttendanceSettings", "Index", "The date the punching started: attendance is not expected, accepted or looked for before it.", Hr),
            new NavItem("Devices", "Devices", "Index", "The punch devices of every integration, their time zones, and each device's employee-id mappings.", Integration),
            new NavItem("Agents", "Agents", "Index", "The programs installed in your offices that read the punch machines on the office network and send their punches here: make one, download it already configured for this tenant, see whether it is online.", Integration),
            new NavItem("Policies", "Policies", "Index", "Rounding, grace periods, overtime and correction rules: the tenant default and each schedule's own.", Hr),
            new NavItem("Rules", "Rules", "Index", "How a break is read from the punches of a device that sends no break type, and which findings become an exception: see the rules, change them on a draft, publish a new version.", Hr),
        ]);

    // How the system is running, and who did what.
    private static readonly NavSection SystemSection = new(
        "System",
        [
            new NavItem("Background jobs", "Jobs", "Index", "When the jobs that normalize punches, calculate days and sync integrations run next, how each run ended, and run one now.", Integration, Hr),
            new NavItem("Audit log", "Audit", "Index", "Who decided, changed or read what, newest first.", Hr),
            new NavItem("Load test employees", "TestEmployees", "Index", "Load made-up employees from a CSV file: their time schedule and team, and their numbers mapped to a device, so that a file of punches made for them is found.", Integration),
            new NavItem("Delete test employees", "DeleteTestEmployees", "Index", "Delete the employees of a CSV file, loaded as test employees, with everything of theirs: their punches, calculated days, exceptions and corrections.", Integration),
            new NavItem("Delete all data", "DataReset", "Index", "Delete everything imported or calculated for this tenant so that it can be imported again. The configuration is kept.", Integration),
        ]);

    public static IReadOnlyList<NavSection> Sections { get; } = [Me, MyWork, People, Transactions, PayrollSection, SystemSection, Settings, Catalog];

    /// <summary>
    /// The sections the actor may open, each with only the items it may open; empty sections are dropped.
    /// The menu and the start page both read this, so a screen the actor cannot open is shown nowhere. A tab of another screen is not listed.
    /// </summary>
    public static IReadOnlyList<NavSection> For(ICurrentActor actor, bool? isPrimeTenant = null) =>
        Sections
            .Select(group => group with { Items = group.Items.Where(item => item.TabOf is null && AccessTo(actor, item, isPrimeTenant) == NavAccess.Allowed).ToList() })
            .Where(group => group.Items.Count > 0)
            .ToList();

    /// <summary>Gets the screen of a controller, or null for one that is not in the menu (the tenant picker, the start page).</summary>
    public static NavItem? Find(string? controller) =>
        Sections.SelectMany(section => section.Items).FirstOrDefault(i => string.Equals(i.Controller, controller, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether the actor may open the screen. The same rule decides what the menu shows and what
    /// <see cref="ActorAccessFilter"/> lets through, so the two cannot disagree. While who the actor is
    /// stays unknown (the Api could not be asked, or production), everything is allowed and the Api decides. The same goes for
    /// which tenant it is (<paramref name="isPrimeTenant"/> null): only a tenant known not to be the prime one is refused a screen
    /// that manages platform data.
    /// </summary>
    public static NavAccess AccessTo(ICurrentActor actor, NavItem item, bool? isPrimeTenant = null)
    {
        if (item.PrimeTenantOnly && isPrimeTenant == false)
        {
            return NavAccess.NotInThisTenant;
        }

        if (item.Roles.Length > 0 && !actor.IsInAnyRole(item.Roles))
        {
            return NavAccess.MissingRole;
        }

        return item.NeedsEmployee && actor.Effective is { EmployeeId: null } && !actor.IsInRole(Hr)
            ? NavAccess.NeedsEmployee
            : NavAccess.Allowed;
    }
}
