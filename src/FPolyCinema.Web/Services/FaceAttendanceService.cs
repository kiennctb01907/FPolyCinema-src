using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Một thẻ tên trên máy chấm công (UI P12-01). CashTerminal: máy POS người đang trong ca còn giữ ca két mở, nên chưa ra ca được (UI P12-04).</summary>
/// <para>Recent, RecentMessage: lần chấm vừa xong trong AttendanceRepeatPunchMinutes phút, máy chưa cho chấm lại (UI P12-05).</para>
public sealed record KioskStaffCard(int UserId, string Name, string Role, bool Enrolled, ShiftSlot? Shift, bool Working, bool Pending, string? CashTerminal = null,
    AttendanceRules.LastPunch? Recent = null, string? RecentMessage = null);

/// <summary>Trang máy chấm công: máy, rạp, danh sách tên.</summary>
public sealed record KioskHome(AttendanceKiosk Kiosk, string CinemaName, List<KioskStaffCard> Staff);

/// <summary>Kết quả một lần chấm đạt (UI P12-03).</summary>
/// <summary>MissedFrom: giờ vào của lượt cũ quên ra ca vừa được đánh dấu để quản lý điền giờ ra (SPEC 3.17-20).</summary>
public sealed record FacePunchOutcome(string Direction, string UserName, DateTime At, ShiftSlot? Shift, double Score, DateTime? MissedFrom = null);

/// <summary>Trang đăng ký khuôn mặt trên máy (UI P13): máy, rạp, người chứng kiến, nhân viên chọn được.</summary>
public sealed record EnrollPage(AttendanceKiosk Kiosk, string CinemaName, User Witness, List<KioskStaffCard> Staff, (string Title, string Body)[] Consent, string ConsentVersion);

/// <summary>Kết quả đăng ký khuôn mặt.</summary>
public sealed record FaceEnrolled(FaceEnrollment Enrollment, string UserName);

/// <summary>Trạng thái khuôn mặt của chính nhân viên (UI P9-04).</summary>
/// <para>ConsentOutdated: đã đồng ý theo bản cũ, được mời đồng ý bản mới (UI P9-12, SPEC 3.25-06).</para>
public sealed record MyFace(FaceEnrollmentInfo? Enrollment, string? WitnessName, string? CinemaName, (string Title, string Body)[] Consent)
{
    public bool ConsentOutdated => Enrollment != null && Enrollment.ConsentVersion != FaceConsent.Version;
}

/// <summary>Kết quả xử lý một lần chấm gửi bù (UI P12-07): Status RECORDED, PENDING hoặc DROPPED; Name là người (nếu biết).</summary>
public sealed record OfflineResult(string ClientPunchId, string Status, string? Name, string Message);

/// <summary>Một lần chấm máy lưu lúc mất mạng (SPEC 3.25-08).</summary>
public sealed record OfflinePunchInput(string? Id, int? UserId, string? Descriptor, decimal AntiSpoof, decimal Liveness, string? Photo, DateTime? ClientAt);

/// <summary>Một lượt chờ duyệt kèm tên người, các lần thử trước đó trong khoảng và có ảnh đối chiếu không (UI A23-01).</summary>
public sealed record PendingFacePunch(FacePunchView View, string UserName, bool HasReference, List<FacePunchView> Attempts);

/// <summary>Một dòng nhân viên ở trang quản lý (UI A23-02).</summary>
public sealed record FaceStaffRow(User User, FaceEnrollmentInfo? Enrollment, string? WitnessName);

/// <summary>Trang quản lý chấm công khuôn mặt của một rạp (UI A23).</summary>
/// <para>Phones: điện thoại chờ duyệt và đang dùng (UI A23-04); PhoneIds: mọi điện thoại của rạp (kể cả đã thu hồi) để bảng lần thử ghi icon điện thoại (UI A23-05).</para>
public sealed record FaceManage(int CinemaId, List<Cinema> Cinemas, List<PendingFacePunch> Pending, List<AttendanceKiosk> Kiosks, AttendanceKiosk? ThisBrowser,
    List<FaceStaffRow> Staff, List<FacePunchView> Recent, Dictionary<int, string> UserNames, Dictionary<int, string> KioskNames, PhoneManage Phones, HashSet<int> PhoneIds);

/// <summary>
/// Chấm công bằng khuôn mặt (SPEC 3.20). Máy chủ không tự kiểm được vector và điểm do trình duyệt gửi, nên chỉ nhận từ máy chấm công
/// đã đăng ký; mọi lần thử đều ghi FacePunches kèm ảnh để quản lý xem lại. Mẫu khuôn mặt chỉ giải mã trong máy chủ để so.
/// </summary>
public class FaceAttendanceService
{
    private readonly IClock _clock;
    private readonly CinemaRules _rules;
    private readonly FaceTemplateProtector _protector;

    public FaceAttendanceService(IClock clock, CinemaRules rules, FaceTemplateProtector protector)
    {
        _clock = clock;
        _rules = rules;
        _protector = protector;
    }

    public const string ReEnrollMessage = "Mẫu khuôn mặt của bạn không đọc được nữa (khóa mã hóa đã đổi). Bạn nhờ quản lý đăng ký lại, trong lúc chờ thì quản lý thêm lượt chấm công giúp bạn.";

    /// <summary>Người đã đăng ký khuôn mặt thì chỉ chấm tại máy (SPEC 3.20-09).</summary>
    public static bool IsEnrolled(int userId) => FaceEnrollmentDAL.Exists(userId);

    /// <summary>Nhân viên đang làm của một rạp, chọn được trên máy chấm công (không gồm quản lý toàn chuỗi).</summary>
    private static List<User> KioskStaff(int cinemaId) => UserDAL.GetAll()
        .Where(u => u.Active && RoleRouting.IsStaff(u.Role) && u.CinemaId == cinemaId)
        .OrderBy(u => u.FullName).ToList();

    private static ShiftSlot Slot(WorkShift s) => new(s.Id, s.CinemaId, s.UserId, s.Position, s.StartAt, s.EndAt);

    private List<KioskStaffCard> Cards(int cinemaId)
    {
        var now = _clock.Now;
        var (from, until) = AttendanceService.DayWindow(PricingCalculator.OperatingDate(now).Date);
        var shifts = WorkShiftDAL.StartingBetween(cinemaId, from, until).GroupBy(s => s.UserId)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => Math.Abs((s.StartAt - now).Ticks)).First());
        var enrolled = FaceEnrollmentDAL.EnrolledUserIds();
        // Lượt quá AttendanceStaleHours giờ là quên ra ca: không hiện "đang trong ca", lần chấm tới là vào ca (SPEC 3.17-20)
        var working = AttendanceDAL.OpenAt(cinemaId).Where(a => !AttendanceService.IsStaleOpen(a, now, _rules)).Select(a => a.UserId).ToHashSet();
        var pending = FacePunchDAL.PendingByCinema(cinemaId).Select(p => p.Punch.UserId).ToHashSet();
        // Lần chấm vừa xong của từng người, để thẻ báo ngay "vừa vào ca" thay vì cho chấm lại thành ra ca (SPEC 3.20-16)
        var recent = AttendanceDAL.PunchedSince(cinemaId, null, now.AddMinutes(-_rules.AttendanceRepeatPunchMinutes))
            .GroupBy(a => a.UserId).ToDictionary(g => g.Key, g => AttendanceRules.LastOf(g.First().ClockInAt, g.First().ClockOutAt));
        return KioskStaff(cinemaId)
            .Select(u => new KioskStaffCard(u.Id, u.FullName, u.Role, enrolled.Contains(u.Id), shifts.TryGetValue(u.Id, out var s) ? Slot(s) : null,
                working.Contains(u.Id), pending.Contains(u.Id),
                // Đang trong ca mà còn giữ két thì báo ngay trên thẻ, không bắt làm thử thách khuôn mặt rồi mới bị chặn ra ca
                working.Contains(u.Id) && PosShiftDAL.GetOpenByUser(u.Id) is { } cash ? cash.TerminalCode : null,
                recent.GetValueOrDefault(u.Id), AttendanceRules.RepeatPunch(recent.GetValueOrDefault(u.Id), now, _rules)))
            .OrderBy(c => c.Shift == null ? 1 : 0).ThenBy(c => c.Shift?.StartAt).ThenBy(c => c.Name).ToList();
    }

    // ------------------------------------------------------------------ máy chấm công

    /// <summary>Trang máy chấm công (UI P12); dọn dữ liệu quá hạn trước (SPEC 3.20-11).</summary>
    public KioskHome Home(AttendanceKiosk kiosk)
    {
        Sweep();
        return new KioskHome(kiosk, CinemaDAL.GetById(kiosk.CinemaId)?.Name ?? string.Empty, Cards(kiosk.CinemaId));
    }

    private static User StaffAt(int userId, int cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var u = UserDAL.GetById(userId, conn, tx);
        if (u == null || !u.Active || !RoleRouting.IsStaff(u.Role) || u.CinemaId != cinemaId) throw CategoryService.NotFound("Không tìm thấy nhân viên này ở rạp.");
        return u;
    }

    private List<double[]> TemplatesOf(int userId)
    {
        var e = FaceEnrollmentDAL.ByUser(userId) ?? throw new BusinessRuleException(ErrorCodes.FaceNotAllowed,
            "Bạn chưa đăng ký khuôn mặt nên chấm công trên tài khoản của bạn.", new { reasons = new[] { "Chưa đăng ký khuôn mặt." } });
        return _protector.Unprotect(e.Templates) ?? throw new BusinessRuleException(ErrorCodes.FaceNotAllowed, ReEnrollMessage, new { reasons = new[] { ReEnrollMessage } });
    }

    private BusinessRuleException NotMatched(string message, int left, IEnumerable<string> reasons) =>
        new(ErrorCodes.FaceNotMatched, message, new { attemptsLeft = left, canSubmit = left == 0, reasons = reasons.ToArray() });

    /// <summary>
    /// Một lần chấm tại máy (SPEC 3.20-05..07): so 1:1 với mẫu của người đã chọn; đạt thì vào ca hoặc ra ca (Source FACE), không đạt thì
    /// ghi lần thử rồi báo FACE_NOT_MATCHED kèm số lần còn lại. Hết lượt thử thì không so nữa, chỉ còn gửi quản lý duyệt.
    /// </summary>
    /// <para>mobile khác null: chấm trên điện thoại đã xét điều kiện (SPEC 3.25-05); cần đồng ý nội dung mới, lượt có Source MOBILE và ghi MobilePunches.</para>
    public FacePunchOutcome Punch(AttendanceKiosk kiosk, int userId, string? descriptorJson, decimal antiSpoof, decimal liveness, string? photoDataUrl, MobileContext? mobile = null)
    {
        var now = _clock.Now;
        var u = StaffAt(userId, kiosk.CinemaId);
        if (mobile != null) EnsureCurrentConsent(userId);
        if (FacePunchDAL.PendingOf(userId) != null)
            throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn đang có một lượt chờ quản lý duyệt. Bạn báo quản lý ca duyệt lượt đó trước.");
        // Vừa chấm xong thì không ghi lần chấm lặp lại, không so mặt, không tính lần thử (SPEC 3.20-16)
        var last = AttendanceDAL.PunchedSince(null, userId, now.AddMinutes(-_rules.AttendanceRepeatPunchMinutes)).FirstOrDefault();
        if (AttendanceRules.RepeatPunch(last == null ? null : AttendanceRules.LastOf(last.ClockInAt, last.ClockOutAt), now, _rules) is { } repeat)
            throw new BusinessRuleException(ErrorCodes.InvalidTransition, repeat);
        // Đang trong ca mà còn giữ két thì lần chấm này là ra ca và sẽ bị chặn (SPEC 3.17-08): báo luôn, không so mặt, không tính lần thử (UI P12-04)
        if (Active(AttendanceDAL.GetOpenByUser(userId), now) && PosShiftDAL.GetOpenByUser(userId) is { } cash)
            throw new BusinessRuleException(ErrorCodes.CashShiftStillOpen, AttendanceService.CashShiftOpenMessage(cash.TerminalCode), new { closeUrl = "/pos/close-shift" });
        int left = FaceRules.AttemptsLeft(FacePunchDAL.AttemptsOf(userId, now.AddMinutes(-_rules.FaceAttemptWindowMinutes)), now, _rules);
        if (left == 0) throw NotMatched($"Bạn đã thử {_rules.FaceMaxAttempts} lần không được. Bạn bấm \"Gửi quản lý duyệt\".", 0, Array.Empty<string>());
        var templates = TemplatesOf(userId);
        var (photo, photoError) = FaceRules.ParsePhoto(photoDataUrl, _rules);
        if (photoError != null) throw FieldErrors.Of("photo", photoError);
        var descriptor = FaceRules.ParseDescriptor(descriptorJson) ?? Array.Empty<double>();
        var check = FaceRules.Check(new FaceSample(descriptor, antiSpoof, liveness), templates, _rules);
        var punch = new FacePunch
        {
            KioskId = kiosk.Id, CinemaId = kiosk.CinemaId, UserId = userId, AttemptAt = now, Score = Score(check.Score),
            AntiSpoof = Clamp(antiSpoof), Liveness = Clamp(liveness), Photo = photo,
        };
        if (!check.Matched)
        {
            punch.Result = FacePunchResult.NotMatched;
            punch.Direction = FaceRules.Direction(Active(AttendanceDAL.GetOpenByUser(userId), now));
            FacePunchDAL.Insert(punch);
            int after = FaceRules.AttemptsLeft(FacePunchDAL.AttemptsOf(userId, now.AddMinutes(-_rules.FaceAttemptWindowMinutes)), now, _rules);
            throw NotMatched(after == 0
                ? $"Chưa nhận ra bạn. Bạn đã thử {_rules.FaceMaxAttempts} lần, bấm \"Gửi quản lý duyệt\"."
                : $"Chưa nhận ra bạn. Bạn còn {after} lần thử.", after, check.Reasons);
        }
        return DBUtil.InTransaction((conn, tx) =>
        {
            var open = AttendanceDAL.GetOpenByUser(userId, conn, tx);
            bool active = Active(open, now);
            punch.Result = FacePunchResult.Matched;
            punch.Direction = FaceRules.Direction(active);
            // Lượt cũ quên ra ca thì lần chấm này là vào ca; Open đánh dấu lượt cũ cho quản lý điền giờ ra
            DateTime? missedFrom = open != null && !active ? AttendanceService.Effective(open).In : null;
            var a = active
                ? AttendanceService.Close(open!, now, conn, tx)
                : AttendanceService.Open(userId, kiosk.CinemaId, now, mobile == null ? AttendanceSource.Face : AttendanceSource.Mobile, _rules, conn, tx);
            if (mobile != null) MobilePunchService.Record(mobile, a, active ? MobilePunchAction.Out : MobilePunchAction.In, now, conn, tx);
            punch.AttendanceId = a.Id;
            FacePunchDAL.Insert(punch, conn, tx);
            var shift = a.WorkShiftId is int sid && WorkShiftDAL.GetById(sid, conn, tx) is { } ws ? Slot(ws) : null;
            return new FacePunchOutcome(punch.Direction, u.FullName, now, shift, check.Score, missedFrom);
        });
    }

    /// <summary>Có lượt đang mở và chưa quá AttendanceStaleHours giờ: lần chấm tới là ra ca.</summary>
    private bool Active(Attendance? open, DateTime at) => open != null && !AttendanceService.IsStaleOpen(open, at, _rules);

    private static decimal Score(double v) => Math.Round((decimal)Math.Clamp(v, 0, 1), 4);
    private static decimal Clamp(decimal v) => Math.Round(Math.Clamp(v, 0m, 1m), 4);

    /// <summary>
    /// Gửi quản lý duyệt sau khi hết lượt thử (SPEC 3.20-07): một lượt chờ duyệt mỗi người, chiều theo trạng thái lúc gửi, kèm ảnh lúc gửi.
    /// Lượt chờ duyệt chưa tính là đang làm.
    /// </summary>
    public FacePunch Submit(AttendanceKiosk kiosk, int userId, string? photoDataUrl)
    {
        var now = _clock.Now;
        StaffAt(userId, kiosk.CinemaId);
        if (!FaceEnrollmentDAL.Exists(userId))
            throw new BusinessRuleException(ErrorCodes.FaceNotAllowed, "Bạn chưa đăng ký khuôn mặt nên chấm công trên tài khoản của bạn.");
        if (FaceRules.AttemptsLeft(FacePunchDAL.AttemptsOf(userId, now.AddMinutes(-_rules.FaceAttemptWindowMinutes)), now, _rules) > 0)
            throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"Chỉ gửi quản lý duyệt sau {_rules.FaceMaxAttempts} lần thử không được. Bạn thử lại.");
        var (photo, photoError) = FaceRules.ParsePhoto(photoDataUrl, _rules);
        if (photoError != null) throw FieldErrors.Of("photo", photoError);
        return DBUtil.InTransaction((conn, tx) =>
        {
            if (FacePunchDAL.PendingOf(userId, conn, tx) != null)
                throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn đã gửi một lượt chờ quản lý duyệt rồi.");
            var p = new FacePunch
            {
                KioskId = kiosk.Id, CinemaId = kiosk.CinemaId, UserId = userId, AttemptAt = now, Result = FacePunchResult.Pending,
                Direction = FaceRules.Direction(Active(AttendanceDAL.GetOpenByUser(userId, conn, tx), now)), Photo = photo,
            };
            FacePunchDAL.Insert(p, conn, tx);
            return p;
        });
    }

    /// <summary>Dùng khuôn mặt trên điện thoại hoặc trong danh sách so 1:N cần đồng ý nội dung bản mới (SPEC 3.25-06).</summary>
    private static void EnsureCurrentConsent(int userId)
    {
        if (FaceEnrollmentDAL.InfoByUser(userId) is { } e && e.ConsentVersion != FaceConsent.Version)
            throw new BusinessRuleException(ErrorCodes.FaceNotAllowed, "Nội dung đồng ý khuôn mặt đã cập nhật. Bạn đọc và bấm \"Đồng ý nội dung mới\" ở trang Chấm công trước khi chấm trên điện thoại.",
                new { reasons = new[] { "Chưa đồng ý nội dung mới." } });
    }

    /// <summary>Mẫu của mọi người đã đăng ký ở rạp, đang làm ở rạp đó và đã đồng ý bản mới (danh sách so 1:N, SPEC 3.25-07).</summary>
    private List<FaceCandidate> Gallery(int cinemaId)
    {
        var staff = KioskStaff(cinemaId).Select(u => u.Id).ToHashSet();
        return FaceEnrollmentDAL.WithTemplatesByCinema(cinemaId)
            .Where(e => staff.Contains(e.UserId) && e.ConsentVersion == FaceConsent.Version)
            .Select(e => (e.UserId, t: _protector.Unprotect(e.Templates))).Where(x => x.t != null)
            .Select(x => new FaceCandidate(x.UserId, x.t!)).ToList();
    }

    public const string NotIdentifiedMessage = "Chưa nhận ra bạn. Bạn chọn tên của mình để chấm.";

    /// <summary>
    /// Chấm không cần chọn tên (SPEC 3.25-07): so 1:N; nhận ra thì chấm như người đó đã chọn tên. Không nhận ra thì FACE_NOT_MATCHED,
    /// không ghi FacePunches và không tính lần thử của ai.
    /// </summary>
    public FacePunchOutcome Identify(AttendanceKiosk kiosk, string? descriptorJson, decimal antiSpoof, decimal liveness, string? photoDataUrl)
    {
        var probe = new FaceSample(FaceRules.ParseDescriptor(descriptorJson) ?? Array.Empty<double>(), antiSpoof, liveness);
        var id = FaceIdentifyRules.Identify(probe, Gallery(kiosk.CinemaId), _rules);
        if (id.UserId is not int userId)
            throw new BusinessRuleException(ErrorCodes.FaceNotMatched, NotIdentifiedMessage, new { identify = true, attemptsLeft = 0, canSubmit = false, reasons = id.Reasons });
        return Punch(kiosk, userId, descriptorJson, antiSpoof, liveness, photoDataUrl);
    }

    /// <summary>Người đã đăng ký theo bản cũ đồng ý nội dung mới: lưu phiên bản và thời điểm, không lấy mẫu lại (SPEC 3.25-06).</summary>
    public void AcceptNewConsent(int userId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var e = FaceEnrollmentDAL.ByUser(userId, conn, tx) ?? throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn chưa đăng ký khuôn mặt.");
            if (e.ConsentVersion == FaceConsent.Version) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn đã đồng ý nội dung mới nhất rồi.");
            FaceEnrollmentDAL.UpdateConsent(userId, FaceConsent.Version, now, conn, tx);
            Audit(userId, AuditAction.FaceConsentUpdated, "FaceEnrollments", e.Id,
                $"{UserDAL.GetById(userId, conn, tx)?.FullName} đồng ý nội dung khuôn mặt bản {FaceConsent.Version} (trước đó bản {e.ConsentVersion})", now, conn, tx);
            return 0;
        });
    }

    // ------------------------------------------------------------------ gửi bù khi mất mạng

    /// <summary>
    /// Nhận các lần chấm máy chấm công lưu lúc mất mạng (SPEC 3.25-09), theo thứ tự thời gian. clientNow là giờ của máy lúc gửi, để hiệu chỉnh
    /// giờ chấm. Mỗi lần chấm chỉ ghi một lần (ClientPunchId duy nhất trong một máy); gửi lại thì trả kết quả cũ.
    /// </summary>
    public List<OfflineResult> Sync(AttendanceKiosk kiosk, DateTime? clientNow, IReadOnlyList<OfflinePunchInput>? items)
    {
        if (kiosk.IsPhone) throw new BusinessRuleException(ErrorCodes.KioskRequired, KioskService.RequiredMessage);
        if (clientNow == null) throw FieldErrors.Of("clientNow", "Thiếu giờ của máy lúc gửi.");
        if (items == null || items.Count == 0) return new();
        if (items.Count > _rules.OfflinePunchMaxQueue) throw FieldErrors.Of("punches", $"Mỗi lần gửi tối đa {_rules.OfflinePunchMaxQueue} lần chấm.");
        var now = _clock.Now;
        var names = UserDAL.GetAll().ToDictionary(u => u.Id, u => u.FullName);
        var results = new List<OfflineResult>();
        foreach (var it in items.OrderBy(i => i.ClientAt ?? DateTime.MaxValue))
        {
            string cid = it.Id ?? string.Empty;
            OfflineResult Drop(string why, int? uid = null) => new(cid, "DROPPED", uid is int x ? names.GetValueOrDefault(x) : null, why);
            if (!OfflinePunchRules.ValidClientId(it.Id)) { results.Add(Drop("Mã lần chấm không hợp lệ.")); continue; }
            if (FacePunchDAL.ByClient(kiosk.Id, cid) is { } done) { results.Add(Existing(done, names)); continue; }
            if (it.ClientAt is not DateTime clientAt) { results.Add(Drop("Thiếu giờ chấm.")); continue; }
            var at = OfflinePunchRules.AdjustedAt(clientAt, clientNow.Value, now);
            bool closed = TimesheetCloseDAL.Active(kiosk.CinemaId, AttendanceRules.MonthOf(at)) != null;
            if (OfflinePunchRules.TimeProblem(at, now, closed, _rules) is { } tp) { results.Add(Drop(tp, it.UserId)); continue; }
            var probe = new FaceSample(FaceRules.ParseDescriptor(it.Descriptor) ?? Array.Empty<double>(), it.AntiSpoof, it.Liveness);
            int userId;
            bool matched;
            double score;
            if (it.UserId is int chosen)
            {
                if (UserDAL.GetById(chosen) is not { Active: true } cu || !RoleRouting.IsStaff(cu.Role) || cu.CinemaId != kiosk.CinemaId)
                { results.Add(Drop("Người đã chọn không còn làm ở rạp.")); continue; }
                var e = FaceEnrollmentDAL.ByUser(chosen);
                var templates = e == null ? null : _protector.Unprotect(e.Templates);
                if (templates == null) { results.Add(Drop("Người đã chọn không còn mẫu khuôn mặt.", chosen)); continue; }
                var check = FaceRules.Check(probe, templates, _rules);
                (userId, matched, score) = (chosen, check.Matched, check.Score);
            }
            else
            {
                var id = FaceIdentifyRules.Identify(probe, Gallery(kiosk.CinemaId), _rules);
                if (id.UserId is not int found) { results.Add(Drop("Không nhận ra khuôn mặt.")); continue; }
                (userId, matched, score) = (found, true, id.Best);
            }
            var (photo, _) = FaceRules.ParsePhoto(it.Photo, _rules);
            results.Add(SyncOne(kiosk, cid, clientAt, at, userId, matched, score, probe, photo, names));
        }
        return results;
    }

    private static OfflineResult Existing(FacePunch p, Dictionary<int, string> names)
    {
        string name = names.GetValueOrDefault(p.UserId, string.Empty);
        return p.Result switch
        {
            FacePunchResult.Matched => new(p.ClientPunchId!, "RECORDED", name, $"{name}: đã ghi {DirText(p.Direction)} lúc {Fmt.Time(p.AttemptAt)}."),
            FacePunchResult.Pending => new(p.ClientPunchId!, "PENDING", name, $"{name}: lượt {DirText(p.Direction)} lúc {Fmt.Time(p.AttemptAt)} chờ quản lý duyệt."),
            _ => new(p.ClientPunchId!, "RECORDED", name, $"{name}: lần chấm lúc {Fmt.Time(p.AttemptAt)} đã được quản lý xử lý."),
        };
    }

    private static string DirText(string? direction) => direction == FacePunchDirection.Out ? "ra ca" : "vào ca";

    private OfflineResult SyncOne(AttendanceKiosk kiosk, string cid, DateTime clientAt, DateTime at, int userId, bool matched, double score, FaceSample probe, byte[]? photo,
        Dictionary<int, string> names)
    {
        string name = names.GetValueOrDefault(userId, string.Empty);
        try
        {
            return DBUtil.InTransaction((conn, tx) =>
            {
                // Hai lần gửi cùng lúc: lần sau thấy bản ghi của lần trước
                if (FacePunchDAL.ByClient(kiosk.Id, cid, conn, tx) is { } done) return Existing(done, names);
                var open = AttendanceDAL.GetOpenByUser(userId, conn, tx);
                // Giờ bấm gốc (vào, ra) quanh giờ chấm: lần gần nhất trước đó (xét chấm lặp lại) và có lần nào sau đó không (trạng thái đã khác)
                var punches = AttendanceDAL.PunchedSince(null, userId, at.AddHours(-_rules.AttendanceStaleHours - 24), conn, tx)
                    .SelectMany(a => a.ClockOutAt is DateTime o ? new[] { (At: a.ClockInAt, In: true), (At: o, In: false) } : new[] { (At: a.ClockInAt, In: true) }).ToList();
                var last = punches.Where(p => p.At <= at).OrderByDescending(p => p.At).Select(p => new AttendanceRules.LastPunch(p.At, p.In)).FirstOrDefault();
                bool later = punches.Any(p => p.At > at);
                var state = new OfflineState(open == null ? null : AttendanceService.Effective(open).In, PosShiftDAL.GetOpenByUser(userId, conn, tx) != null, last, later);
                var d = OfflinePunchRules.Decide(matched, at, state, _rules);
                if (d.Outcome == OfflineOutcome.Drop) return new OfflineResult(cid, "DROPPED", name, $"{name}: {d.Reason}");
                var p = new FacePunch
                {
                    KioskId = kiosk.Id, CinemaId = kiosk.CinemaId, UserId = userId, AttemptAt = at, Direction = d.Direction, Score = Score(score),
                    AntiSpoof = Clamp(probe.AntiSpoof), Liveness = Clamp(probe.Liveness), Photo = photo, Offline = true, ClientPunchId = cid, ClientAt = clientAt,
                };
                if (d.Outcome == OfflineOutcome.Pending)
                {
                    p.Result = FacePunchResult.Pending;
                    FacePunchDAL.Insert(p, conn, tx);
                    return new OfflineResult(cid, "PENDING", name, $"{name}: lượt {DirText(d.Direction)} lúc {Fmt.Time(at)} chờ quản lý duyệt ({d.Reason})");
                }
                var a = d.Outcome == OfflineOutcome.In
                    ? AttendanceService.Open(userId, kiosk.CinemaId, at, AttendanceSource.Face, _rules, conn, tx)
                    : AttendanceService.Close(open!, at, conn, tx);
                p.Result = FacePunchResult.Matched;
                p.AttendanceId = a.Id;
                FacePunchDAL.Insert(p, conn, tx);
                return new OfflineResult(cid, "RECORDED", name, $"{name}: đã ghi {DirText(d.Direction)} lúc {Fmt.Time(at)}.");
            });
        }
        catch (BusinessRuleException ex) when (ex.HttpStatus < 500)
        {
            return new OfflineResult(cid, "DROPPED", name, $"{name}: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ duyệt lượt chờ

    private static FacePunch LoadPending(int id, int? scopeCinemaId, SqlConnection conn, SqlTransaction tx)
    {
        var p = FacePunchDAL.LockById(id, conn, tx);
        if (p == null || !CinemaScopeRules.CanAccess(scopeCinemaId, p.CinemaId)) throw CategoryService.NotFound("Không tìm thấy lượt chấm công này.");
        if (p.Result != FacePunchResult.Pending) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Lượt này không còn chờ duyệt.");
        return p;
    }

    private static string Describe(FacePunch p, string name) =>
        $"{name}: {StatusDisplay.Of(StatusDisplay.FacePunchDirections, p.Direction).Label.ToLowerInvariant()} lúc {Fmt.DateTime(p.AttemptAt)}";

    /// <summary>
    /// Duyệt lượt chờ (SPEC 3.20-08): vào ca thì tạo lượt chấm công giờ vào bằng giờ gửi; ra ca thì điền giờ ra bằng giờ gửi vào lượt đang mở.
    /// </summary>
    public Attendance Approve(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var p = LoadPending(id, scopeCinemaId, conn, tx);
            ApprovalRules.EnsureDifferentApprover(p.UserId, by);
            var name = UserDAL.GetById(p.UserId, conn, tx)?.FullName ?? string.Empty;
            // Tháng đã chốt bảng công thì không duyệt lượt của tháng đó (SPEC 3.21-08)
            AttendanceService.EnsureMonthOpen(p.CinemaId, AttendanceRules.MonthOf(p.AttemptAt), conn, tx);
            Attendance a;
            if (p.Direction == FacePunchDirection.In)
                a = AttendanceService.Open(p.UserId, p.CinemaId, p.AttemptAt, AttendanceSource.Face, _rules, conn, tx);
            else
            {
                var open = AttendanceDAL.GetOpenByUser(p.UserId, conn, tx)
                    ?? throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"{name} không còn lượt chấm công đang mở nên không ghi giờ ra được. Bạn từ chối lượt này và sửa chấm công nếu cần.");
                if (AttendanceService.Effective(open).In >= p.AttemptAt)
                    throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"Lượt đang mở của {name} vào ca từ {Fmt.DateTime(AttendanceService.Effective(open).In)}, sau giờ gửi. Bạn từ chối lượt này.");
                a = AttendanceService.Close(open, p.AttemptAt, conn, tx);
            }
            FacePunchDAL.Decide(p.Id, FacePunchResult.Approved, a.Id, by, now, null, conn, tx);
            Audit(by, AuditAction.FacePunchApproved, "FacePunches", p.Id, $"Duyệt lượt chấm công khuôn mặt của {Describe(p, name)}", now, conn, tx);
            return a;
        });
    }

    public void Reject(int id, string? note, int by, int? scopeCinemaId)
    {
        if (FaceRules.NoteError(note) is { } err) throw FieldErrors.Of("note", err);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var p = LoadPending(id, scopeCinemaId, conn, tx);
            ApprovalRules.EnsureDifferentApprover(p.UserId, by);
            FacePunchDAL.Decide(p.Id, FacePunchResult.Rejected, null, by, now, note!.Trim(), conn, tx);
            Audit(by, AuditAction.FacePunchRejected, "FacePunches", p.Id,
                $"Từ chối lượt chấm công khuôn mặt của {Describe(p, UserDAL.GetById(p.UserId, conn, tx)?.FullName ?? string.Empty)}; lý do: {note.Trim()}", now, conn, tx);
            return 0;
        });
    }

    // ------------------------------------------------------------------ đăng ký, rút lại, xóa

    /// <summary>Người chứng kiến: quản lý ca hoặc quản lý rạp của rạp có máy (quản lý toàn chuỗi cũng được).</summary>
    private static void EnsureWitness(User witness, int cinemaId)
    {
        if (witness.Role is not (Roles.ShiftManager or Roles.Manager) || !CinemaScopeRules.CanAccess(witness.CinemaId, cinemaId))
            throw new BusinessRuleException(ErrorCodes.AccessDenied, "Người chứng kiến phải là quản lý ca hoặc quản lý rạp của rạp có máy chấm công này.");
    }

    public EnrollPage EnrollPage(AttendanceKiosk kiosk, int witnessId)
    {
        var witness = UserDAL.GetById(witnessId) ?? throw CategoryService.NotFound();
        EnsureWitness(witness, kiosk.CinemaId);
        return new EnrollPage(kiosk, CinemaDAL.GetById(kiosk.CinemaId)?.Name ?? string.Empty, witness,
            Cards(kiosk.CinemaId).Where(c => c.UserId != witnessId).ToList(), FaceConsent.Sections(_rules.FacePhotoRetentionDays), FaceConsent.Version);
    }

    /// <summary>
    /// Đăng ký khuôn mặt có người chứng kiến (SPEC 3.20-02..04): nhân viên tự đồng ý, đủ mẫu hợp lệ giống nhau, không trùng mặt người khác cùng rạp.
    /// Đăng ký lại thì thay mẫu cũ.
    /// </summary>
    public FaceEnrolled Enroll(AttendanceKiosk kiosk, int witnessId, int userId, bool consent, string? samplesJson, string? photoDataUrl)
    {
        var now = _clock.Now;
        var witness = UserDAL.GetById(witnessId) ?? throw CategoryService.NotFound();
        EnsureWitness(witness, kiosk.CinemaId);
        var u = StaffAt(userId, kiosk.CinemaId);
        ApprovalRules.EnsureDifferentApprover(userId, witnessId);
        if (!consent) throw FieldErrors.Of("consent", "Nhân viên cần tự đọc và tích \"Tôi đã đọc và đồng ý\" trước khi lấy mẫu.");
        var (photo, photoError) = FaceRules.ParsePhoto(photoDataUrl, _rules);
        if (photoError != null) throw FieldErrors.Of("photo", photoError);
        var samples = FaceRules.ParseSamples(samplesJson);
        var names = UserDAL.GetAll().ToDictionary(x => x.Id, x => x.FullName);
        var others = FaceEnrollmentDAL.WithTemplatesByCinema(kiosk.CinemaId).Where(e => e.UserId != userId)
            .Select(e => (e, t: _protector.Unprotect(e.Templates))).Where(x => x.t != null)
            .Select(x => new FaceGallery(names.GetValueOrDefault(x.e.UserId, string.Empty), x.t!));
        var problems = FaceRules.EnrollProblems(samples, others, _rules);
        if (problems.Count > 0)
            throw new BusinessRuleException(ErrorCodes.FaceNotAllowed, "Chưa đăng ký được khuôn mặt: " + string.Join(" ", problems), new { reasons = problems });
        var e = new FaceEnrollment
        {
            UserId = userId, CinemaId = kiosk.CinemaId, KioskId = kiosk.Id, WitnessedBy = witnessId, ConsentVersion = FaceConsent.Version, ConsentedAt = now,
            Templates = _protector.Protect(samples!.Select(s => s.Descriptor).ToList()), TemplateCount = samples!.Count, Model = FaceRules.Model,
            ReferencePhoto = photo, CreatedAt = now,
        };
        return DBUtil.InTransaction((conn, tx) =>
        {
            bool replaced = FaceEnrollmentDAL.DeleteByUser(userId, conn, tx) > 0;
            FaceEnrollmentDAL.Insert(e, conn, tx);
            Audit(witnessId, AuditAction.FaceEnrolled, "FaceEnrollments", e.Id,
                $"{(replaced ? "Đăng ký lại" : "Đăng ký")} khuôn mặt cho {u.FullName}; người chứng kiến {witness.FullName}; máy \"{kiosk.Name}\"; nội dung đồng ý bản {e.ConsentVersion}", now, conn, tx);
            return new FaceEnrolled(e, u.FullName);
        });
    }

    /// <summary>Nhân viên rút lại đồng ý (SPEC 3.20-10): xóa thật mẫu và ảnh đối chiếu ngay.</summary>
    public void Withdraw(int userId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            if (FaceEnrollmentDAL.DeleteByUser(userId, conn, tx) == 0)
                throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn chưa đăng ký khuôn mặt nên không có gì để rút lại.");
            Audit(userId, AuditAction.FaceConsentWithdrawn, "Users", userId,
                $"{UserDAL.GetById(userId, conn, tx)?.FullName} rút lại đồng ý chấm công bằng khuôn mặt; đã xóa mẫu và ảnh đối chiếu", now, conn, tx);
            return 0;
        });
    }

    /// <summary>Quản lý rạp xóa mẫu của một nhân viên, có lý do (SPEC 3.20-11).</summary>
    public void DeleteEnrollment(int userId, string? reason, int by, int? scopeCinemaId)
    {
        if (FaceRules.NoteError(reason) is { } err) throw FieldErrors.Of("reason", err);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var e = FaceEnrollmentDAL.ByUser(userId, conn, tx);
            if (e == null || !CinemaScopeRules.CanAccess(scopeCinemaId, e.CinemaId)) throw CategoryService.NotFound("Nhân viên này chưa đăng ký khuôn mặt.");
            RemoveFor(userId, by, $"lý do: {reason!.Trim()}", now, conn, tx);
            return 0;
        });
    }

    /// <summary>
    /// Xóa mẫu và ảnh đối chiếu của một người nếu có, ghi FACE_ENROLLMENT_DELETED (by null là hệ thống tự xóa). Dùng khi quản lý xóa,
    /// khi khóa tài khoản và khi hết hợp đồng.
    /// </summary>
    public static bool RemoveFor(int userId, int? by, string why, DateTime now, SqlConnection conn, SqlTransaction tx)
    {
        if (FaceEnrollmentDAL.DeleteByUser(userId, conn, tx) == 0) return false;
        Audit(by, AuditAction.FaceEnrollmentDeleted, "Users", userId, $"Xóa mẫu khuôn mặt của {UserDAL.GetById(userId, conn, tx)?.FullName}; {why}", now, conn, tx);
        return true;
    }

    /// <summary>
    /// Dọn dữ liệu quá hạn (SPEC 3.20-11), chạy khi mở trang máy chấm công hoặc trang quản lý: xóa ảnh lượt chấm cũ hơn FacePhotoRetentionDays ngày,
    /// xóa mẫu của tài khoản bị khóa và của người có hồ sơ lao động gần nhất đã hết hạn.
    /// </summary>
    public void Sweep()
    {
        var now = _clock.Now;
        FacePunchDAL.PurgePhotos(now.AddDays(-_rules.FacePhotoRetentionDays), now);
        var why = FaceEnrollmentDAL.LockedUserIds().ToDictionary(id => id, _ => "tài khoản đã bị khóa");
        foreach (var g in FaceEnrollmentDAL.ContractsOfEnrolled().GroupBy(c => c.UserId))
            if (!why.ContainsKey(g.Key) && FaceRules.ContractEnded(g.Select(c => (c.EffectiveDate, c.EndDate)), now))
                why[g.Key] = "hợp đồng lao động đã kết thúc";
        foreach (var (userId, reason) in why)
            DBUtil.InTransaction((conn, tx) => RemoveFor(userId, null, reason, now, conn, tx));
    }

    // ------------------------------------------------------------------ ảnh

    /// <summary>Ảnh của một lượt chấm cho quản lý rạp đó (SPEC 3.20-12); mỗi lần xem ghi nhật ký.</summary>
    public byte[] PunchPhoto(int id, int viewer, int? scopeCinemaId)
    {
        var p = FacePunchDAL.PhotoOf(id);
        if (p == null || !CinemaScopeRules.CanAccess(scopeCinemaId, p.Value.CinemaId)) throw CategoryService.NotFound("Không tìm thấy lượt chấm công này.");
        if (p.Value.Photo == null) throw CategoryService.NotFound($"Ảnh lượt này đã tự xóa sau {_rules.FacePhotoRetentionDays} ngày.");
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            Audit(viewer, AuditAction.FacePhotoViewed, "FacePunches", id, $"Xem ảnh lượt chấm công khuôn mặt của {UserDAL.GetById(p.Value.UserId, conn, tx)?.FullName}", now, conn, tx);
            return 0;
        });
        return p.Value.Photo;
    }

    /// <summary>Ảnh đối chiếu lúc đăng ký của một nhân viên (SPEC 3.20-12).</summary>
    public byte[] ReferencePhoto(int userId, int viewer, int? scopeCinemaId)
    {
        var r = FaceEnrollmentDAL.ReferencePhoto(userId);
        if (r == null || !CinemaScopeRules.CanAccess(scopeCinemaId, r.Value.CinemaId) || r.Value.Photo == null) throw CategoryService.NotFound("Không có ảnh đối chiếu.");
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            Audit(viewer, AuditAction.FacePhotoViewed, "FaceEnrollments", userId, $"Xem ảnh đối chiếu khuôn mặt của {UserDAL.GetById(userId, conn, tx)?.FullName}", now, conn, tx);
            return 0;
        });
        return r.Value.Photo;
    }

    // ------------------------------------------------------------------ trang

    /// <summary>Khối khuôn mặt trên trang chấm công của nhân viên (UI P9-04).</summary>
    public MyFace Mine(int userId)
    {
        var info = FaceEnrollmentDAL.InfoByUser(userId);
        return new MyFace(info, info == null ? null : UserDAL.GetById(info.WitnessedBy)?.FullName, info == null ? null : CinemaDAL.GetById(info.CinemaId)?.Name,
            FaceConsent.Sections(_rules.FacePhotoRetentionDays));
    }

    public static int PendingCount(int cinemaId) => FacePunchDAL.PendingCount(cinemaId);

    /// <summary>Trang quản lý chấm công khuôn mặt của một rạp (UI A23); thisBrowserToken là mã trong cookie của trình duyệt đang xem.</summary>
    public FaceManage Manage(int? cinemaId, int? scopeCinemaId, string? thisBrowserToken)
    {
        Sweep();
        var cinemas = CinemaDAL.GetAll().Where(c => CinemaScopeRules.CanAccess(scopeCinemaId, c.Id)).OrderBy(c => c.Id).ToList();
        int id = cinemaId ?? scopeCinemaId ?? cinemas.FirstOrDefault()?.Id ?? 0;
        CinemaScopeRules.EnsureAccess(scopeCinemaId, id);
        var now = _clock.Now;
        var users = UserDAL.GetAll();
        var names = users.ToDictionary(u => u.Id, u => u.FullName);
        var all = AttendanceKioskDAL.ByCinema(id);
        var kiosks = all.Where(k => !k.IsPhone).ToList();
        var refs = FaceEnrollmentDAL.InfoByCinema(id).ToDictionary(e => e.UserId);
        var pending = FacePunchDAL.PendingByCinema(id).Select(p =>
        {
            var attempts = FacePunchDAL.ByCinema(id, p.Punch.AttemptAt.AddMinutes(-_rules.FaceAttemptWindowMinutes))
                .Where(a => a.Punch.UserId == p.Punch.UserId && a.Punch.Id != p.Punch.Id && a.Punch.AttemptAt <= p.Punch.AttemptAt).ToList();
            return new PendingFacePunch(p, names.GetValueOrDefault(p.Punch.UserId, string.Empty), refs.TryGetValue(p.Punch.UserId, out var r) && r.HasPhoto, attempts);
        }).ToList();
        var staff = users.Where(u => u.Active && RoleRouting.IsStaff(u.Role) && u.CinemaId == id).OrderBy(u => u.FullName)
            .Select(u => refs.TryGetValue(u.Id, out var e) ? new FaceStaffRow(u, e, names.GetValueOrDefault(e.WitnessedBy)) : new FaceStaffRow(u, null, null)).ToList();
        var mine = KioskService.Find(thisBrowserToken);
        return new FaceManage(id, cinemas, pending, kiosks, mine, staff, FacePunchDAL.ByCinema(id, now.AddDays(-7)), names,
            all.ToDictionary(k => k.Id, k => k.Name), MobilePunchService.Manage(id), all.Where(k => k.IsPhone).Select(k => k.Id).ToHashSet());
    }

    private static void Audit(int? by, string action, string entity, int entityId, string detail, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog { UserId = by, Action = action, EntityType = entity, EntityId = entityId.ToString(), Detail = detail, CreatedAt = now }, conn, tx);
}
