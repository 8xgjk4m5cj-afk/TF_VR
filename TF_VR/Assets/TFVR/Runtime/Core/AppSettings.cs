using System;
using System.Collections.Generic;
using System.IO;
using TFVR.Shared;
using TFVR.Shared.Net;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>Player preferences, persisted as JSON in PlayerPrefs.</summary>
    public sealed class AppSettings
    {
        private const string Key = "tfvr.settings.v1";
        /// <summary>Automatic test runs: start from the defaults and never save, so the player's settings stay untouched.</summary>
        public static bool Temporary;

        public string PlayerName = "";
        public string PlayerGuid = "";
        public bool LeftHanded;
        public bool SnapTurn = true;
        public float SnapAngle = 45f;
        public float SmoothTurnSpeed = 120f;
        public float HeightOffset;            // seated play: added to head height (meters)
        public bool HeadRelativeMovement = true;
        public bool MirrorControls;           // swap sticks and face buttons between hands (weapon hand unchanged)
        public bool ManualReload = true;      // VR: reload by taking ammo from the hip pouch and loading the gun
        public int GraphicsQuality = 1;       // 0 low, 1 balanced, 2 high (see GraphicsQuality.cs)
        public bool HelmetHud = true;         // in-game HUD look: helmet display (true) or the classic panels (false)
        public HudLayout HudLayout = new HudLayout(); // VR: where each HUD part sits (Settings > HUD layout)
        /// <summary>Loadout picks: class id -> weapon ids for slots 0,1,2 ("" = stock).</summary>
        public Dictionary<string, string[]> Loadouts = new Dictionary<string, string[]>();

        public string LoadoutPick(string classId, int slot) =>
            classId != null && Loadouts.TryGetValue(classId, out var picks) && slot >= 0 && slot < picks.Length && !string.IsNullOrEmpty(picks[slot]) ? picks[slot] : null;

        public void SetLoadoutPick(string classId, int slot, string weaponId)
        {
            if (classId == null || slot < 0 || slot > 2) return;
            if (!Loadouts.TryGetValue(classId, out var picks)) Loadouts[classId] = picks = new[] { "", "", "" };
            picks[slot] = weaponId ?? "";
        }
        public Dictionary<string, string> Bindings = new Dictionary<string, string>(); // action -> "weapon:trigger" etc.; missing = default
        public float Volume = 0.8f;
        public float MouseSensitivity = 1f;
        public bool ForceDesktop;
        public string MasterServers = "";
        public List<string> Favorites = new List<string>();
        public List<string> History = new List<string>();

        public string HostName = "";
        public string HostMap = "koth_ridgeline";
        public int HostMaxPlayers = 12;
        public int HostBots = 6;
        public string HostPassword = "";
        public bool HostLanOnly = true;

        public static AppSettings Load()
        {
            var s = new AppSettings();
            var json = Temporary ? "" : PlayerPrefs.GetString(Key, "");
            if (!string.IsNullOrEmpty(json) && JsonValue.TryParse(json, out var j, out _))
            {
                s.PlayerName = j["playerName"].AsString(s.PlayerName);
                s.PlayerGuid = j["playerGuid"].AsString(s.PlayerGuid);
                s.LeftHanded = j["leftHanded"].AsBool(s.LeftHanded);
                s.SnapTurn = j["snapTurn"].AsBool(s.SnapTurn);
                s.SnapAngle = j["snapAngle"].AsFloat(s.SnapAngle);
                s.SmoothTurnSpeed = j["smoothTurnSpeed"].AsFloat(s.SmoothTurnSpeed);
                s.HeightOffset = j["heightOffset"].AsFloat(s.HeightOffset);
                s.HeadRelativeMovement = j["headRelativeMovement"].AsBool(s.HeadRelativeMovement);
                s.MirrorControls = j["mirrorControls"].AsBool(s.MirrorControls);
                s.ManualReload = j["manualReload"].AsBool(s.ManualReload);
                foreach (var kv in j["bindings"].Members) s.Bindings[kv.Key] = kv.Value.AsString();
                s.Volume = j["volume"].AsFloat(s.Volume);
                s.GraphicsQuality = Mathf.Clamp(j["graphicsQuality"].AsInt(s.GraphicsQuality), 0, 2);
                s.HelmetHud = j["helmetHud"].AsBool(s.HelmetHud);
                s.HudLayout = HudLayout.FromJson(j["hudLayout"]);
                foreach (var kv in j["loadouts"].Members)
                {
                    var ids = kv.Value.AsStringList();
                    var picks = new[] { "", "", "" };
                    for (var i = 0; i < 3 && i < ids.Count; i++) picks[i] = ids[i] ?? "";
                    s.Loadouts[kv.Key] = picks;
                }
                s.MouseSensitivity = j["mouseSensitivity"].AsFloat(s.MouseSensitivity);
                s.ForceDesktop = j["forceDesktop"].AsBool(s.ForceDesktop);
                s.MasterServers = j["masterServers"].AsString(s.MasterServers);
                s.Favorites = j["favorites"].AsStringList();
                s.History = j["history"].AsStringList();
                s.HostName = j["hostName"].AsString(s.HostName);
                s.HostMap = j["hostMap"].AsString(s.HostMap);
                s.HostMaxPlayers = j["hostMaxPlayers"].AsInt(s.HostMaxPlayers);
                s.HostBots = j["hostBots"].AsInt(s.HostBots);
                s.HostPassword = j["hostPassword"].AsString(s.HostPassword);
                s.HostLanOnly = j["hostLanOnly"].AsBool(s.HostLanOnly);
            }
            if (string.IsNullOrEmpty(s.PlayerGuid)) s.PlayerGuid = Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(s.PlayerName)) s.PlayerName = "Player" + UnityEngine.Random.Range(100, 999);
            if (string.IsNullOrWhiteSpace(s.HostName)) s.HostName = s.PlayerName + "'s server";
            return s;
        }

        public void Save()
        {
            if (Temporary) return;
            JsonValue List(List<string> l) { var a = JsonValue.NewArray(); foreach (var x in l) a.Add(JsonValue.From(x)); return a; }
            var binds = JsonValue.NewObject();
            foreach (var kv in Bindings) binds.Set(kv.Key, kv.Value);
            var loadouts = JsonValue.NewObject();
            foreach (var kv in Loadouts) { var a = JsonValue.NewArray(); foreach (var id in kv.Value) a.Add(JsonValue.From(id ?? "")); loadouts.Set(kv.Key, a); }
            var j = JsonValue.NewObject()
                .Set("mirrorControls", MirrorControls).Set("manualReload", ManualReload).Set("bindings", binds)
                .Set("playerName", PlayerName).Set("playerGuid", PlayerGuid).Set("leftHanded", LeftHanded).Set("snapTurn", SnapTurn)
                .Set("snapAngle", SnapAngle).Set("smoothTurnSpeed", SmoothTurnSpeed).Set("heightOffset", HeightOffset)
                .Set("headRelativeMovement", HeadRelativeMovement).Set("volume", Volume).Set("graphicsQuality", GraphicsQuality).Set("helmetHud", HelmetHud).Set("hudLayout", HudLayout.ToJson()).Set("loadouts", loadouts).Set("mouseSensitivity", MouseSensitivity)
                .Set("forceDesktop", ForceDesktop).Set("masterServers", MasterServers)
                .Set("favorites", List(Favorites)).Set("history", List(History))
                .Set("hostName", HostName).Set("hostMap", HostMap).Set("hostMaxPlayers", HostMaxPlayers).Set("hostBots", HostBots)
                .Set("hostPassword", HostPassword).Set("hostLanOnly", HostLanOnly);
            PlayerPrefs.SetString(Key, j.ToJson(false));
            PlayerPrefs.Save();
        }

        public void AddHistory(string address)
        {
            History.Remove(address);
            History.Insert(0, address);
            if (History.Count > 20) History.RemoveRange(20, History.Count - 20);
            Save();
        }

        public void ToggleFavorite(string address)
        {
            if (!Favorites.Remove(address)) Favorites.Add(address);
            Save();
        }
    }

    /// <summary>Command line options (desktop builds and the editor): -desktop, -connect host:port, -host, -map, -bots, -name.</summary>
    public static class CommandLine
    {
        private static string[] args;
        private static string[] Args => args ??= Environment.GetCommandLineArgs();

        public static bool Has(string flag) => Array.Exists(Args, a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

        public static string Get(string flag)
        {
            for (var i = 0; i < Args.Length - 1; i++)
                if (string.Equals(Args[i], flag, StringComparison.OrdinalIgnoreCase)) return Args[i + 1];
            return null;
        }

        public static int GetInt(string flag, int fallback) => int.TryParse(Get(flag), out var v) ? v : fallback;
    }

    public static class ClientPaths
    {
        /// <summary>User-made and downloaded maps. Drop .json maps here to play them in Create Server.</summary>
        public static string MapsDir => Ensure(Path.Combine(Application.persistentDataPath, "maps"));
        public static string DownloadCacheDir => Ensure(Path.Combine(Application.persistentDataPath, "maps", "downloaded"));
        public static string ListenServerDir => Ensure(Path.Combine(Application.persistentDataPath, "server"));

        private static string Ensure(string dir)
        {
            try { Directory.CreateDirectory(dir); } catch (Exception e) { Debug.LogWarning($"TF_VR: cannot create {dir}: {e.Message}"); }
            return dir;
        }

        public static bool TryParseAddress(string text, out string host, out int port)
        {
            host = null;
            port = Protocol.DefaultPort;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            var colon = text.LastIndexOf(':');
            if (colon > 0 && text.IndexOf(':') == colon)
            {
                if (!int.TryParse(text.Substring(colon + 1), out port) || port <= 0 || port > 65535) return false;
                host = text.Substring(0, colon);
            }
            else host = text;
            return host.Length > 0;
        }
    }
}
