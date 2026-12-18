using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng EmploymentContracts (một bản hồ sơ lao động có ngày hiệu lực (SPEC 3.18-01..03)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class EmploymentContractDAL
{
    public static EmploymentContract FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        ContractType = row.GetString("ContractType"),
        PartTimeWork = row.GetBool("PartTimeWork"),
        WageType = row.GetString("WageType"),
        BaseRate = row.GetLong("BaseRate"),
        NormalDailyHours = row.GetDecimal("NormalDailyHours"),
        WeeklyRestDay = row.GetIntN("WeeklyRestDay"),
        Dependents = row.GetInt("Dependents"),
        TaxCommitment = row.GetBool("TaxCommitment"),
        StartDate = row.GetDateTime("StartDate"),
        EndDate = row.GetDateTimeN("EndDate"),
        EffectiveDate = row.GetDateTime("EffectiveDate"),
        Note = row.GetStringN("Note"),
        CreatedBy = row.GetInt("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<EmploymentContract> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<EmploymentContract> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, ContractType, PartTimeWork, WageType, BaseRate, NormalDailyHours, WeeklyRestDay, StartDate, EndDate, EffectiveDate, Note, CreatedBy, CreatedAt, Dependents, TaxCommitment FROM EmploymentContracts ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static EmploymentContract? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, ContractType, PartTimeWork, WageType, BaseRate, NormalDailyHours, WeeklyRestDay, StartDate, EndDate, EffectiveDate, Note, CreatedBy, CreatedAt, Dependents, TaxCommitment FROM EmploymentContracts WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(EmploymentContract item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO EmploymentContracts (UserId, ContractType, PartTimeWork, WageType, BaseRate, NormalDailyHours, WeeklyRestDay, StartDate, EndDate, EffectiveDate, Note, CreatedBy, CreatedAt, Dependents, TaxCommitment) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12, @13, @14, @15); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.UserId, item.ContractType, item.PartTimeWork, item.WageType, item.BaseRate, item.NormalDailyHours, DBUtil.Value(item.WeeklyRestDay), item.StartDate, DBUtil.Value(item.EndDate), item.EffectiveDate, DBUtil.Value(item.Note), item.CreatedBy, item.CreatedAt, item.Dependents, item.TaxCommitment };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(EmploymentContract item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE EmploymentContracts SET UserId = @1, ContractType = @2, PartTimeWork = @3, WageType = @4, BaseRate = @5, NormalDailyHours = @6, WeeklyRestDay = @7, StartDate = @8, EndDate = @9, EffectiveDate = @10, Note = @11, CreatedBy = @12, CreatedAt = @13, Dependents = @15, TaxCommitment = @16 WHERE Id = @14";
        var ps = new List<object> { item.UserId, item.ContractType, item.PartTimeWork, item.WageType, item.BaseRate, item.NormalDailyHours, DBUtil.Value(item.WeeklyRestDay), item.StartDate, DBUtil.Value(item.EndDate), item.EffectiveDate, DBUtil.Value(item.Note), item.CreatedBy, item.CreatedAt, item.Id, item.Dependents, item.TaxCommitment };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM EmploymentContracts WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
