// AutonautsCoop - Hair.cs - every player's character gets a look of its own: hair and overalls colours
// Version 0.13.12 - 2026-12-27 - Created with Claude
using System;
using System.Collections.Generic;
using System.Text;
using SimpleJSON;
using UnityEngine;

namespace AutonautsCoop
{
    /// All players use the same FarmerPlayer model, so in co-op everyone looked the same. Each player has a hair colour
    /// and an overalls colour (0 is the game's own: pink hair, blue overalls). The host picks a pair for each joiner (a
    /// hair colour with overalls in a contrasting colour; the same one every time for the same Steam account), anyone
    /// can change theirs from the pause menu ("Change Hair", "Change Overalls"; remembered on that PC), and no two
    /// players wear the same pair. The host tells everyone who wears what, so all screens show the same characters. The
    /// host keeps the game's look unless it changes it.
    ///
    /// The model's "Player" mesh: hair first (252 indices), then the overalls (210), skin, wood, and the see-through face.
    /// The game packs the four solid parts into one submesh with one atlas material; that mesh is split once into hair /
    /// overalls / rest / face. The hair gets a flat colour; the overalls get their own piece of the atlas recoloured
    /// (seams and highlights kept), and their texture coordinates in our copy of the mesh point at that piece.
    public static class Hair
    {
        public const int Looks = 9;   // colours per part; 0 = the game's own
        // sRGB. Hair 0 and overalls 0 are drawn from the game's own texture.
        public static readonly Color32[] HairColours =
        {
            new Color32(231, 0, 100, 255),     // (the game's pink)
            new Color32(30, 110, 235, 255),    // blue
            new Color32(60, 200, 60, 255),     // green
            new Color32(245, 215, 30, 255),    // blonde
            new Color32(150, 40, 230, 255),    // purple
            new Color32(245, 125, 10, 255),    // orange
            new Color32(0, 190, 200, 255),     // teal
            new Color32(215, 25, 25, 255),     // red
            new Color32(95, 58, 32, 255),      // dark brown
        };
        public static readonly Color32[] OverallColours =
        {
            new Color32(0, 98, 168, 255),      // (the game's blue)
            new Color32(225, 110, 20, 255),    // orange
            new Color32(185, 30, 40, 255),     // red
            new Color32(115, 45, 180, 255),    // purple
            new Color32(225, 180, 25, 255),    // yellow
            new Color32(0, 120, 130, 255),     // dark teal
            new Color32(115, 72, 40, 255),     // brown
            new Color32(40, 140, 60, 255),     // green
            new Color32(210, 60, 140, 255),    // pink
        };
        public static readonly string[] HairNames = { "pink", "blue", "green", "blonde", "purple", "orange", "teal", "red", "brown" };
        public static readonly string[] OverallNames = { "blue", "orange", "red", "purple", "yellow", "teal", "brown", "green", "pink" };
        public static string LookName(int hair, int overalls) => hair <= 0 && overalls <= 0 ? "the original look (pink hair, blue overalls)" : HairNames[Clamp(hair)] + " hair, " + OverallNames[Clamp(overalls)] + " overalls";
        static int Clamp(int i) => i < 0 || i >= Looks ? 0 : i;

        /// hair and overalls in one number (the dictionaries and messages)
        public static int Pack(int hair, int overalls) => Clamp(hair) * 16 + Clamp(overalls);
        public static int HairOf(int look) => Clamp(look / 16);
        public static int OverallsOf(int look) => Clamp(look % 16);

        const string HairNode = "Player";
        const uint HairIndexCount = 252;   // the hair submesh of Models/Other/FarmerPlayer (game 140.2); anything else: leave it
        const uint OverallIndexCount = 210;   // the overalls ("Dungarees"), right after the hair
        const uint MergedSolidCount = 1476;   // hair + overalls + skin + wood, as the game merges them

        // ---- host: who wears what ----
        static readonly Dictionary<string, int> choice = new Dictionary<string, int>();   // player key ("host" or Persist.Key) -> packed look
        static Dictionary<int, int> hostMap = new Dictionary<int, int>();                 // player uid -> packed look (all players)
        static readonly Dictionary<Peer, string> sentSig = new Dictionary<Peer, string>();
        static Dictionary<int, string> hostNames = new Dictionary<int, string>();         // player uid -> name (all players)
        // ---- joiner ----
        static readonly Dictionary<int, int> clientMap = new Dictionary<int, int>();      // player uid -> packed look (from the host)
        static readonly Dictionary<int, string> clientNames = new Dictionary<int, string>(); // player uid -> name (from the host)

        /// The name of the player whose character this is, as the host knows it (null until the host has said).
        public static string NameOf(int uid)
        {
            var d = Coop.Role == Role.Host ? hostNames : clientNames;
            return d.TryGetValue(uid, out var n) ? n : null;
        }
        /// That player's hair colour (the game's pink when they keep the original look).
        public static Color32 HairColourOf(int uid)
        {
            var m = Coop.Role == Role.Host ? hostMap : clientMap;
            return HairColours[HairOf(m.TryGetValue(uid, out int l) ? l : 0)];
        }
        static bool askedPref, changeAsked;
        static int lastMine = -2;

        // ---- remembered on this PC ----
        static BepInEx.Configuration.ConfigEntry<int> cfgHair, cfgOveralls, cfgOld;
        static void Bind()
        {
            if (cfgHair != null || Plugin.Instance == null) return;
            var c = Plugin.Instance.Config;
            cfgHair = c.Bind("Player", "Hair", -1, "Your character's hair colour in co-op: 0 = the game's pink, 1-8 = blue, green, blonde, purple, orange, teal, red, brown; -1 = let the host pick");
            cfgOveralls = c.Bind("Player", "Overalls", -1, "Your character's overalls colour in co-op: 0 = the game's blue, 1-8 = orange, red, purple, yellow, teal, brown, green, pink; -1 = let the host pick");
            cfgOld = c.Bind("Player", "Look", -1, "(0.13.10-0.13.11: hair and overalls together; read once into Hair and Overalls)");
            if (cfgOld.Value >= 0 && cfgOld.Value < Looks && cfgHair.Value < 0 && cfgOveralls.Value < 0) { cfgHair.Value = cfgOld.Value; cfgOveralls.Value = cfgOld.Value; }
            if (cfgOld.Value >= 0) cfgOld.Value = -1;
        }
        /// The look chosen on this PC (packed), or -1.
        static int Pref
        {
            get { Bind(); if (cfgHair == null || cfgHair.Value < 0 || cfgOveralls.Value < 0) return -1; return Pack(cfgHair.Value, cfgOveralls.Value); }
            set { Bind(); if (cfgHair == null || value < 0) return; if (cfgHair.Value != HairOf(value)) cfgHair.Value = HairOf(value); if (cfgOveralls.Value != OverallsOf(value)) cfgOveralls.Value = OverallsOf(value); }
        }

        // ---- what we changed, per renderer ----
        class Dressed { public Mesh GameMesh; public Material[] GameMats; public int Look = -1; public int Uid; }
        static readonly Dictionary<MeshRenderer, Dressed> dressed = new Dictionary<MeshRenderer, Dressed>();
        class Parts
        {
            public Mesh Mesh;            // what the dressed character draws (our split copy, or the game's own mesh)
            public bool Merged;          // the game's merged layout: [hair, overalls?, rest, face] in our copy
            public bool Overalls;        // the overalls have a slot of their own
            public RectInt OverallPx;    // their piece of the texture (pixels), the whole texture in the model's own layout
            public Material[] GameMats;
        }
        static readonly Dictionary<Mesh, Parts> partsOf = new Dictionary<Mesh, Parts>();   // game mesh -> parts (null: unknown)
        static readonly Dictionary<Mesh, Mesh> unsplitOf = new Dictionary<Mesh, Mesh>();   // our copy -> game mesh
        static readonly Dictionary<long, Material> mats = new Dictionary<long, Material>();
        static readonly Dictionary<Material, Material> originalOf = new Dictionary<Material, Material>();   // our copy -> game material
        static readonly Dictionary<long, Color32[]> regionPx = new Dictionary<long, Color32[]>();
        static Texture2D[] flatHair, flatOverall;
        static int saturationId = -1;
        static float nextSend, nextApply;
        static bool layoutLogged;
        static int errors;

        public static int Applied;   // diagnostics/tests: characters currently drawn with a look of ours

        public static void Tick()
        {
            try
            {
                if (Coop.Role == Role.Off)
                {
                    if (dressed.Count > 0) RestoreAll();
                    clientMap.Clear(); sentSig.Clear(); hostMap.Clear(); clientNames.Clear(); hostNames.Clear();
                    askedPref = changeAsked = false; lastMine = -2;
                    return;
                }
                // a world going or coming (managers missing for a moment): keep what the host said. Clearing it here lost
                // the joiner's colours when they arrived during the load (the host only sends a changed list), and the
                // joiner kept the game's pink hair for the whole session.
                if (CollectionManager.Instance == null || MaterialManager.Instance == null) { Forget(); return; }
                if (!Coop.InGame() || Coop.LeavingWorld()) return;   // menus, loading, leaving: no characters to dress
                float now = Time.realtimeSinceStartup;
                if (Coop.Role == Role.Host && now >= nextSend) { nextSend = now + 0.5f; HostSend(); }
                if (now >= nextApply) { nextApply = now + 0.25f; Apply(); }
                FollowSaturation();
            }
            catch (Exception e)
            {
                errors++;
                if (errors <= 3 || errors % 1000 == 0) Plugin.Log("hair: " + e.GetType().Name + ": " + e.Message + (errors <= 1 ? "\n" + e.StackTrace : ""));
            }
        }

        /// Renderers of a world that went away.
        static void Forget()
        {
            var dead = new List<MeshRenderer>();
            foreach (var r in dressed.Keys) if (!r) dead.Add(r);
            foreach (var r in dead) dressed.Remove(r);
        }

        // ---------------- host: who wears what ----------------

        static int DefaultFor(string key)
        {
            var used = new HashSet<int>();   // hair colours in use: a new player gets one of its own
            foreach (var v in choice.Values) used.Add(HairOf(v));
            used.Add(HairOf(LookOfHost()));
            int start = (int)(Fnv(key) % (uint)(Looks - 1));
            for (int i = 0; i < Looks - 1; i++)
            {
                int k = 1 + (start + i) % (Looks - 1);
                if (!used.Contains(k)) return Pack(k, k);
            }
            return Pack(1 + start, 1 + start);
        }

        static int LookOfHost()
        {
            if (!choice.TryGetValue("host", out int l))
            {
                int p = Pref;
                l = p >= 0 ? p : 0;
                choice["host"] = l;
            }
            return l;
        }

        static int LookOf(Peer p)
        {
            string key = Persist.Key(p);
            if (choice.TryGetValue(key, out int l)) return l;
            l = DefaultFor(key);
            choice[key] = l;
            Plugin.Log("look: " + p.Name + " gets " + LookName(HairOf(l), OverallsOf(l)));
            return l;
        }

        /// The looks other players in the game have now.
        static HashSet<int> UsedBy(string notKey)
        {
            var used = new HashSet<int>();
            if (notKey != "host") used.Add(LookOfHost());
            foreach (var kv in Sync.PeerPlayers)
                if (kv.Key.Alive && kv.Value >= 0) { string k = Persist.Key(kv.Key); if (k != notKey) used.Add(LookOf(kv.Key)); }
            return used;
        }

        /// part: "hair" or "overalls"; want: a colour, or -1 for the next one. The other part stays; a pair another
        /// player wears is skipped.
        static int Pick(string key, int current, string part, int want)
        {
            var used = UsedBy(key);
            bool hair = part == "hair";
            int cur = hair ? HairOf(current) : OverallsOf(current);
            int other = hair ? OverallsOf(current) : HairOf(current);
            int from = want >= 0 && want < Looks ? want : cur + 1;
            for (int i = 0; i < Looks; i++)
            {
                int k = (from + i) % Looks;
                int l = hair ? Pack(k, other) : Pack(other, k);
                if (!used.Contains(l)) return l;
            }
            return current;
        }

        /// Host: a joiner asks for another hair or overalls colour (want -1: the next free one), or (part "both") for
        /// the look chosen on its PC before.
        public static void HostRequest(Peer p, string part, int want)
        {
            if (Coop.Role != Role.Host || p == null) return;
            string key = Persist.Key(p);
            int cur = LookOf(p), l;
            if (part == "both")
            {
                if (want < 0) return;
                l = UsedBy(key).Contains(want) ? Pick(key, Pack(HairOf(want), OverallsOf(want)), "hair", HairOf(want)) : want;
            }
            else if (part == "hair" || part == "overalls") l = Pick(key, cur, part, want);
            else return;
            choice[key] = l;
            Plugin.Log("look: " + p.Name + " now has " + LookName(HairOf(l), OverallsOf(l)) + " (asked: " + part + " " + want + ")");
            nextSend = 0;
        }

        /// The pause menu's "Change Hair" / "Change Overalls".
        public static void ChangeMine(string part)
        {
            if (Coop.Role == Role.Host)
            {
                int l = Pick("host", LookOfHost(), part, -1);
                choice["host"] = l; Pref = l;
                nextSend = 0; nextApply = 0;
                Menu.Toast("Your look: " + LookName(HairOf(l), OverallsOf(l)));
                Plugin.Log("look: host now has " + LookName(HairOf(l), OverallsOf(l)));
            }
            else if (Coop.Role == Role.Client && Coop.I != null && Coop.I.Client != null)
            {
                var n = new JSONObject(); n["a"] = "outfit"; n["part"] = part; n["i"] = -1;
                Coop.I.Client.Host.Send(Msg.Input, n.ToString());
                changeAsked = true;
            }
        }

        static uint Fnv(string s)
        {
            uint h = 2166136261;
            foreach (char ch in s) { h ^= ch; h *= 16777619; }
            return h;
        }

        static void HostSend()
        {
            var map = new Dictionary<int, int>();
            var names = new Dictionary<int, string>();
            if (Sync.HostPlayerUID >= 0) { map[Sync.HostPlayerUID] = LookOfHost(); names[Sync.HostPlayerUID] = SteamNet.MyName(); }
            foreach (var kv in Sync.PeerPlayers)
                if (kv.Key.Alive && kv.Value >= 0 && kv.Value != Sync.HostPlayerUID) { map[kv.Value] = LookOf(kv.Key); names[kv.Value] = kv.Key.Name; }
            hostMap = map; hostNames = names;

            var uids = new List<int>(map.Keys); uids.Sort();
            var sig = new StringBuilder();
            var arr = new JSONArray();
            foreach (int u in uids)
            {
                // [uid, hair, overalls, name]: the name goes with the look (the names over the characters, NameTags)
                var e = new JSONArray(); e.Add(u); e.Add(HairOf(map[u])); e.Add(OverallsOf(map[u])); e.Add(names.TryGetValue(u, out var nm) ? nm : ""); arr.Add(e);
                sig.Append(u).Append(':').Append(map[u]).Append(':').Append(nm).Append(',');
            }
            string s = sig.ToString(), text = null;
            foreach (var p in new List<Peer>(sentSig.Keys)) if (!p.Alive || !Sync.PeerPlayers.ContainsKey(p)) sentSig.Remove(p);
            foreach (var p in Sync.PeerPlayers.Keys)
            {
                if (!p.Alive || (sentSig.TryGetValue(p, out string had) && had == s)) continue;
                if (text == null) { var n = new JSONObject(); n["outfits"] = arr; text = n.ToString(); }
                p.Send(Msg.Info, text);
                sentSig[p] = s;
            }
        }

        // ---------------- joiner: what the host says ----------------

        public static void ClientReceive(JSONArray a)
        {
            clientMap.Clear(); clientNames.Clear();
            foreach (JSONNode e in a)
            {
                int h = e[1].AsInt, o = e[2].AsInt;
                if (h >= 0 && h < Looks && o >= 0 && o < Looks) clientMap[e[0].AsInt] = Pack(h, o);
                if (e.Count > 3 && !string.IsNullOrEmpty(e[3])) clientNames[e[0].AsInt] = e[3];
            }
            nextApply = 0;
            int mine = clientMap.TryGetValue(Sync.MyPlayerUID, out int m) ? m : 0;
            if (mine != lastMine)
            {
                Plugin.Log("look: " + clientMap.Count + " player look(s) from the host, mine " + LookName(HairOf(mine), OverallsOf(mine)));
                if (changeAsked) { Pref = mine; changeAsked = false; Menu.Toast("Your look: " + LookName(HairOf(mine), OverallsOf(mine))); }
            }
            lastMine = mine;
            // the look chosen on this PC before (once per session; the host gives another if someone wears it)
            int pref = Pref;
            if (!askedPref && Sync.MyPlayerUID >= 0)
            {
                askedPref = true;
                if (pref >= 0 && pref != mine && Coop.I != null && Coop.I.Client != null)
                {
                    var n = new JSONObject(); n["a"] = "outfit"; n["part"] = "both"; n["i"] = pref;
                    Coop.I.Client.Host.Send(Msg.Input, n.ToString());
                    Plugin.Log("look: asked the host for " + LookName(HairOf(pref), OverallsOf(pref)) + " (chosen here before)");
                }
            }
        }

        // ---------------- both: put it on the characters ----------------

        static readonly HashSet<MeshRenderer> keep = new HashSet<MeshRenderer>();
        static void Apply()
        {
            var want = Coop.Role == Role.Host ? hostMap : clientMap;
            keep.Clear();
            var players = CollectionManager.Instance.GetPlayers();
            if (players != null)
                foreach (var b in players)
                {
                    if (!b) continue;
                    int look = want.TryGetValue(b.m_UniqueID, out int l) ? l : 0;
                    if (look == 0) continue;   // the game's own (undressed below if it was ours)
                    var r = Dress(b, look);
                    if (r) keep.Add(r);
                }
            var off = new List<MeshRenderer>();
            foreach (var r in dressed.Keys) if (!keep.Contains(r)) off.Add(r);
            foreach (var r in off) Undress(r);
            Applied = dressed.Count;
        }

        static MeshRenderer Dress(BaseClass b, int look)
        {
            var root = b.m_ModelRoot;
            if (!root) return null;
            var t = root.transform.Find(HairNode);
            if (!t) { LayoutUnknown(b, "no '" + HairNode + "' node"); return null; }
            var r = t.GetComponent<MeshRenderer>();
            var f = t.GetComponent<MeshFilter>();
            if (!r || !f || !f.sharedMesh) { LayoutUnknown(b, "no mesh"); return null; }
            if (!dressed.TryGetValue(r, out var d))
            {
                var cur = f.sharedMesh;
                if (unsplitOf.TryGetValue(cur, out var gm) && partsOf.TryGetValue(gm, out var pp) && pp != null) d = new Dressed { GameMesh = gm, GameMats = pp.GameMats };
                else d = new Dressed { GameMesh = cur, GameMats = r.sharedMaterials };
            }
            var parts = PartsFor(b, d.GameMesh, d.GameMats);
            if (parts == null) return null;
            var want = MaterialsFor(parts, HairOf(look), OverallsOf(look), d.GameMats);
            if (want == null) return null;
            if (f.sharedMesh != parts.Mesh) f.sharedMesh = parts.Mesh;
            if (!Same(r.sharedMaterials, want))
            {
                r.sharedMaterials = want;
                if (d.Look != look || d.Uid != b.m_UniqueID) Plugin.Log("look: player " + b.m_UniqueID + " now has " + LookName(HairOf(look), OverallsOf(look)));
            }
            d.Look = look; d.Uid = b.m_UniqueID;
            dressed[r] = d;
            return r;
        }

        static void Undress(MeshRenderer r)
        {
            if (!dressed.TryGetValue(r, out var d)) return;
            dressed.Remove(r);
            if (!r) return;   // character or model gone
            var f = r.GetComponent<MeshFilter>();
            if (f && d.GameMesh) f.sharedMesh = d.GameMesh;
            if (d.GameMats != null) r.sharedMaterials = d.GameMats;
        }

        static void RestoreAll()
        {
            foreach (var r in new List<MeshRenderer>(dressed.Keys)) Undress(r);
            Applied = 0;
        }

        static bool Same(Material[] a, Material[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // ---------------- the model ----------------

        static Parts PartsFor(BaseClass b, Mesh mesh, Material[] gameMats)
        {
            if (partsOf.TryGetValue(mesh, out var p)) return p;
            p = null;
            try
            {
                // as in the model file: one submesh per material, hair first, overalls second
                if (mesh.subMeshCount == gameMats.Length && mesh.subMeshCount >= 2 && mesh.GetIndexCount(0) == HairIndexCount)
                {
                    var tex = gameMats[1] ? gameMats[1].mainTexture : null;
                    p = new Parts { Mesh = mesh, Merged = false, Overalls = mesh.GetIndexCount(1) == OverallIndexCount && tex, GameMats = gameMats };
                    if (p.Overalls) p.OverallPx = new RectInt(0, 0, tex.width, tex.height);
                }
                // as the game merges it: solid parts in one submesh (hair first), the face in the second
                else if (mesh.subMeshCount == 2 && gameMats.Length == 2 && mesh.GetIndexCount(0) == MergedSolidCount)
                {
                    p = Split(mesh, gameMats);
                    if (p == null) LayoutUnknown(b, "merged mesh whose first triangles are not the hair");
                }
                else LayoutUnknown(b, "submeshes " + mesh.subMeshCount + " materials " + gameMats.Length + " first " + (mesh.subMeshCount > 0 ? mesh.GetIndexCount(0) : 0));
            }
            catch (Exception e) { Plugin.Log("look: model: " + e.Message); p = null; }
            partsOf[mesh] = p;   // also remembers a failure: not tried again
            return p;
        }

        /// A copy of the game's merged mesh with the hair (and, when they check out, the overalls) as submeshes of their
        /// own. Only if those triangles really are those parts: the hair all at the top of the model (above z -1, every
        /// other solid part reaches far below), the overalls in the lower middle with vertices no other part uses.
        static Parts Split(Mesh m, Material[] gameMats)
        {
            var solid = m.GetIndices(0);
            var face = m.GetIndices(1);
            var verts = m.vertices;
            int nh = (int)HairIndexCount, no = (int)OverallIndexCount;
            float minHair = float.MaxValue, minRest = float.MaxValue;
            for (int i = 0; i < solid.Length; i++)
            {
                float z = verts[solid[i]].z;
                if (i < nh) { if (z < minHair) minHair = z; }
                else if (z < minRest) minRest = z;
            }
            if (minHair < -1.05f || minRest > -1.05f)
            {
                Plugin.Log("look: first triangles reach down to " + minHair.ToString("F2") + " (rest " + minRest.ToString("F2") + "): not the hair");
                return null;
            }
            bool overalls = OverallsCheck(m, solid, face, verts, gameMats, out var px, out var uv2);
            var hair = new int[nh]; Array.Copy(solid, 0, hair, 0, nh);
            int restFrom = overalls ? nh + no : nh;
            var rest = new int[solid.Length - restFrom]; Array.Copy(solid, restFrom, rest, 0, rest.Length);
            var s = UnityEngine.Object.Instantiate(m);
            s.name = m.name + " (coop look)";
            if (overalls)
            {
                var ov = new int[no]; Array.Copy(solid, nh, ov, 0, no);
                s.uv = uv2;
                s.subMeshCount = 4;
                s.SetIndices(hair, MeshTopology.Triangles, 0);
                s.SetIndices(ov, MeshTopology.Triangles, 1);
                s.SetIndices(rest, MeshTopology.Triangles, 2);
                s.SetIndices(face, m.GetTopology(1), 3);
            }
            else
            {
                s.subMeshCount = 3;
                s.SetIndices(hair, MeshTopology.Triangles, 0);
                s.SetIndices(rest, MeshTopology.Triangles, 1);
                s.SetIndices(face, m.GetTopology(1), 2);
            }
            unsplitOf[s] = m;
            Plugin.Log("look: split the merged player mesh (hair " + nh + (overalls ? ", overalls " + no + " from pixels " + px.x + "," + px.y + " " + px.width + "x" + px.height : ", overalls left alone") + ")");
            return new Parts { Mesh = s, Merged = true, Overalls = overalls, OverallPx = px, GameMats = gameMats };
        }

        /// The overalls are the 210 indices after the hair: their vertices sit in the lower middle of the model (the model
        /// file: x and y within 0.58, z from -2.37 to -0.97), are used by no other triangle (their texture coordinates are
        /// changed in our copy), and map to one piece of the texture. `uv2`: the mesh's coordinates with the overalls'
        /// pointing into that piece.
        static bool OverallsCheck(Mesh m, int[] solid, int[] face, Vector3[] verts, Material[] gameMats, out RectInt px, out Vector2[] uv2)
        {
            px = default(RectInt); uv2 = null;
            try
            {
                var tex = gameMats[0] ? gameMats[0].mainTexture : null;
                var uv = m.uv;
                if (!tex || uv == null || uv.Length != verts.Length) { Plugin.Log("look: no texture coordinates for the overalls"); return false; }
                int nh = (int)HairIndexCount, no = (int)OverallIndexCount;
                var ov = new HashSet<int>();
                for (int i = nh; i < nh + no; i++)
                {
                    var v = verts[solid[i]];
                    if (v.z > -0.9f || v.z < -2.45f || Mathf.Abs(v.x) > 0.65f || Mathf.Abs(v.y) > 0.65f) { Plugin.Log("look: the triangles after the hair are not the overalls (" + v + ")"); return false; }
                    ov.Add(solid[i]);
                }
                for (int i = 0; i < solid.Length; i++) if ((i < nh || i >= nh + no) && ov.Contains(solid[i])) { Plugin.Log("look: the overalls share vertices with another part"); return false; }
                foreach (var i in face) if (ov.Contains(i)) { Plugin.Log("look: the overalls share vertices with the face"); return false; }
                float u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
                foreach (var i in ov) { var c = uv[i]; u0 = Mathf.Min(u0, c.x); v0 = Mathf.Min(v0, c.y); u1 = Mathf.Max(u1, c.x); v1 = Mathf.Max(v1, c.y); }
                if (u0 < 0f || v0 < 0f || u1 > 1f || v1 > 1f) { Plugin.Log("look: overalls' texture coordinates outside the texture"); return false; }
                int W = tex.width, H = tex.height;
                int x0 = Mathf.Clamp(Mathf.FloorToInt(u0 * W) - 1, 0, W - 1), y0 = Mathf.Clamp(Mathf.FloorToInt(v0 * H) - 1, 0, H - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(u1 * W) + 1, x0 + 1, W), y1 = Mathf.Clamp(Mathf.CeilToInt(v1 * H) + 1, y0 + 1, H);
                px = new RectInt(x0, y0, x1 - x0, y1 - y0);
                if (px.width * px.height > 512 * 512) { Plugin.Log("look: overalls' piece of the texture is too big (" + px.width + "x" + px.height + ")"); return false; }
                uv2 = (Vector2[])uv.Clone();
                foreach (var i in ov) uv2[i] = new Vector2((uv[i].x * W - x0) / px.width, (uv[i].y * H - y0) / px.height);
                return true;
            }
            catch (Exception e) { Plugin.Log("look: overalls: " + e.Message); return false; }
        }

        static void LayoutUnknown(BaseClass b, string why)
        {
            if (!layoutLogged) { layoutLogged = true; Plugin.Log("look: model of player " + b.m_UniqueID + " (" + b.m_ModelName + ") not the one we know (" + why + "); leaving it alone"); }
        }

        static Material[] MaterialsFor(Parts p, int hair, int overalls, Material[] game)
        {
            if (p.Merged)
            {
                var atlas = game[0]; var faceM = game[1];
                if (!atlas) return null;
                // hair 0: the game's own (the hair keeps its texture coordinates in our copy)
                var hairM = hair > 0 ? HairMat(atlas, hair) : atlas;
                return p.Overalls
                    ? new[] { hairM, OverallMat(atlas, overalls, p.OverallPx), atlas, faceM }
                    : new[] { hairM, atlas, faceM };
            }
            var a = (Material[])game.Clone();
            if (!a[0]) return null;
            if (hair > 0) a[0] = HairMat(game[0], hair);
            if (p.Overalls && a[1] && overalls > 0) a[1] = OverallMat(game[1], overalls, p.OverallPx);
            return a;
        }

        static Material HairMat(Material orig, int c)
        {
            long key = ((long)orig.GetInstanceID() << 8) | (uint)c;
            if (mats.TryGetValue(key, out var m) && m) return m;
            m = new Material(orig) { name = "CoopHair " + HairNames[c], mainTexture = Flat(ref flatHair, HairColours[c], "CoopHair " + HairNames[c], c) };
            mats[key] = m; originalOf[m] = orig;
            return m;
        }

        /// Overalls colour c (0: the game's own blue, from the same piece of texture: our copy of the mesh points the
        /// overalls at that piece).
        static Material OverallMat(Material orig, int c, RectInt px)
        {
            long key = ((long)orig.GetInstanceID() << 8) | 0x80 | (uint)c;
            if (mats.TryGetValue(key, out var m) && m) return m;
            Texture t = null;
            try { t = Recolour(orig.mainTexture, px, c, OverallNames[c]); }
            catch (Exception e) { Plugin.Log("look: recolouring the overalls failed (" + e.Message + "): plain colour"); }
            if (!t) t = Flat(ref flatOverall, OverallColours[c], "CoopOveralls " + OverallNames[c], c);
            m = new Material(orig) { name = "CoopOveralls " + OverallNames[c], mainTexture = t };
            mats[key] = m; originalOf[m] = orig;
            return m;
        }

        static Texture2D Flat(ref Texture2D[] cache, Color32 c, string name, int i)
        {
            if (cache == null) cache = new Texture2D[Looks];
            if (cache[i]) return cache[i];
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            var px = new Color32[16];
            for (int k = 0; k < px.Length; k++) px[k] = c;
            t.SetPixels32(px);
            t.Apply(false, true);
            cache[i] = t;
            return t;
        }

        /// The overalls' piece of the texture in colour c: the blue cloth takes the new colour at the same brightness
        /// (lighter seams lighter), anything that is not blue (buttons, white) stays. c 0: the piece as it is.
        static Texture2D Recolour(Texture src, RectInt px, int c, string name)
        {
            if (!src) return null;
            var pixels = Region(src, px);
            if (pixels == null) return null;
            var to = OverallColours[c];
            var outPx = new Color32[pixels.Length];
            if (c == 0) Array.Copy(pixels, outPx, pixels.Length);
            else
            {
                int best = MostCommonBlue(pixels, out _);
                if (best < 0) { Plugin.Log("look: no blue cloth in the overalls' piece of the texture (" + Common(pixels) + ")"); return null; }
                float baseL = Lum(Unpack(best));
                if (baseL < 1f) baseL = 1f;
                for (int i = 0; i < pixels.Length; i++)
                {
                    var p = pixels[i];
                    if (!Bluish(p)) { outPx[i] = p; continue; }
                    float k = Lum(p) / baseL;
                    float r, g, b;
                    if (k <= 1f) { r = to.r * k; g = to.g * k; b = to.b * k; }
                    else { float w = Mathf.Clamp01((k - 1f) / 2f) * 0.75f; r = Mathf.Lerp(to.r, 255f, w); g = Mathf.Lerp(to.g, 255f, w); b = Mathf.Lerp(to.b, 255f, w); }
                    outPx[i] = new Color32((byte)Mathf.Clamp(r, 0, 255), (byte)Mathf.Clamp(g, 0, 255), (byte)Mathf.Clamp(b, 0, 255), p.a);
                }
            }
            var t = new Texture2D(px.width, px.height, TextureFormat.RGBA32, false) { name = "CoopOveralls " + name, filterMode = src.filterMode, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(outPx);
            t.Apply(false, true);
            return t;
        }

        /// The overalls' pixels, rows bottom to top as texture coordinates count them. A render texture can be stored
        /// upside down (0.13.11: the piece read held no blue at all): the piece is read at its height and at the mirrored
        /// height, and the one with the cloth's blue is kept.
        static Color32[] Region(Texture src, RectInt px)
        {
            long key = ((long)src.GetInstanceID() << 32) ^ ((long)px.x << 20) ^ ((long)px.y << 8) ^ (px.width * 31 + px.height);
            if (regionPx.TryGetValue(key, out var done)) return done;
            Color32[] result = null;
            try
            {
                var a = ReadPixels(src, px);
                var flip = new RectInt(px.x, src.height - px.y - px.height, px.width, px.height);
                var b = flip.y >= 0 && flip.y != px.y ? ReadPixels(src, flip) : null;
                MostCommonBlue(a, out int na);
                int nb = 0;
                if (b != null) MostCommonBlue(b, out nb);
                if (nb > na)
                {
                    // the render texture is stored upside down (Direct3D): the piece is at the mirrored height, and read
                    // from there its rows already come in texture order (0.13.12 turned them round as well: the
                    // overalls' pattern showed upside down)
                    result = b;
                    Plugin.Log("look: the overalls' piece was at the mirrored height (" + nb + " blue pixels against " + na + ")");
                }
                else result = a;
                Plugin.Log("look: overalls' piece " + px.width + "x" + px.height + ", blue pixels " + Math.Max(na, nb) + " of " + px.width * px.height);
            }
            catch (Exception e) { Plugin.Log("look: reading the overalls' texture: " + e.Message); }
            regionPx[key] = result;
            return result;
        }

        static int MostCommonBlue(Color32[] pixels, out int bluish)
        {
            bluish = 0;
            if (pixels == null) return -1;
            var counts = new Dictionary<int, int>(); int best = -1, bestN = 0;
            foreach (var c in pixels)
            {
                if (!Bluish(c)) continue;
                bluish++;
                int k = (c.r >> 3) << 10 | (c.g >> 3) << 5 | (c.b >> 3);
                counts[k] = counts.TryGetValue(k, out int n) ? n + 1 : 1;
                if (counts[k] > bestN) { bestN = counts[k]; best = k; }
            }
            return best;
        }

        static Color32 Unpack(int k) => new Color32((byte)(((k >> 10) & 31) << 3 | 4), (byte)(((k >> 5) & 31) << 3 | 4), (byte)((k & 31) << 3 | 4), 255);

        /// The commonest colours of some pixels (diagnostics).
        static string Common(Color32[] pixels)
        {
            var counts = new Dictionary<int, int>();
            foreach (var c in pixels) { int k = (c.r >> 3) << 10 | (c.g >> 3) << 5 | (c.b >> 3); counts[k] = counts.TryGetValue(k, out int n) ? n + 1 : 1; }
            var l = new List<KeyValuePair<int, int>>(counts); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            var sb = new StringBuilder();
            for (int i = 0; i < l.Count && i < 4; i++) { var c = Unpack(l[i].Key); sb.Append(i > 0 ? ", " : "").Append(c.r).Append('/').Append(c.g).Append('/').Append(c.b).Append(" x").Append(l[i].Value); }
            return sb.ToString();
        }

        static bool Bluish(Color32 c) => c.b > 60 && c.b > c.r + 40 && c.b + 10 >= c.g;
        static float Lum(Color32 c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

        /// Pixels of a texture the game may not let us read directly (its atlas): drawn into a temporary render texture first.
        static Color32[] ReadPixels(Texture src, RectInt px)
        {
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            var prev = RenderTexture.active;
            Texture2D t = null;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                t = new Texture2D(px.width, px.height, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(px.x, px.y, px.width, px.height), 0, 0, false);
                t.Apply(false);
                return t.GetPixels32();
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                if (t) UnityEngine.Object.Destroy(t);
            }
        }

        /// Build mode and the bot selector grey the world out through the game's shared material; ours follow it.
        static void FollowSaturation()
        {
            if (originalOf.Count == 0) return;
            if (saturationId < 0) saturationId = Shader.PropertyToID("_Saturation");
            foreach (var kv in originalOf)
            {
                var m = kv.Key; var o = kv.Value;
                if (!m || !o || !o.HasProperty(saturationId)) continue;
                float s = o.GetFloat(saturationId);
                if (m.GetFloat(saturationId) != s) m.SetFloat(saturationId, s);
            }
        }
    }
}
