using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một ca đã có trong lịch (dữ liệu tối thiểu để kiểm quy tắc).</summary>
public sealed record ShiftSlot(int Id, int CinemaId, int UserId, string Position, DateTime StartAt, DateTime EndAt)
{
    public double Hours => (EndAt - StartAt).TotalHours;
}

/// <summary>Ca đang thêm hoặc sửa. Id rỗng là thêm mới.</summary>
public sealed record WorkShiftInput(int? Id, int CinemaId, int? UserId, string? Position, DateTime? StartAt, DateTime? EndAt, string? Note);

/// <summary>Nhân viên được xếp ca; Contracts là các bản hồ sơ lao động (rỗng là chưa có hồ sơ, SPEC 3.18-06).</summary>
public sealed record StaffInfo(int Id, string FullName, string Role, int? CinemaId, bool Active, DateTime? BirthDate, IReadOnlyList<ContractTerms>? Contracts = null)
{
    public IReadOnlyList<ContractTerms> Terms => Contracts ?? Array.Empty<ContractTerms>();
}

/// <summary>Kết quả kiểm một ca: lỗi theo ô (thiếu dữ liệu) và lý do chặn (vi phạm quy tắc).</summary>
public sealed record WorkShiftCheck(Dictionary<string, string> Fields, List<string> Conflicts)
{
    public bool Ok => Fields.Count == 0 && Conflicts.Count == 0;
}

/// <summary>
/// Lịch làm việc theo Bộ luật Lao động 2019 (SPEC 3.17-01..05). Logic thuần, có unit test.
/// Ngày làm việc là ngày vận hành (mốc 06:00) của giờ bắt đầu ca; hai ca cùng ngày vận hành (ca gãy) là một ngày làm việc,
/// nên mốc nghỉ 12 giờ của Điều 110 áp cho khoảng giữa hai ngày làm việc liền nhau.
/// </summary>
public static class WorkShiftRules
{
    public const int MinShiftMinutes = 60;
    public const int MinorAge = 18;
    public const int MinWorkingAge = 15;
    public const int MinorDailyHours = 8;
    public const int MinorWeeklyHours = 40;
    public static readonly TimeSpan NightStart = new(22, 0, 0);
    public static readonly TimeSpan NightEnd = new(6, 0, 0);

    /// <summary>Vai trò được xếp vào vị trí (CONTRACTS mục 1 và C3-42).</summary>
    public static bool PositionFits(string position, string role) => position switch
    {
        WorkPosition.BoxOffice or WorkPosition.Concession => role is Roles.POSCashier or Roles.ShiftManager or Roles.Manager,
        WorkPosition.Gate => role is Roles.TicketInspector or Roles.ShiftManager or Roles.Manager,
        WorkPosition.Supervisor => role is Roles.ShiftManager or Roles.Manager,
        _ => false,
    };

    /// <summary>Ngày làm việc của một ca: ngày vận hành của giờ bắt đầu.</summary>
    public static DateTime WorkDate(DateTime startAt) => PricingCalculator.OperatingDate(startAt).Date;

    /// <summary>Thứ Hai của tuần chứa ngày này.</summary>
    public static DateTime WeekStart(DateTime date) => date.Date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    public static int AgeAt(DateTime birthDate, DateTime date)
    {
        int age = date.Year - birthDate.Year;
        return date.Date < birthDate.Date.AddYears(age) ? age - 1 : age;
    }

    /// <summary>Số phút nằm trong khung đêm 22:00–06:00 (Điều 106).</summary>
    public static int NightMinutes(DateTime from, DateTime until)
    {
        if (until <= from) return 0;
        double total = 0;
        for (var day = from.Date.AddDays(-1); day <= until.Date; day = day.AddDays(1))
        {
            DateTime ns = day + NightStart, ne = day.AddDays(1) + NightEnd;
            var a = from > ns ? from : ns;
            var b = until < ne ? until : ne;
            if (b > a) total += (b - a).TotalMinutes;
        }
        return (int)Math.Round(total);
    }

    /// <summary>
    /// Kiểm một ca trước khi lưu. others là các ca khác của cùng người (mọi rạp) trong khoảng ít nhất 8 ngày quanh ca này;
    /// leaveDays là các ngày nghỉ cả ngày đã duyệt của người đó kèm loại nghỉ (SPEC 3.18-14).
    /// </summary>
    public static WorkShiftCheck Validate(WorkShiftInput x, StaffInfo? staff, IReadOnlyList<ShiftSlot> others, DateTime now, CinemaRules rules,
        IReadOnlyDictionary<DateTime, string>? leaveDays = null)
    {
        var f = new Dictionary<string, string>();
        var c = new List<string>();
        if (staff == null) f["userId"] = "Bạn chọn nhân viên.";
        if (!WorkPosition.All.Contains(x.Position)) f["position"] = "Bạn chọn vị trí.";
        if (x.StartAt == null) f["startAt"] = "Bạn nhập giờ bắt đầu.";
        if (x.EndAt == null) f["endAt"] = "Bạn nhập giờ kết thúc.";
        else if (x.StartAt != null && x.EndAt <= x.StartAt) f["endAt"] = "Giờ kết thúc phải sau giờ bắt đầu.";
        if ((x.Note?.Trim().Length ?? 0) > 200) f["note"] = "Ghi chú tối đa 200 ký tự.";
        if (f.Count > 0 || staff == null) return new WorkShiftCheck(f, c);

        DateTime start = x.StartAt!.Value, end = x.EndAt!.Value;
        if (start < now) c.Add("Ca đã bắt đầu hoặc đã qua nên không xếp hay sửa được.");
        if (!staff.Active) c.Add($"Tài khoản của {staff.FullName} đang bị khóa.");
        if (staff.CinemaId != null && staff.CinemaId != x.CinemaId) c.Add($"{staff.FullName} thuộc rạp khác.");
        if (!PositionFits(x.Position!, staff.Role)) c.Add($"Vai trò của {staff.FullName} không làm được ở vị trí này.");
        if ((end - start).TotalMinutes < MinShiftMinutes) c.Add("Một ca dài ít nhất 1 giờ.");

        var mine = others.Where(o => o.Id != x.Id).ToList();
        foreach (var o in mine.Where(o => o.StartAt < end && start < o.EndAt))
            c.Add($"Trùng giờ với ca {Fmt.DateTime(o.StartAt)} – {Fmt.Time(o.EndAt)}.");

        var day = WorkDate(start);
        // Hồ sơ lao động và nghỉ phép (SPEC 3.18-06, 3.18-14)
        if (EmploymentRules.ForDay(staff.Terms, day) is { } terms && !EmploymentRules.InTerm(terms, day))
            c.Add($"Ngày {Fmt.Date(day)} nằm ngoài thời hạn hợp đồng của {staff.FullName} ({Fmt.Date(terms.StartDate)} – {Fmt.Date(terms.EndDate)}).");
        if (leaveDays != null && leaveDays.TryGetValue(day, out var leave))
            c.Add($"{staff.FullName} nghỉ \"{StatusDisplay.Of(StatusDisplay.LeaveTypes, leave).Label}\" ngày {Fmt.Date(day)} (đơn đã duyệt).");
        var sameDay = mine.Where(o => WorkDate(o.StartAt) == day).ToList();
        double dayHours = sameDay.Sum(o => o.Hours) + (end - start).TotalHours;
        if (dayHours > rules.MaxDailyWorkHours + 1e-9)
            c.Add($"Tổng giờ ngày {Fmt.Date(day)} là {Hours(dayHours)}, vượt {rules.MaxDailyWorkHours} giờ (BLLĐ Điều 107).");

        // Nghỉ giữa hai ngày làm việc liền nhau (Điều 110)
        var dayStart = sameDay.Select(o => o.StartAt).Append(start).Min();
        var dayEnd = sameDay.Select(o => o.EndAt).Append(end).Max();
        var before = mine.Where(o => WorkDate(o.StartAt) < day).OrderByDescending(o => o.EndAt).FirstOrDefault();
        var after = mine.Where(o => WorkDate(o.StartAt) > day).OrderBy(o => o.StartAt).FirstOrDefault();
        if (before != null && (dayStart - before.EndAt).TotalHours < rules.MinRestHoursBetweenDays)
            c.Add($"Chỉ nghỉ {Hours((dayStart - before.EndAt).TotalHours)} sau ca kết thúc lúc {Fmt.DateTime(before.EndAt)}; cần ít nhất {rules.MinRestHoursBetweenDays} giờ (BLLĐ Điều 110).");
        if (after != null && (after.StartAt - dayEnd).TotalHours < rules.MinRestHoursBetweenDays)
            c.Add($"Chỉ nghỉ {Hours((after.StartAt - dayEnd).TotalHours)} trước ca bắt đầu lúc {Fmt.DateTime(after.StartAt)}; cần ít nhất {rules.MinRestHoursBetweenDays} giờ (BLLĐ Điều 110).");

        // Người chưa thành niên (Điều 146)
        if (staff.BirthDate is DateTime birth)
        {
            int age = AgeAt(birth, day);
            if (age < MinWorkingAge) c.Add($"{staff.FullName} chưa đủ {MinWorkingAge} tuổi nên không xếp ca.");
            else if (age < MinorAge)
            {
                if (dayHours > MinorDailyHours) c.Add($"{staff.FullName} chưa đủ 18 tuổi: tối đa {MinorDailyHours} giờ/ngày (BLLĐ Điều 146).");
                var ws = WeekStart(day);
                double weekHours = mine.Where(o => WeekStart(WorkDate(o.StartAt)) == ws).Sum(o => o.Hours) + (end - start).TotalHours;
                if (weekHours > MinorWeeklyHours) c.Add($"{staff.FullName} chưa đủ 18 tuổi: tối đa {MinorWeeklyHours} giờ/tuần (BLLĐ Điều 146).");
                if (NightMinutes(start, end) > 0) c.Add($"{staff.FullName} chưa đủ 18 tuổi nên không xếp làm trong khung 22:00–06:00 (BLLĐ Điều 146).");
            }
        }
        return new WorkShiftCheck(f, c);
    }

    /// <summary>Giờ làm thêm theo hồ sơ của một ngày làm việc: giờ trong ngày lễ, giờ của ngày nghỉ hằng tuần, giờ vượt số giờ bình thường (SPEC 3.18-06).</summary>
    public sealed record DayOvertime(double Holiday, double RestDay, double Excess)
    {
        public double Total => Holiday + RestDay + Excess;
    }

    /// <summary>Số giờ của khoảng [from, until) rơi vào các ngày lễ (theo ngày dương lịch).</summary>
    public static double HolidayHours(DateTime from, DateTime until, IReadOnlySet<DateTime> holidays)
    {
        double h = 0;
        for (var d = from.Date; d < until; d = d.AddDays(1))
        {
            if (!holidays.Contains(d)) continue;
            var a = from > d ? from : d;
            var b = until < d.AddDays(1) ? until : d.AddDays(1);
            if (b > a) h += (b - a).TotalHours;
        }
        return h;
    }

    /// <summary>Giờ làm thêm theo hồ sơ của các ca thuộc một ngày làm việc; rỗng nếu người đó chưa có hồ sơ.</summary>
    public static DayOvertime? OvertimeOfDay(StaffInfo staff, DateTime day, IEnumerable<ShiftSlot> shiftsOfDay, IReadOnlySet<DateTime> holidays)
    {
        if (EmploymentRules.ForDay(staff.Terms, day) is not { } terms) return null;
        var list = shiftsOfDay.ToList();
        double total = list.Sum(s => s.Hours), holiday = list.Sum(s => HolidayHours(s.StartAt, s.EndAt, holidays));
        if (terms.WeeklyRestDay == EmploymentRules.IsoDay(day)) return new DayOvertime(holiday, total - holiday, 0);
        return new DayOvertime(holiday, 0, Math.Max(0, total - holiday - (double)terms.NormalDailyHours));
    }

    /// <summary>Giờ làm thêm trong tháng: người có hồ sơ cộng theo ngày làm việc; người chưa có hồ sơ lấy phần vượt NormalWeeklyHours mỗi tuần.</summary>
    public static double MonthOvertime(StaffInfo staff, IReadOnlyList<ShiftSlot> shifts, DateTime month, CinemaRules rules, IReadOnlySet<DateTime> holidays)
    {
        if (staff.Terms.Count > 0)
            return shifts.Where(s => WorkDate(s.StartAt).Year == month.Year && WorkDate(s.StartAt).Month == month.Month).GroupBy(s => WorkDate(s.StartAt))
                .Sum(g => OvertimeOfDay(staff, g.Key, g, holidays)!.Total);
        double overtime = 0;
        for (var ws = WeekStart(month); ws < month.AddMonths(1); ws = ws.AddDays(7))
        {
            if (ws.Month != month.Month) continue;
            double h = shifts.Where(s => WeekStart(WorkDate(s.StartAt)) == ws).Sum(s => s.Hours);
            overtime += Math.Max(0, h - rules.NormalWeeklyHours);
        }
        return overtime;
    }

    /// <summary>Cảnh báo của một người trong tuần (không chặn): giờ tuần, làm thêm theo hồ sơ, làm thêm trong tháng, làm 7 ngày liền, thiếu ngày sinh, chưa có hồ sơ.</summary>
    public static List<string> Warnings(StaffInfo staff, IReadOnlyList<ShiftSlot> shifts, DateTime weekStart, CinemaRules rules, IReadOnlySet<DateTime>? holidays = null)
    {
        holidays ??= new HashSet<DateTime>();
        var w = new List<string>();
        var inWeek = shifts.Where(s => WeekStart(WorkDate(s.StartAt)) == weekStart).ToList();
        if (inWeek.Count == 0) return w;
        double weekHours = inWeek.Sum(s => s.Hours);
        if (weekHours > rules.NormalWeeklyHours)
            w.Add($"{staff.FullName}: {Hours(weekHours)} trong tuần, vượt {rules.NormalWeeklyHours} giờ; phần vượt là làm thêm, cần nhân viên đồng ý.");
        if (staff.Terms.Count > 0)
        {
            var ot = inWeek.GroupBy(s => WorkDate(s.StartAt)).Select(g => OvertimeOfDay(staff, g.Key, g, holidays)!).ToList();
            var parts = new List<string>();
            if (ot.Sum(d => d.Holiday) > 0) parts.Add($"ngày lễ {Hours(ot.Sum(d => d.Holiday))}");
            if (ot.Sum(d => d.RestDay) > 0) parts.Add($"ngày nghỉ hằng tuần {Hours(ot.Sum(d => d.RestDay))}");
            if (ot.Sum(d => d.Excess) > 0) parts.Add($"vượt giờ thỏa thuận {Hours(ot.Sum(d => d.Excess))}");
            if (parts.Count > 0)
                w.Add($"{staff.FullName}: làm thêm theo hồ sơ {Hours(ot.Sum(d => d.Total))} trong tuần ({string.Join(", ", parts)}); cần nhân viên đồng ý.");
        }
        else w.Add($"{staff.FullName}: chưa có hồ sơ lao động nên chưa kiểm được giờ làm thêm theo hợp đồng.");

        // Làm thêm cộng dồn theo tháng của ngày thứ Hai mỗi tuần
        var month = new DateTime(weekStart.Year, weekStart.Month, 1);
        double overtime = MonthOvertime(staff, shifts, month, rules, holidays);
        if (overtime > rules.MaxMonthlyOvertimeHours)
            w.Add($"{staff.FullName}: làm thêm {Hours(overtime)} trong tháng {month:MM/yyyy}, vượt {rules.MaxMonthlyOvertimeHours} giờ (BLLĐ Điều 107).");

        // Làm 7 ngày liền không nghỉ (Điều 111)
        var days = shifts.Select(s => WorkDate(s.StartAt)).ToHashSet();
        for (var d = weekStart.AddDays(-6); d <= weekStart.AddDays(6); d = d.AddDays(1))
            if (Enumerable.Range(0, 7).All(i => days.Contains(d.AddDays(i))))
            {
                w.Add($"{staff.FullName}: làm 7 ngày liền từ {Fmt.Date(d)}, cần ít nhất một ngày nghỉ mỗi tuần (BLLĐ Điều 111).");
                break;
            }
        if (staff.BirthDate == null) w.Add($"{staff.FullName}: chưa có ngày sinh nên chưa kiểm được quy định cho người chưa đủ 18 tuổi.");
        return w;
    }

    /// <summary>Các khoảng trong khung giờ hoạt động mà không có ca nào phủ (SPEC 3.17-04).</summary>
    public static List<(DateTime From, DateTime Until)> CoverageGaps(DateTime from, DateTime until, IEnumerable<(DateTime Start, DateTime End)> shifts)
    {
        var gaps = new List<(DateTime, DateTime)>();
        var cursor = from;
        foreach (var (s, e) in shifts.Where(x => x.End > from && x.Start < until).OrderBy(x => x.Start))
        {
            if (s > cursor) gaps.Add((cursor, s));
            if (e > cursor) cursor = e;
            if (cursor >= until) break;
        }
        if (cursor < until) gaps.Add((cursor, until));
        return gaps.Where(g => (g.Item2 - g.Item1).TotalMinutes >= 1).ToList();
    }

    /// <summary>"7 giờ 30 phút", "12 giờ".</summary>
    public static string Hours(double hours)
    {
        int minutes = (int)Math.Round(hours * 60);
        return minutes % 60 == 0 ? $"{minutes / 60} giờ" : $"{minutes / 60} giờ {minutes % 60} phút";
    }
}
