using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.ViewModels;

/// <summary>Một dòng bảng xếp hạng (UI C12-03): hạng, phim, số chính bên phải, độ dài thanh so với phim đứng đầu (0–100).</summary>
public sealed record BoxOfficeRankVm(int Rank, BoxOfficeMovieRow Movie, string MainValue, int BarPercent);

/// <summary>Một thẻ số tổng (UI C12-03): nhãn, giá trị, chuỗi thay đổi ("▲ 12,5%", "▼ 3%", "0%", "Mới") và hướng (1 tăng, -1 giảm, 0).</summary>
public sealed record BoxOfficeTotalVm(string Label, string Value, string Change, int Direction);

/// <summary>Trang xếp hạng phòng vé C12 (SPEC 3.23-25..29).</summary>
public class BoxOfficeVm
{
    public BoxOfficeHero? Hero { get; set; }
    public string? HeroScore { get; set; }
    public List<DateTime> Days { get; set; } = new();
    public DateTime Today { get; set; }
    public DateTime Day { get; set; }
    public string By { get; set; } = Domain.Rules.BoxOfficeRules.ByTickets;
    public int? CinemaId { get; set; }
    public List<Cinema> Cinemas { get; set; } = new();
    public bool ShowRevenue { get; set; }
    public bool ShowAll { get; set; }
    public List<BoxOfficeTotalVm> Totals { get; set; } = new();
    public List<BoxOfficeRankVm> Ranking { get; set; } = new();
    public int RankingTotal { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<BoxOfficeMovieRow> Cumulative { get; set; } = new();
    public int CumulativeTickets { get; set; }

    /// <summary>Đường dẫn giữ các tham số đang chọn, đổi một vài tham số.</summary>
    public string Url(DateTime? day = null, string? by = null, bool? all = null)
    {
        var d = day ?? Day;
        var q = new List<string> { "date=" + d.ToString("yyyy-MM-dd"), "by=" + (by ?? By) };
        if (CinemaId is int c) q.Add("cinema=" + c);
        if (all ?? ShowAll) q.Add("all=1");
        return "/box-office?" + string.Join("&", q) + "#bang-xep-hang";
    }
}
