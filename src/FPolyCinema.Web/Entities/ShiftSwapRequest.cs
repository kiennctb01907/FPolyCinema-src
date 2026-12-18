namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng ShiftSwapRequests: một yêu cầu đổi ca do nhân viên tạo (SPEC 3.19).</summary>
public class ShiftSwapRequest
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public int ShiftId { get; set; }
    public int ShiftUserId { get; set; }
    public DateTime ShiftStartAt { get; set; }
    public DateTime ShiftEndAt { get; set; }
    public int? TargetUserId { get; set; }
    public int? TargetShiftId { get; set; }
    public DateTime? TargetShiftStartAt { get; set; }
    public DateTime? TargetShiftEndAt { get; set; }
    public string? Reason { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool RequesterConsent { get; set; }
    public bool TargetConsent { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RespondedAt { get; set; }
    public int? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}
