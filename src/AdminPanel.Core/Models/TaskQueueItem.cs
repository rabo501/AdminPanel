namespace AdminPanel.Models;

public sealed record TaskQueueItem(
    long Id,
    string TaskType,
    string Title,
    string Target,
    string Status,
    int Progress,
    string Message,
    DateTime CreatedUtc,
    DateTime? StartedUtc,
    DateTime? CompletedUtc);
