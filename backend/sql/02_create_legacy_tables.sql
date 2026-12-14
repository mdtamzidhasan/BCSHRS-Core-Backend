/* =====================================================================================
   BCSHRS_idp : STEP 2  -  tables that keep their LEGACY names and columns (copied "same to same" from Membership)
   Run with:  sqlcmd -S <server> -d BCSHRS_idp -E -C -b -I -i 02_create_legacy_tables.sql
   (11 legacy-named tables: the 9 below + aspnet_Users_Password_Reset + aspnet_Users_Password_Reset_Admin)
   - Idempotent (every table is guarded by IF OBJECT_ID(...) IS NULL).
   - Names and column names are exactly the Membership ones, so the legacy stored procedures (step 3) and the legacy
     C# DAL (UserDB / RoleDB / WebMenuDB / WebEventDB) work unchanged.
   - Differences from Membership (on purpose):
       * foreign keys point to the Identity tables: AspNetRoles(Id) instead of aspnet_Roles(RoleId), AspNetUsers(Id) instead of aspnet_Users(UserId)
       * PasswordLog -> AspNetUsers is ON DELETE CASCADE (deleting an Identity user removes its password history)
       * IDENTITY seeds/increments, ConcurrencyId (timestamp) and nullability are as in Membership
   ===================================================================================== */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.CompanyProfile') IS NULL
BEGIN
    CREATE TABLE dbo.CompanyProfile (
        id            int IDENTITY(1,1) NOT NULL,
        company_code  varchar(50)  NULL,
        cname         varchar(150) NULL,
        type          varchar(50)  NULL,
        module        nvarchar(50) NULL,
        ConcurrencyId timestamp    NOT NULL,
        CONSTRAINT PK_CompanyProfile PRIMARY KEY (id)
    );
END
GO

IF OBJECT_ID(N'dbo.tbl_WebMenu') IS NULL
BEGIN
    CREATE TABLE dbo.tbl_WebMenu (
        MenuId        int IDENTITY(1,1) NOT NULL,
        MenuName      nvarchar(150) NULL,
        MenuLocation  nvarchar(150) NULL,
        ParentId      int           NOT NULL,
        ConcurrencyId timestamp     NULL,
        Module        nvarchar(50)  NULL,
        CONSTRAINT PK_tbl_WebMenu PRIMARY KEY (MenuId)
    );
END
GO

IF OBJECT_ID(N'dbo.WebEvents') IS NULL
BEGIN
    CREATE TABLE dbo.WebEvents (
        WebEventId    int IDENTITY(1,1) NOT NULL,
        FormName      nvarchar(200) NULL,
        ActionName    nvarchar(150) NULL,
        Description   nvarchar(500) NULL,
        ConcurrencyId timestamp     NULL,
        Module        nvarchar(50)  NULL,
        CONSTRAINT PK_RoleEvents PRIMARY KEY (WebEventId)
    );
END
GO

IF OBJECT_ID(N'dbo.tbl_RoleWebMenu') IS NULL
BEGIN
    CREATE TABLE dbo.tbl_RoleWebMenu (
        Id            int IDENTITY(1,1) NOT NULL,
        RoleId        uniqueidentifier NULL,
        MenuId        int              NULL,
        Active        bit              NULL,
        CanCreate     bit              NULL,
        CanUpdate     bit              NULL,
        CanDelete     bit              NULL,
        ConcurrencyId timestamp        NULL,
        CONSTRAINT PK_tbl_RoleWebMenu PRIMARY KEY (Id)   -- no foreign keys, exactly as in Membership (deleting a menu leaves its role rows, as before)
    );
END
GO

IF OBJECT_ID(N'dbo.RoleWebEvents') IS NULL
BEGIN
    CREATE TABLE dbo.RoleWebEvents (
        RoleWebEventId int IDENTITY(1,1) NOT NULL,
        RoleId         uniqueidentifier NOT NULL,
        WebEventId     int              NOT NULL,
        ConcurrencyId  timestamp        NULL,
        CanCreate      bit              NULL,
        CanUpdate      bit              NULL,
        CanRead        bit              NULL,
        CanDelete      bit              NULL,
        Module         nchar(10)        NOT NULL,
        CONSTRAINT PK_RoleWebEvents PRIMARY KEY (RoleWebEventId),
        CONSTRAINT FK_RoleWebEvents_AspNetRoles FOREIGN KEY (RoleId) REFERENCES dbo.AspNetRoles (Id),
        CONSTRAINT FK_RoleWebEvents_WebEvents FOREIGN KEY (WebEventId) REFERENCES dbo.WebEvents (WebEventId)
    );
END
GO

IF OBJECT_ID(N'dbo.UserInRoles') IS NULL
BEGIN
    CREATE TABLE dbo.UserInRoles (
        RoleId           uniqueidentifier NULL,
        UserName         nvarchar(50)     NULL,
        Domain           nvarchar(50)     NULL,
        Module           nvarchar(50)     NULL,
        CompanyProfileId int              NULL,
        UserRoleId       int IDENTITY(1,1) NOT NULL,
        ConcurrencyId    timestamp        NULL,
        CONSTRAINT PK_UserInRoles PRIMARY KEY (UserRoleId),
        CONSTRAINT uc_Person UNIQUE (UserName, RoleId, CompanyProfileId),
        CONSTRAINT FK_UserInRoles_AspNetRoles FOREIGN KEY (RoleId) REFERENCES dbo.AspNetRoles (Id),
        CONSTRAINT FK_UserInRoles_CompanyProfile FOREIGN KEY (CompanyProfileId) REFERENCES dbo.CompanyProfile (id)
    );
END
GO

IF OBJECT_ID(N'dbo.PasswordLog') IS NULL
BEGIN
    CREATE TABLE dbo.PasswordLog (
        Id            int IDENTITY(1,1) NOT NULL,
        UserId        uniqueidentifier NULL,
        Password      nvarchar(128)    NULL,
        PasswordSalt  nvarchar(128)    NULL,
        ChangeDate    datetime         NULL,
        ConcurrencyId timestamp        NULL,
        CONSTRAINT PK_PasswordLog PRIMARY KEY (Id),
        CONSTRAINT FK_PasswordLog_AspNetUsers FOREIGN KEY (UserId) REFERENCES dbo.AspNetUsers (Id) ON DELETE CASCADE
    );
    CREATE INDEX IX_PasswordLog_UserId ON dbo.PasswordLog (UserId);
END
GO

IF OBJECT_ID(N'dbo.InvalidCredentialsLog') IS NULL   -- failed-login log (190k rows in Membership)
BEGIN
    CREATE TABLE dbo.InvalidCredentialsLog (
        InvalidCredentialsLogID int IDENTITY(1,1) NOT NULL,
        UserName        nvarchar(256) NOT NULL,
        Password        nvarchar(128) NULL,
        IsApproved      bit           NULL,
        IsLockedOut     bit           NULL,
        IPAddress       varchar(15)   NULL,
        LoginAttemptDate datetime     NOT NULL CONSTRAINT DF_InvalidCredentialsLog_LoginAttemptDate DEFAULT (GETDATE()),
        CONSTRAINT PK_InvalidCredentialsLog PRIMARY KEY (InvalidCredentialsLogID)
    );
    CREATE INDEX IX_InvalidCredentialsLog_UserName ON dbo.InvalidCredentialsLog (UserName);
END
GO

IF OBJECT_ID(N'dbo.UserRemarks') IS NULL
BEGIN
    CREATE TABLE dbo.UserRemarks (
        id            int IDENTITY(1,1) NOT NULL,
        employee_id   nvarchar(50)  NULL,
        company_code  nvarchar(50)  NULL,
        employee_name nvarchar(200) NULL,
        email         nvarchar(100) NULL,
        phone_number  nvarchar(11)  NULL,
        remarks       nvarchar(500) NULL,
        concurrency_id timestamp    NULL,
        CONSTRAINT PK_UserRemarks PRIMARY KEY (id)
    );
END
GO

IF OBJECT_ID(N'dbo.aspnet_Users_Password_Reset') IS NULL         -- forgot-password / expired-password requests of the member login (13,691 rows)
BEGIN                                                            -- SessionId = the id in the reset link (Account/ResetPassword.aspx?ID=...); valid 30 minutes, once
    CREATE TABLE dbo.aspnet_Users_Password_Reset (
        id              int IDENTITY(1,1) NOT NULL,
        ApplicationId   uniqueidentifier NOT NULL,
        UserId          uniqueidentifier NOT NULL,                -- AspNetUsers.Id (legacy fallback: the SessionId itself when the user was not found)
        SessionId       uniqueidentifier NOT NULL,
        ResetRequetDate datetime         NOT NULL,
        IsUsed          bit              NOT NULL,
        concurrency_id  timestamp        NOT NULL,
        CONSTRAINT PK_aspnet_Users_Password_Reset PRIMARY KEY (id)
    );
    CREATE INDEX IX_aspnet_Users_Password_Reset_SessionId ON dbo.aspnet_Users_Password_Reset (SessionId);
END
GO

IF OBJECT_ID(N'dbo.aspnet_Users_Password_Reset_Admin') IS NULL   -- admin password-reset requests (180 rows). Kept so that HRPack.dbo.User_UpdateNewPassword
BEGIN                                                            -- can keep its "IsUsed = 1" statement, only pointing at this database instead of Membership
    CREATE TABLE dbo.aspnet_Users_Password_Reset_Admin (
        id              int IDENTITY(1,1) NOT NULL,
        ApplicationId   uniqueidentifier NOT NULL,
        UserId          nvarchar(50)     NOT NULL,
        SessionId       uniqueidentifier NOT NULL,
        ResetRequetDate datetime         NOT NULL,
        IsUsed          bit              NOT NULL,
        concurrency_id  timestamp        NOT NULL,
        CONSTRAINT PK_aspnet_Users_Password_Reset_admin PRIMARY KEY (id)
    );
    CREATE INDEX IX_aspnet_Users_Password_Reset_Admin_SessionId ON dbo.aspnet_Users_Password_Reset_Admin (SessionId);
END
GO


/* ---------------------------------------------------------------------------------------------------------------
   Support for the login / token / OTP code of the API (new tables, not legacy ones)
   --------------------------------------------------------------------------------------------------------------- */
IF COL_LENGTH('dbo.AspNetUsers', 'FailedPasswordAttemptWindowStart') IS NULL   -- legacy aspnet_Membership.FailedPasswordAttemptWindowStart: start of the sliding 20-minute lock window
    ALTER TABLE dbo.AspNetUsers ADD FailedPasswordAttemptWindowStart datetime2 NULL;
GO

IF OBJECT_ID(N'dbo.RefreshTokens') IS NULL
BEGIN
    CREATE TABLE dbo.RefreshTokens (
        Id           uniqueidentifier NOT NULL CONSTRAINT DF_RefreshTokens_Id DEFAULT (NEWSEQUENTIALID()),
        UserId       uniqueidentifier NOT NULL,
        FamilyId     uniqueidentifier NOT NULL,          -- all tokens produced by rotation of one login share it (reuse of an old one revokes the family)
        TokenHash    char(64)         NOT NULL,          -- SHA-256 (hex) of the token; the token itself is never stored
        CreatedAt    datetime2        NOT NULL,          -- UTC
        ExpiresAt    datetime2        NOT NULL,          -- UTC
        RevokedAt    datetime2        NULL,
        ReplacedById uniqueidentifier NULL,
        CreatedByIp  varchar(45)      NULL,
        CONSTRAINT PK_RefreshTokens PRIMARY KEY (Id),
        CONSTRAINT FK_RefreshTokens_AspNetUsers FOREIGN KEY (UserId) REFERENCES dbo.AspNetUsers (Id) ON DELETE CASCADE
    );
    CREATE UNIQUE INDEX IX_RefreshTokens_TokenHash ON dbo.RefreshTokens (TokenHash);
    CREATE INDEX IX_RefreshTokens_UserId ON dbo.RefreshTokens (UserId);
END
GO

IF OBJECT_ID(N'dbo.OtpChallenges') IS NULL
BEGIN
    CREATE TABLE dbo.OtpChallenges (
        Id             uniqueidentifier NOT NULL,        -- the id handed to the client (random GUID)
        UserId         uniqueidentifier NOT NULL,
        Purpose        varchar(10)      NOT NULL,        -- 'login' | 'forgot'
        Channel        varchar(10)      NULL,            -- 'Email' | 'Mobile' (set when a code is sent)
        CodeHash       char(64)         NULL,            -- SHA-256 (hex) of the current code; never the code
        CreatedAt      datetime2        NOT NULL,        -- UTC
        ExpiresAt      datetime2        NOT NULL,        -- UTC
        SendCount      int              NOT NULL CONSTRAINT DF_OtpChallenges_SendCount DEFAULT (0),
        FailedAttempts int              NOT NULL CONSTRAINT DF_OtpChallenges_Failed DEFAULT (0),
        ConsumedAt     datetime2        NULL,            -- set when the code was verified (one use)
        CONSTRAINT PK_OtpChallenges PRIMARY KEY (Id),
        CONSTRAINT FK_OtpChallenges_AspNetUsers FOREIGN KEY (UserId) REFERENCES dbo.AspNetUsers (Id) ON DELETE CASCADE
    );
    CREATE INDEX IX_OtpChallenges_UserId ON dbo.OtpChallenges (UserId);
END
GO

IF OBJECT_ID(N'dbo.MigrationLog') IS NULL           -- bookkeeping of the Membership -> BCSHRS_idp copy (not a legacy table)
BEGIN
    CREATE TABLE dbo.MigrationLog (
        Id           int IDENTITY(1,1) NOT NULL,
        RunAt        datetime2     NOT NULL CONSTRAINT DF_MigrationLog_RunAt DEFAULT (SYSUTCDATETIME()),
        Step         nvarchar(100) NOT NULL,
        RowsAffected int           NULL,
        Note         nvarchar(400) NULL,
        CONSTRAINT PK_MigrationLog PRIMARY KEY (Id)
    );
END
GO

SELECT 'legacy-named tables ready' AS Result, COUNT(*) AS TablesInDatabase FROM sys.tables;
GO
