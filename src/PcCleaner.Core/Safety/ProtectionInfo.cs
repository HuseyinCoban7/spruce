namespace PcCleaner.Core.Safety;

public enum ProtectionReason { System, DevTool, EnvironmentVariable, DevConfig, Wsl, User }

public sealed record ProtectionInfo(ProtectionReason Reason, string MatchedRule);
