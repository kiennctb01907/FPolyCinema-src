/*
  FPolyCinema – 03_movie_reminders.sql (bổ sung 27/11/2026, SPEC S6-36, 3.15-11)
  Khách bấm "Nhắc tôi" ở phim sắp chiếu; khi phim có suất mở bán online, dịch vụ nền gửi thông báo một lần (NotifiedAt).
  File riêng để CSDL đã tạo từ trước cũng nhận bảng mới (DbInitializer chạy mỗi file một lần, ghi vào SchemaVersions).
*/

IF OBJECT_ID(N'dbo.MovieReminders', N'U') IS NULL
BEGIN
    CREATE TABLE MovieReminders (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_MovieReminders PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_MovieReminders_Users REFERENCES Users(Id),
        MovieId INT NOT NULL CONSTRAINT FK_MovieReminders_Movies REFERENCES Movies(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        NotifiedAt DATETIME2(0) NULL,
        CONSTRAINT UQ_MovieReminders_UserMovie UNIQUE (UserId, MovieId)
    );
    CREATE INDEX IX_MovieReminders_Pending ON MovieReminders (MovieId) WHERE NotifiedAt IS NULL;
END
GO
