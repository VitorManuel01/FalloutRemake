using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private async Task CheckRpuBarterUi(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        string catalogHash = catalog.Source.Sha256;
        MapDocument Load(int map) => catalog.Load(data, map);
        ScriptDialogueProfile Profile() => ScriptDialogueProfile.Create(data);
        WorldSession NewWorld(int map) => new(Load, ArroyoPrologue.Maps, map, prototypes.Get, scriptProfile: Profile);
        WorldSession Restore(WorldCheckpoint saved) => WorldSession.Restore(Load, ArroyoPrologue.Maps,
            CheckpointFile.Decode(CheckpointFile.Encode(saved)), catalogHash, runtimePrototype: prototypes.Get, scriptProfile: Profile);

        // Start the fixture in the village with funds collected from an original Temple container.
        // The checkpoint enters both original maps without staging any dialogue grants or quest effects.
        var temple = NewWorld(3);
        var funds = temple.DebugGrantableItems().First(item => item.Pid == 49
            && temple.DebugGrantItem(item.OwnerKey, item.ItemKey, 1) == ItemTakeStatus.Ready);
        var start = temple.Capture(catalogHash);
        var village = NewWorld(4);
        var world = Restore(start with
        {
            CurrentMap = 4,
            Areas = start.Areas.Append(village.Capture(catalogHash).Areas.Single()).ToArray(),
            Entries = start.Entries! with { EnteredMaps = new[] { 3, 4 } }
        });

        static MapObject Actor(WorldSession session, string path)
        {
            var binding = session.Current.Map.ScriptBindings.Single(row => row.Program.Path == path);
            return session.Current.Map.ObjectLayers.SelectMany(layer => layer.Objects).Single(obj => obj.Header.Sid == binding.Sid);
        }

        static void Approach(WorldSession session, MapObject npc)
        {
            int elevation = npc.Header.Elevation;
            var navigation = session.Current.Doors.Navigation(elevation);
            int hex = Enumerable.Range(0, 6).Select(direction => FalloutGrid.Neighbor(npc.Header.Tile, direction))
                .First(tile => tile.HasValue && navigation.Walkable(tile.Value) && !navigation.IsExit(tile.Value))!.Value;
            session.Current.Travel.Arrive(new(session.CurrentMap, elevation, hex, 0));
        }

        var morlis = Actor(world, "scripts/acmorlis.int");
        Approach(world, morlis);
        AssertPrl04(world.InspectBarter(morlis.Key, false)?.Stock.SingleOrDefault() is { Source.Header.Pid: 278, Quantity: 1 },
            "RPU Morlis does not offer the original flint.");
        var elder = Actor(world, "scripts/ahelder.int");
        Approach(world, elder);
        AssertPrl04(world.InspectBarter(elder.Key, false) is { } elderMarket
            && elderMarket.Stock.All(item => item.Source.Header.Pid != BarterRules.CapsPid), "RPU Elder's quest Caps became tradable.");
        var bridge = NewWorld(5);
        var mynoc = Actor(bridge, "scripts/acmynoc.int");
        Approach(bridge, mynoc);
        AssertPrl04(bridge.InspectBarter(mynoc.Key, false)?.Stock.SingleOrDefault() is { Source.Header.Pid: 4, Quantity: 1 },
            "RPU Mynoc's knife or equipped spear is classified incorrectly.");

        var lucas = Actor(world, "scripts/acfist.int");
        Approach(world, lucas);
        _campaign = world;
        BindCurrentArea();
        ChangeElevation(world.Location.Elevation);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        ExecuteFriendlyInteraction(_layout!.Objects.Single(o => o.Source.Key == lucas.Key));

        // After PRL-02 RPU (f9c222b), RPU acfist.int runs through the verified INT script dialogue (_villageDialogue) with BARTER;
        // if an unverified RPU profile falls back to _npcDialogueWindow, support that path as well.
        var scriptTalk = _villageDialogue;
        var npcTalk = _npcDialogueWindow;
        if (scriptTalk?.Visible == true && world.ActiveScriptTalk?.Open == true)
        {
            var barter = scriptTalk.GetNodeOrNull<Button>("DialogueLayout/DialogueBarter");
            AssertPrl04(barter?.Visible == true, "BARTER is missing from RPU Lucas's active script dialogue.");
            barter!.EmitSignal(BaseButton.SignalName.Pressed);
        }
        else
        {
            AssertPrl04(npcTalk?.Visible == true && world.ActiveScriptTalk == null, "The RPU Lucas interaction did not open its supported dialogue window.");
            npcTalk!.PressBarter();
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var win = _barterWindow;
        AssertPrl04(win?.Visible == true && win.HasClassicBarterArt && win.ReadableLayout
            && (scriptTalk != null ? !scriptTalk.Visible : !npcTalk!.Visible),
            "RPU BARTER did not open the classic trade window.");

        var market = world.InspectBarter(lucas.Key, false)!;
        var powder = market.Stock.Single();
        var offer = market.Player.Single(item => item.Source.Key == funds.ItemKey);
        AssertPrl04(powder.Source.Header.Pid == 273 && powder.Cost == 20 && powder.Quantity == 1,
            "RPU Lucas's stock does not match the MAP and PRO.");
        AssertPrl04(win!.SelectMerchantItem(powder.Key) && win.MoveSelected(1), "Could not offer the RPU powder.");
        win.PressOffer();
        AssertPrl04(win.LastStatus == BarterTradeStatus.InsufficientOffer && win.MerchantOfferCount == 1
            && world.Carried.Any(item => item.Source.Key == funds.ItemKey), "An empty RPU offer changed custody.");
        AssertPrl04(win.SelectPlayerItem(offer.Key) && win.MoveSelected(1), "Could not add the RPU funding item.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl03-rpu-barter.png"));
        win.PressOffer();
        AssertPrl04(win.LastStatus == BarterTradeStatus.Ready && world.Carried.All(item => item.Source.Key != funds.ItemKey)
            && world.Carried.Any(item => item.Source.Key == powder.Source.Key),
            $"RPU trade did not update the live bag: {win.LastStatus}, offered {offer.Cost}, ask {market.Pricing.MerchantValue(powder.Cost, 0)}.");
        win.PressTalk();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (scriptTalk != null)
        {
            AssertPrl04(_barterWindow == null && _villageDialogue == scriptTalk && scriptTalk.Visible && world.ActiveScriptTalk?.Open == true,
                "RPU TALK did not resume the same active script dialogue.");
            scriptTalk.EmitSignal(AcceptDialog.SignalName.Canceled);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        else
        {
            AssertPrl04(_barterWindow == null && _npcDialogueWindow == npcTalk && npcTalk!.Visible, "RPU TALK did not resume the same NPC window.");
            CloseNpcDialogueWindow();
        }

        var purchased = world.Capture(catalogHash);
        var restored = Restore(purchased);
        var bought = restored.Carried.Single(item => item.Source.Key == powder.Source.Key);
        AssertPrl04(restored.UseDrug(bought, new SeededCombatRandom(1), false).Status == DrugUseStatus.Ready,
            "The RPU powder could not be used after loading the purchase.");
        restored = Restore(restored.Capture(catalogHash));
        AssertPrl04(restored.Carried.All(item => item.Source.Key != powder.Source.Key)
            && restored.InspectBarter(lucas.Key, false)?.Stock.Single().Source.Key == funds.ItemKey,
            "RPU checkpoint did not preserve consumption and the merchant's cross-map item.");

        void RefusesScriptState(SavedScriptWorld invalid)
        {
            try { Restore(purchased with { Script = invalid }); }
            catch (InvalidDataException) { return; }
            throw new InvalidDataException("RPU barter checkpoint accepted unauthorized state.");
        }
        var persisted = purchased.Script!;
        if (persisted.Profile == "rpu-arroyo-barter-v1")
        {
            RefusesScriptState(persisted with { Globals = new[] { new SavedScriptVar(0, 999) } });
            RefusesScriptState(persisted with { Granted = new[] { persisted.Granted.Single() with { Quantity = 2 } } });
            RefusesScriptState(persisted with { Granted = new[] { persisted.Granted.Single() with { Npc = elder.Key, Pid = BarterRules.CapsPid } } });
        }
        else
        {
            // Verified RPU dialogue profile (PRL-02 RPU): reject forged profile, invalid globals, over-quantity grants and nonexistent NPC items,
            // and also verify the legacy barter-only profile ("rpu-arroyo-barter-v1") still rejects scripted globals and Elder Caps.
            RefusesScriptState(persisted with { Profile = "forged-rpu-profile" });
            RefusesScriptState(persisted with { Globals = new[] { new SavedScriptVar(-1, 999) } });
            RefusesScriptState(persisted with { Granted = new[] { persisted.Granted.Single() with { Quantity = 2 } } });
            RefusesScriptState(persisted with { Granted = new[] { persisted.Granted.Single() with { Npc = elder.Key, Pid = 273 } } });
            var barterOnly = persisted with { Profile = "rpu-arroyo-barter-v1" };
            RefusesScriptState(barterOnly with { Globals = new[] { new SavedScriptVar(0, 999) } });
            RefusesScriptState(barterOnly with { Granted = new[] { persisted.Granted.Single() with { Npc = elder.Key, Pid = BarterRules.CapsPid } } });
        }

        GD.Print("PRL04_BARTER_UI_OK: RPU original Morlis, Mynoc and Lucas stock, Elder Caps reserved, live Lucas barter and return to dialogue, cross-map item custody and consumption after checkpoint, forged receipts rejected.");
    }
}
