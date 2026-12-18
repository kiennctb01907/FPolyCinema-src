using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một mẫu khuôn mặt do máy chấm công gửi lên: vector đặc trưng, điểm chống giả mạo, điểm sự sống (0–1).</summary>
public sealed record FaceSample(double[] Descriptor, decimal AntiSpoof, decimal Liveness);

/// <summary>Mẫu đã đăng ký của một người khác cùng rạp, dùng để chặn đăng ký trùng mặt.</summary>
public sealed record FaceGallery(string Name, IReadOnlyList<double[]> Templates);

/// <summary>Kết quả so một lần chấm: đạt hay không, độ giống cao nhất, lý do không đạt.</summary>
public sealed record FaceCheck(bool Matched, double Score, List<string> Reasons);


/// <summary>
/// Chấm công bằng khuôn mặt (SPEC 3.20). Logic thuần, có unit test. Độ giống tính giống hàm similarity của thư viện Human
/// (wwwroot/lib/human, src/face/match.ts) để số trên máy chấm công và máy chủ khớp nhau.
/// </summary>
public static class FaceRules
{
    /// <summary>Số phần tử vector của mô hình FaceRes trong Human.</summary>
    public const int DescriptorLength = 1024;
    public const string Model = "human-faceres-1024";
    public const int MinKioskName = 2;
    public const int MaxKioskName = 60;
    public const int MinNote = 5;
    public const int MaxNote = 300;

    /// <summary>
    /// Độ giống 0–1 như Human: tổng bình phương hiệu × 25 (làm tròn 2 chữ số), lấy căn, 1 − căn/100, chuẩn hóa về khoảng 0,2–0,8
    /// rồi kẹp trong 0–1 và làm tròn 2 chữ số. Khác độ dài thì 0.
    /// </summary>
    public static double Similarity(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        if (a.Count == 0 || a.Count != b.Count) return 0;
        double sum = 0;
        for (int i = 0; i < a.Count; i++)
        {
            double d = a[i] - b[i];
            sum += d * d;
        }
        double dist = Math.Round(100 * 25 * sum, MidpointRounding.AwayFromZero) / 100;
        if (dist == 0) return 1;
        const double min = 0.2, max = 0.8;
        double norm = (1 - Math.Sqrt(dist) / 100 - min) / (max - min);
        return Math.Round(100 * Math.Max(Math.Min(norm, 1), 0), MidpointRounding.AwayFromZero) / 100;
    }

    /// <summary>Độ giống cao nhất của mẫu dò với một tập mẫu đã đăng ký.</summary>
    public static double Best(IReadOnlyList<double> probe, IEnumerable<double[]> templates) =>
        templates.Select(t => Similarity(probe, t)).DefaultIfEmpty(0).Max();

    /// <summary>Lý do một mẫu không dùng được: sai độ dài, có số không hữu hạn, điểm chống giả mạo hoặc sự sống dưới ngưỡng.</summary>
    public static List<string> SampleProblems(FaceSample? s, CinemaRules rules, string label)
    {
        var c = new List<string>();
        if (s == null || s.Descriptor.Length != DescriptorLength) { c.Add($"{label}: dữ liệu khuôn mặt không hợp lệ, bạn làm lại."); return c; }
        if (s.Descriptor.Any(v => double.IsNaN(v) || double.IsInfinity(v))) c.Add($"{label}: dữ liệu khuôn mặt không hợp lệ, bạn làm lại.");
        if (s.AntiSpoof < rules.FaceAntiSpoofMin) c.Add($"{label}: nghi là ảnh hoặc màn hình chứ không phải người thật (điểm {Pct(s.AntiSpoof)}).");
        if (s.Liveness < rules.FaceLivenessMin) c.Add($"{label}: chưa xác nhận được người thật đang đứng trước máy (điểm {Pct(s.Liveness)}).");
        return c;
    }

    /// <summary>
    /// Kiểm một lần đăng ký (SPEC 3.20-03): đủ số mẫu, từng mẫu hợp lệ, các mẫu giống nhau từng cặp, không giống mẫu của người khác cùng rạp.
    /// </summary>
    public static List<string> EnrollProblems(IReadOnlyList<FaceSample>? samples, IEnumerable<FaceGallery> others, CinemaRules rules)
    {
        var c = new List<string>();
        int need = rules.FaceSamplesPerEnrollment;
        if (samples == null || samples.Count != need) { c.Add($"Cần đúng {need} mẫu khuôn mặt, bạn làm lại từ đầu."); return c; }
        for (int i = 0; i < samples.Count; i++) c.AddRange(SampleProblems(samples[i], rules, $"Mẫu {i + 1}"));
        if (c.Count > 0) return c;
        double threshold = (double)rules.FaceMatchThreshold;
        for (int i = 0; i < samples.Count; i++)
        for (int j = i + 1; j < samples.Count; j++)
        {
            double s = Similarity(samples[i].Descriptor, samples[j].Descriptor);
            if (s < threshold) c.Add($"Mẫu {i + 1} và mẫu {j + 1} không giống nhau (độ giống {Pct(s)}); có thể hai người khác nhau hoặc ánh sáng thay đổi.");
        }
        foreach (var o in others)
        {
            double best = samples.Max(s => Best(s.Descriptor, o.Templates));
            if (best >= threshold) c.Add($"Khuôn mặt này giống mẫu đã đăng ký của {o.Name} (độ giống {Pct(best)}). Mỗi người chỉ đăng ký một lần cho chính mình.");
        }
        return c;
    }

    /// <summary>So một lần chấm (SPEC 3.20-06): mẫu hợp lệ và độ giống cao nhất từ FaceMatchThreshold.</summary>
    public static FaceCheck Check(FaceSample? probe, IReadOnlyList<double[]> templates, CinemaRules rules)
    {
        var reasons = SampleProblems(probe, rules, "Lần chấm này");
        double score = probe == null || probe.Descriptor.Length != DescriptorLength ? 0 : Best(probe.Descriptor, templates);
        if (reasons.Count == 0 && score < (double)rules.FaceMatchThreshold) reasons.Add($"Khuôn mặt chưa khớp với mẫu đã đăng ký (độ giống {Pct(score)}).");
        return new FaceCheck(reasons.Count == 0, score, reasons);
    }

    /// <summary>
    /// Số lần không khớp liên tiếp gần nhất nằm trong FaceAttemptWindowMinutes phút, tính ngược từ lần mới nhất đến khi gặp một lượt khác
    /// không khớp hoặc ra ngoài khoảng (SPEC 3.20-07).
    /// </summary>
    public static int RecentFailures(IEnumerable<FaceAttempt> attempts, DateTime now, CinemaRules rules)
    {
        var since = now.AddMinutes(-rules.FaceAttemptWindowMinutes);
        int n = 0;
        foreach (var a in attempts.OrderByDescending(a => a.At))
        {
            if (a.At < since || a.Result != FacePunchResult.NotMatched) break;
            n++;
        }
        return n;
    }

    /// <summary>Số lần còn được so; 0 là phải gửi quản lý duyệt.</summary>
    public static int AttemptsLeft(IEnumerable<FaceAttempt> attempts, DateTime now, CinemaRules rules) =>
        Math.Max(0, rules.FaceMaxAttempts - RecentFailures(attempts, now, rules));

    /// <summary>Chiều của lượt chấm: đang không có lượt mở thì vào ca, có thì ra ca.</summary>
    public static string Direction(bool hasOpenAttendance) => hasOpenAttendance ? FacePunchDirection.Out : FacePunchDirection.In;

    /// <summary>Đọc vector từ JSON mảng số; sai định dạng thì null.</summary>
    public static double[]? ParseDescriptor(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<double[]>(json); }
        catch (JsonException) { return null; }
    }

    /// <summary>Mẫu đăng ký gửi lên: JSON mảng {descriptor, antiSpoof, liveness}.</summary>
    public sealed record SampleDto(double[]? Descriptor, decimal AntiSpoof, decimal Liveness);

    public static List<FaceSample>? ParseSamples(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var list = JsonSerializer.Deserialize<List<SampleDto>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return list?.Select(d => new FaceSample(d.Descriptor ?? Array.Empty<double>(), d.AntiSpoof, d.Liveness)).ToList();
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Đọc ảnh nhỏ dạng data URL JPEG (data:image/jpeg;base64,…): đúng chữ ký JPEG FF D8 FF, không quá FacePhotoMaxKb KB.
    /// Trả về ảnh hoặc lỗi để báo theo ô photo.
    /// </summary>
    public static (byte[]? Photo, string? Error) ParsePhoto(string? dataUrl, CinemaRules rules)
    {
        const string prefix = "data:image/jpeg;base64,";
        if (string.IsNullOrEmpty(dataUrl) || !dataUrl.StartsWith(prefix, StringComparison.Ordinal)) return (null, "Thiếu ảnh chụp lúc chấm công, bạn làm lại.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(dataUrl[prefix.Length..]); }
        catch (FormatException) { return (null, "Ảnh chụp không đọc được, bạn làm lại."); }
        if (bytes.Length < 3 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF) return (null, "Ảnh chụp không phải JPEG, bạn làm lại.");
        if (bytes.Length > rules.FacePhotoMaxKb * 1024) return (null, $"Ảnh chụp lớn hơn {rules.FacePhotoMaxKb} KB.");
        return (bytes, null);
    }

    /// <summary>Tên máy chấm công 2–60 ký tự.</summary>
    public static string? KioskNameError(string? name)
    {
        int n = (name ?? string.Empty).Trim().Length;
        return n < MinKioskName || n > MaxKioskName ? $"Tên máy từ {MinKioskName} đến {MaxKioskName} ký tự." : null;
    }

    /// <summary>Lý do 5–300 ký tự (từ chối lượt chờ duyệt, xóa mẫu).</summary>
    public static string? NoteError(string? note)
    {
        int n = (note ?? string.Empty).Trim().Length;
        return n < MinNote || n > MaxNote ? $"Bạn ghi lý do ({MinNote}–{MaxNote} ký tự)." : null;
    }

    /// <summary>Mã băm SHA-256 (hex chữ thường) của mã thiết bị; cơ sở dữ liệu chỉ lưu giá trị này (SPEC 3.20-01).</summary>
    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>Mã thiết bị mới: 32 byte ngẫu nhiên dạng base64url.</summary>
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Hồ sơ lao động gần nhất đã hiệu lực (ngày hiệu lực không sau hôm nay) có ngày kết thúc trước hôm nay thì coi như đã chấm dứt hợp đồng
    /// (SPEC 3.20-11). Không có hồ sơ thì không suy ra gì.
    /// </summary>
    public static bool ContractEnded(IEnumerable<(DateTime EffectiveDate, DateTime? EndDate)> versions, DateTime today)
    {
        var current = versions.Where(v => v.EffectiveDate.Date <= today.Date).OrderByDescending(v => v.EffectiveDate).FirstOrDefault();
        return current.EffectiveDate != default && current.EndDate is DateTime end && end.Date < today.Date;
    }

    /// <summary>Phần trăm cho người đọc, ví dụ 0,62 → "62%".</summary>
    public static string Pct(double v) => $"{Math.Round(v * 100):0}%";
    public static string Pct(decimal v) => Pct((double)v);
}
