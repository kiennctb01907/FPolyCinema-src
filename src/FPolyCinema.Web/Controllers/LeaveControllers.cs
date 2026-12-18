using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>Nghỉ phép của chính nhân viên (UI P10, SPEC 3.18-07..11, 3.18-16).</summary>
[Authorize(Policy = Policies.EmployeeOrManager)]
[Route("pos/leave")]
public class LeaveController : CinemaScopedController
{
    private readonly LeaveService _leave;

    public LeaveController(LeaveService leave, CinemaContextService cinemas) : base(cinemas) => _leave = leave;

    [HttpGet("")]
    public IActionResult Index(int? year) => View(new MyLeaveVm { Data = _leave.Me(CurrentUserId, year) });

    /// <summary>Tạo đơn của chính mình; rạp của đơn là rạp của nhân viên (quản lý toàn chuỗi dùng rạp đang chọn).</summary>
    [HttpPost("")]
    public IActionResult Create(string? leaveType, DateTime? fromDate, DateTime? toDate, bool halfDay, string? reason)
    {
        var r = _leave.Create(CurrentUserId, Pick(null)!.Id, new LeaveInput(leaveType, fromDate, toDate, halfDay, reason), CurrentUserId, false, Scope);
        Toast("success", r.Request.Status == LeaveStatus.Approved
            ? "Đơn được duyệt ngay theo BLLĐ Điều 115." + LeaveText.Removed(r.RemovedShifts)
            : "Đã gửi đơn. Quản lý rạp sẽ duyệt.");
        return ApiOk(new { url = $"/pos/leave?year={r.Request.FromDate.Year}" });
    }

    [HttpPost("{id:int}/cancel")]
    public IActionResult Cancel(int id, string? note)
    {
        _leave.Cancel(id, note, CurrentUserId, false, Scope);
        Toast("success", "Đã hủy đơn.");
        return ApiOk(new { url = "reload" });
    }
}

/// <summary>Câu thông báo dùng chung.</summary>
internal static class LeaveText
{
    public static string Removed(List<string> shifts) =>
        shifts.Count == 0 ? string.Empty : $" Đã gỡ {shifts.Count} ca khỏi lịch, cần xếp người thay: " + string.Join("; ", shifts) + ".";
}

/// <summary>Duyệt nghỉ phép (UI A21, SPEC 3.18-10, 3.18-12, 3.18-13, 3.18-16, 3.18-17): quản lý ca xem, quản lý rạp thao tác.</summary>
[Authorize(Policy = Policies.SupervisorOrManager)]
[Route("ops/leave")]
public class LeaveReviewController : CinemaScopedController
{
    private readonly LeaveService _leave;

    public LeaveReviewController(LeaveService leave, CinemaContextService cinemas) : base(cinemas) => _leave = leave;

    [HttpGet("")]
    public IActionResult Index(int? cinemaId, int? year, string? status)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        return View(new LeaveReviewVm
        {
            Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Data = _leave.Review(cinema.Id, year, status, Scope),
            CanEdit = CurrentRole == Roles.Manager, SelfId = CurrentUserId,
        });
    }

    /// <summary>Quản lý rạp ghi đơn thay nhân viên: duyệt ngay.</summary>
    [HttpPost("")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Create(int cinemaId, int? userId, string? leaveType, DateTime? fromDate, DateTime? toDate, bool halfDay, string? reason)
    {
        if (userId == null) throw Domain.FieldErrors.Of("userId", "Bạn chọn nhân viên.");
        var r = _leave.Create(userId.Value, cinemaId, new LeaveInput(leaveType, fromDate, toDate, halfDay, reason), CurrentUserId, true, Scope);
        Toast("success", "Đã ghi đơn và duyệt." + LeaveText.Removed(r.RemovedShifts));
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Approve(int id)
    {
        var r = _leave.Approve(id, CurrentUserId, Scope);
        Toast("success", "Đã duyệt đơn." + LeaveText.Removed(r.RemovedShifts));
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/reject")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Reject(int id, string? note)
    {
        _leave.Reject(id, note, CurrentUserId, Scope);
        Toast("success", "Đã từ chối đơn.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Cancel(int id, string? note)
    {
        _leave.Cancel(id, note, CurrentUserId, true, Scope);
        Toast("success", "Đã hủy đơn. Ca đã gỡ không tự thêm lại; bạn xếp lại nếu cần.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("adjust")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Adjust(int cinemaId, int? userId, int? year, decimal? days, string? reason)
    {
        _leave.Adjust(cinemaId, userId, year, days, reason, CurrentUserId, Scope);
        Toast("success", "Đã ghi điều chỉnh phép năm.");
        return ApiOk(new { url = "reload" });
    }
}

/// <summary>Hồ sơ lao động và lương tối thiểu vùng (UI A20, SPEC 3.18-01..05).</summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/employment")]
public class EmploymentController : CinemaScopedController
{
    private readonly EmploymentService _employment;

    public EmploymentController(EmploymentService employment, CinemaContextService cinemas) : base(cinemas) => _employment = employment;

    [HttpGet("")]
    public IActionResult Index(int? cinemaId)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        return View(new EmploymentListVm { Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Data = _employment.List(cinema.Id, Scope), IsChain = Scope == null });
    }

    [HttpGet("{userId:int}")]
    public IActionResult Details(int userId) =>
        View(new EmploymentDetailVm { Data = _employment.Get(userId, Scope), IsSelf = userId == CurrentUserId });

    [HttpPost("{userId:int}")]
    public IActionResult Save(int userId, string? contractType, bool partTime, string? wageType, long? baseRate, decimal? normalDailyHours, int? weeklyRestDay,
        DateTime? startDate, DateTime? endDate, DateTime? effectiveFrom, string? note, int? dependents, bool taxCommitment)
    {
        _employment.Save(userId, new ContractInput(contractType, partTime, wageType, baseRate, normalDailyHours, weeklyRestDay, startDate, endDate, effectiveFrom, note,
                dependents ?? 0, taxCommitment),
            CurrentUserId, Scope);
        Toast("success", "Đã lưu bản hồ sơ mới.");
        return ApiOk(new { url = $"/admin/employment/{userId}" });
    }

    [HttpPost("versions/{id:int}/delete")]
    public IActionResult DeleteVersion(int id)
    {
        int userId = _employment.DeleteVersion(id, CurrentUserId, Scope);
        Toast("success", "Đã xóa bản hồ sơ chưa tới ngày hiệu lực.");
        return ApiOk(new { url = $"/admin/employment/{userId}" });
    }

    [HttpPost("minimum-wages")]
    public IActionResult AddMinimum(string? region, DateTime? effectiveFrom, long? monthlyAmount, long? hourlyAmount, string? note)
    {
        _employment.AddMinimum(region, effectiveFrom, monthlyAmount, hourlyAmount, note, CurrentUserId, Scope);
        Toast("success", "Đã thêm mức lương tối thiểu.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("minimum-wages/{id:int}/delete")]
    public IActionResult DeleteMinimum(int id)
    {
        _employment.DeleteMinimum(id, CurrentUserId, Scope);
        Toast("success", "Đã xóa mức lương tối thiểu chưa có hiệu lực.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("region")]
    public IActionResult Region(int cinemaId, string? region)
    {
        _employment.SetRegion(cinemaId, region, CurrentUserId, Scope);
        Toast("success", "Đã đổi vùng lương tối thiểu của rạp.");
        return ApiOk(new { url = "reload" });
    }
}
