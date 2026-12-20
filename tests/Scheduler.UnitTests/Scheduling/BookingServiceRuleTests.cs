using Microsoft.Extensions.Time.Testing;
using Scheduler.Application.Scheduling;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;

namespace Scheduler.UnitTests.Scheduling;

/// <summary>
/// One fully valid world, so each test breaks exactly one thing.
/// London dealership, 08:00-18:00; "now" is Monday 2030-01-07 06:00Z (= local, winter).
/// </summary>
public class BookingWorld
{
    public static readonly Guid DealershipId = G(0xD1);
    public static readonly Guid OtherDealershipId = G(0xD2);
    public static readonly Guid SkillId = G(0x51);
    public static readonly Guid CarType = G(0x71);
    public static readonly Guid VanType = G(0x72);
    public static readonly Guid CarId = G(0xC1);
    public static readonly Guid VanId = G(0xC2);
    public static readonly Guid ServiceTypeId = G(0x41);
    public static readonly Guid Bay1 = G(0x01);
    public static readonly Guid Tech1 = G(0x11);

    public static readonly DateTimeOffset Now = new(2030, 1, 7, 6, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset ValidStart = new(2030, 1, 7, 9, 0, 0, TimeSpan.Zero);

    public FakeReadStore Store { get; } = new();
    public FakeWriter Writer { get; } = new();
    public FakeTimeProvider Clock { get; } = new(Now);
    public CapturingLogger<BookingService> Logger { get; } = new();
    public BookingService Service => new(Store, Writer, Clock, Logger);

    public static Guid G(int n) => new($"00000000-0000-0000-0000-{n:x12}");

    public BookingWorld()
    {
        Store.Dealerships.Add(new Dealership
        {
            Id = DealershipId, Name = "D1", Timezone = "Europe/London", OpeningTime = new(8, 0), ClosingTime = new(18, 0),
        });
        Store.Dealerships.Add(new Dealership
        {
            Id = OtherDealershipId, Name = "D2", Timezone = "Europe/London", OpeningTime = new(8, 0), ClosingTime = new(18, 0),
        });
        Store.Vehicles.Add(new Vehicle { Id = CarId, VehicleTypeId = CarType, Vin = "CAR" });
        Store.Vehicles.Add(new Vehicle { Id = VanId, VehicleTypeId = VanType, Vin = "VAN" });
        Store.ServiceTypes.Add(new ServiceType
        {
            Id = ServiceTypeId, Name = "Oil change", DurationMinutes = 60, RequiredSkillId = SkillId, Price = 89.50m,
        });
        Store.Supported.Add(new ServiceTypeVehicleType { ServiceTypeId = ServiceTypeId, VehicleTypeId = CarType });
        Store.Bays.Add(new Bay { Id = Bay1, DealershipId = DealershipId, Name = "Bay 1" });
        AddTechnician(Tech1, DealershipId);
    }

    public void AddTechnician(Guid id, Guid dealershipId, bool active = true, Guid? skill = null) =>
        Store.Technicians.Add(new TechnicianWithSkills(
            new Technician { Id = id, DealershipId = dealershipId, Name = "T", IsActive = active },
            new HashSet<Guid> { skill ?? SkillId }));

    public static BookAppointmentCommand Command(DateTimeOffset? start = null, Guid? dealership = null, Guid? vehicle = null, Guid? serviceType = null) =>
        new(dealership ?? DealershipId, vehicle ?? CarId, serviceType ?? ServiceTypeId, start ?? ValidStart);
}

public class BookingServiceRuleTests
{
    private readonly BookingWorld _w = new();

    private Task<BookingResult> Book(BookAppointmentCommand c) => _w.Service.BookAsync(c);

    private static void AssertRejected(string code, BookingResult result) =>
        Assert.Equal(code, Assert.IsType<BookingResult.Rejected>(result).Code);

    // ---- AC-1 ----

    [Fact]
    public async Task AC1_ValidRequest_IsBookedWithEndFromDurationAndCopiedPrice()
    {
        var booked = Assert.IsType<BookingResult.Booked>(await Book(BookingWorld.Command()));

        var a = booked.Appointment;
        Assert.Equal(BookingWorld.ValidStart, a.StartAt);
        Assert.Equal(BookingWorld.ValidStart.AddMinutes(60), a.EndAt);
        Assert.Equal(89.50m, a.Price);
        Assert.Equal(AppointmentStatus.Confirmed, a.Status);
        Assert.Equal(BookingWorld.Now, a.CreatedAt);
        Assert.Equal(BookingWorld.CarId, a.VehicleId);
        Assert.Equal(BookingWorld.ServiceTypeId, a.ServiceTypeId);
        Assert.NotEqual(Guid.Empty, a.Id);
        Assert.Same(a, Assert.Single(_w.Writer.Inserted));
    }

    [Fact]
    public async Task AC1_PriceIsTheServiceTypePriceAtBookingTime()
    {
        _w.Store.ServiceTypes[0].Price = 120.00m;

        var booked = Assert.IsType<BookingResult.Booked>(await Book(BookingWorld.Command()));

        Assert.Equal(120.00m, booked.Appointment.Price);
    }

    [Fact]
    public async Task AC1_StartGivenWithOffset_IsStoredAsUtc()
    {
        var start = new DateTimeOffset(2030, 1, 7, 10, 0, 0, TimeSpan.FromHours(1)); // 09:00Z

        var booked = Assert.IsType<BookingResult.Booked>(await Book(BookingWorld.Command(start)));

        Assert.Equal(TimeSpan.Zero, booked.Appointment.StartAt.Offset);
        Assert.Equal(BookingWorld.ValidStart, booked.Appointment.StartAt);
    }

    // ---- AC-3 ----

    [Fact]
    public async Task AC3_UnknownDealership_IsNotFound()
    {
        var r = Assert.IsType<BookingResult.NotFound>(await Book(BookingWorld.Command(dealership: Guid.NewGuid())));
        Assert.Equal("dealership", r.Resource);
    }

    [Fact]
    public async Task AC3_UnknownVehicle_IsNotFound()
    {
        var r = Assert.IsType<BookingResult.NotFound>(await Book(BookingWorld.Command(vehicle: Guid.NewGuid())));
        Assert.Equal("vehicle", r.Resource);
    }

    [Fact]
    public async Task AC3_UnknownServiceType_IsNotFound()
    {
        var r = Assert.IsType<BookingResult.NotFound>(await Book(BookingWorld.Command(serviceType: Guid.NewGuid())));
        Assert.Equal("serviceType", r.Resource);
    }

    // ---- AC-4 ----

    [Fact]
    public async Task AC4_StartBeforeNow_IsStartInPast()
    {
        AssertRejected(BookingErrorCodes.StartInPast, await Book(BookingWorld.Command(BookingWorld.Now.AddMinutes(-15))));
    }

    [Fact]
    public async Task AC4_StartEqualToNow_IsStartInPast()
    {
        _w.Clock.SetUtcNow(BookingWorld.ValidStart);
        AssertRejected(BookingErrorCodes.StartInPast, await Book(BookingWorld.Command()));
    }

    [Fact]
    public async Task AC4_NowComesFromTimeProvider()
    {
        _w.Clock.SetUtcNow(BookingWorld.ValidStart.AddMinutes(-1));
        Assert.IsType<BookingResult.Booked>(await Book(BookingWorld.Command()));
    }

    // ---- AC-5 ----

    [Fact]
    public async Task AC5_StartOffTheGrid_IsOffGridStartTime()
    {
        AssertRejected(BookingErrorCodes.OffGridStartTime, await Book(BookingWorld.Command(BookingWorld.ValidStart.AddMinutes(10))));
    }

    // ---- AC-6 ----

    [Fact]
    public async Task AC6_StartBeforeOpening_IsOutsideOpeningHours()
    {
        AssertRejected(BookingErrorCodes.OutsideOpeningHours, await Book(BookingWorld.Command(new DateTimeOffset(2030, 1, 7, 7, 45, 0, TimeSpan.Zero))));
    }

    [Fact]
    public async Task AC6_EndAfterClosing_IsOutsideOpeningHours()
    {
        AssertRejected(BookingErrorCodes.OutsideOpeningHours, await Book(BookingWorld.Command(new DateTimeOffset(2030, 1, 7, 17, 15, 0, TimeSpan.Zero))));
    }

    // ---- AC-7 ----

    [Fact]
    public async Task AC7_VehicleTypeNotSupportedByServiceType_IsRejected()
    {
        AssertRejected(BookingErrorCodes.VehicleTypeNotSupported, await Book(BookingWorld.Command(vehicle: BookingWorld.VanId)));
    }

    // ---- AC-8 ----

    [Fact]
    public async Task AC8_NoActiveSkilledTechnicianAtDealership_IsServiceNotOffered()
    {
        _w.Store.Technicians.Clear();
        _w.AddTechnician(BookingWorld.G(0x12), BookingWorld.DealershipId, active: false);
        _w.AddTechnician(BookingWorld.G(0x13), BookingWorld.DealershipId, skill: BookingWorld.G(0x59));
        _w.AddTechnician(BookingWorld.G(0x14), BookingWorld.OtherDealershipId);

        AssertRejected(BookingErrorCodes.ServiceNotOffered, await Book(BookingWorld.Command()));
    }

    [Fact]
    public async Task AC8_SkilledTechnicianBusyAtThatTime_IsNotServiceNotOffered()
    {
        _w.Store.Appointments.Add(new Appointment
        {
            Id = Guid.NewGuid(), BayId = BookingWorld.G(0x09), TechnicianId = BookingWorld.Tech1,
            StartAt = BookingWorld.ValidStart, EndAt = BookingWorld.ValidStart.AddHours(1),
        });

        Assert.IsType<BookingResult.Conflict>(await Book(BookingWorld.Command()));
    }

    // ---- AC-9: first failure wins, in table order ----

    [Fact]
    public async Task AC9_StartBothInPastAndOffGrid_IsStartInPast()
    {
        AssertRejected(BookingErrorCodes.StartInPast, await Book(BookingWorld.Command(BookingWorld.Now.AddMinutes(-7))));
    }

    [Fact]
    public async Task AC9_UnknownIdAndPastStart_IsNotFound()
    {
        Assert.IsType<BookingResult.NotFound>(await Book(BookingWorld.Command(BookingWorld.Now.AddDays(-1), vehicle: Guid.NewGuid())));
    }

    [Fact]
    public async Task AC9_OffGridAndOutsideHours_IsOffGridStartTime()
    {
        AssertRejected(BookingErrorCodes.OffGridStartTime, await Book(BookingWorld.Command(new DateTimeOffset(2030, 1, 7, 20, 10, 0, TimeSpan.Zero))));
    }

    [Fact]
    public async Task AC9_OutsideHoursAndUnsupportedVehicle_IsOutsideOpeningHours()
    {
        AssertRejected(BookingErrorCodes.OutsideOpeningHours,
            await Book(BookingWorld.Command(new DateTimeOffset(2030, 1, 7, 20, 0, 0, TimeSpan.Zero), vehicle: BookingWorld.VanId)));
    }

    [Fact]
    public async Task AC9_UnsupportedVehicleAndServiceNotOffered_IsVehicleTypeNotSupported()
    {
        _w.Store.Technicians.Clear();
        AssertRejected(BookingErrorCodes.VehicleTypeNotSupported, await Book(BookingWorld.Command(vehicle: BookingWorld.VanId)));
    }

    [Fact]
    public async Task AC9_RejectedRequest_NeverReachesTheWriter()
    {
        await Book(BookingWorld.Command(BookingWorld.Now.AddMinutes(-15)));
        Assert.Empty(_w.Writer.Attempts);
    }
}
