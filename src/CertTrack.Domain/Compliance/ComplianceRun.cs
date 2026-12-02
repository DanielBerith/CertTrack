using CertTrack.Domain.Common;

namespace CertTrack.Domain.Compliance;

public enum RunTrigger
{
    Manual,
    Scheduled,
}

/// <summary>What one daily compliance run did and found.</summary>
public sealed record ComplianceRunSummary(
    int RecordsExpired,
    int ExpiryWarnings,
    ComplianceTally Employees,
    int NewlyNonCompliant);

/// <summary>A record of one daily run: which day it covered, who started it and what it found.</summary>
public sealed class ComplianceRun : AggregateRoot
{
    public const string EntityName = "Compliance run";
    public const int RunByMaxLength = 100;

    private ComplianceRun()
    {
    }

    public ComplianceRun(DateOnly runDate, RunTrigger trigger, string runBy, ComplianceRunSummary summary, DateTimeOffset now)
    {
        RunDate = runDate;
        Trigger = trigger;
        RunBy = Guard.Text(runBy, "Run by", RunByMaxLength);
        RanAt = now;
        RecordsExpired = summary.RecordsExpired;
        ExpiryWarnings = summary.ExpiryWarnings;
        EmployeesAssessed = summary.Employees.Employees;
        EmployeesCompliant = summary.Employees.Compliant;
        EmployeesExpiringSoon = summary.Employees.ExpiringSoon;
        EmployeesNonCompliant = summary.Employees.NonCompliant;
        NewlyNonCompliant = summary.NewlyNonCompliant;
    }

    public DateOnly RunDate { get; private set; }

    public RunTrigger Trigger { get; private set; }

    public string RunBy { get; private set; } = string.Empty;

    public DateTimeOffset RanAt { get; private set; }

    public int RecordsExpired { get; private set; }

    public int ExpiryWarnings { get; private set; }

    public int EmployeesAssessed { get; private set; }

    public int EmployeesCompliant { get; private set; }

    public int EmployeesExpiringSoon { get; private set; }

    public int EmployeesNonCompliant { get; private set; }

    public int NewlyNonCompliant { get; private set; }
}
