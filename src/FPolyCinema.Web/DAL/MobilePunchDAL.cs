using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng MobilePunches (mỗi lần bấm thành công trên điện thoại kèm vị trí (SPEC 3.25-04)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class MobilePunchDAL
{
    public static MobilePunch FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        AttendanceId = row.GetInt("AttendanceId"),
        UserId = row.GetInt("UserId"),
        CinemaId = row.GetInt("CinemaId"),
        KioskId = row.GetInt("KioskId"),
        Action = row.GetString("Action"),
        PunchAt = row.GetDateTime("PunchAt"),
        Latitude = row.GetDecimal("Latitude"),
        Longitude = row.GetDecimal("Longitude"),
        AccuracyMeters = row.GetInt("AccuracyMeters"),
        DistanceMeters = row.GetInt("DistanceMeters"),
    };

    public static List<MobilePunch> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<MobilePunch> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, AttendanceId, UserId, CinemaId, KioskId, Action, PunchAt, Latitude, Longitude, AccuracyMeters, DistanceMeters FROM MobilePunches ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static MobilePunch? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, AttendanceId, UserId, CinemaId, KioskId, Action, PunchAt, Latitude, Longitude, AccuracyMeters, DistanceMeters FROM MobilePunches WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(MobilePunch item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO MobilePunches (AttendanceId, UserId, CinemaId, KioskId, Action, PunchAt, Latitude, Longitude, AccuracyMeters, DistanceMeters) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.AttendanceId, item.UserId, item.CinemaId, item.KioskId, item.Action, item.PunchAt, item.Latitude, item.Longitude, item.AccuracyMeters, item.DistanceMeters };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(MobilePunch item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE MobilePunches SET AttendanceId = @1, UserId = @2, CinemaId = @3, KioskId = @4, Action = @5, PunchAt = @6, Latitude = @7, Longitude = @8, AccuracyMeters = @9, DistanceMeters = @10 WHERE Id = @11";
        var ps = new List<object> { item.AttendanceId, item.UserId, item.CinemaId, item.KioskId, item.Action, item.PunchAt, item.Latitude, item.Longitude, item.AccuracyMeters, item.DistanceMeters, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: lần chấm trên điện thoại là bằng chứng.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM MobilePunches WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
