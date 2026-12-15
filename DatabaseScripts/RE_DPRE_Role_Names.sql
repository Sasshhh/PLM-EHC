/*
  RE_DPRE_Role_Names.sql  (DPRE / Real Estate only, 15 Dec 2026)

  Rule (Sash): a role name is never shared between systems. EHC keeps its role names
  (Property Manager = CEO, Area Manager, Finance Administrator, Back Office System Administrator,
  Property & Facilities Manager, Caretaker, ...). DPRE gets its own:

      old name used by Real Estate          ->  DPRE role
      Property Officer                      ->  DPRE Property Officer
      Property Manager / Property Managers  ->  DPRE Property Manager
      Finance Administrator                 ->  DPRE Finance Administrator
      Departmental Representative           ->  DPRE Departmental Representative
      Area Manager / Area Managers          ->  DPRE Evaluation Committee
      Back Office System Administrator      ->  DPRE System Administrator
      Property & Facilities Manager         ->  DPRE Property & Facilities Manager
      Caretaker                             ->  DPRE Caretaker
      (DPRE Head of Department and DPRE Evaluation Committee already have DPRE names.)

  What it does
    1. Creates the DPRE roles that are missing.
    2. For every user whose department is Real Estate (ap_real_estate_development, also the
       Real Estate + HSD combinations), gives the DPRE role and takes away the shared old name,
       in AspNetUserRoles (sign-in) and ApplicationUserRoles (role admin screens).
       EHC and HSD users are not touched.
    3. "Property Officer" and "Departmental Representative" were only ever used by DPRE: every
       holder moves, whatever their department, and the old role is deleted once it is empty.

  Safe to run more than once. Before changing anything it copies the affected rows to
  dbo.Bak_RE_RoleNames_AspNetUserRoles / dbo.Bak_RE_RoleNames_ApplicationUserRoles.
  Set @Commit = 0 to see what would change without changing it.

  Run it together with the DPRE build that uses these names (RealEstateRoles.cs). Users must
  sign out and back in to pick up the new role.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Commit bit = 1;

DECLARE @map TABLE (OldName nvarchar(256), NewName nvarchar(256), NewId nvarchar(128), DpreOnly bit);
INSERT @map VALUES
 (N'Property Officer',               N'DPRE Property Officer',               N'r_dpre_property_officer', 1),
 (N'Departmental Representative',    N'DPRE Departmental Representative',    N'r_dpre_departmental_representative', 1),
 (N'Property Manager',               N'DPRE Property Manager',               N'r_dpre_property_manager', 0),
 (N'Property Managers',              N'DPRE Property Manager',               N'r_dpre_property_manager', 0),
 (N'Finance Administrator',          N'DPRE Finance Administrator',          N'r_dpre_finance_administrator', 0),
 (N'Area Manager',                   N'DPRE Evaluation Committee',           N'r_dpre_evaluation_committee', 0),
 (N'Area Managers',                  N'DPRE Evaluation Committee',           N'r_dpre_evaluation_committee', 0),
 (N'Back Office System Administrator', N'DPRE System Administrator',         N'r_dpre_system_administrator', 0),
 (N'Property & Facilities Manager',  N'DPRE Property & Facilities Manager',  N'r_dpre_property_facilities_manager', 0),
 (N'Caretaker',                      N'DPRE Caretaker',                      N'r_dpre_caretaker', 0);

-- Real Estate departments (ids differ per environment: always by [Key])
DECLARE @reDepts TABLE (Id int);
INSERT @reDepts SELECT Id FROM dbo.ApplicationEntities
WHERE [Key] IN (N'ap_real_estate_development', N'ap_hsd_&_red', N'ap_red_&_hsd');

BEGIN TRAN;

/* 1. DPRE roles ------------------------------------------------------------------------ */
INSERT dbo.AspNetRoles (Id, Name)
SELECT DISTINCT m.NewId, m.NewName FROM @map m
WHERE NOT EXISTS (SELECT 1 FROM dbo.AspNetRoles r WHERE r.Name = m.NewName)
  AND NOT EXISTS (SELECT 1 FROM dbo.AspNetRoles r WHERE r.Id = m.NewId);
IF NOT EXISTS (SELECT 1 FROM dbo.AspNetRoles WHERE Name = N'DPRE Head of Department')
    INSERT dbo.AspNetRoles (Id, Name) VALUES (N'r_dpre_head_of_department', N'DPRE Head of Department');

/* 2. Who moves ------------------------------------------------------------------------- */
IF OBJECT_ID('tempdb..#move') IS NOT NULL DROP TABLE #move;
SELECT DISTINCT ur.UserId, au.UserName, ur.RoleId AS OldRoleId, m.OldName,
       nr.Id AS NewRoleId, m.NewName, su.Id AS SystemUserId
INTO #move
FROM dbo.AspNetUserRoles ur
JOIN dbo.AspNetRoles orole ON orole.Id = ur.RoleId
JOIN @map m ON m.OldName = orole.Name
JOIN dbo.AspNetRoles nr ON nr.Name = m.NewName
JOIN dbo.AspNetUsers au ON au.Id = ur.UserId
LEFT JOIN dbo.SystemUsers su ON su.Id = au.SystemUserId
WHERE m.DpreOnly = 1
   OR su.DepartmentId IN (SELECT Id FROM @reDepts);

SELECT UserName, OldName AS [Old role], NewName AS [DPRE role] FROM #move ORDER BY UserName, OldName;

IF OBJECT_ID('dbo.Bak_RE_RoleNames_AspNetUserRoles') IS NULL
    SELECT ur.*, GETDATE() AS BackedUpAt INTO dbo.Bak_RE_RoleNames_AspNetUserRoles
    FROM dbo.AspNetUserRoles ur WHERE 1 = 0;
INSERT dbo.Bak_RE_RoleNames_AspNetUserRoles
SELECT ur.*, GETDATE() FROM dbo.AspNetUserRoles ur
JOIN #move mv ON mv.UserId = ur.UserId AND mv.OldRoleId = ur.RoleId;

/* 3. AspNetUserRoles (sign-in roles) ---------------------------------------------------- */
INSERT dbo.AspNetUserRoles (UserId, RoleId)
SELECT DISTINCT mv.UserId, mv.NewRoleId FROM #move mv
WHERE NOT EXISTS (SELECT 1 FROM dbo.AspNetUserRoles x WHERE x.UserId = mv.UserId AND x.RoleId = mv.NewRoleId);

DELETE ur FROM dbo.AspNetUserRoles ur
JOIN #move mv ON mv.UserId = ur.UserId AND mv.OldRoleId = ur.RoleId;

/* 4. ApplicationUserRoles (role admin screens, committee lists) ------------------------- */
IF OBJECT_ID('dbo.ApplicationUserRoles', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.Bak_RE_RoleNames_ApplicationUserRoles') IS NULL
        SELECT aur.*, GETDATE() AS BackedUpAt INTO dbo.Bak_RE_RoleNames_ApplicationUserRoles
        FROM dbo.ApplicationUserRoles aur WHERE 1 = 0;
    INSERT dbo.Bak_RE_RoleNames_ApplicationUserRoles
    SELECT aur.*, GETDATE() FROM dbo.ApplicationUserRoles aur
    JOIN #move mv ON mv.SystemUserId = aur.SystemUserId AND mv.OldRoleId = aur.RoleId;

    -- point the row at the DPRE role, unless the user already has an active DPRE row (then retire the old one)
    UPDATE aur SET RoleId = mv.NewRoleId, ModifiedDateTime = GETDATE()
    FROM dbo.ApplicationUserRoles aur
    JOIN #move mv ON mv.SystemUserId = aur.SystemUserId AND mv.OldRoleId = aur.RoleId
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ApplicationUserRoles x
                      WHERE x.SystemUserId = aur.SystemUserId AND x.RoleId = mv.NewRoleId AND x.IsDeleted = 0);

    UPDATE aur SET IsActive = 0, IsDeleted = 1, ModifiedDateTime = GETDATE()
    FROM dbo.ApplicationUserRoles aur
    JOIN #move mv ON mv.SystemUserId = aur.SystemUserId AND mv.OldRoleId = aur.RoleId;
END

/* 5. Retire the DPRE-only old names once nobody holds them ------------------------------- */
DELETE r FROM dbo.AspNetRoles r
WHERE r.Name IN (N'Property Officer', N'Departmental Representative')
  AND NOT EXISTS (SELECT 1 FROM dbo.AspNetUserRoles ur WHERE ur.RoleId = r.Id)
  AND (OBJECT_ID('dbo.ApplicationUserRoles', 'U') IS NULL
       OR NOT EXISTS (SELECT 1 FROM dbo.ApplicationUserRoles aur WHERE aur.RoleId = r.Id AND aur.IsDeleted = 0));

IF @Commit = 1
BEGIN
    COMMIT;
    PRINT 'DPRE role names applied.';
END
ELSE
BEGIN
    ROLLBACK;
    PRINT 'Preview only (@Commit = 0): nothing changed.';
END

/* Result: DPRE roles and their members */
SELECT r.Name AS [DPRE role],
       (SELECT COUNT(*) FROM dbo.AspNetUserRoles ur WHERE ur.RoleId = r.Id) AS Members
FROM dbo.AspNetRoles r
WHERE r.Name LIKE N'DPRE %'
ORDER BY r.Name;
GO
