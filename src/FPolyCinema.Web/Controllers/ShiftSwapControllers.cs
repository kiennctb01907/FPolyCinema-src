using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>Đổi ca của chính nhân viên (UI P11, SPEC 3.19-01..06): tạo, đồng ý, nhận ca đăng, từ chối, hủy.</summary>
[Authorize(Policy = Policies.EmployeeOrManager)]
[Route("pos/shift-swaps")]
public class ShiftSwapController : CinemaScopedController
{
    private readonly ShiftSwapService _swaps;

    public ShiftSwapController(ShiftSwapService swaps, CinemaContextService cinemas) : base(cinemas) => _swaps = swaps;

    [HttpGet("")]
    public IActionResult Index() => View(new MySwapsVm { Data = _swaps.Me(CurrentUserId), SelfId = CurrentUserId });

    [HttpPost("")]
    public IActionResult Create(int? shiftId, string? kind, int? targetUserId, int? targetShiftId, string? reason, bool overtimeConsent)
    {
        var r = _swaps.Create(CurrentUserId, new ShiftSwapInput(shiftId, kind, targetUserId, targetShiftId, reason, overtimeConsent));
        Toast("success", r.Kind == ShiftSwapKind.Open ? "Đã đăng ca. Đồng nghiệp phù hợp sẽ thấy và nhận ca." : "Đã gửi yêu cầu. Người nhận cần đồng ý, sau đó quản lý rạp duyệt.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/accept")]
    public IActionResult Accept(int id, bool overtimeConsent)
    {
        _swaps.Accept(id, CurrentUserId, overtimeConsent);
        Toast("success", "Đã đồng ý. Yêu cầu chờ quản lý rạp duyệt; lịch chỉ đổi sau khi được duyệt.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/decline")]
    public IActionResult Decline(int id)
    {
        _swaps.Decline(id, CurrentUserId);
        Toast("success", "Đã từ chối yêu cầu đổi ca.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/cancel")]
    public IActionResult Cancel(int id)
    {
        _swaps.Cancel(id, CurrentUserId);
        Toast("success", "Đã hủy yêu cầu đổi ca.");
        return ApiOk(new { url = "reload" });
    }
}

/// <summary>Duyệt đổi ca (UI A22, SPEC 3.19-07, 3.19-08, 3.19-11): quản lý ca xem, quản lý rạp duyệt hoặc từ chối.</summary>
[Authorize(Policy = Policies.SupervisorOrManager)]
[Route("ops/shift-swaps")]
public class ShiftSwapReviewController : CinemaScopedController
{
    private readonly ShiftSwapService _swaps;

    public ShiftSwapReviewController(ShiftSwapService swaps, CinemaContextService cinemas) : base(cinemas) => _swaps = swaps;

    [HttpGet("")]
    public IActionResult Index(int? cinemaId, string? status)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        return View(new SwapReviewVm
        {
            Cinemas = Cinemas.AccessibleCinemas.ToList(), Cinema = cinema, Data = _swaps.Review(cinema.Id, status, Scope),
            CanEdit = CurrentRole == Roles.Manager, SelfId = CurrentUserId,
        });
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Approve(int id)
    {
        var r = _swaps.Approve(id, CurrentUserId, Scope);
        Toast(r.Applied ? "success" : "warning", r.Message);
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/reject")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Reject(int id, string? note)
    {
        _swaps.Reject(id, note, CurrentUserId, Scope);
        Toast("success", "Đã từ chối yêu cầu đổi ca.");
        return ApiOk(new { url = "reload" });
    }
}
