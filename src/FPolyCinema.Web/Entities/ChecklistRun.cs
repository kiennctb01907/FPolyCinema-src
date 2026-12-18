namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng ChecklistRuns: một lượt kiểm tra mở hoặc đóng rạp trong ngày vận hành (SPEC 3.17-13).</summary>
public class ChecklistRun
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public DateTime BusinessDate { get; set; }
    public int StartedBy { get; set; }
    public DateTime StartedAt { get; set; }
    public int? CompletedBy { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Note { get; set; }
}
