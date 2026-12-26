// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * UCShifter - TOR's Shifter also swaps crew roles of this mod.
 *
 * Shifter.shiftRole only knows TOR's crew roles. A Shifter who chose a Witness got nothing, without a word, and one who
 * was himself a Witness and chose the Mayor ended up as both. After TOR's swap the HOST moves the roles of this mod the
 * way the Follower and the Mixer do, with the role's own Set message:
 *
 *   target holds a crew role of this mod   it goes to the Shifter, the target gets what the Shifter had
 *   only the Shifter holds one             it goes to the target
 *
 * What cannot move (King, Mixer: no setter for a running round) stays where it is, and then nothing is swapped here.
 * Charges and counters start fresh, as for the Follower; the help text of the Shifter says so. Impostors and neutrals
 * kill the Shifter as before (TOR asks RoleInfo, which knows the neutrals of this mod).
 * Only when everybody has this version of the mod (handshake), otherwise as before.
 */

using System;
using HarmonyLib;
using TheOtherRoles;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsCollection {
    public static class UCShifter {
        private sealed class Before {
            public byte Shifter, Target;
            public bool TorSwaps;                 // the target holds a TOR crew role: TOR swaps by itself
            public (string Name, Action<byte> Set, Action Residue) Mine, Theirs;
        }

        // the same list and order as TOR's Shifter.shiftRole
        private static bool HasTorCrewRole(PlayerControl p) =>
            p == Mayor.mayor || p == Portalmaker.portalmaker || p == Engineer.engineer || p == Sheriff.sheriff || p == Deputy.deputy
            || p == Lighter.lighter || p == Detective.detective || p == TimeMaster.timeMaster || p == Medic.medic || p == Swapper.swapper
            || p == Seer.seer || p == Hacker.hacker || p == Tracker.tracker || p == Snitch.snitch || p == Spy.spy
            || p == SecurityGuard.securityGuard || p == Guesser.niceGuesser || p == Medium.medium || p == Pursuer.pursuer || p == Trapper.trapper;

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.shifterShift))]
        static class ShiftPatch {
            // TOR clears the Shifter inside the original, so look before
            public static void Prefix([HarmonyArgument(0)] byte targetId, out object __state) {
                __state = null;
                try {
                    if (!UCFast.AmHost) return;
                    var shifter = Shifter.shifter;
                    var target = Helpers.playerById(targetId);
                    if (shifter == null || target == null || target.Data == null || target.PlayerId == shifter.PlayerId) return;
                    if (target.Data.Role.IsImpostor || Helpers.isNeutral(target)) return;     // TOR: the Shifter dies
                    bool mine = Mixer.TryUcCrewRole(shifter.PlayerId, out var mineName, out bool mineCrew, out var mineSet, out var mineResidue);
                    bool theirs = Mixer.TryUcCrewRole(targetId, out var theirName, out bool theirCrew, out var theirSet, out var theirResidue);
                    if (!mine && !theirs) return;
                    if ((mine && (!mineCrew || mineSet == null)) || (theirs && (!theirCrew || theirSet == null))) return;
                    // a target without any role gives nothing and gets nothing, the same as in TOR
                    if (!theirs && !HasTorCrewRole(target)) return;
                    if (!TeslaVersionHandshake.EveryoneHasMod()) return;
                    __state = new Before {
                        Shifter = shifter.PlayerId, Target = targetId, TorSwaps = HasTorCrewRole(target),
                        Mine = (mineName, mineSet, mineResidue), Theirs = (theirName, theirSet, theirResidue),
                    };
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Shifter] look before the shift failed: {e}");
                }
            }

            public static void Postfix(object __state) {
                if (__state is not Before b) return;
                try {
                    Clear(b.Theirs);
                    Clear(b.Mine);
                    // TOR did nothing with a target who has no TOR role: his part of the swap is done here
                    if (!b.TorSwaps) Follower.SendGiveTorRole(b.Shifter, b.Target);
                    b.Theirs.Set?.Invoke(b.Shifter);
                    b.Mine.Set?.Invoke(b.Target);
                    if (b.Theirs.Set != null) UCRoleLoss.Raise(b.Target, UCRoleLoss.Cause.Shifter);
                    try { GameData.Instance?.RecomputeTaskCounts(); } catch { }
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Shifter] player {b.Shifter} ({b.Mine.Name ?? "no role of this mod"}) swapped with player {b.Target} ({b.Theirs.Name ?? "no role of this mod"}).");
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Shifter] swap failed: {e}");
                }
            }

            private static void Clear((string Name, Action<byte> Set, Action Residue) role) {
                if (role.Residue == null) return;
                try { role.Residue(); }
                catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[Shifter] {role.Name} residue: {e.Message}"); }
            }
        }
    }
}
