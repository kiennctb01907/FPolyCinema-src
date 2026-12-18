namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng MovieReviews: đánh giá phim của khách đã xem tại rạp (SPEC 3.22-04..07).</summary>
public class MovieReview
{
    public int Id { get; set; }
    public int MovieId { get; set; }
    public int UserId { get; set; }
    public int Rating { get; set; }
    public string? Content { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int? HiddenBy { get; set; }
    public DateTime? HiddenAt { get; set; }
    public string? HiddenReason { get; set; }

    public bool IsHidden => HiddenAt != null;
}
