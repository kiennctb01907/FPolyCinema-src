using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Seed;
using Xunit;

namespace FPolyCinema.Tests;

/// <summary>DemoCoveragePlanner (SPEC S8.9-10): lúc nào rạp mẫu cũng có suất vừa mua online được vừa bấm được "Tôi đã tới rạp".</summary>
public class DemoCoveragePlannerTests
{
    private static readonly CinemaRules Rules = new();
    private static readonly DateTime Day = new(2026, 12, 18);

    private static readonly List<DemoMovie> Movies = new()
    {
        new(0, 112, "SUBTITLED", Day.AddDays(-30), Day.AddDays(-30), Day.AddDays(60)),
        new(2, 125, "SUBTITLED", Day.AddDays(-30), Day.AddDays(-30), Day.AddDays(60)),
    };

    private static bool Covered(IEnumerable<ShowtimeTimes> all, DateTime t) =>
        all.Any(s => s.StartTime.AddMinutes(-Rules.ImHereWindowMinutesBeforeStart) <= t && t < s.FeatureStartTime);

    [Fact]
    public void Plan_EmptyNight_EveryFiveMinutesCoveredWithoutOverlap()
    {
        var from = Day.AddHours(1).AddMinutes(3);
        var to = Day.AddHours(9);
        var plan = DemoCoveragePlanner.Plan(from, to, 4, Array.Empty<DemoBusySlot>(), Movies, Rules);

        for (var t = from; t < to; t = t.AddMinutes(1))
            Assert.True(Covered(plan.Select(p => p.Times), t), $"Không có suất demo lúc {t:HH:mm}");
        foreach (var room in plan.GroupBy(p => p.RoomIndex))
        {
            var list = room.OrderBy(p => p.Times.StartTime).ToList();
            for (int i = 1; i < list.Count; i++) Assert.True(list[i].Times.StartTime >= list[i - 1].Times.CleaningEndTime);
        }
        Assert.All(plan, p => Assert.Equal(0, p.Times.StartTime.Minute % Rules.ScheduleRoundMinutes));
    }

    [Fact]
    public void Plan_ExistingShowsKeepGapsOnlyAndRespectRooms()
    {
        // Phòng 0 bận cả ngày; một suất có sẵn phủ 09:00–10:15
        var existing = new List<DemoBusySlot>
        {
            new(0, new ShowtimeTimes(Day.AddHours(8), Day.AddHours(8).AddMinutes(15), Day.AddHours(23), Day.AddHours(23).AddMinutes(30))),
            new(1, ShowtimeTimeCalculator.Compute(Day.AddHours(10), 112, Rules)),
        };
        var plan = DemoCoveragePlanner.Plan(Day.AddHours(9), Day.AddHours(12), 2, existing, Movies, Rules);

        Assert.DoesNotContain(plan, p => p.RoomIndex == 0);
        Assert.DoesNotContain(plan, p => p.Times.StartTime < existing[1].Times.CleaningEndTime && existing[1].Times.StartTime < p.Times.CleaningEndTime);
    }

    [Fact]
    public void Plan_NoMovieOrKdmOutside_NoShowtimes()
    {
        Assert.Empty(DemoCoveragePlanner.Plan(Day, Day.AddHours(3), 2, Array.Empty<DemoBusySlot>(), new List<DemoMovie>(), Rules));
        var expired = new List<DemoMovie> { new(0, 112, "SUBTITLED", Day.AddDays(-30), Day.AddDays(-30), Day.AddDays(-1)) };
        Assert.Empty(DemoCoveragePlanner.Plan(Day, Day.AddHours(3), 2, Array.Empty<DemoBusySlot>(), expired, Rules));
    }
}
