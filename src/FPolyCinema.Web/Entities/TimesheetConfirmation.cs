namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng TimesheetConfirmations: nhân viên xác nhận bảng công một tháng, kèm số liệu lúc xác nhận (SPEC 3.21-06).</summary>
public class TimesheetConfirmation
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int CinemaId { get; set; }
    /// <summary>Ngày 1 của tháng.</summary>
    public DateTime Month { get; set; }
    public int PaidMinutes { get; set; }
    public int NightMinutes { get; set; }
    public DateTime ConfirmedAt { get; set; }
}
