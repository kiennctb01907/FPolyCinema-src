using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng DailyCloseLines (số liệu một phương thức thanh toán của ngày đã chốt (SPEC 3.16-09)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class DailyCloseLineDAL
{
    public static DailyCloseLine FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        DailyCloseId = row.GetInt("DailyCloseId"),
        Method = row.GetString("Method"),
        InCount = row.GetInt("InCount"),
        InAmount = row.GetLong("InAmount"),
        RefundCount = row.GetInt("RefundCount"),
        RefundAmount = row.GetLong("RefundAmount"),
        ExpectedAmount = row.GetLong("ExpectedAmount"),
        ActualAmount = row.GetLong("ActualAmount"),
    };

    public static List<DailyCloseLine> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<DailyCloseLine> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, DailyCloseId, Method, InCount, InAmount, RefundCount, RefundAmount, ExpectedAmount, ActualAmount FROM DailyCloseLines ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static DailyCloseLine? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, DailyCloseId, Method, InCount, InAmount, RefundCount, RefundAmount, ExpectedAmount, ActualAmount FROM DailyCloseLines WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(DailyCloseLine item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO DailyCloseLines (DailyCloseId, Method, InCount, InAmount, RefundCount, RefundAmount, ExpectedAmount, ActualAmount) VALUES (@1, @2, @3, @4, @5, @6, @7, @8); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.DailyCloseId, item.Method, item.InCount, item.InAmount, item.RefundCount, item.RefundAmount, item.ExpectedAmount, item.ActualAmount };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng. Nghiệp vụ không gọi hàm này: ngày đã chốt và điều chỉnh không sửa được.</summary>
    public static int Update(DailyCloseLine item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE DailyCloseLines SET DailyCloseId = @1, Method = @2, InCount = @3, InAmount = @4, RefundCount = @5, RefundAmount = @6, ExpectedAmount = @7, ActualAmount = @8 WHERE Id = @9";
        var ps = new List<object> { item.DailyCloseId, item.Method, item.InCount, item.InAmount, item.RefundCount, item.RefundAmount, item.ExpectedAmount, item.ActualAmount, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM DailyCloseLines WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
