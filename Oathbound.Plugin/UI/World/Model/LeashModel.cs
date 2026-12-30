using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Dalamud.Plugin.Services;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;

namespace Oathbound.Plugin.UI;

/// The experimental 3D leash: a client-only object per leash showing a generated model, its bones laid along the
/// overlay's rope from a render hook. Local only: nothing is sent and no character is changed. Any failure turns it off
/// for the session and the overlay draws the leash as before.
public sealed class LeashModel : IDisposable
{
    private const long PenumbraCheckMs = 1000;

    private readonly PluginConfig config;
    private readonly PenumbraIpc penumbra;
    private readonly FollowCommand follow;
    private readonly LeashModelLooks looks;
    private readonly LeashModelActors actors;
    private readonly ConcurrentQueue<Guid> panicked = new();
    private readonly RenderPoseHook hook;
    private Dictionary<Guid, LeashModelSnapshot> building = new();
    private volatile IReadOnlyDictionary<Guid, LeashModelSnapshot> published = new Dictionary<Guid, LeashModelSnapshot>();
    /// Set from any thread; the framework thread acts on it.
    private volatile string? disabledReason;
    private bool cleanedUpAfterDisable;
    private uint territory;
    private long penumbraCheckedAt;
    private bool penumbraUp;
    private bool active;

    public LeashModel(PluginConfig config, PenumbraIpc penumbra, FollowCommand follow, RenderPoseHook hook)
    {
        this.config = config;
        this.penumbra = penumbra;
        this.follow = follow;
        this.hook = hook;
        hook.Subscribe(Pose, Disable);
        var files = new LeashModelFiles(Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "leash-model"));
        looks = new LeashModelLooks(penumbra, files);
        actors = new LeashModelActors(looks, penumbra);
        follow.LeashEnded += OnLeashEnded;
    }

    /// Whether the overlay should lay out snapshots for it.
    public bool Wanted => config.Show3DLeash && disabledReason is null && penumbraUp;

    public StatusMessage? Status =>
        !config.Show3DLeash ? null
        : disabledReason is { } reason ? StatusMessage.Error($"Unavailable this session: {reason}. Leashes are drawn as lines.")
        : !penumbraUp ? new StatusMessage(StatusKind.Caution, "Needs Penumbra. Leashes are drawn as lines.")
        : StatusMessage.Ok($"On. Up to {LeashModelActors.MaxModels} leashes nearest you are shown in 3D.");

    /// Draw thread, before the overlay lays out this frame's leashes.
    public void BeginFrame() => building = new Dictionary<Guid, LeashModelSnapshot>();

    public void Publish(LeashModelSnapshot snapshot) => building[snapshot.PairingId] = snapshot;

    public void EndFrame() => published = building;

    /// Whether the overlay should leave this leash's rope to the model.
    public bool IsShown(Guid pairingId) => Wanted && actors.IsShown(pairingId);

    /// Panic is the safeword: the model goes at once, and nothing in panic waits on it.
    private void OnLeashEnded(Guid pairingId, LeashEnd reason)
    {
        if (reason == LeashEnd.Panic) panicked.Enqueue(pairingId);
    }

    public void Update(IFramework framework)
    {
        hook.NoteFrameworkThread();
        try
        {
            while (panicked.TryDequeue(out var id)) actors.Remove(id);

            var now = Environment.TickCount64;
            if (Plugin.ClientState.TerritoryType != territory)
            {
                territory = Plugin.ClientState.TerritoryType;
                actors.RemoveAll();
            }

            if (disabledReason is not null)
            {
                if (!cleanedUpAfterDisable) TearDown(resetFailures: false);
                cleanedUpAfterDisable = true;
                return;
            }
            if (!config.Show3DLeash)
            {
                if (active) TearDown(resetFailures: true);
                return;
            }

            if (now - penumbraCheckedAt >= PenumbraCheckMs)
            {
                penumbraCheckedAt = now;
                var up = penumbra.IsAvailable;
                // Penumbra took its collections with it; ours are made again when it's back.
                if (penumbraUp && !up) TearDown(resetFailures: true);
                penumbraUp = up;
            }
            if (!penumbraUp) return;

            if (!hook.Ensure(out var hookError))
            {
                Disable("this game version isn't supported yet", hookError);
                return;
            }
            active = true;
            actors.Update(published, now);
            if (actors.Fault is { } fault) Disable(fault, null);
        }
        catch (Exception ex)
        {
            Disable("the leash objects failed", ex);
        }
    }

    /// From the render hook.
    private void Pose()
    {
        if (active && disabledReason is null) actors.Pose(published);
    }

    private void Disable(string reason, Exception? ex)
    {
        if (disabledReason is not null) return;
        disabledReason = reason;
        if (ex is null) Plugin.Log.Warning($"[leash-model] 3D leash off for this session: {reason}.");
        else Plugin.Log.Warning(ex, $"[leash-model] 3D leash off for this session: {reason}.");
    }

    private void TearDown(bool resetFailures)
    {
        active = false;
        if (resetFailures) actors.Reset();
        else actors.RemoveAll();
        looks.Clear();
    }

    /// The plugin disposes the render hook before this, so nothing poses an object being removed.
    public void Dispose()
    {
        follow.LeashEnded -= OnLeashEnded;
        active = false;
        actors.Dispose();
        looks.Dispose();
    }
}
