using CertTrack.Application.Abstractions;
using CertTrack.Application.Certifications;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Application.Departments;
using CertTrack.Application.Employees;
using CertTrack.Application.Records;
using CertTrack.Application.Roles;
using CertTrack.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Infrastructure.Seeding;

/// <summary>
/// Loads sample data into an empty database. The data is entered as of <see cref="HistoryDays"/> days ago and
/// today's compliance run follows, so that every case is present: compliant employees, a certificate
/// expiring soon, a certificate the run marks as expired, a missing certification, a renewal that
/// superseded the old certificate, a revoked renewal that brought the old one back, history entered
/// already expired, a certificate that never expires, an employee without roles, an inactive employee
/// and a retired certification.
/// </summary>
public sealed class DataSeeder(AppDbContext db, TimeProvider timeProvider)
{
    public const int HistoryDays = 30;

    private readonly Dictionary<string, int> _departments = [];
    private readonly Dictionary<string, int> _certifications = [];
    private readonly Dictionary<string, int> _roles = [];
    private readonly Dictionary<string, int> _employees = [];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.Departments.AnyAsync(cancellationToken))
        {
            return;
        }

        var past = new ShiftedTimeProvider(timeProvider, TimeSpan.FromDays(-HistoryDays));
        var assessor = new ComplianceAssessor(db, past);
        var today = timeProvider.Today();

        var departments = new DepartmentService(db, past);
        foreach (var (code, name) in new[] { ("WH", "Warehouse"), ("LAB", "Laboratory"), ("ADM", "Administration"), ("OPS", "Operations") })
        {
            _departments[code] = (await departments.CreateAsync(new CreateDepartmentRequest(code, name), cancellationToken)).Id;
        }

        var certifications = new CertificationService(db, assessor, past);
        foreach (var (code, name, months, window) in new (string, string, int?, int?)[]
        {
            ("INDUCTION", "Site safety induction", null, null),
            ("FIRST-AID", "First aid level 1", 36, 60),
            ("FORKLIFT", "Forklift operator licence", 24, 30),
            ("FIRE-WARDEN", "Fire warden", 12, 30),
            ("HAZMAT", "Hazardous materials handling", 24, 45),
            ("LEGACY-SAFETY", "Legacy safety course", 12, 30),
        })
        {
            _certifications[code] = (await certifications.CreateAsync(new CreateCertificationRequest(code, name, months, window), cancellationToken)).Id;
        }

        var roles = new RoleService(db, assessor, past);
        foreach (var (code, name, description, required) in new[]
        {
            ("WH-OPERATOR", "Warehouse operator", "Moves and stores goods with lifting equipment.", new[] { "INDUCTION", "FIRST-AID", "FORKLIFT" }),
            ("LAB-TECH", "Laboratory technician", "Handles samples and chemicals.", new[] { "INDUCTION", "HAZMAT" }),
            ("WARDEN", "Fire warden", "Leads evacuation of a floor.", new[] { "FIRE-WARDEN", "FIRST-AID" }),
            ("OFFICE", "Office staff", null, new[] { "INDUCTION" }),
        })
        {
            var request = new CreateRoleRequest(code, name, description, required.Select(c => _certifications[c]).ToList());
            _roles[code] = (await roles.CreateAsync(request, cancellationToken)).Id;
        }

        var employees = new EmployeeService(db, assessor, past);
        foreach (var (number, department) in new[]
        {
            ("E001", "WH"), ("E002", "WH"), ("E003", "WH"), ("E004", "LAB"), ("E005", "LAB"),
            ("E006", "ADM"), ("E007", "ADM"), ("E008", "OPS"), ("E009", "OPS"), ("E010", "OPS"),
        })
        {
            var label = number[1..];
            var request = new CreateEmployeeRequest(number, $"Employee {label}", $"employee{label}@example.com", _departments[department], null);
            _employees[number] = (await employees.CreateAsync(request, cancellationToken)).Id;
        }

        var records = new RecordService(db, assessor, past, new SeedActor("hr1"));
        async Task<int> Record(string employee, string certification, DateOnly issueDate, string? number = null) =>
            (await records.CreateAsync(new CreateRecordRequest(_employees[employee], _certifications[certification], issueDate, number), cancellationToken)).Id;
        DateOnly ValidUntil(DateOnly lastDay, int months) => lastDay.AddDays(1).AddMonths(-months);

        await Record("E001", "INDUCTION", today.AddDays(-400));
        await Record("E001", "FIRST-AID", today.AddDays(-200), "FA-1001");
        await Record("E001", "FORKLIFT", today.AddDays(-100), "FL-2001");

        await Record("E002", "INDUCTION", today.AddDays(-750));
        await Record("E002", "FIRST-AID", today.AddDays(-300), "FA-1002");
        await Record("E002", "FORKLIFT", ValidUntil(today.AddDays(20), 24), "FL-2002");

        await Record("E003", "INDUCTION", today.AddDays(-500));
        await Record("E003", "FORKLIFT", today.AddDays(-60), "FL-2003");
        await Record("E003", "FIRE-WARDEN", today.AddDays(-90));
        await Record("E003", "FIRST-AID", ValidUntil(today.AddDays(-10), 36), "FA-1003");

        await Record("E004", "INDUCTION", today.AddDays(-45));

        await Record("E005", "INDUCTION", today.AddDays(-800));
        await Record("E005", "HAZMAT", ValidUntil(today, 24), "HZ-3001");
        await Record("E005", "HAZMAT", today.AddDays(-35), "HZ-3002");

        await Record("E006", "INDUCTION", today.AddDays(-1000));

        await Record("E007", "INDUCTION", today.AddDays(-600));
        await Record("E007", "FIRST-AID", today.AddDays(-150), "FA-1007");
        await Record("E007", "FIRE-WARDEN", ValidUntil(today.AddDays(35), 12));
        var mistaken = await Record("E007", "FIRE-WARDEN", today.AddDays(-32));
        await new RecordService(db, assessor, past, new SeedActor("hr2"))
            .RevokeAsync(mistaken, new RevokeRecordRequest("Entered for the wrong employee"), cancellationToken);

        await Record("E008", "INDUCTION", today.AddDays(-1500));
        await Record("E008", "LEGACY-SAFETY", today.AddDays(-900));

        await Record("E009", "INDUCTION", today.AddDays(-300));
        await Record("E009", "FORKLIFT", today.AddDays(-1000), "FL-1999");
        await Record("E009", "FORKLIFT", today.AddDays(-200), "FL-2009");
        await Record("E009", "FIRST-AID", ValidUntil(today.AddDays(45), 36), "FA-1009");

        foreach (var (employee, role) in new[]
        {
            ("E001", "WH-OPERATOR"), ("E002", "WH-OPERATOR"), ("E003", "WH-OPERATOR"), ("E003", "WARDEN"),
            ("E004", "LAB-TECH"), ("E005", "LAB-TECH"), ("E006", "OFFICE"), ("E007", "OFFICE"), ("E007", "WARDEN"),
            ("E008", "OFFICE"), ("E009", "WH-OPERATOR"),
        })
        {
            await employees.AssignRoleAsync(_employees[employee], new AssignRoleRequest(_roles[role]), cancellationToken);
        }

        await employees.DeactivateAsync(_employees["E008"], cancellationToken);
        await certifications.RetireAsync(_certifications["LEGACY-SAFETY"], cancellationToken);

        var run = new ComplianceRunService(db, new ComplianceAssessor(db, timeProvider), timeProvider, new SystemUser());
        await run.RunDueAsync(SystemUser.ActorName, cancellationToken);
    }

    /// <summary>A clock a fixed time away from another, used to enter the sample history in the past.</summary>
    private sealed class ShiftedTimeProvider(TimeProvider inner, TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow() + shift;
    }

    private sealed class SeedActor(string name) : ICurrentUser
    {
        public string Name { get; } = name;
    }
}
