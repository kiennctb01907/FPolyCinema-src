using System.Data;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.DAL;

/// <summary>Số liệu phòng vé của một phim trong một khoảng (hoặc cộng dồn): vé, suất, doanh thu vé (0 khi không bật).</summary>
public sealed record BoxOfficeMovieRow(int MovieId, string Title, string? PosterUrl, string? BackdropUrl, string AgeRating, DateTime ReleaseDate, int Tickets, int Showtimes, long Revenue);

/// <summary>
/// Truy vấn xếp hạng phòng vé (SPEC 3.23-25..30). Một vé được tính khi thuộc hóa đơn finish và CheckInStatus khác VOIDED, SWAPPED
/// (vé SWAPPED đã được thay bằng vé mới cùng hóa đơn); một suất được tính khi OperationalStatus khác CANCELLED.
/// Khoảng thời gian [from, to) do service tính theo ngày vận hành (OperatingDayStart), so trên Showtimes.StartTime.
/// </summary>
public static class BoxOfficeDAL
{
    /// <summary>Vé, suất (và doanh thu vé sau giảm giá khi withRevenue) theo phim, cho các suất bắt đầu trong [from, to); cinemaId null là mọi rạp.</summary>
    public static List<BoxOfficeMovieRow> Lines(DateTime from, DateTime to, int? cinemaId, bool withRevenue)
    {
        const string sql = "SELECT m.Id, m.Title, m.PosterUrl, m.BackdropUrl, m.AgeRating, m.ReleaseDate, x.Showtimes, x.Tickets, x.Revenue" +
                           " FROM (SELECT s.MovieId, COUNT(*) AS Showtimes, SUM(k.Tickets) AS Tickets, SUM(k.Revenue) AS Revenue" +
                           "   FROM Showtimes s JOIN Auditoriums a ON a.Id = s.AuditoriumId" +
                           "   OUTER APPLY (SELECT COUNT(*) AS Tickets, COALESCE(SUM(CASE WHEN @7 = 1 THEN t.FinalPrice ELSE 0 END), 0) AS Revenue" +
                           "     FROM Tickets t JOIN Bills b ON b.Id = t.BillId" +
                           "     WHERE t.ShowtimeId = s.Id AND b.Status = @4 AND t.CheckInStatus NOT IN (@5, @6)) k" +
                           "   WHERE s.StartTime >= @1 AND s.StartTime < @2 AND s.OperationalStatus <> @3 AND (@8 IS NULL OR a.CinemaId = @8)" +
                           "   GROUP BY s.MovieId) x" +
                           " JOIN Movies m ON m.Id = x.MovieId";
        var ps = new List<object> { from, to, OperationalStatus.Cancelled, BillStatus.Finish, TicketCheckInStatus.Voided, TicketCheckInStatus.Swapped, withRevenue ? 1 : 0, DBUtil.Value(cinemaId) };
        return Rows(DBUtil.QueryDataTable(sql, ps));
    }

    /// <summary>Ngày vận hành gần nhất trước mốc before có vé được tính (khối "Phim bán chạy nhất hôm nay" khi hôm nay chưa có vé, SPEC 3.23-26).</summary>
    public static DateTime? LastTicketDay(DateTime before, int dayStartMinutes, int? cinemaId)
    {
        const string sql = "SELECT MAX(CAST(DATEADD(MINUTE, -@1, s.StartTime) AS DATE)) FROM Tickets t JOIN Bills b ON b.Id = t.BillId" +
                           " JOIN Showtimes s ON s.Id = t.ShowtimeId JOIN Auditoriums a ON a.Id = s.AuditoriumId" +
                           " WHERE s.StartTime < @2 AND b.Status = @3 AND t.CheckInStatus NOT IN (@4, @5) AND s.OperationalStatus <> @6 AND (@7 IS NULL OR a.CinemaId = @7)";
        var v = DBUtil.ExecuteScalar(sql, new List<object> { dayStartMinutes, before, BillStatus.Finish, TicketCheckInStatus.Voided, TicketCheckInStatus.Swapped, OperationalStatus.Cancelled, DBUtil.Value(cinemaId) });
        return v == null || v == DBNull.Value ? null : Convert.ToDateTime(v);
    }

    /// <summary>
    /// Cộng dồn (SPEC 3.23-28): mỗi phim đang có suất (không hủy) bắt đầu trong [from, to) kèm tổng vé được tính của mọi suất của phim đó.
    /// </summary>
    public static List<BoxOfficeMovieRow> Cumulative(DateTime from, DateTime to, int? cinemaId)
    {
        const string sql = "SELECT m.Id, m.Title, m.PosterUrl, m.BackdropUrl, m.AgeRating, m.ReleaseDate, 0 AS Showtimes, CAST(0 AS BIGINT) AS Revenue," +
                           " (SELECT COUNT(*) FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s2 ON s2.Id = t.ShowtimeId JOIN Auditoriums a2 ON a2.Id = s2.AuditoriumId" +
                           "   WHERE s2.MovieId = m.Id AND b.Status = @4 AND t.CheckInStatus NOT IN (@5, @6) AND s2.OperationalStatus <> @3 AND (@7 IS NULL OR a2.CinemaId = @7)) AS Tickets" +
                           " FROM Movies m WHERE m.Active = 1 AND EXISTS (SELECT 1 FROM Showtimes s JOIN Auditoriums a ON a.Id = s.AuditoriumId" +
                           "   WHERE s.MovieId = m.Id AND s.StartTime >= @1 AND s.StartTime < @2 AND s.OperationalStatus <> @3 AND (@7 IS NULL OR a.CinemaId = @7))";
        var ps = new List<object> { from, to, OperationalStatus.Cancelled, BillStatus.Finish, TicketCheckInStatus.Voided, TicketCheckInStatus.Swapped, DBUtil.Value(cinemaId) };
        return Rows(DBUtil.QueryDataTable(sql, ps));
    }

    /// <summary>Tổng vé được tính của một phim (mọi suất, mọi ngày) – số "tổng vé" của khối phim bán chạy nhất.</summary>
    public static int TicketsOfMovie(int movieId, int? cinemaId)
    {
        const string sql = "SELECT COUNT(*) FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId JOIN Auditoriums a ON a.Id = s.AuditoriumId" +
                           " WHERE s.MovieId = @1 AND b.Status = @2 AND t.CheckInStatus NOT IN (@3, @4) AND s.OperationalStatus <> @5 AND (@6 IS NULL OR a.CinemaId = @6)";
        return Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { movieId, BillStatus.Finish, TicketCheckInStatus.Voided, TicketCheckInStatus.Swapped, OperationalStatus.Cancelled, DBUtil.Value(cinemaId) }));
    }

    private static List<BoxOfficeMovieRow> Rows(DataTable t) => t.Rows.Cast<DataRow>()
        .Select(r => new BoxOfficeMovieRow(r.GetInt("Id"), r.GetString("Title"), r.GetStringN("PosterUrl"), r.GetStringN("BackdropUrl"), r.GetString("AgeRating"),
            r.GetDateTime("ReleaseDate"), r.GetInt("Tickets"), r.GetInt("Showtimes"), r.GetLong("Revenue"))).ToList();
}
