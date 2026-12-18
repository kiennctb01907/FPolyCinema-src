using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng FacePunches (một lần chấm công tại máy bằng khuôn mặt hoặc lượt chờ duyệt (SPEC 3.20-05..08)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// Cột nhị phân có thể NULL được ép kiểu VARBINARY(MAX) trong câu lệnh vì tham số NULL mặc định là NVARCHAR.
/// </summary>
public static partial class FacePunchDAL
{
    public static FacePunch FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        KioskId = row.GetInt("KioskId"),
        CinemaId = row.GetInt("CinemaId"),
        UserId = row.GetInt("UserId"),
        AttemptAt = row.GetDateTime("AttemptAt"),
        Direction = row.GetStringN("Direction"),
        Result = row.GetString("Result"),
        Score = row.GetDecimalN("Score"),
        AntiSpoof = row.GetDecimalN("AntiSpoof"),
        Liveness = row.GetDecimalN("Liveness"),
        AttendanceId = row.GetIntN("AttendanceId"),
        Photo = row.GetBytesN("Photo"),
        PhotoPurgedAt = row.GetDateTimeN("PhotoPurgedAt"),
        DecidedBy = row.GetIntN("DecidedBy"),
        DecidedAt = row.GetDateTimeN("DecidedAt"),
        DecisionNote = row.GetStringN("DecisionNote"),
        Offline = row.GetBool("Offline"),
        ClientPunchId = row.GetStringN("ClientPunchId"),
        ClientAt = row.GetDateTimeN("ClientAt"),
    };

    public static List<FacePunch> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<FacePunch> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, KioskId, CinemaId, UserId, AttemptAt, Direction, Result, Score, AntiSpoof, Liveness, AttendanceId, Photo, PhotoPurgedAt, DecidedBy, DecidedAt, DecisionNote, Offline, ClientPunchId, ClientAt FROM FacePunches ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static FacePunch? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, KioskId, CinemaId, UserId, AttemptAt, Direction, Result, Score, AntiSpoof, Liveness, AttendanceId, Photo, PhotoPurgedAt, DecidedBy, DecidedAt, DecisionNote, Offline, ClientPunchId, ClientAt FROM FacePunches WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(FacePunch item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO FacePunches (KioskId, CinemaId, UserId, AttemptAt, Direction, Result, Score, AntiSpoof, Liveness, AttendanceId, Photo, PhotoPurgedAt, DecidedBy, DecidedAt, DecisionNote, Offline, ClientPunchId, ClientAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, CAST(@11 AS VARBINARY(MAX)), @12, @13, @14, @15, @16, @17, @18); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.KioskId, item.CinemaId, item.UserId, item.AttemptAt, DBUtil.Value(item.Direction), item.Result, DBUtil.Value(item.Score), DBUtil.Value(item.AntiSpoof), DBUtil.Value(item.Liveness), DBUtil.Value(item.AttendanceId), DBUtil.Value(item.Photo), DBUtil.Value(item.PhotoPurgedAt), DBUtil.Value(item.DecidedBy), DBUtil.Value(item.DecidedAt), DBUtil.Value(item.DecisionNote), item.Offline, DBUtil.Value(item.ClientPunchId), DBUtil.Value(item.ClientAt) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(FacePunch item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE FacePunches SET KioskId = @1, CinemaId = @2, UserId = @3, AttemptAt = @4, Direction = @5, Result = @6, Score = @7, AntiSpoof = @8, Liveness = @9, AttendanceId = @10, Photo = CAST(@11 AS VARBINARY(MAX)), PhotoPurgedAt = @12, DecidedBy = @13, DecidedAt = @14, DecisionNote = @15, Offline = @16, ClientPunchId = @17, ClientAt = @18 WHERE Id = @19";
        var ps = new List<object> { item.KioskId, item.CinemaId, item.UserId, item.AttemptAt, DBUtil.Value(item.Direction), item.Result, DBUtil.Value(item.Score), DBUtil.Value(item.AntiSpoof), DBUtil.Value(item.Liveness), DBUtil.Value(item.AttendanceId), DBUtil.Value(item.Photo), DBUtil.Value(item.PhotoPurgedAt), DBUtil.Value(item.DecidedBy), DBUtil.Value(item.DecidedAt), DBUtil.Value(item.DecisionNote), item.Offline, DBUtil.Value(item.ClientPunchId), DBUtil.Value(item.ClientAt), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: lượt chấm được giữ, chỉ ảnh bị xóa sau FacePhotoRetentionDays ngày.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM FacePunches WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
