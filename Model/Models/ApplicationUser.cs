namespace Vault.Model.Models;

/// <summary>
/// Application user
/// </summary>
public class ApplicationUser : LgIdentityUserGuid
{


    /// <summary>
    /// First name of the user.
    /// </summary>
    [Required]
    [MaxLength(50)]
    public string FirstName { get; set; }

    /// <summary>
    /// Last name of the user.
    /// </summary>
    [Required]
    [MaxLength(50)]
    public string LastName { get; set; }

    /* Example of a 1:N relation

    /// <summary>
    /// User's foo identifier.
    /// </summary>
    [Required]
    public Guid FooId { get; set; }

    /// <summary>
    /// User's foo.
    /// </summary>
    public virtual Foo Foo { get; set; }

    */

}
