namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// Che bớt dữ liệu cá nhân ở danh sách khách hàng (SPEC 3.15-05): tối thiểu hóa dữ liệu theo Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15,
/// nhân viên chỉ thấy đủ thông tin khi mở chi tiết (lần mở được ghi nhật ký).
/// </summary>
public static class PersonalDataMask
{
    /// <summary>"nguyenthuha@gmail.com" → "ng*********@gmail.com"; phần trước @ giữ tối đa 2 ký tự đầu.</summary>
    public static string Email(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "–";
        int at = email.IndexOf('@');
        if (at <= 0) return new string('*', email.Length);
        int keep = Math.Min(2, at - 1 < 1 ? 1 : at - 1);
        return email[..keep] + new string('*', at - keep) + email[at..];
    }

    /// <summary>"0901234567" → "090****567": giữ 3 số đầu và 3 số cuối.</summary>
    public static string Phone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return "–";
        var p = phone.Trim();
        if (p.Length <= 6) return new string('*', p.Length);
        return p[..3] + new string('*', p.Length - 6) + p[^3..];
    }
}
