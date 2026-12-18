using System.Globalization;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>Chọn rạp cho các trang nhân sự: tài khoản gắn rạp chỉ có rạp mình; rạp khác coi như không tìm thấy (SPEC 3.17-18).</summary>
public abstract class CinemaScopedController : AppControllerBase
{
    protected readonly CinemaContextService Cinemas;

    protected CinemaScopedController(CinemaContextService cinemas) => Cinemas = cinemas;

    protected Cinema? Pick(int? cinemaId)
    {
        var list = Cinemas.AccessibleCinemas;
        int id = cinemaId ?? Cinemas.CurrentCinemaId ?? list[0].Id;
        return list.FirstOrDefault(c => c.Id == id);
    }

    protected int? Scope => Cinemas.BoundCinemaId;
}

/// <summary>Chấm công của chính nhân viên (UI P9, SPEC 3.17-06..08).</summary>
[Authorize(Policy = Policies.EmployeeOrManager)]
[Route("pos/attendance")]
public class AttendanceController : CinemaScopedController
{
    private readonly AttendanceService _attendance;
    private readonly FaceAttendanceService _face;
    private readonly KioskService _kiosks;
    private readonly MobilePunchService _mobile;
    private readonly WorkShiftService _shifts;
    private readonly CinemaRules _rules;
    private readonly IClock _clock;

    public AttendanceController(AttendanceService attendance, FaceAttendanceService face, KioskService kiosks, MobilePunchService mobile, WorkShiftService shifts, CinemaRules rules,
        CinemaContextService cinemas, IClock clock) : base(cinemas)
    {
        _attendance = attendance;
        _mobile = mobile;
        _shifts = shifts;
        _face = face;
        _kiosks = kiosks;
        _rules = rules;
        _clock = clock;
    }

    private string? DeviceToken => Request.Cookies[KioskService.CookieName];
    private string? PhoneToken => Request.Cookies[MobilePunchService.CookieName];

    /// <summary>
    /// Nơi chấm (SPEC 3.17-21, 3.25-04): trên máy của rạp thì trả null; trình duyệt có cookie điện thoại thì xét điện thoại và vị trí
    /// (PUNCH_LOCATION_INVALID kèm lý do); không có cả hai thì KIOSK_REQUIRED.
    /// </summary>
    private MobileContext? Place(double? lat, double? lng, double? accuracy)
    {
        if (KioskService.FindAt(DeviceToken, CinemaId) != null) { _kiosks.RequireAt(DeviceToken, CinemaId); return null; }
        if (!string.IsNullOrEmpty(PhoneToken)) return _mobile.Require(PhoneToken, CurrentUserId, CinemaId, new PhoneLocation(lat, lng, accuracy));
        _kiosks.RequireAt(DeviceToken, CinemaId);
        return null;
    }

    /// <summary>Rạp chấm công: rạp của nhân viên; quản lý toàn chuỗi dùng rạp đang chọn.</summary>
    private int CinemaId => Pick(null)!.Id;

    [HttpGet("")]
    public IActionResult Index(string? month) => View(new MyAttendanceVm
    {
        Data = _attendance.Me(CurrentUserId, CinemaId, AttendanceReviewController.TryMonth(month)), Face = _face.Mine(CurrentUserId), Now = _clock.Now,
        Device = KioskService.FindAt(DeviceToken, CinemaId), Overtime = _shifts.MyOvertime(CurrentUserId),
        Phone = _mobile.Mine(CurrentUserId, CinemaId, PhoneToken, DeviceToken), Rules = _rules,
    });

    /// <summary>Đồng ý hoặc không đồng ý làm thêm trên một ca của mình (SPEC 3.24-02).</summary>
    [HttpPost("overtime/{id:int}")]
    public IActionResult RespondOvertime(int id, bool accept, string? note)
    {
        var s = _shifts.RespondOvertime(id, CurrentUserId, accept, note);
        Toast("success", (accept ? "Đã đồng ý làm thêm ca " : "Đã báo không đồng ý làm thêm ca ") + $"{Fmt.WeekdayDate(s.StartAt)} {Fmt.Time(s.StartAt)} – {Fmt.Time(s.EndAt)}.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Gửi đề nghị sửa giờ một lượt của mình, hoặc báo thiếu lượt cho ca của mình (SPEC 3.21-04).</summary>
    [HttpPost("corrections")]
    public IActionResult CreateCorrection(int? attendanceId, int? workShiftId, DateTime? clockInAt, DateTime? clockOutAt, string? reason)
    {
        _attendance.CreateCorrection(CurrentUserId, new AttendanceCorrectionInput(attendanceId, workShiftId, clockInAt, clockOutAt, reason));
        Toast("success", "Đã gửi đề nghị sửa giờ. Quản lý ca sẽ duyệt.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("corrections/{id:int}/cancel")]
    public IActionResult CancelCorrection(int id)
    {
        _attendance.CancelCorrection(id, CurrentUserId);
        Toast("success", "Đã hủy đề nghị sửa giờ.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Xác nhận đúng bảng công tháng đã qua ở rạp đang làm (SPEC 3.21-06).</summary>
    [HttpPost("confirm")]
    public IActionResult Confirm(string? month)
    {
        var m = AttendanceReviewController.TryMonth(month) ?? throw FieldErrors.Of("month", "Bạn chọn tháng.");
        _attendance.Confirm(CurrentUserId, CinemaId, m);
        Toast("success", $"Đã xác nhận bảng công tháng {m:MM/yyyy}.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("clock-in")]
    public IActionResult ClockIn(double? lat, double? lng, double? accuracy)
    {
        var mobile = Place(lat, lng, accuracy);
        var missedFrom = _attendance.StaleOpenFrom(CurrentUserId);
        var a = _attendance.ClockIn(CurrentUserId, CinemaId, mobile);
        Toast(missedFrom == null ? "success" : "warning", $"Đã vào ca lúc {Fmt.Time(a.ClockInAt)}."
            + (a.WorkShiftId == null ? " Bạn không có ca được phân lúc này nên lượt chấm công ghi là ngoài lịch." : null)
            + (missedFrom is DateTime m ? $" Lượt vào ca lúc {Fmt.DateTime(m)} chưa ra ca nên không tính công; quản lý ca sẽ điền giờ ra đúng." : null));
        return ApiOk(new { url = "/pos/attendance" });
    }

    [HttpPost("clock-out")]
    public IActionResult ClockOut(double? lat, double? lng, double? accuracy)
    {
        var mobile = Place(lat, lng, accuracy);
        var a = _attendance.ClockOut(CurrentUserId, mobile);
        if (a.MissedOutAt != null)
            Toast("warning", $"Lượt vào ca lúc {Fmt.DateTime(AttendanceService.Effective(a).In)} đã quá {_rules.AttendanceStaleHours} giờ nên không ghi giờ ra bây giờ. Quản lý ca sẽ điền giờ ra đúng; lượt này chưa tính công tới lúc đó.");
        else Toast("success", $"Đã ra ca lúc {Fmt.Time(a.ClockOutAt!.Value)}.");
        return ApiOk(new { url = "/pos/attendance" });
    }

    /// <summary>Bắt đầu nghỉ giữa giờ, cùng điều kiện nơi chấm như Vào ca; người đã đăng ký khuôn mặt cũng bấm được (SPEC 3.24-05).</summary>
    [HttpPost("break/start")]
    public IActionResult StartBreak(double? lat, double? lng, double? accuracy)
    {
        var mobile = Place(lat, lng, accuracy);
        var b = _attendance.StartBreak(CurrentUserId, CinemaId, mobile);
        Toast("success", $"Bắt đầu nghỉ lúc {Fmt.Time(b.StartAt)}. Bấm Quay lại làm khi bạn trở lại quầy.");
        return ApiOk(new { url = "/pos/attendance" });
    }

    [HttpPost("break/end")]
    public IActionResult EndBreak(double? lat, double? lng, double? accuracy)
    {
        var mobile = Place(lat, lng, accuracy);
        var b = _attendance.EndBreak(CurrentUserId, mobile);
        Toast("success", b.EndAt is DateTime e ? $"Đã quay lại làm lúc {Fmt.Time(e)} (nghỉ {AttendanceRules.HoursText((int)Math.Round((e - b.StartAt).TotalMinutes))})." : "Đã quay lại làm.");
        return ApiOk(new { url = "/pos/attendance" });
    }

    /// <summary>
    /// Người đã đăng ký khuôn mặt chấm Vào ca, Ra ca trên điện thoại: xét điện thoại, vị trí, rồi thử thách sự sống và so 1:1 như máy chấm công
    /// (SPEC 3.25-05). Không nhận ra mặt thì trả lỗi cho giao diện báo số lần còn lại.
    /// </summary>
    [HttpPost("face/punch")]
    public IActionResult FacePunch(string? descriptor, decimal antiSpoof, decimal liveness, string? photo, double? lat, double? lng, double? accuracy)
    {
        FacePunchOutcome r;
        try
        {
            var mobile = _mobile.Require(PhoneToken, CurrentUserId, CinemaId, new PhoneLocation(lat, lng, accuracy));
            r = _face.Punch(mobile.Phone, CurrentUserId, descriptor, antiSpoof, liveness, photo, mobile);
        }
        catch (BusinessRuleException ex) when (ex.HttpStatus < 500) { return ApiFail(ex); }
        return ApiOk(new
        {
            direction = r.Direction, name = r.UserName, at = Fmt.Time(r.At),
            message = r.Direction == FacePunchDirection.In ? $"Đã vào ca lúc {Fmt.Time(r.At)}" : $"Đã ra ca lúc {Fmt.Time(r.At)}",
            note = r.MissedFrom is DateTime m ? $"Lượt vào ca lúc {Fmt.DateTime(m)} chưa ra ca nên không tính công; quản lý ca sẽ điền giờ ra đúng." : null,
            shift = r.Shift == null ? "Ngoài lịch: quản lý sẽ xem lại lượt này" : $"Ca {Fmt.Time(r.Shift.StartAt)} – {Fmt.Time(r.Shift.EndAt)}",
        });
    }

    /// <summary>Gửi quản lý duyệt sau khi hết lượt thử trên điện thoại (SPEC 3.25-05, 3.20-07).</summary>
    [HttpPost("face/submit")]
    public IActionResult FaceSubmit(string? photo, double? lat, double? lng, double? accuracy)
    {
        Entities.FacePunch p;
        try { p = _face.Submit(_mobile.Require(PhoneToken, CurrentUserId, CinemaId, new PhoneLocation(lat, lng, accuracy)).Phone, CurrentUserId, photo); }
        catch (BusinessRuleException ex) when (ex.HttpStatus < 500) { return ApiFail(ex); }
        return ApiOk(new
        {
            message = $"Đã gửi quản lý duyệt lượt {(p.Direction == FacePunchDirection.In ? "vào ca" : "ra ca")} lúc {Fmt.Time(p.AttemptAt)}",
            note = "Lượt chờ duyệt chưa tính là đang làm: bạn chưa mở két, soát vé hay nhận đơn bếp được cho tới khi quản lý duyệt.",
        });
    }

    /// <summary>Đồng ý nội dung khuôn mặt bản mới, không lấy mẫu lại (SPEC 3.25-06).</summary>
    [HttpPost("face/consent")]
    public IActionResult AcceptFaceConsent()
    {
        _face.AcceptNewConsent(CurrentUserId);
        Toast("success", "Đã ghi nhận bạn đồng ý nội dung mới.");
        return ApiOk(new { url = "/pos/attendance" });
    }

    /// <summary>Đăng ký trình duyệt đang dùng làm điện thoại chấm công của mình, chờ quản lý rạp duyệt (SPEC 3.25-02).</summary>
    [HttpPost("phone")]
    public IActionResult RegisterPhone(string? name)
    {
        var r = _mobile.Register(CurrentUserId, CinemaId, name, DeviceToken);
        Response.Cookies.Append(MobilePunchService.CookieName, r.Token, new CookieOptions
        {
            HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Lax, IsEssential = true, Path = "/",
            MaxAge = TimeSpan.FromDays(MobilePunchService.CookieDays),
        });
        Toast("success", $"Đã gửi yêu cầu đăng ký điện thoại \"{r.Phone.Name}\". Quản lý rạp duyệt xong thì bạn chấm công được trên điện thoại này.");
        return ApiOk(new { url = "/pos/attendance" });
    }

    /// <summary>Nhân viên tự gỡ điện thoại chấm công của mình (SPEC 3.25-03).</summary>
    [HttpPost("phone/remove")]
    public IActionResult RemovePhone()
    {
        _mobile.Remove(CurrentUserId);
        Response.Cookies.Delete(MobilePunchService.CookieName, new CookieOptions { Path = "/" });
        Toast("success", "Đã gỡ điện thoại chấm công.");
        return ApiOk(new { url = "/pos/attendance" });
    }

    /// <summary>Rút lại đồng ý chấm công bằng khuôn mặt: xóa thật mẫu và ảnh đối chiếu (SPEC 3.20-10).</summary>
    [HttpPost("face/withdraw")]
    public IActionResult WithdrawFace()
    {
        _face.Withdraw(CurrentUserId);
        Toast("success", "Đã rút lại đồng ý và xóa mẫu khuôn mặt. Từ giờ bạn bấm Vào ca, Ra ca trên trang này.");
        return ApiOk(new { url = "/pos/attendance" });
    }
}

/// <summary>Lịch làm việc (UI A16, SPEC 3.17-01..05): quản lý ca xem, quản lý rạp thêm, sửa, xóa.</summary>
[Authorize(Policy = Policies.SupervisorOrManager)]
[Route("admin/work-shifts")]
public class WorkShiftsController : CinemaScopedController
{
    private readonly WorkShiftService _shifts;
    private readonly IClock _clock;

    public WorkShiftsController(WorkShiftService shifts, CinemaContextService cinemas, IClock clock) : base(cinemas)
    {
        _shifts = shifts;
        _clock = clock;
    }

    [HttpGet("")]
    public IActionResult Index(int? cinemaId, DateTime? week)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        var data = _shifts.Week(cinema.Id, week ?? PricingCalculator.OperatingDate(_clock.Now).Date, Scope);
        return View(new WorkShiftWeekVm
        {
            Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Data = data, Now = _clock.Now, CanEdit = CurrentRole == Roles.Manager,
            Users = data.Staff.Select(s => s.Staff).ToList(),
        });
    }

    private static (DateTime? Start, DateTime? End) Times(DateTime? date, TimeSpan? startTime, TimeSpan? endTime)
    {
        DateTime? start = date?.Date + startTime, end = date?.Date + endTime;
        if (start != null && end != null && end <= start) end = end.Value.AddDays(1);
        return (start, end);
    }

    /// <summary>Giờ làm thêm mà ca đang nhập sẽ gây ra (UI A16-06): { minutes, text }.</summary>
    [HttpGet("overtime-preview")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult OvertimePreview(int? id, int cinemaId, int? userId, string? position, DateTime? date, TimeSpan? startTime, TimeSpan? endTime)
    {
        var (start, end) = Times(date, startTime, endTime);
        var ot = _shifts.Preview(new WorkShiftInput(id, cinemaId, userId, position, start, end, null), Scope);
        return ApiOk(new { minutes = ot.Minutes, text = ot.Any ? $"Ca này có {OvertimeConsentRules.MinutesText(ot.Minutes)} làm thêm ({ot.ReasonText}); nhân viên cần tự đồng ý trên trang Chấm công." : null });
    }

    /// <summary>Thêm hoặc sửa ca: date, startTime, endTime theo giờ địa phương; giờ kết thúc không sau giờ bắt đầu là qua nửa đêm.</summary>
    [HttpPost("")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Save(int? id, int cinemaId, int? userId, string? position, DateTime? date, TimeSpan? startTime, TimeSpan? endTime, string? note)
    {
        var (start, end) = Times(date, startTime, endTime);
        int saved = _shifts.Save(new WorkShiftInput(id, cinemaId, userId, position, start, end, note), CurrentUserId, Scope);
        Toast("success", id == null ? "Đã thêm ca." : "Đã lưu ca.");
        return ApiOk(new { id = saved, url = $"/admin/work-shifts?cinemaId={cinemaId}&week={WorkShiftRules.WeekStart(start!.Value):yyyy-MM-dd}" });
    }

    [HttpPost("{id:int}/delete")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Delete(int id)
    {
        var s = WorkShiftDAL.GetById(id);
        _shifts.Delete(id, CurrentUserId, Scope);
        Toast("success", "Đã xóa ca.");
        return ApiOk(new { url = $"/admin/work-shifts?cinemaId={s!.CinemaId}&week={WorkShiftRules.WeekStart(s.StartAt):yyyy-MM-dd}" });
    }
}

/// <summary>Xem và sửa chấm công, bảng công (UI A17, SPEC 3.17-09..11).</summary>
[Authorize(Policy = Policies.SupervisorOrManager)]
[Route("ops/attendance")]
public class AttendanceReviewController : CinemaScopedController
{
    private readonly AttendanceService _attendance;
    private readonly IClock _clock;

    public AttendanceReviewController(AttendanceService attendance, CinemaContextService cinemas, IClock clock) : base(cinemas)
    {
        _attendance = attendance;
        _clock = clock;
    }

    [HttpGet("")]
    public IActionResult Index(int? cinemaId, DateTime? date)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        var day = (date ?? PricingCalculator.OperatingDate(_clock.Now)).Date;
        return View(new AttendanceDayVm
        {
            Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Date = day, Lines = _attendance.Day(cinema.Id, day, Scope),
            Staff = WorkShiftService.StaffOf(cinema.Id).Where(u => u.Id != CurrentUserId).ToList(), Now = _clock.Now,
            FacePending = FaceAttendanceService.PendingCount(cinema.Id),
            Corrections = _attendance.PendingCorrections(cinema.Id, Scope), MonthClose = _attendance.ActiveClose(cinema.Id, day),
        });
    }

    /// <summary>Thêm lần nghỉ cho lượt đã có giờ ra của người quên bấm (SPEC 3.24-08).</summary>
    [HttpPost("{id:int}/breaks")]
    public IActionResult AddBreak(int id, DateTime? startAt, DateTime? endAt, string? reason)
    {
        _attendance.AddBreak(id, startAt, endAt, reason, CurrentUserId, Scope);
        Toast("success", "Đã thêm lần nghỉ giữa giờ.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("breaks/{breakId:int}/delete")]
    public IActionResult DeleteBreak(int breakId, string? reason)
    {
        _attendance.DeleteBreak(breakId, reason, CurrentUserId, Scope);
        Toast("success", "Đã xóa lần nghỉ giữa giờ.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Duyệt số phút làm thêm được tính của một lượt (SPEC 3.21-02).</summary>
    [HttpPost("{id:int}/extra")]
    public IActionResult ApproveExtra(int id, int? minutes, string? reason)
    {
        _attendance.ApproveExtra(id, minutes, reason, CurrentUserId, Scope);
        Toast("success", minutes == 0 ? "Đã ghi không tính làm thêm cho lượt này." : $"Đã duyệt {minutes} phút làm thêm.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("corrections/{id:int}/approve")]
    public IActionResult ApproveCorrection(int id)
    {
        _attendance.ApproveCorrection(id, CurrentUserId, Scope);
        Toast("success", "Đã duyệt đề nghị và sửa lượt chấm công.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("corrections/{id:int}/reject")]
    public IActionResult RejectCorrection(int id, string? note)
    {
        _attendance.RejectCorrection(id, note, CurrentUserId, Scope);
        Toast("success", "Đã từ chối đề nghị sửa giờ.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/adjust")]
    public IActionResult Adjust(int id, DateTime? clockInAt, DateTime? clockOutAt, string? reason)
    {
        _attendance.Adjust(id, clockInAt, clockOutAt, reason, CurrentUserId, Scope);
        Toast("success", "Đã sửa lượt chấm công. Giờ bấm gốc vẫn được giữ.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("add")]
    public IActionResult Add(int cinemaId, int? userId, DateTime? clockInAt, DateTime? clockOutAt, string? reason)
    {
        _attendance.AddManual(cinemaId, userId, clockInAt, clockOutAt, reason, CurrentUserId, Scope);
        Toast("success", "Đã thêm lượt chấm công.");
        return ApiOk(new { url = "reload" });
    }

    [HttpGet("summary")]
    public IActionResult Summary(int? cinemaId, string? month)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        var m = ParseMonth(month);
        return View(new AttendanceSummaryVm
        {
            Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Month = m, Rows = _attendance.Summary(cinema.Id, m, Scope),
            Close = _attendance.CloseView(cinema.Id, m, Scope), CanClose = CurrentRole == Roles.Manager,
        });
    }

    /// <summary>Chốt bảng công tháng đã qua (SPEC 3.21-07): chỉ quản lý rạp, quản lý toàn chuỗi.</summary>
    [HttpPost("summary/close")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Close(int cinemaId, string? month)
    {
        var m = TryMonth(month) ?? throw FieldErrors.Of("month", "Bạn chọn tháng.");
        _attendance.CloseMonth(cinemaId, m, CurrentUserId, Scope);
        Toast("success", $"Đã chốt bảng công tháng {m:MM/yyyy}.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Mở lại tháng đã chốt, bắt buộc lý do (SPEC 3.21-08).</summary>
    [HttpPost("summary/reopen")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Reopen(int cinemaId, string? month, string? reason)
    {
        var m = TryMonth(month) ?? throw FieldErrors.Of("month", "Bạn chọn tháng.");
        _attendance.ReopenMonth(cinemaId, m, reason, CurrentUserId, Scope);
        Toast("success", $"Đã mở lại bảng công tháng {m:MM/yyyy}.");
        return ApiOk(new { url = "reload" });
    }

    [HttpGet("summary/export")]
    public IActionResult Export(int? cinemaId, string? month)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        var m = ParseMonth(month);
        var csv = StatisticsService.Csv(new[] { "Nhân viên", "Vai trò", "Số ca được phân", "Giờ theo lịch", "Giờ có mặt", "Giờ đêm có mặt", "Giờ tính công", "Giờ đêm tính công",
                "Làm thêm đã duyệt", "Lượt làm thêm chờ duyệt", "Đi muộn", "Về sớm", "Vắng", "Quên ra ca", "Ngoài lịch", "Nghỉ có lương (ngày)", "Nghỉ không lương (ngày)", "Xác nhận",
                "Giờ nghỉ giữa giờ", "Lượt thiếu nghỉ giữa giờ" },
            _attendance.Summary(cinema.Id, m, Scope).Select(r => new object?[]
            {
                r.UserName, StatusDisplay.RoleLabel(r.Role), r.Shifts, AttendanceRules.HoursText(r.ScheduledMinutes), AttendanceRules.HoursText(r.WorkedMinutes),
                AttendanceRules.HoursText(r.NightMinutes), AttendanceRules.HoursText(r.PaidMinutes), AttendanceRules.HoursText(r.PaidNightMinutes),
                AttendanceRules.HoursText(r.ExtraApprovedMinutes), r.ExtraPending, r.Late, r.LeftEarly, r.Absent, r.ForgotOut, r.Unscheduled,
                Fmt.Decimal(r.PaidLeaveDays), Fmt.Decimal(r.UnpaidLeaveDays), TimesheetText.Confirmation(r.Confirmation).Label,
                AttendanceRules.HoursText(r.BreakMinutes), r.MissingBreaks,
            }));
        return File(csv, "text/csv; charset=utf-8", $"bang-cong-{m:yyyy-MM}.csv");
    }

    private DateTime ParseMonth(string? month) => TryMonth(month) ?? new DateTime(_clock.Now.Year, _clock.Now.Month, 1);

    /// <summary>Tháng dạng yyyy-MM, hoặc null nếu trống hay sai.</summary>
    public static DateTime? TryMonth(string? month) =>
        DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m : null;
}

/// <summary>Kiểm tra mở rạp và đóng rạp (UI A18, SPEC 3.17-13..16).</summary>
[Authorize(Policy = Policies.SupervisorOrManager)]
[Route("ops/checklist")]
public class ChecklistController : CinemaScopedController
{
    private readonly ChecklistService _checklists;

    public ChecklistController(ChecklistService checklists, CinemaContextService cinemas) : base(cinemas) => _checklists = checklists;

    [HttpGet("")]
    public IActionResult Index(int? cinemaId, string? kind, DateTime? date)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        return View(new ChecklistVm { Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Data = _checklists.View(cinema.Id, kind, date, Scope, CurrentUserId), IsManager = CurrentRole == Roles.Manager });
    }

    [HttpPost("results")]
    public IActionResult Results(int cinemaId, string? kind, [FromForm] List<ChecklistResultForm>? results)
    {
        int n = _checklists.SaveResults(cinemaId, kind, (results ?? new()).Select(r => new ChecklistResultInput(r.ItemId, r.AuditoriumId, r.Passed, r.Value, r.Note)).ToList(), CurrentUserId, Scope);
        Toast("success", $"Đã ghi {n} kết quả.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("complete")]
    public IActionResult Complete(int cinemaId, string? kind)
    {
        _checklists.Complete(cinemaId, kind, CurrentUserId, Scope);
        Toast("success", "Đã hoàn tất kiểm tra.");
        return ApiOk(new { url = "reload" });
    }
}

/// <summary>Danh mục kiểm tra (UI A19, SPEC 3.17-12).</summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/checklist-items")]
public class ChecklistItemsController : CinemaScopedController
{
    private readonly ChecklistService _checklists;

    public ChecklistItemsController(ChecklistService checklists, CinemaContextService cinemas) : base(cinemas) => _checklists = checklists;

    [HttpGet("")]
    public IActionResult Index(int? cinemaId, string? kind)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        var k = ChecklistKind.All.Contains(kind) ? kind : null;
        var items = ChecklistItemDAL.ByCinema(cinema.Id, null);
        return View(new ChecklistItemsVm { Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Kind = k, Items = items.Where(i => k == null || i.Kind == k).ToList(), HasAny = items.Count > 0 });
    }

    [HttpGet("create")]
    public IActionResult Create(int? cinemaId)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        return View("Form", new ChecklistItemFormVm { CinemaId = cinema.Id, CinemaName = cinema.Name, Kind = ChecklistKind.Opening, Area = ChecklistArea.Safety, Scope = ChecklistScope.Cinema, Required = true });
    }

    [HttpPost("create")]
    public IActionResult Create(ChecklistItemFormVm vm) => SaveForm(null, vm);

    [HttpGet("{id:int}/edit")]
    public IActionResult Edit(int id)
    {
        var i = ChecklistItemDAL.GetById(id);
        var cinema = i == null ? null : Pick(i.CinemaId);
        if (i == null || cinema == null) return NotFoundPage("Không tìm thấy mục kiểm tra.");
        return View("Form", new ChecklistItemFormVm
        {
            Id = i.Id, CinemaId = i.CinemaId, CinemaName = cinema.Name, Kind = i.Kind, Area = i.Area, Name = i.Name, Scope = i.Scope, Required = i.Required,
            MinValue = i.MinValue, MaxValue = i.MaxValue, Unit = i.Unit, SortOrder = i.SortOrder, Used = ChecklistItemDAL.HasResults(i.Id),
        });
    }

    [HttpPost("{id:int}/edit")]
    public IActionResult Edit(int id, ChecklistItemFormVm vm) => SaveForm(id, vm);

    private IActionResult SaveForm(int? id, ChecklistItemFormVm vm)
    {
        var cinema = Pick(vm.CinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        try
        {
            _checklists.SaveItem(id, cinema.Id, new ChecklistItemInput(vm.Kind, vm.Area, vm.Name, vm.Scope, vm.Required, vm.MinValue, vm.MaxValue, vm.Unit, vm.SortOrder), Scope);
            Toast("success", id == null ? "Đã thêm mục kiểm tra." : "Đã lưu mục kiểm tra.");
            return Redirect($"/admin/checklist-items?cinemaId={cinema.Id}");
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            AddErrors(ex);
            vm.Id = id;
            vm.CinemaName = cinema.Name;
            vm.Used = id is int i && ChecklistItemDAL.HasResults(i);
            return View("Form", vm);
        }
    }

    [HttpPost("{id:int}/set-active")]
    public IActionResult SetActive(int id, bool active)
    {
        _checklists.SetActive(id, active, Scope);
        return ApiOk();
    }

    [HttpPost("seed")]
    public IActionResult Seed(int cinemaId)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        int n = ChecklistService.SeedDefaults(cinema.Id);
        Toast(n > 0 ? "success" : "info", n > 0 ? $"Đã nạp {n} mục mẫu. Bạn xem lại và sửa cho đúng rạp mình." : "Rạp đã có danh mục nên không nạp thêm.");
        return Redirect($"/admin/checklist-items?cinemaId={cinema.Id}");
    }
}
