using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho nhân viên tự đổi ca (SPEC 3.19). "Đang chờ" là PENDING_PEER hoặc PENDING_APPROVAL (CONTRACTS C3-53).

public static partial class WorkShiftDAL
{
    /// <summary>Đổi người giữ ca, giữ nguyên Id (áp dụng đổi ca, SPEC 3.19-08).</summary>
    public static int SetUser(int id, int userId, SqlConnection conn, SqlTransaction tx) =>
        DBUtil.ExecuteNonQuery("UPDATE WorkShifts SET UserId = @1 WHERE Id = @2", new List<object> { userId, id }, conn, tx);
}

public static partial class ShiftSwapRequestDAL
{
    /// <summary>Yêu cầu đang chờ có ca này ở bên người tạo hoặc bên người nhận.</summary>
    public static List<ShiftSwapRequest> PendingForShift(int shiftId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, Kind, ShiftId, ShiftUserId, ShiftStartAt, ShiftEndAt, TargetUserId, TargetShiftId, TargetShiftStartAt, TargetShiftEndAt, Reason, Status, RequesterConsent, TargetConsent, CreatedAt, ExpiresAt, RespondedAt, DecidedBy, DecidedAt, DecisionNote FROM ShiftSwapRequests WHERE (ShiftId = @1 OR TargetShiftId = @1) AND Status IN ('PENDING_PEER', 'PENDING_APPROVAL') ORDER BY Id",
            new List<object> { shiftId }, conn, tx));

    /// <summary>Yêu cầu một người tạo, gửi tới họ, hoặc ca đăng cho người nhận (OPEN đang chờ người nhận) của rạp họ; tạo từ since trở đi hoặc còn đang chờ.</summary>
    public static List<ShiftSwapRequest> ForUser(int userId, int cinemaId, DateTime since, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, Kind, ShiftId, ShiftUserId, ShiftStartAt, ShiftEndAt, TargetUserId, TargetShiftId, TargetShiftStartAt, TargetShiftEndAt, Reason, Status, RequesterConsent, TargetConsent, CreatedAt, ExpiresAt, RespondedAt, DecidedBy, DecidedAt, DecisionNote FROM ShiftSwapRequests WHERE (ShiftUserId = @1 OR TargetUserId = @1 OR (CinemaId = @2 AND Kind = 'OPEN' AND Status = 'PENDING_PEER')) AND (CreatedAt >= @3 OR Status IN ('PENDING_PEER', 'PENDING_APPROVAL')) ORDER BY ShiftStartAt, Id",
            new List<object> { userId, cinemaId, since }, conn, tx));

    /// <summary>Yêu cầu của một rạp (cinemaId rỗng là mọi rạp), lọc theo trạng thái nếu có; tạo hoặc có ca từ since trở đi, hoặc còn đang chờ.</summary>
    public static List<ShiftSwapRequest> ByCinema(int? cinemaId, string? status, DateTime since, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, Kind, ShiftId, ShiftUserId, ShiftStartAt, ShiftEndAt, TargetUserId, TargetShiftId, TargetShiftStartAt, TargetShiftEndAt, Reason, Status, RequesterConsent, TargetConsent, CreatedAt, ExpiresAt, RespondedAt, DecidedBy, DecidedAt, DecisionNote FROM ShiftSwapRequests WHERE (@1 IS NULL OR CinemaId = @1) AND (@2 IS NULL OR Status = @2) AND (CreatedAt >= @3 OR ShiftStartAt >= @3 OR Status IN ('PENDING_PEER', 'PENDING_APPROVAL')) ORDER BY ShiftStartAt DESC, Id DESC",
            new List<object> { DBUtil.Value(cinemaId), DBUtil.Value(status), since }, conn, tx));

    /// <summary>Yêu cầu đang chờ có một trong hai ca bắt đầu trong khoảng [from, until) (đánh dấu trên lịch tuần).</summary>
    public static List<ShiftSwapRequest> PendingBetween(int? cinemaId, DateTime from, DateTime until, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, Kind, ShiftId, ShiftUserId, ShiftStartAt, ShiftEndAt, TargetUserId, TargetShiftId, TargetShiftStartAt, TargetShiftEndAt, Reason, Status, RequesterConsent, TargetConsent, CreatedAt, ExpiresAt, RespondedAt, DecidedBy, DecidedAt, DecisionNote FROM ShiftSwapRequests WHERE (@1 IS NULL OR CinemaId = @1) AND Status IN ('PENDING_PEER', 'PENDING_APPROVAL') AND ((ShiftStartAt >= @2 AND ShiftStartAt < @3) OR (TargetShiftStartAt >= @2 AND TargetShiftStartAt < @3)) ORDER BY Id",
            new List<object> { DBUtil.Value(cinemaId), from, until }, conn, tx));

    /// <summary>Chuyển các yêu cầu đang chờ đã qua hạn sang EXPIRED; trả về số dòng đã chuyển.</summary>
    public static int ExpireDue(DateTime now, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE ShiftSwapRequests SET Status = 'EXPIRED' WHERE Status IN ('PENDING_PEER', 'PENDING_APPROVAL') AND ExpiresAt <= @1",
            new List<object> { now }, conn, tx);

    /// <summary>Chuyển mọi yêu cầu đang chờ có ca này sang VOIDED (ca bị sửa, xóa hoặc gỡ do nghỉ phép); trả về số dòng đã chuyển.</summary>
    public static int VoidForShift(int shiftId, DateTime now, string note, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE ShiftSwapRequests SET Status = 'VOIDED', DecidedAt = @2, DecisionNote = @3 WHERE (ShiftId = @1 OR TargetShiftId = @1) AND Status IN ('PENDING_PEER', 'PENDING_APPROVAL')",
            new List<object> { shiftId, now, note }, conn, tx);

    /// <summary>Số yêu cầu đang chờ chính người này trả lời (GIVE, SWAP gửi tới họ, chưa quá hạn).</summary>
    public static int WaitingFor(int userId, DateTime now, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM ShiftSwapRequests WHERE TargetUserId = @1 AND Status = 'PENDING_PEER' AND ExpiresAt > @2",
            new List<object> { userId, now }, conn, tx));
}
