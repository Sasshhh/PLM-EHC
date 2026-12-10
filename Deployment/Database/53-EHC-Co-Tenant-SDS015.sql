/* 53 - EHC UC03 Submit Application for Lease: co-tenant changes from SDS v0.15 (26 Nov 2026)
   ------------------------------------------------------------------------------------------
   Run AFTER 52-EHC-Co-Tenant.sql (or PLM-Upgrade-ALL.sql, which runs both) and BEFORE deploying
   the build that contains this change: the new build reads these columns on every application query.

   What it does (safe to run more than once):
     1. Adds co-tenant columns to dbo.PropertyLeaseApplications and dbo.PropertyLeaseApplicationAudits:
          SecAppRelationship          nvarchar(50)  NULL  Relationship to Main Applicant
          SecAppIdType                nvarchar(20)  NULL  'SA ID' or 'Passport'
          SecPresentEmployerContactNo nvarchar(20)  NULL  Employer contact number (employed co-tenant)
          SecAppDeclarationAccepted   bit           NULL  Main applicant declaration for the co-tenant
          SecAppDeclarationDate       datetime      NULL  When it was accepted
     2. Adds document types + checklist rows for the co-tenant uploads on the Document Upload step:
          dt_co_tenant_id_copy          Co-Tenant Copy of ID / Passport           (always required for a co-tenant)
          dt_co_tenant_proof_of_income  Co-Tenant Payslip / Proof of Income       (required when the co-tenant is employed)
        and renames dt_co_tenant_affidavit (script 52) to "Co-Tenant Affidavit"   (required when unemployed)
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH(N'dbo.PropertyLeaseApplications', N'SecAppIsWorking') IS NULL
BEGIN
    RAISERROR('Run 52-EHC-Co-Tenant.sql first (column PropertyLeaseApplications.SecAppIsWorking is missing).', 16, 1);
    RETURN;
END

BEGIN TRAN;

/* 1. Columns ------------------------------------------------------------------------------- */
DECLARE @cols TABLE (Name sysname, Def nvarchar(50));
INSERT @cols VALUES (N'SecAppRelationship', N'nvarchar(50) NULL'),
                    (N'SecAppIdType', N'nvarchar(20) NULL'),
                    (N'SecPresentEmployerContactNo', N'nvarchar(20) NULL'),
                    (N'SecAppDeclarationAccepted', N'bit NULL'),
                    (N'SecAppDeclarationDate', N'datetime NULL');

DECLARE @tbl sysname, @col sysname, @def nvarchar(50), @sql nvarchar(400);
DECLARE c CURSOR LOCAL FAST_FORWARD FOR
    SELECT t.T, c.Name, c.Def FROM @cols c
    CROSS JOIN (VALUES (N'PropertyLeaseApplications'), (N'PropertyLeaseApplicationAudits')) t(T);
OPEN c;
FETCH NEXT FROM c INTO @tbl, @col, @def;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF OBJECT_ID(N'dbo.' + @tbl, 'U') IS NOT NULL AND COL_LENGTH(N'dbo.' + @tbl, @col) IS NULL
    BEGIN
        SET @sql = N'ALTER TABLE dbo.' + QUOTENAME(@tbl) + N' ADD ' + QUOTENAME(@col) + N' ' + @def + N';';
        EXEC (@sql);
        PRINT 'Added column ' + @tbl + '.' + @col;
    END
    ELSE PRINT 'Exists column ' + @tbl + '.' + @col + ' (or no table)';
    FETCH NEXT FROM c INTO @tbl, @col, @def;
END
CLOSE c; DEALLOCATE c;

/* Existing co-tenants were all captured with a South African ID. */
EXEC (N'UPDATE dbo.PropertyLeaseApplications SET SecAppIdType = N''SA ID'' WHERE SecondApplicant = 1 AND SecAppIdType IS NULL;');

/* 2. Document types + checklist rows ------------------------------------------------------- */
DECLARE @AffidavitTypeId INT = (SELECT TOP 1 Id FROM dbo.DocumentTypes WHERE [Key] = N'dt_affidavit_document');
DECLARE @RefTypeId INT = (SELECT TOP 1 Id FROM dbo.ReferenceTypes WHERE [Key] = N'rt_upload_rcs');
IF @RefTypeId IS NULL BEGIN RAISERROR('Reference type rt_upload_rcs not found.', 16, 1); ROLLBACK; RETURN; END

DECLARE @AppId INT, @DeptId INT, @UserId INT;
SELECT TOP 1 @AppId = c.ApplicationId, @DeptId = c.DepartmentId, @UserId = c.CreatedBySystemUserId
FROM dbo.DocumentCheckLists c
WHERE c.DocumentTypeId = @AffidavitTypeId AND c.ReferenceTypeId = @RefTypeId AND c.IsActive = 1 AND c.IsDeleted = 0
ORDER BY c.Id;
IF @AppId IS NULL SELECT @AppId = Id FROM dbo.Applications WHERE [Key] = N'a_rates_clearance_system';
IF @AppId IS NULL BEGIN RAISERROR('Could not resolve the Application for the checklist rows.', 16, 1); ROLLBACK; RETURN; END

UPDATE dbo.DocumentTypes
SET [Name] = N'Co-Tenant Affidavit',
    [Description] = N'Required when the co-tenant is unemployed: signed affidavit confirming the co-tenant is unemployed and how they are supported.'
WHERE [Key] = N'dt_co_tenant_affidavit';

DECLARE @docs TABLE ([Key] nvarchar(100), [Name] nvarchar(200), [Description] nvarchar(400));
INSERT @docs VALUES
 (N'dt_co_tenant_id_copy', N'Co-Tenant Copy of ID / Passport', N'Certified copy of the co-tenant''s South African ID or passport. Required for every co-tenant.'),
 (N'dt_co_tenant_proof_of_income', N'Co-Tenant Payslip / Proof of Income', N'Latest payslip or other proof of income for the co-tenant. Required when the co-tenant is employed.');

DECLARE @key nvarchar(100), @name nvarchar(200), @desc nvarchar(400), @DocTypeId INT;
DECLARE d CURSOR LOCAL FAST_FORWARD FOR SELECT [Key], [Name], [Description] FROM @docs;
OPEN d;
FETCH NEXT FROM d INTO @key, @name, @desc;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @DocTypeId = (SELECT TOP 1 Id FROM dbo.DocumentTypes WHERE [Key] = @key);
    IF @DocTypeId IS NULL
    BEGIN
        INSERT INTO dbo.DocumentTypes ([Name], [Description], [Key], DepartmentId, IsActive, IsDeleted, IsLocked,
                                       CreatedBySystemUserId, CreatedDateTime, ModifiedBySystemUserId, ModifiedDateTime)
        SELECT @name, @desc, @key, a.DepartmentId, 1, 0, 0, a.CreatedBySystemUserId, GETDATE(), a.CreatedBySystemUserId, GETDATE()
        FROM (SELECT 1 AS x) z LEFT JOIN dbo.DocumentTypes a ON a.Id = @AffidavitTypeId;
        SET @DocTypeId = SCOPE_IDENTITY();
        PRINT 'Added DocumentType ' + @key;
    END
    ELSE
    BEGIN
        UPDATE dbo.DocumentTypes SET IsActive = 1, IsDeleted = 0, [Name] = @name, [Description] = @desc WHERE Id = @DocTypeId;
        PRINT 'Exists DocumentType ' + @key;
    END

    IF NOT EXISTS (SELECT 1 FROM dbo.DocumentCheckLists WHERE DocumentTypeId = @DocTypeId AND ReferenceTypeId = @RefTypeId)
    BEGIN
        INSERT INTO dbo.DocumentCheckLists (DocumentTypeId, ApplicationId, ReferenceTypeId, DepartmentId, IsActive, IsDeleted, IsLocked,
                                            CreatedBySystemUserId, CreatedDateTime, ModifiedBySystemUserId, ModifiedDateTime)
        VALUES (@DocTypeId, @AppId, @RefTypeId, @DeptId, 1, 0, 0, @UserId, GETDATE(), @UserId, GETDATE());
        PRINT 'Added DocumentCheckList row for ' + @key;
    END
    ELSE
    BEGIN
        UPDATE dbo.DocumentCheckLists SET IsActive = 1, IsDeleted = 0 WHERE DocumentTypeId = @DocTypeId AND ReferenceTypeId = @RefTypeId;
        PRINT 'Exists DocumentCheckList row for ' + @key;
    END
    FETCH NEXT FROM d INTO @key, @name, @desc;
END
CLOSE d; DEALLOCATE d;

COMMIT;

/* Check: 3 co-tenant document rows and 5 new columns on each table */
SELECT t.Id AS DocumentTypeId, t.[Key], t.[Name], c.Id AS CheckListId
FROM dbo.DocumentTypes t
LEFT JOIN dbo.DocumentCheckLists c ON c.DocumentTypeId = t.Id AND c.ReferenceTypeId = @RefTypeId
WHERE t.[Key] IN (N'dt_co_tenant_id_copy', N'dt_co_tenant_proof_of_income', N'dt_co_tenant_affidavit');

SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE
FROM INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_NAME IN (N'PropertyLeaseApplications', N'PropertyLeaseApplicationAudits')
  AND COLUMN_NAME IN (N'SecAppIsWorking', N'SecAppRelationship', N'SecAppIdType', N'SecPresentEmployerContactNo', N'SecAppDeclarationAccepted', N'SecAppDeclarationDate')
ORDER BY TABLE_NAME, COLUMN_NAME;
