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
/// Nghệ sĩ cho khách (UI C13, SPEC 3.23-17, 3.23-18): danh sách lọc theo khu vực, vai trò, tên không dấu kèm khối "Sinh nhật tháng này";
/// trang một nghệ sĩ có thông tin và phim tham gia. Khách vãng lai xem được.
/// </summary>
[AllowAnonymous]
public class PeopleController : AppControllerBase
{
    private readonly PersonService _people;
    private readonly IClock _clock;

    public PeopleController(PersonService people, IClock clock)
    {
        _people = people;
        _clock = clock;
    }

    [HttpGet("/people")]
    public IActionResult Index(string? region, string? role, string? q)
    {
        region = PersonRegion.IsValid(region) ? region : null;
        role = PersonRole.IsValid(role) ? role : null;
        var vm = new PeopleVm
        {
            Region = region, Role = role, Q = MovieSearchRules.CleanQuery(q), Today = _clock.Today,
            People = _people.Search(region, role, true, q),
            Birthdays = _people.BirthdaysThisMonth(),
        };
        return View("~/Views/People/Index.cshtml", vm);
    }

    [HttpGet("/people/{slug}")]
    public IActionResult Person(string slug, [FromServices] CustomerCatalogPages catalog)
    {
        var p = _people.ActiveBySlug(slug);
        if (p == null) return NotFoundPage("Không tìm thấy nghệ sĩ.");
        var today = _clock.Today;
        var films = PersonDAL.Films(p.Id);
        var scores = MovieReviewService.Scores();
        var onSale = catalog.Movies().Now.Select(m => m.Id).ToHashSet();
        var vm = new PersonPageVm
        {
            Person = p,
            Age = p.BirthDate is DateTime b ? PersonRules.Age(b, today) : null,
            Roles = films.Select(f => f.Role).Distinct().OrderBy(r => r == PersonRole.Director ? 0 : 1).Select(PersonRole.Display).ToList(),
            // Một phim một dòng: người vừa đạo diễn vừa đóng thì ghi "Đạo diễn · Vai: …"
            Films = films.GroupBy(f => f.MovieId).Select(g =>
            {
                var f = g.First();
                var parts = g.OrderBy(x => x.Role == PersonRole.Director ? 0 : 1)
                    .Select(x => x.Role == PersonRole.Director ? "Đạo diễn" : "Vai: " + (x.CharacterName ?? "Diễn viên")).ToList();
                return new PersonFilmVm(f.MovieId, f.Title, f.PosterUrl, f.ReleaseDate.Year, string.Join(", ", MovieGenreLabels.OfCsv(f.Genres)), f.AgeRating,
                    string.Join(" · ", parts), CustomerCatalogPages.ScoreOf(scores, f.MovieId), onSale.Contains(f.MovieId));
            }).ToList(),
        };
        return View("~/Views/People/Person.cshtml", vm);
    }
}

/// <summary>
/// Quản lý nghệ sĩ A25 (SPEC 3.23-14, UI A25-01): danh sách lọc khu vực, trạng thái, tìm theo tên; form thêm, sửa với ảnh tải qua FileController;
/// ngưng hoạt động; xóa bị chặn (DELETE_BLOCKED) khi nghệ sĩ đã gắn với phim. Chỉ quản lý rạp.
/// </summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/people")]
public class PeopleAdminController : AppControllerBase
{
    private readonly PersonService _service;

    public PeopleAdminController(PersonService service) => _service = service;

    [HttpGet("")]
    public IActionResult Index(string? q, string? region, string? status, int? page)
    {
        region = PersonRegion.IsValid(region) ? region : null;
        var vm = new PersonListVm
        {
            Q = MovieSearchRules.CleanQuery(q), Region = region, Status = status is "active" or "inactive" ? status : null,
            Result = _service.SearchPage(region, ParseStatus(status), q, Paging.ClampPage(page)),
        };
        return IsPartialRequest ? PartialView("~/Views/PeopleAdmin/_Table.cshtml", vm) : View("~/Views/PeopleAdmin/Index.cshtml", vm);
    }

    /// <summary>Gợi ý nghệ sĩ cho ô tìm ở form phim (UI A3-06): ảnh nhỏ, tên, năm sinh.</summary>
    [HttpGet("suggest")]
    public IActionResult Suggest(string? q) =>
        ApiOk(_service.Suggest(q).Select(p => new { id = p.Id, name = p.Name, photo = p.PhotoUrl, year = p.BirthDate?.Year }));

    [HttpGet("create")]
    public IActionResult Create() => FormView(new PersonFormVm());

    [HttpPost("create")]
    public IActionResult Create(PersonFormVm vm) => SaveForm(null, vm);

    [HttpGet("{id:int}/edit")]
    public IActionResult Edit(int id)
    {
        try
        {
            var p = _service.Get(id);
            return FormView(new PersonFormVm
            {
                Id = p.Id, Name = p.Name, RealName = p.RealName, BirthDate = p.BirthDate, Hometown = p.Hometown, Gender = p.Gender,
                Region = p.Region, PhotoUrl = p.PhotoUrl, Bio = p.Bio, Active = p.Active, Slug = p.Slug,
            });
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage("Không tìm thấy nghệ sĩ."); }
    }

    [HttpPost("{id:int}/edit")]
    public IActionResult Edit(int id, PersonFormVm vm) => SaveForm(id, vm);

    private IActionResult SaveForm(int? id, PersonFormVm vm)
    {
        vm.Id = id;
        if (!ModelState.IsValid) return FormView(vm);
        try
        {
            var saved = _service.Save(id, new PersonInput(vm.Name, vm.RealName, vm.BirthDate, vm.Hometown, vm.Gender, vm.Region, vm.PhotoUrl, vm.Bio, vm.Active));
            Toast("success", id == null ? $"Đã thêm nghệ sĩ “{saved.Name}”" : "Đã lưu thay đổi");
            return Redirect("/admin/people");
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            AddErrors(ex);
            return FormView(vm);
        }
        catch (BusinessRuleException ex) when (ex.Code == ErrorCodes.NotFound) { return NotFoundPage("Không tìm thấy nghệ sĩ."); }
    }

    private IActionResult FormView(PersonFormVm vm) => View("~/Views/PeopleAdmin/Form.cshtml", vm);

    [HttpGet("{id:int}/delete-check")]
    public IActionResult DeleteCheck(int id)
    {
        var d = _service.CheckDelete(id);
        return ApiOk(new { allowed = d.Allowed, reason = d.Reason, canDeactivate = d.CanDeactivate, consequences = d.Consequences });
    }

    [HttpPost("{id:int}/delete")]
    public IActionResult Delete(int id)
    {
        _service.Delete(id);
        return ApiOk(new { id });
    }

    [HttpPost("{id:int}/set-active")]
    public IActionResult SetActive(int id, bool active)
    {
        _service.SetActive(id, active);
        return ApiOk(new { id, active });
    }
}
