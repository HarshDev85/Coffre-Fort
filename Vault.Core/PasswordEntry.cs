using System.ComponentModel.DataAnnotations;

namespace Vault.Core;

public sealed record PasswordEntry
{
    public required Guid Id { get; init; }
    [Required]
    public required string Label { get; init; }
    public string? Username { get; init; }
    [Required]
    public required string Password { get; init; }
    public string? Url { get; init; }
    public string? Description { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset UpdatedAt { get; init; }
}