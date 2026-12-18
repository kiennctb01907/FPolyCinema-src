using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>
/// Thu chi tiền mặt trong ca (UI P8, SPEC 3.16-01..05): lập và hủy phiếu ở đúng máy đang mở ca. Dữ liệu sai báo trước khi hỏi PIN;
/// thiếu PIN thì trả APPROVAL_REQUIRED để trang mở bàn phím PIN.
/// </summary>
[Authorize(Policy = Policies.PosStaff)]
[Route("pos/cash")]
public class CashController : AppControllerBase
{
    private readonly ShiftService _shifts;
    private readonly CashMovementService _cash;
    private readonly ManagerPinService _pins;

    public CashController(ShiftService shifts, CashMovementService cash, ManagerPinService pins)
    {
        _shifts = shifts;
        _cash = cash;
        _pins = pins;
    }

    private string? TerminalCookie => Request.Cookies[ShiftService.TerminalCookie];

    private PosContext Context() => _shifts.Require(CurrentUserId, CurrentRole ?? string.Empty, TerminalCookie);

    [HttpGet("")]
    public IActionResult Index()
    {
        var ctx = _shifts.Resolve(CurrentUserId, CurrentRole ?? string.Empty, TerminalCookie);
        if (ctx == null) return Redirect("/pos/open-shift");
        return View(new CashVm
        {
            Shift = ctx.Shift, Rows = CashMovementDAL.RowsByShift(ctx.Shift.Id), Supervisors = BillQueryService.Supervisors(ctx.CinemaId, CurrentUserId),
        });
    }

    /// <summary>Lập phiếu.</summary>
    [HttpPost("")]
    public IActionResult Create(string? type, long? amount, string? reason, string? sealCode, int? approverId, string? pin)
    {
        var ctx = Context();
        var input = new CashMovementInput(type, amount, reason, sealCode);
        CashMovementService.Validate(input);
        if (PinMissing(ctx.UserId, approverId, pin)) return PinRequired();
        var m = _cash.Create(ctx, input, _pins.Verify(approverId!.Value, pin, ctx.CinemaId));
        Toast("success", $"Đã lập phiếu {CashMovementService.TypeLabel(m.Type).ToLowerInvariant()} {Fmt.Money(m.Amount)}.");
        return ApiOk(new { url = "/pos/cash" });
    }

    /// <summary>Hủy phiếu nhập sai của ca đang mở.</summary>
    [HttpPost("{id:int}/void")]
    public IActionResult Void(int id, string? reason, int? approverId, string? pin)
    {
        var ctx = Context();
        CashMovementService.ValidateVoidReason(reason);
        if (PinMissing(ctx.UserId, approverId, pin)) return PinRequired();
        _cash.Void(ctx, id, reason, _pins.Verify(approverId!.Value, pin, ctx.CinemaId));
        Toast("success", $"Đã hủy phiếu #{id}.");
        return ApiOk(new { url = "/pos/cash" });
    }
}
