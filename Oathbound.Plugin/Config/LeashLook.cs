using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Oathbound.Plugin.Config;

public enum LeashType { Chain, Nipples, Plug, Cuffs }

/// What the Owner chose a leash to look like. Travels as `style:<type>.<metal>.<handle>` words, never indices.
public sealed record LeashLook(LeashType Type, string Metal, string Handle)
{
    /// A leash sent without a look: a bare `leash`, or from an older Owner.
    public static readonly LeashLook Default = new(LeashType.Chain, LeashPalette.DefaultMetal, LeashPalette.DefaultHandle);

    public string Format() => $"{LeashPalette.TypeWord(Type)}.{Metal}.{Handle}";

    /// Null for anything not in the palettes, so an unknown word is refused rather than guessed.
    public static LeashLook? TryParse(string text)
    {
        var parts = text.Split('.');
        if (parts.Length != 3 || LeashPalette.TypeOf(parts[0]) is not { } type
            || !LeashPalette.Metals.ContainsKey(parts[1]) || !LeashPalette.Handles.ContainsKey(parts[2]))
            return null;
        return new LeashLook(type, parts[1], parts[2]);
    }

    public Vector3 MetalColor => LeashPalette.Metals.GetValueOrDefault(Metal, LeashPalette.Metals[LeashPalette.DefaultMetal]);
    public Vector3 HandleColor => LeashPalette.Handles.GetValueOrDefault(Handle, LeashPalette.Handles[LeashPalette.DefaultHandle]);

    public bool IsIntimate => Type is LeashType.Nipples or LeashType.Plug;
}

public static class LeashPalette
{
    public const string DefaultMetal = "iron";
    public const string DefaultHandle = "brown";

    /// Iron is what a leash without colours is drawn in; it isn't offered in the picker.
    public static readonly IReadOnlyDictionary<string, Vector3> Metals = new Dictionary<string, Vector3>
    {
        ["iron"] = new(0.33f, 0.34f, 0.37f),
        ["steel"] = new(0.55f, 0.58f, 0.62f),
        ["silver"] = new(0.80f, 0.81f, 0.84f),
        ["gold"] = new(0.85f, 0.65f, 0.20f),
        ["rosegold"] = new(0.85f, 0.55f, 0.50f),
        ["copper"] = new(0.75f, 0.42f, 0.22f),
        ["black"] = new(0.10f, 0.10f, 0.11f),
        ["gunmetal"] = new(0.22f, 0.24f, 0.27f),
    };

    public static readonly IReadOnlyDictionary<string, Vector3> Handles = new Dictionary<string, Vector3>
    {
        ["brown"] = new(0.36f, 0.22f, 0.12f),
        ["tan"] = new(0.68f, 0.50f, 0.32f),
        ["red"] = new(0.62f, 0.08f, 0.10f),
        ["pink"] = new(0.92f, 0.45f, 0.65f),
        ["purple"] = new(0.45f, 0.20f, 0.62f),
        ["blue"] = new(0.15f, 0.25f, 0.62f),
        ["white"] = new(0.92f, 0.92f, 0.90f),
        ["black"] = new(0.08f, 0.08f, 0.09f),
    };

    /// Picker order; iron is only the colourless default.
    public static readonly string[] PickerMetals = ["steel", "silver", "gold", "rosegold", "copper", "black", "gunmetal"];

    public static string MetalLabel(string word) => word switch
    {
        "rosegold" => "Rose gold",
        _ => char.ToUpperInvariant(word[0]) + word[1..],
    };

    public static string TypeWord(LeashType type) => type switch
    {
        LeashType.Nipples => "nipples",
        LeashType.Plug => "plug",
        LeashType.Cuffs => "cuffs",
        _ => "chain",
    };

    public static LeashType? TypeOf(string word) => word switch
    {
        "chain" => LeashType.Chain,
        "nipples" => LeashType.Nipples,
        "plug" => LeashType.Plug,
        "cuffs" => LeashType.Cuffs,
        _ => null,
    };

    public static string TypeLabel(LeashType type) => type switch
    {
        LeashType.Nipples => "Nipple chain",
        LeashType.Plug => "Plug",
        LeashType.Cuffs => "Handcuffs",
        _ => "Chain",
    };

    /// For migrating a custom leash colour to the closest picker metal.
    public static string NearestMetal(Vector3 color) =>
        PickerMetals.OrderBy(m => Vector3.DistanceSquared(Metals[m], color)).First();
}
