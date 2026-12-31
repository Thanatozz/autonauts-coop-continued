// AutonautsCoop - Status.cs - who is connected and how well: the pause / lost-connection notice, the player list
// Version 0.14.1 - 2026-12-30 - Created with Claude
using System;
using System.Collections.Generic;
using System.Text;
using SimpleJSON;
using UnityEngine;

namespace AutonautsCoop
{
    /// One notice in the middle of the screen, bigger than the others, for what stops the game for a joiner. "The host
    /// paused the game" was a small notice at the top, and a joiner whose connection had dropped saw the same frozen
    /// world with no notice at all: a pause and a lost connection could not be told apart.
    public static class Banner
    {
        static GameObject go;
        static BaseText title;
        static string heading, text;
        public static string Shown => go ? text : null;   // tests/diagnostics
        public const float Scale = 1.5f, AboveCentre = 170f;   // (above the middle: the player's character is there)

        public static void Set(string newText, string newHeading)
        {
            if (newText == null) { Clear(); return; }
            if (go && heading == newHeading)
            {
                if (text != newText && title) { title.SetText(newText); text = newText; }
                return;
            }
            Clear();
            go = Notify.MakePanel(newText, 0.5f, newHeading);
            if (!go) return;
            go.name = "CoopBanner";
            heading = newHeading; text = newText;
            var panel = go.GetComponentInChildren<BasePanel>(true);
            var t = panel ? panel.transform.Find("Title") : null;
            title = t ? t.GetComponent<BaseText>() : null;
            if (title && panel) panel.SetWidth(Mathf.Clamp(title.GetPreferredWidth() + 80f, 360f, 900f));   // room for the text to change
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, AboveCentre);
            go.transform.localScale = Vector3.one * Scale;
            go.transform.SetAsLastSibling();
        }

        public static void Clear()
        {
            if (go) UnityEngine.Object.Destroy(go);
            go = null; title = null; heading = null; text = null;
        }
    }

    public static class Status
    {
        /// Joiner: no word from the host for this long means the connection is in trouble (the host sends the world
        /// many times a second, and a round-trip check every 2 s even when paused).
        public const float JoinerQuiet = 3.5f, HostQuiet = 5f;
        static float nextRoster;
        static readonly HashSet<int> quietShown = new HashSet<int>();

        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            string text = null, heading = null;
            if (Coop.Role == Role.Client && Coop.I != null && Coop.I.ClientLoaded && Coop.InGame())
            {
                var h = Coop.I.Client?.Host;
                float quiet = h != null && h.LastHeard > 0f ? now - h.LastHeard : 0f;
                if (quiet > JoinerQuiet) { heading = "Connection"; text = "No word from the host for " + (int)quiet + " s: the connection may be lost"; }
                else if (Speed.HostPaused) { heading = "Paused"; text = "The host paused the game"; }
            }
            Banner.Set(text, heading);

            if (Coop.Role == Role.Host && Coop.I != null && Coop.I.Host != null)
            {
                // a joiner gone quiet (their game froze or their connection dropped): say so until they're back or gone
                var alive = new HashSet<int>();
                foreach (var kv in Sync.PeerPlayers)
                {
                    var p = kv.Key;
                    if (!p.Alive) continue;
                    alive.Add(p.Id);
                    bool q = p.LastHeard > 0f && now - p.LastHeard > HostQuiet;
                    if (q && quietShown.Add(p.Id)) Notify.Set("quiet" + p.Id, p.Name + " is not answering: their connection may be lost");
                    else if (!q && quietShown.Remove(p.Id)) { Notify.Set("quiet" + p.Id, null); Menu.Toast(p.Name + " is back"); }
                }
                foreach (var id in new List<int>(quietShown)) if (!alive.Contains(id)) { quietShown.Remove(id); Notify.Set("quiet" + id, null); }
                if (now >= nextRoster) { nextRoster = now + 2f; HostSendRoster(); }
            }
            else if (quietShown.Count > 0) { foreach (var id in quietShown) Notify.Set("quiet" + id, null); quietShown.Clear(); }

            if (Coop.Role == Role.Off) roster.Clear();
            PlayerList.Tick();
            Pings.Tick();
        }

        // ---------------- who is connected (the player list) ----------------
        public class Row { public int Uid; public string Name; public int Ms; public bool Host; }
        static readonly List<Row> roster = new List<Row>();
        public static IList<Row> Roster => roster;

        static int Ms(Peer p) => p != null && p.Rtt >= 0f ? Mathf.RoundToInt(p.Rtt * 1000f) : -1;

        /// Host: every 2 s, everyone in the game with their round trip to the host ("roster": [uid, name, ms, host]).
        static void HostSendRoster()
        {
            roster.Clear();
            roster.Add(new Row { Uid = Sync.HostPlayerUID, Name = SteamNet.MyName(), Ms = 0, Host = true });
            foreach (var kv in Sync.PeerPlayers)
                if (kv.Key.Alive && kv.Value >= 0) roster.Add(new Row { Uid = kv.Value, Name = kv.Key.Name, Ms = Ms(kv.Key) });
            if (Sync.PeerPlayers.Count == 0) return;
            var arr = new JSONArray();
            foreach (var r in roster) { var e = new JSONArray(); e.Add(r.Uid); e.Add(r.Name); e.Add(r.Ms); e.Add(r.Host); arr.Add(e); }
            var n = new JSONObject(); n["roster"] = arr;
            string s = n.ToString();
            foreach (var p in Sync.PeerPlayers.Keys) if (p.Alive && !p.Hold) p.Send(Msg.Info, s);
        }

        public static void ClientRoster(JSONArray a)
        {
            roster.Clear();
            foreach (JSONNode e in a) roster.Add(new Row { Uid = e[0].AsInt, Name = e[1], Ms = e[2].AsInt, Host = e[3].AsBool });
            // my own round trip as measured here (fresher than the host's)
            var mine = roster.Find(r => r.Uid == Sync.MyPlayerUID);
            if (mine != null) { int ms = Ms(Coop.I.Client?.Host); if (ms >= 0) mine.Ms = ms; }
        }
    }

    /// "Look here": a quick click of the middle mouse button (or Player > PingKey) on a spot marks it for everyone for a
    /// few seconds, an arrow over it with the player's name in their hair colour; out of view, the arrow waits at the
    /// screen's edge pointing at it. Asked for because "come here" was hard to follow in a big base.
    public static class Pings
    {
        class P { public int Uid; public Vector3 At; public float Start; public GameObject Name; public BaseText Text; public UnityEngine.UI.Image Arrow; }
        static readonly List<P> live = new List<P>();
        public const float Seconds = 8f, ClickSeconds = 0.3f, ClickPixels = 8f, NameScale = 1.8f;
        static Vector3 downAt; static float downTime = -1f, lastSent;
        static BepInEx.Configuration.ConfigEntry<KeyCode> cfgKey;
        static readonly Dictionary<int, float> lastFrom = new Dictionary<int, float>();   // host: per player, against floods
        public static int Shown;   // tests

        static KeyCode Key()
        {
            if (cfgKey == null && Plugin.Instance != null)
                cfgKey = Plugin.Instance.Config.Bind("Player", "PingKey", KeyCode.None, "A key that marks the spot under the mouse for everyone (a quick middle-mouse click does too)");
            return cfgKey != null ? cfgKey.Value : KeyCode.None;
        }

        public static void Tick()
        {
            if (Coop.Role == Role.Off || !Coop.InGame() || Coop.LeavingWorld() || !CameraManager.m_ValidInstance) { Clear(); return; }
            ReadInput();
            Draw();
        }

        static bool OverUi() { var es = UnityEngine.EventSystems.EventSystem.current; return es && es.IsPointerOverGameObject(); }

        static void ReadInput()
        {
            var gsm = GameStateManager.Instance;
            if (!gsm || gsm.GetActualState() == GameStateManager.State.Paused) return;
            bool fire = false;
            var key = Key();
            if (key != KeyCode.None && Input.GetKeyDown(key) && !TypingNow()) fire = true;
            if (Input.GetMouseButtonDown(2)) { downAt = Input.mousePosition; downTime = Time.realtimeSinceStartup; }
            if (Input.GetMouseButtonUp(2) && downTime >= 0f)
            {
                // a click, not the camera's middle-button drag
                if (Time.realtimeSinceStartup - downTime < ClickSeconds && (Input.mousePosition - downAt).magnitude < ClickPixels && !OverUi()) fire = true;
                downTime = -1f;
            }
            if (!fire || Time.realtimeSinceStartup - lastSent < 0.5f) return;
            if (!Spot(out var at)) return;
            lastSent = Time.realtimeSinceStartup;
            int me = Coop.Role == Role.Host ? Sync.HostPlayerUID : Sync.MyPlayerUID;
            Add(me, at);
            var n = new JSONObject(); n["x"] = at.x; n["y"] = at.y; n["z"] = at.z;
            if (Coop.Role == Role.Client) { n["a"] = "ping"; Coop.I.Client?.Host?.Send(Msg.Input, n.ToString()); }
            else HostBroadcast(me, at, null);
        }

        static bool TypingNow()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            var sel = es ? es.currentSelectedGameObject : null;
            return sel && sel.GetComponent<UnityEngine.UI.InputField>() != null || sel && sel.GetComponent("TMP_InputField") != null;
        }

        /// The spot under the mouse, on the ground: the middle of the tile the camera ray reaches, at that tile's height.
        /// (The first thing the ray hit could be above the ground, an invisible collider or a tree's top: seen from
        /// elsewhere the mark then hung in the air.)
        static bool Spot(out Vector3 at)
        {
            at = Vector3.zero;
            var cam = CameraManager.Instance.m_Camera;
            if (!cam) return false;
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            Vector3 p;
            // the game's own pick, of the ground's tiles only (a plain ray stopped at whatever came first: zoomed out,
            // something high above the ground, and the spot below it was far nearer the camera than the mouse)
            var st = GameStateManager.Instance ? GameStateManager.Instance.GetCurrentState() : null;
            GameObject hitGo = null; Vector3 cp = Vector3.zero;
            try { if (st) hitGo = st.TestCollisionOffset(out cp, true, false, false, false, false, Input.mousePosition); } catch { hitGo = null; }
            if (hitGo) p = cp;
            else
            {
                if (Mathf.Abs(ray.direction.y) < 0.0001f) return false;
                float t = -ray.origin.y / ray.direction.y;
                if (t <= 0f) return false;
                p = ray.origin + ray.direction * t;
            }
            try
            {
                var tc = new TileCoord(p);
                at = tc.ToWorldPositionTileCentered();
                if (TileManager.Instance != null) at.y = TileManager.Instance.GetTileHeight(tc);
            }
            catch { at = new Vector3(p.x, 0f, p.z); }
            return true;
        }

        static void HostBroadcast(int uid, Vector3 at, Peer except)
        {
            var n = new JSONObject(); var p = new JSONObject();
            p["u"] = uid; p["x"] = at.x; p["y"] = at.y; p["z"] = at.z; n["ping"] = p;
            string s = n.ToString();
            foreach (var peer in Sync.PeerPlayers.Keys) if (peer.Alive && !peer.Hold && peer != except) peer.Send(Msg.Info, s);
        }

        /// Host: a joiner's ping, shown here and sent on to the others.
        public static void HostReceive(JSONNode n, Peer from)
        {
            if (!Sync.PeerPlayers.TryGetValue(from, out int uid)) return;
            float now = Time.realtimeSinceStartup;
            if (lastFrom.TryGetValue(uid, out float t) && now - t < 0.4f) return;
            lastFrom[uid] = now;
            var at = new Vector3(n["x"].AsFloat, n["y"].AsFloat, n["z"].AsFloat);
            Add(uid, at);
            HostBroadcast(uid, at, from);
        }

        public static void ClientReceive(JSONNode p) => Add(p["u"].AsInt, new Vector3(p["x"].AsFloat, p["y"].AsFloat, p["z"].AsFloat));

        static void Add(int uid, Vector3 at)
        {
            // one ping per player: a new one moves it
            var old = live.Find(x => x.Uid == uid);
            if (old != null) Kill(old);
            if (!NameTags.MakeMarker(out var go, out var text, out var arrow)) return;
            var c = NameTags.ReadableColour(Hair.HairColourOf(uid));
            string name = Hair.NameOf(uid);
            if (uid == (Coop.Role == Role.Host ? Sync.HostPlayerUID : Sync.MyPlayerUID)) name = "You";
            text.SetText(string.IsNullOrEmpty(name) ? "Here" : name);
            text.SetColour(c);
            arrow.color = c;
            live.Add(new P { Uid = uid, At = at, Start = Time.realtimeSinceStartup, Name = go, Text = text, Arrow = arrow });
            try { AudioManager.Instance.StartEvent("UIOptionSelected"); } catch { }
            Shown++;
        }

        static void Draw()
        {
            if (live.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            var cam = CameraManager.Instance.m_Camera;
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var p = live[i];
                if (now - p.Start > Seconds || !p.Name || !p.Arrow) { Kill(p); continue; }
                float bob = Mathf.Abs(Mathf.Sin((now - p.Start) * 4f)) * 14f;   // a little hop (pixels), to catch the eye
                var sp = cam.WorldToScreenPoint(p.At);   // the spot itself: the arrow's tip goes there
                var arrowGo = p.Arrow.gameObject;
                var art = p.Arrow.rectTransform;
                if (NameTags.InView(sp))
                {
                    art.pivot = new Vector2(0.5f, 0f);   // its tip (the bottom of the downward arrow) on the spot
                    arrowGo.transform.localRotation = Quaternion.identity;
                    NameTags.Put(arrowGo, new Vector2(sp.x, sp.y + bob), 1f);
                    NameTags.Put(p.Name, new Vector2(sp.x, sp.y + bob + 90f), NameScale);   // (big enough to read with the arrow)
                }
                else
                {
                    art.pivot = new Vector2(0.5f, 0.5f);
                    NameTags.EdgeOf(sp, out var edge, out var dir);
                    arrowGo.transform.localRotation = NameTags.ArrowTurn(dir);
                    NameTags.Put(arrowGo, edge, 1f);
                    NameTags.Put(p.Name, edge - dir * 80f, NameScale);
                }
            }
        }

        static void Kill(P p)
        {
            if (p.Name) UnityEngine.Object.Destroy(p.Name);
            if (p.Arrow) UnityEngine.Object.Destroy(p.Arrow.gameObject);
            live.Remove(p);
        }

        public static void Clear() { foreach (var p in new List<P>(live)) Kill(p); }
    }

    /// A small panel in the top-left corner: everyone in the game, in their hair colour, the host marked, and each
    /// joiner's round trip to the host. In the game's own panel. Player > ShowPlayerList in the config turns it off.
    public static class PlayerList
    {
        static GameObject go;
        static BasePanel panel;
        static BaseText title;
        static string shownText;
        static float nextUpdate;
        static bool failed;
        static BepInEx.Configuration.ConfigEntry<bool> cfg;
        public const float Width = 250f, Margin = 16f;
        /// The mouse is over the list: the names show where everyone is (arrows at the screen's edge for those out of view).
        public static bool Hovered;

        static bool On()
        {
            if (cfg == null && Plugin.Instance != null)
                cfg = Plugin.Instance.Config.Bind("Player", "ShowPlayerList", true, "Show who is in the game (with the host and each player's ping) in the top-left corner");
            return cfg == null || cfg.Value;
        }

        // ---- in the style of the game's side panels (the Signs panel: its title strip and its rows) ----
        class RowUi { public GameObject Go; public BaseText Name, Ping; public UnityEngine.UI.Image Swatch; }
        static GameObject tabGo;
        static RectTransform tabRect;
        static BaseText tabTitle;
        static Transform rowParent, rowTemplate;
        static readonly List<RowUi> rows = new List<RowUi>();
        static float headH, rowStep, tabWidth;
        static bool tabFailed, treeLogged;
        static string tabShown;

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++) { var r = FindDeep(t.GetChild(i), name); if (r) return r; }
            return null;
        }
        static void LogTree(Transform t, int depth, StringBuilder sb)
        {
            if (depth > 9) return;
            var rt = t as RectTransform;
            sb.Append('\n').Append(' ', depth * 2).Append(t.name);
            if (rt) sb.Append(" [").Append(rt.rect.width.ToString("F0")).Append('x').Append(rt.rect.height.ToString("F0")).Append(']');
            foreach (var c in t.GetComponents<Component>()) if (!(c is Transform)) sb.Append(' ').Append(c.GetType().Name);
            for (int i = 0; i < t.childCount; i++) LogTree(t.GetChild(i), depth + 1, sb);
        }
        static void Stretch(RectTransform r)
        {
            if (!r) return;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
        }

        static bool MakeTab()
        {
            GameObject inst = null;
            try
            {
                var prefab = AssetManager.LoadPrefab("Prefabs/Hud/Tabs/TabSigns");
                var root = HudManager.Instance ? HudManager.Instance.m_MenusRootTransform : null;
                if (!prefab || !root) throw new Exception("no signs panel to copy");
                // a copy made inactive, so the signs panel's own scripts never run (they would list signs and add a tab)
                bool was = prefab.activeSelf; prefab.SetActive(false);
                try { inst = UnityEngine.Object.Instantiate(prefab, root); } finally { prefab.SetActive(was); }
                inst.name = "CoopPlayerList";
                foreach (var t in inst.GetComponentsInChildren<Tab>(true)) UnityEngine.Object.DestroyImmediate(t);
                foreach (var s in inst.GetComponentsInChildren<SignPanel>(true)) UnityEngine.Object.DestroyImmediate(s);
                if (!treeLogged) { treeLogged = true; var sb = new StringBuilder("player list: the signs panel copied:"); LogTree(inst.transform, 0, sb); Plugin.Log(sb.ToString()); }
                var opts = inst.transform.Find("TabPanel/BasePanelOptions") as RectTransform;
                if (!opts) throw new Exception("no TabPanel/BasePanelOptions");
                foreach (var n in new[] { "TabPanel/Tab", "TabPanel/TabShadow" }) { var x = inst.transform.Find(n); if (x) UnityEngine.Object.DestroyImmediate(x.gameObject); }
                rowTemplate = FindDeep(opts, "SignPanel");
                if (!rowTemplate) throw new Exception("no SignPanel row");
                rowParent = rowTemplate.parent;
                tabTitle = null;
                foreach (var bt in opts.GetComponentsInChildren<BaseText>(true))
                    if (!bt.transform.IsChildOf(rowTemplate) && bt.name == "Title") { tabTitle = bt; break; }
                // its size: the panel's own width; the rows start where the template row is
                // compact (asked for after 0.15.2): narrower than the side panels, short rows, as tall as its rows
                tabWidth = ListWidth;
                var trt = rowTemplate as RectTransform;
                rowH = RowHeight;
                rowStep = rowH + 2f;
                var corners = new Vector3[4]; var tc = new Vector3[4];
                opts.GetWorldCorners(corners); if (trt) trt.GetWorldCorners(tc);
                float scale = opts.lossyScale.y > 0f ? opts.lossyScale.y : 1f;
                headH = trt ? Mathf.Clamp((corners[1].y - tc[1].y) / scale, 40f, 48f) : 46f;
                rowTemplate.gameObject.SetActive(false);
                // the rows go straight on the panel (in the panel's scroll view they had to be scrolled to), with no
                // scroll bars and no back button (it belongs to the signs panel)
                var panelT = opts.Find("Panel");
                rowParent = panelT ? panelT : (Transform)opts;
                foreach (var n in new[] { "BaseScrollView", "Panel/BackButton" }) { var x = opts.Find(n); if (x) x.gameObject.SetActive(false); }
                // in the top-left corner against the screen's edges, like the game's side panels on the right
                tabRect = inst.GetComponent<RectTransform>();
                tabRect.anchorMin = tabRect.anchorMax = tabRect.pivot = new Vector2(0f, 1f);
                tabRect.anchoredPosition = new Vector2(ListMargin, -ListMargin);
                tabRect.sizeDelta = new Vector2(tabWidth, PanelHeight(1));
                Stretch(inst.transform.Find("TabPanel") as RectTransform);
                Stretch(opts);
                inst.transform.SetAsFirstSibling();   // under the game's menus
                inst.SetActive(true);
                tabGo = inst; tabShown = null; rows.Clear();
                Plugin.Log("player list: made from the signs panel (" + tabWidth.ToString("F0") + " wide, head " + headH.ToString("F0") + ", rows " + rowStep.ToString("F0") + ")");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log("player list: the side panel look failed (" + e.Message + "); the plain panel instead");
                if (inst) UnityEngine.Object.Destroy(inst);
                tabGo = null; tabFailed = true;
                return false;
            }
        }

        static float rowH;
        public const float ListWidth = 205f, RowHeight = 22f, ListMargin = 8f, PingWidth = 54f, RowInset = 10f;
        static float PanelHeight(int n) => headH + Math.Max(1, n) * rowStep + 8f;

        /// The round trip's colour, as games show it: good, so-so, bad.
        static Color PingColour(Status.Row r)
        {
            if (r.Host || r.Ms < 0) return new Color(0.35f, 0.38f, 0.45f);
            if (r.Ms < 100) return new Color(0.20f, 0.55f, 0.25f);
            if (r.Ms < 170) return new Color(0.70f, 0.52f, 0.15f);
            return new Color(0.78f, 0.30f, 0.20f);
        }

        static void Align(BaseText t, string how)
        {
            var tmp = t ? t.GetComponent("TextMeshProUGUI") : null;
            if (tmp == null) return;
            try
            {
                var p = tmp.GetType().GetProperty("alignment");
                if (p != null) p.SetValue(tmp, Enum.Parse(p.PropertyType, how), null);
                SetProp(tmp, "enableWordWrapping", false);
                var fs = tmp.GetType().GetProperty("fontSize");
                float size = fs != null ? (float)fs.GetValue(tmp, null) : 18f;
                SetProp(tmp, "fontSizeMax", size);
                SetProp(tmp, "fontSizeMin", Mathf.Min(size, 10f));
                SetProp(tmp, "enableAutoSizing", true);   // a long name gets smaller instead of running into the ping
            }
            catch (Exception e) { Plugin.Log("player list: text alignment: " + e.Message); }
        }

        static RectTransform Place(Transform t, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var r = t as RectTransform;
            if (!r) return null;
            r.anchorMin = aMin; r.anchorMax = aMax; r.pivot = pivot; r.anchoredPosition = pos; r.sizeDelta = size;
            return r;
        }

        static RowUi MakeRow()
        {
            var g = UnityEngine.Object.Instantiate(rowTemplate.gameObject, rowParent);
            g.name = "PlayerRow"; g.SetActive(true);
            foreach (var n in new[] { "LookButton", "ShoutButton" }) { var x = g.transform.Find(n); if (x) x.gameObject.SetActive(false); }
            var r = new RowUi { Go = g };
            // the row: the panel's width less a margin each side, the template's height
            Place(g.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(tabWidth - 2f * RowInset, rowH));
            // a plain list, no box per row: the row's rounded backing lends its shape to the player's colour dot
            var back = g.transform.Find("Panel");
            var backImg = back ? back.GetComponent<UnityEngine.UI.Image>() : null;
            var rounded = backImg ? backImg.sprite : null;
            if (back) back.gameObject.SetActive(false);
            var imgT = g.transform.Find("Image");
            r.Swatch = imgT ? imgT.GetComponent<UnityEngine.UI.Image>() : null;
            if (r.Swatch)
            {
                r.Swatch.sprite = rounded; r.Swatch.type = UnityEngine.UI.Image.Type.Simple; r.Swatch.preserveAspect = false;
                Place(imgT, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(2f, 0f), new Vector2(12f, 12f));
            }
            var nameT = g.transform.Find("Name");
            r.Name = nameT ? nameT.GetComponent<BaseText>() : null;
            if (nameT)
            {
                // the ping on the right (a copy of the name text); the name between the square and the ping
                var pingGo = UnityEngine.Object.Instantiate(nameT.gameObject, g.transform);
                pingGo.name = "Ping";
                r.Ping = pingGo.GetComponent<BaseText>();
                Place(pingGo.transform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-6f, 0f), new Vector2(PingWidth, 0f));
                var nrt = nameT as RectTransform;
                if (nrt) { nrt.anchorMin = Vector2.zero; nrt.anchorMax = Vector2.one; nrt.pivot = new Vector2(0f, 0.5f); nrt.offsetMin = new Vector2(20f, 0f); nrt.offsetMax = new Vector2(-(PingWidth + 6f), 0f); }
                Align(r.Name, "MidlineLeft");
                Align(r.Ping, "MidlineRight");
            }
            return r;
        }

        static void FillTab()
        {
            var roster = Status.Roster;
            var sig = new StringBuilder();
            foreach (var r in roster) sig.Append(r.Uid).Append(r.Name).Append(r.Ms).Append(r.Host).Append(Hair.HairColourOf(r.Uid).GetHashCode()).Append('|');
            string s = sig.ToString();
            if (s == tabShown) return;
            tabShown = s;
            while (rows.Count < roster.Count) rows.Add(MakeRow());
            for (int i = 0; i < rows.Count; i++)
            {
                var ui = rows[i];
                bool on = i < roster.Count;
                if (ui.Go.activeSelf != on) ui.Go.SetActive(on);
                if (!on) continue;
                var r = roster[i];
                int me = Coop.Role == Role.Host ? Sync.HostPlayerUID : Sync.MyPlayerUID;
                var c = OnLight(Hair.HairColourOf(r.Uid));
                if (ui.Name) { ui.Name.SetText(Clean(r.Name) + (r.Uid == me ? " (you)" : "")); ui.Name.SetColour(c); }
                if (ui.Ping) { ui.Ping.SetText(r.Host ? "host" : r.Ms >= 0 ? r.Ms + " ms" : "..."); ui.Ping.SetColour(PingColour(r)); }
                if (ui.Swatch) ui.Swatch.color = Hair.HairColourOf(r.Uid);
                var rt = ui.Go.GetComponent<RectTransform>();
                if (rt) rt.anchoredPosition = new Vector2(RowInset, -(headH + i * rowStep));
            }
            if (tabTitle) tabTitle.SetText("Players: " + roster.Count);
            tabRect.sizeDelta = new Vector2(tabWidth, PanelHeight(roster.Count));
        }

        public static void Tick()
        {
            var gsm = GameStateManager.Instance;
            // the normal view only: the game's other modes put their title in that corner
            bool show = Coop.Role != Role.Off && !failed && On() && Coop.InGame() && !Coop.LeavingWorld() && gsm
                        && gsm.GetActualState() == GameStateManager.State.Normal && Status.Roster.Count > 0;
            if (!show) { Hovered = false; if (go && go.activeSelf) go.SetActive(false); if (tabGo && tabGo.activeSelf) tabGo.SetActive(false); return; }
            if (!tabFailed)
            {
                try
                {
                    if (!tabGo && !MakeTab()) goto plain;
                    if (!tabGo.activeSelf) tabGo.SetActive(true);
                    var canvasT = tabRect.GetComponentInParent<Canvas>();
                    var camT = canvasT && canvasT.renderMode != RenderMode.ScreenSpaceOverlay ? canvasT.worldCamera : null;
                    Hovered = RectTransformUtility.RectangleContainsScreenPoint(tabRect, Input.mousePosition, camT);
                    if (Time.realtimeSinceStartup < nextUpdate) return;
                    nextUpdate = Time.realtimeSinceStartup + 0.5f;
                    FillTab();
                    return;
                }
                catch (Exception e)
                {
                    Plugin.Log("player list (side panel look): " + e.Message + "; the plain panel instead");
                    if (tabGo) UnityEngine.Object.Destroy(tabGo);
                    tabGo = null; tabFailed = true;
                }
            }
            plain:
            // the mouse over the list: arrows to everyone off screen (NameTags)
            var pr = panel ? panel.GetComponent<RectTransform>() : null;
            var canvas = pr ? pr.GetComponentInParent<Canvas>() : null;
            var cam = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Hovered = go && go.activeSelf && pr && RectTransformUtility.RectangleContainsScreenPoint(pr, Input.mousePosition, cam);
            float now = Time.realtimeSinceStartup;
            if (go && go.activeSelf && now < nextUpdate) return;
            nextUpdate = now + 0.5f;
            try
            {
                if (!go && !Make()) return;
                if (!go.activeSelf) go.SetActive(true);
                string t = Text(out int lines);
                if (t == shownText) return;
                shownText = t;
                title.SetText(t);
                if (heading) heading.SetText("Players: " + lines);
                float h = title.GetPreferredHeight();
                var trt = title.GetComponent<RectTransform>();
                trt.sizeDelta = new Vector2(-24f, h);
                panel.SetHeight(topGap + h + 12f);
            }
            catch (Exception e) { failed = true; Plugin.Log("player list: " + e.Message); if (go) UnityEngine.Object.Destroy(go); go = null; }
        }

        static float topGap;
        static BaseText heading;

        static void SetProp(object o, string name, object v)
        {
            try { var p = o?.GetType().GetProperty(name); if (p != null && p.CanWrite) p.SetValue(o, v, null); }
            catch (Exception e) { Plugin.Log("player list: " + name + ": " + e.Message); }
        }

        static bool Make()
        {
            go = Notify.MakePanel("x", 1f, "Players");
            if (!go) { failed = true; Plugin.Log("player list: no panel here"); return false; }
            go.name = "CoopPlayerList";
            panel = go.GetComponentInChildren<BasePanel>(true);
            var tt = panel ? panel.transform.Find("Title") : null;
            title = tt ? tt.GetComponent<BaseText>() : null;
            if (!panel || !title) { UnityEngine.Object.Destroy(go); go = null; failed = true; Plugin.Log("player list: the panel has no text"); return false; }
            heading = null;
            foreach (var other in panel.GetComponentsInChildren<BaseText>(true)) if (other != title) { heading = other; break; }
            // the warning panel's text is made without markup: turn it on (colours, the left alignment, the ping column)
            var tmp = title.GetComponent("TextMeshProUGUI");
            SetProp(tmp, "richText", true);
            SetProp(tmp, "enableWordWrapping", false);
            // the text right under the heading, the panel as tall as its rows (it kept the notice's height)
            var prt = panel.GetComponent<RectTransform>();
            var trt = title.GetComponent<RectTransform>();
            topGap = Mathf.Clamp(prt.rect.yMax - (trt.localPosition.y + trt.rect.yMax), 24f, 70f);
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f); trt.pivot = new Vector2(0.5f, 1f);
            trt.anchoredPosition = new Vector2(0f, -topGap);
            trt.sizeDelta = new Vector2(-24f, 20f);
            panel.SetWidth(Width);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(Margin, -Margin);
            var pr = panel.GetComponent<RectTransform>();
            pr.anchorMin = pr.anchorMax = pr.pivot = new Vector2(0f, 1f);
            pr.anchoredPosition = Vector2.zero;
            go.transform.SetAsFirstSibling();   // under the game's menus
            shownText = null;
            return true;
        }

        static string Text(out int lines)
        {
            var sb = new StringBuilder("<align=left>");
            lines = 0;
            foreach (var r in Status.Roster)
            {
                if (lines > 0) sb.Append('\n');
                lines++;
                Color32 c = OnLight(Hair.HairColourOf(r.Uid));
                sb.Append("<color=#").Append(c.r.ToString("X2")).Append(c.g.ToString("X2")).Append(c.b.ToString("X2")).Append(">")
                  .Append(Clean(r.Name)).Append("</color>");
                if (r.Uid == (Coop.Role == Role.Host ? Sync.HostPlayerUID : Sync.MyPlayerUID)) sb.Append(" (you)");
                sb.Append("<pos=72%>").Append(r.Host ? "host" : r.Ms >= 0 ? r.Ms + " ms" : "...");
            }
            return sb.ToString();
        }

        /// The hair colour, a little darker when it is too bright to read on the panel (the blonde).
        static Color32 OnLight(Color32 c32)
        {
            Color c = c32;
            float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
            if (lum > 0.6f) c = Color.Lerp(c, Color.black, 0.35f);
            return c;
        }

        /// A name as plain text (no markup of its own) and not longer than the panel.
        static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "?";
            s = s.Replace("<", "").Replace(">", "");
            return s.Length > 18 ? s.Substring(0, 17) + "…" : s;
        }
    }
}
