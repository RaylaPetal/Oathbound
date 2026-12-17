using System;
using System.Linq;
using System.Numerics;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit;
using KamiToolKit.Enums;
using KamiToolKit.Nodes;
using KamiToolKit.Overlay.UiOverlay;
using Lumina.Excel.Sheets;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Safety;

namespace Oathbound.Plugin.UI;

/// Status icons in KamiToolKit's own overlay, positioned each frame from the nameplate's name text. Nothing is
/// attached to the NamePlate addon, so other nameplate edits stay untouched. Disposing the controller removes every icon.
public sealed unsafe class StatusIconOverlay : OverlayNode
{
    /// Status icons are 24x32 (sampling 32 wide shows a sliver of the next icon). IconHeight is in nameplate units.
    private static readonly Vector2 IconTextureSize = new(24f, 32f);
    private const float IconHeight = 28f;
    private const float Gap = 2f;

    private readonly StatusIndicatorState state;
    private readonly uint[] iconIds;
    // Created lazily per slot.
    private readonly IconImageNode?[] icons = new IconImageNode?[AddonNamePlate.NumNamePlateObjects * 3];
    private bool warned;

    public StatusIconOverlay(StatusIndicatorState state, uint[] iconIds)
    {
        this.state = state;
        this.iconIds = iconIds;
        Size = new Vector2(1f, 1f);
    }

    public override OverlayLayer OverlayLayer => OverlayLayer.BehindUserInterface;

    protected override void OnUpdate()
    {
        try
        {
            Place();
        }
        catch (Exception ex)
        {
            HideAll();
            if (!warned)
            {
                warned = true;
                Plugin.Log.Warning(ex, "Status icons: nameplate layout couldn't be read - icons are off for this session.");
            }
        }
    }

    private void Place()
    {
        if (warned) { HideAll(); return; }

        var addon = (AddonNamePlate*)Plugin.GameGui.GetAddonByName("NamePlate").Address;
        if (addon == null || addon->AtkUnitBase.RootNode == null || !addon->AtkUnitBase.RootNode->IsVisible()) { HideAll(); return; }

        var framework = Framework.Instance();
        var ui3D = framework == null || framework->GetUIModule() == null ? null : framework->GetUIModule()->GetUI3DModule();
        if (ui3D == null) { HideAll(); return; }

        Span<bool> shown = stackalloc bool[AddonNamePlate.NumNamePlateObjects];
        var infos = ui3D->NamePlateObjectInfoPointers;
        var count = Math.Min(ui3D->NamePlateObjectInfoCount, infos.Length);
        for (var i = 0; i < count; i++)
        {
            var info = infos[i].Value;
            if (info == null || info->GameObject == null) continue;
            var index = info->NamePlateIndex;
            if (index < 0 || index >= AddonNamePlate.NumNamePlateObjects) continue;
            if (Plugin.ObjectTable.CreateObjectReference((nint)info->GameObject) is not IPlayerCharacter pc) continue;

            var status = state.Get(pc);
            if (!status.Any) continue;

            var nameText = addon->NamePlateObjectArray[index].NameText;
            if (nameText == null || !nameText->AtkResNode.IsVisible() || !addon->NamePlateObjectArray[index].NameContainer->IsVisible()) continue;

            PlaceRow(index, nameText, status);
            shown[index] = true;
        }

        for (var i = 0; i < shown.Length; i++)
            if (!shown[i]) HideSlot(i);
    }

    /// Scaled with the nameplate, which shrinks with distance.
    private void PlaceRow(int index, AtkTextNode* nameText, CharacterStatus status)
    {
        var res = &nameText->AtkResNode;
        var scale = AccumulatedScale(res);
        ushort textWidth = 0, textHeight = 0;
        nameText->GetTextDrawSize(&textWidth, &textHeight, null, 0, -1, false);

        var boxWidth = res->Width * scale;
        var drawnWidth = MathF.Min(textWidth * scale, boxWidth);
        // Names are centered in their text box.
        var textLeft = res->ScreenX + (boxWidth - drawnWidth) / 2f;
        var centerY = res->ScreenY + res->Height * scale / 2f;

        var height = IconHeight * scale;
        var width = height * IconTextureSize.X / IconTextureSize.Y;
        var active = new[] { status.Gagged, status.Restrained, status.Leashed };
        var x = textLeft - Gap * scale;
        for (var slot = 2; slot >= 0; slot--)
        {
            var node = Icon(index, slot);
            if (!active[slot] || iconIds[slot] == 0)
            {
                node.IsVisible = false;
                continue;
            }
            x -= width;
            node.Size = new Vector2(width, height);
            node.Position = new Vector2(x, centerY - height / 2f);
            node.IsVisible = true;
            x -= Gap * scale;
        }
    }

    private static float AccumulatedScale(AtkResNode* node)
    {
        var scale = 1f;
        for (var n = node; n != null; n = n->ParentNode)
            scale *= n->ScaleX > 0 ? n->ScaleX : 1f;
        return scale;
    }

    private IconImageNode Icon(int index, int slot)
    {
        ref var node = ref icons[index * 3 + slot];
        if (node is null)
        {
            node = new IconImageNode { TextureSize = IconTextureSize, IconId = iconIds[slot], IsVisible = false };
            node.AttachNode(this);
        }
        return node;
    }

    private void HideSlot(int index)
    {
        for (var slot = 0; slot < 3; slot++)
            if (icons[index * 3 + slot] is { IsVisible: true } node)
                node.IsVisible = false;
    }

    private void HideAll()
    {
        foreach (var node in icons)
            if (node is { IsVisible: true })
                node.IsVisible = false;
    }

    /// From the Status sheet by English name, so it works in any client language. 0 = not found, not drawn.
    public static uint[] ResolveIconIds()
    {
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(ClientLanguage.English);
        uint Find(string name) => sheet.FirstOrDefault(s => s.Icon != 0 && s.Name.ExtractText() == name).Icon;
        var ids = new[] { Find("Silence"), Find("Fetters"), Find("Bind") };
        if (ids.Any(id => id == 0))
            Plugin.Log.Warning($"Status icons: some icons weren't found in the Status sheet ({string.Join(", ", ids)}).");
        return ids;
    }
}

/// The plugin's one KamiToolKit host: status icons and the blindfold, started separately so one failing doesn't take the
/// other down. A failed start is retried a few times once logged in, instead of staying off for the session.
public sealed class StatusIconRenderer : IDisposable
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private readonly StatusIndicatorState state;
    private readonly BlindfoldService blindfold;
    private bool libraryReady;
    private OverlayController? controller;
    private bool iconsStarted, blindfoldStarted;
    private bool iconsFailed, blindfoldFailed;
    private BlindfoldOverlay? blindfoldNode;
    private int attempts;
    private DateTime nextAttemptUtc;
    private bool disposed;

    public StatusIconRenderer(StatusIndicatorState state, BlindfoldService blindfold)
    {
        this.state = state;
        this.blindfold = blindfold;
        TryStart();
    }

    /// False only once the blindfold has failed for good, so a blindfold restored at login isn't refused while a
    /// retry is still to come.
    public bool IsAvailable => blindfoldStarted || (!blindfoldFailed && attempts < MaxAttempts);

    /// From the framework tick.
    public void Tick()
    {
        if (disposed || (iconsStarted && blindfoldStarted) || attempts >= MaxAttempts || DateTime.UtcNow < nextAttemptUtc
            || !Plugin.ClientState.IsLoggedIn)
            return;
        TryStart();
    }

    private void TryStart()
    {
        attempts++;
        nextAttemptUtc = DateTime.UtcNow + RetryDelay;
        var last = attempts >= MaxAttempts;
        try
        {
            if (!libraryReady)
            {
                KamiToolKitLibrary.Initialize(Plugin.PluginInterface, "Oathbound");
                libraryReady = true;
            }
            controller ??= new OverlayController();
        }
        catch (Exception ex)
        {
            // A half-done start is undone before the next try, so its hooks aren't installed twice.
            if (!libraryReady)
                try { KamiToolKitLibrary.Dispose(); } catch { /* best effort */ }
            controller = null;
            Warn(ex, last ? "overlay failed to start - nameplate icons and blindfolds are off for this session" : "overlay failed to start - trying again shortly");
            iconsFailed = blindfoldFailed = last;
            return;
        }

        var host = controller;
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            if (disposed || host != controller)
                return;
            if (!iconsStarted)
                StartNode(() => new StatusIconOverlay(state, StatusIconOverlay.ResolveIconIds()), "nameplate icons", last,
                    () => iconsStarted = true, () => iconsFailed = true);
            if (!blindfoldStarted)
                StartNode(() => blindfoldNode = new BlindfoldOverlay(blindfold), "blindfolds", last,
                    () => blindfoldStarted = true, () => blindfoldFailed = true);
        });
    }

    private void StartNode(Func<OverlayNode> create, string what, bool last, System.Action started, System.Action failedForGood)
    {
        try
        {
            controller!.AddNode(create());
            started();
        }
        catch (Exception ex)
        {
            Warn(ex, last ? $"{what} failed to start and are off for this session" : $"{what} failed to start - trying again shortly");
            if (last)
                failedForGood();
        }
    }

    // Fails closed: without the blindfold node a Blindfolded restraint is refused; everything else keeps working.
    private static void Warn(Exception ex, string what) => Plugin.Log.Warning(ex, $"Status icons: {what}.");

    public void Dispose()
    {
        disposed = true;
        blindfoldNode?.ShowNameplates();
        controller?.Dispose();
        if (libraryReady)
            KamiToolKitLibrary.Dispose();
    }
}
