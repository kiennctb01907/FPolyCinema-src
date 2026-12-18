using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng ShiftSwapRequests (một yêu cầu đổi ca (SPEC 3.19)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class ShiftSwapRequestDAL
{
    public static ShiftSwapRequest FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        CinemaId = row.GetInt("CinemaId"),
        Kind = row.GetString("Kind"),
        ShiftId = row.GetInt("ShiftId"),
        ShiftUserId = row.GetInt("ShiftUserId"),
        ShiftStartAt = row.GetDateTime("ShiftStartAt"),
        ShiftEndAt = row.GetDateTime("ShiftEndAt"),
        TargetUserId = row.GetIntN("TargetUserId"),
        TargetShiftId = row.GetIntN("TargetShiftId"),
        TargetShiftStartAt = row.GetDateTimeN("TargetShiftStartAt"),
        TargetShiftEndAt = row.GetDateTimeN("TargetShiftEndAt"),
        Reason = row.GetStringN("Reason"),
        Status = row.GetString("Status"),
        RequesterConsent = row.GetBool("RequesterConsent"),
        TargetConsent = row.GetBool("TargetConsent"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        ExpiresAt = row.GetDateTime("ExpiresAt"),
        RespondedAt = row.GetDateTimeN("RespondedAt"),
        DecidedBy = row.GetIntN("DecidedBy"),
        DecidedAt = row.GetDateTimeN("DecidedAt"),
        DecisionNote = row.GetStringN("DecisionNote"),
    };

    public static List<ShiftSwapRequest> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<ShiftSwapRequest> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, Kind, ShiftId, ShiftUserId, ShiftStartAt, ShiftEndAt, TargetUserId, TargetShiftId, TargetShiftStartAt, TargetShiftEndAt, Reason, Status, RequesterConsent, TargetConsent, CreatedAt, ExpiresAt, RespondedAt, DecidedBy, DecidedAt, DecisionNote FROM ShiftSwapRequests ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static ShiftSwapRequest? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, Kind, ShiftId, ShiftUserId, ShiftStartAt, ShiftEndAt, TargetUserId, TargetShiftId, TargetShiftStartAt, TargetShiftEndAt, Reason, Status, RequesterConsent, TargetConsent, CreatedAt, ExpiresAt, RespondedAt, DecidedBy, DecidedAt, DecisionNote FROM ShiftSwapRequests WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(ShiftSwapRequest item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO ShiftSwapRequests (CinemaId, Kind, ShiftId, ShiftUserId, ShiftStartAt, ShiftEndAt, TargetUserId, TargetShiftId, TargetShiftStartAt, TargetShiftEndAt, Reason, Status, RequesterConsent, TargetConsent, CreatedAt, ExpiresAt, RespondedAt, DecidedBy, DecidedAt, DecisionNote) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12, @13, @14, @15, @16, @17, @18, @19, @20); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.CinemaId, item.Kind, item.ShiftId, item.ShiftUserId, item.ShiftStartAt, item.ShiftEndAt, DBUtil.Value(item.TargetUserId), DBUtil.Value(item.TargetShiftId), DBUtil.Value(item.TargetShiftStartAt), DBUtil.Value(item.TargetShiftEndAt), DBUtil.Value(item.Reason), item.Status, item.RequesterConsent, item.TargetConsent, item.CreatedAt, item.ExpiresAt, DBUtil.Value(item.RespondedAt), DBUtil.Value(item.DecidedBy), DBUtil.Value(item.DecidedAt), DBUtil.Value(item.DecisionNote) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(ShiftSwapRequest item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE ShiftSwapRequests SET CinemaId = @1, Kind = @2, ShiftId = @3, ShiftUserId = @4, ShiftStartAt = @5, ShiftEndAt = @6, TargetUserId = @7, TargetShiftId = @8, TargetShiftStartAt = @9, TargetShiftEndAt = @10, Reason = @11, Status = @12, RequesterConsent = @13, TargetConsent = @14, CreatedAt = @15, ExpiresAt = @16, RespondedAt = @17, DecidedBy = @18, DecidedAt = @19, DecisionNote = @20 WHERE Id = @21";
        var ps = new List<object> { item.CinemaId, item.Kind, item.ShiftId, item.ShiftUserId, item.ShiftStartAt, item.ShiftEndAt, DBUtil.Value(item.TargetUserId), DBUtil.Value(item.TargetShiftId), DBUtil.Value(item.TargetShiftStartAt), DBUtil.Value(item.TargetShiftEndAt), DBUtil.Value(item.Reason), item.Status, item.RequesterConsent, item.TargetConsent, item.CreatedAt, item.ExpiresAt, DBUtil.Value(item.RespondedAt), DBUtil.Value(item.DecidedBy), DBUtil.Value(item.DecidedAt), DBUtil.Value(item.DecisionNote), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: yêu cầu đổi ca được giữ lại để tra cứu.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM ShiftSwapRequests WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
