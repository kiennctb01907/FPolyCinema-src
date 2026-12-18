using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng AttendanceBreaks (nghỉ giữa giờ, SPEC 3.24). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static class AttendanceBreakDAL
{
    public static AttendanceBreak FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        AttendanceId = row.GetInt("AttendanceId"),
        StartAt = row.GetDateTime("StartAt"),
        EndAt = row.GetDateTimeN("EndAt"),
        Source = row.GetString("Source"),
        Reason = row.GetStringN("Reason"),
        CreatedBy = row.GetInt("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<AttendanceBreak> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<AttendanceBreak> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, AttendanceId, StartAt, EndAt, Source, Reason, CreatedBy, CreatedAt FROM AttendanceBreaks ORDER BY Id", null, conn, tx));

    public static AttendanceBreak? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, AttendanceId, StartAt, EndAt, Source, Reason, CreatedBy, CreatedAt FROM AttendanceBreaks WHERE Id = @1", new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(AttendanceBreak item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO AttendanceBreaks (AttendanceId, StartAt, EndAt, Source, Reason, CreatedBy, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6, @7); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.AttendanceId, item.StartAt, DBUtil.Value(item.EndAt), item.Source, DBUtil.Value(item.Reason), item.CreatedBy, item.CreatedAt }, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(AttendanceBreak item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE AttendanceBreaks SET AttendanceId = @1, StartAt = @2, EndAt = @3, Source = @4, Reason = @5, CreatedBy = @6, CreatedAt = @7 WHERE Id = @8",
            new List<object> { item.AttendanceId, item.StartAt, DBUtil.Value(item.EndAt), item.Source, DBUtil.Value(item.Reason), item.CreatedBy, item.CreatedAt, item.Id }, conn, tx);

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM AttendanceBreaks WHERE Id = @1", new List<object> { id }, conn, tx);

    /// <summary>Các lần nghỉ của một lượt, theo giờ bắt đầu.</summary>
    public static List<AttendanceBreak> ByAttendance(int attendanceId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, AttendanceId, StartAt, EndAt, Source, Reason, CreatedBy, CreatedAt FROM AttendanceBreaks WHERE AttendanceId = @1 ORDER BY StartAt",
            new List<object> { attendanceId }, conn, tx));

    /// <summary>Lần nghỉ đang mở của một lượt (mỗi lượt tối đa một).</summary>
    public static AttendanceBreak? OpenOf(int attendanceId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        ByAttendance(attendanceId, conn, tx).FirstOrDefault(b => b.EndAt == null);

    /// <summary>Các lần nghỉ của nhiều lượt (bảng chấm công, bảng công tháng).</summary>
    public static List<AttendanceBreak> ByAttendances(IReadOnlyCollection<int> attendanceIds, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        if (attendanceIds.Count == 0) return new List<AttendanceBreak>();
        var ps = new List<object>();
        var sql = "SELECT Id, AttendanceId, StartAt, EndAt, Source, Reason, CreatedBy, CreatedAt FROM AttendanceBreaks WHERE AttendanceId IN (" + DBUtil.InParams(attendanceIds.Cast<object>(), ps) + ") ORDER BY StartAt";
        return FromDataTable(DBUtil.QueryDataTable(sql, ps, conn, tx));
    }
}
