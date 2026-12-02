using CertTrack.Domain.Common;

namespace CertTrack.Domain.Certifications;

/// <summary>An entry in the certification catalogue: how long a certificate lasts and when to start renewing it.</summary>
public sealed class Certification : Entity
{
    public const string EntityName = "Certification";
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 150;
    public const int MaxValidityMonths = 120;
    public const int MaxRenewalWindowDays = 365;
    public const int DefaultRenewalWindowDays = 30;

    private Certification()
    {
    }

    public Certification(string code, string name, int? validityMonths, int renewalWindowDays, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        SetDetails(name, validityMonths, renewalWindowDays);
        IsActive = true;
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>Months a certificate stays valid after its issue date; null when it never expires.</summary>
    public int? ValidityMonths { get; private set; }

    /// <summary>Days before the last valid day from which a certificate counts as expiring soon.</summary>
    public int RenewalWindowDays { get; private set; }

    /// <summary>False once retired: a retired certification can no longer be required or recorded.</summary>
    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool Expires => ValidityMonths is not null;

    /// <summary>Changes the details. A new validity applies to certificates recorded from now on.</summary>
    public void Update(string name, int? validityMonths, int renewalWindowDays) =>
        SetDetails(name, validityMonths, renewalWindowDays);

    public DateOnly? ValidUntil(DateOnly issueDate) => CertificationValidity.ValidUntil(issueDate, ValidityMonths);

    /// <summary>Retires the certification. Roles that still require it must drop the requirement first.</summary>
    public void Retire(int requiringRoles)
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("certification_already_retired", $"Certification {Code} is already retired.");
        }

        if (requiringRoles > 0)
        {
            var noun = requiringRoles == 1 ? "role" : "roles";
            throw new BusinessRuleException(
                "certification_still_required",
                $"Certification {Code} is required by {requiringRoles} {noun} and cannot be retired.");
        }

        IsActive = false;
    }

    public void Reinstate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException("certification_not_retired", $"Certification {Code} is not retired.");
        }

        IsActive = true;
    }

    public void EnsureActive()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("certification_retired", $"Certification {Code} is retired.");
        }
    }

    /// <summary>The renewal window used when none is given: 30 days, or less for a short validity.</summary>
    public static int DefaultRenewalWindowFor(int? validityMonths) =>
        validityMonths is { } months ? Math.Min(DefaultRenewalWindowDays, MaxRenewalWindowFor(months)) : 0;

    /// <summary>
    /// The longest renewal window a validity allows. A validity of a month lasts at least 28 days, so a window
    /// of up to 28 days a month less two leaves every new certificate valid, and not expiring soon, on its first day.
    /// </summary>
    public static int MaxRenewalWindowFor(int validityMonths) => Math.Min(MaxRenewalWindowDays, (validityMonths * 28) - 2);

    /// <summary>
    /// Sets the details. A certification that never expires has no renewal window. Otherwise the window must
    /// be shorter than the validity, or a new certificate would count as expiring soon from its first day.
    /// </summary>
    private void SetDetails(string name, int? validityMonths, int renewalWindowDays)
    {
        Name = Guard.Text(name, "Name", NameMaxLength);
        Guard.Range(renewalWindowDays, "Renewal window", 0, MaxRenewalWindowDays);
        if (validityMonths is not { } months)
        {
            ValidityMonths = null;
            RenewalWindowDays = 0;
            return;
        }

        ValidityMonths = Guard.Range(months, "Validity", 1, MaxValidityMonths);
        if (renewalWindowDays > MaxRenewalWindowFor(months))
        {
            throw new BusinessRuleException(
                "renewal_window_too_long",
                $"A renewal window of {renewalWindowDays} days is too long for a validity of {months} month(s); the most is {MaxRenewalWindowFor(months)} days.");
        }

        RenewalWindowDays = renewalWindowDays;
    }
}
