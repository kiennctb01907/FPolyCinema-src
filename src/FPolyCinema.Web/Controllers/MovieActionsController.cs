using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>
/// Thao tác của khách hàng đã đăng nhập ở trang phim: gửi, sửa, xóa đánh giá (SPEC 3.22-04, 3.22-05; UI C2-12) và bật tắt nhắc phim sắp chiếu (SPEC 3.15-11).
/// Tách khỏi CustomerController vì [AllowAnonymous] ở cấp lớp bỏ qua mọi [Authorize] của action (BUG-108).
/// </summary>
[Authorize(Policy = Policies.CustomerOnly)]
public class MovieActionsController : AppControllerBase
{
    /// <summary>Gửi hoặc sửa đánh giá của mình: chỉ khách hàng đã xem phim tại rạp; dữ liệu sai thì báo lỗi từng ô.</summary>
    [HttpPost("/movies/{id:int}/review")]
    public IActionResult SaveReview(int id, int rating, string? content, [FromServices] MovieReviewService reviews)
    {
        var r = reviews.Save(CurrentUserId, id, rating, content);
        Toast("success", r.UpdatedAt != null ? "Đã cập nhật đánh giá của bạn." : "Cảm ơn bạn đã đánh giá phim.");
        return ApiOk(new { id = r.Id, edited = r.UpdatedAt != null });
    }

    /// <summary>Xóa đánh giá của mình.</summary>
    [HttpPost("/movies/{id:int}/review/delete")]
    public IActionResult DeleteReview(int id, [FromServices] MovieReviewService reviews)
    {
        reviews.Delete(CurrentUserId, id);
        Toast("success", "Đã xóa đánh giá của bạn.");
        return ApiOk(new { deleted = true });
    }

    /// <summary>Bật hoặc tắt nhắc khi phim sắp chiếu mở bán.</summary>
    [HttpPost("/movies/{id:int}/remind")]
    public IActionResult Remind(int id, [FromServices] MovieReminderService reminders) => ApiOk(new { reminded = reminders.Toggle(CurrentUserId, id) });
}
