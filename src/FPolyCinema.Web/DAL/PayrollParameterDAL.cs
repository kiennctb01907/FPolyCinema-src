using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng PayrollParameters (tham số lương có ngày hiệu lực (SPEC 3.26-01)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class PayrollParameterDAL
{
    public static PayrollParameter FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        ParamKey = row.GetString("ParamKey"),
        Value = row.GetString("Value"),
        EffectiveDate = row.GetDateTime("EffectiveDate"),
        Note = row.GetStringN("Note"),
        CreatedBy = row.GetIntN("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<PayrollParameter> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<PayrollParameter> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, ParamKey, Value, EffectiveDate, Note, CreatedBy, CreatedAt FROM PayrollParameters ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static PayrollParameter? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, ParamKey, Value, EffectiveDate, Note, CreatedBy, CreatedAt FROM PayrollParameters WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(PayrollParameter item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO PayrollParameters (ParamKey, Value, EffectiveDate, Note, CreatedBy, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.ParamKey, item.Value, item.EffectiveDate, DBUtil.Value(item.Note), DBUtil.Value(item.CreatedBy), item.CreatedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(PayrollParameter item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE PayrollParameters SET ParamKey = @1, Value = @2, EffectiveDate = @3, Note = @4, CreatedBy = @5, CreatedAt = @6 WHERE Id = @7";
        var ps = new List<object> { item.ParamKey, item.Value, item.EffectiveDate, DBUtil.Value(item.Note), DBUtil.Value(item.CreatedBy), item.CreatedAt, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM PayrollParameters WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
