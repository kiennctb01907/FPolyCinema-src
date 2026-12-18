namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng EmploymentContracts: một bản hồ sơ lao động có ngày hiệu lực (SPEC 3.18-01..03).</summary>
public class EmploymentContract
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string ContractType { get; set; } = string.Empty;
    public bool PartTimeWork { get; set; }
    public string WageType { get; set; } = string.Empty;
    public long BaseRate { get; set; }
    public decimal NormalDailyHours { get; set; }
    public int? WeeklyRestDay { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public DateTime EffectiveDate { get; set; }
    public string? Note { get; set; }
    /// <summary>Số người phụ thuộc đã đăng ký giảm trừ (SPEC 3.26-02).</summary>
    public int Dependents { get; set; }
    /// <summary>Có cam kết thu nhập chưa đến mức chịu thuế (chỉ SHORT_TERM, PROBATION).</summary>
    public bool TaxCommitment { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
