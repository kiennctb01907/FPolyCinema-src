using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho lương tạm tính (SPEC 3.26).

public static partial class PayrollRunDAL
{
    /// <summary>Bảng lương của một rạp một tháng; trong transaction thì khóa dòng (hoặc khoảng trống của nó) tới hết transaction.</summary>
    public static PayrollRun? Find(int cinemaId, DateTime month, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, CinemaId, Month, Status, ParametersJson, CalculatedBy, CalculatedAt, LockedBy, LockedAt FROM PayrollRuns WITH (UPDLOCK, HOLDLOCK) WHERE CinemaId = @1 AND Month = @2",
            new List<object> { cinemaId, month.Date }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Các bảng lương đã chốt có dòng của một người, mới nhất trước.</summary>
    public static List<PayrollRun> LockedForUser(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT r.Id, r.CinemaId, r.Month, r.Status, r.ParametersJson, r.CalculatedBy, r.CalculatedAt, r.LockedBy, r.LockedAt FROM PayrollRuns r " +
                                            "WHERE r.Status = 'LOCKED' AND EXISTS (SELECT 1 FROM PayrollLines l WHERE l.RunId = r.Id AND l.UserId = @1) ORDER BY r.Month DESC, r.Id DESC",
            new List<object> { userId }, conn, tx));
}

public static partial class PayrollLineDAL
{
    public static List<PayrollLine> ByRun(int runId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, RunId, UserId, GrossIncome, ExemptIncome, SocialInsurance, HealthInsurance, UnemploymentInsurance, TaxableIncome, IncomeTax, Advance, Damage, Arrears, Recovery, NetPay, DetailJson FROM PayrollLines WHERE RunId = @1 ORDER BY Id",
            new List<object> { runId }, conn, tx));

    public static PayrollLine? Find(int runId, int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, RunId, UserId, GrossIncome, ExemptIncome, SocialInsurance, HealthInsurance, UnemploymentInsurance, TaxableIncome, IncomeTax, Advance, Damage, Arrears, Recovery, NetPay, DetailJson FROM PayrollLines WHERE RunId = @1 AND UserId = @2",
            new List<object> { runId, userId }, conn, tx)).FirstOrDefault();

    public static int DeleteByRun(int runId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM PayrollLines WHERE RunId = @1", new List<object> { runId }, conn, tx);
}

public static partial class PayAdjustmentDAL
{
    /// <summary>Khoản của một rạp: tháng đúng month, và bồi thường các tháng trước còn dư (SPEC 3.26-09).</summary>
    public static List<PayAdjustment> ForMonth(int cinemaId, DateTime month, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, CinemaId, UserId, Month, Kind, Amount, Reason, DecisionNo, AppliedAmount, AppliedRunId, CreatedBy, CreatedAt FROM PayAdjustments " +
                                            "WHERE CinemaId = @1 AND (Month = @2 OR (Kind = 'DAMAGE' AND Month < @2 AND AppliedAmount < Amount)) ORDER BY Month, Id",
            new List<object> { cinemaId, month.Date }, conn, tx));
}
