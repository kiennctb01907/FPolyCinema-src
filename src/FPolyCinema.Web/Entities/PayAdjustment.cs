namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng PayAdjustments: khoản điều chỉnh lương: tạm ứng, bồi thường, truy lĩnh, truy thu (SPEC 3.26-08..10).</summary>
public class PayAdjustment
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public int UserId { get; set; }
    public DateTime Month { get; set; }
    public string Kind { get; set; } = string.Empty;
    public long Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? DecisionNo { get; set; }
    public long AppliedAmount { get; set; }
    public int? AppliedRunId { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
