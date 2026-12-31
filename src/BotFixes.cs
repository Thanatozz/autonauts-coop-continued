// AutonautsCoop - BotFixes.cs - bees on the host, bot programs on the joiner, finished buildings left see-through
// Version 0.13.5 - 2026-12-26 - Created with Claude
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AutonautsCoop
{
    // Host: the mod saves objects every few frames to see what changed (Sync.SaveObject). AnimalBee.Save lets go of the
    // flower the bee is flying to (harmless once per real save in single player): saved that often, bees on the host
    // dropped their flower on the way and never brought back what they went for. Not while the mod saves.
    [HarmonyPatch(typeof(Animal), nameof(Animal.SetBaggedObject))]
    static class P_BeeKeepFlower
    {
        static bool Prefix(Animal __instance, TileCoordObject NewObject) => !(Sync.ModSaving && NewObject == null && __instance is AnimalBee);
    }

    // Joiner: bot programs only run on the host. Our copy loads the host's program and where it is in it (so the editor
    // shows the same thing as the host: playing, paused, which line), but never runs it: on the joiner's frozen clock a
    // bot that ran its program asked to walk and stood still, and the mod used to wipe the program to stop that.
    [HarmonyPatch(typeof(WorkerInterpreter), nameof(WorkerInterpreter.UpdateScript))]
    static class P_JoinerNoLocalProgram
    {
        static bool Prefix() => !(Coop.Role == Role.Client && Coop.I != null && Coop.I.ClientLoaded);
    }

    // Host: when a player reaches a machine to use it, the game refuses if *the* player's screen is not the normal view
    // (it assumes one player: someone in a menu or in build mode can't be at a bench). Joiners' characters run on the
    // host, so the host's screen decided for them: while the host was building, in a menu or in another screen, a
    // joiner's click on a workbench silently did nothing. For a joiner's character, judge as from the normal view.
    [HarmonyPatch(typeof(FarmerAction), "EngageObject")]
    static class P_RemotePlayerEngage
    {
        static GameStateManager.State saved;
        static void Prefix(Farmer ___m_Farmer, out GameStateBase __state)
        {
            __state = null;
            if (Coop.Role != Role.Host || !(___m_Farmer is FarmerPlayer) || ___m_Farmer.m_UniqueID == Sync.HostPlayerUID) return;
            var gsm = GameStateManager.Instance;
            var gs = gsm ? gsm.GetCurrentState() : null;
            if (!gs || gs.m_BaseState == GameStateManager.State.Normal || gs.m_BaseState == GameStateManager.State.TeachWorker) return;
            saved = gs.m_BaseState; gs.m_BaseState = GameStateManager.State.Normal; __state = gs;
        }
        static void Finalizer(GameStateBase __state) { if (__state) __state.m_BaseState = saved; }
    }

    /// Host: the game checks "the" player's screen in machine and storage rules (no using a machine that has
    /// ingredients while teaching; storage menus only from the normal view). In co-op the host's screen decided for
    /// everyone: while the host taught or edited a bot (about 3 minutes in one session), every bot failed at
    /// workbenches with ingredients in them. For anyone but the host's own character (bots, joiners not teaching), those
    /// rules now see the normal view.
    public static class TeachGate
    {
        public static Actionable Actor;   // who is acting in the method being run (set by P_TeachScreenIsThePlayers)

        static bool OtherThanHost()
        {
            if (Coop.Role != Role.Host || !Actor) return false;
            var fp = Actor as FarmerPlayer;
            if (fp) return fp.m_UniqueID != Sync.HostPlayerUID && !fp.m_Teaching;   // a teaching joiner: as before
            return true;
        }

        public static GameStateTeachWorker2 TeachStateFor(Component state) => OtherThanHost() ? null : state.GetComponent<GameStateTeachWorker2>();

        public static GameStateManager.State ActualStateFor(GameStateManager gsm) => OtherThanHost() ? GameStateManager.State.Normal : gsm.GetActualState();
    }

    [HarmonyPatch]
    static class P_TeachScreenIsThePlayers
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            var list = new List<System.Reflection.MethodBase>
            {
                AccessTools.DeclaredMethod(typeof(Converter), nameof(Converter.CanDoAction)),
                AccessTools.DeclaredMethod(typeof(Converter), nameof(Converter.GetActionFromObject)),
                AccessTools.DeclaredMethod(typeof(WorkerAssembler), nameof(WorkerAssembler.CanDoAction)),
                AccessTools.DeclaredMethod(typeof(ConverterFoundation), nameof(ConverterFoundation.GetActionFromObject)),
                AccessTools.DeclaredMethod(typeof(Storage), nameof(Storage.CanDoAction)),
                AccessTools.DeclaredMethod(typeof(Storage), "GetActionFromNothing"),
                AccessTools.DeclaredMethod(typeof(Storage), "CheckReset"),
            };
            foreach (var m in list) if (m != null) yield return m;
        }

        static void Prefix(object[] __args, out Actionable __state)
        {
            __state = TeachGate.Actor;
            var a = __args.Length > 0 ? __args[0] : null;
            TeachGate.Actor = a is ActionInfo ai ? ai.m_Object : a is AFO afo ? afo.m_Actioner : null;
        }

        static void Finalizer(Actionable __state) { TeachGate.Actor = __state; }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
        {
            var teach = AccessTools.Method(typeof(TeachGate), nameof(TeachGate.TeachStateFor));
            var actual = AccessTools.Method(typeof(TeachGate), nameof(TeachGate.ActualStateFor));
            foreach (var ci in code)
            {
                if (ci.operand is System.Reflection.MethodInfo mi)
                {
                    if (mi.Name == "GetComponent" && mi.IsGenericMethod && mi.GetGenericArguments()[0] == typeof(GameStateTeachWorker2))
                    { ci.opcode = System.Reflection.Emit.OpCodes.Call; ci.operand = teach; }
                    else if (mi.Name == "GetActualState" && mi.DeclaringType == typeof(GameStateManager))
                    { ci.opcode = System.Reflection.Emit.OpCodes.Call; ci.operand = actual; }
                }
                yield return ci;
            }
        }
    }

    // ---------------- bots' status (thought icons, head light) on the joiner ----------------
    /// The icon over a bot (?, stuck, no tool, low or no energy...) is set by its program, which runs on the host only:
    /// on the joiner bots never showed one, and the head light (whose colour follows the icon) never warned either. The
    /// host sends each bot's status when it changes (and again every 3 s while not plain, for late joiners and rebuilt
    /// copies) through the "fx" channel; the joiner shows exactly that and ignores its own copy's guesses.
    public static class BotStatus
    {
        static readonly AccessTools.FieldRef<WorkerStatusIndicator, bool> noEnergy = AccessTools.FieldRefAccess<WorkerStatusIndicator, bool>("m_NoEnergy");
        static readonly AccessTools.FieldRef<WorkerStatusIndicator, bool> linked = AccessTools.FieldRefAccess<WorkerStatusIndicator, bool>("m_LinkedScriptChanged");
        static readonly AccessTools.FieldRef<WorkerStatusIndicator, bool> lowEnergy = AccessTools.FieldRefAccess<WorkerStatusIndicator, bool>("m_LowEnergy");
        static readonly AccessTools.FieldRef<WorkerStatusIndicator, bool> busy = AccessTools.FieldRefAccess<WorkerStatusIndicator, bool>("m_Busy");
        static readonly AccessTools.FieldRef<WorkerStatusIndicator, bool> question = AccessTools.FieldRefAccess<WorkerStatusIndicator, bool>("m_Question");
        static readonly AccessTools.FieldRef<WorkerStatusIndicator, bool> copying = AccessTools.FieldRefAccess<WorkerStatusIndicator, bool>("m_Copying");
        static readonly AccessTools.FieldRef<WorkerStatusIndicator, bool> restoring = AccessTools.FieldRefAccess<WorkerStatusIndicator, bool>("m_Restoring");
        static readonly AccessTools.FieldRef<WorkerStatusIndicator, ObjectType> noToolType = AccessTools.FieldRefAccess<WorkerStatusIndicator, ObjectType>("m_NoToolType");

        const int NoEnergy = 1, Linked = 2, NoTool = 4, LowEnergy = 8, Busy = 16, Question = 32, Copying = 64, Restoring = 128;
        static readonly Dictionary<int, int[]> sent = new Dictionary<int, int[]>();   // host: uid -> mask, tool type, tool state
        static float nextResend;
        public static bool Applying;
        public static int Applied;   // stats/tests

        static int Mask(WorkerStatusIndicator i) =>
            (noEnergy(i) ? NoEnergy : 0) | (linked(i) ? Linked : 0) | (i.m_NoTool ? NoTool : 0) | (lowEnergy(i) ? LowEnergy : 0)
            | (busy(i) ? Busy : 0) | (question(i) ? Question : 0) | (copying(i) ? Copying : 0) | (restoring(i) ? Restoring : 0);

        /// Host: a bot's status may have changed.
        public static void HostNote(Farmer f, bool resend = false)
        {
            if (Coop.Role != Role.Host || !(f is Worker w) || w.m_UniqueID <= 0 || !w.m_WorkerIndicator) return;
            var ind = w.m_WorkerIndicator;
            int mask = Mask(ind), type = (int)noToolType(ind), st = (int)ind.m_NoToolState;
            bool same = sent.TryGetValue(w.m_UniqueID, out var last) && last[0] == mask && last[1] == type && last[2] == st;
            if (same && !(resend && mask != 0)) return;
            if (!same) sent[w.m_UniqueID] = new[] { mask, type, st };
            Fx.HostRecord(w, "ind", mask, type, st);
        }

        public static void HostTick()
        {
            if (Coop.Role != Role.Host || Time.realtimeSinceStartup < nextResend || CollectionManager.Instance == null) return;
            nextResend = Time.realtimeSinceStartup + 3f;
            var bots = CollectionManager.Instance.GetCollection("Worker");
            if (bots == null) return;
            foreach (var kv in bots) if (kv.Key) HostNote(kv.Key as Farmer, true);
        }

        /// Joiner: show what the host says.
        public static void ClientApply(int uid, int mask, int type, int st)
        {
            var w = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) as Worker;
            if (!w || !w.m_WorkerIndicator) return;
            var i = w.m_WorkerIndicator;
            Applying = true;
            try
            {
                i.SetCopying((mask & Copying) != 0);
                i.SetRestoring((mask & Restoring) != 0);
                i.SetNoEnergy((mask & NoEnergy) != 0);
                i.SetLinkedScriptChanged((mask & Linked) != 0);
                if ((mask & NoTool) != 0 && i.m_NoTool && noToolType(i) != (ObjectType)type) i.SetNoTool(false, Farmer.State.None, ObjectTypeList.m_Total);
                i.SetNoTool((mask & NoTool) != 0, (Farmer.State)st, (ObjectType)type);
                i.SetLowEnergy((mask & LowEnergy) != 0);
                i.SetQuestion((mask & Question) != 0);
                i.SetBusy((mask & Busy) != 0);
                Applied++;
            }
            finally { Applying = false; }
        }
    }

    [HarmonyPatch(typeof(WorkerStatusIndicator), "UpdateState")]
    static class P_BotStatusHostNote
    {
        static void Postfix(Farmer ___m_Farmer) { if (Coop.Role == Role.Host) BotStatus.HostNote(___m_Farmer); }
    }

    // Joiner: the bot's own copy guesses its status from a program that does not run here; only the host's counts.
    [HarmonyPatch]
    static class P_BotStatusJoinerHold
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var n in new[] { "SetNoTool", "SetNoEnergy", "SetLinkedScriptChanged", "SetLowEnergy", "SetBusy", "SetQuestion", "SetCopying", "SetRestoring" })
            {
                var m = AccessTools.DeclaredMethod(typeof(WorkerStatusIndicator), n);
                if (m != null) yield return m;
            }
        }
        static bool Prefix() => !(Coop.Role == Role.Client && Coop.I != null && Coop.I.ClientLoaded && !BotStatus.Applying);
    }

    /// Host: a bot that stays on the same line of its program for 30 s (and is not paused, listening, learning or out of
    /// energy) is logged once with everything that decides whether it can go on: the instruction and its arguments,
    /// whether the building it names still exists, its state, status icon, reserved tile and load. Players reported bots
    /// that do their first loop and then stand still on a "Move to"; this tells which reason it is. Changes nothing.
    public static class BotWatch
    {
        class Seen { public int Line; public Vector3 Pos; public float Since; public bool Logged; }
        static readonly Dictionary<int, Seen> seen = new Dictionary<int, Seen>();
        static readonly AccessTools.FieldRef<WorkerInterpreter, bool> waitingNonActive = AccessTools.FieldRefAccess<WorkerInterpreter, bool>("m_WaitingForNonActive");
        static float next;
        static int logged, errors;

        public static void Tick()
        {
            if (Coop.Role != Role.Host || Time.realtimeSinceStartup < next || CollectionManager.Instance == null) return;
            float now = Time.realtimeSinceStartup;
            next = now + 5f;
            try
            {
                var bots = CollectionManager.Instance.GetCollection("Worker");
                if (bots == null) return;
                foreach (var kv in bots)
                {
                    var w = kv.Key as Worker;
                    if (!w || w.m_WorkerInterpreter == null) continue;
                    var s = w.m_WorkerInterpreter.GetCurrentScript();
                    if (s == null || s.m_Script == null || w.m_Learning || w.m_InterruptState == Farmer.State.Paused || w.GetIsListening() || w.m_Energy <= 0f)
                    { seen.Remove(w.m_UniqueID); continue; }
                    int line = s.m_CurrentInstruction;
                    var pos = w.transform.position;
                    if (!seen.TryGetValue(w.m_UniqueID, out var e) || e.Line != line || (e.Pos - pos).sqrMagnitude > 0.01f)
                    { seen[w.m_UniqueID] = new Seen { Line = line, Pos = pos, Since = now }; continue; }
                    if (e.Logged || now - e.Since < 30f) continue;
                    e.Logged = true;
                    if (logged++ < 60) Plugin.Log("bot watch: " + Describe(w, s, line, now - e.Since));
                }
            }
            catch (Exception ex) { if (errors++ < 5) Plugin.Log("bot watch: " + ex.GetType().Name + ": " + ex.Message); }
        }

        static string Describe(Worker w, WorkerScriptLocal s, int line, float secs)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(w.m_WorkerName).Append(" #").Append(w.m_UniqueID).Append(" still for ").Append(((int)secs).ToString()).Append(" s at line ").Append(line);
            var list = s.m_Script.m_Instructions;
            if (list != null && line >= 0 && line < list.Count)
            {
                var ins = list[line];
                sb.Append(": ").Append(ins.m_Instruction.ToString()).Append(" [").Append(ins.m_Variable1).Append(", ").Append(ins.m_Variable2)
                  .Append(", ").Append(ins.m_Variable3).Append(", ").Append(ins.m_Variable4).Append("]");
                foreach (var v in new[] { ins.m_Variable1, ins.m_Variable2, ins.m_Variable3, ins.m_Variable4 })
                {
                    // arguments that look like an object's UID: say what that is now (or that it is gone)
                    if (int.TryParse(v, out int id) && id > 1000)
                    {
                        var o = ObjectTypeList.Instance.GetObjectFromUniqueID(id, false);
                        sb.Append(" | #").Append(id).Append(" = ").Append(o ? o.m_TypeIdentifier + " at " + o.GetComponent<TileCoordObject>()?.m_TileCoord.x + "," + o.GetComponent<TileCoordObject>()?.m_TileCoord.y : "MISSING");
                    }
                }
            }
            else sb.Append(": (past the end, ").Append(list != null ? list.Count : -1).Append(" lines)");
            var wi = w.m_WorkerInterpreter;
            sb.Append(" | bot at ").Append(w.m_TileCoord.x).Append(",").Append(w.m_TileCoord.y)
              .Append(" state ").Append(w.m_State.ToString()).Append(" interrupt ").Append(w.m_InterruptState.ToString())
              .Append(" icon ").Append(w.m_WorkerIndicator ? w.m_WorkerIndicator.m_State.ToString() : "-")
              .Append(" failed ").Append(wi.m_InstructionFailed).Append(" processing ").Append(wi.m_InstructionProcessing)
              .Append(" waiting ").Append(waitingNonActive(wi))
              .Append(" carrying ").Append(w.m_FarmerCarry != null ? w.m_FarmerCarry.GetCarryCount() : -1)
              .Append(" energy ").Append(((int)w.m_Energy).ToString());
            if (w.m_BaggedTile.x != 0 || w.m_BaggedTile.y != 0) sb.Append(" reserved tile ").Append(w.m_BaggedTile.x).Append(",").Append(w.m_BaggedTile.y);
            if (w.m_EngagedObject) sb.Append(" engaged with ").Append(w.m_EngagedObject.m_TypeIdentifier.ToString()).Append(" #").Append(w.m_EngagedObject.m_UniqueID);
            return sb.ToString();
        }
    }

    /// Host: machines and storages left held by nobody. A machine that someone "uses" (m_Engager) ignores everything
    /// else (no ingredients, no use) until that one lets go; a storage counts items being added or taken
    /// (m_Reserved) and treats them as not there. If the one using it stopped without letting go (a bot restarted or
    /// re-taught mid-job: seen dozens of times in one session), the building stayed blocked for everyone, bots and
    /// players, until the world was loaded again; moving it did not help. Every 2 s: a hold that nobody is acting on for
    /// three checks in a row is released (and logged).
    public static class Unstick
    {
        static readonly AccessTools.FieldRef<Storage, int> reserved = AccessTools.FieldRefAccess<Storage, int>("m_Reserved");
        static readonly Dictionary<int, int> stuck = new Dictionary<int, int>();   // building uid -> checks in a row
        static readonly HashSet<int> seenNow = new HashSet<int>();
        static readonly HashSet<Building> busy = new HashSet<Building>();
        static float next;
        static int errors;
        public static int Released;   // stats/tests

        public static void Tick()
        {
            if (Coop.Role != Role.Host || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 2f;
            var cm = CollectionManager.Instance;
            if (cm == null) return;
            try
            {
                // stacks someone is acting on right now (walking to, adding to, taking from, using)
                busy.Clear();
                var farmers = cm.GetCollection("Farmer");
                if (farmers != null)
                    foreach (var kv in farmers)
                    {
                        var f = kv.Key as Farmer;
                        if (!f || f.m_State == Farmer.State.None) continue;
                        var t = f.m_FarmerAction != null && f.m_FarmerAction.m_CurrentInfo != null ? f.m_FarmerAction.m_CurrentInfo.m_Object : null;
                        var tb = t ? t.GetComponent<Building>() : null;
                        if (tb) busy.Add(Root(tb));
                        var eb = f.m_EngagedObject ? f.m_EngagedObject.GetComponent<Building>() : null;
                        if (eb) busy.Add(Root(eb));
                    }
                CheckBots(cm.GetCollection("Worker"));
                seenNow.Clear();
                Check(cm.GetCollection("Converter"), false);
                Check(cm.GetCollection("Storage"), true);
                foreach (var uid in new List<int>(stuck.Keys)) if (!seenNow.Contains(uid)) stuck.Remove(uid);
            }
            catch (Exception e) { if (errors++ < 5) Plugin.Log("unstick: " + e.GetType().Name + ": " + e.Message); }
        }

        /// A bot left "engaged" with a machine that is standing idle while its program has gone on to other lines: its
        /// "Engage" went through only after the machine had finished (adding the ingredient already started the work,
        /// with the bot engaged by the machine) and found it empty. Engaged, the bot can't walk, take or add, so every
        /// line after it failed again and again, and the machine stayed taken for everyone else: bots that did their
        /// first loop and then stood still on the "Move to" or "Add" after an "Engage Chopping Block". Two checks in a
        /// row (2 to 4 s) and the bot lets go, as the game's own Disengage instruction does.
        static readonly Dictionary<int, int> engagedIdle = new Dictionary<int, int>();
        static readonly HashSet<int> engagedNow = new HashSet<int>();
        static readonly Dictionary<int, int> releasedBot = new Dictionary<int, int>();
        static void CheckBots(Dictionary<BaseClass, int> bots)
        {
            engagedNow.Clear();
            if (bots != null)
                foreach (var kv in bots)
                {
                    var w = kv.Key as Worker;
                    if (!w || w.m_State != Farmer.State.Engaged || !w.m_EngagedObject) continue;
                    var conv = w.m_EngagedObject.GetComponent<Converter>();
                    if (!conv || conv is ConverterFoundation || conv.m_State != Converter.State.Idle) continue;
                    var wi = w.m_WorkerInterpreter;
                    if (wi == null || wi.GetCurrentScript() == null || w.m_Learning || w.m_InterruptState == Farmer.State.Paused || w.GetIsListening()) continue;
                    if (wi.GetWorkerInstruction().m_Instruction == WorkerInstruction.Instruction.EngageObject) continue;   // engaging right now
                    engagedNow.Add(w.m_UniqueID);
                    engagedIdle.TryGetValue(w.m_UniqueID, out int n);
                    engagedIdle[w.m_UniqueID] = ++n;
                    // (one check: its program already went past the engage, and a machine that is working is not idle.
                    //  Two checks left the machine blocked for up to 4 s on every loop of a program with an old "Engage".)
                    engagedIdle.Remove(w.m_UniqueID);
                    releasedBot.TryGetValue(w.m_UniqueID, out int times); releasedBot[w.m_UniqueID] = ++times;
                    if (times <= 3 || times % 25 == 0)
                        Plugin.Log("unstick: bot " + w.m_WorkerName + " #" + w.m_UniqueID + " was left engaged with idle " + conv.m_TypeIdentifier + " #" + conv.m_UniqueID
                            + " while its program is at " + wi.GetWorkerInstruction().m_Instruction + ": let go (" + times + " times" + (times >= 3 ? "; its program probably has an \"Engage\" line to remove" : "") + ")");
                    w.SendAction(new ActionInfo(ActionType.DisengageObject, w.m_TileCoord));
                    Released++;
                }
            foreach (var uid in new List<int>(engagedIdle.Keys)) if (!engagedNow.Contains(uid)) engagedIdle.Remove(uid);
        }

        static Building Root(Building b)
        {
            for (int i = 0; i < 16 && b && b.m_ParentBuilding; i++) b = b.m_ParentBuilding;
            return b;
        }

        static void Check(Dictionary<BaseClass, int> list, bool storage)
        {
            if (list == null) return;
            foreach (var kv in list)
            {
                var b = kv.Key as Building;
                if (!b || b.m_Blueprint) continue;
                Actionable a = b;
                bool heldByNobody = a.m_Engager && !StillUsing(a.m_Engager, a);
                int r = storage ? reserved((Storage)b) : 0;
                if (!heldByNobody && r == 0) continue;
                if (busy.Contains(Root(b))) continue;
                seenNow.Add(b.m_UniqueID);
                stuck.TryGetValue(b.m_UniqueID, out int n);
                stuck[b.m_UniqueID] = ++n;
                if (n < 3) continue;
                stuck.Remove(b.m_UniqueID);
                if (heldByNobody)
                {
                    Plugin.Log("unstick: " + b.m_TypeIdentifier + " " + b.m_UniqueID + " was held by " + a.m_Engager.m_TypeIdentifier + " " + a.m_Engager.m_UniqueID + ", which no longer uses it: released");
                    a.m_Engager = null;
                    Released++;
                }
                if (r != 0)
                {
                    Plugin.Log("unstick: " + b.m_TypeIdentifier + " " + b.m_UniqueID + " counted " + r + " item(s) as being added or taken by nobody: released");
                    reserved((Storage)b) = 0;
                    Released++;
                }
            }
        }

        /// The one holding a building still uses it: a character engaged with it. Anything else holding it (a vehicle,
        /// a mod's object) is left alone.
        static bool StillUsing(Actionable engager, Actionable building)
        {
            var f = engager as Farmer;
            if (!f) return true;   // not a character: leave it
            return f.m_EngagedObject == building || (f.m_State != Farmer.State.None && f.m_FarmerAction != null && f.m_FarmerAction.m_CurrentInfo != null && f.m_FarmerAction.m_CurrentInfo.m_Object == building);
        }
    }

    /// Joiner: a building the host has finished must not stay see-through here. The game makes a building-to-be
    /// see-through inside its blueprint and solid again at the end of the build, which only runs on the host; when the
    /// host's update for the finished building found our copy at the wrong moment, it kept the see-through look.
    /// After each host update of a building: any part of it that is not inside a live blueprint and still wears the
    /// blueprint material gets the game's own solid materials back.
    public static class SeeThrough
    {
        static readonly HashSet<int> marked = new HashSet<int>();
        static readonly List<int> work = new List<int>();
        static readonly HashSet<int> logged = new HashSet<int>();
        public static int Fixed;   // stats/tests
        static int errors;

        public static void Mark(int uid) { if (uid > 0 && Coop.Role == Role.Client) marked.Add(uid); }

        public static void Tick()
        {
            if (marked.Count == 0) return;
            var mm = MaterialManager.Instance;
            if (mm == null || ModelManager.Instance == null || ObjectTypeList.Instance == null || !mm.m_MaterialTransBuildingBlueprint) { marked.Clear(); return; }
            work.Clear(); work.AddRange(marked); marked.Clear();
            foreach (int uid in work)
            {
                try
                {
                    var b = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
                    if (!b || !b.GetComponent<Building>()) continue;
                    foreach (var x in b.GetComponentsInChildren<Building>(true))
                    {
                        if (!x || x is ConverterFoundation || x.m_Blueprint || !x.m_ModelRoot) continue;
                        // a building-to-be inside a blueprint (also a storage level being built): see-through is right
                        if (x.transform.parent && x.transform.parent.GetComponentInParent<ConverterFoundation>()) continue;
                        if (!WearsBlueprintLook(x, mm.m_MaterialTransBuildingBlueprint)) continue;
                        ModelManager.Instance.RestoreStandardMaterials(x);
                        Fixed++;
                        if (logged.Add(x.m_UniqueID)) Plugin.Log("finished building " + x.m_UniqueID + " " + x.m_TypeIdentifier + " was still see-through here: made solid");
                    }
                    Saturation.Fix(b);
                }
                catch (Exception e) { if (errors++ < 5) Plugin.Log("see-through check " + uid + ": " + e.Message); }
            }
        }

        public static class Saturation
        {
            // The bot-selection and edit modes turn the world grey through a value on the game's materials: its shared
            // ones, plus the copies it keeps a list of. A building our copy of the world remade or reloaded while grey
            // got fresh copies that the game didn't know of: it stayed in colour (the stacked storage tower in "Select
            // Bot to Program"), or, copied from a grey material, stayed grey after the mode ended. Joiner: the
            // buildings the host updates while the world is grey get the game's value, and go back with it.
            static readonly int id = Shader.PropertyToID("_Saturation");
            static readonly HashSet<Material> seen = new HashSet<Material>();
            static readonly List<Material> dead = new List<Material>();
            public static int Changed;   // diagnostics

            static bool Grey(MaterialManager mm) => mm.m_MaterialBuilding && mm.m_MaterialBuilding.GetFloat(id) < 0.5f;

            static bool GameKeeps(MaterialManager mm, Material m) =>
                m == mm.m_Material || m == mm.m_MaterialTrans || m == mm.m_MaterialWindy || m == mm.m_MaterialBuilding
                || m == mm.m_MaterialTransBuilding || (mm.m_AllocatedMaterials != null && mm.m_AllocatedMaterials.Contains(m));

            public static void Fix(BaseClass b)
            {
                var mm = MaterialManager.Instance;
                if (mm == null || !b || !Grey(mm)) return;
                float want = mm.m_MaterialBuilding.GetFloat(id);
                foreach (var r in b.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (!m || !m.HasProperty(id) || GameKeeps(mm, m)) continue;
                        seen.Add(m);
                        if (m.GetFloat(id) != want) { m.SetFloat(id, want); Changed++; }
                    }
            }

            /// After the game's own SetDesaturation: the copies seen while grey follow it (back to colour at the end).
            public static void OnSet(bool buildingsGrey)
            {
                if (seen.Count == 0) return;
                float v = buildingsGrey ? 0f : 1f;
                dead.Clear();
                foreach (var m in seen) { if (!m) { dead.Add(m); continue; } if (m.GetFloat(id) != v) { m.SetFloat(id, v); Changed++; } }
                foreach (var m in dead) seen.Remove(m);
                if (!buildingsGrey) seen.Clear();
            }
        }

        static bool WearsBlueprintLook(Building x, Material blueprint)
        {
            foreach (var r in x.m_ModelRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.GetComponentInParent<Building>() != x) continue;   // a level or part that is a building of its own
                foreach (var m in r.sharedMaterials) if (m == blueprint) return true;
            }
            return false;
        }
    }
    // Joiner: a bot reloaded from the host's data with the same frame, head and drive (Sync.LoadFarmer decides) keeps
    // its model: the game marks the model for a full rebuild at every load (SetFrame/SetHead/SetDrive), even when
    // nothing changed, and rebuilt it ~50 times a second in a big base.
    [HarmonyPatch]
    static class P_JoinerKeepBotModel
    {
        static readonly AccessTools.FieldRef<Worker, bool> dirty = AccessTools.FieldRefAccess<Worker, bool>("m_ModelDirty");
        static readonly AccessTools.FieldRef<Worker, ObjectType> frame = AccessTools.FieldRefAccess<Worker, ObjectType>("m_Frame");
        static readonly AccessTools.FieldRef<Worker, ObjectType> head = AccessTools.FieldRefAccess<Worker, ObjectType>("m_Head");
        static readonly AccessTools.FieldRef<Worker, ObjectType> drive = AccessTools.FieldRefAccess<Worker, ObjectType>("m_Drive");
        static readonly AccessTools.FieldRef<Worker, MeshRenderer> renderer = AccessTools.FieldRefAccess<Worker, MeshRenderer>("m_Renderer");

        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Worker), nameof(Worker.SetFrame));
            yield return AccessTools.DeclaredMethod(typeof(Worker), nameof(Worker.SetHead));
            yield return AccessTools.DeclaredMethod(typeof(Worker), nameof(Worker.SetDrive));
        }

        static bool Prefix(Worker __instance, ObjectType NewType, System.Reflection.MethodBase __originalMethod)
        {
            if (Sync.KeepModel == null || Sync.KeepModel != __instance || dirty(__instance) || !renderer(__instance)) return true;
            var cur = __originalMethod.Name == nameof(Worker.SetFrame) ? frame(__instance) : __originalMethod.Name == nameof(Worker.SetHead) ? head(__instance) : drive(__instance);
            return cur != NewType;   // the same part: no rebuild
        }
    }

    // ...and keeps its program when the host's is the same (the line it is on aside): the game reloaded, recompiled and
    // re-processed it at every load.
    [HarmonyPatch(typeof(WorkerInterpreter), nameof(WorkerInterpreter.Load))]
    static class P_JoinerKeepBotProgramLoad
    {
        static bool Prefix(WorkerInterpreter __instance) => !(Sync.KeepProgram != null && Sync.KeepProgram.m_WorkerInterpreter == __instance);
    }

    [HarmonyPatch(typeof(WorkerInterpreter), nameof(WorkerInterpreter.PostLoad))]
    static class P_JoinerKeepBotProgramPostLoad
    {
        static bool Prefix(WorkerInterpreter __instance) => !(Sync.KeepProgram != null && Sync.KeepProgram.m_WorkerInterpreter == __instance);
    }

    [HarmonyPatch(typeof(MaterialManager), nameof(MaterialManager.SetDesaturation))]
    static class P_GreyFollows
    {
        static void Postfix(bool BuildingsDesaturated)
        {
            if (Coop.Role != Role.Client) return;
            try { SeeThrough.Saturation.OnSet(BuildingsDesaturated); } catch (Exception e) { Plugin.Log("grey mode: " + e.Message); }
        }
    }

    // Host and joiner: a "find nearest" whose area is linked to an object that is neither a sign nor a machine (the
    // game only lets you link those) made HighInstructionList.CreateAreaIndicators throw (NullReferenceException) every
    // time that bot was shown: the red error box, and the bot could no longer be selected or reprogrammed. Such a link
    // is dropped (the instruction keeps its own area), and anything else that throws there is logged instead of
    // breaking the bot's screen.
    [HarmonyPatch(typeof(HighInstructionList), nameof(HighInstructionList.MakeAreaIndicators))]
    static class P_AreaLinkSafe
    {
        static int logged, thrown;
        static void Prefix(HighInstructionList __instance)
        {
            try { Fix(__instance.m_List, 0); }
            catch (Exception e) { if (logged++ < 10) Plugin.Log("area links: " + e.Message); }
        }
        static void Fix(List<HighInstruction> l, int depth)
        {
            if (l == null || depth > 32) return;
            foreach (var h in l)
            {
                if (h == null) continue;
                Fix(h.m_Children, depth + 1); Fix(h.m_Children2, depth + 1);
                if (!h.GetIsGetNearest() || h.m_ActionInfo == null || h.m_ActionInfo.m_ObjectUID == 0) continue;
                var o = ObjectTypeList.Instance.GetObjectFromUniqueID(h.m_ActionInfo.m_ObjectUID, false);
                if (!o || Sign.GetIsTypeSign(o.m_TypeIdentifier) || o.GetComponent<Converter>()) continue;
                if (logged++ < 20) Plugin.Log("a bot's \"" + h.m_Type + "\" area was linked to " + o.m_TypeIdentifier + " " + o.m_UniqueID + " (not a sign or machine): unlinked, it uses its own area");
                h.m_ActionInfo.m_ObjectUID = 0;
            }
        }
        static Exception Finalizer(Exception __exception)
        {
            if (__exception != null && thrown++ < 10) Plugin.Log("bot area indicators failed (screen kept working): " + __exception);
            return null;
        }
    }
    // Joiner: a bot linked to a program in the library that our copy of the library doesn't have yet (the host made it
    // and linked bots to it; the bot's update came before the library's): the game's red error box, "Couldn't find
    // script with UID n". The bot is linked again by its next update, once the library is here.
    [HarmonyPatch(typeof(WorkerScriptManager), nameof(WorkerScriptManager.GetScript))]
    static class P_JoinerScriptNotYet
    {
        static readonly HashSet<int> logged = new HashSet<int>();
        static void Prefix(int UID, ref bool ErrorCheck, out bool __state)
        {
            __state = ErrorCheck && Coop.Role == Role.Client;
            if (__state) ErrorCheck = false;
        }
        static void Postfix(int UID, StoredScript __result, bool __state)
        {
            if (__state && __result == null && logged.Add(UID)) Plugin.Log("a bot is linked to library program " + UID + ", not in our copy of the library yet (it comes with the host's next library update)");
        }
    }

    // Joiner: a bot linked to a library program loads its program from the host's data, then the game's load copies the
    // library's version over it. The two can differ on the host: stacking a storage points every bot's program at the
    // stack, but not the library's copy (a game quirk, harmless in single player). Our copy then never matched the
    // host's: every check remade all those bots (22 every 10 s in one game; a bot open in the area editor went with
    // them). Keep the program the host sent; the link itself is made as in the game.
    [HarmonyPatch(typeof(WorkerInterpreter), nameof(WorkerInterpreter.Load))]
    static class P_JoinerBotLoad
    {
        internal static bool Loading;
        static void Prefix(WorkerInterpreter __instance, SimpleJSON.JSONNode Node)
        {
            if (Coop.Role != Role.Client) return;
            Loading = true;
            // a bot whose program the host emptied saves none, and the game's load keeps the old one
            var a = Node != null ? Node["HighInstructionsArray"] : null;
            if ((a == null || a.IsNull) && __instance.m_HighInstructions != null && __instance.m_HighInstructions.m_List.Count > 0) __instance.m_HighInstructions.Clear();
        }
        static void Finalizer() { Loading = false; }
    }

    [HarmonyPatch(typeof(WorkerInterpreter), nameof(WorkerInterpreter.CopyLinkedScript))]
    static class P_JoinerKeepHostProgram
    {
        public static int Kept;
        static bool Prefix(WorkerInterpreter __instance)
        {
            if (!P_JoinerBotLoad.Loading || Coop.Role != Role.Client) return true;
            // as the game's, without replacing the bot's program (a library program we don't have yet left it null)
            __instance.m_LinkedScriptChanged = false;
            if (__instance.m_Worker && __instance.m_Worker.m_WorkerIndicator) __instance.m_Worker.m_WorkerIndicator.SetLinkedScriptChanged(LinkedScriptChanged: false);
            __instance.m_LinkedHighInstructions = WorkerScriptManager.Instance.GetScriptInstructions(__instance.m_LinkedScriptUID, false);
            Kept++;
            return false;
        }
    }
}
