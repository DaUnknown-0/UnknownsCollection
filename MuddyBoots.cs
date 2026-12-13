// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * Muddy Boots (Modifier)
 *
 * The carrier walked through something nasty: wherever they go they leave brown boot prints that
 * EVERYONE can see for a few seconds. A crewmate with muddy boots is easy to follow (a liability, or
 * an alibi trail), an Impostor with muddy boots has to think about where the trail ends.
 *
 *  - No network traffic beyond the pick: every client already knows every player's position, so
 *    each client lays the prints itself from the carrier's transform (one print per step distance).
 *  - The prints are brown and anonymous: during camouflage nothing changes, the trail itself is the
 *    information. No prints while the carrier is dead, in a vent, invisible or during a meeting, and a
 *    meeting clears the prints that still lie around.
 *  - The sprite is TOR's own Footprint.png (loaded from the TOR assembly), on layer 8 like TOR's
 *    Detective prints, so the shadow hides prints outside the viewer's sight.
 *
 * Options 1880-1883, RPC module 200 (Sub 0 set), display sentinel RoleId 239.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using UnityEngine;
using TheOtherRoles;
using static TheOtherRoles.TheOtherRoles;
using Types = TheOtherRoles.CustomOption.CustomOptionType;

namespace UnknownsCollection {
    public static class MuddyBoots {
        public static readonly Color Color = new Color(0.55f, 0.38f, 0.20f);
        private static readonly Color MudColor = new Color(0.33f, 0.22f, 0.11f, 0.9f);

        // ---- Options (IDs 1880-1883) ----
        public static CustomOption SpawnRate;
        public static CustomOption SpawnMinPlayers;
        public static CustomOption WhoCanBe;        // 0 crew only, 1 crew & impostor, 2 anyone
        public static CustomOption PrintDuration;   // seconds a print stays visible

        // ---- Runtime state ----
        public static PlayerControl carrier;
        public static bool active;

        private const byte RpcId = UnknownsCollectionPlugin.MuddyBootsRpcId;
        private const byte SubSet = 0;   // playerId (255 = clear), host -> everyone

        private const RoleId MuddyRoleId = (RoleId)239;
        private static RoleInfo info;
        public static RoleInfo Info() => info ??= new RoleInfo(
            "Muddy Boots", Color, "Your boots leave a muddy trail everyone can see",
            "Leaves a trail of boot prints", MuddyRoleId, false, true);

        private static readonly System.Random rnd = new System.Random();

        public static void CreateOptions() {
            try {
                SpawnRate = CustomOption.Create(1880, Types.Modifier, "Muddy Boots", CustomOptionHolder.rates, null, true);
                SpawnMinPlayers = CustomOption.Create(1881, Types.Modifier, "Muddy Boots Minimum Players To Spawn",
                    4f, 4f, 15f, 1f, SpawnRate);
                WhoCanBe = new CustomOption(1882, Types.Modifier, "Muddy Boots Can Be",
                    new string[] { "Crew Only", "Crew & Impostor", "Anyone" }, "Anyone", SpawnRate, false);
                PrintDuration = CustomOption.Create(1883, Types.Modifier, "Boot Prints Stay For (s)", 6f, 2f, 15f, 1f, SpawnRate);
                UnknownsCollectionPlugin.Logger?.LogInfo("[MuddyBoots] Options created.");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[MuddyBoots] CreateOptions failed: {e}");
            }
        }

        public static void TryPatch(Harmony harmony) => UCRpc.Register(RpcId, HandleModuleRpc);

        private static bool AmHost() => AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;
        private static int LobbyPlayerCount() =>
            PlayerControl.AllPlayerControls.ToArray().Count(p => p != null && p.Data != null && !p.Data.Disconnected);
        public static bool IsCarrier(PlayerControl p) => active && carrier != null && p != null && p.PlayerId == carrier.PlayerId;
        private static float Duration => Mathf.Clamp(PrintDuration?.getFloat() ?? 6f, 1f, 30f);

        // ---- RPC ----
        public static void SendSet(byte id) {
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubSet);
                w.Write(id);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySet(id);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[MuddyBoots] SendSet failed: {e}"); }
        }

        private static void HandleModuleRpc(MessageReader reader) {
            try {
                byte sub = reader.ReadByte();
                if (sub == SubSet) {
                    byte id = reader.ReadByte();
                    if (UCRpc.RequireHost("MuddyBoots.Set")) ApplySet(id);
                }
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[MuddyBoots] HandleRpc failed: {e}"); }
        }

        private static void ApplySet(byte id) {
            carrier = id == byte.MaxValue ? null : Helpers.playerById(id);
            active = carrier != null;
            hasLast = false;
            if (active) UnknownsCollectionPlugin.Logger?.LogInfo($"[MuddyBoots] Muddy boots on {carrier.Data?.PlayerName}.");
            if (active && PlayerControl.LocalPlayer != null && carrier.PlayerId == PlayerControl.LocalPlayer.PlayerId)
                UCRevealFx.PlayReveal();
        }

        // ---- Pick (host; modifiers have no draft entry) ----
        [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy))]
        static class IntroEndPickPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix() {
                try {
                    if (!AmHost() || active) return;
                    if (SpawnRate == null || SpawnRate.getSelection() <= 0) return;
                    if (!TeslaVersionHandshake.EveryoneHasMod()) return;
                    if (LobbyPlayerCount() < (SpawnMinPlayers?.getFloat() ?? 4f)) return;
                    if (rnd.Next(1, 101) > SpawnRate.getSelection() * 10) return;
                    var candidates = PlayerControl.AllPlayerControls.ToArray().Where(IsCandidate).ToList();
                    if (candidates.Count == 0) return;
                    SendSet(candidates[rnd.Next(candidates.Count)].PlayerId);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[MuddyBoots] IntroEnd pick failed: {e}");
                }
            }
        }

        private static bool IsCandidate(PlayerControl p) {
            try {
                if (!UCPromotion.IsAlive(p) || p.Data.Role == null) return false;
                if (UCPromotion.HasAnyModifier(p)) return false;
                int who = WhoCanBe?.getSelection() ?? 2;
                if (who == 2) return true;
                var ri = RoleInfo.getRoleInfoForPlayer(p, false).FirstOrDefault();
                if (ri != null && ri.isNeutral) return false;
                if (who == 0 && p.Data.Role.IsImpostor) return false;
                return true;
            } catch { return false; }
        }

        // ---- The prints ----
        private const float StepDistance = 0.32f;   // one print per this many units walked
        private const float SideOffset = 0.07f;     // left/right foot

        private class Print {
            public GameObject Go;
            public SpriteRenderer Renderer;
            public float BornAt;
        }

        private static readonly List<Print> live = new();
        private static readonly Stack<Print> pool = new();
        private static Sprite sprite;
        private static Vector2 lastPos;
        private static bool hasLast;
        private static bool leftFoot;

        public static int LiveCount => live.Count;

        private static Sprite PrintSprite() {
            if (sprite != null) return sprite;
            sprite = Helpers.loadSpriteFromResources("TheOtherRoles.Resources.Footprint.png", 600f);
            return sprite;
        }

        private static void Lay(Vector2 pos, Vector2 dir) {
            var spr = PrintSprite();
            if (spr == null) return;
            Print p = pool.Count > 0 ? pool.Pop() : null;
            if (p == null || p.Go == null) {
                var go = new GameObject("UC_MudPrint") { layer = 8 };
                UnityEngine.Object.DontDestroyOnLoad(go);
                p = new Print { Go = go, Renderer = go.AddComponent<SpriteRenderer>() };
                p.Renderer.sprite = spr;
            }
            Vector2 side = new Vector2(-dir.y, dir.x) * (leftFoot ? SideOffset : -SideOffset);
            leftFoot = !leftFoot;
            var at = pos + side + new Vector2(0f, -0.28f);   // at the feet, not the body centre
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
            p.Go.transform.SetPositionAndRotation(new Vector3(at.x, at.y, at.y / 1000f + 0.0012f), Quaternion.Euler(0f, 0f, angle));
            p.Go.transform.localScale = new Vector3(1.0f, 1.3f, 1f);
            p.Renderer.color = MudColor;
            p.Go.SetActive(true);
            p.BornAt = Time.time;
            live.Add(p);
        }

        private static void FadeAndRecycle() {
            if (live.Count == 0) return;
            float now = Time.time, dur = Duration;
            for (int i = live.Count - 1; i >= 0; i--) {
                var p = live[i];
                if (p.Go == null) { live.RemoveAt(i); continue; }
                float age = (now - p.BornAt) / dur;
                if (age >= 1f) {
                    p.Go.SetActive(false);
                    live.RemoveAt(i);
                    pool.Push(p);
                    continue;
                }
                // full colour for the first half, then fade out
                float a = age < 0.5f ? 1f : 1f - (age - 0.5f) * 2f;
                var c = MudColor; c.a *= a;
                p.Renderer.color = c;
            }
        }

        private static bool CanLeavePrints(PlayerControl p) {
            if (p == null || p.Data == null || p.Data.IsDead || p.Data.Disconnected) return false;
            if (p.inVent || !p.Visible) return false;
            // TOR's Ninja turns invisible by colour only, Visible stays true: a trail would give him away
            if (Ninja.isInvisble && Ninja.ninja != null && Ninja.ninja.PlayerId == p.PlayerId) return false;
            if (MeetingHud.Instance != null || ExileController.Instance != null) return false;
            return true;
        }

        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
        static class TickPatch {
            public static void Postfix() {
                try {
                    // a meeting wipes the ground: no old trail is left when the ship is back
                    if (MeetingHud.Instance != null) ClearPrints();
                    FadeAndRecycle();
                    if (!active || carrier == null) return;
                    if (!CanLeavePrints(carrier)) { hasLast = false; return; }
                    Vector2 pos = carrier.transform.position;
                    if (!hasLast) { lastPos = pos; hasLast = true; return; }
                    Vector2 d = pos - lastPos;
                    float dist = d.magnitude;
                    if (dist > 3f) { lastPos = pos; return; }      // teleport, ladder, platform: no smear
                    if (dist < StepDistance) return;
                    Lay(pos, d / dist);
                    lastPos = pos;
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogWarning($"[MuddyBoots] tick failed: {e.Message}");
                    active = false;
                }
            }
        }

        // ---- Role identity: append (a modifier rides on top of the real role) ----
        [HarmonyPatch(typeof(RoleInfo), nameof(RoleInfo.getRoleInfoForPlayer))]
        static class RoleInfoPatch {
            public static void Postfix(PlayerControl p, [HarmonyArgument(1)] bool showModifier, ref List<RoleInfo> __result) {
                try {
                    if (!active || carrier == null || p == null || p != carrier || __result == null || !showModifier) return;
                    if (!__result.Contains(Info())) __result.Add(Info());
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[MuddyBoots] RoleInfo postfix failed: {e}");
                }
            }
        }

        // ---- Resets ----
        private static void FullReset() {
            carrier = null;
            active = false;
            hasLast = false;
            ClearPrints();
        }

        private static void ClearPrints() {
            if (live.Count == 0) return;
            foreach (var p in live) if (p.Go != null) { p.Go.SetActive(false); pool.Push(p); }
            live.Clear();
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            public static void Postfix() => UCResetGuard.Run("MuddyBoots", FullReset);
        }

        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        static class LobbyResetPatch {
            public static void Postfix() => UCResetGuard.Run("MuddyBoots", FullReset);
        }
    }
}
