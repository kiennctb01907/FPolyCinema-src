namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng PayrollParameters: tham số lương có ngày hiệu lực (SPEC 3.26-01).</summary>
public class PayrollParameter
{
    public int Id { get; set; }
    public string ParamKey { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTime EffectiveDate { get; set; }
    public string? Note { get; set; }
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
