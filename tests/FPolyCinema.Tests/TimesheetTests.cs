using System.Net;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của SPEC 3.21: giờ tính công khác giờ có mặt, làm thêm, tháng của bảng công.</summary>
public class TimesheetRulesTests
{
    private static readonly CinemaRules Rules = new(); // AttendanceGraceMinutes = 5
    private static readonly DateTime Day = new(2026, 11, 10);
    private static readonly ShiftSlot Shift = new(1, 1, 7, WorkPosition.Gate, Day.AddHours(14), Day.AddHours(22));

    private static AttendancePay Pay(ShiftSlot? shift, double inHour, double? outHour, int? approved = null) =>
        AttendanceRules.Pay(shift, new AttendanceTimes(Day.AddHours(inHour), outHour is double o ? Day.AddHours(o) : null), approved, Rules);

    [Fact]
    public void Pay_ClipsToShift_GraceCountsAsOnTime_NoBreakDeduction()
    {
        // Đến sớm 6 phút, về muộn 4 phút (trong số phút cho phép): tính đúng 8 giờ ca, không trừ nghỉ giữa giờ, không có làm thêm
        Assert.Equal(new AttendancePay(480, 0, 0, 0, false), Pay(Shift, 13.9, 22 + 4 / 60.0));
        // Trễ 3 phút (trong số phút cho phép) tính như đúng giờ; trễ 12 phút thì tính từ giờ vào
        Assert.Equal(480, Pay(Shift, 14.05, 22).PaidMinutes);
        Assert.Equal(468, Pay(Shift, 14.2, 22).PaidMinutes);
        // Về sớm 30 phút thì tính tới giờ ra
        Assert.Equal(450, Pay(Shift, 14, 21.5).PaidMinutes);
        // Lượt đang mở hoặc quên ra ca: 0
        Assert.Equal(AttendancePay.None, Pay(Shift, 14, null));
    }

    [Fact]
    public void Pay_ExtraNeedsApproval_CappedByCandidate_NightOnPaidPart()
    {
        var pending = Pay(Shift, 14, 22.75);
        Assert.Equal(new AttendancePay(480, 0, 45, 0, true), pending);
        Assert.Equal(new AttendancePay(510, 30, 45, 30, false), Pay(Shift, 14, 22.75, 30));
        Assert.Equal(new AttendancePay(480, 0, 45, 0, false), Pay(Shift, 14, 22.75, 0));
        // Giờ bị sửa ngắn lại: số phút đã duyệt chỉ tính tới phần làm thêm mới
        Assert.Equal(new AttendancePay(500, 20, 20, 20, false), Pay(Shift, 14, 22 + 20 / 60.0, 60));
        // Lượt ngoài lịch: cả lượt là làm thêm
        Assert.Equal(new AttendancePay(0, 0, 244, 0, true), Pay(null, 18, 22 + 4 / 60.0));
        Assert.Equal(new AttendancePay(244, 4, 244, 244, false), Pay(null, 18, 22 + 4 / 60.0, 244));
    }

    [Fact]
    public void MonthOf_UsesOperatingDay_AndPastMonth()
    {
        Assert.Equal(new DateTime(2026, 11, 1), AttendanceRules.MonthOf(new DateTime(2026, 12, 1, 3, 0, 0)));
        Assert.Equal(new DateTime(2026, 12, 1), AttendanceRules.MonthOf(new DateTime(2026, 12, 1, 6, 0, 0)));
        Assert.True(AttendanceRules.IsPastMonth(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1, 6, 0, 0)));
        Assert.False(AttendanceRules.IsPastMonth(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1, 5, 59, 0)));
    }
}

/// <summary>Test trên CSDL (SPEC 3.21-02..09): mỗi test dùng rạp mới; dữ liệu tháng 11/2026, chốt khi đồng hồ sang tháng 12.</summary>
[Collection("Database")]
public class TimesheetTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly string PasswordHash = PasswordUtil.Hash("123456");
    private static readonly DateTime Day = new(2026, 11, 10);
    private static int _seq;

    private readonly Phase8DatabaseFixture _f;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(23));

    public TimesheetTests(Phase8DatabaseFixture f)
    {
        _f = f;
        DBUtil.Init(f.ConnectionString);
    }

    private sealed record Branch(int CinemaId, User Gate, User Cashier, User ShiftManager, User Manager);

    private Branch NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Bảng công {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User NewUser(string prefix, string role)
        {
            var email = $"{prefix}{n}.timesheet@fpolycinema.vn";
            UserDAL.Insert(new User
            {
                Email = email, FullName = $"{StatusDisplay.RoleLabel(role)} Công {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
                BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordHash, CreatedAt = new DateTime(2026, 1, 1),
            });
            return UserDAL.GetByEmail(email)!;
        }
        return new Branch(cinema, NewUser("sv", Roles.TicketInspector), NewUser("tn", Roles.POSCashier), NewUser("qlc", Roles.ShiftManager), NewUser("qlr", Roles.Manager));
    }

    private AttendanceService Attendance() => new(_clock, _rules);

    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;

    /// <summary>Giờ tròn phút (AddHours với số lẻ sai lệch vài tick).</summary>
    private static DateTime At(int dayOffset, double hour) => Day.AddDays(dayOffset).AddMinutes(Math.Round(hour * 60));

    private static WorkShift NewShift(Branch b, User u, DateTime start, double hours)
    {
        var s = new WorkShift { CinemaId = b.CinemaId, UserId = u.Id, Position = WorkPosition.Gate, StartAt = start, EndAt = start.AddHours(hours), CreatedBy = b.Manager.Id, CreatedAt = start.AddDays(-7) };
        WorkShiftDAL.Insert(s);
        return s;
    }

    private static Attendance NewAttendance(Branch b, User u, WorkShift? s, DateTime inAt, DateTime? outAt)
    {
        var a = new Attendance { UserId = u.Id, CinemaId = b.CinemaId, WorkShiftId = s?.Id, ClockInAt = inAt, ClockOutAt = outAt, Source = AttendanceSource.Self };
        AttendanceDAL.Insert(a);
        return a;
    }

    [Fact]
    public void ApproveExtra_ManagerOnlyOthers_RangeChecked_AddsToPaidHours()
    {
        var b = NewBranch();
        var s = NewShift(b, b.Gate, Day.AddHours(14), 8);
        var a = NewAttendance(b, b.Gate, s, Day.AddHours(14), Day.AddHours(22).AddMinutes(45));
        var row = Attendance().Summary(b.CinemaId, Day, b.CinemaId).Single(r => r.UserId == b.Gate.Id);
        Assert.Equal((525, 480, 1), (row.WorkedMinutes, row.PaidMinutes, row.ExtraPending));

        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => Attendance().ApproveExtra(a.Id, 30, "Tự duyệt cho mình", b.Gate.Id, null)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => Attendance().ApproveExtra(a.Id, 46, "Ở lại dọn phòng chiếu", b.ShiftManager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => Attendance().ApproveExtra(a.Id, 30, "abc", b.ShiftManager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => Attendance().ApproveExtra(a.Id, 30, "Ở lại dọn phòng chiếu", b.ShiftManager.Id, b.CinemaId + 1000)));
        Attendance().ApproveExtra(a.Id, 30, "Ở lại dọn phòng chiếu sau suất cuối", b.ShiftManager.Id, b.CinemaId);

        var after = AttendanceDAL.GetById(a.Id)!;
        Assert.Equal((30, (int?)b.ShiftManager.Id), (after.ExtraApprovedMinutes!.Value, after.ExtraApprovedBy));
        row = Attendance().Summary(b.CinemaId, Day, b.CinemaId).Single(r => r.UserId == b.Gate.Id);
        Assert.Equal((525, 510, 30, 30, 0), (row.WorkedMinutes, row.PaidMinutes, row.PaidNightMinutes, row.ExtraApprovedMinutes, row.ExtraPending));
        Assert.Contains(AuditLogDAL.GetAll(), x => x.Action == AuditAction.AttendanceExtraApproved && x.EntityId == a.Id.ToString());

        // Lượt không có làm thêm thì không có gì để duyệt
        var plain = NewAttendance(b, b.Cashier, null, Day.AddDays(1).AddHours(9), null);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => Attendance().ApproveExtra(plain.Id, 0, "Không có làm thêm", b.ShiftManager.Id, b.CinemaId)));
    }

    [Fact]
    public void Correction_OwnOnly_OnePending_ApproveAdjustsAndAddsMissing_RejectNeedsNote_Cancel()
    {
        var b = NewBranch();
        var s1 = NewShift(b, b.Gate, Day.AddHours(14), 8);
        var a = NewAttendance(b, b.Gate, s1, Day.AddHours(14).AddMinutes(12), Day.AddHours(22));
        var s2 = NewShift(b, b.Gate, Day.AddDays(-1).AddHours(14), 8); // vắng: không có lượt
        var svc = Attendance();
        AttendanceCorrectionInput Fix(int? aid, int? sid, double inHour, double outHour, int dayOffset = 0) =>
            new(aid, sid, At(dayOffset, inHour), At(dayOffset, outHour), "Máy chấm công báo lỗi mạng lúc vào ca");

        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.CreateCorrection(b.Cashier.Id, Fix(a.Id, null, 13.95, 22))));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.CreateCorrection(b.Gate.Id, Fix(a.Id, null, 14.2, 22))));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.CreateCorrection(b.Gate.Id, Fix(a.Id, null, 22, 14))));
        int c1 = svc.CreateCorrection(b.Gate.Id, Fix(a.Id, null, 13.95, 22));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.CreateCorrection(b.Gate.Id, Fix(a.Id, null, 13.9, 22))));
        Assert.Single(svc.PendingCorrections(b.CinemaId, b.CinemaId));

        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.ApproveCorrection(c1, b.Gate.Id, null)));
        svc.ApproveCorrection(c1, b.ShiftManager.Id, b.CinemaId);
        var fixedA = AttendanceDAL.GetById(a.Id)!;
        Assert.Equal((Day.AddHours(14).AddMinutes(12), (DateTime?)Day.AddHours(13).AddMinutes(57), (int?)b.ShiftManager.Id), (fixedA.ClockInAt, fixedA.AdjustedInAt, fixedA.AdjustedBy));
        Assert.StartsWith("Theo đề nghị của nhân viên: ", fixedA.AdjustReason);
        Assert.Equal(AttendanceCorrectionStatus.Approved, AttendanceCorrectionDAL.GetById(c1)!.Status);
        Assert.Contains(AuditLogDAL.GetAll(), x => x.Action == AuditAction.AttendanceCorrectionApproved && x.EntityId == c1.ToString());
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.ApproveCorrection(c1, b.ShiftManager.Id, b.CinemaId)));

        // Báo thiếu lượt cho ca vắng: duyệt thì thêm lượt gắn đúng ca
        int c2 = svc.CreateCorrection(b.Gate.Id, Fix(null, s2.Id, 14, 22, -1));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.CreateCorrection(b.Gate.Id, Fix(null, s1.Id, 14, 22))));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.RejectCorrection(c2, "abc", b.Manager.Id, b.CinemaId)));
        svc.ApproveCorrection(c2, b.Manager.Id, b.CinemaId);
        var added = AttendanceDAL.InBetween(b.CinemaId, b.Gate.Id, Day.AddDays(-1), Day).Single();
        Assert.Equal((s2.Id, AttendanceSource.Manual), (added.WorkShiftId!.Value, added.Source));

        // Từ chối có lý do; nhân viên hủy đề nghị của mình khi còn chờ
        int c3 = svc.CreateCorrection(b.Gate.Id, Fix(a.Id, null, 13.9, 22.1));
        svc.RejectCorrection(c3, "Camera cho thấy bạn vào quầy lúc 14:12", b.ShiftManager.Id, b.CinemaId);
        Assert.Equal((AttendanceCorrectionStatus.Rejected, "Camera cho thấy bạn vào quầy lúc 14:12"), (AttendanceCorrectionDAL.GetById(c3)!.Status, AttendanceCorrectionDAL.GetById(c3)!.DecisionNote));
        int c4 = svc.CreateCorrection(b.Gate.Id, Fix(a.Id, null, 13.9, 22.1));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.CancelCorrection(c4, b.Cashier.Id)));
        svc.CancelCorrection(c4, b.Gate.Id);
        Assert.Equal(AttendanceCorrectionStatus.Cancelled, AttendanceCorrectionDAL.GetById(c4)!.Status);
    }

    [Fact]
    public void ConfirmAndClose_BlockedUntilResolved_ClosedMonthLocks_ReopenKeepsHistory()
    {
        var b = NewBranch();
        var s = NewShift(b, b.Gate, Day.AddHours(14), 8);
        var a = NewAttendance(b, b.Gate, s, Day.AddHours(14), Day.AddHours(22).AddMinutes(45));
        NewAttendance(b, b.Cashier, null, Day.AddDays(2).AddHours(9), null); // quên ra ca
        var svc = Attendance();
        var month = new DateTime(2026, 11, 1);

        // Tháng chưa qua: chưa xác nhận, chưa chốt
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Confirm(b.Gate.Id, b.CinemaId, month)));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.CloseMonth(b.CinemaId, month, b.Manager.Id, b.CinemaId)));

        _clock.Now = new DateTime(2026, 12, 2, 10, 0, 0);
        var mine = svc.MyTimesheetOf(b.Gate.Id, b.CinemaId, month);
        Assert.Contains(mine.Blockers, r => r.Contains("làm thêm chờ duyệt"));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Confirm(b.Gate.Id, b.CinemaId, month)));
        var blocked = Assert.Throws<BusinessRuleException>(() => svc.CloseMonth(b.CinemaId, month, b.Manager.Id, b.CinemaId));
        Assert.Equal(ErrorCodes.TimesheetCloseBlocked, blocked.Code);
        Assert.Contains("chưa có giờ ra", blocked.Message);
        Assert.Contains("làm thêm chờ duyệt", blocked.Message);

        svc.ApproveExtra(a.Id, 45, "Ở lại hỗ trợ suất chiếu muộn", b.ShiftManager.Id, b.CinemaId);
        var open = AttendanceDAL.InBetween(b.CinemaId, b.Cashier.Id, month, month.AddMonths(1)).Single();
        svc.Adjust(open.Id, open.ClockInAt, open.ClockInAt.AddHours(8), "Quên bấm ra ca, camera xác nhận", b.ShiftManager.Id, b.CinemaId);
        svc.Confirm(b.Gate.Id, b.CinemaId, month);
        Assert.Equal(ConfirmationState.Confirmed, svc.MyTimesheetOf(b.Gate.Id, b.CinemaId, month).State);
        Assert.Equal((525, 45), (TimesheetConfirmationDAL.Of(b.Gate.Id, b.CinemaId, month)!.PaidMinutes, TimesheetConfirmationDAL.Of(b.Gate.Id, b.CinemaId, month)!.NightMinutes));

        // Số liệu đổi sau khi xác nhận: hiện đã thay đổi, xác nhận lại được
        svc.ApproveExtra(a.Id, 30, "Chỉ tính phần dọn phòng chiếu", b.ShiftManager.Id, b.CinemaId);
        Assert.Equal(ConfirmationState.Changed, svc.Summary(b.CinemaId, month, b.CinemaId).Single(r => r.UserId == b.Gate.Id).Confirmation);
        svc.Confirm(b.Gate.Id, b.CinemaId, month);
        Assert.Equal(ConfirmationState.Confirmed, svc.MyTimesheetOf(b.Gate.Id, b.CinemaId, month).State);
        // Lượt ngoài lịch của thu ngân là làm thêm chờ duyệt: vẫn chặn chốt
        Assert.Contains(svc.CloseView(b.CinemaId, month, b.CinemaId).Blockers, r => r.Contains("làm thêm chờ duyệt"));
        svc.ApproveExtra(open.Id, 480, "Gọi bổ sung giờ cao điểm", b.ShiftManager.Id, b.CinemaId);

        // Người chưa xác nhận (thu ngân) không chặn chốt
        var view = svc.CloseView(b.CinemaId, month, b.CinemaId);
        Assert.Equal((0, 2, 1), (view.Blockers.Count, view.People, view.Unconfirmed));
        svc.CloseMonth(b.CinemaId, month, b.Manager.Id, b.CinemaId);
        Assert.NotNull(TimesheetCloseDAL.Active(b.CinemaId, month));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.CloseMonth(b.CinemaId, month, b.Manager.Id, b.CinemaId)));
        Assert.Contains(AuditLogDAL.GetAll(), x => x.Action == AuditAction.TimesheetClosed && x.EntityType == "TimesheetCloses");

        // Tháng đã chốt: không sửa, thêm lượt, duyệt làm thêm, gửi đề nghị, duyệt nghỉ; nhân viên vẫn xác nhận được
        Assert.Equal(ErrorCodes.TimesheetClosed, Code(() => svc.Adjust(a.Id, Day.AddHours(14), Day.AddHours(22), "Sửa sau khi chốt", b.ShiftManager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.TimesheetClosed, Code(() => svc.AddManual(b.CinemaId, b.Cashier.Id, Day.AddDays(5).AddHours(9), Day.AddDays(5).AddHours(13), "Quên chấm công", b.ShiftManager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.TimesheetClosed, Code(() => svc.ApproveExtra(a.Id, 45, "Đổi số phút làm thêm", b.ShiftManager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.TimesheetClosed, Code(() => svc.CreateCorrection(b.Gate.Id, new AttendanceCorrectionInput(a.Id, null, At(0, 13.9), At(0, 22), "Đề nghị sau khi chốt"))));
        int leaveId = LeaveRequestDAL.Insert(new LeaveRequest
        {
            UserId = b.Gate.Id, CinemaId = b.CinemaId, LeaveType = LeaveType.Unpaid, FromDate = Day.AddDays(10), ToDate = Day.AddDays(10), Days = 1, Status = LeaveStatus.Pending,
            CreatedBy = b.Gate.Id, CreatedAt = Day,
        });
        Assert.Equal(ErrorCodes.TimesheetClosed, Code(() => new LeaveService(_clock).Approve(leaveId, b.Manager.Id, b.CinemaId)));
        svc.Confirm(b.Cashier.Id, b.CinemaId, month);

        // Mở lại có lý do; lịch sử giữ; sửa được rồi chốt lại thành dòng mới
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.ReopenMonth(b.CinemaId, month, "abc", b.Manager.Id, b.CinemaId)));
        svc.ReopenMonth(b.CinemaId, month, "Nhân viên phát hiện thiếu một lượt", b.Manager.Id, b.CinemaId);
        Assert.Null(TimesheetCloseDAL.Active(b.CinemaId, month));
        int extra = svc.AddManual(b.CinemaId, b.Cashier.Id, Day.AddDays(5).AddHours(9), Day.AddDays(5).AddHours(13), "Quên chấm công, có tên trên sổ giao ca", b.ShiftManager.Id, b.CinemaId);
        svc.ApproveExtra(extra, 240, "Gọi bổ sung giờ cao điểm", b.ShiftManager.Id, b.CinemaId);
        svc.CloseMonth(b.CinemaId, month, b.Manager.Id, b.CinemaId);
        var history = TimesheetCloseDAL.History(b.CinemaId, month);
        Assert.Equal((2, 1), (history.Count, history.Count(h => h.ReopenedAt != null)));
        Assert.Contains(AuditLogDAL.GetAll(), x => x.Action == AuditAction.TimesheetReopened);
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.CloseView(b.CinemaId, month, b.CinemaId + 1000)));
    }

    [Fact]
    public async Task Http_EmployeeRequestsAndConfirms_ShiftManagerCannotClose()
    {
        var b = NewBranch();
        var now = new SystemClock(_rules).Now;
        var prev = AttendanceRules.MonthOf(now).AddMonths(-1);
        var day = prev.AddDays(9);
        var s = NewShift(b, b.Gate, day.AddHours(14), 8);
        var a = NewAttendance(b, b.Gate, s, day.AddHours(14), day.AddHours(22));
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);

        var gate = await ScopeAndApprovalTests.Login(f, b.Gate.Email);
        var token = await ScopeAndApprovalTests.Csrf(gate, "/pos/attendance");
        var page = WebUtility.HtmlDecode(await (await gate.GetAsync($"/pos/attendance?month={prev:yyyy-MM}")).Content.ReadAsStringAsync());
        Assert.Contains("Xác nhận bảng công tháng", page);
        Assert.Contains("Đề nghị sửa giờ của tôi", page);
        Assert.Contains("Tính công", page);
        Assert.Contains($"data-correct=\"{a.Id}\"", page);
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(gate, token, "/pos/attendance/corrections", ("attendanceId", a.Id.ToString()),
            ("clockInAt", day.AddHours(13).AddMinutes(55).ToString("yyyy-MM-ddTHH:mm")), ("clockOutAt", day.AddHours(22).ToString("yyyy-MM-ddTHH:mm")), ("reason", "Vào sớm hỗ trợ quầy vé"))).Status);
        // Còn đề nghị chờ duyệt nên chưa xác nhận được
        Assert.Equal((HttpStatusCode.Conflict, (string?)ErrorCodes.InvalidTransition), await ScopeAndApprovalTests.Post(gate, token, $"/pos/attendance/confirm?month={prev:yyyy-MM}"));

        var supervisor = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        token = await ScopeAndApprovalTests.Csrf(supervisor, "/ops/attendance");
        Assert.Contains("Đề nghị sửa giờ chờ duyệt", WebUtility.HtmlDecode(await (await supervisor.GetAsync($"/ops/attendance?cinemaId={b.CinemaId}&date={day:yyyy-MM-dd}")).Content.ReadAsStringAsync()));
        var summary = WebUtility.HtmlDecode(await (await supervisor.GetAsync($"/ops/attendance/summary?cinemaId={b.CinemaId}&month={prev:yyyy-MM}")).Content.ReadAsStringAsync());
        Assert.Contains("Chốt bảng công", summary);
        Assert.Contains("quản lý ca chỉ xem", summary);
        Assert.Equal(HttpStatusCode.Forbidden, (await ScopeAndApprovalTests.Post(supervisor, token, "/ops/attendance/summary/close", ("cinemaId", b.CinemaId.ToString()), ("month", prev.ToString("yyyy-MM")))).Status);
        var c = AttendanceCorrectionDAL.PendingByCinema(b.CinemaId).Single();
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(supervisor, token, $"/ops/attendance/corrections/{c.Id}/approve")).Status);

        var manager = await ScopeAndApprovalTests.Login(f, b.Manager.Email);
        token = await ScopeAndApprovalTests.Csrf(manager, "/ops/attendance");
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(manager, token, "/ops/attendance/summary/close", ("cinemaId", b.CinemaId.ToString()), ("month", prev.ToString("yyyy-MM")))).Status);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.TimesheetClosed),
            await ScopeAndApprovalTests.Post(manager, token, $"/ops/attendance/{a.Id}/adjust", ("clockInAt", day.AddHours(14).ToString("yyyy-MM-ddTHH:mm")), ("clockOutAt", day.AddHours(21).ToString("yyyy-MM-ddTHH:mm")), ("reason", "Sửa sau khi chốt")));
        Assert.Contains("Tháng đã chốt", WebUtility.HtmlDecode(await (await gate.GetAsync($"/pos/attendance?month={prev:yyyy-MM}")).Content.ReadAsStringAsync()));
        var csv = await (await manager.GetAsync($"/ops/attendance/summary/export?cinemaId={b.CinemaId}&month={prev:yyyy-MM}")).Content.ReadAsStringAsync();
        Assert.Contains("Giờ tính công", csv);
        Assert.Contains("Xác nhận", csv);
    }
}
