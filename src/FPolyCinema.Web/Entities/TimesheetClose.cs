namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng TimesheetCloses: một lần chốt bảng công tháng của rạp, và lần mở lại nếu có (SPEC 3.21-07, 3.21-08).</summary>
public class TimesheetClose
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    /// <summary>Ngày 1 của tháng.</summary>
    public DateTime Month { get; set; }
    public int ClosedBy { get; set; }
    public DateTime ClosedAt { get; set; }
    public int? ReopenedBy { get; set; }
    public DateTime? ReopenedAt { get; set; }
    public string? ReopenReason { get; set; }
}
