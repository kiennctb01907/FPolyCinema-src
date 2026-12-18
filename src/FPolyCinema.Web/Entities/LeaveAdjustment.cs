namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng LeaveAdjustments: một lần điều chỉnh phép năm, không sửa, không xóa (SPEC 3.18-10).</summary>
public class LeaveAdjustment
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int Year { get; set; }
    public decimal Days { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
