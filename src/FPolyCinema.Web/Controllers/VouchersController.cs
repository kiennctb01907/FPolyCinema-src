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
/// Quản lý voucher khuyến mãi (SPEC 3.15-01..04, UI A11), chỉ quản lý rạp. Voucher đã có lượt dùng chỉ đổi được ngày hết hạn và số lượt;
/// voucher bồi thường, doanh nghiệp, sinh nhật (SPEC 3.22-12) chỉ xem và bật tắt; xóa theo SPEC 3.14.
/// </summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/vouchers")]
public class VouchersController : AppControllerBase
{
    private readonly VoucherAdminService _service;
    private readonly IClock _clock;

    public VouchersController(VoucherAdminService service, IClock clock)
    {
        _service = service;
        _clock = clock;
    }

    [HttpGet("")]
    public IActionResult Index(string? q, string? source, string? status, int? page)
    {
        var vm = new VoucherListVm
        {
            Query = q, Source = source, Status = status, Now = _clock.Now,
            Result = _service.Search(q, source, status, Paging.ClampPage(page), Paging.DefaultPageSize),
        };
        return IsPartialRequest ? PartialView("_Table", vm) : View(vm);
    }

    [HttpGet("{id:int}")]
    public IActionResult Details(int id)
    {
        try
        {
            var v = _service.Get(id);
            return View(new VoucherDetailsVm
            {
                Voucher = v, Bills = _service.Bills(id), Now = _clock.Now,
                OwnerName = v.OwnerUserId is int o ? UserDAL.GetById(o)?.FullName : null,
            });
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage("Không tìm thấy voucher."); }
    }

    [HttpGet("create")]
    public IActionResult Create()
    {
        var today = _clock.Today;
        return View("Form", new VoucherFormVm
        {
            Code = VoucherAdminRules.RandomCode(), Type = VoucherType.Amount, MinBillAmount = 0,
            ValidFrom = today, ValidUntil = today.AddDays(30).AddMinutes(-1), UsageLimit = 100,
        });
    }

    [HttpPost("create")]
    public IActionResult Create(VoucherFormVm vm)
    {
        try
        {
            var v = _service.Create(Input(vm), CurrentUserId);
            Toast("success", $"Đã tạo voucher {v.Code}.");
            return Redirect($"/admin/vouchers/{v.Id}");
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            AddErrors(ex);
            return View("Form", vm);
        }
    }

    [HttpGet("{id:int}/edit")]
    public IActionResult Edit(int id)
    {
        try
        {
            var v = _service.Get(id);
            if (!VoucherAdminRules.Editable(v)) return Redirect($"/admin/vouchers/{id}");
            return View("Form", new VoucherFormVm
            {
                Id = v.Id, Code = v.Code, Type = v.Type, Value = v.Value, MinBillAmount = v.MinBillAmount, ValidFrom = v.ValidFrom, ValidUntil = v.ValidUntil,
                UsageLimit = v.UsageLimit, UsedCount = v.UsedCount, TermsLocked = VoucherAdminRules.TermsLocked(v),
            });
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage("Không tìm thấy voucher."); }
    }

    [HttpPost("{id:int}/edit")]
    public IActionResult Edit(int id, VoucherFormVm vm)
    {
        try
        {
            var v = _service.Update(id, Input(vm), CurrentUserId);
            Toast("success", "Đã lưu thay đổi");
            return Redirect($"/admin/vouchers/{v.Id}");
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            AddErrors(ex);
            var current = _service.Get(id);
            vm.Id = id;
            vm.Code = current.Code;
            vm.UsedCount = current.UsedCount;
            vm.TermsLocked = VoucherAdminRules.TermsLocked(current);
            return View("Form", vm);
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage("Không tìm thấy voucher."); }
    }

    /// <summary>Bật (active = true) hoặc tắt voucher; ghi AuditLogs.</summary>
    [HttpPost("{id:int}/set-active")]
    public IActionResult SetActive(int id, bool active)
    {
        _service.SetActive(id, active, CurrentUserId);
        return ApiOk(new { id, active });
    }

    [HttpGet("{id:int}/delete-check")]
    public IActionResult DeleteCheck(int id)
    {
        var d = _service.CheckDelete(id);
        return ApiOk(new { allowed = d.Allowed, reason = d.Reason, canDeactivate = d.CanDeactivate, consequences = d.Consequences });
    }

    [HttpPost("{id:int}/delete")]
    public IActionResult Delete(int id)
    {
        _service.Delete(id, CurrentUserId);
        return ApiOk(new { id });
    }

    private static VoucherInputData Input(VoucherFormVm vm) =>
        new(vm.Code, vm.Type, vm.Value, vm.MinBillAmount, vm.ValidFrom, vm.ValidUntil, vm.UsageLimit);
}
