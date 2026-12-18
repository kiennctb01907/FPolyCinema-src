namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng AttendanceBreaks: một lần nghỉ giữa giờ của lượt chấm công (SPEC 3.24-05, 3.24-08). EndAt rỗng là đang nghỉ.</summary>
public class AttendanceBreak
{
    public int Id { get; set; }
    public int AttendanceId { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public string Source { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
