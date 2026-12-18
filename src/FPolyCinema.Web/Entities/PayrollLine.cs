namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng PayrollLines: một dòng bảng lương, một người (SPEC 3.26-11).</summary>
public class PayrollLine
{
    public int Id { get; set; }
    public int RunId { get; set; }
    public int UserId { get; set; }
    public long GrossIncome { get; set; }
    public long ExemptIncome { get; set; }
    public long SocialInsurance { get; set; }
    public long HealthInsurance { get; set; }
    public long UnemploymentInsurance { get; set; }
    public long TaxableIncome { get; set; }
    public long IncomeTax { get; set; }
    public long Advance { get; set; }
    public long Damage { get; set; }
    public long Arrears { get; set; }
    public long Recovery { get; set; }
    public long NetPay { get; set; }
    public string DetailJson { get; set; } = string.Empty;
}
