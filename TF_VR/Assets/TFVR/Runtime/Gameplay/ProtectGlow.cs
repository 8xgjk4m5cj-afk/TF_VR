using System.Collections.Generic;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// Someone a charged Guardian Beam protects glows all over, so everyone can tell that shooting them is useless. Each
    /// part of the body and the gun gets a second coat of pulsing light in team colour, and other players also see an aura
    /// around them. Their own materials stay underneath, so nothing has to be put back afterwards.
    /// </summary>
    public sealed class ProtectGlow
    {
        public static class Tuning
        {
            public const float Speed = 7f;                  // pulses per 2 pi seconds
            public const float Dim = 0.45f, Bright = 1.1f;  // light added to the body, pulsing between the two
            public const float White = 0.45f;               // that light is team colour mixed with this much white
            public const float Aura = 0.55f;                // light of the aura
            public const float Own = 0.4f;                  // your own hands and gun glow this much as strongly: they are close
        }

        private readonly Material coat, auraMaterial;
        private readonly float strength;
        private readonly List<GameObject> aura = new List<GameObject>();
        private readonly List<Renderer> coated = new List<Renderer>();
        private WeaponModels.Built coatedWeapon;
        private bool on;

        public ProtectGlow(MaterialLibrary mats, float strength = 1f)
        {
            this.strength = strength;
            coat = new Material(mats.Additive);
            auraMaterial = new Material(mats.Additive);
        }

        /// <summary>Adds a piece of the aura: a shape a little bigger than the body part it surrounds.</summary>
        public void AddAura(PrimitiveType shape, Transform around, Vector3 size)
        {
            var go = MapWorld.Primitive(shape, around, around.position, Vector3.one, auraMaterial);
            go.name = "Aura";
            go.layer = 2;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = size;
            go.SetActive(false);
            aura.Add(go);
        }

        /// <summary>Call every frame; <paramref name="weapon"/> may change while it glows.</summary>
        public void Update(bool show, Color team, IEnumerable<Renderer> body, WeaponModels.Built weapon)
        {
            if (show != on || (show && weapon != coatedWeapon))
            {
                foreach (var r in coated) if (r != null) r.sharedMaterials = new[] { r.sharedMaterial };
                coated.Clear();
                on = show;
                coatedWeapon = weapon;
                if (show)
                {
                    coated.AddRange(body);
                    if (weapon != null) coated.AddRange(weapon.Parts);
                    foreach (var r in coated) if (r != null) r.sharedMaterials = new[] { r.sharedMaterial, coat };
                }
                foreach (var a in aura) a.SetActive(show);
            }
            if (!on) return;
            var pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * Tuning.Speed);
            coat.SetColor("_BaseColor", Light(Color.Lerp(team, Color.white, Tuning.White), Mathf.Lerp(Tuning.Dim, Tuning.Bright, pulse) * strength));
            auraMaterial.SetColor("_BaseColor", Light(team, Tuning.Aura * (0.7f + 0.3f * pulse)));
        }

        private static Color Light(Color c, float strength) => new Color(c.r * strength, c.g * strength, c.b * strength, 1f);

        public void Destroy()
        {
            Object.Destroy(coat);
            Object.Destroy(auraMaterial);
        }
    }
}
