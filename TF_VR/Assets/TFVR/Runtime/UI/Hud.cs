using System.Collections.Generic;
using System.Linq;
using System.Text;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TFVR.Client
{
    /// <summary>
    /// In-game HUD. Desktop: screen overlay. VR: a world-space "visor" panel 1m in front of the eyes, elements kept
    /// toward the edges of view. Same layout code for both.
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        private const float W = 1600, H = 900;
        private Canvas canvas;
        private Text health, healthLabel, ammo, weaponName, timer, objective, center, chat, feed, respawn, scoreboardText, hint;
        private Image healthBar, hurtFlash, hitMarker, crosshair, scoreboardBg;
        private float centerUntil, hintUntil, hitUntil, hurtUntil;
        private readonly List<(string text, float until)> feedLines = new List<(string, float)>();
        private readonly List<(string text, float until)> chatLines = new List<(string, float)>();
        private bool xr;

        public static Hud Create(PlayerRig rig)
        {
            var go = new GameObject("HUD");
            DontDestroyOnLoad(go);
            var hud = go.AddComponent<Hud>();
            hud.xr = rig.IsXR;
            if (rig.IsXR)
            {
                go.transform.SetParent(rig.Head, false);
                go.transform.localPosition = new Vector3(0, -0.02f, 1.0f);
                hud.canvas = go.AddComponent<Canvas>();
                hud.canvas.renderMode = RenderMode.WorldSpace;
                var rt = (RectTransform)go.transform;
                rt.sizeDelta = new Vector2(W, H);
                rt.localScale = Vector3.one * 0.00068f;
                hud.canvas.sortingOrder = 10;
            }
            else
            {
                hud.canvas = go.AddComponent<Canvas>();
                hud.canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = go.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(W, H);
                scaler.matchWidthOrHeight = 0.5f;
            }
            hud.Build();
            hud.SetVisible(false);
            return hud;
        }

        private Text L(string text, int size, TextAnchor align, Vector2 anchor, Vector2 pos, Vector2 sizePx, FontStyle style = FontStyle.Bold)
        {
            var t = UIFactory.Label(canvas.transform, text, size, align, UIFactory.TextColor, style);
            UIFactory.Anchor(t.rectTransform, anchor, anchor, pos, sizePx);
            var shadow = t.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(2, -2);
            return t;
        }

        private void Build()
        {
            var root = canvas.transform;
            hurtFlash = UIFactory.Panel(root, new Color(0.8f, 0.05f, 0.02f, 0f), "Hurt");
            UIFactory.Stretch(hurtFlash.rectTransform);
            hurtFlash.raycastTarget = false;

            var hpBg = UIFactory.Panel(root, new Color(0, 0, 0, 0.45f), "Health Bg");
            UIFactory.Anchor(hpBg.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(xr ? 220 : 40, xr ? 150 : 40), new Vector2(300, 110));
            healthBar = UIFactory.Panel(hpBg.transform, new Color(0.45f, 0.85f, 0.45f, 0.9f), "Health Bar");
            healthBar.rectTransform.anchorMin = new Vector2(0, 0);
            healthBar.rectTransform.anchorMax = new Vector2(1, 0);
            healthBar.rectTransform.pivot = new Vector2(0, 0);
            healthBar.rectTransform.sizeDelta = new Vector2(0, 12);
            health = UIFactory.Label(hpBg.transform, "125", 72, TextAnchor.MiddleLeft, UIFactory.TextColor, FontStyle.Bold);
            UIFactory.Stretch(health.rectTransform, 20, 0, 0, 12);
            healthLabel = UIFactory.Label(hpBg.transform, "HEALTH", 22, TextAnchor.UpperRight, UIFactory.TextDim, FontStyle.Bold);
            UIFactory.Stretch(healthLabel.rectTransform, 0, 10, 14, 0);

            ammo = L("6 / 32", 56, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(xr ? -220 : -40, xr ? 175 : 65), new Vector2(420, 80));
            ammo.rectTransform.pivot = new Vector2(1, 0);
            weaponName = L("Scattergun", 26, TextAnchor.LowerRight, new Vector2(1, 0), new Vector2(xr ? -220 : -40, xr ? 150 : 40), new Vector2(420, 34), FontStyle.Normal);
            weaponName.rectTransform.pivot = new Vector2(1, 0);

            timer = L("", 40, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, xr ? -120 : -16), new Vector2(700, 50));
            timer.rectTransform.pivot = new Vector2(0.5f, 1);
            objective = L("", 28, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, xr ? -168 : -64), new Vector2(1100, 80), FontStyle.Normal);
            objective.rectTransform.pivot = new Vector2(0.5f, 1);
            objective.supportRichText = true;

            center = L("", 46, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 170), new Vector2(1300, 140));
            hint = L("", 30, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, -170), new Vector2(1200, 60), FontStyle.Normal);
            respawn = L("", 40, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 40), new Vector2(1200, 160));

            feed = L("", 24, TextAnchor.UpperRight, new Vector2(1, 1), new Vector2(xr ? -230 : -30, xr ? -130 : -20), new Vector2(700, 260), FontStyle.Normal);
            feed.rectTransform.pivot = new Vector2(1, 1);
            chat = L("", 24, TextAnchor.LowerLeft, new Vector2(0, 0), new Vector2(xr ? 220 : 40, xr ? 280 : 170), new Vector2(760, 240), FontStyle.Normal);
            chat.rectTransform.pivot = new Vector2(0, 0);

            crosshair = UIFactory.Panel(root, new Color(1, 1, 1, 0.85f), "Crosshair");
            UIFactory.Anchor(crosshair.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(6, 6));
            crosshair.gameObject.SetActive(!xr);
            hitMarker = UIFactory.Panel(root, new Color(1f, 0.95f, 0.6f, 0f), "Hit");
            UIFactory.Anchor(hitMarker.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(26, 26));
            hitMarker.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);

            scoreboardBg = UIFactory.Panel(root, new Color(0.08f, 0.07f, 0.065f, 0.9f), "Scoreboard");
            UIFactory.Anchor(scoreboardBg.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1240, 700));
            scoreboardText = UIFactory.Label(scoreboardBg.transform, "", 24, TextAnchor.UpperLeft, UIFactory.TextColor);
            scoreboardText.font = UIFactory.Font;
            UIFactory.Stretch(scoreboardText.rectTransform, 30, 24, 30, 24);
            scoreboardBg.gameObject.SetActive(false);
        }

        public void SetVisible(bool visible) => canvas.enabled = visible;

        public void SetHealth(int hp, int max, bool alive)
        {
            health.text = alive ? hp.ToString() : "--";
            var frac = max > 0 ? Mathf.Clamp01(hp / (float)max) : 0f;
            var over = hp > max;
            healthBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(hp / (float)Mathf.Max(1, max)), 0);
            healthBar.color = over ? new Color(0.45f, 0.8f, 1f) : frac < 0.35f ? new Color(0.95f, 0.3f, 0.25f) : new Color(0.45f, 0.85f, 0.45f);
            health.color = frac < 0.35f && alive ? new Color(1f, 0.45f, 0.4f) : UIFactory.TextColor;
        }

        public void SetWeapon(WeaponDef def, int clip, int reserve, bool reloading)
        {
            if (def == null) { ammo.text = ""; weaponName.text = ""; return; }
            weaponName.text = def.Name + (reloading ? "  (reloading)" : "");
            if (!def.UsesAmmo) ammo.text = def.Kind == WeaponKind.Beam ? "BEAM" : "";
            else if (def.MaxReserve == 0) ammo.text = clip.ToString();
            else ammo.text = $"{clip} <size=34>/ {reserve}</size>";
            ammo.color = def.UsesAmmo && clip == 0 ? new Color(1f, 0.45f, 0.4f) : UIFactory.TextColor;
        }

        public void SetGameState(GameStateBlock g, MapWorld world, Team local)
        {
            if (g == null) return;
            string Clock(float s) { if (s < 0) return ""; var t = Mathf.CeilToInt(s); return $"{t / 60}:{t % 60:00}"; }
            var sb = new StringBuilder();
            switch (g.State)
            {
                case RoundState.WaitingForPlayers: timer.text = "Waiting for players"; break;
                case RoundState.Pregame: timer.text = "Starting in " + Clock(g.StateTimeLeft); break;
                case RoundState.Setup: timer.text = "Setup " + Clock(g.StateTimeLeft); break;
                case RoundState.RoundEnd: timer.text = g.Winner == Team.Unassigned ? "Stalemate" : $"{Teams.Name(g.Winner)} wins!"; break;
                case RoundState.GameOver: timer.text = "Map complete"; break;
                default: timer.text = g.StateTimeLeft >= 0 ? Clock(g.StateTimeLeft) : (g.MapTimeLeft >= 0 ? Clock(g.MapTimeLeft) : ""); break;
            }
            var red = "<color=#e0574a>";
            var blue = "<color=#5c93db>";
            switch (g.Mode)
            {
                case GameModeKind.Koth:
                    sb.Append($"{red}RED {Clock(g.RedTimer)}</color>     {blue}BLUE {Clock(g.BlueTimer)}</color>");
                    if (g.Points.Count > 0)
                    {
                        var p = g.Points[0];
                        if (p.LockedForRed && p.LockedForBlue && g.State == RoundState.Running) sb.Append("\n<size=22>Point locked</size>");
                        else if (p.Contested) sb.Append("\n<size=22>CONTESTED</size>");
                        else if (p.Progress > 0) sb.Append($"\n<size=22>{Teams.Name(p.CappingTeam)} capturing {Mathf.RoundToInt(p.Progress * 100)}%</size>");
                    }
                    break;
                case GameModeKind.Cp:
                    for (var i = 0; i < g.Points.Count; i++)
                    {
                        var p = g.Points[i];
                        var c = p.Owner == Team.Red ? red : p.Owner == Team.Blue ? blue : "<color=#e8e2d6>";
                        sb.Append(c).Append('[').Append((char)('A' + i));
                        if (p.Progress > 0) sb.Append(' ').Append(Mathf.RoundToInt(p.Progress * 100)).Append('%');
                        sb.Append("]</color>  ");
                    }
                    break;
                case GameModeKind.Ctf:
                    sb.Append($"{red}RED {g.RedScore}</color>   {blue}BLUE {g.BlueScore}</color>");
                    foreach (var f in g.Flags)
                    {
                        if (f.Status == FlagStatus.Home) continue;
                        sb.Append($"\n<size=22>{Teams.Name(f.Team)} flag {(f.Status == FlagStatus.Carried ? "TAKEN" : $"dropped ({Mathf.CeilToInt(f.ReturnIn)}s)")}</size>");
                    }
                    break;
                default:
                    sb.Append($"{red}RED {g.RedScore}</color>   {blue}BLUE {g.BlueScore}</color>");
                    break;
            }
            objective.text = sb.ToString();
        }

        public void Center(string text, float seconds = 3f, Color? color = null)
        {
            center.text = text;
            center.color = color ?? UIFactory.TextColor;
            centerUntil = Time.time + seconds;
        }

        public void Hint(string text, float seconds = 2f)
        {
            hint.text = text;
            hintUntil = Time.time + seconds;
        }

        public void SetRespawn(string text) => respawn.text = text ?? "";

        public void KillFeed(string line)
        {
            feedLines.Add((line, Time.time + 6f));
            if (feedLines.Count > 6) feedLines.RemoveAt(0);
            feed.text = string.Join("\n", feedLines.Select(f => f.text));
        }

        public void Chat(string line)
        {
            chatLines.Add((line, Time.time + 12f));
            if (chatLines.Count > 7) chatLines.RemoveAt(0);
            chat.text = string.Join("\n", chatLines.Select(c => c.text));
        }

        public void HitMarker() => hitUntil = Time.time + 0.15f;
        public void Hurt() => hurtUntil = Time.time + 0.3f;

        public void ShowScoreboard(bool show, ClientSession s)
        {
            scoreboardBg.gameObject.SetActive(show);
            if (!show || s == null) return;
            var sb = new StringBuilder();
            sb.Append($"<size=34><b>{s.ServerName}</b></size>   <color=#b8ad9e>{s.MapName}  ·  {GameModes.Title(s.Mode)}</color>\n\n");
            foreach (var team in new[] { Team.Red, Team.Blue })
            {
                var color = team == Team.Red ? "#e0574a" : "#5c93db";
                var players = s.Players.Values.Where(p => p.Team == team).OrderByDescending(p => p.Score).ToList();
                var score = team == Team.Red ? s.Game?.RedScore ?? 0 : s.Game?.BlueScore ?? 0;
                sb.Append($"<color={color}><b>{Teams.Name(team).ToUpper()}  {score}</b>   ({players.Count} players)</color>\n");
                sb.Append("<color=#b8ad9e>  Name                          Class        Score  K   D   A   Ping</color>\n");
                foreach (var p in players)
                {
                    var cls = s.Defs?.Class(p.ClassId == Protocol.NoClass ? -1 : p.ClassId)?.Name ?? "-";
                    var me = p.Id == s.LocalId ? "<color=#ffd27a>" : "";
                    var end = p.Id == s.LocalId ? "</color>" : "";
                    var name = p.Name.Length > 26 ? p.Name.Substring(0, 25) + "~" : p.Name;
                    sb.Append($"{me}  {name,-28}  {cls,-11} {p.Score,5}  {p.Kills,-3} {p.Deaths,-3} {p.Assists,-3} {(p.IsBot ? "BOT" : p.Ping.ToString()),4}{(p.Alive ? "" : "  dead")}{end}\n");
                }
                sb.Append('\n');
            }
            var spectators = s.Players.Values.Where(p => !Teams.IsPlaying(p.Team)).Select(p => p.Name).ToList();
            if (spectators.Count > 0) sb.Append($"<color=#b8ad9e>Spectators: {string.Join(", ", spectators)}</color>");
            scoreboardText.text = sb.ToString();
        }

        private void Update()
        {
            var now = Time.time;
            if (center.text.Length > 0 && now > centerUntil) center.text = "";
            if (hint.text.Length > 0 && now > hintUntil) hint.text = "";
            var hit = Mathf.Clamp01((hitUntil - now) / 0.15f);
            hitMarker.color = new Color(1f, 0.95f, 0.6f, hit);
            var hurt = Mathf.Clamp01((hurtUntil - now) / 0.3f);
            hurtFlash.color = new Color(0.8f, 0.05f, 0.02f, hurt * 0.28f);
            if (feedLines.Count > 0 && feedLines[0].until < now) { feedLines.RemoveAt(0); feed.text = string.Join("\n", feedLines.Select(f => f.text)); }
            if (chatLines.Count > 0 && chatLines[0].until < now) { chatLines.RemoveAt(0); chat.text = string.Join("\n", chatLines.Select(c => c.text)); }
        }

        public void SetCrosshair(bool on)
        {
            if (!xr) crosshair.gameObject.SetActive(on);
        }

        public void ClearTransient()
        {
            feedLines.Clear();
            chatLines.Clear();
            feed.text = chat.text = center.text = hint.text = respawn.text = "";
        }
    }
}
