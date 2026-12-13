// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * The Mistweaver (Impostor)
 *
 * Weaves a patch of FOG where he stands (button FOG, F). The fog is a round cloud everybody sees from
 * outside. Anyone who is not an Impostor and stands inside it has their vision cut down to a share of
 * normal (option), blending in and out over half a second. The fog lifts after its duration or when a
 * meeting is called. Unlike the lights sabotage it is LOCAL: a place on the map, not the whole ship,
 * and crewmates can simply walk out of it (or wait outside and watch who comes out).
 *
 *  - Order inside UCVision: the fog dampens AFTER the full-vision grants (Scout, Beacon, night vision)
 *    like the Blind hex, so a Beacon nearby does not cancel it; the Werewolf night still has the last word.
 *  - Bells of the Bellringer inside a fog patch are muffled (option "Fog Muffles Bells").
 *  - Owner-authored place message (Sub 1 [x][y]); every client builds the same cloud and checks only
 *    its OWN player against it (vision is a local matter), the host also uses it for the bells.
 *
 * Impostor tag over a plain Impostor. Options 2266-2272, RPC module 249 on channel 230 (Sub 0 set,
 * Sub 1 fog), draft sentinel 243.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using UnityEngine;
using TheOtherRoles;
using TheOtherRoles.Objects;
using TheOtherRoles.Utilities;
using static TheOtherRoles.TheOtherRoles;
using Types = TheOtherRoles.CustomOption.CustomOptionType;

namespace UnknownsCollection {
    public static class Mistweaver {
        public static readonly Color Color = Palette.ImpostorRed;
        // pale blue-grey fill; the puff texture brings its own darker rim
        private static readonly Color FogTint = new Color(0.80f, 0.83f, 0.90f, 1f);

        // ---- Options (IDs 2266-2272) ----
        public static CustomOption SpawnRate;
        public static CustomOption SpawnMinPlayers;
        public static CustomOption Cooldown;
        public static CustomOption Duration;
        public static CustomOption Radius;
        public static CustomOption VisionPercent;
        public static CustomOption MuffleBells;

        // ---- Runtime state ----
        public static PlayerControl mistweaver;
        public static bool active;

        internal class Fog {
            public Vector2 pos;
            public float radius, born, until;
            public GameObject obj;
            public SpriteRenderer[] puffs;
            public Vector2[] puffOffsets;
            public float[] puffPhase;
        }
        internal static readonly List<Fog> fogs = new List<Fog>();
        internal static int fogsWoven;

        private const byte RpcId = UnknownsCollectionPlugin.MistweaverRpcId;
        private const byte SubSet = 0;
        private const byte SubFog = 1;
        private const float BlendSeconds = 0.5f;

        private static RoleInfo info;
        public static RoleInfo MistweaverInfo() => info ??= new RoleInfo(
            "Mistweaver", Color, "Weave fog that blinds the crew inside it",
            "Your fog shrinks crew vision", RoleId.Impostor);

        private static readonly System.Random rnd = new System.Random();
        private static CustomButton fogButton;

        public static void CreateOptions() {
            try {
                SpawnRate = CustomOption.Create(2266, Types.Impostor, "Mistweaver", CustomOptionHolder.rates, null, true);
                SpawnMinPlayers = CustomOption.Create(2267, Types.Impostor, "Mistweaver Minimum Players To Spawn",
                    6f, 4f, 15f, 1f, SpawnRate);
                Cooldown = CustomOption.Create(2268, Types.Impostor, "Fog Cooldown", 25f, 10f, 60f, 2.5f, SpawnRate);
                Duration = CustomOption.Create(2269, Types.Impostor, "Fog Duration", 15f, 5f, 30f, 2.5f, SpawnRate);
                Radius = CustomOption.Create(2270, Types.Impostor, "Fog Radius", 2.5f, 1.5f, 4f, 0.25f, SpawnRate);
                VisionPercent = CustomOption.Create(2271, Types.Impostor, "Crew Vision In Fog (%)", 25f, 10f, 60f, 5f, SpawnRate);
                MuffleBells = CustomOption.Create(2272, Types.Impostor, "Fog Muffles Bells", true, SpawnRate);
                UnknownsCollectionPlugin.Logger?.LogInfo("[Mistweaver] Options created.");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Mistweaver] CreateOptions failed: {e}");
            }
        }

        public static void TryPatch(Harmony harmony) {
            UCRpc.Register(RpcId, HandleModuleRpc);
            UCFx.RegisterTick(Tick);
        }

        // ---- helpers ----
        private static bool AmHost() => AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;
        private static int LobbyPlayerCount() =>
            PlayerControl.AllPlayerControls.ToArray().Count(p => p != null && p.Data != null && !p.Data.Disconnected);
        private static bool InMeeting() => MeetingHud.Instance != null || ExileController.Instance != null;
        public static bool IsMistweaver(PlayerControl p) => active && mistweaver != null && p != null && p.PlayerId == mistweaver.PlayerId;
        private static bool IsLocalMistweaver() => IsMistweaver(PlayerControl.LocalPlayer);
        private static float VisionShare => Mathf.Clamp((VisionPercent?.getFloat() ?? 25f) / 100f, 0.05f, 1f);

        /// <summary>Is this point inside a live fog patch?</summary>
        public static bool InFog(Vector2 at) {
            if (fogs.Count == 0) return false;
            float now = Time.time;
            foreach (var f in fogs) if (now < f.until && Vector2.Distance(f.pos, at) <= f.radius) return true;
            return false;
        }

        /// <summary>Bellringer: is a bell at this point muffled by fog?</summary>
        public static bool MufflesAt(Vector2 at) => (MuffleBells?.getBool() ?? true) && InFog(at);

        // ---- Vision (called from UCVision, stage 2c) ----
        // Only the local player's own light is computed with this; the blend keeps the radius from
        // jumping when someone steps in or out.
        private static float blend;      // 0 = clear, 1 = fully in fog (local player)

        public static float VisionDamp(NetworkedPlayerInfo p) {
            if (blend <= 0f || p == null) return 1f;
            var lp = PlayerControl.LocalPlayer;
            if (lp == null || lp.PlayerId != p.PlayerId) return 1f;
            return Mathf.Lerp(1f, VisionShare, blend);
        }

        private static bool LocalShouldBeFogged() {
            var lp = PlayerControl.LocalPlayer;
            if (lp == null || lp.Data == null || lp.Data.IsDead) return false;
            if (lp.Data.Role != null && lp.Data.Role.IsImpostor) return false;
            return InFog(lp.GetTruePosition());
        }

        internal static float LocalBlend => blend;

        // ---- Set (host) ----
        public static void SendSet(byte id) {
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubSet);
                w.Write(id);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySet(id);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Mistweaver] SendSet failed: {e}"); }
        }

        private static void ApplySet(byte id) {
            ClearFogs();
            mistweaver = id == byte.MaxValue ? null : Helpers.playerById(id);
            active = mistweaver != null;
            if (!active) return;
            UCPromotion.Claim(id);
            UnknownsCollectionPlugin.Logger?.LogInfo($"[Mistweaver] The Mistweaver is {mistweaver.Data?.PlayerName}.");
        }

        public static void MarkFromDraft(byte playerId) => ApplySet(playerId);

        private static void HandleModuleRpc(MessageReader reader) {
            try {
                byte sub = reader.ReadByte();
                if (sub == SubSet) {
                    byte id = reader.ReadByte();
                    if (UCRpc.RequireHost("Mistweaver.Set")) ApplySet(id);
                } else if (sub == SubFog) {
                    float x = reader.ReadSingle(), y = reader.ReadSingle();
                    if (UCRpc.RequireOwnerOrHost(mistweaver, "Mistweaver.Fog")) ApplyFog(new Vector2(x, y));
                }
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Mistweaver] HandleRpc failed: {e}"); }
        }

        // ---- Pick (host, random path) ----
        [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy))]
        static class IntroEndPickPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix() {
                try {
                    if (!AmHost() || active) return;
                    if (UCRoleDraft.DraftWillRun()) return;
                    if (SpawnRate == null || SpawnRate.getSelection() <= 0) return;
                    if (!TeslaVersionHandshake.EveryoneHasMod()) return;
                    if (LobbyPlayerCount() < (SpawnMinPlayers?.getFloat() ?? 6f)) return;
                    if (rnd.Next(1, 101) > SpawnRate.getSelection() * 10) return;
                    var candidates = PlayerControl.AllPlayerControls.ToArray().Where(UCPromotion.IsPlainImpostor).ToList();
                    if (candidates.Count == 0) return;
                    SendSet(candidates[rnd.Next(candidates.Count)].PlayerId);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Mistweaver] IntroEnd pick failed: {e}");
                }
            }
        }

        // ---- Weave (Mistweaver -> everyone) ----
        internal static bool CanWeave() {
            var lp = PlayerControl.LocalPlayer;
            return lp != null && lp.Data != null && !lp.Data.IsDead && !InMeeting();
        }

        /// <summary>Weaves fog at the local player's feet (button and self test).</summary>
        internal static bool WeaveHere() {
            if (!IsLocalMistweaver() || !CanWeave()) return false;
            Vector2 at = PlayerControl.LocalPlayer.GetTruePosition();
            SendFog(at);
            return true;
        }

        internal static void SendFog(Vector2 at) {
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubFog);
                w.Write(at.x);
                w.Write(at.y);
                AmongUsClient.Instance.FinishRpcImmediately(w);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Mistweaver] fog send failed: {e}"); }
            ApplyFog(at);
        }

        private static void ApplyFog(Vector2 at) {
            if (!active || InMeeting()) return;
            float r = Radius?.getFloat() ?? 2.5f;
            float dur = Duration?.getFloat() ?? 15f;
            var f = new Fog { pos = at, radius = r, born = Time.time, until = Time.time + dur };
            BuildFogObject(f);
            fogs.Add(f);
            fogsWoven++;
            UnknownsCollectionPlugin.Logger?.LogInfo($"[Mistweaver] fog at ({at.x:0.0}, {at.y:0.0}), radius {r:0.##}, {dur:0.#} s.");
        }

        // ---- per-frame (UCFx tick) ----
        private static void Tick() {
            float dt = Time.deltaTime;
            float target = LocalShouldBeFogged() ? 1f : 0f;
            blend = Mathf.MoveTowards(blend, target, dt / BlendSeconds);
            if (fogs.Count == 0) return;
            if (MeetingHud.Instance != null) { ClearFogs(); return; }   // a meeting lifts the fog
            float now = Time.time;
            for (int i = fogs.Count - 1; i >= 0; i--) {
                var f = fogs[i];
                if (now >= f.until) {
                    if (f.obj != null) UnityEngine.Object.Destroy(f.obj);
                    fogs.RemoveAt(i);
                    continue;
                }
                AnimateFog(f, now);
            }
        }

        // ---- Visuals: a ring of slowly drifting soft puffs ----
        private static Sprite puff, iconSprite;
        private static Sprite Puff => puff ??= BuildPuff(128);
        internal static Sprite IconSprite => iconSprite ??= BuildIcon(128);
        private const int PuffCount = 11;

        private static void BuildFogObject(Fog f) {
            try {
                var go = new GameObject("UCMistFog") { layer = 11 };
                // in front of the players (their z is y/1000), behind the HUD
                go.transform.position = new Vector3(f.pos.x, f.pos.y, -0.9f);
                f.obj = go;
                f.puffs = new SpriteRenderer[PuffCount];
                f.puffOffsets = new Vector2[PuffCount];
                f.puffPhase = new float[PuffCount];
                var r = new System.Random((int)(f.pos.x * 97f) ^ (int)(f.pos.y * 131f) ^ fogsWoven);
                for (int i = 0; i < PuffCount; i++) {
                    var child = new GameObject($"puff{i}") { layer = 11 };
                    child.transform.SetParent(go.transform, false);
                    var sr = child.AddComponent<SpriteRenderer>();
                    sr.sprite = Puff;
                    sr.color = new Color(FogTint.r, FogTint.g, FogTint.b, 0f);
                    f.puffs[i] = sr;
                    // centre puff plus two rings, kept inside the radius so the cloud edge matches the effect edge
                    float ang = (float)(r.NextDouble() * Math.PI * 2);
                    float dist = i == 0 ? 0f : (i < 5 ? 0.35f : 0.68f) * f.radius;
                    f.puffOffsets[i] = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * dist;
                    f.puffPhase[i] = (float)(r.NextDouble() * 10.0);
                    float size = (i == 0 ? 1.5f : (i < 5 ? 1.15f : 0.85f)) * f.radius;
                    child.transform.localScale = Vector3.one * size;
                    child.transform.localPosition = new Vector3(f.puffOffsets[i].x, f.puffOffsets[i].y, -0.001f * i);
                }
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Mistweaver] fog object failed: {e}"); }
        }

        private static void AnimateFog(Fog f, float now) {
            if (f.obj == null || f.puffs == null) return;
            float age = now - f.born, left = f.until - now;
            float fade = Mathf.Clamp01(age / 0.8f) * Mathf.Clamp01(left / 1.5f);
            for (int i = 0; i < f.puffs.Length; i++) {
                var sr = f.puffs[i];
                if (sr == null) continue;
                float ph = f.puffPhase[i];
                var drift = new Vector2(Mathf.Sin(now * 0.35f + ph), Mathf.Cos(now * 0.29f + ph * 1.3f)) * 0.18f * f.radius;
                sr.transform.localPosition = new Vector3(f.puffOffsets[i].x + drift.x, f.puffOffsets[i].y + drift.y, -0.001f * i);
                sr.transform.localRotation = Quaternion.Euler(0f, 0f, now * (i % 2 == 0 ? 6f : -5f) + ph * 30f);
                float a = (i < 5 ? 0.5f : 0.75f) * fade;   // overlapping inner puffs add up, the outer ones draw the edge
                sr.color = new Color(FogTint.r, FogTint.g, FogTint.b, a);
            }
        }

        // a cartoon cloud puff (1 unit wide): a lumpy outline with a darker rim and a pale, slightly
        // mottled fill. The first version was a soft radial blob; on the ship floors it read as a
        // shadow, not as fog (test p11_rollen2), so the cloud now has an edge like the game's art.
        private static Sprite BuildPuff(int n) {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var rr = new System.Random(4711);
            var grid = new float[9, 9];
            for (int i = 0; i < 9; i++) for (int j = 0; j < 9; j++) grid[i, j] = (float)rr.NextDouble();
            float c = (n - 1) / 2f;
            var rim = new Color(0.42f, 0.45f, 0.55f, 0.85f);
            for (int x = 0; x < n; x++)
                for (int y = 0; y < n; y++) {
                    float dx = x - c, dy = y - c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / c;
                    float ang = Mathf.Atan2(dy, dx);
                    // lumpy boundary: a few bulges around the circle
                    float edge = 0.86f + 0.07f * Mathf.Sin(ang * 5f + 0.7f) + 0.04f * Mathf.Sin(ang * 9f + 2.1f);
                    Color col = new Color(1f, 1f, 1f, 0f);
                    if (d < edge) {
                        float gx = x / (float)n * 8f, gy = y / (float)n * 8f;
                        int ix = Mathf.Min((int)gx, 7), iy = Mathf.Min((int)gy, 7);
                        float fx = gx - ix, fy = gy - iy;
                        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
                        float noise = Mathf.Lerp(Mathf.Lerp(grid[ix, iy], grid[ix + 1, iy], fx),
                                                 Mathf.Lerp(grid[ix, iy + 1], grid[ix + 1, iy + 1], fx), fy);
                        float light = 0.9f + 0.1f * (dy / c) + 0.08f * (noise - 0.5f);   // a little brighter on top
                        col = new Color(light, light, light, 0.62f + 0.1f * noise);
                        float band = edge - d;
                        if (band < 0.07f) col = Color.Lerp(rim, col, Mathf.Clamp01((band - 0.035f) / 0.035f));
                        if (band < 0.012f) col.a *= band / 0.012f;   // antialiased outer edge
                    }
                    tex.SetPixel(x, y, col);
                }
            tex.Apply();
            tex.hideFlags |= HideFlags.HideAndDontSave;
            var s = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
            s.hideFlags |= HideFlags.HideAndDontSave;
            return s;
        }

        // button icon: three grey-blue cloud lobes over a dark disc, a faint red eye glinting through
        private static Sprite BuildIcon(int n) {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            (float x, float y, float r)[] lobes = { (-0.17f, -0.05f, 0.17f), (0.02f, 0.05f, 0.22f), (0.2f, -0.06f, 0.16f), (0f, -0.13f, 0.2f) };
            for (int x = 0; x < n; x++)
                for (int y = 0; y < n; y++) {
                    float u = (x + 0.5f) / n - 0.5f, v = (y + 0.5f) / n - 0.5f;
                    Color col = new Color(0, 0, 0, 0);
                    float d = Mathf.Sqrt(u * u + v * v);
                    if (d < 0.48f) col = new Color(0.10f, 0.09f, 0.12f, 0.85f * Mathf.Clamp01((0.48f - d) * 40f));
                    // red eyes behind the cloud
                    float e1 = Mathf.Sqrt((u + 0.08f) * (u + 0.08f) + (v - 0.02f) * (v - 0.02f) * 4f);
                    float e2 = Mathf.Sqrt((u - 0.08f) * (u - 0.08f) + (v - 0.02f) * (v - 0.02f) * 4f);
                    if (e1 < 0.035f || e2 < 0.035f) col = new Color(1f, 0.2f, 0.18f, 1f);
                    float best = 9f;
                    foreach (var l in lobes) best = Mathf.Min(best, Mathf.Sqrt((u - l.x) * (u - l.x) + (v - l.y) * (v - l.y)) - l.r);
                    if (best < 0f && v > -0.27f) {
                        float shade = Mathf.Clamp01(0.75f + v * 0.9f);
                        var cloud = new Color(0.62f * shade + 0.2f, 0.67f * shade + 0.2f, 0.74f * shade + 0.2f, 1f);
                        if (best > -0.018f) cloud = new Color(0.25f, 0.27f, 0.33f, 1f);
                        // the eyes glow through the cloud a little
                        float glow = (e1 < 0.05f || e2 < 0.05f) ? 0.35f : 0f;
                        col = Color.Lerp(cloud, new Color(1f, 0.25f, 0.2f, 1f), glow);
                    }
                    tex.SetPixel(x, y, col);
                }
            tex.Apply();
            tex.hideFlags |= HideFlags.HideAndDontSave;
            var s = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 115f);
            s.hideFlags |= HideFlags.HideAndDontSave;
            return s;
        }

        // ---- Button ----
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Start))]
        static class HudStartPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix(HudManager __instance) {
                try {
                    fogButton = new CustomButton(
                        () => { if (WeaveHere()) fogButton.Timer = fogButton.MaxTimer; },
                        () => IsLocalMistweaver() && PlayerControl.LocalPlayer.Data != null && !PlayerControl.LocalPlayer.Data.IsDead,
                        () => PlayerControl.LocalPlayer.CanMove && CanWeave(),
                        () => { fogButton.Timer = fogButton.MaxTimer; },
                        IconSprite,
                        CustomButton.ButtonPositions.upperRowLeft,
                        __instance, KeyCode.F, false, UCLocalization.Tr("uc.ui.mistweaver.button"));
                    fogButton.MaxTimer = Cooldown?.getFloat() ?? 25f;
                    fogButton.Timer = 10f;
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Mistweaver] Button creation failed: {e}");
                }
            }
        }

        // ---- Role identity (display only) ----
        [HarmonyPatch(typeof(RoleInfo), nameof(RoleInfo.getRoleInfoForPlayer))]
        static class RoleInfoPatch {
            public static void Postfix(PlayerControl p, ref List<RoleInfo> __result) {
                try {
                    if (!IsMistweaver(p) || __result == null) return;
                    bool replaced = false;
                    for (int i = 0; i < __result.Count; i++)
                        if (__result[i] != null && __result[i].roleId == RoleId.Impostor) { __result[i] = MistweaverInfo(); replaced = true; }
                    if (!replaced) __result.Insert(0, MistweaverInfo());
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Mistweaver] RoleInfo postfix failed: {e}");
                }
            }
        }

        // ---- Resets ----
        internal static void ClearFogs() {
            foreach (var f in fogs) if (f.obj != null) UnityEngine.Object.Destroy(f.obj);
            fogs.Clear();
        }

        private static void FullReset() {
            ClearFogs();
            mistweaver = null;
            active = false;
            blend = 0f;
            fogsWoven = 0;
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            public static void Postfix() => UCResetGuard.Run("Mistweaver", FullReset);
        }

        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        static class LobbyResetPatch {
            public static void Postfix() => UCResetGuard.Run("Mistweaver", FullReset);
        }
    }
}
