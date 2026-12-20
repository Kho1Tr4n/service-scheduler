namespace Scheduler.Application.Scheduling;

/// <summary>Machine-readable error codes from the error table in docs/system-design.md.</summary>
public static class BookingErrorCodes
{
    public const string StartInPast = "start_in_past";
    public const string OffGridStartTime = "off_grid_start_time";
    public const string OutsideOpeningHours = "outside_opening_hours";
    public const string VehicleTypeNotSupported = "vehicle_type_not_supported";
    public const string ServiceNotOffered = "service_not_offered";
    public const string NoAvailability = "no_availability";
    public const string AppointmentInPast = "appointment_in_past";

    /// <summary>Every code above, in error-table order (the OpenAPI "code" enum).</summary>
    public static readonly IReadOnlyList<string> All =
        [StartInPast, OffGridStartTime, OutsideOpeningHours, VehicleTypeNotSupported, ServiceNotOffered, NoAvailability, AppointmentInPast];
}
