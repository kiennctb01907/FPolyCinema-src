using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Một dòng danh sách hồ sơ (UI A20): bản đang áp dụng (hoặc bản sớm nhất nếu chưa tới ngày hiệu lực) và cảnh báo.</summary>
public sealed record EmploymentRow(User User, EmploymentContract? Current, List<string> Alerts);

/// <summary>Trang danh sách hồ sơ của một rạp kèm khối lương tối thiểu vùng.</summary>
public sealed record EmploymentList(string Region, List<EmploymentRow> Rows, List<MinimumWage> Rates, DateTime Today);

/// <summary>Hồ sơ một nhân viên: các bản theo ngày hiệu lực, bản đang áp dụng, mức tối thiểu đang áp dụng ở vùng của người đó.</summary>
public sealed record EmploymentDetail(User User, string? CinemaName, string Region, List<EmploymentContract> Versions, EmploymentContract? Current,
    MinimumWageRate? Minimum, List<string> Alerts, DateTime Today);

/// <summary>
/// Hồ sơ lao động và lương tối thiểu vùng (SPEC 3.18-01..05). Hồ sơ là các bản có ngày hiệu lực; bản đã áp dụng không sửa, không xóa.
/// Quản lý rạp làm hồ sơ cho nhân viên rạp mình, không làm cho chính mình; lương tối thiểu và vùng của rạp do quản lý toàn chuỗi nhập.
/// </summary>
public class EmploymentService
{
    private readonly IClock _clock;

    public EmploymentService(IClock clock) => _clock = clock;

    private DateTime Today => WorkShiftRules.WorkDate(_clock.Now);

    public static ContractTerms Terms(EmploymentContract c) =>
        new(c.ContractType, c.PartTimeWork, c.WageType, c.BaseRate, c.NormalDailyHours, c.WeeklyRestDay, c.StartDate, c.EndDate, c.EffectiveDate, c.Dependents, c.TaxCommitment);

    public static IReadOnlyList<ContractTerms> TermsOf(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        EmploymentContractDAL.ByUser(userId, conn, tx).Select(Terms).ToList();

    /// <summary>Các bản hồ sơ của mọi người, theo người.</summary>
    public static Dictionary<int, IReadOnlyList<ContractTerms>> AllTerms() =>
        EmploymentContractDAL.GetAll().GroupBy(c => c.UserId).ToDictionary(g => g.Key, g => (IReadOnlyList<ContractTerms>)g.Select(Terms).OrderBy(t => t.EffectiveFrom).ToList());

    public static MinimumWageRate Rate(MinimumWage m) => new(m.Region, m.EffectiveDate, m.MonthlyAmount, m.HourlyAmount);

    public static List<MinimumWageRate> Rates(SqlConnection? conn = null, SqlTransaction? tx = null) => MinimumWageDAL.GetAll(conn, tx).Select(Rate).ToList();

    /// <summary>Ngày lễ (bảng Holidays) dùng làm ngày nghỉ lễ của người lao động.</summary>
    public static HashSet<DateTime> Holidays(SqlConnection? conn = null, SqlTransaction? tx = null) => HolidayDAL.GetAll(conn, tx).Select(h => h.HolidayDate.Date).ToHashSet();

    /// <summary>Vùng lương của một người: vùng của rạp người đó; quản lý toàn chuỗi so với vùng I.</summary>
    public static string RegionOf(User u, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        u.CinemaId is int cid ? CinemaDAL.GetById(cid, conn, tx)?.WageRegion ?? WageRegion.I : WageRegion.I;

    /// <summary>Người có hồ sơ xem được trong phạm vi: nhân viên của rạp; quản lý toàn chuỗi chỉ người ở cấp chuỗi xem.</summary>
    private static bool InScope(User u, int? scopeCinemaId) =>
        u.Role != Roles.Customer && (u.CinemaId is int cid ? CinemaScopeRules.CanAccess(scopeCinemaId, cid) : scopeCinemaId == null);

    private static User Staff(int userId, int? scopeCinemaId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var u = UserDAL.GetById(userId, conn, tx);
        if (u == null || !InScope(u, scopeCinemaId)) throw CategoryService.NotFound("Không tìm thấy nhân viên.");
        return u;
    }

    private static void EnsureChain(int? scopeCinemaId)
    {
        if (scopeCinemaId != null) throw new BusinessRuleException(ErrorCodes.AccessDenied, "Chỉ quản lý toàn chuỗi nhập lương tối thiểu vùng và chọn vùng cho rạp.");
    }

    public EmploymentList List(int cinemaId, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var today = Today;
        var region = CinemaDAL.GetById(cinemaId)?.WageRegion ?? WageRegion.I;
        var all = EmploymentContractDAL.GetAll().GroupBy(c => c.UserId).ToDictionary(g => g.Key, g => g.OrderBy(c => c.EffectiveDate).ToList());
        var rates = MinimumWageDAL.GetAll();
        var rateList = rates.Select(Rate).ToList();
        var users = WorkShiftService.StaffOf(cinemaId).Where(u => InScope(u, scopeCinemaId)).ToList();
        var rows = users.Select(u =>
        {
            var versions = all.GetValueOrDefault(u.Id) ?? new List<EmploymentContract>();
            var terms = versions.Select(Terms).ToList();
            var current = EmploymentRules.ForDay(terms, today) is { } t ? versions.First(v => v.EffectiveDate == t.EffectiveFrom) : null;
            return new EmploymentRow(u, current, EmploymentRules.Alerts(terms, rateList, u.CinemaId == null ? WageRegion.I : region, today));
        }).ToList();
        return new EmploymentList(region, rows, rates.OrderBy(r => r.Region).ThenByDescending(r => r.EffectiveDate).ToList(), today);
    }

    public EmploymentDetail Get(int userId, int? scopeCinemaId)
    {
        var u = Staff(userId, scopeCinemaId);
        var today = Today;
        var versions = EmploymentContractDAL.ByUser(userId);
        var terms = versions.Select(Terms).ToList();
        var region = RegionOf(u);
        var rates = Rates();
        var current = EmploymentRules.At(terms, today) is { } t ? versions.First(v => v.EffectiveDate == t.EffectiveFrom) : null;
        return new EmploymentDetail(u, u.CinemaId is int cid ? CinemaDAL.GetById(cid)?.Name : null, region, versions, current,
            EmploymentRules.MinimumAt(rates, region, today), EmploymentRules.Alerts(terms, rates, region, today), today);
    }

    /// <summary>Thêm một bản hồ sơ (SPEC 3.18-01..03). Trả Id.</summary>
    public int Save(int userId, ContractInput x, int by, int? scopeCinemaId)
    {
        var u = Staff(userId, scopeCinemaId);
        ApprovalRules.EnsureDifferentApprover(u.Id, by);
        var now = _clock.Now;
        var today = Today;
        return DBUtil.InTransaction((conn, tx) =>
        {
            UserDAL.LockForSchedule(u.Id, conn, tx);
            var versions = EmploymentContractDAL.ByUser(u.Id, conn, tx);
            var region = RegionOf(u, conn, tx);
            var minimum = EmploymentRules.MinimumAt(Rates(conn, tx), region, x.EffectiveFrom ?? today);
            var errors = EmploymentRules.Validate(x, versions.Select(v => v.EffectiveDate).ToList(), today, minimum);
            if (errors.Count > 0) throw FieldErrors.Of(errors);
            var c = new EmploymentContract
            {
                UserId = u.Id, ContractType = x.ContractType!, PartTimeWork = x.PartTime, WageType = x.WageType!, BaseRate = x.BaseRate!.Value,
                NormalDailyHours = x.NormalDailyHours!.Value, WeeklyRestDay = x.WeeklyRestDay, StartDate = x.StartDate!.Value.Date, EndDate = x.EndDate?.Date,
                EffectiveDate = x.EffectiveFrom!.Value.Date, Note = string.IsNullOrWhiteSpace(x.Note) ? null : x.Note.Trim(), CreatedBy = by, CreatedAt = now,
                Dependents = x.Dependents ?? 0, TaxCommitment = x.TaxCommitment,
            };
            EmploymentContractDAL.Insert(c, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.EmploymentSaved, EntityType = "EmploymentContracts", EntityId = c.Id.ToString(),
                Detail = $"{u.FullName}: {StatusDisplay.Of(StatusDisplay.ContractTypes, c.ContractType).Label}, {WageText(c)}, hiệu lực từ {Fmt.Date(c.EffectiveDate)}",
                CreatedAt = now,
            }, conn, tx);
            return c.Id;
        });
    }

    public static string WageText(EmploymentContract c) => c.WageType == WageType.Hourly ? $"{Fmt.Money(c.BaseRate)}/giờ" : $"{Fmt.Money(c.BaseRate)}/tháng";

    /// <summary>Xóa bản chưa tới ngày hiệu lực (SPEC 3.18-02). Trả UserId.</summary>
    public int DeleteVersion(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        var today = Today;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var c = EmploymentContractDAL.GetById(id, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy bản hồ sơ.");
            var u = Staff(c.UserId, scopeCinemaId, conn, tx);
            ApprovalRules.EnsureDifferentApprover(u.Id, by);
            if (c.EffectiveDate.Date <= today) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bản hồ sơ đã áp dụng nên không xóa được; bạn thêm bản mới để thay đổi.");
            EmploymentContractDAL.Delete(id, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.EmploymentDeleted, EntityType = "EmploymentContracts", EntityId = id.ToString(),
                Detail = $"{u.FullName}: xóa bản hiệu lực từ {Fmt.Date(c.EffectiveDate)} ({WageText(c)})", CreatedAt = now,
            }, conn, tx);
            return u.Id;
        });
    }

    /// <summary>Thêm mức lương tối thiểu vùng (SPEC 3.18-04).</summary>
    public int AddMinimum(string? region, DateTime? effectiveFrom, long? monthly, long? hourly, string? note, int by, int? scopeCinemaId)
    {
        EnsureChain(scopeCinemaId);
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var errors = EmploymentRules.ValidateMinimum(region, effectiveFrom, monthly, hourly, note, Rates(conn, tx), Today);
            if (errors.Count > 0) throw FieldErrors.Of(errors);
            var m = new MinimumWage
            {
                Region = region!, EffectiveDate = effectiveFrom!.Value.Date, MonthlyAmount = monthly!.Value, HourlyAmount = hourly!.Value,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), CreatedBy = by, CreatedAt = now,
            };
            MinimumWageDAL.Insert(m, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.MinimumWageSaved, EntityType = "MinimumWages", EntityId = m.Id.ToString(),
                Detail = $"Vùng {m.Region} từ {Fmt.Date(m.EffectiveDate)}: {Fmt.Money(m.MonthlyAmount)}/tháng, {Fmt.Money(m.HourlyAmount)}/giờ", CreatedAt = now,
            }, conn, tx);
            return m.Id;
        });
    }

    public void DeleteMinimum(int id, int by, int? scopeCinemaId)
    {
        EnsureChain(scopeCinemaId);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var m = MinimumWageDAL.GetById(id, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy mức lương tối thiểu.");
            if (m.EffectiveDate.Date <= Today) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Mức đã có hiệu lực nên không xóa được.");
            MinimumWageDAL.Delete(id, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.MinimumWageSaved, EntityType = "MinimumWages", EntityId = id.ToString(),
                Detail = $"Xóa mức vùng {m.Region} từ {Fmt.Date(m.EffectiveDate)}", CreatedAt = now,
            }, conn, tx);
        });
    }

    /// <summary>Chọn vùng lương tối thiểu cho rạp (SPEC 3.18-04).</summary>
    public void SetRegion(int cinemaId, string? region, int by, int? scopeCinemaId)
    {
        EnsureChain(scopeCinemaId);
        if (!WageRegion.All.Contains(region)) throw FieldErrors.Of("region", "Bạn chọn vùng.");
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var c = CinemaDAL.GetById(cinemaId, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy rạp.");
            if (c.WageRegion == region) return;
            CinemaDAL.SetWageRegion(cinemaId, region!, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.MinimumWageSaved, EntityType = "Cinemas", EntityId = cinemaId.ToString(),
                Detail = $"{c.Name}: vùng lương {c.WageRegion} → {region}", CreatedAt = now,
            }, conn, tx);
        });
    }
}
