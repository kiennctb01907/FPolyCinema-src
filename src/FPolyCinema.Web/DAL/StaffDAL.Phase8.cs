using System.Data;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho lịch làm việc, chấm công và kiểm tra mở, đóng rạp (SPEC 3.17).

public static partial class WorkShiftDAL
{

    /// <summary>Ca của một người giao với khoảng [from, until), mọi rạp.</summary>
    public static List<WorkShift> ByUserBetween(int userId, DateTime from, DateTime until, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, UserId, Position, StartAt, EndAt, Note, CreatedBy, CreatedAt, OvertimeConsent, OvertimeMinutes, OvertimeReasons, OvertimeConsentAt, OvertimeConsentNote FROM WorkShifts WHERE UserId = @1 AND StartAt < @3 AND EndAt > @2 ORDER BY StartAt",
            new List<object> { userId, from, until }, conn, tx));

    /// <summary>Mọi ca bắt đầu trong khoảng [from, until); cinemaId rỗng là mọi rạp.</summary>
    public static List<WorkShift> StartingBetween(int? cinemaId, DateTime from, DateTime until, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, UserId, Position, StartAt, EndAt, Note, CreatedBy, CreatedAt, OvertimeConsent, OvertimeMinutes, OvertimeReasons, OvertimeConsentAt, OvertimeConsentNote FROM WorkShifts WHERE (@1 IS NULL OR CinemaId = @1) AND StartAt >= @2 AND StartAt < @3 ORDER BY StartAt",
            new List<object> { DBUtil.Value(cinemaId), from, until }, conn, tx));

    public static bool HasAttendance(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM Attendances WHERE WorkShiftId = @1", new List<object> { id }, conn, tx)) > 0;
}

public static partial class UserDAL
{
    /// <summary>Khóa dòng nhân viên tới hết transaction để hai lần xếp ca cùng lúc cho một người không cùng lọt qua kiểm trùng giờ.</summary>
    public static void LockForSchedule(int userId, SqlConnection conn, SqlTransaction tx) =>
        DBUtil.ExecuteScalar("SELECT Id FROM Users WITH (UPDLOCK, ROWLOCK) WHERE Id = @1", new List<object> { userId }, conn, tx);
}

public static partial class AttendanceDAL
{
    private const string OpenSql = "SELECT TOP 1 Id, UserId, CinemaId, WorkShiftId, ClockInAt, ClockOutAt, Source, AdjustedInAt, AdjustedOutAt, AdjustReason, AdjustedBy, AdjustedAt, MissedOutAt, ExtraApprovedMinutes, ExtraApprovedBy, ExtraApprovedAt FROM Attendances WHERE UserId = @1 AND ClockOutAt IS NULL AND AdjustedOutAt IS NULL AND MissedOutAt IS NULL ORDER BY ClockInAt DESC";
    private const string OpenLockedSql = "SELECT TOP 1 Id, UserId, CinemaId, WorkShiftId, ClockInAt, ClockOutAt, Source, AdjustedInAt, AdjustedOutAt, AdjustReason, AdjustedBy, AdjustedAt, MissedOutAt, ExtraApprovedMinutes, ExtraApprovedBy, ExtraApprovedAt FROM Attendances WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE UserId = @1 AND ClockOutAt IS NULL AND AdjustedOutAt IS NULL AND MissedOutAt IS NULL ORDER BY ClockInAt DESC";

    /// <summary>
    /// Lượt đang mở của một người (chưa ra ca và chưa được điền giờ ra). Trong transaction thì khóa dòng: vào ca, ra ca và mở ca két
    /// cùng đi qua khóa này nên không có ca két nào mở sau khi người đó vừa ra ca.
    /// </summary>
    public static Attendance? GetOpenByUser(int userId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable((tx != null ? OpenLockedSql : OpenSql),
            new List<object> { userId }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    /// <summary>Lượt có giờ vào (sau sửa) trong khoảng [from, until); cinemaId rỗng là mọi rạp, userId rỗng là mọi người.</summary>
    public static List<Attendance> InBetween(int? cinemaId, int? userId, DateTime from, DateTime until, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(
            "SELECT Id, UserId, CinemaId, WorkShiftId, ClockInAt, ClockOutAt, Source, AdjustedInAt, AdjustedOutAt, AdjustReason, AdjustedBy, AdjustedAt, MissedOutAt, ExtraApprovedMinutes, ExtraApprovedBy, ExtraApprovedAt FROM Attendances WHERE (@1 IS NULL OR CinemaId = @1) AND (@2 IS NULL OR UserId = @2) AND COALESCE(AdjustedInAt, ClockInAt) >= @3 AND COALESCE(AdjustedInAt, ClockInAt) < @4 ORDER BY COALESCE(AdjustedInAt, ClockInAt)",
            new List<object> { DBUtil.Value(cinemaId), DBUtil.Value(userId), from, until }, conn, tx));

    /// <summary>Lượt có giờ bấm gốc (vào hoặc ra) từ since của một người, mới nhất trước; userId rỗng là mọi người của rạp cinemaId.</summary>
    public static List<Attendance> PunchedSince(int? cinemaId, int? userId, DateTime since, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(
            "SELECT Id, UserId, CinemaId, WorkShiftId, ClockInAt, ClockOutAt, Source, AdjustedInAt, AdjustedOutAt, AdjustReason, AdjustedBy, AdjustedAt, MissedOutAt, ExtraApprovedMinutes, ExtraApprovedBy, ExtraApprovedAt FROM Attendances WHERE (@1 IS NULL OR CinemaId = @1) AND (@2 IS NULL OR UserId = @2) AND (ClockInAt >= @3 OR ClockOutAt >= @3) ORDER BY COALESCE(ClockOutAt, ClockInAt) DESC",
            new List<object> { DBUtil.Value(cinemaId), DBUtil.Value(userId), since }, conn, tx));

    /// <summary>Các lượt đang mở ở một rạp (kể cả lượt quên ra ca từ những ngày trước).</summary>
    public static List<Attendance> OpenAt(int cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, UserId, CinemaId, WorkShiftId, ClockInAt, ClockOutAt, Source, AdjustedInAt, AdjustedOutAt, AdjustReason, AdjustedBy, AdjustedAt, MissedOutAt, ExtraApprovedMinutes, ExtraApprovedBy, ExtraApprovedAt FROM Attendances WHERE CinemaId = @1 AND ClockOutAt IS NULL AND AdjustedOutAt IS NULL AND MissedOutAt IS NULL ORDER BY ClockInAt",
            new List<object> { cinemaId }, conn, tx));
}

public static partial class ChecklistItemDAL
{
    public static List<ChecklistItem> ByCinema(int cinemaId, string? kind, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT * FROM ChecklistItems WHERE CinemaId = @1 AND (@2 IS NULL OR Kind = @2) ORDER BY Kind DESC, SortOrder, Id",
            new List<object> { cinemaId, DBUtil.Value(kind) }, conn, tx));

    public static bool HasResults(int id) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM ChecklistResults WHERE ItemId = @1", new List<object> { id })) > 0;
}

public static partial class ChecklistRunDAL
{
    public static ChecklistRun? Find(int cinemaId, string kind, DateTime businessDate, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable("SELECT * FROM ChecklistRuns WHERE CinemaId = @1 AND Kind = @2 AND BusinessDate = @3",
            new List<object> { cinemaId, kind, businessDate.Date }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }
}

public static partial class ChecklistResultDAL
{
    /// <summary>Kết quả của một lượt theo thứ tự ghi; dòng sau của cùng điểm kiểm là kết quả mới nhất.</summary>
    public static List<ChecklistResult> ByRun(int runId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT * FROM ChecklistResults WHERE RunId = @1 ORDER BY Id", new List<object> { runId }, conn, tx));
}

public static partial class ShowtimeDAL
{
    /// <summary>Giờ bắt đầu và kết thúc các suất chưa hủy của rạp bắt đầu trong khoảng (để tính khung giờ hoạt động).</summary>
    public static List<(DateTime Start, DateTime End)> TimesOfCinema(int cinemaId, DateTime from, DateTime until)
    {
        const string sql = "SELECT t.StartTime, t.EndTime FROM Showtimes t JOIN Auditoriums a ON a.Id = t.AuditoriumId" +
                           " WHERE a.CinemaId = @1 AND t.StartTime >= @2 AND t.StartTime < @3 AND t.OperationalStatus <> @4";
        return DBUtil.QueryDataTable(sql, new List<object> { cinemaId, from, until, OperationalStatus.Cancelled }).Rows.Cast<DataRow>()
            .Select(r => (r.GetDateTime("StartTime"), r.GetDateTime("EndTime"))).ToList();
    }

    /// <summary>Số phòng đang dọn và số suất trong ngày chưa kết thúc (kiểm tra đóng rạp).</summary>
    public static (int Cleaning, int NotEnded) ClosingCounts(int cinemaId, DateTime dayFrom, DateTime dayUntil, DateTime now)
    {
        const string sql = "SELECT COALESCE(SUM(CASE WHEN t.OperationalStatus = @5 THEN 1 ELSE 0 END), 0) AS Cleaning," +
                           " COALESCE(SUM(CASE WHEN t.EndTime > @4 AND t.OperationalStatus <> @6 THEN 1 ELSE 0 END), 0) AS NotEnded" +
                           " FROM Showtimes t JOIN Auditoriums a ON a.Id = t.AuditoriumId WHERE a.CinemaId = @1 AND t.StartTime >= @2 AND t.StartTime < @3";
        var r = DBUtil.QueryDataTable(sql, new List<object> { cinemaId, dayFrom, dayUntil, now, OperationalStatus.CleaningInProgress, OperationalStatus.Cancelled }).Rows[0];
        return (r.GetInt("Cleaning"), r.GetInt("NotEnded"));
    }
}
