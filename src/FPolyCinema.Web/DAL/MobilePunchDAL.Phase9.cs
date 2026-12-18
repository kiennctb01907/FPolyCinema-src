using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho chấm công trên điện thoại và khi mất mạng (SPEC 3.25).

public static partial class MobilePunchDAL
{
    /// <summary>Các lần bấm trên điện thoại của những lượt này (để trang chấm công hiện nguồn "Điện thoại" và khoảng cách, UI A17-08).</summary>
    public static List<MobilePunch> ByAttendances(IEnumerable<int> attendanceIds, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var ids = attendanceIds.Distinct().Select(i => (object)i).ToList();
        if (ids.Count == 0) return new();
        var ps = new List<object>();
        string sql = "SELECT Id, AttendanceId, UserId, CinemaId, KioskId, Action, PunchAt, Latitude, Longitude, AccuracyMeters, DistanceMeters FROM MobilePunches WHERE AttendanceId IN ("
            + DBUtil.InParams(ids, ps) + ") ORDER BY PunchAt, Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, ps, conn, tx));
    }
}

public static partial class AttendanceKioskDAL
{
    /// <summary>Điện thoại cá nhân đăng ký cho một rạp (chưa thu hồi), chờ duyệt trước.</summary>
    public static List<AttendanceKiosk> PhonesByCinema(int cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, Name, TokenHash, CreatedBy, CreatedAt, RevokedBy, RevokedAt, LastSeenAt, OwnerUserId, ApprovedBy, ApprovedAt FROM AttendanceKiosks WHERE CinemaId = @1 AND OwnerUserId IS NOT NULL AND RevokedAt IS NULL ORDER BY CASE WHEN ApprovedAt IS NULL THEN 0 ELSE 1 END, CreatedAt DESC",
            new List<object> { cinemaId }, conn, tx));

    /// <summary>Điện thoại chưa thu hồi của một người (đang dùng hoặc chờ duyệt).</summary>
    public static List<AttendanceKiosk> PhonesOf(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, Name, TokenHash, CreatedBy, CreatedAt, RevokedBy, RevokedAt, LastSeenAt, OwnerUserId, ApprovedBy, ApprovedAt FROM AttendanceKiosks WITH (UPDLOCK, HOLDLOCK) WHERE OwnerUserId = @1 AND RevokedAt IS NULL ORDER BY CreatedAt DESC",
            new List<object> { userId }, conn, tx));
}

public static partial class FacePunchDAL
{
    /// <summary>Lần chấm gửi bù đã ghi với mã lần chấm này của máy (SPEC 3.25-09), không đọc ảnh.</summary>
    public static FacePunch? ByClient(int kioskId, string clientPunchId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, KioskId, CinemaId, UserId, AttemptAt, Direction, Result, Score, AntiSpoof, Liveness, AttendanceId, CAST(NULL AS VARBINARY(MAX)) AS Photo, PhotoPurgedAt, DecidedBy, DecidedAt, DecisionNote, Offline, ClientPunchId, ClientAt FROM FacePunches WITH (UPDLOCK, HOLDLOCK) WHERE KioskId = @1 AND ClientPunchId = @2",
            new List<object> { kioskId, clientPunchId }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }
}

public static partial class FaceEnrollmentDAL
{
    /// <summary>Ghi phiên bản nội dung đồng ý mới và thời điểm đồng ý; không đổi mẫu (SPEC 3.25-06).</summary>
    public static int UpdateConsent(int userId, string version, DateTime at, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE FaceEnrollments SET ConsentVersion = @1, ConsentedAt = @2 WHERE UserId = @3", new List<object> { version, at, userId }, conn, tx);
}
