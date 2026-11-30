namespace AdminPanel.Models;

public sealed record AuditEntry(
    long Id,
    DateTime TimestampUtc,
    string UserName,
    string Action,
    string Target,
    string Status,
    string Details);