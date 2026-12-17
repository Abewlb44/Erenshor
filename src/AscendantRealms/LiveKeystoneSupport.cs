namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const int AncientWardPercent = 35;
        private const int ShelterWardPercent = 22;
        private const int RecoveryHealPercent = 25;

        private static int AncientWardAmount(Stats recipient, int rank)
        {
            int percent = AncientWardPercent + (rank >= 3 && recipient.CurrentHP < recipient.CurrentMaxHP / 2 ? 2 : 0);
            return Scale(Pct(recipient.CurrentMaxHP, percent), FusionLedger.PowerPercent(rank));
        }

        private string KeystoneSupportValues(int branch, int node, int rank, Stats player)
        {
            var support = ManaSupportStyle(branch, node);
            var healing = KeystoneHealingStyle(branch, node);
            var role = EndStars[branch, node - 18];
            var ally = PreviewRecipient(player, KeystoneTargetRange(branch, node, player));
            int maxHP = ally.CurrentMaxHP;
            int maxMana = ally.GetCurrentMaxMana();
            string key = AbilityKey(branch, node);
            var (bondRun, bondBanked) = key == PackBondMasteryKey ? PackBondHealingMastery() : (0, 0f);
            float mastery = key == PackBondMasteryKey ? bondRun + bondBanked : MasteryPower(key);
            int HealAmount(int amount, bool periodic = false) => SpellHealingValue(amount, mastery, rank, player, periodic);
            string WardAmount(int hp, float duration)
            {
                var (amount, seconds) = WardValues(hp, duration);
                return $"Ward {amount + DefensiveMasteryShield(AbilityKey(branch, node))} HP for {seconds:0.#}s";
            }

            switch (healing)
            {
                case HealingStyle.Spring:
                    int pulse = HealAmount(SpringPulseHealing(), true);
                    string sustained = SpringRewardsStaying(rank)
                        ? $" · {HealAmount(SpringPulseHealing(sustained: true), true)} after two pulses inside" : "";
                    return $"Healing {pulse} per pulse{sustained} · {SpringPulses} pulses · {SpringRadius:0}m";
                case HealingStyle.Spirit:
                    int immediate = SpiritReturnHealValue(Pct(maxHP, SpiritInitial(rank)), rank, player);
                    int delayed = SpiritReturnHealValue(Pct(maxHP, SpiritDelayed(rank)), rank, player);
                    return $"Healing {immediate} now · {delayed} delayed"
                        + $"\n+{StrengthenBuff(SpiritResistance(rank))} magic and elemental resistance for {ExtendBuff(SpiritBuffDuration(rank)):0.#}s"
                        + $" · Wisp restores {Pct(maxMana, SpiritMana(rank))} mana"
                        + $"\nWith Beyond the Veil · {delayed * VeiledWispHealing / 100} delayed healing and a {VeiledWispWard}% max-HP ward";
                case HealingStyle.Rebirth:
                    return $"Automatic below {RebirthThreshold}% HP · restores {RebirthHealingBudget(player, rank)} HP over {RebirthDuration}s";
            }

            switch (support)
            {
                case ManaSupport.Lunar:
                    return $"Restores {ManaSupportRestore(maxMana, LunarInitialMana)} mana · next spell refunds {LunarRefund(rank)}% up to {Pct(maxMana, 5)}";
                case ManaSupport.Cosmic:
                    return $"Restores {ManaSupportRestore(maxMana, CosmicInitialMana)} mana · {CosmicManaPreview(maxMana, rank)}";
                case ManaSupport.Lucid:
                    int raw = Pct(KeystoneDamageForRecharge(branch, node, player.Level, 0), LucidEchoPower(rank));
                    int echo = KeystoneHitDamage(raw, branch, node, rank, player, periodic: false, damageType: GameData.DamageType.Magic);
                    return $"+{LucidDamageBonus}% damage for {LucidWindow:0}s · offensive cast haste until first spell hit · Arcane Echo deals {echo} magic damage · up to {LucidEchoTargets(rank)} enemies";
            }

            if (IsAncientTotem(branch, node))
            {
                int healingPerPulse = TotemHealValue(TotemPulseHealing(maxHP, rank), player);
                string final = rank >= 10 ? $" · {TotemHealValue(TotemPulseHealing(maxHP, rank, final: true), player)} HP on final pulse" : "";
                return $"{WardAmount(Pct(maxHP, TotemWardPercent(rank)), TotemWardDuration(rank))} · +{ArmorBuffPreview(TotemArmor(), key)} AC\n"
                    + $"{TotemHealingPercent(rank):0.##}% of each ally’s max HP/sec · up to {TotemRecipients(rank)} allies\n"
                    + $"At {maxHP:N0} max HP · {healingPerPulse:N0} HP/sec{final} before criticals"
                    + (rank >= TotemOverhealRank ? "\nOverhealing becomes a ward capped at the ally’s max HP" : "");
            }
            if (IsSeedRescue(branch, node))
            {
                string ward = WardAmount(Pct(maxHP, SeedWardPercent(rank)), SeedWardDuration(rank));
                return $"{SeedCount(rank)} {(SeedCount(rank) == 1 ? "seed" : "seeds")} · {SeedRadius(rank):0}m · {ward}\n"
                    + $"Heal and ward each ally once below {SeedRescueThreshold}% health · {HealAmount(SeedBaseHealing(player.Level, maxHP, rank))} HP per rescue";
            }
            if (IsLivingFortress(branch, node))
                return $"+{StrengthenBuff(FortressGuard(rank))} guard · +{StrengthenBuff(FortressDodge(rank))} dodge · +{StrengthenBuff(FortressResistance(rank))} to all resistances\n"
                    + $"{CurrentFortressTick(player, rank)} physical damage per second · up to {FortressTargets(rank)} enemies · {ExtendBuff(FortressDuration(rank)):0.#}s";
            if (IsMountainHeart(branch, node))
            {
                var (current, permanent) = LinearSpellMastery(key);
                return $"{MountainImmunity(rank):0.##}s immunity · {MountainBlock(rank)}% reduction on the next {MountainCharges(rank)} physical hits"
                    + (rank >= MountainReflectRank ? $"\n{MountainReflectionRate():0.#%} incoming damage reflected + {(1f + current + permanent + PhysicalSpellFlat(player, periodic: true)) * KeystoneDamageScale(14, 18):0.##} flat before percentage bonuses" : "");
            }
            if (IsVeil(branch, node))
                return $"+{StrengthenBuff(VeilSpeed(rank))}% movement · +{StrengthenBuff(VeilGuard(rank))} guard · +{StrengthenBuff(VeilDodge(rank))} dodge for {ExtendBuff(VeilDuration(rank)):0.#}s"
                    + (VeilArmorPreview() > 0 ? $" · +{VeilArmorPreview()} AC" : "")
                    + $"\nPhases out {VeilPhaseAbsorb}% of one heavy hit · {SpiritPhaseAbsorb}% with Spirit Return";
            if (KeystoneWoundStyle(branch, node) == WoundStyle.Pact)
                return ally == player
                    ? $"{PactSpellLifesteal(rank)}% spell lifesteal for {PactWindow(rank)}s · at full HP, a {PactWardDuration:0.#}s ward up to {player.CurrentMaxHP} HP · bursts and heals on expiry"
                    : $"Heal from {PactReturn(rank)}% of damage dealt · capped at {System.Math.Min(Pct(player.CurrentMaxHP, PactHealCap), Pct(maxHP, PactAllyCap))} HP";
            if (KeystoneCompanionStyle(branch, node) == CompanionStyle.Bond)
            {
                var pet = SelectedCompanion(player.Myself, GameData.PlayerControl?.CurrentTarget);
                if (!CurrentCompanion(pet, player.Myself)) return "Requires your living companion";
                int petHP = pet.MyStats.CurrentMaxHP;
                int total = Pct(petHP, BondHealing(rank));
                int low = HealAmount(total / BondTicks, true);
                int high = HealAmount((total + BondTicks - 1) / BondTicks, true);
                string ticks = low == high ? $"{low}" : $"{low}–{high}";
                return $"{WardAmount(Pct(petHP, BondPower(rank)), BondDuration)} · healing {ticks} per tick";
            }
            if (role == Ability.Ward)
            {
                float duration = 10f + BuffDurationBonus(rank);
                int rawWard = AncientWardAmount(ally, rank);
                string ward = WardAmount(rawWard, duration);
                if (!IsAncientShell(branch, node)) return ward;
                int capacity = WardValues(rawWard, duration).Amount;
                return ward + $" · +{ArmorBuffPreview(AncientShellCastingArmor(), key)} AC for {ExtendBuff(AncientShellArmorDuration(rank)):0.#}s"
                    + $"\nShatter on break or expiry: {AncientShellBurstDamage(player, capacity)} physical damage before mitigation to each enemy within {AncientShellBurstRadius:0}m";
            }
            if (role == Ability.Shelter && !IsTotalEclipse(branch, node))
                return WardAmount(Scale(Pct(player.CurrentMaxHP, ShelterWardPercent), FusionLedger.PowerPercent(rank)), 8f + BuffDurationBonus(rank));
            return null;
        }
    }
}
