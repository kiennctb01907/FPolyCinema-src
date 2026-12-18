using System.Text.Json;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>Bảng lương tạm tính của rạp (UI A26, SPEC 3.26-08..12, 3.26-14, 3.26-15): chỉ quản lý rạp, quản lý toàn chuỗi.</summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/payroll")]
public class PayrollController : CinemaScopedController
{
    private const string AdvanceKey = "PayrollAdvanceResult";
    private readonly PayrollService _payroll;

    public PayrollController(PayrollService payroll, CinemaContextService cinemas) : base(cinemas) => _payroll = payroll;

    [HttpGet("")]
    public IActionResult Index(int? cinemaId, string? month)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        AdvanceResultVm? advance = TempData[AdvanceKey] is string json ? JsonSerializer.Deserialize<AdvanceResultVm>(json) : null;
        return View(new PayrollVm
        {
            Cinemas = Cinemas.AccessibleCinemas.ToList(), Data = _payroll.Page(cinema.Id, AttendanceReviewController.TryMonth(month), Scope), Advance = advance,
        });
    }

    /// <summary>Chi tiết một dòng (hộp phiếu lương).</summary>
    [HttpGet("slip")]
    public IActionResult Slip(int runId, int userId) => PartialView("_Payslip", _payroll.Slip(runId, userId, Scope));

    [HttpPost("calculate")]
    public IActionResult Calculate(int cinemaId, string? month)
    {
        var m = Month(month);
        _payroll.Calculate(cinemaId, m, CurrentUserId, Scope);
        Toast("success", $"Đã tính bảng lương tạm tính tháng {m:MM/yyyy}.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("lock")]
    public IActionResult Lock(int cinemaId, string? month)
    {
        var m = Month(month);
        _payroll.Lock(cinemaId, m, CurrentUserId, Scope);
        Toast("success", $"Đã chốt bảng lương tháng {m:MM/yyyy}. Nhân viên xem phiếu lương ở trang Phiếu lương.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("advance")]
    public IActionResult Advance(int cinemaId, string? month)
    {
        var m = Month(month);
        var r = _payroll.FirstHalfAdvance(cinemaId, m, CurrentUserId, Scope);
        TempData[AdvanceKey] = JsonSerializer.Serialize(new AdvanceResultVm(
            r.Created.Select(c => new AdvanceLineVm(c.Name, Fmt.Money(c.Amount))).ToList(), r.Skipped.Select(s => new AdvanceLineVm(s.Name, s.Reason)).ToList()));
        Toast("success", r.Created.Count == 0 ? "Không có ai được tạo tạm ứng kỳ 1." : $"Đã tạo tạm ứng kỳ 1 cho {r.Created.Count} người.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("adjustments")]
    public IActionResult AddAdjustment(int cinemaId, string? month, int? userId, string? kind, long? amount, string? reason, string? decisionNo)
    {
        var m = AttendanceReviewController.TryMonth(month);
        _payroll.AddAdjustment(cinemaId, userId, m, kind, amount, reason, decisionNo, CurrentUserId, Scope);
        Toast("success", "Đã ghi khoản điều chỉnh.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("adjustments/{id:int}/delete")]
    public IActionResult DeleteAdjustment(int id)
    {
        _payroll.DeleteAdjustment(id, CurrentUserId, Scope);
        Toast("success", "Đã xóa khoản điều chỉnh.");
        return ApiOk(new { url = "reload" });
    }

    [HttpGet("export")]
    public IActionResult Export(int? cinemaId, string? month)
    {
        var cinema = Pick(cinemaId);
        if (cinema == null) return NotFoundPage("Không tìm thấy rạp.");
        var (csv, m) = _payroll.Export(cinema.Id, Month(month), CurrentUserId, Scope);
        return File(csv, "text/csv; charset=utf-8", $"bang-luong-tam-tinh-{m:yyyy-MM}.csv");
    }

    private static DateTime Month(string? month) => AttendanceReviewController.TryMonth(month) ?? throw FieldErrors.Of("month", "Bạn chọn tháng.");
}

/// <summary>Tham số lương có ngày hiệu lực (UI A27, SPEC 3.26-01): quản lý rạp xem, quản lý toàn chuỗi thêm và xóa mức chưa có hiệu lực.</summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/payroll-parameters")]
public class PayrollParametersController : CinemaScopedController
{
    private readonly PayrollService _payroll;
    private readonly IClock _clock;

    public PayrollParametersController(PayrollService payroll, CinemaContextService cinemas, IClock clock) : base(cinemas)
    {
        _payroll = payroll;
        _clock = clock;
    }

    [HttpGet("")]
    public IActionResult Index() =>
        View(new PayrollParametersVm { Groups = _payroll.Parameters(), CanEdit = Scope == null, Today = Domain.Rules.WorkShiftRules.WorkDate(_clock.Now) });

    [HttpPost("")]
    public IActionResult Add(string? paramKey, string? value, DateTime? effectiveFrom, string? note)
    {
        _payroll.AddParameter(paramKey, value, effectiveFrom, note, CurrentUserId, Scope);
        Toast("success", "Đã thêm mức tham số.");
        return ApiOk(new { url = "reload" });
    }

    [HttpPost("{id:int}/delete")]
    public IActionResult Delete(int id)
    {
        _payroll.DeleteParameter(id, CurrentUserId, Scope);
        Toast("success", "Đã xóa mức chưa có hiệu lực.");
        return ApiOk(new { url = "reload" });
    }
}

/// <summary>Phiếu lương của chính nhân viên (UI P14, SPEC 3.26-13): chỉ bảng lương đã chốt, chỉ phiếu của mình.</summary>
[Authorize(Policy = Policies.EmployeeOrManager)]
[Route("pos/payslips")]
public class PayslipsController : AppControllerBase
{
    private readonly PayrollService _payroll;

    public PayslipsController(PayrollService payroll) => _payroll = payroll;

    [HttpGet("")]
    public IActionResult Index() => View(new PayslipListVm { Slips = _payroll.MySlips(CurrentUserId) });

    [HttpGet("{runId:int}")]
    public IActionResult Details(int runId) => View("Index", new PayslipListVm { Slips = _payroll.MySlips(CurrentUserId), Current = _payroll.MySlip(runId, CurrentUserId) });
}
