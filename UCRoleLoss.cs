// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * UCRoleLoss - a player loses his role in the middle of the round (Jackal's Sidekick, Eraser, Mixer, Shifter).
 *
 * TOR's erasePlayerRoles only knows TOR's own roles. A Witness who became the Sidekick was therefore Sidekick AND
 * Witness, an erased Pelican kept eating. The table of all roles of this mod lives in Mixer.cs; here the host walks it
 * and takes every role of that player away with the message the role already has ("nobody holds it", id 255).
 *
 *  - ONLY THE HOST decides, everybody else gets the ordinary Set message. So all clients end up the same, older
 *    versions of this mod included, and there is no new message.
 *  - Sidekick: after TOR's jackalCreatesSidekick, and only when he really is the Sidekick now. The fake Sidekick (an
 *    impostor who may not be recruited) keeps his role, and a recruiting that a spawn protection refused changes nothing.
 *  - Eraser: inside TOR's own loop at the start of the exile. Other callers of erasePlayerRoles (Follower, Mixer, Chaos
 *    reroll, Role Control) deal with the roles of this mod themselves and are left alone.
 *  - What stays on purpose: modifiers (as TOR's erase does), the Poltergeist (a role of the dead, handed out after
 *    death) and the thralls of a Necromancer.
 *
 * OTHER MODS: subscribe to Lost to take away a role of their own (Unknown's Halloween: Xenomorph, Banshee). It fires on
 * the host only, right after TOR's erase was sent and applied.
 */

using System;
using HarmonyLib;
using TheOtherRoles;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsCollection {
    public static class UCRoleLoss {
        public enum Cause : byte { Sidekick = 0, Eraser = 1, Mixer = 2, Shifter = 3 }

        /// <summary>Host only: this player just lost his role. See the file header.</summary>
        public static event Action<byte, Cause> Lost;

        internal static void Raise(byte playerId, Cause cause) {
            var all = Lost;
            if (all == null) return;
            foreach (Action<byte, Cause> one in all.GetInvocationList()) {
                try { one(playerId, cause); }
                catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[RoleLoss] a listener failed: {e}"); }
            }
        }

        private static void HostTakeAway(byte playerId, Cause cause) {
            try {
                int n = Mixer.TakeAwayAll(playerId, out string names);
                if (n > 0)
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[RoleLoss] {Helpers.playerById(playerId)?.Data?.PlayerName ?? playerId.ToString()} lost {names} ({cause}).");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[RoleLoss] {cause}: {e}");
            }
            Raise(playerId, cause);
            // a neutral's tasks did not count for the crew, the tasks of an erased one do again
            try { GameData.Instance?.RecomputeTaskCounts(); } catch { }
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.jackalCreatesSidekick))]
        static class SidekickPatch {
            public static void Postfix([HarmonyArgument(0)] byte targetId) {
                if (!UCFast.AmHost) return;
                if (Sidekick.sidekick == null || Sidekick.sidekick.PlayerId != targetId) return;
                HostTakeAway(targetId, Cause.Sidekick);
            }
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.erasePlayerRoles))]
        static class EraserPatch {
            [HarmonyPriority(Priority.Last)]     // after the Judge's own postfix, which every client runs
            public static void Postfix([HarmonyArgument(0)] byte playerId) {
                try {
                    if (!UCFast.AmHost || Eraser.futureErased == null || Eraser.futureErased.Count == 0) return;
                    if (ExileController.Instance == null && MeetingHud.Instance == null) return;   // TOR's loop runs as the exile begins
                    bool marked = false;
                    foreach (var p in Eraser.futureErased) if (p != null && p.PlayerId == playerId) { marked = true; break; }
                    if (!marked) return;
                    var target = Helpers.playerById(playerId);
                    if (target == null || !target.canBeErased()) return;      // TOR refused the erase
                    HostTakeAway(playerId, Cause.Eraser);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[RoleLoss] eraser postfix failed: {e}");
                }
            }
        }
    }
}
