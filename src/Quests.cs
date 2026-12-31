// AutonautsCoop - Quests.cs - milestones (quests, research, academy certificates) are the host's, and everyone sees them
// Version 0.14.0 - 2026-12-27 - Created with Claude
//
// The game counts quest events in whichever game the thing happens in. The host runs the world (its own player, the
// joiners' characters, every bot), so it already counted those. But a joiner's own screens (teaching a bot: record,
// play, stop, repeat; editing a search area; the bot and sign tabs; groups; the autopedia; the camera...) ran only on
// the joiner, where they moved the joiner's own copy of the quests and never the host's. And the host's progress never
// reached the joiner: its quest list stayed as it was at join, no milestone ceremony played there and nothing new
// unlocked in its build menu.
//
// Now the joiner's QuestManager never counts anything by itself:
//  - events from the joiner's own screens go to the host, a few times a second, and the host counts them as its own;
//  - the host sends each joiner the quests that changed (twice a second; everything once after a join); the joiner
//    loads them, and a quest the host completed is completed on the joiner too, with its ceremony and its unlocks.
// Ceremonies wait on the game clock, which stays at zero on the joiner: they run on real time there
// (P_JoinerCeremonyClock), otherwise a queued ceremony waited for good.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SimpleJSON;
using UnityEngine;

namespace AutonautsCoop
{
    public static class Quests
    {
        /// Events only a player's own screens make. The host never makes these for a joiner (its requests go through
        /// other game calls), so counting the joiner's copy adds nothing twice. Everything else the host counts itself.
        static readonly HashSet<QuestEvent.Type> FromScreens = new HashSet<QuestEvent.Type>
        {
            // teaching bots
            QuestEvent.Type.BotTeach, QuestEvent.Type.ClickRecord, QuestEvent.Type.ClickPlay, QuestEvent.Type.ClickStop,
            QuestEvent.Type.ClickRepeat, QuestEvent.Type.ClickClear, QuestEvent.Type.EditBotName,
            QuestEvent.Type.EditSearchArea, QuestEvent.Type.EndEditSearchArea, QuestEvent.Type.UseMaxArea,
            QuestEvent.Type.UseObjectArea, QuestEvent.Type.ObjectAreaSelect, QuestEvent.Type.EditAreaDisableLinked,
            QuestEvent.Type.UntilBuildingEmptyChosen, QuestEvent.Type.UntilBuildingFullChosen,
            QuestEvent.Type.UntilBuildingNotEmptyChosen, QuestEvent.Type.UntilBuildingNotFullChosen,
            QuestEvent.Type.UntilHandsEmptyChosen, QuestEvent.Type.UntilHandsFullChosen,
            // bots, signs, groups, databases
            QuestEvent.Type.SelectBot, QuestEvent.Type.SelectBotList, QuestEvent.Type.OpenBotTab, QuestEvent.Type.OpenSignTab,
            QuestEvent.Type.SelectSign, QuestEvent.Type.CloseBrain, QuestEvent.Type.UseWhistle,
            QuestEvent.Type.AddBotToTeam, QuestEvent.Type.CreateTeam, QuestEvent.Type.Group3Bots, QuestEvent.Type.EditTeamName,
            QuestEvent.Type.DatabaseSeen,
            // building, machines, autopedia
            QuestEvent.Type.SelectBlueprint, QuestEvent.Type.EditMode, QuestEvent.Type.EndEditMode,
            QuestEvent.Type.EngageConverter, QuestEvent.Type.ConverterSelectObject,
            QuestEvent.Type.SelectAutopedia, QuestEvent.Type.SelectAutopediaFood, QuestEvent.Type.SelectAutopediaObjectType,
            QuestEvent.Type.SelectAutopediaObjects, QuestEvent.Type.SelectAutopediaRecipeType, QuestEvent.Type.AltHover,
            // camera
            QuestEvent.Type.MoveCamera, QuestEvent.Type.RotateCamera, QuestEvent.Type.ZoomCamera,
            QuestEvent.Type.RecentreCamera, QuestEvent.Type.RotateResetCamera,
        };
        static readonly HashSet<QuestEvent.Type> Camera = new HashSet<QuestEvent.Type>
        {
            QuestEvent.Type.MoveCamera, QuestEvent.Type.RotateCamera, QuestEvent.Type.ZoomCamera,
            QuestEvent.Type.RecentreCamera, QuestEvent.Type.RotateResetCamera, QuestEvent.Type.AltHover,
        };

        /// Joiner: loading the host's quests (the game's own counting inside stays off then as well).
        internal static bool Applying;
        public static int EventsSent, EventsCounted, QuestsApplied, CompletedHere;   // stats/tests

        static readonly MethodInfo questCompleted = AccessTools.Method(typeof(QuestManager), "QuestCompleted");
        static readonly MethodInfo doUnlocked = AccessTools.Method(typeof(QuestManager), "DoUnlocked");

        public static void Tick()
        {
            if (Coop.Role == Role.Host) HostTick();
            else if (Coop.Role == Role.Client) ClientTick();
            else { pending.Clear(); waiting.Clear(); sentSig.Clear(); hadFull.Clear(); lastQm = null; }
        }

        // ---------------- joiner: its screens' events go to the host ----------------

        static readonly Dictionary<string, int> pending = new Dictionary<string, int>();   // event key -> amount
        static float nextFlush;

        /// The joiner's game counted an event (QuestManager.AddEvent). Keep the ones its screens make for the host.
        public static void Forward(QuestEvent.Type t, bool bot, object extra, BaseClass parent, int amount)
        {
            if (!FromScreens.Contains(t) || Coop.I == null || !Coop.I.ClientLoaded || amount <= 0) return;
            if (!PackExtra(extra, out string kind, out int x)) return;
            string p = "";
            if (parent && parent.m_UniqueID > 0) p = parent.m_UniqueID == Sync.MyPlayerUID ? "me" : parent.m_UniqueID.ToString();
            string key = (int)t + "|" + (bot ? 1 : 0) + "|" + kind + "|" + x + "|" + p;
            pending.TryGetValue(key, out int had);
            pending[key] = had + amount;
        }

        static void Flush()
        {
            float now = Time.realtimeSinceStartup;
            if (pending.Count == 0 || now < nextFlush || Coop.I?.Client?.Host == null) return;
            nextFlush = now + 0.3f;
            var arr = new JSONArray();
            var names = new List<string>();
            foreach (var kv in pending)
            {
                var f = kv.Key.Split('|');
                var e = new JSONArray();
                e.Add(int.Parse(f[0])); e.Add(int.Parse(f[1])); e.Add(f[2]); e.Add(int.Parse(f[3])); e.Add(f[4]); e.Add(kv.Value);
                arr.Add(e);
                var t = (QuestEvent.Type)int.Parse(f[0]);
                if (!Camera.Contains(t)) names.Add(t + (kv.Value > 1 ? " x" + kv.Value : ""));
                EventsSent += kv.Value;
            }
            pending.Clear();
            var n = new JSONObject(); n["a"] = "qev"; n["e"] = arr;
            Coop.I.Client.Host.Send(Msg.Input, n.ToString());
            if (names.Count > 0) Diag.Log("milestone events to the host: " + string.Join(", ", names.ToArray()));
        }

        /// ExtraData is an enum or an int (what QuestEvent.DoesTypeMatch casts it to); send its kind and value.
        static bool PackExtra(object extra, out string kind, out int x)
        {
            kind = "n"; x = 0;
            switch (extra)
            {
                case null: return true;
                case ObjectType o: kind = "o"; x = (int)o; return true;
                case Quest.ID q: kind = "q"; x = (int)q; return true;
                case Tile.TileType tt: kind = "t"; x = (int)tt; return true;
                case TutorialBotType.Type bt: kind = "b"; x = (int)bt; return true;
                case int i: kind = "i"; x = i; return true;
            }
            if (!unknownLogged) { unknownLogged = true; Plugin.Log("milestone event with extra data of type " + extra.GetType().Name + " not sent"); }
            return false;
        }
        static bool unknownLogged;

        static object UnpackExtra(string kind, int x)
        {
            switch (kind)
            {
                case "o": return (ObjectType)x;
                case "q": return (Quest.ID)x;
                case "t": return (Tile.TileType)x;
                case "b": return (TutorialBotType.Type)x;
                case "i": return x;
                default: return null;
            }
        }

        // ---------------- host: count a joiner's events ----------------

        public static void HostEvents(JSONNode n, Peer from)
        {
            var qm = QuestManager.Instance;
            if (!qm || n["e"] == null) return;
            Sync.PeerPlayers.TryGetValue(from, out int me);
            var names = new List<string>();
            foreach (JSONNode e in n["e"].AsArray)
            {
                var t = (QuestEvent.Type)e[0].AsInt;
                if (!FromScreens.Contains(t)) continue;   // only what a joiner's screens make
                string ps = e[4];
                BaseClass parent = null;
                if (ps == "me") { if (me > 0) parent = ObjectTypeList.Instance.GetObjectFromUniqueID(me, false); }
                else if (int.TryParse(ps, out int pu) && pu > 0) parent = ObjectTypeList.Instance.GetObjectFromUniqueID(pu, false);
                int amount = Mathf.Clamp(e[5].AsInt, 1, 10000);
                try { qm.AddEvent(t, e[1].AsInt != 0, UnpackExtra(e[2], e[3].AsInt), parent, amount); EventsCounted += amount; }
                catch (Exception ex) { Plugin.Log("milestone event " + t + " from " + from.Name + ": " + ex.Message); }
                if (!Camera.Contains(t)) names.Add(t + (amount > 1 ? " x" + amount : ""));
            }
            if (names.Count > 0) Diag.Log("milestone events from " + from.Name + ": " + string.Join(", ", names.ToArray()));
        }

        // ---------------- host: send the quests that changed ----------------

        static readonly Dictionary<int, int> sentSig = new Dictionary<int, int>();   // quest -> what it was when last sent
        static readonly HashSet<Peer> hadFull = new HashSet<Peer>();
        static QuestManager lastQm;
        static float nextSend;

        static int Sig(Quest q, bool done)
        {
            unchecked
            {
                int h = (q.m_Active ? 1 : 0) | (q.m_Started ? 2 : 0) | (q.m_Complete ? 4 : 0) | (done ? 8 : 0);
                foreach (var e in q.m_EventsRequired) h = h * 31 + e.m_Progress;
                return h;
            }
        }

        static bool Worth(Quest q, bool done)
        {
            if (done || q.m_Started || q.m_Active || q.m_Complete) return true;
            foreach (var e in q.m_EventsRequired) if (e.m_Progress != 0) return true;
            return false;
        }

        static JSONNode Node(Quest q, bool done)
        {
            var n = new JSONObject();
            q.Save(n);
            if (done) n["c"] = 1;
            return n;
        }

        static void HostTick()
        {
            if (!Coop.InGame() || Coop.LeavingWorld()) return;
            var qm = QuestManager.Instance;
            if (!qm || qm.m_Data == null || qm.m_Data.m_QuestData == null) return;
            if (qm != lastQm) { lastQm = qm; sentSig.Clear(); hadFull.Clear(); }   // another world
            float now = Time.realtimeSinceStartup;
            if (now < nextSend) return;
            nextSend = now + 0.5f;

            hadFull.RemoveWhere(p => !p.Alive || !Sync.PeerPlayers.ContainsKey(p));
            List<Peer> fresh = null, others = null;
            foreach (var p in Sync.PeerPlayers.Keys)
            {
                if (!p.Alive) continue;
                // getting a snapshot: it holds the quests as they were; everything again once it's through
                if (p.Hold) { hadFull.Remove(p); continue; }
                if (hadFull.Contains(p)) (others ??= new List<Peer>()).Add(p);
                else (fresh ??= new List<Peer>()).Add(p);
            }
            bool first = sentSig.Count == 0;
            JSONArray changed = null, all = null;
            foreach (var q in qm.m_Data.m_QuestData)
            {
                if (q == null) continue;
                bool done = qm.m_CompletedQuests.ContainsKey(q.m_ID);
                int sig = Sig(q, done);
                bool ch = !sentSig.TryGetValue((int)q.m_ID, out int had) || had != sig;
                if (ch) sentSig[(int)q.m_ID] = sig;
                if (first) ch = false;   // the baseline: joiners get everything below
                bool full = fresh != null && Worth(q, done);
                if (!ch && !full) continue;
                var node = Node(q, done);
                if (ch) (changed ??= new JSONArray()).Add(node);
                if (full) (all ??= new JSONArray()).Add(node);
            }
            if (fresh != null)
            {
                var o = new JSONObject(); o["quests"] = all ?? new JSONArray();
                string text = o.ToString();
                foreach (var p in fresh) { p.Send(Msg.Info, text); hadFull.Add(p); }
                Plugin.Log("milestones: sent " + (all != null ? all.Count : 0) + " quests to " + fresh.Count + " joiner(s)");
            }
            if (changed != null && others != null)
            {
                var o = new JSONObject(); o["quests"] = changed;
                string text = o.ToString();
                foreach (var p in others) p.Send(Msg.Info, text);
            }
        }

        // ---------------- joiner: load what the host sent ----------------

        static readonly Dictionary<string, JSONNode> waiting = new Dictionary<string, JSONNode>();   // by quest name

        public static void ClientReceive(JSONArray a)
        {
            foreach (JSONNode e in a) { string name = e["Name"]; if (!string.IsNullOrEmpty(name)) waiting[name] = e; }
        }

        /// A world snapshot is coming: it holds the quests as they are, newer than anything that came before it.
        public static void ClientSnapshot() { waiting.Clear(); pending.Clear(); }

        static void ClientTick()
        {
            if (Coop.I == null || !Coop.I.ClientLoaded || !Coop.InGame() || Coop.LeavingWorld()) return;
            Flush();
            if (waiting.Count == 0) return;
            var qm = QuestManager.Instance;
            if (!qm || qm.m_Data == null || qm.m_CompletedQuests == null) return;
            var list = new List<JSONNode>(waiting.Values);
            waiting.Clear();
            Apply(qm, list);
        }

        static void Apply(QuestManager qm, List<JSONNode> list)
        {
            var data = qm.m_Data;
            var finish = new List<Quest>();
            var names = new List<string>();
            bool listsChanged = false;   // a quest started or finished: the tab's lists, not just its numbers
            Applying = true;
            try
            {
                foreach (var e in list)
                {
                    try
                    {
                        var id = data.GetQuestIDFromName((string)e["Name"]);
                        if (id == Quest.ID.Total) continue;
                        var q = data.GetQuest(id);
                        if (q == null || qm.m_CompletedQuests.ContainsKey(id)) continue;   // done here already
                        bool hostDone = e["c"].AsInt == 1;
                        bool wasComplete = q.m_Complete, seen = q.m_Seen, pinned = q.m_Pinned;
                        // started on the host: start it here the game's way first (new research icon and so on)
                        if (!q.m_Started && e["Started"].AsBool && !hostDone) { qm.AddQuest(id); listsChanged = true; }
                        q.Load(e);
                        q.m_Seen = seen; q.m_Pinned = pinned;   // what this player has looked at and pinned is theirs
                        if (hostDone) finish.Add(q);
                        else if (!wasComplete && q.m_Complete) { doUnlocked.Invoke(qm, new object[] { q, true }); listsChanged = true; }   // awarded without a ceremony
                        QuestsApplied++;
                    }
                    catch (Exception ex) { Plugin.Log("milestone " + (string)e["Name"] + ": " + ex.Message); }
                }
                foreach (var q in finish)
                {
                    if (qm.m_CompletedQuests.ContainsKey(q.m_ID)) continue;   // finished by one before it
                    try
                    {
                        // The ceremony lists only what is still locked here. The host's unlock list (WorldState
                        // "Locked") can arrive first and open it already: lock it again, the game opens it right after.
                        foreach (var t in q.m_BuildingsUnlocked) if (!qm.m_BuildingsLocked.ContainsKey(t)) qm.LockObject(t);
                        foreach (var t in q.m_ObjectsUnlocked) if (!qm.m_ObjectsLocked.ContainsKey(t)) qm.LockObject(t);
                        questCompleted.Invoke(qm, new object[] { q, true });   // ceremony, unlocks, the quests it opens
                        CompletedHere++; listsChanged = true;
                        names.Add(data.GetQuestNameFromID(q.m_ID));
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log("milestone " + q.m_ID + " complete: " + (ex.InnerException ?? ex).Message);
                        try { doUnlocked.Invoke(qm, new object[] { q, false }); } catch { }   // never leave it locked again
                    }
                }
                foreach (var q in data.m_QuestData) if (q != null) try { q.UpdateEventsCompletable(); } catch { }
            }
            finally { Applying = false; }
            try { if (TabQuests.Instance) { if (listsChanged) TabQuests.Instance.UpdateLists(); TabQuests.Instance.UpdateAll(); } }
            catch (Exception ex) { Plugin.Log("milestones tab: " + ex.Message); }
            if (names.Count > 0) Plugin.Log("milestones completed by the host: " + string.Join(", ", names.ToArray()));
        }
    }

    /// The joiner's game never counts quest events itself (the host does, and sends the result); the ones its own
    /// screens make are forwarded to the host.
    [HarmonyPatch(typeof(QuestManager), nameof(QuestManager.AddEvent))]
    static class P_JoinerQuestEvents
    {
        static bool Prefix(QuestEvent.Type NewEvent, bool Bot, object ExtraData, BaseClass ParentObject, int Amount)
        {
            if (Coop.Role != Role.Client) return true;
            if (!Quests.Applying)
            {
                try { Quests.Forward(NewEvent, Bot, ExtraData, ParentObject, Amount); }
                catch (Exception e) { Plugin.Log("milestone event " + NewEvent + ": " + e.Message); }
            }
            return false;
        }
    }

    /// Ceremonies (a milestone's "complete" screen and the rest) wait and animate on the game clock, which stays at
    /// zero on the joiner: the queue never started one, and one started by hand would freeze. Real time there.
    [HarmonyPatch]
    static class P_JoinerCeremonyClock
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            var list = new List<MethodBase>();
            void Add(Type t, string name) { var m = AccessTools.DeclaredMethod(t, name); if (m != null) list.Add(m); else Plugin.Log("ceremony clock: no " + t.Name + "." + name); }
            Add(typeof(CeremonyManager), "Update");
            foreach (var t in new[] {
                typeof(CeremonyCertificateEnded), typeof(CeremonyFirstResearch), typeof(CeremonyFolkLevelUp), typeof(CeremonyGameComplete),
                typeof(CeremonyGenericSpeechesWithTitle), typeof(CeremonyGo), typeof(CeremonyOffworldMissionComplete), typeof(CeremonyQuestEnded),
                typeof(CeremonyRevealCertificate), typeof(CeremonySettlementComplete), typeof(CeremonySettlementGenericTitle),
                typeof(CeremonySettlementIndustryComplete), typeof(CeremonySettlementStart), typeof(CeremonySettlementTierComplete),
                typeof(CeremonySettlementTierStart), typeof(CeremonySettlementTutorialComplete) })
                Add(t, "Update");
            Add(typeof(CeremonyGameComplete), "UpdateRotation");
            Add(typeof(CeremonySettlementComplete), "UpdateRotate");
            Add(typeof(CeremonySettlementTierComplete), "UpdateRotate");
            // the speech box a ceremony talks in types its text out on the game clock: on the joiner it stayed empty
            // (0.15.0: "an unlock shows the bar with no text")
            Add(typeof(TutorialDialog), "Update");
            return list;
        }

        static void Prefix(out float __state)
        {
            __state = -1f;
            if (Coop.Role != Role.Client || Coop.I == null || !Coop.I.ClientLoaded) return;
            var tm = TimeManager.Instance;
            if (tm == null || tm.m_NormalTimeEnabled) return;
            __state = tm.m_NormalDelta;
            tm.m_NormalDelta = Time.deltaTime;   // a ceremony runs at its own pace, whatever the game speed
        }

        static void Finalizer(float __state)
        {
            if (__state >= 0f && TimeManager.Instance != null) TimeManager.Instance.m_NormalDelta = __state;
        }
    }
}
