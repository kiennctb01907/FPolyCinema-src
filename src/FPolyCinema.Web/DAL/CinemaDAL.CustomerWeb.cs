using System.Data;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.DAL;

/// <summary>Phòng đang hoạt động của một rạp kèm số ghế bán được (không tính ghế bảo trì, ghế nội bộ) (UI C9-02).</summary>
public sealed record CinemaRoomRow(int AuditoriumId, int CinemaId, string Name, string Format, int SellableSeats);

// Truy vấn cho trang rạp của web khách, bổ sung 07/12/2026 (SPEC 3.22-01, 3.22-02, UI C9).
public static partial class CinemaDAL
{
    /// <summary>Phòng đang hoạt động của các rạp đang hoạt động (cinemaId null là mọi rạp), theo rạp rồi tên phòng.</summary>
    public static List<CinemaRoomRow> ActiveRooms(int? cinemaId = null)
    {
        const string sql = "SELECT a.Id, a.CinemaId, a.Name, a.Format," +
                           " (SELECT COUNT(*) FROM Seats s WHERE s.AuditoriumId = a.Id AND s.IsMaintenance = 0 AND s.IsHouseSeat = 0) AS SellableSeats" +
                           " FROM Auditoriums a JOIN Cinemas c ON c.Id = a.CinemaId" +
                           " WHERE a.Active = 1 AND c.Active = 1 AND (@1 IS NULL OR a.CinemaId = @1) ORDER BY a.CinemaId, a.Name";
        return DBUtil.QueryDataTable(sql, new List<object> { DBUtil.Value(cinemaId) }).Rows.Cast<DataRow>()
            .Select(r => new CinemaRoomRow(r.GetInt("Id"), r.GetInt("CinemaId"), r.GetString("Name"), r.GetString("Format"), r.GetInt("SellableSeats"))).ToList();
    }
}
