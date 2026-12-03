using System.Linq;
using Dalamud.Bindings.ImGui;
using Oathbound.Plugin.Config;

namespace Oathbound.Plugin.UI;

/// Owner side: which of the Sub's offered collars `collar lock` names. Shared by every place that sends it.
public static class CollarPicker
{
    /// The picked collar if it's still offered, else the Sub's default for this Owner, else the first offered.
    public static PeerCollarEntry? Chosen(PairingState pairing) =>
        pairing.PeerCollars is not { Count: > 0 } collars ? null
        : collars.FirstOrDefault(c => c.Id == pairing.LastPickedCollarId) ?? collars.FirstOrDefault(c => c.IsDefault) ?? collars[0];

    /// Bare for a Sub whose catalog has no collars section, so an older Sub still gets its one collar.
    public static string LockCommand(PairingState pairing) =>
        Chosen(pairing) is { } chosen ? $"collar lock {chosen.Id}" : "collar lock";

    /// False when there's nothing to pick.
    public static bool Draw(Plugin plugin, PairingState pairing, string id, float width)
    {
        if (pairing.PeerCollars is not { Count: > 0 } collars)
            return false;
        var chosen = Chosen(pairing);
        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo($"##collarPick{id}", chosen?.Name ?? ""))
        {
            foreach (var collar in collars)
            {
                var label = collar.IsDefault ? $"{collar.Name} (their default for you)" : collar.Name;
                if (ImGui.Selectable($"{label}##{collar.Id}", collar.Id == chosen?.Id))
                {
                    pairing.LastPickedCollarId = collar.Id;
                    plugin.Configuration.SaveDisplayState();
                }
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Which of your Sub's collars \"Collar lock\" puts on. They choose which collars you may use.");
        return true;
    }
}
