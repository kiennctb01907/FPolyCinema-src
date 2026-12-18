using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng PayAdjustments (khoản điều chỉnh lương: tạm ứng, bồi thường, truy lĩnh, truy thu (SPEC 3.26-08..10)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class PayAdjustmentDAL
{
    public static PayAdjustment FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        CinemaId = row.GetInt("CinemaId"),
        UserId = row.GetInt("UserId"),
        Month = row.GetDateTime("Month"),
        Kind = row.GetString("Kind"),
        Amount = row.GetLong("Amount"),
        Reason = row.GetString("Reason"),
        DecisionNo = row.GetStringN("DecisionNo"),
        AppliedAmount = row.GetLong("AppliedAmount"),
        AppliedRunId = row.GetIntN("AppliedRunId"),
        CreatedBy = row.GetInt("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<PayAdjustment> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<PayAdjustment> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, UserId, Month, Kind, Amount, Reason, DecisionNo, AppliedAmount, AppliedRunId, CreatedBy, CreatedAt FROM PayAdjustments ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static PayAdjustment? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, UserId, Month, Kind, Amount, Reason, DecisionNo, AppliedAmount, AppliedRunId, CreatedBy, CreatedAt FROM PayAdjustments WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(PayAdjustment item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO PayAdjustments (CinemaId, UserId, Month, Kind, Amount, Reason, DecisionNo, AppliedAmount, AppliedRunId, CreatedBy, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.CinemaId, item.UserId, item.Month, item.Kind, item.Amount, item.Reason, DBUtil.Value(item.DecisionNo), item.AppliedAmount, DBUtil.Value(item.AppliedRunId), item.CreatedBy, item.CreatedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(PayAdjustment item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE PayAdjustments SET CinemaId = @1, UserId = @2, Month = @3, Kind = @4, Amount = @5, Reason = @6, DecisionNo = @7, AppliedAmount = @8, AppliedRunId = @9, CreatedBy = @10, CreatedAt = @11 WHERE Id = @12";
        var ps = new List<object> { item.CinemaId, item.UserId, item.Month, item.Kind, item.Amount, item.Reason, DBUtil.Value(item.DecisionNo), item.AppliedAmount, DBUtil.Value(item.AppliedRunId), item.CreatedBy, item.CreatedAt, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM PayAdjustments WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
