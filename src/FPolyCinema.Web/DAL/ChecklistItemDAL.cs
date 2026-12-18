using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng ChecklistItems (một mục trong danh mục kiểm tra mở hoặc đóng rạp (SPEC 3.17-12)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class ChecklistItemDAL
{
    public static ChecklistItem FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        CinemaId = row.GetInt("CinemaId"),
        Kind = row.GetString("Kind"),
        Area = row.GetString("Area"),
        Name = row.GetString("Name"),
        Scope = row.GetString("Scope"),
        Required = row.GetBool("Required"),
        MinValue = row.GetDecimalN("MinValue"),
        MaxValue = row.GetDecimalN("MaxValue"),
        Unit = row.GetStringN("Unit"),
        SortOrder = row.GetInt("SortOrder"),
        Active = row.GetBool("Active"),
    };

    public static List<ChecklistItem> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<ChecklistItem> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, Kind, Area, Name, Scope, Required, MinValue, MaxValue, Unit, SortOrder, Active FROM ChecklistItems ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static ChecklistItem? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, Kind, Area, Name, Scope, Required, MinValue, MaxValue, Unit, SortOrder, Active FROM ChecklistItems WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(ChecklistItem item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO ChecklistItems (CinemaId, Kind, Area, Name, Scope, Required, MinValue, MaxValue, Unit, SortOrder, Active) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.CinemaId, item.Kind, item.Area, item.Name, item.Scope, item.Required, DBUtil.Value(item.MinValue), DBUtil.Value(item.MaxValue), DBUtil.Value(item.Unit), item.SortOrder, item.Active };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(ChecklistItem item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE ChecklistItems SET CinemaId = @1, Kind = @2, Area = @3, Name = @4, Scope = @5, Required = @6, MinValue = @7, MaxValue = @8, Unit = @9, SortOrder = @10, Active = @11 WHERE Id = @12";
        var ps = new List<object> { item.CinemaId, item.Kind, item.Area, item.Name, item.Scope, item.Required, DBUtil.Value(item.MinValue), DBUtil.Value(item.MaxValue), DBUtil.Value(item.Unit), item.SortOrder, item.Active, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: dữ liệu chấm công và kiểm tra được giữ lại.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM ChecklistItems WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
