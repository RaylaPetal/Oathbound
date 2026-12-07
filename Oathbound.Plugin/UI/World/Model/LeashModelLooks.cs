using System;
using System.Collections.Generic;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;

namespace Oathbound.Plugin.UI;

/// One Penumbra temporary collection per look, redirecting the borrowed model's files to the generated ones.
public sealed class LeashModelLooks : IDisposable
{
    public const int MaxLooks = 8;
    private const string ModTag = "OathboundLeash";
    private const int ModPriority = 99;

    private readonly PenumbraIpc penumbra;
    private readonly LeashModelFiles files;
    private readonly Dictionary<string, Guid> collections = new();

    public LeashModelLooks(PenumbraIpc penumbra, LeashModelFiles files)
    {
        this.penumbra = penumbra;
        this.files = files;
    }

    /// The key the collection is filed under: past the cap, every new look shares the default look's.
    public string KeyFor(LeashStyle style, LeashLook look)
    {
        if (ForAllKey is not null) return ForAllKey;
        var key = LeashModelFiles.Hash(style, look);
        return collections.ContainsKey(key) || collections.Count < MaxLooks ? key : LeashModelFiles.Hash(style, LeashLook.Default);
    }

    /// Null if Penumbra refused, or the files couldn't be written.
    public Guid? CollectionFor(LeashStyle style, LeashLook look)
    {
        var key = KeyFor(style, look);
        if (collections.TryGetValue(key, out var known)) return known;
        if (key != LeashModelFiles.Hash(style, look)) look = LeashLook.Default;

        Dictionary<string, string> paths;
        try
        {
            paths = new Dictionary<string, string>(files.Ensure(style, look));
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[leash-model] couldn't write the leash model files");
            return null;
        }

        if (penumbra.TryCreateTemporaryCollection("Oathbound leash") is not { } collection) return null;
        if (!penumbra.TryAddTemporaryMod(ModTag, collection, paths, ModPriority))
        {
            penumbra.TryDeleteTemporaryCollection(collection);
            return null;
        }
        collections[key] = collection;
        return collection;
    }

    /// Set once Penumbra wouldn't give a leash object its own collection: the files then go to every object showing the
    /// borrowed model, so every leash shares this one look.
    public string? ForAllKey { get; private set; }

    public bool UseForAll(LeashStyle style, LeashLook look)
    {
        if (ForAllKey is not null) return true;
        Dictionary<string, string> paths;
        try
        {
            paths = new Dictionary<string, string>(files.Ensure(style, look));
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[leash-model] couldn't write the leash model files");
            return false;
        }
        if (!penumbra.TryAddTemporaryModAll(ModTag, paths, ModPriority)) return false;
        ForAllKey = LeashModelFiles.Hash(style, look);
        Plugin.Log.Information("[leash-model] Penumbra won't give a leash object its own files - they go to every Zazel instead.");
        return true;
    }

    /// A collection's temporary mod goes with it.
    public void Clear()
    {
        foreach (var collection in collections.Values) penumbra.TryDeleteTemporaryCollection(collection);
        collections.Clear();
        if (ForAllKey is not null) penumbra.TryRemoveTemporaryModAll(ModTag, ModPriority);
        ForAllKey = null;
    }

    public void Dispose() => Clear();
}
