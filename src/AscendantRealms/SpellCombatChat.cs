using System;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private string CombatSpellName(string abilityKey = null)
        {
            string namedAbility = abilityKey == null ? null : MasterySpellName(abilityKey);
            return namedAbility ?? damageSpellName ?? (keystoneRankSource.HasValue
                ? GrandAtlas.Name(keystoneRankSource.Value.Branch, keystoneRankSource.Value.Node) : null);
        }

        private static void ReportSpellResult(string spell, string result, string color = "lightblue", bool damage = false)
        {
            if (string.IsNullOrEmpty(spell)) return;
            var category = ChatLogLine.LogType.PlayerSpellResults;
            if (damage) category |= ChatLogLine.LogType.PlayerHits;
            UpdateSocialLog.CombatLogAdd(new ChatLogLine(spell + " " + result, category, color));
        }

        private static void ReportSpellCast(string spell)
        {
            UpdateSocialLog.CombatLogAdd(new ChatLogLine("You cast " + spell + ".",
                ChatLogLine.LogType.PlayerSpellResults, "lightblue"));
        }
    }
}
