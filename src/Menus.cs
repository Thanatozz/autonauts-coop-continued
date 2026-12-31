// AutonautsCoop - Menus.cs - building menus (recipes, research, storage, animal stations, signs) for joiners
// Version 0.7.0 - 2026-10-20 - Created with Claude
//
// In single player, a building opens its menu when the player engages it (Converter/Storage/ResearchStation/
// AnimalStation/BotServer.SendAction(Engaged) -> GameStateManager.StartSelectBuilding; Sign -> StartRenameSign).
// A joiner's engage runs on the host, so without this the *host's* screen would pop the joiner's menu.
// Host: those calls are redirected to the joiner who engaged. Joiner: opens the menu on its mirror building;
// menu actions (recipe SetValue, disengage, cancel, research choice, storage lock, upgrade, sign text/area) go to the host.
using System;
using System.Collections.Generic;
using HarmonyLib;
using SimpleJSON;
using UnityEngine;

namespace AutonautsCoop
{
    public static class Menus
    {
        public static int Opened, Sent;   // stats/tests
        public static int EngagedUid = -1;   // joiner: building whose menu/screen is open
        static int closedUid = -1, sentAtClose; static float closedAt;
        public static bool Disengaged;      // a disengage went out since the last open
        public static bool UpgradeSent;     // joiner: an upgrade button's upgrade already went to the host

        public static SpacePort EngagedSpacePort()
        {
            if (EngagedUid < 0) return null;
            var o = ObjectTypeList.Instance.GetObjectFromUniqueID(EngagedUid, false);
            return o ? o.GetComponent<SpacePort>() : null;
        }

        /// Joiner: sync may rebuild the building behind an open menu; the new copy needs my player as engager again
        /// (menus call m_Engager.SendAction on close).
        public static void KeepEngager()
        {
            if (Coop.Role != Role.Client) return;
            if (closedUid >= 0 && Time.realtimeSinceStartup > closedAt + 0.3f)
            {
                // The screen closed but its own disengage never left (its building was rebuilt by sync meanwhile).
                if (Sent == sentAtClose && !Disengaged)
                {
                    var n = new JSONObject(); n["a"] = "menu_act"; n["A"] = ActionType.DisengageObject.ToString(); n["V1"] = ""; n["V2"] = ""; n["O"] = closedUid;
                    Sent++; Coop.I.Client.Host.Send(Msg.Input, n.ToString());
                    Plugin.Log("screen closed without a disengage; sent one for " + closedUid);
                }
                closedUid = -1;
            }
            if (EngagedUid < 0) return;
            if (!MenuOpen()) { closedUid = EngagedUid; closedAt = Time.realtimeSinceStartup; sentAtClose = Sent; EngagedUid = -1; return; }
            var o = ObjectTypeList.Instance.GetObjectFromUniqueID(EngagedUid, false);
            var me = ObjectTypeList.Instance.GetObjectFromUniqueID(Sync.MyPlayerUID, false);
            if (o && me && !o.GetComponent<Actionable>().m_Engager) o.GetComponent<Actionable>().m_Engager = me.GetComponent<Actionable>();
        }

        /// Host: which peer owns this FarmerPlayer (null = the host's own).
        static Peer PeerOf(Actionable engager)
        {
            if (!engager || engager.m_TypeIdentifier != ObjectType.FarmerPlayer) return null;
            foreach (var kv in Sync.PeerPlayers) if (kv.Value == engager.m_UniqueID && kv.Key.Alive) return kv.Key;
            return null;
        }

        /// Joiner: set while the host's "open this screen" is being acted on.
        public static bool HostOpening;
        static int fromSyncLogged;
        /// Joiner: a screen the game would open because our copy of a player was reloaded engaged with something. Our
        /// copy of the host's character editing a sign made every joiner's game open that sign's editor too (and a
        /// joiner's own sign editor was opened a second time over the first). Screens open here only when the host
        /// sends them (or from the joiner's own buttons, outside sync).
        public static bool FromSync(string what)
        {
            if (Coop.Role != Role.Client || HostOpening || Coop.I == null || (Coop.I.ClientLoaded && !Sync.Applying)) return false;
            if (fromSyncLogged++ < 10) Plugin.Log("not opening " + what + " here: it came from a reload of the host's data");
            return true;
        }

        public static bool HostRedirect(Actionable b, ObjectType type, string kind)
        {
            if (FromSync(kind)) return true;   // (true: the caller skips the game's open)
            if (Coop.Role != Role.Host || !b) return false;
            var peer = PeerOf(b.m_Engager);
            if (peer == null) return false;
            var n = new JSONObject(); n["open"] = kind; n["b"] = b.m_UniqueID; n["t"] = ObjectTypeList.Instance.GetSaveNameFromIdentifier(type);
            peer.Send(Msg.Info, n.ToString());
            Plugin.Log("menu " + kind + " for " + b.m_TypeIdentifier + " " + b.m_UniqueID + " sent to peer " + peer.Id);
            return true;
        }

        // ---------- joiner ----------
        public static void ClientOpen(JSONNode n)
        {
            var o = ObjectTypeList.Instance.GetObjectFromUniqueID(n["b"].AsInt, false);
            var me = ObjectTypeList.Instance.GetObjectFromUniqueID(Sync.MyPlayerUID, false);
            Diag.Log("host opens a screen for me: " + n.ToString() + " building " + (o ? Diag.Obj(o) : "#" + n["b"].AsInt + " NOT FOUND here"));
            var b = o ? o.GetComponent<Actionable>() : null;
            if (!b || !me) { Plugin.Log("menu open: building or player missing"); return; }
            b.m_Engager = me.GetComponent<Actionable>();   // menus talk to m_Engager
            EngagedUid = b.m_UniqueID; Disengaged = false; closedUid = -1;
            Opened++;
            Sync.Applying = true;   // the open itself is host-driven, nothing to forward
            HostOpening = true;
            try
            {
                string kind = n["open"];
                if (kind == "sign") GameStateManager.Instance.StartRenameSign(b.GetComponent<Sign>());
                else if (kind == "wardrobe") GameStateManager.Instance.StartWardrobe(b.GetComponent<Wardrobe>());
                else if (kind == "aquarium") GameStateManager.Instance.StartAquarium(b.GetComponent<Aquarium>());
                else if (kind == "catapult") GameStateManager.Instance.StartCatapult(b.GetComponent<Catapult>());
                else if (kind == "spaceport") GameStateManager.Instance.StartSpacePort(b.GetComponent<SpacePort>());
                else if (kind == "hostonly")
                {
                    b.m_Engager = null;
                    Menu.Toast("Only the host can use this building for now");
                }
                else GameStateManager.Instance.StartSelectBuilding(b.GetComponent<Building>(), ObjectTypeList.Instance.GetIdentifierFromSaveName(n["t"], false));
            }
            finally { Sync.Applying = false; HostOpening = false; }
        }

        public static void Send(string m, BaseClass b, Action<JSONObject> args = null)
        {
            var n = new JSONObject(); n["a"] = "bop"; n["m"] = m; n["b"] = b ? b.m_UniqueID : -1;
            args?.Invoke(n);
            Sent++; Coop.I.Client.Host.Send(Msg.Input, n.ToString());
        }

        // ---------- host ----------
        public static bool HostApply(string a, JSONNode n, FarmerPlayer fp)
        {
            if (a != "bop") return false;
            var o = ObjectTypeList.Instance.GetObjectFromUniqueID(n["b"].AsInt, false);
            if (!o) return true;
            // only the building this joiner is engaged with (a sign also from the signs list, as anyone can there; the bot
            // server screen upgrades the first server, whichever server the joiner opened it from)
            bool signEdit = (string)n["m"] == "sign" && o.GetComponent<Sign>();
            bool serverUpgrade = (string)n["m"] == "upgrade" && o.GetComponent<BotServer>() && fp && fp.m_EngagedObject && fp.m_EngagedObject.GetComponent<BotServer>();
            if (!fp || (!signEdit && !serverUpgrade && o.GetComponent<Actionable>().m_Engager != fp.GetComponent<Actionable>())) { Plugin.Log("bop " + (string)n["m"] + " refused: not engaged with " + o.m_UniqueID); return true; }
            switch ((string)n["m"])
            {
                case "cancel_build": o.GetComponent<Converter>()?.CancelBuild(); break;
                case "cancel_research": o.GetComponent<ResearchStation>()?.CancelResearch(); break;
                case "research": o.GetComponent<ResearchStation>()?.SetCurrentResearchQuest((Quest.ID)n["q"].AsInt); break;
                case "animal_stop": o.GetComponent<AnimalStation>()?.StopAll(); break;
                case "storage_lock": o.GetComponent<Storage>()?.ToggleLock(); break;
                case "upgrade":
                {
                    var bld = o.GetComponent<Building>();
                    if (!bld) return true;
                    // as the game's upgrade buttons do: the player lets go of the building (its screen closed), then
                    // the upgrade starts. (The joiner's own "let go" follows; the game ignores it once it is done.)
                    if (fp.m_EngagedObject) fp.SendAction(new ActionInfo(ActionType.DisengageObject, fp.m_TileCoord, fp.m_EngagedObject));
                    bld.BeginUpgrade();
                    if (bld is BotServer) BotServer.UpdateFirstServer();
                    break;
                }
                case "catapult_target":
                {
                    var c = o.GetComponent<Catapult>();
                    var t = new TileCoord(n["x"].AsInt, n["y"].AsInt);
                    if (!c || !c.GetIsTileAcceptable(t)) { Plugin.Log("catapult target refused"); return true; }
                    c.SetTargetTile(t);
                    break;
                }
                case "mission_select":
                case "mission_discard":
                {
                    if (!o.GetComponent<SpacePort>()) return true;
                    var om = OffworldMissionsManager.Instance;
                    OffworldMission m = null;
                    if (n["id"].AsInt >= 0)
                    {
                        if (n["daily"].AsBool) m = om.m_DailyMissionAvailable != null && om.m_DailyMissionAvailable.m_ID == n["id"].AsInt ? om.m_DailyMissionAvailable : null;
                        else foreach (var x in om.m_RegularMissionsAvailable) if (x != null && x.m_ID == n["id"].AsInt) m = x;
                        if (m == null) { Plugin.Log("mission " + n["id"].AsInt + " not found"); return true; }
                    }
                    if ((string)n["m"] == "mission_select") om.SelectMission(m);
                    else if (m != null && !m.m_Daily) om.DiscardRegularMission(m);
                    break;
                }
                case "sign":
                {
                    var s = o.GetComponent<Sign>();
                    if (!s) break;
                    s.SetName(n["name"]);
                    s.m_AreaLinkedToPosition = n["linked"].AsBool;
                    // the sign's area travels in its save JSON. Only the area is taken from it: a whole Load also
                    // placed the sign at the joiner's tile (wrong for a sign a bot or player carries).
                    var js = n["json"];
                    if (js != null && !js.IsNull && js["TLX"] != null)
                    {
                        var tl = new TileCoord(); tl.Load(js, "TL", s.m_TopLeft);
                        var br = new TileCoord(); br.Load(js, "BR", s.m_BottomRight);
                        s.SetArea(tl, br);
                        if (s.m_Indicator) s.m_Indicator.UpdateArea();
                    }
                    break;
                }
                default: Plugin.Log("bop unknown " + (string)n["m"]); return true;
            }
            Plugin.Log("joiner menu op " + (string)n["m"] + " on " + o.m_TypeIdentifier + " " + o.m_UniqueID);
            return true;
        }

        public static bool IsRemote(Actionable a)
        {
            return Coop.Role == Role.Host && a && a.m_TypeIdentifier == ObjectType.FarmerPlayer && a.m_UniqueID != Sync.HostPlayerUID;
        }

        /// Host: a joiner engaged a building whose screen we can't run for them yet: let go of it and tell them.
        public static bool HostOnly(Actionable b)
        {
            if (Coop.Role != Role.Host || !b || !IsRemote(b.m_Engager)) return false;
            var fp = b.m_Engager.GetComponent<FarmerPlayer>();
            HostRedirect(b, b.m_TypeIdentifier, "hostonly");
            b.m_Engager = null;
            if (fp) fp.SendAction(new ActionInfo(ActionType.DisengageObject, fp.m_TileCoord));
            return true;
        }

        /// Wardrobe/Aquarium only let a player engage while *the host's* screen is in Normal state. For a joiner the
        /// host's screen is irrelevant; pretend it's Normal during those checks.
        public static bool ForceNormal;

        public static bool MenuOpen()
        {
            if (!GameStateManager.Instance) return false;
            var st = GameStateManager.Instance.GetActualState();
            return st == GameStateManager.State.BuildingSelect || st == GameStateManager.State.EditArea || st == GameStateManager.State.Inventory
                || st == GameStateManager.State.SetTargetTile || st == GameStateManager.State.SetSpacePort;
        }
    }

    // ---------- host: send menus to the joiner who engaged ----------
    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.StartSelectBuilding))]
    static class P_HostSelectBuilding
    {
        static bool Prefix(Building NewBuilding, ObjectType BuildingType)
        {
            return !Menus.HostRedirect(NewBuilding, BuildingType == ObjectType.Nothing && NewBuilding ? NewBuilding.m_TypeIdentifier : BuildingType, "select");
        }
    }

    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.StartRenameSign))]
    static class P_HostRenameSign
    {
        static bool Prefix(Sign NewSign) { return !Menus.HostRedirect(NewSign, NewSign ? NewSign.m_TypeIdentifier : ObjectType.Nothing, "sign"); }
    }

    // ---------- joiner: menu actions ----------
    [HarmonyPatch(typeof(Converter), nameof(Converter.CancelBuild))]
    static class P_MCancelBuild { static bool Prefix(Converter __instance) { if (!Build.Intercept || !Menus.MenuOpen()) return true; Menus.Send("cancel_build", __instance); return false; } }

    [HarmonyPatch(typeof(ConverterFoundation), nameof(ConverterFoundation.CancelBuild))]
    static class P_MCancelBuild2 { static bool Prefix(ConverterFoundation __instance) { if (!Build.Intercept || !Menus.MenuOpen()) return true; Menus.Send("cancel_build", __instance); return false; } }

    [HarmonyPatch(typeof(ResearchStation), nameof(ResearchStation.CancelResearch))]
    static class P_MCancelResearch { static bool Prefix(ResearchStation __instance) { if (!Build.Intercept || !Menus.MenuOpen()) return true; Menus.Send("cancel_research", __instance); return false; } }

    [HarmonyPatch(typeof(ResearchStation), nameof(ResearchStation.SetCurrentResearchQuest))]
    static class P_MResearch
    {
        static bool Prefix(ResearchStation __instance, Quest.ID NewQuestID)
        {
            if (!Build.Intercept || !Menus.MenuOpen()) return true;
            Menus.Send("research", __instance, n => n["q"] = (int)NewQuestID);
            return false;
        }
    }

    [HarmonyPatch(typeof(AnimalStation), nameof(AnimalStation.StopAll))]
    static class P_MAnimalStop { static bool Prefix(AnimalStation __instance) { if (!Build.Intercept || !Menus.MenuOpen()) return true; Menus.Send("animal_stop", __instance); return false; } }

    [HarmonyPatch(typeof(Storage), nameof(Storage.ToggleLock))]
    static class P_MStorageLock { static bool Prefix(Storage __instance) { if (!Build.Intercept || !Menus.MenuOpen()) return true; Menus.Send("storage_lock", __instance); return false; } }

    [HarmonyPatch(typeof(Building), nameof(Building.BeginUpgrade))]
    static class P_MUpgrade
    {
        static bool Prefix(Building __instance)
        {
            if (!Build.Intercept) return true;
            if (Menus.UpgradeSent) return false;   // already on its way (P_MUpgradeFirst)
            if (!Menus.MenuOpen()) return true;
            Menus.Send("upgrade", __instance); return false;
        }
    }

    // Joiner: the game's upgrade buttons (a machine's, a storage's, the bot server's) let go of the building first and
    // start the upgrade after. Both went to the host in that order, and the host, which takes a joiner's menu actions
    // only for a building the joiner still uses, refused the upgrade: upgrading a bench did nothing (until 0.14.0).
    // The upgrade goes first now; the host lets go of the building for the joiner before starting it, as the game does.
    [HarmonyPatch]
    static class P_MUpgradeFirst
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ConverterSelect), nameof(ConverterSelect.StartUpgrade));
            yield return AccessTools.Method(typeof(StorageCancel), nameof(StorageCancel.StartUpgrade));
            yield return AccessTools.Method(typeof(BotServerSelect), nameof(BotServerSelect.OnUpgradeClicked));
        }
        static void Prefix(object __instance)
        {
            if (!Build.Intercept) return;
            var b = __instance is BotServerSelect ? BotServer.m_FirstBotServer : Traverse.Create(__instance).Field("m_Building").GetValue<Building>();
            if (!b) return;
            Menus.Send("upgrade", b);
            Menus.UpgradeSent = true;
            Plugin.Log("upgrade of " + b.m_TypeIdentifier + " " + b.m_UniqueID + " sent to the host");
        }
        static void Finalizer() { Menus.UpgradeSent = false; }
    }

    [HarmonyPatch(typeof(RenameSign), "EndEdit")]
    static class P_MSign
    {
        static void Prefix(RenameSign __instance)
        {
            if (!Build.Intercept) return;
            var s = Traverse.Create(__instance).Field("m_Sign").GetValue<Sign>();
            if (!s) return;
            var js = new JSONObject(); js["ID"] = ObjectTypeList.Instance.GetSaveNameFromIdentifier(s.m_TypeIdentifier); s.GetComponent<Savable>().Save(js);
            Menus.Send("sign", s, n => { n["name"] = s.m_SignName; n["linked"] = s.m_AreaLinkedToPosition; n["json"] = js; });
        }
    }

    // Joiner: a sign is edited in the area editor (name field and area), from the sign itself or from a bot instruction
    // whose area is the sign's; its Apply button changes our copy only (the game never calls RenameSign.EndEdit there,
    // which is all the patch above sees), so a joiner's sign edits were lost. Send the result to the host after the game
    // applies it here.
    [HarmonyPatch(typeof(EditArea), nameof(EditArea.OnApplyClicked))]
    static class P_SignApply
    {
        static readonly AccessTools.FieldRef<EditArea, GameStateEditArea> parent = AccessTools.FieldRefAccess<EditArea, GameStateEditArea>("m_Parent");
        static void Prefix(EditArea __instance, out Sign __state)
        {
            __state = null;
            if (!Build.Intercept) return;
            try
            {
                // the sign's own editor, or a bot instruction's area linked to a sign: Apply then changes that sign's
                // area (AreaIndicator.FinaliseCoords), here only, and the host's next update of the sign put it back
                var p = parent(__instance);
                if (!p) return;
                var sb = p.m_AreaIndicator ? p.m_AreaIndicator.m_Sign : null;
                __state = sb && Sign.GetIsTypeSign(sb.m_TypeIdentifier) ? sb.GetComponent<Sign>() : null;
            }
            catch (Exception e) { Plugin.Log("sign apply: " + e.Message); }
        }
        static void Postfix(Sign __state)
        {
            var s = __state;
            if (!s || !Build.Intercept) return;
            var js = new JSONObject(); js["ID"] = ObjectTypeList.Instance.GetSaveNameFromIdentifier(s.m_TypeIdentifier); s.GetComponent<Savable>().Save(js);
            Menus.Send("sign", s, n => { n["name"] = s.m_SignName; n["linked"] = s.m_AreaLinkedToPosition; n["json"] = js; });
            Plugin.Log("sign " + s.m_UniqueID + " edited here: sent to the host (\"" + s.m_SignName + "\")");
        }
    }

    // A menu's own SendAction calls on my player (recipe choice = SetValue, closing = DisengageObject) go to the host
    // as well as running locally so the menu closes and shows the choice at once.
    [HarmonyPatch(typeof(FarmerPlayer), nameof(FarmerPlayer.SendAction))]
    static class P_MenuPlayerAction
    {
        static void Prefix(FarmerPlayer __instance, ActionInfo Info)
        {
            bool wardrobeClose = Info.m_Action == ActionType.DisengageObject && Info.m_Object && (Info.m_Object.m_TypeIdentifier == ObjectType.Wardrobe || Aquarium.GetIsTypeAquiarium(Info.m_Object.m_TypeIdentifier)
                || Info.m_Object.GetComponent<Catapult>() || Info.m_Object.GetComponent<SpacePort>());
            if (!Build.Intercept || Keys.InKeys || __instance.m_UniqueID != Sync.MyPlayerUID || (!Menus.MenuOpen() && !wardrobeClose)) return;
            if (Info.m_Action != ActionType.SetValue && Info.m_Action != ActionType.DisengageObject) return;
            var n = new JSONObject(); n["a"] = "menu_act";
            n["A"] = Info.m_Action.ToString(); n["V1"] = Info.m_Value ?? ""; n["V2"] = Info.m_Value2 ?? "";
            n["O"] = Info.m_Object ? Info.m_Object.m_UniqueID : -1;
            if (Info.m_Action == ActionType.DisengageObject) Menus.Disengaged = true;
            Menus.Sent++; Coop.I.Client.Host.Send(Msg.Input, n.ToString());
        }
    }

    public static class MenuActApply
    {
        public static bool HostApply(string a, JSONNode n, FarmerPlayer fp)
        {
            if (a == "menu_closed")
            {
                if (fp && fp.m_EngagedObject && fp.m_EngagedObject.m_UniqueID == n["b"].AsInt) fp.SendAction(new ActionInfo(ActionType.DisengageObject, fp.m_TileCoord));
                return true;
            }
            if (a != "menu_act") return false;
            if (!fp) return true;
            var act = Actionable.GetActionFromName(n["A"]);
            if (act != ActionType.SetValue && act != ActionType.DisengageObject) return true;
            var o = n["O"].AsInt >= 0 ? ObjectTypeList.Instance.GetObjectFromUniqueID(n["O"].AsInt, false) : null;
            if (act == ActionType.SetValue && (!o || o.GetComponent<Actionable>().m_Engager != fp.GetComponent<Actionable>())) { Plugin.Log("menu SetValue refused: not engaged"); return true; }
            fp.SendAction(new ActionInfo(act, fp.m_TileCoord, o ? o.GetComponent<Actionable>() : null, n["V1"], n["V2"]));
            Plugin.Log("joiner menu action " + act + " " + (string)n["V1"] + "=" + (string)n["V2"] + (o ? " on " + o.m_TypeIdentifier : ""));
            return true;
        }
    }

    // Closing a menu with Escape just pops the state; make sure the host lets go of the building too.
    [HarmonyPatch(typeof(GameStateBuildingSelect), "OnDestroy")]
    static class P_MenuClosed
    {
        static void Prefix(GameStateBuildingSelect __instance)
        {
            if (!Build.Intercept || !__instance.m_Building) return;
            var n = new JSONObject(); n["a"] = "menu_closed"; n["b"] = __instance.m_Building.m_UniqueID;
            Coop.I.Client.Host.Send(Msg.Input, n.ToString());
        }
    }

    // ---------- host: wardrobe, aquarium, catapult, spaceport ----------
    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.StartWardrobe))]
    static class P_HostWardrobe { static bool Prefix(Wardrobe NewWardrobe) { return !Menus.HostRedirect(NewWardrobe, ObjectType.Wardrobe, "wardrobe"); } }

    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.StartAquarium))]
    static class P_HostAquarium { static bool Prefix(Aquarium NewAquarium) { return !Menus.HostRedirect(NewAquarium, NewAquarium ? NewAquarium.m_TypeIdentifier : ObjectType.Aquarium, "aquarium"); } }

    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.StartCatapult))]
    static class P_HostCatapult { static bool Prefix(Catapult NewCatapult) { return !Menus.HostRedirect(NewCatapult, ObjectType.Nothing, "catapult"); } }

    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.StartSpacePort))]
    static class P_HostSpacePort { static bool Prefix(SpacePort NewSpacePort) { return !Menus.HostRedirect(NewSpacePort, ObjectType.Nothing, "spaceport"); } }

    [HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.GetActualState))]
    static class P_ForceNormal { static bool Prefix(ref GameStateManager.State __result) { if (!Menus.ForceNormal) return true; __result = GameStateManager.State.Normal; return false; } }

    [HarmonyPatch]
    static class P_RemoteEngageGate
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var t in new[] { typeof(Wardrobe), typeof(Aquarium) })
            {
                yield return AccessTools.DeclaredMethod(t, "SendAction");
                yield return AccessTools.DeclaredMethod(t, "CanDoAction");
            }
        }
        static void Prefix(ActionInfo Info, out bool __state)
        {
            __state = Info != null && Info.m_Action == ActionType.Engaged && Menus.IsRemote(Info.m_Object);
            if (__state) Menus.ForceNormal = true;
        }
        static void Finalizer(bool __state) { if (__state) Menus.ForceNormal = false; }
    }

    [HarmonyPatch(typeof(GameStateInventory), nameof(GameStateInventory.Close))]
    static class P_InvCloseKeepEngager
    {
        // The panel may still point at the pre-sync copy (destroyed), so the game's own disengage never fires.
        // Make sure the host hears that the joiner left the wardrobe/aquarium.
        static void Prefix(out int __state) { Menus.KeepEngager(); __state = Menus.Sent; }
        static void Postfix(int __state)
        {
            if (!Build.Intercept || Menus.EngagedUid < 0) return;
            int uid = Menus.EngagedUid; Menus.EngagedUid = -1;
            if (Menus.Sent != __state) return;
            var n = new JSONObject(); n["a"] = "menu_act"; n["A"] = ActionType.DisengageObject.ToString(); n["V1"] = ""; n["V2"] = ""; n["O"] = uid;
            Menus.Sent++; Coop.I.Client.Host.Send(Msg.Input, n.ToString());
        }
    }

    // ---------- joiner: catapult aiming and spaceport missions ----------
    // ...and the third check, which picks the action at all: a joiner's click on a wardrobe or aquarium while the host
    // had any screen of its own open (building, bot selection, a menu) came out as "can't" (0.14.1: "only the host can
    // open the wardrobe").
    [HarmonyPatch]
    static class P_RemoteEngagePick
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var t in new[] { typeof(Wardrobe), typeof(Aquarium) })
            {
                var m = AccessTools.DeclaredMethod(t, "GetActionFromObject");
                if (m != null) yield return m;
            }
        }
        static void Prefix(AFO Info, out bool __state)
        {
            __state = Info != null && Menus.IsRemote(Info.m_Actioner);
            if (__state) Menus.ForceNormal = true;
        }
        static void Finalizer(bool __state) { if (__state) Menus.ForceNormal = false; }
    }

    [HarmonyPatch(typeof(GameStateSetTargetTile), nameof(GameStateSetTargetTile.Close))]
    static class P_CatapultClose
    {
        static void Prefix(GameStateSetTargetTile __instance, bool Restore)
        {
            if (!Build.Intercept) return;
            var c = Traverse.Create(__instance).Field("m_Catapult").GetValue<Catapult>();
            if (!c) return;
            if (!c.m_Engager) { var me = ObjectTypeList.Instance.GetObjectFromUniqueID(Sync.MyPlayerUID, false); if (me) c.m_Engager = me.GetComponent<Actionable>(); }
            Menus.EngagedUid = -1;
            closing = c.m_UniqueID;
            if (Restore) return;
            var t = c.GetTargetTile();
            Menus.Send("catapult_target", c, n => { n["x"] = t.x; n["y"] = t.y; });
        }
        static int closing = -1;
        static void Postfix()
        {
            // Close's own disengage goes through my player; if that didn't reach the host, say it here
            if (closing < 0 || Menus.Disengaged) { closing = -1; return; }
            var n = new JSONObject(); n["a"] = "menu_act"; n["A"] = ActionType.DisengageObject.ToString(); n["V1"] = ""; n["V2"] = ""; n["O"] = closing;
            Menus.Disengaged = true; Menus.Sent++; Coop.I.Client.Host.Send(Msg.Input, n.ToString());
            closing = -1;
        }
    }

    [HarmonyPatch(typeof(OffworldMissionsManager), nameof(OffworldMissionsManager.SelectMission))]
    static class P_MissionSelect
    {
        static bool Prefix(OffworldMission NewMission)
        {
            if (!Build.Intercept) return true;
            var sp = Menus.EngagedSpacePort();
            if (!sp) return true;
            Menus.Send("mission_select", sp, n => { n["id"] = NewMission != null ? NewMission.m_ID : -1; n["daily"] = NewMission != null && NewMission.m_Daily; });
            return false;   // the host picks it; the mission list comes back as a world section
        }
    }

    [HarmonyPatch(typeof(OffworldMissionsManager), nameof(OffworldMissionsManager.DiscardRegularMission))]
    static class P_MissionDiscard
    {
        static bool Prefix(OffworldMission NewMission)
        {
            if (!Build.Intercept) return true;
            var sp = Menus.EngagedSpacePort();
            if (!sp || NewMission == null) return true;
            Menus.Send("mission_discard", sp, n => { n["id"] = NewMission.m_ID; n["daily"] = NewMission.m_Daily; });
            return false;   // the replacement mission is random: only the host makes it
        }
    }
    // The area editor goes through every sign to let held ones be picked (entering and leaving "pick a sign"). A sign
    // the joiner's copy of the world removed without the game's own clean-up (it was in the hands of a character that
    // sync rebuilt) stayed in that list: going through it threw, the editor's close stopped half way, and the HUD's
    // buttons stayed off (a joiner could neither leave the bot's screen nor do anything else). Dead entries are skipped
    // and dropped.
    [HarmonyPatch(typeof(GameStateEditArea), "MakeHeldSignsSelectable")]
    static class P_EditAreaSignsSafe
    {
        static int dropped;
        static bool Prefix(bool Selectable)
        {
            var col = CollectionManager.Instance ? CollectionManager.Instance.GetCollection("Sign") : null;
            if (col == null) return false;
            List<BaseClass> dead = null;
            foreach (var kv in col)
            {
                var k = kv.Key;
                if (!k) { (dead ?? (dead = new List<BaseClass>())).Add(k); continue; }
                var h = k.GetComponent<Holdable>();
                if (h && h.m_BeingHeld && h.enabled) h.ForceSelectable(Selectable);
            }
            if (dead != null) { foreach (var d in dead) col.Remove(d); dropped += dead.Count; Plugin.Log("area editor: dropped " + dead.Count + " removed sign(s) from the signs list (" + dropped + " so far)"); }
            return false;
        }
    }

    // If closing the area editor fails anyway, the HUD comes back (its buttons and rollovers were off for the editor).
    [HarmonyPatch(typeof(GameStateEditArea), "OnDestroy")]
    static class P_EditAreaCloseSafe
    {
        static Exception Finalizer(GameStateEditArea __instance, Exception __exception)
        {
            if (__exception == null) return null;
            Plugin.Log("area editor: closing failed (" + __exception.GetType().Name + ": " + __exception.Message + "); screen buttons given back");
            try
            {
                if (HudManager.Instance)
                {
                    HudManager.Instance.RolloversEnabled(true);
                    HudManager.Instance.SetHudButtonsActive(Traverse.Create(__instance).Field("m_OldButtonsActive").GetValue<bool>());
                }
                if (__instance && __instance.m_EditArea) UnityEngine.Object.Destroy(__instance.m_EditArea.gameObject);
                if (MaterialManager.Instance) MaterialManager.Instance.SetDesaturation(false, false);
                if (PlotManager.Instance) PlotManager.Instance.SetDesaturation(false);
            }
            catch (Exception e) { Plugin.Log("area editor: giving the buttons back failed: " + e.Message); }
            return null;
        }
    }
}
