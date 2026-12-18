using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>
/// Quản lý thể loại phim (SPEC 3.15-14..16, UI A14; Lab 4: CRUD loại của sản phẩm chính). Nhân viên xem danh sách và chi tiết
/// (EmployeeOrManager); chỉ quản lý rạp thêm, sửa, xóa, ngưng (ManagerOnly). Chỉ xóa khi chưa có phim nào (SPEC 3.14-07).
/// </summary>
[Authorize(Policy = Policies.EmployeeOrManager)]
[Route("admin/genres")]
public class GenresController : AppControllerBase
{
    private readonly MovieGenreService _service;
    private readonly MovieService _movies;

    public GenresController(MovieGenreService service, MovieService movies)
    {
        _service = service;
        _movies = movies;
    }

    private bool CanManage => User.IsInRole(Roles.Manager);

    [HttpGet("")]
    public IActionResult Index(string? q, string? status, int? page)
    {
        var vm = new GenreListVm
        {
            Query = q, Status = status, CanManage = CanManage,
            Result = _service.Search(q, ParseStatus(status), Paging.ClampPage(page), Paging.DefaultPageSize),
        };
        return IsPartialRequest ? PartialView("_Table", vm) : View(vm);
    }

    [HttpGet("{id:int}")]
    public IActionResult Details(int id)
    {
        try
        {
            var genre = _service.Get(id);
            var movies = _movies.Search(null, null, null, 1, Paging.MaxPageSize, genre.Code);
            return View(new GenreDetailsVm { Genre = genre, Movies = movies.Items.ToList(), MovieTotal = movies.Total, CanManage = CanManage });
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage(); }
    }

    [Authorize(Policy = Policies.ManagerOnly)]
    [HttpGet("create")]
    public IActionResult Create() => View("Form", new GenreFormVm());

    [Authorize(Policy = Policies.ManagerOnly)]
    [HttpPost("create")]
    public IActionResult Create(GenreFormVm vm) => SaveForm(null, vm);

    [Authorize(Policy = Policies.ManagerOnly)]
    [HttpGet("{id:int}/edit")]
    public IActionResult Edit(int id)
    {
        try
        {
            var g = _service.Get(id);
            return View("Form", new GenreFormVm { Id = g.Id, Code = g.Code, Name = g.Name, Description = g.Description, Active = g.Active });
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage(); }
    }

    [Authorize(Policy = Policies.ManagerOnly)]
    [HttpPost("{id:int}/edit")]
    public IActionResult Edit(int id, GenreFormVm vm) => SaveForm(id, vm);

    private IActionResult SaveForm(int? id, GenreFormVm vm)
    {
        vm.Id = id;
        try
        {
            // Mã chỉ để hiển thị, luôn lấy từ CSDL, không nhận từ form
            vm.Code = id is int existing ? _service.Get(existing).Code : null;
            if (!ModelState.IsValid) return View("Form", vm);
            var saved = _service.Save(id, vm.Name, vm.Description, vm.Active);
            Toast("success", id == null ? $"Đã thêm thể loại “{saved.Name}”" : "Đã lưu thay đổi");
            return Redirect("/admin/genres");
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            AddErrors(ex);
            return View("Form", vm);
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage(); }
    }

    /// <summary>Hỏi trước khi xóa: được xóa không, lý do, hậu quả (cho hộp xác nhận của UI A2).</summary>
    [Authorize(Policy = Policies.ManagerOnly)]
    [HttpGet("{id:int}/delete-check")]
    public IActionResult DeleteCheck(int id)
    {
        var d = _service.CheckDelete(id);
        return ApiOk(new { allowed = d.Allowed, reason = d.Reason, canDeactivate = d.CanDeactivate, consequences = d.Consequences });
    }

    [Authorize(Policy = Policies.ManagerOnly)]
    [HttpPost("{id:int}/delete")]
    public IActionResult Delete(int id)
    {
        _service.Delete(id);
        return ApiOk(new { id });
    }

    /// <summary>Công tắc Active: ngưng hoặc bật lại thể loại.</summary>
    [Authorize(Policy = Policies.ManagerOnly)]
    [HttpPost("{id:int}/set-active")]
    public IActionResult SetActive(int id, bool active)
    {
        _service.SetActive(id, active);
        return ApiOk(new { id, active });
    }
}
