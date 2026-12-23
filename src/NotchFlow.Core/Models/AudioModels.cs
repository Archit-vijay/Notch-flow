namespace NotchFlow.Core.Models;

/// <summary>
/// Represents an active Windows audio endpoint (speaker or microphone).
/// </summary>
public record AudioDeviceItem(string Id, string Name, bool IsDefault);
