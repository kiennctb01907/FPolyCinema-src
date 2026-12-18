using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Mã hóa mẫu khuôn mặt trước khi lưu (SPEC 3.20-04, Luật 91/2025 Điều 31 khoản 4) bằng ASP.NET Core Data Protection.
/// Khóa do Data Protection quản lý ngoài mã nguồn (mặc định trong hồ sơ người dùng của máy chủ), không ghi bí mật vào repo.
/// Mất khóa thì mẫu không giải mã được: trả về null và người đó phải đăng ký lại.
/// </summary>
public class FaceTemplateProtector
{
    public const string Purpose = "FPolyCinema.FaceTemplates.v1";
    private readonly IDataProtector _protector;

    public FaceTemplateProtector(IDataProtectionProvider provider) => _protector = provider.CreateProtector(Purpose);

    /// <summary>Đóng gói: số mẫu (int32), độ dài mỗi mẫu (int32), rồi các số float32; sau đó mã hóa.</summary>
    public byte[] Protect(IReadOnlyList<double[]> templates)
    {
        int len = templates.Count == 0 ? 0 : templates[0].Length;
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms))
        {
            w.Write(templates.Count);
            w.Write(len);
            foreach (var t in templates)
            {
                if (t.Length != len) throw new ArgumentException("Các mẫu phải cùng độ dài.", nameof(templates));
                foreach (var v in t) w.Write((float)v);
            }
        }
        return _protector.Protect(ms.ToArray());
    }

    /// <summary>Giải mã; dữ liệu hỏng hoặc khóa đã mất thì null.</summary>
    public List<double[]>? Unprotect(byte[] data)
    {
        byte[] plain;
        try { plain = _protector.Unprotect(data); }
        catch (CryptographicException) { return null; }
        using var r = new BinaryReader(new MemoryStream(plain));
        int count = r.ReadInt32(), len = r.ReadInt32();
        if (count < 0 || len < 0 || plain.Length != 8 + (long)count * len * 4) return null;
        var list = new List<double[]>(count);
        for (int i = 0; i < count; i++)
        {
            var t = new double[len];
            for (int j = 0; j < len; j++) t[j] = r.ReadSingle();
            list.Add(t);
        }
        return list;
    }
}
