namespace CertTrack.Domain.Certifications;

public enum ValidityState
{
    Valid,
    ExpiringSoon,
    Expired,
}

/// <summary>
/// How long a certificate lasts. A certificate issued on 16 March 2026 with a validity of 12 months is
/// valid until 15 March 2027 inclusive and expired from 16 March 2027. When the anniversary day does not
/// exist in its month, the certificate is valid to the end of that month: one issued on 31 January for a
/// month is valid until the last day of February. It counts as expiring soon when the days left until the
/// last valid day are within the certification's renewal window.
/// </summary>
public static class CertificationValidity
{
    /// <summary>The last day the certificate is valid, or null when it never expires.</summary>
    public static DateOnly? ValidUntil(DateOnly issueDate, int? validityMonths)
    {
        if (validityMonths is not { } months)
        {
            return null;
        }

        var anniversary = issueDate.AddMonths(months);
        return anniversary.Day == issueDate.Day ? anniversary.AddDays(-1) : anniversary;
    }

    /// <summary>Days from <paramref name="asOf"/> to the last valid day: 0 on the last day, negative once expired.</summary>
    public static int DaysRemaining(DateOnly validUntil, DateOnly asOf) => validUntil.DayNumber - asOf.DayNumber;

    public static ValidityState StateOn(DateOnly? validUntil, int renewalWindowDays, DateOnly asOf)
    {
        if (validUntil is not { } lastDay)
        {
            return ValidityState.Valid;
        }

        var remaining = DaysRemaining(lastDay, asOf);
        if (remaining < 0)
        {
            return ValidityState.Expired;
        }

        return remaining <= renewalWindowDays ? ValidityState.ExpiringSoon : ValidityState.Valid;
    }
}
