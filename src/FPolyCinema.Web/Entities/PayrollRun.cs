namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng PayrollRuns: bảng lương tháng của một rạp (SPEC 3.26-11, 3.26-12).</summary>
public class PayrollRun
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public DateTime Month { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ParametersJson { get; set; }
    public int CalculatedBy { get; set; }
    public DateTime CalculatedAt { get; set; }
    public int? LockedBy { get; set; }
    public DateTime? LockedAt { get; set; }
}
