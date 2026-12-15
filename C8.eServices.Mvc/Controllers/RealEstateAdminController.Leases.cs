using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Web.Mvc;
using C8.eServices.Mvc.Helpers;
using C8.eServices.Mvc.Keys;
using C8.eServices.Mvc.Models;

namespace C8.eServices.Mvc.Controllers
{
    /// <summary>
    /// DPRE UCXX - Lease Administration: Lease Dashboard (per CCA), Lease Register and Capture/Edit Lease Details.
    /// </summary>
    public partial class RealEstateAdminController
    {
        private const int LeasePageSize = 50;

        private static readonly string[] LeaseAdminRoles =
        {
            RealEstateRoles.PropertyOfficer, RealEstateRoles.PropertyManager, RealEstateRoles.SystemAdministrator,
            "Super Administrators", "Administrators", "Support Admin"
        };

        /// <summary>
        /// The controller is [AllowAnonymous], so lease pages check sign-in and role themselves.
        /// UCXX actor confirmed 26 Nov 2026 as the Property Officer (role "DPRE Property Officer", DatabaseScripts/RE_DPRE_Role_Names.sql);
        /// the DPRE Property Manager and admin roles keep access.
        /// </summary>
        private ActionResult EnsureLeaseAdmin()
        {
            if (!Request.IsAuthenticated)
                return RedirectToAction("Login", "Account", new { returnUrl = Request.RawUrl });
            if (!LeaseAdminRoles.Any(r => User.IsInRole(r)))
                return new HttpStatusCodeResult(403, "Access Denied: Lease Administration is limited to Property Officers, Property Managers and administrators.");
            return null;
        }

        private void PopulateLeaseLookups()
        {
            ViewBag.Classifications = RE_LeaseLookups.Classifications;
            ViewBag.LeaseTerms = RE_LeaseLookups.LeaseTerms;
            ViewBag.ApplicantTypes = RE_LeaseLookups.ApplicantTypes;
            ViewBag.ContactTypes = RE_LeaseLookups.ContactTypes;
            ViewBag.RecordStatuses = RE_LeaseLookups.RecordStatuses;
            ViewBag.PaymentFrequencies = RE_LeaseLookups.PaymentFrequencies;
            // DPRE-Q08 (26 Nov 2026): CCA comes from the current CCC list, not the old towns or spreadsheet groups.
            var cccs = db.CCCs.Where(c => c.IsActive && !c.IsDeleted).OrderBy(c => c.CCCName).ToList();
            ViewBag.Ccas = cccs.Select(c => c.CCCName).ToArray();
            ViewBag.CCCList = new SelectList(cccs, "Id", "CCCName");
            ViewBag.DashboardStatuses = RE_LeaseLookups.DashboardStatuses;
            ViewBag.ApplicationTypes = RE_LeaseLookups.ApplicationTypes;
            ViewBag.LeaseDocumentTypes = LeaseDocumentTypes;
        }

        /// <summary>
        /// UCXX pre-condition "Unit/Lease space allocated": units the lease can be linked to. A unit that another lease or an
        /// allocation already occupies is shown as occupied and cannot be picked (unless it is this lease's own unit).
        /// </summary>
        private void PopulateLeaseUnits(int leaseId, int? currentUnitId)
        {
            var units = db.RE_FacilityUnits.Include(u => u.Facility).Include(u => u.Facility.CCC)
                .Where(u => !u.IsDeleted && !u.Facility.IsDeleted)
                .OrderBy(u => u.Facility.Name).ThenBy(u => u.UnitType)
                .ToList();
            var items = units.Select(u =>
            {
                bool occupied = !u.IsActive && u.Id != currentUnitId;
                return new SelectListItem
                {
                    Value = u.Id.ToString(),
                    Text = string.Format("{0} ({1}): {2}, {3:0.##} m²{4}", u.Facility.Name, u.Facility.CCC != null ? u.Facility.CCC.CCCName : "",
                        u.UnitType, u.UnitSize, occupied ? " (occupied)" : ""),
                    Selected = u.Id == currentUnitId,
                    Disabled = occupied
                };
            }).ToList();
            ViewBag.FacilityUnits = items;
        }

        /// <summary>
        /// Keeps the unit's occupied flag in step with the lease (same flag AllocateSpace uses: IsActive = false means occupied).
        /// A lease that is Active occupies its unit; making the lease Inactive or moving it to another unit frees the old one,
        /// unless another active lease still points at it.
        /// </summary>
        private void SyncLeaseUnit(RE_Lease lease, int? previousUnitId)
        {
            bool occupies = !lease.IsDeleted && !string.Equals(lease.RecordStatus, RE_LeaseLookups.StatusInactive, StringComparison.OrdinalIgnoreCase);
            if (previousUnitId.HasValue && (previousUnitId != lease.RE_FacilityUnitId || !occupies))
            {
                bool stillUsed = db.RE_Leases.Any(l => l.Id != lease.Id && !l.IsDeleted && l.RE_FacilityUnitId == previousUnitId
                    && l.RecordStatus != RE_LeaseLookups.StatusInactive);
                var old = db.RE_FacilityUnits.Find(previousUnitId.Value);
                if (old != null && !stillUsed) { old.IsActive = true; old.ModifiedBySystemUserId = _systemUser?.Id; old.ModifiedDateTime = DateTime.Now; }
            }
            if (lease.RE_FacilityUnitId.HasValue && occupies)
            {
                var unit = db.RE_FacilityUnits.Find(lease.RE_FacilityUnitId.Value);
                if (unit != null && unit.IsActive) { unit.IsActive = false; unit.ModifiedBySystemUserId = _systemUser?.Id; unit.ModifiedDateTime = DateTime.Now; }
            }
        }

        private IQueryable<RE_Lease> ActiveLeases()
        {
            return db.RE_Leases.Where(l => !l.IsDeleted);
        }

        // GET: RealEstateAdmin/LeaseDashboard  (UCXX Step 3: Lease Administration > Lease Dashboard)
        public ActionResult LeaseDashboard()
        {
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            var today = DateTime.Today;
            var leases = ActiveLeases().ToList();
            var withStatus = leases.Select(l => new { Lease = l, Status = RE_LeaseLookups.DeriveDashboardStatus(l, today) }).ToList();

            // CCA x status grid, same layout as the spreadsheet "LEASE DASHBOARD" pivot, one row per current CCC (DPRE-Q08)
            var ccas = db.CCCs.Where(c => c.IsActive && !c.IsDeleted).OrderBy(c => c.CCCName).Select(c => c.CCCName).ToList()
                .Union(leases.Select(l => l.Cca).Where(c => !string.IsNullOrWhiteSpace(c)), StringComparer.OrdinalIgnoreCase)
                .ToList();
            var grid = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var cca in ccas)
                grid[cca] = RE_LeaseLookups.DashboardStatuses.ToDictionary(s => s, s => 0);
            const string noCca = "(No CCA)";
            foreach (var x in withStatus)
            {
                var key = string.IsNullOrWhiteSpace(x.Lease.Cca) ? noCca : x.Lease.Cca;
                if (!grid.ContainsKey(key)) grid[key] = RE_LeaseLookups.DashboardStatuses.ToDictionary(s => s, s => 0);
                grid[key][x.Status]++;
            }

            ViewBag.Grid = grid;
            ViewBag.StatusTotals = RE_LeaseLookups.DashboardStatuses.ToDictionary(s => s, s => withStatus.Count(x => x.Status == s));
            ViewBag.ClassificationTotals = withStatus
                .GroupBy(x => string.IsNullOrWhiteSpace(x.Lease.LeaseClassification) ? "(Not classified)" : x.Lease.LeaseClassification)
                .OrderByDescending(g => g.Count())
                .ToDictionary(g => g.Key, g => g.Count());
            ViewBag.TotalLeases = leases.Count;
            ViewBag.ExpiringIn90Days = withStatus.Count(x => x.Status == RE_LeaseLookups.StatusActive
                && (x.Lease.LeaseTerminationDate ?? x.Lease.LeaseEndDate).HasValue
                && (x.Lease.LeaseTerminationDate ?? x.Lease.LeaseEndDate).Value <= today.AddDays(90));
            ViewBag.AsAt = today;
            ViewBag.Alerts = RE_LeaseLookups.UpcomingAlerts(leases, today, 90);
            PopulateLeaseLookups();
            return View();
        }

        // GET: RealEstateAdmin/LeaseRegister
        public ActionResult LeaseRegister(string cca, string status, string classification, string q, string source, int page = 1)
        {
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            var query = ActiveLeases();
            if (!string.IsNullOrWhiteSpace(cca))
                query = cca == "(No CCA)" ? query.Where(l => l.Cca == null || l.Cca == "") : query.Where(l => l.Cca == cca);
            if (!string.IsNullOrWhiteSpace(classification))
                query = classification == "(Not classified)"
                    ? query.Where(l => l.LeaseClassification == null || l.LeaseClassification == "")
                    : query.Where(l => l.LeaseClassification == classification);
            if (!string.IsNullOrWhiteSpace(source))
                query = query.Where(l => l.Source == source);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                query = query.Where(l => l.LeaseReferenceNumber.Contains(term) || l.TenantName.Contains(term)
                    || l.PropertyCode.Contains(term) || l.TenantCode.Contains(term) || l.PhysicalStreetAddress.Contains(term)
                    || l.ContractReferenceNumber.Contains(term));
            }

            // Status is derived from dates, so filter it in memory (register is ~700 rows).
            var today = DateTime.Today;
            var list = query.OrderBy(l => l.LeaseReferenceNumber).ToList();
            if (!string.IsNullOrWhiteSpace(status))
                list = list.Where(l => RE_LeaseLookups.DeriveDashboardStatus(l, today) == status).ToList();

            page = Math.Max(1, page);
            ViewBag.TotalCount = list.Count;
            ViewBag.Page = page;
            ViewBag.PageCount = Math.Max(1, (int)Math.Ceiling(list.Count / (double)LeasePageSize));
            ViewBag.FilterCca = cca;
            ViewBag.FilterStatus = status;
            ViewBag.FilterClassification = classification;
            ViewBag.FilterQ = q;
            ViewBag.FilterSource = source;
            PopulateLeaseLookups();
            return View(list.Skip((page - 1) * LeasePageSize).Take(LeasePageSize).ToList());
        }

        // GET: RealEstateAdmin/LeaseDetails/5
        public ActionResult LeaseDetails(int id)
        {
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            var lease = ActiveLeases().Include(l => l.FacilityUnit).Include(l => l.FacilityUnit.Facility).FirstOrDefault(l => l.Id == id);
            if (lease == null) return HttpNotFound();
            ViewBag.History = db.RE_LeaseAudits.Where(a => a.Id == id).OrderByDescending(a => a.AuditId).Take(50).ToList();
            ViewBag.LeaseDocuments = LeaseDocuments(lease);
            ViewBag.LeaseDocumentTypes = LeaseDocumentTypes;
            return View(lease);
        }

        /// <summary>
        /// DPRE-Q21 (assumption): supporting documents can be attached to a lease record. Lease documents are linked by
        /// reference type rt_real_estate_lease; documents from the lease's application are listed with them (read-only).
        /// </summary>
        private static readonly string[] LeaseDocumentTypes =
        {
            "Signed Lease Agreement", "Memorandum of Agreement", "Municipal Item / Council Resolution", "Advert",
            "Addendum", "Correspondence", "Other"
        };

        private List<Document> LeaseDocuments(RE_Lease lease)
        {
            var leaseRefTypeId = db.ReferenceTypes.Where(r => r.Key == ReferenceTypeKeys.RealEstateLease).Select(r => (int?)r.Id).FirstOrDefault();
            var docs = db.Documents
                .Where(d => d.IsActive && !d.IsDeleted
                    && ((leaseRefTypeId != null && d.ReferenceTypeId == leaseRefTypeId && d.ReferenceId == lease.Id)
                        || (lease.RE_ApplicationId != null && d.RealEstateApplicationId == lease.RE_ApplicationId)))
                .OrderByDescending(d => d.CreatedDateTime)
                .ToList();
            foreach (var doc in docs.Where(d => d.FileId != null))
            {
                doc.File = new C8.eServices.Mvc.Models.File { Id = doc.FileId.Value, CreatedDateTime = doc.CreatedDateTime };
                doc.File.Data = SecureActionLinkExtension.Encrypt(string.Format("fileId={0}", doc.FileId));
            }
            return docs;
        }

        // POST: RealEstateAdmin/UploadLeaseDocument/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UploadLeaseDocument(int id, string documentType, string description, System.Web.HttpPostedFileBase leaseFile)
        {
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            var lease = ActiveLeases().FirstOrDefault(l => l.Id == id);
            if (lease == null) return HttpNotFound();

            var error = CheckLeaseDocument(leaseFile, documentType) ?? AttachLeaseDocument(lease, documentType, description, leaseFile);
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction("LeaseDetails", new { id });
            }
            db.SaveChanges();
            TempData["SuccessMessage"] = "Document uploaded to lease " + lease.LeaseReferenceNumber + ".";
            return RedirectToAction("LeaseDetails", new { id });
        }

        private static readonly string[] LeaseDocumentExtensions = { ".pdf", ".png", ".jpg", ".jpeg", ".doc", ".docx" };

        /// <summary>Checks one supporting document (FR6.10). Returns an error message, or null when it is fine.</summary>
        private static string CheckLeaseDocument(System.Web.HttpPostedFileBase file, string documentType)
        {
            var ext = (System.IO.Path.GetExtension(file?.FileName) ?? "").ToLowerInvariant();
            if (file == null || file.ContentLength == 0) return "Select a file to upload.";
            if (file.ContentLength > 10 * 1024 * 1024) return file.FileName + " is larger than 10 MB.";
            if (!LeaseDocumentExtensions.Contains(ext)) return file.FileName + ": upload a PDF, Word or image file.";
            if (!LeaseDocumentTypes.Contains(documentType)) return "Select the document type for " + file.FileName + ".";
            return null;
        }

        /// <summary>Adds the document to the lease (caller saves). Returns an error when lease documents are not set up.</summary>
        private string AttachLeaseDocument(RE_Lease lease, string documentType, string description, System.Web.HttpPostedFileBase file)
        {
            var refTypeId = db.ReferenceTypes.Where(r => r.Key == ReferenceTypeKeys.RealEstateLease).Select(r => (int?)r.Id).FirstOrDefault();
            if (refTypeId == null) return "Lease documents are not set up yet. Run DatabaseScripts/RE_LeaseDocuments_Setup.sql.";

            var fileId = SaveFile(file);
            var name = documentType + (string.IsNullOrWhiteSpace(description) ? "" : ": " + description.Trim());
            db.Documents.Add(new Document
            {
                ReferenceTypeId = refTypeId.Value,
                ReferenceId = lease.Id,
                FileId = fileId,
                DocumentName = name.Length > 250 ? name.Substring(0, 250) : name,
                LocationTypeId = db.LocationTypes.FirstOrDefault(l => l.Key == LocationTypeKeys.Database)?.Id ?? 3,
                StatusId = db.Status.First(st => st.Key == StatusKeys.DocumentUploaded).Id,
                DocumentCheckListId = db.DocumentCheckLists.FirstOrDefault(d => d.DocumentTypeId == 18)?.Id ?? 1,
                IsActive = true,
                IsDeleted = false,
                CreatedBySystemUserId = _systemUser?.Id,
                CreatedDateTime = DateTime.Now
            });
            return null;
        }

        // POST: RealEstateAdmin/RemoveLeaseDocument  (soft delete; only documents attached to the lease, not application documents)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult RemoveLeaseDocument(int id, int documentId)
        {
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            var refTypeId = db.ReferenceTypes.Where(r => r.Key == ReferenceTypeKeys.RealEstateLease).Select(r => (int?)r.Id).FirstOrDefault();
            var doc = db.Documents.FirstOrDefault(d => d.Id == documentId && d.ReferenceId == id && d.ReferenceTypeId == refTypeId && !d.IsDeleted);
            if (doc != null)
            {
                doc.IsDeleted = true;
                doc.IsActive = false;
                doc.ModifiedBySystemUserId = _systemUser?.Id;
                doc.ModifiedDateTime = DateTime.Now;
                db.SaveChanges();
                TempData["SuccessMessage"] = "Document removed.";
            }
            return RedirectToAction("LeaseDetails", new { id });
        }

        // GET: RealEstateAdmin/CaptureLease  (new)  or  /CaptureLease/5 (edit)
        public ActionResult CaptureLease(int? id)
        {
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();
            PopulateLeaseLookups();

            if (id.HasValue)
            {
                var lease = ActiveLeases().FirstOrDefault(l => l.Id == id.Value);
                if (lease == null) return HttpNotFound();
                PopulateLeaseUnits(lease.Id, lease.RE_FacilityUnitId);
                return View(lease);
            }
            PopulateLeaseUnits(0, null);
            return View(new RE_Lease { RecordStatus = RE_LeaseLookups.StatusActive, AgreementInPlace = true, ContactType = "Tenant" });
        }

        // POST: RealEstateAdmin/CaptureLease  (UCXX Steps 7-10: Submit, confirm, success, form ready for the next lease)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult CaptureLease(RE_Lease model, string submitAction, System.Web.HttpPostedFileBase[] leaseFiles, string[] leaseFileTypes, string[] leaseFileDescriptions)
        {
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            model.LeaseReferenceNumber = model.LeaseReferenceNumber?.Trim().ToUpperInvariant();
            if (model.Id == 0 && string.IsNullOrEmpty(model.LeaseReferenceNumber))
            {
                model.LeaseReferenceNumber = NextLeaseReferenceFor(model.LeaseClassification, model.AgreementInPlace, model.IsMemorandumOfAgreement);
                ModelState.Remove("LeaseReferenceNumber");
            }
            ValidateLease(model);

            // FR6.10: supporting documents can be attached while capturing. Rows left empty are ignored.
            var docs = new List<Tuple<System.Web.HttpPostedFileBase, string, string>>();
            for (int i = 0; leaseFiles != null && i < leaseFiles.Length; i++)
            {
                var f = leaseFiles[i];
                if (f == null || f.ContentLength == 0) continue;
                var type = leaseFileTypes != null && i < leaseFileTypes.Length ? leaseFileTypes[i] : null;
                var desc = leaseFileDescriptions != null && i < leaseFileDescriptions.Length ? leaseFileDescriptions[i] : null;
                var docError = CheckLeaseDocument(f, type);
                if (docError != null) ModelState.AddModelError("", docError);
                docs.Add(Tuple.Create(f, type, desc));
            }

            if (!ModelState.IsValid)
            {
                if (docs.Any()) ModelState.AddModelError("", "Files are not kept when the form has errors. Select the supporting documents again.");
                PopulateLeaseLookups();
                PopulateLeaseUnits(model.Id, model.RE_FacilityUnitId);
                return View(model);
            }

            var realEstateDeptId = db.ApplicationEntities.FirstOrDefault(ae => ae.Key == ApplicationEntityKeys.RealEstateDevelopment)?.Id;
            // CCA is picked from the CCC list; Cca keeps the name for the dashboard and register.
            model.Cca = model.CCCId.HasValue ? db.CCCs.Where(c => c.Id == model.CCCId.Value).Select(c => c.CCCName).FirstOrDefault() : null;

            string savedRef;
            bool isNew = model.Id == 0;
            int? previousUnitId = null;
            RE_Lease saved;
            if (isNew)
            {
                model.Source = RE_LeaseLookups.SourceCapture;
                model.DepartmentId = realEstateDeptId;
                model.CreatedBySystemUserId = _systemUser?.Id;
                model.CreatedDateTime = DateTime.Now;
                model.ModifiedBySystemUserId = _systemUser?.Id;
                model.ModifiedDateTime = DateTime.Now;
                db.RE_Leases.Add(model);
                savedRef = model.LeaseReferenceNumber;
                saved = model;
            }
            else
            {
                var existing = ActiveLeases().FirstOrDefault(l => l.Id == model.Id);
                if (existing == null) return HttpNotFound();
                previousUnitId = existing.RE_FacilityUnitId;
                // Keep system fields; copy everything the form posts.
                var keep = new { existing.Source, existing.DepartmentId, existing.CreatedBySystemUserId, existing.CreatedDateTime, existing.RE_ApplicationId, existing.IsActive, existing.IsLocked };
                db.Entry(existing).CurrentValues.SetValues(model);
                existing.Source = keep.Source;
                existing.DepartmentId = keep.DepartmentId ?? realEstateDeptId;
                existing.CreatedBySystemUserId = keep.CreatedBySystemUserId;
                existing.CreatedDateTime = keep.CreatedDateTime;
                existing.RE_ApplicationId = keep.RE_ApplicationId;
                existing.IsActive = keep.IsActive;
                existing.IsLocked = keep.IsLocked;
                existing.IsDeleted = false;
                existing.ModifiedBySystemUserId = _systemUser?.Id;
                existing.ModifiedDateTime = DateTime.Now;
                savedRef = existing.LeaseReferenceNumber;
                saved = existing;
            }

            db.SaveChanges();   // the lease needs its Id before documents can point at it

            foreach (var d in docs)
            {
                var attachError = AttachLeaseDocument(saved, d.Item2, d.Item3, d.Item1);
                if (attachError != null) { TempData["ErrorMessage"] = attachError; break; }
            }
            SyncLeaseUnit(saved, previousUnitId);
            db.SaveChanges();

            TempData["SuccessMessage"] = string.Format("Lease record {0} has been confirmed and saved{1}.", savedRef,
                docs.Any() ? string.Format(" with {0} supporting document{1}", docs.Count, docs.Count == 1 ? "" : "s") : "");
            // UCXX Step 10: success, then the capture screen is ready for another lease. Edits go back to the details page.
            if (!isNew && submitAction != "new")
                return RedirectToAction("LeaseDetails", new { id = model.Id });
            return RedirectToAction("CaptureLease", new { id = (int?)null });
        }

        private string NextLeaseReferenceFor(string classification, bool agreementInPlace, bool isMoa)
        {
            var series = RE_LeaseLookups.LeaseReferenceSeries(classification, agreementInPlace, isMoa);
            var existing = db.RE_Leases.Where(l => l.LeaseReferenceNumber.StartsWith(series)).Select(l => l.LeaseReferenceNumber).ToList();
            return RE_LeaseLookups.NextLeaseReference(series, existing);
        }

        /// <summary>
        /// ASSUMPTION (DPRE-Q02): UCXX also covers new leases coming out of the application workflow. When the lease details of an
        /// approved application are captured (RE_UC025), the lease register record is created or updated from the application.
        /// </summary>
        private void UpsertLeaseFromApplication(RE_Application app)
        {
            var lease = db.RE_Leases.FirstOrDefault(l => l.RE_ApplicationId == app.Id && !l.IsDeleted);
            bool isNew = lease == null;
            var site = db.RE_ApplicationSiteDetails.FirstOrDefault(s => s.RE_ApplicationId == app.Id);
            var classification = RE_LeaseLookups.FindLeaseApplicationType(app.LeaseType)?.Name ?? "Business Hub";
            var ccc = db.CCCs.Find(app.CCCId);

            if (isNew)
            {
                lease = new RE_Lease
                {
                    RE_ApplicationId = app.Id,
                    Source = RE_LeaseLookups.SourceApplication,
                    DepartmentId = app.DepartmentId,
                    RecordStatus = RE_LeaseLookups.StatusActive,
                    AgreementInPlace = true,
                    ContactType = "Tenant",
                    CreatedBySystemUserId = _systemUser?.Id,
                    CreatedDateTime = DateTime.Now,
                    LeaseReferenceNumber = NextLeaseReferenceFor(classification, true, false)
                };
                db.RE_Leases.Add(lease);
            }

            var previousUnitId = lease.RE_FacilityUnitId;
            if (app.SelectedFacilityUnitId.HasValue) lease.RE_FacilityUnitId = app.SelectedFacilityUnitId;
            if (string.IsNullOrEmpty(lease.ApplicationType)) lease.ApplicationType = "New Lease";
            lease.ContractReferenceNumber = app.UniqueTenancyLeaseNumber;
            lease.LeaseClassification = classification;
            lease.LeaseTerm = "Lease Agreement";
            lease.PhysicalStreetAddress = app.PropertyAddress;
            lease.PhysicalBuildingNumberAndName = app.SelectedFacility != null ? app.SelectedFacility.Name : app.ErfFarmNumber;
            lease.CCCId = app.CCCId;
            lease.Cca = ccc != null ? ccc.CCCName : null;
            lease.LeaseDetailsAndPurpose = string.Format("{0}. Application {1}.", app.PurposeOfLease, app.ApplicationReferenceNumber);
            lease.LeasedAreaSqm = site != null ? (site.TotalExtentSqm ?? ((site.AreaGroundSqm ?? 0) + (site.AreaOnStructureSqm ?? 0))) : (decimal?)null;
            lease.LeaseStartDate = app.LeaseStartDate;
            lease.LeaseEndDate = app.LeaseEndDate;
            lease.EscalationDate = app.LeaseStartDate.HasValue ? app.LeaseStartDate.Value.AddYears(1) : (DateTime?)null;
            lease.EscalationTerms = app.LeaseEscalationTerms;
            lease.PaymentFrequency = app.LeasePaymentFrequency;
            lease.MonthlyRental = app.CalculatedMonthlyRental;
            // DPRE-Q11: escalation % comes from the facility category set up in the Administrator console,
            // unless the Property Officer has already captured one on the lease.
            if (lease.EscalationPercentage == null && app.SelectedFacilityUnitId.HasValue)
                lease.EscalationPercentage = db.RE_FacilityUnits.Where(u => u.Id == app.SelectedFacilityUnitId.Value)
                    .Select(u => u.FacilityCategory.EscalationPercentage).FirstOrDefault();
            lease.DepositHeld = app.LeaseDepositAmount;
            lease.TenantName = string.IsNullOrWhiteSpace(app.EntityName) ? "(Not captured)" : app.EntityName;
            lease.ApplicantType = app.ApplicantType;
            lease.RegistrationNumber = app.CompanyRegistrationNumber;
            lease.VatRegistrationNumber = app.VatRegistrationNumber;
            lease.DomiciliumStreetAddress = app.EntityRegisteredAddress;
            lease.DomiciliumPostalCode = app.EntityRegisteredPostalCode;
            lease.BillingContactName = app.AuthorizedRepresentativeName ?? app.EntityName;
            lease.BillingStreetAddress = site != null ? site.PostalAddress : app.EntityRegisteredAddress;
            lease.BillingMobile1 = app.EntityMobile;
            lease.BillingTelephone1 = app.EntityTelephone;
            lease.BillingFax1 = app.EntityFax;
            lease.BillingEmail1 = app.EntityEmail;
            lease.LeaseContactName = app.AuthorizedRepresentativeName ?? app.EntityName;
            lease.LeaseContactMobile1 = app.EntityMobile;
            lease.LeaseContactEmail1 = app.EntityEmail;
            lease.ModifiedBySystemUserId = _systemUser?.Id;
            lease.ModifiedDateTime = DateTime.Now;
            TruncateToMaxLength(lease);   // application fields are longer than some register columns
            db.SaveChanges();
            if (!isNew) SyncLeaseUnit(lease, previousUnitId);   // a new lease's unit was already marked occupied by AllocateSpace
            db.SaveChanges();
        }

        private static void TruncateToMaxLength(object entity)
        {
            foreach (var p in entity.GetType().GetProperties().Where(x => x.PropertyType == typeof(string) && x.CanWrite))
            {
                var max = p.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.MaxLengthAttribute), true)
                    .Cast<System.ComponentModel.DataAnnotations.MaxLengthAttribute>().FirstOrDefault();
                var v = p.GetValue(entity) as string;
                if (max != null && v != null && v.Length > max.Length) p.SetValue(entity, v.Substring(0, max.Length));
            }
        }

        private void ValidateLease(RE_Lease model)
        {
            foreach (var e in LeaseRuleErrors(model, true))
                ModelState.AddModelError(e.Key, e.Value);
        }

        /// <summary>
        /// UCXX field rules, shared by Capture Lease and the spreadsheet onboarding so both accept the same records.
        /// Key = field name, Value = message.
        /// </summary>
        private List<KeyValuePair<string, string>> LeaseRuleErrors(RE_Lease model, bool checkDatabase)
        {
            var errors = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, m) => errors.Add(new KeyValuePair<string, string>(k, m));

            if (string.IsNullOrWhiteSpace(model.LeaseReferenceNumber))
                add("LeaseReferenceNumber", "Lease Reference Number is required.");
            else if (checkDatabase && ActiveLeases().Any(l => l.LeaseReferenceNumber == model.LeaseReferenceNumber && l.Id != model.Id))
                add("LeaseReferenceNumber", "Lease Reference Number " + model.LeaseReferenceNumber + " already exists. It must be unique.");

            if (string.IsNullOrWhiteSpace(model.TenantName))
                add("TenantName", "Tenant Name is required.");
            if (string.IsNullOrWhiteSpace(model.LeaseClassification))
                add("LeaseClassification", "Select a Lease Classification.");
            else if (!RE_LeaseLookups.Classifications.Contains(model.LeaseClassification))
                add("LeaseClassification", "Lease Classification must be one of: " + string.Join(", ", RE_LeaseLookups.Classifications) + ".");
            if (!string.IsNullOrEmpty(model.LeaseTerm) && !RE_LeaseLookups.LeaseTerms.Contains(model.LeaseTerm))
                add("LeaseTerm", "Lease Term \"" + model.LeaseTerm + "\" is not in the list.");
            if (!string.IsNullOrEmpty(model.ApplicantType) && !RE_LeaseLookups.ApplicantTypes.Contains(model.ApplicantType))
                add("ApplicantType", "Applicant Type \"" + model.ApplicantType + "\" is not in the list.");
            if (!string.IsNullOrEmpty(model.ApplicationType) && !RE_LeaseLookups.ApplicationTypes.Contains(model.ApplicationType))
                add("ApplicationType", "Application Type \"" + model.ApplicationType + "\" is not in the list.");
            if (model.LeaseStartDate.HasValue && model.LeaseEndDate.HasValue && model.LeaseEndDate < model.LeaseStartDate)
                add("LeaseEndDate", "Lease End Date cannot be before the Lease Start Date.");
            if (model.LeaseIndefinite && model.LeaseEndDate.HasValue)
                add("LeaseEndDate", "An indefinite lease should not have an end date. Clear the end date or untick Lease Indefinite.");
            if (model.ApplicantType == "Other" && string.IsNullOrWhiteSpace(model.ApplicantTypeOther))
                add("ApplicantTypeOther", "Please specify the applicant type.");
            if (model.ContactType == "Authorised Representative" && string.IsNullOrWhiteSpace(model.AuthorisedRepresentative))
                add("AuthorisedRepresentative", "Enter the Authorised Representative's full name.");
            if (model.LeasedAreaSqm.HasValue && model.LeasedAreaSqm < 0)
                add("LeasedAreaSqm", "Leased Area cannot be negative.");
            if (model.DepositHeld.HasValue && model.DepositHeld < 0)
                add("DepositHeld", "Deposit Held cannot be negative.");
            if (model.TerminationNoticePeriodMonths.HasValue && (model.TerminationNoticePeriodMonths < 0 || model.TerminationNoticePeriodMonths > 120))
                add("TerminationNoticePeriodMonths", "Notice period must be between 0 and 120 months.");
            if (checkDatabase && model.RE_FacilityUnitId.HasValue
                && !string.Equals(model.RecordStatus, RE_LeaseLookups.StatusInactive, StringComparison.OrdinalIgnoreCase))
            {
                var other = ActiveLeases().Where(l => l.RE_FacilityUnitId == model.RE_FacilityUnitId && l.Id != model.Id
                    && l.RecordStatus != RE_LeaseLookups.StatusInactive).Select(l => l.LeaseReferenceNumber).FirstOrDefault();
                if (other != null)
                    add("RE_FacilityUnitId", "This unit is already linked to active lease " + other + ".");
            }
            return errors;
        }

        /// <summary>
        /// UC05 Scenarios 2-4: shows the Outdoor Advertising / Telecommunications / Leasehold answers on back-office screens.
        /// Renders nothing for Business Hub applications.
        /// </summary>
        [ChildActionOnly]
        public ActionResult SiteDetailsPanel(int applicationId)
        {
            var site = db.RE_ApplicationSiteDetails.FirstOrDefault(s => s.RE_ApplicationId == applicationId && !s.IsDeleted);
            if (site == null) return new EmptyResult();
            return PartialView("_RE_SiteDetailsPanel", site);
        }
    }
}
