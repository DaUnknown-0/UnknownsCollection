// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * Guesser integration for all Unknown's Collection roles.
 *
 * TOR's Guesser builds its role grid from RoleInfo.allRoleInfos and decides a correct hit by REFERENCE
 * comparison: getRoleInfoForPlayer(target, false).First() == the grid's roleInfo (MeetingPatch.cs). A
 * role only appears if it is in allRoleInfos AND not present in the spawn-settings dictionaries with a
 * rate of 0; our roles aren't in those dicts, so the rate gate is enforced here instead.
 *
 * Therefore, for the duration of a MEETING (when the guess grid is built), we insert the SAME RoleInfo
 * instances the role tags use so a guess on the actual role matches by reference, and a wrong guess
 * misfires. Impostor entries are inserted right AFTER the base Impostor entry; crew entries after the
 * base Crewmate entry. Removed again when the meeting closes. Gated on rate > 0 so guessing them never
 * leaks whether one is in the game.
 *
 * This is separate from UCRoleDraft (which uses its own coloured entries needed for the draft's faction
 * filter, only during the intro).
 */

using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using TheOtherRoles;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsCollection {
    public static class UCGuesser {
        // ---- Guessability gates (rate > 0 + everyone has the mod) ----
        private static bool TeslaGuessable() =>
            Tesla.SpawnRate != null && Tesla.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool SaboteurGuessable() =>
            Saboteur.SpawnRate != null && Saboteur.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool PoisonerGuessable() =>
            Poisoner.SpawnRate != null && Poisoner.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool SilencerGuessable() =>
            Silencer.SpawnRate != null && Silencer.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool IllusionistGuessable() =>
            Illusionist.SpawnRate != null && Illusionist.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool SiphonerGuessable() =>
            Siphoner.SpawnRate != null && Siphoner.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool WitnessGuessable() =>
            Witness.SpawnRate != null && Witness.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool BugGuessable() =>
            Bug.SpawnRate != null && Bug.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool ManiacGuessable() =>
            Maniac.SpawnRate != null && Maniac.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool FollowerGuessable() =>
            Follower.SpawnRate != null && Follower.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool ShadeGuessable() =>
            Shade.SpawnRate != null && Shade.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool CopycatGuessable() =>
            Copycat.SpawnRate != null && Copycat.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool ScoutGuessable() =>
            Scout.SpawnRate != null && Scout.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool BeaconGuessable() =>
            Beacon.SpawnRate != null && Beacon.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod()
            && !(Beacon.NotGuessable != null && Beacon.NotGuessable.getBool());
        private static bool CollectorGuessable() =>
            Collector.SpawnRate != null && Collector.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        // The Hunter has no spawn rate of his own - he is an event inside a Werewolf round, so the gate
        // is "a Werewolf could exist AND a Sheriff could exist AND the Hunter event is switched on".
        // Rate-based like every other entry here, so his presence in the grid never leaks whether the
        // promotion already happened. (TOR filters its own Deputy entry by the sheriff rate the same
        // way, MeetingPatch.cs:429 - a Hunter without a Sheriff is just as impossible.)
        // Plus the guess protection: once the promotion has happened, the
        // Hunter's costume tells everyone who can see it exactly who he is - guessing him would be a
        // free kill on public knowledge. So for THIS client the whole entry disappears as soon as the
        // local player (or a lover / jackal partner of his) can see the costume; see Hunter.KnowsHunter
        // for the sharing rules. Removing the entry instead of just blocking the one target also stops
        // the role from being burned on somebody else, and it leaks nothing: the only players who lose
        // the entry are the ones who can already SEE that there is a Hunter.
        private static bool HunterGuessable() =>
            Werewolf.SpawnRate != null && Werewolf.SpawnRate.getSelection() > 0
            && Hunter.Enabled != null && Hunter.Enabled.getBool()
            && CustomOptionHolder.sheriffSpawnRate != null && CustomOptionHolder.sheriffSpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod()
            && !Hunter.KnowsHunter(PlayerControl.LocalPlayer);
        // Paket W4. The Werewolf is a plain Impostor until his one endgame move, so he is guessable
        // exactly like every other impostor tag (WEREWOLF_PLAN.md 4.7 item 3: "meeting silver works").
        private static bool WerewolfGuessable() =>
            Werewolf.SpawnRate != null && Werewolf.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        // The Pelican is a neutral over a plain Crewmate, so his entry goes into the CREW half of the
        // grid - same placement the Bug/Follower/Copycat/Collector neutrals use.
        private static bool PelicanGuessable() =>
            Pelican.SpawnRate != null && Pelican.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool ManipulatorGuessable() =>
            Manipulator.SpawnRate != null && Manipulator.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool AuditorGuessable() =>
            Auditor.SpawnRate != null && Auditor.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        // Only the NECROMANCER himself is guessable - his thralls keep their original role
        // everywhere, so a guess on a thrall resolves against that role, exactly as intended.
        private static bool NecromancerGuessable() =>
            Necromancer.SpawnRate != null && Necromancer.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        // Neutral over a plain Crewmate -> crew half of the grid (Bug/Collector/Pelican placement).
        private static bool StalkerGuessable() =>
            Stalker.SpawnRate != null && Stalker.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool KingGuessable() =>
            King.SpawnRate != null && King.SpawnRate.getSelection() > 0
            && TeslaVersionHandshake.EveryoneHasMod();
        private static bool Guessable(CustomOption rate) =>
            rate != null && rate.getSelection() > 0 && TeslaVersionHandshake.EveryoneHasMod();
        // The Void is a modifier: TOR does not offer modifiers in the guess grid, neither do we.

        // The Auditor watches every completed crew task go by, so he can read off who is racing
        // through their list - which is exactly how you spot the Snitch. Option 1608 therefore drops
        // the SNITCH entry from HIS grid: removing the entry instead of blocking the
        // one target also stops him from burning the guess on somebody else. Only the Auditor's own
        // client is affected, so nothing leaks to anyone else.
        private static bool HideSnitchFromLocalAuditor() =>
            Auditor.IsLocalAuditor() && (Auditor.CannotGuessSnitch?.getBool() ?? true);

        /// <summary>
        /// Every RoleInfo this file can put into the grid, in a FIXED order: UCGuessNames sends the
        /// index over the wire, so new roles go at the END only.
        /// </summary>
        internal static RoleInfo[] AllInfos() => new[] {
            Tesla.TeslaInfo(), Saboteur.SaboteurInfo(), Poisoner.PoisonerInfo(), Silencer.SilencerInfo(),
            Illusionist.IllusionistInfo(), Maniac.ManiacInfo(), Shade.ShadeInfo(), Manipulator.ManipulatorInfo(),
            Auditor.AuditorInfo(), Werewolf.WerewolfInfo(), Hypnotist.HypnotistInfo(), Skinwalker.SkinwalkerInfo(),
            Siphoner.SiphonerInfo(), Witness.WitnessInfo(), Bug.BugInfo(), Follower.FollowerInfo(), Copycat.CopycatInfo(),
            Scout.ScoutInfo(), Beacon.BeaconInfo(), Collector.CollectorInfo(), Hunter.HunterInfo(), Pelican.PelicanInfo(),
            Necromancer.NecromancerInfo(), Stalker.StalkerInfo(), King.KingInfo(), Paramedic.ParamedicInfo(),
            Surveyor.SurveyorInfo(), Mixer.MixerInfo(),
            CursedPirate.CursedPirateInfo(),
            Faker.FakerInfo(),
            Judge.JudgeInfo(), Bellringer.BellringerInfo(), Mistweaver.MistweaverInfo(),   // new roles go at the END only: the index travels over the wire
        };

        private static void Sync(bool add) {
            // Impostor roles — insert after the base Impostor entry
            SetEntry(Tesla.TeslaInfo(),       add && TeslaGuessable(),       RoleInfo.impostor);
            SetEntry(Saboteur.SaboteurInfo(), add && SaboteurGuessable(),    RoleInfo.impostor);
            SetEntry(Poisoner.PoisonerInfo(), add && PoisonerGuessable(), RoleInfo.impostor);
            SetEntry(Silencer.SilencerInfo(), add && SilencerGuessable(),   RoleInfo.impostor);
            SetEntry(Illusionist.IllusionistInfo(), add && IllusionistGuessable(), RoleInfo.impostor);
            SetEntry(Maniac.ManiacInfo(),     add && ManiacGuessable(),      RoleInfo.impostor);
            SetEntry(Shade.ShadeInfo(),       add && ShadeGuessable(),        RoleInfo.impostor);
            SetEntry(Manipulator.ManipulatorInfo(), add && ManipulatorGuessable(), RoleInfo.impostor);
            SetEntry(Auditor.AuditorInfo(),   add && AuditorGuessable(),    RoleInfo.impostor);
            SetEntry(Werewolf.WerewolfInfo(), add && WerewolfGuessable(),   RoleInfo.impostor);
            SetEntry(Hypnotist.HypnotistInfo(),   add && Guessable(Hypnotist.SpawnRate),  RoleInfo.impostor);
            SetEntry(Skinwalker.SkinwalkerInfo(), add && Guessable(Skinwalker.SpawnRate), RoleInfo.impostor);
            SetEntry(Mistweaver.MistweaverInfo(), add && Guessable(Mistweaver.SpawnRate), RoleInfo.impostor);
            SetEntry(CursedPirate.CursedPirateInfo(), add && Guessable(CursedPirate.SpawnRate), RoleInfo.impostor);
            SetEntry(Faker.FakerInfo(),       add && Guessable(Faker.SpawnRate),       RoleInfo.impostor);
            // Crew / Neutral roles — insert after the base Crewmate entry
            SetEntry(Siphoner.SiphonerInfo(), add && SiphonerGuessable(),   RoleInfo.crewmate);
            SetEntry(Witness.WitnessInfo(),   add && WitnessGuessable(),    RoleInfo.crewmate);
            SetEntry(Bug.BugInfo(),           add && BugGuessable(),        RoleInfo.crewmate);
            SetEntry(Follower.FollowerInfo(), add && FollowerGuessable(),   RoleInfo.crewmate);
            SetEntry(Copycat.CopycatInfo(),   add && CopycatGuessable(),    RoleInfo.crewmate);
            SetEntry(Scout.ScoutInfo(),       add && ScoutGuessable(),      RoleInfo.crewmate);
            SetEntry(Beacon.BeaconInfo(),     add && BeaconGuessable(),     RoleInfo.crewmate);
            SetEntry(Collector.CollectorInfo(), add && CollectorGuessable(), RoleInfo.crewmate);
            SetEntry(Hunter.HunterInfo(),     add && HunterGuessable(),     RoleInfo.crewmate);
            SetEntry(Pelican.PelicanInfo(),   add && PelicanGuessable(),    RoleInfo.crewmate);
            SetEntry(Necromancer.NecromancerInfo(), add && NecromancerGuessable(), RoleInfo.crewmate);
            SetEntry(Stalker.StalkerInfo(),   add && StalkerGuessable(),    RoleInfo.crewmate);
            SetEntry(King.KingInfo(),         add && KingGuessable(),       RoleInfo.crewmate);
            SetEntry(Paramedic.ParamedicInfo(), add && Guessable(Paramedic.SpawnRate), RoleInfo.crewmate);
            SetEntry(Surveyor.SurveyorInfo(),   add && Guessable(Surveyor.SpawnRate),  RoleInfo.crewmate);
            SetEntry(Bellringer.BellringerInfo(), add && Guessable(Bellringer.SpawnRate), RoleInfo.crewmate);
            SetEntry(Mixer.MixerInfo(),         add && Guessable(Mixer.SpawnRate),     RoleInfo.crewmate);
            SetEntry(Judge.JudgeInfo(),         add && Guessable(Judge.SpawnRate),     RoleInfo.crewmate);
            SyncSnitchHide(add);
        }

        // TOR's own Snitch entry, temporarily pulled out of the list for the local Auditor. Its
        // original index is remembered so the list is restored EXACTLY as it was - allRoleInfos is a
        // long-lived static, and re-inserting it "somewhere in the crew half" would silently reorder
        // TOR's guess grid for the rest of the session.
        private static int snitchIndex = -1;

        private static void SyncSnitchHide(bool meetingOpen) {
            try {
                var snitch = RoleInfo.snitch;
                if (snitch == null) return;
                bool hide = meetingOpen && HideSnitchFromLocalAuditor();
                int at = RoleInfo.allRoleInfos.IndexOf(snitch);
                if (hide) {
                    if (at < 0) return;
                    snitchIndex = at;
                    RoleInfo.allRoleInfos.RemoveAt(at);
                } else if (at < 0 && snitchIndex >= 0) {
                    int insert = Mathf.Clamp(snitchIndex, 0, RoleInfo.allRoleInfos.Count);
                    RoleInfo.allRoleInfos.Insert(insert, snitch);
                    snitchIndex = -1;
                }
            } catch (System.Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[UCGuesser] SyncSnitchHide failed: {e}");
            }
        }

        private static void SetEntry(RoleInfo ri, bool want, RoleInfo after) {
            try {
                bool has = RoleInfo.allRoleInfos.Contains(ri);
                if (want && !has) {
                    int idx = RoleInfo.allRoleInfos.IndexOf(after);
                    if (idx < 0) RoleInfo.allRoleInfos.Add(ri);
                    else RoleInfo.allRoleInfos.Insert(idx + 1, ri); // sort with the correct faction
                } else if (!want && has) {
                    RoleInfo.allRoleInfos.Remove(ri);
                }
            } catch (System.Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[UCGuesser] SetEntry failed: {e}");
            }
        }

        // Present the entries while a meeting (and thus the guess grid) is open; remove on close.
        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
        static class MeetingStartPatch {
            [HarmonyPriority(Priority.First)]  // before the guess UI reads allRoleInfos
            public static void Postfix() { Sync(true); }
        }

        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Close))]
        static class MeetingClosePatch {
            public static void Postfix() => UCResetGuard.Run("UCGuesser", () => Sync(false));
        }

        // Safety: also drop them on a full reset, so they never linger into other systems.
        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            public static void Postfix() => UCResetGuard.Run("UCGuesser", () => Sync(false));
        }
    }
}
