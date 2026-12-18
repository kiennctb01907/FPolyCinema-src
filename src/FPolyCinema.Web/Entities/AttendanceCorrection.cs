namespace FPolyCinema.Web.Entities;

/// <summary>
/// Một dòng của bảng AttendanceCorrections: nhân viên đề nghị sửa giờ một lượt chấm công của mình, hoặc báo thiếu lượt cho một ca (SPEC 3.21-04, 3.21-05).
/// AttendanceId rỗng là báo thiếu lượt cho ca WorkShiftId.
/// </summary>
public class AttendanceCorrection
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int CinemaId { get; set; }
    public int? AttendanceId { get; set; }
    public int? WorkShiftId { get; set; }
    public DateTime ClockInAt { get; set; }
    public DateTime ClockOutAt { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}
