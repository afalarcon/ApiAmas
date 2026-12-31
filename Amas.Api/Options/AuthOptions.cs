namespace Amas.Api.Options;

public sealed class AuthOptions
{
    public bool EnableConfiguredAdmin { get; set; }
    public string AdminEmail { get; set; } = string.Empty;
    public string AdminPassword { get; set; } = string.Empty;
}
