using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Dữ liệu mẫu đánh giá phim (SPEC 3.22-13): chỉ khách đã xem (vé CHECKED_IN) mới có đánh giá; khoảng 60% cặp khách và phim đã xem có đánh giá,
/// vài đánh giá đã sửa; một đánh giá bị quản lý rạp ẩn kèm lý do (có dòng AuditLogs REVIEW_HIDDEN).
/// Khách mẫu chính (khach@) giữ lại ít nhất một phim đã xem mà chưa đánh giá để thử chức năng gửi đánh giá.
/// </summary>
public sealed partial class DbSeeder
{
    private static readonly (int Rating, string? Content)[] ReviewSamples =
    {
        (5, "Phim rất hay, kỹ xảo đẹp và âm thanh phòng chiếu cực đã. Sẽ rủ cả nhà đi xem lại."),
        (5, "Kịch bản chặt chẽ, diễn viên nhập vai tốt. Đoạn cuối xúc động thật sự."),
        (4, "Nội dung ổn, nhịp phim hơi chậm ở đoạn giữa nhưng cái kết bù lại."),
        (4, "Hình ảnh đẹp, nhạc phim hay. Ghế ngồi thoải mái, phòng chiếu sạch."),
        (4, null),
        (3, "Tạm được, phần đầu cuốn nhưng về sau hơi dễ đoán."),
        (3, "Xem giải trí được, không có gì quá đặc sắc."),
        (5, null),
        (2, "Chưa hay như kỳ vọng, nhiều đoạn kéo dài không cần thiết."),
        (4, "Cười suốt cả phim, hợp đi xem cùng bạn bè."),
        (5, "Đáng tiền vé, xem bản IMAX trải nghiệm khác hẳn."),
        (1, "Mình không hợp thể loại này, xem được nửa phim thì buồn ngủ."),
    };

    private void SeedReviews(SqlConnection conn, SqlTransaction tx)
    {
        var pairs = MovieReviewDAL.WatchedPairs(conn, tx);
        var keepForKhach = pairs.Where(p => p.UserId == _khachId).Select(p => p.MovieId).Take(1).ToHashSet();
        MovieReview? hideTarget = null;
        int n = 0;
        foreach (var (userId, movieId, lastEnd) in pairs)
        {
            if (userId == _khachId && keepForKhach.Contains(movieId)) continue;
            if (userId != _khachId && userId != _khach2Id && _rnd.NextDouble() > 0.6) continue;
            var (rating, content) = ReviewSamples[_rnd.Next(ReviewSamples.Length)];
            var created = lastEnd.AddMinutes(20 + _rnd.Next(60 * 24));
            if (created > _now) created = _now.AddMinutes(-_rnd.Next(5, 120));
            if (created < lastEnd) created = lastEnd;
            var r = new MovieReview
            {
                MovieId = movieId, UserId = userId, Rating = rating, Content = content, CreatedAt = Trim(created),
                // Khoảng 1/8 đánh giá đã được khách sửa sau đó
                UpdatedAt = n % 8 == 3 && created.AddHours(6) < _now ? Trim(created.AddHours(6)) : null,
            };
            MovieReviewDAL.Insert(r, conn, tx);
            if (hideTarget == null && userId != _khachId && userId != _khach2Id && n > 5) hideTarget = r;
            n++;
        }
        if (hideTarget == null) return;
        // Đánh giá vi phạm bị quản lý ẩn (SPEC 3.22-07): đổi lời nhận xét thành nội dung xúc phạm rồi ẩn kèm lý do
        var hiddenAt = Trim(hideTarget.CreatedAt.AddHours(2) < _now ? hideTarget.CreatedAt.AddHours(2) : _now);
        const string reason = "Nhận xét có lời lẽ xúc phạm người khác.";
        hideTarget.Rating = 1;
        hideTarget.Content = "Phim dở tệ, ai đi xem đúng là ngốc, đạo diễn nên nghỉ làm phim đi!!!";
        hideTarget.HiddenBy = _managerId;
        hideTarget.HiddenAt = hiddenAt;
        hideTarget.HiddenReason = reason;
        MovieReviewDAL.Update(hideTarget, conn, tx);
        AuditLogDAL.Insert(new AuditLog
        {
            UserId = _managerId, Action = AuditAction.ReviewHidden, EntityType = "MovieReviews", EntityId = hideTarget.Id.ToString(),
            Detail = $"Ẩn đánh giá 1 sao của phim #{hideTarget.MovieId}: {reason}", CreatedAt = hiddenAt,
        }, conn, tx);
    }
}
