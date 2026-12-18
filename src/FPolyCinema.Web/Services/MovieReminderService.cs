using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Nhắc phim sắp chiếu (SPEC 3.15-11): khách bật hoặc tắt nhắc; dịch vụ nền gọi SendDue để gửi Notifications và email một lần
/// cho mỗi đăng ký khi phim có suất mở bán (MovieReminders.NotifiedAt).
/// </summary>
public class MovieReminderService
{
    private readonly IClock _clock;
    private readonly IEmailSender _email;
    private readonly ILogger<MovieReminderService> _logger;

    public MovieReminderService(IClock clock, IEmailSender email, ILogger<MovieReminderService> logger)
    {
        _clock = clock;
        _email = email;
        _logger = logger;
    }

    public bool IsReminded(int userId, int movieId) => MovieReminderDAL.Find(userId, movieId) is { NotifiedAt: null };

    /// <summary>Bật nhắc nếu chưa bật, tắt nếu đang bật; trả trạng thái mới. Phim không còn hoạt động thì không bật được.</summary>
    public bool Toggle(int userId, int movieId)
    {
        var movie = MovieDAL.GetById(movieId);
        if (movie == null || !movie.Active) throw CategoryService.NotFound("Không tìm thấy phim.");
        return DBUtil.InTransaction((conn, tx) =>
        {
            var existing = MovieReminderDAL.Find(userId, movieId, conn, tx);
            if (existing != null && existing.NotifiedAt == null)
            {
                MovieReminderDAL.Delete(existing.Id, conn, tx);
                return false;
            }
            if (existing != null) MovieReminderDAL.Delete(existing.Id, conn, tx); // đã nhắc lần trước: đăng ký lại từ đầu
            MovieReminderDAL.Insert(new MovieReminder { UserId = userId, MovieId = movieId, CreatedAt = _clock.Now }, conn, tx);
            return true;
        });
    }

    /// <summary>Gửi các nhắc đã tới lúc; trả số nhắc đã gửi.</summary>
    public int SendDue()
    {
        var now = _clock.Now;
        int sent = 0;
        foreach (var (r, title, email, name, firstShow) in MovieReminderDAL.DueReminders(now))
        {
            bool marked = DBUtil.InTransaction((conn, tx) =>
            {
                if (MovieReminderDAL.MarkNotified(r.Id, now, conn, tx) != 1) return false;
                NotificationDAL.Insert(new Notification
                {
                    UserId = r.UserId, Title = $"{title} đã mở bán vé",
                    Body = $"Phim {title} bạn đăng ký nhắc đã có suất chiếu, sớm nhất lúc {Fmt.DateTime(firstShow)}. Đặt vé ngay để chọn chỗ đẹp.",
                    Link = $"/movies/{r.MovieId}#lich-chieu", CreatedAt = now,
                }, conn, tx);
                return true;
            });
            if (!marked) continue;
            sent++;
            try
            {
                _email.Send(email, $"{title} đã mở bán vé – FPoly Cinema",
                    $"Xin chào {name},\n\nPhim {title} bạn đăng ký nhắc đã mở bán vé, suất sớm nhất lúc {Fmt.DateTime(firstShow)}.\n" +
                    $"Xem lịch chiếu và đặt vé trên website FPoly Cinema: /movies/{r.MovieId}\n\nBạn nhận thư này vì đã bấm \"Nhắc tôi\" ở trang phim. FPoly Cinema");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không gửi được email nhắc phim {MovieId} cho người dùng {UserId}.", r.MovieId, r.UserId);
            }
        }
        return sent;
    }
}
