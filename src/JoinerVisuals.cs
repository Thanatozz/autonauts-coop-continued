// AutonautsCoop - JoinerVisuals.cs - what the joiner sees move: effects on their own clock, host's tree chops, lock labels
// Version 0.13.3 - 2026-12-26 - Created with Claude
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SimpleJSON;
using UnityEngine;

namespace AutonautsCoop
{
    // ---------------- effects run on a clock of their own on the joiner ----------------
    // The joiner holds the game clock (TimeManager.m_NormalDelta) at zero so only the host runs the world. Effects that
    // only animate and then remove themselves ran on that clock too and froze half-way: quest "+1" stars stayed up for
    // good, the white trails of items jumping out (logs and seeds from a felled tree) stayed in the air with the item
    // pinned at the start of its jump, every right-click left its tile marker, and wobbles never settled (a grown tree
    // stayed stretched and never went back to sleep). These run at real frame time and the host's game speed here.
    // (Wobbles finishing only lets objects sleep; the one wobble that ends something, a blueprint's, is covered by the
    // host's update: Sync.FinishedBlueprintLeftover.)
    [HarmonyPatch]
    static class P_JoinerEffectClock
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(XPPlus1), "Update");
            yield return AccessTools.Method(typeof(TrailMaker), "Update");
            yield return AccessTools.Method(typeof(SpawnAnimationManager), "Update");
            yield return AccessTools.Method(typeof(Wobbler), nameof(Wobbler.Update));
            yield return AccessTools.Method(typeof(MyTree), "UpdateWobble");
            yield return AccessTools.Method(typeof(PlotUncovered), "Update");
            yield return AccessTools.Method(typeof(TileSelectEffect), "Update");
            // bots' status icon blinking and head light flashing (BotStatus sends what they show)
            yield return AccessTools.Method(typeof(WorkerStatusIndicator), nameof(WorkerStatusIndicator.UpdateIndicator));
            yield return AccessTools.Method(typeof(Worker), "UpdateLight");
            // the squash of a building something was just put in (stayed squashed on the frozen clock)
            yield return AccessTools.Method(typeof(AddAnimationManager), "Update");
            // effects the game removes "once their last particle is gone" wait 0.1 s of game time first: on the joiner
            // they waited for good. Every effect of a session stayed alive and the game went through all of them every
            // frame (a joiner's frame rate fell from 60 to 5 in an hour)
            yield return AccessTools.Method(typeof(ParticlesManager), "Update");
        }

        static void Prefix(out float __state)
        {
            __state = -1f;
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded) return;
            var tm = TimeManager.Instance;
            if (tm == null || tm.m_NormalTimeEnabled) return;
            __state = tm.m_NormalDelta;
            tm.m_NormalDelta = Speed.HostPaused ? 0f : Time.deltaTime * tm.m_TimeScale;
        }

        static void Finalizer(float __state)
        {
            if (__state >= 0f && TimeManager.Instance != null) TimeManager.Instance.m_NormalDelta = __state;
        }
    }

    // More of the game that only animates, on the same clock (0.14.1, from a pass over every use of the game clock). On
    // the joiner these stood still: windmill and water wheel blades, belts, pulleys, flywheels and rods; storage lids
    // (stayed open) and their bounce; the bot server's tapes and screen; a research station's sample; the spaceport's
    // lights and the rocket's flame; folk, animal and player status icons; clouds, waves and the sun (it moved only
    // when the host's time of day came in, once a second); wheels; fire and torch flicker; a silkmoth's wings; the
    // flashing of areas, track signs and wall icons; the transcend glow. And short-lived things that remove themselves
    // when their time is up never went away: the hearts of a folk moving into a house (the joiner's own game makes one
    // at every such move), musical notes, emoticons, the shovel's dirt shadow, the whistle marker, swooshes.
    // Not here, as they change the world: growth, machines' work, water filling, rain (it must come from the host).
    [HarmonyPatch]
    static class P_JoinerLooksClock
    {
        static readonly string[] Targets =
        {
            "Windmill.UpdateBlades", "GiantWaterWheel.UpdateBlades", "LinkedSystemMechanical.UpdatePulleyRotation",
            "LinkedSystemMechanical.UpdateBeltMaterial", "LinkedSystemConverter.UpdatePulley", "LinkedSystemEngine.UpdatePulley",
            "StationaryEngine.UpdateFlyWheel", "MechanicalRod.Update",
            "Storage.UpdateLid", "Storage.UpdateWobble", "Storage.UpdateFull", "StorageFertiliser.UpdateLid2",
            "BotServer.UpdateScreen", "BotServer.UpdateTapes", "ResearchStationAnimControl.UpdateSampleAnim",
            "SpacePort.UpdateLights", "SpacePortRocket.UpdateFlame", "TranscendBuilding.UpdateGlow",
            "FolkStatusIndicator.UpdateIndicator", "AnimalStatusIndicator.Update", "FarmerPlayerStatusIndicator.Update",
            "FarmerPlayerTarget.Update", "FarmerPlayer.UpdateSweat",
            "LoveHeart.Update", "MusicalNote.Update", "Emoticon.Update", "DigShadow.Update", "WhistleIndicator.Update",
            "Swoosh.Update", "Swoosher.Update", "WorkerLookAt.UpdateShape",
            "Converter.UpdateSquashIngredients", "Converter.SpinIngredients", "BasicMetalWorkbench.UpdateBellows",
            "LightFire.Update", "ToolTorchCrude.Update",
            "PlotManager.UpdateClouds", "TileMapAnimationManager.UpdateWaves", "DayNightManager.Update",
            "Cart.UpdateWheels", "Minecart.UpdateWheels", "Train.UpdateWheels", "AnimalSilkmoth.UpdateFlapAnim",
            "Arc.Update", "AreaIndicator.UpdateOutline", "TrackIndicator.Update", "TrainTrackStop.UpdateSign",
            "WallFloorIcon.UpdateFlashing", "WallFloorIcon.UpdateSpriteCycle",
        };

        static IEnumerable<MethodBase> TargetMethods()
        {
            var asm = typeof(TimeManager).Assembly;
            foreach (var s in Targets)
            {
                int dot = s.IndexOf('.');
                MethodBase m = null;
                try
                {
                    var t = asm.GetType(s.Substring(0, dot));
                    if (t != null) m = AccessTools.DeclaredMethod(t, s.Substring(dot + 1));
                }
                catch (Exception e) { Plugin.Log("joiner looks clock: " + s + ": " + e.Message); }
                if (m != null && !m.IsAbstract) yield return m;
                else Plugin.Log("joiner looks clock: " + s + " not in this game version");
            }
        }

        static void Prefix(out float __state)
        {
            __state = -1f;
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded) return;
            var tm = TimeManager.Instance;
            if (tm == null || tm.m_NormalTimeEnabled) return;
            __state = tm.m_NormalDelta;
            tm.m_NormalDelta = Speed.HostPaused ? 0f : Time.deltaTime * tm.m_TimeScale;
        }

        static void Finalizer(float __state)
        {
            if (__state >= 0f && TimeManager.Instance != null) TimeManager.Instance.m_NormalDelta = __state;
        }
    }

    // An item jumping out (seeds and logs from a felled tree, a crop's harvest) drags a white trail that is a child of the
    // item. Removing an item mid-jump (the game's StopUsing; on the joiner every time sync replaces or picks it up)
    // dropped the jump without stopping its trail: the trail kept following the item, and as items are reused from a
    // pool, it later showed behind a seed a bot was carrying. Stop the trail with the jump.
    [HarmonyPatch(typeof(SpawnAnimationManager), nameof(SpawnAnimationManager.Remove), new[] { typeof(BaseClass) })]
    static class P_JumpTrailStops
    {
        static readonly AccessTools.FieldRef<SpawnAnimationManager, Dictionary<BaseClass, SpawnAnimation>> anims =
            AccessTools.FieldRefAccess<SpawnAnimationManager, Dictionary<BaseClass, SpawnAnimation>>("m_Objects");
        static readonly AccessTools.FieldRef<SpawnAnimationJump, TrailMaker2> trail = AccessTools.FieldRefAccess<SpawnAnimationJump, TrailMaker2>("m_TrailMaker");

        static void Prefix(SpawnAnimationManager __instance, BaseClass NewObject)
        {
            try
            {
                var d = anims(__instance);
                if ((object)NewObject == null || d == null || !d.TryGetValue(NewObject, out var a) || !(a is SpawnAnimationJump j)) return;
                var t = trail(j);
                if (t && TrailManager.Instance) TrailManager.Instance.StopTrail(t);
                trail(j) = null;
            }
            catch (Exception e) { Plugin.Log("jump trail: " + e.Message); }
        }
    }

    // The game turns the items shown on a machine or blueprint (and stackable items put on the ground) to a random angle
    // each time it lays them out. In single player that happens a few times (an item added, the builder's jump); on the
    // joiner it happened at every host update of the building, several times a second, so the materials on a blueprint
    // or a bench seemed to spin wildly. Here each one gets the same angle every time (picked from the building's or the
    // item's UID), and the game's random numbers are left as they were.
    [HarmonyPatch]
    static class P_JoinerSteadyAngles
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Converter), "UpdateIngredients");
            var f = AccessTools.DeclaredMethod(typeof(FolkSeedRehydrator), "UpdateIngredients");
            if (f != null) yield return f;
            yield return AccessTools.DeclaredMethod(typeof(Plot), nameof(Plot.AddObject));
        }

        static void Prefix(object __instance, object[] __args, out object __state)
        {
            __state = null;
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded) return;
            var who = __instance is Plot ? (__args.Length > 0 ? __args[0] as BaseClass : null) : __instance as BaseClass;
            if (!who) return;
            __state = UnityEngine.Random.state;
            UnityEngine.Random.InitState(who.m_UniqueID * 7919 + 17);
        }

        static void Finalizer(object __state)
        {
            if (__state is UnityEngine.Random.State st) UnityEngine.Random.state = st;
        }
    }

    // Particles (chips, dust, splashes) play at the game clock's speed, which is zero on the joiner: they hung in the air
    // or never showed. Play them at the host's speed.
    [HarmonyPatch(typeof(TimeManager), "UpdateParticles")]
    static class P_JoinerParticlesRun
    {
        static void Postfix(TimeManager __instance)
        {
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded || !ParticlesManager.Instance) return;
            ParticlesManager.Instance.SetPlaybackSpeed(Speed.HostPaused ? 0f : __instance.m_TimeScale);
        }
    }

    // ---------------- trees grow on the joiner ----------------
    // A tree grows by its own timer (sapling, then bigger at a quarter, half and three quarters of the way). The joiner's
    // clock is stopped and the host doesn't send the timer (it changes every frame), so a joiner saw a tree at the size
    // it had when it was last loaded until the host said it was grown. Here a growing tree's timer runs at the host's
    // speed, for the look only: it stops just short of the end (the host says when it is grown), and nothing else of the
    // tree runs on this clock (a falling tree makes its logs on the host).
    [HarmonyPatch(typeof(MyTree), "Update")]
    static class P_JoinerTreeGrows
    {
        static readonly AccessTools.FieldRef<MyTree, float> timer = AccessTools.FieldRefAccess<MyTree, float>("m_StateTimer");
        static readonly AccessTools.FieldRef<MyTree, float> growDelay = AccessTools.FieldRefAccess<MyTree, float>("m_GrowDelay");

        static void Prefix(MyTree __instance, out float __state)
        {
            __state = -1f;
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded) return;
            if (__instance.m_State != MyTree.State.Growing && __instance.m_State != MyTree.State.GrowingFruit) return;
            var tm = TimeManager.Instance;
            if (tm == null || tm.m_NormalTimeEnabled) return;
            Cap(__instance);   // (a timer loaded from the host right at the end must not finish it here either)
            __state = tm.m_NormalDelta;
            tm.m_NormalDelta = Speed.HostPaused ? 0f : Time.deltaTime * tm.m_TimeScale;
        }

        static void Finalizer(MyTree __instance, float __state)
        {
            if (__state < 0f) return;
            if (TimeManager.Instance != null) TimeManager.Instance.m_NormalDelta = __state;
            Cap(__instance);
        }

        static void Cap(MyTree t)
        {
            try
            {
                float end = t.m_State == MyTree.State.Growing ? growDelay(t)
                    : t.m_State == MyTree.State.GrowingFruit ? VariableManager.Instance.GetVariableAsFloat(t.m_TypeIdentifier, "GrowFruitDelay", CheckValid: false) : 0f;
                if (end > 0f && timer(t) > end * 0.98f) timer(t) = end * 0.98f;
            }
            catch { }
        }
    }

    // ---------------- nothing acts on the joiner ----------------
    // A farmer reloaded mid-action (a player adding to a bench, a bot picking berries) re-ran the game's start of that
    // action on the joiner's copy: the object took the item locally (berries piled up in a pot, extra items the host
    // never had) and was marked "doing an action" for good, as the end never comes on the joiner's stopped clock. A
    // bench marked that way refused the joiner's own clicks after they added one ingredient (the host and bots, on the
    // host's copy, were fine). The host does every action; here they do nothing, and no object stays "busy".
    [HarmonyPatch]
    static class P_JoinerNoLocalActions
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var m in typeof(Actionable).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                if (m.Name == "StartAction" || m.Name == "UseAction" || m.Name == "EndAction" || m.Name == "AbortAction") yield return m;
        }
        static int logged;
        static bool Prefix(Actionable __instance, MethodBase __originalMethod)
        {
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded) return true;
            __instance.m_DoingAction = false;
            if (logged++ < 5) Diag.Log("joiner: skipped a local " + __originalMethod.Name + " on " + __instance.m_TypeIdentifier + " " + __instance.m_UniqueID + " (the host does it)");
            return false;
        }
    }

    // Joiner: an object still marked from before (or by anything else) does not block the joiner's clicks.
    [HarmonyPatch(typeof(Actionable), nameof(Actionable.GetActionFromObjectSafe))]
    static class P_JoinerNotBusy
    {
        static void Prefix(Actionable __instance)
        {
            if (Coop.Role == Role.Client && __instance.m_DoingAction && Coop.I != null && Coop.I.ClientLoaded) __instance.m_DoingAction = false;
        }
    }

    // ---------------- machine effects on the joiner ----------------
    // A machine starting work makes its effects (the pot's spoon splash, sparks, steam) and removes them when it stops.
    // The joiner's copy of a machine that finished is put back to idle quietly (Sync.QuietIdle: the game's "finished"
    // code would count quests and drop its ingredients), so those effects were never removed and piled up with every
    // batch it made. The effects a machine makes as it starts are noted here and removed with it.
    public static class MachineFx
    {
        static readonly Stack<Converter> starting = new Stack<Converter>();
        static readonly Dictionary<Converter, List<MyParticles>> made = new Dictionary<Converter, List<MyParticles>>();
        static readonly Dictionary<Type, List<FieldInfo>> fieldsOf = new Dictionary<Type, List<FieldInfo>>();
        public static int Removed;

        public static void Push(Converter c) => starting.Push(c);
        public static void Pop() { if (starting.Count > 0) starting.Pop(); }
        public static void Note(MyParticles p)
        {
            if (starting.Count == 0 || !p) return;
            var c = starting.Peek();
            if (!made.TryGetValue(c, out var l)) made[c] = l = new List<MyParticles>();
            if (!l.Contains(p)) l.Add(p);
        }

        /// The machine stopped (or goes): its effects go, and it forgets them (the game's own removal would otherwise
        /// later remove a pooled effect another machine took).
        public static void Stop(Converter c)
        {
            if ((object)c == null || !made.TryGetValue(c, out var l)) return;
            made.Remove(c);
            try
            {
                foreach (var p in l) if (p && ParticlesManager.Instance) { ParticlesManager.Instance.DestroyParticles(p, true, true); Removed++; }
                if (!c) return;
                var t = c.GetType();
                if (!fieldsOf.TryGetValue(t, out var fs))
                {
                    fs = new List<FieldInfo>();
                    for (var tt = t; tt != null && tt != typeof(object); tt = tt.BaseType)
                        foreach (var f in tt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                            if (f.FieldType == typeof(MyParticles)) fs.Add(f);
                    fieldsOf[t] = fs;
                }
                foreach (var f in fs) { var v = f.GetValue(c) as MyParticles; if ((object)v != null && l.Contains(v)) f.SetValue(c, null); }
            }
            catch (Exception e) { Plugin.Log("machine effects: " + e.Message); }
        }

        /// Machines that went away without stopping.
        public static void Sweep()
        {
            if (made.Count == 0) return;
            var dead = new List<Converter>();
            foreach (var c in made.Keys) if (!c || c.m_State == Converter.State.Idle) dead.Add(c);
            foreach (var c in dead) Stop(c);
        }
    }

    [HarmonyPatch]
    static class P_JoinerMachineStart
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var t in typeof(Converter).Assembly.GetTypes())
            {
                if (!typeof(Converter).IsAssignableFrom(t)) continue;
                var m = t.GetMethod("StartConverting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                if (m != null && !m.IsAbstract) yield return m;
            }
        }
        static void Prefix(Converter __instance, out bool __state)
        {
            __state = Coop.Role == Role.Client;
            if (__state) MachineFx.Push(__instance);
        }
        static void Finalizer(bool __state) { if (__state) MachineFx.Pop(); }
    }

    [HarmonyPatch(typeof(ParticlesManager), nameof(ParticlesManager.CreateParticles))]
    static class P_JoinerMachineParticles
    {
        static void Postfix(MyParticles __result) { if (Coop.Role == Role.Client) MachineFx.Note(__result); }
    }

    // ---------------- scooters on the joiner ----------------
    // The game shows a player's scooter only while the player walks a path of its own (StartGoTo makes it, the end of the
    // walk removes it). Characters on the joiner move to the positions the host sends and never walk a path, so nobody
    // was ever on a scooter there. Each player with a movement upgrade gets one while it moves, placed as the game
    // places its own.
    public static class Scooters
    {
        class Ride { public FarmerPlayer Fp; public GameObject Model; public ObjectType Type; public PlaySound Sound; }
        static readonly Dictionary<int, Ride> rides = new Dictionary<int, Ride>();

        public static void Tick()
        {
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded || !Coop.InGame() || Coop.LeavingWorld() || CollectionManager.Instance == null)
            {
                if (rides.Count > 0) Clear();
                return;
            }
            var players = CollectionManager.Instance.GetPlayers();
            var seen = new HashSet<int>();
            if (players != null)
                foreach (var b in players)
                {
                    var fp = b ? b.GetComponent<FarmerPlayer>() : null;
                    if (!fp) continue;
                    seen.Add(fp.m_UniqueID);
                    var up = fp.m_FarmerUpgrades;
                    bool want = up && up.GetContainsUpgradePlayerMovement() && Sync.IsMovingOnClient(fp.m_UniqueID);
                    rides.TryGetValue(fp.m_UniqueID, out var r);
                    if (!want) { if (r != null) Off(fp.m_UniqueID); continue; }
                    var type = up.GetMovementUpgrade();
                    if (r != null && (r.Type != type || !r.Model)) { Off(fp.m_UniqueID); r = null; }
                    if (r == null)
                    {
                        var prefab = AssetManager.LoadPrefab(ObjectTypeList.Instance.GetModelNameFromIdentifier(type));
                        if (!prefab) continue;
                        r = new Ride { Fp = fp, Type = type, Model = InstantiationManager.MyInstantiate(prefab, fp.transform.position, Quaternion.identity, null) };
                        r.Model.name = "CoopScooter " + fp.m_UniqueID;
                        r.Sound = AudioManager.Instance.StartEvent("ScooterMove", fp, Remember: true);
                        rides[fp.m_UniqueID] = r;
                    }
                    else if (r.Fp != fp)
                    {
                        // the character was rebuilt by sync: the sound goes with the new copy
                        if (r.Sound != null) AudioManager.Instance.StopEvent(r.Sound);
                        r.Fp = fp; r.Sound = AudioManager.Instance.StartEvent("ScooterMove", fp, Remember: true);
                    }
                    var pos = fp.transform.position;
                    pos.y = fp.m_TileCoord.ToWorldPosition().y;
                    r.Model.transform.position = pos;
                    r.Model.transform.rotation = Quaternion.Euler(0f, -90f, 0f) * fp.transform.rotation;
                }
            foreach (var uid in new List<int>(rides.Keys)) if (!seen.Contains(uid)) Off(uid);
        }

        static void Off(int uid)
        {
            if (!rides.TryGetValue(uid, out var r)) return;
            rides.Remove(uid);
            try { if (r.Sound != null && AudioManager.Instance) AudioManager.Instance.StopEvent(r.Sound); } catch { }
            if (r.Model) UnityEngine.Object.Destroy(r.Model);
        }

        static void Clear() { foreach (var uid in new List<int>(rides.Keys)) Off(uid); }
    }

    // ---------------- the world's reactions to what the host's farmers do ----------------
    // A tree being chopped shakes and throws chips and leaves; that happens in the tree's own code on the host only (the
    // joiner sees the chopping animation of the player or bot, not the tree). The host notes each hit and sends it
    // ("fx": [uid, kind]); the joiner plays the same shake and particles.
    // Entries: [uid, kind, numbers...]. Kinds: "chop", "mallet", "bump" (a tree, uid = the tree); "dig" (uid = the farmer
    // digging, then mode, percent done, x, y, z of the spot) and "digend" (that farmer stopped digging); "ind" (uid = a
    // bot, then its status flags, missing tool type and state: BotFixes.cs, BotStatus).
    public static class Fx
    {
        static readonly List<JSONArray> q = new List<JSONArray>();
        public static int Played;

        /// Particles of a work stroke the joiner may be asked to play (Farmer.CreateParticles names, plus wood chips).
        public static readonly string[] StrokeParticles = { "Dig", "Hoe", "Pickaxe", "Splash", "SplashSmall", "CutGrass", "ChopChips", "BuildDust" };
        static int strokeFrame, strokesThisFrame;

        /// Host: a work stroke's particles (a hoe's dirt, a pickaxe's sparks...), at most a dozen a frame.
        public static void HostStroke(BaseClass b, string name, Vector3 at)
        {
            if (Coop.Role != Role.Host || !b) return;
            if (strokeFrame != Time.frameCount) { strokeFrame = Time.frameCount; strokesThisFrame = 0; }
            if (++strokesThisFrame > 12) return;
            HostRecord(b, "p:" + name, at.x, at.y, at.z);
        }

        public static void HostRecord(BaseClass b, string kind, params float[] args)
        {
            if (Coop.Role != Role.Host || !b || b.m_UniqueID <= 0) return;
            var e = new JSONArray(); e.Add(b.m_UniqueID); e.Add(kind);
            if (args != null) foreach (var a in args) e.Add(a);
            q.Add(e);
            if (q.Count > 256) q.RemoveAt(0);
        }

        public static JSONArray HostTake()
        {
            if (q.Count == 0) return null;
            var arr = new JSONArray();
            foreach (var e in q) arr.Add(e);
            q.Clear();
            return arr;
        }

        public static void ClientPlay(JSONArray arr)
        {
            foreach (JSONNode e in arr)
            {
                try
                {
                    string k = e[1];
                    if (k == "dig") { DigFx.Queue(e[0].AsInt, e[2].AsInt, e[3].AsFloat, new Vector3(e[4].AsFloat, e[5].AsFloat, e[6].AsFloat)); Played++; continue; }
                    if (k == "digend") { DigFx.Queue(e[0].AsInt, -1, 0f, Vector3.zero); continue; }
                    if (k == "ind") { BotStatus.ClientApply(e[0].AsInt, e[2].AsInt, e[3].AsInt, e[4].AsInt); continue; }
                    if (k == "jump")
                    {
                        JumpFx.Receive(e[0].AsInt, new Vector3(e[2].AsFloat, e[3].AsFloat, e[4].AsFloat), new Vector3(e[5].AsFloat, e[6].AsFloat, e[7].AsFloat), e[8].AsFloat, e[9].AsFloat);
                        continue;
                    }
                    if (k.StartsWith("p:"))
                    {
                        string pn = k.Substring(2);
                        if (Array.IndexOf(StrokeParticles, pn) < 0 || !ParticlesManager.Instance) continue;
                        if (pn == "BuildDust")
                        {
                            // a builder landing on a blueprint: the game's puff, the building's hop and its sound
                            ParticlesManager.Instance.CreateParticles("BuildDust", new Vector3(e[2].AsFloat, e[3].AsFloat, e[4].AsFloat), Quaternion.Euler(90f, 0f, 0f), true);
                            var bf = ObjectTypeList.Instance.GetObjectFromUniqueID(e[0].AsInt, false) as Farmer;
                            var cfb = bf && bf.m_EngagedObject ? bf.m_EngagedObject.GetComponent<ConverterFoundation>() : null;
                            if (cfb) { try { cfb.FarmerJump(); } catch (Exception ex) { Plugin.Log("build hop: " + ex.Message); } }
                            if (bf) { try { AudioManager.Instance.StartEvent("BuildingBlueprintJump", bf); } catch { } }
                            Played++;
                            continue;
                        }
                        var pp = ParticlesManager.Instance.CreateParticles(pn, new Vector3(e[2].AsFloat, e[3].AsFloat, e[4].AsFloat), Quaternion.Euler(-90f, 0f, 0f));
                        ParticlesManager.Instance.DestroyParticles(pp, true);
                        Played++;
                        continue;
                    }
                    if (k == "chops")
                    {
                        var ct = ObjectTypeList.Instance.GetObjectFromUniqueID(e[0].AsInt, false) as MyTree;
                        if (!ct) continue;
                        ct.Wake();   // a sleeping tree is drawn from its plot's merged mesh, which would not show it
                        try { ct.UpdateChops(e[2].AsFloat); } catch (Exception ex) { Plugin.Log("tree chops " + ct.m_UniqueID + ": " + ex.Message); }
                        Played++;
                        continue;
                    }
                    var t = ObjectTypeList.Instance.GetObjectFromUniqueID(e[0].AsInt, false) as MyTree;
                    if (!t) continue;
                    string kind = e[1];
                    t.m_WobbleTimer = 0.25f;   // MyTree.UpdateWobble shakes it (on the effect clock above)
                    t.Wake();
                    if (kind == "chop" || kind == "mallet")
                    {
                        var leaves = ParticlesManager.Instance.CreateParticles("ChopLeaves", t.transform.position + new Vector3(0f, 5f, 0f), Quaternion.Euler(90f, 0f, 0f));
                        ParticlesManager.Instance.DestroyParticles(leaves, true);
                    }
                    if (kind == "chop")
                    {
                        var chips = ParticlesManager.Instance.CreateParticles("ChopChips", t.transform.position + new Vector3(0f, 1f, 0f), Quaternion.identity);
                        ParticlesManager.Instance.DestroyParticles(chips, true);
                    }
                    Played++;
                }
                catch (Exception ex) { Plugin.Log("fx " + e.ToString() + ": " + ex.Message); }
            }
        }
    }

    // ---------------- things thrown, put in, taken out and popped out (the game's jumps) ----------------
    // A farmer putting something into a blueprint, machine or storage throws it from its hand in an arc with a white
    // trail; taking from a storage throws it back to the hand; machines, trees and crops pop out what they make. Those
    // jumps start in the game's work, which runs on the host only: on the joiner the item vanished from the hand and
    // showed up where it went (0.15.6: "the drop animation isn't there for joiners", next to a video of the game).
    // The host sends each jump ("jump": [uid, "jump", start x y z, end x y z, height, seconds]). The joiner flies a
    // copy of the item's look on the same arc, trail and timing (only its meshes: no game code runs, nothing in the
    // world changes), the real item hidden meanwhile. Effects are applied before the objects of the same message, so
    // the copy is taken while the item is still in the hand. An item the host just made (not here yet) is waited for
    // half a second. Only jumps in view are played.
    public static class JumpFx
    {
        class Flight
        {
            public GameObject Root; public TrailMaker2 Trail;
            public readonly List<Renderer> Hidden = new List<Renderer>();
            public BaseClass Obj; public int Uid;
            public Vector3 S, E; public float H, T, D, HoldUntil;
        }
        struct Waiting { public int Uid; public Vector3 S, E; public float H, D, Until; }
        static readonly List<Flight> flights = new List<Flight>();
        static readonly List<Waiting> waiting = new List<Waiting>();
        public const int MaxFlights = 60;
        public static int Played;   // stats/tests
        static int errors;

        static float R(float v) => Mathf.Round(v * 100f) / 100f;

        /// Host: a jump the game just started.
        public static void HostAdd(SpawnAnimation a)
        {
            if (Coop.Role != Role.Host || !(a is SpawnAnimationJump j)) return;
            var o = j.m_NewObject;
            if (!o || o.m_UniqueID <= 0 || o is Farmer) return;   // players and bots: their moves go as "mv"
            float d = j.m_Delay > 0.01f ? j.m_Delay : 0.2f;
            Fx.HostRecord(o, "jump", R(j.m_StartPosition.x), R(j.m_StartPosition.y), R(j.m_StartPosition.z),
                          R(j.m_EndPosition.x), R(j.m_EndPosition.y), R(j.m_EndPosition.z), R(j.m_JumpHeight), R(d));
        }

        static bool InView(Vector3 p)
        {
            var cam = CameraManager.m_ValidInstance && CameraManager.Instance ? CameraManager.Instance.m_Camera : null;
            if (!cam) return false;
            var v = cam.WorldToViewportPoint(p);
            return v.z > 0f && v.x > -0.2f && v.x < 1.2f && v.y > -0.2f && v.y < 1.2f;
        }

        /// Joiner: a jump from the host (called while the delta is applied, before its objects).
        public static void Receive(int uid, Vector3 s, Vector3 e, float h, float d)
        {
            if (Coop.Role != Role.Client || flights.Count >= MaxFlights || (!InView(s) && !InView(e))) return;
            var o = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
            if (o) { Start(o, s, e, h, d); return; }
            if (waiting.Count < MaxFlights) waiting.Add(new Waiting { Uid = uid, S = s, E = e, H = h, D = d, Until = Time.realtimeSinceStartup + 0.5f });
        }

        static void Start(BaseClass o, Vector3 s, Vector3 e, float h, float d)
        {
            if (o is Farmer) return;
            try
            {
                for (int i = flights.Count - 1; i >= 0; i--) if (flights[i].Uid == o.m_UniqueID) { End(flights[i]); flights.RemoveAt(i); }   // sent again: start over
                var f = new Flight { Obj = o, Uid = o.m_UniqueID, S = s, E = e, H = h, D = Mathf.Max(0.05f, d) };
                f.Root = new GameObject("CoopJump");
                f.Root.transform.position = o.transform.position;
                f.Root.transform.rotation = o.transform.rotation;
                foreach (var r in o.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    if (!mf || !mf.sharedMesh) continue;
                    var part = new GameObject("part");
                    part.layer = r.gameObject.layer;
                    part.transform.SetParent(f.Root.transform, false);
                    part.transform.position = r.transform.position;
                    part.transform.rotation = r.transform.rotation;
                    part.transform.localScale = r.transform.lossyScale;   // (the copy's root has no scale)
                    part.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    part.AddComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
                    r.enabled = false; f.Hidden.Add(r);
                }
                if (f.Hidden.Count == 0) { UnityEngine.Object.Destroy(f.Root); return; }   // nothing showing (inside a machine)
                f.Root.transform.position = s;
                if (TrailManager.Instance) f.Trail = TrailManager.Instance.StartTrail(f.Root.transform);
                flights.Add(f);
                Played++;
            }
            catch (Exception ex) { if (errors++ < 5) Plugin.Log("jump fx " + o.m_UniqueID + ": " + ex.Message); }
        }

        /// The real item is still in a hand the jump went away from: sync hasn't moved it yet.
        static bool LeftInHand(Flight f)
        {
            var o = f.Obj;
            if (!o || o.m_UniqueID != f.Uid || !o.transform.parent) return false;
            var holder = o.transform.parent.GetComponentInParent<Farmer>();
            return holder && (holder.transform.position - f.E).sqrMagnitude > Tile.m_Size * Tile.m_Size * 2.25f;
        }

        static void DropCopy(Flight f)
        {
            if (f.Trail && TrailManager.Instance) { try { TrailManager.Instance.StopTrail(f.Trail); } catch { } }
            f.Trail = null;
            if (f.Root) UnityEngine.Object.Destroy(f.Root);
            f.Root = null;
        }

        static void Show(Flight f) { foreach (var r in f.Hidden) if (r) r.enabled = true; f.Hidden.Clear(); }
        static void End(Flight f) { DropCopy(f); Show(f); }

        /// Every frame (Menu.cs).
        public static void Tick()
        {
            if (flights.Count == 0 && waiting.Count == 0) return;
            bool live = Coop.Role == Role.Client && Coop.I != null && Coop.I.ClientLoaded;
            if (!live) { foreach (var f in flights) End(f); flights.Clear(); waiting.Clear(); return; }
            float now = Time.realtimeSinceStartup;
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                var w = waiting[i];
                var o = ObjectTypeList.Instance.GetObjectFromUniqueID(w.Uid, false);
                if (o) { waiting.RemoveAt(i); Start(o, w.S, w.E, w.H, w.D); }
                else if (now > w.Until) waiting.RemoveAt(i);
            }
            var tm = TimeManager.Instance;
            float dt = tm == null || Speed.HostPaused ? 0f : Time.deltaTime * tm.m_TimeScale;
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                var f = flights[i];
                if (f.Root)
                {
                    // as SpawnAnimationJump.UpdatePosition: a straight line with a sine on top
                    float p = Mathf.Clamp01(f.T / f.D);
                    var pos = Vector3.Lerp(f.S, f.E, p);
                    pos.y += Mathf.Sin(p * Mathf.PI) * f.H;
                    f.Root.transform.position = pos;
                    f.T += dt;
                    if (f.T < f.D) continue;
                    DropCopy(f);   // landed
                    f.HoldUntil = now + 1f;
                }
                if (LeftInHand(f) && now < f.HoldUntil) continue;   // hidden until sync puts it where it went (a second at most)
                Show(f);
                flights.RemoveAt(i);
            }
        }
    }

    [HarmonyPatch(typeof(SpawnAnimationManager), nameof(SpawnAnimationManager.Add))]
    static class P_FxJumps { static void Postfix(SpawnAnimation NewAnimation) { if (Coop.Role == Role.Host) JumpFx.HostAdd(NewAnimation); } }

    // A pine loses a layer of leaves at each quarter of the chopping (TreePine.UpdateChops, called by the chopper's
    // strokes, which only run on the host): the joiner saw a whole tree until it fell.
    [HarmonyPatch(typeof(MyTree), nameof(MyTree.UpdateChops))]
    static class P_FxTreeChopProgress { static void Postfix(MyTree __instance, float Percent) { if (Coop.Role == Role.Host) Fx.HostRecord(__instance, "chops", Percent); } }

    // Each stroke of a hoe, pickaxe, scythe, fishing rod or net throws dirt, sparks, grass or water (Farmer.CreateParticles,
    // in the work states that only run on the host). The shovel's strokes already go as "dig" (DigFx).
    [HarmonyPatch(typeof(Farmer), nameof(Farmer.CreateParticles))]
    static class P_FxStrokeParticles
    {
        static void Postfix(Farmer __instance, Vector3 Position, string Name)
        {
            if (Coop.Role != Role.Host || !__instance || __instance.m_State == Farmer.State.Shovel) return;
            Fx.HostStroke(__instance, Name, Position);
        }
    }

    // Chopping a log, plank or pole throws wood chips at each stroke.
    [HarmonyPatch(typeof(FarmerStateChopping), nameof(FarmerStateChopping.DoAnimationAction))]
    static class P_FxWoodChips
    {
        static void Postfix(FarmerStateChopping __instance)
        {
            if (Coop.Role != Role.Host) return;
            var t = __instance.GetTargetObject();
            if (t && (t.m_TypeIdentifier == ObjectType.Log || t.m_TypeIdentifier == ObjectType.Plank || t.m_TypeIdentifier == ObjectType.Pole))
                Fx.HostStroke(t, "ChopChips", t.transform.position + new Vector3(0f, 1f, 0f));
        }
    }

    [HarmonyPatch(typeof(MyTree), "UseAxe")]
    static class P_FxTreeChop { static void Postfix(MyTree __instance) { Fx.HostRecord(__instance, "chop"); } }

    [HarmonyPatch(typeof(MyTree), "UseMallet")]
    static class P_FxTreeMallet { static void Postfix(MyTree __instance) { Fx.HostRecord(__instance, "mallet"); } }

    [HarmonyPatch(typeof(MyTree), nameof(MyTree.SendAction))]
    static class P_FxTreeBump { static void Postfix(MyTree __instance, ActionInfo Info) { if (Info != null && Info.m_Action == ActionType.Bump) Fx.HostRecord(__instance, "bump"); } }

    // ---------------- digging ----------------
    // A farmer digging on the host raises a piece of turf out of the grass, or grows a pile of soil out of a hole (or
    // shrinks the pile when filling one), a little more with each stroke, with dirt flying (FarmerStateShovel). Those
    // are its own temporary objects, so the joiner only saw the ground change at the end. The host sends each stroke.
    static class DigShovel
    {
        public static readonly AccessTools.FieldRef<FarmerStateBase, Farmer> Farmer = AccessTools.FieldRefAccess<FarmerStateBase, Farmer>("m_Farmer");
        public static readonly AccessTools.FieldRef<FarmerStateShovel, BaseClass> Hole = AccessTools.FieldRefAccess<FarmerStateShovel, BaseClass>("m_SoilHole");
        public static readonly AccessTools.FieldRef<FarmerStateShovel, BaseClass> Turf = AccessTools.FieldRefAccess<FarmerStateShovel, BaseClass>("m_Turf");
        public static readonly AccessTools.FieldRef<FarmerStateShovel, bool> Fill = AccessTools.FieldRefAccess<FarmerStateShovel, bool>("m_FillHole");
    }

    [HarmonyPatch(typeof(FarmerStateShovel), nameof(FarmerStateShovel.DoAnimationAction))]
    static class P_FxDigStroke
    {
        static void Postfix(FarmerStateShovel __instance)
        {
            if (Coop.Role != Role.Host) return;
            try
            {
                var f = DigShovel.Farmer(__instance);
                if (!f) return;
                int mode = DigShovel.Turf(__instance) ? 3 : DigShovel.Hole(__instance) ? (DigShovel.Fill(__instance) ? 2 : 1) : 0;
                var p = f.m_FinalPosition;
                Fx.HostRecord(f, "dig", mode, __instance.GetActionPercentDone(), p.x, p.y, p.z);
            }
            catch (Exception e) { Plugin.Log("fx dig: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(FarmerStateShovel), nameof(FarmerStateShovel.EndState))]
    static class P_FxDigEnd
    {
        static void Postfix(FarmerStateShovel __instance)
        {
            if (Coop.Role != Role.Host) return;
            var f = DigShovel.Farmer(__instance);
            if (f) Fx.HostRecord(f, "digend");
        }
    }

    /// Joiner: the dig strokes the host sent, shown with local objects like the host's own (not saved, so neither the
    /// sweep of local objects nor the digest touches them). Played from Sync.ClientFrame, outside the apply of a host
    /// batch (objects made during an apply would expect a UID from the host).
    public static class DigFx
    {
        struct Ev { public int Uid, Mode; public float Pct; public Vector3 Pos; }
        class D { public BaseClass Pile, Hole; public int Mode; public float Last; }
        static readonly List<Ev> queued = new List<Ev>();
        static readonly Dictionary<int, D> digs = new Dictionary<int, D>();
        static readonly List<int> stale = new List<int>();

        public static void Queue(int uid, int mode, float pct, Vector3 pos) { queued.Add(new Ev { Uid = uid, Mode = mode, Pct = pct, Pos = pos }); }

        public static void Tick()
        {
            if (queued.Count > 0)
            {
                foreach (var e in queued)
                {
                    try { if (e.Mode < 0) End(e.Uid); else Stroke(e); }
                    catch (Exception ex) { Plugin.Log("dig fx: " + ex.Message); }
                }
                queued.Clear();
            }
            if (digs.Count == 0) return;
            // a stroke that never got its end (the host lost it, or the digger left): tidy up after a while
            stale.Clear();
            foreach (var kv in digs) if (Time.realtimeSinceStartup - kv.Value.Last > 3f) stale.Add(kv.Key);
            foreach (var u in stale) End(u);
        }

        static void Stroke(Ev e)
        {
            var f = ObjectTypeList.Instance.GetObjectFromUniqueID(e.Uid, false) as Farmer;
            if (f) f.CreateParticles(e.Pos, "Dig");
            if (!digs.TryGetValue(e.Uid, out var d) || d.Mode != e.Mode) { End(e.Uid); d = new D { Mode = e.Mode }; digs[e.Uid] = d; }
            d.Last = Time.realtimeSinceStartup;
            float pct = Mathf.Clamp01(e.Pct);
            switch (e.Mode)
            {
                case 1:   // digging a hole in soil: the pile grows
                    if (!d.Pile) d.Pile = Local(ObjectType.SoilHolePile, e.Pos, Quaternion.identity);
                    if (d.Pile) d.Pile.transform.localScale = new Vector3(1f, Mathf.Max(pct, 0.01f), 1f);
                    break;
                case 2:   // filling a hole: its pile shrinks
                    if (!d.Hole)
                    {
                        var tile = TileManager.Instance.GetTile(new TileCoord(e.Pos));
                        var o = tile != null ? tile.m_AssociatedObject : null;
                        d.Hole = o && o.m_TypeIdentifier == ObjectType.SoilHolePile ? o : null;
                    }
                    if (d.Hole) d.Hole.transform.localScale = new Vector3(1f, Mathf.Max(1f - pct, 0.01f), 1f);
                    break;
                case 3:   // lifting turf: it rises out of the ground
                    if (!d.Pile) d.Pile = Local(ObjectType.TurfPile, e.Pos + new Vector3(0f, -0.4f, 0f), Quaternion.Euler(0f, -90f, 0f));
                    if (d.Pile) d.Pile.transform.position = e.Pos + new Vector3(0f, -0.4f + 0.4f * pct, 0f);
                    break;
            }
        }

        static BaseClass Local(ObjectType type, Vector3 pos, Quaternion rot)
        {
            var b = ObjectTypeList.Instance.CreateObjectFromIdentifier(type, pos, rot);
            var s = b ? b.GetComponent<Savable>() : null;
            if (s) s.SetIsSavable(false);
            return b;
        }

        static void End(int uid)
        {
            if (!digs.TryGetValue(uid, out var d)) return;
            digs.Remove(uid);
            try { if (d.Pile) d.Pile.StopUsing(); } catch (Exception e) { Plugin.Log("dig fx end: " + e.Message); }
            if (d.Hole) d.Hole.transform.localScale = Vector3.one;
        }
    }

    // ---------------- machines at work ----------------
    // A machine at work bounces, spins its parts or its ingredients and puffs particles (each machine's
    // UpdateConverting), timed by the same timer that counts its work to the end. On the joiner that timer stands at
    // zero (the host does the work), so machines stood still, squashed. While UpdateConverting runs, the joiner hands it a
    // timer and a frame time of its own, and puts the real ones back right after: the work itself never moves here (no
    // item is made on the joiner). Blueprints are left out (their UpdateConverting makes the builder jump).
    [HarmonyPatch]
    static class P_JoinerMachinesAnimate
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var t in AccessTools.GetTypesFromAssembly(typeof(Converter).Assembly))
            {
                if (t == null || t == typeof(Converter) || !typeof(Converter).IsAssignableFrom(t) || typeof(ConverterFoundation).IsAssignableFrom(t)) continue;
                var m = AccessTools.DeclaredMethod(t, "UpdateConverting", Type.EmptyTypes);
                if (m != null) yield return m;
            }
        }
        static void Prefix(Converter __instance, out MachineAnim.Saved __state) { MachineAnim.Begin(__instance, out __state); }
        static void Finalizer(Converter __instance, MachineAnim.Saved __state) { MachineAnim.End(__instance, __state); }
    }

    public static class MachineAnim
    {
        public struct Saved { public bool On; public float Timer, Delta; }
        class V { public float T; public int Frame = -1; public Vector3 Rest; }
        static readonly Dictionary<Converter, V> vis = new Dictionary<Converter, V>();
        static readonly AccessTools.FieldRef<Converter, float> stateTimer = AccessTools.FieldRefAccess<Converter, float>("m_StateTimer");
        static readonly AccessTools.FieldRef<Converter, float> convDelay = AccessTools.FieldRefAccess<Converter, float>("m_ConversionDelay");
        static readonly AccessTools.FieldRef<Converter, Animator> animator = AccessTools.FieldRefAccess<Converter, Animator>("m_Animator");

        public static void Begin(Converter c, out Saved s)
        {
            s = default(Saved);
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded || !c) return;
            var tm = TimeManager.Instance;
            if (tm == null || tm.m_NormalTimeEnabled) return;
            if (!vis.TryGetValue(c, out var v))
            {
                if (vis.Count > 256) Forget();
                v = new V { Rest = c.m_ModelRoot ? c.m_ModelRoot.transform.localScale : Vector3.one };
                vis[c] = v;
            }
            float dt = Speed.HostPaused ? 0f : Time.deltaTime * tm.m_TimeScale;
            if (v.Frame != Time.frameCount) { v.Frame = Time.frameCount; v.T += dt; }   // once a frame (overrides call their base too)
            float delay = convDelay(c);
            if (delay > 0f && v.T >= delay) v.T %= delay;   // animations that show progress start over
            s.On = true; s.Timer = stateTimer(c); s.Delta = tm.m_NormalDelta;
            stateTimer(c) = v.T; tm.m_NormalDelta = dt;
        }

        public static void End(Converter c, Saved s)
        {
            if (!s.On) return;
            if (c) stateTimer(c) = s.Timer;
            if (TimeManager.Instance != null) TimeManager.Instance.m_NormalDelta = s.Delta;
        }

        /// Joiner: the host's machine stopped working. Our copy goes back to Idle without the game's EndConverting
        /// (Sync.QuietIdle), which is what puts a machine back as it stood: do that part here.
        public static void Rest(Converter c)
        {
            if (!c || !vis.TryGetValue(c, out var v)) return;
            vis.Remove(c);
            try
            {
                if (c.m_ModelRoot) c.m_ModelRoot.transform.localScale = v.Rest;
                var a = animator(c);
                if (a) a.Play("Idle", -1, 0f);
            }
            catch (Exception e) { Plugin.Log("machine rest: " + e.Message); }
        }

        static void Forget()
        {
            var dead = new List<Converter>();
            foreach (var kv in vis) if (!kv.Key) dead.Add(kv.Key);
            foreach (var k in dead) vis.Remove(k);
        }
    }

    // ---------------- "Being programmed by NAME" in the game's own style ----------------
    // The label over a bot someone else is programming was a plain IMGUI box. Now it is the game's warning panel (the
    // one it shows for "can't do that"), kept above the bot. Locks.OnGUI still draws the old box if the panel can't be
    // made.
    public static class LockLabels
    {
        static readonly Dictionary<int, GameObject> shown = new Dictionary<int, GameObject>();
        static readonly List<int> gone = new List<int>();
        public static bool Fallback;

        static bool ShowNow()
        {
            var gsm = GameStateManager.Instance;
            if (gsm == null || Camera.main == null || !HudManager.Instance) return false;
            var st = gsm.GetActualState();
            return st == GameStateManager.State.Normal || st == GameStateManager.State.TeachWorker || st == GameStateManager.State.SelectWorker;
        }

        static BaseClass Bot(int uid) => ObjectTypeList.Instance != null ? ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) : null;

        public static void Tick()
        {
            bool show = Coop.Role != Role.Off && ShowNow();
            gone.Clear();
            foreach (var kv in shown) if (!show || !kv.Value || Locks.LockedByOther(kv.Key) == null || !Bot(kv.Key)) gone.Add(kv.Key);
            foreach (var u in gone) { if (shown[u]) UnityEngine.Object.Destroy(shown[u]); shown.Remove(u); }
            if (!show || Fallback) return;
            foreach (var kv in Locks.Table)
            {
                string who = Locks.LockedByOther(kv.Key);
                if (who == null) continue;
                var b = Bot(kv.Key);
                if (!b) continue;
                if (!shown.TryGetValue(kv.Key, out var go) || !go)
                {
                    // compact: the name under a small heading, at a bit over half the size of the game's warning panel
                    // (a whole sentence at full size covered half the screen)
                    string name = who.EndsWith(" (host)") ? who.Substring(0, who.Length - 7) : who;
                    go = Notify.MakePanel(name, 0f, "Being programmed by");
                    if (!go) { Fallback = true; return; }
                    go.name = "CoopLockLabel";
                    go.transform.localScale = Vector3.one * 0.6f;
                    go.transform.SetAsFirstSibling();   // under the game's menus
                    shown[kv.Key] = go;
                }
                Place(go, b);
            }
        }

        static void Place(GameObject go, BaseClass b)
        {
            var sp = Camera.main.WorldToScreenPoint(b.transform.position + Vector3.up * 4f);
            if (sp.z < 0f) { if (go.activeSelf) go.SetActive(false); return; }
            if (!go.activeSelf) go.SetActive(true);
            var root = go.transform.parent as RectTransform;
            var canvas = root ? root.GetComponentInParent<Canvas>() : null;
            var cam = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (root && RectTransformUtility.ScreenPointToLocalPointInRectangle(root, sp, cam, out var local))
                go.transform.localPosition = new Vector3(local.x, local.y, 0f);
        }

        /// A scene change destroys the HUD with our labels: forget them.
        public static void Clear() { foreach (var kv in shown) if (kv.Value) UnityEngine.Object.Destroy(kv.Value); shown.Clear(); }
    }

    // ---------------- building a blueprint ----------------
    // A blueprint being built makes the building hop and puffs dust on a timer of the game clock, but only while nobody
    // is engaged with it; when someone builds it by hand, the builder's own hops do (FarmerEngagedBuilding, a puff and
    // a hop each time the builder lands). On the joiner that clock stands at zero, which is inside the "puff now"
    // window: the blueprint puffed every frame (60 a second, a thick white disc on the ground, three times the game's),
    // and as our copy of the blueprint never knows who is building it on the host, it did that while someone built it
    // by hand too. Now the blueprint's own hop runs on the joiner's clock, the builder our copy shows engaged with it
    // counts as its engager (so its puffs are the builder's, as in the game), and the host sends each of the builder's
    // puffs (P_FxBuildHop below), played here with the building's hop and sound.
    static class Builders
    {
        static int frame = -1;
        static readonly Dictionary<Actionable, Farmer> by = new Dictionary<Actionable, Farmer>();
        public static Farmer Of(Actionable a)
        {
            if (frame != Time.frameCount)
            {
                frame = Time.frameCount; by.Clear();
                var cm = CollectionManager.Instance;
                if (cm != null)
                {
                    var pl = cm.GetPlayers();
                    if (pl != null) foreach (var b in pl) Add(b as Farmer);
                    var ws = cm.GetCollection("Worker");
                    if (ws != null) foreach (var kv in ws) Add(kv.Key as Farmer);
                }
            }
            return a && by.TryGetValue(a, out var f) ? f : null;
        }
        static void Add(Farmer f) { if (f && f.m_EngagedObject && !by.ContainsKey(f.m_EngagedObject)) by[f.m_EngagedObject] = f; }
    }

    [HarmonyPatch(typeof(ConverterFoundation), "UpdateConverting")]
    static class P_JoinerBlueprintBuild
    {
        struct S { public bool On, Swapped; public float Delta; public Actionable Engager; }
        static void Prefix(ConverterFoundation __instance, out S __state)
        {
            __state = default(S);
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded) return;
            var tm = TimeManager.Instance;
            if (tm == null || tm.m_NormalTimeEnabled) return;
            __state.On = true; __state.Delta = tm.m_NormalDelta;
            tm.m_NormalDelta = Speed.HostPaused ? 0f : Time.deltaTime * tm.m_TimeScale;
            if (!__instance.m_Engager)
            {
                var b = Builders.Of(__instance);
                if (b) { __state.Swapped = true; __state.Engager = __instance.m_Engager; __instance.m_Engager = b; }
            }
        }
        static void Finalizer(ConverterFoundation __instance, S __state)
        {
            if (!__state.On) return;
            if (TimeManager.Instance != null) TimeManager.Instance.m_NormalDelta = __state.Delta;
            if (__state.Swapped) __instance.m_Engager = __state.Engager;
        }
    }

    // Host: the builder's puffs (FarmerEngagedBuilding makes them) go to the joiners as work strokes.
    [HarmonyPatch(typeof(FarmerEngagedBuilding), nameof(FarmerEngagedBuilding.Update))]
    static class P_FxBuildHop
    {
        public static Farmer Current;
        static void Prefix(FarmerEngagedBuilding __instance) { Current = Coop.Role == Role.Host ? __instance.m_Farmer : null; }
        static void Finalizer() { Current = null; }
    }

    [HarmonyPatch(typeof(ParticlesManager), nameof(ParticlesManager.CreateParticles))]
    static class P_FxBuildDust
    {
        static void Postfix(string Name, Vector3 LocalPosition)
        {
            var f = P_FxBuildHop.Current;
            if (f && Name == "BuildDust") Fx.HostStroke(f, "BuildDust", LocalPosition);
        }
    }

    // ---------------- jumps whose item is gone ----------------
    // A jump (an item popping out and flying: a heart out of a folk, logs out of a tree, a bot's drop) is kept in the
    // game's list by its item. When our copy of the world removed that item mid-jump without the game's own clean-up
    // (rebuilt together with what held it, or a jump that came with the join save for an item the host had already
    // used), the jump stayed listed, and its end reached for the removed item: the game's red error box right after
    // joining (0.14.1), and the same jump failing again every frame. Such jumps are dropped before the list is played.
    [HarmonyPatch(typeof(SpawnAnimationManager), "Update")]
    static class P_SpawnDeadSkip
    {
        static readonly AccessTools.FieldRef<SpawnAnimationManager, Dictionary<BaseClass, SpawnAnimation>> objects =
            AccessTools.FieldRefAccess<SpawnAnimationManager, Dictionary<BaseClass, SpawnAnimation>>("m_Objects");
        static readonly List<BaseClass> dead = new List<BaseClass>();
        public static int Dropped;
        static int swallowed;

        static void Prefix(SpawnAnimationManager __instance)
        {
            if (Coop.Role == Role.Off) return;
            var d = objects(__instance);
            if (d == null || d.Count == 0) return;
            dead.Clear();
            foreach (var kv in d)
            {
                var o = kv.Value != null ? kv.Value.m_NewObject : null;
                if (!kv.Key || !o || o.m_UniqueID == -1) dead.Add(kv.Key);
            }
            if (dead.Count == 0) return;
            foreach (var k in dead) d.Remove(k);
            Dropped += dead.Count;
            if (Dropped <= 20) Plugin.Log("jumps: dropped " + dead.Count + " whose item was already removed (" + Dropped + " so far)");
        }

        // joiner: anything else a jump's end trips over is logged, not shown as the game's error box
        static Exception Finalizer(Exception __exception)
        {
            if (__exception == null || Coop.Role != Role.Client) return __exception;
            if (swallowed++ < 5) Plugin.Log("jumps: a jump's end failed here (" + __exception.GetType().Name + ": " + __exception.Message + ")");
            return null;
        }
    }

    // ---------------- the other players' names over their characters ----------------
    // Everyone looks alike from afar (hair and overalls help close up): each other player's name floats over their
    // character, in their hair colour, in the game's own bot-name text (font and outline). It keeps its size on screen
    // at any zoom, as the "Being programmed by" label does, so it can be read zoomed out (the game's own names shrink
    // with distance). The names come with the looks from the host. Player > ShowNames in the config turns them off.
    public static class NameTags
    {
        class Tag { public GameObject Go; public BaseText Text; public UnityEngine.UI.Image Arrow; public string Name; public Color Colour; }
        static readonly Dictionary<int, Tag> tags = new Dictionary<int, Tag>();
        static readonly List<int> gone = new List<int>();
        static readonly HashSet<int> seen = new HashSet<int>();
        static GameObject prefab;
        static bool failed;
        static int errors;
        static BepInEx.Configuration.ConfigEntry<bool> cfg;
        public static int Shown;   // diagnostics/tests

        static bool On()
        {
            if (cfg == null && Plugin.Instance != null)
                cfg = Plugin.Instance.Config.Bind("Player", "ShowNames", true, "Show the other players' names over their characters, in their hair colour");
            return cfg == null || cfg.Value;
        }

        public static void Tick()
        {
            try { TickInner(); }
            catch (Exception e) { if (errors++ < 5) Plugin.Log("name tags: " + e.Message); if (errors > 50) failed = true; }
        }

        static void TickInner()
        {
            seen.Clear();
            var hud = HudManager.Instance;
            bool show = Coop.Role != Role.Off && !failed && On() && Coop.InGame() && !Coop.LeavingWorld()
                        && hud && hud.m_WorkerNamesRootTransform && CameraManager.m_ValidInstance && CollectionManager.Instance != null;
            if (show)
            {
                int me = Coop.Role == Role.Host ? Sync.HostPlayerUID : Sync.MyPlayerUID;
                var players = CollectionManager.Instance.GetPlayers();
                if (players != null)
                    foreach (var b in players)
                    {
                        var fp = b as FarmerPlayer;
                        if (!fp || fp.m_UniqueID <= 0 || fp.m_UniqueID == me) continue;
                        string name = Hair.NameOf(fp.m_UniqueID);
                        if (string.IsNullOrEmpty(name)) continue;
                        if (!tags.TryGetValue(fp.m_UniqueID, out var t) || !t.Go)
                        {
                            t = Make();
                            if (t == null) break;
                            tags[fp.m_UniqueID] = t;
                        }
                        seen.Add(fp.m_UniqueID);
                        var c = Readable(Hair.HairColourOf(fp.m_UniqueID));
                        if (t.Name != name) { t.Name = name; t.Text.SetText(name); }
                        if (t.Colour != c) { t.Colour = c; t.Text.SetColour(c); }
                        Place(t, fp);
                    }
            }
            gone.Clear();
            foreach (var kv in tags) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var u in gone) { var t = tags[u]; if (t.Go) UnityEngine.Object.Destroy(t.Go); if (t.Arrow) UnityEngine.Object.Destroy(t.Arrow.gameObject); tags.Remove(u); }
            Shown = tags.Count;
        }

        /// The text of the game's bot name (WorkerArrow prefab), without its arrow.
        static Tag Make()
        {
            var root = HudManager.Instance.m_WorkerNamesRootTransform;
            if (!prefab) prefab = AssetManager.LoadPrefab("Prefabs/WorldObjects/Other/WorkerArrow");
            if (!prefab || !root) { failed = true; Plugin.Log("name tags: the game's bot-name text isn't here; no names over players"); return null; }
            var whole = UnityEngine.Object.Instantiate(prefab, root);
            var textT = whole.transform.Find("Text");
            var bt = textT ? textT.GetComponent<BaseText>() : null;
            if (!bt) { UnityEngine.Object.Destroy(whole); failed = true; Plugin.Log("name tags: the bot-name prefab has no text; no names over players"); return null; }
            textT.SetParent(root, false);
            // its arrow too, for players out of view while the player list is hovered
            var imgT = whole.transform.Find("Image");
            var img = imgT ? imgT.GetComponent<UnityEngine.UI.Image>() : null;
            if (img) { imgT.SetParent(root, false); imgT.gameObject.name = "CoopPlayerArrow"; imgT.gameObject.SetActive(false); img.raycastTarget = false; DressArrow(img); }
            UnityEngine.Object.Destroy(whole);   // the rest and its WorkerArrow (it has no bot)
            var go = textT.gameObject;
            go.name = "CoopPlayerName";
            go.SetActive(true);
            foreach (var g in go.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) g.raycastTarget = false;   // never in the way of a click
            return new Tag { Go = go, Text = bt, Arrow = img, Colour = new Color(0f, 0f, 0f, 0f) };
        }

        static void Show(GameObject g, Vector2 screen, float scale)
        {
            if (!g.activeSelf) g.SetActive(true);
            g.transform.localPosition = HudManager.Instance.ScreenToCanvas(new Vector3(screen.x, screen.y, 1f));
            if (g.transform.localScale.x != scale) g.transform.localScale = new Vector3(scale, scale, scale);
        }

        static void Place(Tag t, FarmerPlayer fp)
        {
            var cam = CameraManager.Instance.m_Camera;
            var world = fp.transform.position + Vector3.up * 4f;   // over the head (a bot's name sits at 3)
            var sp = cam.WorldToScreenPoint(world);
            bool hover = PlayerList.Hovered;
            float w = Screen.width, h = Screen.height, m = EdgeMargin;
            bool inView = sp.z > 0f && sp.x >= m && sp.x <= w - m && sp.y >= m && sp.y <= h - m;
            if (!fp.gameObject.activeInHierarchy || (!hover && sp.z <= 0f))
            {
                if (t.Go.activeSelf) t.Go.SetActive(false);
                if (t.Arrow && t.Arrow.gameObject.activeSelf) t.Arrow.gameObject.SetActive(false);
                return;
            }
            if (!hover || inView || !t.Arrow)
            {
                if (t.Arrow && t.Arrow.gameObject.activeSelf) t.Arrow.gameObject.SetActive(false);
                Show(t.Go, new Vector2(sp.x, sp.y), hover ? TagScale * 1.3f : TagScale);   // (a little bigger while the list is hovered)
                return;
            }
            // out of view while the player list is hovered: an arrow at the screen's edge pointing at them, their name inside it
            var c = new Vector2(w * 0.5f, h * 0.5f);
            var d = new Vector2(sp.x, sp.y) - c;
            if (sp.z < 0f) d = -d;   // (behind the camera: the screen point comes out mirrored)
            if (d.sqrMagnitude < 1f) d = Vector2.down;
            float k = Mathf.Min((w * 0.5f - m) / Mathf.Max(0.001f, Mathf.Abs(d.x)), (h * 0.5f - m) / Mathf.Max(0.001f, Mathf.Abs(d.y)));
            var edge = c + d * k;
            var dir = d.normalized;
            var arrow = t.Arrow.gameObject;
            Show(arrow, edge, TagScale);
            arrow.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg + 90f);   // (the game's arrow points down)
            if (t.Arrow.color != t.Colour) t.Arrow.color = t.Colour;
            Show(t.Go, edge - dir * 60f, TagScale);
        }
        public static float EdgeMargin = 70f;

        /// A screen point (from WorldToScreenPoint) well inside the screen.
        public static bool InView(Vector3 sp)
        {
            float m = EdgeMargin;
            return sp.z > 0f && sp.x >= m && sp.x <= Screen.width - m && sp.y >= m && sp.y <= Screen.height - m;
        }
        /// Where on the screen's edge an arrow to that point goes, and which way it points.
        public static void EdgeOf(Vector3 sp, out Vector2 edge, out Vector2 dir)
        {
            float w = Screen.width, h = Screen.height, m = EdgeMargin;
            var c = new Vector2(w * 0.5f, h * 0.5f);
            var d = new Vector2(sp.x, sp.y) - c;
            if (sp.z < 0f) d = -d;   // (behind the camera: the screen point comes out mirrored)
            if (d.sqrMagnitude < 1f) d = Vector2.down;
            float k = Mathf.Min((w * 0.5f - m) / Mathf.Max(0.001f, Mathf.Abs(d.x)), (h * 0.5f - m) / Mathf.Max(0.001f, Mathf.Abs(d.y)));
            edge = c + d * k;
            dir = d.normalized;
        }
        /// The rotation of the game's (downward) arrow that points it along dir.
        public static Quaternion ArrowTurn(Vector2 dir) => Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg + 90f);

        /// The text and arrow of the game's bot name (WorkerArrow prefab), under the bot-name layer of the HUD.
        public static bool MakeMarker(out GameObject textGo, out BaseText text, out UnityEngine.UI.Image arrow)
        {
            textGo = null; text = null; arrow = null;
            var root = HudManager.Instance ? HudManager.Instance.m_WorkerNamesRootTransform : null;
            if (!prefab) prefab = AssetManager.LoadPrefab("Prefabs/WorldObjects/Other/WorkerArrow");
            if (!prefab || !root) return false;
            var whole = UnityEngine.Object.Instantiate(prefab, root);
            var textT = whole.transform.Find("Text");
            var imgT = whole.transform.Find("Image");
            text = textT ? textT.GetComponent<BaseText>() : null;
            arrow = imgT ? imgT.GetComponent<UnityEngine.UI.Image>() : null;
            if (!text || !arrow) { UnityEngine.Object.Destroy(whole); text = null; arrow = null; return false; }
            textT.SetParent(root, false); imgT.SetParent(root, false);
            UnityEngine.Object.Destroy(whole);
            textGo = textT.gameObject; textGo.SetActive(true); imgT.gameObject.SetActive(true);
            foreach (var g in textGo.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) g.raycastTarget = false;
            arrow.raycastTarget = false;
            DressArrow(arrow);
            return true;
        }

        /// The bot "arrow" image is really the plate behind a bot's name (the game colours it with the bot's group): it
        /// showed as a plain rectangle. The game's down arrow (the bot list's sort button), at a small size.
        public static void DressArrow(UnityEngine.UI.Image img)
        {
            if (!img) return;
            try
            {
                var sp = AssetManager.LoadSprite("Textures/Hud/Tabs/SortDownArrow");
                if (!sp && arrowLogged++ == 0) Plugin.Log("arrow picture: Textures/Hud/Tabs/SortDownArrow not found");
                if (sp) img.sprite = sp;
                img.preserveAspect = true;
                var rt = img.rectTransform;
                float aspect = sp && sp.rect.width > 0f ? sp.rect.height / sp.rect.width : 1f;
                rt.sizeDelta = new Vector2(ArrowWidth, ArrowWidth * aspect);
            }
            catch (Exception e) { Plugin.Log("arrow picture: " + e.Message); }
        }
        public static float ArrowWidth = 34f;
        static int arrowLogged;
        public static void Put(GameObject g, Vector2 screen, float scale) => Show(g, screen, scale);
        public static Color ReadableColour(Color32 c) => Readable(c);
        /// The size on screen: what the game's bot names have at a middle zoom.
        public static float TagScale = 1f;

        /// The hair colour, lifted a little when it is too dark to read (the brown).
        static Color Readable(Color32 c32)
        {
            Color c = c32;
            float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
            if (lum < 0.3f) c = Color.Lerp(c, Color.white, 0.35f);
            c.a = 1f;
            return c;
        }
    }

    // ---------------- a bot someone else is programming is locked in the bot list too ----------------
    // Picking it in the bot list (tracker) selected it and opened its program for changes; the editor's buttons below
    // and the host refuse the changes, but the bot list let you start. Now it says who is programming it instead.
    [HarmonyPatch(typeof(WorkerInfoPanel), nameof(WorkerInfoPanel.OnClick))]
    static class P_LockTracker
    {
        static bool Prefix(WorkerInfoPanel __instance, bool Release)
        {
            var w = __instance.m_Worker;
            string who = w ? Locks.LockedByOther(w.m_UniqueID) : null;
            if (who == null) return true;
            if (!Release)
            {
                Menu.Toast(who + " is programming this bot");
                AudioManager.Instance.StartEvent("PlayerActionFail");
            }
            return false;
        }
    }
}
