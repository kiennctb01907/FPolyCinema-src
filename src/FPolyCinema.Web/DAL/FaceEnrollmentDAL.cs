using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng FaceEnrollments (mẫu khuôn mặt đã mã hóa của một nhân viên (SPEC 3.20-02..04)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// Cột nhị phân có thể NULL được ép kiểu VARBINARY(MAX) trong câu lệnh vì tham số NULL mặc định là NVARCHAR.
/// </summary>
public static partial class FaceEnrollmentDAL
{
    public static FaceEnrollment FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        CinemaId = row.GetInt("CinemaId"),
        KioskId = row.GetIntN("KioskId"),
        WitnessedBy = row.GetInt("WitnessedBy"),
        ConsentVersion = row.GetString("ConsentVersion"),
        ConsentedAt = row.GetDateTime("ConsentedAt"),
        Templates = row.GetBytes("Templates"),
        TemplateCount = row.GetInt("TemplateCount"),
        Model = row.GetString("Model"),
        ReferencePhoto = row.GetBytesN("ReferencePhoto"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<FaceEnrollment> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<FaceEnrollment> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, CinemaId, KioskId, WitnessedBy, ConsentVersion, ConsentedAt, Templates, TemplateCount, Model, ReferencePhoto, CreatedAt FROM FaceEnrollments ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static FaceEnrollment? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, UserId, CinemaId, KioskId, WitnessedBy, ConsentVersion, ConsentedAt, Templates, TemplateCount, Model, ReferencePhoto, CreatedAt FROM FaceEnrollments WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(FaceEnrollment item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO FaceEnrollments (UserId, CinemaId, KioskId, WitnessedBy, ConsentVersion, ConsentedAt, Templates, TemplateCount, Model, ReferencePhoto, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, CAST(@10 AS VARBINARY(MAX)), @11); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.UserId, item.CinemaId, DBUtil.Value(item.KioskId), item.WitnessedBy, item.ConsentVersion, item.ConsentedAt, item.Templates, item.TemplateCount, item.Model, DBUtil.Value(item.ReferencePhoto), item.CreatedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(FaceEnrollment item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE FaceEnrollments SET UserId = @1, CinemaId = @2, KioskId = @3, WitnessedBy = @4, ConsentVersion = @5, ConsentedAt = @6, Templates = @7, TemplateCount = @8, Model = @9, ReferencePhoto = CAST(@10 AS VARBINARY(MAX)), CreatedAt = @11 WHERE Id = @12";
        var ps = new List<object> { item.UserId, item.CinemaId, DBUtil.Value(item.KioskId), item.WitnessedBy, item.ConsentVersion, item.ConsentedAt, item.Templates, item.TemplateCount, item.Model, DBUtil.Value(item.ReferencePhoto), item.CreatedAt, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Xóa thật khi rút lại đồng ý, khi quản lý xóa mẫu, khi khóa tài khoản hoặc hết hợp đồng (SPEC 3.20-10, 3.20-11).</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM FaceEnrollments WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
