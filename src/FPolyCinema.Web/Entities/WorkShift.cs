namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng WorkShifts: một ca trong lịch làm việc (SPEC 3.17-01).</summary>
public class WorkShift
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public int UserId { get; set; }
    public string Position { get; set; } = string.Empty;
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public string? Note { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Đồng ý làm thêm (SPEC 3.24-01, 3.24-02): rỗng là ca không có giờ làm thêm.</summary>
    public string? OvertimeConsent { get; set; }
    public int? OvertimeMinutes { get; set; }
    public string? OvertimeReasons { get; set; }
    public DateTime? OvertimeConsentAt { get; set; }
    public string? OvertimeConsentNote { get; set; }
}
