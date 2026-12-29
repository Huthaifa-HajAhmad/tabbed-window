using System.Text.Json.Serialization;

namespace WindowsTabber.Bench;

internal sealed record ModeBenchResult(
    string Mode,
    double SwitchP50Ms,
    double SwitchP95Ms,
    int ActiveWidthPx,
    int InactiveMinWidthPx,
    bool InactivePeekDetected,
    bool InactiveMinimizedAtRest,
    bool InactiveVisibleAtRest);

internal sealed record ResourceBenchResult(
    int GroupCount,
    double IdleCpuPercent,
    double PrivateMemoryMb);

internal sealed record DragLagResult(
    int TargetHz,
    double SyncLatencyP50Ms,
    double SyncLatencyP95Ms,
    int MaxPixelDelta,
    int TimeoutCount);

internal sealed record LeakSnapshot(
    int Cycle,
    int HandleCount,
    uint GdiObjects,
    uint UserObjects,
    double PrivateMemoryMb);

internal sealed record LeakBenchResult(
    LeakSnapshot Start,
    LeakSnapshot Mid,
    LeakSnapshot End,
    LeakSnapshot AfterHostDispose);

internal sealed record BackdropProbeResult(
    int RequestedTier,
    int EffectiveTier,
    int DwmHResult,
    bool WallpaperBrushAvailable,
    string Note);

internal sealed record AotProbeResult(
    bool Succeeded,
    int ExitCode,
    double? ExeSizeMb,
    string Summary);

internal sealed record Phase0BenchReport(
    DateTime TimestampUtc,
    string OsVersion,
    int LogicalProcessors,
    IReadOnlyList<ModeBenchResult> InactiveModes,
    IReadOnlyList<ResourceBenchResult> Resources,
    double MarginalMbPerGroup,
    IReadOnlyList<DragLagResult> DragLag,
    LeakBenchResult LeakCheck,
    IReadOnlyList<BackdropProbeResult> Backdrops,
    AotProbeResult AotPublish);

[JsonSerializable(typeof(Phase0BenchReport))]
internal sealed partial class BenchJsonContext : JsonSerializerContext;
