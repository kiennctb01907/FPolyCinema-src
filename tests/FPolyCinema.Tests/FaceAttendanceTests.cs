using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace FPolyCinema.Tests;

/// <summary>Vector giả lập cho test: mỗi "người" một vector gốc cố định, mỗi lần chụp thêm nhiễu nhỏ.</summary>
internal static class FakeFaces
{
    public static double[] Base(int seed)
    {
        var rnd = new Random(seed);
        return Enumerable.Range(0, FaceRules.DescriptorLength).Select(_ => 0.3 * Gauss(rnd)).ToArray();
    }

    public static double[] Shot(double[] b, int seed, double noise = 0.08)
    {
        var rnd = new Random(seed);
        return b.Select(v => v + noise * Gauss(rnd)).ToArray();
    }

    private static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    /// <summary>Ảnh JPEG nhỏ hợp lệ về chữ ký (máy chủ không giải mã ảnh).</summary>
    public const string Photo = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE=";

    public static string Samples(double[] b, int seed, int count = 3, decimal anti = 0.9m, decimal live = 0.85m) =>
        JsonSerializer.Serialize(Enumerable.Range(0, count).Select(i => new { descriptor = Shot(b, seed + i), antiSpoof = anti, liveness = live }));

    public static string Json(double[] v) => JsonSerializer.Serialize(v);
}

/// <summary>Quy tắc thuần của SPEC 3.20: độ giống như Human, kiểm mẫu đăng ký, so một lần chấm, đếm lần thử, ảnh, mã thiết bị, hết hợp đồng, mã hóa mẫu.</summary>
public class FaceRulesTests
{
    private static readonly CinemaRules Rules = new();
    private static readonly DateTime Now = new(2026, 12, 5, 8, 0, 0);

    [Fact]
    public void Similarity_MatchesHumanFormula()
    {
        var a = FakeFaces.Base(1);
        Assert.Equal(1, FaceRules.Similarity(a, a));
        Assert.Equal(0, FaceRules.Similarity(a, a.Take(10).ToArray()));
        Assert.Equal(0, FaceRules.Similarity(Array.Empty<double>(), Array.Empty<double>()));
        // Công thức Human (src/face/match.ts): dist = round(100·25·Σd²)/100; sim = (1 − √dist/100 − 0,2)/0,6, kẹp 0–1, làm tròn 2 chữ số
        var b = new double[] { 0, 0, 0, 0 };
        var c = new double[] { 0.4, 0.3, 0, 0 }; // Σd² = 0,25 → dist 6,25 → √ = 2,5 → (1 − 0,025 − 0,2)/0,6 = 1,2917 → 1
        Assert.Equal(1, FaceRules.Similarity(b, c));
        var d = new double[] { 4, 3, 0, 0 };     // Σd² = 25 → dist 625 → √ = 25 → (0,75 − 0,2)/0,6 = 0,9167 → 0,92
        Assert.Equal(0.92, FaceRules.Similarity(b, d));
        var e = new double[] { 8, 6, 0, 0 };     // Σd² = 100 → dist 2500 → √ = 50 → 0,3/0,6 = 0,5
        Assert.Equal(0.5, FaceRules.Similarity(b, e));
        Assert.Equal(0, FaceRules.Similarity(b, new double[] { 40, 30, 0, 0 }));
        // Cùng người (nhiễu nhỏ) giống cao, người khác giống thấp
        Assert.True(FaceRules.Similarity(FakeFaces.Shot(a, 2), FakeFaces.Shot(a, 3)) >= 0.9);
        Assert.True(FaceRules.Similarity(a, FakeFaces.Base(99)) < 0.6);
        Assert.Equal(0.92, FaceRules.Best(b, new[] { e, d }));
    }

    private static FaceSample S(double[] v, decimal anti = 0.9m, decimal live = 0.9m) => new(v, anti, live);

    [Fact]
    public void EnrollProblems_CountValiditySimilarityDuplicate()
    {
        var me = FakeFaces.Base(10);
        var good = Enumerable.Range(0, 3).Select(i => S(FakeFaces.Shot(me, 20 + i))).ToList();
        Assert.Empty(FaceRules.EnrollProblems(good, Array.Empty<FaceGallery>(), Rules));
        Assert.Contains("Cần đúng 3 mẫu", Assert.Single(FaceRules.EnrollProblems(good.Take(2).ToList(), Array.Empty<FaceGallery>(), Rules)));
        Assert.Single(FaceRules.EnrollProblems(null, Array.Empty<FaceGallery>(), Rules));
        var bad = new List<FaceSample> { good[0], S(new double[5]), S(good[2].Descriptor, anti: 0.2m, live: 0.1m) };
        var p = FaceRules.EnrollProblems(bad, Array.Empty<FaceGallery>(), Rules);
        Assert.Contains(p, x => x.StartsWith("Mẫu 2") && x.Contains("không hợp lệ"));
        Assert.Contains(p, x => x.StartsWith("Mẫu 3") && x.Contains("ảnh hoặc màn hình"));
        Assert.Contains(p, x => x.StartsWith("Mẫu 3") && x.Contains("người thật"));
        var nan = me.ToArray(); nan[0] = double.NaN;
        Assert.Contains(FaceRules.EnrollProblems(new List<FaceSample> { S(nan), good[1], good[2] }, Array.Empty<FaceGallery>(), Rules), x => x.Contains("không hợp lệ"));
        // Ba mẫu của hai người khác nhau
        var mixed = new List<FaceSample> { good[0], good[1], S(FakeFaces.Base(77)) };
        Assert.Contains(FaceRules.EnrollProblems(mixed, Array.Empty<FaceGallery>(), Rules), x => x.Contains("không giống nhau"));
        // Giống mẫu đã đăng ký của người khác cùng rạp
        var other = new FaceGallery("Nguyễn Văn A", new[] { FakeFaces.Shot(me, 40) });
        var stranger = new FaceGallery("Trần Thị B", new[] { FakeFaces.Base(55) });
        var dup = FaceRules.EnrollProblems(good, new[] { stranger, other }, Rules);
        Assert.Contains("Nguyễn Văn A", Assert.Single(dup));
    }

    [Fact]
    public void Check_ThresholdAndScores()
    {
        var me = FakeFaces.Base(10);
        var templates = Enumerable.Range(0, 3).Select(i => FakeFaces.Shot(me, 20 + i)).ToList();
        var ok = FaceRules.Check(S(FakeFaces.Shot(me, 30)), templates, Rules);
        Assert.True(ok.Matched);
        Assert.True(ok.Score >= 0.9);
        Assert.Empty(ok.Reasons);
        var other = FaceRules.Check(S(FakeFaces.Base(66)), templates, Rules);
        Assert.False(other.Matched);
        Assert.Contains("chưa khớp", Assert.Single(other.Reasons));
        var spoof = FaceRules.Check(S(FakeFaces.Shot(me, 31), anti: 0.3m), templates, Rules);
        Assert.False(spoof.Matched);
        Assert.Contains("ảnh hoặc màn hình", Assert.Single(spoof.Reasons));
        Assert.False(FaceRules.Check(null, templates, Rules).Matched);
        Assert.False(FaceRules.Check(S(FakeFaces.Shot(me, 32)), Array.Empty<double[]>(), Rules).Matched);
    }

    [Fact]
    public void RecentFailures_ConsecutiveInsideWindow()
    {
        FaceAttempt A(int minAgo, string r) => new(Now.AddMinutes(-minAgo), r);
        Assert.Equal(0, FaceRules.RecentFailures(Array.Empty<FaceAttempt>(), Now, Rules));
        Assert.Equal(3, FaceRules.AttemptsLeft(Array.Empty<FaceAttempt>(), Now, Rules));
        var three = new[] { A(1, FacePunchResult.NotMatched), A(2, FacePunchResult.NotMatched), A(3, FacePunchResult.NotMatched) };
        Assert.Equal(3, FaceRules.RecentFailures(three, Now, Rules));
        Assert.Equal(0, FaceRules.AttemptsLeft(three, Now, Rules));
        // Một lần khớp xen giữa thì đếm lại
        Assert.Equal(1, FaceRules.RecentFailures(new[] { A(1, FacePunchResult.NotMatched), A(2, FacePunchResult.Matched), A(3, FacePunchResult.NotMatched) }, Now, Rules));
        // Ngoài 10 phút không tính
        Assert.Equal(2, FaceRules.RecentFailures(new[] { A(1, FacePunchResult.NotMatched), A(9, FacePunchResult.NotMatched), A(11, FacePunchResult.NotMatched) }, Now, Rules));
        Assert.Equal(FacePunchDirection.In, FaceRules.Direction(false));
        Assert.Equal(FacePunchDirection.Out, FaceRules.Direction(true));
    }

    [Fact]
    public void ParsePhoto_JpegOnlyAndSizeLimit()
    {
        var (photo, err) = FaceRules.ParsePhoto(FakeFaces.Photo, Rules);
        Assert.Null(err);
        Assert.Equal(0xFF, photo![0]);
        Assert.Contains("Thiếu ảnh", FaceRules.ParsePhoto(null, Rules).Error);
        Assert.Contains("Thiếu ảnh", FaceRules.ParsePhoto("data:image/png;base64,iVBORw0KGgo=", Rules).Error);
        Assert.Contains("không đọc được", FaceRules.ParsePhoto("data:image/jpeg;base64,@@@", Rules).Error);
        Assert.Contains("không phải JPEG", FaceRules.ParsePhoto("data:image/jpeg;base64," + Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }), Rules).Error);
        var big = new byte[Rules.FacePhotoMaxKb * 1024 + 1]; big[0] = 0xFF; big[1] = 0xD8; big[2] = 0xFF;
        Assert.Contains("lớn hơn 60 KB", FaceRules.ParsePhoto("data:image/jpeg;base64," + Convert.ToBase64String(big), Rules).Error);
    }

    [Fact]
    public void ParseInputs_TokenNameNote()
    {
        Assert.Equal(new[] { 1.5, -2.0 }, FaceRules.ParseDescriptor("[1.5,-2]"));
        Assert.Null(FaceRules.ParseDescriptor("không phải json"));
        Assert.Null(FaceRules.ParseDescriptor(null));
        var samples = FaceRules.ParseSamples("[{\"Descriptor\":[1,2],\"antiSpoof\":0.9,\"liveness\":0.8},{\"antiSpoof\":0.5}]")!;
        Assert.Equal(2, samples.Count);
        Assert.Equal(0.8m, samples[0].Liveness);
        Assert.Empty(samples[1].Descriptor);
        Assert.Null(FaceRules.ParseSamples("{"));
        var t = FaceRules.NewToken();
        Assert.True(t.Length >= 40);
        Assert.DoesNotContain('=', t);
        Assert.NotEqual(t, FaceRules.NewToken());
        Assert.Equal(64, FaceRules.HashToken(t).Length);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", FaceRules.HashToken("abc"));
        Assert.NotNull(FaceRules.KioskNameError("A"));
        Assert.NotNull(FaceRules.KioskNameError(new string('a', 61)));
        Assert.Null(FaceRules.KioskNameError("Máy 1"));
        Assert.NotNull(FaceRules.NoteError("ngắn"));
        Assert.Null(FaceRules.NoteError("Đã nghỉ việc"));
    }

    [Fact]
    public void ContractEnded_UsesLatestEffectiveVersion()
    {
        var today = new DateTime(2026, 12, 5);
        Assert.False(FaceRules.ContractEnded(Array.Empty<(DateTime, DateTime?)>(), today));
        Assert.False(FaceRules.ContractEnded(new[] { (new DateTime(2025, 1, 1), (DateTime?)null) }, today));
        Assert.True(FaceRules.ContractEnded(new[] { (new DateTime(2025, 1, 1), (DateTime?)new DateTime(2026, 12, 4)) }, today));
        Assert.False(FaceRules.ContractEnded(new[] { (new DateTime(2025, 1, 1), (DateTime?)new DateTime(2026, 12, 5)) }, today));
        // Bản mới (gia hạn) có hiệu lực thì không coi là hết hạn; bản tương lai chưa tính
        Assert.False(FaceRules.ContractEnded(new[] { (new DateTime(2025, 1, 1), (DateTime?)new DateTime(2026, 11, 30)), (new DateTime(2026, 12, 1), (DateTime?)new DateTime(2027, 12, 31)) }, today));
        Assert.True(FaceRules.ContractEnded(new[] { (new DateTime(2025, 1, 1), (DateTime?)new DateTime(2026, 11, 30)), (new DateTime(2027, 1, 1), (DateTime?)null) }, today));
    }

    [Fact]
    public void Protector_RoundTripAndRejectsForeignData()
    {
        var p = new FaceTemplateProtector(new EphemeralDataProtectionProvider());
        var t = new List<double[]> { FakeFaces.Base(1), FakeFaces.Base(2) };
        var data = p.Protect(t);
        var back = p.Unprotect(data)!;
        Assert.Equal(2, back.Count);
        Assert.Equal(FaceRules.DescriptorLength, back[0].Length);
        Assert.Equal((float)t[1][7], (float)back[1][7]);
        // Khóa khác (máy khác) không giải mã được
        Assert.Null(new FaceTemplateProtector(new EphemeralDataProtectionProvider()).Unprotect(data));
        Assert.Throws<ArgumentException>(() => p.Protect(new[] { new double[3], new double[4] }));
        Assert.Contains("1", FaceConsent.Sections(1).Single(s => s.Title == "Thời hạn").Body);
        Assert.Equal(8, FaceConsent.Sections(30).Length); // + 2 mục SPEC 3.25-06 (nhận ra không chọn tên; điện thoại và khi mất mạng)
    }
}

/// <summary>Test trên CSDL: máy chấm công, đăng ký, chấm, lượt chờ duyệt, rút lại, xóa, dọn dữ liệu, ảnh, dữ liệu mẫu; HTTP.</summary>
[Collection("Database")]
public class FaceAttendanceTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly string PasswordHash = PasswordUtil.Hash("123456");
    private static readonly DateTime Day = new(2026, 11, 10);
    private static int _seq;

    private readonly Phase8DatabaseFixture _f;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(8));
    private readonly FaceTemplateProtector _protector = new(new EphemeralDataProtectionProvider());

    public FaceAttendanceTests(Phase8DatabaseFixture f)
    {
        _f = f;
        DBUtil.Init(f.ConnectionString);
    }

    private sealed record Branch(int CinemaId, User Cashier, User Gate, User ShiftManager, User Manager);

    private Branch NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Khuôn mặt {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User NewUser(string prefix, string role)
        {
            var email = $"{prefix}{n}.face@fpolycinema.vn";
            UserDAL.Insert(new User
            {
                Email = email, FullName = $"{StatusDisplay.RoleLabel(role)} Mặt {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
                BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordHash, CreatedAt = _clock.Now,
            });
            return UserDAL.GetByEmail(email)!;
        }
        return new Branch(cinema, NewUser("tn", Roles.POSCashier), NewUser("sv", Roles.TicketInspector), NewUser("qlc", Roles.ShiftManager), NewUser("qlr", Roles.Manager));
    }

    private KioskService Kiosks() => new(_clock);
    private FaceAttendanceService Face() => new(_clock, _rules, _protector);
    private AttendanceService Attendance() => new(_clock, _rules);
    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;
    private static JsonElement Details(BusinessRuleException e) => JsonSerializer.SerializeToElement(e.Details);

    private AttendanceKiosk Kiosk(Branch b) => Kiosks().Register(b.CinemaId, "Máy phòng nhân viên", b.Manager.Id, b.CinemaId).Kiosk;

    private double[] Enroll(Branch b, AttendanceKiosk k, User u, int seed)
    {
        var face = FakeFaces.Base(seed);
        Face().Enroll(k, b.ShiftManager.Id, u.Id, true, FakeFaces.Samples(face, seed * 10), FakeFaces.Photo);
        return face;
    }

    private static List<string> Audits(string action, string entityId) =>
        AuditLogDAL.GetAll().Where(a => a.Action == action && a.EntityId == entityId).Select(a => a.Detail ?? string.Empty).ToList();

    [Fact]
    public void Kiosk_RegisterStoresHashOnlyRevokeAndScope()
    {
        var b = NewBranch();
        var other = NewBranch();
        var svc = Kiosks();
        var r = svc.Register(b.CinemaId, "  Máy tính bảng  ", b.Manager.Id, b.CinemaId);
        var stored = AttendanceKioskDAL.GetById(r.Kiosk.Id)!;
        Assert.Equal("Máy tính bảng", stored.Name);
        Assert.Equal(FaceRules.HashToken(r.Token), stored.TokenHash);
        Assert.NotEqual(r.Token, stored.TokenHash);
        Assert.Equal(r.Kiosk.Id, KioskService.Find(r.Token)!.Id);
        Assert.Null(KioskService.Find("sai"));
        Assert.Null(KioskService.Find(null));
        Assert.Single(Audits(AuditAction.KioskRegistered, r.Kiosk.Id.ToString()));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Register(b.CinemaId, "A", b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Register(other.CinemaId, "Máy rạp khác", b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Revoke(r.Kiosk.Id, other.Manager.Id, other.CinemaId)));
        svc.Revoke(r.Kiosk.Id, b.Manager.Id, b.CinemaId);
        Assert.Null(KioskService.Find(r.Token));
        Assert.Equal(ErrorCodes.KioskRequired, Code(() => svc.Require(r.Token)));
        Assert.Equal(403, ErrorCodes.HttpStatusOf(ErrorCodes.KioskRequired));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Revoke(r.Kiosk.Id, b.Manager.Id, b.CinemaId)));
        Assert.Single(Audits(AuditAction.KioskRevoked, r.Kiosk.Id.ToString()));
    }

    [Fact]
    public void Enroll_WitnessConsentSamplesDuplicateEncryptedReplace()
    {
        var b = NewBranch();
        var k = Kiosk(b);
        var svc = Face();
        var me = FakeFaces.Base(101);
        var samples = FakeFaces.Samples(me, 1000);
        // Người chứng kiến phải là quản lý của rạp, khác người đăng ký; nhân viên phải tự đồng ý
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Enroll(k, b.Cashier.Id, b.Gate.Id, true, samples, FakeFaces.Photo)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Enroll(k, NewBranch().ShiftManager.Id, b.Gate.Id, true, samples, FakeFaces.Photo)));
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Enroll(k, b.ShiftManager.Id, b.ShiftManager.Id, true, samples, FakeFaces.Photo)));
        var consent = Assert.Throws<BusinessRuleException>(() => svc.Enroll(k, b.ShiftManager.Id, b.Gate.Id, false, samples, FakeFaces.Photo));
        Assert.Equal(ErrorCodes.ValidationFailed, consent.Code);
        Assert.True(Details(consent).TryGetProperty("consent", out _));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Enroll(k, b.ShiftManager.Id, b.Gate.Id, true, samples, null)));
        Assert.Equal(ErrorCodes.FaceNotAllowed, Code(() => svc.Enroll(k, b.ShiftManager.Id, b.Gate.Id, true, FakeFaces.Samples(me, 1000, count: 2), FakeFaces.Photo)));
        var spoof = Assert.Throws<BusinessRuleException>(() => svc.Enroll(k, b.ShiftManager.Id, b.Gate.Id, true, FakeFaces.Samples(me, 1000, anti: 0.1m), FakeFaces.Photo));
        Assert.Equal(3, Details(spoof).GetProperty("reasons").GetArrayLength());

        var e = svc.Enroll(k, b.ShiftManager.Id, b.Gate.Id, true, samples, FakeFaces.Photo);
        Assert.Equal(b.Gate.FullName, e.UserName);
        var row = FaceEnrollmentDAL.ByUser(b.Gate.Id)!;
        Assert.Equal(FaceConsent.Version, row.ConsentVersion);
        Assert.Equal(b.ShiftManager.Id, row.WitnessedBy);
        Assert.Equal(k.Id, row.KioskId);
        Assert.Equal(3, row.TemplateCount);
        Assert.Equal(FaceRules.Model, row.Model);
        // Mẫu đã mã hóa: chỉ giải mã được bằng đúng khóa
        Assert.Equal(3, _protector.Unprotect(row.Templates)!.Count);
        Assert.Null(new FaceTemplateProtector(new EphemeralDataProtectionProvider()).Unprotect(row.Templates));
        Assert.Contains(b.ShiftManager.FullName, Assert.Single(Audits(AuditAction.FaceEnrolled, row.Id.ToString())));

        // Người khác đăng ký bằng chính khuôn mặt này thì bị chặn, nêu tên người đã đăng ký
        var dup = Assert.Throws<BusinessRuleException>(() => svc.Enroll(k, b.ShiftManager.Id, b.Cashier.Id, true, FakeFaces.Samples(me, 2000), FakeFaces.Photo));
        Assert.Equal(ErrorCodes.FaceNotAllowed, dup.Code);
        Assert.Contains(b.Gate.FullName, dup.Message);
        // Đăng ký lại thay mẫu cũ
        svc.Enroll(k, b.Manager.Id, b.Gate.Id, true, FakeFaces.Samples(me, 3000), FakeFaces.Photo);
        Assert.Single(FaceEnrollmentDAL.GetAll().Where(x => x.UserId == b.Gate.Id));
        Assert.Equal(b.Manager.Id, FaceEnrollmentDAL.ByUser(b.Gate.Id)!.WitnessedBy);
        var page = svc.EnrollPage(k, b.ShiftManager.Id);
        Assert.DoesNotContain(page.Staff, c => c.UserId == b.ShiftManager.Id);
        Assert.True(page.Staff.Single(c => c.UserId == b.Gate.Id).Enrolled);
    }

    [Fact]
    public void Punch_MatchOpensThenClosesWithSourceFace_SelfClockBlocked()
    {
        var b = NewBranch();
        var k = Kiosk(b);
        var svc = Face();
        var me = Enroll(b, k, b.Gate, 201);
        Assert.Equal(ErrorCodes.FaceNotAllowed, Code(() => Attendance().ClockIn(b.Gate.Id, b.CinemaId)));
        Assert.True(FaceAttendanceService.IsEnrolled(b.Gate.Id));

        var r = svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 5)), 0.92m, 0.88m, FakeFaces.Photo);
        Assert.Equal(FacePunchDirection.In, r.Direction);
        var open = AttendanceDAL.GetOpenByUser(b.Gate.Id)!;
        Assert.Equal(AttendanceSource.Face, open.Source);
        Assert.Equal(_clock.Now, open.ClockInAt);
        AttendanceService.RequireClockedIn(b.Gate.Id, b.CinemaId, _clock.Now, _rules, "thử");
        var punches = FacePunchDAL.GetAll().Where(p => p.UserId == b.Gate.Id).ToList();
        var first = Assert.Single(punches);
        Assert.Equal(FacePunchResult.Matched, first.Result);
        Assert.Equal(open.Id, first.AttendanceId);
        Assert.NotNull(first.Photo);
        Assert.Equal(0.92m, first.AntiSpoof);

        _clock.Now = _clock.Now.AddHours(8);
        var outR = svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 6)), 0.9m, 0.9m, FakeFaces.Photo);
        Assert.Equal(FacePunchDirection.Out, outR.Direction);
        Assert.Null(AttendanceDAL.GetOpenByUser(b.Gate.Id));
        Assert.Equal(_clock.Now, AttendanceDAL.GetById(open.Id)!.ClockOutAt);
        _clock.Now = _clock.Now.AddMinutes(15);
        // Người chưa đăng ký, người rạp khác, ảnh sai
        Assert.Equal(ErrorCodes.FaceNotAllowed, Code(() => svc.Punch(k, b.Cashier.Id, FakeFaces.Json(me), 0.9m, 0.9m, FakeFaces.Photo)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Punch(k, NewBranch().Gate.Id, FakeFaces.Json(me), 0.9m, 0.9m, FakeFaces.Photo)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Punch(k, b.Gate.Id, FakeFaces.Json(me), 0.9m, 0.9m, "data:image/png;base64,AA==")));
        // Mẫu không giải mã được (khóa đổi) thì phải đăng ký lại
        var lost = new FaceAttendanceService(_clock, _rules, new FaceTemplateProtector(new EphemeralDataProtectionProvider()));
        Assert.Contains("đăng ký lại", Assert.Throws<BusinessRuleException>(() => lost.Punch(k, b.Gate.Id, FakeFaces.Json(me), 0.9m, 0.9m, FakeFaces.Photo)).Message);
        // Rút lại đồng ý: xóa thật mẫu, tự bấm được lại
        svc.Withdraw(b.Gate.Id);
        Assert.Null(FaceEnrollmentDAL.ByUser(b.Gate.Id));
        Assert.Single(Audits(AuditAction.FaceConsentWithdrawn, b.Gate.Id.ToString()));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Withdraw(b.Gate.Id)));
        Attendance().ClockIn(b.Gate.Id, b.CinemaId);
    }

    [Fact]
    public void Punch_HoldingOpenCashDrawer_CardWarnsAndServerBlocksBeforeMatching()
    {
        var b = NewBranch();
        var k = Kiosk(b);
        var svc = Face();
        var me = Enroll(b, k, b.Cashier, 251);
        Assert.Equal(FacePunchDirection.In, svc.Punch(k, b.Cashier.Id, FakeFaces.Json(FakeFaces.Shot(me, 1)), 0.9m, 0.9m, FakeFaces.Photo).Direction);
        Assert.Null(svc.Home(k).Staff.Single(c => c.UserId == b.Cashier.Id).CashTerminal);

        int drawer = PosShiftDAL.Insert(new PosShift { UserId = b.Cashier.Id, CinemaId = b.CinemaId, TerminalCode = "POS-07", OpenedAt = _clock.Now, OpeningCashFloat = 500_000, Status = ShiftStatus.Open });
        _clock.Now = _clock.Now.AddMinutes(15);
        // Thẻ tên báo ngay (UI P12-04)
        var card = svc.Home(k).Staff.Single(c => c.UserId == b.Cashier.Id);
        Assert.Equal("POS-07", card.CashTerminal);
        // Máy chủ chặn trước khi so mặt: không ghi lần thử nào, lượt chấm vẫn mở
        int before = FacePunchDAL.GetAll().Count(p => p.UserId == b.Cashier.Id);
        var e = Assert.Throws<BusinessRuleException>(() => svc.Punch(k, b.Cashier.Id, FakeFaces.Json(FakeFaces.Base(9)), 0.9m, 0.9m, FakeFaces.Photo));
        Assert.Equal(ErrorCodes.CashShiftStillOpen, e.Code);
        Assert.Equal(AttendanceService.CashShiftOpenMessage("POS-07"), e.Message);
        Assert.Equal(before, FacePunchDAL.GetAll().Count(p => p.UserId == b.Cashier.Id));
        Assert.NotNull(AttendanceDAL.GetOpenByUser(b.Cashier.Id));

        // Đóng két rồi thì ra ca bình thường
        var row = PosShiftDAL.GetById(drawer)!;
        row.Status = ShiftStatus.Closed;
        row.ClosedAt = _clock.Now;
        PosShiftDAL.Update(row);
        Assert.Null(svc.Home(k).Staff.Single(c => c.UserId == b.Cashier.Id).CashTerminal);
        _clock.Now = _clock.Now.AddHours(1);
        Assert.Equal(FacePunchDirection.Out, svc.Punch(k, b.Cashier.Id, FakeFaces.Json(FakeFaces.Shot(me, 2)), 0.9m, 0.9m, FakeFaces.Photo).Direction);
    }

    [Fact]
    public void Punch_RepeatWithinMinutes_RefusedBeforeMatching_CardSaysWhenToPunchAgain()
    {
        var b = NewBranch();
        var k = Kiosk(b);
        var svc = Face();
        var me = Enroll(b, k, b.Gate, 271);
        var inAt = _clock.Now;
        Assert.Equal(FacePunchDirection.In, svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 1)), 0.9m, 0.9m, FakeFaces.Photo).Direction);

        // Bấm lại ngay: thẻ báo, máy chủ chặn trước khi so mặt, không ghi lần thử, lượt vẫn mở (SPEC 3.20-16, UI P12-05)
        _clock.Now = inAt.AddMinutes(3);
        var card = svc.Home(k).Staff.Single(c => c.UserId == b.Gate.Id);
        Assert.Equal(new AttendanceRules.LastPunch(inAt, true), card.Recent);
        Assert.Equal("Bạn vừa vào ca lúc 08:00. Muốn ra ca thì chấm lại từ 08:10.", card.RecentMessage);
        int before = FacePunchDAL.GetAll().Count(p => p.UserId == b.Gate.Id);
        var e = Assert.Throws<BusinessRuleException>(() => svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 2)), 0.9m, 0.9m, FakeFaces.Photo));
        Assert.Equal((ErrorCodes.InvalidTransition, card.RecentMessage), (e.Code, e.Message));
        Assert.Equal(before, FacePunchDAL.GetAll().Count(p => p.UserId == b.Gate.Id));
        Assert.Null(AttendanceDAL.GetOpenByUser(b.Gate.Id)!.ClockOutAt);
        // Không khớp mặt cũng không tính lần thử khi còn trong khoảng chặn
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Base(9)), 0.9m, 0.9m, FakeFaces.Photo)));
        Assert.Equal(before, FacePunchDAL.GetAll().Count(p => p.UserId == b.Gate.Id));

        // Hết 10 phút thì chấm được, là ra ca; ra ca xong bấm lại cũng bị chặn
        _clock.Now = inAt.AddMinutes(10);
        Assert.Null(svc.Home(k).Staff.Single(c => c.UserId == b.Gate.Id).RecentMessage);
        Assert.Equal(FacePunchDirection.Out, svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 3)), 0.9m, 0.9m, FakeFaces.Photo).Direction);
        _clock.Now = inAt.AddMinutes(12);
        Assert.Equal("Bạn vừa ra ca lúc 08:10. Muốn vào ca lại thì chấm từ 08:20.",
            Assert.Throws<BusinessRuleException>(() => svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 4)), 0.9m, 0.9m, FakeFaces.Photo)).Message);
        Assert.Null(AttendanceDAL.GetOpenByUser(b.Gate.Id));
    }

    [Fact]
    public void Punch_AfterForgottenClockOut_IsClockIn_OldMarkedMissed()
    {
        var b = NewBranch();
        var k = Kiosk(b);
        var svc = Face();
        var me = Enroll(b, k, b.Gate, 281);
        var inAt = _clock.Now;
        Assert.Equal(FacePunchDirection.In, svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 1)), 0.9m, 0.9m, FakeFaces.Photo).Direction);
        var first = AttendanceDAL.GetOpenByUser(b.Gate.Id)!;

        // Quên ra ca, sáng hôm sau tới chấm: thẻ không còn "đang trong ca", lần chấm là vào ca (SPEC 3.17-20)
        _clock.Now = inAt.AddDays(1);
        Assert.False(svc.Home(k).Staff.Single(c => c.UserId == b.Gate.Id).Working);
        var r = svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 2)), 0.9m, 0.9m, FakeFaces.Photo);
        Assert.Equal((FacePunchDirection.In, (DateTime?)inAt), (r.Direction, r.MissedFrom));
        var old = AttendanceDAL.GetById(first.Id)!;
        Assert.Equal(((DateTime?)null, (DateTime?)_clock.Now), (old.ClockOutAt, old.MissedOutAt));
        var now = AttendanceDAL.GetOpenByUser(b.Gate.Id)!;
        Assert.NotEqual(first.Id, now.Id);
        Assert.Equal(_clock.Now, now.ClockInAt);
        Assert.Equal(now.Id, FacePunchDAL.GetAll().Where(p => p.UserId == b.Gate.Id && p.Result == FacePunchResult.Matched).OrderBy(p => p.Id).Last().AttendanceId);
    }

    [Fact]
    public void NotMatched_ThreeTimesThenSubmitPendingApproveOrReject()
    {
        var b = NewBranch();
        var k = Kiosk(b);
        var svc = Face();
        Enroll(b, k, b.Gate, 301);
        var stranger = FakeFaces.Json(FakeFaces.Base(999));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Submit(k, b.Gate.Id, FakeFaces.Photo)));
        for (int left = 2; left >= 0; left--)
        {
            var ex = Assert.Throws<BusinessRuleException>(() => svc.Punch(k, b.Gate.Id, stranger, 0.9m, 0.9m, FakeFaces.Photo));
            Assert.Equal(ErrorCodes.FaceNotMatched, ex.Code);
            Assert.Equal(422, ErrorCodes.HttpStatusOf(ex.Code));
            Assert.Equal(left, Details(ex).GetProperty("attemptsLeft").GetInt32());
            Assert.Equal(left == 0, Details(ex).GetProperty("canSubmit").GetBoolean());
            _clock.Now = _clock.Now.AddMinutes(1);
        }
        Assert.Equal(3, FacePunchDAL.GetAll().Count(p => p.UserId == b.Gate.Id && p.Result == FacePunchResult.NotMatched && p.Photo != null));
        // Hết lượt: không so nữa (không ghi thêm lần thử)
        Assert.True(Details(Assert.Throws<BusinessRuleException>(() => svc.Punch(k, b.Gate.Id, stranger, 0.9m, 0.9m, FakeFaces.Photo))).GetProperty("canSubmit").GetBoolean());
        Assert.Equal(3, FacePunchDAL.GetAll().Count(p => p.UserId == b.Gate.Id));

        var p = svc.Submit(k, b.Gate.Id, FakeFaces.Photo);
        Assert.Equal(FacePunchResult.Pending, p.Result);
        Assert.Equal(FacePunchDirection.In, p.Direction);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Submit(k, b.Gate.Id, FakeFaces.Photo)));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Punch(k, b.Gate.Id, stranger, 0.9m, 0.9m, FakeFaces.Photo)));
        // Lượt chờ duyệt chưa tính là đang làm
        Assert.Equal(ErrorCodes.ClockInRequired, Code(() => AttendanceService.RequireClockedIn(b.Gate.Id, b.CinemaId, _clock.Now, _rules, "thử")));
        Assert.Equal(1, FaceAttendanceService.PendingCount(b.CinemaId));
        var card = svc.Home(k).Staff.Single(c => c.UserId == b.Gate.Id);
        Assert.True(card.Pending);

        // Duyệt: không duyệt lượt của chính mình, quản lý rạp khác không thấy
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Approve(p.Id, b.Gate.Id, b.CinemaId)));
        var stranger2 = NewBranch();
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Approve(p.Id, stranger2.Manager.Id, stranger2.CinemaId)));
        _clock.Now = _clock.Now.AddMinutes(15);
        var a = svc.Approve(p.Id, b.ShiftManager.Id, b.CinemaId);
        Assert.Equal(p.AttemptAt, a.ClockInAt);
        Assert.Equal(AttendanceSource.Face, a.Source);
        var decided = FacePunchDAL.GetById(p.Id)!;
        Assert.Equal(FacePunchResult.Approved, decided.Result);
        Assert.Equal(a.Id, decided.AttendanceId);
        Assert.Equal(b.ShiftManager.Id, decided.DecidedBy);
        Assert.Single(Audits(AuditAction.FacePunchApproved, p.Id.ToString()));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Approve(p.Id, b.ShiftManager.Id, b.CinemaId)));
        AttendanceService.RequireClockedIn(b.Gate.Id, b.CinemaId, _clock.Now, _rules, "thử");

        // Ra ca: lại không khớp 3 lần rồi gửi duyệt; từ chối phải có lý do
        _clock.Now = _clock.Now.AddHours(7);
        for (int i = 0; i < 3; i++) Assert.Throws<BusinessRuleException>(() => svc.Punch(k, b.Gate.Id, stranger, 0.9m, 0.9m, FakeFaces.Photo));
        var outP = svc.Submit(k, b.Gate.Id, FakeFaces.Photo);
        Assert.Equal(FacePunchDirection.Out, outP.Direction);
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Reject(outP.Id, "ngắn", b.Manager.Id, b.CinemaId)));
        svc.Reject(outP.Id, "Ảnh không rõ mặt, nhờ quản lý sửa giờ ra", b.Manager.Id, b.CinemaId);
        Assert.Equal(FacePunchResult.Rejected, FacePunchDAL.GetById(outP.Id)!.Result);
        Assert.Contains("Ảnh không rõ mặt", Assert.Single(Audits(AuditAction.FacePunchRejected, outP.Id.ToString())));
        Assert.NotNull(AttendanceDAL.GetOpenByUser(b.Gate.Id));
        // Gửi lại rồi duyệt chiều ra: giờ ra bằng giờ gửi
        for (int i = 0; i < 3; i++) { _clock.Now = _clock.Now.AddMinutes(1); Assert.Throws<BusinessRuleException>(() => svc.Punch(k, b.Gate.Id, stranger, 0.9m, 0.9m, FakeFaces.Photo)); }
        var out2 = svc.Submit(k, b.Gate.Id, FakeFaces.Photo);
        var closed = svc.Approve(out2.Id, b.Manager.Id, b.CinemaId);
        Assert.Equal(out2.AttemptAt, closed.ClockOutAt);
    }

    [Fact]
    public void DeleteLockSweep_RemoveTemplatesAndOldPhotos()
    {
        var b = NewBranch();
        var k = Kiosk(b);
        var svc = Face();
        Enroll(b, k, b.Gate, 401);
        Enroll(b, k, b.Cashier, 402);
        var extra = NewBranch();
        // Quản lý xóa mẫu phải có lý do, đúng phạm vi
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.DeleteEnrollment(b.Gate.Id, "x", b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.DeleteEnrollment(b.Gate.Id, "Nhân viên yêu cầu", extra.Manager.Id, extra.CinemaId)));
        svc.DeleteEnrollment(b.Gate.Id, "Nhân viên yêu cầu xóa", b.Manager.Id, b.CinemaId);
        Assert.False(FaceAttendanceService.IsEnrolled(b.Gate.Id));
        Assert.Contains("Nhân viên yêu cầu xóa", Assert.Single(Audits(AuditAction.FaceEnrollmentDeleted, b.Gate.Id.ToString())));

        // Khóa tài khoản thì xóa ngay
        new StaffService(_clock, Microsoft.Extensions.Options.Options.Create(new AuthOptions()), new CapturingEmailSender())
            .SetActive(b.Cashier.Id, false, b.Manager.Id, b.CinemaId);
        Assert.False(FaceAttendanceService.IsEnrolled(b.Cashier.Id));
        Assert.Contains("khóa", Assert.Single(Audits(AuditAction.FaceEnrollmentDeleted, b.Cashier.Id.ToString())));

        // Hết hợp đồng: dọn khi mở trang
        Enroll(b, k, b.Gate, 403);
        EmploymentContractDAL.Insert(new EmploymentContract
        {
            UserId = b.Gate.Id, ContractType = ContractType.FixedTerm, PartTimeWork = true, WageType = WageType.Hourly, BaseRate = 26_000, NormalDailyHours = 8,
            StartDate = Day.AddYears(-1), EndDate = Day.AddDays(-1), EffectiveDate = Day.AddYears(-1), CreatedBy = b.Manager.Id, CreatedAt = Day.AddYears(-1),
        });
        // Ảnh lượt chấm cũ hơn 30 ngày bị xóa, lượt vẫn giữ
        var old = new FacePunch { KioskId = k.Id, CinemaId = b.CinemaId, UserId = b.ShiftManager.Id, AttemptAt = _clock.Now.AddDays(-31), Result = FacePunchResult.NotMatched, Photo = new byte[] { 0xFF, 0xD8, 0xFF } };
        FacePunchDAL.Insert(old);
        var recent = new FacePunch { KioskId = k.Id, CinemaId = b.CinemaId, UserId = b.ShiftManager.Id, AttemptAt = _clock.Now.AddDays(-29), Result = FacePunchResult.NotMatched, Photo = new byte[] { 0xFF, 0xD8, 0xFF } };
        FacePunchDAL.Insert(recent);
        svc.Manage(b.CinemaId, b.CinemaId, null);
        Assert.False(FaceAttendanceService.IsEnrolled(b.Gate.Id));
        Assert.Contains(Audits(AuditAction.FaceEnrollmentDeleted, b.Gate.Id.ToString()), d => d.Contains("hợp đồng"));
        var purged = FacePunchDAL.GetById(old.Id)!;
        Assert.Null(purged.Photo);
        Assert.Equal(_clock.Now, purged.PhotoPurgedAt);
        Assert.NotNull(FacePunchDAL.GetById(recent.Id)!.Photo);
    }

    [Fact]
    public void Photos_ScopeAndAudit_ManagePage()
    {
        var b = NewBranch();
        var k = Kiosk(b);
        var svc = Face();
        var me = Enroll(b, k, b.Gate, 501);
        svc.Punch(k, b.Gate.Id, FakeFaces.Json(FakeFaces.Shot(me, 1)), 0.9m, 0.9m, FakeFaces.Photo);
        var p = FacePunchDAL.GetAll().Single(x => x.UserId == b.Gate.Id);
        var other = NewBranch();
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.PunchPhoto(p.Id, other.Manager.Id, other.CinemaId)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.ReferencePhoto(b.Gate.Id, other.Manager.Id, other.CinemaId)));
        Assert.Equal(0xFF, svc.PunchPhoto(p.Id, b.ShiftManager.Id, b.CinemaId)[0]);
        Assert.Equal(0xFF, svc.ReferencePhoto(b.Gate.Id, b.ShiftManager.Id, null)[0]);
        Assert.Single(Audits(AuditAction.FacePhotoViewed, p.Id.ToString()));
        Assert.Single(Audits(AuditAction.FacePhotoViewed, b.Gate.Id.ToString()));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.ReferencePhoto(b.Cashier.Id, b.Manager.Id, b.CinemaId)));

        var m = svc.Manage(null, b.CinemaId, null);
        Assert.Equal(b.CinemaId, m.CinemaId);
        Assert.Single(m.Kiosks);
        Assert.NotNull(m.Staff.Single(s => s.User.Id == b.Gate.Id).Enrollment);
        Assert.Null(m.Staff.Single(s => s.User.Id == b.Cashier.Id).Enrollment);
        Assert.Single(m.Recent);
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Manage(other.CinemaId, b.CinemaId, null)));
        Assert.NotNull(svc.Mine(b.Gate.Id).Enrollment);
        Assert.Equal(b.ShiftManager.FullName, svc.Mine(b.Gate.Id).WitnessName);
        Assert.Null(svc.Mine(b.Cashier.Id).Enrollment);
    }

    [Fact]
    public void Seed_RevokedKioskPerCinemaEnrolledDemoUserPendingPunch()
    {
        var cinemas = CinemaDAL.GetAll().Where(c => !c.Name.StartsWith("FPoly Khuôn mặt")).Select(c => c.Id).Take(SeedCatalog.Cinemas.Length).ToList();
        foreach (var c in cinemas) Assert.Contains(AttendanceKioskDAL.ByCinema(c), x => x.RevokedAt != null);
        var face2 = UserDAL.GetByEmail(SeedCatalog.FaceEmail)!;
        Assert.Equal(cinemas[1], face2.CinemaId);
        var e = FaceEnrollmentDAL.ByUser(face2.Id)!;
        Assert.Equal(3, e.TemplateCount);
        Assert.Equal(UserDAL.GetByEmail("shift2@fpolycinema.vn")!.Id, e.WitnessedBy);
        Assert.NotNull(FaceEnrollmentDAL.ReferencePhoto(face2.Id)!.Value.Photo);
        var punches = FacePunchDAL.GetAll().Where(p => p.UserId == face2.Id).ToList();
        Assert.Single(punches, p => p.Result == FacePunchResult.Pending && !p.Offline);
        // Một lần gửi bù khi mất mạng đang chờ duyệt (SPEC 3.25-11)
        Assert.Single(punches, p => p.Result == FacePunchResult.Pending && p.Offline && p.ClientPunchId == "seed-offline-0001");
        Assert.Contains(punches, p => p.Result == FacePunchResult.NotMatched);
        Assert.Contains(punches, p => p.Result == FacePunchResult.Matched && p.AttendanceId != null);
        Assert.Contains(AttendanceDAL.GetAll(), a => a.UserId == face2.Id && a.Source == AttendanceSource.Face);
        // Nhân viên dùng trong kịch bản bán vé, soát vé, bếp vẫn tự bấm được
        foreach (var email in new[] { "cashier@fpolycinema.vn", "gate@fpolycinema.vn", "shift@fpolycinema.vn", "cashier2@fpolycinema.vn", "gate2@fpolycinema.vn", "shift2@fpolycinema.vn", "manager@fpolycinema.vn" })
            Assert.False(FaceAttendanceService.IsEnrolled(UserDAL.GetByEmail(email)!.Id), email);
    }

    // ------------------------------------------------------------------ HTTP

    private static async Task<(HttpStatusCode Status, JsonElement Json)> PostJson(HttpClient c, string token, string url, params (string Key, string Value)[] body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(body.ToDictionary(x => x.Key, x => x.Value)) };
        req.Headers.Add("X-Requested-With", "XMLHttpRequest");
        req.Headers.Add("Accept", "application/json");
        req.Headers.Add("RequestVerificationToken", token);
        var res = await c.SendAsync(req);
        return (res.StatusCode, JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone());
    }

    [Fact]
    public async Task Http_KioskRegisterEnrollPunchManage()
    {
        var b = NewBranch();
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);

        // Trình duyệt chưa đăng ký: trang hướng dẫn; thao tác bị chặn KIOSK_REQUIRED
        var gate = await ScopeAndApprovalTests.Login(f, b.Gate.Email);
        var html = WebUtility.HtmlDecode(await (await gate.GetAsync("/kiosk/attendance")).Content.ReadAsStringAsync());
        Assert.Contains("Trình duyệt này chưa là máy chấm công", html);
        var token = await ScopeAndApprovalTests.Csrf(gate, "/pos/attendance");
        Assert.Equal((HttpStatusCode.Forbidden, (string?)ErrorCodes.KioskRequired),
            await ScopeAndApprovalTests.Post(gate, token, "/kiosk/attendance/punch", ("userId", b.Gate.Id.ToString()), ("descriptor", "[]"), ("antiSpoof", "0.9"), ("liveness", "0.9")));
        Assert.Contains("AccessDenied", (await gate.GetAsync("/ops/face-attendance")).Headers.Location!.ToString());

        // Quản lý ca xem được nhưng không đăng ký máy
        var supervisor = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        token = await ScopeAndApprovalTests.Csrf(supervisor, "/ops/face-attendance");
        Assert.Equal(HttpStatusCode.Forbidden, (await ScopeAndApprovalTests.Post(supervisor, token, "/ops/face-attendance/kiosks", ("cinemaId", b.CinemaId.ToString()), ("name", "Máy thử"))).Status);

        // Quản lý rạp đăng ký trình duyệt này làm máy: cookie HttpOnly
        var manager = await ScopeAndApprovalTests.Login(f, b.Manager.Email);
        token = await ScopeAndApprovalTests.Csrf(manager, "/ops/face-attendance");
        var req = new HttpRequestMessage(HttpMethod.Post, "/ops/face-attendance/kiosks") { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["cinemaId"] = b.CinemaId.ToString(), ["name"] = "Máy phòng nhân viên" }) };
        req.Headers.Add("X-Requested-With", "XMLHttpRequest");
        req.Headers.Add("RequestVerificationToken", token);
        var reg = await manager.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, reg.StatusCode);
        var setCookie = string.Join(";", reg.Headers.GetValues("Set-Cookie"));
        Assert.Contains(KioskService.CookieName + "=", setCookie);
        Assert.Contains("httponly", setCookie.ToLowerInvariant());
        html = WebUtility.HtmlDecode(await (await manager.GetAsync($"/ops/face-attendance?cinemaId={b.CinemaId}")).Content.ReadAsStringAsync());
        Assert.Contains("Trình duyệt này là máy \"Máy phòng nhân viên\"", html);
        Assert.Contains("/kiosk/attendance/enroll", html);

        // Đăng ký khuôn mặt cho nhân viên soát vé, quản lý rạp là người chứng kiến
        html = WebUtility.HtmlDecode(await (await manager.GetAsync("/kiosk/attendance/enroll")).Content.ReadAsStringAsync());
        Assert.Contains("Tôi đã đọc và đồng ý", html);
        Assert.Contains($"data-user=\"{b.Gate.Id}\"", html);
        token = Regex.Match(html, "<meta name=\"csrf-token\" content=\"([^\"]+)\"").Groups[1].Value;
        var me = FakeFaces.Base(601);
        var (st, js) = await PostJson(manager, token, "/kiosk/attendance/enroll", ("userId", b.Gate.Id.ToString()), ("consent", "false"), ("samples", FakeFaces.Samples(me, 6000)), ("photo", FakeFaces.Photo));
        Assert.Equal(HttpStatusCode.BadRequest, st);
        Assert.Equal(ErrorCodes.ValidationFailed, js.GetProperty("error").GetProperty("code").GetString());
        (st, js) = await PostJson(manager, token, "/kiosk/attendance/enroll", ("userId", b.Gate.Id.ToString()), ("consent", "true"), ("samples", FakeFaces.Samples(me, 6000)), ("photo", FakeFaces.Photo));
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Contains(b.Gate.FullName, js.GetProperty("data").GetProperty("message").GetString());

        // Máy chấm công: danh sách tên, chấm đạt thì vào ca
        html = WebUtility.HtmlDecode(await (await manager.GetAsync("/kiosk/attendance")).Content.ReadAsStringAsync());
        Assert.Contains("Hoặc chọn tên của bạn để chấm công", html);
        Assert.Contains("Chấm bằng khuôn mặt", html);
        Assert.Contains("Chấm công trên tài khoản của bạn", html);
        Assert.Contains("/lib/human/", await (await manager.GetAsync("/js/pages/face.js")).Content.ReadAsStringAsync());
        var model = await manager.GetAsync("/lib/human/models/faceres.bin");
        Assert.Equal(HttpStatusCode.OK, model.StatusCode);
        // Không khớp: 422 kèm số lần còn lại
        (st, js) = await PostJson(manager, token, "/kiosk/attendance/punch", ("userId", b.Gate.Id.ToString()), ("descriptor", FakeFaces.Json(FakeFaces.Base(8))),
            ("antiSpoof", "0.93"), ("liveness", "0.9"), ("photo", FakeFaces.Photo));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, st);
        Assert.Equal(ErrorCodes.FaceNotMatched, js.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(2, js.GetProperty("error").GetProperty("details").GetProperty("attemptsLeft").GetInt32());
        (st, js) = await PostJson(manager, token, "/kiosk/attendance/punch", ("userId", b.Gate.Id.ToString()), ("descriptor", FakeFaces.Json(FakeFaces.Shot(me, 7))),
            ("antiSpoof", "0.93"), ("liveness", "0.9"), ("photo", FakeFaces.Photo));
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Equal(FacePunchDirection.In, js.GetProperty("data").GetProperty("direction").GetString());
        Assert.Equal(AttendanceSource.Face, AttendanceDAL.GetOpenByUser(b.Gate.Id)!.Source);
        // Bấm lại ngay: 409, thẻ tên báo vừa vào ca (SPEC 3.20-16)
        (st, js) = await PostJson(manager, token, "/kiosk/attendance/punch", ("userId", b.Gate.Id.ToString()), ("descriptor", FakeFaces.Json(FakeFaces.Shot(me, 8))),
            ("antiSpoof", "0.93"), ("liveness", "0.9"), ("photo", FakeFaces.Photo));
        Assert.Equal(HttpStatusCode.Conflict, st);
        Assert.Contains("Bạn vừa vào ca lúc", js.GetProperty("error").GetProperty("message").GetString());
        Assert.Contains("data-blocked=\"Bạn vừa vào ca lúc", WebUtility.HtmlDecode(await (await manager.GetAsync("/kiosk/attendance")).Content.ReadAsStringAsync()));
        Assert.NotNull(AttendanceDAL.GetOpenByUser(b.Gate.Id));

        // Nhân viên đã đăng ký không tự bấm trên tài khoản, kể cả trên máy của rạp; trang chấm công hiện khối khuôn mặt
        var atKiosk = await ScopeAndApprovalTests.Login(f, b.Gate.Email, Regex.Match(setCookie, KioskService.CookieName + "=([^;]+)").Groups[1].Value);
        token = await ScopeAndApprovalTests.Csrf(atKiosk, "/pos/attendance");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.FaceNotAllowed), await ScopeAndApprovalTests.Post(atKiosk, token, "/pos/attendance/clock-out"));
        token = await ScopeAndApprovalTests.Csrf(gate, "/pos/attendance");
        html = WebUtility.HtmlDecode(await (await gate.GetAsync("/pos/attendance")).Content.ReadAsStringAsync());
        Assert.Contains("Bạn chấm công tại máy chấm công của rạp", html);
        Assert.Contains("/pos/attendance/face/withdraw", html);
        Assert.DoesNotContain("/pos/attendance/clock-out\"", html);

        // Trang quản lý: ảnh không lưu bộ nhớ đệm, ghi nhật ký; bảng chấm công có cột nguồn
        var p = FacePunchDAL.GetAll().First(x => x.UserId == b.Gate.Id && x.Result == FacePunchResult.Matched);
        var photo = await supervisor.GetAsync($"/ops/face-attendance/punches/{p.Id}/photo");
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType!.MediaType);
        Assert.True(photo.Headers.CacheControl!.NoStore);
        Assert.Contains(AuditLogDAL.GetAll(), a => a.Action == AuditAction.FacePhotoViewed && a.UserId == b.ShiftManager.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await (await ScopeAndApprovalTests.Login(f, NewBranch().Manager.Email)).GetAsync($"/ops/face-attendance/punches/{p.Id}/photo")).StatusCode);
        html = WebUtility.HtmlDecode(await (await supervisor.GetAsync($"/ops/attendance?cinemaId={b.CinemaId}")).Content.ReadAsStringAsync());
        Assert.Contains("Nguồn", html);
        Assert.Contains("Khuôn mặt", html);
        html = WebUtility.HtmlDecode(await (await supervisor.GetAsync($"/ops/face-attendance?cinemaId={b.CinemaId}")).Content.ReadAsStringAsync());
        Assert.Contains("Chờ duyệt", html);
        Assert.Contains("Các lần thử 7 ngày gần đây", html);
        Assert.DoesNotContain("/ops/face-attendance/kiosks\"", html);

        // Rút lại đồng ý
        token = await ScopeAndApprovalTests.Csrf(gate, "/pos/attendance");
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(gate, token, "/pos/attendance/face/withdraw")).Status);
        Assert.False(FaceAttendanceService.IsEnrolled(b.Gate.Id));
        // Thu hồi máy: máy không dùng được nữa
        token = await ScopeAndApprovalTests.Csrf(manager, "/ops/face-attendance");
        int kioskId = AttendanceKioskDAL.ByCinema(b.CinemaId).Single().Id;
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(manager, token, $"/ops/face-attendance/kiosks/{kioskId}/revoke")).Status);
        html = WebUtility.HtmlDecode(await (await manager.GetAsync("/kiosk/attendance")).Content.ReadAsStringAsync());
        Assert.Contains("Trình duyệt này chưa là máy chấm công", html);
    }
}
