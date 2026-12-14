using System;

namespace AscendantRealms
{
    internal static class AtlasSpellSchools
    {
        internal static AtlasStat? Native(Spell spell, GameData.DamageType type, Spell effect = null, bool bleeding = false)
        {
            if (spell == null || spell.WornEffect) return null;
            if (FusionGameplay.IsPaladinFire(spell)) return AtlasStat.FireDamage;
            Spell payload = effect == null ? spell : effect;
            if (bleeding || IsBloodSpell(spell.SpellName) || IsBloodSpell(payload.SpellName)) return AtlasStat.BloodDamage;
            switch (type)
            {
                case GameData.DamageType.Poison:
                    return AtlasStat.PoisonDamage;
                case GameData.DamageType.Void:
                case GameData.DamageType.Physical:
                    if ((spell.Lifetap || payload.Lifetap) && !NameContains(spell.SpellName, "void") && !NameContains(payload.SpellName, "void"))
                        return AtlasStat.BloodDamage;
                    return type == GameData.DamageType.Void ? AtlasStat.VoidDamage : (AtlasStat?)null;
                case GameData.DamageType.Magic:
                    return NamedElementalSchool(payload.SpellName) ?? NamedElementalSchool(spell.SpellName)
                        ?? (IsArcaneSpell(spell.SpellName) || IsArcaneSpell(payload.SpellName)
                            ? AtlasStat.ArcaneDamage : AtlasStat.MagicDamage);
                case GameData.DamageType.Elemental:
                    return NamedElementalSchool(payload.SpellName) ?? NamedElementalSchool(spell.SpellName)
                        ?? ElementalRoute(payload) ?? (payload != spell ? ElementalRoute(spell) : null);
                default:
                    return null;
            }
        }

        private static AtlasStat? NamedElementalSchool(string name)
        {
            if (NameContains(name, "frost") || NameContains(name, "glacial") || IsIceName(name)
                || NameContains(name, "winter") || NameContains(name, "freeze") || NameContains(name, "chill"))
                return AtlasStat.FrostDamage;
            if (NameContains(name, "lightning") || NameContains(name, "thunder") || NameContains(name, "jolt")
                || NameContains(name, "static") || NameContains(name, "invoke storm"))
                return AtlasStat.LightningDamage;
            if (NameContains(name, "fire") || NameContains(name, "flame") || NameContains(name, "inferno")
                || NameContains(name, "ember") || NameContains(name, "scorch"))
                return AtlasStat.FireDamage;
            if (NameContains(name, "water") || NameContains(name, "tidal") || NameContains(name, "geyser")
                || NameContains(name, "deluge"))
                return AtlasStat.WaterDamage;
            return null;
        }

        private static bool IsIceName(string name) => name != null
            && (name.StartsWith("ice ", StringComparison.OrdinalIgnoreCase) || NameContains(name, " ice ")
                || name.EndsWith(" ice", StringComparison.OrdinalIgnoreCase) || name.Equals("ice", StringComparison.OrdinalIgnoreCase));

        private static AtlasStat? ElementalRoute(Spell spell) => SpellConstellations.For(spell).Branch switch
        {
            1 => AtlasStat.LightningDamage,
            5 => AtlasStat.FireDamage,
            12 => AtlasStat.FrostDamage,
            _ => null
        };

        private static bool IsBloodSpell(string name) =>
            NameContains(name, "blood") || NameContains(name, "arterial") || NameContains(name, "hemorrhag") || NameContains(name, "bleed");

        private static bool IsArcaneSpell(string name) =>
            NameContains(name, "arcane") || NameContains(name, "astral") || NameContains(name, "starlight")
            || NameContains(name, "moon bolt") || NameContains(name, "moonburst");

        private static bool NameContains(string name, string text) => name?.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

        internal static string KeystoneDamageLabel(int branch, int node, GameData.DamageType type) =>
            Keystone(branch, node, type) == AtlasStat.WaterDamage ? "Water" : type.ToString();

        internal static AtlasStat? Keystone(int branch, int node, GameData.DamageType type)
        {
            switch (type)
            {
                case GameData.DamageType.Poison:
                    return AtlasStat.PoisonDamage;
                case GameData.DamageType.Void:
                    return branch == 13 ? AtlasStat.BloodDamage : AtlasStat.VoidDamage;
                case GameData.DamageType.Physical:
                    return branch == 13 ? AtlasStat.BloodDamage : (AtlasStat?)null;
                case GameData.DamageType.Magic:
                    return branch == 8 || (branch, node) == (15, 19) ? AtlasStat.ArcaneDamage : AtlasStat.MagicDamage;
                case GameData.DamageType.Elemental:
                    return (branch, node) switch
                    {
                        (1, _) or (17, 19) or (18, 19) => AtlasStat.LightningDamage,
                        (5, _) or (16, 19) => AtlasStat.FireDamage,
                        (12, _) => AtlasStat.FrostDamage,
                        (4, 19) => AtlasStat.WaterDamage,
                        _ => null
                    };
                default:
                    return null;
            }
        }
    }
}
