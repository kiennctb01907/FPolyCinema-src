using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>Khả năng đánh giá của người đang xem trang phim (UI C2-12).</summary>
public enum ReviewAccess { Guest, NotCustomer, NotWatched, CanReview }

/// <summary>Khối đánh giá của trang phim: tóm tắt, trang nhận xét đầu tiên, đánh giá của chính khách, khả năng đánh giá.</summary>
public sealed class MovieReviewBlock
{
    public int MovieId { get; init; }
    public ReviewSummary Summary { get; init; } = ReviewSummary.Empty;
    public List<MovieReviewRow> Items { get; init; } = new();
    public bool HasMore { get; init; }
    public MovieReview? Mine { get; init; }
    public ReviewAccess Access { get; init; }
}

/// <summary>
/// Đánh giá phim (SPEC 3.22-04..08, UC60, UC61): khách đã xem tại rạp gửi, sửa, xóa đánh giá của mình; trang phim hiện điểm và nhận xét;
/// quản lý rạp ẩn hoặc hiện lại đánh giá vi phạm (ghi AuditLogs).
/// </summary>
public class MovieReviewService
{
    private readonly IClock _clock;

    public MovieReviewService(IClock clock) => _clock = clock;

    public const string NotWatchedMessage = "Bạn chấm điểm được sau khi xem phim này tại rạp (vé đã được soát vào phòng).";

    /// <summary>Phim còn hiện trên web khách (đang hoạt động, không phải nhãn C); không thì báo không tìm thấy.</summary>
    private static Movie PublicMovie(int movieId) =>
        MovieDAL.GetById(movieId) is { Active: true } m && m.AgeRating != AgeRating.C ? m : throw CategoryService.NotFound("Không tìm thấy phim.");

    /// <summary>Khối đánh giá ở trang phim cho người đang xem (userId là khách hàng đã đăng nhập, hoặc null).</summary>
    public MovieReviewBlock Block(int movieId, int? customerId, bool loggedIn)
    {
        var items = VisiblePage(movieId, 0, out var hasMore);
        var access = !loggedIn ? ReviewAccess.Guest
            : customerId is not int uid ? ReviewAccess.NotCustomer
            : MovieReviewDAL.CheckedInTickets(uid, movieId) > 0 ? ReviewAccess.CanReview : ReviewAccess.NotWatched;
        return new MovieReviewBlock
        {
            MovieId = movieId,
            Summary = ReviewRules.Summarize(MovieReviewDAL.VisibleRatings(movieId)),
            Items = items,
            HasMore = hasMore,
            Mine = customerId is int me ? MovieReviewDAL.Find(me, movieId) : null,
            Access = access,
        };
    }

    /// <summary>Một trang nhận xét đang hiện (10 mục) từ vị trí offset, kèm cờ còn nữa không.</summary>
    public List<MovieReviewRow> VisiblePage(int movieId, int offset, out bool hasMore)
    {
        var rows = MovieReviewDAL.VisibleForMovie(movieId, Math.Max(0, offset), ReviewRules.PageSize + 1);
        hasMore = rows.Count > ReviewRules.PageSize;
        return rows.Take(ReviewRules.PageSize).ToList();
    }

    /// <summary>
    /// Gửi hoặc sửa đánh giá của khách (SPEC 3.22-04, 3.22-05): phải có vé CHECKED_IN của phim; số sao 1–5; nhận xét tối đa 1000 ký tự, không có đường dẫn.
    /// Mỗi khách một đánh giá mỗi phim: đã có thì sửa (ghi UpdatedAt, không đổi trạng thái ẩn).
    /// </summary>
    public MovieReview Save(int customerId, int movieId, int rating, string? content)
    {
        PublicMovie(movieId);
        var text = ReviewRules.NormalizeContent(content);
        var errors = ReviewRules.Validate(rating, text);
        if (errors.Count > 0) throw FieldErrors.Of(errors);
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            if (MovieReviewDAL.CheckedInTickets(customerId, movieId, conn, tx) == 0)
                throw new BusinessRuleException(ErrorCodes.ReviewNotAllowed, NotWatchedMessage, new { reasons = new[] { NotWatchedMessage } });
            var existing = MovieReviewDAL.Find(customerId, movieId, conn, tx);
            if (existing == null)
            {
                var review = new MovieReview { MovieId = movieId, UserId = customerId, Rating = rating, Content = text, CreatedAt = now };
                MovieReviewDAL.Insert(review, conn, tx);
                return review;
            }
            existing.Rating = rating;
            existing.Content = text;
            existing.UpdatedAt = now;
            MovieReviewDAL.Update(existing, conn, tx);
            return existing;
        });
    }

    /// <summary>Khách xóa đánh giá của mình cho một phim (SPEC 3.22-05); chưa có thì báo không tìm thấy.</summary>
    public void Delete(int customerId, int movieId)
    {
        var existing = MovieReviewDAL.Find(customerId, movieId) ?? throw CategoryService.NotFound("Bạn chưa đánh giá phim này.");
        MovieReviewDAL.Delete(existing.Id);
    }

    /// <summary>Điểm trung bình và số lượt đang hiện của mọi phim có đánh giá (chip điểm trên thẻ phim, UI C8-02).</summary>
    public static Dictionary<int, ReviewSummary> Scores() =>
        MovieReviewDAL.VisibleTotalsByMovie().ToDictionary(p => p.Key, p =>
            new ReviewSummary(Math.Round((decimal)p.Value.Sum / p.Value.Count, 1, MidpointRounding.AwayFromZero), p.Value.Count, new int[6]));

    // ------------------------------------------------------------------ quản lý (UI A24)

    /// <summary>Danh sách cho quản lý: tìm trong nhận xét, lọc phim, số sao, trạng thái (visible, hidden).</summary>
    public PagedResult<MovieReviewRow> Search(string? q, int? movieId, int? rating, string? state, int? page)
    {
        int p = Paging.ClampPage(page), size = Paging.DefaultPageSize;
        var st = state is "visible" or "hidden" ? state : null;
        var r = rating is >= ReviewRules.MinRating and <= ReviewRules.MaxRating ? rating : null;
        var items = MovieReviewDAL.Search(string.IsNullOrWhiteSpace(q) ? null : q.Trim(), movieId, r, st, Paging.Offset(p, size), size, out var total);
        return new PagedResult<MovieReviewRow>(items, p, size, total);
    }

    /// <summary>Thẻ tóm tắt A24-02: tổng số, điểm trung bình đang hiện, số đã ẩn.</summary>
    public static (int Total, decimal Average, int Hidden) Totals()
    {
        var t = MovieReviewDAL.Totals();
        return (t.Total, t.VisibleCount == 0 ? 0 : Math.Round((decimal)t.VisibleSum / t.VisibleCount, 1, MidpointRounding.AwayFromZero), t.Hidden);
    }

    /// <summary>Ẩn đánh giá vi phạm kèm lý do 5–300 ký tự (SPEC 3.22-07); đã ẩn thì báo chuyển trạng thái không hợp lệ.</summary>
    public void Hide(int id, int managerId, string? reason)
    {
        if (ReviewRules.HideReasonError(reason) is string err) throw FieldErrors.Of("reason", err);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var r = MovieReviewDAL.GetById(id, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy đánh giá.");
            if (r.IsHidden) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Đánh giá này đã bị ẩn.");
            var why = reason!.Trim();
            MovieReviewDAL.SetHidden(id, managerId, now, why, conn, tx);
            Audit(managerId, AuditAction.ReviewHidden, r, $"Ẩn đánh giá {r.Rating} sao của phim #{r.MovieId}: {why}", now, conn, tx);
        });
    }

    /// <summary>Hiện lại đánh giá đã ẩn (SPEC 3.22-07).</summary>
    public void Unhide(int id, int managerId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var r = MovieReviewDAL.GetById(id, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy đánh giá.");
            if (!r.IsHidden) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Đánh giá này đang hiện.");
            MovieReviewDAL.SetHidden(id, null, null, null, conn, tx);
            Audit(managerId, AuditAction.ReviewUnhidden, r, $"Hiện lại đánh giá {r.Rating} sao của phim #{r.MovieId} (lý do ẩn trước đó: {r.HiddenReason})", now, conn, tx);
        });
    }

    private static void Audit(int by, string action, MovieReview r, string detail, DateTime now, Microsoft.Data.SqlClient.SqlConnection conn, Microsoft.Data.SqlClient.SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog { UserId = by, Action = action, EntityType = "MovieReviews", EntityId = r.Id.ToString(), Detail = detail, CreatedAt = now }, conn, tx);
}
