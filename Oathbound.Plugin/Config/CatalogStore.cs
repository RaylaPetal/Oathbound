using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Oathbound.Plugin.Config;

/// Scanned and imported catalogs live in their own file, so an unrelated config.Save() doesn't rewrite them.
public sealed class CatalogStore
{
    private const string FileName = "catalogs.json";

    private static string FilePath => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, FileName);

    /// Migrates an older install's inline catalogs on first run. Never throws - worst case is empty catalogs and a rescan.
    public void LoadOrMigrate(PluginConfig config)
    {
        if (!File.Exists(FilePath))
            MigrateLegacy(config);
        else
            LoadInto(config);
        // Rewrites a config that still carries inline catalogs, so it shrinks right away.
        if (ClearLegacy(config))
            config.Save();
    }

    /// Temp-file-then-replace, so a crash mid-write can't leave a corrupt file.
    public void Save(PluginConfig config)
    {
        var data = new CatalogStoreData
        {
            GestureLocal = config.GestureMapping.LocalCatalog,
            GesturePeers = config.GestureMapping.PeerCatalogs,
            RestraintLocal = config.RestraintMapping.LocalCatalog,
            RestraintPeers = config.RestraintMapping.PeerCatalogs,
            MoodlesLocal = config.MoodlesMapping.LocalCatalog,
        };

        var directory = Plugin.PluginInterface.ConfigDirectory;
        if (!directory.Exists) directory.Create();

        var tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(data));
        if (File.Exists(FilePath))
            File.Replace(tempPath, FilePath, null);
        else
            File.Move(tempPath, FilePath);
        config.NotifyChanged();
    }

    private void LoadInto(PluginConfig config)
    {
        CatalogStoreData data;
        try
        {
            var json = File.ReadAllText(FilePath);
            data = JsonSerializer.Deserialize<CatalogStoreData>(json) ?? new CatalogStoreData();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Failed to read catalogs.json; starting with empty catalogs (a rescan will repopulate them).");
            data = new CatalogStoreData();
        }

        config.GestureMapping.LocalCatalog = data.GestureLocal;
        config.RestraintMapping.LocalCatalog = data.RestraintLocal;
        if (data.GesturePeers is not null || data.RestraintPeers is not null)
        {
            config.GestureMapping.PeerCatalogs = data.GesturePeers ?? new();
            config.RestraintMapping.PeerCatalogs = data.RestraintPeers ?? new();
        }
        else
            AssignSharedPeerCatalogs(config, data.GesturePeer, data.RestraintPeer);
        config.MoodlesMapping.LocalCatalog = data.MoodlesLocal;
    }

    private void MigrateLegacy(PluginConfig config)
    {
        var gesture = config.GestureMapping;
        var restraint = config.RestraintMapping;
        var moodles = config.MoodlesMapping;
        if (gesture.LegacyLocalCatalog is { } gl) gesture.LocalCatalog = gl;
        if (restraint.LegacyLocalCatalog is { } rl) restraint.LocalCatalog = rl;
        AssignSharedPeerCatalogs(config, gesture.LegacyImportedPeerCatalog, restraint.LegacyImportedPeerCatalog);
        if (moodles.LegacyLocalCatalog is { } ml) moodles.LocalCatalog = ml;

        Save(config);
    }

    /// Earlier versions kept one imported catalog for every Sub. It goes to each Owner pairing whose imported rows use
    /// it, or to the active one when none do; each Sub's next import then replaces its own copy.
    private static void AssignSharedPeerCatalogs(PluginConfig config, Dictionary<string, GestureExportEntry>? gestures,
        Dictionary<string, RestraintCatalogExportEntry>? restraints)
    {
        if (gestures is not { Count: > 0 } && restraints is not { Count: > 0 })
            return;
        gestures ??= new();
        restraints ??= new();
        var quick = config.QuickCommands;
        var owners = config.Pairings.Where(p => p.Direction == PairingDirection.OwnerSide && p.PairIdHash is { Length: > 0 })
            .Select(p => p.PairIdHash!).Distinct().ToList();
        var users = owners.Where(hash =>
            quick.AllRows(l => l.Gestures).Any(c => c.SourcePairIdHash == hash && c.Target is { } t && gestures.ContainsKey(t)) ||
            quick.AllRows(l => l.Restraints).Any(c => c.SourcePairIdHash == hash &&
                (c.RestraintCatalogId is { } id && restraints.ContainsKey(id) ||
                 c.RestraintRules?.Any(r => r.AnimationId is { } a && gestures.ContainsKey(a)) == true))).ToList();
        if (users.Count == 0)
            users.Add(config.ActiveOwnerPairIdHash ?? "");
        foreach (var hash in users)
        {
            config.GestureMapping.PeerCatalogs[hash] = new Dictionary<string, GestureExportEntry>(gestures);
            config.RestraintMapping.PeerCatalogs[hash] = new Dictionary<string, RestraintCatalogExportEntry>(restraints);
        }
    }

    /// The inline copies are only a migration source; with catalogs.json present they're stale and just held memory.
    private static bool ClearLegacy(PluginConfig config)
    {
        var had = config.GestureMapping.LegacyLocalCatalog is not null || config.GestureMapping.LegacyImportedPeerCatalog is not null
            || config.RestraintMapping.LegacyLocalCatalog is not null || config.RestraintMapping.LegacyImportedPeerCatalog is not null
            || config.MoodlesMapping.LegacyLocalCatalog is not null;
        config.GestureMapping.LegacyLocalCatalog = null;
        config.GestureMapping.LegacyImportedPeerCatalog = null;
        config.RestraintMapping.LegacyLocalCatalog = null;
        config.RestraintMapping.LegacyImportedPeerCatalog = null;
        config.MoodlesMapping.LegacyLocalCatalog = null;
        return had;
    }

    private sealed class CatalogStoreData
    {
        public Dictionary<string, GestureCatalogEntry> GestureLocal { get; set; } = new();
        /// Read only, from a file written before catalogs were kept per Sub.
        public Dictionary<string, GestureExportEntry>? GesturePeer { get; set; }
        public Dictionary<string, Dictionary<string, GestureExportEntry>>? GesturePeers { get; set; }
        public Dictionary<string, RestraintCatalogEntry> RestraintLocal { get; set; } = new();
        public Dictionary<string, RestraintCatalogExportEntry>? RestraintPeer { get; set; }
        public Dictionary<string, Dictionary<string, RestraintCatalogExportEntry>>? RestraintPeers { get; set; }
        public Dictionary<string, MoodlesStatusEntry> MoodlesLocal { get; set; } = new();
    }
}
