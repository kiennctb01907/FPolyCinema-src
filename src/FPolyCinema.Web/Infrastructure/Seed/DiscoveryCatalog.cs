using FPolyCinema.Web.Domain.Constants;

namespace FPolyCinema.Web.Infrastructure.Seed;

/// <summary>Rạp mẫu thêm ở Phase 9: tên, địa chỉ, điện thoại, tỉnh/thành, quận/huyện, tọa độ (null là rạp chưa có tọa độ).</summary>
public sealed record DiscoveryCinemaSpec(string Name, string Address, string Phone, string City, string District, decimal? Lat, decimal? Lng);

/// <summary>Nghệ sĩ mẫu (hư cấu). BirthdayThisMonth: ngày sinh đặt vào tháng hiện tại để thử khối "Sinh nhật tháng này".</summary>
public sealed record PersonSpec(string Name, string? RealName, string Gender, string Region, int BirthYear, int BirthMonth, int BirthDay,
    string Hometown, string Bio, bool BirthdayThisMonth = false, bool Active = true);

/// <summary>Một nghệ sĩ trong đoàn làm phim mẫu: chỉ số trong People, vai trò, tên nhân vật.</summary>
public sealed record CastSpec(int Person, string Role, string? Character = null);

/// <summary>Phim sắp chiếu mẫu thêm ở Phase 9: khởi chiếu sau hôm nay ReleaseOffsetDays ngày; EarlyOffsetDays là ngày chiếu sớm (null nếu không có).</summary>
public sealed record UpcomingMovieSpec(string Title, string? OriginalTitle, string[] Genres, int DurationMinutes, string AgeRating, string[] ContentWarnings,
    bool IsVietnamese, string[] LanguageFormats, int ReleaseOffsetDays, int? EarlyOffsetDays, int DistributorIndex, long MinimumTicketPrice,
    string Description, string Tagline);

/// <summary>
/// Dữ liệu mẫu tĩnh của Phase 9 (SPEC 3.23-12, 3.23-19, 3.23-20, 3.23-32). Rạp, nghệ sĩ, phim đều hư cấu; tọa độ rạp đặt gần các cơ sở
/// FPT Polytechnic ở tỉnh/thành đó (vị trí mô phỏng). Hai rạp cũ (SeedCatalog.Cinemas) giữ nguyên tên và Id, chỉ được bổ sung tỉnh/thành và tọa độ.
/// </summary>
public static class DiscoveryCatalog
{
    /// <summary>Tâm các tỉnh/thành; Hải Phòng chưa có rạp nên không hiện ở bộ chọn của trang rạp.</summary>
    public static readonly (string Name, decimal Lat, decimal Lng)[] Cities =
    {
        ("Hà Nội", 21.028500m, 105.854200m),
        ("TP. Hồ Chí Minh", 10.776900m, 106.700900m),
        ("Đà Nẵng", 16.054400m, 108.202200m),
        ("Cần Thơ", 10.045200m, 105.746900m),
        ("Hải Phòng", 20.844900m, 106.688100m),
    };

    /// <summary>Tỉnh/thành, quận/huyện, tọa độ của hai rạp cũ theo thứ tự SeedCatalog.Cinemas.</summary>
    public static readonly (string City, string District, decimal Lat, decimal Lng)[] ExistingCinemaPlaces =
    {
        ("Hà Nội", "Nam Từ Liêm", 21.038100m, 105.746800m),
        ("TP. Hồ Chí Minh", "Quận 12", 10.853100m, 106.628300m),
    };

    public static readonly DiscoveryCinemaSpec[] Cinemas =
    {
        new("FPoly Cinema Cầu Giấy", "Tầng 4, Trung tâm thương mại Dịch Vọng, Cầu Giấy, Hà Nội", "024 3888 1003", "Hà Nội", "Cầu Giấy", 21.036800m, 105.782600m),
        new("FPoly Cinema Gò Vấp", "Tầng 3, Tòa nhà FPoly Quang Trung, Gò Vấp, TP. Hồ Chí Minh", "028 3888 1004", "TP. Hồ Chí Minh", "Gò Vấp", 10.838700m, 106.665600m),
        new("FPoly Cinema Đà Nẵng", "Tầng 5, Tòa nhà FPoly Nguyễn Thị Thập, Liên Chiểu, Đà Nẵng", "0236 3888 1005", "Đà Nẵng", "Liên Chiểu", 16.060000m, 108.177000m),
        new("FPoly Cinema Cần Thơ", "Tầng 2, Tòa nhà FPoly Nguyễn Văn Cừ, Ninh Kiều, Cần Thơ", "0292 3888 1006", "Cần Thơ", "Ninh Kiều", 10.027900m, 105.757000m),
        // Rạp chưa có tọa độ: luôn xếp cuối, không có số km (SPEC 3.23-08)
        new("FPoly Cinema Thủ Đức", "Tầng 6, Trung tâm thương mại Võ Văn Ngân, Thủ Đức, TP. Hồ Chí Minh", "028 3888 1007", "TP. Hồ Chí Minh", "Thủ Đức", null, null),
    };

    public static readonly PersonSpec[] People =
    {
        new("Lục Thanh Vỹ", "Lục Thanh Vỹ", PersonGender.Male, PersonRegion.Vietnam, 1987, 4, 12, "Hà Nội",
            "Đạo diễn trưởng thành từ phim ngắn sinh viên, nổi bật với những câu chuyện gia đình ấm áp về miền quê Bắc Bộ. Anh thường quay ngoại cảnh dài ngày và chọn diễn viên nhí chưa từng đóng phim."),
        new("Kha Ngọc Diệp", "Kha Thị Ngọc Diệp", PersonGender.Female, PersonRegion.Vietnam, 1995, 1, 1, "Huế",
            "Nữ diễn viên tốt nghiệp sân khấu điện ảnh, được biết tới qua các vai cô gái miền Trung mạnh mẽ. Cô cũng tham gia lồng tiếng phim hoạt hình và dẫn chương trình truyền hình.", BirthdayThisMonth: true),
        new("Tôn Gia Khải", "Tôn Gia Khải", PersonGender.Male, PersonRegion.Vietnam, 1992, 8, 23, "TP. Hồ Chí Minh",
            "Diễn viên hành động từng là vận động viên võ thuật. Anh tự thực hiện phần lớn cảnh nguy hiểm và có kinh nghiệm làm chỉ đạo võ thuật cho nhiều dự án."),
        new("Âu Minh Thư", "Âu Minh Thư", PersonGender.Female, PersonRegion.Vietnam, 1998, 11, 5, "Đà Nẵng",
            "Gương mặt trẻ của dòng phim kinh dị và khoa học viễn tưởng Việt. Trước khi đóng phim, cô là người mẫu ảnh và diễn viên kịch nói."),
        new("Mạc Đình Phong", "Mạc Đình Phong", PersonGender.Male, PersonRegion.Vietnam, 1980, 6, 30, "Hải Phòng",
            "Đạo diễn chuyên thể loại kinh dị tâm lý, thích dựng không khí ngột ngạt trong những không gian hẹp của phố cũ."),
        new("Viên Bảo Châu", "Viên Bảo Châu", PersonGender.Female, PersonRegion.Vietnam, 1990, 3, 17, "Cần Thơ",
            "Nữ diễn viên miền Tây với lối diễn tự nhiên, từng đoạt giải diễn viên nữ chính ở một liên hoan phim sinh viên."),
        new("Thạch Quốc Duy", "Thạch Quốc Duy", PersonGender.Male, PersonRegion.Vietnam, 1996, 9, 2, "Nghệ An",
            "Diễn viên trẻ bước ra từ các web drama, được khán giả nhớ tới với vai chàng trai hiền lành nhưng gan dạ."),
        new("La Thùy Vân", "La Thị Thùy Vân", PersonGender.Female, PersonRegion.Vietnam, 2000, 2, 14, "Hà Nội",
            "Diễn viên nhí ngày nào nay đã trở thành gương mặt quen thuộc của phim gia đình."),
        new("Đàm Khánh Linh", "Đàm Khánh Linh", PersonGender.Female, PersonRegion.Vietnam, 1985, 10, 8, "Huế",
            "Nữ đạo diễn của các phim hành động và khoa học viễn tưởng quy mô lớn, nổi tiếng với cách dàn dựng cảnh cháy nổ chân thực."),
        new("Ninh Trọng Hiếu", "Ninh Trọng Hiếu", PersonGender.Male, PersonRegion.Vietnam, 1975, 5, 21, "Nam Định",
            "Nghệ sĩ gạo cội của sân khấu chèo, chuyển sang điện ảnh với các vai ông, vai cha giàu cảm xúc."),
        new("Hứa Thiên Ân", "Hứa Thiên Ân", PersonGender.Male, PersonRegion.Vietnam, 1999, 7, 7, "TP. Hồ Chí Minh",
            "Ca sĩ kiêm diễn viên, thường nhận các vai hài duyên dáng giúp cân bằng không khí của phim."),
        new("Quách Diệu Hương", "Quách Thị Diệu Hương", PersonGender.Female, PersonRegion.Vietnam, 1968, 12, 2, "Vũng Tàu",
            "Nữ nghệ sĩ kỳ cựu với hơn ba mươi năm đứng trên sân khấu cải lương và màn ảnh."),
        new("Elowen Marchetti", null, PersonGender.Female, PersonRegion.International, 1989, 6, 11, "Torino, Ý",
            "Nữ diễn viên người Ý được biết đến qua các phim tình cảm và giật gân châu Âu, đồng thời là giọng lồng tiếng quen thuộc."),
        new("Dorian Halvorsen", null, PersonGender.Male, PersonRegion.International, 1978, 2, 26, "Bergen, Na Uy",
            "Đạo diễn người Na Uy chuyên phim hành động và hoạt hình kỹ xảo, nổi tiếng với những cảnh rượt đuổi một cú máy."),
        new("Kaito Shirasagi", null, PersonGender.Male, PersonRegion.International, 1991, 1, 1, "Sapporo, Nhật Bản",
            "Diễn viên Nhật Bản xuất thân từ kịch nghệ, đa năng ở cả vai hành động lẫn tình cảm.", BirthdayThisMonth: true),
        new("Saanvi Raghunath", null, PersonGender.Female, PersonRegion.International, 1994, 8, 3, "Chennai, Ấn Độ",
            "Nữ diễn viên kiêm vũ công, từng tham gia nhiều phim hợp tác quốc tế."),
        new("Theo Blackwood", null, PersonGender.Male, PersonRegion.International, 1985, 4, 29, "Bristol, Anh",
            "Diễn viên người Anh với chất giọng trầm đặc trưng, thường được mời lồng tiếng nhân vật hoạt hình."),
        new("Ines Valcourt", null, PersonGender.Female, PersonRegion.International, 1997, 9, 19, "Lyon, Pháp",
            "Nữ diễn viên Pháp trẻ, được giới phê bình khen ngợi nhờ vai diễn trong phim tình cảm độc lập."),
        new("Mateo Sorrentino", null, PersonGender.Male, PersonRegion.International, 1983, 11, 15, "Napoli, Ý",
            "Đạo diễn người Ý theo đuổi nhiều thể loại, từ hoạt hình gia đình tới giật gân."),
        new("Yuna Haebaragi", null, PersonGender.Female, PersonRegion.International, 2001, 3, 3, "Busan, Hàn Quốc",
            "Nữ diễn viên trẻ người Hàn Quốc, bắt đầu sự nghiệp từ lồng tiếng phim hoạt hình."),
        new("Callum Ashgrove", null, PersonGender.Male, PersonRegion.International, 1972, 10, 30, "Dublin, Ireland",
            "Diễn viên kỳ cựu thường đảm nhận các vai thanh tra, sĩ quan và nhân vật phản diện có chiều sâu."),
        new("Freya Lindqvist", null, PersonGender.Female, PersonRegion.International, 1990, 7, 24, "Gothenburg, Thụy Điển",
            "Nữ diễn viên Thụy Điển nổi bật trong các phim khoa học viễn tưởng và phiêu lưu."),
        new("Bạch Tùng Lâm", null, PersonGender.Male, PersonRegion.Vietnam, 1993, 5, 5, "Hà Nam",
            "Diễn viên đã tạm ngừng hoạt động nghệ thuật.", Active: false),
    };

    /// <summary>Đoàn làm phim theo chỉ số phim trong SeedCatalog.Movies (phim nhãn C không có); khóa 100, 101 là hai phim sắp chiếu ở Upcoming.</summary>
    public static readonly Dictionary<int, CastSpec[]> Cast = new()
    {
        [0] = new[] { new CastSpec(0, PersonRole.Director), new(1, PersonRole.Actor, "Chị Hạ"), new(7, PersonRole.Actor, "Em Thu"), new(9, PersonRole.Actor, "Ông ngoại"), new(11, PersonRole.Actor, "Bà ngoại") },
        [1] = new[] { new CastSpec(4, PersonRole.Director), new(2, PersonRole.Actor, "Minh"), new(3, PersonRole.Actor, "Trang"), new(6, PersonRole.Actor, "Tùng"), new(10, PersonRole.Actor, "Bảo") },
        [2] = new[] { new CastSpec(8, PersonRole.Director), new(2, PersonRole.Actor, "Đội trưởng Hưng"), new(5, PersonRole.Actor, "Bác sĩ Ngân"), new(6, PersonRole.Actor, "Lính cứu hộ Sơn"), new(9, PersonRole.Actor, "Lái tàu Phúc"), new(1, PersonRole.Actor, "Phóng viên Hà") },
        [3] = new[] { new CastSpec(13, PersonRole.Director), new(16, PersonRole.Actor, "Mèo Orbit"), new(17, PersonRole.Actor, "Chỉ huy Nova"), new(21, PersonRole.Actor, "Robot Pip") },
        [4] = new[] { new CastSpec(18, PersonRole.Director), new(19, PersonRole.Actor, "Mây"), new(12, PersonRole.Actor, "Nữ hoàng Kẹo"), new(20, PersonRole.Actor, "Vua Chanh Chua") },
        [5] = new[] { new CastSpec(13, PersonRole.Director), new(16, PersonRole.Actor, "Jake Moreno"), new(14, PersonRole.Actor, "Ren Takeda"), new(15, PersonRole.Actor, "Asha Kapoor"), new(20, PersonRole.Actor, "Thanh tra Doyle") },
        [6] = new[] { new CastSpec(18, PersonRole.Director), new(17, PersonRole.Actor, "Claire"), new(14, PersonRole.Actor, "Haru"), new(12, PersonRole.Actor, "Lucia") },
        [7] = new[] { new CastSpec(13, PersonRole.Director), new(21, PersonRole.Actor, "Sigrid"), new(20, PersonRole.Actor, "Thuyền trưởng Rourke"), new(19, PersonRole.Actor, "Kỹ sư Mira"), new(16, PersonRole.Actor, "Elias"), new(15, PersonRole.Actor, "Bác sĩ Anaya"), new(14, PersonRole.Actor, "Hikaru") },
        [8] = new[] { new CastSpec(18, PersonRole.Director), new(20, PersonRole.Actor, "Thanh tra Quinn"), new(12, PersonRole.Actor, "Nora"), new(17, PersonRole.Actor, "Bà Delacroix") },
        [100] = new[] { new CastSpec(8, PersonRole.Director), new(3, PersonRole.Actor, "Phi công Lam"), new(10, PersonRole.Actor, "Kỹ sư Khang"), new(5, PersonRole.Actor, "Chỉ huy Ngọc") },
        [101] = new[] { new CastSpec(0, PersonRole.Director), new(11, PersonRole.Actor, "Bà Tư"), new(7, PersonRole.Actor, "Cháu Mai"), new(9, PersonRole.Actor, "Ông Sáu") },
    };

    /// <summary>Câu giới thiệu ngắn theo chỉ số phim trong SeedCatalog.Movies (SPEC 3.23-20).</summary>
    public static readonly string[] Taglines =
    {
        "Có những mùa hè đủ dài để giữ lại cả một tuổi thơ.",
        "Đừng bao giờ mở cánh cửa trên tầng gác số 9.",
        "Khi dòng sông nổi giận, họ là hy vọng cuối cùng.",
        "Một bước nhỏ cho mèo, một bước nhảy vọt cho cả phi hành đoàn.",
        "Ngọt ngào nhất là lòng dũng cảm.",
        "Mọi con đường đều dẫn tới vạch đích.",
        "Mỗi vì sao rơi là một lời hứa chưa nói thành lời.",
        "Phương Bắc không chờ đợi ai.",
        "Khi đèn tắt, sự thật mới bắt đầu.",
        "Thí nghiệm số 19 chưa bao giờ kết thúc.",
    };

    /// <summary>Trailer mẫu: phim mở Big Buck Bunny (Blender Foundation, CC BY 3.0) dùng làm trailer minh họa cho các phim hư cấu.</summary>
    public const string SampleTrailerUrl = "https://www.youtube.com/watch?v=aqz-KE-bpKQ";

    /// <summary>Chỉ số các phim mẫu có trailer YouTube để thử phát trong trang (SPEC 3.23-22).</summary>
    public static readonly int[] MoviesWithTrailer = { 2, 3, 5, 7 };

    public static readonly UpcomingMovieSpec[] Upcoming =
    {
        new("Hành Tinh Cuối Cùng", null, new[] { Genre.SciFi, Genre.Adventure }, 123, AgeRating.T13, new[] { ContentWarning.Violence },
            true, new[] { LanguageFormat.Original }, 12, 8, 1, 65_000,
            "Năm 2089, phi hành đoàn Việt Nam đầu tiên rời Trái Đất để tìm một hành tinh có thể sống được trước khi nguồn năng lượng cuối cùng cạn kiệt.",
            "Con đường về nhà dài 40 năm ánh sáng."),
        new("Bếp Nhỏ Của Bà", null, new[] { Genre.Family, Genre.Drama }, 96, AgeRating.P, new[] { ContentWarning.Theme },
            true, new[] { LanguageFormat.Original }, 20, null, 0, 55_000,
            "Cô cháu gái thành phố về quê sống cùng bà ngoại và học lại từng món ăn của gia đình trước khi căn bếp nhỏ bị giải tỏa.",
            "Có những hương vị chỉ tìm thấy ở nhà."),
    };

    /// <summary>Ảnh và mô tả bốn loại ghế (SPEC 3.23-32).</summary>
    public static readonly (string SeatType, string Title, string Description)[] SeatTypes =
    {
        (SeatType.Standard, "Ghế thường", "Ghế bọc nệm êm, tựa lưng cao, có chỗ để ly. Phù hợp cho mọi suất chiếu với mức giá tiết kiệm nhất."),
        (SeatType.Vip, "Ghế VIP", "Ghế rộng hơn, đệm dày, nằm ở khu vực giữa phòng có góc nhìn và âm thanh tốt nhất."),
        (SeatType.Sweetbox, "Ghế đôi Sweetbox", "Hai ghế liền không vách ngăn ở hàng cuối, dành cho cặp đôi; luôn bán theo cặp."),
        (SeatType.Wheelchair, "Chỗ cho xe lăn", "Khoảng trống rộng gần lối đi, có ghế gập cho người đi cùng; lối vào không có bậc thang."),
    };

    public static string PersonPhotoPath(int index) => $"/uploads/seed/person-{index + 1:D2}.svg";
    /// <summary>Ảnh rạp, ảnh ngang và poster phim sắp chiếu là ảnh thật (Unsplash License) trong photos/, nguồn ở photos/CREDITS.md; SVG cùng tên là bản dự phòng.</summary>
    public static string CinemaImagePath(int index) => $"/uploads/seed/photos/cinema-{index + 1:D2}.jpg";
    public static string SeatTypeImagePath(string seatType) => $"/uploads/seed/seat-{seatType.ToLowerInvariant()}.svg";
    public static string BackdropPath(int movieIndex) => $"/uploads/seed/photos/backdrop-{movieIndex + 1:D2}.jpg";
    public static string UpcomingPosterPath(int index) => $"/uploads/seed/photos/poster-upcoming-{index + 1:D2}.jpg";
}
