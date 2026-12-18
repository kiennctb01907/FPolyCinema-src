using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng ChecklistRuns (một lượt kiểm tra mở hoặc đóng rạp trong ngày vận hành (SPEC 3.17-13)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class ChecklistRunDAL
{
    public static ChecklistRun FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        CinemaId = row.GetInt("CinemaId"),
        Kind = row.GetString("Kind"),
        BusinessDate = row.GetDateTime("BusinessDate"),
        StartedBy = row.GetInt("StartedBy"),
        StartedAt = row.GetDateTime("StartedAt"),
        CompletedBy = row.GetIntN("CompletedBy"),
        CompletedAt = row.GetDateTimeN("CompletedAt"),
        Note = row.GetStringN("Note"),
    };

    public static List<ChecklistRun> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<ChecklistRun> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, Kind, BusinessDate, StartedBy, StartedAt, CompletedBy, CompletedAt, Note FROM ChecklistRuns ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static ChecklistRun? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, Kind, BusinessDate, StartedBy, StartedAt, CompletedBy, CompletedAt, Note FROM ChecklistRuns WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(ChecklistRun item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO ChecklistRuns (CinemaId, Kind, BusinessDate, StartedBy, StartedAt, CompletedBy, CompletedAt, Note) VALUES (@1, @2, @3, @4, @5, @6, @7, @8); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.CinemaId, item.Kind, item.BusinessDate, item.StartedBy, item.StartedAt, DBUtil.Value(item.CompletedBy), DBUtil.Value(item.CompletedAt), DBUtil.Value(item.Note) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(ChecklistRun item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE ChecklistRuns SET CinemaId = @1, Kind = @2, BusinessDate = @3, StartedBy = @4, StartedAt = @5, CompletedBy = @6, CompletedAt = @7, Note = @8 WHERE Id = @9";
        var ps = new List<object> { item.CinemaId, item.Kind, item.BusinessDate, item.StartedBy, item.StartedAt, DBUtil.Value(item.CompletedBy), DBUtil.Value(item.CompletedAt), DBUtil.Value(item.Note), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: dữ liệu chấm công và kiểm tra được giữ lại.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM ChecklistRuns WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
