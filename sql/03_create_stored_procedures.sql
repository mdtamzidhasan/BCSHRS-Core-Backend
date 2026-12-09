/* =====================================================================================
   BCSHRS_idp : STEP 3  -  stored procedures (legacy names, legacy parameters, legacy result columns)
   Run with:  sqlcmd -S <server> -d BCSHRS_idp -E -C -b -I -i 03_create_stored_procedures.sql
   - Idempotent: each procedure is dropped if it exists and created again.
   - 31 procedures copied from Membership. Body unchanged except:
       * the hard-coded "[Membership]." database qualifier removed
       * aspnet_Roles -> AspNetRoles (RoleId -> Id, RoleName -> [Name] AS RoleName) in the 5 role-joined selects
       * InvalidCredentialsLog_Insert / GetInvalidCredentialLogs read AspNetUsers instead of aspnet_Users/aspnet_Membership/UserDetails
       * the 4 password-reset-request procedures (forgot-password): AspNetUsers instead of aspnet_Users; the ApplicationId of /BCSHRS is a constant (no aspnet_Applications here)
   ===================================================================================== */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.SelectUserRoles', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectUserRoles];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectUserRoles]
	-- Add the parameters for the stored procedure here
	@userName varchar(50)
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SELECT ul.[RoleId]
      ,ul.[UserName]
  
      ,ul.[Module]
      ,ul.[CompanyProfileId]
      ,ul.[UserRoleId]
      ,r.RoleOrder
      ,r.[Name] AS RoleName
      ,c.cname as CompanyName
      ,c.type as Domain
      ,c.company_code as CompanyCode
  FROM [dbo].[UserInRoles] as ul ,AspNetRoles as r,CompanyProfile as c  where ul.RoleId=r.Id and ul.CompanyProfileId=c.id and ul.UserName=@userName
END

GO

IF OBJECT_ID(N'dbo.SelectAllUserRoleWithCompany', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectAllUserRoleWithCompany];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
Create PROCEDURE [dbo].[SelectAllUserRoleWithCompany]
	-- Add the parameters for the stored procedure here
	@company_code varchar(50)
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SELECT ul.[RoleId]
      ,ul.[UserName]
  
      ,ul.[Module]
      ,ul.[CompanyProfileId]
      ,ul.[UserRoleId]
      ,r.[Name] AS RoleName
      ,r.RoleOrder
      ,c.cname as CompanyName
      ,c.type as Domain
      ,c.company_code as CompanyCode
  FROM [dbo].[UserInRoles] as ul ,AspNetRoles as r,CompanyProfile as c  where ul.RoleId=r.Id and ul.CompanyProfileId=c.id and c.company_code=@company_code
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdateUserInRole', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdateUserInRole];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdateUserInRole] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
	@UserName varchar(50),
    @Domain varchar(50),
    @Module varchar(50),
    @CompanyProfileId int,
    @RoleId uniqueidentifier,
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;

	IF (@id IS NULL) -- New Item
	BEGIN
		INSERT INTO [dbo].[UserInRoles]
		
           ([UserName]
           ,[Domain]
           ,[Module]
           ,[CompanyProfileId]
           ,[RoleId]
        )
     VALUES
           (@UserName,
            @Domain, 
            @Module, 
            @CompanyProfileId, 
            @RoleId)

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END
	ELSE
	BEGIN
		UPDATE [dbo].[UserInRoles]
   SET [UserName] = @UserName
      ,[Domain] = @Domain
      ,[Module] =@Module
      ,[CompanyProfileId] = @CompanyProfileId
      ,[RoleId] = @RoleId
    
 WHERE UserRoleId=@id
			

		SELECT @ReturnValue = @id
	END

	SET @concurrencyId = (SELECT ConcurrencyId FROM UserInRoles WHERE UserRoleId = @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.DeleteUserInRoles', N'P') IS NOT NULL DROP PROCEDURE [dbo].[DeleteUserInRoles];
GO
CREATE PROCEDURE [dbo].[DeleteUserInRoles]
   (
      @Id     int
   )
AS
   -- Does this UserId already have a record in UserDetails? If so, UPDATE, else INSERT
  
      DELETE FROM  UserInRoles WHERE UserRoleId=@Id

GO

IF OBJECT_ID(N'dbo.SelectCompanyProfileSingleItem', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectCompanyProfileSingleItem];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectCompanyProfileSingleItem]
	-- Add the parameters for the stored procedure here
	@company_code as varchar(50)
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SELECT [id]
      ,[company_code] 
      ,[cname]
      ,[type] 
  FROM [dbo].[CompanyProfile] where company_code=@company_code and module='BCSHRS';
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdateCompanyProfile', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdateCompanyProfile];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
CREATE  PROCEDURE [dbo].[User_InsertUpdateCompanyProfile] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
    @CompanyCode nvarchar(100),
    @CompanyName nvarchar(150),
  
    @Domain nvarchar(50),
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;

	IF (@id IS NULL) -- New Item
	BEGIN
		INSERT INTO CompanyProfile
		
           ([company_code]         
           ,[cname]
       
           ,[type]
           ,module
        )
     VALUES
           (@CompanyCode,
            @CompanyName,
            @Domain,
			'BCSHRS'
         )

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END
	ELSE
	BEGIN
		UPDATE [dbo].[CompanyProfile]
   SET [company_code] = @CompanyCode
      ,cname = @CompanyName
      ,type=@Domain
     
     
 WHERE id=@id
			

		SELECT @ReturnValue = @id
	END

	SET @concurrencyId = (SELECT ConcurrencyId FROM CompanyProfile WHERE id= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.DeleteCompanyProfile', N'P') IS NOT NULL DROP PROCEDURE [dbo].[DeleteCompanyProfile];
GO
CREATE PROCEDURE [dbo].[DeleteCompanyProfile]
   (
      @Id     int
   )
AS
   -- Does this UserId already have a record in UserDetails? If so, UPDATE, else INSERT
  
      DELETE FROM  CompanyProfile WHERE id=@Id

GO

IF OBJECT_ID(N'dbo.SelectWebMenus', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectWebMenus];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectWebMenus]
	-- Add the parameters for the stored procedure here
	@module varchar(50)
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SELECT [MenuId]
      ,[MenuName]
      ,[MenuLocation]
      ,ParentId
      ,[Module]
  FROM [dbo].[tbl_WebMenu]where Module=@module
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdateWebMenu', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdateWebMenu];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdateWebMenu] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
    @MenuName nvarchar(150),
    @MenuLocation nvarchar(150),
    @ParentId int,
    @Module nvarchar(50),
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;

	IF (@id IS NULL) -- New Item
	BEGIN
		INSERT INTO [dbo].[tbl_WebMenu]
		
           ([MenuName]
           ,[MenuLocation]
       
           ,ParentId
           ,[Module]
         
        )
     VALUES
           (@MenuName,
            @MenuLocation,
            @ParentId, 
            @Module 
         )

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END
	ELSE
	BEGIN
		UPDATE [dbo].[tbl_WebMenu]
   SET [MenuName] = @MenuName
      ,MenuLocation = @MenuLocation
      ,ParentId=@ParentId
      ,Module=@Module
     
 WHERE MenuId=@id
			

		SELECT @ReturnValue = @id
	END

	SET @concurrencyId = (SELECT ConcurrencyId FROM tbl_WebMenu WHERE MenuId= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.DeleteWebMenu', N'P') IS NOT NULL DROP PROCEDURE [dbo].[DeleteWebMenu];
GO
CREATE PROCEDURE [dbo].[DeleteWebMenu]
   (
      @Id     int
   )
AS
   -- Does this UserId already have a record in UserDetails? If so, UPDATE, else INSERT
  
  DELETE FROM [tbl_WebMenu] where MenuId=@Id

GO

IF OBJECT_ID(N'dbo.SelectRoleWebMenus', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectRoleWebMenus];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectRoleWebMenus]
	-- Add the parameters for the stored procedure here
	@roleId uniqueidentifier
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
SELECT r.[Id]
      ,r.[RoleId]
      ,r.[MenuId]
      ,r.[Active]
	  ,r.CanCreate
			,r.CanUpdate
			,r.CanDelete
      ,m.MenuName
      ,m.MenuLocation
  FROM [dbo].[tbl_RoleWebMenu] as r,tbl_WebMenu as m where r.MenuId=m.MenuId and m.Module='BCSHRS' and r.RoleId=@roleId
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdateRoleWebMenu', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdateRoleWebMenu];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdateRoleWebMenu] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
   @MenuId int,
    @RoleId uniqueidentifier,
    @Active bit,
    @CanCreate bit,
	@CanUpdate bit,
	@CanDelete bit,
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;

	BEGIN
		INSERT INTO [dbo].[tbl_RoleWebMenu]
		
           ([RoleId]
           ,[MenuId]
            ,[Active]
			,CanCreate
			,CanUpdate
			,CanDelete
         
        )
     VALUES
           (@RoleId,
            @MenuId,
            @Active,
			@CanCreate,
			@CanUpdate,
			@CanDelete)

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END

	SET @concurrencyId = (SELECT ConcurrencyId FROM tbl_RoleWebMenu WHERE Id= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.DeleteRoleWebMenu', N'P') IS NOT NULL DROP PROCEDURE [dbo].[DeleteRoleWebMenu];
GO
CREATE PROCEDURE [dbo].[DeleteRoleWebMenu]
   (
      @RoleId    uniqueidentifier
   )
AS
   -- Does this UserId already have a record in UserDetails? If so, UPDATE, else INSERT
  
   DELETE FROM [tbl_RoleWebMenu] where RoleId=@RoleId

GO

IF OBJECT_ID(N'dbo.SelectWebEvents', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectWebEvents];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectWebEvents]
	-- Add the parameters for the stored procedure here
	@module varchar(50)
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SELECT [WebEventId]
      ,[FormName]
      ,[ActionName]
      ,[Description]
      ,[Module]
  FROM [dbo].[WebEvents]where Module=@module
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdateWebEvent', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdateWebEvent];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdateWebEvent] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
    @FormName nvarchar(100),
    @ActionName nvarchar(100),
    @Description nvarchar(100),
    @Module nvarchar(50),
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;

	IF (@id IS NULL) -- New Item
	BEGIN
		INSERT INTO [dbo].[WebEvents]
		
           ([FormName]
           ,[ActionName]
       
           ,[Description]
           ,[Module]
         
        )
     VALUES
           (@FormName,
            @ActionName,
            @Description,
            @Module 
         )

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END
	ELSE
	BEGIN
		UPDATE [dbo].[WebEvents]
   SET [FormName] = @FormName
      ,ActionName = @ActionName
      ,Description=@Description
      ,Module=@Module
     
 WHERE WebEventId=@id
			

		SELECT @ReturnValue = @id
	END

	SET @concurrencyId = (SELECT ConcurrencyId FROM WebEvents WHERE WebEventId= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.DeleteWebEvent', N'P') IS NOT NULL DROP PROCEDURE [dbo].[DeleteWebEvent];
GO
CREATE PROCEDURE [dbo].[DeleteWebEvent]
   (
      @Id     int
   )
AS
   -- Does this UserId already have a record in UserDetails? If so, UPDATE, else INSERT
  
      DELETE FROM [WebEvents] where WebEventId=@Id

GO

IF OBJECT_ID(N'dbo.SelectRoleWebEvents', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectRoleWebEvents];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectRoleWebEvents]
	-- Add the parameters for the stored procedure here
	@module nvarchar(50)
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
SELECT r.[RoleWebEventId]
      ,r.[RoleId]
      ,r.[WebEventId]
      ,r.[ConcurrencyId]
      ,r.[CanCreate]
      ,r.[CanUpdate]
      ,r.[CanRead]
      ,r.[CanDelete]
      ,r.[Module]
      ,a.[Name] AS RoleName
      ,w.ActionName
  FROM [dbo].[RoleWebEvents] as r,[dbo].[AspNetRoles] as a,[dbo].[WebEvents] as w where r.RoleId=a.Id and r.WebEventId=w.WebEventId and r.Module=w.Module and r.Module=@module
END

GO

IF OBJECT_ID(N'dbo.SelectRoleWebEvent', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectRoleWebEvent];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectRoleWebEvent]
	-- Add the parameters for the stored procedure here
	@RoleId uniqueidentifier,
	@WebEventId int
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
SELECT r.[RoleWebEventId]
      ,r.[RoleId]
      ,r.[WebEventId]
      ,r.[ConcurrencyId]
      ,r.[CanCreate]
      ,r.[CanUpdate]
      ,r.[CanRead]
      ,r.[CanDelete]
      ,r.[Module]
      ,a.[Name] AS RoleName
      ,w.ActionName
  FROM [dbo].[RoleWebEvents] as r,[dbo].[AspNetRoles] as a,[dbo].[WebEvents] as w where r.RoleId=a.Id and r.WebEventId=w.WebEventId and r.Module=w.Module and r.RoleId=@RoleId and R.WebEventId=@WebEventId
END

GO

IF OBJECT_ID(N'dbo.SelectRoleWiseWebEvents', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectRoleWiseWebEvents];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectRoleWiseWebEvents]
	-- Add the parameters for the stored procedure here
	@roleId nvarchar(50)
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
SELECT r.[RoleWebEventId]
      ,r.[RoleId]
      ,r.[WebEventId]
      ,r.[ConcurrencyId]
      ,r.[CanCreate]
      ,r.[CanUpdate]
      ,r.[CanRead]
      ,r.[CanDelete]
      ,r.[Module]
      ,a.[Name] AS RoleName
      ,w.ActionName
  FROM [dbo].[RoleWebEvents] as r,[dbo].[AspNetRoles] as a,[dbo].[WebEvents] as w where r.RoleId=a.Id and r.WebEventId=w.WebEventId and r.Module=w.Module and r.RoleId=@roleId
END

GO

IF OBJECT_ID(N'dbo.SelectRoleWebEventWithCompany', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectRoleWebEventWithCompany];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
Create PROCEDURE [dbo].[SelectRoleWebEventWithCompany]
	-- Add the parameters for the stored procedure here
	@CompanyProfileId int,
	@WebEventId int
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
SELECT [RoleId]
      ,[UserName]
      ,[Domain]
      ,[Module]
      ,[CompanyProfileId]
      ,[UserRoleId]
      ,[ConcurrencyId]
  FROM [dbo].[UserInRoles] where CompanyProfileId=@CompanyProfileId and RoleId in (select roleid  FROM [dbo].[RoleWebEvents] where WebEventId=@WebEventId and CanCreate=1)
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdateRoleWebEvent', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdateRoleWebEvent];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdateRoleWebEvent] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
    @WebEventId int,
    @RoleId uniqueidentifier,
    @Module nvarchar(50),
	@CanCreate bit,
    @CanRead bit,
    @CanUpdate bit,
    @CanDelete bit,
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;

	INSERT INTO [dbo].[RoleWebEvents]
		
           ([RoleId]
           ,[WebEventId]
            ,[Module]
           ,[CanCreate]
           ,[CanRead]
           ,[CanUpdate]
           ,[CanDelete]
        )
     VALUES
           (@RoleId,
            @WebEventId,
            @Module,
             @CanCreate,
            @CanRead, 
            @CanUpdate,
            @CanDelete)

		SELECT @ReturnValue = SCOPE_IDENTITY()

	SET @concurrencyId = (SELECT ConcurrencyId FROM RoleWebEvents WHERE RoleWebEventId= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.DeleteRoleWebEvent', N'P') IS NOT NULL DROP PROCEDURE [dbo].[DeleteRoleWebEvent];
GO
CREATE PROCEDURE [dbo].[DeleteRoleWebEvent]
   (
      @RoleId     uniqueidentifier
   )
AS
   -- Does this UserId already have a record in UserDetails? If so, UPDATE, else INSERT
  
    DELETE FROM [RoleWebEvents] where RoleId=@RoleId

GO

IF OBJECT_ID(N'dbo.GetPasswordChangeLogs', N'P') IS NOT NULL DROP PROCEDURE [dbo].[GetPasswordChangeLogs];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[GetPasswordChangeLogs]
	-- Add the parameters for the stored procedure here
@UserId uniqueidentifier
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SET NOCOUNT ON;

    -- Insert statements for procedure here
	SELECT * From PasswordLog where UserId=@UserId
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdatePasswordLog', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdatePasswordLog];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdatePasswordLog] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
    @usr nvarchar(100),
    @passw nvarchar(100),
    @s nvarchar(100),
    
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int
	IF (@id IS NULL) -- New Item
	BEGIN
		INSERT INTO PasswordLog
		
           (UserId
           ,Password
       
           ,PasswordSalt
           ,ChangeDate
         
        )
     VALUES
           (@usr,
            @passw,
            @s,
           
            GETDATE()
         )

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END
	ELSE
	BEGIN
		UPDATE PasswordLog	
   SET [UserId]= @usr
      ,Password = @passw
      ,PasswordSalt=@s
      , ChangeDate=GETDATE()
     
 WHERE Id=@id
			

		SELECT @ReturnValue = @id
	END

	SET @concurrencyId = (SELECT ConcurrencyId FROM PasswordLog WHERE Id= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.GetInvalidCredentialLogs', N'P') IS NOT NULL DROP PROCEDURE [dbo].[GetInvalidCredentialLogs];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[GetInvalidCredentialLogs]
	-- Add the parameters for the stored procedure here

	@WhereClause	nvarchar(4000),
	@SortExpression	nvarchar(128),
	@RowIndex		int,
	@NoOfRows		int
AS
BEGIN 

DECLARE @SQL nvarchar(4000);


IF (@WhereClause != '')
BEGIN
	SET @WhereClause = ' and '+ char(13)  + @WhereClause
END


IF (@SortExpression != '')
BEGIN
	SET @SortExpression = 'ORDER BY ' + @SortExpression
END

SET @SQL =  'WITH ProductRows AS (
						SELECT ROW_NUMBER() OVER ('+ @SortExpression +')AS Row											
						,[InvalidCredentialsLogID]
      ,InvalidCredentialsLog.[UserName]
      ,[Password]
      ,[IsApproved]
      ,[IsLockedOut]
      ,[IPAddress]
      ,[LoginAttemptDate]
	   ,u.UserId
	  ,CompanyId
					       FROM InvalidCredentialsLog ,(SELECT Id AS UserId, UserName AS u_UserName, CompanyId FROM [dbo].[AspNetUsers] WHERE CompanyId IS NOT NULL OR EmployeeId IS NOT NULL) as u where InvalidCredentialsLog.UserName=u.u_UserName
                       
				'+ @WhereClause +'
				)
								SELECT
                          Row
						,[InvalidCredentialsLogID]
      ,[UserName]
      ,[Password]
      ,[IsApproved]
      ,[IsLockedOut]
      ,[IPAddress]
      ,[LoginAttemptDate]
	    ,UserId
	  ,CompanyId
	
					       FROM ProductRows
				WHERE 
						Row between '+ CONVERT(nvarchar(10), @RowIndex) +'And ('+ CONVERT(nvarchar(10), @RowIndex) +' + '+ CONVERT(nvarchar(10), @NoOfRows) +') '

print @SQL;
EXEC sp_executesql @SQL

SET @SQL = 'SELECT COUNT([InvalidCredentialsLogID])
				FROM 
						[InvalidCredentialsLog] ,(SELECT Id AS UserId, UserName AS u_UserName, CompanyId FROM [dbo].[AspNetUsers] WHERE CompanyId IS NOT NULL OR EmployeeId IS NOT NULL) as u where InvalidCredentialsLog.UserName=u.u_UserName
				' + @WhereClause

EXEC sp_executesql @SQL

END

GO

IF OBJECT_ID(N'dbo.InvalidCredentialsLog_Insert', N'P') IS NOT NULL DROP PROCEDURE [dbo].[InvalidCredentialsLog_Insert];
GO
CREATE PROCEDURE [dbo].[InvalidCredentialsLog_Insert] 
(
	@ApplicationName	nvarchar(256),
	@UserName			nvarchar(256),
	@Password			nvarchar(128),
	@IPAddress			varchar(15)
)
AS

	DECLARE @IsApproved BIT, @IsLockedOut BIT,@attempt int,@userId uniqueidentifier

	-- Read in the user's @UserId, @IsApproved, & @IsLockedOut values, if they exist
	SELECT @IsApproved = u.IsApproved,
         @IsLockedOut = CASE WHEN u.LockoutEnd IS NOT NULL AND u.LockoutEnd > SYSDATETIMEOFFSET() THEN 1 ELSE 0 END,
         @attempt = u.AccessFailedCount, @userId = u.Id
  FROM     dbo.AspNetUsers u
  WHERE  UPPER(@UserName) = u.NormalizedUserName and u.UserName=@UserName




	IF @IsApproved=1 and @IsLockedOut=0
	BEGIN
	 IF (@attempt+1)>=5
	 BEGIN
	 --update aspnet_Membership set FailedPasswordAttemptCount =(@attempt+1),IsLockedOut=1,LastLockoutDate=GETDATE() where UserId=@userId
	 	-- Insert a new record into InvalidCredentialsLog
	 SET @IsLockedOut=1
	 END
	 
	END
	INSERT INTO InvalidCredentialsLog(UserName, Password, IsApproved, IsLockedOut, IPAddress)
	VALUES(@UserName, @Password, @IsApproved, @IsLockedOut, @IPAddress)

GO

IF OBJECT_ID(N'dbo.User_InsertUpdateUserComment', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdateUserComment];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdateUserComment] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
    @employee_id nvarchar(50),
    @company_code nvarchar(50),
    @employee_name nvarchar(200),
    @email nvarchar(100),
	@phone_number nvarchar(11),
	@remarks nvarchar(500),
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;

	IF (@id IS NULL) -- New Item
	BEGIN
		INSERT INTO [dbo].[UserRemarks]
           ([employee_id]
           ,[company_code]
           ,[employee_name]
           ,[email]
           ,[phone_number]
           ,[remarks])
     VALUES
           (
           @employee_id, 
           @company_code,
           @employee_name,
           @email, 
           @phone_number,
           @remarks)

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END
	ELSE
	BEGIN
		
UPDATE [dbo].[UserRemarks]
   SET [employee_id] = @employee_id
      ,[company_code] = @company_code
      ,[employee_name] = @employee_name
      ,[email] = @email
      ,[phone_number] = @phone_number
      ,[remarks] = @remarks
 WHERE id=@id
			

		SELECT @ReturnValue = @id
	END

	SET @concurrencyId = (SELECT concurrency_id FROM UserRemarks WHERE id= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.SelectPasswordResetRequest', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectPasswordResetRequest];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectPasswordResetRequest]
	-- Add the parameters for the stored procedure here

	
	@SessionId uniqueidentifier
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SELECT r.[id]
      ,r.[ApplicationId]
      ,r.[UserId]
	  ,u.UserName
      ,[SessionId]
      ,[ResetRequetDate]
      ,[IsUsed]
      ,DATEDIFF(MINUTE, ResetRequetDate ,GETDATE()) AS MinuteDiff 

  FROM [dbo].[aspnet_Users_Password_Reset] r , [dbo].[AspNetUsers] u where r.UserId=u.Id  and SessionId=@SessionId
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdatePasswordResetRequest', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdatePasswordResetRequest];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 3-29-2023
-- Description:	InsertUpdatePasswordResetRequest
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdatePasswordResetRequest] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
     @ApplicationName             nvarchar(256),
    @UserName                    nvarchar(256),
    @SessionId uniqueidentifier,
    @IsUsed bit,
	
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;
  DECLARE @UserId                                 uniqueidentifier
    SET     @UserId = NULL
	 DECLARE @ApplicationId uniqueidentifier
    SELECT  @ApplicationId = NULL
	IF (@id IS NULL) -- New Item
	BEGIN
	 SELECT @ApplicationId = CASE WHEN @ApplicationName = N'/BCSHRS' THEN CONVERT(uniqueidentifier, 'B9D80369-2BBC-4EFF-81F2-F68791B2BCDC') END   -- was: aspnet_Applications lookup
	    SELECT @UserId = u.Id FROM dbo.AspNetUsers u WHERE u.NormalizedUserName = UPPER(@UserName) AND LOWER(@ApplicationName) = N'/bcshrs'

		IF(@UserId is null)
		BEGIN
		 SET @UserId=@SessionId
		END
		INSERT INTO [dbo].[aspnet_Users_Password_Reset]
           ([ApplicationId]
           ,[UserId]
           ,[SessionId]
           ,[ResetRequetDate]
           ,[IsUsed])
     VALUES
           (@ApplicationId,
           @UserId,
           @SessionId,
          GETDATE(),

           @IsUsed )

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END
	ELSE
	BEGIN
		
		UPDATE [dbo].[aspnet_Users_Password_Reset]
		   SET IsUsed = @IsUsed
			 
		 WHERE id=@id
			

				SELECT @ReturnValue = @id
	END

	SET @concurrencyId = (SELECT concurrency_id FROM [aspnet_Users_Password_Reset] WHERE id= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO

IF OBJECT_ID(N'dbo.SelectPasswordResetRequestAdmin', N'P') IS NOT NULL DROP PROCEDURE [dbo].[SelectPasswordResetRequestAdmin];
GO
-- =============================================
-- Author:		<Author,,Name>
-- Create date: <Create Date,,>
-- Description:	<Description,,>
-- =============================================
CREATE PROCEDURE [dbo].[SelectPasswordResetRequestAdmin]
	-- Add the parameters for the stored procedure here

	
	@SessionId uniqueidentifier
	
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SELECT [id]
      ,r.[ApplicationId]
      ,r.[UserId]
	 
      ,[SessionId]
      ,[ResetRequetDate]
      ,[IsUsed]
      ,DATEDIFF(MINUTE, ResetRequetDate ,GETDATE()) AS MinuteDiff 

  FROM [dbo].[aspnet_Users_Password_Reset_Admin] r  where  SessionId=@SessionId
END

GO

IF OBJECT_ID(N'dbo.User_InsertUpdatePasswordResetRequest_Admin', N'P') IS NOT NULL DROP PROCEDURE [dbo].[User_InsertUpdatePasswordResetRequest_Admin];
GO
-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 3-29-2023
-- Description:	InsertUpdatePasswordResetRequest
-- =============================================
CREATE PROCEDURE [dbo].[User_InsertUpdatePasswordResetRequest_Admin] 
	-- Add the parameters for the stored procedure here
    @id int OUTPUT,
     @ApplicationName             nvarchar(256),
    @UserName                    nvarchar(256),
    @SessionId uniqueidentifier,
    @IsUsed bit,
	
    
	 @concurrencyId rowversion OUTPUT
      
	AS
DECLARE @ReturnValue int;
  DECLARE @UserId                                 uniqueidentifier
    SET     @UserId = NULL
	 DECLARE @ApplicationId uniqueidentifier
    SELECT  @ApplicationId = NULL
	IF (@id IS NULL) -- New Item
	BEGIN
	 SELECT @ApplicationId = CASE WHEN @ApplicationName = N'/BCSHRS' THEN CONVERT(uniqueidentifier, 'B9D80369-2BBC-4EFF-81F2-F68791B2BCDC') END   -- was: aspnet_Applications lookup

		
		INSERT INTO [dbo].[aspnet_Users_Password_Reset_Admin]
           ([ApplicationId]
           ,[UserId]
           ,[SessionId]
           ,[ResetRequetDate]
           ,[IsUsed])
     VALUES
           (@ApplicationId,
           @UserName,
           @SessionId,
          GETDATE(),

           @IsUsed )

		SELECT @ReturnValue = SCOPE_IDENTITY()
	END
	ELSE
	BEGIN
		
		UPDATE [dbo].[aspnet_Users_Password_Reset_Admin]
		   SET IsUsed = @IsUsed
			 
		 WHERE id=@id
			

				SELECT @ReturnValue = @id
	END

	SET @concurrencyId = (SELECT concurrency_id FROM [aspnet_Users_Password_Reset_Admin] WHERE id= @ReturnValue)
	SET @id = @ReturnValue

	IF (@@ERROR != 0)
	BEGIN
		RETURN -1
	END
	ELSE
	BEGIN
		RETURN 0
	END

GO
SELECT 'stored procedures ready' AS Result, COUNT(*) AS Procedures FROM sys.procedures;
GO
