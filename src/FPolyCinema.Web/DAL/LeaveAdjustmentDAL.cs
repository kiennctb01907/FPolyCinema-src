using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng LeaveAdjustments (một lần điều chỉnh phép năm, không sửa, không xóa (SPEC 3.18-10)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class LeaveAdjustmentDAL
{
    public static LeaveAdjustment FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        Year = row.GetInt("Year"),
        Days = row.GetDecimal("Days"),
        Reason = row.GetString("Reason"),
        CreatedBy = row.GetInt("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<LeaveAdjustment> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<LeaveAdjustment> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, Year, Days, Reason, CreatedBy, CreatedAt FROM LeaveAdjustments ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static LeaveAdjustment? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, Year, Days, Reason, CreatedBy, CreatedAt FROM LeaveAdjustments WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(LeaveAdjustment item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO LeaveAdjustments (UserId, Year, Days, Reason, CreatedBy, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.UserId, item.Year, item.Days, item.Reason, item.CreatedBy, item.CreatedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng. Nghiệp vụ không gọi hàm này: điều chỉnh phép không sửa được.</summary>
    public static int Update(LeaveAdjustment item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE LeaveAdjustments SET UserId = @1, Year = @2, Days = @3, Reason = @4, CreatedBy = @5, CreatedAt = @6 WHERE Id = @7";
        var ps = new List<object> { item.UserId, item.Year, item.Days, item.Reason, item.CreatedBy, item.CreatedAt, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: đơn nghỉ và điều chỉnh phép được giữ lại.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM LeaveAdjustments WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
