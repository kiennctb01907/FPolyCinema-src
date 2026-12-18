using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng MinimumWages (lương tối thiểu của một vùng từ một ngày hiệu lực (SPEC 3.18-04)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class MinimumWageDAL
{
    public static MinimumWage FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        Region = row.GetString("Region"),
        EffectiveDate = row.GetDateTime("EffectiveDate"),
        MonthlyAmount = row.GetLong("MonthlyAmount"),
        HourlyAmount = row.GetLong("HourlyAmount"),
        Note = row.GetStringN("Note"),
        CreatedBy = row.GetIntN("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<MinimumWage> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<MinimumWage> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, Region, EffectiveDate, MonthlyAmount, HourlyAmount, Note, CreatedBy, CreatedAt FROM MinimumWages ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static MinimumWage? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, Region, EffectiveDate, MonthlyAmount, HourlyAmount, Note, CreatedBy, CreatedAt FROM MinimumWages WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(MinimumWage item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO MinimumWages (Region, EffectiveDate, MonthlyAmount, HourlyAmount, Note, CreatedBy, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6, @7); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.Region, item.EffectiveDate, item.MonthlyAmount, item.HourlyAmount, DBUtil.Value(item.Note), DBUtil.Value(item.CreatedBy), item.CreatedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(MinimumWage item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE MinimumWages SET Region = @1, EffectiveDate = @2, MonthlyAmount = @3, HourlyAmount = @4, Note = @5, CreatedBy = @6, CreatedAt = @7 WHERE Id = @8";
        var ps = new List<object> { item.Region, item.EffectiveDate, item.MonthlyAmount, item.HourlyAmount, DBUtil.Value(item.Note), DBUtil.Value(item.CreatedBy), item.CreatedAt, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM MinimumWages WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
