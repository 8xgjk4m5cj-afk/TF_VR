// Plugin API: the SourceMod-style extension point for "administrative content additions" of game logic.
// A plugin is a .NET assembly in <content>/addons/ with a public class implementing IServerPlugin.
// See Server/Plugins/ExamplePlugin for a working example.
using System;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public interface IServerPlugin
    {
        string Name { get; }
        string Author { get; }
        string Version { get; }
        void OnLoad(GameServer server);
        void OnUnload();
    }

    public sealed class DamageEvent
    {
        public ServerPlayer Victim;
        public ServerPlayer Attacker;
        public float Amount;
        public int WeaponIndex;
        public DamageFlags Flags;
        public bool Cancel;
    }

    public sealed class ChatEvent
    {
        public ServerPlayer Player;
        public string Text;
        public bool TeamOnly;
        public bool Block;
    }

    /// <summary>Game events plugins can hook. All callbacks run on the server's game thread.</summary>
    public sealed class ServerEvents
    {
        public event Action<ServerPlayer> PlayerConnected;
        public event Action<ServerPlayer, string> PlayerDisconnected;
        public event Action<ServerPlayer> PlayerSpawned;
        public event Action<ServerPlayer, Team> PlayerChangedTeam;
        public event Action<ServerPlayer, ServerPlayer, int> PlayerKilled;   // victim, killer (may be null), weapon index
        public event Action<DamageEvent> PlayerDamaged;                      // modify Amount or set Cancel
        public event Action<ChatEvent> ChatMessage;                          // set Block to swallow the message
        public event Action<string> MapStarted;
        public event Action<int> RoundStarted;
        public event Action<Team> RoundEnded;
        public event Action<ControlPoint, Team> PointCaptured;
        public event Action<float> Tick;                                     // dt, every server tick

        private static void Safe(Action a)
        {
            try { a(); }
            catch (Exception e) { ServerLog.Error("Plugin callback failed: " + e.Message); }
        }

        internal void RaisePlayerConnected(ServerPlayer p) { if (PlayerConnected != null) Safe(() => PlayerConnected(p)); }
        internal void RaisePlayerDisconnected(ServerPlayer p, string reason) { if (PlayerDisconnected != null) Safe(() => PlayerDisconnected(p, reason)); }
        internal void RaisePlayerSpawned(ServerPlayer p) { if (PlayerSpawned != null) Safe(() => PlayerSpawned(p)); }
        internal void RaisePlayerChangedTeam(ServerPlayer p, Team t) { if (PlayerChangedTeam != null) Safe(() => PlayerChangedTeam(p, t)); }
        internal void RaisePlayerKilled(ServerPlayer v, ServerPlayer k, int w) { if (PlayerKilled != null) Safe(() => PlayerKilled(v, k, w)); }
        internal void RaiseDamage(DamageEvent e) { if (PlayerDamaged != null) Safe(() => PlayerDamaged(e)); }
        internal void RaiseChat(ChatEvent e) { if (ChatMessage != null) Safe(() => ChatMessage(e)); }
        internal void RaiseMapStarted(string map) { if (MapStarted != null) Safe(() => MapStarted(map)); }
        internal void RaiseRoundStarted(int round) { if (RoundStarted != null) Safe(() => RoundStarted(round)); }
        internal void RaiseRoundEnded(Team t) { if (RoundEnded != null) Safe(() => RoundEnded(t)); }
        internal void RaisePointCaptured(ControlPoint cp, Team t) { if (PointCaptured != null) Safe(() => PointCaptured(cp, t)); }
        internal void RaiseTick(float dt) { if (Tick != null) Safe(() => Tick(dt)); }
    }
}
