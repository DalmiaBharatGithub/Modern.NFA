namespace NFA.Api.Services;

/// <summary>
/// Departments: NFA_FUNCTIONS (NF_FUNCTION_HRNM = name in HR4U such as "Civil - Plant Maintenance", NF_GROUP = its function group).
/// Function groups: COMMON_FUNCTION_GROUP (CFG_CODE, CFG_DESC = initials such as "CPM"). CFG_CODE / NF_GROUP is the former NFA_PR_GROUP.NPG_CODE, the value in
/// NUM_USER_PRG, NR_PRG, NCR_PRG, NDM_PR_GROUP and selectedPRG. NFA_PR_GROUP is not used any more.
/// The view NFA_V_DEPARTMENT (database scripts SQL7 and SQL8) has one row per group: DEP_CODE, DEP_DESC (initials), DEP_NAME (one name: the description of the group, since script SQL8), DEP_ACTIVE.
/// </summary>
internal static class DepartmentSql
{
    /// <summary>Name of the department with the given code expression; null when it does not exist.</summary>
    public static string NameOf(string code) => $"(SELECT TOP(1) DEP_NAME FROM NFA_V_DEPARTMENT WHERE DEP_CODE = {code})";
}
