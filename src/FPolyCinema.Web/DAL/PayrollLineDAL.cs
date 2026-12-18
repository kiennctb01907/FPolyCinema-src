using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng PayrollLines (một dòng bảng lương, một người (SPEC 3.26-11)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// </summary>
public static partial class PayrollLineDAL
{
    public static PayrollLine FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        RunId = row.GetInt("RunId"),
        UserId = row.GetInt("UserId"),
        GrossIncome = row.GetLong("GrossIncome"),
        ExemptIncome = row.GetLong("ExemptIncome"),
        SocialInsurance = row.GetLong("SocialInsurance"),
        HealthInsurance = row.GetLong("HealthInsurance"),
        UnemploymentInsurance = row.GetLong("UnemploymentInsurance"),
        TaxableIncome = row.GetLong("TaxableIncome"),
        IncomeTax = row.GetLong("IncomeTax"),
        Advance = row.GetLong("Advance"),
        Damage = row.GetLong("Damage"),
        Arrears = row.GetLong("Arrears"),
        Recovery = row.GetLong("Recovery"),
        NetPay = row.GetLong("NetPay"),
        DetailJson = row.GetString("DetailJson"),
    };

    public static List<PayrollLine> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<PayrollLine> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, RunId, UserId, GrossIncome, ExemptIncome, SocialInsurance, HealthInsurance, UnemploymentInsurance, TaxableIncome, IncomeTax, Advance, Damage, Arrears, Recovery, NetPay, DetailJson FROM PayrollLines ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static PayrollLine? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, RunId, UserId, GrossIncome, ExemptIncome, SocialInsurance, HealthInsurance, UnemploymentInsurance, TaxableIncome, IncomeTax, Advance, Damage, Arrears, Recovery, NetPay, DetailJson FROM PayrollLines WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(PayrollLine item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO PayrollLines (RunId, UserId, GrossIncome, ExemptIncome, SocialInsurance, HealthInsurance, UnemploymentInsurance, TaxableIncome, IncomeTax, Advance, Damage, Arrears, Recovery, NetPay, DetailJson) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, @12, @13, @14, @15); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.RunId, item.UserId, item.GrossIncome, item.ExemptIncome, item.SocialInsurance, item.HealthInsurance, item.UnemploymentInsurance, item.TaxableIncome, item.IncomeTax, item.Advance, item.Damage, item.Arrears, item.Recovery, item.NetPay, item.DetailJson };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(PayrollLine item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE PayrollLines SET RunId = @1, UserId = @2, GrossIncome = @3, ExemptIncome = @4, SocialInsurance = @5, HealthInsurance = @6, UnemploymentInsurance = @7, TaxableIncome = @8, IncomeTax = @9, Advance = @10, Damage = @11, Arrears = @12, Recovery = @13, NetPay = @14, DetailJson = @15 WHERE Id = @16";
        var ps = new List<object> { item.RunId, item.UserId, item.GrossIncome, item.ExemptIncome, item.SocialInsurance, item.HealthInsurance, item.UnemploymentInsurance, item.TaxableIncome, item.IncomeTax, item.Advance, item.Damage, item.Arrears, item.Recovery, item.NetPay, item.DetailJson, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM PayrollLines WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
