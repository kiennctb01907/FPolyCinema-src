namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng CashMovements: phiếu rút tiền, thu, chi tiền mặt trong ca (SPEC 3.16-01..05).</summary>
public class CashMovement
{
    public int Id { get; set; }
    public int PosShiftId { get; set; }
    public string Type { get; set; } = string.Empty;
    public long Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? SealCode { get; set; }
    public int CreatedBy { get; set; }
    public int ConfirmedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? VoidedAt { get; set; }
    public int? VoidedBy { get; set; }
    public int? VoidConfirmedBy { get; set; }
    public string? VoidReason { get; set; }
}
