/*
  FPolyCinema – 06_staff_and_checklists.sql (bổ sung 02/12/2026, SPEC 3.17, S6-42..46)
  Lịch làm việc, chấm công, danh mục và kết quả kiểm tra mở rạp, đóng rạp.
  File riêng để CSDL đã tạo từ trước cũng nhận bảng mới (DbInitializer chạy mỗi file một lần). Không nạp danh mục mẫu vào CSDL đang dùng:
  rạp chưa có danh mục thì không bị chặn cho khách vào phòng (SPEC 3.17-14).
*/

IF OBJECT_ID(N'dbo.WorkShifts', N'U') IS NULL
BEGIN
    CREATE TABLE WorkShifts (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_WorkShifts PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_WorkShifts_Cinemas REFERENCES Cinemas(Id),
        UserId INT NOT NULL CONSTRAINT FK_WorkShifts_Users REFERENCES Users(Id),
        Position VARCHAR(20) NOT NULL CONSTRAINT CK_WorkShifts_Position CHECK (Position IN ('BOX_OFFICE', 'CONCESSION', 'GATE', 'SUPERVISOR')),
        StartAt DATETIME2(0) NOT NULL,
        EndAt DATETIME2(0) NOT NULL,
        Note NVARCHAR(200) NULL,
        CreatedBy INT NOT NULL CONSTRAINT FK_WorkShifts_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        CONSTRAINT CK_WorkShifts_Range CHECK (EndAt > StartAt)
    );
    CREATE INDEX IX_WorkShifts_UserStart ON WorkShifts (UserId, StartAt);
    CREATE INDEX IX_WorkShifts_CinemaStart ON WorkShifts (CinemaId, StartAt);
END
GO

IF OBJECT_ID(N'dbo.Attendances', N'U') IS NULL
BEGIN
    CREATE TABLE Attendances (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Attendances PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_Attendances_Users REFERENCES Users(Id),
        CinemaId INT NOT NULL CONSTRAINT FK_Attendances_Cinemas REFERENCES Cinemas(Id),
        WorkShiftId INT NULL CONSTRAINT FK_Attendances_WorkShifts REFERENCES WorkShifts(Id),
        ClockInAt DATETIME2(0) NOT NULL,
        ClockOutAt DATETIME2(0) NULL,
        Source VARCHAR(10) NOT NULL CONSTRAINT CK_Attendances_Source CHECK (Source IN ('SELF', 'MANUAL')),
        AdjustedInAt DATETIME2(0) NULL,
        AdjustedOutAt DATETIME2(0) NULL,
        AdjustReason NVARCHAR(300) NULL,
        AdjustedBy INT NULL CONSTRAINT FK_Attendances_AdjustedBy REFERENCES Users(Id),
        AdjustedAt DATETIME2(0) NULL
    );
    CREATE INDEX IX_Attendances_CinemaIn ON Attendances (CinemaId, ClockInAt);
    -- Mỗi người tối đa một lượt đang mở (chưa ra ca và chưa được quản lý điền giờ ra)
    CREATE UNIQUE INDEX UX_Attendances_OpenUser ON Attendances (UserId) WHERE ClockOutAt IS NULL AND AdjustedOutAt IS NULL;
END
GO

IF OBJECT_ID(N'dbo.ChecklistItems', N'U') IS NULL
BEGIN
    CREATE TABLE ChecklistItems (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ChecklistItems PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_ChecklistItems_Cinemas REFERENCES Cinemas(Id),
        Kind VARCHAR(10) NOT NULL CONSTRAINT CK_ChecklistItems_Kind CHECK (Kind IN ('OPENING', 'CLOSING')),
        Area VARCHAR(20) NOT NULL CONSTRAINT CK_ChecklistItems_Area CHECK (Area IN ('SAFETY', 'AUDITORIUM', 'CONCESSION', 'BOX_OFFICE', 'HYGIENE')),
        Name NVARCHAR(200) NOT NULL,
        Scope VARCHAR(20) NOT NULL CONSTRAINT CK_ChecklistItems_Scope CHECK (Scope IN ('CINEMA', 'AUDITORIUM')),
        Required BIT NOT NULL,
        MinValue DECIMAL(9,2) NULL,
        MaxValue DECIMAL(9,2) NULL,
        Unit NVARCHAR(20) NULL,
        SortOrder INT NOT NULL CONSTRAINT DF_ChecklistItems_SortOrder DEFAULT 0,
        Active BIT NOT NULL CONSTRAINT DF_ChecklistItems_Active DEFAULT 1,
        CONSTRAINT CK_ChecklistItems_Range CHECK (MinValue IS NULL OR MaxValue IS NULL OR MaxValue >= MinValue)
    );
    CREATE INDEX IX_ChecklistItems_Cinema ON ChecklistItems (CinemaId, Kind);
END
GO

IF OBJECT_ID(N'dbo.ChecklistRuns', N'U') IS NULL
BEGIN
    CREATE TABLE ChecklistRuns (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ChecklistRuns PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_ChecklistRuns_Cinemas REFERENCES Cinemas(Id),
        Kind VARCHAR(10) NOT NULL CONSTRAINT CK_ChecklistRuns_Kind CHECK (Kind IN ('OPENING', 'CLOSING')),
        BusinessDate DATE NOT NULL,
        StartedBy INT NOT NULL CONSTRAINT FK_ChecklistRuns_StartedBy REFERENCES Users(Id),
        StartedAt DATETIME2(0) NOT NULL,
        CompletedBy INT NULL CONSTRAINT FK_ChecklistRuns_CompletedBy REFERENCES Users(Id),
        CompletedAt DATETIME2(0) NULL,
        Note NVARCHAR(500) NULL,
        CONSTRAINT UQ_ChecklistRuns_CinemaKindDate UNIQUE (CinemaId, Kind, BusinessDate)
    );
END
GO

IF OBJECT_ID(N'dbo.ChecklistResults', N'U') IS NULL
BEGIN
    CREATE TABLE ChecklistResults (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ChecklistResults PRIMARY KEY,
        RunId INT NOT NULL CONSTRAINT FK_ChecklistResults_ChecklistRuns REFERENCES ChecklistRuns(Id),
        ItemId INT NOT NULL CONSTRAINT FK_ChecklistResults_ChecklistItems REFERENCES ChecklistItems(Id),
        AuditoriumId INT NULL CONSTRAINT FK_ChecklistResults_Auditoriums REFERENCES Auditoriums(Id),
        Passed BIT NOT NULL,
        Value DECIMAL(9,2) NULL,
        Note NVARCHAR(300) NULL,
        RecordedBy INT NOT NULL CONSTRAINT FK_ChecklistResults_RecordedBy REFERENCES Users(Id),
        RecordedAt DATETIME2(0) NOT NULL
    );
    CREATE INDEX IX_ChecklistResults_Run ON ChecklistResults (RunId, ItemId, AuditoriumId, Id);
END
GO
