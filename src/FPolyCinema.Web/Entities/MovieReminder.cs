namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng MovieReminders: khách đăng ký nhắc khi phim sắp chiếu mở bán (SPEC 3.15-11).</summary>
public class MovieReminder
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int MovieId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? NotifiedAt { get; set; }
}
