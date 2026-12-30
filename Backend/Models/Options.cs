namespace NFA.Api.Models;

// Strongly typed configuration sections (appsettings.json). No credentials are hard-coded in source.

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "NFA.Api";
    public string Audience { get; set; } = "NFA.Web";
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 30;
    public int RefreshTokenDays { get; set; } = 1;
    public string RefreshCookieName { get; set; } = "nfa_rt";
    public int ClockSkewSeconds { get; set; } = 30;
}

public sealed class LdapOptions
{
    public const string Section = "Ldap";
    public bool Enabled { get; set; } = true;
    /// <summary>Domain controller or the domain DNS name (legacy: "LDAP://dalmiabharat.com").</summary>
    public string Server { get; set; } = string.Empty;
    /// <summary>389 = LDAP (legacy), 636 = LDAPS.</summary>
    public int Port { get; set; } = 389;
    public bool UseSsl { get; set; }
    /// <summary>
    /// Negotiate = Kerberos/NTLM with signing + sealing (legacy AuthenticationTypes.Secure; password never sent in clear text, works on 389).
    /// Basic = simple bind; allowed only with UseSsl (LDAPS) because the password would otherwise travel in clear text.
    /// </summary>
    public string AuthType { get; set; } = "Negotiate";
    /// <summary>Appended to the user name for the bind: user@Domain (legacy).</summary>
    public string Domain { get; set; } = string.Empty;
    /// <summary>Empty = read defaultNamingContext from RootDSE (same as legacy DirectoryEntry("LDAP://domain")).</summary>
    public string SearchBase { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 10;
}

public sealed class AzureAdOptions
{
    public const string Section = "AzureAd";
    public bool Enabled { get; set; }
    public string Instance { get; set; } = "https://login.microsoftonline.com/";
    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string[] AdditionalAudiences { get; set; } = [];
    /// <summary>Return address of the Android app; registered in Entra ID under "Mobile and desktop applications".</summary>
    public string MobileRedirectUri { get; set; } = "com.dalmiabharat.nfa://auth";
    public string Authority => $"{Instance.TrimEnd('/')}/{TenantId}/v2.0";
}

/// <summary>
/// The Android app (Mobile/Android). Its screens are part of the APK and run under <see cref="Origin"/>; that name is served inside the app only
/// and needs no DNS entry. It must be a sub-domain of the API's domain, otherwise the SameSite=Strict session cookie is not sent.
/// </summary>
public sealed class MobileAppOptions
{
    public const string Section = "MobileApp";
    public bool Enabled { get; set; } = true;
    public string Origin { get; set; } = "https://nfa-app.dalmiabharat.com";
}

public sealed class CredentialStoreOptions
{
    public const string Section = "CredentialStore";
    public bool Enabled { get; set; } = true;
    public string ValidateProcedure { get; set; } = "dbo.NFA_SP_USER_CRED_VALIDATE";
    public string SetProcedure { get; set; } = "dbo.NFA_SP_USER_CRED_SET";
}

public sealed class ApplicationOptions
{
    public const string Section = "Application";
    public string SiteAddress { get; set; } = string.Empty;
    public int TsmUserTypeId { get; set; }
    public int TsmDocumentTypeId { get; set; }
    /// <summary>NFA_DOCUMENT_TRN.NDT_FIELD with the quantity in MT of commercial documents (initials CC); nfaApproval.aspx: mfgQuantity.</summary>
    public string QuantityField { get; set; } = "mfgQuantity";
    public int AdminUserType { get; set; } = 4;
    public string[] MenuGroupsExcluded { get; set; } = ["Human Resource"];
}

public sealed class AttachmentOptions
{
    public const string Section = "Attachments";
    public double MaxFileMb { get; set; } = 10;
    public double MaxTotalMb { get; set; } = 10;
    public string[] AllowedExtensions { get; set; } = ["pdf", "xls", "xlsx", "doc", "docx", "ppt", "pptx", "jpg", "jpeg", "png", "zip", "rar"];
}

public sealed class NotificationOptions
{
    public const string Section = "Notifications";
    public bool Enabled { get; set; } = true;
    public bool DispatchEnabled { get; set; }
    public int DispatchIntervalSeconds { get; set; } = 60;
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 25;
    public bool EnableSsl { get; set; }
    public string FromAddress { get; set; } = "nfa@dalmiabharat.com";
    public string FromName { get; set; } = "Note For Approval";
    public RecipientOverrideOptions RecipientOverride { get; set; } = new();
}

/// <summary>
/// DEV / QA send every mail only to the hardcoded To/Cc here (Mode = "Dummy"); PROD sends to the real resolved
/// addresses (Mode = "Actual"). Enforced at dispatch so it covers document mails and ad-hoc (release strategy / separation) mails alike.
/// </summary>
public sealed class RecipientOverrideOptions
{
    public string Mode { get; set; } = "Actual";
    public string[] To { get; set; } = [];
    public string[] Cc { get; set; } = [];
    public bool IsDummy => string.Equals(Mode, "Dummy", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Firebase Cloud Messaging web push. Enabled = false switches push off completely (nothing is sent, tokens are not stored).
/// Supply the service account through CredentialPath (JSON file outside source control) or CredentialJson (user-secrets / environment variable) – never commit it.
/// </summary>
public sealed class FirebaseOptions
{
    public const string Section = "Firebase";
    public bool Enabled { get; set; }
    public string ProjectId { get; set; } = string.Empty;
    public string CredentialPath { get; set; } = string.Empty;
    public string CredentialJson { get; set; } = string.Empty;
}

/// <summary>Oracle HCM BI Publisher report service. UserName/Password must come from user-secrets or environment variables, never from source control.</summary>
public sealed class OracleReportOptions
{
    public const string Section = "OracleReport";
    public string Url { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string ReportPath { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 100;
}

public sealed class CorsSettings
{
    public const string Section = "Cors";
    public string[] AllowedOrigins { get; set; } = [];
}

public sealed class RateLimitingOptions
{
    public const string Section = "RateLimiting";
    public int AuthPermitLimit { get; set; } = 10;
    public int AuthWindowSeconds { get; set; } = 60;
    public int ApiPermitLimit { get; set; } = 300;
    public int ApiWindowSeconds { get; set; } = 60;
    public int AgentPermitLimit { get; set; } = 20;
    public int AgentWindowSeconds { get; set; } = 60;
}

public sealed class AppLoggingOptions
{
    public const string Section = "AppLogging";
    public string FilePath { get; set; } = "Logs";
    public int RetentionDays { get; set; } = 30;
    public string MinimumLevel { get; set; } = "Information";
    public bool DatabaseEnabled { get; set; } = true;
    public int MaxPayloadChars { get; set; } = 4000;
    /// <summary>false = the body of a successful response is not logged (it holds NFA and employee data); error responses always are.</summary>
    public bool LogSuccessResponses { get; set; }
    public string[] SensitiveKeys { get; set; } = ["password", "token", "authorization", "cookie", "secret"];
}
