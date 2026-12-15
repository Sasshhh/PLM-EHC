using System;
using System.Linq;
using System.Security.Principal;
using System.Web.Mvc;
using C8.eServices.Mvc.DataAccessLayer;
using C8.eServices.Mvc.Keys;

namespace C8.eServices.Mvc.Helpers
{
    /// <summary>
    /// Real Estate (DPRE) role names in one place.
    ///
    /// Rule (Sash, 15 Dec 2026): a role name is never shared between systems. Every DPRE business role starts with
    /// "DPRE " and is used by DPRE only, so an EHC role (Property Manager = CEO, Area Manager, Finance Administrator,
    /// Back Office System Administrator, ...) never opens a DPRE screen or receives a DPRE task, and a DPRE role never
    /// opens an EHC screen. DatabaseScripts/RE_DPRE_Role_Names.sql creates these roles and moves Real Estate users
    /// off the shared names.
    ///
    /// Duties (decided with Sash 7 Dec 2026): the Property Officer is the SDS "Property/LED Officer" and does Lease
    /// Administration (UCXX lease register, capture, waiting list, capture for an applicant). The Property Manager keeps
    /// all application work (assessment, risk assessment, reviews, lease agreements, PTO, unit configuration, workflow,
    /// inspections) and may also do Lease Administration.
    ///
    /// The only names DPRE still accepts from outside are the platform IT administrators (Super Administrators,
    /// Administrators, Support Admin): they look after the whole site, not one system's business.
    /// </summary>
    public static class RealEstateRoles
    {
        public const string PropertyOfficer = "DPRE Property Officer";
        public const string PropertyManager = "DPRE Property Manager";
        public const string FinanceAdministrator = "DPRE Finance Administrator";
        public const string DepartmentalRepresentative = "DPRE Departmental Representative";
        public const string HeadOfDepartment = "DPRE Head of Department";
        public const string EvaluationCommittee = "DPRE Evaluation Committee";
        public const string SystemAdministrator = "DPRE System Administrator";
        public const string PropertyFacilitiesManager = "DPRE Property & Facilities Manager";
        public const string Caretaker = "DPRE Caretaker";

        /// <summary>Platform IT administrators (whole site, every department).</summary>
        public static readonly string[] PlatformAdministrators = { "Super Administrators", "Administrators", "Support Admin" };

        /// <summary>Every DPRE role, for menus and the "is this a DPRE official" checks.</summary>
        public static readonly string[] All =
        {
            PropertyOfficer, PropertyManager, FinanceAdministrator, DepartmentalRepresentative,
            HeadOfDepartment, EvaluationCommittee, SystemAdministrator, PropertyFacilitiesManager, Caretaker
        };

        public static readonly string[] PropertyManagerWork = { PropertyManager };
        public static readonly string[] LeaseAdministrationWork = { PropertyOfficer, PropertyManager };
        public static readonly string[] HeadOfDepartmentWork = { HeadOfDepartment };
        public static readonly string[] CommitteeWork = { EvaluationCommittee };

        public static bool IsInAny(IPrincipal user, params string[] roles)
        {
            return user != null && roles != null && roles.Any(user.IsInRole);
        }

        /// <summary>DPRE System Administrator or a platform IT administrator.</summary>
        public static bool IsAdministrator(IPrincipal user)
        {
            return user != null && (user.IsInRole(SystemAdministrator) || PlatformAdministrators.Any(user.IsInRole));
        }

        public static bool CanDoPropertyManagerWork(IPrincipal user)
        {
            return IsInAny(user, PropertyManagerWork);
        }

        public static bool CanDoLeaseAdministration(IPrincipal user)
        {
            return IsInAny(user, LeaseAdministrationWork);
        }

        /// <summary>
        /// Roles a Real Estate task is routed to, tried in order. The first role with an active clerk gets the task.
        /// </summary>
        public static string[] RoutingRoles(string responsibilityTypeKey)
        {
            if (responsibilityTypeKey == ResponsibilityTypeKeys.RealEstateVerifyPayment) return new[] { FinanceAdministrator };
            if (responsibilityTypeKey == ResponsibilityTypeKeys.RealEstateRiskAssessment) return PropertyManagerWork;
            if (responsibilityTypeKey == ResponsibilityTypeKeys.RealEstateCommitteeReview) return CommitteeWork;
            if (responsibilityTypeKey == ResponsibilityTypeKeys.RealEstateHODAuthorisation) return HeadOfDepartmentWork;
            return new[] { SystemAdministrator };
        }

        /// <summary>The role new committee members get.</summary>
        public static string CommitteeRoleForNewMembers(eServicesDbContext db)
        {
            return EvaluationCommittee;
        }
    }

    /// <summary>
    /// Role check for Real Estate actions. The Real Estate controllers are [AllowAnonymous] (public applicant pages),
    /// which makes MVC skip every [Authorize(Roles = ...)] on their actions, so staff-only actions use this instead.
    /// Signed-out visitors go to the login page; signed-in users without one of the roles get 403.
    /// DPRE System Administrator and platform IT administrators are always allowed.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public class RealEstateRolesAttribute : ActionFilterAttribute
    {
        private readonly string[] _roles;

        public RealEstateRolesAttribute(params string[] roles)
        {
            _roles = roles ?? new string[0];
        }

        public override void OnActionExecuting(ActionExecutingContext filterContext)
        {
            var user = filterContext.HttpContext.User;
            if (user == null || user.Identity == null || !user.Identity.IsAuthenticated)
            {
                filterContext.Result = new HttpUnauthorizedResult();
                return;
            }
            if (RealEstateRoles.IsAdministrator(user) || RealEstateRoles.IsInAny(user, _roles))
            {
                base.OnActionExecuting(filterContext);
                return;
            }
            filterContext.Result = new HttpStatusCodeResult(403, "This Real Estate screen needs a DPRE role.");
        }
    }
}
