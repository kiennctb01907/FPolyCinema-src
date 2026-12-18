using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho hồ sơ lao động, lương tối thiểu vùng và nghỉ phép (SPEC 3.18).

public static partial class EmploymentContractDAL
{
    /// <summary>Các bản hồ sơ của một người theo ngày hiệu lực.</summary>
    public static List<EmploymentContract> ByUser(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, UserId, ContractType, PartTimeWork, WageType, BaseRate, NormalDailyHours, WeeklyRestDay, StartDate, EndDate, EffectiveDate, Note, CreatedBy, CreatedAt, Dependents, TaxCommitment FROM EmploymentContracts WHERE UserId = @1 ORDER BY EffectiveDate",
            new List<object> { userId }, conn, tx));
}

public static partial class LeaveRequestDAL
{
    private const string Columns = "SELECT Id, UserId, CinemaId, LeaveType, FromDate, ToDate, HalfDay, Days, Reason, Status, CreatedBy, CreatedAt, DecidedBy, DecidedAt, DecisionNote FROM LeaveRequests ";

    /// <summary>Mọi đơn của một người, mới nhất trước.</summary>
    public static List<LeaveRequest> ByUser(int userId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "WHERE UserId = @1 ORDER BY FromDate DESC, Id DESC", new List<object> { userId }, conn, tx));

    /// <summary>
    /// Đơn giao với khoảng ngày [from, to]; cinemaId rỗng là mọi rạp, userId rỗng là mọi người, status rỗng là mọi trạng thái.
    /// </summary>
    public static List<LeaveRequest> Overlapping(int? cinemaId, int? userId, DateTime from, DateTime to, string? status = null, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable(Columns + "WHERE (@1 IS NULL OR CinemaId = @1) AND (@2 IS NULL OR UserId = @2) AND FromDate <= @4 AND ToDate >= @3 AND (@5 IS NULL OR Status = @5) ORDER BY FromDate, Id",
            new List<object> { DBUtil.Value(cinemaId), DBUtil.Value(userId), from.Date, to.Date, DBUtil.Value(status) }, conn, tx));
}

public static partial class LeaveAdjustmentDAL
{
    /// <summary>Các lần điều chỉnh của một năm; userId rỗng là mọi người.</summary>
    public static List<LeaveAdjustment> ByYear(int year, int? userId = null, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, UserId, Year, Days, Reason, CreatedBy, CreatedAt FROM LeaveAdjustments WHERE Year = @1 AND (@2 IS NULL OR UserId = @2) ORDER BY CreatedAt, Id",
            new List<object> { year, DBUtil.Value(userId) }, conn, tx));
}

public static partial class CinemaDAL
{
    /// <summary>Đổi vùng lương tối thiểu của rạp (SPEC 3.18-04).</summary>
    public static int SetWageRegion(int cinemaId, string region, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE Cinemas SET WageRegion = @1 WHERE Id = @2", new List<object> { region, cinemaId }, conn, tx);
}
