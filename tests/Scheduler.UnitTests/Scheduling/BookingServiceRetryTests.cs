using Microsoft.Extensions.Logging;
using Scheduler.Application.Scheduling;
using Scheduler.Domain;

namespace Scheduler.UnitTests.Scheduling;

public class BookingServiceRetryTests
{
    private readonly BookingWorld _w = new();

    public BookingServiceRetryTests()
    {
        // Technicians 0x11..0x1A at the dealership: ten candidates with one bay.
        for (var n = 0x12; n <= 0x1A; n++)
            _w.AddTechnician(BookingWorld.G(n), BookingWorld.DealershipId);
    }

    private static SlotTakenException Taken() => new("no_technician_overlap");

    private Task<BookingResult> Book() => _w.Service.BookAsync(BookingWorld.Command());

    // ---- AC-13 ----

    [Fact]
    public async Task AC13_EveryCandidateBusy_IsConflictWithoutInserting()
    {
        _w.Store.Appointments.Add(new Appointment
        {
            Id = Guid.NewGuid(), BayId = BookingWorld.Bay1, TechnicianId = BookingWorld.G(0x99),
            StartAt = BookingWorld.ValidStart.AddMinutes(-30), EndAt = BookingWorld.ValidStart.AddMinutes(30),
        });

        Assert.IsType<BookingResult.Conflict>(await Book());
        Assert.Empty(_w.Writer.Attempts);
    }

    // ---- AC-14 ----

    [Fact]
    public async Task AC14_SlotTakenOnFirstCandidate_NextCandidateIsBooked()
    {
        _w.Writer.OnInsert = (_, attempt) => attempt == 1 ? Taken() : null;

        var booked = Assert.IsType<BookingResult.Booked>(await Book());

        Assert.Equal(2, _w.Writer.Attempts.Count);
        Assert.Equal(BookingWorld.Tech1, _w.Writer.Attempts[0].TechnicianId);
        Assert.Equal(BookingWorld.G(0x12), booked.Appointment.TechnicianId);
        Assert.Equal(1, booked.Retries);
    }

    [Fact]
    public async Task AC14_SlotTakenEveryTime_StopsAfterFiveAttemptsWithConflict()
    {
        _w.Writer.OnInsert = (_, _) => Taken();

        var result = Assert.IsType<BookingResult.Conflict>(await Book());

        Assert.Equal(5, _w.Writer.Attempts.Count);
        Assert.Equal(5, result.Retries);
        Assert.Empty(_w.Writer.Inserted);
    }

    [Fact]
    public async Task AC14_FewerCandidatesThanLimit_AllAreTriedThenConflict()
    {
        _w.Store.Technicians.RemoveAll(t => t.Technician.Id != BookingWorld.Tech1 && t.Technician.Id != BookingWorld.G(0x12));
        _w.Writer.OnInsert = (_, _) => Taken();

        var result = Assert.IsType<BookingResult.Conflict>(await Book());

        Assert.Equal(2, _w.Writer.Attempts.Count);
        Assert.Equal(2, result.Retries);
    }

    private void UseSixBaysAndTwoTechnicians()
    {
        _w.Store.Technicians.RemoveAll(t => t.Technician.Id != BookingWorld.Tech1 && t.Technician.Id != BookingWorld.G(0x12));
        for (var n = 0x02; n <= 0x06; n++)
            _w.Store.Bays.Add(new Bay { Id = BookingWorld.G(n), DealershipId = BookingWorld.DealershipId, Name = $"Bay {n}" });
    }

    [Fact]
    public async Task AC14_TechnicianTaken_SkipsThatTechniciansOtherBays()
    {
        UseSixBaysAndTwoTechnicians();
        _w.Writer.OnInsert = (a, _) => a.TechnicianId == BookingWorld.Tech1 ? new SlotTakenException(ExclusionConstraints.Technician) : null;

        var booked = Assert.IsType<BookingResult.Booked>(await Book());

        Assert.Equal(BookingWorld.G(0x12), booked.Appointment.TechnicianId);
        Assert.Equal(1, booked.Retries);
        Assert.Equal(2, _w.Writer.Attempts.Count);
    }

    [Fact]
    public async Task AC14_BayTaken_SkipsThatBayForOtherTechnicians()
    {
        // Two bays, two technicians: candidates (B1,T1) (B2,T1) (B1,T2) (B2,T2).
        // Another request holds bay 1 and another holds technician 1.
        UseSixBaysAndTwoTechnicians();
        _w.Store.Bays.RemoveAll(b => b.Id != BookingWorld.Bay1 && b.Id != BookingWorld.G(0x02));
        _w.Writer.OnInsert = (a, _) =>
            a.BayId == BookingWorld.Bay1 ? new SlotTakenException(ExclusionConstraints.Bay)
            : a.TechnicianId == BookingWorld.Tech1 ? new SlotTakenException(ExclusionConstraints.Technician)
            : null;

        var booked = Assert.IsType<BookingResult.Booked>(await Book());

        // (B1,T1) bay taken -> skip B1; (B2,T1) technician taken -> skip T1; (B1,T2) skipped; (B2,T2) booked.
        Assert.Equal((BookingWorld.G(0x02), BookingWorld.G(0x12)), (booked.Appointment.BayId, booked.Appointment.TechnicianId));
        Assert.Equal(3, _w.Writer.Attempts.Count);
        Assert.Equal(2, booked.Retries);
    }

    [Fact]
    public async Task AC14_UnknownConstraintName_MovesToTheNextCandidateOnly()
    {
        UseSixBaysAndTwoTechnicians();
        _w.Writer.OnInsert = (_, attempt) => attempt == 1 ? new SlotTakenException(null) : null;

        var booked = Assert.IsType<BookingResult.Booked>(await Book());

        // Next candidate is the same technician on the next bay.
        Assert.Equal(BookingWorld.Tech1, booked.Appointment.TechnicianId);
        Assert.Equal(BookingWorld.G(0x02), booked.Appointment.BayId);
    }

    [Fact]
    public async Task AC14_EachAttemptUsesANewAppointmentForTheNextCandidate()
    {
        _w.Writer.OnInsert = (_, attempt) => attempt < 3 ? Taken() : null;

        await Book();

        Assert.Equal(3, _w.Writer.Attempts.Select(a => a.Id).Distinct().Count());
        Assert.Equal(3, _w.Writer.Attempts.Select(a => (a.BayId, a.TechnicianId)).Distinct().Count());
    }

    [Fact]
    public async Task AC14_EachSlotTakenRetry_WritesOneWarningWithEventId2001()
    {
        _w.Writer.OnInsert = (_, attempt) => attempt < 3 ? Taken() : null;

        await Book();

        var retries = _w.Logger.Entries.Where(e => e.EventId.Id == 2001).ToList();
        Assert.Equal(2, retries.Count);
        Assert.All(retries, e => Assert.Equal(LogLevel.Warning, e.Level));
        Assert.Equal("no_technician_overlap", retries[0].State["Constraint"]);
        Assert.Equal(BookingWorld.Tech1, retries[0].State["TechnicianId"]);
        Assert.Equal(1, retries[0].State["Attempt"]);
    }

    // ---- AC-14a ----

    [Fact]
    public async Task AC14a_OtherDatabaseError_IsNotRetriedAndPropagates()
    {
        var dbError = new InvalidOperationException("connection reset");
        _w.Writer.OnInsert = (_, _) => dbError;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(Book);

        Assert.Same(dbError, thrown);
        Assert.Single(_w.Writer.Attempts);
        Assert.DoesNotContain(_w.Logger.Entries, e => e.EventId.Id == 2001);
    }

    [Fact]
    public async Task AC14a_OtherErrorAfterASlotTakenRetry_Propagates()
    {
        _w.Writer.OnInsert = (_, attempt) => attempt == 1 ? Taken() : new TimeoutException();

        await Assert.ThrowsAsync<TimeoutException>(Book);

        Assert.Equal(2, _w.Writer.Attempts.Count);
    }
}
