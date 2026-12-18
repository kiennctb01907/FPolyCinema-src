using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Nghỉ giữa giờ (SPEC 3.24-05..09): nhân viên tự bấm Bắt đầu nghỉ, Quay lại làm; quản lý thêm, xóa lần nghỉ cho người quên bấm.
/// Giờ nghỉ được trả lương nên không trừ khỏi giờ có mặt, giờ tính công.
/// </summary>
public partial class AttendanceService
{
    public static BreakSpan Span(AttendanceBreak b) => new(b.StartAt, b.EndAt);

    /// <summary>Lần nghỉ đang mở của lượt đang mở của người này (UI P9-10).</summary>
    public static AttendanceBreak? OpenBreakOf(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        AttendanceDAL.GetOpenByUser(userId, conn, tx) is { } open ? AttendanceBreakDAL.OpenOf(open.Id, conn, tx) : null;

    /// <summary>Bắt đầu nghỉ: đang trong ca (lượt mở, chưa quá AttendanceStaleHours giờ) ở rạp này và chưa đang nghỉ (SPEC 3.24-05).</summary>
    public AttendanceBreak StartBreak(int userId, int cinemaId, MobileContext? mobile = null)
    {
        var now = _clock.Now;
        return StartBreakCore(userId, cinemaId, now, _rules, mobile == null ? null : (a, conn, tx) => MobilePunchService.Record(mobile, a, MobilePunchAction.BreakStart, now, conn, tx));
    }

    internal static AttendanceBreak StartBreakCore(int userId, int cinemaId, DateTime now, CinemaRules rules, Action<Attendance, SqlConnection, SqlTransaction>? after)
    {
        return DBUtil.InTransaction((conn, tx) =>
        {
            var open = AttendanceDAL.GetOpenByUser(userId, conn, tx);
            if (open == null || open.CinemaId != cinemaId || IsStaleOpen(open, now, rules))
                throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn chưa vào ca ở rạp này nên không bắt đầu nghỉ được.");
            if (AttendanceBreakDAL.OpenOf(open.Id, conn, tx) is { } b)
                throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"Bạn đang nghỉ từ {Fmt.Time(b.StartAt)}.");
            var nb = new AttendanceBreak { AttendanceId = open.Id, StartAt = now, Source = BreakSource.Self, CreatedBy = userId, CreatedAt = now };
            AttendanceBreakDAL.Insert(nb, conn, tx);
            after?.Invoke(open, conn, tx);
            return nb;
        });
    }

    /// <summary>Quay lại làm: kết thúc lần nghỉ đang mở (SPEC 3.24-05).</summary>
    public AttendanceBreak EndBreak(int userId, MobileContext? mobile = null)
    {
        var now = _clock.Now;
        return EndBreakCore(userId, now, mobile == null ? null : (a, conn, tx) => MobilePunchService.Record(mobile, a, MobilePunchAction.BreakEnd, now, conn, tx));
    }

    internal static AttendanceBreak EndBreakCore(int userId, DateTime now, Action<Attendance, SqlConnection, SqlTransaction>? after)
    {
        return DBUtil.InTransaction((conn, tx) =>
        {
            var open = AttendanceDAL.GetOpenByUser(userId, conn, tx);
            var b = open == null ? null : AttendanceBreakDAL.OpenOf(open.Id, conn, tx);
            if (b == null) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn không đang nghỉ giữa giờ.");
            EndBreakAt(b, now, conn, tx);
            after?.Invoke(open!, conn, tx);
            return b;
        });
    }

    /// <summary>Kết thúc lần nghỉ lúc at; nghỉ chưa trọn một giây (bấm nhầm) thì xóa.</summary>
    private static void EndBreakAt(AttendanceBreak b, DateTime at, SqlConnection conn, SqlTransaction tx)
    {
        if (at <= b.StartAt) { AttendanceBreakDAL.Delete(b.Id, conn, tx); return; }
        b.EndAt = at;
        AttendanceBreakDAL.Update(b, conn, tx);
    }

    /// <summary>Lượt có giờ ra (ra ca, quản lý điền giờ ra): lần nghỉ đang mở kết thúc lúc đó (SPEC 3.24-05).</summary>
    private static void CloseOpenBreak(int attendanceId, DateTime outAt, SqlConnection conn, SqlTransaction tx)
    {
        if (AttendanceBreakDAL.OpenOf(attendanceId, conn, tx) is { } b) EndBreakAt(b, outAt, conn, tx);
    }

    /// <summary>Câu báo khi người đang nghỉ làm thao tác cần đang trong ca (SPEC 3.24-06).</summary>
    public static string OnBreakMessage(string action) => $"Bạn đang nghỉ giữa giờ, bấm Quay lại làm trước khi {action}.";

    // ------------------------------------------------------------------ quản lý thêm, xóa lần nghỉ (SPEC 3.24-08)

    private Attendance ManagedAttendance(int attendanceId, int by, int? scopeCinemaId, SqlConnection conn, SqlTransaction tx)
    {
        var a = AttendanceDAL.GetById(attendanceId, conn, tx);
        if (a == null || !CinemaScopeRules.CanAccess(scopeCinemaId, a.CinemaId)) throw CategoryService.NotFound("Không tìm thấy lượt chấm công.");
        ApprovalRules.EnsureDifferentApprover(a.UserId, by);
        EnsureMonthOpen(a.CinemaId, AttendanceRules.MonthOf(Effective(a).In), conn, tx);
        return a;
    }

    public AttendanceBreak AddBreak(int attendanceId, DateTime? start, DateTime? end, string? reason, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var a = ManagedAttendance(attendanceId, by, scopeCinemaId, conn, tx);
            var t = Effective(a);
            var errors = BreakRules.ValidateManual(t.In, t.Out, start, end, AttendanceBreakDAL.ByAttendance(a.Id, conn, tx).Select(Span), reason);
            if (errors.Count > 0) throw FieldErrors.Of(errors);
            var b = new AttendanceBreak { AttendanceId = a.Id, StartAt = start!.Value, EndAt = end, Source = BreakSource.Manual, Reason = reason!.Trim(), CreatedBy = by, CreatedAt = now };
            AttendanceBreakDAL.Insert(b, conn, tx);
            BreakAudit(a, by, $"Thêm lần nghỉ {Fmt.Time(b.StartAt)} – {Fmt.Time(end!.Value)}", b.Reason, now, conn, tx);
            return b;
        });
    }

    public void DeleteBreak(int breakId, string? reason, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        var r = reason?.Trim() ?? string.Empty;
        if (r.Length < BreakRules.ReasonMin || r.Length > BreakRules.ReasonMax) throw FieldErrors.Of("reason", $"Lý do từ {BreakRules.ReasonMin} đến {BreakRules.ReasonMax} ký tự.");
        DBUtil.InTransaction((conn, tx) =>
        {
            var b = AttendanceBreakDAL.GetById(breakId, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy lần nghỉ.");
            var a = ManagedAttendance(b.AttendanceId, by, scopeCinemaId, conn, tx);
            if (b.EndAt == null) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Nhân viên đang nghỉ; lần nghỉ này kết thúc khi họ bấm Quay lại làm hoặc ra ca.");
            AttendanceBreakDAL.Delete(b.Id, conn, tx);
            BreakAudit(a, by, $"Xóa lần nghỉ {Fmt.Time(b.StartAt)} – {Fmt.Time(b.EndAt.Value)}", r, now, conn, tx);
        });
    }

    private static void BreakAudit(Attendance a, int by, string what, string reason, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog
        {
            UserId = by, Action = AuditAction.AttendanceBreakAdjusted, EntityType = "Attendances", EntityId = a.Id.ToString(), CreatedAt = now,
            Detail = $"{what} của {UserDAL.GetById(a.UserId, conn, tx)!.FullName} (lượt {Fmt.DateTime(Effective(a).In)}); lý do: {reason}",
        }, conn, tx);
}
