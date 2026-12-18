using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho nhân sự mở rộng (SPEC 3.24): đồng ý làm thêm trên ca.

public static partial class WorkShiftDAL
{
    /// <summary>Đọc ca và khóa dòng tới hết transaction (trả lời đồng ý làm thêm, SPEC 3.24-02).</summary>
    public static WorkShift? GetByIdLocked(int id, SqlConnection conn, SqlTransaction tx)
    {
        const string sql = "SELECT Id, CinemaId, UserId, Position, StartAt, EndAt, Note, CreatedBy, CreatedAt, OvertimeConsent, OvertimeMinutes, OvertimeReasons, OvertimeConsentAt, OvertimeConsentNote FROM WorkShifts WITH (UPDLOCK, ROWLOCK) WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Ghi trạng thái đồng ý làm thêm của một ca (SPEC 3.24-01, 3.24-02, 3.24-04).</summary>
    public static void SetConsent(int id, string? status, int? minutes, string? reasons, DateTime? consentAt, string? note, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE WorkShifts SET OvertimeConsent = @1, OvertimeMinutes = @2, OvertimeReasons = @3, OvertimeConsentAt = @4, OvertimeConsentNote = @5 WHERE Id = @6",
            new List<object> { DBUtil.Value(status), DBUtil.Value(minutes), DBUtil.Value(reasons), DBUtil.Value(consentAt), DBUtil.Value(note), id }, conn, tx);

    /// <summary>Ca có giờ làm thêm của một người, kết thúc sau mốc from, mọi rạp (UI P9-09).</summary>
    public static List<WorkShift> OvertimeOfUser(int userId, DateTime from, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, UserId, Position, StartAt, EndAt, Note, CreatedBy, CreatedAt, OvertimeConsent, OvertimeMinutes, OvertimeReasons, OvertimeConsentAt, OvertimeConsentNote FROM WorkShifts WHERE UserId = @1 AND OvertimeConsent IS NOT NULL AND EndAt > @2 ORDER BY StartAt",
            new List<object> { userId, from }, conn, tx));
}
