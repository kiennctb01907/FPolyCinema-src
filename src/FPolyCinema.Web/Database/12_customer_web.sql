/*
  FPolyCinema – 12_customer_web.sql (bổ sung 07/12/2026, SPEC 3.22, S6-01, S6-27, S6-58, S6-59)
  Web khách mở rộng: thời điểm khách đồng ý điều khoản và chính sách dữ liệu khi đăng ký (Users.TermsAcceptedAt),
  voucher quà sinh nhật (Vouchers.Source thêm BIRTHDAY, bảng BirthdayGifts), đánh giá phim của khách đã xem (MovieReviews).
  File riêng để CSDL đã tạo từ trước cũng nhận thay đổi (DbInitializer chạy mỗi file một lần, ghi vào SchemaVersions).
*/

IF COL_LENGTH(N'dbo.Users', N'TermsAcceptedAt') IS NULL
    ALTER TABLE Users ADD TermsAcceptedAt DATETIME2(0) NULL;
GO

-- CSDL tạo trước ngày 07/12/2026 có CHECK nguồn voucher chưa gồm BIRTHDAY: tạo lại CHECK (CSDL mới đã có sẵn trong 01_schema.sql)
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Vouchers_Source' AND definition NOT LIKE N'%BIRTHDAY%')
BEGIN
    ALTER TABLE Vouchers DROP CONSTRAINT CK_Vouchers_Source;
    ALTER TABLE Vouchers ADD CONSTRAINT CK_Vouchers_Source CHECK (Source IN ('PROMO', 'COMPENSATION', 'CORPORATE', 'BIRTHDAY'));
END
GO

IF OBJECT_ID(N'dbo.MovieReviews', N'U') IS NULL
BEGIN
    CREATE TABLE MovieReviews (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_MovieReviews PRIMARY KEY,
        MovieId INT NOT NULL CONSTRAINT FK_MovieReviews_Movies REFERENCES Movies(Id),
        UserId INT NOT NULL CONSTRAINT FK_MovieReviews_Users REFERENCES Users(Id),
        Rating INT NOT NULL CONSTRAINT CK_MovieReviews_Rating CHECK (Rating BETWEEN 1 AND 5),
        Content NVARCHAR(1000) NULL,
        CreatedAt DATETIME2(0) NOT NULL,
        UpdatedAt DATETIME2(0) NULL,
        HiddenBy INT NULL CONSTRAINT FK_MovieReviews_HiddenBy REFERENCES Users(Id),
        HiddenAt DATETIME2(0) NULL,
        HiddenReason NVARCHAR(300) NULL,
        CONSTRAINT UQ_MovieReviews_UserMovie UNIQUE (UserId, MovieId),
        -- Ẩn thì phải đủ người, lúc và lý do; hiện lại thì xóa cả ba
        CONSTRAINT CK_MovieReviews_Hidden CHECK ((HiddenAt IS NULL AND HiddenBy IS NULL AND HiddenReason IS NULL)
            OR (HiddenAt IS NOT NULL AND HiddenBy IS NOT NULL AND HiddenReason IS NOT NULL))
    );
    CREATE INDEX IX_MovieReviews_Movie ON MovieReviews (MovieId, CreatedAt);
END
GO

IF OBJECT_ID(N'dbo.BirthdayGifts', N'U') IS NULL
BEGIN
    CREATE TABLE BirthdayGifts (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_BirthdayGifts PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_BirthdayGifts_Users REFERENCES Users(Id),
        Year INT NOT NULL CONSTRAINT CK_BirthdayGifts_Year CHECK (Year BETWEEN 2000 AND 2100),
        VoucherId INT NOT NULL CONSTRAINT FK_BirthdayGifts_Vouchers REFERENCES Vouchers(Id),
        Tier VARCHAR(10) NOT NULL CONSTRAINT CK_BirthdayGifts_Tier CHECK (Tier IN ('MEMBER', 'VIP', 'VVIP')),
        IssuedAt DATETIME2(0) NOT NULL,
        -- Mỗi khách tối đa một quà mỗi năm, kể cả khi dịch vụ nền chạy song song (SPEC 3.22-09, 3.22-11)
        CONSTRAINT UQ_BirthdayGifts_UserYear UNIQUE (UserId, Year)
    );
END
GO
