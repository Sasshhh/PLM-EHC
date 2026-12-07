using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Mvc;
using C8.eServices.Mvc.Keys;
using C8.eServices.Mvc.Models;
using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace C8.eServices.Mvc.Controllers
{
    /// <summary>
    /// DPRE UCXX main scenario: "Ability to capture existing leases (from Archibus or Spreadsheet Registers)".
    /// Besides capturing one lease at a time (CaptureLease), the Property Officer can onboard many existing leases at once:
    /// upload a filled-in template (or a register saved as .xlsx with the same column names), check every row on a
    /// preview, then confirm. Rows follow the same rules as Capture Lease (LeaseRuleErrors). Nothing is imported
    /// automatically; the Master Data workbook is only a sample (DPRE-Q03).
    /// </summary>
    public partial class RealEstateAdminController
    {
        /// <summary>
        /// Sash 7 Dec 2026: keep the spreadsheet onboarding code, but switched off (no menu, no buttons, pages return 404).
        /// Set to true to switch it back on; the menu item and buttons appear again by themselves.
        /// </summary>
        public const bool LeaseOnboardingEnabled = false;

        private const string OnboardSessionKey = "RE_LeaseOnboardBatch";
        private const int OnboardMaxRows = 5000;

        /// <summary>One column of the onboarding template: the RE_Lease property, the SDS label, and other header names accepted.</summary>
        private class OnboardColumn
        {
            public string Property;
            public string Header;
            public string[] Aliases;
            public OnboardColumn(string property, string header, params string[] aliases) { Property = property; Header = header; Aliases = aliases; }
        }

        // Order = UCXX Step 5 field order. Aliases cover the column names of the existing spreadsheet register (Master Data
        // Report). Where the register repeats a name (Suburb, Town, Postal Code, Comments, phone numbers) the first one
        // belongs to the earlier field, as in the register.
        private static readonly OnboardColumn[] OnboardColumns =
        {
            new OnboardColumn("ContractReferenceNumber", "Contract Reference Number"),
            new OnboardColumn("LeaseReferenceNumber", "Lease Reference Number (Unique)", "Lease Ref Number (Unique)", "Lease Reference Number", "Lease Ref Number"),
            new OnboardColumn("SolarAccountNumber", "SOLAR Account Number", "SOLAR Acc No"),
            new OnboardColumn("PropertyCode", "Property Code"),
            new OnboardColumn("HigherLevelPropertyCode", "Higher Level Property Code"),
            new OnboardColumn("PhysicalBuildingNumberAndName", "Building Number and Name (Physical Address)"),
            new OnboardColumn("InvoiceClarification", "Invoice Clarification"),
            new OnboardColumn("PhysicalStreetAddress", "Street Address (Physical Address)"),
            new OnboardColumn("Cca", "CCA", "Customer Care Area", "CCC"),
            new OnboardColumn("LeaseClassification", "Lease Classification *"),
            new OnboardColumn("LeaseDetailsAndPurpose", "Lease Details & Purpose for Use", "Lease Details and Purpose for Use", "Comments"),
            new OnboardColumn("LeasedAreaSqm", "Leased Area (Size m2)", "Leased Area (Size)", "Leased Area", "Area - Manual"),
            new OnboardColumn("AgreementInPlace", "Lease/User Agreement in Place? (Yes/No)", "Lease/User Agreement in Place?", "Lease Agreement in Place?"),
            new OnboardColumn("RecordStatus", "Status (Active/Inactive)", "Status", "Active/Inactive?", "Active/Inactive"),
            new OnboardColumn("ArchibusInvoice", "Archibus/Other Invoice (Yes/No)", "Archibus/Other Invoice", "Archibus Invoice"),
            new OnboardColumn("IsMemorandumOfAgreement", "Memorandum of Agreement (Yes/No)", "Memorandum of Agreement", "MOA"),
            new OnboardColumn("LeaseTerm", "Lease Term"),
            new OnboardColumn("LeaseStartDate", "Lease Start Date"),
            new OnboardColumn("EscalationDate", "Escalation Date"),
            new OnboardColumn("LeaseEndDate", "Lease End Date"),
            new OnboardColumn("LeaseTerminationDate", "Lease Termination Date", "Lease End/Termination Date"),
            new OnboardColumn("LeaseIndefinite", "Lease Indefinite (Yes/No)", "Lease Indefinite"),
            new OnboardColumn("TerminationNoticePeriodMonths", "Lease Termination Notice Period (Months)", "Lease Termination Notice Period"),
            new OnboardColumn("Legal", "Legal (Yes/No)", "Legal"),
            new OnboardColumn("PortfolioManager", "Portfolio Manager"),
            new OnboardColumn("PropertyManager", "Property Manager"),
            new OnboardColumn("CollectionManager", "Collection Manager"),
            new OnboardColumn("EscalationAlertsRecipient", "Escalation Alerts Recipient", "Alert To"),
            new OnboardColumn("EscalationTerms", "Escalation Terms"),
            new OnboardColumn("EscalationPercentage", "Escalation %", "Escalation Percentage"),
            new OnboardColumn("FinancialOfficer", "Financial Officer"),
            new OnboardColumn("VenusRentalAccountNumber", "Venus Rental Account Number", "Venus Rental Acc No"),
            new OnboardColumn("MonthlyRental", "Amount (Monthly Rental)", "Amount", "Monthly Rental"),
            new OnboardColumn("DepositHeld", "Deposit Held", "Deposit held : Amount"),
            new OnboardColumn("PaymentFrequency", "Payment Frequency"),
            new OnboardColumn("ApplicantType", "Applicant Type", "Company or Individual"),
            new OnboardColumn("ApplicantTypeOther", "Applicant Type Other (please specify)", "Other, please specify"),
            new OnboardColumn("ApplicationType", "Application Type"),
            new OnboardColumn("RegistrationNumber", "Registration Number", "ID/Company Reg No"),
            new OnboardColumn("VatRegistrationNumber", "VAT Registration Number", "VAT Reg Number"),
            new OnboardColumn("TenantName", "Tenant Name *", "Tenant Name"),
            new OnboardColumn("TenantCode", "Tenant Code"),
            new OnboardColumn("DomiciliumBuildingNumberAndName", "Building Number and Name (Domicilia)"),
            new OnboardColumn("DomiciliumStreetAddress", "Street Address (Domicilia)", "Street Address (No POBOX)"),
            new OnboardColumn("DomiciliumSuburb", "Suburb (Domicilia)", "Suburb"),
            new OnboardColumn("DomiciliumTown", "Town/CCA (Domicilia)", "Town"),
            new OnboardColumn("DomiciliumPostalCode", "Postal Code (Domicilia)", "Postal Code"),
            new OnboardColumn("AdditionalComments", "Additional Comments", "Comments"),
            new OnboardColumn("ContactType", "Contact Type (Tenant/Authorised Representative)", "Contact Type"),
            new OnboardColumn("BillingContactName", "Billing Contact Name"),
            new OnboardColumn("BillingContactSurname", "Billing Contact Surname"),
            new OnboardColumn("AuthorisedRepresentative", "Authorised Representative Full Name", "Representative"),
            new OnboardColumn("BillingBuildingNumberAndName", "Billing Address Building Number and Name", "Building Number and Name (Billing Address)"),
            new OnboardColumn("BillingStreetAddress", "Billing Address (Street Address/Private Bag)", "Street Address/Private Bag(Billing address)"),
            new OnboardColumn("BillingSuburb", "Billing Suburb", "Suburb"),
            new OnboardColumn("BillingTown", "Billing Town/CCA", "Town"),
            new OnboardColumn("BillingPostalCode", "Billing Postal Code", "Postal Code"),
            new OnboardColumn("BillingMobile1", "Billing Contact Mobile Number 1", "Billing Contact Cell Number"),
            new OnboardColumn("BillingMobile2", "Billing Contact Mobile Number 2", "Billing Contact Cell Number 2"),
            new OnboardColumn("BillingTelephone1", "Billing Contact Telephone Number 1", "Billing Contact Telephone Number"),
            new OnboardColumn("BillingTelephone2", "Billing Contact Telephone Number 2"),
            new OnboardColumn("BillingFax1", "Billing Contact Fax Number 1", "Fax Number"),
            new OnboardColumn("BillingFax2", "Billing Contact Fax Number 2"),
            new OnboardColumn("BillingEmail1", "Billing Contact E-mail Address 1", "Billing Contact Email Address 1"),
            new OnboardColumn("BillingEmail2", "Billing Contact E-mail Address 2", "Billing Contact Email Address 2"),
            new OnboardColumn("LeaseContactName", "Lease Contact Name"),
            new OnboardColumn("LeaseContactSurname", "Lease Contact Surname"),
            new OnboardColumn("LeaseContactMobile1", "Lease Contact Mobile Number 1", "Lease Contact Cell Number"),
            new OnboardColumn("LeaseContactMobile2", "Lease Contact Mobile Number 2", "Lease Contact Cell Number 2"),
            new OnboardColumn("LeaseContactTelephone1", "Lease Contact Telephone Number 1", "Lease Contact Telephone Number"),
            new OnboardColumn("LeaseContactTelephone2", "Lease Contact Telephone Number 2"),
            new OnboardColumn("LeaseContactFax1", "Lease Fax Number 1", "Lease Contact Fax Number"),
            new OnboardColumn("LeaseContactEmail1", "Lease Contact E-mail Address 1", "Lease Contact Email Address 1"),
            new OnboardColumn("LeaseContactEmail2", "Lease Contact E-mail Address 2", "Lease Contact Email Address 2"),
        };

        /// <summary>A row read from the uploaded file, with its problems. Kept in session between preview and confirm.</summary>
        public class LeaseOnboardRow
        {
            public int RowNumber { get; set; }
            public RE_Lease Lease { get; set; }
            public List<string> Errors { get; set; }
            public List<string> Notes { get; set; }
            /// <summary>Fields that already have a "could not read" error, so the field rules do not repeat them.</summary>
            public HashSet<string> ErrorFields = new HashSet<string>();
            public bool IsValid { get { return Errors.Count == 0; } }
        }

        public class LeaseOnboardBatch
        {
            public string Token { get; set; }
            public string FileName { get; set; }
            public string SheetName { get; set; }
            public List<string> ColumnsFound { get; set; }
            public List<string> ColumnsIgnored { get; set; }
            public List<LeaseOnboardRow> Rows { get; set; }
        }

        private static string NormaliseHeader(string h)
        {
            return Regex.Replace((h ?? "").ToLowerInvariant().Replace("e-mail", "email"), "[^a-z0-9]", "");
        }

        // GET: RealEstateAdmin/OnboardLeases
        public ActionResult OnboardLeases()
        {
            if (!LeaseOnboardingEnabled) return HttpNotFound();
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();
            PopulateLeaseLookups();
            return View("OnboardLeases", Session[OnboardSessionKey] as LeaseOnboardBatch);
        }

        // GET: RealEstateAdmin/LeaseOnboardingTemplate  (blank .xlsx with the UCXX columns and dropdowns)
        public ActionResult LeaseOnboardingTemplate()
        {
            if (!LeaseOnboardingEnabled) return HttpNotFound();
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            var ccas = db.CCCs.Where(c => c.IsActive && !c.IsDeleted).OrderBy(c => c.CCCName).Select(c => c.CCCName).ToList();
            return File(BuildOnboardTemplate(ccas), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "DPRE_Lease_Onboarding_Template.xlsx");
        }

        /// <summary>Builds the onboarding template: a Leases sheet (UCXX columns, dropdowns) and a Lists sheet with the allowed values.</summary>
        internal static byte[] BuildOnboardTemplate(List<string> ccas)
        {
            var lists = new Dictionary<string, IEnumerable<string>>
            {
                { "LeaseClassification", RE_LeaseLookups.Classifications },
                { "Cca", ccas },
                { "LeaseTerm", RE_LeaseLookups.LeaseTerms },
                { "RecordStatus", RE_LeaseLookups.RecordStatuses },
                { "ApplicantType", RE_LeaseLookups.ApplicantTypes },
                { "ApplicationType", RE_LeaseLookups.ApplicationTypes },
                { "ContactType", RE_LeaseLookups.ContactTypes },
                { "PaymentFrequency", RE_LeaseLookups.PaymentFrequencies },
            };
            var yesNo = new[] { "AgreementInPlace", "ArchibusInvoice", "IsMemorandumOfAgreement", "LeaseIndefinite", "Legal" };
            var dates = new[] { "LeaseStartDate", "EscalationDate", "LeaseEndDate", "LeaseTerminationDate" };

            using (var pkg = new ExcelPackage())
            {
                var ws = pkg.Workbook.Worksheets.Add("Leases");
                var lw = pkg.Workbook.Worksheets.Add("Lists");
                int listCol = 1;
                var listRanges = new Dictionary<string, string>();
                foreach (var kv in lists.Concat(new[] { new KeyValuePair<string, IEnumerable<string>>("YesNo", new[] { "Yes", "No" }) }))
                {
                    var values = kv.Value.ToList();
                    lw.Cells[1, listCol].Value = kv.Key == "YesNo" ? "Yes/No" : OnboardColumns.First(c => c.Property == kv.Key).Header.TrimEnd(' ', '*');
                    lw.Cells[1, listCol].Style.Font.Bold = true;
                    for (int i = 0; i < values.Count; i++) lw.Cells[i + 2, listCol].Value = values[i];
                    var colLetter = ExcelCellAddress.GetColumnLetter(listCol);
                    listRanges[kv.Key] = string.Format("Lists!${0}$2:${0}${1}", colLetter, Math.Max(2, values.Count + 1));
                    lw.Column(listCol).Width = 34;
                    listCol++;
                }

                for (int c = 0; c < OnboardColumns.Length; c++)
                {
                    var col = OnboardColumns[c];
                    var cell = ws.Cells[1, c + 1];
                    cell.Value = col.Header;
                    cell.Style.Font.Bold = true;
                    cell.Style.Font.Color.SetColor(System.Drawing.Color.White);
                    cell.Style.Fill.PatternType = ExcelFillStyle.Solid;
                    cell.Style.Fill.BackgroundColor.SetColor(System.Drawing.ColorTranslator.FromHtml("#1F6B3A"));
                    cell.Style.WrapText = true;
                    ws.Column(c + 1).Width = col.Header.Length > 30 ? 34 : 22;

                    string range = null;
                    if (listRanges.ContainsKey(col.Property)) range = listRanges[col.Property];
                    else if (yesNo.Contains(col.Property)) range = listRanges["YesNo"];
                    var colLetter = ExcelCellAddress.GetColumnLetter(c + 1);
                    if (range != null)
                    {
                        var dv = ws.DataValidations.AddListValidation(string.Format("{0}2:{0}{1}", colLetter, OnboardMaxRows + 1));
                        dv.Formula.ExcelFormula = range;
                        dv.ShowErrorMessage = true;
                        dv.ErrorTitle = col.Header.TrimEnd(' ', '*');
                        dv.Error = "Pick a value from the list.";
                    }
                    if (dates.Contains(col.Property))
                        ws.Cells[string.Format("{0}2:{0}{1}", colLetter, OnboardMaxRows + 1)].Style.Numberformat.Format = "yyyy/mm/dd";
                }
                ws.Row(1).Height = 45;
                ws.View.FreezePanes(2, 3);

                return pkg.GetAsByteArray();
            }
        }

        // POST: RealEstateAdmin/OnboardLeases  (upload, read and check every row; nothing is saved yet)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult OnboardLeases(HttpPostedFileBase registerFile, int? defaultCccId)
        {
            if (!LeaseOnboardingEnabled) return HttpNotFound();
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            Session.Remove(OnboardSessionKey);
            var ext = (System.IO.Path.GetExtension(registerFile?.FileName) ?? "").ToLowerInvariant();
            string error = null;
            if (registerFile == null || registerFile.ContentLength == 0) error = "Select the filled-in lease register (.xlsx) to upload.";
            else if (ext != ".xlsx") error = "Upload an Excel .xlsx file. If the register is an older .xls file, open it in Excel and save it as .xlsx first.";
            else if (registerFile.ContentLength > 15 * 1024 * 1024) error = "The file is larger than 15 MB.";
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
                return RedirectToAction("OnboardLeases");
            }

            LeaseOnboardBatch batch;
            try
            {
                batch = ReadOnboardFile(registerFile, defaultCccId);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = "The file could not be read: " + ex.Message;
                return RedirectToAction("OnboardLeases");
            }
            if (batch == null)
            {
                TempData["ErrorMessage"] = "No lease columns were found. The first rows of the sheet must hold the column names from the template (for example \"Lease Reference Number (Unique)\" and \"Tenant Name\").";
                return RedirectToAction("OnboardLeases");
            }
            if (!batch.Rows.Any())
            {
                TempData["ErrorMessage"] = "The sheet has the lease columns but no lease rows.";
                return RedirectToAction("OnboardLeases");
            }
            Session[OnboardSessionKey] = batch;
            return RedirectToAction("OnboardLeases");
        }

        // POST: RealEstateAdmin/ConfirmOnboardLeases  (UCXX Steps 7-10 for the whole file: confirm, save, success)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ConfirmOnboardLeases(string token)
        {
            if (!LeaseOnboardingEnabled) return HttpNotFound();
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Initialise();

            var batch = Session[OnboardSessionKey] as LeaseOnboardBatch;
            if (batch == null || batch.Token != token)
            {
                TempData["ErrorMessage"] = "This upload has expired or was already imported. Upload the file again.";
                return RedirectToAction("OnboardLeases");
            }

            var realEstateDeptId = db.ApplicationEntities.FirstOrDefault(ae => ae.Key == ApplicationEntityKeys.RealEstateDevelopment)?.Id;
            var existingRefs = new HashSet<string>(ActiveLeases().Select(l => l.LeaseReferenceNumber), StringComparer.OrdinalIgnoreCase);
            int imported = 0, skipped = 0;
            var now = DateTime.Now;
            foreach (var row in batch.Rows.Where(r => r.IsValid))
            {
                var lease = row.Lease;
                if (!string.IsNullOrEmpty(lease.LeaseReferenceNumber) && existingRefs.Contains(lease.LeaseReferenceNumber)) { skipped++; continue; }
                if (string.IsNullOrEmpty(lease.LeaseReferenceNumber))
                {
                    // Number in memory so several new numbers in one file do not clash before saving.
                    var series = RE_LeaseLookups.LeaseReferenceSeries(lease.LeaseClassification, lease.AgreementInPlace, lease.IsMemorandumOfAgreement);
                    lease.LeaseReferenceNumber = RE_LeaseLookups.NextLeaseReference(series, existingRefs.Where(r => r.StartsWith(series)));
                }
                existingRefs.Add(lease.LeaseReferenceNumber);
                lease.Source = RE_LeaseLookups.SourceOnboarded;
                lease.DepartmentId = realEstateDeptId;
                lease.IsActive = true;
                lease.IsDeleted = false;
                lease.CreatedBySystemUserId = _systemUser?.Id;
                lease.CreatedDateTime = now;
                lease.ModifiedBySystemUserId = _systemUser?.Id;
                lease.ModifiedDateTime = now;
                db.RE_Leases.Add(lease);
                imported++;
                if (imported % 100 == 0) db.SaveChanges();
            }
            db.SaveChanges();
            Session.Remove(OnboardSessionKey);

            int notImported = batch.Rows.Count(r => !r.IsValid);
            TempData["SuccessMessage"] = string.Format("{0} existing lease{1} onboarded from {2}.{3}{4}", imported, imported == 1 ? "" : "s", batch.FileName,
                notImported > 0 ? string.Format(" {0} row{1} with problems were not imported; fix them and upload them again.", notImported, notImported == 1 ? "" : "s") : "",
                skipped > 0 ? string.Format(" {0} row{1} skipped because the lease reference was captured meanwhile.", skipped, skipped == 1 ? "" : "s") : "");
            return RedirectToAction("LeaseRegister", new { source = RE_LeaseLookups.SourceOnboarded });
        }

        // POST: RealEstateAdmin/CancelOnboardLeases
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult CancelOnboardLeases()
        {
            if (!LeaseOnboardingEnabled) return HttpNotFound();
            var denied = EnsureLeaseAdmin();
            if (denied != null) return denied;
            Session.Remove(OnboardSessionKey);
            TempData["SuccessMessage"] = "Upload cancelled. Nothing was saved.";
            return RedirectToAction("OnboardLeases");
        }

        private LeaseOnboardBatch ReadOnboardFile(HttpPostedFileBase file, int? defaultCccId)
        {
            var cccs = db.CCCs.Where(c => !c.IsDeleted).Select(c => new { c.Id, c.CCCName }).ToList()
                .Select(c => new KeyValuePair<int, string>(c.Id, c.CCCName)).ToList();
            var dbRefs = new HashSet<string>(ActiveLeases().Select(l => l.LeaseReferenceNumber), StringComparer.OrdinalIgnoreCase);
            using (var pkg = new ExcelPackage(file.InputStream))
            {
                return ParseOnboardWorkbook(pkg, System.IO.Path.GetFileName(file.FileName), cccs, defaultCccId, dbRefs, m => LeaseRuleErrors(m, false));
            }
        }

        /// <summary>
        /// Reads the first sheet that has lease column names. No database access, so it can be tested on its own.
        /// cccs = Id and name of each Customer Care Area; dbRefs = lease references already in the register.
        /// </summary>
        internal static LeaseOnboardBatch ParseOnboardWorkbook(ExcelPackage pkg, string fileName, List<KeyValuePair<int, string>> cccs, int? defaultCccId,
            HashSet<string> dbRefs, Func<RE_Lease, List<KeyValuePair<string, string>>> rules)
        {
            var defaultCcc = defaultCccId.HasValue ? cccs.Where(c => c.Key == defaultCccId.Value).Select(c => (KeyValuePair<int, string>?)c).FirstOrDefault() : null;
            {
                foreach (var ws in pkg.Workbook.Worksheets)
                {
                    if (ws.Dimension == null) continue;
                    int lastCol = ws.Dimension.End.Column, lastRow = ws.Dimension.End.Row;

                    // Find the header row: the first of the top 10 rows that names the lease reference or tenant name.
                    int headerRow = 0;
                    for (int r = 1; r <= Math.Min(10, lastRow) && headerRow == 0; r++)
                        for (int c = 1; c <= lastCol; c++)
                        {
                            var n = NormaliseHeader(ws.Cells[r, c].Text);
                            if (n.StartsWith("leasereferencenumber") || n.StartsWith("leaserefnumber") || n == "tenantname") { headerRow = r; break; }
                        }
                    if (headerRow == 0) continue;

                    // Map columns: each header takes the first matching field not yet taken (handles repeated names).
                    var map = new Dictionary<int, OnboardColumn>();
                    var taken = new HashSet<string>();
                    var found = new List<string>();
                    var ignored = new List<string>();
                    for (int c = 1; c <= lastCol; c++)
                    {
                        var text = ws.Cells[headerRow, c].Text;
                        var n = NormaliseHeader(text);
                        if (n.Length == 0) continue;
                        var match = OnboardColumns.FirstOrDefault(oc => !taken.Contains(oc.Property)
                            && (NormaliseHeader(oc.Header) == n || oc.Aliases.Any(a => NormaliseHeader(a) == n)));
                        if (match == null) { ignored.Add(text.Trim()); continue; }
                        taken.Add(match.Property);
                        map[c] = match;
                        found.Add(text.Trim());
                    }

                    var batch = new LeaseOnboardBatch
                    {
                        Token = Guid.NewGuid().ToString("N"),
                        FileName = fileName,
                        SheetName = ws.Name,
                        ColumnsFound = found,
                        ColumnsIgnored = ignored,
                        Rows = new List<LeaseOnboardRow>()
                    };
                    var seenRefs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                    for (int r = headerRow + 1; r <= lastRow; r++)
                    {
                        if (map.Keys.All(c => string.IsNullOrWhiteSpace(ws.Cells[r, c].Text))) continue;   // blank row
                        if (batch.Rows.Count >= OnboardMaxRows)
                            throw new InvalidOperationException("the sheet has more than " + OnboardMaxRows + " leases. Split it into smaller files.");

                        var row = new LeaseOnboardRow
                        {
                            RowNumber = r,
                            Lease = new RE_Lease { RecordStatus = RE_LeaseLookups.StatusActive, ContactType = "Tenant" },
                            Errors = new List<string>(),
                            Notes = new List<string>()
                        };
                        foreach (var kv in map)
                            ReadOnboardCell(row, kv.Value, ws.Cells[r, kv.Key]);
                        var lease = row.Lease;

                        // CCA: from the CCA column, else the CCA picked for the whole file.
                        if (!string.IsNullOrWhiteSpace(lease.Cca))
                        {
                            var ccc = cccs.Where(c => string.Equals((c.Value ?? "").Trim(), lease.Cca.Trim(), StringComparison.OrdinalIgnoreCase))
                                .Select(c => (KeyValuePair<int, string>?)c).FirstOrDefault();
                            if (ccc == null) row.Errors.Add("CCA \"" + lease.Cca + "\" is not in the Customer Care Area list.");
                            else { lease.CCCId = ccc.Value.Key; lease.Cca = ccc.Value.Value; }
                        }
                        else if (defaultCcc != null) { lease.CCCId = defaultCcc.Value.Key; lease.Cca = defaultCcc.Value.Value; }

                        if (string.IsNullOrEmpty(lease.LeaseReferenceNumber))
                        {
                            lease.LeaseReferenceNumber = "AUTO";   // passes the "required" rule; numbered on import
                            row.Notes.Add("No Lease Reference Number: the next number will be given on import.");
                        }
                        else if (seenRefs.ContainsKey(lease.LeaseReferenceNumber))
                            row.Errors.Add("Lease Reference Number " + lease.LeaseReferenceNumber + " is also on row " + seenRefs[lease.LeaseReferenceNumber] + " of this file.");
                        else
                        {
                            seenRefs[lease.LeaseReferenceNumber] = r;
                            if (dbRefs.Contains(lease.LeaseReferenceNumber))
                                row.Errors.Add("Lease Reference Number " + lease.LeaseReferenceNumber + " is already in the lease register.");
                        }

                        foreach (var e in rules(lease))
                            if (!row.ErrorFields.Contains(e.Key) && !row.Errors.Contains(e.Value)) row.Errors.Add(e.Value);
                        if (lease.LeaseReferenceNumber == "AUTO") lease.LeaseReferenceNumber = null;
                        TruncateToMaxLength(lease);
                        batch.Rows.Add(row);
                    }
                    return batch;
                }
            }
            return null;
        }

        private static readonly string[] OnboardDateFormats =
        {
            "yyyy/MM/dd", "yyyy-MM-dd", "yyyy/M/d", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy",
            "yyyy/MM/dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss", "M/d/yyyy h:mm:ss tt"
        };

        /// <summary>Reads one cell into the lease, turning register spellings into the UCXX values. Problems go to row.Errors.</summary>
        private static void ReadOnboardCell(LeaseOnboardRow row, OnboardColumn col, ExcelRange cell)
        {
            var label = col.Header.TrimEnd(' ', '*');
            var raw = cell.Value;
            var text = (cell.Text ?? "").Trim();
            if (text.Length == 0) return;
            var lease = row.Lease;
            var prop = typeof(RE_Lease).GetProperty(col.Property);
            var type = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;

            if (type == typeof(DateTime))
            {
                DateTime d;
                if (raw is DateTime) d = (DateTime)raw;
                else if (raw is double && (double)raw > 1 && (double)raw < 2958465) d = DateTime.FromOADate((double)raw);
                else if (!DateTime.TryParseExact(text, OnboardDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out d))
                {
                    Fail(row, col, label + " \"" + text + "\" is not a date (use yyyy/mm/dd).");
                    return;
                }
                prop.SetValue(lease, (DateTime?)d.Date);
                return;
            }
            if (type == typeof(bool))
            {
                var t = text.ToLowerInvariant();
                if (new[] { "yes", "y", "true", "1", "x" }.Contains(t)) prop.SetValue(lease, true);
                else if (new[] { "no", "n", "false", "0", "" }.Contains(t)) prop.SetValue(lease, false);
                else Fail(row, col, label + " must be Yes or No, not \"" + text + "\".");
                return;
            }
            if (type == typeof(decimal))
            {
                decimal v;
                if (raw is double) v = (decimal)(double)raw;
                else if (!decimal.TryParse(Regex.Replace(text, @"[R\s,]", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out v))
                {
                    Fail(row, col, label + " \"" + text + "\" is not a number.");
                    return;
                }
                prop.SetValue(lease, (decimal?)v);
                return;
            }
            if (type == typeof(int))
            {
                // Notice period: the register holds text such as "1 MONTH", "6 MONTHS", "1 YEAR", "360 DAYS".
                int months;
                var m = Regex.Match(text.ToUpperInvariant(), @"^\s*(\d+|I)\s*(DAYS?|MONTHS?|YEARS?)?\s*$");
                if (raw is double) months = (int)Math.Round((double)raw);
                else if (m.Success)
                {
                    int n = m.Groups[1].Value == "I" ? 1 : int.Parse(m.Groups[1].Value);
                    var unit = m.Groups[2].Value;
                    months = unit.StartsWith("YEAR") ? n * 12 : unit.StartsWith("DAY") ? (int)Math.Round(n / 30.0) : n;
                    if (!string.IsNullOrEmpty(unit) && !unit.StartsWith("MONTH")) row.Notes.Add(label + " \"" + text + "\" read as " + months + " months.");
                }
                else
                {
                    Fail(row, col, label + " \"" + text + "\" is not a number of months.");
                    return;
                }
                prop.SetValue(lease, (int?)months);
                return;
            }

            // Text fields, with the register's spellings mapped to the UCXX lists.
            string value = text;
            switch (col.Property)
            {
                case "LeaseReferenceNumber":
                    value = text.ToUpperInvariant();
                    break;
                case "LeaseClassification":
                    var mapped = RE_LeaseLookups.MapSourceClassification(text);
                    if (mapped == null) { Fail(row, col, "Lease Classification \"" + text + "\" is not one of the 7 classes (" + string.Join(", ", RE_LeaseLookups.Classifications) + ")."); return; }
                    if (!string.Equals(mapped, text, StringComparison.OrdinalIgnoreCase))
                    {
                        lease.SourceClassification = text;
                        row.Notes.Add("Classification \"" + text + "\" recorded as " + mapped + ".");
                    }
                    value = mapped;
                    break;
                case "RecordStatus":
                    value = MatchListValue(text, RE_LeaseLookups.RecordStatuses);
                    if (value == null) { Fail(row, col, "Status must be Active or Inactive, not \"" + text + "\"."); return; }
                    break;
                case "ContactType":
                    value = text.ToLowerInvariant().Contains("rep") ? "Authorised Representative" : MatchListValue(text, RE_LeaseLookups.ContactTypes);
                    if (value == null) { Fail(row, col, "Contact Type must be Tenant or Authorised Representative, not \"" + text + "\"."); return; }
                    break;
                case "ApplicantType":
                    var t = text.ToLowerInvariant();
                    value = t == "individual" || t == "natural person" ? "Individual/Natural Person"
                        : t == "cc" ? "Close Corporation"
                        : t.StartsWith("organ of s") || t == "government" ? "Organ of State/Government Entity"
                        : t == "ngo" || t == "npo" ? "NGO/NPO"
                        : MatchListValue(text, RE_LeaseLookups.ApplicantTypes);
                    if (value == null) { Fail(row, col, "Applicant Type \"" + text + "\" is not in the list."); return; }
                    break;
                case "LeaseTerm":
                    value = MatchListValue(text, RE_LeaseLookups.LeaseTerms);
                    if (value == null) { Fail(row, col, "Lease Term \"" + text + "\" is not in the list."); return; }
                    break;
                case "ApplicationType":
                    value = MatchListValue(text, RE_LeaseLookups.ApplicationTypes);
                    if (value == null) { Fail(row, col, "Application Type \"" + text + "\" is not in the list."); return; }
                    break;
                case "PaymentFrequency":
                    value = MatchListValue(text, RE_LeaseLookups.PaymentFrequencies);
                    if (value == null) { Fail(row, col, "Payment Frequency \"" + text + "\" is not in the list."); return; }
                    break;
                case "AdditionalComments":
                case "LeaseDetailsAndPurpose":
                    if (text == "0") return;   // the register has 0 in empty comment cells
                    break;
            }
            prop.SetValue(lease, value);
        }

        private static void Fail(LeaseOnboardRow row, OnboardColumn col, string message)
        {
            row.Errors.Add(message);
            row.ErrorFields.Add(col.Property);
        }

        private static string MatchListValue(string text, IEnumerable<string> list)
        {
            var n = NormaliseHeader(text);
            return list.FirstOrDefault(v => NormaliseHeader(v) == n);
        }
    }
}
