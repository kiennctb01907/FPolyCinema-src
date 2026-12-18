namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng MinimumWages: lương tối thiểu của một vùng từ một ngày hiệu lực (SPEC 3.18-04).</summary>
public class MinimumWage
{
    public int Id { get; set; }
    public string Region { get; set; } = string.Empty;
    public DateTime EffectiveDate { get; set; }
    public long MonthlyAmount { get; set; }
    public long HourlyAmount { get; set; }
    public string? Note { get; set; }
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
