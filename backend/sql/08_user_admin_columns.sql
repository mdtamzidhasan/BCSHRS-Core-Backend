/* =====================================================================================================================
   08_user_admin_columns.sql  -  run after 04 (idempotent, local BCSHRS_idp only; sqlcmd -I -v SRC="Membership")

   The legacy admin user pages show and edit two Membership fields that the first migration did not carry over:
     AspNetUsers.Comment           <- aspnet_Membership.Comment   (edit_user.aspx: Comment box; 73 users have one)
     AspNetUsers.LastActivityDate  <- aspnet_Users.LastActivityDate (user grids: "Last Activity Date")
   SRC = the source Membership database (a local copy, e.g. Membership_test). The UPDATE only fills rows that are still empty.
   ===================================================================================================================== */
:setvar SRC "Membership"
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
USE BCSHRS_idp;
GO

IF COL_LENGTH('dbo.AspNetUsers', 'Comment') IS NULL
    ALTER TABLE dbo.AspNetUsers ADD Comment nvarchar(max) NULL;
IF COL_LENGTH('dbo.AspNetUsers', 'LastActivityDate') IS NULL
    ALTER TABLE dbo.AspNetUsers ADD LastActivityDate datetime NULL;
GO

UPDATE u
SET    u.Comment          = NULLIF(CAST(m.Comment AS nvarchar(max)), N''),
       u.LastActivityDate = au.LastActivityDate
FROM   dbo.AspNetUsers u
JOIN   [$(SRC)].dbo.aspnet_Membership m  ON m.UserId  = u.Id
JOIN   [$(SRC)].dbo.aspnet_Users      au ON au.UserId = u.Id
WHERE  u.Comment IS NULL AND u.LastActivityDate IS NULL;
GO

SELECT COUNT(*) AS users_,
       SUM(CASE WHEN Comment IS NOT NULL THEN 1 ELSE 0 END) AS with_comment,
       SUM(CASE WHEN LastActivityDate IS NOT NULL THEN 1 ELSE 0 END) AS with_activity
FROM   dbo.AspNetUsers;
GO
