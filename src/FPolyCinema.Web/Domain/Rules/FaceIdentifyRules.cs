using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Mẫu đã đăng ký của một người trong danh sách so 1:N.</summary>
public sealed record FaceCandidate(int UserId, IReadOnlyList<double[]> Templates);

/// <summary>Kết quả nhận diện không chọn tên: người nhận ra (null là không nhận ra), độ giống cao nhất, độ giống người thứ hai, lý do.</summary>
public sealed record FaceIdentification(int? UserId, double Best, double Second, List<string> Reasons);

/// <summary>
/// Nhận diện không cần chọn tên (SPEC 3.25-07): so với mọi người đã đăng ký của rạp có đồng ý bản mới. Nhận ra khi mẫu hợp lệ (chống giả mạo,
/// sự sống đạt ngưỡng), độ giống cao nhất từ FaceMatchThreshold và hơn người giống thứ hai ít nhất FaceIdentifyMargin. Logic thuần, có unit test.
/// </summary>
public static class FaceIdentifyRules
{
    public static FaceIdentification Identify(FaceSample? probe, IEnumerable<FaceCandidate> gallery, CinemaRules rules)
    {
        var reasons = FaceRules.SampleProblems(probe, rules, "Lần chấm này");
        if (reasons.Count > 0) return new FaceIdentification(null, 0, 0, reasons);
        var scores = gallery.Select(c => (c.UserId, Score: FaceRules.Best(probe!.Descriptor, c.Templates))).OrderByDescending(x => x.Score).ToList();
        if (scores.Count == 0) return new FaceIdentification(null, 0, 0, new() { "Rạp chưa có ai đăng ký khuôn mặt theo nội dung đồng ý mới." });
        var (best, second) = (scores[0], scores.Count > 1 ? scores[1].Score : 0);
        if (best.Score < (double)rules.FaceMatchThreshold)
            reasons.Add($"Không giống mẫu đã đăng ký nào đủ mức (giống nhất {FaceRules.Pct(best.Score)}).");
        else if (best.Score - second < (double)rules.FaceIdentifyMargin)
            reasons.Add($"Giống hai người gần như nhau ({FaceRules.Pct(best.Score)} và {FaceRules.Pct(second)}), máy không đoán.");
        return new FaceIdentification(reasons.Count == 0 ? best.UserId : null, best.Score, second, reasons);
    }
}
