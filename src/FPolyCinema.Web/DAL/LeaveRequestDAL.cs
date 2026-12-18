using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng LeaveRequests (một đơn nghỉ (SPEC 3.18-07..16)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class LeaveRequestDAL
{
    public static LeaveRequest FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        CinemaId = row.GetInt("CinemaId"),
        LeaveType = row.GetString("LeaveType"),
        FromDate = row.GetDateTime("FromDate"),
        ToDate = row.GetDateTime("ToDate"),
        HalfDay = row.GetBool("HalfDay"),
        Days = row.GetDecimal("Days"),
        Reason = row.GetStringN("Reason"),
        Status = row.GetString("Status"),
        CreatedBy = row.GetInt("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        DecidedBy = row.GetIntN("DecidedBy"),
        DecidedAt = row.GetDateTimeN("DecidedAt"),
        DecisionNote = row.GetStringN("DecisionNote"),
    };

    public static List<LeaveRequest> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<LeaveRequest> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, CinemaId, LeaveType, FromDate, ToDate, HalfDay, Days, Reason, Status, CreatedBy, CreatedAt, DecidedBy, DecidedAt, DecisionNote FROM LeaveRequests ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static LeaveRequest? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, CinemaId, LeaveType, FromDate, ToDate, HalfDay, Days, Reason, Status, CreatedBy, CreatedAt, DecidedBy, DecidedAt, DecisionNote FROM LeaveRequests WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(LeaveRequest item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO LeaveRequests (UserId, CinemaId, LeaveType, FromDate, ToDate, HalfDay, Days, Reason, Status, CreatedBy, CreatedAt, DecidedBy, DecidedAt, DecisionNote) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12, @13, @14); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.UserId, item.CinemaId, item.LeaveType, item.FromDate, item.ToDate, item.HalfDay, item.Days, DBUtil.Value(item.Reason), item.Status, item.CreatedBy, item.CreatedAt, DBUtil.Value(item.DecidedBy), DBUtil.Value(item.DecidedAt), DBUtil.Value(item.DecisionNote) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(LeaveRequest item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE LeaveRequests SET UserId = @1, CinemaId = @2, LeaveType = @3, FromDate = @4, ToDate = @5, HalfDay = @6, Days = @7, Reason = @8, Status = @9, CreatedBy = @10, CreatedAt = @11, DecidedBy = @12, DecidedAt = @13, DecisionNote = @14 WHERE Id = @15";
        var ps = new List<object> { item.UserId, item.CinemaId, item.LeaveType, item.FromDate, item.ToDate, item.HalfDay, item.Days, DBUtil.Value(item.Reason), item.Status, item.CreatedBy, item.CreatedAt, DBUtil.Value(item.DecidedBy), DBUtil.Value(item.DecidedAt), DBUtil.Value(item.DecisionNote), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: đơn nghỉ và điều chỉnh phép được giữ lại.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM LeaveRequests WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
