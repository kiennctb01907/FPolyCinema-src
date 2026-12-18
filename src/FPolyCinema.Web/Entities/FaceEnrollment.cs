namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng FaceEnrollments: mẫu khuôn mặt đã mã hóa của một nhân viên (SPEC 3.20-02..04).</summary>
public class FaceEnrollment
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int CinemaId { get; set; }
    public int? KioskId { get; set; }
    public int WitnessedBy { get; set; }
    public string ConsentVersion { get; set; } = string.Empty;
    public DateTime ConsentedAt { get; set; }
    public byte[] Templates { get; set; } = Array.Empty<byte>();
    public int TemplateCount { get; set; }
    public string Model { get; set; } = string.Empty;
    public byte[]? ReferencePhoto { get; set; }
    public DateTime CreatedAt { get; set; }
}
