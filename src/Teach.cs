// AutonautsCoop - Teach.cs - joiners teach and control bots
// Version 0.4.0 - 2026-10-20 - Created with Claude
//
// The joiner's teach UI (record, script editor, play/stop/step) runs locally on the mirror bot.
// The world-changing calls are forwarded to the host, which runs them on the real bot and on the
// joiner's FarmerPlayer there:
//   Farmer.StartLearning / Worker.RequestStopLearning      bot starts/stops following the teacher
//   GameStateTeachWorker2.SetTarget / Close                 host-side FarmerPlayer records actions
//   Worker.NewHighScriptTaught                              the finished script (HighInstruction JSON)
//   Worker.StopAllScripts / TogglePauseScript / StartStep   play controls
//   FarmerPlayer.UseWhistle                                 whistle calls
// While teaching, the joiner performs actions on the host (normal input forwarding). The host's
// FarmerPlayer records them in m_TeachingActions; the host streams them back and the joiner's editor
// turns them into instructions exactly as in single player.
// While the joiner has a bot open in the editor, sync doesn't rebuild that bot (the UI holds it).
using System;
using System.Collections.Generic;
using HarmonyLib;
using SimpleJSON;
using UnityEngine;

namespace AutonautsCoop
{
    public static class Teach
    {
        public static bool Intercept => Build.Intercept;
        public static int Sent;
        public static int LastStarted = -1;   // host: last bot started from a joiner's script (tests)
        static void Send(JSONObject n) { Sent++; Coop.I.Client.Host.Send(Msg.Input, n.ToString()); }
        static JSONObject Req(string a, BaseClass w) { var n = new JSONObject(); n["a"] = a; n["w"] = w ? w.m_UniqueID : -1; return n; }

        // ---------- client: requests ----------
        public static void SendLearnStart(Worker w) => Send(Req("learn_start", w));
        public static void SendLearnStop(Worker w) => Send(Req("learn_stop", w));
        public static void SendTeachOn(Worker w) => Send(Req("teach_on", w));
        public static void SendTeachOff() => Send(Req("teach_off", null));
        public static void SendStop(Worker w) => Send(Req("bot_stop", w));
        /// paused: what the player asked for (the button shows the bot's state here). The host only changes the bot if
        /// it is not already that way: a plain toggle paused bots that the joiner's screen showed as stopped.
        public static void SendPause(Worker w, bool paused) { var n = Req("bot_pause", w); n["p"] = paused; Send(n); }
        public static void SendStep(Worker w) => Send(Req("bot_step", w));
        public static void SendWhistle(FarmerPlayer.WhistleCall c) { var n = Req("whistle", null); n["c"] = (int)c; Send(n); }

        /// Joiner: a bot editor button the host must run ("bot_drop", "bot_call"). True when handled here (the game's
        /// own code is skipped). The whistle sounds as in the game.
        public static bool EditorButton(TeachWorkerScriptEdit ed, FarmerPlayer.WhistleCall call, string op)
        {
            if (!Intercept) return false;
            var w = ed.m_CurrentTarget;
            if (w && Locks.LockedByOther(w.m_UniqueID) != null) return true;   // (the lock patch already said who has it)
            var me = ObjectTypeList.Instance.GetObjectFromUniqueID(Sync.MyPlayerUID, false);
            var fp = me ? me.GetComponent<FarmerPlayer>() : null;
            if (fp) fp.UseWhistle(call);
            if (w) Send(Req(op, w));
            return true;
        }

        public static void SendScript(Worker w, List<HighInstruction> list, bool start, bool updateLinked)
        {
            var n = Req("bot_script", w);
            var hl = new HighInstructionList();
            hl.m_List.AddRange(list);
            var s = new JSONObject(); hl.Save(s);
            n["s"] = s; n["start"] = start; n["link"] = updateLinked;
            Send(n);
        }

        // ---------- host ----------
        static Worker W(JSONNode n)
        {
            var o = ObjectTypeList.Instance.GetObjectFromUniqueID(n["w"].AsInt, false);
            return o ? o.GetComponent<Worker>() : null;
        }

        /// Plot UIDs are local to each machine; instructions that point at a plot get the host's plot at that tile.
        static void RemapPlots(List<HighInstruction> list)
        {
            if (list == null) return;
            foreach (var h in list)
            {
                var ai = h.m_ActionInfo;
                if (ai != null && ai.m_ObjectType == ObjectType.Plot && ai.m_ObjectUID != 0)
                {
                    var p = PlotManager.Instance.GetPlotAtTile(ai.m_Position);
                    ai.m_ObjectUID = p ? p.m_UniqueID : 0;
                    ai.m_Object = p ? p.GetComponent<Actionable>() : null;
                }
                RemapPlots(h.m_Children); RemapPlots(h.m_Children2);
            }
        }

        static readonly System.Text.RegularExpressions.Regex LineField = new System.Text.RegularExpressions.Regex("\"Line\":-?\\d+,?");
        static string ProgramText(List<HighInstruction> list)
        {
            var hl = new HighInstructionList();
            hl.m_List.AddRange(list);
            var s = new JSONObject(); hl.Save(s);
            return LineField.Replace(s.ToString(), "");   // editor line numbers differ between the two copies
        }

        /// The bot's program on the host is the same as the one the joiner sent (both saved the same way).
        static bool SameProgram(Worker w, HighInstructionList sent)
        {
            try { return ProgramText(w.m_WorkerInterpreter.m_HighInstructions.m_List) == ProgramText(sent.m_List); }
            catch (Exception e) { Plugin.Log("compare programs: " + e.Message); return false; }
        }

        public static bool HostApply(string a, JSONNode n, FarmerPlayer fp)
        {
            if (a.StartsWith("learn") || a.StartsWith("teach") || a.StartsWith("bot_"))
            {
                var w0 = W(n);
                Plugin.Log("joiner op " + a + " bot " + n["w"].AsInt + (w0 ? " learning=" + w0.m_Learning + " state=" + w0.m_State + " instr=" + w0.m_WorkerInterpreter.m_HighInstructions.m_List.Count : "") + " fp=" + (fp ? fp.m_UniqueID.ToString() : "none"));
            }
            switch (a)
            {
                case "learn_start": { var w = W(n); if (w && fp) { w.StopAllScripts(); w.StartLearning(fp); Plugin.Log("joiner: bot " + w.m_UniqueID + " learning"); } return true; }
                case "learn_stop":  { var w = W(n); if (w && w.m_Learning) w.RequestStopLearning(); return true; }
                case "teach_on":
                {
                    var w = W(n);
                    if (w && fp) { fp.SetIsTeaching(true, w); w.m_WorkerInterpreter.StopAll(); relayed[fp.m_UniqueID] = 0; Plugin.Log("joiner: teaching bot " + w.m_UniqueID); }
                    return true;
                }
                case "teach_off": { if (fp) { fp.SetIsTeaching(false); relayed.Remove(fp.m_UniqueID); } return true; }
                case "bot_stop":  { var w = W(n); if (w) w.StopAllScripts(); return true; }
                case "bot_pause":
                {
                    var w = W(n);
                    if (!w) return true;
                    var p = n["p"];
                    if (p == null || p.IsNull || p.AsBool != (w.m_InterruptState == Farmer.State.Paused)) w.TogglePauseScript();
                    else Plugin.Log("joiner: bot " + w.m_UniqueID + " already " + (p.AsBool ? "paused" : "running"));
                    return true;
                }
                case "bot_step":  { var w = W(n); if (w) w.StartStep(); return true; }
                case "whistle":   { if (fp) fp.UseWhistle((FarmerPlayer.WhistleCall)n["c"].AsInt); return true; }
                // the bot editor's "drop all" and "call" (the game does them on the bot right there: only on our copy
                // for a joiner, so nothing happened)
                case "bot_drop":
                {
                    var w = W(n);
                    if (!w) return true;
                    if (w.m_WorkerInterpreter.GetCurrentScript() == null && !w.GetIsDoingSomething()) { w.m_FarmerCarry.DropAllObjects(); w.m_FarmerInventory.DropAllObjects(); Plugin.Log("joiner: bot " + w.m_UniqueID + " dropped what it held"); }
                    else Plugin.Log("joiner: bot " + w.m_UniqueID + " busy (" + (w.m_WorkerInterpreter.GetCurrentScript() != null ? "running a program" : "doing something") + "), kept what it held");
                    return true;
                }
                case "bot_call":
                {
                    var w = W(n);
                    if (!w || !fp) return true;
                    if (w.m_WorkerInterpreter.GetCurrentScript() == null) { w.GoToPlayer(fp); Plugin.Log("joiner: bot " + w.m_UniqueID + " called to " + fp.m_UniqueID); }
                    else Plugin.Log("joiner: bot " + w.m_UniqueID + " runs a program, not called");
                    return true;
                }
                case "bot_script":
                {
                    var w = W(n);
                    if (!w) return true;
                    var hl = new HighInstructionList();
                    hl.Load(n["s"]);
                    hl.PostLoad();
                    RemapPlots(hl.m_List);
                    if (w.m_Learning) w.RequestStopLearning();
                    bool start = n["start"].AsBool;
                    bool link = n["link"].AsBool;
                    // A bot linked to a program in the bot database whose program there changed (another linked bot was
                    // reprogrammed) is marked "changed" on the host; the game's own Stop then takes the database's program,
                    // and Play starts it. That mark is not in a bot's saved data, so the joiner's copy never had it: its
                    // screen sent the bot's old copy, which went into the database and marked every other linked bot
                    // changed, the one just reprogrammed included (all went back to the old program); and the bot kept the
                    // mark for good. Here, as the game does: the old copy (or the database's) means "take the database's".
                    var wi = w.m_WorkerInterpreter;
                    if (wi.GetIsLinked() && wi.m_LinkedScriptChanged)
                    {
                        var lib = WorkerScriptManager.Instance.GetScriptInstructions(wi.m_LinkedScriptUID, false);
                        bool sentOld = SameProgram(w, hl);
                        bool sentLib = lib != null && ProgramText(lib.m_List) == ProgramText(hl.m_List);
                        if (lib != null && (sentOld || sentLib))
                        {
                            if (wi.GetCurrentScript() != null) w.StopAllScripts();
                            wi.CopyLinkedScript();   // (clears the mark)
                            hl = new HighInstructionList(); hl.Copy(lib);
                            link = false;   // the database already has it
                            Plugin.Log("joiner: bot " + w.m_UniqueID + " takes the changed program of its database script " + wi.m_LinkedScriptUID + " (" + hl.m_List.Count + " instructions)");
                        }
                        else
                        {
                            // the joiner changed it: theirs goes to the database (and the other linked bots), and this bot
                            // is no longer behind
                            wi.m_LinkedScriptChanged = false;
                            if (w.m_WorkerIndicator) w.m_WorkerIndicator.SetLinkedScriptChanged(false);
                        }
                    }
                    if (start && !w.m_Learning && w.m_WorkerInterpreter.GetCurrentScript() != null)
                    {
                        // "Play" on a bot that already runs this program (the joiner's screen showed it stopped; some
                        // pressed it again and again): restarting it from the top mid-job is what made bots stall.
                        if (SameProgram(w, hl))
                        {
                            bool paused = w.m_InterruptState == Farmer.State.Paused;
                            if (paused) w.TogglePauseScript();
                            Plugin.Log("joiner: bot " + w.m_UniqueID + " already runs this program" + (paused ? ": un-paused it" : ": left it running"));
                            return true;
                        }
                        // A new program for a running bot: stop the old run first, as the game's own Stop does. Starting
                        // over without it kept what the old run had reserved (the item it was going for, the machine it
                        // was using): the bot then looked past its own item, or the machine stayed taken.
                        w.StopAllScripts();
                    }
                    w.NewHighScriptTaught(hl.m_List, start, link);
                    if (start && w.m_WorkerInterpreter.GetCurrentScript() != null) LastStarted = w.m_UniqueID;
                    Plugin.Log("joiner: bot " + w.m_UniqueID + " got script, " + hl.m_List.Count + " instructions, start " + start);
                    return true;
                }
            }
            return false;
        }

        // host -> joiner: actions recorded while the joiner teaches
        static readonly Dictionary<int, int> relayed = new Dictionary<int, int>();
        public static void HostTick()
        {
            foreach (var kv in Sync.PeerPlayers)
            {
                var peer = kv.Key;
                if (!peer.Alive || !relayed.TryGetValue(kv.Value, out int sent)) continue;
                var o = ObjectTypeList.Instance.GetObjectFromUniqueID(kv.Value, false);
                var fp = o ? o.GetComponent<FarmerPlayer>() : null;
                if (!fp || !fp.m_Teaching || fp.m_TeachingActions.Count <= sent) continue;
                var arr = new JSONArray();
                for (int i = sent; i < fp.m_TeachingActions.Count; i++) arr.Add(SaveAction(fp.m_TeachingActions[i]));
                relayed[kv.Value] = fp.m_TeachingActions.Count;
                var m = new JSONObject(); m["teach"] = arr;
                peer.Send(Msg.Info, m.ToString());
            }
        }

        static JSONObject SaveAction(ActionInfo ai)
        {
            var j = new JSONObject();
            j["A"] = ai.m_Action.ToString(); j["X"] = ai.m_Position.x; j["Y"] = ai.m_Position.y;
            bool plot = ai.m_Object && ai.m_Object.GetComponent<Plot>();
            j["P"] = plot;
            j["UID"] = ai.m_Object ? ai.m_Object.m_UniqueID : ai.m_ObjectUID;
            j["OT"] = ObjectTypeList.Instance.GetSaveNameFromIdentifier(ai.m_ObjectType);
            j["V1"] = ai.m_Value ?? ""; j["V2"] = ai.m_Value2 ?? "";
            j["AT"] = (int)ai.m_ActionType; j["R"] = ai.m_ActionRequirement ?? "";
            j["AOT"] = ObjectTypeList.Instance.GetSaveNameFromIdentifier(ai.m_ActionObjectType);
            return j;
        }

        // ---------- client ----------
        public static readonly List<ActionInfo> MyTeachActions = new List<ActionInfo>();
        public static bool MyTeaching;
        public static Worker MyTeachTarget;
        public static int Received;

        public static void ClientReceive(JSONArray arr)
        {
            foreach (JSONNode j in arr)
            {
                var pos = new TileCoord(j["X"].AsInt, j["Y"].AsInt);
                Actionable obj = null;
                if (j["P"].AsBool) { var p = PlotManager.Instance.GetPlotAtTile(pos); obj = p ? p.GetComponent<Actionable>() : null; }
                else if (j["UID"].AsInt > 0) { var b = ObjectTypeList.Instance.GetObjectFromUniqueID(j["UID"].AsInt, false); obj = b ? b.GetComponent<Actionable>() : null; }
                var ai = new ActionInfo(Actionable.GetActionFromName(j["A"]), pos, obj, j["V1"], j["V2"], (AFO.AT)j["AT"].AsInt, j["R"],
                                        ObjectTypeList.Instance.GetIdentifierFromSaveName(j["AOT"], false));
                if (!obj) { ai.m_ObjectUID = j["UID"].AsInt; ai.m_ObjectType = ObjectTypeList.Instance.GetIdentifierFromSaveName(j["OT"], false); }
                MyTeachActions.Add(ai);
                Received++;
            }
            AttachToMyPlayer();
        }

        /// The joiner's FarmerPlayer can be rebuilt by sync (e.g. when its hands change); keep its teaching
        /// state on one list so the editor's action counter stays valid.
        public static void AttachToMyPlayer()
        {
            var o = ObjectTypeList.Instance.GetObjectFromUniqueID(Sync.MyPlayerUID, false);
            var fp = o ? o.GetComponent<FarmerPlayer>() : null;
            if (!fp) return;
            if (fp.m_TeachingActions != MyTeachActions) fp.m_TeachingActions = MyTeachActions;
            if (MyTeaching && !fp.m_Teaching) { fp.m_Teaching = true; Traverse.Create(fp).Field("m_TeachingTarget").SetValue(MyTeachTarget); }
        }

        /// When sync rebuilds a bot that is selected in the normal view, point the selection at the new copy.
        public static void Reselect(int uid)
        {
            var o = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
            var w = o ? o.GetComponent<Worker>() : null;
            var gs = GameStateManager.Instance ? GameStateManager.Instance.GetCurrentState() : null;
            var normal = gs ? gs.GetComponent<GameStateNormal>() : null;
            if (w && normal) normal.SetSelectedWorker(w, false, false);
        }

        public static bool IsSelected(BaseClass b)
        {
            var ed = TeachWorkerScriptEdit.Instance;
            return b && ed != null && ed.m_CurrentTarget == b;
        }

        /// The bot the joiner is teaching or editing (sync leaves it alone until they're done). The teach screen counts
        /// while another screen sits on top of it (the area editor, a confirm box): until 0.13.16 only the top screen
        /// was looked at, so the bot was remade while its area was being edited, and the editor came back holding the
        /// old, deleted bot: none of its buttons (Back included) did anything and the player was stuck in it.
        public static int EditingUid()
        {
            if (Coop.Role != Role.Client) return -1;
            var ed = TeachWorkerScriptEdit.Instance;
            if (ed == null || !ed.m_CurrentTarget) return -1;
            var gsm = GameStateManager.Instance;
            if (!gsm || (!gsm.GetState(GameStateManager.State.TeachWorker) && !gsm.GetState(GameStateManager.State.SelectWorker))) return -1;
            return ed.m_CurrentTarget.m_UniqueID;
        }

        static bool Live(Worker w) => w && w.m_UniqueID > 0 && ObjectTypeList.Instance.GetObjectFromUniqueID(w.m_UniqueID, false) == w;
        static int editorUid = -1;
        static float staleSince = -1f;
        public static int EditorRepointed, EditorClosed;

        /// Joiner, every frame: the bot open in the teach screen was deleted anyway (removed on the host, or remade by a
        /// path that doesn't ask EditingUid). The game's editor then ignores every button and Escape, and the player
        /// can't get out. Point the editor at the new copy of the bot (same UID), keeping what was being edited; if
        /// the bot is gone for good, close the teach screen.
        public static void GuardEditor()
        {
            var ed = TeachWorkerScriptEdit.Instance;
            var gsm = GameStateManager.Instance;
            if (ed == null || !gsm || ObjectTypeList.Instance == null) return;
            var t = ed.m_CurrentTarget;
            if (Live(t)) { editorUid = t.m_UniqueID; staleSince = -1f; return; }
            if ((object)t == null || editorUid < 0) { editorUid = -1; staleSince = -1f; return; }   // no bot open
            var teach = gsm.GetState(GameStateManager.State.TeachWorker);
            if (!teach) return;   // the bot panel in the normal view is pointed at the new copy by Sync (Reselect)
            var nb = ObjectTypeList.Instance.GetObjectFromUniqueID(editorUid, false);
            var nw = nb ? nb.GetComponent<Worker>() : null;
            if (nw)
            {
                ed.m_CurrentTarget = nw;
                var ts = teach.GetComponent<GameStateTeachWorker2>();
                if (ts && !Live(ts.m_CurrentTarget)) ts.m_CurrentTarget = nw;
                if (MyTeaching && !Live(MyTeachTarget))
                {
                    MyTeachTarget = nw;
                    var me = ObjectTypeList.Instance.GetObjectFromUniqueID(Sync.MyPlayerUID, false);
                    var fp = me ? me.GetComponent<FarmerPlayer>() : null;
                    if (fp) Traverse.Create(fp).Field("m_TeachingTarget").SetValue(nw);
                }
                staleSince = -1f; EditorRepointed++;
                Plugin.Log("bot editor: bot " + editorUid + " was remade while open; the editor follows the new copy");
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (staleSince < 0f) { staleSince = now; return; }
            if (now - staleSince < 1f) return;   // (a remake puts the new copy in within the same update)
            int gone = editorUid;
            editorUid = -1; staleSince = -1f; EditorClosed++;
            Plugin.Log("bot editor: bot " + gone + " is gone; closed the teach screen");
            ed.m_CurrentTarget = null;
            try
            {
                var ts = teach.GetComponent<GameStateTeachWorker2>();
                if (ts) { ts.m_CurrentTarget = null; ts.Close(false); }
            }
            catch (Exception e) { Plugin.Log("bot editor close: " + e.Message); }
            try { if (gsm.GetActualState() != GameStateManager.State.Normal) gsm.SetState(GameStateManager.State.Normal); } catch (Exception e) { Plugin.Log("bot editor close: " + e.Message); }
            try { ed.SetTarget(null); } catch (Exception e) { Plugin.Log("bot editor close: " + e.Message); }
            Menu.Toast("The bot you were editing is gone.");
        }
    }

    // ---------- client patches ----------

    [HarmonyPatch(typeof(Farmer), nameof(Farmer.StartLearning))]
    static class P_LearnStart { static void Prefix(Farmer __instance) { if (Teach.Intercept && __instance is Worker w) Teach.SendLearnStart(w); } }

    [HarmonyPatch(typeof(Worker), nameof(Worker.RequestStopLearning))]
    static class P_LearnStop { static void Prefix(Worker __instance) { if (Teach.Intercept) Teach.SendLearnStop(__instance); } }

    [HarmonyPatch(typeof(GameStateTeachWorker2), nameof(GameStateTeachWorker2.SetTarget))]
    static class P_TeachOn
    {
        static void Prefix(Worker Target)
        {
            if (!Teach.Intercept) return;
            Teach.MyTeachActions.Clear(); Teach.MyTeaching = true; Teach.MyTeachTarget = Target;
            Teach.SendTeachOn(Target);
        }
        static void Postfix() { if (Teach.Intercept) Teach.AttachToMyPlayer(); }
    }

    [HarmonyPatch(typeof(GameStateTeachWorker2), nameof(GameStateTeachWorker2.Close))]
    static class P_TeachOff { static void Prefix() { if (Teach.Intercept) { Teach.MyTeaching = false; Teach.MyTeachTarget = null; Teach.SendTeachOff(); } } }

    [HarmonyPatch(typeof(Worker), nameof(Worker.NewHighScriptTaught))]
    static class P_Script
    {
        static void Prefix(Worker __instance, List<HighInstruction> NewInstructions, bool Start, bool UpdateLinkedBots)
        {
            if (!Teach.Intercept) return;
            Teach.SendScript(__instance, NewInstructions, Start, UpdateLinkedBots);
            // The host runs the bot. Our copy may start the script too (so the editor shows it playing, as on the
            // host): programs never run here (P_JoinerNoLocalProgram), so it does not walk off on the frozen clock.
            // (0.13.2-0.13.5 kept it stopped instead: the editor then showed "play" on a running bot, and pressing it
            // paused the bot on the host.)
        }
    }

    // Joiner: what the teacher did is recorded on the host (its copy of our character) and streamed back into
    // MyTeachActions. Our own copy must record nothing: sync reloads it with the host's state, and a reload of a
    // character the host had engaged with a machine (a bench or chopping block works the adder automatically) sends it
    // the game's EngageObject, which teaching recorded as an extra "Engage" at the end of what the joiner taught. That
    // line later left bots engaged with an empty machine (the host's own teaching never had it).
    [HarmonyPatch(typeof(FarmerPlayer), nameof(FarmerPlayer.SendActionTeaching))]
    static class P_JoinerNoLocalTeachRecord
    {
        static bool Prefix() => !(Coop.Role == Role.Client && Coop.I != null && Coop.I.ClientLoaded);
    }

    // Leaving a bot's screen asks "lose your changes?" when the screen's copy of the program differs from the bot's. The
    // game also counts the object an instruction was taught on (a direct reference), which a program loaded from saved
    // data never has: it keeps only the object's UID. A bot's program reloaded from the host's data (every update of
    // the bot on a joiner; on the host, a program a joiner sent) therefore always looked changed, and leaving a running
    // bot asked about changes nobody made (a second try left without asking, the screen having re-read the program).
    // The UID is what is saved, sent and run; a difference in the reference alone is no change.
    [HarmonyPatch(typeof(TeachWorkerScriptEdit), "AnyChangesMade")]
    static class P_BotEditorRealChanges
    {
        static readonly AccessTools.FieldRef<TeachWorkerScriptEdit, HighInstructionList> instructions =
            AccessTools.FieldRefAccess<TeachWorkerScriptEdit, HighInstructionList>("m_Instructions");
        static int ignored;

        static void Postfix(TeachWorkerScriptEdit __instance, ref bool __result)
        {
            if (!__result || Coop.Role == Role.Off) return;
            try
            {
                var bot = __instance.m_CurrentTarget;
                var mine = instructions(__instance);
                if (!bot || bot.m_WorkerInterpreter == null || bot.m_WorkerInterpreter.m_HighInstructions == null || mine == null) return;
                string diff = Diff(mine.m_List, bot.m_WorkerInterpreter.m_HighInstructions.m_List, "");
                if (diff == null)
                {
                    __result = false;
                    if (++ignored <= 10) Plugin.Log("bot editor: leaving bot " + bot.m_UniqueID + " without the lose-changes question (its program only lost the object references it was loaded without)");
                }
                else Diag.Log("bot editor: real change in bot " + bot.m_UniqueID + "'s program at line " + diff);
            }
            catch (Exception e) { Plugin.Log("bot editor change check: " + e.Message); }
        }

        static bool Same(string a, string b) => (a ?? "") == (b ?? "");

        /// Where two programs differ in what a saved program keeps, or null when they don't (the game's own check
        /// without the object reference).
        static string Diff(List<HighInstruction> a, List<HighInstruction> b, string at)
        {
            if (a == null || b == null) return a == b ? null : at + " (list missing)";
            if (a.Count != b.Count) return at + " (" + a.Count + " instructions here, " + b.Count + " in the bot)";
            for (int i = 0; i < a.Count; i++)
            {
                var x = a[i]; var y = b[i]; string p = at + (at.Length > 0 ? "." : "") + (i + 1);
                if (x == null || y == null) { if (x != y) return p + " (missing)"; continue; }
                if (x.m_Type != y.m_Type) return p + " (type)";
                if (!Same(x.m_Argument, y.m_Argument)) return p + " (argument)";
                var xi = x.m_ActionInfo; var yi = y.m_ActionInfo;
                if ((xi == null) != (yi == null)) return p + " (action)";
                if (xi != null)
                {
                    if (xi.m_Action != yi.m_Action) return p + " (action)";
                    if (xi.m_ActionObjectType != yi.m_ActionObjectType) return p + " (action object type)";
                    if (!Same(xi.m_ActionRequirement, yi.m_ActionRequirement)) return p + " (requirement)";
                    if (xi.m_ActionType != yi.m_ActionType) return p + " (action kind)";
                    if (xi.m_ObjectType != yi.m_ObjectType) return p + " (object type)";
                    if (xi.m_ObjectUID != yi.m_ObjectUID) return p + " (object " + xi.m_ObjectUID + " / " + yi.m_ObjectUID + ")";
                    if (xi.m_Position != yi.m_Position) return p + " (position)";
                    if (!Same(xi.m_Value, yi.m_Value)) return p + " (value)";
                    if (!Same(xi.m_Value2, yi.m_Value2)) return p + " (value 2)";
                }
                string c = Diff(x.m_Children, y.m_Children, p);
                if (c != null) return c;
                c = Diff(x.m_Children2, y.m_Children2, p + "b");
                if (c != null) return c;
            }
            return null;
        }
    }

    // Joiner: a stop of a bot here is always the player's (its editor's Stop or Play, the bot error box): send it. Until
    // 0.13.9 only a bot open in the teach/select screen was stopped on the host; the panel a click on a bot opens runs
    // in the normal screen, so its Stop did nothing there (pause, which has no such check, worked).
    [HarmonyPatch(typeof(Worker), nameof(Worker.StopAllScripts))]
    static class P_BotStop { static void Prefix(Worker __instance) { if (Teach.Intercept) Teach.SendStop(__instance); } }

    [HarmonyPatch(typeof(Worker), nameof(Worker.TogglePauseScript))]
    static class P_BotPause
    {
        static void Prefix(Worker __instance)
        {
            // TogglePauseScript does nothing to a bot without a running program; neither does the host then
            if (!Teach.Intercept || __instance.m_WorkerInterpreter.GetCurrentScript() == null) return;
            Teach.SendPause(__instance, __instance.m_InterruptState != Farmer.State.Paused);
        }
    }

    // Step is one request: the host's StartStep un-pauses the bot for one instruction itself. The game's StartStep also
    // calls TogglePauseScript, which sent a second, opposite request: the host's bot was paused again and never stepped.
    // Nothing runs here, so our copy is left as it is (a step that never ended here kept the play and step buttons off).
    [HarmonyPatch(typeof(Worker), nameof(Worker.StartStep))]
    static class P_BotStep
    {
        static bool Prefix(Worker __instance)
        {
            if (!Teach.Intercept) return true;
            Teach.SendStep(__instance);
            return false;
        }
    }

    // Joiner: the bot editor's "drop all" and "call" buttons. The game drops the bot's items / sends it to the player on
    // the bot itself; for a joiner that is our copy, which never moves (the host runs the world). Ask the host instead.
    [HarmonyPatch(typeof(TeachWorkerScriptEdit), nameof(TeachWorkerScriptEdit.OnClickDropAll))]
    static class P_BotDropAll
    {
        static bool Prefix(TeachWorkerScriptEdit __instance) => !Teach.EditorButton(__instance, FarmerPlayer.WhistleCall.DropAll, "bot_drop");
    }

    [HarmonyPatch(typeof(TeachWorkerScriptEdit), nameof(TeachWorkerScriptEdit.OnClickCall))]
    static class P_BotCall
    {
        static bool Prefix(TeachWorkerScriptEdit __instance) => !Teach.EditorButton(__instance, FarmerPlayer.WhistleCall.ToMe, "bot_call");
    }

    // Host: a bot learning from a player walks after "the player" (the game's player 0, which on the host is the host).
    // Bots a joiner was teaching walked off to the host. They follow their own teacher now.
    [HarmonyPatch]
    static class P_LearnFollowTeacher
    {
        static readonly AccessTools.FieldRef<FarmerStateBase, Farmer> farmer = AccessTools.FieldRefAccess<FarmerStateBase, Farmer>("m_Farmer");
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(FarmerStateLearning), "CheckMove");
            yield return AccessTools.Method(typeof(FarmerStateLearning), "CheckStop");
        }
        static void Prefix(FarmerStateLearning __instance, out int __state)
        {
            __state = P_PlayerOrder.First;
            if (Coop.Role != Role.Host) return;
            var f = farmer(__instance);
            var t = f ? f.m_LearningTarget : null;
            if (t && t.m_UniqueID != Sync.HostPlayerUID) P_PlayerOrder.First = t.m_UniqueID;
        }
        static void Finalizer(int __state) { P_PlayerOrder.First = __state; }
    }

    [HarmonyPatch(typeof(FarmerPlayer), nameof(FarmerPlayer.UseWhistle))]
    static class P_Whistle
    {
        static void Prefix(FarmerPlayer __instance, FarmerPlayer.WhistleCall NewCall)
        {
            if (Teach.Intercept && __instance.m_UniqueID == Sync.MyPlayerUID && NewCall != FarmerPlayer.WhistleCall.Cancel) Teach.SendWhistle(NewCall);
        }
    }
}
