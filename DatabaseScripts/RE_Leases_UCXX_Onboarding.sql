-- =====================================================================
-- DPRE UCXX: lease register additions (Dec 2026)
--   * ApplicationType     - SDS UCXX Step 5 "Application Type"
--   * RE_FacilityUnitId   - the Business Hub / Commercial unit the lease occupies
--                           (pre-condition "Unit/Lease space allocated")
-- Leases onboarded from a spreadsheet are stored with Source = 'Onboarded'.
-- Run after RE_Leases_Create.sql. Safe to re-run.
-- =====================================================================

IF COL_LENGTH('dbo.RE_Leases', 'ApplicationType') IS NULL
    ALTER TABLE [dbo].[RE_Leases] ADD [ApplicationType] NVARCHAR(60) NULL;
GO
IF COL_LENGTH('dbo.RE_Leases', 'RE_FacilityUnitId') IS NULL
    ALTER TABLE [dbo].[RE_Leases] ADD [RE_FacilityUnitId] INT NULL;
GO
IF COL_LENGTH('dbo.RE_LeaseAudits', 'ApplicationType') IS NULL
    ALTER TABLE [dbo].[RE_LeaseAudits] ADD [ApplicationType] NVARCHAR(60) NULL;
GO
IF COL_LENGTH('dbo.RE_LeaseAudits', 'RE_FacilityUnitId') IS NULL
    ALTER TABLE [dbo].[RE_LeaseAudits] ADD [RE_FacilityUnitId] INT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_RE_Leases_RE_FacilityUnits')
    ALTER TABLE [dbo].[RE_Leases] WITH CHECK ADD CONSTRAINT [FK_RE_Leases_RE_FacilityUnits]
        FOREIGN KEY ([RE_FacilityUnitId]) REFERENCES [dbo].[RE_FacilityUnits] ([Id]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_RE_Leases_RE_FacilityUnitId' AND object_id = OBJECT_ID('dbo.RE_Leases'))
    CREATE INDEX [IX_RE_Leases_RE_FacilityUnitId] ON [dbo].[RE_Leases] ([RE_FacilityUnitId]);
GO

-- Leases created from approved applications: link them to the unit that was allocated to the application.
UPDATE l SET l.RE_FacilityUnitId = a.SelectedFacilityUnitId
FROM [dbo].[RE_Leases] l
JOIN [dbo].[RE_Applications] a ON a.Id = l.RE_ApplicationId
WHERE l.RE_FacilityUnitId IS NULL AND a.SelectedFacilityUnitId IS NOT NULL;
GO

SELECT 'RE_Leases.ApplicationType' AS [Check], CASE WHEN COL_LENGTH('dbo.RE_Leases', 'ApplicationType') IS NULL THEN 'MISSING' ELSE 'OK' END AS [Result]
UNION ALL SELECT 'RE_Leases.RE_FacilityUnitId', CASE WHEN COL_LENGTH('dbo.RE_Leases', 'RE_FacilityUnitId') IS NULL THEN 'MISSING' ELSE 'OK' END
UNION ALL SELECT 'RE_LeaseAudits.ApplicationType', CASE WHEN COL_LENGTH('dbo.RE_LeaseAudits', 'ApplicationType') IS NULL THEN 'MISSING' ELSE 'OK' END
UNION ALL SELECT 'RE_LeaseAudits.RE_FacilityUnitId', CASE WHEN COL_LENGTH('dbo.RE_LeaseAudits', 'RE_FacilityUnitId') IS NULL THEN 'MISSING' ELSE 'OK' END;
GO
