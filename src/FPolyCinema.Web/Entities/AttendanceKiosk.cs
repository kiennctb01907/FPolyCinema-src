namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng AttendanceKiosks: một máy chấm công đã đăng ký (SPEC 3.20-01).</summary>
public class AttendanceKiosk
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? RevokedBy { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime? LastSeenAt { get; set; }

    /// <summary>Điện thoại cá nhân của nhân viên này (SPEC 3.25-02); null là máy của rạp.</summary>
    public int? OwnerUserId { get; set; }
    public int? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public bool IsPhone => OwnerUserId != null;
}
