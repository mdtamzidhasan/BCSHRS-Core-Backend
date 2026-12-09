-- Step 2 (desktop admin password): reset requests of admins (legacy Membership.dbo.aspnet_Users_Password_Reset_Admin) now live in BCSHRS_idp.
-- Idempotent. Run:  sqlcmd -S localhost -d BCSHRS_idp -E -C -I -i sql/09_admin_password_reset.sql
SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.AdminPasswordResetRequests', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AdminPasswordResetRequests
    (
        Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AdminPasswordResetRequests PRIMARY KEY,
        UserName    nvarchar(50)     NOT NULL,
        SessionId   uniqueidentifier NOT NULL,
        RequestDate datetime2(3)     NOT NULL CONSTRAINT DF_AdminPasswordResetRequests_Date DEFAULT SYSUTCDATETIME(),
        IsUsed      bit              NOT NULL CONSTRAINT DF_AdminPasswordResetRequests_Used DEFAULT 0
    );
    CREATE UNIQUE INDEX UX_AdminPasswordResetRequests_SessionId ON dbo.AdminPasswordResetRequests (SessionId);
    PRINT 'AdminPasswordResetRequests created';
END
ELSE PRINT 'AdminPasswordResetRequests already exists';
