// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * The Collector (Neutral)
 *
 * The host scatters RELICS across the map (anchored near task consoles - available on every map,
 * excluding critical-sabotage consoles and the emergency button). Only the Collector sees them
 * clearly; impostors can optionally sense a faint shimmer nearby (see CollectorRelics). The Collector
 * must CHANNEL for a few seconds at a relic to collect it - moving cancels, and everyone close enough
 * hears a quiet glitter (the built-in counterplay). Collecting enough relics wins:
 *   - "Instant": the host ends the game immediately (own GameOverReason 19; the Bug uses 18);
 *   - "Survive To End": like the Bug, the win hijacks the next TEAM win while the Collector lives.
 *     A Bug and a full Collector alive at the same team win no longer race for it (the comment here
 *     used to say "whichever prefix rewrites the reason first"): the order is fixed by priority,
 *     Pelican (First) then Collector (High) then Bug (Low), and all three ask the same
 *     WouldHijackTeamWin helper, so the loser backs off because the reason is no longer a team win.
 *     See AUDIT-2026-08-11 M-3, confirmed still correct on 2026-08-23.
 *
 * ARCHITECTURE mirrors Bug/Follower: neutral tag over a plain Crewmate, host-authoritative pick,
 * custom RPC (209), gated on "everyone has the mod". Options 1580-1588. See ID-Registry.md.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Hazel;
using TMPro;
using UnityEngine;
using TheOtherRoles;
using TheOtherRoles.Utilities;
using static TheOtherRoles.TheOtherRoles;
using Types = TheOtherRoles.CustomOption.CustomOptionType;

namespace UnknownsCollection {
    public static class Collector {
        // ---- Theme ----
        public static readonly UnityEngine.Color Color = new Color(1f, 0.78f, 0.25f); // relic gold

        // ---- Options (IDs 1580-1589, 1596) ----
        public static CustomOption SpawnRate;
        public static CustomOption SpawnMinPlayers;
        public static CustomOption RelicsSpawned;
        public static CustomOption RelicsNeeded;
        public static CustomOption ChannelDuration;
        public static CustomOption WinMode;          // Instant / Survive To End
        public static CustomOption ImpostorsSense;
        public static CustomOption SenseRadius;
        public static CustomOption HasTasks;
        public static CustomOption CollectCooldown;  // button cooldown after a successful collect
        public static CustomOption RelicPerTasks;    // spawn an extra relic every X crew tasks (0=off)
        public static CustomOption ExtraRaisesGoal;  // each extra relic also raises the needed count
        public static CustomOption OnlyLivingTasks;  // 1598 - only living crewmates' tasks feed the relic counter

        // ---- Runtime state ----
        public static PlayerControl collector;
        public static bool active;
        public static int collected;
        private static byte collectorPlayerId = byte.MaxValue;
        private static bool relicsSpawned;           // host: relics already placed this game
        private static int relicIdCounter;           // host: next relic id for extra spawns
        private static int extraRelicsGranted;       // host: task-progress relics already spawned
        private static int extraSpawnedTotal;        // ALL clients (via RPC): extra relics in play
        private static int initialSpawned;           // ALL clients: relics the opening spawn really placed (0 = not yet)
        private static float nextTaskCheck;          // host: throttle for the task-progress check
        private static float nextWinTry;             // host: throttle for the instant-win retry

        // Local channel state (Collector's client only).
        private static bool channeling;
        private static float channelStart;
        private static int channelRelicId = -1;
        private static Vector2 channelStartPos;
        // Fires the "goal reached" cue exactly once per game, the frame HasAllRelics() first becomes
        // true for the local Collector (both win modes - see HudUpdatePatch).
        private static bool announcedReady;
        // Relic currently being channeled (or -1) - CollectorRelics pulses that crystal as feedback.
        public static int ChannelingRelicId => channeling ? channelRelicId : -1;

        private const int CollectorWinReason = 19;   // Bug uses 18; TOR custom reasons end at 16
        private static byte winnerCollectorId = byte.MaxValue; // survives resetVariables (see Bug)

        // ---- Custom RPC subtypes: module byte 209 in the shared UC channel (UCRpc.CallId = 230) ----
        private const byte RpcId = UnknownsCollectionPlugin.CollectorRpcId;
        private const byte SubSetCollector = 0;  // playerId
        private const byte SubSpawnRelics = 1;   // count, then count * (x float, y float)
        private const byte SubCollect = 2;       // relicId
        private const byte SubSpawnExtra = 3;    // relicId, x float, y float (task-progress spawn)

        // ---- Role identity ----
        private static RoleInfo collectorInfo;
        public static RoleInfo CollectorInfo() => collectorInfo ??= new RoleInfo(
            "Collector", Color, "Find and collect the hidden relics",
            "Collect the hidden relics", RoleId.Crewmate)
        { isNeutral = true };

        private static TheOtherRoles.Objects.CustomButton collectButton;

        public static void CreateOptions() {
            try {
                SpawnRate = CustomOption.Create(1580, Types.Neutral, "Collector",
                    CustomOptionHolder.rates, null, true);
                SpawnMinPlayers = CustomOption.Create(1581, Types.Neutral, "Collector Minimum Players To Spawn",
                    6f, 4f, 15f, 1f, SpawnRate);
                RelicsSpawned = CustomOption.Create(1582, Types.Neutral, "Relics Spawned On The Map",
                    6f, 3f, 8f, 1f, SpawnRate);
                RelicsNeeded = CustomOption.Create(1583, Types.Neutral, "Relics Needed To Win",
                    4f, 2f, 8f, 1f, SpawnRate);
                ChannelDuration = CustomOption.Create(1584, Types.Neutral, "Collecting Duration",
                    3f, 1f, 8f, 0.5f, SpawnRate);
                WinMode = CustomOption.Create(1585, Types.Neutral, "Collector Win",
                    new string[] { "Instantly", "Survive To The End" }, SpawnRate);
                ImpostorsSense = CustomOption.Create(1586, Types.Neutral, "Impostors Sense Nearby Relics",
                    false, SpawnRate);
                SenseRadius = CustomOption.Create(1587, Types.Neutral, "Relic Sense Radius",
                    5f, 2f, 10f, 1f, SpawnRate);
                // Off: the tasks stay as a disguise but do not count. On: they count for the crew.
                // Named after what it does; "Has Tasks" meant the opposite of the Copycat's (04.10.).
                HasTasks = CustomOption.Create(1588, Types.Neutral, "Collector's Tasks Count For The Crew",
                    false, SpawnRate);
                CollectCooldown = CustomOption.Create(1589, Types.Neutral, "Collect Cooldown",
                    15f, 0f, 60f, 2.5f, SpawnRate);
                RelicPerTasks = CustomOption.Create(1596, Types.Neutral, "New Relic Every X Crew Tasks (0 = Off)",
                    0f, 0f, 15f, 1f, SpawnRate);
                ExtraRaisesGoal = CustomOption.Create(1597, Types.Neutral, "Extra Relics Raise The Needed Count",
                    true, SpawnRate);
                OnlyLivingTasks = CustomOption.Create(1598, Types.Neutral, "Only Count Living Crews Tasks",
                    false, SpawnRate);
                CollectorFx.Init(); // force its static ctor early - see CollectorFx.Init() comment
                UnknownsCollectionPlugin.Logger?.LogInfo("[Collector] Options created.");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Collector] CreateOptions failed: {e}");
            }
        }

        public static void TryPatch(Harmony harmony) {
            // Receiver registration for the shared UC channel (UCRpc.CallId = 230). Every module
            // registers here even when it has no Harmony work left to do - TryPatch is the single
            // place UnknownsCollectionPlugin.Load() calls for every module.
            UCRpc.Register(RpcId, HandleModuleRpc);
        }

        private static bool IsAlive(PlayerControl p) => UCFast.IsAlive(p);
        private static int LobbyPlayerCount() =>
            PlayerControl.AllPlayerControls.ToArray().Count(p => p != null && p.Data != null && !p.Data.Disconnected);
        public static bool IsLocalCollector() =>
            active && UCFast.IsMe(collector);
        private static int NeededCount() {
            // Capped by what the opening spawn REALLY placed, not by the option: a small map can offer
            // fewer anchors than "Relics Spawned" asks for, and the goal must stay reachable (04.10.).
            int spawned = initialSpawned > 0 ? initialSpawned
                        : (RelicsSpawned != null ? Mathf.RoundToInt(RelicsSpawned.getFloat()) : 6);
            int baseNeeded = Mathf.Min(
                RelicsNeeded != null ? Mathf.RoundToInt(RelicsNeeded.getFloat()) : 4, spawned);
            // Option: every task-progress extra relic also raises the goal - crew task progress
            // actively delays the Collector instead of feeding him.
            if (ExtraRaisesGoal?.getBool() ?? false) baseNeeded += extraSpawnedTotal;
            return baseNeeded;
        }
        public static bool HasAllRelics() => active && collected >= NeededCount();

        // ---- RPC plumbing ----

        private static MessageWriter BeginRpc(byte subtype) {
            MessageWriter w = UCRpc.Begin(RpcId); // shared UC channel; RpcId is the module byte
            w.Write(subtype);
            return w;
        }

        public static void SendSetCollector(byte id) {
            try {
                var w = BeginRpc(SubSetCollector);
                w.Write(id);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySetCollector(id);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Collector] SendSet failed: {e}"); }
        }

        private static void SendSpawnRelics(List<UnityEngine.Vector2> positions) {
            try {
                var w = BeginRpc(SubSpawnRelics);
                w.Write((byte)positions.Count);
                foreach (var p in positions) { w.Write(p.x); w.Write(p.y); }
                AmongUsClient.Instance.FinishRpcImmediately(w);
                CollectorRelics.SpawnAll(positions);
                initialSpawned = positions.Count;
                relicIdCounter = positions.Count; // extra spawns continue the id sequence
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Collector] SendSpawnRelics failed: {e}"); }
        }

        private static void SendSpawnExtra(int relicId, Vector2 p) {
            try {
                var w = BeginRpc(SubSpawnExtra);
                w.Write((byte)relicId);
                w.Write(p.x);
                w.Write(p.y);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySpawnExtra(relicId, p);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Collector] SendSpawnExtra failed: {e}"); }
        }

        // Runs on every client (sender + RPC receivers) so the raised goal stays in sync.
        private static void ApplySpawnExtra(int relicId, Vector2 p) {
            CollectorRelics.SpawnOne(relicId, p);
            // Task-progress relics otherwise just pop into existence for anyone already looking at
            // that spot - a small converging sparkle burst announces the arrival. Visible to the same
            // audience as the collect-time pickup burst (everyone nearby - a deliberate, documented
            // design choice, not an oversight; see CollectorRelics.SpawnPickupBurst).
            CollectorRelics.SpawnRelicArrival(p);
            extraSpawnedTotal++;
        }

        private static void SendCollect(int relicId) {
            try {
                var w = BeginRpc(SubCollect);
                w.Write((byte)relicId);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplyCollect(relicId);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Collector] SendCollect failed: {e}"); }
        }

        // ---- RPC application (every client) ----

        private static void ApplySetCollector(byte id) {
            collector = Helpers.playerById(id);
            active = collector != null;
            collectorPlayerId = active ? id : byte.MaxValue;
            collected = 0;
            if (!active) CollectorRelics.Clear();      // nobody is left to pick them up (Sidekick, Eraser)
            if (active) UCPromotion.Claim(id);
            if (active) RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Collector] The Collector is {collector.Data?.PlayerName}.");
        }

        private static void ApplyCollect(int relicId) {
            // CollectorRelics.Collect(id) is idempotent on its own (a missing or already-collected
            // id is a no-op), and this applier matches it: only count the relic and play the pickup
            // effect when one actually existed to be removed. Otherwise a duplicate, late or bogus
            // id would walk the Collector towards the win threshold with fewer relics than the
            // option requires.
            // (The line that used to be here credited "UTSRpc sends this over both the legacy callId
            // and the collective channel" - that is UTS's dual-send rationale, pasted in from
            // another mod. This module rides UCRpc on channel 230 and is delivered exactly once.)
            var relic = CollectorRelics.ById(relicId);
            if (relic == null) return;
            Vector2 at = relic.pos;
            CollectorRelics.Collect(relicId);
            collected++;
            // Quiet glitter for EVERYONE near the relic - the deliberate counterplay tell.
            UCAssets.PlayRelicPickup(at);
            if (IsLocalCollector())
                RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Collector] Collected {collected}/{NeededCount()}.");
            // Instant win happens in TryInstantWin (HudUpdate): a single RpcEndGame here proved
            // fragile - the bypass test-freeze swallowed it and the win was lost for the round.
        }

        // Host: end the game with the Collector's own reason - RETRIED every 2s while the win
        // condition holds, so a swallowed/suppressed RpcEndGame does not lose the win.
        private static void TryInstantWin() {
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
            if ((WinMode?.getSelection() ?? 0) != 0 || !HasAllRelics() || !IsAlive(collector)) return;
            if (Time.time < nextWinTry) return;
            nextWinTry = Time.time + 2f;
            RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Collector] All relics collected - instant win.");
            GameManager.Instance.RpcEndGame((GameOverReason)CollectorWinReason, false);
        }

        public static void MarkFromDraft(byte playerId) => ApplySetCollector(playerId);

        // RPC receiver, registered on the shared UC channel in TryPatch. UCRpc's dispatcher
        // already consumed the module byte, so this starts at the subtype byte - the wire
        // format behind the module byte is byte-for-byte what the old per-callId RPC used.
        private static void HandleModuleRpc(MessageReader reader) {
            try {
                byte subtype = reader.ReadByte();
                switch (subtype) {
                    case SubSetCollector: { byte id = reader.ReadByte();
                        // Host-authoritative role assignment (host pick in IntroCutscene.OnDestroy / UCRoleDraft) - a
                    // forged one would let any client declare any player this role (AUDIT H-3).
                        if (UCRpc.RequireHost("Collector.SetCollector")) ApplySetCollector(id); break; }
                    // Host-only: EnsureRelicsSpawned and the task-progress spawner both return early
                    // unless AmHost. Unguarded they let anyone litter the map with phantom relics and
                    // drive NeededCount (AUDIT H-5).
                    case SubSpawnRelics: {
                        int count = reader.ReadByte();
                        var positions = new List<UnityEngine.Vector2>(count);
                        for (int i = 0; i < count; i++)
                            positions.Add(new Vector2(reader.ReadSingle(), reader.ReadSingle()));
                        if (UCRpc.RequireHost("Collector.SpawnRelics")) { CollectorRelics.SpawnAll(positions); initialSpawned = positions.Count; }
                        break;
                    }
                    // Owner-authored: only the Collector's own finished channel sends this. Unguarded,
                    // a series of forged collects walks the Collector straight to the instant win
                    // (GameOverReason 19) without a single relic ever being channelled (AUDIT H-5).
                    case SubCollect: { byte relic = reader.ReadByte();
                        if (UCRpc.RequireOwnerOrHost(collector, "Collector.Collect")) ApplyCollect(relic);
                        break; }
                    case SubSpawnExtra: {
                        int relicId = reader.ReadByte();
                        float ex = reader.ReadSingle();
                        float ey = reader.ReadSingle();
                        if (UCRpc.RequireHost("Collector.SpawnExtra")) ApplySpawnExtra(relicId, new Vector2(ex, ey));
                        break;
                    }
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Collector] HandleRpc failed: {e}");
            }
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            public static void Postfix() => UCResetGuard.Run("Collector", ClearState);
        }

        private static void ClearState() {
            collector = null;
            active = false;
            collectorPlayerId = byte.MaxValue;
            collected = 0;
            relicsSpawned = false;
            relicIdCounter = 0;
            extraRelicsGranted = 0;
            extraSpawnedTotal = 0;
            initialSpawned = 0;
            nextTaskCheck = 0f;
            nextWinTry = 0f;
            channeling = false;
            channelRelicId = -1;
            announcedReady = false;
            // collectButton is deliberately NOT nulled: TOR runs resetVariables at ROUND START,
            // AFTER HudManager.Start created the button. Nulling the static reference here left
            // the live button working (OnClick lambdas use the statics directly) but killed all
            // logic gated on "collectButton != null" - the channel never progressed or aborted.
            CollectorRelics.Clear();
            reachable = null;
            reachableBuilt = false;
            // NOTE: winnerCollectorId deliberately survives (read after reset at game end, like Bug).
        }

        // collectorPlayerId is a PlayerId, and PlayerIds are handed out per LOBBY - so joining a
        // vanilla host (or a host without this mod, where resetVariables never arrives) would make
        // whoever reuses that id the Collector, with the previous game's relic objects still on the
        // map. Same belt-and-suspenders rule as the "resetVariables lobby leak" fix.
        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        static class GameJoinPatch {
            public static void Postfix() => UCResetGuard.Run("Collector", ClearState);
        }

        // ---- Pick + relic spawn (host) ----

        [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy))]
        static class IntroEndPickPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix() {
                try {
                    if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                    if (UCRoleDraft.DraftWillRun()) return;
                    if (SpawnRate == null || SpawnRate.getSelection() <= 0) return;
                    if (!TeslaVersionHandshake.EveryoneHasMod()) return;
                    if (LobbyPlayerCount() < (SpawnMinPlayers?.getFloat() ?? 6f)) return;

                    int chance = SpawnRate.getSelection() * 10;
                    if (rnd.Next(1, 101) > chance) return;

                    var candidates = PlayerControl.AllPlayerControls.ToArray().Where(UCPromotion.IsPlainCrewmate).ToList();
                    if (candidates.Count == 0) return;
                    SendSetCollector(candidates[rnd.Next(candidates.Count)].PlayerId);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Collector] IntroEnd pick failed: {e}");
                }
            }
        }

        // Host: spawn the relics once the game is running. Callers: the intro-end hook below (the
        // earliest sensible moment, covers random AND draft picks) and a per-frame fallback in
        // HudUpdatePatch - in a solo/bypass test round the IntroCutscene.OnDestroy postfix chain
        // demonstrably never reached us (no log line at all), so the intro hook alone is not enough.
        private static void EnsureRelicsSpawned() {
            try {
                if (relicsSpawned) return;
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                if (!active || !AmongUsClient.Instance.IsGameStarted || ShipStatus.Instance == null) return;
                relicsSpawned = true;
                var positions = PickRelicPositions(RelicsSpawned != null ? Mathf.RoundToInt(RelicsSpawned.getFloat()) : 6);
                if (positions.Count == 0) {
                    UnknownsCollectionPlugin.Logger?.LogWarning("[Collector] No relic anchors found on this map!");
                    return;
                }
                SendSpawnRelics(positions);
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Collector] relic placement failed: {e}");
            }
        }

        [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy))]
        static class IntroEndRelicsPatch {
            [HarmonyPriority(Priority.VeryLow)]
            public static void Postfix() => EnsureRelicsSpawned();
        }

        // Map-agnostic anchors: task consoles exist on every map (Skeld/Mira/Polus/Airship/Fungle/
        // Submerged). Excludes critical-sabotage consoles + emergency button (shared rule with the
        // Saboteur traps) and enforces a minimum pairwise distance so relics spread over the map.
        // Shuffled task-console anchors (excluding critical-sabotage consoles + emergency button).
        private static List<UnityEngine.Vector2> CollectAnchors() {
            var anchors = new List<UnityEngine.Vector2>();
            foreach (var c in UnityEngine.Object.FindObjectsOfType<Console>()) {
                if (c == null) continue;
                Vector2 p = c.transform.position;
                if (SaboteurTrap.NearCriticalSpot(p, 5f)) continue;
                anchors.Add(p);
            }
            // Shuffle (host rnd - only the host picks).
            for (int i = anchors.Count - 1; i > 0; i--) {
                int j = rnd.Next(i + 1);
                (anchors[i], anchors[j]) = (anchors[j], anchors[i]);
            }
            return anchors;
        }

        private static Vector2 RandomAnchorOffset() =>
            new Vector2((float)(rnd.NextDouble() - 0.5) * 1.6f, (float)(rnd.NextDouble() - 0.5) * 1.6f);

        // Can a player get there? The offset used to be added blindly, so on the bigger maps 18 to 33 percent of the
        // relics ended up behind a wall or outside, and a round could be lost for the Collector before it began. The grid
        // is built once per round, with the doors still open.
        private static Func<Vector2, bool> reachable;
        private static bool reachableBuilt;

        private static Func<Vector2, bool> Reachable() {
            if (!reachableBuilt) { reachableBuilt = true; reachable = Sleepwalker.ReachTest(); }
            return reachable;
        }

        /// A spot next to the anchor a player can walk to, or null when 12 tries found none. Without a grid (Submerged)
        /// every offset is taken, as before.
        private static Vector2? SpotNear(Vector2 anchor) {
            var ok = Reachable();
            if (ok == null) return anchor + RandomAnchorOffset();
            for (int i = 0; i < 12; i++) {
                var p = anchor + RandomAnchorOffset();
                if (ok(p)) return p;
            }
            return null;
        }

        private static List<UnityEngine.Vector2> PickRelicPositions(int count) {
            var anchors = CollectAnchors();
            // drop what nobody can reach first, the rest is picked as before
            var spots = new Dictionary<Vector2, Vector2>();
            foreach (var a in anchors)
                if (!spots.ContainsKey(a) && SpotNear(a) is Vector2 spot) spots[a] = spot;
            if (spots.Count >= count) {
                int before = anchors.Count;
                anchors.RemoveAll(a => !spots.ContainsKey(a));
                if (before != anchors.Count)
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Collector] {before - anchors.Count} of {before} places have no spot a player can reach, left out.");
            }
            var picked = new List<UnityEngine.Vector2>();
            // Relaxing pairwise spread. Starting at 10 units effectively FORCED the same picks every
            // round: with 6 relics only the map-extreme consoles satisfy 10u pairwise on Polus-sized
            // maps, so the "random" shuffle always converged on the same rooms. 7u keeps the spread
            // but leaves the shuffle real choice.
            foreach (float minDist in new[] { 7f, 5f, 3f, 0f }) {
                foreach (var a in anchors) {
                    if (picked.Count >= count) break;
                    bool tooClose = picked.Any(p => Vector2.Distance(p, a) < minDist);
                    if (!tooClose) picked.Add(a);
                }
                if (picked.Count >= count) break;
            }
            // Random offset so relics don't sit exactly inside console sprites.
            for (int i = 0; i < picked.Count; i++)
                picked[i] = spots.TryGetValue(picked[i], out var spot) ? spot : picked[i] + RandomAnchorOffset();
            return picked;
        }

        // One position for a task-progress extra relic: first shuffled anchor that keeps some
        // distance to the relics still lying around (relaxing, so it always finds a spot).
        private static Vector2? PickExtraRelicPosition() {
            var anchors = CollectAnchors();
            if (anchors.Count == 0) return null;
            var existing = CollectorRelics.CurrentPositions();
            foreach (float minDist in new[] { 7f, 5f, 3f, 0f })
                foreach (var a in anchors)
                    if (!existing.Any(p => Vector2.Distance(p, a) < minDist) && SpotNear(a) is Vector2 spot)
                        return spot;
            return anchors[0] + RandomAnchorOffset();
        }

        // The task count feeding the relic counter. Default: GameData.CompletedTasks (kept current by
        // RecomputeTaskCounts, already adjusted by TaskPatch below - collector excluded, TOR's Lawyer/
        // Thief/killing-Lover exclusions applied). With "Only Count Living Crews Tasks" ON the count is
        // recomputed over LIVING players only, with the shared exclusion list of UCTaskCount (TOR's own
        // rules plus every UC role that takes itself out of the bar: Bug, Copycat, Collector, ...), so it
        // drops the same players as the default path. Note this count can DROP when a crewmate dies -
        // already-granted relics stay, the counter simply needs to catch up again before the next one spawns.
        private static int RelicTaskCount(GameData gd) {
            if (OnlyLivingTasks == null || !OnlyLivingTasks.getBool()) return gd.CompletedTasks;
            return UCTaskCount.CompletedByLiving();
        }

        // Host: spawn one extra relic per X completed crew tasks (option, 0 = off).
        private static void TrySpawnTaskRelic() {
            try {
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || !relicsSpawned) return;
                int per = RelicPerTasks != null ? Mathf.RoundToInt(RelicPerTasks.getFloat()) : 0;
                if (per <= 0) return;
                if (Time.time < nextTaskCheck) return;
                nextTaskCheck = Time.time + 1f;
                var gd = GameData.Instance;
                if (gd == null) return;
                int count = RelicTaskCount(gd);
                int earned = count / per;
                while (extraRelicsGranted < earned) {
                    extraRelicsGranted++;
                    var pos = PickExtraRelicPosition();
                    if (pos == null) return;
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, 
                        $"[Collector] {count} counted crew tasks -> extra relic {relicIdCounter}.");
                    SendSpawnExtra(relicIdCounter++, pos.Value);
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Collector] task relic spawn failed: {e}");
            }
        }

        // ---- Collect button + channel ----

        // How close (units) the Collector must stand to a relic's CENTER. 1.4 felt broken in the
        // playtest - standing visually "at" the relic was often just outside it.
        private const float CollectRange = 2.0f;

        // In range AND in sight: relics sit at consoles, often against a wall, and the range alone let
        // the Collector pick one up from the next room unseen (audit 04.10.). Same test as the Beacon.
        private static CollectorRelics.Relic ReachableRelic(Vector2 from) {
            var r = CollectorRelics.NearestRelic(from, CollectRange);
            if (r == null) return null;
            Vector2 d = r.pos - from;
            float mag = d.magnitude;
            if (mag > 0.05f && PhysicsHelpers.AnyNonTriggersBetween(from, d / mag, mag, Constants.ShipAndObjectsMask)) return null;
            return r;
        }

        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Start))]
        static class HudStartPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix(HudManager __instance) {
                try {
                    collectButton = new TheOtherRoles.Objects.CustomButton(
                        () => {
                            if (channeling) {
                                RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Collector] channel cancelled by button press.");
                                channeling = false;
                                return;
                            }
                            Vector2 herePos = PlayerControl.LocalPlayer.GetTruePosition();
                            var relic = ReachableRelic(herePos);
                            if (relic == null) {
                                var any = CollectorRelics.NearestRelic(herePos, float.MaxValue);
                                if (any != null)
                                    RoundLog.Info(UnknownsCollectionPlugin.Logger, 
                                        $"[Collector] collect pressed - nearest relic is {Vector2.Distance(herePos, any.pos):F1}u away (range {CollectRange}).");
                                return;
                            }
                            RoundLog.Info(UnknownsCollectionPlugin.Logger, 
                                $"[Collector] channel started on relic {relic.id} ({Vector2.Distance(herePos, relic.pos):F1}u away).");
                            channeling = true;
                            channelStart = Time.time;
                            channelRelicId = relic.id;
                            channelStartPos = PlayerControl.LocalPlayer.GetTruePosition();
                            // Local-only "engage" chime - Play(), NOT PlayAt(): a world-anchored version
                            // would let nearby players hear the channel START, handing them an earlier,
                            // cheaper tell than the deliberate PlayRelicPickup completion cue.
                            UCAssets.PlayCollectorChannel();
                        },
                        () => IsLocalCollector()
                              && UCFast.Me.Info().Exists() && !UCFast.Me.Info().IsDead
                              && !HasAllRelics(),
                        () => channeling
                              || (UCFast.Me.CanMove
                                  && ReachableRelic(UCFast.Me.TruePos()) != null),
                        () => { channeling = false; },
                        UCAssets.CollectorIcon,
                        TheOtherRoles.Objects.CustomButton.ButtonPositions.lowerRowRight,
                        __instance, KeyCode.F, false, UCLocalization.Tr("uc.ui.collector.button_collect"));
                    collectButton.MaxTimer = 1f;
                    collectButton.Timer = 0f;
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Collector] Button creation failed: {e}");
                }
            }
        }

        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
        static class HudUpdatePatch {
            public static void Postfix() {
                try {
                    CollectorRelics.Tick();
                    if (!active) return;
                    EnsureRelicsSpawned(); // host fallback if the intro hook never fired
                    TrySpawnTaskRelic();
                    TryInstantWin();

                    // NOTE: the channel logic must not be gated on collectButton - the button label
                    // is cosmetic, the progress/abort handling is not.
                    if (IsLocalCollector()) {
                        // "Goal reached" cue - fires exactly once, in EITHER win mode (Instant mode
                        // still has up to ~2s before TryInstantWin's retry actually ends the game, and
                        // Survive mode can run for minutes - both benefit from an immediate ping the
                        // instant the last relic lands, on top of CollectorFx's persistent aura).
                        if (!announcedReady && HasAllRelics()) {
                            announcedReady = true;
                            UCAssets.PlayCollectorReady();
                        }
                        if (channeling) {
                            float dur = ChannelDuration?.getFloat() ?? 3f;
                            float progress = (Time.time - channelStart) / dur;
                            bool moved = Vector2.Distance(UCFast.Me.TruePos(), channelStartPos) > 0.5f;
                            bool relicGone = CollectorRelics.ById(channelRelicId) == null;
                            bool blocked = UCFast.InMeeting
                                           || UCFast.Me.Info().IsDead;
                            if (moved || relicGone || blocked) {
                                channeling = false;
                                RoundLog.Info(UnknownsCollectionPlugin.Logger, 
                                    $"[Collector] channel aborted (moved={moved}, relicGone={relicGone}, blocked={blocked}).");
                                // Make the silent abort visible - "the click did nothing" feedback.
                                // moved: warm orange (you broke it by walking away); relicGone: cool blue
                                // (it wasn't you - the relic itself vanished mid-channel). blocked
                                // (meeting/exile/death) stays silent - that transition already gives its
                                // own strong feedback.
                                if (moved) Helpers.showFlash(new Color(1f, 0.75f, 0.2f, 0.3f), 0.2f);
                                else if (relicGone) Helpers.showFlash(new Color(0.35f, 0.55f, 1f, 0.3f), 0.2f);
                            } else if (progress >= 1f) {
                                channeling = false;
                                SendCollect(channelRelicId);
                                // Cooldown between collects (option): CustomButton blocks clicks
                                // while Timer > 0 and renders the countdown.
                                float cd = CollectCooldown?.getFloat() ?? 15f;
                                if (collectButton != null && cd > 0f) {
                                    collectButton.MaxTimer = cd;
                                    collectButton.Timer = cd;
                                }
                            } else if (collectButton != null) {
                                collectButton.buttonText = UCLocalization.Tr("uc.ui.collector.button_collect_progress", (int)(progress * 100));
                                // Peripheral-vision feedback: tint the icon toward relic-gold as
                                // progress climbs, so the Collector doesn't have to read the percentage
                                // text to gauge how close a channel is. TOR's own CustomButton.Update()
                                // (invoked from TOR's own HudManager.Update postfix - TOR's plugin
                                // loads first, so its same-priority postfix runs, and is therefore
                                // applied, before ours) resets the icon color to Palette.EnabledColor
                                // every frame while CouldUse() is true; setting it again here, after
                                // that, is what actually reaches the screen.
                                if (collectButton.actionButtonRenderer.Exists())
                                    collectButton.actionButtonRenderer.SetTint(Rgba.Lerp(
                                        Palette.EnabledColor, Color, Mathf.Clamp01(progress)));
                            }
                        } else if (collectButton != null && UCLabelThrottle.Due("collector.relics")) {
                            // Throttled to 4x/s: Tr() plus string.Format plus the option getter ran
                            // on every frame of the round for the Collector (AUDIT-2026-08-16).
                            collectButton.buttonText = UCLocalization.Tr("uc.ui.collector.button_relics_count", collected, NeededCount());
                        }
                    }
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Collector] HudUpdate failed: {e}");
                }
            }
        }

        // ---- Win: survive mode hijacks team wins like the Bug (reason 19 instead of 18) ----

        // True when a Survive-To-End Collector is in a position to steal the incoming team win.
        //
        // PRECEDENCE: the Collector BEATS the Bug. Its win condition
        // contains the Bug's (stay alive to the end) and adds collecting every relic on top, so the
        // strictly harder achievement wins. Public because Bug.RpcEndGameHijackPatch reads this to
        // stand down - that keeps the rule independent of Harmony patch order, which used to decide
        // it by accident (see AUDIT-2026-08-11.md, M-3).
        //
        // The hijack prefix below uses this very predicate, so the two can never drift apart.
        public static bool WouldHijackTeamWin() =>
            (WinMode?.getSelection() ?? 0) == 1 && active && HasAllRelics() && IsAlive(collector);

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame))]
                                         // the explicit stand-down in Bug.RpcEndGameHijackPatch.
        static class RpcEndGameHijackPatch {
            private const int TeamJackalWinReason = 11; // see Bug.cs
            [HarmonyPriority(Priority.High)]  // ahead of Bug's Priority.Low - belt and braces on top of
            public static void Prefix(ref GameOverReason endReason) {
                try {
                    if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                    if (!WouldHijackTeamWin()) return; // Survive-To-End mode, full, alive
                    int r = (int)endReason;
                    if (r >= 10 && r != TeamJackalWinReason) return; // team wins only (never solo neutrals)
                    endReason = (GameOverReason)CollectorWinReason;
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Collector] Full Collector survived - hijacking the team win.");
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Collector] RpcEndGame hijack failed: {e}");
                }
            }
        }

        // ---- Winner list + end screen (mirrors Bug.cs) ----

        private static FieldInfo winConditionField;
        private static void SetWinCondition(int value) {
            try {
                if (winConditionField == null) {
                    var atdType = typeof(CustomOption).Assembly.GetType("TheOtherRoles.Patches.AdditionalTempData");
                    if (atdType != null)
                        winConditionField = atdType.GetField("winCondition", BindingFlags.Public | BindingFlags.Static);
                }
                if (winConditionField != null) {
                    var wcEnum = typeof(CustomOption).Assembly.GetType("TheOtherRoles.Patches.WinCondition");
                    if (wcEnum != null)
                        winConditionField.SetValue(null, Enum.ToObject(wcEnum, value));
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Collector] SetWinCondition failed: {e}");
            }
        }

        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
        static class OnGameEndPatch {
            [HarmonyPriority(Priority.Last)]
            public static void Prefix() {
                // Always reassign (Bug.cs precedent): without the else branch a stale id from an
                // earlier round would survive into a round that has no Collector.
                winnerCollectorId = (active && collectorPlayerId != byte.MaxValue) ? collectorPlayerId : byte.MaxValue;
            }

            [HarmonyPriority(Priority.Last)]
            public static void Postfix(AmongUsClient __instance, [HarmonyArgument(0)] ref EndGameResult endGameResult) {
                try {
                    if ((int)TheOtherRoles.Patches.OnGameEndPatch.gameOverReason != CollectorWinReason) return;
                    if (winnerCollectorId == byte.MaxValue) return;

                    PlayerControl winner = Helpers.playerById(winnerCollectorId);
                    if (winner == null || winner.Data == null) return;

                    EndGameResult.CachedWinners.Clear();
                    EndGameResult.CachedWinners.Add(new CachedPlayerData(winner.Data));
                    SetWinCondition(13); // outside TOR's enum (like Bug's 12): our own banner below
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Collector] Collector wins alone!");
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Collector] OnGameEnd failed: {e}");
                }
            }
        }

        [HarmonyPatch(typeof(EndGameManager), nameof(EndGameManager.SetEverythingUp))]
        static class EndGameFxPatch {
            [HarmonyPriority(Priority.Last)]
            public static void Postfix(EndGameManager __instance) {
                try {
                    if ((int)TheOtherRoles.Patches.OnGameEndPatch.gameOverReason != CollectorWinReason) return;
                    if (__instance.WinText != null) {
                        GameObject bonus = UnityEngine.Object.Instantiate(__instance.WinText.gameObject);
                        bonus.transform.position = new Vector3(__instance.WinText.transform.position.x,
                            __instance.WinText.transform.position.y - 0.5f,
                            __instance.WinText.transform.position.z);
                        bonus.transform.localScale = new Vector3(0.7f, 0.7f, 1f);
                        var text = bonus.GetComponent<TMP_Text>();
                        text.text = UCLocalization.Tr("uc.ui.collector.win_banner");
                        text.color = Color;
                    }
                    UCAssets.PlayCollectorWin();
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Collector] end-screen FX failed: {e}");
                }
            }
        }

        // ---- Task accounting: a neutral's tasks never count toward the crew total ----

        [HarmonyPatch(typeof(GameData), nameof(GameData.RecomputeTaskCounts))]
        static class TaskPatch {
            public static void Postfix(GameData __instance) {
                try {
                    if (!active || collector == null || collector.Data == null) return;
                    if (HasTasks?.getBool() ?? false) return;
                    UCTaskCount.Subtract(__instance, collector.Data);   // once per recount, TOR's skips respected
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Collector] TaskPatch failed: {e}");
                }
            }
        }

        // ---- Role identity ----

        [HarmonyPatch(typeof(RoleInfo), nameof(RoleInfo.getRoleInfoForPlayer))]
        static class RoleInfoPatch {
            public static void Postfix(PlayerControl p, ref List<RoleInfo> __result) {
                try {
                    if (!active || collector.Gone() || p.Gone() || !UCFast.Same(p, collector) || __result == null) return;
                    bool replaced = false;
                    for (int i = 0; i < __result.Count; i++) {
                        if (__result[i] != null && __result[i].roleId == RoleId.Crewmate) {
                            __result[i] = CollectorInfo();
                            replaced = true;
                        }
                    }
                    if (!replaced) __result.Insert(0, CollectorInfo());
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Collector] RoleInfo postfix failed: {e}");
                }
            }
        }
    }
}
