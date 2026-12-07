using System;
using System.Collections.Generic;
using System.Linq;
using Penumbra.Api.Enums;
using Penumbra.Api.IpcSubscribers;

namespace Oathbound.Plugin.Ipc;

/// All writes are temporary and source-scoped.
public sealed class PenumbraIpc : IDisposable
{
    private const string Source = "Oathbound";

    /// Locked so no other plugin (or Penumbra's UI) can change the held mod's settings; unlocked ones were routinely
    /// overwritten mid-restraint. Only this key removes the lock, so everything is released on unload.
    private const int LockKey = 0x4F617468; // "Oath"

    /// High enough that the held mod wins file conflicts; priority 0 lost every one.
    private const int ClaimPriority = 1_000_000;

    private readonly Luna.EventSubscriber<ModSettingChange, Guid, string, bool> modSettingChanged;

    /// Includes Penumbra dropping temporary settings after a mod's structure changed, which a lock doesn't prevent.
    public event Action<Guid, string>? SettingChanged;

    private readonly Config.PluginConfig config;

    public PenumbraIpc(Config.PluginConfig config)
    {
        this.config = config;
        modSettingChanged = ModSettingChanged.Subscriber(Plugin.PluginInterface, (_, collection, mod, _) => SettingChanged?.Invoke(collection, mod));
    }

    public void Dispose() => modSettingChanged.Dispose();
    private readonly GetModList getModList = new(Plugin.PluginInterface);
    private readonly ApiVersion apiVersion = new(Plugin.PluginInterface);

    /// Any exception means unavailable.
    public bool IsAvailable { get { try { apiVersion.Invoke(); return true; } catch { return false; } } }
    private readonly GetModPath getModPath = new(Plugin.PluginInterface);
    private readonly GetModDirectory getModDirectory = new(Plugin.PluginInterface);
    private readonly GetChangedItems getChangedItems = new(Plugin.PluginInterface);
    private readonly GetCollectionForObject getCollectionForObject = new(Plugin.PluginInterface);
    private readonly GetCurrentModSettings getCurrentModSettings = new(Plugin.PluginInterface);
    private readonly GetCurrentModSettingsWithTemp getCurrentModSettingsWithTemp = new(Plugin.PluginInterface);
    private readonly SetTemporaryModSettings setTemporaryModSettings = new(Plugin.PluginInterface);
    private readonly GetAvailableModSettings getAvailableModSettings = new(Plugin.PluginInterface);
    private readonly RemoveTemporaryModSettings removeTemporaryModSettings = new(Plugin.PluginInterface);
    private readonly RedrawObject redrawObject = new(Plugin.PluginInterface);

    public Dictionary<string, string>? TryGetModList() { try { return getModList.Invoke(); } catch { return null; } }
    public string? TryGetModDirectory() { try { return getModDirectory.Invoke(); } catch { return null; } }
    public string? TryGetModPath(string directory, string name)
    {
        try { var (ec, path, _, _) = getModPath.Invoke(directory, name); return ec == PenumbraApiEc.Success ? path : null; }
        catch { return null; }
    }
    public IReadOnlySet<uint> TryGetChangedItemIds(string directory, string name)
    {
        try
        {
            var raw = getChangedItems.Invoke(directory, name);
            var json = System.Text.Json.JsonSerializer.Serialize(raw);
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var result = new HashSet<uint>();
            CollectItemIds(document.RootElement, result);
            return result;
        }
        catch { return new HashSet<uint>(); }
    }

    private static void CollectItemIds(System.Text.Json.JsonElement element, HashSet<uint> result)
    {
        if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.NameEquals("ItemId") || property.NameEquals("itemId"))
                    if (property.Value.TryGetUInt32(out var id) && id > 0) result.Add(id);
                CollectItemIds(property.Value, result);
            }
        }
        else if (element.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var child in element.EnumerateArray()) CollectItemIds(child, result);
    }
    public Guid? TryGetLocalPlayerCollectionId()
    {
        try
        {
            var (valid, _, collection) = getCollectionForObject.Invoke(0);
            if (!valid)
            {
                Plugin.Log.Warning("Penumbra: could not resolve the local player's effective collection (GetCollectionForObject reported invalid).");
                return null;
            }
            return collection.Id;
        }
        catch (Exception ex) { Plugin.Log.Error(ex, "Failed to resolve the local player's Penumbra collection."); return null; }
    }
    public (bool Enabled, Dictionary<string, List<string>>? Selections) TryGetCurrentSettings(Guid collection, string directory)
    {
        try { var (_, settings) = getCurrentModSettings.Invoke(collection, directory); return settings is { } s ? (s.Item1, s.Item3) : (false, null); }
        catch { return (false, null); }
    }
    /// True when the effective settings are still our own claim, so there's nothing to put back.
    public bool IsHeld(Guid collection, string directory, IReadOnlyDictionary<string, IReadOnlyList<string>> selections)
    {
        try
        {
            var (ec, settings) = getCurrentModSettingsWithTemp.Invoke(collection, directory, key: LockKey);
            if (ec != PenumbraApiEc.Success || settings is not { } s)
                return false;
            var (enabled, priority, current, _, temporary) = s;
            return temporary && enabled && priority == ClaimPriority
                // An empty group may have been left out for its default (WithoutEmptySingleGroups).
                && selections.All(group => group.Value.Count == 0
                    || current.TryGetValue(group.Key, out var options) && options.ToHashSet().SetEquals(group.Value));
        }
        catch { return false; }
    }

    public PenumbraApiEc SetTemporarySettings(Guid collection, string directory, IReadOnlyDictionary<string, IReadOnlyList<string>> selections)
    {
        try
        {
            var ec = setTemporaryModSettings.Invoke(collection, directory, false, true, ClaimPriority, WithoutEmptySingleGroups(directory, selections), Source, LockKey);
            if (ec != PenumbraApiEc.Success)
                Plugin.Log.Warning($"Penumbra: failed to apply temporary settings for mod \"{directory}\": {ec}.");
            return ec;
        }
        catch (Exception ex) { Plugin.Log.Error(ex, "Failed to apply temporary gesture mod settings."); return PenumbraApiEc.UnknownError; }
    }

    /// Penumbra rejects a single-choice group given no option (OptionMissing) but gives a group that's left out its
    /// default. An unconfigured mod's scan, and Reactions saved from it, carry such empty groups.
    private IReadOnlyDictionary<string, IReadOnlyList<string>> WithoutEmptySingleGroups(string directory, IReadOnlyDictionary<string, IReadOnlyList<string>> selections)
    {
        if (selections.Values.All(options => options.Count > 0))
            return selections;
        IReadOnlyDictionary<string, (string[], GroupType)>? groups;
        try { groups = getAvailableModSettings.Invoke(directory); }
        catch { return selections; }
        if (groups is null)
            return selections;
        // Penumbra matches group names ignoring case.
        var single = new HashSet<string>(groups.Where(g => g.Value.Item2 == GroupType.Single).Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
        return selections.Where(s => s.Value.Count > 0 || !single.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value);
    }
    public bool TryRemoveTemporarySettings(Guid collection, string directory)
    {
        try
        {
            var ec = removeTemporaryModSettings.Invoke(collection, directory, LockKey);
            if (ec != PenumbraApiEc.Success)
            {
                Plugin.Log.Warning($"Penumbra: failed to remove temporary settings for mod \"{directory}\": {ec}.");
                return false;
            }
            return true;
        }
        catch (Exception ex) { Plugin.Log.Error(ex, "Failed to remove temporary gesture mod settings."); return false; }
    }
    /// A no-op that reports success unless the Sub turned on "Redraw after a mod change", or `force` (a restraint
    /// set to always redraw when it goes on).
    public bool TryRedrawLocalPlayer(bool force = false)
    {
        if (!config.RedrawAfterModChange && !force)
            return true;
        try { redrawObject.Invoke(0); return true; }
        catch (Exception ex) { Plugin.Log.Error(ex, "Failed to redraw the local player after a temporary Penumbra activation."); return false; }
    }

    private readonly CreateTemporaryCollection createTemporaryCollection = new(Plugin.PluginInterface);
    private readonly DeleteTemporaryCollection deleteTemporaryCollection = new(Plugin.PluginInterface);
    private readonly AddTemporaryMod addTemporaryMod = new(Plugin.PluginInterface);
    private readonly AssignTemporaryCollection assignTemporaryCollection = new(Plugin.PluginInterface);

    public Guid? TryCreateTemporaryCollection(string name)
    {
        try { return createTemporaryCollection.Invoke(Source, name, out var id) == PenumbraApiEc.Success ? id : null; }
        catch { return null; }
    }

    public bool TryDeleteTemporaryCollection(Guid collection)
    {
        try { return deleteTemporaryCollection.Invoke(collection) is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged; }
        catch { return false; }
    }

    public bool TryAddTemporaryMod(string tag, Guid collection, Dictionary<string, string> paths, int priority)
    {
        try { return addTemporaryMod.Invoke(tag, collection, paths, string.Empty, priority) == PenumbraApiEc.Success; }
        catch { return false; }
    }

    /// The result as Penumbra gave it, for the log; null if Penumbra couldn't be reached.
    public PenumbraApiEc? TryAssignTemporaryCollection(Guid collection, int objectIndex)
    {
        try { return assignTemporaryCollection.Invoke(collection, objectIndex, true); }
        catch { return null; }
    }

    private readonly AddTemporaryModAll addTemporaryModAll = new(Plugin.PluginInterface);
    private readonly RemoveTemporaryModAll removeTemporaryModAll = new(Plugin.PluginInterface);
    private readonly SetCutsceneParentIndex setCutsceneParentIndex = new(Plugin.PluginInterface);

    /// Applies in every collection, so to every object showing those game files.
    public bool TryAddTemporaryModAll(string tag, Dictionary<string, string> paths, int priority)
    {
        try { return addTemporaryModAll.Invoke(tag, paths, string.Empty, priority) == PenumbraApiEc.Success; }
        catch { return false; }
    }

    public bool TryRemoveTemporaryModAll(string tag, int priority)
    {
        try { return removeTemporaryModAll.Invoke(tag, priority) is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged; }
        catch { return false; }
    }

    /// Penumbra treats a client-made object as a copy of the local player until told otherwise.
    public bool TrySetCutsceneParent(int objectIndex, int parentIndex)
    {
        try { return setCutsceneParentIndex.Invoke(objectIndex, parentIndex) == PenumbraApiEc.Success; }
        catch { return false; }
    }

    public bool TryRedraw(int objectIndex)
    {
        try { redrawObject.Invoke(objectIndex); return true; }
        catch { return false; }
    }
}
