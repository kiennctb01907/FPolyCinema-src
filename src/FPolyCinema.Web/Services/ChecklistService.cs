using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Kết quả người kiểm gửi lên cho một điểm kiểm. Passed và Value đều rỗng là bỏ qua (lưu dở).</summary>
public sealed record ChecklistResultInput(int ItemId, int? AuditoriumId, bool? Passed, decimal? Value, string? Note);

/// <summary>Một điểm kiểm trên trang kèm mục gốc và kết quả mới nhất.</summary>
public sealed record ChecklistLine(CheckPoint Point, ChecklistItem Item, ChecklistResult? Latest, string? CheckerName);

/// <summary>Một kiểm tra tự động của đóng rạp (SPEC 3.17-16).</summary>
public sealed record SystemCheck(string Label, bool Ok, string Detail);

/// <summary>Trang kiểm tra (UI A18).</summary>
public sealed record ChecklistView(int CinemaId, string Kind, DateTime Date, bool Editable, ChecklistRun? Run, string? StarterName, string? CompleterName,
    List<ChecklistLine> Lines, List<string> Missing, Dictionary<string, List<string>> RoomBlockers, List<string> AreaWarnings, List<SystemCheck> SystemChecks);

/// <summary>Tình trạng hôm nay ở trang Vận hành ca (SPEC 3.17-17).</summary>
public sealed record ChecklistToday(bool HasItems, ChecklistRun? Run, Dictionary<string, List<string>> RoomBlockers, List<string> AreaWarnings);

/// <summary>
/// Kiểm tra mở rạp và đóng rạp (SPEC 3.17-12..16). Kết quả không sửa; kiểm lại thì thêm dòng mới, kết quả mới nhất có hiệu lực.
/// Chặn cho khách vào phòng chưa đạt qua EnsureRoomReady.
/// </summary>
public class ChecklistService
{
    private readonly IClock _clock;

    public ChecklistService(IClock clock) => _clock = clock;

    private static DateTime Today(DateTime now) => PricingCalculator.OperatingDate(now).Date;

    // ------------------------------------------------------------------ điểm kiểm và kết quả mới nhất

    /// <summary>Các điểm kiểm của một loại: mục theo phòng được tách cho từng phòng đang hoạt động.</summary>
    public static List<(CheckPoint Point, ChecklistItem Item)> Points(int cinemaId, string kind, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var rooms = AuditoriumDAL.GetActiveByCinema(cinemaId, conn, tx);
        var list = new List<(CheckPoint, ChecklistItem)>();
        foreach (var i in ChecklistItemDAL.ByCinema(cinemaId, kind, conn, tx).Where(i => i.Active))
        {
            if (i.Scope == ChecklistScope.Auditorium)
                list.AddRange(rooms.Select(r => (new CheckPoint(i.Id, r.Id, $"{r.Name}: {i.Name}", i.Area, i.Scope, i.Required), i)));
            else list.Add((new CheckPoint(i.Id, null, i.Name, i.Area, i.Scope, i.Required), i));
        }
        return list;
    }

    private static Dictionary<(int, int?), ChecklistResult> LatestResults(ChecklistRun? run, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var d = new Dictionary<(int, int?), ChecklistResult>();
        if (run == null) return d;
        foreach (var r in ChecklistResultDAL.ByRun(run.Id, conn, tx)) d[(r.ItemId, r.AuditoriumId)] = r;
        return d;
    }

    private static Dictionary<string, List<string>> RoomBlockers(int cinemaId, List<(CheckPoint Point, ChecklistItem Item)> points, IReadOnlyDictionary<(int, int?), bool> latest) =>
        AuditoriumDAL.GetActiveByCinema(cinemaId).Select(r => (r.Name, Blockers: ChecklistRules.RoomBlockers(points.Select(p => p.Point), r.Id, latest)))
            .Where(x => x.Blockers.Count > 0).ToDictionary(x => x.Name, x => x.Blockers);

    /// <summary>
    /// Chặn cho khách vào phòng chưa đạt kiểm tra mở rạp trong ngày vận hành (SPEC 3.17-14). Rạp chưa có mục mở rạp nào thì không chặn.
    /// </summary>
    public static void EnsureRoomReady(int cinemaId, int auditoriumId, string auditoriumName, DateTime now, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var points = Points(cinemaId, ChecklistKind.Opening, conn, tx);
        if (points.Count == 0) return;
        var latest = LatestResults(ChecklistRunDAL.Find(cinemaId, ChecklistKind.Opening, Today(now), conn, tx), conn, tx).ToDictionary(kv => kv.Key, kv => kv.Value.Passed);
        var blockers = ChecklistRules.RoomBlockers(points.Select(p => p.Point), auditoriumId, latest);
        if (blockers.Count == 0) return;
        throw new BusinessRuleException(ErrorCodes.ChecklistNotPassed,
            $"{auditoriumName} chưa đạt kiểm tra mở rạp hôm nay nên chưa cho khách vào: {string.Join("; ", blockers.Take(3))}{(blockers.Count > 3 ? $" và {blockers.Count - 3} mục khác" : null)}. Quản lý ca kiểm lại ở trang Kiểm tra mở rạp.",
            new { reasons = blockers });
    }

    // ------------------------------------------------------------------ trang kiểm tra

    /// <param name="viewerId">Người đang xem: không tính chính họ vào "nhân viên chưa ra ca" khi đóng rạp.</param>
    public ChecklistView View(int cinemaId, string? kind, DateTime? date, int? scopeCinemaId, int viewerId = 0)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var now = _clock.Now;
        var k = ChecklistKind.All.Contains(kind) ? kind! : ChecklistKind.Opening;
        var day = (date ?? Today(now)).Date;
        var run = ChecklistRunDAL.Find(cinemaId, k, day);
        var points = Points(cinemaId, k);
        var latest = LatestResults(run);
        var users = UserDAL.GetAll().ToDictionary(u => u.Id, u => u.FullName);
        var passed = latest.ToDictionary(kv => kv.Key, kv => kv.Value.Passed);
        var lines = points.Select(p => new ChecklistLine(p.Point, p.Item, latest.GetValueOrDefault(ChecklistRules.Key(p.Point)),
            latest.TryGetValue(ChecklistRules.Key(p.Point), out var r) ? users.GetValueOrDefault(r.RecordedBy) : null)).ToList();
        return new ChecklistView(cinemaId, k, day, day == Today(now), run, run != null ? users.GetValueOrDefault(run.StartedBy) : null,
            run?.CompletedBy is int cb ? users.GetValueOrDefault(cb) : null, lines, ChecklistRules.Missing(points.Select(p => p.Point), passed),
            k == ChecklistKind.Opening ? RoomBlockers(cinemaId, points, passed) : new(), ChecklistRules.AreaWarnings(points.Select(p => p.Point), passed),
            k == ChecklistKind.Closing ? SystemChecks(cinemaId, day, now, viewerId) : new());
    }

    /// <summary>Kiểm tự động khi đóng rạp (SPEC 3.17-16).</summary>
    public static List<SystemCheck> SystemChecks(int cinemaId, DateTime day, DateTime now, int viewerId)
    {
        var drawers = PosShiftDAL.OpenRows(cinemaId);
        var staff = AttendanceDAL.OpenAt(cinemaId).Where(a => a.UserId != viewerId).ToList();
        var names = UserDAL.GetAll().ToDictionary(u => u.Id, u => u.FullName);
        var (cleaning, notEnded) = ShowtimeDAL.ClosingCounts(cinemaId, BusinessDayRules.DayStart(day), BusinessDayRules.DayStart(day.AddDays(1)), now);
        return new List<SystemCheck>
        {
            new("Ca két đã đóng", drawers.Count == 0, drawers.Count == 0 ? "Không còn ca két nào mở." : string.Join(", ", drawers.Select(d => $"{d.TerminalCode} của {d.UserName}")) + " còn mở."),
            new("Nhân viên đã ra ca", staff.Count == 0, staff.Count == 0 ? "Ngoài bạn, không còn ai chưa ra ca." : string.Join(", ", staff.Select(s => names.GetValueOrDefault(s.UserId))) + " chưa ra ca."),
            new("Phòng đã dọn xong", cleaning == 0, cleaning == 0 ? "Không còn phòng đang dọn." : $"{cleaning} phòng đang dọn."),
            new("Suất chiếu đã kết thúc", notEnded == 0, notEnded == 0 ? "Mọi suất trong ngày đã kết thúc." : $"{notEnded} suất chưa kết thúc."),
        };
    }

    /// <summary>Ghi kết quả cho ngày vận hành hiện tại; tạo lượt kiểm tra nếu chưa có. Trả số kết quả đã ghi.</summary>
    public int SaveResults(int cinemaId, string? kind, IReadOnlyList<ChecklistResultInput> inputs, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        if (!ChecklistKind.All.Contains(kind)) throw FieldErrors.Of("kind", "Bạn chọn loại kiểm tra.");
        var given = inputs.Where(i => i.Passed != null || i.Value != null).ToList();
        if (given.Count == 0) throw FieldErrors.Of("results", "Bạn chưa ghi kết quả nào.");
        return DBUtil.InTransaction((conn, tx) =>
        {
            var now = _clock.Now;
            if (!CinemaDAL.LockForDayClose(cinemaId, conn, tx)) throw CategoryService.NotFound("Không tìm thấy rạp.");
            var points = Points(cinemaId, kind!, conn, tx).ToDictionary(p => ChecklistRules.Key(p.Point));
            var errors = new List<string>();
            foreach (var g in given)
            {
                if (!points.TryGetValue((g.ItemId, g.AuditoriumId), out var p)) { errors.Add("Có mục không thuộc danh mục đang dùng. Bạn tải lại trang."); continue; }
                if (ChecklistRules.ValidateResult(p.Point.Label, p.Item.MinValue, p.Item.MaxValue, g.Passed, g.Value, g.Note) is string err) errors.Add(err);
            }
            if (errors.Count > 0) throw new BusinessRuleException(ErrorCodes.ValidationFailed, string.Join(" ", errors.Distinct()), new { reasons = errors.Distinct().ToList() });
            var day = Today(now);
            var run = ChecklistRunDAL.Find(cinemaId, kind!, day, conn, tx);
            if (run == null)
            {
                run = new ChecklistRun { CinemaId = cinemaId, Kind = kind!, BusinessDate = day, StartedBy = by, StartedAt = now };
                ChecklistRunDAL.Insert(run, conn, tx);
            }
            foreach (var g in given)
            {
                var item = points[(g.ItemId, g.AuditoriumId)].Item;
                bool passed = ChecklistRules.AutoPass(g.Value, item.MinValue, item.MaxValue) ?? g.Passed!.Value;
                ChecklistResultDAL.Insert(new ChecklistResult
                {
                    RunId = run.Id, ItemId = g.ItemId, AuditoriumId = g.AuditoriumId, Passed = passed,
                    Value = ChecklistRules.HasRange(item.MinValue, item.MaxValue) ? g.Value : null, Note = string.IsNullOrWhiteSpace(g.Note) ? null : g.Note.Trim(),
                    RecordedBy = by, RecordedAt = now,
                }, conn, tx);
            }
            return given.Count;
        });
    }

    /// <summary>Hoàn tất kiểm tra của ngày vận hành hiện tại (SPEC 3.17-13, 3.17-16).</summary>
    public void Complete(int cinemaId, string? kind, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        if (!ChecklistKind.All.Contains(kind)) throw FieldErrors.Of("kind", "Bạn chọn loại kiểm tra.");
        DBUtil.InTransaction((conn, tx) =>
        {
            var now = _clock.Now;
            if (!CinemaDAL.LockForDayClose(cinemaId, conn, tx)) throw CategoryService.NotFound("Không tìm thấy rạp.");
            var run = ChecklistRunDAL.Find(cinemaId, kind!, Today(now), conn, tx)
                ?? throw new BusinessRuleException(ErrorCodes.ChecklistIncomplete, "Bạn chưa ghi kết quả nào cho hôm nay.");
            if (run.CompletedAt != null) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Kiểm tra hôm nay đã hoàn tất.");
            var points = Points(cinemaId, kind!, conn, tx);
            var missing = ChecklistRules.Missing(points.Select(p => p.Point), LatestResults(run, conn, tx).ToDictionary(kv => kv.Key, kv => kv.Value.Passed));
            if (missing.Count > 0)
                throw new BusinessRuleException(ErrorCodes.ChecklistIncomplete, $"Còn {missing.Count} mục bắt buộc chưa kiểm: {string.Join("; ", missing.Take(5))}.", new { reasons = missing });
            if (kind == ChecklistKind.Closing && PosShiftDAL.OpenRows(cinemaId, conn, tx) is { Count: > 0 } open)
                throw new BusinessRuleException(ErrorCodes.ChecklistIncomplete, $"Còn {open.Count} ca két đang mở. Đóng hết ca két trước khi hoàn tất đóng rạp.");
            run.CompletedBy = by;
            run.CompletedAt = now;
            ChecklistRunDAL.Update(run, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.ChecklistCompleted, EntityType = "ChecklistRuns", EntityId = run.Id.ToString(),
                Detail = $"{CinemaDAL.GetById(cinemaId, conn, tx)!.Name}: hoàn tất kiểm tra {StatusDisplay.Of(StatusDisplay.ChecklistKinds, kind).Label.ToLowerInvariant()} ngày {Fmt.Date(run.BusinessDate)}",
                CreatedAt = now,
            }, conn, tx);
        });
    }

    public ChecklistToday TodayStatus(int cinemaId)
    {
        var points = Points(cinemaId, ChecklistKind.Opening);
        if (points.Count == 0) return new ChecklistToday(false, null, new(), new());
        var run = ChecklistRunDAL.Find(cinemaId, ChecklistKind.Opening, Today(_clock.Now));
        var latest = LatestResults(run).ToDictionary(kv => kv.Key, kv => kv.Value.Passed);
        return new ChecklistToday(true, run, RoomBlockers(cinemaId, points, latest), ChecklistRules.AreaWarnings(points.Select(p => p.Point), latest));
    }

    // ------------------------------------------------------------------ danh mục (UI A19)

    public static void ValidateItem(ChecklistItemInput x)
    {
        var e = ChecklistRules.ValidateItem(x);
        if (e.Count > 0) throw FieldErrors.Of(e);
    }

    public int SaveItem(int? id, int cinemaId, ChecklistItemInput x, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        ValidateItem(x);
        var item = id is int i ? ChecklistItemDAL.GetById(i) : new ChecklistItem { CinemaId = cinemaId, Active = true };
        if (item == null || item.CinemaId != cinemaId) throw CategoryService.NotFound("Không tìm thấy mục kiểm tra.");
        if (id != null && ChecklistItemDAL.HasResults(item.Id) && (item.Kind != x.Kind || item.Scope != x.Scope))
            throw FieldErrors.Of("Scope", "Mục đã có kết quả nên không đổi loại hay phạm vi được. Bạn ngưng mục này và tạo mục mới.");
        item.Kind = x.Kind!;
        item.Area = x.Area!;
        item.Name = x.Name!.Trim();
        item.Scope = x.Scope!;
        item.Required = x.Required;
        item.MinValue = x.MinValue;
        item.MaxValue = x.MaxValue;
        item.Unit = string.IsNullOrWhiteSpace(x.Unit) ? null : x.Unit.Trim();
        item.SortOrder = x.SortOrder;
        if (id == null) ChecklistItemDAL.Insert(item); else ChecklistItemDAL.Update(item);
        return item.Id;
    }

    public void SetActive(int id, bool active, int? scopeCinemaId)
    {
        var item = ChecklistItemDAL.GetById(id);
        if (item == null || !CinemaScopeRules.CanAccess(scopeCinemaId, item.CinemaId)) throw CategoryService.NotFound("Không tìm thấy mục kiểm tra.");
        item.Active = active;
        ChecklistItemDAL.Update(item);
    }

    /// <summary>Danh mục mẫu (SPEC 3.17-12). Nội dung theo thói quen vận hành rạp; khoảng nhiệt độ theo khuyến nghị an toàn thực phẩm (giữ lạnh 0–5 °C, giữ nóng từ 60 °C).</summary>
    public static readonly ChecklistItemInput[] DefaultItems =
    {
        new(ChecklistKind.Opening, ChecklistArea.Safety, "Lối thoát nạn, hành lang thông thoáng; cửa thoát nạn mở được từ bên trong", ChecklistScope.Cinema, true, null, null, null, 10),
        new(ChecklistKind.Opening, ChecklistArea.Safety, "Đèn chỉ dẫn thoát nạn và đèn chiếu sáng sự cố sáng", ChecklistScope.Cinema, true, null, null, null, 20),
        new(ChecklistKind.Opening, ChecklistArea.Safety, "Bình chữa cháy đúng vị trí, đồng hồ áp suất ở vùng xanh", ChecklistScope.Cinema, true, null, null, null, 30),
        new(ChecklistKind.Opening, ChecklistArea.Safety, "Tủ trung tâm báo cháy không báo lỗi", ChecklistScope.Cinema, true, null, null, null, 40),
        new(ChecklistKind.Opening, ChecklistArea.Auditorium, "Máy chiếu và âm thanh chạy thử bình thường", ChecklistScope.Auditorium, true, null, null, null, 50),
        new(ChecklistKind.Opening, ChecklistArea.Auditorium, "Lối thoát hiểm trong phòng không bị chắn, đèn thoát nạn sáng", ChecklistScope.Auditorium, true, null, null, null, 60),
        new(ChecklistKind.Opening, ChecklistArea.Auditorium, "Ghế, lối đi, bậc thang an toàn; ghế hỏng đã khóa", ChecklistScope.Auditorium, true, null, null, null, 70),
        new(ChecklistKind.Opening, ChecklistArea.Auditorium, "Nhiệt độ phòng chiếu", ChecklistScope.Auditorium, false, 20, 28, "°C", 80),
        new(ChecklistKind.Opening, ChecklistArea.Concession, "Nhiệt độ tủ mát", ChecklistScope.Cinema, true, 0, 5, "°C", 90),
        new(ChecklistKind.Opening, ChecklistArea.Concession, "Nhiệt độ tủ giữ nóng", ChecklistScope.Cinema, true, 60, 100, "°C", 100),
        new(ChecklistKind.Opening, ChecklistArea.Concession, "Máy nổ bắp, máy nước sạch và chạy bình thường", ChecklistScope.Cinema, true, null, null, null, 110),
        new(ChecklistKind.Opening, ChecklistArea.Concession, "Nguyên liệu quá hạn đã loại bỏ", ChecklistScope.Cinema, false, null, null, null, 120),
        new(ChecklistKind.Opening, ChecklistArea.BoxOffice, "Máy POS, máy in vé, máy quét QR hoạt động", ChecklistScope.Cinema, true, null, null, null, 130),
        new(ChecklistKind.Opening, ChecklistArea.Hygiene, "Nhà vệ sinh sạch, đủ giấy và xà phòng", ChecklistScope.Cinema, false, null, null, null, 140),
        new(ChecklistKind.Closing, ChecklistArea.Auditorium, "Phòng không còn khách; đồ thất lạc đã thu về quầy", ChecklistScope.Auditorium, true, null, null, null, 10),
        new(ChecklistKind.Closing, ChecklistArea.Auditorium, "Máy chiếu, âm thanh đã tắt hoặc chuyển chế độ chờ", ChecklistScope.Auditorium, false, null, null, null, 20),
        new(ChecklistKind.Closing, ChecklistArea.Concession, "Thiết bị bếp đã tắt; nguyên liệu bảo quản đúng chỗ", ChecklistScope.Cinema, true, null, null, null, 30),
        new(ChecklistKind.Closing, ChecklistArea.BoxOffice, "Tiền đã bàn giao, két trung tâm đã khóa", ChecklistScope.Cinema, true, null, null, null, 40),
        new(ChecklistKind.Closing, ChecklistArea.Safety, "Không còn người trong rạp; cửa đã khóa, thiết bị điện không cần thiết đã tắt", ChecklistScope.Cinema, true, null, null, null, 50),
    };

    /// <summary>Nạp danh mục mẫu cho rạp chưa có mục nào. Trả số mục đã thêm.</summary>
    public static int SeedDefaults(int cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        if (ChecklistItemDAL.ByCinema(cinemaId, null, conn, tx).Count > 0) return 0;
        foreach (var x in DefaultItems)
            ChecklistItemDAL.Insert(new ChecklistItem
            {
                CinemaId = cinemaId, Kind = x.Kind!, Area = x.Area!, Name = x.Name!, Scope = x.Scope!, Required = x.Required, MinValue = x.MinValue, MaxValue = x.MaxValue,
                Unit = x.Unit, SortOrder = x.SortOrder, Active = true,
            }, conn, tx);
        return DefaultItems.Length;
    }
}
