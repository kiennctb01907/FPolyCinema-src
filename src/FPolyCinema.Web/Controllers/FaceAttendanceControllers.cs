using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>
/// Máy chấm công khuôn mặt (UI P12, P13; SPEC 3.20-01..07). Trang máy không cần đăng nhập nhưng mọi thao tác đòi trình duyệt đã đăng ký
/// làm máy chấm công (cookie fpc_kiosk). Đăng ký khuôn mặt cần quản lý ca hoặc quản lý rạp đang đăng nhập trên máy làm người chứng kiến.
/// </summary>
[AllowAnonymous]
[Route("kiosk/attendance")]
public class KioskController : AppControllerBase
{
    private readonly KioskService _kiosks;
    private readonly FaceAttendanceService _face;
    private readonly CinemaRules _rules;
    private readonly IClock _clock;

    public KioskController(KioskService kiosks, FaceAttendanceService face, CinemaRules rules, IClock clock)
    {
        _kiosks = kiosks;
        _face = face;
        _rules = rules;
        _clock = clock;
    }

    private string? Token => Request.Cookies[KioskService.CookieName];

    [HttpGet("")]
    public IActionResult Index()
    {
        var k = KioskService.Find(Token);
        if (k != null) k = _kiosks.Require(Token);
        return View(new KioskVm { Home = k == null ? null : _face.Home(k), Now = _clock.Now, Rules = _rules });
    }

    /// <summary>Một lần chấm: vector, hai điểm do trình duyệt tính, ảnh nhỏ JPEG.</summary>
    [HttpPost("punch")]
    public IActionResult Punch(int userId, string? descriptor, decimal antiSpoof, decimal liveness, string? photo)
    {
        FacePunchOutcome r;
        // Không nhận ra mặt là chuyện thường ở máy chấm công: bắt tại đây để trả thông báo cho giao diện
        try { r = _face.Punch(_kiosks.Require(Token), userId, descriptor, antiSpoof, liveness, photo); }
        catch (BusinessRuleException ex) when (ex.HttpStatus < 500) { return ApiFail(ex); }
        return ApiOk(new
        {
            direction = r.Direction, name = r.UserName, at = Fmt.Time(r.At),
            message = r.Direction == FacePunchDirection.In ? $"Đã vào ca lúc {Fmt.Time(r.At)}" : $"Đã ra ca lúc {Fmt.Time(r.At)}",
            note = r.MissedFrom is DateTime m ? $"Lượt vào ca lúc {Fmt.DateTime(m)} chưa ra ca nên không tính công; quản lý ca sẽ điền giờ ra đúng." : null,
            shift = r.Shift == null ? "Ngoài lịch: quản lý sẽ xem lại lượt này" : $"Ca {Fmt.Time(r.Shift.StartAt)} – {Fmt.Time(r.Shift.EndAt)}",
        });
    }

    /// <summary>Chấm không cần chọn tên (SPEC 3.25-07): nhận ra thì kết quả như chọn tên, kèm tên người.</summary>
    [HttpPost("identify")]
    public IActionResult Identify(string? descriptor, decimal antiSpoof, decimal liveness, string? photo)
    {
        FacePunchOutcome r;
        try { r = _face.Identify(_kiosks.Require(Token), descriptor, antiSpoof, liveness, photo); }
        catch (BusinessRuleException ex) when (ex.HttpStatus < 500) { return ApiFail(ex); }
        return ApiOk(new
        {
            direction = r.Direction, name = r.UserName, at = Fmt.Time(r.At),
            message = (r.Direction == FacePunchDirection.In ? "Đã vào ca lúc " : "Đã ra ca lúc ") + Fmt.Time(r.At),
            note = r.MissedFrom is DateTime m ? $"Lượt vào ca lúc {Fmt.DateTime(m)} chưa ra ca nên không tính công; quản lý ca sẽ điền giờ ra đúng." : null,
            shift = r.Shift == null ? "Ngoài lịch: quản lý sẽ xem lại lượt này" : $"Ca {Fmt.Time(r.Shift.StartAt)} – {Fmt.Time(r.Shift.EndAt)}",
        });
    }

    private static readonly System.Text.Json.JsonSerializerOptions SyncJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Gửi bù các lần chấm lưu lúc mất mạng (SPEC 3.25-09). punches là mảng JSON { id, userId, descriptor, antiSpoof, liveness, photo, clientAt };
    /// clientNow là giờ của máy lúc gửi.
    /// </summary>
    [HttpPost("sync")]
    public IActionResult Sync(DateTime? clientNow, string? punches)
    {
        List<OfflinePunchInput>? items;
        try { items = string.IsNullOrWhiteSpace(punches) ? new() : System.Text.Json.JsonSerializer.Deserialize<List<OfflinePunchInput>>(punches, SyncJson); }
        catch (System.Text.Json.JsonException) { throw FieldErrors.Of("punches", "Dữ liệu lần chấm không đọc được."); }
        var results = _face.Sync(_kiosks.Require(Token), clientNow, items);
        return ApiOk(new { results = results.Select(r => new { id = r.ClientPunchId, status = r.Status, name = r.Name, message = r.Message }) });
    }

    /// <summary>Gửi quản lý duyệt sau khi hết lượt thử.</summary>
    [HttpPost("submit")]
    public IActionResult Submit(int userId, string? photo)
    {
        Entities.FacePunch p;
        try { p = _face.Submit(_kiosks.Require(Token), userId, photo); }
        catch (BusinessRuleException ex) when (ex.HttpStatus < 500) { return ApiFail(ex); }
        return ApiOk(new
        {
            message = $"Đã gửi quản lý duyệt lượt {(p.Direction == FacePunchDirection.In ? "vào ca" : "ra ca")} lúc {Fmt.Time(p.AttemptAt)}",
            note = "Lượt chờ duyệt chưa tính là đang làm: bạn chưa mở két, soát vé hay nhận đơn bếp được cho tới khi quản lý duyệt.",
        });
    }

    [HttpGet("enroll")]
    [Authorize(Policy = Policies.SupervisorOrManager)]
    public IActionResult Enroll()
    {
        var k = KioskService.Find(Token);
        if (k != null) k = _kiosks.Require(Token);
        return View(new EnrollVm { Page = k == null ? null : _face.EnrollPage(k, CurrentUserId), Rules = _rules });
    }

    [HttpPost("enroll")]
    [Authorize(Policy = Policies.SupervisorOrManager)]
    public IActionResult EnrollPost(int userId, bool consent, string? samples, string? photo)
    {
        FaceEnrolled e;
        try { e = _face.Enroll(_kiosks.Require(Token), CurrentUserId, userId, consent, samples, photo); }
        catch (BusinessRuleException ex) when (ex.HttpStatus < 500) { return ApiFail(ex); }
        return ApiOk(new { message = $"Đã đăng ký khuôn mặt cho {e.UserName}." });
    }
}

/// <summary>Quản lý chấm công khuôn mặt của rạp (UI A23, SPEC 3.20-08, 3.20-11..14): quản lý ca xem và duyệt, quản lý rạp thao tác tất cả.</summary>
[Authorize(Policy = Policies.SupervisorOrManager)]
[Route("ops/face-attendance")]
public class FaceAttendanceController : CinemaScopedController
{
    private readonly FaceAttendanceService _face;
    private readonly KioskService _kiosks;
    private readonly MobilePunchService _mobile;
    private readonly CinemaRules _rules;
    private readonly IClock _clock;

    public FaceAttendanceController(FaceAttendanceService face, KioskService kiosks, MobilePunchService mobile, CinemaContextService cinemas, CinemaRules rules, IClock clock) : base(cinemas)
    {
        _face = face;
        _mobile = mobile;
        _kiosks = kiosks;
        _rules = rules;
        _clock = clock;
    }

    [HttpGet("")]
    public IActionResult Index(int? cinemaId)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        return View(new FaceManageVm
        {
            Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Data = _face.Manage(cinema.Id, Scope, Request.Cookies[KioskService.CookieName]),
            CanManage = CurrentRole == Roles.Manager, SelfId = CurrentUserId, Rules = _rules, Now = _clock.Now,
        });
    }

    [HttpPost("punches/{id:int}/approve")]
    public IActionResult Approve(int id)
    {
        _face.Approve(id, CurrentUserId, Scope);
        Toast("success", "Đã duyệt lượt chấm công.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("punches/{id:int}/reject")]
    public IActionResult Reject(int id, string? note)
    {
        _face.Reject(id, note, CurrentUserId, Scope);
        Toast("success", "Đã từ chối lượt chấm công.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Ảnh không lưu bộ nhớ đệm; mỗi lần xem ghi nhật ký (SPEC 3.20-12).</summary>
    private FileContentResult Photo(byte[] bytes)
    {
        Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
        Response.Headers.Pragma = "no-cache";
        return File(bytes, "image/jpeg");
    }

    [HttpGet("punches/{id:int}/photo")]
    public IActionResult PunchPhoto(int id) => Photo(_face.PunchPhoto(id, CurrentUserId, Scope));

    [HttpGet("enrollments/{userId:int}/photo")]
    public IActionResult ReferencePhoto(int userId) => Photo(_face.ReferencePhoto(userId, CurrentUserId, Scope));

    /// <summary>Đăng ký trình duyệt đang dùng làm máy chấm công: ghi mã thiết bị vào cookie HttpOnly.</summary>
    [HttpPost("kiosks")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Register(int cinemaId, string? name)
    {
        var r = _kiosks.Register(cinemaId, name, CurrentUserId, Scope);
        Response.Cookies.Append(KioskService.CookieName, r.Token, new CookieOptions
        {
            HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Lax, IsEssential = true, Path = "/",
            MaxAge = TimeSpan.FromDays(KioskService.CookieDays),
        });
        Toast("success", $"Đã đăng ký trình duyệt này làm máy chấm công \"{r.Kiosk.Name}\".");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("kiosks/{id:int}/revoke")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Revoke(int id)
    {
        _kiosks.Revoke(id, CurrentUserId, Scope);
        Toast("success", "Đã thu hồi máy chấm công.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Bật hoặc tắt chấm công trên điện thoại cho rạp (SPEC 3.25-01).</summary>
    [HttpPost("mobile-settings")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult MobileSettings(int cinemaId, bool enabled)
    {
        _mobile.SetEnabled(cinemaId, enabled, CurrentUserId, Scope);
        Toast("success", enabled ? "Đã bật chấm công trên điện thoại." : "Đã tắt chấm công trên điện thoại.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Duyệt điện thoại chờ duyệt (SPEC 3.25-03).</summary>
    [HttpPost("phones/{id:int}/approve")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult ApprovePhone(int id)
    {
        _mobile.Approve(id, CurrentUserId, Scope);
        Toast("success", "Đã duyệt điện thoại chấm công.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Từ chối điện thoại chờ duyệt hoặc thu hồi điện thoại đang dùng (SPEC 3.25-03).</summary>
    [HttpPost("phones/{id:int}/revoke")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult RevokePhone(int id)
    {
        _mobile.Revoke(id, CurrentUserId, Scope);
        Toast("success", "Đã thu hồi điện thoại chấm công.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("enrollments/{userId:int}/delete")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult DeleteEnrollment(int userId, string? reason)
    {
        _face.DeleteEnrollment(userId, reason, CurrentUserId, Scope);
        Toast("success", "Đã xóa mẫu khuôn mặt. Nhân viên này tự bấm vào ca, ra ca trên tài khoản như trước.");
        return ApiOk(new { url = "reload" });
    }
}
