using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng TimesheetConfirmations (nhân viên xác nhận bảng công tháng (SPEC 3.21-06)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class TimesheetConfirmationDAL
{
    private const string Columns = "SELECT Id, UserId, CinemaId, Month, PaidMinutes, NightMinutes, ConfirmedAt FROM TimesheetConfirmations ";

    public static TimesheetConfirmation FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        CinemaId = row.GetInt("CinemaId"),
        Month = row.GetDateTime("Month"),
        PaidMinutes = row.GetInt("PaidMinutes"),
        NightMinutes = row.GetInt("NightMinutes"),
        ConfirmedAt = row.GetDateTime("ConfirmedAt"),
    };

    public static List<TimesheetConfirmation> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<TimesheetConfirmation> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "ORDER BY Id", null, conn, tx));

    public static TimesheetConfirmation? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable(Columns + "WHERE Id = @1", new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(TimesheetConfirmation item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO TimesheetConfirmations (UserId, CinemaId, Month, PaidMinutes, NightMinutes, ConfirmedAt) VALUES (@1, @2, @3, @4, @5, @6); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.UserId, item.CinemaId, item.Month.Date, item.PaidMinutes, item.NightMinutes, item.ConfirmedAt }, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(TimesheetConfirmation item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE TimesheetConfirmations SET UserId = @1, CinemaId = @2, Month = @3, PaidMinutes = @4, NightMinutes = @5, ConfirmedAt = @6 WHERE Id = @7",
            new List<object> { item.UserId, item.CinemaId, item.Month.Date, item.PaidMinutes, item.NightMinutes, item.ConfirmedAt, item.Id }, conn, tx);

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM TimesheetConfirmations WHERE Id = @1", new List<object> { id }, conn, tx);

    public static TimesheetConfirmation? Of(int userId, int cinemaId, DateTime month, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable(Columns + "WHERE UserId = @1 AND CinemaId = @2 AND Month = @3", new List<object> { userId, cinemaId, month.Date }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Xác nhận của mọi người trong một tháng của rạp.</summary>
    public static List<TimesheetConfirmation> ByCinemaMonth(int cinemaId, DateTime month, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "WHERE CinemaId = @1 AND Month = @2", new List<object> { cinemaId, month.Date }, conn, tx));
}

/// <summary>
/// Truy cập bảng TimesheetCloses (chốt và mở lại bảng công tháng (SPEC 3.21-07, 3.21-08)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class TimesheetCloseDAL
{
    private const string Columns = "SELECT Id, CinemaId, Month, ClosedBy, ClosedAt, ReopenedBy, ReopenedAt, ReopenReason FROM TimesheetCloses ";

    public static TimesheetClose FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        CinemaId = row.GetInt("CinemaId"),
        Month = row.GetDateTime("Month"),
        ClosedBy = row.GetInt("ClosedBy"),
        ClosedAt = row.GetDateTime("ClosedAt"),
        ReopenedBy = row.GetIntN("ReopenedBy"),
        ReopenedAt = row.GetDateTimeN("ReopenedAt"),
        ReopenReason = row.GetStringN("ReopenReason"),
    };

    public static List<TimesheetClose> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<TimesheetClose> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "ORDER BY Id", null, conn, tx));

    public static TimesheetClose? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable(Columns + "WHERE Id = @1", new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(TimesheetClose item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO TimesheetCloses (CinemaId, Month, ClosedBy, ClosedAt, ReopenedBy, ReopenedAt, ReopenReason) VALUES (@1, @2, @3, @4, @5, @6, @7); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.CinemaId, item.Month.Date, item.ClosedBy, item.ClosedAt, DBUtil.Value(item.ReopenedBy), DBUtil.Value(item.ReopenedAt), DBUtil.Value(item.ReopenReason) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(TimesheetClose item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE TimesheetCloses SET CinemaId = @1, Month = @2, ClosedBy = @3, ClosedAt = @4, ReopenedBy = @5, ReopenedAt = @6, ReopenReason = @7 WHERE Id = @8",
            new List<object> { item.CinemaId, item.Month.Date, item.ClosedBy, item.ClosedAt, DBUtil.Value(item.ReopenedBy), DBUtil.Value(item.ReopenedAt), DBUtil.Value(item.ReopenReason), item.Id }, conn, tx);

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: lịch sử chốt được giữ.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM TimesheetCloses WHERE Id = @1", new List<object> { id }, conn, tx);

    /// <summary>Lần chốt đang có hiệu lực (chưa mở lại) của rạp và tháng, hoặc null. Trong transaction thì khóa để chốt và sửa không chen nhau.</summary>
    public static TimesheetClose? Active(int cinemaId, DateTime month, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var sql = tx == null
            ? Columns + "WHERE CinemaId = @1 AND Month = @2 AND ReopenedAt IS NULL"
            : "SELECT Id, CinemaId, Month, ClosedBy, ClosedAt, ReopenedBy, ReopenedAt, ReopenReason FROM TimesheetCloses WITH (UPDLOCK, HOLDLOCK) WHERE CinemaId = @1 AND Month = @2 AND ReopenedAt IS NULL";
        var table = DBUtil.QueryDataTable(sql, new List<object> { cinemaId, month.Date }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Lịch sử chốt và mở lại của rạp và tháng, mới nhất trước.</summary>
    public static List<TimesheetClose> History(int cinemaId, DateTime month, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "WHERE CinemaId = @1 AND Month = @2 ORDER BY ClosedAt DESC, Id DESC", new List<object> { cinemaId, month.Date }, conn, tx));
}

public static partial class FacePunchDAL
{
    /// <summary>Số lượt chấm khuôn mặt chờ duyệt của rạp gửi trong [from, until): chặn chốt bảng công (SPEC 3.21-07).</summary>
    public static int PendingBetween(int cinemaId, DateTime from, DateTime until, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM FacePunches WHERE CinemaId = @1 AND Result = 'PENDING' AND AttemptAt >= @2 AND AttemptAt < @3",
            new List<object> { cinemaId, from, until }, conn, tx));
}
