namespace NFA.Api.Services;

/// <summary>Everything the permission decision needs for one user (loaded in one query by <see cref="UserDirectory"/>).</summary>
public sealed class AccessFacts
{
    public bool UserActive { get; init; }
    public bool IsAdminType { get; init; }
    /// <summary>Forms restricted to a group (e.g. MDM) → true when the user is in an active group allowed for that form.</summary>
    public IReadOnlyDictionary<string, bool> Restrictions { get; init; } = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    /// <summary>Forms granted to the user by at least one active group.</summary>
    public IReadOnlySet<string> GroupGrants { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>Individual rows (NFA_USER_AUTHORISATION) per (form, access type): 2 = denied (wins), 1 = granted.</summary>
    public IReadOnlyDictionary<(string Form, string Type), int> Individual { get; init; } = new Dictionary<(string, string), int>();
}

/// <summary>
/// Permission precedence (Module 3.3) – no simple OR:
///   1. inactive user → denied
///   2. form restricted to a group (MDM) and user not in that group → denied (overrides everything below, admin type included)
///   3. administrator user type → granted (legacy behaviour)
///   4. individual row NUA_ACCESS = 2 → denied (overrides group grants); = 1 → granted
///   5. any active group of the user grants the form → granted
///   6. otherwise denied
/// Create / modify / delete / view: only when access is granted; an individual row of that type with 2 removes the right,
/// otherwise the right follows access.
/// </summary>
public static class PermissionRules
{
    public const string AccessType = "NUA_ACCESS";
    public const int Yes = 1, No = 2;

    public static bool CanAccess(AccessFacts f, string form)
    {
        if (!f.UserActive) return false;
        if (f.Restrictions.TryGetValue(form, out var inGroup) && !inGroup) return false;
        if (f.IsAdminType) return true;
        if (f.Individual.TryGetValue((form, AccessType), out var own))
        {
            if (own == No) return false;
            if (own == Yes) return true;
        }
        return f.GroupGrants.Contains(form);
    }

    public static int Right(AccessFacts f, string form, string type)
    {
        if (!CanAccess(f, form)) return 0;
        if (f.IsAdminType) return 1;
        return f.Individual.TryGetValue((form, type), out var v) && v == No ? 0 : 1;
    }

    /// <summary>Why the user does or does not have the form – shown on the authorisation screen.</summary>
    public static string Explain(AccessFacts f, string form)
    {
        if (!f.UserActive) return "User inactive";
        if (f.Restrictions.TryGetValue(form, out var inGroup) && !inGroup) return "Group restricted (not a member)";
        if (f.IsAdminType) return "Administrator";
        if (f.Individual.TryGetValue((form, AccessType), out var own) && own == No) return "Individually denied";
        if (own == Yes) return "Individually granted";
        return f.GroupGrants.Contains(form) ? "From group" : "No access";
    }
}
