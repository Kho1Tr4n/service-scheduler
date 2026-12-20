using System.Buffers.Binary;

namespace Scheduler.Infrastructure.Scheduling;

/// <summary>
/// Keys for <c>pg_advisory_xact_lock(int4, int4)</c> (ADR 0002). The first int is a namespace, so a bay and a
/// technician never share a lock even with the same id; the second is a 32-bit fold of the Guid.
/// </summary>
public static class AdvisoryLockKeys
{
    public const int BayNamespace = 1;
    public const int TechnicianNamespace = 2;

    /// <summary>
    /// XOR of the four 32-bit words of <see cref="Guid.ToByteArray()"/> (a fixed, documented byte layout), each
    /// read big-endian. Deterministic across processes, machines and .NET versions, unlike Guid.GetHashCode.
    /// Different Guids can fold to the same key; that only makes unrelated bookings wait for each other briefly.
    /// </summary>
    public static int Fold(Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes); // same layout as ToByteArray()
        return BinaryPrimitives.ReadInt32BigEndian(bytes[..4])
             ^ BinaryPrimitives.ReadInt32BigEndian(bytes[4..8])
             ^ BinaryPrimitives.ReadInt32BigEndian(bytes[8..12])
             ^ BinaryPrimitives.ReadInt32BigEndian(bytes[12..]);
    }
}
