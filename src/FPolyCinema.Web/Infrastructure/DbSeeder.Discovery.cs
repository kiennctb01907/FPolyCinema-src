using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

// Dữ liệu mẫu Phase 9 – khám phá cho khách (SPEC 3.23-12, 3.23-19, 3.23-20, 3.23-32, S8.9-01).
// Chạy sau mọi bước khác: rạp mới chỉ có phòng, ghế, bảng giá, kho bắp nước, KDM và suất chiếu từ hôm nay (không có nhân viên, ca, hóa đơn),
// nên các bước cũ vẫn chạy đúng với hai rạp ban đầu và test cũ không đổi.
public sealed partial class DbSeeder
{
    /// <summary>Ảnh SVG của Phase 9: chân dung nghệ sĩ, ảnh rạp, ảnh loại ghế, ảnh ngang phim, poster phim sắp chiếu.</summary>
    private void WriteDiscoveryArt(string dir, DateTime today)
    {
        for (int i = 0; i < DiscoveryCatalog.People.Length; i++)
            WriteIfChanged(Path.Combine(dir, $"person-{i + 1:D2}.svg"), SvgArtGenerator.Portrait(DiscoveryCatalog.People[i].Name));
        var names = SeedCatalog.Cinemas.Select(c => (c.Name, (string?)null)).ToList();
        for (int i = 0; i < names.Count; i++) names[i] = (names[i].Name, DiscoveryCatalog.ExistingCinemaPlaces[i].City);
        names.AddRange(DiscoveryCatalog.Cinemas.Select(c => (c.Name, (string?)c.City)));
        for (int i = 0; i < names.Count; i++)
            WriteIfChanged(Path.Combine(dir, $"cinema-{i + 1:D2}.svg"), SvgArtGenerator.CinemaImage(names[i].Name, names[i].Item2));
        foreach (var (type, title, _) in DiscoveryCatalog.SeatTypes)
            WriteIfChanged(Path.Combine(dir, $"seat-{type.ToLowerInvariant()}.svg"), SvgArtGenerator.SeatTypeImage(type, title));
        for (int i = 0; i < SeedCatalog.Movies.Length; i++)
            WriteIfChanged(Path.Combine(dir, $"backdrop-{i + 1:D2}.svg"), SvgArtGenerator.Backdrop(SeedCatalog.Movies[i].Title, SeedCatalog.Movies[i].Genres));
        for (int i = 0; i < DiscoveryCatalog.Upcoming.Length; i++)
        {
            var u = DiscoveryCatalog.Upcoming[i];
            WriteIfChanged(Path.Combine(dir, $"poster-upcoming-{i + 1:D2}.svg"), SvgArtGenerator.Poster(u.Title, u.Genres, today.AddDays(u.ReleaseOffsetDays).Year, u.AgeRating));
        }
    }

    private void SeedDiscovery(SqlConnection conn, SqlTransaction tx)
    {
        foreach (var (i, c) in DiscoveryCatalog.Cities.Select((c, i) => (i, c)))
            CityDAL.Insert(new City { Name = c.Name, Latitude = c.Lat, Longitude = c.Lng, DisplayOrder = i + 1 }, conn, tx);

        // Hai rạp cũ: giữ tên và Id, thêm tỉnh/thành, tọa độ, ảnh
        for (int c = 0; c < _cinemaIds.Count; c++)
        {
            var cinema = CinemaDAL.GetById(_cinemaIds[c], conn, tx)!;
            var place = DiscoveryCatalog.ExistingCinemaPlaces[c];
            cinema.City = place.City;
            cinema.District = place.District;
            cinema.Latitude = place.Lat;
            cinema.Longitude = place.Lng;
            cinema.ImageUrl = DiscoveryCatalog.CinemaImagePath(c);
            CinemaDAL.Update(cinema, conn, tx);
        }

        var newIds = SeedNewCinemas(conn, tx);
        SeedNewCinemaShowtimes(newIds, conn, tx);
        var upcomingIds = SeedUpcomingMovies(newIds, conn, tx);
        SeedMovieExtras(conn, tx);
        SeedPeople(upcomingIds, conn, tx);

        foreach (var (type, title, description) in DiscoveryCatalog.SeatTypes)
            SeatTypeInfoDAL.Insert(new SeatTypeInfo { SeatType = type, Title = title, Description = description, ImageUrl = DiscoveryCatalog.SeatTypeImagePath(type) }, conn, tx);
    }

    /// <summary>Rạp mới: thông tin, bảng giá, kho bắp nước và định mức, 3 phòng và ghế như SPEC 8.1-11, KDM cho mọi phim. Trả về Id theo thứ tự.</summary>
    private List<int> SeedNewCinemas(SqlConnection conn, SqlTransaction tx)
    {
        var ids = new List<int>();
        int pairBase = Convert.ToInt32(DBUtil.ExecuteScalar("SELECT ISNULL(MAX(PairGroupId), 0) FROM Seats", null, conn, tx));
        for (int n = 0; n < DiscoveryCatalog.Cinemas.Length; n++)
        {
            var spec = DiscoveryCatalog.Cinemas[n];
            int cinemaId = CinemaDAL.Insert(new Cinema
            {
                Name = spec.Name, Address = spec.Address, Phone = spec.Phone, Active = true, City = spec.City, District = spec.District,
                Latitude = spec.Lat, Longitude = spec.Lng, ImageUrl = DiscoveryCatalog.CinemaImagePath(_cinemaIds.Count + n),
            }, conn, tx);
            ids.Add(cinemaId);

            foreach (var (type, key, amount) in SeedCatalog.PricingFor(1))
                PricingRuleDAL.Insert(new PricingRule { CinemaId = cinemaId, RuleType = type, RuleKey = key, Amount = amount }, conn, tx);

            var materialIds = new Dictionary<string, int>();
            foreach (var m in SeedCatalog.Materials)
            {
                materialIds[m.Name] = RawMaterialDAL.Insert(new RawMaterial
                {
                    CinemaId = cinemaId, Name = m.Name, Unit = m.Unit, ActualStock = m.Stock * 1.2m, ReservedStock = 0, MinThreshold = m.MinThreshold, Active = true,
                }, conn, tx);
            }
            foreach (var d in _drinks)
                foreach (var (material, qty) in d.Spec.Recipe)
                    ProductRecipeDAL.Insert(new ProductRecipe { DrinkId = d.Id, RawMaterialId = materialIds[material], Quantity = qty }, conn, tx);

            for (int a = 0; a < SeedCatalog.Auditoriums.Length; a++)
            {
                var room = SeedCatalog.Auditoriums[a];
                var aud = new Auditorium
                {
                    CinemaId = cinemaId, Name = room.Name, Format = room.Format, TotalRows = room.Rows, TotalCols = room.Cols,
                    IdealRowRatio = SeatScoring.DefaultIdealRowRatio, Active = true,
                };
                int audId = AuditoriumDAL.Insert(aud, conn, tx);
                int maxPair = 0;
                foreach (var p in SeatLayoutPlanner.Plan(room, _rules.HouseSeatsPerAuditorium, aud.IdealRowRatio))
                {
                    if (p.PairIndex is int pj) maxPair = Math.Max(maxPair, pj);
                    SeatDAL.Insert(new Seat
                    {
                        AuditoriumId = audId, RowIndex = p.Row, ColIndex = p.Col, Label = p.Label, SeatType = p.SeatType,
                        PairGroupId = p.PairIndex is int pi ? pairBase + pi : null, IsHouseSeat = p.IsHouseSeat, IsMaintenance = p.IsMaintenance, BaseViewScore = p.BaseViewScore,
                    }, conn, tx);
                }
                pairBase += maxPair;
            }

            for (int i = 0; i < _movieIds.Count; i++)
            {
                KdmLicenseDAL.Insert(new KdmLicense
                {
                    MovieId = _movieIds[i], CinemaId = cinemaId, ValidFrom = _releaseDates[i].AddDays(-1),
                    ValidUntil = _today.AddDays(FutureDays + 40).AddHours(23).AddMinutes(59), Note = "KDM nhận từ nhà phát hành",
                }, conn, tx);
            }
        }
        return ids;
    }

    /// <summary>Suất chiếu của rạp mới từ hôm nay tới hết FutureDays, lập bằng cùng SchedulePlanner như hai rạp cũ.</summary>
    private void SeedNewCinemaShowtimes(List<int> cinemaIds, SqlConnection conn, SqlTransaction tx)
    {
        var dates = Enumerable.Range(0, FutureDays + 1).Select(d => _today.AddDays(d)).ToList();
        var movies = SeedCatalog.Movies.Select((m, i) => new PlanMovie(i, m.DurationMinutes, m.AgeRating, m.LanguageFormats,
            _releaseDates[i], m.IsVietnamese, true, m.Genres.Contains(Genre.Animation))).ToList();
        var kdms = new List<PlanKdm>();
        for (int c = 0; c < cinemaIds.Count; c++)
            for (int i = 0; i < _movieIds.Count; i++)
                kdms.Add(new PlanKdm(i, c, _releaseDates[i].AddDays(-1), _today.AddDays(FutureDays + 40).AddHours(23).AddMinutes(59)));
        var rooms = cinemaIds.Select(id => AuditoriumDAL.GetAll(conn, tx).Where(a => a.CinemaId == id).OrderBy(a => a.Name).Select(a => a.Id).ToList()).ToList();
        int count = 0;
        foreach (var p in SchedulePlanner.Plan(dates, cinemaIds.Count, SeedCatalog.Auditoriums.Length, movies, kdms, _rules).OrderBy(x => x.Times.StartTime))
        {
            int audId = rooms[p.CinemaIndex][p.AuditoriumIndex];
            int id = ShowtimeDAL.Insert(new Showtime
            {
                MovieId = _movieIds[p.MovieIndex], AuditoriumId = audId, StartTime = p.Times.StartTime, FeatureStartTime = p.Times.FeatureStartTime,
                EndTime = p.Times.EndTime, CleaningEndTime = p.Times.CleaningEndTime, LanguageFormat = p.LanguageFormat,
                OperationalStatus = p.Times.CleaningEndTime <= _now ? OperationalStatus.Completed : OperationalStatus.Scheduled,
                IsAiGenerated = false, IsPrivate = false, CreatedAt = Min(p.OperatingDate.AddDays(-7).AddHours(9), _now),
            }, conn, tx);
            ShowtimeSeatDAL.CreateForShowtime(id, audId, conn, tx);
            count++;
        }
        _logger.LogInformation("Đã tạo {Count} suất chiếu cho {Cinemas} rạp mới.", count, cinemaIds.Count);
    }

    /// <summary>Hai phim sắp chiếu; phim đầu có ngày chiếu sớm và hai suất chiếu sớm (rạp Hà Nội và Cầu Giấy) để thử đếm ngược (SPEC 3.23-23).</summary>
    private List<int> SeedUpcomingMovies(List<int> newCinemaIds, SqlConnection conn, SqlTransaction tx)
    {
        var distributorIds = DistributorDAL.GetAll(conn, tx).OrderBy(d => d.Id).Select(d => d.Id).ToList();
        var ids = new List<int>();
        for (int i = 0; i < DiscoveryCatalog.Upcoming.Length; i++)
        {
            var u = DiscoveryCatalog.Upcoming[i];
            var release = _today.AddDays(u.ReleaseOffsetDays);
            var movie = new Movie
            {
                Title = u.Title, OriginalTitle = u.OriginalTitle, Genres = CsvList.Join(u.Genres), DurationMinutes = u.DurationMinutes, AgeRating = u.AgeRating,
                ClassificationLicenseNo = $"{201 + i:D4}/{release.Year}/QĐ-ĐA", ContentWarnings = CsvList.Join(u.ContentWarnings), IsVietnameseFilm = u.IsVietnamese,
                LanguageFormats = CsvList.Join(u.LanguageFormats), ReleaseDate = release, DistributorId = distributorIds[u.DistributorIndex],
                MinimumTicketPrice = u.MinimumTicketPrice, IsBlockbuster = false, PosterUrl = DiscoveryCatalog.UpcomingPosterPath(i), TrailerUrl = DiscoveryCatalog.SampleTrailerUrl,
                Description = u.Description, Active = true, CreatedAt = Min(_today.AddDays(-5).AddHours(10), _now), Tagline = u.Tagline,
                EarlyShowDate = u.EarlyOffsetDays is int e ? _today.AddDays(e) : null,
            };
            int movieId = MovieDAL.Insert(movie, conn, tx);
            ids.Add(movieId);
            FilmRentalRuleDAL.Insert(new FilmRentalRule { MovieId = movieId, WeekNumber = 1, DistributorSharePercent = 55m }, conn, tx);
            if (movie.EarlyShowDate is not DateTime early) continue;

            var places = new[] { (_cinemaIds[0], new TimeSpan(19, 0, 0)), (newCinemaIds[0], new TimeSpan(19, 30, 0)) };
            foreach (var (cinemaId, at) in places)
            {
                KdmLicenseDAL.Insert(new KdmLicense { MovieId = movieId, CinemaId = cinemaId, ValidFrom = early.AddDays(-1), ValidUntil = release.AddDays(40).AddHours(23).AddMinutes(59), Note = "KDM suất chiếu sớm" }, conn, tx);
                var audId = AuditoriumDAL.GetAll(conn, tx).Where(a => a.CinemaId == cinemaId).OrderBy(a => a.Name).First().Id;
                var times = ShowtimeTimeCalculator.Compute(early.Add(at), movie.DurationMinutes, _rules);
                int stId = ShowtimeDAL.Insert(new Showtime
                {
                    MovieId = movieId, AuditoriumId = audId, StartTime = times.StartTime, FeatureStartTime = times.FeatureStartTime, EndTime = times.EndTime,
                    CleaningEndTime = times.CleaningEndTime, LanguageFormat = LanguageFormat.Original, OperationalStatus = OperationalStatus.Scheduled,
                    IsAiGenerated = false, IsPrivate = false, CreatedAt = _now,
                }, conn, tx);
                ShowtimeSeatDAL.CreateForShowtime(stId, audId, conn, tx);
            }
        }
        return ids;
    }

    /// <summary>Câu giới thiệu, ảnh ngang và trailer mẫu cho phim đã có (SPEC 3.23-20, 3.23-22).</summary>
    private void SeedMovieExtras(SqlConnection conn, SqlTransaction tx)
    {
        for (int i = 0; i < _movieIds.Count; i++)
        {
            var m = MovieDAL.GetById(_movieIds[i], conn, tx)!;
            m.Tagline = DiscoveryCatalog.Taglines[i];
            m.BackdropUrl = DiscoveryCatalog.BackdropPath(i);
            if (DiscoveryCatalog.MoviesWithTrailer.Contains(i)) m.TrailerUrl = DiscoveryCatalog.SampleTrailerUrl;
            MovieDAL.Update(m, conn, tx);
        }
    }

    /// <summary>Nghệ sĩ hư cấu và đoàn làm phim (SPEC 3.23-19); hai nghệ sĩ có sinh nhật trong tháng hiện tại.</summary>
    private void SeedPeople(List<int> upcomingIds, SqlConnection conn, SqlTransaction tx)
    {
        var personIds = new List<int>();
        for (int i = 0; i < DiscoveryCatalog.People.Length; i++)
        {
            var p = DiscoveryCatalog.People[i];
            int month = p.BirthdayThisMonth ? _today.Month : p.BirthMonth;
            int day = p.BirthdayThisMonth ? Math.Min(i == 1 ? 27 : 8, DateTime.DaysInMonth(p.BirthYear, month)) : p.BirthDay;
            personIds.Add(PersonDAL.Insert(new Person
            {
                Name = p.Name, RealName = p.RealName, Slug = PersonRules.Slugify(p.Name), BirthDate = new DateTime(p.BirthYear, month, day),
                Hometown = p.Hometown, Gender = p.Gender, Region = p.Region, PhotoUrl = DiscoveryCatalog.PersonPhotoPath(i), Bio = p.Bio,
                Active = p.Active, CreatedAt = Min(_today.AddDays(-HistoryDays).AddHours(9), _now),
            }, conn, tx));
        }
        foreach (var (key, cast) in DiscoveryCatalog.Cast)
        {
            int movieId = key >= 100 ? upcomingIds[key - 100] : _movieIds[key];
            int order = 0;
            foreach (var c in cast)
                MoviePersonDAL.Insert(new MoviePerson { MovieId = movieId, PersonId = personIds[c.Person], Role = c.Role, CharacterName = c.Character, DisplayOrder = order++ }, conn, tx);
        }
    }
}
