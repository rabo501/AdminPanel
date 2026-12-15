namespace AdminPanel.Models;

public sealed class UserTemplate
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Office { get; set; } = string.Empty;
    public string Company { get; set; } = string.Empty;
    public string TargetOu { get; set; } = string.Empty;
    public string GroupsCsv { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AdUserOffboardingRequest
{
    public string SamAccountName { get; init; } = string.Empty;
    public bool DisableAccount { get; init; } = true;
    public bool ScramblePassword { get; init; } = true;
    public bool RemoveFromAllGroups { get; init; } = true;
    public bool HideFromAddressList { get; init; }
    public string TargetOu { get; init; } = string.Empty;
    public string DescriptionNote { get; init; } = string.Empty;
}

public sealed class AdUserOffboardingResult
{
    public bool Success { get; init; }
    public string Identity { get; init; } = string.Empty;
    public List<string> RemovedGroups { get; init; } = [];
    public string Message { get; init; } = string.Empty;
}
