using System.ComponentModel.DataAnnotations;

namespace NFA.Api.Payload;

/// <summary>Domain / saved-credential login (legacy nfaLogin.aspx).</summary>
[NFA.Api.Services.RawText]
public sealed class LoginRequest
{
    [Required(ErrorMessage = "Please enter user name.")]
    [StringLength(100, MinimumLength = 2)]
    [RegularExpression(@"^[A-Za-z0-9._@\\\-]+$", ErrorMessage = "User name contains invalid characters.")]
    public string Username { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please enter password.")]
    [StringLength(128, ErrorMessage = "Password is too long.")]
    public string Password { get; set; } = string.Empty;
}

/// <summary>Microsoft Entra ID (Azure AD) ID token obtained by the SPA through MSAL.</summary>
[NFA.Api.Services.RawText]
public sealed class SsoExchangeRequest
{
    [Required, StringLength(16000, MinimumLength = 20)]
    public string IdToken { get; set; } = string.Empty;
}

/// <summary>Admin: set / reset the encrypted saved credential of a user (NFA_USER_CRED).</summary>
[NFA.Api.Services.RawText]
public sealed class SetCredentialRequest
{
    [Required, StringLength(100, MinimumLength = 2)]
    [RegularExpression(@"^[A-Za-z0-9._@\-]+$", ErrorMessage = "User name contains invalid characters.")]
    public string UserName { get; set; } = string.Empty;

    [Required, StringLength(128, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
    public string Password { get; set; } = string.Empty;
}
