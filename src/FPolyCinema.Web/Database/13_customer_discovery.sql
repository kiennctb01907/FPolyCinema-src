/*
  FPolyCinema – 13_customer_discovery.sql (bổ sung 09/12/2026, Phase 9, SPEC 3.23, SPEC 4.4, S6-60..67)
  Khám phá cho khách: tọa độ và ảnh rạp (Cinemas.City, District, Latitude, Longitude, ImageUrl), tâm tỉnh/thành (Cities),
  nghệ sĩ và đoàn làm phim (People, MoviePeople), câu giới thiệu, ảnh ngang, ngày chiếu sớm của phim
  (Movies.Tagline, BackdropUrl, EarlyShowDate), ảnh và mô tả loại ghế (SeatTypeInfos), lịch sử trò chuyện với trợ lý
  (AgentConversations, AgentMessages) và đánh giá câu trả lời (AgentFeedback).
  File riêng để CSDL đã tạo từ trước cũng nhận thay đổi (DbInitializer chạy mỗi file một lần, ghi vào SchemaVersions).
*/

-- Rạp: tỉnh/thành, quận/huyện, tọa độ, ảnh (SPEC 3.23-01)
IF COL_LENGTH(N'dbo.Cinemas', N'City') IS NULL
    ALTER TABLE Cinemas ADD City NVARCHAR(100) NULL, District NVARCHAR(100) NULL,
        Latitude DECIMAL(9,6) NULL, Longitude DECIMAL(9,6) NULL, ImageUrl NVARCHAR(300) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Cinemas_Coordinates')
    ALTER TABLE Cinemas ADD CONSTRAINT CK_Cinemas_Coordinates CHECK (
        (Latitude IS NULL AND Longitude IS NULL)
        OR (Latitude IS NOT NULL AND Longitude IS NOT NULL AND Latitude BETWEEN -90 AND 90 AND Longitude BETWEEN -180 AND 180));
GO

-- City bắt buộc với rạp đang hoạt động (SPEC 3.23-01). WITH NOCHECK: CSDL cũ nâng cấp không bị chặn bởi các dòng có sẵn; dòng thêm hoặc sửa từ nay đều được kiểm.
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Cinemas_ActiveCity')
    ALTER TABLE Cinemas WITH NOCHECK ADD CONSTRAINT CK_Cinemas_ActiveCity CHECK (Active = 0 OR (City IS NOT NULL AND LEN(LTRIM(RTRIM(City))) > 0));
GO

-- Phim: câu giới thiệu ngắn, ảnh ngang, ngày chiếu sớm trước ngày khởi chiếu (SPEC 3.23-20)
IF COL_LENGTH(N'dbo.Movies', N'Tagline') IS NULL
    ALTER TABLE Movies ADD Tagline NVARCHAR(150) NULL, BackdropUrl NVARCHAR(300) NULL, EarlyShowDate DATE NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Movies_EarlyShowDate')
    ALTER TABLE Movies ADD CONSTRAINT CK_Movies_EarlyShowDate CHECK (EarlyShowDate IS NULL OR EarlyShowDate < ReleaseDate);
GO

IF OBJECT_ID(N'dbo.Cities', N'U') IS NULL
BEGIN
    CREATE TABLE Cities (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Cities PRIMARY KEY,
        Name NVARCHAR(100) NOT NULL CONSTRAINT UQ_Cities_Name UNIQUE,
        Latitude DECIMAL(9,6) NOT NULL CONSTRAINT CK_Cities_Latitude CHECK (Latitude BETWEEN -90 AND 90),
        Longitude DECIMAL(9,6) NOT NULL CONSTRAINT CK_Cities_Longitude CHECK (Longitude BETWEEN -180 AND 180),
        DisplayOrder INT NOT NULL CONSTRAINT DF_Cities_DisplayOrder DEFAULT 0
    );
END
GO

IF OBJECT_ID(N'dbo.People', N'U') IS NULL
BEGIN
    CREATE TABLE People (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_People PRIMARY KEY,
        Name NVARCHAR(100) NOT NULL,
        RealName NVARCHAR(150) NULL,
        Slug VARCHAR(120) NOT NULL CONSTRAINT UQ_People_Slug UNIQUE,
        BirthDate DATE NULL,
        Hometown NVARCHAR(150) NULL,
        Gender VARCHAR(10) NULL CONSTRAINT CK_People_Gender CHECK (Gender IN ('MALE', 'FEMALE', 'OTHER')),
        Region VARCHAR(20) NOT NULL CONSTRAINT CK_People_Region CHECK (Region IN ('VIETNAM', 'INTERNATIONAL')),
        PhotoUrl NVARCHAR(300) NULL,
        Bio NVARCHAR(4000) NULL,
        Active BIT NOT NULL CONSTRAINT DF_People_Active DEFAULT 1,
        CreatedAt DATETIME2(0) NOT NULL
    );
END
GO

IF OBJECT_ID(N'dbo.MoviePeople', N'U') IS NULL
BEGIN
    CREATE TABLE MoviePeople (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_MoviePeople PRIMARY KEY,
        MovieId INT NOT NULL CONSTRAINT FK_MoviePeople_Movies REFERENCES Movies(Id),
        PersonId INT NOT NULL CONSTRAINT FK_MoviePeople_People REFERENCES People(Id),
        Role VARCHAR(10) NOT NULL CONSTRAINT CK_MoviePeople_Role CHECK (Role IN ('DIRECTOR', 'ACTOR')),
        CharacterName NVARCHAR(100) NULL,
        DisplayOrder INT NOT NULL CONSTRAINT DF_MoviePeople_DisplayOrder DEFAULT 0,
        CONSTRAINT UQ_MoviePeople_MoviePersonRole UNIQUE (MovieId, PersonId, Role),
        -- Tên nhân vật chỉ dành cho diễn viên (SPEC 3.23-13)
        CONSTRAINT CK_MoviePeople_Character CHECK (Role = 'ACTOR' OR CharacterName IS NULL)
    );
    CREATE INDEX IX_MoviePeople_Person ON MoviePeople (PersonId);
END
GO

IF OBJECT_ID(N'dbo.SeatTypeInfos', N'U') IS NULL
BEGIN
    CREATE TABLE SeatTypeInfos (
        SeatType VARCHAR(20) NOT NULL CONSTRAINT PK_SeatTypeInfos PRIMARY KEY
            CONSTRAINT CK_SeatTypeInfos_SeatType CHECK (SeatType IN ('STANDARD', 'VIP', 'SWEETBOX', 'WHEELCHAIR')),
        Title NVARCHAR(100) NOT NULL,
        Description NVARCHAR(500) NOT NULL,
        ImageUrl NVARCHAR(300) NULL
    );
END
GO

IF OBJECT_ID(N'dbo.AgentConversations', N'U') IS NULL
BEGIN
    CREATE TABLE AgentConversations (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AgentConversations PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_AgentConversations_Users REFERENCES Users(Id),
        Title NVARCHAR(60) NOT NULL,
        CreatedAt DATETIME2(0) NOT NULL,
        UpdatedAt DATETIME2(0) NOT NULL
    );
    CREATE INDEX IX_AgentConversations_User ON AgentConversations (UserId, UpdatedAt);
END
GO

IF OBJECT_ID(N'dbo.AgentMessages', N'U') IS NULL
BEGIN
    CREATE TABLE AgentMessages (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AgentMessages PRIMARY KEY,
        ConversationId INT NOT NULL CONSTRAINT FK_AgentMessages_Conversations REFERENCES AgentConversations(Id) ON DELETE CASCADE,
        Sender VARCHAR(10) NOT NULL CONSTRAINT CK_AgentMessages_Sender CHECK (Sender IN ('USER', 'ASSISTANT')),
        Content NVARCHAR(2000) NOT NULL,
        BlocksJson NVARCHAR(MAX) NULL,
        Engine VARCHAR(20) NULL,
        CreatedAt DATETIME2(0) NOT NULL
    );
    CREATE INDEX IX_AgentMessages_Conversation ON AgentMessages (ConversationId, Id);
END
GO

IF OBJECT_ID(N'dbo.AgentFeedback', N'U') IS NULL
BEGIN
    CREATE TABLE AgentFeedback (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AgentFeedback PRIMARY KEY,
        SessionKey VARCHAR(64) NOT NULL,
        -- Không có khóa ngoại: cuộc trò chuyện có thể bị xóa sau khi khách đánh giá (S6-67)
        ConversationId INT NULL,
        MessageIndex INT NOT NULL CONSTRAINT CK_AgentFeedback_MessageIndex CHECK (MessageIndex >= 0),
        Helpful BIT NOT NULL,
        Engine VARCHAR(20) NULL,
        CreatedAt DATETIME2(0) NOT NULL,
        CONSTRAINT UQ_AgentFeedback_SessionMessage UNIQUE (SessionKey, MessageIndex)
    );
    CREATE INDEX IX_AgentFeedback_CreatedAt ON AgentFeedback (CreatedAt);
END
GO
