// Round flow and game modes. Mirrors the familiar class-shooter structure:
// waiting for players -> pre-game countdown -> (setup) -> round -> win/humiliation -> next round or next map.
using System;
using System.Collections.Generic;
using System.Linq;
using TFVR.Shared;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed class GameRules
    {
        private readonly GameServer s;
        public GameModeBase Mode;
        public RoundState State = RoundState.WaitingForPlayers;
        public float StateEndsAt = float.PositiveInfinity;
        public float RoundStartedAt;
        public float MapStartTime;
        public int RoundNumber;
        public int RedRoundWins, BlueRoundWins;
        public Team LastWinner;
        public const float MinRespawn = 2f;

        public GameRules(GameServer server) { s = server; }

        public bool ObjectivesActive => State == RoundState.Running;
        public bool InFreePlay => State == RoundState.WaitingForPlayers || State == RoundState.Pregame;

        public float MapTimeLeft
        {
            get
            {
                var limit = s.MpTimelimit.Float;
                return limit <= 0 ? -1 : Math.Max(0, MapStartTime + limit * 60f - s.Now);
            }
        }

        public void OnMapStart(LoadedMap map)
        {
            Mode = GameModeBase.Create(map.Data.ModeKind, s, this);
            Mode.Init(map);
            State = RoundState.WaitingForPlayers;
            StateEndsAt = float.PositiveInfinity;
            MapStartTime = s.Now;
            RoundNumber = 0;
            RedRoundWins = BlueRoundWins = 0;
            LastWinner = Team.Unassigned;
            ServerLog.Game($"Map {map.Name} started in {GameModes.Title(Mode.Kind)} mode");
        }

        private bool TeamsReady => s.PlayersOnTeam(Team.Red).Any() && s.PlayersOnTeam(Team.Blue).Any();

        public void Tick(float dt)
        {
            var now = s.Now;
            switch (State)
            {
                case RoundState.WaitingForPlayers:
                    if (TeamsReady)
                    {
                        var wait = Math.Max(0, s.MpWaitingTime.Float);
                        State = RoundState.Pregame;
                        StateEndsAt = now + wait;
                        s.SendRoundEvent(RoundEventKind.MatchStarting, Team.Unassigned, wait > 0 ? $"Match begins in {wait:0} seconds" : "Match starting", wait);
                    }
                    break;
                case RoundState.Pregame:
                    if (!TeamsReady) { EnterWaiting(); break; }
                    if (now >= StateEndsAt) StartRound();
                    break;
                case RoundState.Setup:
                    Mode.Tick(dt);
                    if (now >= StateEndsAt)
                    {
                        State = RoundState.Running;
                        StateEndsAt = Mode.RoundTime > 0 ? now + Mode.RoundTime : float.PositiveInfinity;
                        Mode.OnSetupFinished();
                        s.SendObjectiveEvent(ObjectiveEventKind.SetupFinished, Team.Unassigned, 0, 0, "Setup finished. Go!");
                    }
                    break;
                case RoundState.Running:
                    if (!s.InGamePlayers.Any(p => Teams.IsPlaying(p.Team))) { EnterWaiting(); break; }
                    Mode.Tick(dt);
                    var winner = Mode.CheckWinner();
                    if (winner != Team.Unassigned) { EndRound(winner, Mode.WinReason(winner)); break; }
                    if (now >= StateEndsAt && Mode.AllowTimeLimitEnd())
                    {
                        var w = Mode.TimeLimitWinner();
                        EndRound(w, w == Team.Unassigned ? "Time's up: stalemate" : Mode.WinReason(w));
                        break;
                    }
                    // Hard stop if the map clock ran out long ago (rounds without their own timer).
                    if (s.MpTimelimit.Float > 0 && MapTimeLeft <= 0 && now - (MapStartTime + s.MpTimelimit.Float * 60f) > 300f)
                        EndRound(Mode.TimeLimitWinner(), "Map time limit reached");
                    break;
                case RoundState.RoundEnd:
                    if (now >= StateEndsAt)
                    {
                        if (MapShouldEnd()) EnterGameOver();
                        else StartRound();
                    }
                    break;
                case RoundState.GameOver:
                    if (now >= StateEndsAt) s.ChangeLevel(s.NextMapName, "map rotation");
                    break;
            }
            if (State == RoundState.WaitingForPlayers && Mode.TickInWarmup) Mode.Tick(dt);
            HandleRespawns(now);
        }

        private void EnterWaiting()
        {
            State = RoundState.WaitingForPlayers;
            StateEndsAt = float.PositiveInfinity;
            Mode.OnRoundStart();
            s.SendRoundEvent(RoundEventKind.WaitingForPlayers, Team.Unassigned, "Waiting for players on both teams", 0);
        }

        public void StartRound()
        {
            RoundNumber++;
            Mode.OnRoundStart();
            RoundStartedAt = s.Now;
            var setup = Mode.SetupTime;
            if (setup > 0) { State = RoundState.Setup; StateEndsAt = s.Now + setup; }
            else { State = RoundState.Running; StateEndsAt = Mode.RoundTime > 0 ? s.Now + Mode.RoundTime : float.PositiveInfinity; }
            foreach (var p in s.InGamePlayers.Where(p => Teams.IsPlaying(p.Team)).ToList())
                if (p.ClassIndex >= 0) s.Spawn(p);
            s.ResetPickups();
            s.KillProjectiles();
            s.SendRoundEvent(RoundEventKind.RoundStart, Team.Unassigned, setup > 0 ? $"Setup: {setup:0} seconds" : "Round start!", setup);
            ServerLog.Game($"Round {RoundNumber} started");
            s.Events.RaiseRoundStarted(RoundNumber);
        }

        public void EndRound(Team winner, string reason)
        {
            State = RoundState.RoundEnd;
            StateEndsAt = s.Now + Math.Max(3f, s.MpBonusRoundTime.Float);
            LastWinner = winner;
            if (winner == Team.Red) RedRoundWins++;
            else if (winner == Team.Blue) BlueRoundWins++;
            s.KillProjectiles();
            var kind = winner == Team.Unassigned ? RoundEventKind.Stalemate : RoundEventKind.RoundWin;
            var text = winner == Team.Unassigned ? reason : $"{Teams.Name(winner)} team wins! {reason}";
            s.SendRoundEvent(kind, winner, text, StateEndsAt - s.Now);
            ServerLog.Game($"Round {RoundNumber} over: {text}");
            s.Events.RaiseRoundEnded(winner);
        }

        public bool MapShouldEnd()
        {
            if (s.MpWinlimit.Int > 0 && Math.Max(RedRoundWins, BlueRoundWins) >= s.MpWinlimit.Int) return true;
            if (s.MpMaxrounds.Int > 0 && RoundNumber >= s.MpMaxrounds.Int) return true;
            if (s.MpTimelimit.Float > 0 && MapTimeLeft <= 0) return true;
            return false;
        }

        public void EnterGameOver()
        {
            State = RoundState.GameOver;
            StateEndsAt = s.Now + 12f;
            s.SendRoundEvent(RoundEventKind.GameOver, LastWinner, $"Map complete. Next map: {s.NextMapName}", 12f);
            ServerLog.Game($"Game over on {s.Map?.Name}; next map {s.NextMapName}");
        }

        /// <summary>When a player who just died will respawn (wave based once the round is live).</summary>
        public float RespawnTimeFor(ServerPlayer p, float deathTime)
        {
            if (InFreePlay || State == RoundState.Setup) return deathTime + MinRespawn;
            var wave = Math.Max(1f, s.MpRespawnWave.Float);
            var earliest = deathTime + MinRespawn;
            var offset = p.Team == Team.Blue ? wave * 0.5f : 0f;
            var k = (float)Math.Ceiling((earliest - offset) / wave);
            return k * wave + offset;
        }

        private void HandleRespawns(float now)
        {
            if (State == RoundState.RoundEnd || State == RoundState.GameOver) return;
            foreach (var p in s.InGamePlayers)
            {
                if (p.Alive || !Teams.IsPlaying(p.Team) || p.ClassIndex < 0) continue;
                if (p.RespawnAt >= 0 && now >= p.RespawnAt) s.Spawn(p);
            }
        }
    }

    public abstract class GameModeBase
    {
        protected readonly GameServer S;
        protected readonly GameRules Rules;
        public readonly List<ControlPoint> Points = new List<ControlPoint>();
        public readonly List<FlagObjective> Flags = new List<FlagObjective>();
        protected LoadedMap Map;

        protected GameModeBase(GameServer s, GameRules rules) { S = s; Rules = rules; }

        public abstract GameModeKind Kind { get; }
        public virtual float SetupTime => 0f;
        public virtual float RoundTime => 0f;
        public virtual bool TickInWarmup => false;
        public virtual void Init(LoadedMap map) { Map = map; }
        public virtual void OnRoundStart() { }
        public virtual void OnSetupFinished() { }
        public virtual void Tick(float dt) { }
        public virtual Team CheckWinner() => Team.Unassigned;
        public virtual bool AllowTimeLimitEnd() => true;
        public virtual Team TimeLimitWinner() => Team.Unassigned;
        public virtual string WinReason(Team t) => "";
        public virtual void OnPlayerKilled(ServerPlayer victim, ServerPlayer killer) { }
        public virtual void OnPlayerRemoved(ServerPlayer p) { }
        /// <summary>Called every tick a charged Guardian Beam protects this player: they can't carry a flag.</summary>
        public virtual void OnPlayerProtected(ServerPlayer p) { }
        public virtual short TeamScore(Team t) => (short)(t == Team.Red ? Rules.RedRoundWins : Rules.BlueRoundWins);
        public virtual Vec3? BotGoal(ServerPlayer bot) => null;

        public virtual void FillState(GameStateBlock g)
        {
            g.Mode = Kind;
            g.RedScore = TeamScore(Team.Red);
            g.BlueScore = TeamScore(Team.Blue);
            foreach (var p in Points) g.Points.Add(p.ToState());
            foreach (var f in Flags) g.Flags.Add(f.ToState(S.Now));
        }

        public static GameModeBase Create(GameModeKind kind, GameServer s, GameRules r)
        {
            switch (kind)
            {
                case GameModeKind.Koth: return new KothMode(s, r);
                case GameModeKind.Cp: return new CpMode(s, r);
                case GameModeKind.Ctf: return new CtfMode(s, r);
                default: return new TdmMode(s, r);
            }
        }

        protected void LoadPoints(float defaultCapTime)
        {
            Points.Clear();
            var ents = Map.Data.EntitiesOfType(EntityTypes.ControlPoint).ToList();
            for (var i = 0; i < ents.Count; i++) Points.Add(ControlPoint.FromEntity(ents[i], i, defaultCapTime));
            // Stable order: by explicit index, then along the longest map axis.
            var spanX = Map.World.Max.x - Map.World.Min.x;
            var spanZ = Map.World.Max.z - Map.World.Min.z;
            Points.Sort((a, b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : (spanX > spanZ ? a.Zone.Base.x.CompareTo(b.Zone.Base.x) : a.Zone.Base.z.CompareTo(b.Zone.Base.z)));
            for (var i = 0; i < Points.Count; i++) Points[i].Index = i;
        }

        /// <summary>Runs capture logic for one point. Returns the team that completed a capture this tick, if any.</summary>
        protected Team UpdateCapture(ControlPoint cp, float dt)
        {
            // Someone protected by a charged Guardian Beam blocks the other team, but doesn't capture.
            int red = 0, blue = 0, redCapping = 0, blueCapping = 0;
            foreach (var p in S.InGamePlayers)
            {
                if (!p.Alive || !cp.Zone.Contains(p.Feet)) continue;
                var captures = p.Protected(S.Now) ? 0 : 1;
                if (p.Team == Team.Red) { red++; redCapping += captures; }
                else if (p.Team == Team.Blue) { blue++; blueCapping += captures; }
            }
            cp.Contested = red > 0 && blue > 0;
            if (cp.Contested)
            {
                cp.Cappers = (byte)Math.Max(red, blue);
                cp.LastCappersAt = S.Now;
                return Team.Unassigned;
            }
            var team = redCapping > 0 ? Team.Red : blueCapping > 0 ? Team.Blue : Team.Unassigned;
            var n = Math.Max(redCapping, blueCapping);
            cp.Cappers = (byte)n;
            if (team == Team.Unassigned)
            {
                // Nobody on the point: progress decays after a one second grace period.
                if (cp.Progress > 0 && S.Now - cp.LastCappersAt > 1f)
                {
                    cp.Progress = Math.Max(0, cp.Progress - dt / (cp.CapTime * 2f));
                    if (cp.Progress <= 0) cp.CappingTeam = Team.Unassigned;
                }
                return Team.Unassigned;
            }
            cp.LastCappersAt = S.Now;
            var rate = dt / cp.CapTime * ControlPoint.RateFor(n);
            if (team == cp.Owner || cp.LockedFor(team))
            {
                // Defenders (or a locked team) push enemy progress back.
                if (cp.Progress > 0 && cp.CappingTeam != team)
                {
                    cp.Progress = Math.Max(0, cp.Progress - rate);
                    if (cp.Progress <= 0) cp.CappingTeam = Team.Unassigned;
                }
                return Team.Unassigned;
            }
            if (cp.CappingTeam != team && cp.Progress > 0)
            {
                cp.Progress -= rate;
                if (cp.Progress <= 0) { cp.Progress = 0; cp.CappingTeam = team; }
                return Team.Unassigned;
            }
            if (cp.CappingTeam != team)
            {
                cp.CappingTeam = team;
                S.SendObjectiveEvent(ObjectiveEventKind.CaptureStarted, team, 0, (byte)cp.Index, $"{Teams.Name(team)} is capturing {cp.Name}");
            }
            cp.Progress += rate;
            if (cp.Progress >= 1f)
            {
                cp.Owner = team;
                cp.Progress = 0;
                cp.CappingTeam = Team.Unassigned;
                var cappers = S.InGamePlayers.Where(p => p.Alive && p.Team == team && !p.Protected(S.Now) && cp.Zone.Contains(p.Feet)).ToList();
                foreach (var p in cappers) { p.Captures++; p.InfoDirty = true; }
                var names = string.Join(", ", cappers.Select(c => c.DisplayName));
                S.SendObjectiveEvent(ObjectiveEventKind.PointCaptured, team, cappers.FirstOrDefault()?.Id ?? 0, (byte)cp.Index, $"{Teams.Name(team)} captured {cp.Name}!" + (names.Length > 0 ? $" ({names})" : ""));
                ServerLog.Game($"{Teams.Name(team)} captured {cp.Name} ({names})");
                S.Events.RaisePointCaptured(cp, team);
                return team;
            }
            return Team.Unassigned;
        }

        public override string ToString() => GameModes.Title(Kind);
    }

    public sealed class TdmMode : GameModeBase
    {
        private int redKills, blueKills;
        public TdmMode(GameServer s, GameRules r) : base(s, r) { }
        public override GameModeKind Kind => GameModeKind.Tdm;
        public override float RoundTime => Map.Data.SettingFloat("round_time", 600f);
        private int FragLimit => (int)Map.Data.SettingFloat("frag_limit", 30f);
        public override void OnRoundStart() { redKills = blueKills = 0; }

        public override void OnPlayerKilled(ServerPlayer victim, ServerPlayer killer)
        {
            if (!Rules.ObjectivesActive || killer == null || killer == victim || killer.Team == victim.Team) return;
            if (killer.Team == Team.Red) redKills++; else if (killer.Team == Team.Blue) blueKills++;
        }

        public override Team CheckWinner() => redKills >= FragLimit ? Team.Red : blueKills >= FragLimit ? Team.Blue : Team.Unassigned;
        public override Team TimeLimitWinner() => redKills > blueKills ? Team.Red : blueKills > redKills ? Team.Blue : Team.Unassigned;
        public override string WinReason(Team t) => $"{(t == Team.Red ? redKills : blueKills)} kills";
        public override short TeamScore(Team t) => (short)(t == Team.Red ? redKills : blueKills);
    }

    public sealed class KothMode : GameModeBase
    {
        private float redTimer, blueTimer;
        private bool unlocked;
        private bool overtimeAnnounced;
        public KothMode(GameServer s, GameRules r) : base(s, r) { }
        public override GameModeKind Kind => GameModeKind.Koth;
        private float HoldTime => Map.Data.SettingFloat("koth_timer", S.KothTimer.Float);
        private float UnlockDelay => Map.Data.SettingFloat("koth_unlock", S.KothUnlock.Float);
        private ControlPoint Point => Points.Count > 0 ? Points[0] : null;

        public override void Init(LoadedMap map)
        {
            base.Init(map);
            LoadPoints(8f);
            foreach (var p in Points) { p.InitialOwner = Team.Unassigned; p.Reset(); }
        }

        public override void OnRoundStart()
        {
            redTimer = blueTimer = HoldTime;
            unlocked = false;
            overtimeAnnounced = false;
            foreach (var p in Points) { p.Reset(); p.LockedForRed = p.LockedForBlue = true; }
        }

        public override void Tick(float dt)
        {
            var cp = Point;
            if (cp == null || !Rules.ObjectivesActive) return;
            if (!unlocked)
            {
                if (S.Now - Rules.RoundStartedAt >= UnlockDelay)
                {
                    unlocked = true;
                    cp.LockedForRed = cp.LockedForBlue = false;
                    S.SendObjectiveEvent(ObjectiveEventKind.PointUnlocked, Team.Unassigned, 0, 0, $"{cp.Name} is now unlocked!");
                }
                return;
            }
            UpdateCapture(cp, dt);
            if (cp.Owner == Team.Red) redTimer = Math.Max(0, redTimer - dt);
            else if (cp.Owner == Team.Blue) blueTimer = Math.Max(0, blueTimer - dt);
            if (InOvertime(cp) && !overtimeAnnounced)
            {
                overtimeAnnounced = true;
                S.SendObjectiveEvent(ObjectiveEventKind.Overtime, Teams.Enemy(cp.Owner), 0, 0, "OVERTIME!");
            }
        }

        private bool InOvertime(ControlPoint cp)
        {
            var ownerTimer = cp.Owner == Team.Red ? redTimer : cp.Owner == Team.Blue ? blueTimer : 1f;
            return ownerTimer <= 0 && (cp.Contested || (cp.Progress > 0 && cp.CappingTeam != cp.Owner));
        }

        public override Team CheckWinner()
        {
            var cp = Point;
            if (cp == null || !unlocked) return Team.Unassigned;
            if (cp.Owner == Team.Red && redTimer <= 0 && !InOvertime(cp)) return Team.Red;
            if (cp.Owner == Team.Blue && blueTimer <= 0 && !InOvertime(cp)) return Team.Blue;
            return Team.Unassigned;
        }

        public override string WinReason(Team t) => $"They held {Point?.Name ?? "the point"}.";

        public override void FillState(GameStateBlock g)
        {
            base.FillState(g);
            g.RedTimer = redTimer;
            g.BlueTimer = blueTimer;
        }

        public override Vec3? BotGoal(ServerPlayer bot) => Point?.Zone.Base;

        public override void OnPlayerKilled(ServerPlayer victim, ServerPlayer killer)
        {
            var cp = Point;
            if (cp == null || killer == null || killer == victim) return;
            if (cp.Zone.Contains(victim.Feet) && victim.Team != cp.Owner && killer.Team == cp.Owner)
            {
                killer.Defenses++;
                killer.InfoDirty = true;
                S.SendObjectiveEvent(ObjectiveEventKind.PointBlocked, killer.Team, killer.Id, 0, $"{killer.DisplayName} defended {cp.Name}");
            }
        }
    }

    public sealed class CpMode : GameModeBase
    {
        private bool attackDefend;
        private Team attackers = Team.Blue;
        public CpMode(GameServer s, GameRules r) : base(s, r) { }
        public override GameModeKind Kind => GameModeKind.Cp;
        public override float SetupTime => attackDefend ? Map.Data.SettingFloat("setup_time", 45f) : 0f;
        public override float RoundTime => attackDefend ? Map.Data.SettingFloat("round_time", 300f) : Map.Data.SettingFloat("round_time", 0f);

        public override void Init(LoadedMap map)
        {
            base.Init(map);
            LoadPoints(10f);
            var setting = map.Data.Setting("cp_mode", "");
            attackDefend = setting == "attack_defend" || (setting == "" && Points.All(p => p.InitialOwner == Points[0].InitialOwner && p.InitialOwner != Team.Unassigned));
            if (attackDefend)
            {
                var defenders = Teams.Parse(map.Data.Setting("defenders", Teams.Name(Points.FirstOrDefault()?.InitialOwner ?? Team.Red)));
                if (!Teams.IsPlaying(defenders)) defenders = Team.Red;
                attackers = Teams.Enemy(defenders);
                foreach (var p in Points) p.InitialOwner = defenders;
            }
        }

        public override void OnRoundStart()
        {
            foreach (var p in Points) p.Reset();
            UpdateLocks();
        }

        private void UpdateLocks()
        {
            for (var i = 0; i < Points.Count; i++)
            {
                var p = Points[i];
                if (attackDefend)
                {
                    var previousOwned = Points.Take(i).All(q => q.Owner == attackers);
                    var attackerLocked = !previousOwned || p.Owner == attackers || Rules.State == RoundState.Setup;
                    p.LockedForRed = attackers == Team.Red ? attackerLocked : true;
                    p.LockedForBlue = attackers == Team.Blue ? attackerLocked : true;
                }
                else
                {
                    // Symmetric (e.g. 5CP): Red attacks toward higher indices, Blue toward lower.
                    var redCan = p.Owner != Team.Red && (i == 0 || Points[i - 1].Owner == Team.Red);
                    var blueCan = p.Owner != Team.Blue && (i == Points.Count - 1 || Points[i + 1].Owner == Team.Blue);
                    p.LockedForRed = !redCan;
                    p.LockedForBlue = !blueCan;
                }
            }
        }

        public override void OnSetupFinished() => UpdateLocks();

        public override void Tick(float dt)
        {
            UpdateLocks();
            if (!Rules.ObjectivesActive) return;
            foreach (var p in Points)
            {
                var captured = UpdateCapture(p, dt);
                if (captured != Team.Unassigned)
                {
                    UpdateLocks();
                    if (attackDefend && captured == attackers)
                    {
                        var add = Map.Data.SettingFloat("capture_add_time", 150f);
                        if (add > 0 && !float.IsInfinity(Rules.StateEndsAt))
                        {
                            Rules.StateEndsAt += add;
                            S.Broadcast(MessageKind.Center, $"+{add:0} seconds", 2f);
                        }
                    }
                }
            }
        }

        public override Team CheckWinner()
        {
            if (Points.Count == 0) return Team.Unassigned;
            if (Points.All(p => p.Owner == Team.Red)) return Team.Red;
            if (Points.All(p => p.Owner == Team.Blue)) return Team.Blue;
            return Team.Unassigned;
        }

        public override bool AllowTimeLimitEnd() => !Points.Any(p => p.Progress > 0 && (p.Cappers > 0 || p.Contested)); // overtime while capping
        public override Team TimeLimitWinner() => attackDefend ? Teams.Enemy(attackers) : Team.Unassigned;
        public override string WinReason(Team t) => attackDefend && t != attackers ? "They defended every point." : "They captured every point.";

        public override Vec3? BotGoal(ServerPlayer bot)
        {
            // Attack the first capturable point; otherwise defend the most threatened point we own.
            var target = Points.FirstOrDefault(p => !p.LockedFor(bot.Team) && p.Owner != bot.Team);
            if (target != null) return target.Zone.Base;
            var defend = Points.Where(p => p.Owner == bot.Team).OrderByDescending(p => p.Progress).FirstOrDefault();
            return defend?.Zone.Base;
        }
    }

    public sealed class CtfMode : GameModeBase
    {
        private int redCaps, blueCaps;
        public CtfMode(GameServer s, GameRules r) : base(s, r) { }
        public override GameModeKind Kind => GameModeKind.Ctf;
        public override float RoundTime => Map.Data.SettingFloat("round_time", 900f);
        private int CapLimit => (int)Map.Data.SettingFloat("ctf_caplimit", S.CtfCapLimit.Float);

        public override void Init(LoadedMap map)
        {
            base.Init(map);
            Flags.Clear();
            var zones = map.Data.EntitiesOfType(EntityTypes.CaptureZone).ToList();
            foreach (var f in map.Data.EntitiesOfType(EntityTypes.Flag))
            {
                if (!Teams.IsPlaying(f.Team)) continue;
                var zone = zones.FirstOrDefault(z => z.Team == f.Team);
                Flags.Add(new FlagObjective
                {
                    Index = Flags.Count, Team = f.Team, Home = f.Pos, Position = f.Pos,
                    ReturnTime = map.Data.SettingFloat("flag_return_time", 60f),
                    CaptureZone = zone != null ? new ZoneBox(zone.Pos, zone.SizeOr(EntityTypes.DefaultCaptureZone)) : new ZoneBox(f.Pos, EntityTypes.DefaultCaptureZone),
                });
            }
        }

        public override void OnRoundStart()
        {
            redCaps = blueCaps = 0;
            foreach (var f in Flags) f.ReturnHome();
        }

        public FlagObjective FlagOf(Team t) => Flags.FirstOrDefault(f => f.Team == t);

        public override void Tick(float dt)
        {
            var objectives = Rules.ObjectivesActive;
            foreach (var flag in Flags)
            {
                switch (flag.Status)
                {
                    case FlagStatus.Carried:
                        var c = flag.Carrier;
                        if (c == null || !c.Alive || !c.InGame) { Drop(flag, c?.Feet ?? flag.Position); break; }
                        flag.Position = c.Feet + new Vec3(0, 1.3f, 0);
                        if (objectives && FlagOf(c.Team) is FlagObjective own && own.CaptureZone.Contains(c.Feet)) Capture(flag, c);
                        break;
                    case FlagStatus.Dropped:
                        if (S.Now - flag.DroppedAt >= flag.ReturnTime)
                        {
                            flag.ReturnHome();
                            S.SendObjectiveEvent(ObjectiveEventKind.FlagReturned, flag.Team, 0, (byte)flag.Index, $"The {Teams.Name(flag.Team)} flag has returned home");
                            ServerLog.Game($"The {Teams.Name(flag.Team)} flag returned home");
                            break;
                        }
                        TryPickup(flag);
                        break;
                    default:
                        TryPickup(flag);
                        break;
                }
            }
        }

        private void TryPickup(FlagObjective flag)
        {
            if (!Rules.ObjectivesActive) return;
            foreach (var p in S.InGamePlayers)
            {
                if (!p.Alive || p.Team == flag.Team || !Teams.IsPlaying(p.Team) || p.HasFlag || p.Protected(S.Now)) continue;
                var d = p.Feet - flag.Position;
                if (d.HorizontalLength <= 1.1f && d.y > -2.2f && d.y < 1.6f)
                {
                    flag.Status = FlagStatus.Carried;
                    flag.Carrier = p;
                    p.CarriedFlag = flag;
                    S.SendObjectiveEvent(ObjectiveEventKind.FlagPickedUp, p.Team, p.Id, (byte)flag.Index, $"{p.DisplayName} picked up the {Teams.Name(flag.Team)} flag!");
                    ServerLog.Game($"{p.DisplayName} picked up the {Teams.Name(flag.Team)} flag");
                    return;
                }
            }
        }

        private void Drop(FlagObjective flag, Vec3 at)
        {
            if (flag.Carrier != null) flag.Carrier.CarriedFlag = null;
            var name = flag.Carrier?.DisplayName ?? "Someone";
            flag.Carrier = null;
            var ground = Map.World.GroundHeight(at + new Vec3(0, 1f, 0), 50f);
            flag.Position = float.IsNegativeInfinity(ground) ? flag.Home : new Vec3(at.x, ground + 0.05f, at.z);
            if (float.IsNegativeInfinity(ground)) { flag.ReturnHome(); S.SendObjectiveEvent(ObjectiveEventKind.FlagReturned, flag.Team, 0, (byte)flag.Index, $"The {Teams.Name(flag.Team)} flag has returned home"); return; }
            flag.Status = FlagStatus.Dropped;
            flag.DroppedAt = S.Now;
            S.SendObjectiveEvent(ObjectiveEventKind.FlagDropped, flag.Team, 0, (byte)flag.Index, $"{name} dropped the {Teams.Name(flag.Team)} flag");
            ServerLog.Game($"{name} dropped the {Teams.Name(flag.Team)} flag at {flag.Position}");
        }

        private void Capture(FlagObjective flag, ServerPlayer carrier)
        {
            if (carrier.Team == Team.Red) redCaps++; else blueCaps++;
            carrier.Captures++;
            carrier.InfoDirty = true;
            flag.ReturnHome();
            S.SendObjectiveEvent(ObjectiveEventKind.FlagCaptured, carrier.Team, carrier.Id, (byte)flag.Index, $"{carrier.DisplayName} captured the {Teams.Name(flag.Team)} flag!");
            ServerLog.Game($"{carrier.DisplayName} captured the {Teams.Name(flag.Team)} flag");
        }

        public override void OnPlayerKilled(ServerPlayer victim, ServerPlayer killer)
        {
            if (victim.CarriedFlag != null) Drop(victim.CarriedFlag, victim.Feet);
        }

        public override void OnPlayerRemoved(ServerPlayer p)
        {
            if (p.CarriedFlag != null) Drop(p.CarriedFlag, p.Feet);
        }

        public override void OnPlayerProtected(ServerPlayer p)
        {
            if (p.CarriedFlag != null) Drop(p.CarriedFlag, p.Feet);
        }

        public override Team CheckWinner() => redCaps >= CapLimit ? Team.Red : blueCaps >= CapLimit ? Team.Blue : Team.Unassigned;
        public override Team TimeLimitWinner() => redCaps > blueCaps ? Team.Red : blueCaps > redCaps ? Team.Blue : Team.Unassigned;
        public override string WinReason(Team t) => $"{(t == Team.Red ? redCaps : blueCaps)} captures";
        public override short TeamScore(Team t) => (short)(t == Team.Red ? redCaps : blueCaps);

        public override Vec3? BotGoal(ServerPlayer bot)
        {
            if (bot.HasFlag) return FlagOf(bot.Team)?.CaptureZone.Base;
            var enemyFlag = FlagOf(Teams.Enemy(bot.Team));
            var ownFlag = FlagOf(bot.Team);
            // Chase our stolen flag's carrier half the time, otherwise go for theirs.
            if (ownFlag != null && ownFlag.Status == FlagStatus.Carried && (bot.Id % 2 == 0)) return ownFlag.Position;
            return enemyFlag?.Position;
        }
    }
}
