using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.ViewModels;

/// <summary>Một phim nổi bật ở hero trang chủ (UI C1-02): ảnh ngang làm nền (không có thì poster làm mờ), poster, tagline, điểm, số hạng bán chạy.</summary>
public sealed record FeaturedMovieVm(int Id, string Title, string AgeRating, string? PosterUrl, string Meta, string? TrailerUrl, string BookUrl,
    string? BackdropUrl = null, string? Tagline = null, string? Score = null, int? Rank = null);

/// <summary>Trang chủ C1: hero, thanh mua vé nhanh, lưới phim đang chiếu và sắp chiếu, combo nổi bật, ưu đãi công khai.</summary>
public class HomeVm
{
    /// <summary>Các phim của hero xoay vòng (UI C1-02): tối đa 5 phim bán chạy nhất đang chiếu.</summary>
    public List<FeaturedMovieVm> Slides { get; set; } = new();
    public FeaturedMovieVm? Featured => Slides.FirstOrDefault();
    public List<MovieCardVm> NowShowing { get; set; } = new();
    public List<MovieCardVm> ComingSoon { get; set; } = new();
    public List<FoodCardVm> Combos { get; set; } = new();
    public List<Voucher> Promos { get; set; } = new();
    public List<Cinema> Cinemas { get; set; } = new();
    public int? CinemaId { get; set; }
    public string Tab { get; set; } = "now";
    /// <summary>Cách sắp tab "Đang chiếu" (SPEC 3.23-30).</summary>
    public string Sort { get; set; } = Domain.Rules.BoxOfficeRules.SortHot;
}

/// <summary>Một chip giờ của lịch chiếu (UI C2): giờ, số ghế còn, hết vé, suất muộn (icon mặt trăng kèm lưu ý giờ chiếu cho trẻ em).</summary>
public sealed record ShowtimeChipVm(int ShowtimeId, DateTime StartTime, DateTime EndTime, int FreeSeats, bool SoldOut, string? LateNotice, string Url, int TotalSeats = 0);

/// <summary>Nhóm suất theo "2D · Phụ đề".</summary>
public sealed record FormatGroupVm(string Label, List<ShowtimeChipVm> Showtimes);

/// <summary>Nhóm suất theo rạp (C2) hoặc theo phim (trang lịch chiếu).</summary>
/// CinemaId: nhóm theo rạp (trang chi tiết phim) để trình duyệt sắp theo khoảng cách; Cinemas: các rạp có suất của nhóm theo phim (trang lịch chiếu chung), mỗi rạp một chip để thêm số km (SPEC 3.23-11).
public sealed record ScheduleGroupVm(string Title, string? Subtitle, string? AgeRating, string? PosterUrl, string? Link, List<FormatGroupVm> Formats, string? Score = null,
    int? CinemaId = null, List<(int Id, string Name)>? Cinemas = null);

/// <summary>Bộ lọc lịch chiếu: 7 ngày, định dạng, ngôn ngữ, rạp.</summary>
public class ScheduleFilterVm
{
    public List<DateTime> Days { get; set; } = new();
    public DateTime Date { get; set; }
    public string? Format { get; set; }
    public string? Language { get; set; }
    public int? CinemaId { get; set; }
    public List<string> Formats { get; set; } = new();
    public List<string> Languages { get; set; } = new();
    public List<Cinema> Cinemas { get; set; } = new();
    public string BasePath { get; set; } = "/showtimes";
    public DateTime Today { get; set; }
    /// <summary>Tỉnh/thành có rạp đang hoạt động: bộ chọn mở ra khi không lấy được vị trí (SPEC 3.23-06).</summary>
    public List<City> Cities { get; set; } = new();

    /// <summary>Đường dẫn giữ các bộ lọc khác, đổi một tham số.</summary>
    public string Url(DateTime? date = null, string? format = "\0", string? language = "\0", int? cinemaId = -1)
    {
        var q = new List<string>();
        var d = date ?? Date;
        q.Add("date=" + d.ToString("yyyy-MM-dd"));
        var f = format == "\0" ? Format : format;
        var l = language == "\0" ? Language : language;
        var c = cinemaId == -1 ? CinemaId : cinemaId;
        if (!string.IsNullOrEmpty(f)) q.Add("format=" + Uri.EscapeDataString(f));
        if (!string.IsNullOrEmpty(l)) q.Add("lang=" + Uri.EscapeDataString(l));
        // cinemaId=0 là "Tất cả rạp" (không có thì trang dùng rạp đang chọn ở đầu trang); trang một rạp (/cinemas/{id}) đã có rạp trong đường dẫn
        if (!BasePath.StartsWith("/cinemas/", StringComparison.Ordinal)) q.Add("cinemaId=" + (c ?? 0));
        return BasePath + "?" + string.Join("&", q);
    }
}

/// <summary>Chi tiết phim C2.</summary>
public class MovieDetailVm
{
    public Movie Movie { get; set; } = new();
    public string? DistributorName { get; set; }
    public List<string> Genres { get; set; } = new();
    public List<string> Languages { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public ScheduleFilterVm Filter { get; set; } = new();
    public List<ScheduleGroupVm> Groups { get; set; } = new();
    /// <summary>Phim sắp chiếu chưa có suất mở bán: hiện nút "Nhắc tôi" (SPEC 3.15-11).</summary>
    public bool ComingSoon { get; set; }
    public bool Reminded { get; set; }
    public bool IsCustomer { get; set; }
    public bool LoggedIn { get; set; }
    /// <summary>Khối đánh giá (UI C2-11, C2-12; SPEC 3.22-06).</summary>
    public FPolyCinema.Web.Services.MovieReviewBlock Reviews { get; set; } = new();
    /// <summary>Đạo diễn trước rồi diễn viên, chỉ nghệ sĩ đang hoạt động (SPEC 3.23-16).</summary>
    public List<FPolyCinema.Web.DAL.MovieCastRow> Cast { get; set; } = new();
    /// <summary>Mốc đếm ngược của phim sắp chiếu (SPEC 3.23-23), null khi không hiện khối đếm ngược.</summary>
    public DateTime? CountdownTarget { get; set; }
    /// <summary>Đếm tới suất chiếu sớm (true) hay tới 00:00 ngày khởi chiếu.</summary>
    public bool CountdownToEarlyShow { get; set; }
    /// <summary>Ngày chiếu sớm còn ở tương lai thì hiện ô "Chiếu sớm" (SPEC 3.23-21).</summary>
    public DateTime? EarlyShowDate { get; set; }
    /// <summary>Địa chỉ nhúng trailer YouTube (SPEC 3.23-22); null thì nút trailer mở tab mới.</summary>
    public string? TrailerEmbedUrl { get; set; }
    /// <summary>Nhãn chữ theo điểm (SPEC 3.23-24).</summary>
    public string? RatingLabel { get; set; }
}

/// <summary>Trang lịch chiếu (mọi phim, lọc theo rạp, ngày, định dạng, ngôn ngữ).</summary>
public class ShowtimesVm
{
    public ScheduleFilterVm Filter { get; set; } = new();
    public List<ScheduleGroupVm> Groups { get; set; } = new();
}

/// <summary>Danh sách phim C8: tab đang chiếu, sắp chiếu; tìm theo tên, lọc thể loại, nhãn tuổi, định dạng (SPEC 3.22-03).</summary>
public class MoviesVm
{
    public string Tab { get; set; } = "now";
    public List<MovieCardVm> NowShowing { get; set; } = new();
    public List<MovieCardVm> ComingSoon { get; set; } = new();
    public string? Q { get; set; }
    public string? Genre { get; set; }
    public string? Age { get; set; }
    public string? Format { get; set; }
    /// <summary>Cách sắp tab "Đang chiếu" (SPEC 3.23-30), giữ trên query string cùng bộ lọc.</summary>
    public string Sort { get; set; } = Domain.Rules.BoxOfficeRules.SortHot;
    /// <summary>Thể loại đang hoạt động (mã, tên) cho ô chọn.</summary>
    public List<(string Code, string Name)> Genres { get; set; } = new();
    public List<string> Ages { get; set; } = new();
    public List<string> Formats { get; set; } = new();
    public bool Filtering => Q != null || Genre != null || Age != null || Format != null;

    /// <summary>Đường dẫn giữ các bộ lọc hiện tại, đổi tab hoặc định dạng.</summary>
    public string Url(string? tab = null, string? format = null, bool setFormat = false)
    {
        var q = new List<string> { "tab=" + (tab ?? Tab) };
        var f = setFormat ? format : Format;
        if (Q != null) q.Add("q=" + Uri.EscapeDataString(Q));
        if (Genre != null) q.Add("genre=" + Uri.EscapeDataString(Genre));
        if (Age != null) q.Add("age=" + Uri.EscapeDataString(Age));
        if (f != null) q.Add("format=" + Uri.EscapeDataString(f));
        if (Sort != Domain.Rules.BoxOfficeRules.SortHot) q.Add("sort=" + Sort);
        return "/movies?" + string.Join("&", q);
    }
}

/// <summary>Một rạp trên trang danh sách rạp và đầu trang chi tiết rạp (UI C9-01, C9-02).</summary>
/// City, District, ImageUrl, MapEmbedUrl (null khi rạp chưa có tọa độ), Lat, Lng bổ sung ở Phase 9 (SPEC 3.23-01, 3.23-09, 3.23-10).
public sealed record CinemaCardVm(int Id, string Name, string Address, string? Phone, string OpenHours, List<string> Formats, int RoomCount, int OpenShowtimesToday, string MapUrl,
    string? City = null, string? District = null, string? ImageUrl = null, string? MapEmbedUrl = null, decimal? Lat = null, decimal? Lng = null);

/// <summary>Danh sách rạp C9 (SPEC 3.22-01).</summary>
public class CinemasVm
{
    public List<CinemaCardVm> Cinemas { get; set; } = new();
    /// <summary>Tỉnh/thành có rạp đang hoạt động (bộ chọn, SPEC 3.23-07).</summary>
    public List<City> Cities { get; set; } = new();
    public string? City { get; set; }
    public string? Q { get; set; }
}

/// <summary>Chi tiết rạp C9 (SPEC 3.22-02): thông tin, phòng, lịch chiếu 7 ngày gom theo phim.</summary>
public class CinemaDetailVm
{
    public CinemaCardVm Cinema { get; set; } = null!;
    public List<FPolyCinema.Web.DAL.CinemaRoomRow> Rooms { get; set; } = new();
    public ScheduleFilterVm Filter { get; set; } = new();
    public List<ScheduleGroupVm> Groups { get; set; } = new();
}

/// <summary>Thực đơn bắp nước theo rạp đang chọn.</summary>
public class MenuVm
{
    public List<Category> Categories { get; set; } = new();
    public List<(FoodCardVm Card, int CategoryId, string? Description)> Items { get; set; } = new();
    public string CinemaName { get; set; } = string.Empty;
    public int? CategoryId { get; set; }
}

/// <summary>Đặt vé C3: suất, sơ đồ ghế, món, giỏ, ô xác nhận, thông tin ví và điểm của khách.</summary>
public class BookingVm
{
    public ShowtimeInfo Info { get; set; } = null!;
    public string CinemaName { get; set; } = string.Empty;
    public SeatMapVm SeatMap { get; set; } = new();
    /// <summary>Loại ghế có trong phòng cho hộp thoại "Chi tiết loại ghế" (SPEC 3.23-32).</summary>
    public List<SeatTypeCardVm> SeatTypes { get; set; } = new();
    public Cart? Cart { get; set; }
    public bool LoggedIn { get; set; }
    public bool IsCustomer { get; set; }
    public List<FoodCardVm> Drinks { get; set; } = new();
    public List<OnlineConfirmation> Confirmations { get; set; } = new();
    public string? CurfewNotice { get; set; }
    public long WalletBalance { get; set; }
    public int LoyaltyPoints { get; set; }
    public long PointValueVnd { get; set; }
    public string Persona { get; set; } = "BEST_VIEW_AUDIO";
    public int Quantity { get; set; } = 2;
    public List<CustomerShowtimeRow> OtherTimes { get; set; } = new();
    public bool SalesOpen { get; set; }
    /// <summary>Tài khoản chưa đủ tuổi xem phim theo ngày sinh (SPEC 3.1-04): câu báo hiện ngay đầu trang; null nếu được đặt.</summary>
    public string? UnderAgeMessage { get; set; }
    /// <summary>Được chọn ghế và thanh toán: suất còn mở bán online và tài khoản đủ tuổi.</summary>
    public bool CanBook => SalesOpen && UnderAgeMessage == null;
    public int GoodClusterScore { get; set; }
    /// <summary>Số phút giữ ghế (CinemaRules.SeatHoldMinutes) cho câu hướng dẫn và hộp hết giờ.</summary>
    public int SeatHoldMinutes { get; set; }

    /// <summary>Số ghế tối đa của một đơn online (CinemaRules.MaxSeatsPerOnlineBill).</summary>
    public int MaxSeats { get; set; }
    public string ReturnUrl => $"/booking/{Info.Showtime.Id}";
}

/// <summary>Màn hình QR chờ thanh toán (UI C3-13).</summary>
public class PayVm
{
    public Bill Bill { get; set; } = new();
    public ShowtimeInfo? Info { get; set; }
    public string QrDataUri { get; set; } = string.Empty;
    public string SimUrl { get; set; } = string.Empty;
    public DateTime? ExpiresAt { get; set; }
}

/// <summary>Trang mô phỏng cổng thanh toán (/payment-sim/pay).</summary>
public class PaymentSimVm
{
    public Bill? Bill { get; set; }
    public string QrDataUri { get; set; } = string.Empty;
    public string SuccessPayload { get; set; } = string.Empty;
    public string SuccessSignature { get; set; } = string.Empty;
    public string FailPayload { get; set; } = string.Empty;
    public string FailSignature { get; set; } = string.Empty;
    public string? ReturnUrl { get; set; }
}

/// <summary>Vé điện tử C4.</summary>
public class TicketPageVm
{
    public Bill Bill { get; set; } = new();
    public ShowtimeInfo? Info { get; set; }
    public string CinemaName { get; set; } = string.Empty;
    public List<TicketRow> Tickets { get; set; } = new();
    public List<BillLineRow> Lines { get; set; } = new();
    public SelfCancelCheck? Cancel { get; set; }
    public int MaxPerMonth { get; set; }
    public int MinMinutesBeforeStart { get; set; }
    public long Paid { get; set; }
    /// <summary>Các khoản đã hoàn theo phương thức (tự hủy vào ví, hủy suất, quầy hủy hóa đơn…).</summary>
    public List<(string Method, long Amount)> Refunds { get; set; } = new();
    public DateTime Now { get; set; }
    public int ImHereWindowMinutes { get; set; }

    /// <summary>Nút "Tôi đã tới rạp" hiện được không: bắp nước chờ nhận và đang trong khung giờ cho phép.</summary>
    public bool CanImHere => Bill.FnbStatus == Domain.Constants.FnbStatus.PendingPickup && Info != null
        && KdsRules.InImHereWindow(Info.Showtime.StartTime, Info.Showtime.EndTime, Now, ImHereWindowMinutes);
}

/// <summary>Một tháng trong phần "Đã xem và đã hủy" của tab Vé của tôi (UI C5-06), kèm dữ liệu cho nút đánh giá (UI C5-05).</summary>
public sealed record AccountMonthVm(DateTime Month, List<CustomerBillRow> Bills, IReadOnlyDictionary<int, int> WatchedBills, IReadOnlySet<int> ReviewedMovies);

/// <summary>Tài khoản C5.</summary>
public class AccountVm
{
    public User User { get; set; } = new();
    public string Tab { get; set; } = "tickets";
    public TierProgress Progress { get; set; } = null!;
    public string MemberQr { get; set; } = string.Empty;
    /// <summary>Mã xác nhận 6 số cho thu ngân khi trả bằng ví hoặc đổi điểm tại quầy và số giây tới lúc đổi mã (BUG-087).</summary>
    public (string Code, int SecondsLeft) PayCode { get; set; }
    public List<CustomerBillRow> Upcoming { get; set; } = new();
    public List<CustomerBillRow> Past { get; set; } = new();
    public List<WalletTransaction> Wallet { get; set; } = new();
    public List<PointTransaction> Points { get; set; } = new();
    public List<Voucher> Vouchers { get; set; } = new();
    public List<Notification> Notifications { get; set; } = new();
    public int Unread { get; set; }
    /// <summary>Quy đổi điểm theo cấu hình CinemaRules (PointValueVnd, MaxPointsRedeemPercent).</summary>
    public long PointValueVnd { get; set; }
    public int MaxPointsRedeemPercent { get; set; }
    public ProfileVm Profile { get; set; } = new();
    public DateTime Now { get; set; }
    /// <summary>Hóa đơn đã xem (có vé đã soát vào phòng) theo Id kèm phim, và các phim đã đánh giá: nút "Đánh giá phim" / "Sửa đánh giá" (UI C5-05).</summary>
    public Dictionary<int, int> WatchedBills { get; set; } = new();
    public HashSet<int> ReviewedMovies { get; set; } = new();

    /// <summary>Số đơn mới nhất hiện sẵn ở phần "Đã xem và đã hủy" (UI C5-06); các đơn cũ hơn nằm trong khối thu gọn "Xem vé cũ hơn".</summary>
    public const int OpenBills = 6;

    /// <summary>Các đơn hiện sẵn, nhóm theo tháng của suất chiếu (đơn chỉ có bắp nước theo ngày tạo), tháng mới nhất trước (UI C5-06).</summary>
    public List<(DateTime Month, List<CustomerBillRow> Bills)> PastOpen => ByMonth(Past.Take(OpenBills));

    /// <summary>Các đơn cũ hơn trong khối thu gọn, cũng nhóm theo tháng.</summary>
    public List<(DateTime Month, List<CustomerBillRow> Bills)> PastOlder => ByMonth(Past.Skip(OpenBills));

    private static List<(DateTime Month, List<CustomerBillRow> Bills)> ByMonth(IEnumerable<CustomerBillRow> bills) => bills
        .GroupBy(b => { var d = b.StartTime ?? b.CreatedAt; return new DateTime(d.Year, d.Month, 1); })
        .OrderByDescending(g => g.Key).Select(g => (g.Key, g.ToList())).ToList();

    /// <summary>Số suất đã xem (có vé đã soát vào phòng) và tổng số vé của các suất đó, cho dòng tóm tắt (UI C5-06).</summary>
    public (int Shows, int Tickets) WatchedStats => (WatchedBills.Count, Past.Where(b => WatchedBills.ContainsKey(b.Id)).Sum(b => b.TicketCount));
}

/// <summary>Một rạp đã sắp theo vị trí của khách (SPEC 3.23-08): khoảng cách (km) và chữ đã định dạng, null khi không hiện số km; Nearest là rạp đầu tiên có số km.</summary>
public sealed record NearbyCinemaVm(int Id, string Name, double? Km, string? Distance, bool Nearest);
