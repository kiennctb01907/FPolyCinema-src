namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng DailyCloseLines: số liệu một phương thức thanh toán của ngày đã chốt (SPEC 3.16-09).</summary>
public class DailyCloseLine
{
    public int Id { get; set; }
    public int DailyCloseId { get; set; }
    public string Method { get; set; } = string.Empty;
    public int InCount { get; set; }
    public long InAmount { get; set; }
    public int RefundCount { get; set; }
    public long RefundAmount { get; set; }
    public long ExpectedAmount { get; set; }
    public long ActualAmount { get; set; }
}
