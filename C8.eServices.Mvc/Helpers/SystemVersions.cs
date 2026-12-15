namespace C8.eServices.Mvc.Helpers
{
    /// <summary>
    /// Release numbers shown in the PLM footer, one per system. Keep each in step with that system's
    /// version history / deployment log (Version Deployed register), so reviewers can match a screen to a release.
    /// EHC and DPRE (Real Estate) are numbered separately and never share a number.
    /// </summary>
    public static class SystemVersions
    {
        /// <summary>EHC (Ekurhuleni Housing Company) release. Log: EHC_Version_History.docx.</summary>
        public const string Ehc = "2.2.1";

        /// <summary>DPRE (Real Estate) release, set on the DPRE branch. Log: DPRE_Version_History.docx.</summary>
        public const string Dpre = "";

        /// <summary>Footer text for the signed-in user: only the systems their department can see.</summary>
        public static string FooterText()
        {
            var parts = new System.Collections.Generic.List<string>();
            if (DepartmentHelper.CanSeeEhc() && Ehc.Length > 0) parts.Add("EHC v" + Ehc);
            if (DepartmentHelper.CanSeeRealEstate() && Dpre.Length > 0) parts.Add("DPRE v" + Dpre);
            return parts.Count == 0 ? "PLM" : "PLM " + string.Join(" | ", parts);
        }
    }
}
