using CertTrack.Domain.Common;

namespace CertTrack.Domain.Departments;

/// <summary>A department employees belong to; the compliance report is broken down by department.</summary>
public sealed class Department : Entity
{
    public const string EntityName = "Department";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    private Department()
    {
    }

    public Department(string code, string name, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Name = Guard.Text(name, "Name", NameMaxLength);
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public void Rename(string name) => Name = Guard.Text(name, "Name", NameMaxLength);
}
