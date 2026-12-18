using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng Attendances (một lượt chấm công vào ca, ra ca (SPEC 3.17-06..10). Giờ bấm gốc không đổi; giờ sửa ghi ở AdjustedInAt, AdjustedOutAt). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class AttendanceDAL
{
    public static Attendance FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        CinemaId = row.GetInt("CinemaId"),
        WorkShiftId = row.GetIntN("WorkShiftId"),
        ClockInAt = row.GetDateTime("ClockInAt"),
        ClockOutAt = row.GetDateTimeN("ClockOutAt"),
        Source = row.GetString("Source"),
        AdjustedInAt = row.GetDateTimeN("AdjustedInAt"),
        AdjustedOutAt = row.GetDateTimeN("AdjustedOutAt"),
        AdjustReason = row.GetStringN("AdjustReason"),
        AdjustedBy = row.GetIntN("AdjustedBy"),
        AdjustedAt = row.GetDateTimeN("AdjustedAt"),
        MissedOutAt = row.GetDateTimeN("MissedOutAt"),
        ExtraApprovedMinutes = row.GetIntN("ExtraApprovedMinutes"),
        ExtraApprovedBy = row.GetIntN("ExtraApprovedBy"),
        ExtraApprovedAt = row.GetDateTimeN("ExtraApprovedAt"),
    };

    public static List<Attendance> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<Attendance> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, CinemaId, WorkShiftId, ClockInAt, ClockOutAt, Source, AdjustedInAt, AdjustedOutAt, AdjustReason, AdjustedBy, AdjustedAt, MissedOutAt, ExtraApprovedMinutes, ExtraApprovedBy, ExtraApprovedAt FROM Attendances ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static Attendance? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, CinemaId, WorkShiftId, ClockInAt, ClockOutAt, Source, AdjustedInAt, AdjustedOutAt, AdjustReason, AdjustedBy, AdjustedAt, MissedOutAt, ExtraApprovedMinutes, ExtraApprovedBy, ExtraApprovedAt FROM Attendances WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(Attendance item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO Attendances (UserId, CinemaId, WorkShiftId, ClockInAt, ClockOutAt, Source, AdjustedInAt, AdjustedOutAt, AdjustReason, AdjustedBy, AdjustedAt, MissedOutAt, ExtraApprovedMinutes, ExtraApprovedBy, ExtraApprovedAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12, @13, @14, @15); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.UserId, item.CinemaId, DBUtil.Value(item.WorkShiftId), item.ClockInAt, DBUtil.Value(item.ClockOutAt), item.Source, DBUtil.Value(item.AdjustedInAt), DBUtil.Value(item.AdjustedOutAt), DBUtil.Value(item.AdjustReason), DBUtil.Value(item.AdjustedBy), DBUtil.Value(item.AdjustedAt), DBUtil.Value(item.MissedOutAt), DBUtil.Value(item.ExtraApprovedMinutes), DBUtil.Value(item.ExtraApprovedBy), DBUtil.Value(item.ExtraApprovedAt) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(Attendance item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE Attendances SET UserId = @1, CinemaId = @2, WorkShiftId = @3, ClockInAt = @4, ClockOutAt = @5, Source = @6, AdjustedInAt = @7, AdjustedOutAt = @8, AdjustReason = @9, AdjustedBy = @10, AdjustedAt = @11, MissedOutAt = @12, ExtraApprovedMinutes = @13, ExtraApprovedBy = @14, ExtraApprovedAt = @15 WHERE Id = @16";
        var ps = new List<object> { item.UserId, item.CinemaId, DBUtil.Value(item.WorkShiftId), item.ClockInAt, DBUtil.Value(item.ClockOutAt), item.Source, DBUtil.Value(item.AdjustedInAt), DBUtil.Value(item.AdjustedOutAt), DBUtil.Value(item.AdjustReason), DBUtil.Value(item.AdjustedBy), DBUtil.Value(item.AdjustedAt), DBUtil.Value(item.MissedOutAt), DBUtil.Value(item.ExtraApprovedMinutes), DBUtil.Value(item.ExtraApprovedBy), DBUtil.Value(item.ExtraApprovedAt), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: dữ liệu chấm công và kiểm tra được giữ lại.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM Attendances WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
