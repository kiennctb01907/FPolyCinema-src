using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng WorkShifts (một ca trong lịch làm việc (SPEC 3.17-01)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class WorkShiftDAL
{
    public static WorkShift FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        CinemaId = row.GetInt("CinemaId"),
        UserId = row.GetInt("UserId"),
        Position = row.GetString("Position"),
        StartAt = row.GetDateTime("StartAt"),
        EndAt = row.GetDateTime("EndAt"),
        Note = row.GetStringN("Note"),
        CreatedBy = row.GetInt("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        OvertimeConsent = row.GetStringN("OvertimeConsent"),
        OvertimeMinutes = row.GetIntN("OvertimeMinutes"),
        OvertimeReasons = row.GetStringN("OvertimeReasons"),
        OvertimeConsentAt = row.GetDateTimeN("OvertimeConsentAt"),
        OvertimeConsentNote = row.GetStringN("OvertimeConsentNote"),
    };

    public static List<WorkShift> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<WorkShift> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, UserId, Position, StartAt, EndAt, Note, CreatedBy, CreatedAt, OvertimeConsent, OvertimeMinutes, OvertimeReasons, OvertimeConsentAt, OvertimeConsentNote FROM WorkShifts ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static WorkShift? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, UserId, Position, StartAt, EndAt, Note, CreatedBy, CreatedAt, OvertimeConsent, OvertimeMinutes, OvertimeReasons, OvertimeConsentAt, OvertimeConsentNote FROM WorkShifts WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(WorkShift item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO WorkShifts (CinemaId, UserId, Position, StartAt, EndAt, Note, CreatedBy, CreatedAt, OvertimeConsent, OvertimeMinutes, OvertimeReasons, OvertimeConsentAt, OvertimeConsentNote) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12, @13); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.CinemaId, item.UserId, item.Position, item.StartAt, item.EndAt, DBUtil.Value(item.Note), item.CreatedBy, item.CreatedAt,
            DBUtil.Value(item.OvertimeConsent), DBUtil.Value(item.OvertimeMinutes), DBUtil.Value(item.OvertimeReasons), DBUtil.Value(item.OvertimeConsentAt), DBUtil.Value(item.OvertimeConsentNote) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(WorkShift item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE WorkShifts SET CinemaId = @1, UserId = @2, Position = @3, StartAt = @4, EndAt = @5, Note = @6, CreatedBy = @7, CreatedAt = @8, OvertimeConsent = @9, OvertimeMinutes = @10, OvertimeReasons = @11, OvertimeConsentAt = @12, OvertimeConsentNote = @13 WHERE Id = @14";
        var ps = new List<object> { item.CinemaId, item.UserId, item.Position, item.StartAt, item.EndAt, DBUtil.Value(item.Note), item.CreatedBy, item.CreatedAt,
            DBUtil.Value(item.OvertimeConsent), DBUtil.Value(item.OvertimeMinutes), DBUtil.Value(item.OvertimeReasons), DBUtil.Value(item.OvertimeConsentAt), DBUtil.Value(item.OvertimeConsentNote), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM WorkShifts WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
