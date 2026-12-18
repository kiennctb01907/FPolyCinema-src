using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Web;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>Trang chủ khách, trang từ chối truy cập và trang lỗi (UI D3), trang điều khoản, chính sách, câu hỏi thường gặp, liên hệ (UI C11) và quyền lợi thành viên (UI C10).</summary>
[AllowAnonymous]
public class HomeController : AppControllerBase
{
    private readonly CinemaRules _rules;
    private readonly CustomerCatalogPages _catalog;
    private readonly Services.CinemaContextService _cinema;

    public HomeController(CinemaRules rules, CustomerCatalogPages catalog, Services.CinemaContextService cinema)
    {
        _rules = rules;
        _catalog = catalog;
        _cinema = cinema;
    }

    /// <summary>Trang chủ C1: hero phim nổi bật, thanh mua vé nhanh, tab Đang chiếu và Sắp chiếu, combo nổi bật, ưu đãi công khai.</summary>
    [HttpGet("/")]
    public IActionResult Index(string? tab, string? sort) => View(_catalog.Home(_cinema.CurrentCinemaId, tab, sort));

    /// <summary>Từ chối truy cập (AccessDeniedPath): layout của khu vực đang đứng, icon 48px, nút về trang chính của vai trò.</summary>
    [HttpGet("/Home/AccessDenied")]
    public IActionResult AccessDenied(string? returnUrl)
    {
        if (WantsJson) return ApiFail(ErrorCodes.AccessDenied, ApiResponse.DefaultMessage(ErrorCodes.AccessDenied));
        ViewData["Layout"] = RoleRouting.LayoutOf(RoleRouting.AreaOfPath(returnUrl, CurrentRole));
        Response.StatusCode = 403;
        return View("Error", new ErrorVm
        {
            StatusCode = 403,
            Title = "Không có quyền truy cập",
            Message = "Tài khoản của bạn không có quyền dùng chức năng này. Bạn quay về trang chính hoặc đăng nhập bằng tài khoản khác.",
            Icon = "bi-shield-lock",
            HomeUrl = RoleRouting.HomePath(CurrentRole),
            HomeLabel = "Về trang chính của tôi",
        });
    }

    /// <summary>Trang lỗi chung (UseExceptionHandler và UseStatusCodePagesWithReExecute). Không hiện stack trace.</summary>
    [Route("/Home/Error")]
    [IgnoreAntiforgeryToken]
    public IActionResult Error(int? code)
    {
        var ex = HttpContext.Features.Get<IExceptionHandlerPathFeature>();
        var reexec = HttpContext.Features.Get<IStatusCodeReExecuteFeature>();
        var originalPath = ex?.Path ?? reexec?.OriginalPath ?? Request.Path.Value;
        int status = ex?.Error is BusinessRuleException b ? b.HttpStatus : ex != null ? 500 : code ?? 500;
        var vm = new ErrorVm { StatusCode = status, SupportCode = HttpContext.TraceIdentifier, HomeUrl = RoleRouting.HomePath(CurrentRole) };
        switch (ex?.Error)
        {
            case BusinessRuleException br:
                vm.Title = "Chưa làm được việc này";
                vm.Message = br.Message;
                vm.Icon = "bi-exclamation-triangle";
                break;
            case null when status == 404:
                vm.Title = "Không tìm thấy trang";
                vm.Message = "Trang bạn tìm không có hoặc đã được chuyển đi. Bạn kiểm tra lại đường dẫn hoặc quay về trang chính.";
                vm.Icon = "bi-signpost-split";
                break;
            case null when status == 400:
                vm.Title = "Yêu cầu chưa hợp lệ";
                vm.Message = "Dữ liệu gửi lên chưa hợp lệ hoặc phiên làm việc đã hết hạn. Bạn tải lại trang rồi thử lại.";
                vm.Icon = "bi-exclamation-circle";
                break;
            case null when status is 401 or 403:
                vm.Title = "Không có quyền truy cập";
                vm.Message = "Tài khoản của bạn không có quyền dùng chức năng này.";
                vm.Icon = "bi-shield-lock";
                break;
        }
        if (WantsJson)
        {
            var errCode = ex?.Error is BusinessRuleException be ? be.Code : ApiResponse.CodeOfStatus(status);
            var message = ex?.Error is BusinessRuleException bm ? bm.Message : ApiResponse.DefaultMessage(errCode);
            return new JsonResult(ApiResponse.Fail(errCode, message, status >= 500 ? new { supportCode = HttpContext.TraceIdentifier } : null)) { StatusCode = status };
        }
        ViewData["Layout"] = RoleRouting.LayoutOf(RoleRouting.AreaOfPath(originalPath, CurrentRole));
        Response.StatusCode = status;
        return View(vm);
    }

    /// <summary>Cấu hình và các rạp đang hoạt động cho trang thông tin C11.</summary>
    private InfoPageVm Info() => new() { Rules = _rules, Cinemas = _catalog.Cinemas().Cinemas };

    /// <summary>Điều khoản sử dụng (UI C11-01).</summary>
    [HttpGet("/policies/terms")]
    public IActionResult Terms() => View(Info());

    /// <summary>Chính sách hủy vé (UI C11-01).</summary>
    [HttpGet("/policies/cancellation")]
    public IActionResult Cancellation() => View(Info());

    /// <summary>Điều khoản giao dịch (SPEC 3.22-16): người bán, giá đã gồm VAT, thanh toán, giữ ghế, nhận vé, hủy và hoàn tiền, độ tuổi, khiếu nại.</summary>
    [HttpGet("/policies/transactions")]
    public IActionResult Transactions() => View(Info());

    /// <summary>Chính sách bảo vệ dữ liệu cá nhân (SPEC 3.22-17).</summary>
    [HttpGet("/policies/privacy")]
    public IActionResult Privacy() => View(Info());

    /// <summary>Câu hỏi thường gặp (SPEC 3.22-18, UI C11-02).</summary>
    [HttpGet("/faq")]
    public IActionResult Faq() => View(Info());

    /// <summary>Liên hệ (SPEC 3.22-19, UI C11-03).</summary>
    [HttpGet("/contact")]
    public IActionResult Contact() => View(Info());

    /// <summary>
    /// Quyền lợi thành viên C10 (SPEC 3.22-14, 3.22-15): bảng so sánh ba hạng và thể lệ đọc từ cấu hình; khách hàng đã đăng nhập thấy thêm
    /// hạng hiện tại, tiến độ lên hạng, điểm và tình trạng quà sinh nhật năm nay.
    /// </summary>
    [HttpGet("/membership")]
    public IActionResult Membership([FromServices] IClock clock, [FromServices] Services.BirthdayGiftService birthdays)
    {
        var now = clock.Now;
        var vm = new MembershipVm
        {
            Rules = _rules, Now = now, LoggedIn = User.Identity?.IsAuthenticated == true,
            Tiers = new[] { (LoyaltyTier.Member, 0L), (LoyaltyTier.Vip, _rules.TierVipSpend12Months), (LoyaltyTier.Vvip, _rules.TierVvipSpend12Months) }
                .Select(t => new MembershipTierVm(t.Item1, StatusDisplay.Of(StatusDisplay.Tier, t.Item1).Label, t.Item2,
                    _rules.PointEarnPercent.TryGetValue(t.Item1, out var pct) ? pct : 0, BirthdayRules.Amount(_rules.BirthdayVoucherAmount, t.Item1)))
                .ToList(),
        };
        if (CurrentRole == Roles.Customer && DAL.UserDAL.GetById(CurrentUserId) is { } u)
        {
            vm.User = u;
            vm.Progress = TierProgressCalculator.Of(DAL.BillDAL.CustomerSpend(u.Id, now.AddMonths(-12), now), _rules.TierVipSpend12Months, _rules.TierVvipSpend12Months);
            vm.Birthday = birthdays.StatusOf(u);
        }
        return View(vm);
    }
}
