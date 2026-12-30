using System;
using Dalamud.Hooking;

namespace Oathbound.Plugin.UI;

/// The one hook on the call that renders posed characters (the call Customize+ hooks): whatever writes bones does it
/// from here, after animation and before the frame is drawn. A subscriber that fails is told so and the others go on.
public sealed class RenderPoseHook : IDisposable
{
    private const string RenderSignature = "E8 ?? ?? ?? ?? 48 81 C3 ?? ?? ?? ?? BF ?? ?? ?? ?? 33 ED";
    private delegate nint RenderDelegate(nint a1, nint a2, nint a3, int a4);

    public sealed class Subscription
    {
        public required Action Pose { get; init; }
        /// Called with why posing can't go on, from whichever thread found out.
        public required Action<string, Exception?> Failed { get; init; }
    }

    private Hook<RenderDelegate>? hook;
    private bool tried;
    private Exception? installError;
    /// Replaced whole on every change, so the detour reads it without a lock.
    private volatile Subscription[] subscribers = [];
    private volatile int frameworkThread = -1;

    /// Called from the framework thread every frame by whoever poses: objects and poses are only safe to touch there.
    public void NoteFrameworkThread() => frameworkThread = Environment.CurrentManagedThreadId;

    public Subscription Subscribe(Action pose, Action<string, Exception?> failed)
    {
        var subscription = new Subscription { Pose = pose, Failed = failed };
        lock (this) subscribers = [.. subscribers, subscription];
        return subscription;
    }

    /// Installs the hook on first use. False, with the error, if this game version doesn't have the call.
    public bool Ensure(out Exception? error)
    {
        error = installError;
        if (hook is not null) return true;
        if (tried) return false;
        tried = true;
        try
        {
            hook = ECommons.DalamudServices.Svc.Hook.HookFromSignature<RenderDelegate>(RenderSignature, Detour);
            hook.Enable();
            return true;
        }
        catch (Exception ex)
        {
            error = installError = ex;
            return false;
        }
    }

    private nint Detour(nint a1, nint a2, nint a3, int a4)
    {
        var onMainThread = Environment.CurrentManagedThreadId == frameworkThread;
        foreach (var subscriber in subscribers)
        {
            try
            {
                if (onMainThread) subscriber.Pose();
                else subscriber.Failed("posing ran off the game's main thread", null);
            }
            catch (Exception ex)
            {
                subscriber.Failed("posing failed", ex);
            }
        }
        return hook!.Original(a1, a2, a3, a4);
    }

    /// Before anything it poses is removed.
    public void Dispose()
    {
        subscribers = [];
        hook?.Dispose();
        hook = null;
    }
}
