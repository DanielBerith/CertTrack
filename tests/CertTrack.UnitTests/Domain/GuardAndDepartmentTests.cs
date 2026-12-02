using CertTrack.Domain.Common;
using CertTrack.Domain.Departments;

namespace CertTrack.UnitTests.Domain;

public class GuardAndDepartmentTests
{
    [Fact]
    public void Text_is_trimmed_and_limited()
    {
        Assert.Equal("Name", Guard.Text("  Name ", "Name", 4));
        Assert.Equal("too_long", Assert.Throws<BusinessRuleException>(() => Guard.Text("Names", "Name", 4)).Code);
        Assert.Equal("Name is required.", Assert.Throws<BusinessRuleException>(() => Guard.Text("  ", "Name", 4)).Message);
    }

    [Fact]
    public void Optional_text_turns_blanks_into_nothing()
    {
        Assert.Null(Guard.OptionalText(null, "Note", 10));
        Assert.Null(Guard.OptionalText("   ", "Note", 10));
        Assert.Equal("Note", Guard.OptionalText(" Note ", "Note", 10));
    }

    [Theory]
    [InlineData("wh-1", "WH-1")]
    [InlineData(" Lab ", "LAB")]
    public void Codes_are_upper_cased(string value, string expected) =>
        Assert.Equal(expected, Guard.Code(value, "Code", 20));

    [Fact]
    public void Ranges_include_both_ends()
    {
        Assert.Equal(1, Guard.Range(1, "Months", 1, 12));
        Assert.Equal(12, Guard.Range(12, "Months", 1, 12));
        Assert.Equal("Months must be between 1 and 12.", Assert.Throws<BusinessRuleException>(() => Guard.Range(13, "Months", 1, 12)).Message);
    }

    [Fact]
    public void A_department_has_a_code_and_a_name_that_can_change()
    {
        var department = new Department("wh", " Warehouse ", TestData.Now);

        department.Rename("Main warehouse");

        Assert.Equal("WH", department.Code);
        Assert.Equal("Main warehouse", department.Name);
        Assert.Equal(TestData.Now, department.CreatedAt);
    }
}
