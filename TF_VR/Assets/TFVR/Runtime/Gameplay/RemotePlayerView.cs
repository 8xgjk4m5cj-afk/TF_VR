using System.Collections.Generic;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// Another player's avatar: a stylised robot (head with visor, torso, hands) in team colours with a class-colour
    /// band, their held weapon, name tag and (for teammates) health bar. Driven by interpolated snapshots, so VR
    /// players' real head and hand motion is visible to everyone.
    /// </summary>
    public sealed class RemotePlayerView : MonoBehaviour
    {
        public byte Id;
        public Team Team;
        public int ClassIndex = -1;
        public int Slot = -1;
        /// <summary>The weapon in their hand (players pick different loadouts, so the slot alone isn't enough).</summary>
        public int WeaponIndex = -1;
        public bool Alive;
        public bool HasFlag;
        public SnapshotPlayer Latest;
        public float LastSeen;
        public Transform FlagAnchor { get; private set; }
        public Transform Head { get; private set; }
        public Transform RightHandT { get; private set; }
        public Transform Muzzle => weapon?.Muzzle;
        public CapsuleCollider HitCapsule { get; private set; }

        private struct Sample { public float Time; public SnapshotPlayer P; }
        private readonly List<Sample> buffer = new List<Sample>();
        private Transform body, leftHand, bodyRoot;
        private Renderer[] teamRenderers;
        private Renderer bandRenderer;
        private TextMesh nameTag;
        private Transform healthBar, healthFill;
        private WeaponModels.Built weapon;
        private Team weaponTeam;            // the colour it was built in
        private bool weaponKeepsGripHold;
        private float weaponHandScale = 1f; // a hand-held shield grows with the body, like the server's hit test
        private MaterialLibrary mats;
        private GameDefs defs;
        private LineRenderer beam;
        private AudioSource loop;
        private string displayName = "";
        private float spin;
        private bool localTeammate;
        private float gripPitch;
        private float bodyScale = 1f;     // ClassDef.Scale: body and head grow, hands stay at their real positions
        private ShieldView shield;
        private int shieldTeam = -1, shieldWeapon = -1;
        private Light critLight;          // crit boosted: the weapon hand glows in team colour
        private GameObject critHalo;
        private Renderer[] bodyParts;
        private ProtectGlow protectGlow;  // protected by a charged Guardian Beam: glows all over
        private bool wasProtected, wasCritBoosted;

        public static RemotePlayerView Create(byte id, MaterialLibrary mats, GameDefs defs, Effects fx)
        {
            var go = new GameObject("Player " + id);
            var v = go.AddComponent<RemotePlayerView>();
            v.Id = id;
            v.mats = mats;
            v.defs = defs;
            var team = mats.Lit(Color.gray, 0.35f);
            v.bodyRoot = new GameObject("Body Root").transform;
            v.bodyRoot.SetParent(go.transform, false);
            v.body = MapWorld.Primitive(PrimitiveType.Capsule, v.bodyRoot, Vector3.zero, new Vector3(0.5f, 0.55f, 0.36f), team).transform;
            v.body.name = "Torso";
            var band = MapWorld.Primitive(PrimitiveType.Cylinder, v.body, Vector3.zero, Vector3.one, mats.Lit(Color.white, 0.3f));
            band.transform.localPosition = new Vector3(0, 0.25f, 0);
            band.transform.localScale = new Vector3(1.05f, 0.08f, 1.08f);
            v.bandRenderer = band.GetComponent<Renderer>();
            v.FlagAnchor = new GameObject("Flag Anchor").transform;
            v.FlagAnchor.SetParent(v.body, false);
            v.FlagAnchor.localPosition = new Vector3(0, 0.5f, -0.6f);

            v.Head = new GameObject("Head").transform;
            v.Head.SetParent(go.transform, false);
            var skull = MapWorld.Primitive(PrimitiveType.Cube, v.Head, Vector3.zero, new Vector3(0.24f, 0.24f, 0.27f), team);
            skull.transform.localPosition = new Vector3(0, 0, -0.02f);
            var visor = MapWorld.Primitive(PrimitiveType.Cube, v.Head, Vector3.zero, new Vector3(0.2f, 0.07f, 0.03f), mats.Unlit(new Color(1f, 0.85f, 0.45f)));
            visor.transform.localPosition = new Vector3(0, 0.02f, 0.12f);

            // Hands are unscaled transforms with a scaled child cube, so held weapons don't get sheared.
            v.leftHand = new GameObject("Left Hand").transform;
            v.leftHand.SetParent(go.transform, false);
            var leftCube = MapWorld.Primitive(PrimitiveType.Cube, v.leftHand, Vector3.zero, new Vector3(0.08f, 0.05f, 0.11f), team);
            v.RightHandT = new GameObject("Right Hand").transform;
            v.RightHandT.SetParent(go.transform, false);
            var rightCube = MapWorld.Primitive(PrimitiveType.Cube, v.RightHandT, Vector3.zero, new Vector3(0.08f, 0.05f, 0.11f), team);
            v.teamRenderers = new[] { v.body.GetComponent<Renderer>(), skull.GetComponent<Renderer>(), leftCube.GetComponent<Renderer>(), rightCube.GetComponent<Renderer>() };

            v.bodyParts = go.GetComponentsInChildren<Renderer>();
            v.protectGlow = new ProtectGlow(mats);
            v.protectGlow.AddAura(PrimitiveType.Capsule, v.body, new Vector3(1.35f, 1.12f, 1.5f));
            v.protectGlow.AddAura(PrimitiveType.Sphere, v.Head, Vector3.one * 0.5f);

            var tag = new GameObject("Name");
            tag.transform.SetParent(go.transform, false);
            v.nameTag = tag.AddComponent<TextMesh>();
            v.nameTag.font = UIFactory.Font;
            tag.GetComponent<MeshRenderer>().sharedMaterial = UIFactory.Font.material;
            v.nameTag.anchor = TextAnchor.LowerCenter;
            v.nameTag.alignment = TextAlignment.Center;
            v.nameTag.fontSize = 48;
            v.nameTag.characterSize = 0.022f;

            v.healthBar = MapWorld.Primitive(PrimitiveType.Cube, go.transform, Vector3.zero, new Vector3(0.5f, 0.05f, 0.005f), mats.Unlit(new Color(0, 0, 0, 0.6f))).transform;
            v.healthFill = MapWorld.Primitive(PrimitiveType.Cube, v.healthBar, Vector3.zero, Vector3.one, mats.Unlit(new Color(0.4f, 0.95f, 0.5f))).transform;
            v.healthFill.localPosition = new Vector3(0, 0, -0.6f);

            v.HitCapsule = go.AddComponent<CapsuleCollider>();
            v.HitCapsule.isTrigger = true;
            v.HitCapsule.radius = GameConstants.PlayerRadius;
            go.layer = 2;
            v.beam = fx.NewBeam(Color.white, 0.04f);
            v.beam.transform.SetParent(go.transform, false);
            return v;
        }

        public void SetInfo(PlayerInfoEntry info, Team localTeam)
        {
            displayName = info.Name;
            var vr = info.Platform == ClientPlatform.PcVr || info.Platform == ClientPlatform.QuestStandalone;
            var pitch = vr ? 35f : 0f;
            if (!Mathf.Approximately(pitch, gripPitch)) { gripPitch = pitch; if (weapon != null) weapon.Root.transform.localRotation = Quaternion.Euler(gripPitch, 0, 0); }
            var teamChanged = Team != info.Team;
            Team = info.Team;
            localTeammate = info.Team == localTeam;
            nameTag.text = info.Name;
            nameTag.color = Color.Lerp(MaterialLibrary.TeamColor(info.Team), Color.white, 0.35f);
            if (teamChanged) ApplyColors();
        }

        private void ApplyColors()
        {
            if (shield != null && shieldTeam != (int)Team) { shield.Destroy(); shield = null; }
            var c = MaterialLibrary.TeamColor(Team);
            foreach (var r in teamRenderers) r.material.color = c;
            var cls = defs.Class(ClassIndex);
            bandRenderer.material.color = cls != null ? MaterialLibrary.Hex(cls.Color) : Color.gray;
            beam.startColor = beam.endColor = Color.Lerp(c, Color.white, 0.3f);
        }

        public void Push(float serverTime, SnapshotPlayer p)
        {
            Latest = p;
            LastSeen = Time.realtimeSinceStartup;
            if (buffer.Count > 0 && serverTime <= buffer[buffer.Count - 1].Time) return;
            buffer.Add(new Sample { Time = serverTime, P = p });
            if (buffer.Count > 40) buffer.RemoveAt(0);
            var weaponIndex = p.WeaponIndex == Protocol.StockWeapon ? -1 : p.WeaponIndex;
            if (p.Team != Team) { Team = p.Team; ApplyColors(); }
            if (p.ClassId != ClassIndex || p.ActiveSlot != Slot || weaponIndex != WeaponIndex || weaponTeam != Team)
                SetLoadout(p.ClassId == Protocol.NoClass ? -1 : p.ClassId, p.ActiveSlot, weaponIndex);
        }

        public void ResetBuffer() => buffer.Clear();

        private void SetLoadout(int cls, int slot, int weaponIndex)
        {
            var classChanged = ClassIndex != cls;
            ClassIndex = cls;
            Slot = slot;
            if (weaponIndex < 0) weaponIndex = defs.SlotWeaponIndex(cls, slot);
            WeaponIndex = weaponIndex;
            weaponTeam = Team;
            if (classChanged) UpdateClassLook();
            if (weapon != null) Destroy(weapon.Root);
            weapon = null;
            if (loop != null) { Destroy(loop.gameObject); loop = null; }
            var def = defs.Weapon(weaponIndex);
            weaponHandScale = def?.HandShield != null ? bodyScale : 1f;
            if (def != null)
            {
                weapon = WeaponModels.Build(def.Model, MaterialLibrary.TeamColor(Team), mats, RightHandT, def.HandShield);
                weapon.Root.transform.localScale = Vector3.one * weaponHandScale;
                weaponKeepsGripHold = false; // every weapon (minigun included) points along the aim ray
                weapon.Root.transform.localRotation = Quaternion.Euler(gripPitch, 0, 0);
                if (def.Model == "minigun" || def.Kind == WeaponKind.Beam) loop = GameApp.I.Sounds.Loop(def.Kind == WeaponKind.Beam ? "beam" : "spin", transform, 0.5f);
            }
            ApplyColors();
        }

        private void UpdateClassLook()
        {
            var c = defs.Class(ClassIndex);
            bodyScale = c?.Scale ?? 1f;
            bodyRoot.localScale = Vector3.one * bodyScale;
            Head.localScale = Vector3.one * bodyScale;
            HitCapsule.radius = GameConstants.PlayerRadius * bodyScale;
        }

        /// <summary>Builds (or rebuilds) the shield of the weapon that gives it, in our team colour.</summary>
        private void EnsureShield(int weaponIndex)
        {
            if (shield != null && shieldWeapon == weaponIndex && shieldTeam == (int)Team) return;
            shield?.Destroy();
            shield = null;
            shieldWeapon = weaponIndex;
            shieldTeam = (int)Team;
            var spec = defs.Weapon(weaponIndex)?.Shield;
            if (spec != null) shield = new ShieldView(spec, MaterialLibrary.TeamColor(Team), mats, own: false, transform);
        }

        /// <summary>Crit boosted: a pulsing team-coloured glow around the weapon hand.</summary>
        private void UpdateCritGlow(bool on)
        {
            if (on && critLight == null)
            {
                var c = Color.Lerp(MaterialLibrary.TeamColor(Team), Color.white, 0.2f);
                critLight = new GameObject("Crit Glow").AddComponent<Light>();
                critLight.transform.SetParent(RightHandT, false);
                critLight.type = LightType.Point;
                critLight.range = 2.2f;
                critLight.color = c;
                critLight.shadows = LightShadows.None;
                critHalo = MapWorld.Primitive(PrimitiveType.Sphere, RightHandT, RightHandT.position, Vector3.one * 0.38f, mats.Unlit(new Color(c.r, c.g, c.b, 0.3f)));
                critHalo.layer = 2;
            }
            if (critLight == null) return;
            if (critLight.gameObject.activeSelf != on) { critLight.gameObject.SetActive(on); critHalo.SetActive(on); }
            if (!on) return;
            var pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 9f);
            critLight.intensity = 2.5f + 2f * pulse;
            critHalo.transform.localPosition = new Vector3(0, 0, 0.25f);
            critHalo.transform.localScale = Vector3.one * (0.32f + 0.1f * pulse);
        }

        /// <summary>The local player as the target of somebody's heal beam (they aren't among the other players).</summary>
        public struct You
        {
            public byte Id;
            public bool Alive, CritBoosted;
            public Vector3 Chest;
        }

        /// <summary>Interpolates to the given server time and updates visuals.</summary>
        public void Render(float renderTime, Dictionary<byte, RemotePlayerView> others, in You you)
        {
            if (buffer.Count == 0) return;
            SnapshotPlayer a = buffer[0].P, b = buffer[0].P;
            float t = 0;
            if (renderTime <= buffer[0].Time) a = b = buffer[0].P;
            else if (renderTime >= buffer[buffer.Count - 1].Time)
            {
                // Short extrapolation (100 ms max) when packets are late.
                a = b = buffer[buffer.Count - 1].P;
                var ahead = Mathf.Min(0.1f, renderTime - buffer[buffer.Count - 1].Time);
                var pose = a.Pose;
                pose.Position = pose.Position + pose.Velocity * ahead;
                a = Clone(a, pose);
                b = a;
            }
            else
            {
                for (var i = 0; i < buffer.Count - 1; i++)
                {
                    if (renderTime >= buffer[i].Time && renderTime <= buffer[i + 1].Time)
                    {
                        a = buffer[i].P;
                        b = buffer[i + 1].P;
                        var span = buffer[i + 1].Time - buffer[i].Time;
                        t = span > 1e-4f ? (renderTime - buffer[i].Time) / span : 1f;
                        break;
                    }
                }
                // Drop samples we no longer need.
                while (buffer.Count > 2 && buffer[1].Time < renderTime - 0.25f) buffer.RemoveAt(0);
            }
            var p = PlayerPose.Lerp(a.Pose, b.Pose, t);
            var latest = buffer[buffer.Count - 1].P;
            Alive = latest.Alive;
            HasFlag = latest.HasFlag;
            var show = latest.Alive && Teams.IsPlaying(latest.Team);
            if (gameObject.activeSelf != show) gameObject.SetActive(show);
            if (!show) { wasProtected = wasCritBoosted = false; return; }

            var feet = p.Position.ToUnity();
            transform.position = feet;
            Head.position = feet + p.HeadPos.ToUnity() * bodyScale;
            Head.rotation = p.HeadRot.ToUnity();
            var yaw = p.HeadRot.Yaw;
            var headY = Mathf.Max(0.9f, p.HeadPos.y);
            bodyRoot.position = feet + new Vector3(p.HeadPos.x * 0.7f, 0, p.HeadPos.z * 0.7f);
            bodyRoot.rotation = Quaternion.Euler(0, yaw, 0);
            body.localPosition = new Vector3(0, headY * 0.52f, 0); // bodyRoot is scaled by bodyScale
            body.localScale = new Vector3(0.5f, headY * 0.33f, 0.36f);
            leftHand.position = feet + p.LeftPos.ToUnity();
            leftHand.rotation = p.LeftRot.ToUnity();
            RightHandT.position = feet + p.RightPos.ToUnity() * weaponHandScale;
            RightHandT.rotation = p.RightRot.ToUnity();
            // Held weapons point along the player's real aim ray (the minigun keeps its grip-tilted hold).
            if (weapon != null && !weaponKeepsGripHold) weapon.Root.transform.rotation = p.AimRot.ToUnity();
            HitCapsule.center = new Vector3(p.HeadPos.x, headY * 0.5f * bodyScale, p.HeadPos.z);
            HitCapsule.height = (headY + 0.2f) * bodyScale;
            if (latest.ShieldUp && latest.ShieldWeapon != Protocol.StockWeapon) EnsureShield(latest.ShieldWeapon);
            if (shield != null)
            {
                shield.Visible = latest.ShieldUp;
                // The shield swings around the body, steered by the hand without the gun (the one farther from the
                // aim origin), with the same smoothing the server uses.
                var leftIsOff = Vector3.Distance(p.LeftPos.ToUnity(), p.AimPos.ToUnity()) > Vector3.Distance(p.RightPos.ToUnity(), p.AimPos.ToUnity());
                var off = leftIsOff ? leftHand : RightHandT;
                shield.Update(feet, feet + p.HeadPos.ToUnity() * bodyScale, off.forward, Time.deltaTime);
            }
            UpdateCritGlow(latest.CritBoosted);
            protectGlow.Update(latest.Protected, MaterialLibrary.TeamColor(Team), bodyParts, weapon);
            // A charged beam starts or stops working on them: heard from where they are.
            if (latest.Protected != wasProtected) GameApp.I.Sounds.Play(latest.Protected ? "charge_protect" : "charge_over", Head.position, 0.7f);
            if (latest.CritBoosted != wasCritBoosted) GameApp.I.Sounds.Play(latest.CritBoosted ? "charge_crits" : "charge_over", Head.position, 0.6f);
            wasProtected = latest.Protected;
            wasCritBoosted = latest.CritBoosted;

            var cam = Camera.main;
            nameTag.transform.position = Head.position + Vector3.up * 0.3f;
            if (cam != null) nameTag.transform.rotation = Quaternion.LookRotation(nameTag.transform.position - cam.transform.position);
            var maxHp = defs.Class(ClassIndex)?.Health ?? 150;
            healthBar.gameObject.SetActive(localTeammate);
            if (localTeammate)
            {
                healthBar.position = Head.position + Vector3.up * 0.26f;
                healthBar.rotation = nameTag.transform.rotation;
                var frac = Mathf.Clamp01(latest.Health / (float)maxHp);
                healthFill.localScale = new Vector3(Mathf.Max(0.001f, frac), 1f, 1f);
                healthFill.localPosition = new Vector3(-0.5f + frac * 0.5f, 0, -0.6f);
            }

            if (weapon?.Spinner != null)
            {
                spin = Mathf.MoveTowards(spin, latest.Firing ? 1500f : 0f, Time.deltaTime * 1500f);
                weapon.Spinner.Rotate(0, 0, spin * Time.deltaTime, Space.Self);
            }
            var def = defs.Weapon(WeaponIndex);
            RemotePlayerView target = null;
            var onYou = latest.BeamTargetId == you.Id && you.Alive;
            var beaming = def != null && def.Kind == WeaponKind.Beam && latest.BeamTargetId != 0 &&
                          (onYou || others.TryGetValue(latest.BeamTargetId, out target) && target.gameObject.activeSelf);
            beam.enabled = beaming;
            if (beaming && weapon != null)
            {
                var charged = def.BeamCharge == BeamCharge.Protect && latest.Protected || def.BeamCharge == BeamCharge.Crits && (onYou ? you.CritBoosted : target.Latest.CritBoosted);
                beam.widthMultiplier = charged ? Effects.ChargedBeamWidth : 0.04f;
                weapon.SetCharge(charged ? 1f : 0.3f); // how full it really is, only its owner knows
                Effects.SetBeam(beam, weapon.Muzzle.position, weapon.Muzzle.forward, onYou ? you.Chest : target.transform.position + Vector3.up * 1.1f);
            }
            if (loop != null)
            {
                var on = def != null && (def.Kind == WeaponKind.Beam ? beaming : latest.Firing);
                if (on && !loop.isPlaying) loop.Play();
                else if (!on && loop.isPlaying) loop.Stop();
            }
        }

        private static SnapshotPlayer Clone(SnapshotPlayer s, PlayerPose pose) => new SnapshotPlayer
        {
            Id = s.Id, Team = s.Team, Alive = s.Alive, HasFlag = s.HasFlag, Firing = s.Firing, Grounded = s.Grounded,
            ClassId = s.ClassId, ActiveSlot = s.ActiveSlot, WeaponIndex = s.WeaponIndex, ShieldUp = s.ShieldUp,
            ShieldWeapon = s.ShieldWeapon, CritBoosted = s.CritBoosted, Protected = s.Protected,
            Health = s.Health, BeamTargetId = s.BeamTargetId, Pose = pose,
        };

        public string DisplayName => displayName;

        private void OnDestroy() => protectGlow?.Destroy();
    }
}
