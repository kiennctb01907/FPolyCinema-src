using System.Net;
using System.Text.RegularExpressions;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.Extensions.Logging.Abstractions;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của mục 3.16: kỳ chốt sổ, hai cách tính tiền mặt, kiểm dữ liệu phiếu, đối soát và điều chỉnh.</summary>
public class CashAndDayCloseRulesTests
{
    private static readonly DateTime Day = new(2026, 11, 5);

    private static DayFigures Figures(long cashIn = 0, long cashRefund = 0, long transfer = 0, long walletNet = 0, long walletLedger = 0, long opening = 0, long counted = 0,
        long discrepancies = 0, long paidIn = 0, long paidOut = 0, long drops = 0, long noShift = 0) =>
        new(1, opening, counted, discrepancies, paidIn, paidOut, drops, noShift, walletLedger, new[]
        {
            new MethodFigure(PaymentMethod.Cash, 1, cashIn, 1, cashRefund), new MethodFigure(PaymentMethod.VietQrSim, 1, transfer, 0, 0),
            new MethodFigure(PaymentMethod.Wallet, 1, walletNet, 0, 0),
        });

    [Fact]
    public void Period_NormalEarlyCloseAndNextPeriodJoinWithoutGapOrOverlap()
    {
        var six = TimeSpan.FromHours(6);
        // Chốt sau 06:00 hôm sau: đúng 24 giờ
        Assert.Equal(new BusinessPeriod(Day + six, Day.AddDays(1) + six), BusinessDayRules.Period(Day, null, Day.AddDays(1).AddHours(8)));
        // Chốt sớm: kỳ dừng ở lúc chốt, kỳ kế tiếp bắt đầu đúng lúc đó
        var early = Day.AddHours(23);
        var first = BusinessDayRules.Period(Day, null, early);
        var second = BusinessDayRules.Period(Day.AddDays(1), early, Day.AddDays(2).AddHours(8));
        Assert.Equal(early, first.Until);
        Assert.Equal((early, Day.AddDays(2) + six), (second.From, second.Until));
        Assert.True(first.Contains(early.AddSeconds(-1)) && !first.Contains(early) && second.Contains(early));
        // Ngày trước chốt muộn thì kỳ này vẫn bắt đầu 06:00
        Assert.Equal(Day.AddDays(1) + six, BusinessDayRules.Period(Day.AddDays(1), Day.AddDays(1).AddHours(9), null).From);
    }

    [Fact]
    public void Dates_MustCloseInOrder_AndClosedTodayMeansNextBookDate()
    {
        var now = Day.AddHours(20);
        Assert.Null(BusinessDayRules.CannotCloseReason(Day.AddDays(-3), now, null)); // lần đầu được chọn ngày
        Assert.NotNull(BusinessDayRules.CannotCloseReason(Day.AddDays(1), now, null)); // chưa tới ngày
        Assert.NotNull(BusinessDayRules.CannotCloseReason(Day, Day.AddHours(5), null)); // 05:00 vẫn thuộc ngày hôm trước
        Assert.Null(BusinessDayRules.CannotCloseReason(Day, now, Day.AddDays(-1)));
        Assert.Contains("đã chốt", BusinessDayRules.CannotCloseReason(Day, now, Day));
        Assert.Contains("04/11/2026", BusinessDayRules.CannotCloseReason(Day, now, Day.AddDays(-2)));
        Assert.Equal(Day, BusinessDayRules.CurrentDate(now, Day.AddDays(-1)));
        Assert.Equal(Day.AddDays(1), BusinessDayRules.CurrentDate(now, Day));
    }

    [Fact]
    public void Cash_TwoFormulasAgree_AndGapShowsWhenMoneyIsWrittenAfterShiftClosed()
    {
        // Đầu ca 1.000.000; thu 5.000.000; hoàn 200.000; bổ sung 300.000; chi 60.000; rút 4.000.000
        long expected = CashDropCalculator.Expected(1_000_000, 5_000_000, 200_000, 300_000, 60_000, 4_000_000);
        Assert.Equal(2_040_000, expected);
        Assert.Equal(-40_000, CashDropCalculator.Close(2_000_000, 1_000_000, 5_000_000, 200_000, 300_000, 60_000, 4_000_000).Discrepancy);
        var f = Figures(5_000_000, 200_000, opening: 1_000_000, counted: 2_000_000, discrepancies: -40_000, paidIn: 300_000, paidOut: 60_000, drops: 4_000_000);
        Assert.Equal(4_700_000, DailyCloseRules.HandoverCash(f));
        Assert.Equal(4_700_000, DailyCloseRules.HandoverFromSales(f));
        Assert.Equal(0, DailyCloseRules.CashLedgerGap(f));
        // Ca hoàn nhiều hơn thu: số phải có âm
        Assert.Equal(-50_000, DailyCloseRules.HandoverCash(Figures(0, 50_000, opening: 1_000_000, counted: 950_000)));
        // Tiền mặt không gắn ca tính ở cả hai cách
        Assert.Equal(0, DailyCloseRules.CashLedgerGap(Figures(70_000, noShift: 70_000)));
        Assert.Equal(-100_000, DailyCloseRules.CashLedgerGap(f with { Methods = Figures(5_100_000, 200_000).Methods }));
    }

    [Fact]
    public void ValidateClose_BlankIsNotZero_AndAnyDifferenceNeedsNote()
    {
        var f = Figures(500_000, transfer: 300_000, counted: 500_000, walletNet: 80_000, walletLedger: 80_000);
        Assert.Equal(new[] { "actualCash", "actualTransfer" }, DailyCloseRules.ValidateClose(f, null, null, null).Keys.OrderBy(k => k));
        Assert.Empty(DailyCloseRules.ValidateClose(f, 500_000, 300_000, null));
        Assert.Contains("note", DailyCloseRules.ValidateClose(f, 499_000, 300_000, " abc ").Keys);
        Assert.Contains("note", DailyCloseRules.ValidateClose(f, 500_000, 0, null).Keys);
        Assert.Contains("note", DailyCloseRules.ValidateClose(f with { WalletLedger = 70_000 }, 500_000, 300_000, null).Keys);
        Assert.Contains("note", DailyCloseRules.ValidateClose(f with { Discrepancies = 5_000 }, 500_000, 300_000, null).Keys);
        Assert.Empty(DailyCloseRules.ValidateClose(f, 499_000, 300_000, "Thiếu 1.000 ₫ tiền lẻ"));
        Assert.NotEqual(DailyCloseRules.Fingerprint(f), DailyCloseRules.Fingerprint(f with { Counted = 1 }));
    }

    [Fact]
    public void ValidateMovementAndAdjustment()
    {
        var ok = new CashMovementInput(CashMovementType.SafeDrop, 1_000_000, "Rút bớt tiền", "np-01");
        Assert.Empty(CashMovementRules.Validate(ok));
        Assert.Empty(CashMovementRules.Validate(ok with { Type = CashMovementType.PaidOut, SealCode = null }));
        Assert.Equal(new[] { "sealCode" }, CashMovementRules.Validate(ok with { SealCode = " " }).Keys);
        Assert.Equal(new[] { "sealCode" }, CashMovementRules.Validate(ok with { SealCode = "a b" }).Keys);
        Assert.Equal(new[] { "amount", "reason", "type" }, CashMovementRules.Validate(new CashMovementInput("KHAC", 0, "abc", null)).Keys.OrderBy(k => k));
        Assert.Equal(new[] { "amount" }, CashMovementRules.Validate(ok with { Amount = CashMovementRules.MaxAmount + 1 }).Keys);
        var rules = new CinemaRules();
        Assert.Equal(10_000_000, rules.CashDrawerLimit);
        Assert.False(CashMovementRules.NeedsDrop(10_000_000, rules));
        Assert.True(CashMovementRules.NeedsDrop(10_000_001, rules));

        Assert.Empty(DailyCloseRules.ValidateAdjustment(PaymentMethod.Cash, AdjustmentTarget.Actual, -5_000, "Đếm nhầm tiền"));
        Assert.Equal(new[] { "amount", "method", "reason", "target" }, DailyCloseRules.ValidateAdjustment("X", "Y", 0, "").Keys.OrderBy(k => k));
    }
}

/// <summary>
/// Test trên CSDL: mỗi test dùng một rạp mới nên không phụ thuộc nhau. Gồm phiếu thu chi, khóa ca, chốt ngày, điều chỉnh, phạm vi rạp,
/// nâng cấp CSDL cũ, dữ liệu mẫu và HTTP.
/// </summary>
[Collection("Database")]
public class CashAndDayCloseTests : IClassFixture<Phase8DatabaseFixture>
{
    private const string Pin = "246810";
    private static readonly string PasswordHash = PasswordUtil.Hash("123456");
    private static readonly string PinHash = PasswordUtil.Hash(Pin);
    private static readonly DateTime Day = new(2026, 11, 5);
    private static int _seq;

    private readonly Phase8DatabaseFixture _f;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(9));
    private readonly RecordingHub _hub = new();

    public CashAndDayCloseTests(Phase8DatabaseFixture f)
    {
        _f = f;
        DBUtil.Init(f.ConnectionString);
    }

    private sealed record Branch(int CinemaId, User Cashier, User ShiftManager, User Manager);

    private RealtimeNotifier Notifier() => new(_hub, NullLogger<RealtimeNotifier>.Instance);
    private BillService Bills() => new(_clock, _rules, new BillStatusService(_clock), Notifier(), new InventoryService(), new LoyaltyService(_rules));
    private ShiftService Shifts() => new(_clock, Bills());
    private CashMovementService Cash() => new(_clock);
    private DailyCloseService DayClose() => new(_clock);

    private Branch NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Thử {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User NewUser(string prefix, string role)
        {
            var email = $"{prefix}{n}.cash@fpolycinema.vn";
            UserDAL.Insert(new User
            {
                Email = email, FullName = $"{StatusDisplay.RoleLabel(role)} Thử {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
                PasswordHash = PasswordHash, ManagerPinHash = role == Roles.POSCashier ? null : PinHash, CreatedAt = _clock.Now,
            });
            return UserDAL.GetByEmail(email)!;
        }
        return new Branch(cinema, NewUser("tn", Roles.POSCashier), NewUser("qlc", Roles.ShiftManager), NewUser("qlr", Roles.Manager));
    }

    private PosContext OpenShift(Branch b, User? who = null, long opening = 1_000_000, string terminal = "POS-01")
    {
        var user = who ?? b.Cashier;
        StaffTestHelper.ClockIn(user.Id, b.CinemaId, _clock.Now); // giữ két phải đang chấm công (SPEC 3.17-07)
        return new PosContext(user.Id, user.Role, b.CinemaId, Shifts().Open(user.Id, b.CinemaId, terminal, opening));
    }

    private static void Pay(Branch b, int? shiftId, string method, long amount, DateTime at, string direction = PaymentDirection.In)
    {
        int bill = BillDAL.Insert(new Bill { Code = CodeGenerator.BillCode(at), Channel = BillChannel.Pos, CinemaId = b.CinemaId, CreatedAt = at, Total = amount });
        PaymentDAL.Insert(new Payment { BillId = bill, PosShiftId = shiftId, Method = method, Direction = direction, Amount = amount, Status = PaymentStatus.Succeeded, CreatedAt = at });
    }

    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;

    private static CashMovementInput Drop(long amount) => new(CashMovementType.SafeDrop, amount, "Rút bớt tiền về két", "np-001");

    private DayCloseInput InputFor(Branch b, DateTime date, long? cash = null, long? transfer = null, string? note = null)
    {
        var p = DayClose().Preview(b.CinemaId, date, null);
        return new DayCloseInput(b.CinemaId, date, cash ?? DailyCloseRules.Expected(p.Figures, PaymentMethod.Cash),
            transfer ?? DailyCloseRules.Expected(p.Figures, PaymentMethod.VietQrSim), note, p.Fingerprint);
    }

    // ------------------------------------------------------------------ phiếu thu chi, đóng ca, khóa ca (S3.16-01..06)

    [Fact]
    public void Movement_NeedsAnotherManagerOfThisCinema_CanBeVoidedOnlyWhileShiftIsOpen()
    {
        var b = NewBranch();
        var other = NewBranch();
        var ctx = OpenShift(b);
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => Cash().Create(ctx, Drop(500_000), other.ShiftManager)));
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => Cash().Create(ctx, Drop(500_000), b.Cashier)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => Cash().Create(ctx, Drop(0), b.ShiftManager)));
        Assert.Empty(CashMovementDAL.RowsByShift(ctx.Shift.Id));

        var m = Cash().Create(ctx, Drop(500_000), b.ShiftManager);
        Cash().Create(ctx, new CashMovementInput(CashMovementType.PaidOut, 60_000, "Mua đá viên", "bỏ qua"), b.Manager);
        var rows = CashMovementDAL.RowsByShift(ctx.Shift.Id);
        Assert.Equal(("NP-001", b.Cashier.FullName, b.ShiftManager.FullName), (rows[0].Movement.SealCode, rows[0].CreatorName, rows[0].ConfirmerName));
        Assert.Null(rows[1].Movement.SealCode); // chỉ rút về két mới có mã niêm phong
        Assert.Equal(new ShiftMovements(0, 60_000, 500_000), CashMovementDAL.TotalsOfShift(ctx.Shift.Id));

        // Hủy phiếu: không tự xác nhận, không hủy phiếu của ca khác, không hủy hai lần
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => Cash().Void(ctx, m.Id, "Nhập nhầm số tiền", b.Cashier)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => Cash().Void(ctx, m.Id, "abc", b.ShiftManager)));
        var ctx2 = OpenShift(b, b.Manager, terminal: "POS-02");
        Assert.Equal(ErrorCodes.NotFound, Code(() => Cash().Void(ctx2, m.Id, "Nhập nhầm số tiền", b.ShiftManager)));
        Cash().Void(ctx, m.Id, "Nhập nhầm số tiền", b.Manager);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => Cash().Void(ctx, m.Id, "Nhập nhầm số tiền", b.Manager)));
        Assert.Equal(new ShiftMovements(0, 60_000, 0), CashMovementDAL.TotalsOfShift(ctx.Shift.Id));
        Assert.Equal(b.Manager.FullName, CashMovementDAL.RowsByShift(ctx.Shift.Id)[0].VoidConfirmerName);
        var audits = AuditLogDAL.GetAll().Where(a => a.UserId == b.Cashier.Id).Select(a => a.Action).ToList();
        Assert.Equal((2, 1), (audits.Count(a => a == AuditAction.CashMovementCreated), audits.Count(a => a == AuditAction.CashMovementVoided)));

        // Ca đã đóng: không lập và không hủy phiếu
        int paidOut = CashMovementDAL.RowsByShift(ctx.Shift.Id)[1].Movement.Id;
        Shifts().Close(ctx, new Dictionary<long, int>());
        Assert.Equal(ErrorCodes.ShiftNotOpen, Code(() => Cash().Create(ctx, Drop(100_000), b.ShiftManager)));
        Assert.Equal(ErrorCodes.ShiftNotOpen, Code(() => Cash().Void(ctx, paidOut, "Nhập nhầm số tiền", b.ShiftManager)));
        Assert.Equal(2, CashMovementDAL.RowsByShift(ctx.Shift.Id).Count);
    }

    [Fact]
    public void CloseShift_ExpectedCashIncludesMovements()
    {
        var b = NewBranch();
        var ctx = OpenShift(b);
        Pay(b, ctx.Shift.Id, PaymentMethod.Cash, 900_000, _clock.Now);
        Pay(b, ctx.Shift.Id, PaymentMethod.Cash, 100_000, _clock.Now, PaymentDirection.Refund);
        Cash().Create(ctx, new CashMovementInput(CashMovementType.PaidIn, 200_000, "Bổ sung tiền lẻ", null), b.ShiftManager);
        Cash().Create(ctx, new CashMovementInput(CashMovementType.PaidOut, 50_000, "Mua đá viên", null), b.ShiftManager);
        Cash().Create(ctx, Drop(700_000), b.ShiftManager);
        Assert.Equal(1_250_000, PosShiftDAL.OpenRows(b.CinemaId).Single().CashInDrawer);

        var r = Shifts().Close(ctx, new Dictionary<long, int> { [100_000] = 12, [20_000] = 1 });
        Assert.Equal((1_220_000L, 1_250_000L, -30_000L), (r.Counted, r.Expected, r.Discrepancy));
        var row = PosShiftDAL.GetRow(ctx.Shift.Id)!;
        Assert.Equal((900_000L, 100_000L, new ShiftMovements(200_000, 50_000, 700_000)), (row.CashIn, row.CashRefund, row.Movements));
        Assert.Empty(PosShiftDAL.OpenRows(b.CinemaId));
    }

    /// <summary>BUG-134: ca bị bỏ quên do quản lý đóng thay; hóa đơn treo được hủy, chênh lệch theo người giữ ca, chốt ngày không còn bị chặn (S3.16-18).</summary>
    [Fact]
    public async Task CloseFor_AbandonedShift_ByManagerOfCinema_CancelsWaiting_Audits_UnblocksDayClose()
    {
        var b = NewBranch();
        var other = NewBranch();
        var ctx = OpenShift(b);
        Pay(b, ctx.Shift.Id, PaymentMethod.Cash, 400_000, _clock.Now);
        int waiting = BillDAL.Insert(new Bill { Code = CodeGenerator.BillCode(_clock.Now), Channel = BillChannel.Pos, CinemaId = b.CinemaId, UserId = b.Cashier.Id, PosShiftId = ctx.Shift.Id, CreatedAt = _clock.Now });
        var locked = UserDAL.GetById(b.Cashier.Id)!;
        locked.Active = false;
        UserDAL.Update(locked);
        _clock.Now = Day.AddDays(1).AddHours(8);
        Assert.Contains(DayClose().Preview(b.CinemaId, Day, null).Blockers, x => x.Contains("chưa đóng") && x.Contains("đóng thay"));

        var counts = new Dictionary<long, int> { [100_000] = 13, [50_000] = 1 };
        async Task<string> Fails(User who, int? scope, string? reason) =>
            (await Assert.ThrowsAsync<BusinessRuleException>(() => Shifts().CloseFor(ctx.Shift.Id, who.Id, who.Role, scope, counts, reason))).Code;
        const string why = "Thu ngân quên đóng ca tối qua";
        Assert.Equal(ErrorCodes.AccessDenied, await Fails(b.Cashier, b.CinemaId, why));
        Assert.Equal(ErrorCodes.NotFound, await Fails(other.Manager, other.CinemaId, why));
        Assert.Equal(ErrorCodes.ValidationFailed, await Fails(b.ShiftManager, b.CinemaId, " abc "));
        Assert.Equal(ErrorCodes.ValidationFailed, await Fails(b.ShiftManager, b.CinemaId, new string('a', 301)));
        Assert.Equal((ShiftStatus.Open, BillStatus.Waiting), (PosShiftDAL.GetById(ctx.Shift.Id)!.Status, BillDAL.GetById(waiting)!.Status));

        var r = await Shifts().CloseFor(ctx.Shift.Id, b.ShiftManager.Id, b.ShiftManager.Role, b.CinemaId, counts, why);
        Assert.Equal((1_350_000L, 1_400_000L, -50_000L), (r.Counted, r.Expected, r.Discrepancy));
        var row = PosShiftDAL.GetById(ctx.Shift.Id)!;
        Assert.Equal((ShiftStatus.Closed, b.Cashier.Id, (DateTime?)_clock.Now), (row.Status, row.UserId, row.ClosedAt));
        var bill = BillDAL.GetById(waiting)!;
        Assert.Equal((BillStatus.Cancel, CancelReason.CancelledBeforePayment), (bill.Status, bill.CancelReason));
        var audit = Assert.Single(AuditLogDAL.GetAll(), a => a.Action == AuditAction.PosShiftClosedForOther && a.EntityId == ctx.Shift.Id.ToString());
        Assert.Equal(b.ShiftManager.Id, audit.UserId);
        Assert.Contains(why, audit.Detail);
        Assert.Contains("hủy 1 hóa đơn", audit.Detail);
        Assert.Equal(audit.Detail, AuditLogDAL.ShiftClosedForNote(ctx.Shift.Id));
        Assert.Equal(ErrorCodes.ShiftNotOpen, await Fails(b.Manager, b.CinemaId, why));
        Assert.DoesNotContain(DayClose().Preview(b.CinemaId, Day, null).Blockers, x => x.Contains("chưa đóng"));
    }

    [Fact]
    public async Task CloseFor_OwnShift_MustUsePosScreen()
    {
        var b = NewBranch();
        var ctx = OpenShift(b, b.ShiftManager);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => Shifts().CloseFor(ctx.Shift.Id, b.ShiftManager.Id, b.ShiftManager.Role, b.CinemaId, new Dictionary<long, int>(), "Tự đóng ca của mình"));
        Assert.Contains("ca của bạn", ex.Message);
        Assert.Null(AuditLogDAL.ShiftClosedForNote(ctx.Shift.Id));
    }

    [Fact]
    public async Task ClosedShift_NoPaymentRefundOrSwapCanBeWrittenToIt()
    {
        _clock.Now = Phase8DatabaseFixture.Now;
        var cashier = UserDAL.GetByEmail("cashier@fpolycinema.vn")!;
        var manager = UserDAL.GetByEmail("manager@fpolycinema.vn")!;
        var shift = PosShiftDAL.GetOpenByUser(cashier.Id)!;
        var ctx = new PosContext(cashier.Id, cashier.Role, shift.CinemaId, shift);
        var bills = Bills();
        var drink = DrinkDAL.GetAll().First(d => d.Active && !d.IsSoldOut);
        await bills.UpdateQuantity(ctx, drink.Id, "incr");
        var paid = await bills.Checkout(ctx, PaymentMethod.Cash, 1_000_000);
        Shifts().Close(ctx, new Dictionary<long, int>());
        int before = PaymentDAL.GetAll().Count(p => p.PosShiftId == shift.Id);

        // Máy còn giữ thông tin ca cũ (yêu cầu tới sau khi ca vừa đóng)
        Assert.Equal(ErrorCodes.ShiftNotOpen, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => bills.VoidPaid(paid.BillId, "Khách đổi ý", manager, cashier.Id, ctx.CinemaId, shift.Id))).Code);
        Assert.Equal(BillStatus.Finish, BillDAL.GetById(paid.BillId)!.Status);
        await bills.UpdateQuantity(ctx, drink.Id, "incr");
        Assert.Equal(ErrorCodes.ShiftNotOpen, (await Assert.ThrowsAsync<BusinessRuleException>(() => bills.Checkout(ctx, PaymentMethod.Cash, 1_000_000))).Code);
        var swap = new SeatSwapService(_clock, _rules, new SeatHoldService(_clock, _rules, bills, Notifier()), Notifier());
        Assert.Equal(ErrorCodes.ShiftNotOpen, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => swap.Swap(ctx, paid.BillId, new[] { 1 }, new[] { 2 }, PaymentMethod.Cash, 0, false, false, null))).Code);
        Assert.Equal(before, PaymentDAL.GetAll().Count(p => p.PosShiftId == shift.Id));
    }

    // ------------------------------------------------------------------ kỳ và chốt ngày (S3.16-07..13)

    [Fact]
    public void SettledAt_IsRequiredOnlyForSucceededPayments()
    {
        var b = NewBranch();
        int bill = BillDAL.Insert(new Bill { Code = CodeGenerator.BillCode(_clock.Now), Channel = BillChannel.Online, CinemaId = b.CinemaId, CreatedAt = _clock.Now });
        var p = new Payment { BillId = bill, Method = PaymentMethod.VietQrSim, Direction = PaymentDirection.In, Amount = 90_000, Status = PaymentStatus.Pending, CreatedAt = _clock.Now };
        p.Id = PaymentDAL.Insert(p);
        Assert.Null(PaymentDAL.LatestPending(bill)!.SettledAt);
        p.Status = PaymentStatus.Succeeded;
        Assert.Throws<InvalidOperationException>(() => PaymentDAL.Update(p));
        p.SettledAt = _clock.Now.AddMinutes(4);
        PaymentDAL.Update(p);
        Assert.Equal(_clock.Now.AddMinutes(4), PaymentDAL.GetById(p.Id)!.SettledAt);
    }

    [Fact]
    public void Close_FullDay_SavesFixedFiguresAndNextDayFollows()
    {
        var b = NewBranch();
        var ctx = OpenShift(b);
        Pay(b, ctx.Shift.Id, PaymentMethod.Cash, 3_000_000, Day.AddHours(20));
        Cash().Create(ctx, Drop(2_000_000), b.ShiftManager);
        Cash().Create(ctx, new CashMovementInput(CashMovementType.PaidOut, 60_000, "Mua đá viên", null), b.ShiftManager);
        Pay(b, ctx.Shift.Id, PaymentMethod.VietQrSim, 400_000, Day.AddHours(20));
        // Ca qua đêm: tiền mặt theo lúc mở ca, chuyển khoản theo lúc tiền về
        Pay(b, ctx.Shift.Id, PaymentMethod.Cash, 100_000, Day.AddDays(1).AddHours(6.5));
        Pay(b, null, PaymentMethod.VietQrSim, 50_000, Day.AddDays(1).AddHours(6).AddSeconds(-1));
        Pay(b, null, PaymentMethod.VietQrSim, 70_000, Day.AddDays(1).AddHours(6));
        _clock.Now = Day.AddDays(1).AddHours(7);
        Shifts().Close(ctx, new Dictionary<long, int> { [500_000] = 4 }); // phải có 2.040.000, thiếu 40.000

        _clock.Now = Day.AddDays(1).AddHours(8);
        var svc = DayClose();
        var p = svc.Preview(b.CinemaId, Day, b.CinemaId);
        Assert.Empty(p.Blockers);
        Assert.Equal((Day.AddHours(6), Day.AddDays(1).AddHours(6)), (p.Period.From, p.Period.Until));
        Assert.Equal((3_100_000L, 450_000L), (p.Figures.Of(PaymentMethod.Cash).InAmount, p.Figures.Of(PaymentMethod.VietQrSim).InAmount));
        Assert.Equal((3_000_000L, 0L), (DailyCloseRules.HandoverCash(p.Figures), DailyCloseRules.CashLedgerGap(p.Figures)));

        // Thiếu ghi chú khi lệch, tự duyệt, rồi chốt đúng
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Close(InputFor(b, Day, transfer: 400_000), b.ShiftManager.Id, b.Manager, b.CinemaId)));
        var input = InputFor(b, Day, transfer: 400_000, note: "Sao kê thiếu một giao dịch 50.000 ₫");
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Close(input, b.Manager.Id, b.Manager, b.CinemaId)));
        int id = svc.Close(input, b.ShiftManager.Id, b.Manager, b.CinemaId);

        var d = svc.Get(id, b.CinemaId);
        Assert.Equal((Day, 1, 2_000_000L, -40_000L), (d.Row.Close.BusinessDate, d.Row.Close.ShiftCount, d.Row.Close.SafeDropTotal, d.Row.Close.DiscrepancyTotal));
        Assert.Equal((0L, -50_000L, 0L), (Line(d, PaymentMethod.Cash).Difference, Line(d, PaymentMethod.VietQrSim).Difference, d.CashLedgerGap));
        Assert.Equal((1, 3_400_000L), (d.Row.OffMethods, d.Row.ActualTotal));
        Assert.Empty(d.ChangedMethods);
        Assert.Single(AuditLogDAL.GetAll(), a => a.Action == AuditAction.DayClosed && a.UserId == b.ShiftManager.Id);

        // Không chốt lại, không bỏ cách ngày; ngày kế tiếp có khoản 70.000 về lúc 06:00
        Assert.Equal(Day.AddDays(1), svc.NextDate(b.CinemaId));
        Assert.Equal(ErrorCodes.DayCloseBlocked, Code(() => svc.Close(input, b.ShiftManager.Id, b.Manager, b.CinemaId)));
        Assert.NotEmpty(svc.Preview(b.CinemaId, Day.AddDays(2), null).Blockers);
        Assert.Equal(70_000, svc.Preview(b.CinemaId, Day.AddDays(1), null).Figures.Of(PaymentMethod.VietQrSim).InAmount);
    }

    private static DayCloseLineView Line(DayCloseDetail d, string method) => d.Lines.Single(l => l.Line.Method == method);

    [Fact]
    public void Close_BlockedByOpenShiftPendingApprovalAndFutureDate()
    {
        var b = NewBranch();
        var ctx = OpenShift(b);
        int bill = BillDAL.Insert(new Bill { Code = CodeGenerator.BillCode(_clock.Now), Channel = BillChannel.Pos, CinemaId = b.CinemaId, CreatedAt = _clock.Now });
        _clock.Now = Day.AddDays(1).AddHours(8);
        SupervisorApprovalDAL.Insert(new SupervisorApproval
        {
            Type = ApprovalType.VoidBill, BillId = bill, RequestedBy = b.Cashier.Id, Reason = "Khách đổi ý", Status = ApprovalStatus.Pending, Method = ApprovalMethod.Remote,
            ExpiresAt = _clock.Now.AddMinutes(10), CreatedAt = _clock.Now,
        });
        var svc = DayClose();
        Assert.Equal(2, svc.Preview(b.CinemaId, Day, null).Blockers.Count);
        var ex = Assert.Throws<BusinessRuleException>(() => svc.Close(InputFor(b, Day), b.ShiftManager.Id, b.Manager, null));
        Assert.Equal(ErrorCodes.DayCloseBlocked, ex.Code);
        Assert.Contains("POS-01", ex.Message);
        Assert.Contains("chờ duyệt", ex.Message);
        Assert.Null(DailyCloseDAL.Last(b.CinemaId));

        Shifts().Close(ctx, new Dictionary<long, int> { [500_000] = 2 });
        _clock.Advance(TimeSpan.FromMinutes(11)); // yêu cầu chờ duyệt hết hạn
        OpenShift(b, b.Manager); // ca mở trong kỳ sau không chặn kỳ này
        Assert.Empty(svc.Preview(b.CinemaId, Day, null).Blockers);
        Assert.Contains(svc.Preview(b.CinemaId, Day.AddDays(2), null).Blockers, x => x.Contains("Chưa tới ngày"));
    }

    [Fact]
    public void Close_RefusesWhenFiguresChangedSincePageWasOpened()
    {
        var b = NewBranch();
        _clock.Now = Day.AddDays(1).AddHours(8);
        var input = InputFor(b, Day);
        Pay(b, null, PaymentMethod.VietQrSim, 10_000, Day.AddHours(12));
        var ex = Assert.Throws<BusinessRuleException>(() => DayClose().Close(input, b.ShiftManager.Id, b.Manager, null));
        Assert.Equal(ErrorCodes.DayCloseBlocked, ex.Code);
        Assert.Contains("tải lại", ex.Message);
        DayClose().Close(InputFor(b, Day), b.ShiftManager.Id, b.Manager, null);
    }

    [Fact]
    public void Close_Early_LaterShiftAndPaymentsBelongToNextBookDate()
    {
        var b = NewBranch();
        _clock.Now = Day.AddHours(23);
        Pay(b, null, PaymentMethod.VietQrSim, 10_000, Day.AddHours(22));
        var svc = DayClose();
        Assert.Equal(Day, svc.CurrentDate(b.CinemaId));
        int id = svc.Close(InputFor(b, Day), b.ShiftManager.Id, b.Manager, null);
        Assert.Equal(_clock.Now, svc.Get(id, null).Row.Close.PeriodUntil);
        Assert.Equal(Day.AddDays(1), svc.CurrentDate(b.CinemaId));

        _clock.Advance(TimeSpan.FromMinutes(5));
        var ctx = OpenShift(b, opening: 0);
        Pay(b, ctx.Shift.Id, PaymentMethod.Cash, 100_000, _clock.Now);
        Pay(b, ctx.Shift.Id, PaymentMethod.VietQrSim, 20_000, _clock.Now);
        Shifts().Close(ctx, new Dictionary<long, int> { [100_000] = 1 });
        Assert.Empty(svc.Get(id, null).ChangedMethods);

        _clock.Now = Day.AddDays(2).AddHours(8);
        var next = svc.Preview(b.CinemaId, Day.AddDays(1), null);
        Assert.Equal(Day.AddHours(23), next.Period.From);
        Assert.Equal((1, 100_000L, 20_000L), (next.Figures.ShiftCount, DailyCloseRules.HandoverCash(next.Figures), next.Figures.Of(PaymentMethod.VietQrSim).InAmount));
    }

    [Fact]
    public async Task Close_TwoManagersAtOnce_OnlyOneSucceeds()
    {
        var b = NewBranch();
        _clock.Now = Day.AddDays(1).AddHours(8);
        var input = InputFor(b, Day);
        using var start = new Barrier(2);
        Task<string> Try(User by, User approver) => Task.Run(() =>
        {
            start.SignalAndWait();
            try { DayClose().Close(input, by.Id, approver, null); return "OK"; }
            catch (BusinessRuleException ex) { return ex.Code; }
        });
        var results = await Task.WhenAll(Try(b.ShiftManager, b.Manager), Try(b.Manager, b.ShiftManager));
        Assert.Equal(new[] { ErrorCodes.DayCloseBlocked, "OK" }, results.OrderBy(r => r, StringComparer.Ordinal));
        Assert.Single(DailyCloseDAL.Recent(b.CinemaId, 10));
    }

    // ------------------------------------------------------------------ sau khi chốt, phạm vi rạp (S3.16-14..16)

    [Fact]
    public void LateEntry_IsFlagged_AdjustmentKeepsOriginalFigures()
    {
        var b = NewBranch();
        _clock.Now = Day.AddDays(1).AddHours(8);
        var svc = DayClose();
        int id = svc.Close(InputFor(b, Day), b.ShiftManager.Id, b.Manager, b.CinemaId);
        Pay(b, null, PaymentMethod.VietQrSim, 50_000, Day.AddHours(12)); // khoản ghi vào kỳ đã chốt
        Assert.Equal(new[] { PaymentMethod.VietQrSim }, svc.Get(id, b.CinemaId).ChangedMethods);
        Assert.Equal(0, Line(svc.Get(id, b.CinemaId), PaymentMethod.VietQrSim).Line.ExpectedAmount);

        var up = new DayAdjustmentInput(PaymentMethod.VietQrSim, AdjustmentTarget.Expected, 50_000, "Ghi nhận giao dịch về trễ");
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Adjust(id, up with { Amount = 0 }, b.Manager.Id, b.ShiftManager, b.CinemaId)));
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Adjust(id, up, b.Manager.Id, b.Manager, b.CinemaId)));
        svc.Adjust(id, up, b.Manager.Id, b.ShiftManager, b.CinemaId);
        Assert.Equal((-50_000L, 1), (Line(svc.Get(id, b.CinemaId), PaymentMethod.VietQrSim).Difference, svc.Get(id, b.CinemaId).Row.OffMethods));
        svc.Adjust(id, up with { Target = AdjustmentTarget.Actual }, b.Manager.Id, b.ShiftManager, b.CinemaId);

        var d = svc.Get(id, b.CinemaId);
        var line = Line(d, PaymentMethod.VietQrSim);
        Assert.Equal((0L, 0L, 50_000L, 50_000L, 0L), (line.Line.ExpectedAmount, line.Line.ActualAmount, line.Expected, line.Actual, line.Difference));
        Assert.Equal((0, 2, 2), (d.Row.OffMethods, d.Row.AdjustmentCount, d.Adjustments.Count));
        Assert.Equal(2, AuditLogDAL.GetAll().Count(a => a.Action == AuditAction.DayCloseAdjusted && a.UserId == b.Manager.Id));
    }

    [Fact]
    public void Scope_OtherCinemaIsRefused()
    {
        var a = NewBranch();
        var b = NewBranch();
        _clock.Now = Day.AddDays(1).AddHours(8);
        var svc = DayClose();
        var input = InputFor(b, Day);
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Preview(b.CinemaId, Day, a.CinemaId)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Close(input, a.ShiftManager.Id, a.Manager, a.CinemaId)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Close(input, b.ShiftManager.Id, a.Manager, b.CinemaId))); // người duyệt của rạp khác
        Assert.Null(DailyCloseDAL.Last(b.CinemaId));
        int id = svc.Close(input, b.ShiftManager.Id, b.Manager, b.CinemaId);
        var adj = new DayAdjustmentInput(PaymentMethod.Cash, AdjustmentTarget.Actual, 1_000, "Đếm nhầm tiền lẻ");
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Get(id, a.CinemaId)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Adjust(id, adj, a.Manager.Id, a.ShiftManager, a.CinemaId)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Adjust(id, adj, b.Manager.Id, a.ShiftManager, b.CinemaId)));
        Assert.Empty(svc.Get(id, null).Adjustments);
    }

    // ------------------------------------------------------------------ nâng cấp CSDL cũ, dữ liệu mẫu (S3.16-07, S3.16-17)

    [Fact]
    public void Migration_FillsSettledAtForOldPaymentsAndCanRunAgain()
    {
        var b = NewBranch();
        Pay(b, null, PaymentMethod.VietQrSim, 10_000, Day.AddHours(12));
        DBUtil.ExecuteNonQuery("UPDATE Payments SET SettledAt = NULL");
        foreach (var batch in DbInitializer.SplitBatches(File.ReadAllText(RepoPaths.File("Database", "05_cash_and_daily_close.sql")))) DBUtil.ExecuteNonQuery(batch);
        var all = PaymentDAL.GetAll();
        Assert.All(all, p => Assert.Equal(p.Status == PaymentStatus.Succeeded, p.SettledAt != null));
        Assert.All(all.Where(p => p.SettledAt != null), p => Assert.True(p.SettledAt >= p.CreatedAt));
    }

    [Fact]
    public void SeedData_ConsecutiveBalancedCloses_WithOneAdjustedDay_YesterdayLeftOpen()
    {
        _clock.Now = Phase8DatabaseFixture.Now;
        var today = Phase8DatabaseFixture.Now.Date;
        var svc = DayClose();
        foreach (int cinema in new[] { 1, 2 })
        {
            var rows = DailyCloseDAL.Recent(cinema, 60);
            Assert.Equal(Enumerable.Range(2, 5).Select(d => today.AddDays(-d)), rows.Select(r => r.Close.BusinessDate));
            Assert.All(rows, r =>
            {
                var d = svc.Get(r.Close.Id, cinema);
                Assert.Equal((0L, 0, 0), (d.CashLedgerGap, d.ChangedMethods.Count, r.OffMethods));
                Assert.True(d.Row.Close.SafeDropTotal > 0 && d.Row.Close.ClosedAt <= Phase8DatabaseFixture.Now);
            });
            Assert.Equal(today.AddDays(-1), svc.NextDate(cinema));
            Assert.Equal(0, DailyCloseRules.CashLedgerGap(svc.Preview(cinema, today.AddDays(-1), cinema).Figures));
        }
        var adjusted = Assert.Single(DailyCloseDAL.Recent(1, 60), r => r.AdjustmentCount > 0);
        Assert.Equal((-95_000L, 0L), (Line(svc.Get(adjusted.Close.Id, 1), PaymentMethod.VietQrSim).OriginalDifference, Line(svc.Get(adjusted.Close.Id, 1), PaymentMethod.VietQrSim).Difference));
        Assert.NotNull(adjusted.Close.Note);
        Assert.Contains(CashMovementDAL.GetAll(), m => m.VoidedAt != null);
    }

    // ------------------------------------------------------------------ HTTP

    [Fact]
    public async Task Http_CashPage_ValidatesBeforePin_AndNeverShowsSystemCash()
    {
        var b = NewBranch();
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var c = await ScopeAndApprovalTests.Login(f, b.Cashier.Email, new KioskService(_clock).Register(b.CinemaId, "Máy quầy 1", b.Manager.Id, b.CinemaId).Token);
        Assert.Equal("/pos/open-shift", (await c.GetAsync("/pos/cash")).Headers.Location!.ToString());
        var token = await ScopeAndApprovalTests.Csrf(c, "/pos/open-shift");
        Assert.Equal(ErrorCodes.ShiftNotOpen, (await ScopeAndApprovalTests.Post(c, token, "/pos/cash", ("type", "PAID_OUT"), ("amount", "60000"), ("reason", "Mua đá viên"))).Code);
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(c, token, "/pos/attendance/clock-in")).Status);
        Assert.Equal(HttpStatusCode.Redirect, (await ScopeAndApprovalTests.Post(c, token, "/pos/open-shift", ("terminal", "POS-01"), ("openingCashFloat", "1000000"))).Status);
        var shift = PosShiftDAL.GetOpenByUser(b.Cashier.Id)!;
        Pay(b, shift.Id, PaymentMethod.Cash, 12_345_000, new SystemClock(_rules).Now);

        token = await ScopeAndApprovalTests.Csrf(c, "/pos/cash");
        (string, string)[] Form(string amount, User? approver, string? pin) => new[]
        {
            ("type", "SAFE_DROP"), ("amount", amount), ("reason", "Rút bớt tiền"), ("sealCode", "NP-9"), ("approverId", approver?.Id.ToString() ?? ""), ("pin", pin ?? ""),
        };
        // Sai dữ liệu, thiếu người xác nhận, tự xác nhận: đều báo trước khi kiểm PIN nên không tốn lượt thử
        Assert.Equal(ErrorCodes.ValidationFailed, (await ScopeAndApprovalTests.Post(c, token, "/pos/cash", Form("0", b.ShiftManager, "000000"))).Code);
        Assert.Equal(ErrorCodes.ValidationFailed, (await ScopeAndApprovalTests.Post(c, token, "/pos/cash", Form("500000", null, "000000"))).Code);
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, (await ScopeAndApprovalTests.Post(c, token, "/pos/cash", Form("500000", b.Cashier, "000000"))).Code);
        Assert.Equal(ErrorCodes.ApprovalRequired, (await ScopeAndApprovalTests.Post(c, token, "/pos/cash", Form("500000", b.ShiftManager, null))).Code);
        Assert.Equal(0, UserDAL.GetById(b.ShiftManager.Id)!.PinFailedCount);
        Assert.Equal(ErrorCodes.PinInvalid, (await ScopeAndApprovalTests.Post(c, token, "/pos/cash", Form("500000", b.ShiftManager, "000000"))).Code);
        Assert.Empty(CashMovementDAL.RowsByShift(shift.Id));
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(c, token, "/pos/cash", Form("500000", b.ShiftManager, Pin))).Status);
        // Số tiền lớn hơn số đang có vẫn lập được: báo "vượt quá" sẽ làm lộ số hệ thống tính
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(c, token, "/pos/cash", Form("1000", b.ShiftManager, Pin))).Status);

        var html = WebUtility.HtmlDecode(await (await c.GetAsync("/pos/cash")).Content.ReadAsStringAsync());
        Assert.Contains("500.000 ₫", html);
        Assert.Contains("NP-9", html);
        foreach (var secret in new[] { "12.345.000", "13.345.000", "12.845.000", "12.844.000", "Số hệ thống tính" }) Assert.DoesNotContain(secret, html);

        // Quản lý ca thấy nhãn "Cần rút tiền" không kèm số tiền; người giữ ca không thấy nhãn cho ca của mình
        var ops = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        html = WebUtility.HtmlDecode(await (await ops.GetAsync("/ops")).Content.ReadAsStringAsync());
        Assert.Contains("Cần rút tiền", html);
        Assert.DoesNotContain("12.844.000", html);
        Assert.Equal(HttpStatusCode.Forbidden, (await ScopeAndApprovalTests.Post(c, token, "/ops/day-close", ("cinemaId", b.CinemaId.ToString()))).Status);

        // Đóng ca qua HTTP: biên bản có đủ thành phần và từng phiếu
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(c, token, "/pos/close-shift", ("counts[100000]", "1"))).Status);
        html = WebUtility.HtmlDecode(await (await c.GetAsync($"/pos/shift-report/{shift.Id}")).Content.ReadAsStringAsync());
        Assert.Contains("12.844.000 ₫", html);
        Assert.Contains("Phiếu thu chi trong ca", html);
    }

    [Fact]
    public async Task Http_CloseForOther_StaysBlind_OtherCinemaHidden_ReportShowsWhoClosed()
    {
        var b = NewBranch();
        var other = NewBranch();
        _clock.Now = new SystemClock(_rules).Now.AddMinutes(-2);
        var ctx = OpenShift(b);
        Pay(b, ctx.Shift.Id, PaymentMethod.Cash, 2_345_000, _clock.Now);
        var url = $"/ops/shifts/{ctx.Shift.Id}/close";
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);

        var cashier = await ScopeAndApprovalTests.Login(f, b.Cashier.Email, new KioskService(_clock).Register(b.CinemaId, "Máy quầy 1", b.Manager.Id, b.CinemaId).Token);
        Assert.NotEqual(HttpStatusCode.OK, (await cashier.GetAsync(url)).StatusCode);
        var stranger = await ScopeAndApprovalTests.Login(f, other.Manager.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url)).StatusCode);

        var c = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        Assert.Contains(url, await (await c.GetAsync("/ops")).Content.ReadAsStringAsync());
        var html = WebUtility.HtmlDecode(await (await c.GetAsync(url)).Content.ReadAsStringAsync());
        Assert.Contains(b.Cashier.FullName, html);
        foreach (var secret in new[] { "2.345.000", "3.345.000", "Số hệ thống tính" }) Assert.DoesNotContain(secret, html);

        var token = await ScopeAndApprovalTests.Csrf(c, "/ops/incident");
        Assert.Equal(ErrorCodes.ValidationFailed, (await ScopeAndApprovalTests.Post(c, token, url, ("counts[100000]", "33"))).Code);
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(c, token, url, ("counts[100000]", "33"), ("reason", "Thu ngân về mà quên đóng ca"))).Status);
        html = WebUtility.HtmlDecode(await (await c.GetAsync($"/pos/shift-report/{ctx.Shift.Id}")).Content.ReadAsStringAsync());
        Assert.Contains($"{b.ShiftManager.FullName} đóng thay ca POS-01", html);
        Assert.Contains("Thu ngân về mà quên đóng ca", html);
        Assert.Equal("/ops", (await c.GetAsync(url)).Headers.Location!.ToString());
        Assert.DoesNotContain(url, await (await c.GetAsync("/ops")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Http_ShiftHolderWhoIsManager_DoesNotSeeDropWarningForOwnShift()
    {
        var b = NewBranch();
        // Mở ca két trước lúc xem 2 phút: cột giờ chỉ lưu tới giây (làm tròn), ca mở cùng giây với lúc xem có thể thuộc kỳ kế tiếp
        _clock.Now = new SystemClock(_rules).Now.AddMinutes(-2);
        var ctx = OpenShift(b, b.ShiftManager);
        Pay(b, ctx.Shift.Id, PaymentMethod.Cash, 20_000_000, _clock.Now);
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var own = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        var html = WebUtility.HtmlDecode(await (await own.GetAsync("/ops")).Content.ReadAsStringAsync());
        Assert.Contains("POS-01", html);
        Assert.DoesNotContain("Cần rút tiền", html);
        // Trang đối soát còn ca mở thì chỉ hiện lý do, không hiện số liệu của ca đó
        html = WebUtility.HtmlDecode(await (await own.GetAsync($"/ops/day-close/new?cinemaId={b.CinemaId}&date={DayClose().CurrentDate(b.CinemaId):yyyy-MM-dd}")).Content.ReadAsStringAsync());
        Assert.Contains("Chưa chốt được ngày này", html);
        Assert.DoesNotContain("20.000.000", html);
        var manager = await ScopeAndApprovalTests.Login(f, b.Manager.Email);
        Assert.Contains("Cần rút tiền", WebUtility.HtmlDecode(await (await manager.GetAsync("/ops")).Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Http_DayClose_PinFromAnotherManager_OnlyManagerAdjusts_OtherCinemaHidden()
    {
        var b = NewBranch();
        var other = NewBranch();
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var c = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/ops/day-close")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/ops/day-close?cinemaId={other.CinemaId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/ops/day-close/new?cinemaId={other.CinemaId}")).StatusCode);

        var html = await (await c.GetAsync("/ops/day-close/new")).Content.ReadAsStringAsync();
        string Hidden(string name) => WebUtility.HtmlDecode(Regex.Match(html, $"name=\"{name}\" value=\"([^\"]*)\"").Groups[1].Value);
        var token = await ScopeAndApprovalTests.Csrf(c, "/ops/day-close/new");
        (string, string)[] Form(string cash, User approver, string? pin, int? cinema = null) => new[]
        {
            ("cinemaId", (cinema ?? b.CinemaId).ToString()), ("date", Hidden("date")), ("fingerprint", Hidden("fingerprint")), ("actualCash", cash), ("actualTransfer", "0"),
            ("note", ""), ("approverId", approver.Id.ToString()), ("pin", pin ?? ""),
        };
        Assert.Equal(ErrorCodes.ValidationFailed, (await ScopeAndApprovalTests.Post(c, token, "/ops/day-close", Form("", b.Manager, Pin))).Code); // để trống khác 0
        Assert.Equal(ErrorCodes.ValidationFailed, (await ScopeAndApprovalTests.Post(c, token, "/ops/day-close", Form("-5000", b.Manager, Pin))).Code); // lệch mà thiếu ghi chú
        Assert.Equal((HttpStatusCode.Forbidden, (string?)ErrorCodes.AccessDenied),
            await ScopeAndApprovalTests.Post(c, token, "/ops/day-close", Form("0", other.Manager, Pin, other.CinemaId)));
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, (await ScopeAndApprovalTests.Post(c, token, "/ops/day-close", Form("0", b.ShiftManager, "000000"))).Code);
        Assert.Equal(0, UserDAL.GetById(b.ShiftManager.Id)!.PinFailedCount);
        Assert.Equal(ErrorCodes.ApprovalRequired, (await ScopeAndApprovalTests.Post(c, token, "/ops/day-close", Form("0", b.Manager, null))).Code);
        Assert.Null(DailyCloseDAL.Last(b.CinemaId));
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(c, token, "/ops/day-close", Form("0", b.Manager, Pin))).Status);
        var close = DailyCloseDAL.Last(b.CinemaId)!;
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.DayCloseBlocked), await ScopeAndApprovalTests.Post(c, token, "/ops/day-close", Form("0", b.Manager, null)));

        var url = $"/ops/day-close/{close.Id}";
        (string, string)[] adjust = { ("method", "CASH"), ("target", "ACTUAL"), ("amount", "-5000"), ("reason", "Đếm nhầm tiền lẻ"), ("approverId", b.ShiftManager.Id.ToString()), ("pin", Pin) };
        Assert.Equal(HttpStatusCode.Forbidden, (await ScopeAndApprovalTests.Post(c, token, url + "/adjust", adjust)).Status); // quản lý ca không lập điều chỉnh
        Assert.DoesNotContain("Lập điều chỉnh", WebUtility.HtmlDecode(await (await c.GetAsync(url)).Content.ReadAsStringAsync()));

        var m = await ScopeAndApprovalTests.Login(f, b.Manager.Email);
        token = await ScopeAndApprovalTests.Csrf(m, url);
        Assert.Contains("Lập điều chỉnh", WebUtility.HtmlDecode(await (await m.GetAsync(url)).Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(m, token, url + "/adjust", adjust)).Status);
        Assert.Contains("−5.000 ₫", WebUtility.HtmlDecode(await (await m.GetAsync(url)).Content.ReadAsStringAsync()));

        var foreign = await ScopeAndApprovalTests.Login(f, other.Manager.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await foreign.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ScopeAndApprovalTests.Post(foreign, await ScopeAndApprovalTests.Csrf(foreign, "/ops/day-close"), url + "/adjust", adjust)).Status);
        Assert.Single(DailyCloseAdjustmentDAL.ByClose(close.Id));
    }
}
