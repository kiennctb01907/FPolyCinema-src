using System.Data;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Truy cập bảng MovieReminders (nhắc phim sắp chiếu, SPEC 3.15-11).</summary>
public static class MovieReminderDAL
{
    public static MovieReminder FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        MovieId = row.GetInt("MovieId"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        NotifiedAt = row.GetDateTimeN("NotifiedAt"),
    };

    public static List<MovieReminder> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<MovieReminder> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, UserId, MovieId, CreatedAt, NotifiedAt FROM MovieReminders ORDER BY Id", null, conn, tx));

    public static MovieReminder? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, UserId, MovieId, CreatedAt, NotifiedAt FROM MovieReminders WHERE Id = @1", new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(MovieReminder item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO MovieReminders (UserId, MovieId, CreatedAt, NotifiedAt) VALUES (@1, @2, @3, @4); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.UserId, item.MovieId, item.CreatedAt, DBUtil.Value(item.NotifiedAt) }, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(MovieReminder item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE MovieReminders SET UserId = @1, MovieId = @2, CreatedAt = @3, NotifiedAt = @4 WHERE Id = @5";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { item.UserId, item.MovieId, item.CreatedAt, DBUtil.Value(item.NotifiedAt), item.Id }, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM MovieReminders WHERE Id = @1", new List<object> { id }, conn, tx);

    /// <summary>Đăng ký nhắc của khách cho một phim (null nếu chưa đăng ký).</summary>
    public static MovieReminder? Find(int userId, int movieId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, UserId, MovieId, CreatedAt, NotifiedAt FROM MovieReminders WHERE UserId = @1 AND MovieId = @2", new List<object> { userId, movieId }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Số người đang chờ nhắc của một phim.</summary>
    public static int CountPending(int movieId) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM MovieReminders WHERE MovieId = @1 AND NotifiedAt IS NULL", new List<object> { movieId }));

    /// <summary>
    /// Đăng ký chưa gửi mà phim đã có suất mở bán: suất công khai, không bị hủy, bắt đầu sau now (SPEC 3.15-11).
    /// Trả kèm tên phim, email, họ tên khách và giờ suất sớm nhất để soạn thông báo.
    /// </summary>
    public static List<(MovieReminder Reminder, string MovieTitle, string Email, string FullName, DateTime FirstShow)> DueReminders(DateTime now, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT r.Id, r.UserId, r.MovieId, r.CreatedAt, r.NotifiedAt, m.Title, u.Email, u.FullName, f.FirstShow" +
                           " FROM MovieReminders r JOIN Movies m ON m.Id = r.MovieId JOIN Users u ON u.Id = r.UserId" +
                           " CROSS APPLY (SELECT MIN(s.StartTime) AS FirstShow FROM Showtimes s WHERE s.MovieId = r.MovieId AND s.StartTime > @1 AND s.OperationalStatus <> @2 AND s.IsPrivate = 0) f" +
                           " WHERE r.NotifiedAt IS NULL AND f.FirstShow IS NOT NULL AND m.Active = 1 AND u.Active = 1 ORDER BY r.Id";
        return DBUtil.QueryDataTable(sql, new List<object> { now, OperationalStatus.Cancelled }, conn, tx).Rows.Cast<DataRow>()
            .Select(r => (FromDataRow(r), r.GetString("Title"), r.GetString("Email"), r.GetString("FullName"), r.GetDateTime("FirstShow"))).ToList();
    }

    /// <summary>Đánh dấu đã gửi (chỉ khi chưa gửi, để hai lượt quét cùng lúc không gửi hai lần); trả số dòng đổi.</summary>
    public static int MarkNotified(int id, DateTime now, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE MovieReminders SET NotifiedAt = @2 WHERE Id = @1 AND NotifiedAt IS NULL", new List<object> { id, now }, conn, tx);
}
