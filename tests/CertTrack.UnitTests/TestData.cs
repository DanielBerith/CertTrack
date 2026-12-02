using System.Reflection;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Common;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Employees;
using CertTrack.Domain.Records;
using CertTrack.Domain.Roles;

namespace CertTrack.UnitTests;

internal static class TestData
{
    public const int Warehouse = 1;
    public const int Laboratory = 2;

    public static readonly DateTimeOffset Now = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 3, 16);

    public static T WithId<T>(T entity, int id)
        where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id), BindingFlags.Instance | BindingFlags.Public)!.SetValue(entity, id);
        return entity;
    }

    public static Certification Certification(int id, int? validityMonths = 12, int renewalWindowDays = 30, string code = "CERT") =>
        WithId(new Certification($"{code}{id}", $"Certification {id}", validityMonths, renewalWindowDays, Now), id);

    public static Role Role(int id, params Certification[] required)
    {
        var role = WithId(new Role($"ROLE{id}", $"Role {id}", null, Now), id);
        foreach (var certification in required)
        {
            role.Require(certification, Today);
        }

        return role;
    }

    public static Employee Employee(int id = 1, int department = Warehouse, params int[] roleIds)
    {
        var employee = WithId(new Employee($"E{id:000}", $"Employee {id:000}", $"employee{id:000}@example.com", department, Now), id);
        foreach (var roleId in roleIds)
        {
            employee.AssignRole(roleId, Today);
        }

        return employee;
    }

    /// <summary>A certificate recorded today for <paramref name="certification"/>, issued on <paramref name="issueDate"/>.</summary>
    public static CertificationRecord Record(int id, Certification certification, DateOnly issueDate, int employeeId = 1, DateOnly? today = null) =>
        WithId(new CertificationRecord(employeeId, certification, issueDate, null, "hr1", today ?? Today, Now), id);

    /// <summary>A certificate of a 12-month certification whose last valid day is <paramref name="validUntil"/>.</summary>
    public static CertificationRecord RecordValidUntil(int id, Certification certification, DateOnly validUntil, int employeeId = 1)
    {
        var issueDate = validUntil.AddDays(1).AddMonths(-certification.ValidityMonths!.Value);
        var record = Record(id, certification, issueDate, employeeId, today: issueDate);
        Assert.Equal(validUntil, record.ValidUntil);
        return record;
    }

    public static RecordSnapshot Snapshot(int recordId, int certificationId, DateOnly issueDate, DateOnly? validUntil, bool revoked = false) =>
        new(recordId, certificationId, issueDate, validUntil, revoked);

    public static RequiredCertification Required(int certificationId, int renewalWindowDays = 30) => new(certificationId, renewalWindowDays);

    public static TEvent SingleEvent<TEvent>(AggregateRoot aggregate)
        where TEvent : IDomainEvent =>
        Assert.IsType<TEvent>(Assert.Single(aggregate.DequeueDomainEvents()));
}
