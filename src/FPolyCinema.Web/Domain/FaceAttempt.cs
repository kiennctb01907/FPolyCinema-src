namespace FPolyCinema.Web.Domain;

/// <summary>Một lần thử chấm công khuôn mặt trước đó của cùng người: thời điểm và kết quả (C3-54). DAL đọc, FaceRules.RecentFailures đếm.</summary>
public sealed record FaceAttempt(DateTime At, string Result);
