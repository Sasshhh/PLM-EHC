/* =====================================================================
   54-EHC-Check-Test-Trail.sql   (READ ONLY - changes nothing)
   Evidence for the test-server checks in EHC_Test_Script_Refund_Returns_Emails_UC019A.xlsx:
     1. lease + application status side by side (they should match at every refund step)
     2. history log: who each entry is credited to (staff member, not the tenant)
     3. e-mails queued / sent by the site (Cesar DB tb_EmailQueue + tb_EmailQueueProcessed)
     4. occupants on the lease (UC019A)

   Set @Ref to the application OR lease reference, @Since to the start of the
   test run, and @CesarDb to the e-mail database name on that server.
   ===================================================================== */
SET NOCOUNT ON;

DECLARE @Ref     nvarchar(50)  = N'EHC2026111600001';
DECLARE @Since   datetime      = DATEADD(DAY, -1, GETDATE());
DECLARE @CesarDb sysname       = N'Cesar';

DECLARE @AppId int, @LeaseId int;
SELECT TOP 1 @AppId = a.Id FROM dbo.PropertyLeaseApplications a
 WHERE a.ApplicationReferenceNumber = @Ref
    OR a.Id IN (SELECT PropertyLeaseApplicationId FROM dbo.LeaseDetails WHERE LeaseReferenceNo = @Ref)
 ORDER BY a.Id DESC;
IF @AppId IS NULL BEGIN PRINT 'No application/lease found for ' + @Ref; RETURN; END
SELECT TOP 1 @LeaseId = Id FROM dbo.LeaseDetails WHERE PropertyLeaseApplicationId = @AppId AND IsDeleted = 0 ORDER BY Id DESC;

PRINT '=== 1. Lease vs application status (refund steps: both should show the same step) ===';
SELECT a.ApplicationReferenceNumber,
       sa.[Key] AS ApplicationStatus, sa.Name AS ApplicationStatusName,
       sl.[Key] AS LeaseStatus,       sl.Name AS LeaseStatusName,
       CASE WHEN sl.[Key] IN (N's_awaiting_deposit_refund_processing', N's_awaiting_refund_response', N's_awaiting_refund_authorisation')
                 AND ISNULL(sa.[Key], N'') <> sl.[Key] THEN N'MISMATCH' ELSE N'OK' END AS RefundStepCheck
FROM dbo.PropertyLeaseApplications a
LEFT JOIN dbo.Status sa ON sa.Id = a.StatusId
LEFT JOIN dbo.LeaseDetails l ON l.Id = @LeaseId
LEFT JOIN dbo.Status sl ON sl.Id = l.StatusId
WHERE a.Id = @AppId;

PRINT '=== 2. History log since @Since (CreditedTo = UserId; tenant rows are fine for e-mails TO the tenant, not for staff actions) ===';
SELECT h.Id, h.CreatedDateTime, LEFT(h.AuditAction, 150) AS AuditAction,
       c.FirstName + N' ' + c.LastName AS CreditedTo, su.UserName AS CreditedToLogin,
       CASE WHEN h.UserId = a.CustomerId THEN N'TENANT' ELSE N'STAFF' END AS Who,
       su2.UserName AS CreatedByLogin
FROM dbo.PLMApplicationHistortyLogs h
JOIN dbo.PropertyLeaseApplications a ON a.Id = h.PropertyLeaseApplicationId
LEFT JOIN dbo.Customers c ON c.Id = h.UserId
LEFT JOIN dbo.SystemUsers su ON su.Id = c.SystemUserId
LEFT JOIN dbo.SystemUsers su2 ON su2.Id = h.CreatedBySystemUserId
WHERE h.PropertyLeaseApplicationId = @AppId AND h.CreatedDateTime >= @Since
ORDER BY h.Id;

PRINT '=== 3. E-mails since @Since to the tenant and staff on this lease (Queued = not sent yet; Sent = processed) ===';
IF DB_ID(@CesarDb) IS NULL
    PRINT 'E-mail database ' + @CesarDb + ' not found on this server: set @CesarDb (see CesarDbContext in Web.config).';
ELSE
BEGIN
    IF OBJECT_ID('tempdb..#Addr') IS NOT NULL DROP TABLE #Addr;
    SELECT DISTINCT LOWER(LTRIM(RTRIM(x.Email))) AS Email, x.Who
    INTO #Addr
    FROM (
        SELECT COALESCE(NULLIF(c.EmailAddress, N''), su.EmailAddress) AS Email,
               CASE WHEN c.Id = a.CustomerId THEN N'Tenant' ELSE ISNULL(su.UserName, N'staff') END AS Who
        FROM dbo.PropertyLeaseApplications a
        JOIN dbo.Customers c ON c.Id = a.CustomerId OR c.Id IN (SELECT h.UserId FROM dbo.PLMApplicationHistortyLogs h WHERE h.PropertyLeaseApplicationId = @AppId AND h.CreatedDateTime >= @Since)
        LEFT JOIN dbo.SystemUsers su ON su.Id = c.SystemUserId
        WHERE a.Id = @AppId
    ) x WHERE x.Email IS NOT NULL;

    DECLARE @sql nvarchar(max) = N'
    SELECT ''Queued'' AS State, q.EmailQueueId, q.QueueDateTime, NULL AS ProcessedDateTime, q.ToList, ad.Who, q.Subject, q.FailureCount
    FROM ' + QUOTENAME(@CesarDb) + N'.dbo.tb_EmailQueue q JOIN #Addr ad ON LOWER(q.ToList) COLLATE DATABASE_DEFAULT LIKE (''%'' + ad.Email + ''%'') COLLATE DATABASE_DEFAULT
    WHERE q.QueueDateTime >= @Since
    UNION ALL
    SELECT ''Sent'', p.EmailQueueId, p.QueueDateTime, p.ProcessedDateTime, p.ToList, ad.Who, p.Subject, p.FailureCount
    FROM ' + QUOTENAME(@CesarDb) + N'.dbo.tb_EmailQueueProcessed p JOIN #Addr ad ON LOWER(p.ToList) COLLATE DATABASE_DEFAULT LIKE (''%'' + ad.Email + ''%'') COLLATE DATABASE_DEFAULT
    WHERE p.QueueDateTime >= @Since
    ORDER BY 3;';
    EXEC sp_executesql @sql, N'@Since datetime', @Since = @Since;
END

PRINT '=== 4. Occupants on the lease (UC019A) ===';
SELECT r.Id, r.OccupantReferenceNo, r.FirstNames, r.LastName, r.IDNo, s.[Key] AS OccupantStatus,
       r.CreatedDateTime, su.UserName AS CapturedBy
FROM dbo.PropertyResidents r
LEFT JOIN dbo.Status s ON s.Id = r.StatusId
LEFT JOIN dbo.SystemUsers su ON su.Id = r.CreatedBySystemUserId
WHERE r.LeaseDetailsId = @LeaseId OR r.RenewalLeaseId = @LeaseId
ORDER BY r.Id;
