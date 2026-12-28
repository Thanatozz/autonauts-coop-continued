// AutonautsCoop - host-authoritative co-op for Autonauts
// Version 0.14.0 - 2026-12-27 - Created with Claude
using System;
using System.IO;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace AutonautsCoop
{
    [BepInPlugin("autonauts.coop", "AutonautsCoop", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        public static string LogPath;
        public const string Version = "0.14.0";   // numbers only: BepInEx reads it, and players must match it
        public const string Stage = "Beta";
        /// What players see (menus, messages, logs): "0.14.0 Beta".
        public const string Shown = Version + " " + Stage;

        void Awake()
        {
            Instance = this;
            LogPath = Path.Combine(Paths.BepInExRootPath, "coop.log");
            // keep the last session's log (a player who got stuck restarts the game before sending it)
            try { if (File.Exists(LogPath)) { var old = LogPath + ".old"; if (File.Exists(old)) File.Delete(old); File.Move(LogPath, old); } } catch { }
            File.WriteAllText(LogPath, "");
            Log("AutonautsCoop " + Shown + " loaded. Unity " + Application.unityVersion);
            Application.runInBackground = true;
            // stress test only: two big worlds in one small sandbox; low-res textures save the memory
            if (TestBot.Big || Multi.On || Four.On || Environment.GetEnvironmentVariable("COOP_LOWTEX") == "1") { QualitySettings.masterTextureLimit = 3; Log("stress test: textures at 1/8 resolution"); }
            Diag.Init();
            Kit.LogSetup();
            var harmony = new Harmony("autonauts.coop");
            // One class at a time (what PatchAll does, without stopping at the first failure): a patch that cannot be
            // applied in some game version is logged and skipped instead of leaving the whole mod unpatched.
            int failed = 0;
            foreach (var t in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                try { harmony.CreateClassProcessor(t).Patch(); }
                catch (Exception e) { failed++; Log("patch " + t.Name + " FAILED, skipped: " + (e.InnerException ?? e)); }
            }
            AllocProf.Init(harmony); StoredTrace.Init(harmony);
            Log(failed == 0 ? "patched" : "patched, " + failed + " patch(es) skipped (see above)");
            var go = new GameObject("AutonautsCoop");
            DontDestroyOnLoad(go);
            go.AddComponent<Coop>();
            go.AddComponent<Menu>();
        }

        public static void Log(string s)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + "\n"); } catch { }
        }
    }
}
