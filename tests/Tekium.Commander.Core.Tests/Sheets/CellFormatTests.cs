using System.Globalization;
using Tekium.Commander.Core.Sheets;
using Xunit;

namespace Tekium.Commander.Core.Tests.Sheets;

public sealed class CellFormatTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    private static string Format(string code, double value, CultureInfo? culture = null, bool date1904 = false) =>
        CellFormat.Parse(code).Format(value, date1904, culture ?? English).Text;

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1, "1")]
    [InlineData(-1.5, "-1.5")]
    [InlineData(0.1, "0.1")]
    [InlineData(1234567.891, "1234567.891")]
    [InlineData(123456.789012345, "123456.789")]
    [InlineData(0.123456789012, "0.123456789")]
    [InlineData(1e11, "1E+11")]
    [InlineData(123456789012, "1.23457E+11")]
    [InlineData(0.1 + 0.2, "0.3")]
    [InlineData(0.00001, "0.00001")]
    [InlineData(0.000123456789, "0.000123457")]
    [InlineData(1.234567e-7, "1.23457E-07")]
    [InlineData(99999999999, "99999999999")]
    public void GeneralShowsWhatFitsInElevenCharacters(double value, string expected)
    {
        Assert.Equal(expected, Format("General", value));
    }

    [Fact]
    public void GeneralWritesTheUsersDecimalSeparator()
    {
        Assert.Equal("1234,5", Format("General", 1234.5, Spanish));
    }

    [Theory]
    [InlineData("0", 2.5, "3")]
    [InlineData("0", -2.5, "-3")]
    [InlineData("0.00", 1.005, "1.01")]
    [InlineData("0.00", 3, "3.00")]
    [InlineData("#,##0", 1234567, "1,234,567")]
    [InlineData("#,##0", 5, "5")]
    [InlineData("0,000", 5, "0,005")]
    [InlineData("#,##0.00", -1234.5, "-1,234.50")]
    [InlineData("#.##", 0.5, ".5")]
    [InlineData("0.0#", 1.5, "1.5")]
    [InlineData("0.0#", 1.257, "1.26")]
    [InlineData("000", 7, "007")]
    [InlineData("0%", 0.256, "26%")]
    [InlineData("0.0%", 0.256, "25.6%")]
    [InlineData("#,##0,", 1234567, "1,235")]
    [InlineData("0.0,,\"M\"", 1234567, "1.2M")]
    [InlineData("000-00-0000", 123456789, "123-45-6789")]
    [InlineData("\"$\"#,##0.00", 12.5, "$12.50")]
    [InlineData("$#,##0", 12, "$12")]
    [InlineData("[$€-2] #,##0.00", 12.5, "€ 12.50")]
    [InlineData("0.00E+00", 12345, "1.23E+04")]
    [InlineData("0.00E+00", 0.00012345, "1.23E-04")]
    [InlineData("##0.0E+0", 12345, "12.3E+3")]
    [InlineData("# ?/?", 1.25, "1 1/4")]
    [InlineData("# ?/?", 3.14159, "3 1/7")]
    [InlineData("0.000123456789", 0.000123456789, "0.000123456789")]
    [InlineData("# ?/8", 0.5, " 4/8")]
    [InlineData("?/?", 0.75, "3/4")]
    [InlineData("0_);(0)", 5, "5 ")]
    [InlineData("\\(0\\)", 5, "(5)")]
    [InlineData("0 \"units\"", 3, "3 units")]
    [InlineData("General \"kg\"", 3, "3 kg")]
    public void NumbersFollowTheirFormat(string code, double value, string expected)
    {
        Assert.Equal(expected, Format(code, value));
    }

    [Theory]
    [InlineData("#,##0.00", 1234.5, "1.234,50")]
    [InlineData("0.0%", 0.256, "25,6%")]
    public void SeparatorsAreTheUsers(string code, double value, string expected)
    {
        Assert.Equal(expected, Format(code, value, Spanish));
    }

    [Theory]
    [InlineData(5, "5.00")]
    [InlineData(-5, "(5.00)")]
    [InlineData(0, "-")]
    public void SectionsPickPositiveNegativeAndZero(double value, string expected)
    {
        Assert.Equal(expected, Format("0.00;(0.00);\"-\"", value));
    }

    [Theory]
    [InlineData(5, "5")]
    [InlineData(-5, "5")]
    public void ANegativeSectionWritesNoSignOfItsOwn(double value, string expected)
    {
        Assert.Equal(expected, Format("0;0", value));
    }

    [Theory]
    [InlineData(50, "low 50")]
    [InlineData(150, "high 150")]
    [InlineData(-3, "-low 3")]
    // The minus goes in front of everything the section writes, as "$#,##0" writes -5 as "-$5".
    public void ConditionsPickTheSection(double value, string expected)
    {
        Assert.Equal(expected, Format("[<100]\"low \"0;\"high \"0", value));
    }

    [Fact]
    public void ASectionCanGiveAColour()
    {
        FormattedCell negative = CellFormat.Parse("0;[Red]-0").Format(-4, false, English);
        FormattedCell positive = CellFormat.Parse("0;[Red]-0").Format(4, false, English);

        Assert.Equal(("-4", (uint?)0xFFFF0000), (negative.Text, negative.Color));
        Assert.Null(positive.Color);
    }

    [Fact]
    public void AnEmptySectionHidesTheValue()
    {
        Assert.Equal(string.Empty, Format("0;-0;;@", 0));
        Assert.Equal(string.Empty, Format(";;;", 12));
    }

    [Theory]
    [InlineData("@", "abc", "abc")]
    [InlineData("\"Name: \"@", "abc", "Name: abc")]
    [InlineData("0;-0;0;\"<\"@\">\"", "abc", "<abc>")]
    [InlineData("0.00", "abc", "abc")]
    [InlineData(";;;", "abc", "")]
    public void TextTakesTheTextSection(string code, string text, string expected)
    {
        Assert.Equal(expected, CellFormat.Parse(code).FormatText(text));
    }

    [Theory]
    [InlineData("yyyy-mm-dd", 45292, "2024-01-01")]
    [InlineData("d/m/yy", 45351, "29/2/24")]
    [InlineData("dd/mm/yyyy hh:mm", 45292.5, "01/01/2024 12:00")]
    [InlineData("mmm d, yyyy", 45292, "Jan 1, 2024")]
    [InlineData("mmmm", 45292, "January")]
    [InlineData("mmmmm", 45292, "J")]
    [InlineData("dddd", 45292, "Monday")]
    [InlineData("ddd", 45292, "Mon")]
    [InlineData("h:mm AM/PM", 0.75, "6:00 PM")]
    [InlineData("h:mm AM/PM", 0, "12:00 AM")]
    [InlineData("hh:mm:ss", 0.5 + 1.0 / 86400 * 0.6, "12:00:01")]
    [InlineData("mm:ss.0", 1.0 / 86400 * 75.25, "01:15.3")]
    [InlineData("[h]:mm", 1.5, "36:00")]
    [InlineData("[mm]:ss", 1.0 / 24, "60:00")]
    [InlineData("h:mm", 0.99999999, "0:00")]
    [InlineData("yyyy-mm-dd", 60, "1900-02-29")]
    [InlineData("yyyy-mm-dd", 59, "1900-02-28")]
    [InlineData("yyyy-mm-dd", 61, "1900-03-01")]
    [InlineData("yyyy-mm-dd", 1, "1900-01-01")]
    [InlineData("yyyy-mm-dd", 0, "1900-01-00")]
    public void DatesAndTimesFromSerials(string code, double serial, string expected)
    {
        Assert.Equal(expected, Format(code, serial));
    }

    [Fact]
    public void A1904WorkbookCountsFrom1904()
    {
        Assert.Equal("1904-01-01", Format("yyyy-mm-dd", 0, date1904: true));
        Assert.Equal("2024-01-01", Format("yyyy-mm-dd", 45292 - 1462, date1904: true));
    }

    [Fact]
    public void NamesAreTheUsers()
    {
        Assert.Equal("enero", Format("mmmm", 45292, Spanish));
        Assert.Equal("lunes", Format("dddd", 45292, Spanish));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2958466)]
    public void ADateOutOfRangeIsHashes(double serial)
    {
        Assert.Equal("#######", Format("yyyy-mm-dd", serial));
    }

    [Fact]
    public void TheSystemLongDateMarkerTakesTheUsersPattern()
    {
        Assert.Equal("Monday, January 1, 2024", Format("[$-F800]dddd, mmmm dd, yyyy", 45292));
        Assert.Equal("lunes, 1 de enero de 2024", Format("[$-F800]dddd, mmmm dd, yyyy", 45292, Spanish));
    }

    [Theory]
    [InlineData("yyyy-mm-dd", true)]
    [InlineData("[h]:mm", true)]
    [InlineData("0.00", false)]
    [InlineData("\"d\"0", false)]
    [InlineData("General", false)]
    [InlineData("[Red]0", false)]
    public void ItKnowsADateFormat(string code, bool date)
    {
        Assert.Equal(date, CellFormat.Parse(code).IsDate);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"unclosed")]
    [InlineData("[unclosed")]
    [InlineData("0;0;0;0;0;0")]
    [InlineData("\\")]
    [InlineData("[>abc]0")]
    public void AFormatThatMakesNoSenseStillFormats(string code)
    {
        // A file's format code is data: whatever it says, a cell shows something and nothing throws.
        Assert.NotNull(Format(code, 1234.5));
    }
}
