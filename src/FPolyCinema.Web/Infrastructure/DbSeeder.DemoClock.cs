using System.Data;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

// Suất demo suốt 24 giờ (SPEC S8.9-10): chỉ khi DemoAroundTheClock (Demo:EnableTools và Demo:AllDayShowtimes, C7-14). Rạp mẫu (rạp 1, rạp của các tài khoản nhân viên mẫu)
// có thêm "Phòng 4 – Demo 24h"; DemoCoveragePlanner lấp mọi khe từ bây giờ đến hết ngày vận hành cuối của dữ liệu mẫu để lúc nào khách cũng
// mua online được một suất và bấm ngay "Tôi đã tới rạp – làm bắp nước ngay". Suất ban đêm cố ý nằm ngoài khung 08:00–23:30.
public partial class DbSeeder
{
    /// <summary>Hai phòng chỉ dùng cho suất demo: ban ngày ba phòng thường kín lịch, một phòng demo không kịp lấp các khe nằm sát nhau.</summary>
    public static readonly AuditoriumSpec[] DemoAuditoriums =
    {
        new("Phòng 4 – Demo 24h", AuditoriumFormat.F2D, 8, 12, new[] { 3, 10 }, false),
        new("Phòng 5 – Demo 24h", AuditoriumFormat.F2D, 8, 12, new[] { 3, 10 }, false),
    };

    private void SeedDemoAroundTheClock(SqlConnection conn, SqlTransaction tx)
    {
        if (!DemoAroundTheClock) return;
        const int cinema = 0;

        int pairBase = Convert.ToInt32(DBUtil.ExecuteScalar("SELECT ISNULL(MAX(PairGroupId), 0) FROM Seats", null, conn, tx));
        var rooms = _auditoriums.Where(a => a.CinemaIndex == cinema).OrderBy(a => a.Index).ToList();
        for (int d = 0; d < DemoAuditoriums.Length; d++)
            rooms.Add(InsertAuditorium(cinema, SeedCatalog.Auditoriums.Length + d, DemoAuditoriums[d], ref pairBase, conn, tx));
        var roomIndex = rooms.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i);

        // Từ bây giờ đến hết ngày vận hành cuối của dữ liệu mẫu, hoặc tới suất cuối cùng của rạp nếu muộn hơn
        var from = _now;
        var lastFeature = DBUtil.ExecuteScalar(
            "SELECT MAX(s.FeatureStartTime) FROM Showtimes s JOIN Auditoriums a ON a.Id = s.AuditoriumId WHERE a.CinemaId = @1 AND s.OperationalStatus <> @2",
            new List<object> { _cinemaIds[cinema], OperationalStatus.Cancelled }, conn, tx);
        var to = _today.AddDays(FutureDays + 1).Add(_rules.OperatingDayStart);
        if (lastFeature is DateTime last && last > to) to = last;
        var busy = DBUtil.QueryDataTable(
                "SELECT s.AuditoriumId, s.StartTime, s.FeatureStartTime, s.EndTime, s.CleaningEndTime FROM Showtimes s JOIN Auditoriums a ON a.Id = s.AuditoriumId " +
                "WHERE a.CinemaId = @1 AND s.OperationalStatus <> @2 AND s.CleaningEndTime > @3",
                new List<object> { _cinemaIds[cinema], OperationalStatus.Cancelled, from.AddHours(-6) }, conn, tx)
            .Rows.Cast<DataRow>()
            .Where(r => roomIndex.ContainsKey(Convert.ToInt32(r["AuditoriumId"])))
            .Select(r => new DemoBusySlot(roomIndex[Convert.ToInt32(r["AuditoriumId"])], new ShowtimeTimes(
                Convert.ToDateTime(r["StartTime"]), Convert.ToDateTime(r["FeatureStartTime"]), Convert.ToDateTime(r["EndTime"]), Convert.ToDateTime(r["CleaningEndTime"]))))
            .ToList();

        // Phim chiếu được mọi giờ: P và T16 (K, T13 có giới hạn giờ cho trẻ em; T18 khó demo với khách dưới 18 tuổi)
        var movies = new List<DemoMovie>();
        for (int i = 0; i < SeedCatalog.Movies.Length; i++)
        {
            var m = SeedCatalog.Movies[i];
            if (m.AgeRating is not (AgeRating.P or AgeRating.T16)) continue;
            foreach (var k in _kdms.Where(k => k.MovieIndex == i && k.CinemaIndex == cinema))
                movies.Add(new DemoMovie(i, m.DurationMinutes, m.LanguageFormats[0], _releaseDates[i], k.ValidFrom, k.ValidUntil));
        }

        var plan = DemoCoveragePlanner.Plan(from, to, rooms.Count, busy, movies, _rules);
        foreach (var p in plan)
        {
            var room = rooms[p.RoomIndex];
            int id = ShowtimeDAL.Insert(new Showtime
            {
                MovieId = _movieIds[p.MovieIndex],
                AuditoriumId = room.Id,
                StartTime = p.Times.StartTime,
                FeatureStartTime = p.Times.FeatureStartTime,
                EndTime = p.Times.EndTime,
                CleaningEndTime = p.Times.CleaningEndTime,
                LanguageFormat = p.LanguageFormat,
                OperationalStatus = OperationalStatus.Scheduled,
                IsAiGenerated = false,
                IsPrivate = false,
                CancelNote = null,
                CreatedAt = _now,
            }, conn, tx);
            ShowtimeSeatDAL.CreateForShowtime(id, room.Id, conn, tx);
        }
        _logger.LogInformation("Đã thêm {Count} suất demo để lúc nào rạp mẫu cũng có suất cho \"Tôi đã tới rạp\".", plan.Count);
    }
}
