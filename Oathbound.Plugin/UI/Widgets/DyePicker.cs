using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace Oathbound.Plugin.UI;

/// A combo of the game's dyes with colour swatches; 0 is "No dye".
public static class DyePicker
{
    private sealed record Dye(byte Id, string Name, Vector4 Color);

    private static List<Dye>? dyes;
    private static readonly Dictionary<string, string> searches = new();

    private static List<Dye> Dyes()
    {
        if (dyes is not null)
            return dyes;
        try
        {
            dyes = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Stain>()
                .Where(row => row.RowId is > 0 and <= byte.MaxValue && !row.Name.IsEmpty)
                .Select(row => new Dye((byte)row.RowId, row.Name.ExtractText(), ToColor(row.Color)))
                .Where(d => d.Name.Length > 0)
                .ToList();
        }
        catch (Exception ex)
        {
            // Dyes are cosmetic: without the sheet only "No dye" is offered.
            Plugin.Log.Warning(ex, "Couldn't read the dye list.");
            dyes = new();
        }
        return dyes;
    }

    /// The sheet stores 0xRRGGBB.
    private static Vector4 ToColor(uint rgb) => new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);

    public static string NameOf(byte id) => id == 0 ? "No dye" : Dyes().FirstOrDefault(d => d.Id == id)?.Name ?? $"Dye #{id}";

    /// True when the choice changed.
    public static bool Draw(string label, ref byte stain, float width)
    {
        var changed = false;
        var selected = stain;
        var current = Dyes().FirstOrDefault(d => d.Id == selected);
        if (current is not null)
        {
            Swatch(current.Color);
            ImGui.SameLine();
        }
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo(label, NameOf(stain)))
            return false;

        var search = searches.GetValueOrDefault(label, "");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##dyeSearch", "Search...", ref search, 32))
            searches[label] = search;
        if (ImGui.Selectable("No dye", stain == 0))
        {
            stain = 0;
            changed = true;
        }
        foreach (var dye in Dyes().Where(d => search.Length == 0 || d.Name.Contains(search, StringComparison.OrdinalIgnoreCase)))
        {
            Swatch(dye.Color);
            ImGui.SameLine();
            if (ImGui.Selectable($"{dye.Name}##dye{dye.Id}", dye.Id == stain))
            {
                stain = dye.Id;
                changed = true;
            }
        }
        ImGui.EndCombo();
        return changed;
    }

    private static void Swatch(Vector4 color)
    {
        var size = ImGui.GetFrameHeight() * 0.7f;
        var start = ImGui.GetCursorScreenPos() + new Vector2(0, (ImGui.GetFrameHeight() - size) / 2f);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + new Vector2(size), ImGui.GetColorU32(color), 3f);
        draw.AddRect(start, start + new Vector2(size), ImGui.GetColorU32(ImGuiCol.Border), 3f);
        ImGui.Dummy(new Vector2(size, ImGui.GetFrameHeight()));
    }
}
