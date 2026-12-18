using FPolyCinema.Web.Controllers;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của SPEC 3.23 (Phase 9): khoảng cách, thứ tự rạp, hiển thị phim, xếp hạng phòng vé, vùng trung tâm, nghệ sĩ.</summary>
public class DiscoveryRulesTests
{
    private static readonly GeoPoint HaNoi = new(21.0278, 105.8342);
    private static readonly GeoPoint Hcm = new(10.8231, 106.6297);

    [Fact]
    public void Geo_SamePoint_IsZero() => Assert.Equal(0, GeoDistance.Km(HaNoi, HaNoi), 6);

    [Fact]
    public void Geo_HaNoiToHcm_Between1130And1150()
    {
        var km = GeoDistance.Km(HaNoi, Hcm);
        Assert.InRange(km, 1130, 1150);
    }

    [Fact]
    public void Geo_Symmetric() => Assert.Equal(GeoDistance.Km(HaNoi, Hcm), GeoDistance.Km(Hcm, HaNoi), 9);

    [Fact]
    public void Geo_Parse_ValidatesRangeAndPair()
    {
        Assert.NotNull(GeoDistance.Parse(21.03, 105.84));
        Assert.Null(GeoDistance.Parse(91, 105));
        Assert.Null(GeoDistance.Parse(-91, 105));
        Assert.Null(GeoDistance.Parse(21, 181));
        Assert.Null(GeoDistance.Parse(21, null));
        Assert.Null(GeoDistance.Parse(null, 105));
        Assert.Null(GeoDistance.Parse(double.NaN, 105));
    }

    [Theory]
    [InlineData(0.8504, "850 m")]
    [InlineData(0.004, "0 m")]
    [InlineData(0.996, "1,0 km")]
    [InlineData(2.34, "2,3 km")]
    [InlineData(99.94, "99,9 km")]
    [InlineData(1140.4, "1.140 km")]
    [InlineData(100, "100 km")]
    public void Geo_Format_ThreeRanges(double km, string expected) => Assert.Equal(expected, GeoDistance.Format(km));

    [Fact]
    public void Proximity_WithUser_SortsByDistance_NoCoordsLast()
    {
        var places = new[]
        {
            new CinemaPlace(1, "A Hà Nội", HaNoi),
            new CinemaPlace(2, "B Chưa có tọa độ", null),
            new CinemaPlace(3, "C TP.HCM", Hcm),
            new CinemaPlace(4, "D Đà Nẵng", new GeoPoint(16.0544, 108.2022)),
        };
        var order = CinemaProximity.Order(places, Hcm, null);
        Assert.Equal(new[] { 3, 4, 1, 2 }, order.Select(o => o.Id));
        Assert.NotNull(order[0].DistanceKm);
        Assert.Null(order[3].DistanceKm);
    }

    [Fact]
    public void Proximity_CityCenterOnly_SortsWithoutKm()
    {
        var places = new[] { new CinemaPlace(1, "A", HaNoi), new CinemaPlace(2, "B", Hcm) };
        var order = CinemaProximity.Order(places, null, Hcm);
        Assert.Equal(new[] { 2, 1 }, order.Select(o => o.Id));
        Assert.All(order, o => Assert.Null(o.DistanceKm));
    }

    [Fact]
    public void Proximity_NoLocation_SortsByName()
    {
        var places = new[] { new CinemaPlace(1, "Rạp Gò Vấp", Hcm), new CinemaPlace(2, "Rạp Cầu Giấy", HaNoi), new CinemaPlace(3, "Rạp Bình Thạnh", null) };
        var order = CinemaProximity.Order(places, null, null);
        Assert.Equal(new[] { 2, 1, 3 }, order.Select(o => o.Id));
    }

    [Theory]
    [InlineData(123, "2 giờ 3 phút")]
    [InlineData(120, "2 giờ")]
    [InlineData(45, "45 phút")]
    [InlineData(60, "1 giờ")]
    public void Movie_Duration(int minutes, string expected) => Assert.Equal(expected, MovieDisplayRules.Duration(minutes));

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://youtube.com/watch?feature=share&v=aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://youtu.be/aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://www.youtube.com/embed/aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://vimeo.com/12345", null)]
    [InlineData("https://www.youtube.com/watch?v=short", null)]
    [InlineData("không phải liên kết", null)]
    [InlineData(null, null)]
    public void Movie_YouTubeVideoId(string? url, string? expected) => Assert.Equal(expected, MovieDisplayRules.YouTubeVideoId(url));

    [Fact]
    public void Movie_TrailerEmbedUrl_UsesNoCookie()
    {
        Assert.Equal("https://www.youtube-nocookie.com/embed/aqz-KE-bpKQ?autoplay=1", MovieDisplayRules.TrailerEmbedUrl("https://youtu.be/aqz-KE-bpKQ"));
        Assert.Null(MovieDisplayRules.TrailerEmbedUrl("https://example.com/trailer.mp4"));
    }

    [Fact]
    public void Movie_CountdownTarget_EarlyShowFirst_PastIsNull()
    {
        var now = new DateTime(2026, 12, 9, 10, 0, 0);
        Assert.Equal(new DateTime(2026, 12, 21), MovieDisplayRules.CountdownTarget(new DateTime(2026, 12, 21), null, now));
        Assert.Equal(new DateTime(2026, 12, 17, 19, 0, 0), MovieDisplayRules.CountdownTarget(new DateTime(2026, 12, 21), new DateTime(2026, 12, 17, 19, 0, 0), now));
        Assert.Null(MovieDisplayRules.CountdownTarget(new DateTime(2026, 12, 1), null, now));
    }

    [Fact]
    public void Movie_LongDate() => Assert.Equal("Thứ Sáu, 11 tháng 12", MovieDisplayRules.LongDate(new DateTime(2026, 12, 11)));

    [Theory]
    [InlineData(4.5, 5, "Siêu phẩm")]
    [InlineData(4.49, 5, "Rất đáng xem")]
    [InlineData(4.0, 9, "Rất đáng xem")]
    [InlineData(3.99, 9, "Đáng xem")]
    [InlineData(3.0, 5, "Đáng xem")]
    [InlineData(2.99, 5, null)]
    [InlineData(5.0, 4, null)]
    public void Movie_RatingLabel_Thresholds(double avg, int count, string? expected) =>
        Assert.Equal(expected, MovieDisplayRules.RatingLabel((decimal)avg, count));

    [Fact]
    public void BoxOffice_Rank_TicketsThenFewerShowtimesThenTitle()
    {
        var lines = new[]
        {
            new BoxOfficeLine(1, "Bờ Sông", 50, 6, 0), new BoxOfficeLine(2, "An Nhiên", 50, 4, 0),
            new BoxOfficeLine(3, "Cánh Diều", 80, 9, 0), new BoxOfficeLine(4, "Ánh Sao", 50, 4, 0),
        };
        Assert.Equal(new[] { 3, 2, 4, 1 }, BoxOfficeRules.Rank(lines, BoxOfficeRules.ByTickets).Select(l => l.MovieId));
        Assert.Equal(3, BoxOfficeRules.Rank(lines, BoxOfficeRules.ByShowtimes)[0].MovieId);
    }

    [Fact]
    public void BoxOffice_PercentChange_AndFormat()
    {
        Assert.Null(BoxOfficeRules.PercentChange(10, 0));
        Assert.Equal("Mới", BoxOfficeRules.FormatChange(BoxOfficeRules.PercentChange(10, 0)));
        Assert.Equal("▲ 50%", BoxOfficeRules.FormatChange(BoxOfficeRules.PercentChange(150, 100)));
        Assert.Equal("▼ 25%", BoxOfficeRules.FormatChange(BoxOfficeRules.PercentChange(75, 100)));
        Assert.Equal("0%", BoxOfficeRules.FormatChange(BoxOfficeRules.PercentChange(100, 100)));
    }

    [Fact]
    public void BoxOffice_DayNumber_ReleaseIsDayOne()
    {
        Assert.Equal(1, BoxOfficeRules.DayNumber(new DateTime(2026, 12, 1), new DateTime(2026, 12, 1)));
        Assert.Equal(9, BoxOfficeRules.DayNumber(new DateTime(2026, 12, 1), new DateTime(2026, 12, 9)));
        Assert.Equal(0, BoxOfficeRules.DayNumber(new DateTime(2026, 12, 10), new DateTime(2026, 12, 9)));
    }

    [Theory]
    [InlineData(850_000L, "850.000 ₫")]
    [InlineData(250_000_000L, "250 triệu")]
    [InlineData(12_500_000L, "12,5 triệu")]
    [InlineData(1_470_000_000L, "1,47 tỷ")]
    public void BoxOffice_ShortMoney(long amount, string expected) => Assert.Equal(expected, BoxOfficeRules.ShortMoney(amount));

    [Fact]
    public void CenterZone_8x12_IsSingleCentredRectangle_WithoutRowOne()
    {
        const int rows = 8, cols = 12;
        var seats = Enumerable.Range(1, rows).SelectMany(r => Enumerable.Range(1, cols).Select(c =>
            (r, c, SeatScoring.Score(rows, cols, r, c, SeatType.Standard, SeatPersona.BestViewAudio)))).ToList();
        var zone = CenterZone.Compute(seats, 75);
        Assert.NotNull(zone);
        Assert.True(zone!.RowFrom > 1, "Vùng trung tâm không chứa hàng 1");
        Assert.True(zone.RowTo - zone.RowFrom + 1 < rows, "Vùng trung tâm không phủ hết phòng");
        Assert.True(zone.ColFrom > 1 && zone.ColTo < cols);
        // Đối xứng quanh trục giữa của phòng
        Assert.Equal(cols + 1, zone.ColFrom + zone.ColTo);
    }

    [Fact]
    public void CenterZone_NoSeatAboveThreshold_IsNull() =>
        Assert.Null(CenterZone.Compute(new[] { (1, 1, 10), (2, 2, 20) }, 75));

    [Fact]
    public void Person_Slugify_RemovesAccents()
    {
        Assert.Equal("kha-ngoc-diep", PersonRules.Slugify("Kha Ngọc Diệp"));
        Assert.Equal("dang-van-duc", PersonRules.Slugify("  Đặng Văn Đức! "));
        Assert.Equal("nghe-si", PersonRules.Slugify("!!!"));
    }

    [Fact]
    public void Person_Age_AndBirthdayMonth()
    {
        var today = new DateTime(2026, 12, 9);
        Assert.Equal(28, PersonRules.Age(new DateTime(1997, 12, 10), today));
        Assert.Equal(29, PersonRules.Age(new DateTime(1997, 12, 9), today));
        Assert.Equal(30, PersonRules.AgeThisYear(new DateTime(1996, 12, 20), today));
        Assert.True(PersonRules.BirthdayInMonth(new DateTime(1990, 12, 31), today));
        Assert.False(PersonRules.BirthdayInMonth(null, today));
    }

    [Fact]
    public void Person_CastLimit()
    {
        Assert.Null(PersonRules.CastLimitError(3, 20));
        Assert.NotNull(PersonRules.CastLimitError(4, 1));
        Assert.NotNull(PersonRules.CastLimitError(1, 21));
    }
}

/// <summary>Rạp gần bạn trên CSDL thật đã nạp dữ liệu mẫu (SPEC 3.23-01, 3.23-07, 3.23-08, 3.23-11, 3.23-12).</summary>
[Collection("Database")]
public class DiscoveryCinemaDatabaseTests
{
    private readonly SeededDatabaseFixture _db;

    public DiscoveryCinemaDatabaseTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
    }

    private CustomerCatalogPages Pages() => new(_db.Clock, _db.Rules, new InventoryService(), new DiscoveryOptions());

    [Fact]
    public void Seed_SixActiveCinemasWithCoordinates_InThreeCities_PlusOneWithout()
    {
        var active = CinemaDAL.GetActive();
        var located = active.Where(c => c.HasCoordinates).ToList();
        Assert.True(located.Count >= 6);
        Assert.True(located.Select(c => c.City).Distinct().Count() >= 3);
        Assert.Contains(located, c => c.City == "Hà Nội");
        Assert.Contains(located, c => c.City == "TP. Hồ Chí Minh");
        Assert.All(located, c => { Assert.False(string.IsNullOrEmpty(c.District)); Assert.False(string.IsNullOrEmpty(c.ImageUrl)); });
        Assert.Contains(active, c => !c.HasCoordinates);
        Assert.All(active, c => Assert.False(string.IsNullOrWhiteSpace(c.City)));
        // Hai rạp cũ giữ Id và tên
        Assert.Equal(SeedCatalog.Cinemas[0].Name, CinemaDAL.GetById(1)!.Name);
        Assert.Equal(SeedCatalog.Cinemas[1].Name, CinemaDAL.GetById(2)!.Name);
        // Mỗi rạp mới có 3 phòng và suất chiếu
        Assert.All(active, c => Assert.Equal(3, CinemaDAL.ActiveRooms(c.Id).Count));
        var rows = ShowtimeDAL.ForCustomer(null, null, _db.Clock.Now, _db.Clock.Now.AddDays(7), _db.Clock.Now);
        Assert.All(active, c => Assert.Contains(rows, r => r.CinemaId == c.Id));
        Assert.All(rows, r => Assert.True(r.TotalSeats >= r.FreeSeats && r.TotalSeats > 0));
    }

    [Fact]
    public void Db_ActiveCinemaWithoutCity_Rejected()
    {
        Assert.Throws<SqlException>(() => DBUtil.InTransaction((c, t) =>
        {
            CinemaDAL.Insert(new Cinema { Name = "Rạp thiếu tỉnh " + Guid.NewGuid().ToString("N")[..6], Address = "Địa chỉ", Active = true }, c, t);
            throw new InvalidOperationException("không được tới đây");
        }));
        Assert.Throws<SqlException>(() => DBUtil.InTransaction((c, t) =>
            CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = "Rạp tọa độ lệch " + Guid.NewGuid().ToString("N")[..6], Address = "Địa chỉ", Active = true, Latitude = 21m }, c, t)));
    }

    [Fact]
    public void Cities_OnlyThoseWithActiveCinemas()
    {
        var names = CityDAL.WithActiveCinemas().Select(c => c.Name).ToList();
        Assert.Contains("Hà Nội", names);
        Assert.DoesNotContain("Hải Phòng", names);
    }

    [Fact]
    public void CinemaList_FilterByCityAndAccentlessQuery_SortsByCityCentre()
    {
        var p = Pages();
        var hcm = p.Cinemas("TP. Hồ Chí Minh", null);
        Assert.Equal("TP. Hồ Chí Minh", hcm.City);
        Assert.All(hcm.Cinemas, c => Assert.Equal("TP. Hồ Chí Minh", c.City));
        Assert.False(hcm.Cinemas[^1].Lat.HasValue); // rạp chưa có tọa độ xếp cuối
        var q = p.Cinemas(null, "go vap");
        Assert.Single(q.Cinemas);
        Assert.Contains("Gò Vấp", q.Cinemas[0].Name);
        // Tên tỉnh/thành lạ thì bỏ qua
        Assert.Null(p.Cinemas("Không có", null).City);
        // Không chọn gì: theo tên, rạp chưa có tọa độ cuối
        var all = p.Cinemas(null, null).Cinemas;
        Assert.False(all[^1].Lat.HasValue);
    }

    [Fact]
    public void Nearby_SortsByDistance_NearestFlag_InvalidIgnored()
    {
        var p = Pages();
        var items = p.NearbyCinemas(10.79, 106.66);
        Assert.True(items[0].Nearest);
        Assert.Contains("Gò Vấp", items[0].Name);
        Assert.Equal(items.Where(i => i.Km != null).OrderBy(i => i.Km).Select(i => i.Id), items.Where(i => i.Km != null).Select(i => i.Id));
        Assert.Null(items[^1].Km);
        var bad = p.NearbyCinemas(200, 106.66);
        Assert.All(bad, i => { Assert.Null(i.Km); Assert.False(i.Nearest); });
    }

    [Fact]
    public void Links_DirectionsAndMapUseCoordinates()
    {
        var located = CinemaDAL.GetById(1)!;
        Assert.StartsWith("https://www.google.com/maps/dir/?api=1&destination=21.0381,105.7468", CustomerCatalogPages.MapUrl(located));
        Assert.Equal("https://maps.google.com/maps?q=21.0381,105.7468&z=16&output=embed", CustomerCatalogPages.MapEmbedUrl(located));
        var plain = CinemaDAL.GetActive().First(c => !c.HasCoordinates);
        Assert.StartsWith("https://www.google.com/maps/search/?api=1&query=", CustomerCatalogPages.MapUrl(plain));
        Assert.Null(CustomerCatalogPages.MapEmbedUrl(plain));
    }

    [Fact]
    public void DateStrip_ExtendsToLastPublicShowtime_Min7_MaxConfig()
    {
        var p = Pages();
        var today = PricingCalculator.OperatingDate(_db.Clock.Now);
        int all = p.DayCount(null, null, _db.Clock.Now, today);
        Assert.InRange(all, 7, 14);
        Assert.True(all >= 9, "Suất chiếu sớm ở ngày +8 kéo dải ngày ra ít nhất 9 ngày");
        var small = new CustomerCatalogPages(_db.Clock, _db.Rules, new InventoryService(), new DiscoveryOptions { ScheduleDaysAhead = 7 });
        Assert.Equal(7, small.DayCount(null, null, _db.Clock.Now, today));
    }
}
