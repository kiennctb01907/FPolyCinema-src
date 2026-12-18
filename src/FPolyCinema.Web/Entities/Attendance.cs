namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng Attendances: một lượt chấm công vào ca, ra ca (SPEC 3.17-06..10). Giờ bấm gốc không đổi; giờ sửa ghi ở AdjustedInAt, AdjustedOutAt.</summary>
public class Attendance
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int CinemaId { get; set; }
    public int? WorkShiftId { get; set; }
    public DateTime ClockInAt { get; set; }
    public DateTime? ClockOutAt { get; set; }
    public string Source { get; set; } = string.Empty;
    public DateTime? AdjustedInAt { get; set; }
    public DateTime? AdjustedOutAt { get; set; }
    public string? AdjustReason { get; set; }
    public int? AdjustedBy { get; set; }
    public DateTime? AdjustedAt { get; set; }
    /// <summary>Lúc hệ thống đánh dấu quên ra ca (SPEC 3.17-20): lượt không còn mở, không tính công cho tới khi quản lý điền giờ ra.</summary>
    public DateTime? MissedOutAt { get; set; }
    /// <summary>Số phút làm thêm (ở lại sau ca, hoặc lượt ngoài lịch) quản lý duyệt cho tính công; null là chưa duyệt (SPEC 3.21-02).</summary>
    public int? ExtraApprovedMinutes { get; set; }
    public int? ExtraApprovedBy { get; set; }
    public DateTime? ExtraApprovedAt { get; set; }
}
