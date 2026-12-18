using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng AttendanceCorrections (đề nghị sửa giờ chấm công của nhân viên (SPEC 3.21-04, 3.21-05)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class AttendanceCorrectionDAL
{
    private const string Columns = "SELECT Id, UserId, CinemaId, AttendanceId, WorkShiftId, ClockInAt, ClockOutAt, Reason, Status, CreatedAt, DecidedBy, DecidedAt, DecisionNote FROM AttendanceCorrections ";

    public static AttendanceCorrection FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        CinemaId = row.GetInt("CinemaId"),
        AttendanceId = row.GetIntN("AttendanceId"),
        WorkShiftId = row.GetIntN("WorkShiftId"),
        ClockInAt = row.GetDateTime("ClockInAt"),
        ClockOutAt = row.GetDateTime("ClockOutAt"),
        Reason = row.GetString("Reason"),
        Status = row.GetString("Status"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        DecidedBy = row.GetIntN("DecidedBy"),
        DecidedAt = row.GetDateTimeN("DecidedAt"),
        DecisionNote = row.GetStringN("DecisionNote"),
    };

    public static List<AttendanceCorrection> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<AttendanceCorrection> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "ORDER BY Id", null, conn, tx));

    public static AttendanceCorrection? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable(Columns + "WHERE Id = @1", new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(AttendanceCorrection item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO AttendanceCorrections (UserId, CinemaId, AttendanceId, WorkShiftId, ClockInAt, ClockOutAt, Reason, Status, CreatedAt, DecidedBy, DecidedAt, DecisionNote) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.UserId, item.CinemaId, DBUtil.Value(item.AttendanceId), DBUtil.Value(item.WorkShiftId), item.ClockInAt, item.ClockOutAt, item.Reason, item.Status, item.CreatedAt, DBUtil.Value(item.DecidedBy), DBUtil.Value(item.DecidedAt), DBUtil.Value(item.DecisionNote) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(AttendanceCorrection item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE AttendanceCorrections SET UserId = @1, CinemaId = @2, AttendanceId = @3, WorkShiftId = @4, ClockInAt = @5, ClockOutAt = @6, Reason = @7, Status = @8, CreatedAt = @9, DecidedBy = @10, DecidedAt = @11, DecisionNote = @12 WHERE Id = @13";
        var ps = new List<object> { item.UserId, item.CinemaId, DBUtil.Value(item.AttendanceId), DBUtil.Value(item.WorkShiftId), item.ClockInAt, item.ClockOutAt, item.Reason, item.Status, item.CreatedAt, DBUtil.Value(item.DecidedBy), DBUtil.Value(item.DecidedAt), DBUtil.Value(item.DecisionNote), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: đề nghị được giữ lại để truy vết.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM AttendanceCorrections WHERE Id = @1", new List<object> { id }, conn, tx);

    /// <summary>Đọc và khóa dòng tới hết transaction (duyệt, từ chối, hủy cùng lúc thì chỉ một bên thành công).</summary>
    public static AttendanceCorrection? Lock(int id, SqlConnection conn, SqlTransaction tx)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, UserId, CinemaId, AttendanceId, WorkShiftId, ClockInAt, ClockOutAt, Reason, Status, CreatedAt, DecidedBy, DecidedAt, DecisionNote FROM AttendanceCorrections WITH (UPDLOCK, ROWLOCK) WHERE Id = @1",
            new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Đề nghị của một người, mới nhất trước.</summary>
    public static List<AttendanceCorrection> ByUser(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "WHERE UserId = @1 ORDER BY CreatedAt DESC, Id DESC", new List<object> { userId }, conn, tx));

    /// <summary>Đề nghị đang chờ của một rạp, cũ nhất trước.</summary>
    public static List<AttendanceCorrection> PendingByCinema(int cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "WHERE CinemaId = @1 AND Status = 'PENDING' ORDER BY CreatedAt, Id", new List<object> { cinemaId }, conn, tx));

    /// <summary>Đề nghị đang chờ của một lượt hoặc của một ca chưa có lượt.</summary>
    public static AttendanceCorrection? PendingFor(int? attendanceId, int? workShiftId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = attendanceId is int a
            ? DBUtil.QueryDataTable(Columns + "WHERE AttendanceId = @1 AND Status = 'PENDING'", new List<object> { a }, conn, tx)
            : DBUtil.QueryDataTable(Columns + "WHERE AttendanceId IS NULL AND WorkShiftId = @1 AND Status = 'PENDING'", new List<object> { workShiftId ?? 0 }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }
}
