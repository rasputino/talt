using System.Numerics;

namespace Talt.Client.Ui.Windows;

/// <summary>
/// Which window's object the camera follows: at most one at a time, so starting to follow from one window stops the
/// window that was following. Closing the window, or its object disappearing, stops the following.
/// </summary>
internal sealed class CameraFollow
{
    /// <summary>The window being followed, or null.</summary>
    public UiWindow? Active { get; private set; }

    /// <summary>Lets <paramref name="window"/> start following with its title-bar button.</summary>
    public void Attach(UiWindow window, Func<Vector3?> target)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(target);
        window.FollowTarget = target;
        window.FollowToggled += Toggle;
        window.Closed += closed =>
        {
            if (Active == closed)
            {
                Stop();
            }
        };
    }

    /// <summary>Starts following <paramref name="window"/>, or stops if it was already followed.</summary>
    public void Toggle(UiWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (Active == window)
        {
            Stop();
            return;
        }

        Stop();
        Active = window;
        window.Following = true;
    }

    public void Stop()
    {
        if (Active is not null)
        {
            Active.Following = false;
            Active = null;
        }
    }

    /// <summary>Where the camera should look this frame, or null when nothing is followed (any longer).</summary>
    public Vector3? Target()
    {
        if (Active?.FollowTarget?.Invoke() is { } target)
        {
            return target;
        }

        Stop();
        return null;
    }
}
