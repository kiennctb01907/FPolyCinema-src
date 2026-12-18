using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng CashMovements (phiếu rút tiền, thu, chi tiền mặt trong ca (SPEC 3.16-01..05)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class CashMovementDAL
{
    public static CashMovement FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        PosShiftId = row.GetInt("PosShiftId"),
        Type = row.GetString("Type"),
        Amount = row.GetLong("Amount"),
        Reason = row.GetString("Reason"),
        SealCode = row.GetStringN("SealCode"),
        CreatedBy = row.GetInt("CreatedBy"),
        ConfirmedBy = row.GetInt("ConfirmedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        VoidedAt = row.GetDateTimeN("VoidedAt"),
        VoidedBy = row.GetIntN("VoidedBy"),
        VoidConfirmedBy = row.GetIntN("VoidConfirmedBy"),
        VoidReason = row.GetStringN("VoidReason"),
    };

    public static List<CashMovement> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<CashMovement> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, PosShiftId, Type, Amount, Reason, SealCode, CreatedBy, ConfirmedBy, CreatedAt, VoidedAt, VoidedBy, VoidConfirmedBy, VoidReason FROM CashMovements ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static CashMovement? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, PosShiftId, Type, Amount, Reason, SealCode, CreatedBy, ConfirmedBy, CreatedAt, VoidedAt, VoidedBy, VoidConfirmedBy, VoidReason FROM CashMovements WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(CashMovement item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO CashMovements (PosShiftId, Type, Amount, Reason, SealCode, CreatedBy, ConfirmedBy, CreatedAt, VoidedAt, VoidedBy, VoidConfirmedBy, VoidReason) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.PosShiftId, item.Type, item.Amount, item.Reason, DBUtil.Value(item.SealCode), item.CreatedBy, item.ConfirmedBy, item.CreatedAt, DBUtil.Value(item.VoidedAt), DBUtil.Value(item.VoidedBy), DBUtil.Value(item.VoidConfirmedBy), DBUtil.Value(item.VoidReason) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(CashMovement item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE CashMovements SET PosShiftId = @1, Type = @2, Amount = @3, Reason = @4, SealCode = @5, CreatedBy = @6, ConfirmedBy = @7, CreatedAt = @8, VoidedAt = @9, VoidedBy = @10, VoidConfirmedBy = @11, VoidReason = @12 WHERE Id = @13";
        var ps = new List<object> { item.PosShiftId, item.Type, item.Amount, item.Reason, DBUtil.Value(item.SealCode), item.CreatedBy, item.ConfirmedBy, item.CreatedAt, DBUtil.Value(item.VoidedAt), DBUtil.Value(item.VoidedBy), DBUtil.Value(item.VoidConfirmedBy), DBUtil.Value(item.VoidReason), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: phiếu sai thì hủy phiếu.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM CashMovements WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
