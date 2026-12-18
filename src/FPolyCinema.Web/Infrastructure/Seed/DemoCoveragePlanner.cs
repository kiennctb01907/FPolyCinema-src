using FPolyCinema.Web.Domain.Rules;

namespace FPolyCinema.Web.Infrastructure.Seed;

/// <summary>Một suất đã có trong phòng (RoomIndex là thứ tự phòng của rạp demo).</summary>
public sealed record DemoBusySlot(int RoomIndex, ShowtimeTimes Times);

/// <summary>Phim được dùng cho suất demo: chỉ phim chiếu được mọi giờ (không phải K, T13) và có KDM tại rạp demo.</summary>
public sealed record DemoMovie(int MovieIndex, int DurationMinutes, string LanguageFormat, DateTime ReleaseDate, DateTime KdmFrom, DateTime KdmUntil);

/// <summary>Một suất demo cần thêm.</summary>
public sealed record DemoPlannedShowtime(int RoomIndex, int MovieIndex, ShowtimeTimes Times, string LanguageFormat);

/// <summary>
/// Xếp thêm suất demo cho rạp mẫu (SPEC S8.9-10): mọi thời điểm t trong [from, to) đều có ít nhất một suất mà khách vừa mua online được
/// (t &lt; FeatureStartTime) vừa bấm được "Tôi đã tới rạp" (t ≥ StartTime − ImHereWindowMinutesBeforeStart). Suất mới không chồng giờ với suất khác
/// trong cùng phòng ([StartTime, CleaningEndTime) không giao nhau) và nằm trong KDM của phim. Cố ý bỏ qua khung giờ chiếu 08:00–23:30 vì chỉ dùng khi demo.
/// Logic thuần, có unit test.
/// </summary>
public static class DemoCoveragePlanner
{
    public static List<DemoPlannedShowtime> Plan(DateTime from, DateTime to, int roomCount, IEnumerable<DemoBusySlot> existing,
        IReadOnlyList<DemoMovie> movies, CinemaRules rules)
    {
        var result = new List<DemoPlannedShowtime>();
        if (movies.Count == 0 || roomCount <= 0) return result;
        var busy = existing.ToList();
        int step = Math.Max(1, rules.ScheduleRoundMinutes);
        int window = rules.ImHereWindowMinutesBeforeStart;
        int pointer = 0;

        bool Covered(DateTime t) => busy.Any(b => b.Times.StartTime.AddMinutes(-window) <= t && t < b.Times.FeatureStartTime);
        bool RoomFree(int room, ShowtimeTimes times) =>
            !busy.Any(b => b.RoomIndex == room && b.Times.StartTime < times.CleaningEndTime && times.StartTime < b.Times.CleaningEndTime);

        var t = RoundDown(from, step);
        while (t < to)
        {
            if (Covered(t)) { t = t.AddMinutes(step); continue; }

            // Bắt đầu càng muộn càng phủ được xa: thử từ t + window lùi dần, suất phải còn bán online ở t (FeatureStartTime > t)
            DemoPlannedShowtime? placed = null;
            for (var start = RoundDown(t.AddMinutes(window), step); placed == null && start > t.AddMinutes(-rules.AdsMinutes); start = start.AddMinutes(-step))
            {
                for (int k = 0; k < movies.Count && placed == null; k++)
                {
                    var movie = movies[(pointer + k) % movies.Count];
                    var times = ShowtimeTimeCalculator.Compute(start, movie.DurationMinutes, rules);
                    if (times.StartTime != start || movie.ReleaseDate.Date > PricingCalculator.OperatingDate(start)) continue;
                    if (times.FeatureStartTime < movie.KdmFrom || times.EndTime > movie.KdmUntil) continue;
                    for (int room = 0; room < roomCount && placed == null; room++)
                    {
                        if (!RoomFree(room, times)) continue;
                        placed = new DemoPlannedShowtime(room, movie.MovieIndex, times, movie.LanguageFormat);
                        pointer = (pointer + k + 1) % movies.Count;
                    }
                }
            }
            if (placed != null)
            {
                result.Add(placed);
                busy.Add(new DemoBusySlot(placed.RoomIndex, placed.Times));
            }
            else
            {
                t = t.AddMinutes(step);
            }
        }
        return result;
    }

    private static DateTime RoundDown(DateTime t, int step)
    {
        var minutes = (long)Math.Floor((t - t.Date).TotalMinutes / step) * step;
        return t.Date.AddMinutes(minutes);
    }
}
