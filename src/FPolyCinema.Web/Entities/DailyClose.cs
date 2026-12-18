namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng DailyCloses: ngày sổ đã chốt của một rạp, số liệu cố định (SPEC 3.16-13).</summary>
public class DailyClose
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public DateTime BusinessDate { get; set; }
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodUntil { get; set; }
    public int ShiftCount { get; set; }
    public long OpeningFloatTotal { get; set; }
    public long PaidInTotal { get; set; }
    public long PaidOutTotal { get; set; }
    public long SafeDropTotal { get; set; }
    public long CountedTotal { get; set; }
    public long DiscrepancyTotal { get; set; }
    public long CashWithoutShift { get; set; }
    public string? Note { get; set; }
    public int ClosedBy { get; set; }
    public int ApprovedBy { get; set; }
    public DateTime ClosedAt { get; set; }
}
