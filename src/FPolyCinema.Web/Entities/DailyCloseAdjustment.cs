namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng DailyCloseAdjustments: điều chỉnh sau khi chốt ngày (SPEC 3.16-14).</summary>
public class DailyCloseAdjustment
{
    public int Id { get; set; }
    public int DailyCloseId { get; set; }
    public string Method { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public long Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int CreatedBy { get; set; }
    public int ApprovedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
