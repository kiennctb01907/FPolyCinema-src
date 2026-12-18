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
/// Đối soát, chốt sổ ngày và điều chỉnh sau chốt (UI A15, SPEC 3.16-09..16). Tài khoản gắn một rạp chỉ làm ở rạp mình; chỉ quản lý rạp lập điều chỉnh.
/// Điều kiện và dữ liệu kiểm trước khi hỏi PIN của quản lý khác, rồi kiểm lại trong transaction.
/// </summary>
[Authorize(Policy = Policies.SupervisorOrManager)]
[Route("ops/day-close")]
public class DayCloseController : AppControllerBase
{
    private const int RecentLimit = 60;

    private readonly DailyCloseService _close;
    private readonly ManagerPinService _pins;
    private readonly CinemaContextService _cinema;
    private readonly IClock _clock;

    public DayCloseController(DailyCloseService close, ManagerPinService pins, CinemaContextService cinema, IClock clock)
    {
        _close = close;
        _pins = pins;
        _cinema = cinema;
        _clock = clock;
    }

    /// <summary>Các ngày đã chốt và ngày cần chốt tiếp theo của một rạp.</summary>
    [HttpGet("")]
    public IActionResult Index(int? cinemaId)
    {
        var cinemas = _cinema.AccessibleCinemas.ToList();
        int id = cinemaId ?? _cinema.CurrentCinemaId ?? cinemas.First().Id;
        var cinema = cinemas.FirstOrDefault(c => c.Id == id);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        var rows = DailyCloseDAL.Recent(id, RecentLimit);
        var next = _close.NextDate(id);
        return View(new DayCloseIndexVm
        {
            Cinemas = cinemas, Cinema = cinema, Rows = rows, NextDate = next,
            NotYetReason = BusinessDayRules.CannotCloseReason(next, _clock.Now, rows.FirstOrDefault()?.Close.BusinessDate),
        });
    }

    /// <summary>Trang đối soát của một ngày; còn lý do chặn thì chỉ hiện các lý do, không hiện số liệu (không lộ tiền của ca đang mở).</summary>
    [HttpGet("new")]
    public IActionResult New(int? cinemaId, DateTime? date)
    {
        int id = cinemaId ?? _cinema.CurrentCinemaId ?? _cinema.AccessibleCinemas[0].Id;
        var cinema = _cinema.AccessibleCinemas.FirstOrDefault(c => c.Id == id);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        return View(new DayCloseNewVm
        {
            Cinema = cinema, Preview = _close.Preview(id, date ?? _close.NextDate(id), _cinema.BoundCinemaId), Supervisors = BillQueryService.Supervisors(id, CurrentUserId),
        });
    }

    /// <summary>Chốt ngày.</summary>
    [HttpPost("")]
    public IActionResult Close(int cinemaId, DateTime? date, long? actualCash, long? actualTransfer, string? note, string? fingerprint, int? approverId, string? pin)
    {
        if (date is not DateTime day) throw FieldErrors.Of("date", "Bạn chọn ngày cần chốt.");
        var input = new DayCloseInput(cinemaId, day, actualCash, actualTransfer, note, fingerprint);
        _close.Validate(input, _cinema.BoundCinemaId);
        if (PinMissing(CurrentUserId, approverId, pin)) return PinRequired();
        int id = _close.Close(input, CurrentUserId, _pins.Verify(approverId!.Value, pin, cinemaId), _cinema.BoundCinemaId);
        Toast("success", $"Đã chốt sổ ngày {Fmt.Date(day)}.");
        return ApiOk(new { url = $"/ops/day-close/{id}" });
    }

    /// <summary>Chi tiết ngày đã chốt; in được.</summary>
    [HttpGet("{id:int}")]
    public IActionResult Details(int id)
    {
        var detail = _close.Get(id, _cinema.BoundCinemaId);
        bool canAdjust = CurrentRole == Roles.Manager;
        return View(new DayCloseDetailVm
        {
            Detail = detail, CanAdjust = canAdjust,
            Supervisors = canAdjust ? BillQueryService.Supervisors(detail.Row.Close.CinemaId, CurrentUserId) : new(),
        });
    }

    /// <summary>Lập điều chỉnh cho ngày đã chốt; số gốc không đổi.</summary>
    [HttpPost("{id:int}/adjust")]
    [Authorize(Policy = Policies.ManagerOnly)]
    public IActionResult Adjust(int id, string? method, string? target, long? amount, string? reason, int? approverId, string? pin)
    {
        var input = new DayAdjustmentInput(method, target, amount, reason);
        DailyCloseService.ValidateAdjustment(input);
        int cinemaId = _close.Get(id, _cinema.BoundCinemaId).Row.Close.CinemaId;
        if (PinMissing(CurrentUserId, approverId, pin)) return PinRequired();
        _close.Adjust(id, input, CurrentUserId, _pins.Verify(approverId!.Value, pin, cinemaId), _cinema.BoundCinemaId);
        Toast("success", "Đã ghi điều chỉnh. Số liệu gốc của ngày đã chốt vẫn giữ nguyên.");
        return ApiOk(new { url = $"/ops/day-close/{id}" });
    }
}
