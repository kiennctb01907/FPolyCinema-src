using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng DailyCloseAdjustments (điều chỉnh sau khi chốt ngày (SPEC 3.16-14)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class DailyCloseAdjustmentDAL
{
    public static DailyCloseAdjustment FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        DailyCloseId = row.GetInt("DailyCloseId"),
        Method = row.GetString("Method"),
        Target = row.GetString("Target"),
        Amount = row.GetLong("Amount"),
        Reason = row.GetString("Reason"),
        CreatedBy = row.GetInt("CreatedBy"),
        ApprovedBy = row.GetInt("ApprovedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<DailyCloseAdjustment> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<DailyCloseAdjustment> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, DailyCloseId, Method, Target, Amount, Reason, CreatedBy, ApprovedBy, CreatedAt FROM DailyCloseAdjustments ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static DailyCloseAdjustment? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, DailyCloseId, Method, Target, Amount, Reason, CreatedBy, ApprovedBy, CreatedAt FROM DailyCloseAdjustments WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(DailyCloseAdjustment item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO DailyCloseAdjustments (DailyCloseId, Method, Target, Amount, Reason, CreatedBy, ApprovedBy, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.DailyCloseId, item.Method, item.Target, item.Amount, item.Reason, item.CreatedBy, item.ApprovedBy, item.CreatedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng. Nghiệp vụ không gọi hàm này: ngày đã chốt và điều chỉnh không sửa được.</summary>
    public static int Update(DailyCloseAdjustment item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE DailyCloseAdjustments SET DailyCloseId = @1, Method = @2, Target = @3, Amount = @4, Reason = @5, CreatedBy = @6, ApprovedBy = @7, CreatedAt = @8 WHERE Id = @9";
        var ps = new List<object> { item.DailyCloseId, item.Method, item.Target, item.Amount, item.Reason, item.CreatedBy, item.ApprovedBy, item.CreatedAt, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM DailyCloseAdjustments WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
