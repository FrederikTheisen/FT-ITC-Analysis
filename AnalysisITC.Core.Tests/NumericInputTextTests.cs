using System.Globalization;
using AnalysisITC.Core.Presentation;
using Xunit;

namespace AnalysisITC.Core.Tests;

public class NumericInputTextTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(10000, "10000")]
    [InlineData(1000000, "1000000")]
    [InlineData(1234567, "1234567")]
    [InlineData(12.345678901234, "12.3457")]
    [InlineData(0.00001, "0.00001")]
    [InlineData(-5.125e-8, "-0.00000005125")]
    [InlineData(1.25e16, "12500000000000000")]
    public void InitialTextContainsOnlyEditableDigitsSignAndDecimalSeparator(double value, string expected)
    {
        Assert.Equal(expected, value.ToInputText(CultureInfo.InvariantCulture));
        Assert.Equal(expected.Replace('.', ','), value.ToInputText(CultureInfo.GetCultureInfo("da-DK")));
    }
}
