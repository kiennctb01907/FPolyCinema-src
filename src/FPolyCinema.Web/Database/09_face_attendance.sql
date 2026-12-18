/*
  FPolyCinema – 09_face_attendance.sql (bổ sung 05/12/2026, SPEC 3.20, S6-52..54)
  Chấm công bằng khuôn mặt: máy chấm công đã đăng ký, mẫu khuôn mặt đã mã hóa (Data Protection), mọi lần chấm tại máy
  và lượt chờ duyệt. Attendances.Source nhận thêm FACE. Mẫu khuôn mặt xóa thật khi rút lại đồng ý (Luật 91/2025 Điều 10, 25).
*/

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Attendances_Source'
           AND definition NOT LIKE N'%FACE%')
BEGIN
    ALTER TABLE Attendances DROP CONSTRAINT CK_Attendances_Source;
    ALTER TABLE Attendances ADD CONSTRAINT CK_Attendances_Source CHECK (Source IN ('SELF', 'MANUAL', 'FACE'));
END
GO

IF OBJECT_ID(N'dbo.AttendanceKiosks', N'U') IS NULL
BEGIN
    CREATE TABLE AttendanceKiosks (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AttendanceKiosks PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_AttendanceKiosks_Cinemas REFERENCES Cinemas(Id),
        Name NVARCHAR(60) NOT NULL,
        TokenHash CHAR(64) NOT NULL CONSTRAINT UX_AttendanceKiosks_TokenHash UNIQUE,
        CreatedBy INT NOT NULL CONSTRAINT FK_AttendanceKiosks_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        RevokedBy INT NULL CONSTRAINT FK_AttendanceKiosks_RevokedBy REFERENCES Users(Id),
        RevokedAt DATETIME2(0) NULL,
        LastSeenAt DATETIME2(0) NULL
    );
    CREATE INDEX IX_AttendanceKiosks_Cinema ON AttendanceKiosks (CinemaId);
END
GO

IF OBJECT_ID(N'dbo.FaceEnrollments', N'U') IS NULL
BEGIN
    CREATE TABLE FaceEnrollments (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_FaceEnrollments PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_FaceEnrollments_Users REFERENCES Users(Id) CONSTRAINT UX_FaceEnrollments_User UNIQUE,
        CinemaId INT NOT NULL CONSTRAINT FK_FaceEnrollments_Cinemas REFERENCES Cinemas(Id),
        KioskId INT NULL CONSTRAINT FK_FaceEnrollments_Kiosks REFERENCES AttendanceKiosks(Id),
        WitnessedBy INT NOT NULL CONSTRAINT FK_FaceEnrollments_WitnessedBy REFERENCES Users(Id),
        ConsentVersion VARCHAR(20) NOT NULL,
        ConsentedAt DATETIME2(0) NOT NULL,
        Templates VARBINARY(MAX) NOT NULL,
        TemplateCount INT NOT NULL CONSTRAINT CK_FaceEnrollments_TemplateCount CHECK (TemplateCount > 0),
        Model VARCHAR(40) NOT NULL,
        ReferencePhoto VARBINARY(MAX) NULL,
        CreatedAt DATETIME2(0) NOT NULL
    );
    CREATE INDEX IX_FaceEnrollments_Cinema ON FaceEnrollments (CinemaId);
END
GO

IF OBJECT_ID(N'dbo.FacePunches', N'U') IS NULL
BEGIN
    CREATE TABLE FacePunches (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_FacePunches PRIMARY KEY,
        KioskId INT NOT NULL CONSTRAINT FK_FacePunches_Kiosks REFERENCES AttendanceKiosks(Id),
        CinemaId INT NOT NULL CONSTRAINT FK_FacePunches_Cinemas REFERENCES Cinemas(Id),
        UserId INT NOT NULL CONSTRAINT FK_FacePunches_Users REFERENCES Users(Id),
        AttemptAt DATETIME2(0) NOT NULL,
        Direction VARCHAR(3) NULL CONSTRAINT CK_FacePunches_Direction CHECK (Direction IN ('IN', 'OUT')),
        Result VARCHAR(12) NOT NULL CONSTRAINT CK_FacePunches_Result CHECK (Result IN ('MATCHED', 'NOT_MATCHED', 'PENDING', 'APPROVED', 'REJECTED')),
        Score DECIMAL(5,4) NULL,
        AntiSpoof DECIMAL(5,4) NULL,
        Liveness DECIMAL(5,4) NULL,
        AttendanceId INT NULL CONSTRAINT FK_FacePunches_Attendances REFERENCES Attendances(Id),
        Photo VARBINARY(MAX) NULL,
        PhotoPurgedAt DATETIME2(0) NULL,
        DecidedBy INT NULL CONSTRAINT FK_FacePunches_DecidedBy REFERENCES Users(Id),
        DecidedAt DATETIME2(0) NULL,
        DecisionNote NVARCHAR(300) NULL -- lượt đạt, chờ duyệt, đã duyệt luôn có chiều: FaceAttendanceService gán khi ghi
    );
    CREATE INDEX IX_FacePunches_CinemaAttempt ON FacePunches (CinemaId, AttemptAt);
    CREATE INDEX IX_FacePunches_UserAttempt ON FacePunches (UserId, AttemptAt);
    -- Mỗi người tối đa một lượt chờ duyệt (SPEC 3.20-07)
    CREATE UNIQUE INDEX UX_FacePunches_PendingUser ON FacePunches (UserId) WHERE Result = 'PENDING';
END
GO
