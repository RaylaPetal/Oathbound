using System.Linq;
using Oathbound.Plugin.Config;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using static Oathbound.Plugin.UI.Layout;

namespace Oathbound.Plugin.UI;

/// The Owner's own saved items that use an animation or restraint the active Sub no longer shares. Imported rows are
/// replaced by the next sync; these belong to the Owner, so they're listed to fix, never removed for them.
public partial class ModuleWindow
{
    private void DrawStaleAnimationReferences()
    {
        var config = plugin.Configuration;
        var catalog = config.PeerGestureCatalog;
        // Before the first import everything would look missing.
        if (catalog.Count == 0)
            return;

        var quick = config.QuickCommands.Gestures;
        var commands = quick.Where(c => c.SourcePairIdHash is null && c.Target is { } t && !catalog.ContainsKey(t)).ToList();
        var oaths = config.ActivePairing?.Rulebook.Draft.Oaths
            .Where(o => o.AnimationId.Length > 0 && !catalog.ContainsKey(o.AnimationId)).ToList() ?? [];
        if (commands.Count == 0 && oaths.Count == 0)
            return;

        using (Section.Begin("staleAnimations", $"Not in {SubName()}'s catalog"))
        {
            Status.Line(StatusKind.Caution, $"These use an animation {SubName()} no longer shares, so sending them fails on their side.");
            foreach (var cmd in commands)
            {
                using var id = ImRaii.PushId($"staleGesture_{cmd.Target}_{cmd.Label}");
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(cmd.Label);
                ContinueRowOrWrap(ButtonWidth("Delete"));
                if (ConfirmDelete.Button("delete", cmd.Label))
                {
                    quick.Remove(cmd);
                    CancelQuickCommandEdit();
                    config.Save();
                    break;
                }
            }
            foreach (var oath in oaths)
                IconGlyph.WrappedDisabled($"Oath \"{oath.Name}\" greets with {(oath.AnimationLabel.Length > 0 ? oath.AnimationLabel : "an animation")} - pick another in the Rulebook.");
        }
    }

    private void DrawStaleRestraintReferences()
    {
        var config = plugin.Configuration;
        var animations = config.PeerGestureCatalog;
        var restraints = config.PeerRestraintCatalog;
        if (animations.Count == 0 && restraints.Count == 0)
            return;

        var stale = config.QuickCommands.Restraints.Where(c =>
            c.RestraintRules?.Any(r => r.AnimationId is { } a && animations.Count > 0 && !animations.ContainsKey(a)) == true ||
            c.SourcePairIdHash is null && c.RestraintCatalogId is { } id && restraints.Count > 0 && !restraints.ContainsKey(id)).ToList();
        if (stale.Count == 0)
            return;

        using (Section.Begin("staleRestraints", $"Not in {SubName()}'s catalog"))
        {
            Status.Line(StatusKind.Caution, $"These use a restraint mod or animation {SubName()} no longer shares. Change their rules or delete them above.");
            foreach (var cmd in stale)
                ImGui.BulletText(cmd.Label);
        }
    }

    private string SubName() => plugin.Configuration.ActivePairing?.PeerName ?? "your Sub";
}
