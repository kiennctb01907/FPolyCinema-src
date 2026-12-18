using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Services;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Dữ liệu mẫu cho lịch làm việc, chấm công và kiểm tra mở rạp (SPEC 3.17-19). Không dùng số ngẫu nhiên để dữ liệu mẫu khác không đổi.
/// Thu ngân mẫu giữ két cả ngày ở các ngày đã qua (một thu ngân mỗi rạp), nên chỉ xếp lịch và chấm công cho thu ngân từ hôm nay;
/// soát vé và quản lý ca có lịch và chấm công 7 ngày qua.
/// </summary>
public sealed partial class DbSeeder
{
    /// <summary>Ca 8 giờ thường ngày và ca hôm nay (dài hơn để demo cả ngày) của từng vai trò; ngày nghỉ khác nhau và không rơi vào hôm nay.</summary>
    private static readonly (string Role, string Position, int StartHour, int Hours, int TodayStartHour, int TodayHours, int OffSeed)[] SeedPatterns =
    {
        (Roles.POSCashier, WorkPosition.BoxOffice, 8, 8, 8, 12, 2),
        (Roles.TicketInspector, WorkPosition.Gate, 14, 8, 10, 12, 4),
        (Roles.ShiftManager, WorkPosition.Supervisor, 15, 8, 12, 12, 5),
    };

    private void SeedStaffSchedules(SqlConnection conn, SqlTransaction tx)
    {
        for (int c = 0; c < _cinemaIds.Count; c++)
        {
            foreach (var p in SeedPatterns)
            {
                int userId = p.Role == Roles.POSCashier ? _cashierOf[c] : p.Role == Roles.TicketInspector ? _gateOf[c] : _shiftManagerOf[c];
                for (int d = p.Role == Roles.POSCashier ? 0 : -7; d <= 7; d++)
                {
                    var day = _today.AddDays(d);
                    bool off = d != 0 && ((d + p.OffSeed + c) % 7 + 7) % 7 == 0;
                    // Nghỉ phép năm đã duyệt (SeedLeave): ca của ngày đó đã gỡ khỏi lịch
                    bool onLeave = p.Role == Roles.ShiftManager && c == 0 && d == SeedAnnualOffset;
                    var start = day.AddHours(d == 0 ? p.TodayStartHour : p.StartHour);
                    var shift = new WorkShift
                    {
                        CinemaId = _cinemaIds[c], UserId = userId, Position = p.Position, StartAt = start, EndAt = start.AddHours(d == 0 ? p.TodayHours : p.Hours),
                        CreatedBy = _managerId, CreatedAt = _today.AddDays(-14).AddHours(9),
                    };
                    if (!off && !onLeave) WorkShiftDAL.Insert(shift, conn, tx);
                    if (d > 0) continue;
                    if (d == 0) { SeedOpenAttendance(c, userId, off ? null : shift, conn, tx); continue; }
                    if (off)
                    {
                        // Gọi bổ sung giờ cao điểm vào ngày nghỉ: ngoài lịch
                        if (p.Role == Roles.TicketInspector && c == 0)
                            SeedAttendance(c, userId, null, day.AddHours(18), day.AddHours(22).AddMinutes(4), conn, tx);
                        continue;
                    }
                    if (p.Role == Roles.ShiftManager && c == 1 && d == -5) continue; // vắng
                    if (p.Role == Roles.ShiftManager && c == 1 && d == SeedSickOffset) continue; // nghỉ ốm đã duyệt (SeedLeave)
                    var inAt = shift.StartAt.AddMinutes(-6);
                    var outAt = shift.EndAt.AddMinutes(4);
                    if (p.Role == Roles.TicketInspector && d == -2) inAt = shift.StartAt.AddMinutes(12); // đi muộn
                    if (p.Role == Roles.TicketInspector && c == 1 && d == -4) outAt = shift.EndAt.AddMinutes(-30); // về sớm
                    // Bảng công (SPEC 3.21-10): soát vé rạp đầu ở lại sau ca hôm qua chờ duyệt làm thêm; ba ngày trước ở lại đã được duyệt
                    bool gate0 = p.Role == Roles.TicketInspector && c == 0;
                    if (gate0 && d == -1) outAt = shift.EndAt.AddMinutes(45);
                    if (gate0 && d == -3) outAt = shift.EndAt.AddMinutes(35);
                    var a = SeedAttendance(c, userId, shift, inAt, outAt, conn, tx);
                    if (gate0 && d == -3)
                    {
                        a.ExtraApprovedMinutes = 30;
                        a.ExtraApprovedBy = _shiftManagerOf[c];
                        a.ExtraApprovedAt = day.AddDays(1).AddHours(10);
                        AttendanceDAL.Update(a, conn, tx);
                    }
                    if (gate0 && d == -2)
                    {
                        // Đề nghị sửa giờ đang chờ: hôm đi muộn, nhân viên báo đã có mặt trước giờ ca
                        AttendanceCorrectionDAL.Insert(new AttendanceCorrection
                        {
                            UserId = userId, CinemaId = _cinemaIds[c], AttendanceId = a.Id, WorkShiftId = shift.Id, ClockInAt = shift.StartAt.AddMinutes(-3), ClockOutAt = outAt,
                            Reason = "Em có mặt trước giờ ca, máy chấm công báo lỗi mạng nên bấm lại bị muộn.", Status = AttendanceCorrectionStatus.Pending,
                            CreatedAt = day.AddDays(1).AddHours(9),
                        }, conn, tx);
                    }
                    if (p.Role == Roles.ShiftManager && c == 0 && d == -3)
                    {
                        // Quên ra ca, quản lý rạp điền giờ ra hôm sau
                        a.ClockOutAt = null;
                        a.AdjustedOutAt = outAt;
                        a.AdjustReason = "Quên bấm ra ca, camera xác nhận rời rạp lúc " + outAt.ToString("HH:mm");
                        a.AdjustedBy = _managerId;
                        a.AdjustedAt = day.AddDays(1).AddHours(10);
                        AttendanceDAL.Update(a, conn, tx);
                    }
                }
            }
        }
    }

    private Attendance SeedAttendance(int c, int userId, WorkShift? shift, DateTime inAt, DateTime? outAt, SqlConnection conn, SqlTransaction tx)
    {
        var a = new Attendance { UserId = userId, CinemaId = _cinemaIds[c], WorkShiftId = shift?.Id, ClockInAt = inAt, ClockOutAt = outAt, Source = AttendanceSource.Self };
        AttendanceDAL.Insert(a, conn, tx);
        return a;
    }

    /// <summary>Nhân viên mẫu đang trong ca lúc nạp dữ liệu, để bán vé, soát vé, bếp dùng được ngay. Thu ngân vào ca trước khi mở két.</summary>
    private void SeedOpenAttendance(int c, int userId, WorkShift? shift, SqlConnection conn, SqlTransaction tx)
    {
        var inAt = Min(shift?.StartAt.AddMinutes(-5) ?? _now, _now.AddMinutes(-10));
        if (userId == _cashierOf[c]) inAt = Min(inAt, _shifts[(c, _today)].OpenedAt.AddMinutes(-5));
        // Nạp dữ liệu vào lúc khuya thì lượt mẫu không được quá AttendanceStaleHours, nếu không demo bán vé bị chặn ngay
        inAt = Max(inAt, Max(BusinessDayRules.DayStart(_today), _now.AddHours(-12)));
        SeedAttendance(c, userId, shift, Trim(inAt), null, conn, tx);
    }

    /// <summary>Danh mục mẫu, kiểm tra mở rạp hôm nay đã đạt; hôm qua có một mục không đạt rồi kiểm lại; đóng rạp hôm qua đã hoàn tất.</summary>
    private void SeedChecklists(SqlConnection conn, SqlTransaction tx)
    {
        for (int c = 0; c < _cinemaIds.Count; c++)
        {
            int cinemaId = _cinemaIds[c];
            ChecklistService.SeedDefaults(cinemaId, conn, tx);
            for (int d = -1; d <= 0; d++)
            {
                var day = _today.AddDays(d);
                var startedAt = d == 0 ? Trim(Max(BusinessDayRules.DayStart(day), Min(day.AddHours(7).AddMinutes(30), _now.AddMinutes(-20)))) : day.AddHours(7).AddMinutes(30);
                var run = new ChecklistRun { CinemaId = cinemaId, Kind = ChecklistKind.Opening, BusinessDate = day, StartedBy = _managerId, StartedAt = startedAt };
                ChecklistRunDAL.Insert(run, conn, tx);
                var points = ChecklistService.Points(cinemaId, ChecklistKind.Opening, conn, tx);
                int k = 0;
                foreach (var (point, item) in points)
                {
                    var at = startedAt.AddMinutes(1 + k++ / 3);
                    if (d == -1 && c == 0 && k == 5)
                    {
                        // Máy chiếu một phòng lỗi lúc mở rạp, khắc phục và kiểm lại
                        Result(run, point, item, false, null, "Máy chiếu báo lỗi đèn, đã gọi kỹ thuật", at, conn, tx);
                        at = at.AddMinutes(40);
                    }
                    Result(run, point, item, true, ChecklistRules.HasRange(item.MinValue, item.MaxValue) ? SampleValue(item) : null, null, at, conn, tx);
                }
                run.CompletedBy = _managerId;
                run.CompletedAt = startedAt.AddMinutes(d == -1 && c == 0 ? 50 : 10);
                if (run.CompletedAt > _now) run.CompletedAt = Trim(_now);
                ChecklistRunDAL.Update(run, conn, tx);
            }
            var yesterday = _today.AddDays(-1);
            var closedAt = BusinessDayRules.DayStart(_today).AddHours(-5);
            var close = new ChecklistRun { CinemaId = cinemaId, Kind = ChecklistKind.Closing, BusinessDate = yesterday, StartedBy = _shiftManagerOf[c], StartedAt = closedAt.AddMinutes(-15) };
            ChecklistRunDAL.Insert(close, conn, tx);
            foreach (var (point, item) in ChecklistService.Points(cinemaId, ChecklistKind.Closing, conn, tx))
                Result(close, point, item, true, null, null, closedAt.AddMinutes(-10), conn, tx);
            close.CompletedBy = _shiftManagerOf[c];
            close.CompletedAt = closedAt;
            ChecklistRunDAL.Update(close, conn, tx);
        }
    }

    private static decimal SampleValue(ChecklistItem item) => item.MinValue is decimal mn && item.MaxValue is decimal mx ? Math.Round((mn + mx) / 2, 1) : item.MinValue ?? item.MaxValue ?? 0;

    private void Result(ChecklistRun run, CheckPoint point, ChecklistItem item, bool passed, decimal? value, string? note, DateTime at, SqlConnection conn, SqlTransaction tx) =>
        ChecklistResultDAL.Insert(new ChecklistResult
        {
            RunId = run.Id, ItemId = item.Id, AuditoriumId = point.AuditoriumId, Passed = passed, Value = value, Note = note,
            RecordedBy = run.StartedBy, RecordedAt = Trim(Min(at, _now)),
        }, conn, tx);
}
