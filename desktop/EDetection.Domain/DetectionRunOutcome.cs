namespace EDetection.Domain;

public enum DetectionRunStatus { Completed, Failed, Cancelled }

public readonly record struct DetectionRunOutcome(DetectionRunStatus Status, int ExitCode);
