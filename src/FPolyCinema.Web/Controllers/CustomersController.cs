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
/// Khách hàng thành viên (SPEC 3.15-05..07, UI A12), chỉ quản lý rạp. Danh sách che bớt email và số điện thoại; mở chi tiết thì ghi
/// CUSTOMER_VIEWED; khóa hoặc mở tài khoản cần lý do. Không sửa trực tiếp điểm và ví.
/// </summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/customers")]
public class CustomersController : AppControllerBase
{
    private readonly CustomerAdminService _service;
    private readonly IClock _clock;

    public CustomersController(CustomerAdminService service, IClock clock)
    {
        _service = service;
        _clock = clock;
    }

    [HttpGet("")]
    public IActionResult Index(string? q, string? tier, string? status, int? page)
    {
        var vm = new CustomerListVm
        {
            Query = q, Tier = tier, Status = status,
            Result = _service.Search(q, tier, status == "active" ? true : status == "inactive" ? false : null, Paging.ClampPage(page), Paging.DefaultPageSize),
        };
        return IsPartialRequest ? PartialView("_Table", vm) : View(vm);
    }

    [HttpGet("{id:int}")]
    public IActionResult Details(int id)
    {
        try
        {
            return View(new CustomerDetailsVm { Profile = _service.View(id, CurrentUserId), Now = _clock.Now, MinReasonLength = CustomerAdminService.MinReasonLength });
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage("Không tìm thấy khách hàng."); }
    }

    /// <summary>Khóa (active = false) hoặc mở tài khoản khách kèm lý do; ghi AuditLogs.</summary>
    [HttpPost("{id:int}/set-active")]
    public IActionResult SetActive(int id, bool active, string? reason)
    {
        _service.SetActive(id, active, reason, CurrentUserId);
        return ApiOk(new { id, active });
    }
}
