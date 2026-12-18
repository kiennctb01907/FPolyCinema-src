using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng ChecklistResults (kết quả kiểm một mục; kiểm lại thì thêm dòng mới (SPEC 3.17-13)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class ChecklistResultDAL
{
    public static ChecklistResult FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        RunId = row.GetInt("RunId"),
        ItemId = row.GetInt("ItemId"),
        AuditoriumId = row.GetIntN("AuditoriumId"),
        Passed = row.GetBool("Passed"),
        Value = row.GetDecimalN("Value"),
        Note = row.GetStringN("Note"),
        RecordedBy = row.GetInt("RecordedBy"),
        RecordedAt = row.GetDateTime("RecordedAt"),
    };

    public static List<ChecklistResult> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<ChecklistResult> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, RunId, ItemId, AuditoriumId, Passed, Value, Note, RecordedBy, RecordedAt FROM ChecklistResults ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static ChecklistResult? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, RunId, ItemId, AuditoriumId, Passed, Value, Note, RecordedBy, RecordedAt FROM ChecklistResults WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(ChecklistResult item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO ChecklistResults (RunId, ItemId, AuditoriumId, Passed, Value, Note, RecordedBy, RecordedAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.RunId, item.ItemId, DBUtil.Value(item.AuditoriumId), item.Passed, DBUtil.Value(item.Value), DBUtil.Value(item.Note), item.RecordedBy, item.RecordedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng. Nghiệp vụ không gọi hàm này: kết quả kiểm không sửa được.</summary>
    public static int Update(ChecklistResult item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE ChecklistResults SET RunId = @1, ItemId = @2, AuditoriumId = @3, Passed = @4, Value = @5, Note = @6, RecordedBy = @7, RecordedAt = @8 WHERE Id = @9";
        var ps = new List<object> { item.RunId, item.ItemId, DBUtil.Value(item.AuditoriumId), item.Passed, DBUtil.Value(item.Value), DBUtil.Value(item.Note), item.RecordedBy, item.RecordedAt, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: dữ liệu chấm công và kiểm tra được giữ lại.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM ChecklistResults WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
