/* =====================================================================================
   BCSHRS_idp : STEP 0  -  create the (empty) database. Idempotent.
   Run with:  sqlcmd -S <server> -E -C -b -i 00_create_database.sql
   Use the SAME collation as Membership on the target server:
       SELECT collation_name FROM sys.databases WHERE name = 'Membership';
   (production DBA may add FILENAME/size options to CREATE DATABASE)
   ===================================================================================== */
IF DB_ID(N'BCSHRS_idp') IS NULL
    CREATE DATABASE [BCSHRS_idp] COLLATE SQL_Latin1_General_CP1_CI_AS;
SELECT name, collation_name, state_desc FROM sys.databases WHERE name = N'BCSHRS_idp';
