using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng DailyCloses (ngày sổ đã chốt của một rạp, số liệu cố định (SPEC 3.16-13)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class DailyCloseDAL
{
    public static DailyClose FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        CinemaId = row.GetInt("CinemaId"),
        BusinessDate = row.GetDateTime("BusinessDate"),
        PeriodFrom = row.GetDateTime("PeriodFrom"),
        PeriodUntil = row.GetDateTime("PeriodUntil"),
        ShiftCount = row.GetInt("ShiftCount"),
        OpeningFloatTotal = row.GetLong("OpeningFloatTotal"),
        PaidInTotal = row.GetLong("PaidInTotal"),
        PaidOutTotal = row.GetLong("PaidOutTotal"),
        SafeDropTotal = row.GetLong("SafeDropTotal"),
        CountedTotal = row.GetLong("CountedTotal"),
        DiscrepancyTotal = row.GetLong("DiscrepancyTotal"),
        CashWithoutShift = row.GetLong("CashWithoutShift"),
        Note = row.GetStringN("Note"),
        ClosedBy = row.GetInt("ClosedBy"),
        ApprovedBy = row.GetInt("ApprovedBy"),
        ClosedAt = row.GetDateTime("ClosedAt"),
    };

    public static List<DailyClose> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<DailyClose> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, BusinessDate, PeriodFrom, PeriodUntil, ShiftCount, OpeningFloatTotal, PaidInTotal, PaidOutTotal, SafeDropTotal, CountedTotal, DiscrepancyTotal, CashWithoutShift, Note, ClosedBy, ApprovedBy, ClosedAt FROM DailyCloses ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static DailyClose? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, BusinessDate, PeriodFrom, PeriodUntil, ShiftCount, OpeningFloatTotal, PaidInTotal, PaidOutTotal, SafeDropTotal, CountedTotal, DiscrepancyTotal, CashWithoutShift, Note, ClosedBy, ApprovedBy, ClosedAt FROM DailyCloses WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(DailyClose item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO DailyCloses (CinemaId, BusinessDate, PeriodFrom, PeriodUntil, ShiftCount, OpeningFloatTotal, PaidInTotal, PaidOutTotal, SafeDropTotal, CountedTotal, DiscrepancyTotal, CashWithoutShift, Note, ClosedBy, ApprovedBy, ClosedAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12, @13, @14, @15, @16); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.CinemaId, item.BusinessDate, item.PeriodFrom, item.PeriodUntil, item.ShiftCount, item.OpeningFloatTotal, item.PaidInTotal, item.PaidOutTotal, item.SafeDropTotal, item.CountedTotal, item.DiscrepancyTotal, item.CashWithoutShift, DBUtil.Value(item.Note), item.ClosedBy, item.ApprovedBy, item.ClosedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng. Nghiệp vụ không gọi hàm này: ngày đã chốt và điều chỉnh không sửa được.</summary>
    public static int Update(DailyClose item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE DailyCloses SET CinemaId = @1, BusinessDate = @2, PeriodFrom = @3, PeriodUntil = @4, ShiftCount = @5, OpeningFloatTotal = @6, PaidInTotal = @7, PaidOutTotal = @8, SafeDropTotal = @9, CountedTotal = @10, DiscrepancyTotal = @11, CashWithoutShift = @12, Note = @13, ClosedBy = @14, ApprovedBy = @15, ClosedAt = @16 WHERE Id = @17";
        var ps = new List<object> { item.CinemaId, item.BusinessDate, item.PeriodFrom, item.PeriodUntil, item.ShiftCount, item.OpeningFloatTotal, item.PaidInTotal, item.PaidOutTotal, item.SafeDropTotal, item.CountedTotal, item.DiscrepancyTotal, item.CashWithoutShift, DBUtil.Value(item.Note), item.ClosedBy, item.ApprovedBy, item.ClosedAt, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM DailyCloses WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
