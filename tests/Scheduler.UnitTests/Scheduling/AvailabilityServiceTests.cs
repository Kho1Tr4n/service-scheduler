using Scheduler.Application.Scheduling;
using Scheduler.Domain;

namespace Scheduler.UnitTests.Scheduling;

/// <summary>
/// AC-20 / AC-21. World: London dealership 08:00-18:00, 60-minute service, one bay and one skilled technician;
/// now = Monday 2030-01-07 06:00Z (London = UTC in January).
/// </summary>
public class AvailabilityServiceTests
{
    private readonly BookingWorld _w = new();
    private static readonly DateOnly Monday = new(2030, 1, 7);

    private AvailabilityService Service => new(_w.Store, _w.Clock);

    private static DateTimeOffset Local(int h, int m) => new(2030, 1, 7, h, m, 0, TimeSpan.Zero);

    private async Task<IReadOnlyList<DateTimeOffset>> SlotsAsync(DateOnly? date = null) =>
        Assert.IsType<AvailabilityResult.Slots>(
            await Service.GetAsync(BookingWorld.DealershipId, BookingWorld.ServiceTypeId, date ?? Monday)).StartTimes;

    private void Book(Guid bay, Guid tech, DateTimeOffset start, int minutes = 60, AppointmentStatus status = AppointmentStatus.Confirmed) =>
        _w.Store.Appointments.Add(new Appointment
        {
            Id = Guid.NewGuid(), BayId = bay, TechnicianId = tech, StartAt = start, EndAt = start.AddMinutes(minutes), Status = status,
        });

    // ---- AC-20 ----

    [Fact]
    public async Task AC20_FreeDay_ListsEveryGridStartWhereTheServiceFits()
    {
        var slots = await SlotsAsync();

        Assert.Equal(37, slots.Count);              // 08:00 .. 17:00 (17:00 + 60 min = closing)
        Assert.Equal(Local(8, 0), slots[0]);
        Assert.Equal(Local(17, 0), slots[^1]);
        Assert.All(slots, s => Assert.Equal(0, s.Minute % 15));
        Assert.Equal(slots.OrderBy(s => s), slots);
    }

    [Fact]
    public async Task AC20_StartsAtOrBeforeNow_AreNotListed()
    {
        _w.Clock.SetUtcNow(Local(9, 0)); // a start exactly at now has started (start_at <= now)

        var slots = await SlotsAsync();

        Assert.Equal(Local(9, 15), slots[0]);
    }

    [Fact]
    public async Task AC20_PastDate_IsEmpty()
    {
        Assert.Empty(await SlotsAsync(Monday.AddDays(-1)));
    }

    [Fact]
    public async Task AC20_SlotsOverlappingABooking_AreNotListed_BackToBackAre()
    {
        Book(BookingWorld.Bay1, BookingWorld.Tech1, Local(10, 0)); // the only pair, [10:00, 11:00)

        var slots = await SlotsAsync();

        Assert.Contains(Local(9, 0), slots);   // [09:00, 10:00) ends as the booking starts
        Assert.Contains(Local(11, 0), slots);  // starts as the booking ends
        foreach (var blocked in new[] { Local(9, 15), Local(9, 45), Local(10, 0), Local(10, 45) })
            Assert.DoesNotContain(blocked, slots);
    }

    [Fact]
    public async Task AC20_CancelledBookings_DoNotBlock()
    {
        Book(BookingWorld.Bay1, BookingWorld.Tech1, Local(10, 0), status: AppointmentStatus.Cancelled);

        Assert.Contains(Local(10, 0), await SlotsAsync());
    }

    [Fact]
    public async Task AC20_OneFreeBayAndTechnicianAreEnough()
    {
        var bay2 = BookingWorld.G(0x02);
        _w.Store.Bays.Add(new Bay { Id = bay2, DealershipId = BookingWorld.DealershipId, Name = "Bay 2" });
        _w.AddTechnician(BookingWorld.G(0x12), BookingWorld.DealershipId);
        Book(BookingWorld.Bay1, BookingWorld.Tech1, Local(10, 0));

        Assert.Contains(Local(10, 0), await SlotsAsync());
    }

    [Fact]
    public async Task AC20_FreeBayButOnlySkilledTechnicianBusy_IsNotListed()
    {
        _w.Store.Bays.Add(new Bay { Id = BookingWorld.G(0x02), DealershipId = BookingWorld.DealershipId, Name = "Bay 2" });
        Book(BookingWorld.Bay1, BookingWorld.Tech1, Local(10, 0));

        Assert.DoesNotContain(Local(10, 0), await SlotsAsync());
    }

    [Fact]
    public async Task AC20_InactiveOrUnskilledTechnicianAndInactiveBay_DoNotMakeASlotFree()
    {
        _w.Store.Bays.Add(new Bay { Id = BookingWorld.G(0x02), DealershipId = BookingWorld.DealershipId, Name = "Bay 2", IsActive = false });
        _w.AddTechnician(BookingWorld.G(0x12), BookingWorld.DealershipId, active: false);
        _w.AddTechnician(BookingWorld.G(0x13), BookingWorld.DealershipId, skill: BookingWorld.G(0x59));
        Book(BookingWorld.Bay1, BookingWorld.Tech1, Local(10, 0));

        Assert.DoesNotContain(Local(10, 0), await SlotsAsync());
    }

    [Fact]
    public async Task AC20_StartTimesAreDealershipLocalWithOffset()
    {
        var summer = new DateOnly(2030, 7, 1);

        var slots = await SlotsAsync(summer);

        Assert.Equal(new DateTimeOffset(2030, 7, 1, 8, 0, 0, TimeSpan.FromHours(1)), slots[0]);
        Assert.All(slots, s => Assert.Equal(TimeSpan.FromHours(1), s.Offset));
    }

    [Fact]
    public async Task AC12_AC20_OtherDealershipFreeAt10_ThisDealershipBusy_10IsNotListed()
    {
        // The other dealership has a free active bay and a free active skilled technician at 10:00.
        _w.Store.Bays.Add(new Bay { Id = BookingWorld.G(0x21), DealershipId = BookingWorld.OtherDealershipId, Name = "Other bay" });
        _w.AddTechnician(BookingWorld.G(0x31), BookingWorld.OtherDealershipId);
        Book(BookingWorld.Bay1, BookingWorld.Tech1, Local(10, 0)); // this dealership's only pair

        Assert.DoesNotContain(Local(10, 0), await SlotsAsync());
    }

    /// <summary>
    /// Availability and booking agree: over every 15-minute start of the local day, a listed start is booked
    /// and an unlisted one is rejected (422 or 409). Same world and clock for both, a few existing bookings.
    /// </summary>
    [Fact]
    public async Task AC20_AvailabilityAndBookingAgree_ForEveryQuarterHourOfTheDay()
    {
        var bay2 = BookingWorld.G(0x02);
        var tech2 = BookingWorld.G(0x12);
        _w.Store.Bays.Add(new Bay { Id = bay2, DealershipId = BookingWorld.DealershipId, Name = "Bay 2" });
        _w.AddTechnician(tech2, BookingWorld.DealershipId);
        Book(BookingWorld.Bay1, BookingWorld.Tech1, Local(10, 0));      // both pairs busy 10:30-11:00
        Book(bay2, tech2, Local(10, 30));
        Book(bay2, BookingWorld.Tech1, Local(13, 0), 90);              // tech 1 and bay 2 busy 13:00-14:30
        Book(BookingWorld.Bay1, tech2, Local(14, 0));                  // bay 1 and tech 2 busy 14:00-15:00
        Book(BookingWorld.Bay1, BookingWorld.Tech1, Local(16, 0), status: AppointmentStatus.Cancelled);
        _w.Clock.SetUtcNow(Local(8, 30));                              // some starts are in the past

        var listed = (await SlotsAsync()).Select(s => s.UtcDateTime).ToHashSet();
        Assert.NotEmpty(listed);

        var mismatches = new List<string>();
        for (var start = Local(0, 0); start < Local(0, 0).AddDays(1); start = start.AddMinutes(15))
        {
            var result = await _w.Service.BookAsync(BookingWorld.Command(start));
            var booked = result is BookingResult.Booked;
            if (booked != listed.Contains(start.UtcDateTime))
                mismatches.Add($"{start:HH:mm}: listed={listed.Contains(start.UtcDateTime)}, booking={result.GetType().Name}");
        }

        // FakeWriter records inserts without adding them to the store, so every start is judged against the same state.
        Assert.True(mismatches.Count == 0, "Availability and booking disagree:\n" + string.Join("\n", mismatches));
    }

    // ---- AC-21 ----

    [Fact]
    public async Task AC21_UnknownDealership_IsNotFound()
    {
        var r = Assert.IsType<AvailabilityResult.NotFound>(await Service.GetAsync(Guid.NewGuid(), BookingWorld.ServiceTypeId, Monday));
        Assert.Equal("dealership", r.Resource);
    }

    [Fact]
    public async Task AC21_UnknownServiceType_IsNotFound()
    {
        var r = Assert.IsType<AvailabilityResult.NotFound>(await Service.GetAsync(BookingWorld.DealershipId, Guid.NewGuid(), Monday));
        Assert.Equal("serviceType", r.Resource);
    }

    [Fact]
    public async Task AC21_NoActiveSkilledTechnician_IsAnEmptyList()
    {
        _w.Store.Technicians.Clear();

        Assert.Empty(await SlotsAsync());
    }
}
