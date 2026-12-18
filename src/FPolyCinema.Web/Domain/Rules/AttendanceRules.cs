using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Trạng thái chấm công hiển thị (tính ra, không lưu): khóa trong StatusDisplay nhóm "attendance".</summary>
public static class AttendanceState
{
    public const string Scheduled = "SCHEDULED";
    public const string NotIn = "NOT_IN";
    public const string Working = "WORKING";
    public const string OnTime = "ON_TIME";
    public const string Late = "LATE";
    public const string LeftEarly = "LEFT_EARLY";
    public const string Unscheduled = "UNSCHEDULED";
    public const string ForgotOut = "FORGOT_OUT";
    public const string Absent = "ABSENT";

    /// <summary>Ca không có lượt chấm công nằm trong ngày nghỉ đã duyệt (SPEC 3.18-15).</summary>
    public const string Leave = "LEAVE";
}

/// <summary>Giờ vào, giờ ra đang có hiệu lực của một lượt (giờ sửa nếu có, không thì giờ bấm).</summary>
public sealed record AttendanceTimes(DateTime In, DateTime? Out);

/// <summary>
/// Giờ tính công của một lượt (SPEC 3.21-01, 3.21-02): Paid gồm phần trong ca và làm thêm đã duyệt; ExtraCandidate là số phút làm thêm của lượt;
/// ExtraPending khi có làm thêm mà quản lý chưa duyệt.
/// </summary>
public sealed record AttendancePay(int PaidMinutes, int PaidNightMinutes, int ExtraCandidateMinutes, int ExtraApprovedMinutes, bool ExtraPending)
{
    public static readonly AttendancePay None = new(0, 0, 0, 0, false);
}

/// <summary>Kết quả xét một người trong một ca hoặc một lượt chấm công ngoài lịch.</summary>
public sealed record AttendanceVerdict(string State, int LateMinutes, int EarlyMinutes, int WorkedMinutes, int NightMinutes);

/// <summary>
/// Chấm công (SPEC 3.17-06..10). Logic thuần, có unit test. Giờ làm và giờ đêm tính theo phút, từ giờ có hiệu lực.
/// </summary>
public static class AttendanceRules
{
    /// <summary>Còn mở sau giờ kết thúc ca quá số giờ này thì coi là quên ra ca.</summary>
    public const int ForgotAfterShiftEndHours = 2;

    public const int MaxSpanHours = 24;

    /// <summary>Ca được gắn khi vào ca lúc now: từ AttendanceEarlyMinutes trước giờ bắt đầu tới trước giờ kết thúc; nhiều ca thì lấy ca bắt đầu sớm nhất.</summary>
    public static ShiftSlot? MatchShift(DateTime now, IEnumerable<ShiftSlot> shifts, CinemaRules rules) =>
        shifts.Where(s => now >= s.StartAt.AddMinutes(-rules.AttendanceEarlyMinutes) && now < s.EndAt).OrderBy(s => s.StartAt).FirstOrDefault();

    /// <summary>Lượt mở quá lâu không còn dùng để thao tác (SPEC 3.17-07).</summary>
    public static bool IsStale(DateTime clockIn, DateTime now, CinemaRules rules) => (now - clockIn).TotalHours > rules.AttendanceStaleHours;

    public static int Minutes(DateTime from, DateTime until) => until > from ? (int)Math.Round((until - from).TotalMinutes) : 0;

    /// <summary>Xét một ca (có thể không có lượt chấm công) hoặc một lượt ngoài lịch (shift rỗng).</summary>
    public static AttendanceVerdict Judge(ShiftSlot? shift, AttendanceTimes? a, DateTime now, CinemaRules rules)
    {
        int grace = rules.AttendanceGraceMinutes;
        if (a == null)
        {
            if (shift == null) return new AttendanceVerdict(AttendanceState.Scheduled, 0, 0, 0, 0);
            if (now >= shift.EndAt) return new AttendanceVerdict(AttendanceState.Absent, 0, 0, 0, 0);
            if (now > shift.StartAt.AddMinutes(grace)) return new AttendanceVerdict(AttendanceState.NotIn, Minutes(shift.StartAt, now), 0, 0, 0);
            return new AttendanceVerdict(AttendanceState.Scheduled, 0, 0, 0, 0);
        }
        var until = a.Out ?? now;
        int worked = Minutes(a.In, until), night = WorkShiftRules.NightMinutes(a.In, until);
        int late = shift != null && a.In > shift.StartAt.AddMinutes(grace) ? Minutes(shift.StartAt, a.In) : 0;
        int early = shift != null && a.Out is DateTime o && o < shift.EndAt.AddMinutes(-grace) ? Minutes(o, shift.EndAt) : 0;
        string state;
        if (a.Out == null)
        {
            bool forgot = IsStale(a.In, now, rules) || (shift != null && now > shift.EndAt.AddHours(ForgotAfterShiftEndHours));
            state = forgot ? AttendanceState.ForgotOut : AttendanceState.Working;
            // Quên ra ca thì chưa biết giờ làm thật: không tính tới giờ hiện tại, chờ quản lý điền giờ ra (SPEC 3.17-20)
            if (forgot) { worked = 0; night = 0; }
        }
        else if (shift == null) state = AttendanceState.Unscheduled;
        else if (late > 0) state = AttendanceState.Late;
        else if (early > 0) state = AttendanceState.LeftEarly;
        else state = AttendanceState.OnTime;
        return new AttendanceVerdict(state, late, early, worked, night);
    }

    /// <summary>Lần chấm (giờ bấm gốc) gần nhất của một người: vào ca hoặc ra ca.</summary>
    public sealed record LastPunch(DateTime At, bool WasIn);

    /// <summary>Lần chấm gần nhất trong một lượt: giờ ra nếu đã bấm ra, không thì giờ vào. Lượt đánh dấu quên ra ca chỉ có giờ vào.</summary>
    public static LastPunch LastOf(DateTime clockIn, DateTime? clockOut) => clockOut is DateTime o ? new LastPunch(o, false) : new LastPunch(clockIn, true);

    /// <summary>
    /// Máy chấm công không ghi lần chấm cách lần chấm trước dưới AttendanceRepeatPunchMinutes phút (SPEC 3.20-16): bấm hai lần liền
    /// không thành vừa vào ca đã ra ca. Trả về câu báo, hoặc null nếu chấm được.
    /// </summary>
    public static string? RepeatPunch(LastPunch? last, DateTime now, CinemaRules rules)
    {
        if (last == null || rules.AttendanceRepeatPunchMinutes <= 0) return null;
        var until = last.At.AddMinutes(rules.AttendanceRepeatPunchMinutes);
        if (now >= until || now < last.At) return null;
        return last.WasIn
            ? $"Bạn vừa vào ca lúc {Fmt.Time(last.At)}. Muốn ra ca thì chấm lại từ {Fmt.Time(until)}."
            : $"Bạn vừa ra ca lúc {Fmt.Time(last.At)}. Muốn vào ca lại thì chấm từ {Fmt.Time(until)}.";
    }

    /// <summary>Lỗi theo ô khi quản lý sửa hoặc thêm lượt chấm công (SPEC 3.17-10).</summary>
    public static Dictionary<string, string> ValidateAdjust(DateTime? clockIn, DateTime? clockOut, string? reason, DateTime now)
    {
        var e = new Dictionary<string, string>();
        if (clockIn == null) e["clockInAt"] = "Bạn nhập giờ vào.";
        else if (clockIn > now) e["clockInAt"] = "Giờ vào không được ở tương lai.";
        if (clockOut != null && clockIn != null)
        {
            if (clockOut <= clockIn) e["clockOutAt"] = "Giờ ra phải sau giờ vào.";
            else if ((clockOut.Value - clockIn.Value).TotalHours > MaxSpanHours) e["clockOutAt"] = $"Giờ ra cách giờ vào không quá {MaxSpanHours} giờ.";
            else if (clockOut > now) e["clockOutAt"] = "Giờ ra không được ở tương lai.";
        }
        var r = (reason ?? string.Empty).Trim();
        if (r.Length is < 5 or > 300) e["reason"] = "Bạn ghi lý do sửa (5–300 ký tự).";
        return e;
    }

    /// <summary>
    /// Giờ tính công của một lượt đã có giờ ra (SPEC 3.21-01, 3.21-02). Lượt gắn ca: từ giờ bắt đầu ca nếu vào không trễ quá AttendanceGraceMinutes,
    /// không thì từ giờ vào; tới giờ kết thúc ca nếu ra không sớm quá AttendanceGraceMinutes, không thì tới giờ ra. Ở lại sau ca quá AttendanceGraceMinutes
    /// là làm thêm; lượt ngoài lịch thì cả lượt là làm thêm. Chỉ phần làm thêm quản lý đã duyệt được cộng, và không quá phần làm thêm hiện có.
    /// Không trừ nghỉ giữa giờ (BLLĐ 2019 Điều 109, NĐ 145/2020 Điều 58). Giờ đêm tính trên phần được tính công.
    /// </summary>
    public static AttendancePay Pay(ShiftSlot? shift, AttendanceTimes? a, int? approvedExtra, CinemaRules rules)
    {
        if (a?.Out is not DateTime o || o <= a.In) return AttendancePay.None;
        int grace = rules.AttendanceGraceMinutes;
        int paid = 0, night = 0;
        DateTime extraFrom = a.In;
        if (shift != null)
        {
            var from = a.In <= shift.StartAt.AddMinutes(grace) ? shift.StartAt : a.In;
            var until = o >= shift.EndAt.AddMinutes(-grace) ? shift.EndAt : o;
            paid = Minutes(from, until);
            if (paid > 0) night = WorkShiftRules.NightMinutes(from, until);
            extraFrom = a.In > shift.EndAt ? a.In : shift.EndAt;
        }
        int candidate = shift == null || o > shift.EndAt.AddMinutes(grace) ? Minutes(extraFrom, o) : 0;
        int approved = Math.Clamp(approvedExtra ?? 0, 0, candidate);
        if (approved > 0) night += WorkShiftRules.NightMinutes(extraFrom, extraFrom.AddMinutes(approved));
        return new AttendancePay(paid + approved, night, candidate, approved, candidate > 0 && approvedExtra == null);
    }

    /// <summary>
    /// Các khoảng được tính công của một lượt, cùng cách tính với Pay (SPEC 3.21-01): phần trong ca và phần làm thêm đã duyệt nối sau ca (lượt ngoài lịch
    /// thì từ giờ vào). Dùng để phân loại giờ khi tính lương (SPEC 3.26-03).
    /// </summary>
    public static List<PaySpan> PaidSpans(ShiftSlot? shift, AttendanceTimes? a, int? approvedExtra, CinemaRules rules)
    {
        var list = new List<PaySpan>();
        if (a?.Out is not DateTime o || o <= a.In) return list;
        int grace = rules.AttendanceGraceMinutes;
        DateTime extraFrom = a.In;
        if (shift != null)
        {
            var from = a.In <= shift.StartAt.AddMinutes(grace) ? shift.StartAt : a.In;
            var until = o >= shift.EndAt.AddMinutes(-grace) ? shift.EndAt : o;
            if (until > from) list.Add(new PaySpan(from, until));
            extraFrom = a.In > shift.EndAt ? a.In : shift.EndAt;
        }
        int candidate = shift == null || o > shift.EndAt.AddMinutes(grace) ? Minutes(extraFrom, o) : 0;
        int approved = Math.Clamp(approvedExtra ?? 0, 0, candidate);
        if (approved > 0) list.Add(new PaySpan(extraFrom, extraFrom.AddMinutes(approved)));
        return list;
    }

    /// <summary>Tháng (ngày 1) của bảng công chứa một lượt hoặc một ca: tháng của ngày vận hành chứa thời điểm đó (SPEC 3.21-09).</summary>
    public static DateTime MonthOf(DateTime at)
    {
        var d = WorkShiftRules.WorkDate(at);
        return new DateTime(d.Year, d.Month, 1);
    }

    /// <summary>Tháng đã qua: ngày vận hành hiện tại thuộc tháng sau tháng đó (SPEC 3.21-06, 3.21-07).</summary>
    public static bool IsPastMonth(DateTime month, DateTime now) => MonthOf(now) > new DateTime(month.Year, month.Month, 1);

    /// <summary>"7:30" cho bảng công.</summary>
    public static string HoursText(int minutes) => $"{minutes / 60}:{minutes % 60:00}";
}
