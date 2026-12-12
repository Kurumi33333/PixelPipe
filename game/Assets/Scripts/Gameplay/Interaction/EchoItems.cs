using System;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Small persisted item inventory facade for consumables.</summary>
    public static class Items
    {
        public static int Count(string id)
        {
            var state = EchoStory.State;
            return state != null && !string.IsNullOrEmpty(id) && state.Items.TryGetValue(id, out var count)
                ? Mathf.Max(0, count)
                : 0;
        }

        public static void Add(string id, int n)
        {
            var state = EchoStory.State;
            if (state == null || string.IsNullOrEmpty(id) || n <= 0) return;
            state.Items[id] = Count(id) + n;
        }

        /// <summary>Consumes one trap; capture callers must refuse capture when this returns false.</summary>
        public static bool TryConsume(string id) => Consume(id);

        /// <summary>Uses an item. Potions restore deployed pet or hero HP; bread/water restore hero HP.</summary>
        public static bool TryUse(string id)
        {
            if (id == "potion")
            {
                var vit = EchoVitals.Instance;
                var pet = EchoTeam.Active;
                if (EchoTeam.DeployedPet != null && pet != null && pet.curHp < EchoGrowth.MaxHp(pet.level))
                {
                    if (!Consume(id)) return false;
                    pet.curHp = Mathf.Min(EchoGrowth.MaxHp(pet.level), pet.curHp + 50);
                    EchoSfx.Play("heal", 0.6f);
                    return true;
                }
                if (vit && vit.Hp < vit.Max)
                {
                    if (!Consume(id)) return false;
                    vit.Heal(50);
                    EchoSfx.Play("heal", 0.6f);
                    return true;
                }
                if (pet != null && EchoTeam.DeployedPet != null) return false;
                if (!Consume(id)) return false;
                if (vit) vit.Heal(50);
                EchoSfx.Play("heal", 0.6f);
                return true;
            }

            if (id == "bread" || id == "water")
            {
                var vit = EchoVitals.Instance;
                if (!vit || vit.Hp >= vit.Max) return false;
                if (!Consume(id)) return false;
                vit.Heal(id == "bread" ? 25 : 15);
                EchoSfx.Play("heal", 0.55f);
                return true;
            }

            if (id == "trap") return Consume(id);
            return false;
        }

        static bool Consume(string id)
        {
            var state = EchoStory.State;
            if (state == null || string.IsNullOrEmpty(id) || Count(id) <= 0) return false;
            state.Items[id] = Count(id) - 1;
            return true;
        }
    }
}
