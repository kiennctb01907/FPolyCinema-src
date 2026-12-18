using System.Data;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho thu chi tiền mặt, đối soát và chốt sổ ngày (SPEC 3.16).

public static partial class CinemaDAL
{
    /// <summary>
    /// Khóa dòng rạp tới hết transaction. Mở ca và chốt ngày dùng chung khóa này nên không có ca nào mở xen vào lúc đang chốt (SPEC 3.16-13).
    /// </summary>
    public static bool LockForDayClose(int cinemaId, SqlConnection conn, SqlTransaction tx) =>
        DBUtil.ExecuteScalar("SELECT Id FROM Cinemas WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE Id = @1", new List<object> { cinemaId }, conn, tx) is int;
}

public static partial class PosShiftDAL
{
    /// <summary>
    /// Khóa dòng ca tới hết transaction và cho biết ca còn mở không. Mọi thao tác ghi tiền vào ca gọi hàm này đầu tiên, trước khi khóa hóa đơn
    /// (SPEC 3.16-06): tiền không ghi được vào ca đã đóng và thứ tự khóa luôn là ca rồi tới hóa đơn nên không khóa chéo.
    /// </summary>
    public static bool LockOpen(int shiftId, SqlConnection conn, SqlTransaction tx) =>
        DBUtil.ExecuteScalar("SELECT Status FROM PosShifts WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE Id = @1", new List<object> { shiftId }, conn, tx) as string == ShiftStatus.Open;

    /// <summary>Các ca đang mở của rạp (null là mọi rạp) kèm tiền mặt đang có trong ngăn kéo. Số tiền chỉ để so hạn mức, không gửi ra giao diện.</summary>
    public static List<OpenShiftRow> OpenRows(int? cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql =
            "SELECT s.Id, s.UserId, u.FullName, c.Name AS CinemaName, s.TerminalCode, s.OpenedAt," +
            " s.OpeningCashFloat" +
            " + (SELECT COALESCE(SUM(CASE WHEN p.Direction = @4 THEN p.Amount ELSE -p.Amount END), 0) FROM Payments p WHERE p.PosShiftId = s.Id AND p.Method = @3 AND p.Status = @5)" +
            " + (SELECT COALESCE(SUM(CASE WHEN m.Type = @6 THEN m.Amount ELSE -m.Amount END), 0) FROM CashMovements m WHERE m.PosShiftId = s.Id AND m.VoidedAt IS NULL) AS CashInDrawer" +
            " FROM PosShifts s JOIN Users u ON u.Id = s.UserId JOIN Cinemas c ON c.Id = s.CinemaId" +
            " WHERE s.Status = @2 AND (@1 IS NULL OR s.CinemaId = @1) ORDER BY c.Name, s.TerminalCode";
        return DBUtil.QueryDataTable(sql, new List<object>
            {
                DBUtil.Value(cinemaId), ShiftStatus.Open, PaymentMethod.Cash, PaymentDirection.In, PaymentStatus.Succeeded, CashMovementType.PaidIn,
            }, conn, tx).Rows.Cast<DataRow>()
            .Select(r => new OpenShiftRow(r.GetInt("Id"), r.GetInt("UserId"), r.GetString("FullName"), r.GetString("CinemaName"), r.GetString("TerminalCode"),
                r.GetDateTime("OpenedAt"), r.GetLong("CashInDrawer"))).ToList();
    }
}

public static partial class CashMovementDAL
{
    private const string RowSql =
        "SELECT m.Id, m.PosShiftId, m.Type, m.Amount, m.Reason, m.SealCode, m.CreatedBy, m.ConfirmedBy, m.CreatedAt, m.VoidedAt, m.VoidedBy, m.VoidConfirmedBy, m.VoidReason," +
        " c.FullName AS CreatorName, f.FullName AS ConfirmerName, v.FullName AS VoiderName, w.FullName AS VoidConfirmerName" +
        " FROM CashMovements m JOIN Users c ON c.Id = m.CreatedBy JOIN Users f ON f.Id = m.ConfirmedBy" +
        " LEFT JOIN Users v ON v.Id = m.VoidedBy LEFT JOIN Users w ON w.Id = m.VoidConfirmedBy";

    /// <summary>Phiếu của một ca theo thứ tự lập, gồm cả phiếu đã hủy.</summary>
    public static List<CashMovementRow> RowsByShift(int shiftId) =>
        DBUtil.QueryDataTable(RowSql + " WHERE m.PosShiftId = @1 ORDER BY m.Id", new List<object> { shiftId }).Rows.Cast<DataRow>()
            .Select(r => new CashMovementRow(FromDataRow(r), r.GetString("CreatorName"), r.GetString("ConfirmerName"), r.GetStringN("VoiderName"), r.GetStringN("VoidConfirmerName"))).ToList();

    /// <summary>Tổng từng loại phiếu còn hiệu lực của một ca.</summary>
    public static ShiftMovements TotalsOfShift(int shiftId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        Totals(DBUtil.QueryDataTable("SELECT Type, SUM(Amount) AS Total FROM CashMovements WHERE PosShiftId = @1 AND VoidedAt IS NULL GROUP BY Type", new List<object> { shiftId }, conn, tx));

    internal static ShiftMovements Totals(DataTable t)
    {
        var d = t.Rows.Cast<DataRow>().ToDictionary(r => r.GetString("Type"), r => r.GetLong("Total"));
        return new ShiftMovements(d.GetValueOrDefault(CashMovementType.PaidIn), d.GetValueOrDefault(CashMovementType.PaidOut), d.GetValueOrDefault(CashMovementType.SafeDrop));
    }

    /// <summary>Hủy phiếu: chỉ đổi khi phiếu chưa bị hủy. Trả số dòng đã đổi.</summary>
    public static int Void(int id, int voidedBy, int confirmedBy, string reason, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        DBUtil.ExecuteNonQuery("UPDATE CashMovements SET VoidedAt = @2, VoidedBy = @3, VoidConfirmedBy = @4, VoidReason = @5 WHERE Id = @1 AND VoidedAt IS NULL",
            new List<object> { id, now, voidedBy, confirmedBy, reason }, conn, tx);
}

public static partial class DailyCloseDAL
{
    private const string RowSql =
        "SELECT d.Id, d.CinemaId, d.BusinessDate, d.PeriodFrom, d.PeriodUntil, d.ShiftCount, d.OpeningFloatTotal, d.PaidInTotal, d.PaidOutTotal, d.SafeDropTotal, d.CountedTotal," +
        " d.DiscrepancyTotal, d.CashWithoutShift, d.Note, d.ClosedBy, d.ApprovedBy, d.ClosedAt, n.Name AS CinemaName, c.FullName AS CloserName, a.FullName AS ApproverName," +
        " (SELECT COALESCE(SUM(l.ActualAmount), 0) FROM DailyCloseLines l WHERE l.DailyCloseId = d.Id) AS ActualTotal," +
        " (SELECT COUNT(*) FROM DailyCloseLines l WHERE l.DailyCloseId = d.Id AND l.ActualAmount - l.ExpectedAmount" +
        "   + (SELECT COALESCE(SUM(CASE WHEN j.Target = 'ACTUAL' THEN j.Amount ELSE -j.Amount END), 0) FROM DailyCloseAdjustments j WHERE j.DailyCloseId = d.Id AND j.Method = l.Method) <> 0) AS OffMethods," +
        " (SELECT COUNT(*) FROM DailyCloseAdjustments j WHERE j.DailyCloseId = d.Id) AS AdjustmentCount" +
        " FROM DailyCloses d JOIN Cinemas n ON n.Id = d.CinemaId JOIN Users c ON c.Id = d.ClosedBy JOIN Users a ON a.Id = d.ApprovedBy";

    private static DailyCloseRow RowOf(DataRow r) => new(FromDataRow(r), r.GetString("CinemaName"), r.GetString("CloserName"), r.GetString("ApproverName"),
        r.GetLong("ActualTotal"), r.GetInt("OffMethods"), r.GetInt("AdjustmentCount"));

    /// <summary>Các ngày đã chốt gần nhất của rạp.</summary>
    public static List<DailyCloseRow> Recent(int cinemaId, int limit) =>
        DBUtil.QueryDataTable(RowSql.Replace("SELECT d.Id", "SELECT TOP (@2) d.Id") + " WHERE d.CinemaId = @1 ORDER BY d.BusinessDate DESC", new List<object> { cinemaId, limit })
            .Rows.Cast<DataRow>().Select(RowOf).ToList();

    public static DailyCloseRow? GetRow(int id)
    {
        var t = DBUtil.QueryDataTable(RowSql + " WHERE d.Id = @1", new List<object> { id });
        return t.Rows.Count == 0 ? null : RowOf(t.Rows[0]);
    }

    /// <summary>Lần chốt có ngày sổ lớn nhất của rạp.</summary>
    public static DailyClose? Last(int cinemaId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT TOP 1 * FROM DailyCloses WHERE CinemaId = @1 ORDER BY BusinessDate DESC";
        var t = DBUtil.QueryDataTable(sql, new List<object> { cinemaId }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    /// <summary>Số liệu của một kỳ (SPEC 3.16-08..10): tiền mặt gắn ca xếp theo lúc mở ca, các khoản khác theo SettledAt.</summary>
    public static DayFigures Figures(int cinemaId, BusinessPeriod period, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string shiftSql = "SELECT COUNT(*) AS N, COALESCE(SUM(OpeningCashFloat), 0) AS Opening, COALESCE(SUM(ActualCashCounted), 0) AS Counted, COALESCE(SUM(Discrepancy), 0) AS Discrepancies" +
                                " FROM PosShifts WHERE CinemaId = @1 AND OpenedAt >= @2 AND OpenedAt < @3 AND Status = @4";
        var s = DBUtil.QueryDataTable(shiftSql, new List<object> { cinemaId, period.From, period.Until, ShiftStatus.Closed }, conn, tx).Rows[0];

        const string moveSql = "SELECT m.Type, SUM(m.Amount) AS Total FROM CashMovements m JOIN PosShifts s ON s.Id = m.PosShiftId" +
                               " WHERE s.CinemaId = @1 AND s.OpenedAt >= @2 AND s.OpenedAt < @3 AND s.Status = @4 AND m.VoidedAt IS NULL GROUP BY m.Type";
        var moves = CashMovementDAL.Totals(DBUtil.QueryDataTable(moveSql, new List<object> { cinemaId, period.From, period.Until, ShiftStatus.Closed }, conn, tx));

        const string paySql =
            "SELECT x.Method, x.Direction, x.NoShift, COUNT(*) AS N, SUM(x.Amount) AS Total FROM (" +
            " SELECT p.Method, p.Direction, p.Amount, CASE WHEN p.PosShiftId IS NULL THEN 1 ELSE 0 END AS NoShift," +
            " CASE WHEN p.Method = @4 AND s.Id IS NOT NULL THEN s.OpenedAt ELSE p.SettledAt END AS At" +
            " FROM Payments p JOIN Bills b ON b.Id = p.BillId LEFT JOIN PosShifts s ON s.Id = p.PosShiftId WHERE b.CinemaId = @1 AND p.Status = @5) x" +
            " WHERE x.At >= @2 AND x.At < @3 GROUP BY x.Method, x.Direction, x.NoShift";
        var pays = DBUtil.QueryDataTable(paySql, new List<object> { cinemaId, period.From, period.Until, PaymentMethod.Cash, PaymentStatus.Succeeded }, conn, tx).Rows.Cast<DataRow>()
            .Select(r => (Method: r.GetString("Method"), In: r.GetString("Direction") == PaymentDirection.In, NoShift: r.GetInt("NoShift") == 1, N: r.GetInt("N"), Total: r.GetLong("Total"))).ToList();

        const string walletSql = "SELECT COALESCE(SUM(-w.Amount), 0) FROM WalletTransactions w JOIN Bills b ON b.Id = w.BillId WHERE b.CinemaId = @1 AND w.CreatedAt >= @2 AND w.CreatedAt < @3";
        long wallet = Convert.ToInt64(DBUtil.ExecuteScalar(walletSql, new List<object> { cinemaId, period.From, period.Until }, conn, tx));

        var methods = PaymentMethod.All.Select(m => new MethodFigure(m,
            pays.Where(x => x.Method == m && x.In).Sum(x => x.N), pays.Where(x => x.Method == m && x.In).Sum(x => x.Total),
            pays.Where(x => x.Method == m && !x.In).Sum(x => x.N), pays.Where(x => x.Method == m && !x.In).Sum(x => x.Total))).ToList();
        long noShift = pays.Where(x => x.Method == PaymentMethod.Cash && x.NoShift).Sum(x => x.In ? x.Total : -x.Total);
        return new DayFigures(s.GetInt("N"), s.GetLong("Opening"), s.GetLong("Counted"), s.GetLong("Discrepancies"), moves.PaidIn, moves.PaidOut, moves.SafeDrops, noShift, wallet, methods);
    }
}

public static partial class DailyCloseLineDAL
{
    public static List<DailyCloseLine> ByClose(int dailyCloseId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT * FROM DailyCloseLines WHERE DailyCloseId = @1 ORDER BY Id", new List<object> { dailyCloseId }, conn, tx));
}

public static partial class DailyCloseAdjustmentDAL
{
    public static List<DailyCloseAdjustmentRow> ByClose(int dailyCloseId)
    {
        const string sql = "SELECT j.*, c.FullName AS CreatorName, a.FullName AS ApproverName FROM DailyCloseAdjustments j JOIN Users c ON c.Id = j.CreatedBy" +
                           " JOIN Users a ON a.Id = j.ApprovedBy WHERE j.DailyCloseId = @1 ORDER BY j.Id";
        return DBUtil.QueryDataTable(sql, new List<object> { dailyCloseId }).Rows.Cast<DataRow>()
            .Select(r => new DailyCloseAdjustmentRow(FromDataRow(r), r.GetString("CreatorName"), r.GetString("ApproverName"))).ToList();
    }
}
