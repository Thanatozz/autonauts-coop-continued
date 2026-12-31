// AutonautsCoop - Sync.cs - world replication (host -> clients) and remote input (clients -> host)
// Version 0.1.0 - 2026-10-20 - Created with Claude
//
// Host: scans every savable object a few times a second, sends the ones whose save JSON changed
// ("up"), the UIDs that vanished ("rm"), transforms of things that moved ("mv"), tile type changes
// ("tl") and plots that were uncovered ("pv").
// Client: simulation frozen (normal time off). Applies the batches. Existing objects are updated in
// place with Savable.Load; if a re-save doesn't match what the host sent, the object is recreated.
using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using SimpleJSON;
using UnityEngine;

namespace AutonautsCoop
{
    public static class Sync
    {
        // ---------------- shared ----------------
        public static int HostPlayerUID = -1;       // host: the host's own FarmerPlayer
        public static int MyPlayerUID = -1;         // client: my FarmerPlayer (spawned by host)
        public static readonly Dictionary<Peer, int> PeerPlayers = new Dictionary<Peer, int>();
        public static bool Applying;                // client: true while applying host data

        // stats (for logs and tests)
        public static int StatInPlace, StatRecreated, StatCreated, StatRemoved, StatBatches;
        public static readonly Dictionary<string, int> RecreatedByType = new Dictionary<string, int>();

        public static Dictionary<BaseClass, int> Savables()
        {
            return CollectionManager.Instance.GetCollection("Savable");
        }

        /// True while the mod itself saves an object (change detection runs every few frames on the host).
        public static bool ModSaving;

        public static string SaveObject(BaseClass b, out string saveName)
        {
            var n = new JSONObject();
            saveName = ObjectTypeList.Instance.GetSaveNameFromIdentifier(b.m_TypeIdentifier);
            n["ID"] = saveName;
            ModSaving = true;   // a few game Save methods change state (AnimalBee): see P_BeeKeepFlower
            try { b.GetComponent<Savable>().Save(n); }
            finally { ModSaving = false; }
            return n.ToString();
        }

        // Fields that tick every frame on the host (state timers) or that Load resets (animal AI state).
        // They are left out of change detection and verification; the client sim is frozen anyway.
        static readonly System.Text.RegularExpressions.Regex VolatileAll = new System.Text.RegularExpressions.Regex(",\"STT\":-?[0-9.eE+-]+");
        static readonly System.Text.RegularExpressions.Regex VolatileAnimal = new System.Text.RegularExpressions.Regex(",\"(S|ST)\":-?[0-9.eE+-]+");
        static readonly System.Text.RegularExpressions.Regex Rotation = new System.Text.RegularExpressions.Regex(",\"Rotation\":-?[0-9]+");
        static bool IsPath(ObjectType t) => t == ObjectType.SandPath || t == ObjectType.StonePath || t == ObjectType.RoadCrude || t == ObjectType.RoadGood;
        // A held item's own tile (inside its holder's save) lags behind the holder on one side or the other; and a
        // modded item saves "Used":0 on one machine but not the other. Neither matters.
        static readonly System.Text.RegularExpressions.Regex ChildPos = new System.Text.RegularExpressions.Regex("(\\{\"ID\":\"[^\"]*\",\"UID\":-?\\d+),\"TX\":-?\\d+,\"TY\":-?\\d+");
        static readonly System.Text.RegularExpressions.Regex UsedZero = new System.Text.RegularExpressions.Regex(",\"Used\":0(?=[,}])");
        static readonly System.Text.RegularExpressions.Regex Instruction = new System.Text.RegularExpressions.Regex(",\"Instruction\":-?\\d+");
        /// Drop the object's own ,"TX":n,"TY":n (the first one: its own comes before its children's).
        static string StripOwnTile(string json)
        {
            int i = json.IndexOf(",\"TX\":", StringComparison.Ordinal); if (i < 0) return json;
            int j = json.IndexOf(",\"TY\":", i + 6, StringComparison.Ordinal); if (j < 0 || j > i + 20) return json;
            int k = j + 6; while (k < json.Length && (char.IsDigit(json[k]) || json[k] == '-')) k++;
            return json.Remove(i, k - i);
        }
        public static string Stable(BaseClass b, string json)
        {
            // (each pass only when its text is there: this runs for every object looked at, and the passes made garbage)
            int second = json.IndexOf("{\"ID\":", 1, StringComparison.Ordinal);
            if (second > 0)
            {
                int n = 0;
                json = ChildPos.Replace(json, m => n++ == 0 ? m.Value : m.Groups[1].Value);   // keep the object's own tile
            }
            if (json.IndexOf("\"Used\":0", StringComparison.Ordinal) >= 0) json = UsedZero.Replace(json, "");
            if (json.IndexOf(",\"STT\":", StringComparison.Ordinal) >= 0) json = VolatileAll.Replace(json, "");
            if (b is Farmer || b is Animal || b is Vehicle) json = StripOwnTile(json);   // movers: position goes in "mv"
            if (b is Worker && json.IndexOf("\"Instruction\":", StringComparison.Ordinal) >= 0) json = Instruction.Replace(json, "");   // current line goes in "ip"
            if (b is Animal) json = VolatileAnimal.Replace(json, "");
            else if (b is Floor2D || IsPath(b.m_TypeIdentifier)) json = Rotation.Replace(json, "");   // paths/flooring pick their look from neighbours on each machine
            return json;
        }
        // the host's JSON for one update is normalized once, not at every comparison
        static string memoIn, memoOut; static BaseClass memoB;
        static string StableW(BaseClass b, string json)
        {
            if (ReferenceEquals(json, memoIn) && memoB == b) return memoOut;
            memoIn = json; memoB = b; memoOut = Stable(b, json); return memoOut;
        }
        /// Joiner: what each object was last made to match (uid -> object, normalized hash). An update with the same
        /// hash is skipped without saving our copy to compare. Dropped when the digest says our copy is off.
        static readonly Dictionary<int, KeyValuePair<BaseClass, int>> applied = new Dictionary<int, KeyValuePair<BaseClass, int>>();
        // Checking every in-place update (save our copy, normalize, compare) was a big part of the joiner's garbage.
        // A kind of update that has matched 20 times in a row is checked one time in 10; the digest re-saves what was
        // touched every 10 s anyway, and anything it flags (mustVerify) is always checked when it comes back.
        static readonly Dictionary<string, int> verifiedRun = new Dictionary<string, int>();
        static readonly HashSet<int> mustVerify = new HashSet<int>();
        public static int StatVerifySkipped;
        // ...and those unchecked ones are looked at again a moment later, each once however often it was updated
        // meanwhile (drift found within ~2 s instead of at the next 10 s digest)
        static readonly Dictionary<int, float> uncheckedAt = new Dictionary<int, float>();
        static void Unchecked(int uid) { if (!uncheckedAt.ContainsKey(uid)) uncheckedAt[uid] = Time.realtimeSinceStartup; }
        public static int StatLateChecks, StatLateFixes;
        static readonly List<int> lateDue = new List<int>();
        static void LateCheck()
        {
            if (uncheckedAt.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            lateDue.Clear();
            foreach (var kv in uncheckedAt) if (now - kv.Value > 1.5f) { lateDue.Add(kv.Key); if (lateDue.Count >= 40) break; }
            JSONArray need = null;
            // A time limit per frame, not only a count: a busy bot is updated (and so re-checked) again and again, and
            // the bots a batch brought all fell due in the same frame 1.5 s later, up to 40 whole re-saves at once (a
            // stutter every second and a half with ~170 bots). What doesn't fit waits for the next frame.
            double t0 = Prof.Now;
            int done = 0;
            foreach (var uid in lateDue)
            {
                if (done > 0 && Prof.Now - t0 > LateBudgetMs) break;
                done++;
                uncheckedAt.Remove(uid);
                var b = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
                if (!b || !applied.TryGetValue(uid, out var ap) || ap.Key != b) continue;
                StatLateChecks++;
                if (Stable(b, SaveObject(b, out _)).GetHashCode() == ap.Value) continue;
                StatLateFixes++; applied.Remove(uid); mustVerify.Add(uid);
                (need ?? (need = new JSONArray())).Add(uid);
            }
            if (need != null) { var r = new JSONObject(); r["a"] = "need"; r["u"] = need; Coop.I.Client.Host.Send(Msg.Input, r.ToString()); Plugin.Log("late check: asking again for " + need.Count + " objects"); }
            var fw = FrameWork.Now; fw.LateN += done; fw.Late += Prof.Now - t0;
        }
        public static double LateBudgetMs = 3.0;

        static bool TrustInPlace(string kind, int uid)
        {
            if (mustVerify.Contains(uid)) return false;
            verifiedRun.TryGetValue(kind, out int run);
            if (run < 20) return false;
            verifiedRun[kind] = run + 1;
            return run % 10 != 0;
        }
        static void Verified(string kind, int uid, bool ok)
        {
            mustVerify.Remove(uid);
            if (!ok) { verifiedRun[kind] = 0; return; }
            verifiedRun.TryGetValue(kind, out int run); if (run < 20) verifiedRun[kind] = run + 1;
        }
        static void Applied(BaseClass b, int uid, string wantStable) { applied[uid] = new KeyValuePair<BaseClass, int>(b, wantStable.GetHashCode()); }
        public static int StableHash(BaseClass b) => Stable(b, SaveObject(b, out _)).GetHashCode();

        public struct Entry { public BaseClass B; public string Json; public int Hash; }
        /// Savable objects that are not children inside another object's save (e.g. a bees nest inside its
        /// tree). Children travel with their parent; listing them separately makes the two copies fight.
        static readonly HashSet<int> badSave = new HashSet<int>();
        public static List<Entry> TopLevel()
        {
            var list = new List<Entry>();
            var nested = new HashSet<int>();
            var tmp = new List<int>();
            foreach (var kv in Savables())
            {
                var b = kv.Key;
                if (b == null || b.m_UniqueID == -1 || !b.GetComponent<Savable>().GetIsSavable()) continue;
                string js;
                try { js = SaveObject(b, out _); }
                catch (Exception e)
                {
                    // a half-built object must not stop the whole scan (or every later scan)
                    if (badSave.Add(b.m_UniqueID)) Plugin.Log("skipping unsaveable " + b.m_TypeIdentifier + " " + b.m_UniqueID + ": " + e.Message);
                    continue;
                }
                int first = js.IndexOf("\"UID\"", StringComparison.Ordinal);
                if (first >= 0 && js.IndexOf("\"UID\"", first + 5, StringComparison.Ordinal) >= 0)
                {
                    tmp.Clear(); CollectUIDs(js, b.m_UniqueID, tmp);
                    foreach (var u in tmp) nested.Add(u);
                }
                list.Add(new Entry { B = b, Json = js, Hash = Stable(b, js).GetHashCode() });
            }
            if (nested.Count > 0) list.RemoveAll(e => nested.Contains(e.B.m_UniqueID));
            return list;
        }

        // ---------------- host ----------------
        static readonly Dictionary<int, int> sentHash = new Dictionary<int, int>();
        static readonly List<string> upText = new List<string>();
        static readonly Dictionary<int, Vector3> sentPos = new Dictionary<int, Vector3>();
        static readonly Dictionary<int, float> sentYaw = new Dictionary<int, float>();   // turning in place goes out too (0.13.12)
        static readonly List<int[]> tileQ = new List<int[]>();
        static readonly List<int> plotQ = new List<int>();
        static float nextScan, nextMove, nextDigest;
        public static float DigestEvery = 10f;
        public static float ScanEvery = 0.2f, MoveEvery = 0.1f;
        public static double LastScanMs;

        public static void OnHostStart()
        {
            Persist.Ensure();
            var players = CollectionManager.Instance.GetPlayers();
            // A world saved during co-op holds the joiners' characters too; the save says which one is ours.
            HostPlayerUID = Persist.HostUid >= 0 && ObjectTypeList.Instance.GetObjectFromUniqueID(Persist.HostUid, false) ? Persist.HostUid
                          : players.Count > 0 ? players[0].m_UniqueID : -1;
            Persist.HostUid = HostPlayerUID;
            sentHash.Clear(); sentPos.Clear(); sentYaw.Clear(); Scan.Spread();   // (keep what Scan.Warm prepared before hosting; stale entries are re-saved as found)
            foreach (var pl in players) if (pl) Plugin.Log("  player uid " + pl.m_UniqueID + " type " + pl.GetType().Name + " active " + pl.gameObject.activeInHierarchy + " tile " + pl.GetComponent<TileCoordObject>().m_TileCoord.x + "," + pl.GetComponent<TileCoordObject>().m_TileCoord.y + " name " + pl.name);
            Plugin.Log("host player uid " + HostPlayerUID + " tile " + (players.Count > 0 ? players[0].GetComponent<TileCoordObject>().m_TileCoord.x + "," + players[0].GetComponent<TileCoordObject>().m_TileCoord.y : "-")
                + " pos " + (players.Count > 0 ? players[0].transform.position.ToString() : "-") + " map " + TileManager.Instance.m_TilesWide + "x" + TileManager.Instance.m_TilesHigh
                + " players " + players.Count + " state " + GameStateManager.Instance.GetActualState());
        }

        public static void OnPeerJoined(Peer p, bool announce = true)
        {
            // Spawn a FarmerPlayer for this peer next to the host's player.
            Persist.Ensure();
            if (!PeerPlayers.TryGetValue(p, out int uid) && Persist.HasParked(p))
            {
                var host0 = ObjectTypeList.Instance.GetObjectFromUniqueID(HostPlayerUID, false);
                var back = Persist.Unpark(p, host0 ? host0.GetComponent<TileCoordObject>().m_TileCoord : new TileCoord(0, 0));
                if (back) { uid = back.m_UniqueID; PeerPlayers[p] = uid; Persist.Seats[Persist.Key(p)] = uid; Plugin.Log("peer " + p.Id + " (" + p.Name + ") back in FarmerPlayer " + uid); }
            }
            if (!PeerPlayers.TryGetValue(p, out uid) && (Persist.Seats.TryGetValue(Persist.Key(p), out int seat) || Persist.Seats.TryGetValue("name:" + p.Name, out seat))
                && ObjectTypeList.Instance.GetObjectFromUniqueID(seat, false) && !PeerPlayers.ContainsValue(seat))
            {
                // Same player rejoining this session: give them their character (and pockets) back.
                uid = seat; PeerPlayers[p] = uid;
                Persist.Seats.Remove("name:" + p.Name); Persist.Seats[Persist.Key(p)] = uid;
                Plugin.Log("peer " + p.Id + " (" + p.Name + ") back in FarmerPlayer " + uid);
            }
            if (!PeerPlayers.ContainsKey(p))
            {
                var host = ObjectTypeList.Instance.GetObjectFromUniqueID(HostPlayerUID, false);
                var tc = host ? host.GetComponent<TileCoordObject>().m_TileCoord : new TileCoord(0, 0);
                var spawn = FreeTileNear(tc);
                // the host may be in a screen that hides the HUD indicators (the new player's PostCreate then threw
                // and the joiner was never told which character is theirs)
                var fp = WithIndicatorsActive(() => ObjectTypeList.Instance.CreateObjectFromIdentifier(ObjectType.FarmerPlayer, spawn.ToWorldPositionTileCentered(), Quaternion.identity));
                uid = fp.m_UniqueID;
                PeerPlayers[p] = uid;
                Persist.Seats[Persist.Key(p)] = uid;
                Plugin.Log("spawned FarmerPlayer uid " + uid + " for peer " + p.Id);
            }
            // Tell the joiner which character is theirs before anything else can fail.
            SendYou(p, uid);
            if (announce) { try { Session.Notify(p.Name + " joined the game", p); } catch (Exception e) { Plugin.Log("join notice failed: " + e.Message); } }
        }

        static void SendYou(Peer p, int uid)
        {
            var info = new JSONObject();
            info["you"] = uid;
            info["key"] = "peer" + p.Id;
            p.Send(Msg.Info, info.ToString());
            // The snapshot was captured before the spawn: make sure the player goes out in the next batch.
            sentHash.Remove(uid); Scan.Force(uid);
            nextScan = 0;
        }

        /// Players and bots create HUD indicators under HudManager's indicator root in PostCreate. Some screens
        /// (inventory, teaching) hide that root, so the indicator's Awake hasn't run and PostCreate throws.
        /// Briefly make the root active while creating.
        static T WithIndicatorsActive<T>(Func<T> make)
        {
            var reactivate = new List<GameObject>();
            var root = HudManager.Instance ? HudManager.Instance.m_IndicatorsRootTransform : null;
            for (var t = root; t != null; t = t.parent) if (!t.gameObject.activeSelf) { t.gameObject.SetActive(true); reactivate.Add(t.gameObject); }
            try { return make(); }
            finally { foreach (var g in reactivate) g.SetActive(false); }
        }

        /// Called right before a snapshot: flush pending changes to existing peers, then mark the current
        /// state as sent (the new peer gets it in the snapshot).
        public static void FlushBeforeSnapshot()
        {
            // (no full re-save of the world: the snapshot is the game's own save; what our records have wrong is
            // sent again later, harmlessly, when the scan sees it)
            nextScan = 0; nextMove = 0;
            HostTick();
            foreach (var kv in Scan.TopLevel()) sentHash[kv.Key] = kv.Value.Hash;
        }

        /// Nearest in-bounds, walkable, dry, unbuilt tile near a position (the host may stand at the map edge).
        /// includeCenter: the position itself counts. Tiles with nothing standing on them are preferred.
        public static TileCoord FreeTileNear(TileCoord c, bool includeCenter = false)
        {
            TileCoord? fallback = null;
            for (int r = includeCenter ? 0 : 1; r < 10; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                        var t = new TileCoord(c.x + dx, c.y + dy);
                        var tile = TileManager.Instance.GetTile(t);
                        if (tile == null || Tile.GetIsSolid(tile.m_TileType) || tile.m_Building || tile.m_Floor) continue;
                        if (tile.m_TileType.ToString().Contains("Water")) continue;
                        var objs = PlotManager.Instance.GetPlotAtTile(t).GetObjectsTypeAtTile(t);
                        if (objs == null || objs.Count == 0) return t;
                        if (fallback == null) fallback = t;
                    }
            return fallback ?? c;
        }

        public static void HostTick()
        {
            if (Coop.I.Host == null || !Coop.InGame()) return;
            RetryPendingInput();
            Teach.HostTick();
            foreach (var pp in new List<Peer>(PeerPlayers.Keys))
                if (!pp.Alive)
                {
                    Locks.HostPeerGone(pp);
                    SectionLocks.HostPeerGone(pp);
                    var fpo = ObjectTypeList.Instance.GetObjectFromUniqueID(PeerPlayers[pp], false);
                    PeerPlayers.Remove(pp);
                    try { Persist.Park(Persist.Key(pp), fpo); } catch (Exception e) { Plugin.Log("park: " + e); }
                    Plugin.Log("peer " + pp.Id + " (" + pp.Name + ") left; their character is stored until they rejoin");
                    Session.Notify(pp.Name + " left the game");
                }
            bool anyPeer;
            lock (Coop.I.Host.Peers) anyPeer = Coop.I.Host.Peers.Exists(x => x.Alive && x.Name != "?");
            if (!anyPeer) { Scan.Warm(); return; }   // ready for the first joiner
            float now = Time.realtimeSinceStartup;
            JSONObject msg = null;

            double t0 = Prof.Now;
            if (now >= nextScan)
            {
                nextScan = now + ScanEvery;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long ms0 = Prof.Mem;
                msg = new JSONObject();
                var rm = new JSONArray();
                var seen = scanSeen; seen.Clear();   // reused: a fresh set of every uid each scan was ~2.5 MB/s of garbage
                Scan.Step(true);
                Prof.Add("scan", sw.Elapsed.TotalMilliseconds); Prof.Alloc("scan", ms0); ms0 = Prof.Mem;
                // changed objects go out as their saved JSON text (no parse/re-serialize)
                upText.Clear();
                foreach (var kv in Scan.TopLevel())
                {
                    seen.Add(kv.Key);
                    if (!sentHash.TryGetValue(kv.Key, out int old) || old != kv.Value.Hash) { sentHash[kv.Key] = kv.Value.Hash; upText.Add(kv.Value.Json); }
                }
                var gone = new List<int>();
                foreach (var uid in sentHash.Keys) if (!seen.Contains(uid)) gone.Add(uid);
                foreach (var uid in gone) { sentHash.Remove(uid); sentPos.Remove(uid); sentYaw.Remove(uid); rm.Add(uid); }
                if (rm.Count > 0) msg["rm"] = rm;
                if (tileQ.Count > 0)
                {
                    var tl = new JSONArray();
                    foreach (var t in tileQ) { var a = new JSONArray(); a.Add(t[0]); a.Add(t[1]); a.Add(t[2]); tl.Add(a); }
                    msg["tl"] = tl; tileQ.Clear();
                }
                if (plotQ.Count > 0)
                {
                    var pv = new JSONArray(); foreach (var i in plotQ) pv.Add(i);
                    msg["pv"] = pv; plotQ.Clear();
                }
                LastScanMs = sw.Elapsed.TotalMilliseconds;
                Prof.Add("changes", LastScanMs); Prof.Alloc("diff", ms0);
            }
            double t1 = Prof.Now; long mm = Prof.Mem;

            if (now >= nextMove)
            {
                nextMove = now + MoveEvery;
                var mv = new JSONArray();
                foreach (var kv in Savables())
                {
                    var b = kv.Key;
                    if (b == null || b.m_UniqueID == -1 || !(b is Farmer || b is Animal || b is Vehicle)) continue;
                    var pos = b.transform.position;
                    // strip the walking hop (FarmerStateMove adds it on top of the path position); joiners add their own
                    var f = b as Farmer;
                    if (f && f.m_State == Farmer.State.Moving) pos.y -= Anim.Hop(b, f.m_StateTimer);
                    float yaw = b.transform.eulerAngles.y;
                    // a farmer turning where it stands (a joiner's character facing its owner's cursor, anyone turning
                    // to what it works on) goes out too: only moves did, and the joiner kept the old way
                    if (sentPos.TryGetValue(b.m_UniqueID, out var old) && (old - pos).sqrMagnitude < 0.0004f
                        && (!(b is Farmer) || (sentYaw.TryGetValue(b.m_UniqueID, out var oy) && Mathf.Abs(Mathf.DeltaAngle(oy, yaw)) < 3f))) continue;
                    sentPos[b.m_UniqueID] = pos; sentYaw[b.m_UniqueID] = yaw;
                    var a = new JSONArray();
                    a.Add(b.m_UniqueID); a.Add(pos.x); a.Add(pos.y); a.Add(pos.z); a.Add(yaw);
                    mv.Add(a);
                }
                if (mv.Count > 0) { if (msg == null) msg = new JSONObject(); msg["mv"] = mv; }
                // bots' current program line (what the program editor highlights): small, so it goes every time it changes
                var ip = new JSONArray();
                var workers = CollectionManager.Instance.GetCollection("Worker");
                if (workers != null) foreach (var kv in workers)
                {
                    var w = kv.Key as Worker;
                    if (!w || w.m_UniqueID <= 0 || w.m_WorkerInterpreter == null) continue;
                    var cs = w.m_WorkerInterpreter.GetCurrentScript();
                    int line = cs != null ? cs.m_CurrentInstruction : -1;
                    if (sentIp.TryGetValue(w.m_UniqueID, out int was) && was == line) continue;
                    sentIp[w.m_UniqueID] = line;
                    ip.Add(w.m_UniqueID); ip.Add(line);
                }
                if (ip.Count > 0) { if (msg == null) msg = new JSONObject(); msg["ip"] = ip; }
                var an = Anim.HostTake();
                if (an != null) { if (msg == null) msg = new JSONObject(); msg["an"] = an; }
                var fx = Fx.HostTake();   // the world's reactions (a tree shaking as it is chopped): JoinerVisuals.cs
                if (fx != null) { if (msg == null) msg = new JSONObject(); msg["fx"] = fx; }
            }

            double t2 = Prof.Now; Prof.Add("movement", t2 - t1); Prof.Alloc("movement", mm); mm = Prof.Mem;
            if (((msg != null && msg.Count > 0) || upText.Count > 0) && !Coop.I.Host.AnyRecipient()) upText.Clear();   // nobody to tell (snapshot time)
            else if ((msg != null && msg.Count > 0) || upText.Count > 0)
            {
                string body = msg != null ? msg.ToString() : "{}";
                if (upText.Count > 0) body = "{\"up\":[" + string.Join(",", upText.ToArray()) + "]" + (body.Length > 2 ? "," + body.Substring(1) : "}");
                upText.Clear();
                Coop.I.Host.Broadcast(Msg.Delta, Gz.Pack(body));
            }
            double t3 = Prof.Now; Prof.Add("pack+send", t3 - t2); Prof.Alloc("pack+send", mm); mm = Prof.Mem;
            WorldState.HostTick();
            double t4 = Prof.Now; Prof.Add("world sections", t4 - t3); Prof.Alloc("sections", mm); mm = Prof.Mem;

            if (now >= nextDigest)
            {
                var swd = System.Diagnostics.Stopwatch.StartNew();
                // Anti-entropy: the list of (uid, hash) the clients should have. They ask for what's off.
                nextDigest = now + DigestEvery;
                var sb = new StringBuilder("{\"ae\":[", sentHash.Count * 16); bool first = true;
                foreach (var kv in sentHash) { if (!first) sb.Append(','); first = false; sb.Append(kv.Key).Append(',').Append(kv.Value); }
                sb.Append("]}");
                Coop.I.Host.Broadcast(Msg.Delta, Gz.Pack(sb.ToString()));
                Prof.Add("digest", swd.Elapsed.TotalMilliseconds); Prof.Alloc("digest", mm);
            }
            Prof.Add("host sync total", Prof.Now - t0);
        }

        class PendingGo { public string Json; public Peer From; public float Until; }
        static readonly Dictionary<int, PendingGo> pendingGo = new Dictionary<int, PendingGo>();
        /// As FarmerPlayer.GoToAndAction decides: a player pushing a cart or riding a vehicle isn't busy (the game
        /// passes the click on to the vehicle, and never asks whether the Engaged state can be aborted; it can't).
        /// 0.15.3 asked: every click of a joiner at a wheelbarrow was held and dropped, to move and to let go of it.
        static bool Busy(Farmer f) => f.m_State != Farmer.State.None && f.m_State != Farmer.State.Moving && f.m_State != Farmer.State.RequestMove
            && !(f.m_EngagedObject && f.m_EngagedObject.GetComponent<Vehicle>()) && !f.CheckCanAbortAction();

        static void RetryPendingInput()
        {
            if (pendingGo.Count == 0) return;
            foreach (var uid in new List<int>(pendingGo.Keys))
            {
                var p = pendingGo[uid];
                var o = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
                if (!o || Time.realtimeSinceStartup > p.Until) { pendingGo.Remove(uid); Diag.Log("  go: held click dropped (still busy after 3 s)"); continue; }
                if (!Busy(o.GetComponent<Farmer>())) { pendingGo.Remove(uid); HostApplyInput(p.From, p.Json); }
            }
        }

        public static void HostRecordTile(TileCoord c, Tile.TileType t)
        {
            if (Coop.Role == Role.Host) tileQ.Add(new[] { c.x, c.y, (int)t });
        }
        public static void HostRecordPlot(Plot p)
        {
            if (Coop.Role == Role.Host && p.m_Visible) plotQ.Add(p.m_PlotY * PlotManager.Instance.m_PlotsWide + p.m_PlotX);
        }

        static int resendLogged;
        public static void HostApplyInput(Peer from, string json)
        {
            var n0 = JSON.Parse(json);
            Diag.In(from, n0);
            if ((string)n0["a"] == "mark") { Diag.HostMark(from); return; }
            if ((string)n0["a"] == "chkobj")   // test: the world check found these different; log my side to compare
            {
                foreach (JSONNode x in n0["u"].AsArray)
                {
                    var b = ObjectTypeList.Instance.GetObjectFromUniqueID(x.AsInt, false);
                    if (!b) { Plugin.Log("[test] stable host " + x.AsInt + ": (none)"); continue; }
                    string js = SaveObject(b, out _);
                    Plugin.Log("[test] stable host " + x.AsInt + ": " + Stable(b, js));
                    Scan.Cache.TryGetValue(x.AsInt, out var sc);
                    Plugin.Log("[test] host record " + x.AsInt + ": fresh " + Stable(b, js).GetHashCode() + ", scan " + (sc != null ? sc.Hash.ToString() + " (looked " + (Time.realtimeSinceStartup - sc.LastFull).ToString("F0") + " s ago)" : "none")
                        + ", sent " + (sentHash.TryGetValue(x.AsInt, out int sh) ? sh.ToString() : "none") + ", inside another: " + Scan.IsNested(x.AsInt));
                }
                return;
            }
            if ((string)n0["a"] == "chk" || (string)n0["a"] == "chknf")
            {
                // send everything that changed first ("chknf": don't: how far behind is the joiner in normal play?)
                if ((string)n0["a"] == "chk") { Scan.Full(); nextScan = 0; HostTick(); }
                TestScript.Checksum(out int c, out long sum);
                var r = new JSONObject(); var o = new JSONObject(); o["count"] = c; o["sum"] = sum.ToString(); r["chk"] = o;
                var u = new JSONArray(); foreach (var kv in TestScript.Hashes()) { u.Add(kv.Key); u.Add(kv.Value); } o["u"] = u;
                from.Send(Msg.Info, r.ToString());
                return;
            }
            if ((string)n0["a"] == "hostlog") { BugReport.HostSendLog(from); return; }
            if ((string)n0["a"] == "whoami")
            {
                // the joiner never got told which character is theirs: tell it again (and make one if it has none)
                if (PeerPlayers.TryGetValue(from, out int mine) && ObjectTypeList.Instance.GetObjectFromUniqueID(mine, false)) SendYou(from, mine);
                else { Plugin.Log("peer " + from.Id + " (" + from.Name + ") has no character; making one"); PeerPlayers.Remove(from); OnPeerJoined(from, false); }
                return;
            }
            if ((string)n0["a"] == "need")
            {
                // A client lost track of these objects; resend them in the next scan.
                foreach (JSONNode u in n0["u"].AsArray)
                {
                    var nb = ObjectTypeList.Instance.GetObjectFromUniqueID(u.AsInt, false);
                    if (TestBot.Active || resendLogged++ < 50) Plugin.Log("resend requested: " + u.AsInt + " " + (nb ? nb.m_TypeIdentifier.ToString() : "gone"));
                    sentHash.Remove(u.AsInt); Scan.Force(u.AsInt);
                }
                nextScan = 0;
                return;
            }
            if ((string)n0["a"] == "test_hostact") { if (TestBot.Active) TestScript.HostActRequested = true; return; }
            if ((string)n0["a"] == "test_givebot" && TestBot.Active && PeerPlayers.TryGetValue(from, out int pb))
            {
                var pl = ObjectTypeList.Instance.GetObjectFromUniqueID(pb, false);
                var at = FreeTileNear(pl.GetComponent<TileCoordObject>().m_TileCoord);
                var w = ObjectTypeList.Instance.CreateObjectFromIdentifier(ObjectType.Worker, at.ToWorldPositionTileCentered(), Quaternion.identity).GetComponent<Worker>();
                w.SetFrame(ObjectType.WorkerFrameMk0); w.SetDrive(ObjectType.WorkerDriveMk0); w.SetHead(ObjectType.WorkerHeadMk0);
                Plugin.Log("[test] spawned bot uid " + w.m_UniqueID + " at " + at.x + "," + at.y);
                return;
            }
            if ((string)n0["a"] == "test_botstate" && TestBot.Active)
            {
                var o = ObjectTypeList.Instance.GetObjectFromUniqueID(n0["w"].AsInt, false);
                var w = o ? o.GetComponent<Worker>() : null;
                var r = new JSONObject(); var st = new JSONObject();
                if (w)
                {
                    st["n"] = w.m_WorkerInterpreter.m_HighInstructions.m_List.Count;
                    st["running"] = w.m_WorkerInterpreter.GetCurrentScript() != null;
                    st["started"] = Teach.LastStarted == w.m_UniqueID;
                    st["name"] = w.GetWorkerName();
                    st["locked"] = Locks.Table.TryGetValue(w.m_UniqueID, out string lk) ? lk : "";
                    st["hostblocked"] = Locks.LockedByOther(w.m_UniqueID) != null;
                    st["learning"] = w.m_Learning;
                    st["carry"] = w.m_FarmerCarry.m_CarryObject.Count;
                    st["x"] = w.m_TileCoord.x; st["y"] = w.m_TileCoord.y;
                    PeerPlayers.TryGetValue(from, out int fu);
                    var fpo = ObjectTypeList.Instance.GetObjectFromUniqueID(fu, false);
                    st["teaching"] = fpo && fpo.GetComponent<FarmerPlayer>().m_Teaching;
                }
                st["step"] = n0["step"]; r["botstate"] = st; from.Send(Msg.Info, r.ToString());
                return;
            }
            if (Creative.HostOp((string)n0["a"], n0, from)) return;
            if (TestBot.Active && Soak.HostOp((string)n0["a"], n0, from)) return;
            if (TestBot.Active && BigBase.HostOp((string)n0["a"], n0, from)) return;
            if (TestBot.Active && Multi.HostOp((string)n0["a"], n0, from)) return;
            if (TestBot.Active && Four.HostOp((string)n0["a"], n0, from)) return;
            if (TestBot.Active && NativeUITest.HostOp((string)n0["a"], n0, from)) return;
            if (TestBot.Active && TestScript.HostTestOp((string)n0["a"], n0, from)) return;
            if ((string)n0["a"] == "test_hostlock" && TestBot.Active)
            {
                // test fixture: the host "opens" the bot in its editor (or closes it)
                Locks.HostSet(Locks.HostKey, "Host tester", n0["w"].AsInt);
                return;
            }
            if ((string)n0["a"] == "test_giveaxe" && TestBot.Active && PeerPlayers.TryGetValue(from, out int pu))
            {
                // test fixture only: drop a stone axe next to that player
                var pl = ObjectTypeList.Instance.GetObjectFromUniqueID(pu, false);
                var at = FreeTileNear(pl.GetComponent<TileCoordObject>().m_TileCoord);
                var axe = ObjectTypeList.Instance.CreateObjectFromIdentifier(ObjectType.ToolAxeStone, at.ToWorldPositionTileCentered(), Quaternion.identity);
                Plugin.Log("[test] spawned axe uid " + axe.m_UniqueID + " at " + at.x + "," + at.y);
                return;
            }
            if ((string)n0["a"] == "lock") { Locks.HostSet("peer" + from.Id, from.Name, n0["w"].AsInt); return; }
            if ((string)n0["a"] == "outfit") { Hair.HostRequest(from, (string)n0["part"], n0["i"].AsInt); return; }
            if ((string)n0["a"] == "ping") { Pings.HostReceive(n0, from); return; }   // "look here" (Status.cs)
            if ((string)n0["a"] == "qev") { Quests.HostEvents(n0, from); return; }   // milestone events from the joiner's screens   // ("look" is where a character faces: Feel.cs)
            if ((string)n0["a"] == "bot_script" || (string)n0["a"] == "learn_start" || (string)n0["a"] == "teach_on" || (string)n0["a"] == "bot_drop" || (string)n0["a"] == "bot_call" || ((string)n0["a"]).StartsWith("wi_"))
                if (!Locks.HostAllowed("peer" + from.Id, n0["w"].AsInt)) { Plugin.Log((string)n0["a"] + " refused: bot locked by " + Locks.Table[n0["w"].AsInt]); Diag.Log("  refused: bot " + n0["w"].AsInt + " is being programmed by " + Locks.Table[n0["w"].AsInt]); return; }
            if (Build.HostApply((string)n0["a"], n0, from)) return;
            if (!PeerPlayers.TryGetValue(from, out int uid)) { Diag.Log("  ignored: " + from.Name + " has no character yet"); return; }
            var fpObj = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
            if (!fpObj) { Diag.Log("  ignored: " + from.Name + "'s character " + uid + " is missing"); return; }
            var fp = fpObj.GetComponent<FarmerPlayer>();
            var n = JSON.Parse(json);
            if (Teach.HostApply((string)n["a"], n, fp)) return;
            if (Inv.HostApply((string)n["a"], n, fp, from)) return;
            if (Menus.HostApply((string)n["a"], n, fp)) return;
            if (MenuActApply.HostApply((string)n["a"], n, fp)) return;
            if (KeyApply.HostApply((string)n["a"], n, fp)) return;
            if (Shared.HostApply((string)n["a"], n, fp, from)) return;
            if (Look.HostApply((string)n["a"], n, fp)) return;
            switch ((string)n["a"])
            {
                case "go":
                    var dest = new TileCoord(n["x"].AsInt, n["y"].AsInt);
                    int t = n["t"].AsInt;
                    // Plot UIDs are assigned locally on each machine, so plots are sent as "the plot at dest".
                    BaseClass target = t >= 0 ? ObjectTypeList.Instance.GetObjectFromUniqueID(t, false) : t == -2 ? PlotManager.Instance.GetPlotAtTile(dest) : null;
                    if (t >= 0 && !target) { Plugin.Log("input target " + t + " not found on host"); Diag.Log("  go: target #" + t + " NOT FOUND on host (joiner's copy is stale)"); break; }
                    // Mid-action (picking up, chopping...) the game ignores clicks it can't abort. The joiner can't
                    // see that animation reliably, so hold the latest click and retry for a moment.
                    if (Busy(fp)) { if (!pendingGo.ContainsKey(uid)) Diag.Log("  go: " + from.Name + " is busy (" + fp.m_State + "), holding the click up to 3 s"); pendingGo[uid] = new PendingGo { Json = json, From = from, Until = Time.realtimeSinceStartup + 3f }; break; }
                    pendingGo.Remove(uid);
                    fp.GoToAndAction(dest, target ? target.GetComponent<Actionable>() : null, (AFO.AT)n["k"].AsInt);
                    if (Diag.On)
                    {
                        string ti = target is Worker tw ? Diag.BotInfo(tw) : Diag.Obj(target);
                        Diag.Log("  go " + dest.x + "," + dest.y + " k" + n["k"].AsInt + " target " + ti + " -> " + from.Name + " state " + fp.m_State + (fp.m_EngagedObject ? " engaged " + Diag.Obj(fp.m_EngagedObject) : ""));
                    }
                    if (TestBot.Active)
                    {
                        var tl = TileManager.Instance.GetTile(dest);
                        Plugin.Log("[test] input go " + dest.x + "," + dest.y + " k" + n["k"].AsInt + " target " + (target ? target.m_TypeIdentifier.ToString() : "none")
                            + " tile " + (tl != null ? tl.m_TileType.ToString() : "-") + " -> state " + fp.m_State + " carrying " + fp.m_FarmerCarry.m_CarryObject.Count);
                    }
                    break;
            }
        }

        // ---------------- client ----------------
        static readonly List<byte[]> early = new List<byte[]>();
        static readonly Dictionary<int, Vector3> targetPos = new Dictionary<int, Vector3>();
        static readonly Dictionary<int, float> targetRot = new Dictionary<int, float>();
        static readonly Dictionary<int, Vector3> basePos = new Dictionary<int, Vector3>();
        static readonly Dictionary<int, float> movingUntil = new Dictionary<int, float>();
        public static bool IsMovingOnClient(int uid) => movingUntil.TryGetValue(uid, out float t) && Time.realtimeSinceStartup < t + 1f;
        /// The way the host has this object facing (its last "mv"), if it sent one.
        public static bool HostYaw(int uid, out float yaw) => targetRot.TryGetValue(uid, out yaw);

        public static void QueueEarlyDelta(byte[] d) { early.Add(d); }

        public static readonly HashSet<int> HostKnown = new HashSet<int>();
        public const int LocalUidBase = 1000000000;

        public static void OnClientLoaded()
        {
            recheckAt = Time.realtimeSinceStartup + 5f;
            TimeManager.Instance.EnableNormalTime(false);
            foreach (var kv in Savables()) if (kv.Key && kv.Key.m_UniqueID > 0) HostKnown.Add(kv.Key.m_UniqueID);
            // Objects the joiner creates locally (edit-mode cursor/previews, effects) get UIDs from a range the
            // host never reaches, so they can't collide with objects the host creates later.
            // (never go back: local UIDs already handed out must not be reused)
            if (Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDCounter").GetValue<int>() < LocalUidBase) ObjectTypeList.Instance.SetUniqueIDCounter(LocalUidBase);
            Shared.OnClientLoaded();
            Scan.Reset(); Scan.Full();
            foreach (var d in early) Guard("early delta", () => ClientApplyDelta(Gz.Unpack(d)));
            early.Clear();
        }

        static readonly HashSet<int> scanSeen = new HashSet<int>();
        static readonly Dictionary<int, int> sentIp = new Dictionary<int, int>();
        public static double StatApplyMs, StatApplyMaxMs;
        public static void ClientApplyDelta(string json)
        {
            var swApply = System.Diagnostics.Stopwatch.StartNew();
            try { ClientApplyDeltaInner(json); }
            finally { double ms = swApply.Elapsed.TotalMilliseconds; StatApplyMs += ms; if (ms > StatApplyMaxMs) StatApplyMaxMs = ms; FrameWork.Now.Apply += ms; }
        }

        static bool destroyedLastBatch;
        /// Objects Unity destroyed together with their parent (a bot's load, a building's contents) never leave the
        /// UID registry or their plot's lists. Their UIDs then look taken: the host's copy gets a new UID ("UID
        /// mismatch") or loading throws "same key". Clear such leftovers (they read as null one frame after Destroy).
        public static int StatPurged;
        public static void PurgeDead()
        {
            if (Coop.Role != Role.Client) return;
            // collections ("Worker", "Savable", ...): the whistle screen walks the Worker one and stopped at a dead entry
            var cols = Traverse.Create(typeof(CollectionManager)).Field("m_Objects").GetValue<System.Collections.IDictionary>();
            if (cols != null)
                foreach (var col in cols.Values)
                {
                    var d = Traverse.Create(col).Field("m_ObjectsDictionary").GetValue<Dictionary<BaseClass, int>>();
                    if (d == null) continue;
                    List<BaseClass> deadKeys = null;
                    foreach (var k in d.Keys) if (!k) (deadKeys ?? (deadKeys = new List<BaseClass>())).Add(k);
                    if (deadKeys != null) { foreach (var k in deadKeys) d.Remove(k); StatPurged += deadKeys.Count; }
                }
            if (uidList == null) uidList = Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDList").GetValue<Dictionary<int, BaseClass>>();
            List<int> dead = null;
            if (uidList != null) foreach (var kv in uidList) if (!kv.Value) (dead ?? (dead = new List<int>())).Add(kv.Key);
            if (dead != null)
            {
                var ids = Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDs").GetValue<Dictionary<BaseClass, int>>();
                foreach (var u in dead) { var v = uidList[u]; uidList.Remove(u); if (ids != null && (object)v != null) ids.Remove(v); }
                StatPurged += dead.Count;
            }
            var pm = PlotManager.Instance;
            if (pm && pm.m_Plots != null)
                foreach (var p in pm.m_Plots)
                {
                    if (!p || p.m_Objects == null) continue;
                    List<int> gone = null;
                    foreach (var kv in p.m_Objects) if (!kv.Value) (gone ?? (gone = new List<int>())).Add(kv.Key);
                    if (gone == null) continue;
                    foreach (var u in gone) p.m_Objects.Remove(u);
                    if (p.m_ObjectDictionary != null) foreach (var l in p.m_ObjectDictionary.Values) l.RemoveAll(o => !o);
                    StatPurged += gone.Count;
                }
            FixPlayers();
        }

        /// Drop dead entries from the player list and make sure every live player (mine first) is in it.
        public static void FixPlayers()
        {
            var players = Traverse.Create(typeof(CollectionManager)).Field("m_Players").GetValue<List<BaseClass>>();
            var me = MyPlayerUID >= 0 ? ObjectTypeList.Instance.GetObjectFromUniqueID(MyPlayerUID, false) : null;
            if (players != null && me && me is FarmerPlayer && !players.Contains(me)) { players.RemoveAll(b => !b); players.Insert(0, me); }
            if (players != null && Savables() != null)
            {
                players.RemoveAll(b => !b);
                // a rebuilt player's new object must be in the list (input, HUD and teaching use player 0)
                foreach (var kv in Savables())
                    if (kv.Key is FarmerPlayer fp && fp.GetComponent<Savable>().GetIsSavable() && !players.Contains(fp)) { if (fp.m_UniqueID == MyPlayerUID) players.Insert(0, fp); else players.Add(fp); }
            }
        }

        static void ClientApplyDeltaInner(string json)
        {
            StatBatches++;
            if (destroyedLastBatch) { destroyedLastBatch = false; double tp = Prof.Now; PurgeDead(); FrameWork.Now.Purge += Prof.Now - tp; }
            var ups = SplitUp(json, out string rest);
            var n = JSON.Parse(ups != null ? rest : json);
            Applying = true;
            // Same mode the game's own loader uses: new objects keep the UID from the JSON and register in Load.
            ObjectTypeList.m_Loading = true;
            try
            {
                var wo = n["world"];
                if (wo != null && !wo.IsNull) { WorldState.ClientApply(wo); return; }
                var anim = n["an"];
                if (anim != null && !anim.IsNull) Anim.ClientPlay(anim.AsArray);
                var fxs = n["fx"];
                if (fxs != null && !fxs.IsNull) Fx.ClientPlay(fxs.AsArray);
                var ae = n["ae"];
                if (ae != null && !ae.IsNull) { ApplyDigest(ae.AsArray); return; }
                var rm = n["rm"];
                if (rm != null) foreach (JSONNode u in rm.AsArray) Guard("rm", () => Remove(u.AsInt));
                var up = n["up"];
                if (ups != null && ups.Count > 0)
                {
                    foreach (var raw in ups) Guard("up", () => UpsertRaw(raw));
                    // Recreating a holder can destroy objects that were applied earlier in this batch.
                    foreach (var raw in ups)
                        if (!ObjectTypeList.Instance.GetObjectFromUniqueID(RawUid(raw), false))
                            Guard("re-up", () => { StatCreated++; Create(JSON.Parse(raw)); });
                }
                if (ups != null && ups.Count > 0 || up != null)
                {
                    if (up != null)
                    {
                        foreach (JSONNode o in up.AsArray) Guard("up " + o["ID"], () => Upsert(o));
                        foreach (JSONNode o in up.AsArray)
                            if (!ObjectTypeList.Instance.GetObjectFromUniqueID(o["UID"].AsInt, false))
                                Guard("re-up " + o["ID"], () => { StatCreated++; Create(o); });
                    }
                    // Children we cleared that the parent didn't rebuild (they live on their own on the host): ask again.
                    var need = new JSONArray();
                    foreach (var c in touchedNested) if (!ObjectTypeList.Instance.GetObjectFromUniqueID(c, false)) need.Add(c);
                    touchedNested.Clear();
                    if (need.Count > 0) { var r = new JSONObject(); r["a"] = "need"; r["u"] = need; Coop.I.Client.Host.Send(Msg.Input, r.ToString()); StatResync += need.Count; }
                }
                var tl = n["tl"];
                if (tl != null) foreach (JSONNode t in tl.AsArray)
                    TileManager.Instance.SetTileType(new TileCoord(t[0].AsInt, t[1].AsInt), (Tile.TileType)t[2].AsInt);
                var pv = n["pv"];
                if (pv != null) foreach (JSONNode i in pv.AsArray)
                {
                    var plot = PlotManager.Instance.m_Plots[i.AsInt];
                    if (plot.m_Visible) continue;
                    // no uncover effect: it fades on the game clock, which is frozen on the joiner, so it stayed over the
                    // newly explored area for good (the area looked washed out, white). Its sound still plays.
                    plot.SetVisible(true, false);
                    try { AudioManager.Instance.StartEvent("PlotAppear"); } catch { }
                }
                var ipl = n["ip"];
                if (ipl != null) { var ia = ipl.AsArray; for (int i = 0; i + 1 < ia.Count; i += 2) SetLine(ia[i].AsInt, ia[i + 1].AsInt); }
                var mv = n["mv"];
                if (mv != null) foreach (JSONNode a in mv.AsArray)
                {
                    int uid = a[0].AsInt;
                    var np = new Vector3(a[1].AsFloat, a[2].AsFloat, a[3].AsFloat);
                    if (targetPos.TryGetValue(uid, out var prev) && (prev - np).sqrMagnitude > 0.001f) movingUntil[uid] = Time.realtimeSinceStartup + 0.25f;
                    targetPos[uid] = np;
                    targetRot[uid] = a[4].AsFloat;
                    Smooth.Add(uid, np, a[4].AsFloat);
                }
            }
            finally
            {
                try { SweepOrphans(); } catch (Exception e) { Plugin.Log("orphans: " + e.Message); }
                ObjectTypeList.m_Loading = false; Applying = false;
            }
        }

        static void SetLine(int uid, int line)
        {
            var w = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) as Worker;
            if (!w || w.m_WorkerInterpreter == null || line < 0) return;
            var cs = w.m_WorkerInterpreter.GetCurrentScript();
            if (cs != null) cs.m_CurrentInstruction = line;
        }

        public static int StatSkippedParse;
        /// The host sends changed objects as {"up":[<saved text>,...], ...}. Take each object's text as sent: no parse of
        /// the whole batch and no re-printing each object to compare (both were garbage), and an object we already
        /// match is skipped before it is parsed at all.
        static List<string> SplitUp(string json, out string rest)
        {
            rest = null;
            const string head = "{\"up\":[";
            if (!json.StartsWith(head, StringComparison.Ordinal)) return null;
            var list = new List<string>();
            int i = head.Length, depth = 0, start = -1; bool str = false;
            for (; i < json.Length; i++)
            {
                char ch = json[i];
                if (str) { if (ch == '\\') i++; else if (ch == '"') str = false; continue; }
                if (ch == '"') { str = true; continue; }
                if (ch == '{' || ch == '[') { if (depth == 0 && ch == '{') start = i; depth++; }
                else if (ch == '}' || ch == ']')
                {
                    if (depth == 0) break;   // the end of "up"
                    depth--;
                    if (depth == 0 && start >= 0) { list.Add(json.Substring(start, i - start + 1)); start = -1; }
                }
            }
            if (i >= json.Length) return null;
            rest = i + 1 < json.Length && json[i + 1] == ',' ? "{" + json.Substring(i + 2) : "{}";
            return list;
        }
        static int RawUid(string raw)
        {
            int i = raw.IndexOf("\"UID\":", StringComparison.Ordinal); if (i < 0) return 0;
            i += 6; int v = 0; bool neg = false; if (i < raw.Length && raw[i] == '-') { neg = true; i++; }
            while (i < raw.Length && char.IsDigit(raw[i])) { v = v * 10 + (raw[i] - '0'); i++; }
            return neg ? -v : v;
        }
        static void UpsertRaw(string raw)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int uid = RawUid(raw); lastUid = uid;
            var b = uid > 0 ? ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) : null;
            var kind = b ? b.m_TypeIdentifier : ObjectTypeList.m_Total;
            try
            {
                if (b && uid != Teach.EditingUid() && applied.TryGetValue(uid, out var ap) && ap.Key == b && ap.Value == StableW(b, raw).GetHashCode()
                    && !(b.transform.parent && b.transform.parent.GetComponentInParent<BaseClass>()))
                { StatSame++; StatSameCached++; StatSkippedParse++; return; }
                Upsert(JSON.Parse(raw), raw);
            }
            finally { CountApply(kind, t0, raw.Length); }
        }

        /// Joiner, for the diagnostics log: what the host's updates cost here, by kind of object (time, how many, size).
        /// A long session's frame rate fell with the world's size; this says which updates the time goes to.
        static readonly Dictionary<ObjectType, double[]> applyByKind = new Dictionary<ObjectType, double[]>();
        static void CountApply(ObjectType kind, long t0, int chars)
        {
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (!applyByKind.TryGetValue(kind, out var a)) applyByKind[kind] = a = new double[3];
            a[0] += ms; a[1]++; a[2] += chars;
            FrameWork.Obj(ms, kind, lastUid);
        }
        static int lastUid;
        /// The kinds that took the most time since the last call ("Worker 812 ms 2300x 14 KB each, ..."), then cleared.
        public static string TakeApplyByKind(int top)
        {
            if (applyByKind.Count == 0) return null;
            var l = new List<KeyValuePair<ObjectType, double[]>>(applyByKind);
            l.Sort((x, y) => y.Value[0].CompareTo(x.Value[0]));
            var sb = new StringBuilder();
            for (int i = 0; i < l.Count && i < top; i++)
            {
                var a = l[i].Value;
                if (i > 0) sb.Append(", ");
                sb.Append(l[i].Key == ObjectTypeList.m_Total ? "(new)" : l[i].Key.ToString()).Append(' ').Append(a[0].ToString("F0")).Append(" ms ")
                  .Append(a[1].ToString("F0")).Append("x ").Append((a[2] / Math.Max(1, a[1]) / 1024).ToString("F1")).Append(" KB each");
            }
            applyByKind.Clear();
            return sb.ToString();
        }

        public static int StatErrors, StatResync;
        static readonly HashSet<int> touchedNested = new HashSet<int>();
        static void Guard(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { StatErrors++; if (StatErrors < 50) Plugin.Log("apply " + what + " failed: " + e); }
        }

        public static int StatDigests, StatDigestFixes;
        static readonly Dictionary<int, int> digestAsked = new Dictionary<int, int>();
        static readonly Dictionary<int, float> recentApply = new Dictionary<int, float>();
        public static void MarkRecent(int uid) { if (uid > 0) recentApply[uid] = Time.realtimeSinceStartup; }
        static void ApplyDigest(JSONArray arr)
        {
            double td = Prof.Now;
            try { ApplyDigestInner(arr); }
            finally { FrameWork.Now.Digest += Prof.Now - td; }
        }
        static void ApplyDigestInner(JSONArray arr)
        {
            StatDigests++;
            var theirs = new Dictionary<int, int>();
            for (int i = 0; i + 1 < arr.Count; i += 2) theirs[arr[i].AsInt] = arr[i + 1].AsInt;
            var need = new JSONArray(); var extra = new List<BaseClass>();
            // the client only changes through applies (its sim is frozen): re-check what was touched plus a slice
            Scan.Step(false, 300);
            foreach (var kv in Scan.TopLevel())
            {
                var b = kv.Value.B;
                if (b.m_UniqueID == Teach.EditingUid()) { theirs.Remove(b.m_UniqueID); continue; }
                if (!theirs.TryGetValue(b.m_UniqueID, out int h)) { extra.Add(b); continue; }
                // just changed: the digest may predate it (and rebuilding now would pull it out from under open screens)
                if (kv.Value.Hash != h && !(recentApply.TryGetValue(b.m_UniqueID, out float at) && Time.realtimeSinceStartup - at < 3f)) { need.Add(b.m_UniqueID); applied.Remove(b.m_UniqueID); mustVerify.Add(b.m_UniqueID); }
                theirs.Remove(b.m_UniqueID);
            }
            foreach (var uid in theirs.Keys) need.Add(uid);   // host has, we don't
            foreach (var b in extra)
            {
                Plugin.Log("digest: removing extra " + b.m_UniqueID + " " + b.m_TypeIdentifier); Destroy(b);
            }
            if (need.Count > 0)
            {
                // which ones (a UID asked for again and again never ends up like the host's: worth a look in the logs)
                var which = new System.Text.StringBuilder();
                foreach (JSONNode u in need)
                {
                    int id = u.AsInt; digestAsked.TryGetValue(id, out int times); digestAsked[id] = ++times;
                    if (times != 1 && times != 3 && times != 10 && times % 100 != 0) continue;
                    var ob = ObjectTypeList.Instance.GetObjectFromUniqueID(id, false);
                    which.Append(' ').Append(id).Append(' ').Append(ob ? ob.m_TypeIdentifier.ToString() : "(not here)").Append(" x").Append(times);
                }
                Plugin.Log("digest: requesting " + need.Count + " objects" + (which.Length > 0 ? ":" + which : ""));
                var r = new JSONObject(); r["a"] = "need"; r["u"] = need; Coop.I.Client.Host.Send(Msg.Input, r.ToString());
            }
            StatDigestFixes += need.Count + extra.Count;
        }

        /// Remove an object on the client. Buildings must also leave the tile map (Building.StopUsing doesn't),
        /// or tiles keep pointing at a destroyed building.
        public static void Destroy(BaseClass b)
        {
            if (!b) return;
            var bld = b.GetComponent<Building>();
            if (bld)
            {
                try { MapManager.Instance.RemoveBuilding(bld); BuildingManager.Instance.RefreshBuilding(bld); }
                catch (Exception e) { Plugin.Log("map remove failed for " + b.m_UniqueID + ": " + e.Message); }
            }
            if (b is Converter cvd) MachineFx.Stop(cvd);
            if (b is Folk fk) LeaveHousing(fk);
            if (b is Housing hs) DropDeadFolk(hs);
            try { b.StopUsing(); }
            catch (Exception e)
            {
                // A half-removed object stayed registered, and the "made anew" that called this never got to make the
                // new copy: every later update of it failed the same way (0.14.0: a log cabin listing a removed folk,
                // retried once a second and never shown again). Finish the removal by hand.
                if (++StatStopForced <= 20) Plugin.Log("removing " + b.m_TypeIdentifier + " " + b.m_UniqueID + " failed (" + e.GetType().Name + "): removed anyway");
                try
                {
                    if (b is Housing hx && hx.m_Folks != null) { hx.m_Folks.Clear(); b.StopUsing(); }
                    else if (b.m_UniqueID != -1)
                    {
                        ObjectTypeList.Instance.RemoveActionable(b);
                        if (SpawnAnimationManager.Instance) SpawnAnimationManager.Instance.Remove(b);   // (or its jump stays listed)
                        b.Delete();
                    }
                }
                catch (Exception e2) { Plugin.Log("removing " + b.m_UniqueID + " by hand failed too: " + e2.Message); }
            }
            destroyedLastBatch = true;
        }
        public static int StatStopForced, StatDeadFolk;

        /// A folk our copy removes (the host moved it, a rebuild of what holds it) still sat in its hut's list, as the
        /// game only empties that list through its own actions. The hut then could not be saved or removed any more (the
        /// game touches every listed folk), and each host update of it failed: the hut was never shown again and its folk
        /// could not be used.
        static void LeaveHousing(Folk f)
        {
            var h = f.m_Housing;
            if (!h || h.m_Folks == null || !h.m_Folks.Remove(f)) return;
            var l = h.m_Folks;
            if (l.Count > 0 && l[l.Count - 1]) l[l.Count - 1].Show(true);   // the last one is the one you see
        }

        /// Folk already removed (destroyed, or deleted this frame: UID -1) out of a hut's list. True if any were.
        public static bool DropDeadFolk(Housing h)
        {
            if (!h || h.m_Folks == null) return false;
            int n = h.m_Folks.RemoveAll(f => !f || f.m_UniqueID == -1);
            if (n == 0) return false;
            if (++StatDeadFolk <= 20) Plugin.Log(h.m_TypeIdentifier + " " + h.m_UniqueID + " listed " + n + " removed folk: dropped from its list");
            var l = h.m_Folks;
            if (l.Count > 0 && l[l.Count - 1]) l[l.Count - 1].Show(true);
            return true;
        }

        static void Remove(int uid)
        {
            var b = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
            if (b) { Destroy(b); StatRemoved++; }
            targetPos.Remove(uid); targetRot.Remove(uid);
        }

        static void Upsert(JSONNode o, string raw = null)
        {
            int uid = o["UID"].AsInt;
            Scan.Force(uid);   // re-check it at the next digest
            recentApply[uid] = Time.realtimeSinceStartup;
            SeeThrough.Mark(uid);
            if (uid == Teach.EditingUid()) { frozenSkipped = uid; return; }   // the editor UI holds this bot
            var b = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
            bool reselect = Coop.Role == Role.Client && Teach.IsSelected(b);
            try { UpsertInner(o, uid, b, raw); }
            finally { if (reselect && ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) != b) Teach.Reselect(uid); }
        }

        public static int StatSame, StatKeptEngaged;
        /// A farmer's save names what it is engaged with ("Engaged"), but Load only notes the id; the link is made when
        /// a whole world loads. Reloading a joiner's character in place while it used a workbench dropped the link, the
        /// check failed, and the character was rebuilt (closing the joiner's building screen mid-use).
        /// What a farmer holds (hands, pockets, upgrades, clothes): its held objects sit under it. Found directly
        /// instead of saving the whole bot (program and all) just to read the UIDs out of the text.
        /// The items themselves, not their UIDs: an item that was put into a machine on the host can already sit there
        /// in our copy (applied first) under the same UID, and looking the UID up then removed it from the machine
        /// (only what our copy of the farmer really holds is cleared).
        static List<Holdable> HeldObjects(BaseClass b)
        {
            var l = new List<Holdable>();
            foreach (var h in b.GetComponentsInChildren<Holdable>(true)) if (h && h != b && h.m_UniqueID > 0) l.Add(h);
            return l;
        }
        /// Items our copy of a farmer still lists (hands, the item it is putting somewhere, pockets) that are no longer
        /// under it and not inside anything else either. Putting an item into a blueprint or machine, the game lifts it
        /// off the farmer to fly it over; when the host's next update said "hands empty", only what was still under the
        /// farmer was removed here, and the item stayed in the air where the farmer had stood, for good (the digest
        /// doesn't count an item marked as held). Seen with a plank into a fence blueprint, by players and bots.
        static readonly AccessTools.FieldRef<FarmerCarry, Holdable> lastTemp = AccessTools.FieldRefAccess<FarmerCarry, Holdable>("m_LastTempCarry");
        public static int StatStrays;
        static List<Holdable> StrayHeld(Farmer f)
        {
            var l = new List<Holdable>();
            if (!f) return l;
            void Check(Holdable x)
            {
                if (!x || x.m_UniqueID <= 0 || l.Contains(x) || x.transform.IsChildOf(f.transform)) return;
                if (x.transform.parent && x.transform.parent.GetComponentInParent<BaseClass>()) return;   // in a building, another farmer...
                l.Add(x);
            }
            var c = f.m_FarmerCarry;
            if (c != null) { if (c.m_CarryObject != null) foreach (var x in c.m_CarryObject) Check(x); Check(lastTemp(c)); }
            var inv = f.m_FarmerInventory;
            if (inv != null && inv.m_Objects != null) foreach (var x in inv.m_Objects) Check(x);
            return l;
        }
        static void DropStrays(Farmer f, List<int> keep)
        {
            foreach (var h in StrayHeld(f))
            {
                if (keep != null && keep.Contains(h.m_UniqueID)) continue;
                if (++StatStrays <= 20) Plugin.Log(h.m_TypeIdentifier + " " + h.m_UniqueID + " was left in the air by " + f.m_TypeIdentifier + " " + f.m_UniqueID + " here (the host no longer has it there): removed");
                Destroy(h);
            }
        }

        static void KeepEngaged(BaseClass b, JSONNode o, BaseClass before)
        {
            var f = b as Farmer;
            if (!f) return;
            int want = o["Engaged"] != null && !o["Engaged"].IsNull ? o["Engaged"].AsInt : -1;
            if (want <= 0)
            {
                // done with it on the host (Load doesn't clear it). End the local Engaged state too: Engaged with no
                // object made FarmerPlayer.AutoAction throw every frame on the joiner (after building something)
                EndLocalEngaged(f);
                if ((object)f.m_EngagedObject != null) f.m_EngagedObject = null;
                return;
            }
            if (f.m_EngagedObject) return;
            var e = before && before.m_UniqueID == want ? before : ObjectTypeList.Instance.GetObjectFromUniqueID(want, false);
            var a = e ? e.GetComponent<Actionable>() : null;
            if (a) { f.m_EngagedObject = a; StatKeptEngaged++; }
        }
        /// The joiner's copy of a farmer left in the Engaged state (the game's Load engages from "Engaged" through
        /// UpdateUniqueIDs; our sync clears the object when the host is done). Back to None, as the game's disengage does.
        public static void EndLocalEngaged(Farmer f)
        {
            if (!f || f.m_State != Farmer.State.Engaged) return;
            try { f.SetState(Farmer.State.None); }
            catch (Exception e) { f.m_State = Farmer.State.None; Plugin.Log("reset engaged state of " + f.m_UniqueID + ": " + e.Message); }
        }

        /// A plant (or anything else the game lets sleep) changed by a host update: wake it. Sleeping objects are drawn
        /// from their plot's merged mesh, which still showed the old look, and only an awake plant re-reads its growth
        /// (a growing tree sets its size in Update from the timer it loaded). It goes back to sleep on its own.
        static void WakeToShow(BaseClass b)
        {
            try { var t = b as TileCoordObject; if (t && t.m_SleepRequested) t.Wake(); }
            catch (Exception e) { Plugin.Log("wake " + b.m_UniqueID + ": " + e.Message); }
        }

        /// The host finished a blueprint: the building it was making is a building of its own now. Our copy is still the
        /// see-through model the blueprint held (the game's EndCreating, which makes it solid, only ran on the host) and it
        /// saves the same text, so the checks below took it as up to date. True when our copy is that leftover.
        static bool FinishedBlueprintLeftover(BaseClass b, JSONNode o)
        {
            if (!(b is Building bl) || !bl.m_Blueprint || b is ConverterFoundation) return false;
            if (ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false) == ObjectType.ConverterFoundation) return false;
            // still inside a live blueprint here: not finished yet (or the host re-sent a part of one)
            var cf = b.transform.parent ? b.transform.parent.GetComponentInParent<ConverterFoundation>() : null;
            return !(cf && cf.m_UniqueID > 0 && cf.m_NewBuilding == bl);
        }

        static void UpsertInner(JSONNode o, int uid, BaseClass b, string raw = null)
        {
            string want = raw ?? o.ToString();
            if (b is Housing hd) DropDeadFolk(hd);   // (or the save below fails and the hut is remade over and over)
            if (b && FinishedBlueprintLeftover(b, o))
            {
                Plugin.Log("finished blueprint " + uid + " " + (string)o["ID"] + ": made anew (our copy was still see-through)");
                Destroy(b); StatRecreated++;
                Create(o);
                return;
            }
            // Already exactly what the host has (e.g. everything the host re-sends right after a join): nothing to do.
            // Rebuilding those (blueprints with their building-to-be, bots carrying things) cost ~700 rebuilds and a
            // second-long stall on a big base, and briefly took the joiner's own character away.
            if (b && applied.TryGetValue(uid, out var ap) && ap.Key == b && ap.Value == StableW(b, want).GetHashCode()
                && !(b.transform.parent && b.transform.parent.GetComponentInParent<BaseClass>())) { StatSame++; StatSameCached++; return; }
            if (b && (bool)b.GetComponent<Savable>() && b.m_TypeIdentifier == ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false)
                && !(b.transform.parent && b.transform.parent.GetComponentInParent<BaseClass>()))
            {
                string mineS;
                try { mineS = Stable(b, SaveObject(b, out _)); }
                catch (Exception e)
                {
                    // our copy is broken (a blueprint whose load stopped half way has no building-to-be, and its Save
                    // throws): every update of it failed until the host removed it. Make it anew from the host's data.
                    Plugin.Log("our copy of " + (string)o["ID"] + " " + uid + " could not be saved (" + e.Message + "): made anew");
                    Destroy(b); StatRecreated++; Count("broken:" + (string)o["ID"], uid);
                    Create(o);
                    return;
                }
                if (mineS == StableW(b, want)) { StatSame++; Applied(b, uid, StableW(b, want)); return; }
            }
            var nested = new List<int>();
            CollectUIDs(want, uid, nested);
            // a blueprint's building-to-be is created by its Load and only named by "NewID"
            if (o["NewID"] != null && !o["NewID"].IsNull && o["NewID"].AsInt > 0) nested.Add(o["NewID"].AsInt);
            if (nested.Count > 0 && b is Housing hs && b.m_TypeIdentifier == ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false) && HousingInPlace(hs, o, want, uid)) return;
            if (nested.Count > 0 && b is Building bi && !(b is Housing) && !bi.m_ParentBuilding
                && b.m_TypeIdentifier == ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false) && BuildingInPlace(bi, o, want, uid, nested)) return;
            if (nested.Count > 0)
            {
                // Children (carried items, nests, contents) are rebuilt by the parent's Load; clear them first.
                foreach (var c in nested)
                {
                    var cb = ObjectTypeList.Instance.GetObjectFromUniqueID(c, false);
                    touchedNested.Add(c);
                    if (!cb || cb == b) continue;
                    // (the host says b has it: take it from wherever our copy shows it; a farmer left holding a dead
                    //  item is cleaned at its next reload, and the late check / digest asks for that reload)
                    var hold = cb.transform.parent ? cb.transform.parent.GetComponentInParent<Farmer>() : null;
                    Destroy(cb);
                    if (hold && hold != b) { ClearHeld(hold, cb); mustVerify.Add(hold.m_UniqueID); Scan.Force(hold.m_UniqueID); }
                }
                // Players and bots pick things up and put them down all the time. Rebuilding them each time made them
                // hard to click and dropped the selection/editor on the joiner; reload the same object instead.
                if (b && b is Farmer && b.m_TypeIdentifier == ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false))
                {
                    try
                    {
                        // what our copy holds that the host's no longer does (used up, put down): remove it too
                        foreach (var h in HeldObjects(b)) if (!nested.Contains(h.m_UniqueID)) Destroy(h);
                        DropStrays(b.GetComponent<Farmer>(), nested);
                        ClearHeld(b.GetComponent<Farmer>());
                        foreach (var c in nested) FreeUid(c);   // what it now holds keeps the host's UID (stale entries made Load pick new ones)
                        LoadFarmer(b, o, want, uid);
                        ClearHeld(b.GetComponent<Farmer>());   // and after: a slot could still point at an item that was just destroyed (a worn hat saved with no ID)
                        ApplyStored(b, o);
                        string kindN = "nested " + (string)o["ID"];
                        if (b.m_UniqueID == uid && TrustInPlace(kindN, uid)) { StatInPlace++; StatNestedInPlace++; StatVerifySkipped++; Applied(b, uid, StableW(b, want)); Unchecked(uid); return; }
                        string got = Stable(b, SaveObject(b, out _));
                        bool okN = b.m_UniqueID == uid && got == StableW(b, want); Verified(kindN, uid, okN);
                        if (okN) { StatInPlace++; Applied(b, uid, StableW(b, want)); StatNestedInPlace++; return; }
                        LogDiff("nested " + (string)o["ID"], StableW(b, want), got);
                    }
                    catch (Exception e) { Plugin.Log("in-place nested load failed for " + o["ID"] + ": " + e.Message); }
                    foreach (var c in nested) { var cb = ObjectTypeList.Instance.GetObjectFromUniqueID(c, false); if (cb && cb != b) Destroy(cb); }
                }
                if (b) { Destroy(b); StatRecreated++; Count("nested:" + (string)o["ID"], uid); }
                else StatCreated++;
                Create(o);
                return;
            }
            if (b && b.transform.parent && b.transform.parent.GetComponentInParent<BaseClass>())
            {
                // Host has this as a free-standing object, but our copy is still a child of something
                // (e.g. a bees nest that fell out of its tree). Detach by rebuilding it on its own.
                var holder = b.transform.parent.GetComponentInParent<BaseClass>();
                Plugin.Log("detaching " + o["ID"] + " " + uid + " from " + holder.m_TypeIdentifier + " " + holder.m_UniqueID);
                // put down by a bot or player: the game's own drop, then the host's data (no rebuild)
                if (holder is Farmer hf && b is Holdable hb && b.m_TypeIdentifier == ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false))
                {
                    try
                    {
                        ClearHeld(hf, b);
                        hb.SendAction(new ActionInfo(ActionType.Dropped, new TileCoord(o["TX"].AsInt, o["TY"].AsInt), hf));
                        if (!(b.transform.parent && b.transform.parent.GetComponentInParent<BaseClass>()))
                        {
                            if (ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) == b) ObjectTypeList.Instance.RemoveActionable(b);
                            b.GetComponent<Savable>().Load(o);
                            b.GetComponent<Savable>().PostLoad();
                            string gotD = Stable(b, SaveObject(b, out _));
                            mustVerify.Add(hf.m_UniqueID); Scan.Force(hf.m_UniqueID);
                            if (b.m_UniqueID == uid && gotD == StableW(b, want)) { StatInPlace++; StatDetachInPlace++; Applied(b, uid, StableW(b, want)); return; }
                            LogDiff("detach " + (string)o["ID"], StableW(b, want), gotD);
                        }
                    }
                    catch (Exception e) { Plugin.Log("in-place detach failed for " + o["ID"] + ": " + e.Message); }
                }
                var tree = holder.GetComponent<MyTree>();
                if (tree && tree.m_BeesNest == b) tree.m_BeesNest = null;
                Destroy(b); StatRecreated++; Count("detach:" + (string)o["ID"], uid);
                Create(o);
                return;
            }
            if (b is Housing hz && b.m_TypeIdentifier == ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false) && HousingInPlace(hz, o, want, uid)) return;   // (its last folk moved out)
            if (b)
            {
                var wantType = ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false);
                var bld = b.GetComponent<Building>();
                bool moved = bld && (bld.m_TileCoord.x != o["TX"].AsInt || bld.m_TileCoord.y != o["TY"].AsInt || bld.m_Rotation != o["Rotation"].AsInt);
                if (b.m_TypeIdentifier == wantType && !moved)
                {
                    try
                    {
                        if (b is Farmer)
                        {
                            // it put something down on the host: drop what our copy still holds before reloading
                            foreach (var h in HeldObjects(b)) Destroy(h);
                            DropStrays(b.GetComponent<Farmer>(), null);
                            ClearHeld(b.GetComponent<Farmer>());
                        }
                        else if (b is Converter cvx && cvx.m_Ingredients != null && cvx.m_Ingredients.Count > 0)
                        {
                            // emptied on the host (used up): Load only adds what the host lists
                            foreach (var h in cvx.m_Ingredients) if (h) Destroy(h);
                            cvx.m_Ingredients.Clear();
                        }
                        if (b is Converter cvq) QuietIdleFor(cvq, o);
                        if (b is Farmer) LoadFarmer(b, o, want, uid);   // (a bot keeps its model and program when unchanged)
                        else
                        {
                            // Savable.Load re-registers the UID (ChangeActionable); unregister first or it allocates a new one.
                            if (ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) == b) ObjectTypeList.Instance.RemoveActionable(b);
                            b.GetComponent<Savable>().Load(o);
                            b.GetComponent<Savable>().PostLoad();
                        }
                        ClearHeld(b.GetComponent<Farmer>());   // and after: a slot could still point at an item that was just destroyed (a worn hat saved with no ID)
                        // plants (and storage) apply part of what they load only on Refresh, as after the game's own load
                        if (!(b is Farmer)) b.GetComponent<Actionable>().SendAction(new ActionInfo(ActionType.Refresh, default(TileCoord)));
                        ApplyStored(b, o);
                        WakeToShow(b);
                        // Load only notes a bird's tree when it has one; one that left its tree on the host kept it here
                        if (b is AnimalBird abd && (o["Tree"] == null || o["Tree"].IsNull || o["Tree"].AsInt == 0)) birdTree(abd) = null;
                        string kindM = "in-place " + (string)o["ID"];
                        if (b.m_UniqueID == uid && TrustInPlace(kindM, uid)) { StatInPlace++; StatVerifySkipped++; Applied(b, uid, StableW(b, want)); Unchecked(uid); return; }
                        string got = Stable(b, SaveObject(b, out _));
                        bool okM = b.m_UniqueID == uid && got == StableW(b, want); Verified(kindM, uid, okM);
                        if (okM) { StatInPlace++; Applied(b, uid, StableW(b, want)); return; }
                        LogDiff((string)o["ID"], StableW(b, want), got);
                    }
                    catch (Exception e) { Plugin.Log("in-place load failed for " + o["ID"] + ": " + e.Message); }
                }
                Count((string)o["ID"], uid);
                if (b) Destroy(b);
                StatRecreated++;
            }
            else StatCreated++;
            Create(o);
        }

        public static int StatNestedInPlace, StatHousingInPlace;

        /// Settlement huts save their folk inside them, and folk change all the time (energy, timers), so every hut
        /// changed every scan and was rebuilt with its folk. Update the hut and each of its folk in place instead,
        /// as long as the same folk live there.
        public static int StatBuildingInPlace, StatSameCached, StatDetachInPlace;
        public static ConverterFoundation InPlaceFoundation;   // its Load must keep the building-to-be it has
        /// Buildings with contents (storage stacks, machines holding ingredients) were destroyed and rebuilt on every
        /// change: a stack's count went up by one, a bench got an ingredient. ~380 rebuilds in 3 minutes on a big base,
        /// each a pile of new objects (and the old ones' garbage). Reload the same building instead: its levels in
        /// place, its ingredients replaced. Anything else nested (unknown contents) still takes the rebuild.
        /// Why a building could not be updated in place (once per type and reason in the diagnostics log; the 0.12.36
        /// logs showed blueprint rebuilds with no reason).
        static readonly HashSet<string> noLogged = new HashSet<string>();
        static bool No(JSONNode o, string why)
        {
            string k = (string)o["ID"] + ": " + why;
            if (noLogged.Add(k)) Diag.Log("in-place update of building " + k + ": rebuilt instead");
            return false;
        }
        static bool BuildingInPlace(Building bld, JSONNode o, string want, int uid, List<int> nested)
        {
            try
            {
                // moved or turned on the host: that needs the map updated, which a rebuild does
                if (bld.m_TileCoord.x != o["TX"].AsInt || bld.m_TileCoord.y != o["TY"].AsInt || bld.m_Rotation != o["Rotation"].AsInt) return No(o, "moved or turned");
                var lv = o["Levels"]; var lvArr = lv != null && !lv.IsNull ? lv.AsArray : null;
                var ing = o["IngredientsItems"]; var ingArr = ing != null && !ing.IsNull ? ing.AsArray : null;
                var known = new HashSet<int>();
                void Add(JSONNode e) { int u = e["UID"].AsInt; if (u > 0) known.Add(u); var l = new List<int>(); CollectUIDs(e.ToString(), u, l); foreach (var x in l) known.Add(x); }
                if (lvArr != null) foreach (JSONNode e in lvArr) Add(e);
                if (ingArr != null) foreach (JSONNode e in ingArr) Add(e);
                var cf = bld as ConverterFoundation;
                int newId = cf && o["NewID"] != null && !o["NewID"].IsNull ? o["NewID"].AsInt : 0;
                if (newId > 0) known.Add(newId);
                if (cf && (cf.m_Levels != null && cf.m_Levels.Count > 0)) return No(o, "blueprint with levels");
                foreach (var n in nested) if (!known.Contains(n)) return No(o, "other contents");   // something else inside
                // the levels must be the same buildings, in the same order
                int nl = lvArr != null ? lvArr.Count : 0;
                int have = bld.m_Levels != null ? bld.m_Levels.Count : 0;
                if (nl != have) return No(o, "level count");
                for (int i = 0; i < nl; i++)
                {
                    var l = bld.m_Levels[i];
                    if (!l || l.m_UniqueID != lvArr[i]["UID"].AsInt) return No(o, "different levels");
                    var lnest = new List<int>(); CollectUIDs(lvArr[i].ToString(), l.m_UniqueID, lnest);
                    if (lnest.Count > 0) return No(o, "level with contents");
                }
                if (cf)
                {
                    // a blueprint keeps its building-to-be (replacing it made the game's Load throw part-way); a
                    // different one means a rebuild. Load from idle: leaving "building" runs the stage-finished code.
                    var nbd = cf.m_NewBuilding;
                    if (!nbd || nbd.m_UniqueID != newId || ObjectTypeList.Instance.GetIdentifierFromSaveName(o["New"], false) != nbd.m_TypeIdentifier) return No(o, "different building-to-be");
                }
                var cv = bld as Converter;
                if (ingArr != null && ingArr.Count > 0 && !cv) return No(o, "ingredients on a non-converter");
                if (cv && !cf) QuietIdleFor(cv, o);   // see QuietIdle: Load's SetState would otherwise finish the conversion here
                if (cv && cv.m_Ingredients != null)
                {
                    foreach (var h in cv.m_Ingredients) if (h) Destroy(h);
                    cv.m_Ingredients.Clear();
                }
                // the host put these in: our copy can still show them in a bot's hands or on the ground (that copy kept
                // the UID, so the building's load gave its item a temporary one, the check failed and the building was
                // rebuilt, whose load then hit "Plot x,y already contains object ...": the red error box)
                if (ingArr != null) foreach (JSONNode e in ingArr) { int u = e["UID"].AsInt; if (u > 0) TakeInto(u, bld); }
                if (cf)
                {
                    QuietIdleFor(cf, o); InPlaceFoundation = cf;   // load from idle: leaving "building" runs the stage-finished code
                    // its Load registers the building-to-be under NewID again: take it out first (else "same key" part-way)
                    if (ObjectTypeList.Instance.GetObjectFromUniqueID(newId, false) == cf.m_NewBuilding) ObjectTypeList.Instance.RemoveActionable(cf.m_NewBuilding);
                }
                if (ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) == bld) ObjectTypeList.Instance.RemoveActionable(bld);
                try { bld.GetComponent<Savable>().Load(o); } finally { InPlaceFoundation = null; }
                bld.GetComponent<Savable>().PostLoad();
                // the game's Load caps Stage at (stages - 1); the host saves "all stages done" for the moment a build
                // completes, so the capped copy never matched and the blueprint was rebuilt right before it turned into
                // the finished building (most of the joiner's rebuilds on BRAVO)
                if (cf && o["Stage"] != null && !o["Stage"].IsNull) cf.m_Stage = o["Stage"].AsInt;
                // an item that still came out with a temporary UID gets the host's (else the check fails and the
                // building is rebuilt)
                if (cv && ingArr != null && cv.m_Ingredients != null)
                    for (int i = 0; i < ingArr.Count && i < cv.m_Ingredients.Count; i++)
                    {
                        var ingObj = cv.m_Ingredients[i]; int wantU = ingArr[i]["UID"].AsInt;
                        if (ingObj && wantU > 0 && ingObj.m_UniqueID != wantU) Rekey(ingObj, wantU, bld);
                    }
                for (int i = 0; i < nl; i++)
                {
                    var l = bld.m_Levels[i];
                    if (ObjectTypeList.Instance.GetObjectFromUniqueID(l.m_UniqueID, false) == l) ObjectTypeList.Instance.RemoveActionable(l);
                    // a level's Load puts it on its tile at ground height: a stack of crates collapsed into one on the
                    // joiner at every count change. Put it back at its height in the stack, as the game's stacking does
                    // (the base's height, plus each level's below it, when it stacks).
                    var stackedAt = l.transform.position;
                    l.GetComponent<Savable>().Load(lvArr[i]);
                    l.GetComponent<Savable>().PostLoad();
                    if (l.CanStack())
                    {
                        float up = bld.m_LevelHeight;
                        if (bld.CanStack()) for (int j = 0; j < i; j++) up += bld.m_Levels[j].m_LevelHeight;
                        stackedAt = l.transform.position; stackedAt.y = bld.transform.position.y + up;
                    }
                    l.transform.position = stackedAt;
                }
                ApplyStored(bld, o);
                string kindB = "building " + (string)o["ID"];
                if (bld.m_UniqueID == uid && TrustInPlace(kindB, uid)) { StatInPlace++; StatBuildingInPlace++; StatVerifySkipped++; Applied(bld, uid, StableW(bld, want)); Unchecked(uid); return true; }
                string got = Stable(bld, SaveObject(bld, out _));
                bool okB = bld.m_UniqueID == uid && got == StableW(bld, want); Verified(kindB, uid, okB);
                if (okB) { StatInPlace++; Applied(bld, uid, StableW(bld, want)); StatBuildingInPlace++; return true; }
                LogDiff("building " + (string)o["ID"], StableW(bld, want), got);
            }
            catch (Exception e)
            {
                Plugin.Log("in-place building load failed for " + o["ID"] + ": " + e.Message);
                // a blueprint whose building-to-be is no longer registered can't be removed cleanly by the rebuild
                if (bld is ConverterFoundation cf2 && cf2.m_NewBuilding && !ObjectTypeList.Instance.GetObjectFromUniqueID(cf2.m_NewBuilding.m_UniqueID, false))
                    try { ObjectTypeList.Instance.ChangeActionable(cf2.m_NewBuilding, cf2.m_NewBuilding.m_UniqueID); } catch { }
            }
            return false;
        }

        /// Folk load their state into a waiting field that only a Refresh applies, and a Refresh would also add them to
        /// their hut again; huts' folk came back "idle" on the joiner (the hut then never matched and kept being
        /// rebuilt). Apply the state directly.
        static readonly System.Reflection.MethodInfo folkSetState = HarmonyLib.AccessTools.Method(typeof(Folk), "SetState");
        static void ApplyFolkStates(Housing h, JSONNode o)
        {
            try
            {
                var arr = o["Folks"]; if (arr == null || arr.IsNull) return;
                foreach (JSONNode fj in arr.AsArray)
                {
                    var f = ObjectTypeList.Instance.GetObjectFromUniqueID(fj["UID"].AsInt, false) as Folk;
                    if (!f) continue;
                    var st = (Folk.State)fj["ST"].AsInt;
                    if (f.m_State != st && folkSetState != null) folkSetState.Invoke(f, new object[] { st });
                }
            }
            catch (Exception e) { Plugin.Log("folk states: " + e.Message); }
        }

        static readonly AccessTools.FieldRef<Folk, Clothing[]> folkClothes = AccessTools.FieldRefAccess<Folk, Clothing[]>("m_Clothes");
        static readonly System.Reflection.FieldInfo[] folkItems =
        {
            AccessTools.Field(typeof(Folk), "m_Toy"), AccessTools.Field(typeof(Folk), "m_Medicine"),
            AccessTools.Field(typeof(Folk), "m_Education"), AccessTools.Field(typeof(Folk), "m_Art"),
        };
        /// What a folk wears or was given (clothes, toy, medicine, education, art) removed, as the folk's own removal
        /// does, so its Load can put the host's back without leaving the old ones around.
        static void ClearFolkItems(Folk f)
        {
            var cl = folkClothes(f);
            if (cl != null)
                for (int i = 0; i < cl.Length; i++) { var c = cl[i]; cl[i] = null; if (c) Destroy(c); }
            foreach (var fi in folkItems)
            {
                if (fi == null) continue;
                var x = fi.GetValue(f) as BaseClass;
                fi.SetValue(f, null);
                if (x) { x.transform.SetParent(null); Destroy(x); }
            }
        }

        static bool HousingInPlace(Housing h, JSONNode o, string want, int uid)
        {
            try
            {
                var arr = o["Folks"].AsArray;
                int n = arr != null ? arr.Count : 0;
                if (h.m_Folks == null) return false;
                h.m_Folks.RemoveAll(f => !f);
                var wantUids = new HashSet<int>();
                for (int i = 0; i < n; i++) wantUids.Add(arr[i]["UID"].AsInt);
                // folk that moved out on the host: let them out here too (if the host has them elsewhere, that comes as
                // its own update; if they're gone, the digest removes them)
                foreach (var f in new List<Folk>(h.m_Folks)) if (!wantUids.Contains(f.m_UniqueID)) h.ReleaseFolk(f);
                // the hut itself, without re-creating its folk
                var shell = JSON.Parse(want); shell["Folks"] = new JSONArray();
                if (ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) == h) ObjectTypeList.Instance.RemoveActionable(h);
                h.GetComponent<Savable>().Load(shell);
                h.GetComponent<Savable>().PostLoad();
                var order = new List<Folk>();
                for (int i = 0; i < n; i++)
                {
                    int fu = arr[i]["UID"].AsInt;
                    var f = ObjectTypeList.Instance.GetObjectFromUniqueID(fu, false) as Folk;
                    bool inHut = f && h.m_Folks.Contains(f);
                    // A folk's Load makes its clothes, toy, medicine, education and art anew and never removes what it
                    // already wears. Reloading a folk in a toga made a second toga, which could not take the host's UID
                    // (the first still held it): the hut never matched and every hut was remade about once a second
                    // (0.14.0, as soon as folk got clothes). What it wears goes first, and whatever our copy still has
                    // under those UIDs elsewhere.
                    if (f) ClearFolkItems(f);
                    var items = new List<int>(); CollectUIDs(arr[i].ToString(), fu, items);
                    foreach (var u in items) FreeUid(u);
                    // moved in from another hut (an upgrade to a bigger house, or carried over): out of that hut's list
                    if (f && f.m_Housing && f.m_Housing != h) LeaveHousing(f);
                    if (!f)
                    {
                        // moved in on the host: a new one here (folk that already exist elsewhere are reused below)
                        FreeUid(fu);
                        var nb = ObjectTypeList.Instance.CreateObjectFromSaveName(arr[i], Vector3.zero, Quaternion.identity);
                        f = nb ? nb.GetComponent<Folk>() : null;
                        if (!f) return false;
                    }
                    if (ObjectTypeList.Instance.GetObjectFromUniqueID(f.m_UniqueID, false) == f) ObjectTypeList.Instance.RemoveActionable(f);
                    f.GetComponent<Savable>().Load(arr[i]);
                    if (!inHut) h.AddFolk(f);
                    order.Add(f);
                }
                // the host's order (the last one is the one you see)
                if (order.Count == h.m_Folks.Count)
                {
                    h.m_Folks.Clear(); h.m_Folks.AddRange(order);
                    for (int i = 0; i < order.Count; i++) order[i].Show(i == order.Count - 1);
                }
                ApplyFolkStates(h, o);
                string got = Stable(h, SaveObject(h, out _));
                if (h.m_UniqueID == uid && got == StableW(h, want)) { StatInPlace++; Applied(h, uid, StableW(h, want)); StatHousingInPlace++; return true; }
                LogDiff("housing " + (string)o["ID"], StableW(h, want), got);
            }
            catch (Exception e) { Plugin.Log("in-place housing load failed for " + o["ID"] + ": " + e.Message); }
            return false;
        }

        /// Empty a farmer's hands, pockets, upgrades and clothes lists (their objects were destroyed just before)
        /// so its Load can fill them from the host's JSON without duplicates.
        /// Not (or no longer) held by f: destroyed, or now in someone else's hands (another update, or the joiner's
        /// own screen, moved it first).
        static bool NotHeldBy(Holdable x, Farmer f)
        {
            if (!x || x.m_UniqueID == -1) return true;
            var hold = x.transform.parent ? x.transform.parent.GetComponentInParent<Farmer>() : null;   // (upgrades like a backpack hold items too: only another farmer counts)
            return hold && hold != f;
        }
        static void ClearHeld(Farmer f, BaseClass gone = null)
        {
            if (!f) return;
            // gone, or no longer registered (destroyed: removed at the end of the frame; and the game pools objects, so
            // "destroyed this update" can't be used, a Load may have taken the same object back with a new UID)
            bool Drop(Holdable x) => NotHeldBy(x, f) || (gone && x == gone) || (x && ObjectTypeList.Instance.GetObjectFromUniqueID(x.m_UniqueID, false) != x);
            // carried items always sit under the farmer (carry roots); one that is no longer under it went into a building,
            // storage or onto the ground on the host, but stayed in the carry list here (0.12.36: a bot then saved four
            // sticks where the host had three, and was rebuilt)
            try { f.m_FarmerCarry.m_CarryObject.RemoveAll(x => Drop(x) || !x.transform.IsChildOf(f.transform)); } catch { }
            foreach (var comp in new Component[] { f.m_FarmerInventory, f.GetComponent<FarmerUpgrades>(), f.GetComponent<FarmerClothes>() })
            {
                if (!comp) continue;
                foreach (var fld in comp.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                {
                    if (fld.FieldType == typeof(List<Holdable>))
                    {
                        var l = fld.GetValue(comp) as List<Holdable>;
                        l?.RemoveAll(x => Drop(x));
                    }
                    else if (fld.FieldType == typeof(Holdable[]))
                    {
                        var a = fld.GetValue(comp) as Holdable[];
                        if (a != null) for (int i = 0; i < a.Length; i++) if (a[i] != null && Drop(a[i])) a[i] = null;
                    }
                }
            }
        }

        /// Load only adds a bot's running script, fail-jump stack and instructions; clear them so a reload replaces them.
        /// A storage's count is loaded into a temporary and only made real by a Refresh, which the game skips for a
        /// storage that sits in another building (and Refresh isn't sent at all for an in-place update). Those kept the
        /// old count on the joiner, failed the in-place check and were rebuilt over and over. Take the host's count.
        static readonly HarmonyLib.AccessTools.FieldRef<Storage, int> tempStored = HarmonyLib.AccessTools.FieldRefAccess<Storage, int>("m_TempStored");
        static void ApplyStored(BaseClass b, JSONNode o)
        {
            void One(Storage st, JSONNode n)
            {
                if (!st || n == null || n["Stored"] == null || n["Stored"].IsNull) return;
                int want = n["Stored"].AsInt;
                // the loaded count waits in m_TempStored for a Refresh; left there, a later Refresh put the old
                // count back (a storage drifting below the host's by one or two). Always clear it.
                tempStored(st) = 0;
                if (st.m_Stored == want) return;
                Diag.Log("stored " + st.m_UniqueID + ": " + st.m_Stored + " -> " + want);
                st.m_Stored = want;
                st.UpdateStored();
            }
            try
            {
                One(b.GetComponent<Storage>(), o);
                var lv = o["Levels"];
                if (lv != null && !lv.IsNull)
                    foreach (JSONNode l in lv.AsArray)
                    {
                        var lb = ObjectTypeList.Instance.GetObjectFromUniqueID(l["UID"].AsInt, false);
                        if (lb) One(lb.GetComponent<Storage>(), l);
                    }
            }
            catch (Exception e) { Plugin.Log("apply stored: " + e.Message); }
        }

        static readonly HarmonyLib.AccessTools.FieldRef<AnimalBird, MyTree> birdTree = HarmonyLib.AccessTools.FieldRefAccess<AnimalBird, MyTree>("m_CurrentTree");

        /// A converter's Load ends with SetState(saved state). Going from Converting to Converting runs EndConverting
        /// on our copy: it destroys the ingredients just loaded (a workbench came back empty and was rebuilt), counts a
        /// blueprint stage, and fires the mods' "converter complete" callback on the joiner. Put it back to Idle first,
        /// as a fresh copy would be, stopping the working sound it would otherwise leave playing.
        static readonly Dictionary<Type, System.Reflection.FieldInfo> soundField = new Dictionary<Type, System.Reflection.FieldInfo>();
        /// QuietIdle, unless the host has the machine in the state ours is in: then it stays as it is (its Load's
        /// SetState to that same state does nothing on the joiner, P_ClientSameState). Putting a working machine to
        /// idle and back at every update of it restarted it each time: its effects were made again and again (a blueprint
        /// or bot assembler a joiner was using threw out dust all the time) and its sound and stance started over.
        static void QuietIdleFor(Converter c, JSONNode o)
        {
            if (!c) return;
            int want = o != null && o["State"] != null && !o["State"].IsNull ? o["State"].AsInt : 0;
            if ((int)c.m_State == want) return;
            QuietIdle(c);
        }

        static void QuietIdle(Converter c)
        {
            if (!c || c.m_State == Converter.State.Idle) return;
            if (c.m_State == Converter.State.Converting) MachineAnim.Rest(c);   // stand as it did before it started working
            MachineFx.Stop(c);   // and the effects it made as it started (the game's "finished" code isn't run here)
            try
            {
                var t = c.GetType();
                if (!soundField.TryGetValue(t, out var f))
                {
                    for (var tt = t; tt != null && f == null; tt = tt.BaseType)
                        f = tt.GetField("m_PlaySound", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly);
                    soundField[t] = f;
                }
                if (f != null && f.GetValue(c) is PlaySound ps) { AudioManager.Instance.StopEvent(ps); f.SetValue(c, null); }
            }
            catch (Exception e) { Plugin.Log("quiet idle: " + e.Message); }
            c.m_State = Converter.State.Idle;
        }

        // ---- joiner: a bot's reload without remaking what didn't change ----
        // Every host update of a bot (it picked something up, its state or energy changed: ~50 a second with 170 bots)
        // reloaded it whole. The game's Worker.Load then rebuilds the bot's model (frame, head and drive put together and
        // their meshes combined anew, a new collider) and reloads and re-processes its whole program, each time. That was
        // most of the joiner's time and garbage in a big base, and the garbage collections it caused were the stutter
        // left in 0.14.1. When the host's data has the same parts (and upgrades and clothes) and the same program (the
        // line it is on aside: that comes as "ip") as what our copy last loaded, the model and the program are kept and
        // the rest is loaded as before.
        static readonly Dictionary<int, KeyValuePair<Worker, int>> lookOf = new Dictionary<int, KeyValuePair<Worker, int>>();
        static readonly Dictionary<int, KeyValuePair<Worker, int>> programOf = new Dictionary<int, KeyValuePair<Worker, int>>();
        public static Worker KeepModel, KeepProgram;
        public static int StatModelKept, StatProgramKept;

        /// The text of a key's value in an object's saved text (an object or array whole), or "" (also when the key
        /// is there more than once: a bot held by this one would have its own).
        static string Section(string raw, string key)
        {
            int i = raw.IndexOf(key, StringComparison.Ordinal);
            if (i < 0 || raw.IndexOf(key, i + key.Length, StringComparison.Ordinal) >= 0) return "";
            int s = i + key.Length;
            if (s >= raw.Length || (raw[s] != '{' && raw[s] != '[')) return "";
            int depth = 0; bool str = false;
            for (int k = s; k < raw.Length; k++)
            {
                char ch = raw[k];
                if (str) { if (ch == '\\') k++; else if (ch == '"') str = false; continue; }
                if (ch == '"') { str = true; continue; }
                if (ch == '{' || ch == '[') depth++;
                else if ((ch == '}' || ch == ']') && --depth == 0) return raw.Substring(s, k - s + 1);
            }
            return "";
        }
        static int LookSig(JSONNode o, string raw)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + ((string)o["FM"] ?? "").GetHashCode();
                h = h * 31 + ((string)o["HD"] ?? "").GetHashCode();
                h = h * 31 + ((string)o["DV"] ?? "").GetHashCode();
                h = h * 31 + Section(raw, "\"Up\":").GetHashCode();
                h = h * 31 + Section(raw, "\"Clothes\":").GetHashCode();
                return h;
            }
        }
        static int ProgramSig(string raw)
        {
            string s = Section(raw, "\"Interpreter\":");
            if (s.Length == 0) return 0;
            if (s.IndexOf("\"Instruction\":", StringComparison.Ordinal) >= 0) s = Instruction.Replace(s, "");
            return s.GetHashCode() | 1;   // (never 0: 0 means "unknown")
        }
        static bool SameAsLast(Dictionary<int, KeyValuePair<Worker, int>> d, int uid, Worker w, int sig) =>
            sig != 0 && d.TryGetValue(uid, out var kv) && kv.Key == w && kv.Value == sig;

        /// The reload of a farmer in place: a bot keeps its model and its program when the host's data has the same.
        static void LoadFarmer(BaseClass b, JSONNode o, string raw, int uid)
        {
            var w = Coop.Role == Role.Client ? b as Worker : null;
            int ls = 0, ps = 0;
            bool keepModel = false, keepProg = false;
            if (w)
            {
                ls = LookSig(o, raw); ps = ProgramSig(raw);
                keepModel = SameAsLast(lookOf, uid, w, ls);
                keepProg = SameAsLast(programOf, uid, w, ps);
            }
            if (!keepProg) ResetRuntime(b);
            if (ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false) == b) ObjectTypeList.Instance.RemoveActionable(b);
            var engKeep = (b as Farmer) ? ((Farmer)b).m_EngagedObject : null;
            KeepModel = keepModel ? w : null; KeepProgram = keepProg ? w : null;
            try
            {
                b.GetComponent<Savable>().Load(o);
                KeepEngaged(b, o, engKeep);
                b.GetComponent<Savable>().PostLoad();
            }
            finally { KeepModel = null; KeepProgram = null; }
            if (keepModel) StatModelKept++;
            if (keepProg) StatProgramKept++;
            if (w) { lookOf[uid] = new KeyValuePair<Worker, int>(w, ls); programOf[uid] = new KeyValuePair<Worker, int>(w, ps); }
        }

        static void ResetRuntime(BaseClass b)
        {
            var w = b as Worker;
            if (!w || w.m_WorkerInterpreter == null) return;
            try
            {
                var t = Traverse.Create(w.m_WorkerInterpreter);
                t.Field("m_CurrentScript").SetValue(null);
                t.Field("m_FailJumpStack").GetValue<System.Collections.IList>()?.Clear();
                w.m_WorkerInterpreter.m_HighInstructions.m_List.Clear();
            }
            catch (Exception e) { Plugin.Log("reset bot runtime: " + e.Message); }
        }

        static readonly HashSet<string> diffLogged = new HashSet<string>();
        static void LogDiff(string type, string want, string got)
        {
            int i = 0; while (i < want.Length && i < got.Length && want[i] == got[i]) i++;
            // one log line per object type and differing field (the key just before the first difference)
            int q = want.LastIndexOf("\":", Math.Min(i, want.Length - 1), StringComparison.Ordinal); int q0 = q > 0 ? want.LastIndexOf('"', q - 1) : -1;
            string field = q0 >= 0 ? want.Substring(q0 + 1, q - q0 - 1) : "?";
            if (!diffLogged.Add(type + "." + field)) return;
            Diag.Log("in-place update of " + type + " didn't match (field " + field + "): rebuilt instead");
            int from = Math.Max(0, i - 60);
            Plugin.Log("in-place mismatch " + type + " at " + i + "\n  want: " + want.Substring(from, Math.Min(200, want.Length - from)) + "\n  got:  " + got.Substring(from, Math.Min(200, got.Length - from)));
        }

        public static int StatUidFixes, StatStaleUids;
        static Dictionary<int, BaseClass> uidList;
        /// Drop a registry entry for this UID if it belongs to nothing live (or we were told to clear it).
        static void FreeUid(int uid)
        {
            if (uidList == null) uidList = Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDList").GetValue<Dictionary<int, BaseClass>>();
            if (uidList == null || !uidList.TryGetValue(uid, out var held))
            {
                // nothing registered, but a plot can still list an object under it (one that changed UID or went back
                // to the game's pool while on the map): the next object placed there with this UID hit "Plot x,y
                // already contains object ..." (the game's red error box) and its load stopped half way
                int n = SweepPlots(uid);
                if (n > 0 && ++StatStalePlot <= 30) Plugin.Log("freed stale plot entry for UID " + uid);
                return;
            }
            if (held && held.gameObject.activeInHierarchy && held.m_UniqueID == uid) { Destroy(held); if (!uidList.ContainsKey(uid)) { SweepPlots(uid); return; } }
            uidList.Remove(uid);
            var ids = Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDs").GetValue<Dictionary<BaseClass, int>>();
            if (ids != null && (object)held != null) ids.Remove(held);
            StatStaleUids++;
            SweepPlots(uid);
            if (StatStaleUids <= 50) Plugin.Log("freed stale UID " + uid + " (held by " + ((object)held == null ? "nothing" : held ? held.m_TypeIdentifier + (held.gameObject.activeInHierarchy ? "" : ", inactive") : "a destroyed object") + ")");
        }
        public static int StatStalePlot, StatTakenInto, StatOrphans, StatPlotDupes;

        /// The host says item `u` is now inside `into` (a machine's ingredient, a blueprint's material). Whatever our
        /// copy still has under that UID somewhere else (in a bot's hands, on the ground) goes, as the host's did.
        static void TakeInto(int u, BaseClass into)
        {
            var cb = ObjectTypeList.Instance.GetObjectFromUniqueID(u, false);
            if (cb && cb != into && !cb.transform.IsChildOf(into.transform))
            {
                var hold = cb.transform.parent ? cb.transform.parent.GetComponentInParent<Farmer>() : null;
                Destroy(cb);
                if (hold) { ClearHeld(hold, cb); mustVerify.Add(hold.m_UniqueID); Scan.Force(hold.m_UniqueID); }
                if (++StatTakenInto <= 20) Plugin.Log(cb.m_TypeIdentifier + " " + u + " went into " + into.m_TypeIdentifier + " " + into.m_UniqueID + " on the host: removed our copy" + (hold ? " from " + hold.m_TypeIdentifier + " " + hold.m_UniqueID + "'s hands" : ""));
            }
            FreeUid(u);
        }

        /// Give `b` the host's UID `want` (it was loaded with a temporary one because the UID was still taken here).
        static void Rekey(BaseClass b, int want, BaseClass inside)
        {
            try
            {
                var other = ObjectTypeList.Instance.GetObjectFromUniqueID(want, false);
                if (other && other != b)
                {
                    var hold = other.transform.parent ? other.transform.parent.GetComponentInParent<Farmer>() : null;
                    Destroy(other);
                    if (hold) { ClearHeld(hold, other); mustVerify.Add(hold.m_UniqueID); Scan.Force(hold.m_UniqueID); }
                }
                if (ObjectTypeList.Instance.GetObjectFromUniqueID(b.m_UniqueID, false) == b) ObjectTypeList.Instance.RemoveActionable(b);
                FreeUid(want);
                ObjectTypeList.Instance.ChangeActionable(b, want);
                StatUidFixes++;
                if (StatUidFixes <= 30) Plugin.Log("gave " + b.m_TypeIdentifier + " in " + inside.m_TypeIdentifier + " " + inside.m_UniqueID + " the host's UID " + want + (b.m_UniqueID == want ? "" : " (failed, has " + b.m_UniqueID + ")"));
            }
            catch (Exception e) { Plugin.Log("rekey " + want + ": " + e.Message); }
        }

        // Objects a plot listed under a UID that something new took (see P_ClientPlotNoDuplicate): removed after the
        // batch if the new one kept the UID.
        static readonly List<TileCoordObject> orphans = new List<TileCoordObject>();
        public static void Orphan(TileCoordObject o) { if (o && !orphans.Contains(o)) orphans.Add(o); }
        static void SweepOrphans()
        {
            if (orphans.Count == 0) return;
            var l = new List<TileCoordObject>(orphans); orphans.Clear();
            foreach (var o in l)
            {
                try
                {
                    if (!o || o.m_UniqueID <= 0) continue;
                    var owner = ObjectTypeList.Instance.GetObjectFromUniqueID(o.m_UniqueID, false);
                    if (owner == o || !owner) continue;   // still the one registered: the new copy is the odd one (a rebuild sorts that out)
                    var holdF = o.transform.parent ? o.transform.parent.GetComponentInParent<Farmer>() : null;
                    var cfo = o.transform.parent ? o.transform.parent.GetComponentInParent<ConverterFoundation>() : null;
                    if (o is Holdable)
                    {
                        Destroy(o);
                        if (holdF) { ClearHeld(holdF, o); mustVerify.Add(holdF.m_UniqueID); Scan.Force(holdF.m_UniqueID); }
                    }
                    else if (o is Building ob && cfo && cfo.m_NewBuilding != ob) o.StopUsing();   // a blueprint's replaced building-to-be
                    else { Plugin.Log("left an extra copy of " + o.m_TypeIdentifier + " " + o.m_UniqueID + " (the digest removes it)"); continue; }
                    if (++StatOrphans <= 30) Plugin.Log("removed our second copy of " + o.m_TypeIdentifier + " " + o.m_UniqueID + (holdF ? " (held by " + holdF.m_UniqueID + ")" : ""));
                }
                catch (Exception e) { Plugin.Log("orphan cleanup: " + e.Message); }
            }
        }

        /// A new building-to-be for blueprint `cf` takes UID `uid`: whatever our copy still has under it (the finished
        /// building from an earlier update, a leftover) is stale, as the host says it is this blueprint's.
        public static void ClearForNewBuilding(ConverterFoundation cf, int uid)
        {
            try
            {
                var other = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
                if (other && other != cf && other != cf.m_NewBuilding)
                {
                    Plugin.Log("blueprint " + cf.m_UniqueID + ": removed our older copy of its building-to-be " + other.m_TypeIdentifier + " " + uid);
                    Destroy(other);
                }
                FreeUid(uid);
            }
            catch (Exception e) { Plugin.Log("clear for building-to-be " + uid + ": " + e.Message); }
        }

        /// Take this UID out of every plot's object lists. Returns how many entries went.
        static int SweepPlots(int uid)
        {
            int n = 0;
            var pm = PlotManager.Instance;
            if (!pm || pm.m_Plots == null) return 0;
            foreach (var p in pm.m_Plots)
                if (p && p.m_Objects != null && p.m_Objects.TryGetValue(uid, out var po))
                {
                    p.m_Objects.Remove(uid); n++;
                    if (p.m_ObjectDictionary != null && (object)po != null) foreach (var l in p.m_ObjectDictionary.Values) l.Remove(po);
                    if ((object)po != null && po && po.m_Plot == p)
                    {
                        // its own later removal must not take the new one's entry; and the tile no longer lists it
                        try { pm.m_TileObjects[po.m_TileCoord.GetIndex()].Remove(po); } catch { }
                        po.m_Plot = null;
                    }
                }
            return n;
        }

        static void CleanupUid(int uid)
        {
            try
            {
                var half = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
                if (half) { try { half.StopUsing(); } catch { } }
                var list = Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDList").GetValue<Dictionary<int, BaseClass>>();
                if (list != null && list.TryGetValue(uid, out var still))
                {
                    list.Remove(uid);
                    var ids = Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDs").GetValue<Dictionary<BaseClass, int>>();
                    if (still && ids != null) ids.Remove(still);
                }
                Plugin.Log("cleaned up half-created object " + uid);
            }
            catch (Exception e) { Plugin.Log("cleanup " + uid + ": " + e.Message); }
        }

        static void Count(string k, int uid = -1)
        {
            RecreatedByType[k] = RecreatedByType.TryGetValue(k, out int c) ? c + 1 : 1;
            RecreatedByTypeWindow[k] = RecreatedByTypeWindow.TryGetValue(k, out int w) ? w + 1 : 1;
            if (uid >= 0) { RecreatedUid[uid] = RecreatedUid.TryGetValue(uid, out int u) ? u + 1 : 1; if (Diag.On) Diag.Log("rebuilt " + k + "#" + uid + " (could not update in place)"); }
        }
        public static readonly Dictionary<string, int> RecreatedByTypeWindow = new Dictionary<string, int>();   // diagnostics: last 10 s
        public static readonly Dictionary<int, int> RecreatedUid = new Dictionary<int, int>();

        // Only saved objects count: they start {"ID":"<type>","UID":n. A bot's program also names objects by "UID"
        // (the workbench or storage an instruction uses); taking those as the bot's children made every bot update
        // destroy the buildings its program uses (hundreds missing after a join on a big base, endless re-requests).
        static readonly System.Text.RegularExpressions.Regex UidRx = new System.Text.RegularExpressions.Regex("\\{\\s*\"ID\"\\s*:\\s*\"[^\"]*\"\\s*,\\s*\"UID\"\\s*:\\s*(-?\\d+)");
        /// All UIDs mentioned in the object's JSON except its own (one occurrence of the root UID is skipped).
        public static void CollectUIDs(string json, int rootUid, List<int> into)
        {
            bool skipped = false;
            foreach (System.Text.RegularExpressions.Match m in UidRx.Matches(json))
            {
                int u = int.Parse(m.Groups[1].Value);
                if (u == rootUid && !skipped) { skipped = true; continue; }
                if (u > 0) into.Add(u);
            }
        }

        public static BaseClass Create(JSONNode o)
        {
            int uid = o["UID"].AsInt;
            var type = ObjectTypeList.Instance.GetIdentifierFromSaveName(o["ID"], false);
            if (type == ObjectTypeList.m_Total) { Plugin.Log("unknown type " + o["ID"]); return null; }
            // A client-local object may hold this UID (spawn effects etc). Host wins.
            var clash = ObjectTypeList.Instance.GetObjectFromUniqueID(uid, false);
            if (clash) Destroy(clash);
            FreeUid(uid);   // also entries left by objects Unity destroyed with their parent (never unregistered)
            // the same for what it holds (a bot carrying an item our copy still has lying on the ground)
            var kids = new List<int>(); CollectUIDs(o.ToString(), uid, kids);
            foreach (var k in kids)
            {
                var kb = ObjectTypeList.Instance.GetObjectFromUniqueID(k, false);
                if (kb) Destroy(kb);
                FreeUid(k);
            }
            HostKnown.Add(uid);
            BaseClass b = null;
            try { b = WithIndicatorsActive(() => ObjectTypeList.Instance.CreateObjectFromSaveName(o, Vector3.zero, Quaternion.identity)); }
            catch
            {
                // Don't leave a half-built object holding the UID (every later create would fail with "same key").
                CleanupUid(uid);
                throw;
            }
            if (!b) return null;
            b.GetComponent<Savable>().Load(o);
            var bld = b.GetComponent<Building>();
            if (bld) bld.PostLoad(o);
            b.GetComponent<Savable>().PostLoad();
            b.GetComponent<Actionable>().SendAction(new ActionInfo(ActionType.Refresh, default(TileCoord)));
            ApplyStored(b, o);
            if (b is Housing hc) ApplyFolkStates(hc, o);
            if (b.m_UniqueID != uid)
            {
                // the UID was still taken: move the new object onto the host's UID so later updates find it
                Plugin.Log("UID mismatch on create: wanted " + uid + " got " + b.m_UniqueID + "; moving it");
                ObjectTypeList.Instance.RemoveActionable(b);
                FreeUid(uid);
                ObjectTypeList.Instance.ChangeActionable(b, uid);
                StatUidFixes++;
            }
            if (b is FarmerPlayer) FixPlayers();
            if (uid == MyPlayerUID) Teach.AttachToMyPlayer();
            if (Coop.Role == Role.Client && b.GetComponent<Worker>()) Groups.Relink(b.GetComponent<Worker>());
            return b;
        }

        static int frozenSkipped = -1, lastEditing = -1;
        static float nextFxSweep;
        static float nextSweep;
        public static int StatSwept;
        // Some of the world settles a moment after the join load (storage stacks re-counting their levels); our record
        // of it was taken before, so the digest saw no difference and nothing was repaired. Look at everything again.
        static float recheckAt;
        public static void ClientFrame()
        {
            if (!Coop.I.ClientLoaded) return;
            // leaving the world: the managers go before our flag does (Savables() threw here)
            if (CollectionManager.Instance == null || ObjectTypeList.Instance == null || TileManager.Instance == null || PlotManager.Instance == null) return;
            if (recheckAt > 0 && Time.realtimeSinceStartup > recheckAt) { recheckAt = 0; Scan.Full(); Plugin.Log("joiner: re-checked the world after loading"); }
            if (Time.realtimeSinceStartup > nextFxSweep) { nextFxSweep = Time.realtimeSinceStartup + 2f; MachineFx.Sweep(); }
            LateCheck();
            try { Teach.GuardEditor(); } catch (Exception e) { Plugin.Log("bot editor guard: " + e.Message); }
            int editing = Teach.EditingUid();
            if (editing != lastEditing)
            {
                // editor closed (or switched bot): fetch the bot's current state now instead of waiting for the digest
                if (lastEditing >= 0 && lastEditing == frozenSkipped)
                {
                    var r = new JSONObject(); var u = new JSONArray(); u.Add(lastEditing); r["a"] = "need"; r["u"] = u;
                    Coop.I.Client.Host.Send(Msg.Input, r.ToString());
                    frozenSkipped = -1;
                }
                lastEditing = editing;
            }
            if (Time.realtimeSinceStartup >= nextSweep)
            {
                // Side effects of applying host state (e.g. a felled tree dropping logs and seeds) can spawn
                // savable objects locally. They carry local-range UIDs; the host's real ones arrive by sync.
                nextSweep = Time.realtimeSinceStartup + 0.5f;
                List<BaseClass> local = null;
                var sav = Savables();
                if (sav != null) foreach (var kv in sav)
                {
                    var b = kv.Key;
                    if (b && b.m_UniqueID >= LocalUidBase && b.GetComponent<Savable>().GetIsSavable()) (local ?? (local = new List<BaseClass>())).Add(b);
                }
                if (local != null) foreach (var b in local) { StatSwept++; Destroy(b); }
            }
            AskMyPlayer();
            DigFx.Tick();
            SeeThrough.Tick();
            var drop = new List<int>();
            foreach (var kv in targetPos)
            {
                // one object that fails must not stop everyone else's movement this frame (it used to throw out of the
                // whole loop, and out of the rest of the joiner's frame work, every frame)
                try
                {
                    var b = ObjectTypeList.Instance.GetObjectFromUniqueID(kv.Key, false);
                    if (!b) { drop.Add(kv.Key); continue; }
                    StopLocalWalk(b);
                    var t = b.transform;
                    // play movement back a fixed moment behind the host, between the two samples around that time:
                    // steady motion even when packets arrive in bursts (internet / Steam relay)
                    if (!Smooth.Sample(kv.Key, out var bp, out float ry, out bool walking)) { bp = kv.Value; ry = targetRot.TryGetValue(kv.Key, out var r0) ? r0 : t.eulerAngles.y; walking = false; }
                    if (!Finite(bp)) continue;
                    basePos[kv.Key] = bp;
                    if (SelectHold.Hold(b, bp)) continue;   // whistle screen open: bots stand still (Feel.cs)
                    t.position = walking ? bp + Vector3.up * Anim.Hop(b, Time.realtimeSinceStartup) : bp;
                    // its tile follows (bots' saved tile isn't re-sent on every step any more). Never a tile outside the
                    // map: the game then drops the object from its plot and every later tile change, update or removal
                    // of it throws (PlotManager checks its old tile against an array it is outside of).
                    var tco = b as TileCoordObject;
                    if (tco) { var tc = new TileCoord(bp); if (tco.m_TileCoord != tc && InWorld(tc)) tco.SetTilePosition(tc); }
                    // my own idle character faces my cursor (local); everyone else faces where the host says
                    var f = b as Farmer;
                    bool mineIdle = kv.Key == MyPlayerUID && f && f.m_State == Farmer.State.None && Look.CursorDriven;
                    if (!mineIdle && !float.IsNaN(ry) && !float.IsInfinity(ry)) t.rotation = Quaternion.Slerp(t.rotation, Quaternion.Euler(0, ry, 0), Mathf.Clamp01(Time.unscaledDeltaTime * 20f));
                }
                catch (Exception e) { FrameError(kv.Key, e); }
            }
            foreach (var d in drop) { targetPos.Remove(d); targetRot.Remove(d); basePos.Remove(d); movingUntil.Remove(d); Smooth.Forget(d); }
        }

        /// The host moves this farmer (its "mv" positions). Our copy must not be walking a path of its own: the game's
        /// walk state sets the position every frame from a walk timer that never runs here, and that won over ours.
        static void StopLocalWalk(BaseClass b)
        {
            var f = b as Farmer;
            if (!f || (f.m_State != Farmer.State.Moving && f.m_State != Farmer.State.RequestMove)) return;
            try { f.SetState(Farmer.State.None); }
            catch (Exception e) { f.m_State = Farmer.State.None; Plugin.Log("stop local walk of " + f.m_UniqueID + ": " + e.Message); }
            // (0.13.2-0.13.5 also wiped the bot's program here, between host updates: the editor could open it empty
            // and send that back to the host. Programs no longer run on the joiner at all: P_JoinerNoLocalProgram.)
        }

        static bool Finite(Vector3 v) => !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

        public static bool InWorld(TileCoord t)
        {
            var tm = TileManager.Instance;
            return tm != null && t.x >= 0 && t.y >= 0 && t.x < tm.m_TilesWide && t.y < tm.m_TilesHigh;
        }

        static int frameErrors;
        static void FrameError(int uid, Exception e)
        {
            frameErrors++;
            // the same error every frame wrote 7 MB of log in five minutes, and the file writes slowed the game down too
            if (frameErrors <= 10 || frameErrors % 1000 == 0)
                Plugin.Log("move " + uid + " failed (" + frameErrors + " so far): " + (frameErrors <= 3 ? e.ToString() : e.GetType().Name + " " + e.Message));
        }

        /// The joiner learns which character is theirs from one message right after the snapshot. If it never came
        /// (seen once: no "my player uid" line, the joiner's clicks went nowhere), ask the host again.
        static float myPlayerAskAt;
        static int myPlayerAsks;
        static void AskMyPlayer()
        {
            if (MyPlayerUID >= 0) { myPlayerAskAt = 0; myPlayerAsks = 0; return; }
            float now = Time.realtimeSinceStartup;
            if (myPlayerAskAt == 0) { myPlayerAskAt = now + 3f; return; }
            if (now < myPlayerAskAt || myPlayerAsks >= 5) return;   // (a host that keeps failing must not keep making characters)
            myPlayerAskAt = now + 3f; myPlayerAsks++;
            Plugin.Log("joiner: no player character yet; asking the host (" + myPlayerAsks + "/5)");
            var r = new JSONObject(); r["a"] = "whoami";
            Coop.I.Client.Host.Send(Msg.Input, r.ToString());
        }

        public static void ClientSendGo(TileCoord dest, Actionable target, AFO.AT type)
        {
            var n = new JSONObject();
            n["a"] = "go"; n["x"] = dest.x; n["y"] = dest.y;
            n["t"] = !target ? -1 : target.GetComponent<Plot>() ? -2 : target.m_UniqueID; n["k"] = (int)type;
            Coop.I.Client.Host.Send(Msg.Input, n.ToString());
        }
    }

    // ---------- patches ----------

    [HarmonyPatch(typeof(TileManager), nameof(TileManager.SetTileType))]
    static class P_TileRecord
    {
        static void Postfix(TileCoord Position, Tile.TileType NewTileType) { Sync.HostRecordTile(Position, NewTileType); }
    }

    [HarmonyPatch(typeof(Plot), nameof(Plot.SetVisible))]
    static class P_PlotRecord
    {
        static void Postfix(Plot __instance) { Sync.HostRecordPlot(__instance); }
    }

    // Client: keep simulation frozen; the host runs the world.
    [HarmonyPatch(typeof(TimeManager), nameof(TimeManager.EnableNormalTime))]
    static class P_ClientFreeze
    {
        static void Prefix(ref bool Enabled) { if (Coop.Role == Role.Client && Coop.I.ClientLoaded) Enabled = false; }
    }

    // Client: my player's clicks go to the host instead of moving the local copy.
    [HarmonyPatch(typeof(FarmerPlayer), nameof(FarmerPlayer.GoToAndAction))]
    static class P_ClientInput
    {
        static bool Prefix(FarmerPlayer __instance, TileCoord Destination, Actionable TargetObject, AFO.AT NewInputType)
        {
            if (Coop.Role != Role.Client || !Coop.I.ClientLoaded) return true;
            if (__instance.m_UniqueID == Sync.MyPlayerUID) Sync.ClientSendGo(Destination, TargetObject, NewInputType);
            return false;
        }
    }

    // Joiner: the game asks my player every frame what a click under the cursor would do (AutoAction). Two states our
    // mirror can be in made that throw every frame (the game's red error box, and clicks did nothing): Engaged with no
    // object (seen after building something), and a cursor tile with no plot.
    [HarmonyPatch(typeof(FarmerPlayer), nameof(FarmerPlayer.AutoAction))]
    static class P_JoinerAutoActionSafe
    {
        static bool Prefix(FarmerPlayer __instance, ActionInfo Info, ref ActionType __result)
        {
            if (Coop.Role != Role.Client) return true;
            if (__instance.m_State == Farmer.State.Engaged && !__instance.m_EngagedObject)
            {
                Sync.EndLocalEngaged(__instance);
                __instance.m_EngagedObject = null;
            }
            if (Info != null && PlotManager.Instance && !PlotManager.Instance.GetPlotAtTile(Info.m_Position)) { __result = ActionType.Total; return false; }
            return true;
        }
    }

    // Each machine sees its own FarmerPlayer as player 0 (input, UI and teaching use index 0).
    [HarmonyPatch(typeof(CollectionManager), nameof(CollectionManager.GetPlayers))]
    static class P_PlayerOrder
    {
        /// Host: while set (a player's UID), that player is player 0 instead (game code that means "the player" for
        /// something a joiner started, such as a bot following its teacher).
        public static int First = -1;
        static void Postfix(List<BaseClass> __result)
        {
            if (Coop.Role == Role.Off) Persist.Ensure();
            if (Coop.Role == Role.Client && __result != null && (__result.Count == 0 || !__result[0])) Sync.FixPlayers();   // a rebuilt player's old entry
            int mine = First >= 0 && Coop.Role == Role.Host ? First : Coop.Role == Role.Client ? Sync.MyPlayerUID : Coop.Role == Role.Host ? Sync.HostPlayerUID : Persist.HostUid;
            if (mine < 0 || __result == null || __result.Count < 2) return;
            if (__result[0] && __result[0].m_UniqueID == mine) return;
            int i = __result.FindIndex(b => b && b.m_UniqueID == mine);
            if (i > 0) { var b = __result[i]; __result.RemoveAt(i); __result.Insert(0, b); }
        }
    }
}

namespace AutonautsCoop
{
    // The game saves floats as (int)(value * 100) and loads them as int / 100f. Loading 8152 gives 81.52f, which saves
    // back as 8151 (81.52f * 100 = 8151.9995, truncated). On the joiner that one-unit drift made every in-place update
    // of a bot with part of its energy left fail its check, so the bot was rebuilt instead (dozens a second in a busy
    // base: choppy, and bots flickered out from under the cursor). While applying host data, load a value that saves
    // back exactly.
    [HarmonyLib.HarmonyPatch(typeof(JSONUtils), nameof(JSONUtils.GetAsFloat))]
    static class P_ExactFloatRoundTrip
    {
        static void Postfix(JSONNode Node, string Name, ref float __result)
        {
            if (!Sync.Applying || Coop.Role != Role.Client) return;
            var j = Node[Name];
            if (j == null || j.IsNull) return;
            int n = j.AsInt;
            __result = (n >= 0 ? n + 0.25f : n - 0.25f) / 100f;
        }
    }
}

namespace AutonautsCoop
{
    // Settlement mode: the Transmitter makes its certificate rewards locally (in its Start, right after the world
    // loads, and again when quests complete). On the joiner they took the next UIDs, which the host hands out next
    // (the joiner's own character, new items), so host objects landed on local ones: characters parented to the
    // Transmitter, "same key" errors, endless rebuilds. On the joiner, give those rewards local UIDs.
    [HarmonyLib.HarmonyPatch(typeof(Transmitter), nameof(Transmitter.UpdateRewards))]
    static class P_ClientRewardsLocalUids
    {
        static int localNext = Sync.LocalUidBase + 500000000;   // its own block, apart from other local objects
        static HarmonyLib.Traverse Counter => HarmonyLib.Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDCounter");
        static void Prefix(out int __state)
        {
            __state = -1;
            if (Coop.Role != Role.Client) return;
            __state = Counter.GetValue<int>();
            Counter.SetValue(localNext);
        }
        static void Finalizer(int __state)
        {
            if (__state < 0) return;
            localNext = Counter.GetValue<int>();
            Counter.SetValue(__state);
        }
    }
}

namespace AutonautsCoop
{
    // Host: new objects (and ones that got a new UID) are looked at right away, not when the spread-out walk gets there.

}

namespace AutonautsCoop
{
}

namespace AutonautsCoop
{
    // Joiner: an old copy being destroyed must not unregister its UID from the new copy that already took it.
    [HarmonyLib.HarmonyPatch(typeof(ObjectTypeList), nameof(ObjectTypeList.RemoveActionable))]
    static class P_ClientRemoveOnlyOwn
    {
        static System.Collections.Generic.Dictionary<int, BaseClass> list;
        static bool Prefix(BaseClass NewBaseClass)
        {
            if (Coop.Role != Role.Client || (object)NewBaseClass == null) return true;
            if (list == null) list = HarmonyLib.Traverse.Create(typeof(ObjectTypeList)).Field("m_UniqueIDList").GetValue<System.Collections.Generic.Dictionary<int, BaseClass>>();
            if (list != null && list.TryGetValue(NewBaseClass.m_UniqueID, out var owner) && (object)owner != (object)NewBaseClass && owner) return false;
            return true;
        }
    }
}

namespace AutonautsCoop
{
    // Joiner: removing a building blueprint that is mid-build (an old copy being replaced, or one the host finished)
    // ran the game's "stage finished" code, which needs the blueprint's target building, already cleared by then.
    // The exception stopped the removal half way: the old blueprint stayed in the world and threw every frame
    // (~150 errors a second, each a log line with a stack trace: a big source of joiner hitches). Remove it as idle.
    [HarmonyLib.HarmonyPatch(typeof(ConverterFoundation), nameof(ConverterFoundation.StopUsing))]
    static class P_ClientFoundationStop
    {
        static void Prefix(ConverterFoundation __instance)
        {
            if (Coop.Role == Role.Client && __instance.m_State != Converter.State.Idle) __instance.m_State = Converter.State.Idle;
        }
    }

    // Joiner: a blueprint without its target building (a leftover from the above in an older session) does nothing.
    [HarmonyLib.HarmonyPatch(typeof(ConverterFoundation), "UpdateUpgrading")]
    static class P_ClientFoundationNoTarget
    {
        static bool Prefix(ConverterFoundation __instance) => !(Coop.Role == Role.Client && __instance.m_NewBuilding == null);
    }

    // Joiner: a blueprint in its last step (the finished building's "pop") whose building-to-be is gone: the game
    // scaled that building every frame and threw each time (0.15.4: building a storage level on a stack, the game's
    // red error box and ~80,000 errors). Its building-to-be went with an older copy that sync replaced (stacked
    // levels are rebuilt with their bottom building). Make it idle and have the digest compare it with the host's,
    // which rebuilds it, or removes it once the host has finished it.
    [HarmonyLib.HarmonyPatch(typeof(ConverterFoundation), "UpdateCreating")]
    static class P_ClientFoundationCreatingNoTarget
    {
        static readonly HashSet<int> told = new HashSet<int>();
        static bool Prefix(ConverterFoundation __instance)
        {
            if (Coop.Role != Role.Client || __instance.m_NewBuilding) return true;
            __instance.m_State = Converter.State.Idle;
            int uid = __instance.m_UniqueID;
            if (uid > 0) Scan.Force(uid);
            if (told.Add(uid))
                Plugin.Log("blueprint " + uid + " (level " + __instance.m_Level + (__instance.m_ParentBuilding ? ", on " + __instance.m_ParentBuilding.m_TypeIdentifier + " " + __instance.m_ParentBuilding.m_UniqueID : "")
                    + ", stage " + __instance.m_Stage + ") was finishing with its building-to-be gone: made idle, asked the host");
            return false;
        }
    }
}

namespace AutonautsCoop
{
    // Joiner: placing a building (every rebuilt copy) made the game walk every bot's program and point its
    // instructions for that building at the building's current access tile, and re-send moving bots there. The host's
    // bot data already says where each bot is going; the rewrite made the joiner's bots differ from the host's (a
    // bot recorded before its storage was moved keeps the old tile on the host) and cost a pass over every bot.
    [HarmonyLib.HarmonyPatch(typeof(BuildingManager), "PatchUpWorkers")]
    static class P_ClientNoPatchUpWorkers
    {
        static bool Prefix() => Coop.Role != Role.Client;   // also outside batches (deferred placement, the join load)
    }
}

namespace AutonautsCoop
{
    // Joiner: rebuilding a storage stack re-adds its levels, and the game treats each as a player stacking storage:
    // every bot's program is pointed at the stack and recompiled (53 bots on a big base, for each rebuild). The host's
    // bot data already has the result. Run it as during loading, which skips that part.
    [HarmonyLib.HarmonyPatch(typeof(Storage), nameof(Storage.AddBuilding))]
    static class P_ClientStackQuiet
    {
        // __state: 0 = not ours, 1 = was not loading, 2 = was loading (stacks can nest, so no shared field)
        static void Prefix(out int __state)
        {
            __state = 0;
            if (Coop.Role != Role.Client || SaveLoadManager.Instance == null) return;
            __state = SaveLoadManager.Instance.m_Loading ? 2 : 1;
            SaveLoadManager.Instance.m_Loading = true;
        }
        static void Finalizer(int __state) { if (__state != 0 && SaveLoadManager.Instance != null) SaveLoadManager.Instance.m_Loading = __state == 2; }
    }
}

namespace AutonautsCoop
{
    // Joiner: something on the joiner took items out of a storage on its own (a count drifting down by one or two
    // after the host's update). Storage counts are the host's; ignore local takes and log who tried (first few).
    [HarmonyLib.HarmonyPatch(typeof(Storage), nameof(Storage.ReleaseStored))]
    static class P_ClientNoLocalTake
    {
        static int logged;
        static bool Prefix(Storage __instance, ref int __result)
        {
            if (Coop.Role != Role.Client || !Coop.I.ClientLoaded) return true;
            // while applying host data too: the host's JSON already has the count (a bot's reload must not take again)
            if (logged++ < 5) Diag.Log("blocked a local take from storage " + (Sync.Applying ? "(while applying) " : "") + __instance.m_UniqueID + ": " + Environment.StackTrace.Replace("\n", " | ").Substring(0, Math.Min(900, Environment.StackTrace.Length)));
            __result = 0;
            return false;
        }
    }
}

namespace AutonautsCoop
{
    // Joiner: the game's own "add to storage" (capacity-checked) clamped a count the host has over capacity (a stack
    // merged past its limit: 100 in a 99 stack) back down. Counts are the host's; ignore local adds and log who
    // tried (first few). Structural merges (stacking levels, CheckCapacity: false) still run.
    [HarmonyLib.HarmonyPatch(typeof(Storage), nameof(Storage.AddToStored), new[] { typeof(ObjectType), typeof(int), typeof(Actionable), typeof(bool) })]
    static class P_ClientNoLocalAdd
    {
        static int logged;
        static bool Prefix(Storage __instance, bool CheckCapacity)
        {
            if (Coop.Role != Role.Client || !Coop.I.ClientLoaded || !CheckCapacity) return true;
            if (logged++ < 5) Diag.Log("blocked a local add to storage " + __instance.m_UniqueID + (Sync.Applying ? " (while applying)" : "") + ": " + Environment.StackTrace.Replace("\n", " | ").Substring(0, Math.Min(900, Environment.StackTrace.Length)));
            return false;
        }
    }
}

namespace AutonautsCoop
{
    // Joiner: Steam Workshop (Lua) mods run on every machine. One on a big base balanced two storages every few
    // seconds through ModStorage, so the joiner's counts fought the host's (the host runs the same mod; its results
    // arrive with the host's data). Storage writes from mods do nothing on the joiner.
    [HarmonyLib.HarmonyPatch]
    static class P_ClientNoModStorageWrites
    {
        static readonly string[] names = { "SetStorageMaxCapacity", "SetStorageQuantityStored", "SetStorageType", "AddToStorage", "AssignStorageItemType", "TransferBetweenStorages" };
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var m in typeof(ModStorage).GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                if (Array.IndexOf(names, m.Name) >= 0 && (m.ReturnType == typeof(bool) || m.ReturnType == typeof(int))) yield return m;
        }
        static int logged;
        static bool Prefix(System.Reflection.MethodBase __originalMethod)
        {
            if (Coop.Role != Role.Client || !Coop.I.ClientLoaded) return true;
            if (logged++ < 3) Diag.Log("ignored a mod's storage change on the joiner: " + __originalMethod.Name);
            return false;   // (result stays default: false / 0)
        }
    }
}

namespace AutonautsCoop
{
    // Joiner: a tree's "slow growth" flag (SL) is only read back while the tree is still growing, but the host keeps
    // it after the tree has grown. Take it as the host has it (it only matters to the host's simulation).
    [HarmonyLib.HarmonyPatch(typeof(MyTree), nameof(MyTree.Load))]
    static class P_ClientTreeSlow
    {
        static readonly HarmonyLib.AccessTools.FieldRef<MyTree, bool> slow = HarmonyLib.AccessTools.FieldRefAccess<MyTree, bool>("m_Slow");
        static void Postfix(MyTree __instance, JSONNode Node)
        {
            if (Coop.Role != Role.Client || !Sync.Applying) return;
            slow(__instance) = JSONUtils.GetAsInt(Node, "SL", 0) == 1;
        }
    }
}

namespace AutonautsCoop
{
    // Joiner: Steam Workshop (Lua) mods run on every machine. Their world-changing calls (spawn, destroy, move, drop,
    // start/stop a bot's script, clear tiles, rotate or fuel buildings, feed converters) also run on the host, whose
    // results reach the joiner as normal updates; on the joiner they only made its world differ for a while. They do
    // nothing there. (Definitions made at startup and purely visual calls still run.)
    [HarmonyLib.HarmonyPatch]
    static class P_ClientNoModWorldWrites
    {
        static readonly Dictionary<Type, string[]> blocked = new Dictionary<Type, string[]>
        {
            { typeof(ModBase), new[] { "SpawnItem", "SpawnLiquid" } },
            { typeof(ModBot), new[] { "DropAllHeldObjects", "DropAllUpgrades", "MoveTo", "RechargeBot", "SetName", "SetScriptSavegameFormat", "SpawnBot", "StartScript", "StopScript" } },
            { typeof(ModBuilding), new[] { "AddEnergy", "AddFuel", "AddHay", "AddWater", "SetBuildingName", "SetFlipped", "SetRotation" } },
            { typeof(ModObject), new[] { "AddObjectToColonistHouse", "AddObjectToResearchStation", "AddObjectToStoneHead", "DestroyObject", "MoveToInstantly", "RepairColonistHouseWithObject", "SetObjectActive", "SetObjectDurability", "SetObjectRotation", "StartMoveTo", "UpdateMoveTo" } },
            { typeof(ModPlayer), new[] { "DropAllHeldObjects", "DropAllUpgrades", "MoveTo", "SetPlayerStartLocation", "SetStartLocation" } },
            { typeof(ModTiles), new[] { "ClearEverythingInArea", "ClearEverythingOnSingleTile", "ClearSpecificsInArea", "SetTile" } },
            { typeof(ModConverter), new[] { "AddFuelToSpecifiedConverter", "AddIngredientToSpecifiedConverter" } },
        };
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var kv in blocked)
                foreach (var m in kv.Key.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                    if (Array.IndexOf(kv.Value, m.Name) >= 0 && !m.IsAbstract && (m.ReturnType == typeof(void) || m.ReturnType == typeof(bool) || m.ReturnType == typeof(int)))
                        yield return m;
        }
        static int logged;
        static bool Prefix(System.Reflection.MethodBase __originalMethod)
        {
            if (Coop.Role != Role.Client || !Coop.I.ClientLoaded) return true;
            if (logged++ < 5) Diag.Log("ignored a mod's world change on the joiner: " + __originalMethod.DeclaringType.Name + "." + __originalMethod.Name);
            return false;   // (result stays default: nothing / false / 0)
        }
    }
}

namespace AutonautsCoop
{
    // Joiner: a hut's OnDestroy went through its folk list, which could still name a folk the joiner had already
    // removed (three errors at every quit; mid-game it also left the hut's status indicator behind).
    [HarmonyLib.HarmonyPatch(typeof(Housing), "OnDestroy")]
    static class P_HousingQuitQuiet
    {
        // (a folk the joiner already removed could still be listed: drop those so the rest of the clean-up runs)
        // No role check in the prefix: at quit the session is reset (Role = Off) before the scene is torn down, so a
        // Role == Client test missed exactly the case it was for (0.12.36: 3 errors at every joiner quit on BRAVO).
        // Dropping already-destroyed entries is a plain null guard and harmless on the host.
        static void Prefix(Housing __instance) { if (__instance.m_Folks != null) __instance.m_Folks.RemoveAll(f => !f); }
        static Exception Finalizer(Exception __exception) => __exception is NullReferenceException && (Coop.Role == Role.Client || Coop.WasClient) ? null : __exception;
    }

    // In a session: a hut whose list still names a removed folk can neither be saved (the host's update check, the
    // joiner's digest, a world save) nor removed (StopUsing makes every listed folk homeless). Drop those first.
    [HarmonyLib.HarmonyPatch(typeof(Housing), nameof(Housing.Save))]
    static class P_HousingSaveDeadFolk { static void Prefix(Housing __instance) { if (Coop.Role != Role.Off) Sync.DropDeadFolk(__instance); } }

    [HarmonyLib.HarmonyPatch(typeof(Housing), nameof(Housing.StopUsing))]
    static class P_HousingStopDeadFolk { static void Prefix(Housing __instance) { if (Coop.Role != Role.Off) Sync.DropDeadFolk(__instance); } }
}


namespace AutonautsCoop
{
    // Joiner, in-place update of a blueprint: its Load makes the building-to-be again; keep the one it has.
    [HarmonyLib.HarmonyPatch(typeof(ConverterFoundation), nameof(ConverterFoundation.SetNewBuilding))]
    static class P_ClientKeepNewBuilding
    {
        static bool Prefix(ConverterFoundation __instance, ObjectType NewBuildingType, int UID)
        {
            if (Coop.Role != Role.Client) return true;
            var nb = __instance.m_NewBuilding;
            bool loading = Sync.InPlaceFoundation == __instance || P_ClientFoundationLoading.Current == __instance;
            if (loading && nb && nb.m_UniqueID == UID && nb.m_TypeIdentifier == NewBuildingType)
            {
                // the game's Load registers it under NewID right after this: it must not be registered already
                if (ObjectTypeList.Instance.GetObjectFromUniqueID(UID, false) == nb) ObjectTypeList.Instance.RemoveActionable(nb);
                return false;
            }
            // a new building-to-be with the host's UID: our copy may still have another object under it (the
            // finished building from an earlier update): the second one made "Plot x,y already contains object ..."
            if (loading && UID > 0) Sync.ClearForNewBuilding(__instance, UID);
            return true;
        }
    }

    // Joiner: which blueprint is loading (its SetNewBuilding runs inside the game's Load).
    [HarmonyLib.HarmonyPatch(typeof(ConverterFoundation), nameof(ConverterFoundation.Load))]
    static class P_ClientFoundationLoading
    {
        public static ConverterFoundation Current;
        static void Prefix(ConverterFoundation __instance, out ConverterFoundation __state) { __state = Current; if (Coop.Role == Role.Client) Current = __instance; }
        static void Finalizer(ConverterFoundation __state) { Current = __state; }
    }

    // Joiner: a plot that already lists an object under the UID of one being placed (the game showed its red error box,
    // "Plot x,y already contains object ...", and the add then threw, leaving the object half loaded). The UID is the
    // host's and the new object has it: the old entry goes, and the old object (if it is still around) is removed
    // after the batch.
    [HarmonyLib.HarmonyPatch(typeof(Plot), nameof(Plot.AddObject))]
    static class P_ClientPlotNoDuplicate
    {
        static void Prefix(Plot __instance, TileCoordObject NewObject)
        {
            if (Coop.Role != Role.Client || (object)NewObject == null || __instance.m_Objects == null) return;
            if (!__instance.m_Objects.TryGetValue(NewObject.m_UniqueID, out var old)) return;
            __instance.m_Objects.Remove(NewObject.m_UniqueID);
            if ((object)old != null && __instance.m_ObjectDictionary != null && __instance.m_ObjectDictionary.TryGetValue(old.m_TypeIdentifier, out var l)) l.Remove(old);
            bool other = (object)old != null && (object)old != (object)NewObject && old;
            if (other && old.m_Plot == __instance)
            {
                try { PlotManager.Instance.m_TileObjects[old.m_TileCoord.GetIndex()].Remove(old); } catch { }
                old.m_Plot = null;
                Sync.Orphan(old);
            }
            if (++Sync.StatPlotDupes <= 20)
                Plugin.Log("plot " + __instance.m_PlotX + "," + __instance.m_PlotY + " already listed UID " + NewObject.m_UniqueID + " ("
                    + ((object)old == (object)NewObject ? "the same object" : other ? "another " + old.m_TypeIdentifier : "a removed object") + ") for " + NewObject.m_TypeIdentifier + ": replaced the entry");
        }
    }
}

namespace AutonautsCoop
{
    // Joiner: a machine's Load ends with SetState(the host's state). From that same state the game first runs "stopped
    // working" (EndConverting: quests, mods' callbacks, ingredients dropped) and then "started working" (new effects,
    // sound). While host data is applied, going to the state it is already in does nothing (see Sync.QuietIdleFor).
    [HarmonyLib.HarmonyPatch(typeof(Converter), "SetState")]
    static class P_ClientSameState
    {
        static bool Prefix(Converter __instance, Converter.State NewState) => !(Coop.Role == Role.Client && Sync.Applying && __instance.m_State == NewState);
    }
}
