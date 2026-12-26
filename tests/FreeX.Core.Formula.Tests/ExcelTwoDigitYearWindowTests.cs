using System.Globalization;
using FreeX.Core.Formula;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class ExcelTwoDigitYearWindowTests
{
    [Fact]
    public void ApplyTo_ClonesReadOnlyCalendarBeforeChangingItsWindow()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        var sharedCalendar = Calendar.ReadOnly(new GregorianCalendar());
        culture.DateTimeFormat.Calendar = sharedCalendar;

        ExcelTwoDigitYearWindow.ApplyTo(culture);

        Assert.Equal(ExcelTwoDigitYearWindow.Max, culture.DateTimeFormat.Calendar.TwoDigitYearMax);
        Assert.True(sharedCalendar.IsReadOnly);
        Assert.NotSame(sharedCalendar, culture.DateTimeFormat.Calendar);
    }
}
