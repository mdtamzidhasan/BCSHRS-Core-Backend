/* =====================================================================================================================
   07_desktop_admin_support.sql  -  run after 02 (idempotent, local BCSHRS_idp only; sqlcmd -I or QUOTED_IDENTIFIER ON)

   The admin (desktop user) login keeps using HRPack TT_USERS as the legacy did: desktop users are NOT copied into AspNetUsers.
   Only the two tables that hold the login session need to know a desktop user, so they get nullable "desktop" columns:
     OtpChallenges  : UserId NULL + DesktopUser (TT_USERS.usr) + DesktopCompany (company code of the login)
     RefreshTokens  : the same
   Exactly one of UserId / DesktopUser is set (CK_*_Subject).
   ===================================================================================================================== */
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
USE BCSHRS_idp;
GO

-- OtpChallenges ------------------------------------------------------------------------------------------------------
IF COL_LENGTH('dbo.OtpChallenges', 'DesktopUser') IS NULL
BEGIN
    ALTER TABLE dbo.OtpChallenges ALTER COLUMN UserId uniqueidentifier NULL;
    ALTER TABLE dbo.OtpChallenges ADD DesktopUser nvarchar(50) NULL, DesktopCompany varchar(50) NULL;
END
GO
IF OBJECT_ID('dbo.CK_OtpChallenges_Subject') IS NULL
    ALTER TABLE dbo.OtpChallenges ADD CONSTRAINT CK_OtpChallenges_Subject
        CHECK ((UserId IS NOT NULL AND DesktopUser IS NULL) OR (UserId IS NULL AND DesktopUser IS NOT NULL));
GO

-- RefreshTokens ------------------------------------------------------------------------------------------------------
IF COL_LENGTH('dbo.RefreshTokens', 'DesktopUser') IS NULL
BEGIN
    ALTER TABLE dbo.RefreshTokens ALTER COLUMN UserId uniqueidentifier NULL;
    ALTER TABLE dbo.RefreshTokens ADD DesktopUser nvarchar(50) NULL, DesktopCompany varchar(50) NULL;
END
GO
IF OBJECT_ID('dbo.CK_RefreshTokens_Subject') IS NULL
    ALTER TABLE dbo.RefreshTokens ADD CONSTRAINT CK_RefreshTokens_Subject
        CHECK ((UserId IS NOT NULL AND DesktopUser IS NULL) OR (UserId IS NULL AND DesktopUser IS NOT NULL));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_RefreshTokens_DesktopUser' AND object_id = OBJECT_ID('dbo.RefreshTokens'))
    CREATE INDEX IX_RefreshTokens_DesktopUser ON dbo.RefreshTokens (DesktopUser) WHERE DesktopUser IS NOT NULL;
GO

SELECT 'OtpChallenges' AS tbl, COUNT(*) AS rows_ FROM dbo.OtpChallenges
UNION ALL SELECT 'RefreshTokens', COUNT(*) FROM dbo.RefreshTokens;
GO
