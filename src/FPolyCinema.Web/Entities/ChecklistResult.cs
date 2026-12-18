namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng ChecklistResults: kết quả kiểm một mục; kiểm lại thì thêm dòng mới (SPEC 3.17-13).</summary>
public class ChecklistResult
{
    public int Id { get; set; }
    public int RunId { get; set; }
    public int ItemId { get; set; }
    public int? AuditoriumId { get; set; }
    public bool Passed { get; set; }
    public decimal? Value { get; set; }
    public string? Note { get; set; }
    public int RecordedBy { get; set; }
    public DateTime RecordedAt { get; set; }
}
