using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// Everything that happens while connected to a server: handshake, map download/loading, roster, snapshot
    /// interpolation, the local player's spawn/death/state stream, and routing events to the HUD and menus.
    /// </summary>
    public sealed class ClientSession
    {
        public enum Phase { Handshake, DownloadingMap, InGame }

        public readonly GameApp App;
        public readonly NetClient Net;
        public readonly string Address;
        public Phase State { get; private set; } = Phase.Handshake;
        public string StatusText { get; private set; } = "Connecting...";
        public float Progress { get; private set; }

        public GameDefs Defs { get; private set; } = GameDefs.CreateDefault();
        public byte LocalId { get; private set; }
        public bool IsAdmin { get; private set; }
        public bool IsListenServer { get; private set; }
        public string ServerName { get; private set; } = "";
        public string Motd { get; private set; } = "";
        public string MapName { get; private set; } = "";
        public GameModeKind Mode { get; private set; }
        public MapWorld World { get; private set; }
        public readonly Dictionary<byte, PlayerInfoEntry> Players = new Dictionary<byte, PlayerInfoEntry>();
        public readonly Dictionary<byte, RemotePlayerView> Avatars = new Dictionary<byte, RemotePlayerView>();
        public GameStateBlock Game { get; private set; }
        public LocalStateBlock Local { get; private set; } = new LocalStateBlock();
        public MapListMsg MapList { get; private set; } = new MapListMsg();
        public bool Alive { get; private set; }
        public float RespawnAt { get; private set; }
        public int LocalClass { get; private set; } = -1;
        public LocalWeapons Weapons { get; private set; }

        public Team LocalTeam => Players.TryGetValue(LocalId, out var p) ? p.Team : Team.Unassigned;
        public float ServerTime => Time.realtimeSinceStartup + timeOffset;
        public float RenderTime => ServerTime - GameConstants.SnapshotInterpDelay;

        private string mapHash = "";
        private MemoryStream download;
        private byte teleportId;
        private uint stateSeq;
        private float nextState;
        private float timeOffset;
        private bool timeSynced;
        private bool teamPromptShown;
        private string lastKiller = "";
        private readonly MultiKill multiKill;
        private uint lastTick;
        private readonly Dictionary<ushort, ProjectileVisual> projectiles = new Dictionary<ushort, ProjectileVisual>();
        private readonly Dictionary<ushort, PickupView> droppedItems = new Dictionary<ushort, PickupView>();
        private RoundState lastRoundState = RoundState.WaitingForPlayers;

        private sealed class ProjectileVisual
        {
            public GameObject Go;
            public Vector3 Pos, Vel;
            public float Time;
            public float Seen;
        }

        public ClientSession(GameApp app, NetClient net, string address)
        {
            App = app;
            Net = net;
            Address = address;
            multiKill = new MultiKill(app);
            Net.OnMessage += HandleMessage;
            Net.OnSnapshot += HandleSnapshot;
        }

        // ------------------------------------------------------------------ messages

        private void HandleMessage(S2C type, NetReader r)
        {
            switch (type)
            {
                case S2C.Welcome: OnWelcome(WelcomeMsg.Read(r)); break;
                case S2C.Reject: break; // the NetClient closes with the reason
                case S2C.MapChunk: OnMapChunk(MapChunkMsg.Read(r)); break;
                case S2C.MapChange: OnMapChange(MapChangeMsg.Read(r)); break;
                case S2C.PlayerInfo:
                {
                    var n = r.ReadByte();
                    for (var i = 0; i < n; i++) OnPlayerInfo(PlayerInfoEntry.Read(r));
                    break;
                }
                case S2C.PlayerLeft:
                {
                    var id = r.ReadByte();
                    Players.Remove(id);
                    if (Avatars.TryGetValue(id, out var av)) { UnityEngine.Object.Destroy(av.gameObject); Avatars.Remove(id); }
                    break;
                }
                case S2C.Spawn: OnSpawn(SpawnMsg.Read(r)); break;
                case S2C.SetPosition:
                {
                    var m = SetPositionMsg.Read(r);
                    teleportId = m.TeleportId;
                    var rig = App.Rig;
                    rig.Teleport(m.Position.ToUnity(), rig.HeadYaw);
                    rig.Motor.Velocity = m.Velocity.ToUnity();
                    break;
                }
                case S2C.Impulse: App.Rig.Motor.ApplyImpulse(r.ReadVec3().ToUnity()); break;
                case S2C.Damage: OnDamage(DamageMsg.Read(r)); break;
                case S2C.Death: OnDeath(DeathMsg.Read(r)); break;
                case S2C.FireFx: OnFireFx(FireFxMsg.Read(r)); break;
                case S2C.Explosion:
                {
                    var e = ExplosionMsg.Read(r);
                    var pos = e.Position.ToUnity();
                    if (e.Crit) App.Fx.CritExplosion(pos, e.Radius, MaterialLibrary.TeamColor(TeamOf(e.OwnerId)));
                    else App.Fx.Explosion(pos, e.Radius);
                    App.Sounds.Play("explosion", pos, 1f);
                    var d = Vector3.Distance(pos, App.Rig.Head.position);
                    if (d < e.Radius * 2.5f) App.Haptic(Mathf.Lerp(0.9f, 0.2f, d / (e.Radius * 2.5f)), 0.2f, both: true);
                    break;
                }
                case S2C.Chat:
                {
                    var c = ChatMsg.Read(r);
                    var name = c.FromId == 0 ? "<color=#ffd27a>Console</color>" : Colored(c.FromId);
                    App.Hud.Chat($"{(c.TeamOnly ? "(TEAM) " : "")}{name}: {Escape(c.Text)}");
                    break;
                }
                case S2C.ServerMessage:
                {
                    var m = ServerMessageMsg.Read(r);
                    if (m.Kind == MessageKind.Center) App.Hud.Center(m.Text, Mathf.Max(2f, m.Duration));
                    else if (m.Kind == MessageKind.Hint)
                    {
                        App.Hud.Hint(m.Text, Mathf.Max(1.5f, m.Duration));
                        if (m.Text == "Resupplied") App.Sounds.Play2D("resupply", 0.6f);
                    }
                    else App.Hud.Chat("<color=#b8ad9e>" + Escape(m.Text) + "</color>");
                    break;
                }
                case S2C.ObjectiveEvent: OnObjective(ObjectiveEventMsg.Read(r)); break;
                case S2C.RoundEvent: OnRound(RoundEventMsg.Read(r)); break;
                case S2C.PickupEvent:
                {
                    var p = PickupEventMsg.Read(r);
                    if (World != null && p.PickupIndex < World.Pickups.Count)
                    {
                        World.Pickups[p.PickupIndex].SetActive(p.Active);
                        if (!p.Active && p.PlayerId == LocalId) App.Sounds.Play2D("pickup", 0.7f);
                    }
                    break;
                }
                case S2C.MapList: MapList = MapListMsg.Read(r); break;
                case S2C.DroppedItem: OnDroppedItem(DroppedItemMsg.Read(r)); break;
                case S2C.ConsoleOutput:
                {
                    var text = r.ReadString();
                    App.AppendConsole(text);
                    if (!(App.Menu.Current is AdminPage)) App.Menu.Toast(text.Split('\n').FirstOrDefault() ?? "", 5f);
                    break;
                }
                case S2C.Kicked: break;
            }
        }

        private void OnWelcome(WelcomeMsg w)
        {
            LocalId = w.ClientId;
            IsAdmin = w.IsAdmin;
            IsListenServer = w.IsListenServer;
            ServerName = w.ServerName;
            Motd = w.Motd;
            Mode = w.Mode;
            try { Defs = GameDefs.FromJson(w.GameDefsJson); }
            catch (Exception e) { Debug.LogWarning("TF_VR: server sent invalid class/weapon definitions, using defaults: " + e.Message); }
            Weapons = new LocalWeapons(this, App);
            timeOffset = w.ServerTime - Time.realtimeSinceStartup;
            timeSynced = true;
            App.Settings.AddHistory(Address);
            AcquireMap(w.MapName, w.MapHash);
        }

        private void AcquireMap(string name, string hash)
        {
            MapName = name;
            mapHash = hash;
            var local = MapCatalog.FindLocal(name, hash);
            if (local != null) { LoadMap(local); return; }
            State = Phase.DownloadingMap;
            StatusText = $"Downloading map {name}...";
            Progress = 0;
            download = new MemoryStream();
            Net.Send(C2S.RequestMap, wr => { wr.WriteString(name); wr.WriteString(hash); });
        }

        private void OnMapChunk(MapChunkMsg c)
        {
            if (download == null || c.MapName != MapName || c.Hash != mapHash) return;
            download.Write(c.Data, 0, c.Data.Length);
            Progress = c.TotalSize > 0 ? download.Length / (float)c.TotalSize : 1f;
            StatusText = $"Downloading map {c.MapName}... {Mathf.RoundToInt(Progress * 100)}%";
            if (download.Length < c.TotalSize) return;
            var bytes = download.ToArray();
            download = null;
            if (MapData.ComputeHash(bytes) != mapHash) { App.Disconnect("Downloaded map was corrupted. Try again."); return; }
            MapCatalog.CacheDownloaded(MapName, mapHash, bytes);
            LoadMap(bytes);
        }

        private void LoadMap(byte[] bytes)
        {
            MapData data;
            try { data = MapData.FromJson(Encoding.UTF8.GetString(bytes)); }
            catch (Exception e) { App.Disconnect($"Map {MapName} could not be loaded: {e.Message}"); return; }
            ClearWorld();
            StatusText = $"Loading {data.DisplayTitle}...";
            World = MapWorld.Build(data, App.Mats);
            World.SetLocalTeam(LocalTeam);
            App.EnterWorld(this);
            Net.Send(C2S.MapReady, wr => { wr.WriteString(MapName); wr.WriteString(mapHash); });
            State = Phase.InGame;
            Alive = false;
            PlaceSpectator();
            if (!Teams.IsPlaying(LocalTeam)) PromptTeam();
            else if (LocalClass < 0) App.ShowClassSelect();
            if (!string.IsNullOrWhiteSpace(Motd)) App.Hud.Chat("<color=#ffd27a>" + Escape(Motd.Split('\n')[0]) + "</color>");
            App.Hud.Center(data.DisplayTitle + "\n<size=30>" + GameModes.Title(data.ModeKind) + "</size>", 4f);
        }

        private void OnMapChange(MapChangeMsg m)
        {
            Mode = m.Mode;
            Alive = false;
            Local = new LocalStateBlock(); // nothing from the old map counts
            timeSynced = false;
            foreach (var a in Avatars.Values) a.ResetBuffer();
            ClearProjectiles();
            foreach (var d in droppedItems.Values) if (d != null) UnityEngine.Object.Destroy(d.gameObject);
            droppedItems.Clear();
            App.Hud.Center("Changing map to " + m.MapName, 3f);
            AcquireMap(m.MapName, m.Hash);
        }

        private void OnPlayerInfo(PlayerInfoEntry info)
        {
            var oldTeam = LocalTeam;
            Players[info.Id] = info;
            if (info.Id == LocalId)
            {
                if (info.Team != oldTeam)
                {
                    World?.SetLocalTeam(info.Team);
                    foreach (var kv in Avatars) if (Players.TryGetValue(kv.Key, out var pi)) kv.Value.SetInfo(pi, info.Team);
                    App.Rig.SetGloveColor(MaterialLibrary.TeamColor(info.Team));
                }
                if (info.ClassId != Protocol.NoClass && LocalClass < 0) LocalClass = info.ClassId;
                return;
            }
            if (!Avatars.TryGetValue(info.Id, out var av))
            {
                av = RemotePlayerView.Create(info.Id, App.Mats, Defs, App.Fx);
                Avatars[info.Id] = av;
            }
            av.SetInfo(info, LocalTeam);
        }

        private void OnSpawn(SpawnMsg s)
        {
            teleportId = s.TeleportId;
            LocalClass = s.ClassId;
            for (var slot = 0; slot < 3; slot++) spawnLoadout[slot] = s.Weapons[slot];
            Alive = true;
            var cls = Defs.Class(s.ClassId);
            var rig = App.Rig;
            rig.Teleport(s.Position.ToUnity(), s.Yaw);
            rig.Motor.MovementEnabled = true;
            rig.Motor.Speed = cls?.Speed ?? 3.5f;
            rig.Motor.MaxJumps = cls?.Jumps ?? 1;
            rig.Motor.JumpHeight = cls?.JumpHeight ?? 1.1f;
            rig.Motor.AirJumpHeight = cls?.AirJumpHeight ?? 0f;
            rig.Motor.AirSteerOnly = cls?.AirSteerOnly ?? false;
            rig.Motor.GroundAccel = cls?.Accel ?? 80f;
            rig.Motor.ClassAirAccel = cls?.AirAccel ?? 0f;
            rig.Motor.Flying = false;
            Weapons.SetClass(s.ClassId);
            App.Hud.SetRespawn("");
            App.Sounds.Play2D("spawn", 0.5f);
            if (!App.Menu.Visible) App.SetGameplayInput(true);
            else App.PlaceMenu(); // spawned with the menu open: it comes along
        }

        private void OnDamage(DamageMsg d)
        {
            var pos = d.Position.ToUnity();
            if ((d.Flags & DamageFlags.Blocked) != 0) { OnBlocked(d, pos); return; }
            var critHit = (d.Flags & DamageFlags.Crit) != 0;
            if (d.VictimId == LocalId && d.AttackerId != LocalId || d.VictimId == LocalId && (d.Flags & DamageFlags.Self) != 0)
            {
                App.Hud.Hurt();
                App.Sounds.Play2D(critHit ? "crit" : "hurt", 0.7f);
                App.Haptic(critHit ? 1f : 0.6f, critHit ? 0.25f : 0.12f, both: true);
            }
            if (d.AttackerId == LocalId && d.VictimId != LocalId)
            {
                var headshot = (d.Flags & DamageFlags.Headshot) != 0;
                App.Hud.HitMarker();
                // Distinct "ding" so hits are unmistakable; headshots ring higher, crits ring a chord. A kill gets its
                // own sound in OnDeath.
                if (critHit) App.Sounds.Play2D("crit", 0.9f);
                else if (d.VictimHealth > 0) App.Sounds.Play2D(headshot ? "hitmarker_crit" : "hitmarker", 0.85f);
                App.Fx.DamageNumber(pos, d.Amount, false, headshot || critHit);
                if (critHit)
                {
                    // Crits are meant to be loud: big green text, a starburst and a hard buzz in the hand.
                    App.Fx.CritText(pos);
                    App.Fx.CritBurst(pos, MaterialLibrary.TeamColor(LocalTeam));
                    App.Haptic(1f, 0.15f);
                }
            }
        }

        /// <summary>A hand-held shield stopped something: ours, or someone stopped our shot with theirs.</summary>
        private void OnBlocked(DamageMsg d, Vector3 at)
        {
            if (d.VictimId == LocalId)
            {
                // Others see a big class bigger than it feels from the inside; put it where our own shield is.
                var feet = App.Rig.FeetPosition;
                at = feet + (at - feet) / Mathf.Max(0.1f, Defs.Class(LocalClass)?.Scale ?? 1f);
                App.Haptic(Mathf.Clamp(d.Amount / 80f, 0.25f, 1f), 0.06f);
            }
            App.Sounds.Play("clank", at, 0.8f);
            App.Fx.Impact(at, Vector3.zero);
        }

        private void OnDeath(DeathMsg d)
        {
            var killer = d.KillerId != 0 && Players.TryGetValue(d.KillerId, out var k) ? k : null;
            // Team/class swaps remove a player without a real death: no feed line, no effects.
            var silent = d.KillerId == 0 && (d.Flags & DamageFlags.Environment) != 0 && d.RespawnDelay <= 0;
            if (!silent)
            {
                var weapon = Defs.Weapon(d.WeaponIndex)?.Name ?? "world";
                string line;
                if (killer == null || d.KillerId == d.VictimId) line = $"{Colored(d.VictimId)} <color=#b8ad9e>bit the dust</color>";
                else line = $"{Colored(d.KillerId)}{(d.AssisterId != 0 ? " + " + Colored(d.AssisterId) : "")} <color=#b8ad9e>[{weapon}{((d.Flags & DamageFlags.Headshot) != 0 ? " HS" : "")}]</color> {Colored(d.VictimId)}";
                var mine = d.KillerId == LocalId || d.VictimId == LocalId || (d.AssisterId != 0 && d.AssisterId == LocalId);
                if (mine) line = "<b>" + line + "</b>";
                App.Hud.KillFeed(line, mine);
            }
            if (!silent && d.KillerId == LocalId && d.VictimId != LocalId)
            {
                // Plays the kill ding, or for kills in quick succession DOUBLE KILL, TRIPLE KILL ...
                var victimPos = Avatars.TryGetValue(d.VictimId, out var victim) ? victim.transform.position : App.Rig.Head.position + App.Rig.Head.forward * 5f;
                // Scoped-rifle kills from our latest shot earn style callouts (HEADSHOT, NO SCOPE, QUICKSCOPE ...).
                var style = default(MultiKill.StyleKill);
                var killWeapon = Defs.Weapon(d.WeaponIndex);
                if (killWeapon != null && killWeapon.ScopeZoom > 0 && Weapons != null && Time.time - Weapons.LastRifleShot.Time < 1.5f)
                {
                    var shot = Weapons.LastRifleShot;
                    style = new MultiKill.StyleKill
                    {
                        Rifle = true, Headshot = (d.Flags & DamageFlags.Headshot) != 0, NoScope = !shot.Scoped, Quick = shot.Quick,
                        Midair = shot.Midair, Distance = Vector3.Distance(App.Rig.Head.position, victimPos + Vector3.up),
                    };
                }
                multiKill.OnKill(victimPos, style);
            }
            if (d.VictimId == LocalId)
            {
                Alive = false;
                RespawnAt = Time.time + d.RespawnDelay;
                lastKiller = killer != null && d.KillerId != LocalId ? killer.Name : "";
                App.Rig.Motor.MovementEnabled = false;
                Weapons?.Clear();
                if (!silent) App.Sounds.Play2D("death", 0.6f);
            }
            if (!silent && Avatars.TryGetValue(d.VictimId, out var av)) App.Fx.Explosion(av.transform.position + Vector3.up, 0.4f);
        }

        private void OnFireFx(FireFxMsg f)
        {
            if (f.ShooterId == LocalId) { if (f.Crit) Weapons?.ServerCritFx(f.Ends); return; }
            if (!Avatars.TryGetValue(f.ShooterId, out var av)) return;
            var def = Defs.Weapon(f.WeaponIndex);
            var from = av.Muzzle != null ? av.Muzzle.position : f.Origin.ToUnity();
            App.Fx.MuzzleFlash(from, av.Muzzle != null ? av.Muzzle.forward : Vector3.forward);
            App.Sounds.Play(SoundBank.ShotFor(def?.Model ?? "pistol"), from, 0.9f);
            if (f.Crit)
            {
                App.Sounds.Play("critshot", from, 0.9f);
                foreach (var end in f.Ends) App.Fx.CritTracer(from, end.ToUnity(), MaterialLibrary.TeamColor(av.Team));
                return;
            }
            var color = Color.Lerp(MaterialLibrary.TeamColor(av.Team), new Color(1f, 0.9f, 0.6f), 0.6f);
            if (def != null && def.ScopeZoom > 0)
            {
                // Sniper: a heavy team-tinted vapour trail that hangs in the air, so everyone sees where it came from.
                var trail = Color.Lerp(MaterialLibrary.TeamColor(av.Team), Effects.RifleTrail, 0.55f);
                foreach (var end in f.Ends) App.Fx.Tracer(from, end.ToUnity(), trail, Effects.RifleTrailWidth, Effects.RifleTrailTime);
                return;
            }
            foreach (var end in f.Ends) App.Fx.Tracer(from, end.ToUnity(), color);
        }

        private void OnObjective(ObjectiveEventMsg e)
        {
            var mine = e.Team == LocalTeam;
            var color = MaterialLibrary.TeamColor(e.Team);
            switch (e.Kind)
            {
                case ObjectiveEventKind.PointCaptured:
                case ObjectiveEventKind.FlagCaptured:
                    App.Hud.Center(e.Text, 3f, color);
                    App.Sounds.Play2D(mine ? "capture" : "alarm", 0.8f);
                    break;
                case ObjectiveEventKind.FlagPickedUp:
                case ObjectiveEventKind.FlagDropped:
                case ObjectiveEventKind.FlagReturned:
                case ObjectiveEventKind.PointBlocked:
                    App.Hud.Hint(e.Text, 3f);
                    break;
                case ObjectiveEventKind.CaptureStarted:
                    if (!mine && Teams.IsPlaying(LocalTeam)) App.Hud.Hint(e.Text, 2f);
                    break;
                default:
                    App.Hud.Center(e.Text, 3f);
                    App.Sounds.Play2D("alarm", 0.5f);
                    break;
            }
        }

        private void OnRound(RoundEventMsg e)
        {
            switch (e.Kind)
            {
                case RoundEventKind.RoundWin:
                    var won = e.Winner == LocalTeam;
                    App.Hud.Center((won ? "VICTORY!\n" : "DEFEAT\n") + "<size=30>" + e.Text + "</size>", 6f, MaterialLibrary.TeamColor(e.Winner));
                    App.Sounds.Play2D(won ? "win" : "lose", 0.9f);
                    break;
                case RoundEventKind.GameOver:
                    App.Hud.Center(e.Text, 8f);
                    App.Hud.ShowScoreboard(true, this);
                    break;
                default:
                    App.Hud.Center(e.Text, 3f);
                    break;
            }
        }

        // ------------------------------------------------------------------ snapshots

        private void HandleSnapshot(Snapshot s)
        {
            if (State != Phase.InGame) return;
            // Clock: jump forward immediately, drift back slowly (absorbs jitter, follows the server clock).
            var sample = s.ServerTime - Time.realtimeSinceStartup;
            if (!timeSynced || sample > timeOffset || Mathf.Abs(sample - timeOffset) > 1f) { timeOffset = sample; timeSynced = true; }
            else timeOffset = Mathf.Lerp(timeOffset, sample, 0.02f);

            if (s.Tick >= lastTick || lastTick - s.Tick > 100000)
            {
                lastTick = s.Tick;
                Game = s.Game;
                Local = s.Local;
            }
            foreach (var p in s.Players)
            {
                if (p.Id == LocalId) continue;
                if (!Avatars.TryGetValue(p.Id, out var av))
                {
                    av = RemotePlayerView.Create(p.Id, App.Mats, Defs, App.Fx);
                    Avatars[p.Id] = av;
                    if (Players.TryGetValue(p.Id, out var info)) av.SetInfo(info, LocalTeam);
                }
                av.Push(s.ServerTime, p);
            }
            var now = Time.realtimeSinceStartup;
            foreach (var pr in s.Projectiles)
            {
                if (!projectiles.TryGetValue(pr.Id, out var v))
                {
                    v = new ProjectileVisual { Go = BuildProjectile(pr) };
                    projectiles[pr.Id] = v;
                }
                v.Pos = pr.Position.ToUnity();
                v.Vel = pr.Velocity.ToUnity();
                v.Time = s.ServerTime;
                v.Seen = now;
            }
            // Note: life state changes only via the reliable Spawn/Death messages. A UDP snapshot sent just before a
            // respawn can arrive after the Spawn message, so it must never flip us back to dead.
        }

        private void OnDroppedItem(DroppedItemMsg m)
        {
            if (droppedItems.TryGetValue(m.Id, out var existing))
            {
                if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);
                droppedItems.Remove(m.Id);
            }
            if (!m.Active)
            {
                if (m.PlayerId == LocalId && m.PlayerId != 0) App.Sounds.Play2D("pickup", 0.7f);
                return;
            }
            if (World == null) return;
            var e = new MapEntity { Type = m.Kind == 1 ? EntityTypes.Health : EntityTypes.Ammo, Pos = m.Position };
            e.Props["size"] = "small";
            var view = PickupView.Create(World.Root.transform, e, App.Mats);
            view.name = "Dropped " + view.name;
            droppedItems[m.Id] = view;
        }

        private GameObject BuildProjectile(SnapshotProjectile p)
        {
            var def = Defs.Weapon(p.WeaponIndex);
            var color = MaterialLibrary.TeamColor(p.Team);
            GameObject go;
            if (def != null && def.Model == "sticky")
            {
                go = MapWorld.Primitive(PrimitiveType.Sphere, World.Root.transform, p.Position.ToUnity(), Vector3.one * 0.16f, App.Mats.Lit(color, 0.6f, 0.2f));
                var band = MapWorld.Primitive(PrimitiveType.Cube, go.transform, p.Position.ToUnity(), new Vector3(0.18f, 0.03f, 0.03f), App.Mats.Unlit(Color.Lerp(color, Color.white, 0.6f)));
                band.transform.localScale = new Vector3(1.15f, 0.2f, 0.2f);
            }
            else if (def != null && def.Model == "grenade")
                go = MapWorld.Primitive(PrimitiveType.Sphere, World.Root.transform, p.Position.ToUnity(), Vector3.one * 0.18f, App.Mats.Lit(color * 0.8f, 0.5f, 0.3f));
            else if (def != null && def.Model == "syringe")
                go = MapWorld.Primitive(PrimitiveType.Capsule, World.Root.transform, p.Position.ToUnity(), new Vector3(0.03f, 0.08f, 0.03f), App.Mats.Unlit(new Color(0.5f, 1f, 0.6f)));
            else
            {
                go = MapWorld.Primitive(PrimitiveType.Capsule, World.Root.transform, p.Position.ToUnity(), new Vector3(0.12f, 0.22f, 0.12f), App.Mats.Lit(new Color(0.3f, 0.32f, 0.28f), 0.4f, 0.4f));
                var trail = go.AddComponent<TrailRenderer>();
                trail.sharedMaterial = App.Mats.Additive;
                trail.time = 0.35f;
                trail.widthMultiplier = 0.12f;
                trail.startColor = new Color(1f, 0.8f, 0.5f, 0.8f);
                trail.endColor = new Color(0.5f, 0.5f, 0.5f, 0f);
            }
            if (p.Crit)
            {
                // Crit projectile: a glowing team-coloured halo, light and a bright trail.
                var c = Color.Lerp(color, Color.white, 0.25f);
                var halo = MapWorld.Primitive(PrimitiveType.Sphere, go.transform, go.transform.position, Vector3.one * 0.35f, App.Mats.Unlit(new Color(c.r, c.g, c.b, 0.45f)));
                halo.transform.localPosition = Vector3.zero;
                halo.transform.localScale = new Vector3(0.35f / Mathf.Max(0.01f, go.transform.localScale.x), 0.35f / Mathf.Max(0.01f, go.transform.localScale.y), 0.35f / Mathf.Max(0.01f, go.transform.localScale.z));
                var light = go.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = c;
                light.range = 3f;
                light.intensity = 3f;
                light.shadows = LightShadows.None;
                if (!go.TryGetComponent<TrailRenderer>(out var trail)) trail = go.AddComponent<TrailRenderer>();
                trail.sharedMaterial = App.Mats.Additive;
                trail.time = 0.5f;
                trail.widthMultiplier = 0.16f;
                trail.startColor = new Color(c.r, c.g, c.b, 0.95f);
                trail.endColor = new Color(c.r, c.g, c.b, 0f);
            }
            return go;
        }

        private void ClearProjectiles()
        {
            foreach (var p in projectiles.Values) if (p.Go != null) UnityEngine.Object.Destroy(p.Go);
            projectiles.Clear();
        }

        // ------------------------------------------------------------------ per frame

        public void Update(float dt)
        {
            multiKill.Update();
            if (State != Phase.InGame || World == null) return;
            var renderTime = RenderTime;
            var you = new RemotePlayerView.You { Id = LocalId, Alive = Alive, CritBoosted = Local.CritBoosted, Chest = App.Rig.Head.position + Vector3.down * 0.4f };
            foreach (var av in Avatars.Values)
            {
                if (Time.realtimeSinceStartup - av.LastSeen > 1.5f) { if (av.gameObject.activeSelf) av.gameObject.SetActive(false); continue; }
                av.Render(renderTime, Avatars, you);
            }

            // Projectiles: extrapolate from the latest server position; remove when the server stops sending them.
            var now = Time.realtimeSinceStartup;
            List<ushort> dead = null;
            foreach (var kv in projectiles)
            {
                var p = kv.Value;
                if (now - p.Seen > 0.25f) { (dead ??= new List<ushort>()).Add(kv.Key); continue; }
                var ahead = Mathf.Clamp(ServerTime - p.Time, 0, 0.2f);
                p.Go.transform.position = p.Pos + p.Vel * ahead;
                if (p.Vel.sqrMagnitude > 0.01f) p.Go.transform.rotation = Quaternion.LookRotation(p.Vel) * Quaternion.Euler(90, 0, 0);
            }
            if (dead != null) foreach (var id in dead) { UnityEngine.Object.Destroy(projectiles[id].Go); projectiles.Remove(id); }

            // Objectives & pickups.
            if (Game != null)
            {
                for (var i = 0; i < World.Points.Count && i < Game.Points.Count; i++) World.Points[i].SetState(Game.Points[i], dt);
                foreach (var f in World.Flags)
                {
                    var fs = Game.Flags.FirstOrDefault(x => x.Team == f.Team);
                    Transform anchor = null;
                    if (fs != null && fs.Status == FlagStatus.Carried)
                        anchor = fs.CarrierId == LocalId ? App.Rig.Head : Avatars.TryGetValue(fs.CarrierId, out var carrier) ? carrier.FlagAnchor : null;
                    f.SetState(fs, anchor);
                    f.gameObject.SetActive(!(fs != null && fs.Status == FlagStatus.Carried && fs.CarrierId == LocalId));
                }
                for (var i = 0; i < World.Pickups.Count; i++) World.Pickups[i].SetActive(Game.IsPickupActive(i));
                App.Hud.SetGameState(Game, World, LocalTeam);
                if (Game.State != lastRoundState)
                {
                    lastRoundState = Game.State;
                    if (Game.State == RoundState.Running) App.Hud.ShowScoreboard(false, this);
                }
            }

            // Local player.
            var cls = Defs.Class(LocalClass);
            var serverAlive = Local.Alive;
            // Flight: for now only the admin cheat; a jetpack would go here too.
            App.Rig.Motor.Flying = Alive && serverAlive && (Local.Cheats & Cheats.Fly) != 0;
            App.Rig.Motor.FlySpeed = GameConstants.CheatFlySpeed;
            if (Alive && Weapons != null) Weapons.Update(dt, !App.Menu.Visible);
            App.Hud.SetHealth(Local.Health, Local.MaxHealth > 0 ? Local.MaxHealth : cls?.Health ?? 100, Alive && serverAlive);
            if (Alive && Weapons != null) App.Hud.SetWeapon(Weapons.Current, Local.Clip[Weapons.Slot], Local.Reserve[Weapons.Slot], (Local.ReloadingMask & (1 << Weapons.Slot)) != 0);
            else App.Hud.SetWeapon(null, 0, 0, false);
            // Special line above the ammo: barrier shield energy or a heal beam's charge.
            var hasShield = Alive && Weapons?.ShieldWeapon != null;
            App.Hud.SetShield(hasShield, Local.ShieldFraction, Local.ShieldUp, Local.ShieldBroken, Local.ShieldResist);
            UpdateBeamCharge(Alive && serverAlive ? Weapons?.ChargeBeam : null, !hasShield); // just spawned: the old life's numbers may still be in
            if (!Alive && Teams.IsPlaying(LocalTeam))
            {
                var left = Local.RespawnIn > 0 ? Local.RespawnIn : Mathf.Max(0, RespawnAt - Time.time);
                var who = lastKiller.Length > 0 ? $"Killed by {lastKiller}\n" : "";
                App.Hud.SetRespawn(LocalClass < 0 ? "Choose a class to spawn" : $"{who}<size=34>Respawning in {Mathf.CeilToInt(left)}</size>");
            }
            else if (!Teams.IsPlaying(LocalTeam)) App.Hud.SetRespawn(LocalTeam == Team.Spectator ? "Spectating" : "");

            // State stream (~45 Hz).
            if (Time.time >= nextState)
            {
                nextState = Time.time + 1f / 45f;
                SendState();
            }
        }

        // Heal beam charges: what was going on last frame, to announce changes once.
        private bool chargeWasReady, wasProtected, wasCritBoosted;

        /// <summary>Your own beam's charge filling, ready and in use, and what a charged beam (yours or a teammate's) does
        /// for you.</summary>
        private void UpdateBeamCharge(WeaponDef beam, bool onHud)
        {
            var isProtected = Alive && Local.Protected;
            var critBoosted = Alive && Local.CritBoosted;
            if (onHud)
            {
                if (beam != null) App.Hud.SetBeamCharge(beam.BeamCharge, Local.BeamCharge, Local.BeamChargeOn || isProtected || critBoosted);
                else App.Hud.SetBeamCharge(isProtected ? BeamCharge.Protect : critBoosted ? BeamCharge.Crits : BeamCharge.None, 1f, true);
            }

            var ready = beam != null && Local.BeamCharge >= 1f;
            if (ready && !chargeWasReady)
            {
                App.Sounds.Play2D("charge_ready", 0.8f);
                App.Haptic(0.5f, 0.15f);
                var button = App.IsXR ? RigInput.OptionLabel(App.Settings, RigInput.BindingFor(App.Settings, "Special")) : "F";
                App.Hud.Hint($"{beam.Name} charged: {button} to use it", 4f);
            }
            chargeWasReady = ready;

            // The medic with a charged Fury Beam hears it too, though the crits are only for the patient.
            var givesCrits = beam != null && beam.BeamCharge == BeamCharge.Crits && Local.BeamChargeOn;
            Announce(isProtected, ref wasProtected, "charge_protect", "PROTECTED: nothing can hurt you");
            Announce(critBoosted || givesCrits, ref wasCritBoosted, "charge_crits", critBoosted ? "EVERY SHOT CRITS" : "Your patient's shots all crit");
        }

        private void Announce(bool on, ref bool was, string sound, string says)
        {
            if (on != was) App.Sounds.Play2D(on ? sound : "charge_over", 0.8f);
            if (on && !was) App.Hud.Center(says, 1.5f);
            was = on;
        }

        private Team TeamOf(byte playerId) => Players.TryGetValue(playerId, out var info) ? info.Team : Team.Unassigned;

        private void SendState()
        {
            var buttons = StateButtons.None;
            if (App.Rig.Motor.Grounded) buttons |= StateButtons.Grounded;
            if (App.Rig.LeftHanded) buttons |= StateButtons.LeftHanded;
            if (Alive && Weapons != null) buttons |= Weapons.HeldButtons;
            if (App.IsXR && App.Settings.ManualReload) buttons |= StateButtons.ManualReload;
            Net.SendState(new ClientStateMsg
            {
                Sequence = ++stateSeq, RenderTime = RenderTime, Pose = App.Rig.CapturePose(),
                ActiveSlot = (byte)(Weapons?.Slot ?? 0), Buttons = buttons, TeleportId = teleportId,
            });
        }

        private void PlaceSpectator()
        {
            var spawns = World.Data.EntitiesOfType(EntityTypes.Spawn).ToList();
            var center = World.Data.EntitiesOfType(EntityTypes.ControlPoint).Select(e => e.Pos).Concat(World.Data.EntitiesOfType(EntityTypes.Flag).Select(e => e.Pos)).DefaultIfEmpty(Vec3.Zero).First();
            var look = spawns.Count > 0 ? spawns[0].Pos : new Vec3(0, 0, -10);
            var pos = new Vector3(center.x, Mathf.Max(center.y, 0) + 12f, center.z) + (new Vector3(look.x, 0, look.z) - new Vector3(center.x, 0, center.z)).normalized * 14f;
            App.Rig.Teleport(pos, Quaternion.LookRotation(new Vector3(center.x - pos.x, 0, center.z - pos.z)).eulerAngles.y);
            App.Rig.Motor.MovementEnabled = false;
            App.Rig.Motor.Velocity = Vector3.zero;
            App.Rig.Body.enabled = false;
        }

        // ------------------------------------------------------------------ commands

        public void PromptTeam()
        {
            teamPromptShown = true;
            App.ShowTeamSelect();
        }

        public void JoinTeam(Team team, bool auto = false)
        {
            Net.Send(C2S.JoinTeam, w => w.WriteByte(auto ? (byte)4 : (byte)team));
            if (team == Team.Spectator && !auto) { Alive = false; App.CloseMenus(); return; }
            App.ShowClassSelect();
        }

        /// <summary>Pick a class; your saved loadout for it (Settings > loadouts) goes along.</summary>
        public void JoinClass(int classIndex, bool closeMenus = true)
        {
            var picks = LoadoutChoices(classIndex);
            Net.Send(C2S.JoinClass, w =>
            {
                w.WriteByte((byte)classIndex);
                for (var slot = 0; slot < 3; slot++) w.WriteByte(picks[slot] >= 0 ? (byte)picks[slot] : Protocol.StockWeapon);
            });
            if (LocalClass < 0) LocalClass = classIndex;
            if (closeMenus) App.CloseMenus();
        }

        /// <summary>The weapon index you picked for each slot of a class (-1 = stock), from your saved settings.</summary>
        public int[] LoadoutChoices(int classIndex)
        {
            var picks = new[] { -1, -1, -1 };
            var c = Defs.Class(classIndex);
            if (c == null) return picks;
            for (var slot = 0; slot < 3; slot++)
            {
                var id = App.Settings.LoadoutPick(c.Id, slot);
                var idx = id != null ? Defs.WeaponIndexOf(id) : -1;
                if (idx >= 0 && Defs.SlotOptions(classIndex, slot).Contains(idx)) picks[slot] = idx;
            }
            return picks;
        }

        /// <summary>The weapon index you carry in a slot this life (as the server confirmed it at spawn).</summary>
        public int LoadoutWeapon(int slot) => slot >= 0 && slot < 3 && spawnLoadout[slot] != Protocol.StockWeapon
            ? spawnLoadout[slot] : Defs.SlotWeaponIndex(LocalClass, slot);

        private readonly byte[] spawnLoadout = { Protocol.StockWeapon, Protocol.StockWeapon, Protocol.StockWeapon };

        public void SendChat(string text, bool teamOnly)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Net.Send(C2S.Chat, w => { w.WriteString(text, 400); w.WriteBool(teamOnly); });
        }

        public void SendAdmin(string command)
        {
            App.AppendConsole("> " + command);
            Net.Send(C2S.AdminCommand, w => w.WriteString(command, 1000));
        }

        public void SendReloadInsert(int slot) => Net.Send(C2S.ReloadInsert, w => w.WriteByte((byte)slot));
        public void SendSuicide() => Net.Send(C2S.Suicide, w => { });
        public void SendFire(FireMsg msg) => Net.Send(C2S.Fire, w => msg.Write(w));
        public void SendMelee(MeleeMsg msg) => Net.Send(C2S.Melee, w => msg.Write(w));
        public void SendReload(int slot) => Net.Send(C2S.Reload, w => w.WriteByte((byte)slot));

        public void ClearWorld()
        {
            Weapons?.Clear();
            foreach (var d in droppedItems.Values) if (d != null) UnityEngine.Object.Destroy(d.gameObject);
            droppedItems.Clear();
            foreach (var a in Avatars.Values) if (a != null) UnityEngine.Object.Destroy(a.gameObject);
            Avatars.Clear();
            ClearProjectiles();
            World?.Destroy();
            World = null;
        }

        public void Dispose()
        {
            Net.OnMessage -= HandleMessage;
            Net.OnSnapshot -= HandleSnapshot;
            ClearWorld();
            Weapons?.Dispose();
        }

        // ------------------------------------------------------------------ helpers

        public string Colored(byte id)
        {
            if (!Players.TryGetValue(id, out var p)) return "someone";
            var hex = p.Team == Team.Red ? "#e0574a" : p.Team == Team.Blue ? "#5c93db" : "#d8d2c6";
            return $"<color={hex}>{Escape(p.Name)}</color>";
        }

        private static string Escape(string s) => (s ?? "").Replace("<", "‹").Replace(">", "›");
        public bool TeamPromptShown => teamPromptShown;
    }
}
