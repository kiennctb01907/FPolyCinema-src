using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>
/// Xếp hạng phòng vé C12 (SPEC 3.23-25..29, UI C12): khách vãng lai xem được. Tham số: date (một trong 7 ngày vận hành gần nhất),
/// by (tickets, showtimes, revenue khi được bật), cinema (mặc định mọi rạp), all=1 để xem đủ danh sách. Tham số lạ bị bỏ qua.
/// </summary>
[AllowAnonymous]
public class BoxOfficeController : AppControllerBase
{
    private readonly BoxOfficeService _service;

    public BoxOfficeController(BoxOfficeService service) => _service = service;

    [HttpGet("/box-office")]
    public IActionResult Index(DateTime? date, string? by, int? cinema, int? all)
    {
        var days = _service.LastSevenDays();
        var today = days[^1];
        var day = date is DateTime d && days.Contains(d.Date) ? d.Date : today;
        by = by == BoxOfficeRules.ByShowtimes || (by == BoxOfficeRules.ByRevenue && _service.ShowRevenue) ? by : BoxOfficeRules.ByTickets;
        var cinemas = CinemaDAL.GetActive();
        int? cinemaId = cinema is int c && cinemas.Any(x => x.Id == c) ? c : null;

        var data = _service.Day(day, cinemaId);
        var ranked = _service.Ranked(data, by);
        long Value(BoxOfficeMovieRow r) => by == BoxOfficeRules.ByShowtimes ? r.Showtimes : by == BoxOfficeRules.ByRevenue ? r.Revenue : r.Tickets;
        string Show(BoxOfficeMovieRow r) => by == BoxOfficeRules.ByShowtimes ? $"{Fmt.Number(r.Showtimes)} suất" : by == BoxOfficeRules.ByRevenue ? BoxOfficeRules.ShortMoney(r.Revenue) : $"{Fmt.Number(r.Tickets)} vé";
        var max = ranked.Count == 0 ? 0 : Value(ranked[0]);
        var showAll = all == 1;
        var cumulative = _service.Cumulative(cinemaId);
        var hero = _service.Hero(cinemaId);
        var vm = new BoxOfficeVm
        {
            Hero = hero,
            HeroScore = hero == null ? null : CustomerCatalogPages.ScoreOf(MovieReviewService.Scores(), hero.Movie.MovieId),
            Days = days, Today = today, Day = day, By = by, CinemaId = cinemaId, Cinemas = cinemas, ShowRevenue = _service.ShowRevenue, ShowAll = showAll,
            Totals = Totals(data),
            Ranking = ranked.Take(showAll ? ranked.Count : 10)
                .Select((r, i) => new BoxOfficeRankVm(i + 1, r, Show(r), max <= 0 ? 0 : (int)Math.Round(Value(r) * 100.0 / max))).ToList(),
            RankingTotal = ranked.Count,
            UpdatedAt = data.UpdatedAt,
            Cumulative = cumulative,
            CumulativeTickets = cumulative.Sum(r => r.Tickets),
        };
        return View("~/Views/BoxOffice/Index.cshtml", vm);
    }

    /// <summary>Ba số tổng của ngày (vé, suất, doanh thu khi được bật) kèm phần trăm so với ngày trước (SPEC 3.23-27).</summary>
    private static List<BoxOfficeTotalVm> Totals(BoxOfficeDay d)
    {
        BoxOfficeTotalVm Make(string label, string value, long cur, long prev)
        {
            var pct = BoxOfficeRules.PercentChange(cur, prev);
            return new BoxOfficeTotalVm(label, value, BoxOfficeRules.FormatChange(pct), pct is null ? 0 : Math.Sign(pct.Value));
        }
        var list = new List<BoxOfficeTotalVm>
        {
            Make("Vé bán ra", Fmt.Number(d.Tickets), d.Tickets, d.PrevTickets),
            Make("Suất chiếu", Fmt.Number(d.Showtimes), d.Showtimes, d.PrevShowtimes),
        };
        if (d.Revenue is long rev) list.Add(Make("Doanh thu vé", BoxOfficeRules.ShortMoney(rev), rev, d.PrevRevenue ?? 0));
        return list;
    }
}
