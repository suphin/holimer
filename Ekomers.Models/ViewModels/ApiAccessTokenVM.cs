using System.ComponentModel.DataAnnotations;

namespace Ekomers.Models.ViewModels;

public sealed class ApiAccessTokenManagementVM
{
    public List<ApiAccessTokenRowVM> Tokens { get; set; } = [];
    public string? NewToken { get; set; }
}

public class ApiAccessTokenFormVM
{
    [Required(ErrorMessage = "Anahtar adı zorunludur."), StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [DataType(DataType.Date)]
    public DateTime? ExpiresAt { get; set; }

    public string[] SelectedScopes { get; set; } = [];
}

public sealed class ApiAccessTokenEditInputVM : ApiAccessTokenFormVM
{
    [Required]
    public long? Version { get; set; }
}

public sealed class ApiAccessTokenEditVM
{
    public int Id { get; set; }
    public string TokenPrefix { get; set; } = string.Empty;
    public bool IsRevoked { get; set; }
    public ApiAccessTokenEditInputVM Input { get; set; } = new();
}

public sealed class ApiAccessTokenRowVM
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TokenPrefix { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public string? LastUsedIp { get; set; }
    public long UseCount { get; set; }
    public bool IsEnabled { get; set; }
}
