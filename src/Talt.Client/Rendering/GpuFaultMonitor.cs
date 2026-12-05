namespace Talt.Client.Rendering;

/// <summary>Kinds of GPU failure the player is warned about.</summary>
internal enum GpuFaultKind
{
    /// <summary>The GPU ran out of memory (an allocation failed or the surface could not get a texture).</summary>
    OutOfMemory,

    /// <summary>The device was lost (driver reset, crash or removal); nothing more will be drawn.</summary>
    DeviceLost,

    /// <summary>WebGPU rejected a command or resource (a validation error): something may be missing from the image.</summary>
    Validation,

    /// <summary>The driver or wgpu-native reported an internal or unknown error.</summary>
    Internal,

    /// <summary>The window surface failed to give a texture for many frames in a row: the image is not updating.</summary>
    SurfaceUnavailable,
}

/// <summary>One GPU failure: its kind and the native message (for the log and the warning's details).</summary>
internal readonly record struct GpuFault(GpuFaultKind Kind, string Message);

/// <summary>
/// Collects GPU failures reported by WebGPU callbacks (which may run on driver threads) and by the frame
/// loop, so the client can warn the player once per kind instead of showing a blank or frozen map silently.
/// Also counts consecutive failed surface acquisitions: a few are normal while resizing, a long run means the
/// image is stuck.
/// </summary>
internal sealed class GpuFaultMonitor
{
    /// <summary>Consecutive failed surface acquisitions after which the surface counts as unavailable (~2 s at 60 FPS).</summary>
    public const int SurfaceFailureLimit = 120;

    private readonly Lock _lock = new();
    private readonly Queue<GpuFault> _pending = new();
    private readonly HashSet<GpuFaultKind> _reported = [];
    private int _surfaceFailures;

    /// <summary>Localization key of the warning for <paramref name="kind"/> (takes a <c>{details}</c> argument).</summary>
    public static string TextKey(GpuFaultKind kind) => kind switch
    {
        GpuFaultKind.OutOfMemory => "gpu.failed.outOfMemory",
        GpuFaultKind.DeviceLost => "gpu.failed.deviceLost",
        GpuFaultKind.Validation => "gpu.failed.validation",
        GpuFaultKind.Internal => "gpu.failed.internal",
        GpuFaultKind.SurfaceUnavailable => "gpu.failed.surfaceUnavailable",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>Whether the device was lost: drawing stops being useful.</summary>
    public bool DeviceLost { get; private set; }

    /// <summary>
    /// Records a failure. Only the first of each kind is queued for the player; later ones of the same kind
    /// are dropped (the log still gets them from the caller). Returns whether this one was queued.
    /// </summary>
    public bool Report(GpuFaultKind kind, string? message)
    {
        lock (_lock)
        {
            if (kind == GpuFaultKind.DeviceLost)
            {
                DeviceLost = true;
            }

            if (!_reported.Add(kind))
            {
                return false;
            }

            _pending.Enqueue(new GpuFault(kind, message ?? string.Empty));
            return true;
        }
    }

    /// <summary>Takes the oldest failure not yet shown to the player.</summary>
    public bool TryTake(out GpuFault fault)
    {
        lock (_lock)
        {
            return _pending.TryDequeue(out fault);
        }
    }

    /// <summary>Notes a frame whose surface texture was acquired.</summary>
    public void SurfaceAcquired() => _surfaceFailures = 0;

    /// <summary>
    /// Notes a frame whose surface texture could not be acquired; reports <see cref="GpuFaultKind.SurfaceUnavailable"/>
    /// when this has happened <see cref="SurfaceFailureLimit"/> times in a row.
    /// </summary>
    public void SurfaceFailed(string status)
    {
        _surfaceFailures++;
        if (_surfaceFailures == SurfaceFailureLimit)
        {
            Report(GpuFaultKind.SurfaceUnavailable, status);
        }
    }
}
