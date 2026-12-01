namespace AdminPanel.Models;

public sealed class PowerShellSnippet
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "Ogólne";
    public string Description { get; set; } = string.Empty;
    public string ScriptBody { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public string DisplayName => IsBuiltIn ? $"[Wbudowany] {Name}" : Name;
}
