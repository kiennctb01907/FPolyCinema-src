namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Hình chữ nhật trên lưới ghế (chỉ số hàng, cột tính từ 1, gồm cả hai đầu).</summary>
public sealed record SeatRect(int RowFrom, int RowTo, int ColFrom, int ColTo);

/// <summary>
/// Vùng trung tâm của phòng (SPEC 3.23-31): hình chữ nhật bao các ghế có BaseViewScore từ ngưỡng trở lên
/// (hàng nhỏ nhất tới lớn nhất, cột nhỏ nhất tới lớn nhất của các ghế đó). Không có ghế nào đạt thì null. Logic thuần, có unit test.
/// </summary>
public static class CenterZone
{
    public static SeatRect? Compute(IEnumerable<(int Row, int Col, int Score)> seats, int minScore)
    {
        var good = seats.Where(s => s.Score >= minScore).ToList();
        if (good.Count == 0) return null;
        return new SeatRect(good.Min(s => s.Row), good.Max(s => s.Row), good.Min(s => s.Col), good.Max(s => s.Col));
    }
}
