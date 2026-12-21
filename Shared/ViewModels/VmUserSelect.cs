namespace Vault.Shared.ViewModels;

/// <summary>
/// View model to show a user list.
/// </summary>
public class VmUserSelect
{
    /// <summary>
    /// Gets or sets the ID of the user.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets the display name of the user.
    /// </summary>
    public string DisplayName => string.Join(' ', FirstName, LastName);

    /// <summary>
    /// Gets or sets the first name of the user.
    /// </summary>
    public string FirstName { get; set; }

    /// <summary>
    /// Gets or sets the last name of the user.
    /// </summary>
    public string LastName { get; set; }

}
