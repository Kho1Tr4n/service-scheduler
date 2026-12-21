using System.Reflection;
using Scheduler.Application.Scheduling;

namespace Scheduler.UnitTests.Scheduling;

public class BookingErrorCodesTests
{
    // BookingErrorCodes.All is written by hand and feeds the OpenAPI "code" enum (AC-24).
    // A new constant that is not added to All would be missing from the document; this test fails instead.
    [Fact]
    public void AC24_All_ContainsExactlyEveryPublicConstCode()
    {
        var constants = typeof(BookingErrorCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.NotEmpty(constants);
        Assert.Equal(constants.Count, BookingErrorCodes.All.Distinct().Count());
        Assert.Equal(constants.Order(), BookingErrorCodes.All.Order());
    }
}
