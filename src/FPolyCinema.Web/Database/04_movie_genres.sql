/*
  FPolyCinema – 04_movie_genres.sql (bổ sung 29/11/2026, SPEC S6-37, 3.15-14..16)
  Thể loại phim do quản lý rạp thêm, sửa, xóa. Movies.Genres lưu danh sách Code cách nhau dấu phẩy (CONTRACTS C3-03).
  File riêng để CSDL đã tạo từ trước cũng nhận bảng mới và 11 thể loại gốc (DbInitializer chạy mỗi file một lần).
*/

IF OBJECT_ID(N'dbo.MovieGenres', N'U') IS NULL
BEGIN
    CREATE TABLE MovieGenres (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_MovieGenres PRIMARY KEY,
        Code VARCHAR(30) NOT NULL CONSTRAINT UQ_MovieGenres_Code UNIQUE,
        Name NVARCHAR(100) NOT NULL CONSTRAINT UQ_MovieGenres_Name UNIQUE,
        Description NVARCHAR(300) NULL,
        Active BIT NOT NULL CONSTRAINT DF_MovieGenres_Active DEFAULT 1
    );
END
GO

INSERT INTO MovieGenres (Code, Name, Description)
SELECT v.Code, v.Name, v.Description
FROM (VALUES
    ('ACTION', N'Hành động', N'Phim nhiều cảnh rượt đuổi, chiến đấu, nhịp nhanh.'),
    ('ADVENTURE', N'Phiêu lưu', N'Hành trình khám phá vùng đất hoặc thử thách mới.'),
    ('ANIMATION', N'Hoạt hình', N'Phim hoạt hình 2D, 3D cho nhiều lứa tuổi.'),
    ('COMEDY', N'Hài', N'Phim hài hước, giải trí nhẹ nhàng.'),
    ('DRAMA', N'Tâm lý', N'Phim khai thác chiều sâu nhân vật và cảm xúc.'),
    ('FAMILY', N'Gia đình', N'Phim phù hợp để cả nhà cùng xem.'),
    ('HORROR', N'Kinh dị', N'Phim tạo cảm giác sợ hãi, căng thẳng.'),
    ('ROMANCE', N'Tình cảm', N'Phim về tình yêu và các mối quan hệ.'),
    ('SCIFI', N'Khoa học viễn tưởng', N'Phim về công nghệ, không gian, tương lai.'),
    ('THRILLER', N'Giật gân', N'Phim ly kỳ, hồi hộp, nhiều nút thắt.'),
    ('DOCUMENTARY', N'Tài liệu', N'Phim ghi lại người thật, việc thật.')
) AS v (Code, Name, Description)
WHERE NOT EXISTS (SELECT 1 FROM MovieGenres g WHERE g.Code = v.Code);
GO
