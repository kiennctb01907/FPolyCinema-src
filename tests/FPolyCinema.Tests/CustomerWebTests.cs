using System.Net;
using System.Text.RegularExpressions;
using FPolyCinema.Web.Controllers;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của SPEC 3.22: đánh giá phim, quà sinh nhật, tìm phim.</summary>
public class CustomerWebRulesTests
{
    [Fact]
    public void Review_Validate_RatingLengthAndLinks()
    {
        Assert.Contains("Rating", ReviewRules.Validate(0, null).Keys);
        Assert.Contains("Rating", ReviewRules.Validate(6, null).Keys);
        Assert.Empty(ReviewRules.Validate(3, null));
        Assert.Empty(ReviewRules.Validate(5, new string('a', ReviewRules.MaxContentLength)));
        Assert.Contains("Content", ReviewRules.Validate(5, new string('a', ReviewRules.MaxContentLength + 1)).Keys);
        Assert.Contains("Content", ReviewRules.Validate(4, "Xem thêm ở www.vidu.vn nhé").Keys);
        Assert.Contains("Content", ReviewRules.Validate(4, "Link HTTPS://vidu.vn").Keys);
    }

    [Fact]
    public void Review_NormalizeContent_TrimsSpacesAndBlankLines()
    {
        Assert.Equal("Phim hay\n\nđáng xem", ReviewRules.NormalizeContent("  Phim   hay \r\n\r\n\r\n\r\n  đáng \t xem  "));
        Assert.Null(ReviewRules.NormalizeContent("   \n  "));
        Assert.Null(ReviewRules.NormalizeContent(null));
    }

    [Fact]
    public void Review_HideReason_5To300Chars()
    {
        Assert.NotNull(ReviewRules.HideReasonError("Spam"));
        Assert.NotNull(ReviewRules.HideReasonError("   "));
        Assert.NotNull(ReviewRules.HideReasonError(new string('x', 301)));
        Assert.Null(ReviewRules.HideReasonError("  Quảng cáo  "));
        Assert.Null(ReviewRules.HideReasonError(new string('x', 300)));
    }

    [Fact]
    public void Review_ShortName_GivenNameAndFamilyInitial()
    {
        Assert.Equal("Hà N.", ReviewRules.ShortName("Nguyễn Thị Hà"));
        Assert.Equal("Nam L.", ReviewRules.ShortName("  Lê   Hoàng Nam "));
        Assert.Equal("Ánh Đ.", ReviewRules.ShortName("đặng ngọc Ánh"));
        Assert.Equal("Hà", ReviewRules.ShortName("Hà"));
        Assert.Equal("Khách hàng", ReviewRules.ShortName(" "));
        Assert.Equal("Khách hàng", ReviewRules.ShortName(null));
    }

    [Fact]
    public void Review_Summarize_AverageOneDecimal_HalfUp_IgnoresOutOfRange()
    {
        var s = ReviewRules.Summarize(new[] { 5, 5, 4, 3, 9, 0 });
        Assert.Equal(4, s.Count);
        Assert.Equal(4.3m, s.Average); // 17 / 4 = 4,25 → 4,3
        Assert.Equal(2, s.ByStars[5]);
        Assert.Equal(50, s.Percent(5));
        Assert.Equal(0, s.Percent(1));
        Assert.Same(ReviewSummary.Empty, ReviewRules.Summarize(Array.Empty<int>()));
        Assert.Equal("4,3", ReviewRules.FormatScore(4.3m));
        Assert.Equal("5,0", ReviewRules.FormatScore(5m));
    }

    [Fact]
    public void Birthday_IsDue_ActiveBirthMonthNotReceived()
    {
        var now = new DateTime(2026, 11, 6, 9, 0, 0);
        Assert.True(BirthdayRules.IsDue(new DateTime(2000, 11, 30), true, false, now));
        Assert.False(BirthdayRules.IsDue(new DateTime(2000, 11, 30), false, false, now)); // tài khoản bị khóa
        Assert.False(BirthdayRules.IsDue(new DateTime(2000, 11, 30), true, true, now));  // đã nhận năm nay
        Assert.False(BirthdayRules.IsDue(new DateTime(2000, 12, 1), true, false, now));
        Assert.False(BirthdayRules.IsDue(null, true, false, now));
        // 29/02: năm không nhuận vẫn tặng trong tháng 2
        Assert.True(BirthdayRules.IsDue(new DateTime(2004, 2, 29), true, false, new DateTime(2027, 2, 1)));
    }

    [Fact]
    public void Birthday_Amount_ByTier_FallbackMember()
    {
        var byTier = new Dictionary<string, long> { [LoyaltyTier.Member] = 50_000, [LoyaltyTier.Vip] = 100_000 };
        Assert.Equal(100_000, BirthdayRules.Amount(byTier, LoyaltyTier.Vip));
        Assert.Equal(50_000, BirthdayRules.Amount(byTier, LoyaltyTier.Vvip));
        Assert.Equal(50_000, BirthdayRules.Amount(byTier, null));
        Assert.Equal(0, BirthdayRules.Amount(new Dictionary<string, long>(), LoyaltyTier.Vip));
        // Cấu hình mặc định: hạng cao hơn được quà lớn hơn
        var rules = new CinemaRules();
        Assert.True(BirthdayRules.Amount(rules.BirthdayVoucherAmount, LoyaltyTier.Vvip) > BirthdayRules.Amount(rules.BirthdayVoucherAmount, LoyaltyTier.Member));
    }

    [Fact]
    public void Birthday_ValidUntil_MonthEnd_ButAtLeastMinDays()
    {
        Assert.Equal(new DateTime(2026, 11, 30, 23, 59, 59), BirthdayRules.ValidUntil(new DateTime(2026, 11, 6, 18, 40, 0), 7));
        Assert.Equal(new DateTime(2026, 12, 5, 10, 0, 0), BirthdayRules.ValidUntil(new DateTime(2026, 11, 28, 10, 0, 0), 7));
        Assert.Equal(new DateTime(2027, 2, 28, 23, 59, 59), BirthdayRules.ValidUntil(new DateTime(2027, 2, 1), 7));
    }

    [Fact]
    public void Birthday_State_ThisYear()
    {
        var now = new DateTime(2026, 6, 15);
        Assert.Equal(BirthdayGiftState.Received, BirthdayRules.State(new DateTime(1990, 6, 1), true, now));
        Assert.Equal(BirthdayGiftState.NoBirthDate, BirthdayRules.State(null, false, now));
        Assert.Equal(BirthdayGiftState.Pending, BirthdayRules.State(new DateTime(1990, 6, 30), false, now));
        Assert.Equal(BirthdayGiftState.Upcoming, BirthdayRules.State(new DateTime(1990, 9, 1), false, now));
        Assert.Equal(BirthdayGiftState.Missed, BirthdayRules.State(new DateTime(1990, 2, 1), false, now));
    }

    [Fact]
    public void BirthdayVoucher_LabelAndOnlyToggle_LikeCompensation()
    {
        var v = new Voucher { Source = VoucherSource.Birthday, UsedCount = 0 };
        Assert.Equal("Sinh nhật", VoucherText.SourceLabel(VoucherSource.Birthday));
        Assert.False(VoucherAdminRules.Editable(v));
        Assert.True(VoucherAdminRules.TermsLocked(v));
        Assert.Contains(VoucherSource.Birthday, VoucherSource.All);
        // Không có nút xóa; server chặn xóa kể cả khi chưa dùng, đề nghị tắt (SPEC 3.22-12)
        Assert.False(VoucherAdminRules.Deletable(v));
        Assert.True(VoucherAdminRules.Deletable(new Voucher { Source = VoucherSource.Compensation }));
        var d = DeleteRules.Voucher(0, false, true, birthdayGift: true);
        Assert.False(d.Allowed);
        Assert.True(d.CanDeactivate);
        Assert.True(DeleteRules.Voucher(0, false, true).Allowed);
    }

    [Fact]
    public void MovieSearch_CleanQuery_AndMatch_IgnoresCaseAndDiacritics()
    {
        Assert.Equal("lật mặt", MovieSearchRules.CleanQuery("  lật   mặt  "));
        Assert.Null(MovieSearchRules.CleanQuery("   "));
        Assert.Null(MovieSearchRules.CleanQuery(null));
        Assert.Equal(MovieSearchRules.MaxQueryLength, MovieSearchRules.CleanQuery(new string('a', 150))!.Length);
        Assert.True(MovieSearchRules.Matches("Lật Mặt 7: Một Điều Ước", "lat mat"));
        Assert.True(MovieSearchRules.Matches("Lật Mặt 7: Một Điều Ước", "ĐIỀU lật"));
        Assert.True(MovieSearchRules.Matches("Lật Mặt 7: Một Điều Ước", null));
        Assert.False(MovieSearchRules.Matches("Lật Mặt 7: Một Điều Ước", "lat mui"));
    }
}

/// <summary>
/// SPEC 3.22 trên CSDL mẫu riêng: dữ liệu mẫu, đánh giá phim (điều kiện đã xem, sửa, xóa, ẩn và hiện lại), quà sinh nhật,
/// đăng ký phải đồng ý điều khoản, danh sách phim và rạp; các trang web mới qua HTTP.
/// </summary>
[Collection("Database")]
public class CustomerWebTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly DateTime Now = Phase8DatabaseFixture.Now; // 06/11/2026 18:40
    private static readonly string PasswordHash = PasswordUtil.Hash("123456");
    private static int _seq;

    private readonly Phase8DatabaseFixture _f;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Now);

    public CustomerWebTests(Phase8DatabaseFixture f)
    {
        _f = f;
        DBUtil.Init(f.ConnectionString);
    }

    private static User ByEmail(string email) => UserDAL.GetByEmail(email)!;
    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;
    private static bool IsPublic(int movieId) => MovieDAL.GetById(movieId) is { Active: true } m && m.AgeRating != AgeRating.C;

    private BirthdayGiftService Birthdays(IEmailSender? email = null) =>
        new(_clock, _rules, email ?? new CapturingEmailSender(), NullLogger<BirthdayGiftService>.Instance);

    private static User NewUser(string role, DateTime? birthDate, bool active = true, string tier = LoyaltyTier.Member)
    {
        int n = Interlocked.Increment(ref _seq);
        var email = $"sinhnhat{n}.web@fpolycinema.vn";
        UserDAL.Insert(new User
        {
            Email = email, FullName = $"Khách Sinh Nhật {n}", Role = role, Active = active, Tier = tier, BirthDate = birthDate,
            PasswordHash = PasswordHash, CreatedAt = new DateTime(2026, 1, 1), MemberCode = role == Roles.Customer ? $"TV9{n:D7}" : null,
        });
        return UserDAL.GetByEmail(email)!;
    }

    // ------------------------------------------------------------------ dữ liệu mẫu (SPEC 3.22-13)

    [Fact]
    public void Seed_ReviewsOnlyFromWatchers_OneHiddenWithAudit_BirthDates()
    {
        var all = MovieReviewDAL.GetAll();
        Assert.True(all.Count >= 20, $"Chỉ có {all.Count} đánh giá mẫu.");
        Assert.All(all, r => Assert.True(MovieReviewDAL.CheckedInTickets(r.UserId, r.MovieId) > 0, $"Đánh giá #{r.Id} của khách chưa xem phim."));
        Assert.Contains(all, r => r.UpdatedAt != null);
        var hidden = Assert.Single(all, r => r.IsHidden);
        Assert.Equal(ByEmail("manager@fpolycinema.vn").Id, hidden.HiddenBy);
        Assert.False(string.IsNullOrWhiteSpace(hidden.HiddenReason));
        Assert.Contains(AuditLogDAL.GetAll(), a => a.Action == AuditAction.ReviewHidden && a.EntityId == hidden.Id.ToString());

        // Khách mẫu chính còn ít nhất một phim đã xem mà chưa đánh giá
        var khach = ByEmail(SeedCatalog.KhachEmail);
        Assert.Contains(MovieReviewDAL.WatchedPairs(), p => p.UserId == khach.Id && MovieReviewDAL.Find(khach.Id, p.MovieId) == null);

        // Khách mẫu thứ hai sinh trong tháng hiện tại, khách mẫu chính ở tháng khác
        Assert.Equal(Now.Month, ByEmail(SeedCatalog.Khach2Email).BirthDate!.Value.Month);
        Assert.NotEqual(Now.Month, khach.BirthDate!.Value.Month);
    }

    // ------------------------------------------------------------------ đánh giá phim (SPEC 3.22-04 .. 3.22-07)

    [Fact]
    public void Review_RequiresCheckedInTicket_OnePerMovie_EditAndDelete()
    {
        var svc = new MovieReviewService(_clock);
        var khach = ByEmail(SeedCatalog.KhachEmail);
        var movieId = MovieReviewDAL.WatchedPairs().First(p => p.UserId == khach.Id && IsPublic(p.MovieId) && MovieReviewDAL.Find(khach.Id, p.MovieId) == null).MovieId;

        Assert.Equal(ReviewAccess.CanReview, svc.Block(movieId, khach.Id, true).Access);
        Assert.Equal(ReviewAccess.Guest, svc.Block(movieId, null, false).Access);
        Assert.Equal(ReviewAccess.NotCustomer, svc.Block(movieId, null, true).Access);

        // Phim chưa xem: không đủ điều kiện, kèm lý do
        var notWatched = MovieDAL.GetAll().First(m => IsPublic(m.Id) && MovieReviewDAL.CheckedInTickets(khach.Id, m.Id) == 0).Id;
        Assert.Equal(ReviewAccess.NotWatched, svc.Block(notWatched, khach.Id, true).Access);
        var ex = Assert.Throws<BusinessRuleException>(() => svc.Save(khach.Id, notWatched, 5, null));
        Assert.Equal(ErrorCodes.ReviewNotAllowed, ex.Code);
        Assert.Equal(422, ex.HttpStatus);
        Assert.Null(MovieReviewDAL.Find(khach.Id, notWatched));

        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Save(khach.Id, movieId, 0, null)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Save(khach.Id, movieId, 4, "Xem ở https://vidu.vn")));

        var created = svc.Save(khach.Id, movieId, 4, "  Phim   hay ");
        Assert.Equal("Phim hay", created.Content);
        Assert.Null(created.UpdatedAt);
        Assert.Contains(svc.Block(movieId, null, false).Items, r => r.Review.Id == created.Id);

        // Gửi lần nữa là sửa đánh giá cũ (không tạo dòng mới), ghi UpdatedAt
        _clock.Advance(TimeSpan.FromHours(1));
        var edited = svc.Save(khach.Id, movieId, 5, null);
        Assert.Equal(created.Id, edited.Id);
        var stored = MovieReviewDAL.Find(khach.Id, movieId)!;
        Assert.Equal(5, stored.Rating);
        Assert.Null(stored.Content);
        Assert.Equal(_clock.Now, stored.UpdatedAt);
        Assert.Equal(1, MovieReviewDAL.GetAll().Count(r => r.UserId == khach.Id && r.MovieId == movieId));

        svc.Delete(khach.Id, movieId);
        Assert.Null(MovieReviewDAL.Find(khach.Id, movieId));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Delete(khach.Id, movieId)));
    }

    [Fact]
    public void Review_HideAndUnhide_Audited_ExcludedFromScore_EditKeepsHidden()
    {
        var svc = new MovieReviewService(_clock);
        var manager = ByEmail("manager@fpolycinema.vn");
        var r = MovieReviewDAL.GetAll().First(x => !x.IsHidden && IsPublic(x.MovieId));
        var before = MovieReviewDAL.VisibleRatings(r.MovieId).Count;

        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Hide(r.Id, manager.Id, "Ẩn")));
        svc.Hide(r.Id, manager.Id, "  Nội dung quảng cáo  ");
        var hidden = MovieReviewDAL.GetById(r.Id)!;
        Assert.True(hidden.IsHidden);
        Assert.Equal("Nội dung quảng cáo", hidden.HiddenReason);
        Assert.Equal(manager.Id, hidden.HiddenBy);
        Assert.Equal(r.Content, hidden.Content); // quản lý không sửa lời của khách
        Assert.Equal(before - 1, MovieReviewDAL.VisibleRatings(r.MovieId).Count);
        Assert.DoesNotContain(svc.Block(r.MovieId, null, false).Items, x => x.Review.Id == r.Id);
        Assert.Contains(svc.Search(null, r.MovieId, null, "hidden", 1).Items, x => x.Review.Id == r.Id);
        Assert.DoesNotContain(svc.Search(null, r.MovieId, null, "visible", 1).Items, x => x.Review.Id == r.Id);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Hide(r.Id, manager.Id, "Ẩn lần hai")));
        Assert.Contains(AuditLogDAL.GetAll(), a => a.Action == AuditAction.ReviewHidden && a.EntityId == r.Id.ToString() && a.UserId == manager.Id);

        // Khách vẫn thấy đánh giá của mình; sửa đánh giá đã bị ẩn không làm nó tự hiện lại
        Assert.True(svc.Block(r.MovieId, r.UserId, true).Mine!.IsHidden);
        svc.Save(r.UserId, r.MovieId, r.Rating, "Đã sửa lời nhận xét");
        Assert.True(MovieReviewDAL.GetById(r.Id)!.IsHidden);

        svc.Unhide(r.Id, manager.Id);
        var shown = MovieReviewDAL.GetById(r.Id)!;
        Assert.False(shown.IsHidden);
        Assert.Null(shown.HiddenReason);
        Assert.Equal(before, MovieReviewDAL.VisibleRatings(r.MovieId).Count);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Unhide(r.Id, manager.Id)));
        Assert.Contains(AuditLogDAL.GetAll(), a => a.Action == AuditAction.ReviewUnhidden && a.EntityId == r.Id.ToString());
    }

    [Fact]
    public void Review_Scores_OnMovieCards_OnlyVisible()
    {
        var scores = MovieReviewService.Scores();
        var movieId = scores.Keys.First();
        var visible = MovieReviewDAL.VisibleRatings(movieId);
        Assert.Equal(visible.Count, scores[movieId].Count);
        Assert.Equal(ReviewRules.Summarize(visible).Average, scores[movieId].Average);
        var hidden = MovieReviewDAL.GetAll().Single(r => r.IsHidden && r.HiddenReason == "Nhận xét có lời lẽ xúc phạm người khác.");
        Assert.Equal(MovieReviewDAL.VisibleRatings(hidden.MovieId).Count, scores.TryGetValue(hidden.MovieId, out var s) ? s.Count : 0);
        Assert.Equal(ReviewRules.FormatScore(scores[movieId].Average), CustomerCatalogPages.ScoreOf(scores, movieId));
    }

    // ------------------------------------------------------------------ quà sinh nhật (SPEC 3.22-09 .. 3.22-11)

    [Fact]
    public void Birthday_IssueOncePerYear_VoucherNotificationAndValidity()
    {
        var svc = Birthdays();
        var u = NewUser(Roles.Customer, new DateTime(1999, 11, 25), tier: LoyaltyTier.Vip);
        var issued = svc.Issue(u.Id, Now);
        Assert.NotNull(issued);
        var v = issued!.Value.Voucher;
        Assert.Equal(VoucherType.Amount, v.Type);
        Assert.Equal(_rules.BirthdayVoucherAmount[LoyaltyTier.Vip], v.Value);
        Assert.Equal(0, v.MinBillAmount);
        Assert.Equal(1, v.UsageLimit);
        Assert.Equal(u.Id, v.OwnerUserId);
        Assert.Equal(VoucherSource.Birthday, v.Source);
        Assert.Equal(new DateTime(2026, 11, 30, 23, 59, 59), v.ValidUntil);
        Assert.StartsWith("SN", v.Code);
        Assert.Equal(v.Id, BirthdayGiftDAL.Find(u.Id, 2026)!.VoucherId);
        Assert.Contains(NotificationDAL.GetAll(), n => n.UserId == u.Id && n.Link == "/account?tab=voucher");

        // Quản lý không xóa được voucher quà sinh nhật (giữ dấu đã tặng), chỉ tắt được (SPEC 3.22-12, UI A11-04)
        var admin = new VoucherAdminService(_clock);
        var check = admin.CheckDelete(v.Id);
        Assert.False(check.Allowed);
        Assert.True(check.CanDeactivate);
        Assert.Equal(ErrorCodes.DeleteBlocked, Code(() => admin.Delete(v.Id, u.Id)));
        Assert.NotNull(VoucherDAL.GetById(v.Id));

        // Lượt sau trong năm: không tặng nữa, kể cả khi đổi ngày sinh sang tháng khác rồi tới tháng đó
        Assert.Null(svc.Issue(u.Id, Now.AddDays(3)));
        UserDAL.UpdateProfile(u.Id, u.FullName, u.Phone, new DateTime(1999, 12, 2));
        Assert.Null(svc.Issue(u.Id, new DateTime(2026, 12, 2, 8, 0, 0)));
        Assert.Equal(1, BirthdayGiftDAL.GetAll().Count(g => g.UserId == u.Id));
        // Năm sau được tặng lại
        Assert.NotNull(svc.Issue(u.Id, new DateTime(2027, 12, 1, 8, 0, 0)));

        var status = svc.StatusOf(u);
        Assert.Equal(BirthdayGiftState.Received, status.State);
        Assert.Equal(v.Code, status.Voucher!.Code);
    }

    [Fact]
    public void Birthday_NotIssued_LockedWrongMonthOrStaff_UpdateBirthDateThenIssued()
    {
        var svc = Birthdays();
        var locked = NewUser(Roles.Customer, new DateTime(2001, 11, 3), active: false);
        var otherMonth = NewUser(Roles.Customer, new DateTime(2001, 5, 3));
        var staff = NewUser(Roles.POSCashier, new DateTime(2001, 11, 3));
        Assert.Null(svc.Issue(locked.Id, Now));
        Assert.Null(svc.Issue(otherMonth.Id, Now));
        Assert.Null(svc.Issue(staff.Id, Now));
        Assert.DoesNotContain(BirthdayGiftDAL.DueCustomers(Now.Month, Now.Year), c => c.UserId == locked.Id || c.UserId == staff.Id);
        Assert.Equal(BirthdayGiftState.Missed, svc.StatusOf(otherMonth).State);

        // Cập nhật ngày sinh vào tháng hiện tại: lượt chạy kế tiếp của dịch vụ nền tặng quà, kèm email
        UserDAL.UpdateProfile(otherMonth.Id, otherMonth.FullName, otherMonth.Phone, new DateTime(2001, 11, 20));
        Assert.Equal(BirthdayGiftState.Pending, svc.StatusOf(UserDAL.GetById(otherMonth.Id)!).State);
        var mail = new CapturingEmailSender();
        Assert.True(Birthdays(mail).IssueDue() >= 1);
        Assert.NotNull(BirthdayGiftDAL.Find(otherMonth.Id, Now.Year));
        Assert.Contains(mail.Sent, m => m.To == otherMonth.Email && m.Body.Contains("/account?tab=voucher"));
        Assert.Null(BirthdayGiftDAL.Find(locked.Id, Now.Year));
        Assert.Equal(0, Birthdays().IssueDue());
        Assert.Equal(BirthdayGiftState.NoBirthDate, svc.StatusOf(NewUser(Roles.Customer, null)).State);
    }

    [Fact]
    public void Birthday_EmailFailure_DoesNotUndoGift()
    {
        var u = NewUser(Roles.Customer, new DateTime(1995, 11, 11));
        Assert.True(Birthdays(new FailingEmailSender()).IssueDue() >= 1);
        Assert.NotNull(BirthdayGiftDAL.Find(u.Id, Now.Year));
    }

    private sealed class FailingEmailSender : IEmailSender
    {
        public void Send(string toEmail, string subject, string body) => throw new InvalidOperationException("SMTP lỗi");
    }

    // ------------------------------------------------------------------ đăng ký đồng ý điều khoản (SPEC 3.22-20)

    [Fact]
    public void Register_RequiresTermsConsent_StoresAcceptedAt()
    {
        var auth = new AuthService(_clock);
        var ex = Assert.Throws<BusinessRuleException>(() =>
            auth.Register(new RegisterInput("Khách Thử", "dongy.web@gmail.com", null, null, "Rapphim2026", "Rapphim2026", false)));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Contains("AcceptTerms", ((IDictionary<string, string>)ex.Details!).Keys);
        Assert.Null(UserDAL.GetByEmail("dongy.web@gmail.com"));

        var u = auth.Register(new RegisterInput("Khách Thử", "dongy.web@gmail.com", null, null, "Rapphim2026", "Rapphim2026", true));
        var at = UserDAL.TermsAcceptedAt(u.Id);
        Assert.NotNull(at);
        Assert.True(Math.Abs((at!.Value - _clock.Now).TotalSeconds) < 1);
        Assert.Null(UserDAL.TermsAcceptedAt(ByEmail("manager@fpolycinema.vn").Id));
    }

    // ------------------------------------------------------------------ danh sách phim và rạp (SPEC 3.22-01 .. 3.22-03)

    [Fact]
    public void MovieList_SearchFiltersAndCounts()
    {
        var pages = new CustomerCatalogPages(_clock, _rules, new InventoryService());
        var all = pages.MovieList("now", null, null, null, null);
        Assert.NotEmpty(all.NowShowing);
        Assert.False(all.Filtering);
        var title = all.NowShowing[0].Title;
        var word = NlpParser.Normalize(title).Split(' ').OrderByDescending(w => w.Length).First();
        var found = pages.MovieList("now", "  " + word.ToUpperInvariant() + " ", null, null, null);
        Assert.Contains(found.NowShowing, c => c.Title == title);
        Assert.All(found.NowShowing.Concat(found.ComingSoon), c => Assert.True(MovieSearchRules.Matches(c.Title, word)));
        Assert.Empty(pages.MovieList("now", "khongcophimnaoten", null, null, null).NowShowing);

        // Tham số lạ bị bỏ qua; nhãn tuổi lọc đúng; định dạng không áp cho phim sắp chiếu
        var odd = pages.MovieList("abc", null, "khong-co", "X99", "8K");
        Assert.Equal("now", odd.Tab);
        Assert.False(odd.Filtering);
        var t13 = pages.MovieList("now", null, null, AgeRating.T13, null);
        Assert.All(t13.NowShowing, c => Assert.Equal(AgeRating.T13, c.AgeRating));
        Assert.Equal(all.ComingSoon.Count, pages.MovieList("soon", null, null, null, AuditoriumFormat.All.First()).ComingSoon.Count);
        Assert.Contains("tab=soon", t13.Url("soon"));
        Assert.Contains("age=" + AgeRating.T13, t13.Url("soon"));
    }

    [Fact]
    public void Cinemas_ActiveOnly_RoomsFormatsAndDetail()
    {
        var pages = new CustomerCatalogPages(_clock, _rules, new InventoryService());
        int inactive = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = "Rạp ngưng thử", Address = "Địa chỉ", Phone = "0240000001", Active = false });
        var list = pages.Cinemas().Cinemas;
        Assert.Equal(CinemaDAL.GetAll().Count(c => c.Active), list.Count);
        Assert.DoesNotContain(list, c => c.Id == inactive);
        Assert.Null(pages.CinemaDetail(inactive, null, null, null));
        Assert.Null(pages.CinemaDetail(999_999, null, null, null));
        var first = list[0];
        Assert.True(first.RoomCount > 0);
        Assert.NotEmpty(first.Formats);
        // Rạp có tọa độ thì chỉ đường tới tọa độ (SPEC 3.23-09), chưa có thì tìm theo tên và địa chỉ (SPEC 3.22-01)
        Assert.StartsWith(first.Lat != null ? "https://www.google.com/maps/dir/?api=1&destination=" : "https://www.google.com/maps/search/?api=1&query=", first.MapUrl);
        var plain = list.First(c => c.Lat == null);
        Assert.StartsWith("https://www.google.com/maps/search/?api=1&query=", plain.MapUrl);
        var detail = pages.CinemaDetail(first.Id, null, null, null)!;
        Assert.Equal(first.RoomCount, detail.Rooms.Count);
        Assert.NotEmpty(detail.Groups);
        Assert.Equal($"/cinemas/{first.Id}", detail.Filter.BasePath);
    }

    // ------------------------------------------------------------------ trang web (UI C2, C5, C6, C8–C11, A24)

    private WebAppFactory Factory() => new(_f.ConnectionString, tools: false);

    private static HttpClient Anonymous(WebAppFactory f) =>
        f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    [Fact]
    public async Task Web_PublicPages_RenderForGuests()
    {
        using var f = Factory();
        var c = Anonymous(f);
        var cinema = CinemaDAL.GetAll().First(x => x.Active);
        var movie = MovieReviewService.Scores().Keys.First(IsPublic);
        var pages = new Dictionary<string, string>
        {
            ["/cinemas"] = cinema.Name,
            [$"/cinemas/{cinema.Id}"] = "suất còn bán hôm nay",
            ["/movies?q=khongcophimnaoten"] = "Không có phim phù hợp",
            ["/membership"] = "Đăng ký thành viên",
            ["/policies/terms"] = "Điều khoản sử dụng",
            ["/policies/transactions"] = SiteInfo.SupportEmail,
            ["/policies/privacy"] = "91/2025/QH15",
            ["/policies/cancellation"] = "Chính sách hủy vé",
            ["/faq"] = "Câu hỏi thường gặp",
            ["/contact"] = cinema.Address,
            [$"/movies/{movie}"] = "danh-gia",
            [$"/movies/{movie}/reviews?offset=0"] = "review-item",
            ["/Login/Register"] = "/policies/privacy",
        };
        foreach (var (url, expected) in pages)
        {
            var res = await c.GetAsync(url);
            Assert.True(res.StatusCode == HttpStatusCode.OK, $"{url} trả {(int)res.StatusCode}");
            Assert.Contains(expected, await res.Content.ReadAsStringAsync());
        }
        // Menu và footer (SPEC 3.22-21)
        var home = await (await c.GetAsync("/cinemas")).Content.ReadAsStringAsync();
        foreach (var link in new[] { "href=\"/cinemas\"", "href=\"/faq\"", "href=\"/contact\"", "href=\"/membership\"", "href=\"/policies/transactions\"", "href=\"/policies/privacy\"", "href=\"/policies/cancellation\"" })
            Assert.Contains(link, home);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/cinemas/999999")).StatusCode);
    }

    [Fact]
    public async Task Web_Reviews_GuestBlocked_CustomerMustHaveWatched_ManagerModerates()
    {
        using var f = Factory();
        var guest = Anonymous(f);
        var notWatched2 = MovieDAL.GetAll().First(m => IsPublic(m.Id) && MovieReviewDAL.CheckedInTickets(ByEmail(SeedCatalog.Khach2Email).Id, m.Id) == 0).Id;
        var guestToken = await ScopeAndApprovalTests.Csrf(guest, "/movies");
        var (guestStatus, _) = await ScopeAndApprovalTests.Post(guest, guestToken, $"/movies/{notWatched2}/review", ("rating", "5"));
        Assert.Equal(HttpStatusCode.Unauthorized, guestStatus);
        // BUG-108: [AllowAnonymous] ở cấp lớp từng làm các POST chỉ dành cho khách hàng mở cho cả khách vãng lai
        Assert.Equal(HttpStatusCode.Unauthorized, (await ScopeAndApprovalTests.Post(guest, guestToken, $"/movies/{notWatched2}/remind")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ScopeAndApprovalTests.Post(guest, guestToken, $"/movies/{notWatched2}/review/delete")).Status);

        var khach2 = await ScopeAndApprovalTests.Login(f, SeedCatalog.Khach2Email);
        var token = await ScopeAndApprovalTests.Csrf(khach2, $"/movies/{notWatched2}");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.ReviewNotAllowed),
            await ScopeAndApprovalTests.Post(khach2, token, $"/movies/{notWatched2}/review", ("rating", "5")));
        Assert.NotEqual(HttpStatusCode.OK, (await khach2.GetAsync("/admin/reviews")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await guest.GetAsync("/admin/reviews")).StatusCode);

        // Khách đã xem gửi đánh giá qua web; nhận xét hiện ở trang phim với tên rút gọn
        var khachUser = ByEmail(SeedCatalog.KhachEmail);
        var watched = MovieReviewDAL.WatchedPairs().First(p => p.UserId == khachUser.Id && IsPublic(p.MovieId) && MovieReviewDAL.Find(khachUser.Id, p.MovieId) == null).MovieId;
        var khach = await ScopeAndApprovalTests.Login(f, SeedCatalog.KhachEmail);
        var kt = await ScopeAndApprovalTests.Csrf(khach, $"/movies/{watched}");
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(khach, kt, $"/movies/{watched}/review", ("Rating", "4"), ("Content", "Nhận xét gửi từ test web"))).Status);
        var page = await (await guest.GetAsync($"/movies/{watched}")).Content.ReadAsStringAsync();
        Assert.Contains("Nhận xét gửi từ test web", page);
        Assert.Contains(ReviewRules.ShortName(khachUser.FullName), page);
        var mine = MovieReviewDAL.Find(khachUser.Id, watched)!;

        // Trang tài khoản có nút sửa đánh giá cho đơn đã xem phim này (SPEC 3.22-08), thẻ hạng có liên kết quyền lợi
        var account = await (await khach.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains($"/movies/{watched}#danh-gia", account);
        Assert.Contains("href=\"/membership\"", account);
        Assert.Contains("Hạng của bạn", await (await khach.GetAsync("/membership")).Content.ReadAsStringAsync());

        // Quản lý ẩn rồi hiện lại qua màn A24
        var manager = await ScopeAndApprovalTests.Login(f, "manager@fpolycinema.vn");
        var birthdayVouchers = await manager.GetAsync("/admin/vouchers?source=" + VoucherSource.Birthday);
        Assert.Equal(HttpStatusCode.OK, birthdayVouchers.StatusCode);
        Assert.Contains("Sinh nhật", await birthdayVouchers.Content.ReadAsStringAsync());
        var list = await manager.GetAsync("/admin/reviews?state=hidden");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("Nhận xét có lời lẽ xúc phạm người khác.", await list.Content.ReadAsStringAsync());
        var mt = await ScopeAndApprovalTests.Csrf(manager, "/admin/reviews");
        Assert.Equal((HttpStatusCode.BadRequest, (string?)ErrorCodes.ValidationFailed),
            await ScopeAndApprovalTests.Post(manager, mt, $"/admin/reviews/{mine.Id}/hide", ("reason", "x")));
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(manager, mt, $"/admin/reviews/{mine.Id}/hide", ("reason", "Thử ẩn từ test"))).Status);
        Assert.DoesNotContain("Nhận xét gửi từ test web", await (await guest.GetAsync($"/movies/{watched}")).Content.ReadAsStringAsync());
        Assert.Contains("Thử ẩn từ test", await (await khach.GetAsync($"/movies/{watched}")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(manager, mt, $"/admin/reviews/{mine.Id}/unhide")).Status);
        Assert.Contains("Nhận xét gửi từ test web", await (await guest.GetAsync($"/movies/{watched}")).Content.ReadAsStringAsync());

        // Khách xóa đánh giá của mình
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(khach, kt, $"/movies/{watched}/review/delete")).Status);
        Assert.Null(MovieReviewDAL.Find(khachUser.Id, watched));
    }

    [Fact]
    public async Task Web_Register_WithoutConsent_ShowsErrorUnderCheckbox()
    {
        using var f = Factory();
        var c = Anonymous(f);
        var html = await (await c.GetAsync("/Login/Register")).Content.ReadAsStringAsync();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var res = await c.PostAsync("/Login/Register", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["FullName"] = "Khách Web", ["Email"] = "dongy.http@gmail.com", ["Password"] = "Rapphim2026", ["ConfirmPassword"] = "Rapphim2026",
            ["AcceptTerms"] = "false", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains(AuthService.TermsRequiredMessage, await res.Content.ReadAsStringAsync());
        Assert.Null(UserDAL.GetByEmail("dongy.http@gmail.com"));
    }
}
