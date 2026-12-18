using System.Text.Json;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Một dòng bảng lương kèm người và chi tiết.</summary>
public sealed record PayrollRow(User User, PayrollLine Line, PayrollResult Detail);

/// <summary>Trang bảng lương (UI A26).</summary>
public sealed record PayrollPage(Cinema Cinema, DateTime Month, DateTime CurrentMonth, TimesheetClose? TimesheetClose, PayrollRun? Run, string? CalculatedByName,
    string? LockedByName, List<PayrollRow> Rows, List<PayAdjustment> Adjustments, IReadOnlyDictionary<int, string> Names, List<User> Staff, bool CanAdvance,
    DateTime Today);

/// <summary>Kết quả tạo tạm ứng kỳ 1 (SPEC 3.26-10).</summary>
public sealed record AdvanceResult(List<(string Name, long Amount)> Created, List<(string Name, string Reason)> Skipped);

/// <summary>Tham số lương theo khóa: mức đang áp dụng và các mức (UI A27).</summary>
public sealed record PayrollParamGroup(string Key, PayrollParameter? Current, List<PayrollParameter> Upcoming, List<PayrollParameter> Past);

/// <summary>Phiếu lương (UI P14).</summary>
public sealed record Payslip(PayrollRun Run, string CinemaName, User User, PayrollLine Line, PayrollResult Detail);

/// <summary>
/// Lương tạm tính (SPEC 3.26): tham số có ngày hiệu lực, khoản điều chỉnh, tạm ứng kỳ 1, tính và chốt bảng lương tháng của một rạp, phiếu lương, CSV.
/// Chỉ quản lý rạp của rạp đó và quản lý toàn chuỗi (ManagerOnly); tham số chỉ quản lý toàn chuỗi sửa.
/// </summary>
public class PayrollService
{
    private readonly IClock _clock;
    private readonly CinemaRules _rules;

    public PayrollService(IClock clock, CinemaRules rules)
    {
        _clock = clock;
        _rules = rules;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static PayrollResult Detail(PayrollLine l) => JsonSerializer.Deserialize<PayrollResult>(l.DetailJson, Json)!;

    private DateTime Today => WorkShiftRules.WorkDate(_clock.Now);

    private static DateTime First(DateTime month) => new(month.Year, month.Month, 1);

    private static string MonthText(DateTime month) => $"{month:MM/yyyy}";

    private static PayrollParamValue Value(PayrollParameter p) => new(p.ParamKey, p.Value, p.EffectiveDate);

    // ------------------------------------------------------------------ tham số (SPEC 3.26-01)

    public List<PayrollParamGroup> Parameters()
    {
        var today = Today;
        var all = PayrollParameterDAL.GetAll();
        return PayrollParameterKey.All.Select(k =>
        {
            var rows = all.Where(p => p.ParamKey == k).OrderByDescending(p => p.EffectiveDate).ToList();
            var current = rows.FirstOrDefault(p => p.EffectiveDate.Date <= today);
            return new PayrollParamGroup(k, current, rows.Where(p => p.EffectiveDate.Date > today).OrderBy(p => p.EffectiveDate).ToList(),
                rows.Where(p => p.EffectiveDate.Date <= today && p != current).ToList());
        }).ToList();
    }

    private static void EnsureChain(int? scopeCinemaId)
    {
        if (scopeCinemaId != null) throw new BusinessRuleException(ErrorCodes.AccessDenied, "Chỉ quản lý toàn chuỗi sửa tham số lương.");
    }

    public int AddParameter(string? key, string? value, DateTime? effectiveFrom, string? note, int by, int? scopeCinemaId)
    {
        EnsureChain(scopeCinemaId);
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var errors = PayrollRules.ValidateParameter(key, value, effectiveFrom, note, PayrollParameterDAL.GetAll(conn, tx).Select(Value), Today);
            if (errors.Count > 0) throw FieldErrors.Of(errors);
            var p = new PayrollParameter
            {
                ParamKey = key!, Value = value!.Trim(), EffectiveDate = effectiveFrom!.Value.Date, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                CreatedBy = by, CreatedAt = now,
            };
            PayrollParameterDAL.Insert(p, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.PayrollParameterSaved, EntityType = "PayrollParameters", EntityId = p.Id.ToString(), CreatedAt = now,
                Detail = $"Thêm mức {StatusDisplay.Of(StatusDisplay.PayrollParameterKeys, p.ParamKey).Label} = {p.Value} từ {Fmt.Date(p.EffectiveDate)}" + (p.Note == null ? "" : $"; căn cứ: {p.Note}"),
            }, conn, tx);
            return p.Id;
        });
    }

    public void DeleteParameter(int id, int by, int? scopeCinemaId)
    {
        EnsureChain(scopeCinemaId);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var p = PayrollParameterDAL.GetById(id, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy mức tham số.");
            if (p.EffectiveDate.Date <= Today) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Mức đã có hiệu lực không xóa được; thêm mức mới với ngày hiệu lực sau.");
            PayrollParameterDAL.Delete(p.Id, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.PayrollParameterSaved, EntityType = "PayrollParameters", EntityId = p.Id.ToString(), CreatedAt = now,
                Detail = $"Xóa mức {StatusDisplay.Of(StatusDisplay.PayrollParameterKeys, p.ParamKey).Label} = {p.Value} từ {Fmt.Date(p.EffectiveDate)} (chưa tới ngày hiệu lực)",
            }, conn, tx);
        });
    }

    // ------------------------------------------------------------------ trang bảng lương (UI A26)

    public PayrollPage Page(int cinemaId, DateTime? month, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var cinema = CinemaDAL.GetById(cinemaId) ?? throw CategoryService.NotFound("Không tìm thấy rạp.");
        var today = Today;
        var current = First(today);
        var m = month is DateTime x && First(x) <= current ? First(x) : current.AddMonths(-1);
        var run = PayrollRunDAL.Find(cinemaId, m);
        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        string? Name(int? id) => id is int i && users.TryGetValue(i, out var u) ? u.FullName : null;
        var rows = run == null ? new List<PayrollRow>()
            : PayrollLineDAL.ByRun(run.Id).Select(l => new PayrollRow(users[l.UserId], l, Detail(l))).OrderBy(r => r.User.FullName).ToList();
        var adjustments = PayAdjustmentDAL.ForMonth(cinemaId, m);
        return new PayrollPage(cinema, m, current, TimesheetCloseDAL.Active(cinemaId, m), run, Name(run?.CalculatedBy), Name(run?.LockedBy), rows, adjustments,
            users.ToDictionary(u => u.Key, u => u.Value.FullName),
            WorkShiftService.StaffOf(cinemaId).Where(u => u.CinemaId == cinemaId).ToList(),
            run?.Status != PayrollRunStatus.Locked && today >= m.AddDays(PayrollRules.AdvanceFromDay - 1), today);
    }

    // ------------------------------------------------------------------ dữ liệu tính lương

    private sealed record Source(Dictionary<int, List<PaySpan>> Spans, Dictionary<int, List<PaidLeaveDay>> Leave, HashSet<DateTime> Holidays,
        Dictionary<int, IReadOnlyList<ContractTerms>> Terms);

    /// <summary>Khoảng tính công (đã có giờ ra) và ngày nghỉ có lương của các người ở rạp trong tháng (theo ngày vận hành).</summary>
    private Source Load(int cinemaId, DateTime first, SqlConnection? conn, SqlTransaction? tx)
    {
        DateTime from = BusinessDayRules.DayStart(first), until = BusinessDayRules.DayStart(first.AddMonths(1));
        var shifts = WorkShiftDAL.StartingBetween(cinemaId, from.AddDays(-1), until.AddDays(1), conn, tx).ToDictionary(s => s.Id);
        var spans = new Dictionary<int, List<PaySpan>>();
        foreach (var a in AttendanceDAL.InBetween(cinemaId, null, from, until, conn, tx))
        {
            var shift = a.WorkShiftId is int sid ? shifts.GetValueOrDefault(sid) ?? WorkShiftDAL.GetById(sid, conn, tx) : null;
            var slot = shift == null ? null : new ShiftSlot(shift.Id, shift.CinemaId, shift.UserId, shift.Position, shift.StartAt, shift.EndAt);
            var s = AttendanceRules.PaidSpans(slot, AttendanceService.Effective(a), a.ExtraApprovedMinutes, _rules);
            if (s.Count == 0) continue;
            if (!spans.TryGetValue(a.UserId, out var list)) spans[a.UserId] = list = new List<PaySpan>();
            list.AddRange(s);
        }
        var last = first.AddMonths(1).AddDays(-1);
        var leave = new Dictionary<int, List<PaidLeaveDay>>();
        foreach (var r in LeaveRequestDAL.Overlapping(cinemaId, null, first, last, LeaveStatus.Approved, conn, tx).Where(r => LeaveRules.IsPaid(r.LeaveType)))
        {
            if (!leave.TryGetValue(r.UserId, out var list)) leave[r.UserId] = list = new List<PaidLeaveDay>();
            list.AddRange(LeaveRules.Dates(r.FromDate, r.ToDate).Where(d => d >= first && d <= last).Select(d => new PaidLeaveDay(d, r.LeaveType, r.HalfDay ? 0.5m : 1m)));
        }
        var terms = EmploymentContractDAL.GetAll(conn, tx).GroupBy(c => c.UserId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ContractTerms>)g.Select(EmploymentService.Terms).OrderBy(t => t.EffectiveFrom).ToList());
        return new Source(spans, leave, EmploymentService.Holidays(conn, tx), terms);
    }

    private static PayAdjustmentInput Input(PayAdjustment a) => new(a.Id, a.Kind, a.Amount, a.Amount - a.AppliedAmount, a.Reason, a.DecisionNo, a.Month);

    private sealed record Computed(List<(int UserId, PayrollResult Result)> Lines, PayrollParams Params, long RegionMinimum);

    /// <summary>Tính mọi dòng của bảng lương; lỗi chặn thì ném PAYROLL_BLOCKED liệt kê đủ lý do (SPEC 3.26-11).</summary>
    private Computed Compute(int cinemaId, DateTime first, SqlConnection conn, SqlTransaction tx)
    {
        var reasons = new List<string>();
        if (TimesheetCloseDAL.Active(cinemaId, first, conn, tx) == null)
            reasons.Add($"Bảng công tháng {MonthText(first)} chưa chốt. Chốt bảng công ở trang Chấm công trước.");
        if (PayrollRunDAL.GetAll(conn, tx).FirstOrDefault(r => r.CinemaId == cinemaId && r.Month < first && r.Status == PayrollRunStatus.Draft) is { } older)
            reasons.Add($"Bảng lương tháng {MonthText(older.Month)} còn là bản nháp. Chốt tháng đó trước để biết khoản bồi thường còn dư.");
        var (p, missing) = PayrollRules.ParamsAt(PayrollParameterDAL.GetAll(conn, tx).Select(Value), first);
        if (missing.Count > 0)
            reasons.Add("Chưa có tham số lương áp dụng cho tháng này: " + string.Join(", ", missing.Select(k => StatusDisplay.Of(StatusDisplay.PayrollParameterKeys, k).Label)) + ".");
        var src = Load(cinemaId, first, conn, tx);
        var adjustments = PayAdjustmentDAL.ForMonth(cinemaId, first, conn, tx).GroupBy(a => a.UserId).ToDictionary(g => g.Key, g => g.Select(Input).ToList());
        var last = first.AddMonths(1).AddDays(-1);
        var users = UserDAL.GetAll(conn, tx).ToDictionary(u => u.Id);
        var candidates = users.Values.Where(u => u.CinemaId == cinemaId && u.Role != Roles.Customer).Select(u => u.Id)
            .Union(src.Spans.Keys).Union(src.Leave.Keys).Union(adjustments.Keys).Distinct().ToList();
        var noContract = candidates.Where(id => (src.Spans.ContainsKey(id) || adjustments.ContainsKey(id)) && EmploymentRules.ForDay(src.Terms.GetValueOrDefault(id) ?? Array.Empty<ContractTerms>(), last) == null)
            .Select(id => users[id].FullName).OrderBy(n => n).ToList();
        if (noContract.Count > 0) reasons.Add("Chưa có hồ sơ lao động (có giờ tính công hoặc khoản điều chỉnh): " + string.Join(", ", noContract) + ".");
        if (reasons.Count > 0) throw new BusinessRuleException(ErrorCodes.PayrollBlocked, "Chưa tính được bảng lương: " + string.Join(" ", reasons), new { reasons });

        var region = CinemaDAL.GetById(cinemaId, conn, tx)?.WageRegion ?? WageRegion.I;
        long regionMin = EmploymentRules.MinimumAt(EmploymentService.Rates(conn, tx), region, last)?.Monthly ?? 0;
        var lines = new List<(int, PayrollResult)>();
        foreach (var id in candidates)
        {
            var terms = src.Terms.GetValueOrDefault(id);
            if (terms == null || EmploymentRules.ForDay(terms, last) == null) continue;
            var r = PayrollRules.Calculate(new PayrollInput(first, terms, src.Spans.GetValueOrDefault(id) ?? new(), src.Leave.GetValueOrDefault(id) ?? new(), src.Holidays,
                adjustments.GetValueOrDefault(id) ?? new(), p!, regionMin));
            if (r.PaidMinutes > 0 || r.PaidDays.Count > 0 || r.Adjustments.Count > 0) lines.Add((id, r));
        }
        return new Computed(lines, p!, regionMin);
    }

    private static PayrollLine LineOf(int runId, int userId, PayrollResult r) => new()
    {
        RunId = runId, UserId = userId, GrossIncome = r.Gross, ExemptIncome = r.Exempt, SocialInsurance = r.Social, HealthInsurance = r.Health,
        UnemploymentInsurance = r.Unemployment, TaxableIncome = r.Taxable, IncomeTax = r.Tax, Advance = r.Advance, Damage = r.Damage, Arrears = r.Arrears,
        Recovery = r.Recovery, NetPay = r.Net, DetailJson = JsonSerializer.Serialize(r, Json),
    };

    // ------------------------------------------------------------------ tính, chốt (SPEC 3.26-11, 3.26-12)

    public int Calculate(int cinemaId, DateTime month, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var first = First(month);
        var now = _clock.Now;
        if (first >= First(Today)) throw new BusinessRuleException(ErrorCodes.PayrollBlocked, "Chỉ tính bảng lương của tháng đã qua.", new { reasons = new[] { "Chỉ tính bảng lương của tháng đã qua." } });
        return DBUtil.InTransaction((conn, tx) =>
        {
            var run = PayrollRunDAL.Find(cinemaId, first, conn, tx);
            if (run?.Status == PayrollRunStatus.Locked) throw new BusinessRuleException(ErrorCodes.PayrollLocked, $"Bảng lương tháng {MonthText(first)} đã chốt nên không tính lại.");
            var c = Compute(cinemaId, first, conn, tx);
            if (run == null)
            {
                run = new PayrollRun { CinemaId = cinemaId, Month = first, Status = PayrollRunStatus.Draft, CalculatedBy = by, CalculatedAt = now };
                PayrollRunDAL.Insert(run, conn, tx);
            }
            else
            {
                run.CalculatedBy = by;
                run.CalculatedAt = now;
                PayrollRunDAL.Update(run, conn, tx);
                PayrollLineDAL.DeleteByRun(run.Id, conn, tx);
            }
            foreach (var (uid, r) in c.Lines) PayrollLineDAL.Insert(LineOf(run.Id, uid, r), conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.PayrollCalculated, EntityType = "PayrollRuns", EntityId = run.Id.ToString(), CreatedAt = now,
                Detail = $"Tính bảng lương tạm tính tháng {MonthText(first)} của {CinemaDAL.GetById(cinemaId, conn, tx)?.Name}: {c.Lines.Count} người, thực nhận {Fmt.Money(c.Lines.Sum(l => l.Result.Net))}",
            }, conn, tx);
            return run.Id;
        });
    }

    public void Lock(int cinemaId, DateTime month, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var first = First(month);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var run = PayrollRunDAL.Find(cinemaId, first, conn, tx) ?? throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Chưa tính bảng lương tháng này.");
            if (run.Status == PayrollRunStatus.Locked) throw new BusinessRuleException(ErrorCodes.PayrollLocked, $"Bảng lương tháng {MonthText(first)} đã chốt.");
            // Tính lại trong cùng transaction: số liệu đổi từ lần tính thì yêu cầu tính lại để quản lý xem trước khi chốt
            var c = Compute(cinemaId, first, conn, tx);
            var stored = PayrollLineDAL.ByRun(run.Id, conn, tx).ToDictionary(l => l.UserId, l => l.NetPay);
            var users = UserDAL.GetAll(conn, tx).ToDictionary(u => u.Id, u => u.FullName);
            var reasons = new List<string>();
            if (stored.Count != c.Lines.Count || c.Lines.Any(l => !stored.TryGetValue(l.UserId, out var net) || net != l.Result.Net))
                reasons.Add($"Số liệu đã thay đổi từ lần tính lúc {Fmt.DateTime(run.CalculatedAt)}. Bấm Tính lại, xem lại rồi chốt.");
            var negative = c.Lines.Where(l => l.Result.Net < 0).Select(l => $"{users[l.UserId]} ({Fmt.Money(l.Result.Net)})").ToList();
            if (negative.Count > 0) reasons.Add("Có người thực nhận âm: " + string.Join(", ", negative) + ". Giảm tạm ứng hoặc truy thu rồi tính lại.");
            if (reasons.Count > 0) throw new BusinessRuleException(ErrorCodes.PayrollBlocked, "Chưa chốt được: " + string.Join(" ", reasons), new { reasons });
            run.Status = PayrollRunStatus.Locked;
            run.LockedBy = by;
            run.LockedAt = now;
            run.ParametersJson = JsonSerializer.Serialize(new { c.Params, RegionMonthlyMinimum = c.RegionMinimum }, Json);
            PayrollRunDAL.Update(run, conn, tx);
            // Cộng phần đã áp cho các khoản điều chỉnh (SPEC 3.26-09)
            var all = PayAdjustmentDAL.ForMonth(cinemaId, first, conn, tx).ToDictionary(a => a.Id);
            foreach (var applied in c.Lines.SelectMany(l => l.Result.Adjustments))
            {
                var a = all[applied.Id];
                a.AppliedAmount += applied.Applied;
                a.AppliedRunId = run.Id;
                PayAdjustmentDAL.Update(a, conn, tx);
            }
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.PayrollLocked, EntityType = "PayrollRuns", EntityId = run.Id.ToString(), CreatedAt = now,
                Detail = $"Chốt bảng lương tạm tính tháng {MonthText(first)} của {CinemaDAL.GetById(cinemaId, conn, tx)?.Name}: {c.Lines.Count} người, thực nhận {Fmt.Money(c.Lines.Sum(l => l.Result.Net))}",
            }, conn, tx);
        });
    }

    // ------------------------------------------------------------------ khoản điều chỉnh, tạm ứng (SPEC 3.26-08, 3.26-10)

    private static void EnsureRunOpen(int cinemaId, DateTime first, SqlConnection conn, SqlTransaction tx)
    {
        if (PayrollRunDAL.Find(cinemaId, first, conn, tx) is { Status: PayrollRunStatus.Locked })
            throw new BusinessRuleException(ErrorCodes.PayrollLocked, $"Bảng lương tháng {MonthText(first)} đã chốt; ghi khoản này vào tháng sau.");
    }

    public int AddAdjustment(int cinemaId, int? userId, DateTime? month, string? kind, long? amount, string? reason, string? decisionNo, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var staff = userId is int uid ? UserDAL.GetById(uid) : null;
        if (staff == null || staff.CinemaId != cinemaId || staff.Role == Roles.Customer) throw FieldErrors.Of("userId", "Bạn chọn nhân viên của rạp này.");
        ApprovalRules.EnsureDifferentApprover(staff.Id, by);
        var errors = PayrollRules.ValidateAdjustment(kind, amount, reason, decisionNo);
        if (month == null) errors["month"] = "Bạn chọn tháng áp dụng.";
        if (errors.Count > 0) throw FieldErrors.Of(errors);
        var first = First(month!.Value);
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            EnsureRunOpen(cinemaId, first, conn, tx);
            var a = new PayAdjustment
            {
                CinemaId = cinemaId, UserId = staff.Id, Month = first, Kind = kind!, Amount = amount!.Value, Reason = reason!.Trim(),
                DecisionNo = string.IsNullOrWhiteSpace(decisionNo) ? null : decisionNo.Trim(), CreatedBy = by, CreatedAt = now,
            };
            PayAdjustmentDAL.Insert(a, conn, tx);
            AdjustmentAudit(a, AuditAction.PayAdjustmentSaved, "Ghi", staff.FullName, by, now, conn, tx);
            return a.Id;
        });
    }

    public void DeleteAdjustment(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var a = PayAdjustmentDAL.GetById(id, conn, tx);
            if (a == null || !CinemaScopeRules.CanAccess(scopeCinemaId, a.CinemaId)) throw CategoryService.NotFound("Không tìm thấy khoản điều chỉnh.");
            if (a.AppliedRunId != null || a.AppliedAmount > 0)
                throw new BusinessRuleException(ErrorCodes.PayrollLocked, "Khoản này đã áp vào bảng lương đã chốt nên không xóa; ghi truy lĩnh hoặc truy thu ở tháng sau.");
            EnsureRunOpen(a.CinemaId, a.Month, conn, tx);
            PayAdjustmentDAL.Delete(a.Id, conn, tx);
            AdjustmentAudit(a, AuditAction.PayAdjustmentDeleted, "Xóa", UserDAL.GetById(a.UserId, conn, tx)!.FullName, by, now, conn, tx);
        });
    }

    private static void AdjustmentAudit(PayAdjustment a, string action, string verb, string name, int by, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog
        {
            UserId = by, Action = action, EntityType = "PayAdjustments", EntityId = a.Id.ToString(), CreatedAt = now,
            Detail = $"{verb} {StatusDisplay.Of(StatusDisplay.PayAdjustmentKinds, a.Kind).Label.ToLowerInvariant()} {Fmt.Money(a.Amount)} tháng {MonthText(a.Month)} cho {name}" +
                     (a.DecisionNo == null ? "" : $", quyết định {a.DecisionNo}") + $"; lý do: {a.Reason}",
        }, conn, tx);

    /// <summary>Tạm ứng kỳ 1 cho người hưởng lương giờ của rạp (SPEC 3.26-10).</summary>
    public AdvanceResult FirstHalfAdvance(int cinemaId, DateTime month, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var first = First(month);
        var today = Today;
        if (today < first.AddDays(PayrollRules.AdvanceFromDay - 1))
            throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"Tạm ứng kỳ 1 tạo được từ ngày {PayrollRules.AdvanceFromDay}/{first:MM/yyyy}.");
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            EnsureRunOpen(cinemaId, first, conn, tx);
            var src = Load(cinemaId, first, conn, tx);
            var existing = PayAdjustmentDAL.ForMonth(cinemaId, first, conn, tx)
                .Where(a => a.Month == first && a.Kind == PayAdjustmentKind.Advance && a.Reason == PayrollRules.AdvanceReason).Select(a => a.UserId).ToHashSet();
            var mid = first.AddDays(PayrollRules.AdvanceFromDay - 2);
            var created = new List<(string, long)>();
            var skipped = new List<(string, string)>();
            foreach (var u in UserDAL.GetAll(conn, tx).Where(u => u.CinemaId == cinemaId && u.Role != Roles.Customer && u.Id != by).OrderBy(u => u.FullName))
            {
                var terms = src.Terms.GetValueOrDefault(u.Id);
                var t = terms == null ? null : EmploymentRules.ForDay(terms, mid);
                if (t == null) { if (src.Spans.ContainsKey(u.Id)) skipped.Add((u.FullName, "Chưa có hồ sơ lao động")); continue; }
                if (t.WageType != WageType.Hourly) continue;
                if (existing.Contains(u.Id)) { skipped.Add((u.FullName, "Đã có tạm ứng kỳ 1 của tháng này")); continue; }
                long amount = PayrollRules.FirstHalfAdvance(first, terms!, src.Spans.GetValueOrDefault(u.Id) ?? new(), src.Leave.GetValueOrDefault(u.Id) ?? new(), src.Holidays);
                if (amount <= 0) { skipped.Add((u.FullName, "Chưa có giờ tính công từ ngày 1 đến 15")); continue; }
                var a = new PayAdjustment
                {
                    CinemaId = cinemaId, UserId = u.Id, Month = first, Kind = PayAdjustmentKind.Advance, Amount = amount, Reason = PayrollRules.AdvanceReason,
                    CreatedBy = by, CreatedAt = now,
                };
                PayAdjustmentDAL.Insert(a, conn, tx);
                AdjustmentAudit(a, AuditAction.PayAdjustmentSaved, "Ghi", u.FullName, by, now, conn, tx);
                created.Add((u.FullName, amount));
            }
            return new AdvanceResult(created, skipped);
        });
    }

    // ------------------------------------------------------------------ CSV, phiếu lương (SPEC 3.26-13, 3.26-14)

    public static readonly string[] CsvHeader =
    {
        "Nhân viên", "Vai trò", "Hợp đồng", "Lương giờ áp dụng", "Giờ tính công", "Giờ bình thường", "Giờ đêm", "Giờ làm thêm", "Giờ ngày nghỉ tuần", "Giờ ngày lễ",
        "Tiền theo giờ", "Ngày được trả", "Tiền ngày được trả", "Truy lĩnh", "Tổng thu nhập", "Miễn thuế", "BHXH", "BHYT", "BHTN", "Thu nhập tính thuế", "Thuế TNCN",
        "Tạm ứng", "Bồi thường", "Truy thu", "Thực nhận",
    };

    public (byte[] Csv, DateTime Month) Export(int cinemaId, DateTime month, int by, int? scopeCinemaId)
    {
        var page = Page(cinemaId, month, scopeCinemaId);
        if (page.Run == null) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Chưa tính bảng lương tháng này.");
        string H(PayrollResult r, params string[] cats) => AttendanceRules.HoursText(r.Hours.Where(h => cats.Contains(h.Category)).Sum(h => h.Minutes));
        var csv = StatisticsService.Csv(CsvHeader, page.Rows.Select(row =>
        {
            var r = row.Detail;
            return new object?[]
            {
                row.User.FullName, StatusDisplay.RoleLabel(row.User.Role), StatusDisplay.Of(StatusDisplay.ContractTypes, r.ContractType).Label, PayrollRules.Round(r.HourlyRate),
                AttendanceRules.HoursText(r.PaidMinutes), H(r, PayCategory.NormalDay, PayCategory.NormalNight),
                H(r, PayCategory.NormalNight, PayCategory.OtNight, PayCategory.RestNight, PayCategory.HolidayNight), H(r, PayCategory.OtDay, PayCategory.OtNight),
                H(r, PayCategory.RestDay, PayCategory.RestNight), H(r, PayCategory.HolidayDay, PayCategory.HolidayNight),
                r.HoursAmount, Fmt.Decimal(r.PaidDays.Sum(d => d.Days)), r.PaidDaysAmount, r.Arrears, r.Gross, r.Exempt, r.Social, r.Health, r.Unemployment, r.Taxable, r.Tax,
                r.Advance, r.Damage, r.Recovery, r.Net,
            };
        }));
        AuditLogDAL.Insert(new AuditLog
        {
            UserId = by, Action = AuditAction.PayrollExported, EntityType = "PayrollRuns", EntityId = page.Run.Id.ToString(), CreatedAt = _clock.Now,
            Detail = $"Xuất CSV bảng lương tạm tính tháng {MonthText(page.Month)} của {page.Cinema.Name} ({(page.Run.Status == PayrollRunStatus.Locked ? "đã chốt" : "bản nháp")}, {page.Rows.Count} người)",
        });
        return (csv, page.Month);
    }

    /// <summary>Phiếu lương của chính người đó trong các bảng lương đã chốt, mới nhất trước (SPEC 3.26-13).</summary>
    public List<(PayrollRun Run, string CinemaName, long Net)> MySlips(int userId)
    {
        var cinemas = CinemaDAL.GetAll().ToDictionary(c => c.Id, c => c.Name);
        return PayrollRunDAL.LockedForUser(userId).Select(r => (r, cinemas.GetValueOrDefault(r.CinemaId, string.Empty), PayrollLineDAL.Find(r.Id, userId)!.NetPay)).ToList();
    }

    public Payslip MySlip(int runId, int userId)
    {
        var run = PayrollRunDAL.GetById(runId);
        var line = run?.Status == PayrollRunStatus.Locked ? PayrollLineDAL.Find(run.Id, userId) : null;
        if (line == null) throw CategoryService.NotFound("Không tìm thấy phiếu lương.");
        return new Payslip(run!, CinemaDAL.GetById(run!.CinemaId)?.Name ?? string.Empty, UserDAL.GetById(userId)!, line, Detail(line));
    }

    /// <summary>Phiếu của một dòng trong bảng lương của rạp (hộp chi tiết ở A26).</summary>
    public Payslip Slip(int runId, int userId, int? scopeCinemaId)
    {
        var run = PayrollRunDAL.GetById(runId);
        if (run == null || !CinemaScopeRules.CanAccess(scopeCinemaId, run.CinemaId)) throw CategoryService.NotFound("Không tìm thấy bảng lương.");
        var line = PayrollLineDAL.Find(run.Id, userId) ?? throw CategoryService.NotFound("Không tìm thấy dòng lương.");
        return new Payslip(run, CinemaDAL.GetById(run.CinemaId)?.Name ?? string.Empty, UserDAL.GetById(userId)!, line, Detail(line));
    }
}
