using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>
/// Kiểm duyệt đánh giá phim A24 (SPEC 3.22-07, UC61), chỉ quản lý rạp: tìm trong nhận xét, lọc phim, số sao, trạng thái; ẩn đánh giá vi phạm kèm lý do
/// hoặc hiện lại (ghi AuditLogs REVIEW_HIDDEN, REVIEW_UNHIDDEN). Quản lý không sửa được lời của khách.
/// </summary>
[Authorize(Policy = Policies.ManagerOnly)]
[Route("admin/reviews")]
public class MovieReviewsController : AppControllerBase
{
    private readonly MovieReviewService _service;

    public MovieReviewsController(MovieReviewService service) => _service = service;

    [HttpGet("")]
    public IActionResult Index(string? q, int? movieId, int? rating, string? state, int? page)
    {
        var (total, average, hidden) = MovieReviewService.Totals();
        var vm = new ReviewListVm
        {
            Query = q, MovieId = movieId, State = state is "visible" or "hidden" ? state : null,
            Rating = rating is >= ReviewRules.MinRating and <= ReviewRules.MaxRating ? rating : null,
            Result = _service.Search(q, movieId, rating, state, page),
            Movies = MovieReviewDAL.ReviewedMovies(),
            Total = total, Average = average, Hidden = hidden,
        };
        return IsPartialRequest ? PartialView("_Table", vm) : View(vm);
    }

    /// <summary>Ẩn đánh giá vi phạm, lý do 5–300 ký tự (lỗi hiện dưới ô lý do).</summary>
    [HttpPost("{id:int}/hide")]
    public IActionResult Hide(int id, string? reason)
    {
        _service.Hide(id, CurrentUserId, reason);
        Toast("success", "Đã ẩn đánh giá. Khách vẫn thấy đánh giá của mình kèm lý do.");
        return ApiOk(new { url = "reload" });
    }

    /// <summary>Hiện lại đánh giá đã ẩn.</summary>
    [HttpPost("{id:int}/unhide")]
    public IActionResult Unhide(int id)
    {
        _service.Unhide(id, CurrentUserId);
        Toast("success", "Đã hiện lại đánh giá.");
        return ApiOk(new { url = "reload" });
    }
}
