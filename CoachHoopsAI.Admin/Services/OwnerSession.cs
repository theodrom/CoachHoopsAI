namespace CoachHoopsAI.Admin.Services;

/// <summary>
/// The owner signed in on this Blazor circuit (scoped service = one per circuit). The owner
/// key is held in server memory for the circuit only: never rendered, never put in a cookie
/// or browser storage, and gone when the circuit ends (a reload asks for it again).
/// It is set only after the API recognised the key (<c>GET api/owner/me</c>), and every owner
/// request is still authorized by the API - a key revoked there signs the circuit out.
/// </summary>
public sealed class OwnerSession
{
    private string? _key;

    public string? OwnerName { get; private set; }

    public bool IsSignedIn => _key is not null;

    internal string? Key => _key;

    internal void SignIn(string ownerName, string key)
    {
        OwnerName = ownerName;
        _key = key;
    }

    public void SignOut()
    {
        OwnerName = null;
        _key = null;
    }
}
