namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng MobilePunches: một lần bấm thành công trên điện thoại kèm vị trí (SPEC 3.25-04).</summary>
public class MobilePunch
{
    public int Id { get; set; }
    public int AttendanceId { get; set; }
    public int UserId { get; set; }
    public int CinemaId { get; set; }
    public int KioskId { get; set; }
    public string Action { get; set; } = string.Empty;
    public DateTime PunchAt { get; set; }
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public int AccuracyMeters { get; set; }
    public int DistanceMeters { get; set; }
}
