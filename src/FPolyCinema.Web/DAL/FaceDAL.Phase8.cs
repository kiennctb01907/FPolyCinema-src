using System.Data;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho chấm công bằng khuôn mặt (SPEC 3.20). Danh sách cho giao diện không đọc cột ảnh và mẫu (VARBINARY lớn):
// các câu SELECT thay chúng bằng NULL và trả thêm cờ HasPhoto.

/// <summary>Lượt chấm không kèm ảnh, có cờ còn ảnh hay không.</summary>
public sealed record FacePunchView(FacePunch Punch, bool HasPhoto);

/// <summary>Thông tin đăng ký không kèm mẫu và ảnh.</summary>
public sealed record FaceEnrollmentInfo(int Id, int UserId, int CinemaId, int WitnessedBy, string ConsentVersion, DateTime ConsentedAt, int TemplateCount, DateTime CreatedAt, bool HasPhoto);

public static partial class AttendanceKioskDAL
{
    /// <summary>Máy theo mã băm của mã thiết bị (kể cả máy đã thu hồi, service tự kiểm).</summary>
    public static AttendanceKiosk? ByTokenHash(string tokenHash, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, CinemaId, Name, TokenHash, CreatedBy, CreatedAt, RevokedBy, RevokedAt, LastSeenAt, OwnerUserId, ApprovedBy, ApprovedAt FROM AttendanceKiosks WHERE TokenHash = @1",
            new List<object> { tokenHash }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    public static List<AttendanceKiosk> ByCinema(int cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, Name, TokenHash, CreatedBy, CreatedAt, RevokedBy, RevokedAt, LastSeenAt, OwnerUserId, ApprovedBy, ApprovedAt FROM AttendanceKiosks WHERE CinemaId = @1 ORDER BY CASE WHEN RevokedAt IS NULL THEN 0 ELSE 1 END, CreatedAt DESC",
            new List<object> { cinemaId }, conn, tx));

    /// <summary>Ghi lần dùng gần nhất của máy.</summary>
    public static int Touch(int id, DateTime now) =>
        DBUtil.ExecuteNonQuery("UPDATE AttendanceKiosks SET LastSeenAt = @1 WHERE Id = @2", new List<object> { now, id });
}

public static partial class FaceEnrollmentDAL
{
    private static FaceEnrollmentInfo Info(DataRow r) => new(r.GetInt("Id"), r.GetInt("UserId"), r.GetInt("CinemaId"), r.GetInt("WitnessedBy"), r.GetString("ConsentVersion"),
        r.GetDateTime("ConsentedAt"), r.GetInt("TemplateCount"), r.GetDateTime("CreatedAt"), r.GetBool("HasPhoto"));

    public static FaceEnrollment? ByUser(int userId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, UserId, CinemaId, KioskId, WitnessedBy, ConsentVersion, ConsentedAt, Templates, TemplateCount, Model, CAST(NULL AS VARBINARY(MAX)) AS ReferencePhoto, CreatedAt FROM FaceEnrollments WHERE UserId = @1",
            new List<object> { userId }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Mọi đăng ký của một rạp kèm mẫu (không kèm ảnh), để chặn đăng ký trùng mặt (SPEC 3.20-03).</summary>
    public static List<FaceEnrollment> WithTemplatesByCinema(int cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, UserId, CinemaId, KioskId, WitnessedBy, ConsentVersion, ConsentedAt, Templates, TemplateCount, Model, CAST(NULL AS VARBINARY(MAX)) AS ReferencePhoto, CreatedAt FROM FaceEnrollments WHERE CinemaId = @1",
            new List<object> { cinemaId }, conn, tx));

    public static List<FaceEnrollmentInfo> InfoByCinema(int cinemaId) =>
        DBUtil.QueryDataTable("SELECT Id, UserId, CinemaId, WitnessedBy, ConsentVersion, ConsentedAt, TemplateCount, CreatedAt, CAST(CASE WHEN ReferencePhoto IS NULL THEN 0 ELSE 1 END AS BIT) AS HasPhoto FROM FaceEnrollments WHERE CinemaId = @1",
            new List<object> { cinemaId }).Rows.Cast<DataRow>().Select(Info).ToList();

    public static FaceEnrollmentInfo? InfoByUser(int userId)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, UserId, CinemaId, WitnessedBy, ConsentVersion, ConsentedAt, TemplateCount, CreatedAt, CAST(CASE WHEN ReferencePhoto IS NULL THEN 0 ELSE 1 END AS BIT) AS HasPhoto FROM FaceEnrollments WHERE UserId = @1",
            new List<object> { userId });
        return table.Rows.Count == 0 ? null : Info(table.Rows[0]);
    }

    /// <summary>Mọi người đã đăng ký khuôn mặt (không đọc mẫu).</summary>
    public static HashSet<int> EnrolledUserIds() =>
        DBUtil.QueryDataTable("SELECT UserId FROM FaceEnrollments", null).Rows.Cast<DataRow>().Select(r => r.GetInt("UserId")).ToHashSet();

    public static bool Exists(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM FaceEnrollments WHERE UserId = @1", new List<object> { userId }, conn, tx)) > 0;

    /// <summary>Ảnh đối chiếu lúc đăng ký và rạp của người đó.</summary>
    public static (int CinemaId, byte[]? Photo)? ReferencePhoto(int userId)
    {
        var table = DBUtil.QueryDataTable("SELECT CinemaId, ReferencePhoto FROM FaceEnrollments WHERE UserId = @1", new List<object> { userId });
        return table.Rows.Count == 0 ? null : (table.Rows[0].GetInt("CinemaId"), table.Rows[0].GetBytesN("ReferencePhoto"));
    }

    /// <summary>Xóa thật mẫu và ảnh đối chiếu của một người (SPEC 3.20-10, 3.20-11).</summary>
    public static int DeleteByUser(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM FaceEnrollments WHERE UserId = @1", new List<object> { userId }, conn, tx);

    /// <summary>Người đã đăng ký mà tài khoản đang khóa.</summary>
    public static List<int> LockedUserIds() =>
        DBUtil.QueryDataTable("SELECT f.UserId FROM FaceEnrollments f JOIN Users u ON u.Id = f.UserId WHERE u.Active = 0", null)
            .Rows.Cast<DataRow>().Select(r => r.GetInt("UserId")).ToList();

    /// <summary>Mọi bản hồ sơ lao động của những người đã đăng ký, để xét hết hợp đồng (SPEC 3.20-11).</summary>
    public static List<(int UserId, DateTime EffectiveDate, DateTime? EndDate)> ContractsOfEnrolled() =>
        DBUtil.QueryDataTable("SELECT c.UserId, c.EffectiveDate, c.EndDate FROM EmploymentContracts c JOIN FaceEnrollments f ON f.UserId = c.UserId", null)
            .Rows.Cast<DataRow>().Select(r => (r.GetInt("UserId"), r.GetDateTime("EffectiveDate"), r.GetDateTimeN("EndDate"))).ToList();
}

public static partial class FacePunchDAL
{
    private static List<FacePunchView> Views(DataTable t) => t.Rows.Cast<DataRow>().Select(r => new FacePunchView(FromDataRow(r), r.GetBool("HasPhoto"))).ToList();

    /// <summary>Các lần thử của một người từ since, để đếm lần không khớp liên tiếp (SPEC 3.20-07).</summary>
    public static List<FaceAttempt> AttemptsOf(int userId, DateTime since, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.QueryDataTable("SELECT AttemptAt, Result FROM FacePunches WHERE UserId = @1 AND AttemptAt >= @2 ORDER BY AttemptAt DESC, Id DESC", new List<object> { userId, since }, conn, tx)
            .Rows.Cast<DataRow>().Select(r => new FaceAttempt(r.GetDateTime("AttemptAt"), r.GetString("Result"))).ToList();

    /// <summary>Lượt chờ duyệt của một người (tối đa một).</summary>
    public static FacePunch? PendingOf(int userId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, KioskId, CinemaId, UserId, AttemptAt, Direction, Result, Score, AntiSpoof, Liveness, AttendanceId, CAST(NULL AS VARBINARY(MAX)) AS Photo, PhotoPurgedAt, DecidedBy, DecidedAt, DecisionNote, Offline, ClientPunchId, ClientAt FROM FacePunches WHERE UserId = @1 AND Result = 'PENDING' AND Offline = 0",
            new List<object> { userId }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Khóa một lượt để duyệt hoặc từ chối trong transaction (không đọc ảnh).</summary>
    public static FacePunch? LockById(int id, SqlConnection conn, SqlTransaction tx)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, KioskId, CinemaId, UserId, AttemptAt, Direction, Result, Score, AntiSpoof, Liveness, AttendanceId, CAST(NULL AS VARBINARY(MAX)) AS Photo, PhotoPurgedAt, DecidedBy, DecidedAt, DecisionNote, Offline, ClientPunchId, ClientAt FROM FacePunches WITH (UPDLOCK, ROWLOCK) WHERE Id = @1",
            new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Ghi kết quả duyệt (không đụng tới ảnh).</summary>
    public static int Decide(int id, string result, int? attendanceId, int by, DateTime at, string? note, SqlConnection conn, SqlTransaction tx) =>
        DBUtil.ExecuteNonQuery("UPDATE FacePunches SET Result = @1, AttendanceId = @2, DecidedBy = @3, DecidedAt = @4, DecisionNote = @5 WHERE Id = @6 AND Result = 'PENDING'",
            new List<object> { result, DBUtil.Value(attendanceId), by, at, DBUtil.Value(note), id }, conn, tx);

    public static List<FacePunchView> PendingByCinema(int cinemaId) =>
        Views(DBUtil.QueryDataTable("SELECT Id, KioskId, CinemaId, UserId, AttemptAt, Direction, Result, Score, AntiSpoof, Liveness, AttendanceId, CAST(NULL AS VARBINARY(MAX)) AS Photo, PhotoPurgedAt, DecidedBy, DecidedAt, DecisionNote, Offline, ClientPunchId, ClientAt, CAST(CASE WHEN Photo IS NULL THEN 0 ELSE 1 END AS BIT) AS HasPhoto FROM FacePunches WHERE CinemaId = @1 AND Result = 'PENDING' ORDER BY AttemptAt",
            new List<object> { cinemaId }));

    public static List<FacePunchView> ByCinema(int cinemaId, DateTime since) =>
        Views(DBUtil.QueryDataTable("SELECT Id, KioskId, CinemaId, UserId, AttemptAt, Direction, Result, Score, AntiSpoof, Liveness, AttendanceId, CAST(NULL AS VARBINARY(MAX)) AS Photo, PhotoPurgedAt, DecidedBy, DecidedAt, DecisionNote, Offline, ClientPunchId, ClientAt, CAST(CASE WHEN Photo IS NULL THEN 0 ELSE 1 END AS BIT) AS HasPhoto FROM FacePunches WHERE CinemaId = @1 AND AttemptAt >= @2 ORDER BY AttemptAt DESC, Id DESC",
            new List<object> { cinemaId, since }));

    public static int PendingCount(int cinemaId) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM FacePunches WHERE CinemaId = @1 AND Result = 'PENDING'", new List<object> { cinemaId }));

    /// <summary>Ảnh của một lượt và rạp của lượt đó.</summary>
    public static (int CinemaId, int UserId, byte[]? Photo)? PhotoOf(int id)
    {
        var table = DBUtil.QueryDataTable("SELECT CinemaId, UserId, Photo FROM FacePunches WHERE Id = @1", new List<object> { id });
        return table.Rows.Count == 0 ? null : (table.Rows[0].GetInt("CinemaId"), table.Rows[0].GetInt("UserId"), table.Rows[0].GetBytesN("Photo"));
    }

    /// <summary>Xóa ảnh các lượt chấm trước mốc before (lượt chờ duyệt giữ ảnh đến khi có kết quả) (SPEC 3.20-11).</summary>
    public static int PurgePhotos(DateTime before, DateTime now) =>
        DBUtil.ExecuteNonQuery("UPDATE FacePunches SET Photo = NULL, PhotoPurgedAt = @2 WHERE Photo IS NOT NULL AND AttemptAt < @1 AND Result <> 'PENDING'",
            new List<object> { before, now });
}
