using Microsoft.Extensions.Logging;
using Scheduler.Application.Scheduling;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;

namespace Scheduler.UnitTests.Scheduling;

/// <summary>In-memory read store with the same filtering contract as the real one.</summary>
public sealed class FakeReadStore : ISchedulingReadStore
{
    public List<Dealership> Dealerships { get; } = [];
    public List<Vehicle> Vehicles { get; } = [];
    public List<ServiceType> ServiceTypes { get; } = [];
    public List<ServiceTypeVehicleType> Supported { get; } = [];
    public List<Bay> Bays { get; } = [];
    public List<TechnicianWithSkills> Technicians { get; } = [];
    public List<Appointment> Appointments { get; } = [];

    public Task<Dealership?> GetDealershipAsync(Guid id, CancellationToken ct) => Task.FromResult(Dealerships.FirstOrDefault(x => x.Id == id));
    public Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken ct) => Task.FromResult(Vehicles.FirstOrDefault(x => x.Id == id));
    public Task<ServiceType?> GetServiceTypeAsync(Guid id, CancellationToken ct) => Task.FromResult(ServiceTypes.FirstOrDefault(x => x.Id == id));

    public Task<bool> IsVehicleTypeSupportedAsync(Guid serviceTypeId, Guid vehicleTypeId, CancellationToken ct) =>
        Task.FromResult(Supported.Any(s => s.ServiceTypeId == serviceTypeId && s.VehicleTypeId == vehicleTypeId));

    public Task<IReadOnlyList<Bay>> GetActiveBaysAsync(Guid dealershipId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Bay>>(Bays.Where(b => b.DealershipId == dealershipId && b.IsActive).ToList());

    public Task<IReadOnlyList<TechnicianWithSkills>> GetActiveTechniciansWithSkillAsync(Guid dealershipId, Guid skillId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TechnicianWithSkills>>(Technicians
            .Where(t => t.Technician.DealershipId == dealershipId && t.Technician.IsActive && t.SkillIds.Contains(skillId)).ToList());

    public Task<IReadOnlyList<Appointment>> GetActiveAppointmentsAsync(IReadOnlyCollection<Guid> bayIds, IReadOnlyCollection<Guid> technicianIds,
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Appointment>>(Appointments
            .Where(a => a.Status != AppointmentStatus.Cancelled && a.StartAt < to && from < a.EndAt
                && (bayIds.Contains(a.BayId) || technicianIds.Contains(a.TechnicianId)))
            .ToList());

    public Task<Appointment?> GetAppointmentAsync(Guid id, CancellationToken ct) => Task.FromResult(Appointments.FirstOrDefault(x => x.Id == id));

    public Task<Dealership?> GetDealershipOfBayAsync(Guid bayId, CancellationToken ct) =>
        Task.FromResult(Dealerships.FirstOrDefault(d => Bays.Any(b => b.Id == bayId && b.DealershipId == d.Id)));
}

/// <summary>Records inserts; <see cref="OnInsert"/> can throw to simulate the database.</summary>
public sealed class FakeWriter : IAppointmentWriter
{
    public List<Appointment> Attempts { get; } = [];
    public List<Appointment> Inserted { get; } = [];
    public Func<Appointment, int, Exception?> OnInsert { get; set; } = (_, _) => null;
    public List<(Guid Id, DateTimeOffset At)> Cancels { get; } = [];

    /// <summary>Result of <see cref="CancelAsync"/>; false simulates a concurrent cancel that won.</summary>
    public bool CancelSucceeds { get; set; } = true;
    public Action OnCancelFailed { get; set; } = () => { };

    public Task<bool> CancelAsync(Guid appointmentId, DateTimeOffset cancelledAt, CancellationToken ct)
    {
        Cancels.Add((appointmentId, cancelledAt));
        if (!CancelSucceeds) OnCancelFailed();
        return Task.FromResult(CancelSucceeds);
    }

    public Task InsertAsync(Appointment appointment, CancellationToken ct)
    {
        Attempts.Add(appointment);
        var error = OnInsert(appointment, Attempts.Count);
        if (error is not null)
            throw error;
        Inserted.Add(appointment);
        return Task.CompletedTask;
    }
}

public sealed record LogEntry(LogLevel Level, EventId EventId, IReadOnlyDictionary<string, object?> State);

/// <summary>Captures structured log state, so tests assert on event ids and fields, never on message text.</summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    public List<LogEntry> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var fields = state is IEnumerable<KeyValuePair<string, object?>> kv
            ? kv.ToDictionary(p => p.Key, p => p.Value)
            : new Dictionary<string, object?>();
        Entries.Add(new LogEntry(logLevel, eventId, fields));
    }
}
