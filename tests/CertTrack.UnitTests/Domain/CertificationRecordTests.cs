using CertTrack.Domain.Common;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Records;

namespace CertTrack.UnitTests.Domain;

public class CertificationRecordTests
{
    private static readonly CertTrack.Domain.Certifications.Certification Yearly = TestData.Certification(1, validityMonths: 12, renewalWindowDays: 30);

    [Fact]
    public void A_record_takes_its_expiry_from_the_certification()
    {
        var record = new CertificationRecord(4, Yearly, new DateOnly(2026, 1, 10), " FA-0001 ", "hr1", TestData.Today, TestData.Now);

        Assert.Equal(4, record.EmployeeId);
        Assert.Equal(1, record.CertificationId);
        Assert.Equal(new DateOnly(2027, 1, 9), record.ValidUntil);
        Assert.Equal("FA-0001", record.CertificateNumber);
        Assert.Equal(RecordStatus.Active, record.Status);
        Assert.Equal("hr1", record.RecordedBy);
        Assert.Equal(TestData.Now, record.RecordedAt);
        Assert.Equal(299, record.DaysRemaining(TestData.Today));
    }

    [Fact]
    public void A_certificate_that_never_expires_has_no_last_day()
    {
        var record = TestData.Record(1, TestData.Certification(2, validityMonths: null), new DateOnly(2010, 5, 1));

        Assert.Null(record.ValidUntil);
        Assert.Null(record.DaysRemaining(TestData.Today));
        Assert.False(record.IsPastValidity(TestData.Today.AddYears(50)));
    }

    [Fact]
    public void A_certificate_issued_after_today_is_refused()
    {
        var error = Assert.Throws<BusinessRuleException>(() => TestData.Record(1, Yearly, TestData.Today.AddDays(1)));

        Assert.Equal("issue_date_in_future", error.Code);
        Assert.Equal("The issue date 2026-03-17 is after today.", error.Message);
    }

    [Fact]
    public void A_retired_certification_cannot_be_recorded()
    {
        var retired = TestData.Certification(3);
        retired.Retire(0);

        Assert.Equal("certification_retired", Assert.Throws<BusinessRuleException>(() => TestData.Record(1, retired, TestData.Today)).Code);
    }

    [Fact]
    public void A_certificate_that_ended_before_today_is_kept_as_expired_history_without_an_event()
    {
        var record = TestData.Record(1, Yearly, new DateOnly(2024, 1, 1));

        Assert.Equal(RecordStatus.Expired, record.Status);
        Assert.False(record.HasDomainEvents);
    }

    [Fact]
    public void A_certificate_on_its_last_day_is_still_active()
    {
        var record = TestData.Record(1, Yearly, new DateOnly(2025, 3, 17));

        Assert.Equal(TestData.Today, record.ValidUntil);
        Assert.Equal(RecordStatus.Active, record.Status);
    }

    [Fact]
    public void Expiring_a_certificate_past_its_last_day_raises_an_event()
    {
        var record = TestData.RecordValidUntil(7, Yearly, TestData.Today.AddDays(-1), employeeId: 4);

        record.Expire(TestData.Today, TestData.Now);

        Assert.Equal(RecordStatus.Expired, record.Status);
        var expired = TestData.SingleEvent<CertificationExpired>(record);
        Assert.Equal(new CertificationExpired(7, 4, 1, TestData.Today.AddDays(-1), TestData.Now), expired);
    }

    [Fact]
    public void A_certificate_still_valid_cannot_be_expired()
    {
        var record = TestData.RecordValidUntil(7, Yearly, TestData.Today);

        var error = Assert.Throws<BusinessRuleException>(() => record.Expire(TestData.Today, TestData.Now));

        Assert.Equal("record_not_expired", error.Code);
    }

    [Fact]
    public void A_certificate_that_never_expires_cannot_be_expired()
    {
        var record = TestData.Record(1, TestData.Certification(2, validityMonths: null), new DateOnly(2010, 5, 1));

        Assert.Throws<BusinessRuleException>(() => record.Expire(TestData.Today, TestData.Now));
    }

    [Fact]
    public void Entering_the_renewal_window_raises_one_warning()
    {
        var record = TestData.RecordValidUntil(7, Yearly, TestData.Today.AddDays(30), employeeId: 4);

        Assert.True(record.WarnIfExpiring(TestData.Today, 30, TestData.Now));
        Assert.False(record.WarnIfExpiring(TestData.Today.AddDays(1), 30, TestData.Now));

        Assert.True(record.ExpiryWarningRaised);
        var warning = TestData.SingleEvent<CertificationExpiring>(record);
        Assert.Equal(new CertificationExpiring(7, 4, 1, TestData.Today.AddDays(30), 30, TestData.Now), warning);
    }

    [Fact]
    public void No_warning_is_raised_outside_the_window_or_after_the_last_day()
    {
        var record = TestData.RecordValidUntil(7, Yearly, TestData.Today.AddDays(31));

        Assert.False(record.WarnIfExpiring(TestData.Today, 30, TestData.Now));
        Assert.False(record.WarnIfExpiring(TestData.Today.AddDays(32), 30, TestData.Now));
        Assert.False(record.ExpiryWarningRaised);
    }

    [Fact]
    public void No_warning_is_raised_for_a_certificate_that_never_expires_or_is_no_longer_active()
    {
        var permanent = TestData.Record(1, TestData.Certification(2, validityMonths: null), new DateOnly(2010, 5, 1));
        var revoked = TestData.RecordValidUntil(2, Yearly, TestData.Today.AddDays(5));
        revoked.Revoke("hr1", "Recorded in error", TestData.Now);

        Assert.False(permanent.WarnIfExpiring(TestData.Today, 365, TestData.Now));
        Assert.False(revoked.WarnIfExpiring(TestData.Today, 30, TestData.Now));
    }

    [Fact]
    public void Revoking_records_who_why_and_when()
    {
        var record = TestData.Record(1, Yearly, TestData.Today);

        record.Revoke("hr2", " Wrong employee ", TestData.Now);

        Assert.Equal(RecordStatus.Revoked, record.Status);
        Assert.Equal("hr2", record.RevokedBy);
        Assert.Equal("Wrong employee", record.RevocationReason);
        Assert.Equal(TestData.Now, record.RevokedAt);
        Assert.True(record.Snapshot.IsRevoked);
        Assert.Empty(record.AllowedTransitions);
    }

    [Fact]
    public void Revoking_needs_a_reason()
    {
        var record = TestData.Record(1, Yearly, TestData.Today);

        Assert.Equal("required", Assert.Throws<BusinessRuleException>(() => record.Revoke("hr1", " ", TestData.Now)).Code);
        Assert.Equal(RecordStatus.Active, record.Status);
    }

    [Fact]
    public void A_revoked_certificate_cannot_be_revoked_again()
    {
        var record = TestData.Record(1, Yearly, TestData.Today);
        record.Revoke("hr1", "Error", TestData.Now);

        var error = Assert.Throws<InvalidStatusTransitionException>(() => record.Revoke("hr1", "Again", TestData.Now));

        Assert.Equal("invalid_status_transition", error.Code);
    }

    [Fact]
    public void Superseding_and_restoring_move_between_active_and_superseded()
    {
        var record = TestData.Record(1, Yearly, TestData.Today);

        record.Supersede(TestData.Today);
        Assert.Equal(RecordStatus.Superseded, record.Status);
        Assert.Equal(TestData.Today, record.SupersededOn);
        Assert.Equal([RecordStatus.Active, RecordStatus.Revoked], record.AllowedTransitions);

        record.Restore();
        Assert.Equal(RecordStatus.Active, record.Status);
        Assert.Null(record.SupersededOn);
    }

    [Fact]
    public void An_expired_certificate_can_only_be_revoked()
    {
        var record = TestData.Record(1, Yearly, new DateOnly(2024, 1, 1));

        Assert.Equal([RecordStatus.Revoked], record.AllowedTransitions);
        Assert.Throws<InvalidStatusTransitionException>(() => record.Supersede(TestData.Today));
        Assert.Throws<InvalidStatusTransitionException>(record.Restore);
    }

    [Fact]
    public void The_snapshot_carries_what_compliance_needs()
    {
        var record = TestData.Record(9, Yearly, new DateOnly(2026, 1, 10));

        Assert.Equal(new RecordSnapshot(9, 1, new DateOnly(2026, 1, 10), new DateOnly(2027, 1, 9), false), record.Snapshot);
    }
}
