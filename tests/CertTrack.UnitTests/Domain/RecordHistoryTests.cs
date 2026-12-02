using CertTrack.Domain.Compliance;
using CertTrack.Domain.Records;

namespace CertTrack.UnitTests.Domain;

public class RecordHistoryTests
{
    private static readonly CertTrack.Domain.Certifications.Certification Yearly = TestData.Certification(1, validityMonths: 12);

    [Fact]
    public void Recording_a_renewal_supersedes_the_old_certificate()
    {
        var old = TestData.Record(1, Yearly, new DateOnly(2025, 6, 1));
        var renewal = TestData.Record(2, Yearly, new DateOnly(2026, 3, 1));

        var changes = RecordHistory.Settle([old, renewal], TestData.Today, TestData.Now);

        Assert.Equal([old], changes.Superseded);
        Assert.Empty(changes.Restored);
        Assert.Equal(RecordStatus.Superseded, old.Status);
        Assert.Equal(TestData.Today, old.SupersededOn);
        Assert.Equal(RecordStatus.Active, renewal.Status);
    }

    [Fact]
    public void Recording_an_older_certificate_supersedes_the_new_record_instead()
    {
        var current = TestData.Record(1, Yearly, new DateOnly(2026, 3, 1));
        var older = TestData.Record(2, Yearly, new DateOnly(2025, 6, 1));

        var changes = RecordHistory.Settle([current, older], TestData.Today, TestData.Now);

        Assert.Equal([older], changes.Superseded);
        Assert.Equal(RecordStatus.Active, current.Status);
    }

    [Fact]
    public void A_certificate_that_never_expires_wins_over_any_dated_one()
    {
        var dated = TestData.Record(1, Yearly, new DateOnly(2026, 3, 1));
        var permanentCertification = TestData.Certification(1, validityMonths: null);
        var permanent = TestData.Record(2, permanentCertification, new DateOnly(2020, 1, 1));

        RecordHistory.Settle([dated, permanent], TestData.Today, TestData.Now);

        Assert.Equal(RecordStatus.Superseded, dated.Status);
        Assert.Equal(RecordStatus.Active, permanent.Status);
    }

    [Fact]
    public void With_the_same_last_day_the_later_issue_stays_active()
    {
        var first = TestData.Record(1, Yearly, new DateOnly(2026, 1, 1));
        var shorter = TestData.Certification(1, validityMonths: 10);
        var later = TestData.Record(2, shorter, new DateOnly(2026, 3, 1));
        Assert.Equal(first.ValidUntil, later.ValidUntil);

        RecordHistory.Settle([first, later], TestData.Today, TestData.Now);

        Assert.Equal(RecordStatus.Superseded, first.Status);
        Assert.Equal(RecordStatus.Active, later.Status);
    }

    [Fact]
    public void A_settled_history_does_not_change()
    {
        var old = TestData.Record(1, Yearly, new DateOnly(2025, 6, 1));
        var renewal = TestData.Record(2, Yearly, new DateOnly(2026, 3, 1));
        RecordHistory.Settle([old, renewal], TestData.Today, TestData.Now);

        var changes = RecordHistory.Settle([old, renewal], TestData.Today, TestData.Now);

        Assert.False(changes.Any);
    }

    [Fact]
    public void Revoking_the_renewal_brings_the_old_certificate_back()
    {
        var old = TestData.Record(1, Yearly, new DateOnly(2025, 6, 1));
        var renewal = TestData.Record(2, Yearly, new DateOnly(2026, 3, 1));
        RecordHistory.Settle([old, renewal], TestData.Today, TestData.Now);

        renewal.Revoke("hr1", "Wrong certificate", TestData.Now);
        var changes = RecordHistory.Settle([old, renewal], TestData.Today, TestData.Now);

        Assert.Equal([old], changes.Restored);
        Assert.Empty(changes.Expired);
        Assert.Equal(RecordStatus.Active, old.Status);
        Assert.Null(old.SupersededOn);
        Assert.False(old.HasDomainEvents);
    }

    [Fact]
    public void Only_the_longest_lasting_superseded_certificate_comes_back()
    {
        var oldest = TestData.Record(1, Yearly, new DateOnly(2025, 4, 1));
        var middle = TestData.Record(2, Yearly, new DateOnly(2025, 9, 1));
        var newest = TestData.Record(3, Yearly, new DateOnly(2026, 3, 1));
        RecordHistory.Settle([oldest, middle], TestData.Today, TestData.Now);
        RecordHistory.Settle([oldest, middle, newest], TestData.Today, TestData.Now);

        newest.Revoke("hr1", "Wrong certificate", TestData.Now);
        RecordHistory.Settle([oldest, middle, newest], TestData.Today, TestData.Now);

        Assert.Equal(RecordStatus.Superseded, oldest.Status);
        Assert.Equal(RecordStatus.Active, middle.Status);
    }

    [Fact]
    public void A_certificate_brought_back_after_its_last_day_is_expired_with_an_event()
    {
        var old = TestData.Record(1, Yearly, new DateOnly(2025, 3, 1), today: new DateOnly(2025, 12, 1));
        var renewal = TestData.Record(2, Yearly, new DateOnly(2026, 2, 1));
        RecordHistory.Settle([old, renewal], new DateOnly(2026, 2, 1), TestData.Now);

        renewal.Revoke("hr1", "Wrong certificate", TestData.Now);
        var changes = RecordHistory.Settle([old, renewal], TestData.Today, TestData.Now);

        Assert.Equal([old], changes.Restored);
        Assert.Equal([old], changes.Expired);
        Assert.Equal(RecordStatus.Expired, old.Status);
        Assert.IsType<CertificationExpired>(Assert.Single(old.DequeueDomainEvents()));
    }

    [Fact]
    public void Expired_and_revoked_certificates_are_left_alone()
    {
        var history = TestData.Record(1, Yearly, new DateOnly(2023, 1, 1));
        var revoked = TestData.Record(2, Yearly, new DateOnly(2026, 3, 10));
        revoked.Revoke("hr1", "Error", TestData.Now);

        var changes = RecordHistory.Settle([history, revoked], TestData.Today, TestData.Now);

        Assert.False(changes.Any);
        Assert.Equal(RecordStatus.Expired, history.Status);
        Assert.Equal(RecordStatus.Revoked, revoked.Status);
    }

    [Fact]
    public void Records_of_different_employees_cannot_be_settled_together()
    {
        var first = TestData.Record(1, Yearly, TestData.Today, employeeId: 1);
        var second = TestData.Record(2, Yearly, TestData.Today, employeeId: 2);

        Assert.Throws<ArgumentException>(() => RecordHistory.Settle([first, second], TestData.Today, TestData.Now));
    }

    [Fact]
    public void No_records_means_no_changes() =>
        Assert.Same(HistoryChanges.None, RecordHistory.Settle([], TestData.Today, TestData.Now));
}
