using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>Nhật ký thao tác (SPEC 3.15-08, UI A13), chỉ quản lý rạp, chỉ đọc; lọc khoảng ngày, hành động, người thực hiện, loại đối tượng; xuất CSV.</summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/audit-log")]
public class AuditLogController : AppControllerBase
{
    private readonly AuditLogService _service;
    private readonly StatisticsService _stats;

    public AuditLogController(AuditLogService service, StatisticsService stats)
    {
        _service = service;
        _stats = stats;
    }

    [HttpGet("")]
    public IActionResult Index(string? q, string? preset, DateTime? from, DateTime? to, [FromQuery(Name = "action")] string? action, int? userId, string? entityType, int? page)
    {
        var range = _stats.Range(preset, from, to, StatisticsService.Last7);
        var vm = new AuditLogVm
        {
            Query = q, Range = range, Action = action, UserId = userId, EntityType = entityType,
            Result = _service.Search(range, action, userId, entityType, q, Paging.ClampPage(page), Paging.DefaultPageSize),
            Actors = _service.Actors(), EntityTypes = _service.EntityTypes(),
            ExportUrl = $"/admin/audit-log/export?from={range.From:yyyy-MM-dd}&to={range.To:yyyy-MM-dd}&action={action}&userId={userId}&entityType={entityType}&q={Uri.EscapeDataString(q ?? "")}",
        };
        return IsPartialRequest ? PartialView("_Table", vm) : View(vm);
    }

    [HttpGet("export")]
    public IActionResult Export(string? q, DateTime? from, DateTime? to, [FromQuery(Name = "action")] string? action, int? userId, string? entityType)
    {
        var range = _stats.Range(null, from, to, StatisticsService.Last7);
        var rows = _service.All(range, action, userId, entityType, q);
        var csv = StatisticsService.Csv(new[] { "Thời gian", "Người thực hiện", "Hành động", "Đối tượng", "Mã đối tượng", "Chi tiết" },
            rows.Select(r => new object?[] { r.CreatedAt, r.UserName ?? "Hệ thống", AuditText.Action(r.Action).Label, AuditText.Entity(r.EntityType), r.EntityId, r.Detail }));
        return File(csv, "text/csv; charset=utf-8", $"nhat-ky-thao-tac_{range.From:yyyyMMdd}-{range.To:yyyyMMdd}.csv");
    }
}
