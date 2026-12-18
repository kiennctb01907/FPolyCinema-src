namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng FacePunches: một lần chấm công tại máy bằng khuôn mặt hoặc lượt chờ duyệt (SPEC 3.20-05..08).</summary>
public class FacePunch
{
    public int Id { get; set; }
    public int KioskId { get; set; }
    public int CinemaId { get; set; }
    public int UserId { get; set; }
    public DateTime AttemptAt { get; set; }
    public string? Direction { get; set; }
    public string Result { get; set; } = string.Empty;
    public decimal? Score { get; set; }
    public decimal? AntiSpoof { get; set; }
    public decimal? Liveness { get; set; }
    public int? AttendanceId { get; set; }
    public byte[]? Photo { get; set; }
    public DateTime? PhotoPurgedAt { get; set; }
    public int? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }

    /// <summary>Lần chấm lưu trên máy khi mất mạng rồi gửi bù (SPEC 3.25-08, 3.25-09); ClientAt là giờ của máy lúc chấm.</summary>
    public bool Offline { get; set; }
    public string? ClientPunchId { get; set; }
    public DateTime? ClientAt { get; set; }
}
