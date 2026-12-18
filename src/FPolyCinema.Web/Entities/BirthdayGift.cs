namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng BirthdayGifts: quà sinh nhật đã tặng, mỗi khách tối đa một dòng mỗi năm (SPEC 3.22-09).</summary>
public class BirthdayGift
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int Year { get; set; }
    public int VoucherId { get; set; }
    public string Tier { get; set; } = string.Empty;
    public DateTime IssuedAt { get; set; }
}
