namespace PcCleaner.Core.Safety;

public enum ProtectionReason { System, DevTool, EnvironmentVariable, DevConfig, Wsl, User }

/// <summary><see cref="Exact"/>: the rule protects this folder entry itself only, not its contents.</summary>
public sealed record ProtectionInfo(ProtectionReason Reason, string MatchedRule, bool Exact = false);
