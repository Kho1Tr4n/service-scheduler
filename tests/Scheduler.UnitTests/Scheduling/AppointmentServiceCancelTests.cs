using Scheduler.Application.Scheduling;
using Scheduler.Domain;

namespace Scheduler.UnitTests.Scheduling;

/// <summary>
/// Cancel rules (docs/system-design.md): already cancelled → 200 with current state; started
/// (start_at &lt;= now) → 422 appointment_in_past; otherwise soft cancel with cancelled_at = now.
/// </summary>
public class AppointmentServiceCancelTests
{
    private readonly BookingWorld _w = new();
    private AppointmentService Service => new(_w.Store, _w.Writer, _w.Clock);

    private Appointment Add(DateTimeOffset start, AppointmentStatus status = AppointmentStatus.Confirmed, DateTimeOffset? cancelledAt = null)
    {
        var a = new Appointment
        {
            Id = Guid.NewGuid(), VehicleId = BookingWorld.CarId, ServiceTypeId = BookingWorld.ServiceTypeId,
            BayId = BookingWorld.Bay1, TechnicianId = BookingWorld.Tech1, StartAt = start, EndAt = start.AddHours(1),
            Price = 89.50m, Status = status, CreatedAt = BookingWorld.Now.AddDays(-1), CancelledAt = cancelledAt,
        };
        _w.Store.Appointments.Add(a);
        return a;
    }

    // ---- AC-17 ----

    [Fact]
    public async Task AC17_FutureConfirmed_IsCancelledWithCancelledAtNow()
    {
        var a = Add(BookingWorld.ValidStart);

        var result = Assert.IsType<CancelResult.Cancelled>(await Service.CancelAsync(a.Id));

        Assert.Equal(AppointmentStatus.Cancelled, result.View.Appointment.Status);
        Assert.Equal(BookingWorld.Now, result.View.Appointment.CancelledAt);
        Assert.Equal(BookingWorld.DealershipId, result.View.Dealership.Id);
        Assert.Equal((a.Id, BookingWorld.Now), Assert.Single(_w.Writer.Cancels));
        Assert.False(result.WasAlreadyCancelled);
    }

    [Fact]
    public async Task AC17_ConcurrentCancelWon_ReturnsTheStoredCancelledState()
    {
        var a = Add(BookingWorld.ValidStart);
        _w.Writer.CancelSucceeds = false; // another request cancelled it between our read and our update
        var earlier = BookingWorld.Now.AddSeconds(-1);
        _w.Writer.OnCancelFailed = () => { a.Status = AppointmentStatus.Cancelled; a.CancelledAt = earlier; };

        var result = Assert.IsType<CancelResult.Cancelled>(await Service.CancelAsync(a.Id));

        Assert.Equal(AppointmentStatus.Cancelled, result.View.Appointment.Status);
        Assert.Equal(earlier, result.View.Appointment.CancelledAt);
        Assert.True(result.WasAlreadyCancelled);
    }

    [Fact]
    public async Task AC19_WriterRefusesAndAppointmentStillConfirmed_Returns422AppointmentInPast()
    {
        // Defense in depth: if the writer refuses (its start_at > now condition) and the stored appointment
        // is still Confirmed, the service must not report it as cancelled.
        var a = Add(BookingWorld.ValidStart);
        _w.Writer.CancelSucceeds = false; // OnCancelFailed leaves it Confirmed

        var result = Assert.IsType<CancelResult.Rejected>(await Service.CancelAsync(a.Id));

        Assert.Equal(BookingErrorCodes.AppointmentInPast, result.Code);
    }

    // ---- AC-18 ----

    [Fact]
    public async Task AC18_AlreadyCancelled_ReturnsCurrentStateWithoutWriting()
    {
        var cancelledAt = BookingWorld.Now.AddHours(-2);
        var a = Add(BookingWorld.ValidStart, AppointmentStatus.Cancelled, cancelledAt);

        var result = Assert.IsType<CancelResult.Cancelled>(await Service.CancelAsync(a.Id));

        Assert.Equal(cancelledAt, result.View.Appointment.CancelledAt);
        Assert.True(result.WasAlreadyCancelled);
        Assert.Empty(_w.Writer.Cancels);
    }

    [Fact]
    public async Task AC18_AlreadyCancelledAndStarted_IsNotAppointmentInPast()
    {
        var a = Add(BookingWorld.Now.AddHours(-3), AppointmentStatus.Cancelled, BookingWorld.Now.AddDays(-1));

        Assert.IsType<CancelResult.Cancelled>(await Service.CancelAsync(a.Id));
        Assert.Empty(_w.Writer.Cancels);
    }

    // ---- AC-19 ----

    [Fact]
    public async Task AC19_Started_IsAppointmentInPast()
    {
        var a = Add(BookingWorld.Now.AddMinutes(-15)); // in progress: the vehicle is in the bay

        var result = Assert.IsType<CancelResult.Rejected>(await Service.CancelAsync(a.Id));

        Assert.Equal(BookingErrorCodes.AppointmentInPast, result.Code);
        Assert.Empty(_w.Writer.Cancels);
    }

    [Fact]
    public async Task AC19_StartExactlyNow_IsAppointmentInPast()
    {
        // Started means start_at <= now: in [start, end) the start instant belongs to the appointment.
        var a = Add(BookingWorld.Now);

        var result = Assert.IsType<CancelResult.Rejected>(await Service.CancelAsync(a.Id));

        Assert.Equal(BookingErrorCodes.AppointmentInPast, result.Code);
        Assert.Empty(_w.Writer.Cancels);
    }

    [Fact]
    public async Task AC19_NowComesFromTimeProvider()
    {
        var a = Add(BookingWorld.ValidStart);
        _w.Clock.SetUtcNow(BookingWorld.ValidStart.AddMinutes(1));

        Assert.IsType<CancelResult.Rejected>(await Service.CancelAsync(a.Id));
    }

    [Fact]
    public async Task AC19_UnknownAppointment_IsNotFound()
    {
        var id = Guid.NewGuid();
        Assert.Equal(id, Assert.IsType<CancelResult.NotFound>(await Service.CancelAsync(id)).Id);
    }
}
