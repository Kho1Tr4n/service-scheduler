using Scheduler.Application.Scheduling;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;

namespace Scheduler.UnitTests.Scheduling;

public class CandidateRankerTests
{
    private static readonly Guid Dealer = G(0xD1);
    private static readonly Guid OtherDealer = G(0xD2);
    private static readonly Guid Skill = G(0x51);
    private static readonly Guid OtherSkill = G(0x52);
    private static readonly DealershipCalendar Calendar = new("Europe/London", new(8, 0), new(18, 0));

    // Monday 2030-01-07, London = UTC in January. Request [10:00, 11:00).
    private static readonly DateTimeOffset Start = new(2030, 1, 7, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddHours(1);

    private static Guid G(int n) => new($"00000000-0000-0000-0000-{n:x12}");

    private static Bay Bay(int n, Guid? dealer = null, bool active = true) =>
        new() { Id = G(n), DealershipId = dealer ?? Dealer, Name = $"Bay {n}", IsActive = active };

    private static TechnicianWithSkills Tech(int n, Guid? dealer = null, bool active = true, Guid? skill = null) =>
        new(new Technician { Id = G(n), DealershipId = dealer ?? Dealer, Name = $"Tech {n}", IsActive = active },
            new HashSet<Guid> { skill ?? Skill });

    private static Appointment Appt(Guid bay, Guid tech, DateTimeOffset start, int minutes,
        AppointmentStatus status = AppointmentStatus.Confirmed) => new()
    {
        Id = Guid.NewGuid(), BayId = bay, TechnicianId = tech, StartAt = start, EndAt = start.AddMinutes(minutes), Status = status,
    };

    private static IReadOnlyList<Candidate> Rank(IReadOnlyList<Bay> bays, IReadOnlyList<TechnicianWithSkills> techs,
        params Appointment[] appointments) =>
        CandidateRanker.Rank(new CandidateQuery(Dealer, Skill, Start, End, bays, techs, appointments, Calendar));

    // ---- AC-10: only active, skilled resources ----

    [Fact]
    public void AC10_InactiveBay_IsNeverACandidate()
    {
        var result = Rank([Bay(1, active: false), Bay(2)], [Tech(11)]);
        Assert.All(result, c => Assert.Equal(G(2), c.BayId));
        Assert.Single(result);
    }

    [Fact]
    public void AC10_InactiveTechnician_IsNeverACandidate()
    {
        var result = Rank([Bay(1)], [Tech(11, active: false), Tech(12)]);
        Assert.Equal([new Candidate(G(1), G(12))], result);
    }

    [Fact]
    public void AC10_TechnicianWithoutRequiredSkill_IsNeverACandidate()
    {
        var result = Rank([Bay(1)], [Tech(11, skill: OtherSkill), Tech(12)]);
        Assert.Equal([new Candidate(G(1), G(12))], result);
    }

    [Fact]
    public void AC10_NoSkilledTechnician_GivesNoCandidates()
    {
        Assert.Empty(Rank([Bay(1)], [Tech(11, skill: OtherSkill)]));
    }

    // ---- AC-11: least booked minutes that local day, ties by id ----

    [Fact]
    public void AC11_TechnicianWithFewestBookedMinutesThatDay_RanksFirst()
    {
        // Tech 11 has 90 min that day, tech 12 has 60 min (both outside the requested hour).
        var result = Rank([Bay(1)], [Tech(11), Tech(12)],
            Appt(G(1), G(11), Start.AddHours(-2), 90),
            Appt(G(1), G(12), Start.AddHours(2), 60));

        Assert.Equal(G(12), result[0].TechnicianId);
        Assert.Equal(G(11), result[1].TechnicianId);
    }

    [Fact]
    public void AC11_TieOnBookedMinutes_IsBrokenByLowestTechnicianId()
    {
        var result = Rank([Bay(1)], [Tech(13), Tech(11), Tech(12)]);
        Assert.Equal([G(11), G(12), G(13)], result.Select(c => c.TechnicianId));
    }

    [Fact]
    public void AC11_CancelledAppointments_DoNotCountAsBookedMinutes()
    {
        var result = Rank([Bay(1)], [Tech(11), Tech(12)],
            Appt(G(1), G(11), Start.AddHours(-2), 120, AppointmentStatus.Cancelled),
            Appt(G(1), G(12), Start.AddHours(2), 30));

        Assert.Equal(G(11), result[0].TechnicianId);
    }

    [Fact]
    public void AC11_AppointmentsOnOtherLocalDays_DoNotCountAsBookedMinutes()
    {
        // Tech 11 is busy the previous evening; tech 12 has 30 min today.
        var result = Rank([Bay(1)], [Tech(11), Tech(12)],
            Appt(G(1), G(11), Start.AddDays(-1), 240),
            Appt(G(1), G(12), Start.AddHours(2), 30));

        Assert.Equal(G(11), result[0].TechnicianId);
    }

    [Fact]
    public void AC11_BookedMinutesUseDealershipLocalDay()
    {
        // Summer in London: 23:30Z on 1 July is 00:30 local on 2 July, so it counts for 2 July.
        var start = new DateTimeOffset(2030, 7, 2, 9, 0, 0, TimeSpan.Zero);
        var query = new CandidateQuery(Dealer, Skill, start, start.AddHours(1), [Bay(1)], [Tech(11), Tech(12)],
            [Appt(G(1), G(11), new DateTimeOffset(2030, 7, 1, 23, 30, 0, TimeSpan.Zero), 15)], Calendar);

        var result = CandidateRanker.Rank(query);

        Assert.Equal(G(12), result[0].TechnicianId);
    }

    [Fact]
    public void AC11_BaysAreTriedInIdOrderForEachTechnician()
    {
        var result = Rank([Bay(2), Bay(1)], [Tech(12), Tech(11)]);
        Assert.Equal(
            [new Candidate(G(1), G(11)), new Candidate(G(2), G(11)), new Candidate(G(1), G(12)), new Candidate(G(2), G(12))],
            result);
    }

    [Fact]
    public void AC11_BusyBayOrTechnicianAtRequestedInterval_IsSkipped()
    {
        // Bay 1 and tech 11 overlap the request (half-open); a back-to-back booking on bay 2 does not.
        var result = Rank([Bay(1), Bay(2)], [Tech(11), Tech(12)],
            Appt(G(1), G(99), Start.AddMinutes(30), 60),
            Appt(G(98), G(11), Start.AddMinutes(-30), 60),
            Appt(G(2), G(97), End, 60));

        Assert.Equal([new Candidate(G(2), G(12))], result);
    }

    // ---- AC-12: never pairs resources from another dealership ----

    [Fact]
    public void AC12_ResourcesFromAnotherDealership_AreNeverCandidates()
    {
        var result = Rank([Bay(1, OtherDealer), Bay(2)], [Tech(11, OtherDealer), Tech(12)]);

        Assert.Equal([new Candidate(G(2), G(12))], result);
    }

    [Fact]
    public void AC12_OnlyOtherDealershipResourcesFree_GivesNoCandidates()
    {
        Assert.Empty(Rank([Bay(1, OtherDealer)], [Tech(11, OtherDealer)]));
    }
}
