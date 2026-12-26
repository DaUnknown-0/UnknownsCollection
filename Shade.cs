// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * The Shade (Impostor)
 *
 * A normal TOR Impostor is silently promoted to "The Shade" at game start (host-authoritative pick,
 * broadcast via RPC 205). When the Shade kills a player, the victim's body disappears (DeadBody is
 * hidden). If another player (not the Shade) walks within FindDistance of the kill location, the body
 * becomes visible and reportable again.
 *
 * Options live in the 1510-1512 block. See ID-Registry.md.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using UnityEngine;
using TheOtherRoles;
using TheOtherRoles.Utilities;
using static TheOtherRoles.TheOtherRoles;
using Types = TheOtherRoles.CustomOption.CustomOptionType;

namespace UnknownsCollection {
    public static class Shade {
        // ---- Theme ----
        public static readonly UnityEngine.Color Color = Palette.ImpostorRed;
        private static readonly Color DustTint = new Color(0.80f, 0.80f, 0.78f); // white-grey (CrewFx.SpawnPoof)

        // ---- Options (IDs 1510-1512) ----
        public static CustomOption SpawnRate;
        public static CustomOption SpawnMinPlayers;
        public static CustomOption FindDistance;

        // ---- Runtime state ----
        public static PlayerControl shade;
        public static bool active;

        // PlayerId -> kill position, for hidden bodies (host authoritative)
        private static readonly Dictionary<byte, Vector2> hiddenBodies = new();
        // PlayerId -> DeadBody reference, for showing/hiding
        private static readonly Dictionary<byte, DeadBody> hiddenBodyRefs = new();
        // PlayerId -> Time.time when body was revealed (for auto-report after 2s)
        private static readonly Dictionary<byte, float> revealedBodies = new();
        // PlayerId -> the fixed kill/body position (copied from hiddenBodies on reveal, since that
        // entry is removed) - the auto-report nearest-player search must use this, not the victim's
        // live ghost position.
        private static readonly Dictionary<byte, Vector2> revealedBodyPositions = new();

        // victimId -> faint self-only marker GameObject/parts over each still-hidden body (Shade only,
        // gated every tick like PoltergeistFx.TickAura - see TickBodyMarkers below).
        private static readonly Dictionary<byte, GameObject> bodyMarkers = new();
        private static readonly Dictionary<byte, SpriteRenderer[]> bodyMarkerParts = new();

        // CreateOptions() runs for every role on every client at plugin bootstrap (see
        // UnknownsCollectionPlugin), which is enough to trigger this static constructor and register the
        // marker tick/reset with UCFx before any round starts.
        static Shade() {
            UCFx.RegisterTick(TickBodyMarkers);
            UCFx.RegisterReset(ClearBodyMarkers);
        }

        // ---- Custom RPC subtypes: module byte 205 in the shared UC channel (UCRpc.CallId = 230) ----
        private const byte RpcId = 205;
        private const byte SubSetShade = 0;
        private const byte SubHideBody = 1;   // victimId, posX, posY
        private const byte SubRevealBody = 2; // victimId
        private const byte SubAutoReport = 3; // victimId, reporterId

        // ---- Role identity ----
        private static RoleInfo shadeInfo;
        public static RoleInfo ShadeInfo() => shadeInfo ??= new RoleInfo(
            "Shade", Color, "Your kills vanish; others can find them by proximity",
            "Your kills vanish; others can find them by proximity", RoleId.Impostor);

        private static System.Random rng = new();

        public static void CreateOptions() {
            try {
                SpawnRate = CustomOption.Create(1510, Types.Impostor, "Shade",
                    CustomOptionHolder.rates, null, true);
                SpawnMinPlayers = CustomOption.Create(1511, Types.Impostor, "Shade Minimum Players To Spawn",
                    6f, 4f, 15f, 1f, SpawnRate);
                FindDistance = CustomOption.Create(1512, Types.Impostor, "Shade Find Distance",
                    1.5f, 0.5f, 4f, 0.25f, SpawnRate);
                UnknownsCollectionPlugin.Logger?.LogInfo("[Shade] Options created.");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Shade] CreateOptions failed: {e}");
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
        public static bool IsLocalShade() =>
            UCFast.IsMe(shade);

        private static MessageWriter BeginRpc(byte subtype) {
            MessageWriter w = UCRpc.Begin(RpcId); // shared UC channel; RpcId is the module byte
            w.Write(subtype);
            return w;
        }

        public static void SendSetShade(byte id) {
            try {
                var w = BeginRpc(SubSetShade);
                w.Write(id);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySetShade(id);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Shade] SendSetShade failed: {e}"); }
        }

        private static void SendHideBody(byte victimId, Vector2 pos) {
            try {
                var w = BeginRpc(SubHideBody);
                w.Write(victimId);
                w.Write(pos.x);
                w.Write(pos.y);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplyHideBody(victimId, pos);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Shade] SendHideBody failed: {e}"); }
        }

        private static void SendRevealBody(byte victimId) {
            try {
                var w = BeginRpc(SubRevealBody);
                w.Write(victimId);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplyRevealBody(victimId);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Shade] SendRevealBody failed: {e}"); }
        }

        private static void ApplySetShade(byte id) {
            shade = Helpers.playerById(id);
            active = shade != null;
            if (active) UCPromotion.Claim(id);
            // Bodies hidden by the PREVIOUS shade must come back before the bookkeeping is dropped:
            // clearing the dictionaries alone leaves them permanently invisible and unreportable,
            // because the only code that re-enables a body is the reveal path, which needs exactly
            // the entries being cleared here. Matters on every handover and on a withdrawal (255).
            RevealAllHiddenBodies();
            hiddenBodies.Clear();
            hiddenBodyRefs.Clear();
            if (active) RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Shade] The Shade is {shade.Data?.PlayerName}.");
        }

        // Re-enables every body this role hid. Safe to call when nothing is hidden.
        private static void RevealAllHiddenBodies() {
            try {
                foreach (var kv in hiddenBodyRefs)
                    if (kv.Value != null) kv.Value.gameObject.SetActive(true);
                // Fallback for bodies whose DeadBody reference was never captured (or was replaced):
                // walk the live objects once and re-enable anything still on the hidden list.
                if (hiddenBodies.Count > 0) {
                    foreach (var db in GameObject.FindObjectsOfType<DeadBody>()) {
                        if (db == null || !hiddenBodies.ContainsKey(db.ParentId)) continue;
                        db.gameObject.SetActive(true);
                    }
                }
            } catch { }
        }

        private static void ApplyHideBody(byte victimId, Vector2 pos) {
            hiddenBodies[victimId] = pos;
            // Dark whoosh only for the Shade - for anyone else it would leak that a body just vanished.
            if (IsLocalShade() && !StreamPrivate.MuteSound) UCAssets.PlayShadeVanish();
            // Find the DeadBody object and disable it
            try {
                foreach (var db in GameObject.FindObjectsOfType<DeadBody>()) {
                    if (db != null && db.ParentId == victimId) {
                        db.gameObject.SetActive(false);
                        hiddenBodyRefs[victimId] = db;
                        break;
                    }
                }
            } catch { }
        }

        private static void SendAutoReport(byte victimId, byte reporterId) {
            try {
                var w = BeginRpc(SubAutoReport);
                w.Write(victimId);
                w.Write(reporterId);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplyAutoReport(victimId, reporterId);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Shade] SendAutoReport failed: {e}"); }
        }

        private static void ApplyAutoReport(byte victimId, byte reporterId) {
            // Only the reporter's OWN client issues the report command — CmdReportDeadBody is a client
            // command, so running it on every client fired the report (and started the meeting) N times.
            if (PlayerControl.LocalPlayer == null || PlayerControl.LocalPlayer.PlayerId != reporterId) return;
            var victim = Helpers.playerById(victimId);
            if (victim == null || victim.Data == null || !victim.Data.IsDead) return;   // revived in the meantime
            PlayerControl.LocalPlayer.CmdReportDeadBody(victim.Data);
        }

        /// <summary>Every client: this player lives again (Pelican.ForgetDeath). His body must neither be revealed nor
        /// reported any more.</summary>
        internal static void ForgetBody(byte victimId) {
            hiddenBodies.Remove(victimId);
            hiddenBodyRefs.Remove(victimId);
            revealedBodies.Remove(victimId);
            revealedBodyPositions.Remove(victimId);
        }

        private static void ApplyRevealBody(byte victimId) {
            // Keep the fixed kill position for the auto-report proximity search below - hiddenBodies
            // is about to lose the entry, and the victim's own GetTruePosition() is their ghost's
            // live position, not the body's.
            bool hadPos = hiddenBodies.TryGetValue(victimId, out var bodyPos);
            if (hadPos) revealedBodyPositions[victimId] = bodyPos;
            hiddenBodies.Remove(victimId);
            revealedBodies[victimId] = Time.time;
            try {
                if (hiddenBodyRefs.TryGetValue(victimId, out var db) && db != null) {
                    db.gameObject.SetActive(true);
                }
                hiddenBodyRefs.Remove(victimId);
            } catch { }
            // The find is already public (the body is now visible/reportable to everyone), so the thud
            // + dust poof are unconditional for all clients - no additional info-leak vs. the reveal itself.
            if (hadPos) {
                UCAssets.PlayShadeRevealAt(bodyPos);
                CrewFx.SpawnPoof(bodyPos, DustTint);
            }
        }

        public static void MarkFromDraft(byte playerId) => ApplySetShade(playerId);

        // RPC receiver, registered on the shared UC channel in TryPatch. UCRpc's dispatcher
        // already consumed the module byte, so this starts at the subtype byte - the wire
        // format behind the module byte is byte-for-byte what the old per-callId RPC used.
        private static void HandleModuleRpc(MessageReader reader) {
            try {
                byte subtype = reader.ReadByte();
                switch (subtype) {
                    case SubSetShade: { byte id = reader.ReadByte();
                        // Host-authoritative role assignment (host pick in IntroCutscene.OnDestroy / UCRoleDraft) - a
                    // forged one would let any client declare any player this role (AUDIT H-3).
                        if (UCRpc.RequireHost("Shade.SetShade")) ApplySetShade(id); break; }
                    // All three of these are broadcast by the HOST only (MurderPatch and HudUpdatePatch
                    // both return early unless AmHost), so the guard costs nothing and closes AUDIT H-4:
                    // a forged AutoReport runs CmdReportDeadBody in a chosen player's name (fabricated
                    // meetings), and a forged HideBody makes any corpse invisible and unreportable.
                    case SubHideBody: {
                        byte vid = reader.ReadByte();
                        float x = reader.ReadSingle();
                        float y = reader.ReadSingle();
                        if (UCRpc.RequireHost("Shade.HideBody")) ApplyHideBody(vid, new Vector2(x, y));
                        break;
                    }
                    case SubRevealBody: {
                        byte rvid = reader.ReadByte();
                        if (UCRpc.RequireHost("Shade.RevealBody")) ApplyRevealBody(rvid);
                        break;
                    }
                    case SubAutoReport: {
                        byte vid = reader.ReadByte();
                        byte rid = reader.ReadByte();
                        if (UCRpc.RequireHost("Shade.AutoReport")) ApplyAutoReport(vid, rid);
                        break;
                    }
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Shade] HandleRpc failed: {e}");
            }
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            public static void Postfix() => UCResetGuard.Run("Shade", ClearState);
        }

        private static void ClearState() {
            shade = null;
            active = false;
            hiddenBodies.Clear();
            hiddenBodyRefs.Clear();
            revealedBodies.Clear();
            revealedBodyPositions.Clear();
        }

        // The body lists are keyed by PlayerId, and PlayerIds are handed out per LOBBY - so joining a
        // vanilla host (or a host without this mod, where resetVariables never arrives) would let the
        // previous game's ids hide or reveal whoever happens to reuse them. hiddenBodyRefs would also
        // keep holding destroyed DeadBody objects across the lobby change. Same belt-and-suspenders
        // rule as the "resetVariables lobby leak" fix.
        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        static class GameJoinPatch {
            public static void Postfix() => UCResetGuard.Run("Shade", ClearState);
        }

        [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy))]
        static class IntroEndPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix() {
                try {
                    if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                    if (UCRoleDraft.DraftWillRun()) return;
                    if (SpawnRate == null || SpawnRate.getSelection() <= 0) return;
                    if (!TeslaVersionHandshake.EveryoneHasMod()) return;
                    if (LobbyPlayerCount() < (SpawnMinPlayers?.getFloat() ?? 6f)) return;

                    int chance = SpawnRate.getSelection() * 10;
                    if (rng.Next(1, 101) > chance) return;

                    var candidates = PlayerControl.AllPlayerControls.ToArray().Where(UCPromotion.IsPlainImpostor).ToList();
                    if (candidates.Count == 0) return;
                    SendSetShade(candidates[rng.Next(candidates.Count)].PlayerId);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Shade] IntroEnd pick failed: {e}");
                }
            }
        }

        // ---- On murder: hide the body (host broadcasts) ----
        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.MurderPlayer))]
        static class MurderPatch {
            public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target) {
                try {
                    if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                    if (!active || shade == null || target == null) return;
                    if (target.Data == null || !target.Data.IsDead) return; // blocked murder: no body to hide
                    if (__instance.PlayerId != shade.PlayerId) return; // only Shade's kills
                    if (!IsAlive(shade)) return;

                    // A Bait must stay findable so its own auto-report (which exposes the killer) still
                    // fires: don't hide a Bait's body — let TOR's Bait mechanic run on the visible body.
                    if (Bait.bait != null && Bait.bait.Any(x => x != null && x.PlayerId == target.PlayerId)) {
                        RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Shade] Victim {target.Data?.PlayerName} is a Bait — body left visible.");
                        return;
                    }

                    Vector2 pos = target.GetTruePosition();
                    SendHideBody(target.PlayerId, pos);
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Shade] Body of {target.Data?.PlayerName} hidden at {pos}.");
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Shade] MurderPatch failed: {e}");
                }
            }
        }

        // ---- Proximity check: reveal body if a non-Shade player walks near ----
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
        static class HudUpdatePatch {
            public static void Postfix() {
                try {
                    if (!UCFast.AmHost) return;
                    // Not tied to the Shade himself: when he left the game his victims stayed invisible and
                    // unreportable until the next meeting, with the crew walking over them.
                    if (hiddenBodies.Count == 0 && revealedBodies.Count == 0) return;
                    byte shadeId = shade.Exists() ? shade.PlayerId : byte.MaxValue;

                    // Reveal hidden bodies when a non-Shade player walks near
                    if (hiddenBodies.Count > 0) {
                        float findDist = FindDistance != null ? FindDistance.getFloat() : 1.5f;
                        List<byte> toReveal = null;
                        foreach (var pc in UCFast.Players) {
                            if (pc.Gone() || !IsAlive(pc)) continue;
                            if (pc.PlayerId == shadeId) continue;
                            Vector2 pcPos = pc.TruePos();
                            foreach (var kvp in hiddenBodies) {
                                if (Vector2.Distance(pcPos, kvp.Value) <= findDist && (toReveal == null || !toReveal.Contains(kvp.Key)))
                                    (toReveal ??= new List<byte>()).Add(kvp.Key);
                            }
                        }
                        if (toReveal != null) foreach (byte vid in toReveal) {
                            SendRevealBody(vid);
                            RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Shade] Body of player {vid} revealed by proximity.");
                        }
                    }

                    // Auto-report revealed bodies after 2 seconds
                    if (revealedBodies.Count > 0) {
                        List<KeyValuePair<byte, byte>> toReport = null;
                        foreach (var kvp in revealedBodies) {
                            if (Time.time - kvp.Value >= 2f) {
                                // Find nearest alive player to be the reporter, measured from the fixed
                                // body location - NOT the victim's ghost, which keeps moving after death.
                                if (!revealedBodyPositions.TryGetValue(kvp.Key, out var pos)) continue;
                                byte reporterId = byte.MaxValue;
                                float closest = float.MaxValue;
                                foreach (var pc in UCFast.Players) {
                                    if (pc.Gone() || !IsAlive(pc)) continue;
                                    if (pc.PlayerId == shadeId) continue; // the Shade never auto-reports its own kill
                                    float d = Vector2.Distance(pc.TruePos(), pos);
                                    if (d < closest) { closest = d; reporterId = pc.PlayerId; }
                                }
                                if (reporterId != byte.MaxValue)
                                    (toReport ??= new List<KeyValuePair<byte, byte>>()).Add(new KeyValuePair<byte, byte>(kvp.Key, reporterId));
                            }
                        }
                        if (toReport != null) foreach (var r in toReport) {
                            revealedBodies.Remove(r.Key);
                            revealedBodyPositions.Remove(r.Key);
                            SendAutoReport(r.Key, r.Value);
                        }
                    }
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Shade] HudUpdate failed: {e}");
                }
            }
        }

        // ====================================================================
        // Self-only tracker: faint pulsing markers over the Shade's own still-hidden bodies.
        // hiddenBodies is already replicated to every client via the RPC appliers above, but is only
        // ever rendered here - and only for the Shade - so a missing gate would leak every unfound body
        // location to anyone. Gated EVERY tick (mirrors PoltergeistFx.TickAura), not just on spawn.
        // ====================================================================
        private static void TickBodyMarkers() {
            try {
                bool show = IsLocalShade() && !UCFast.InMeeting;
                if (!show || hiddenBodies.Count == 0) {
                    if (bodyMarkers.Count > 0) ClearBodyMarkers();
                    return;
                }

                // Drop markers for bodies that were revealed/removed since the last tick.
                List<byte> stale = null;
                foreach (var id in bodyMarkers.Keys)
                    if (!hiddenBodies.ContainsKey(id)) (stale ??= new List<byte>()).Add(id);
                if (stale != null) foreach (var id in stale) RemoveBodyMarker(id);

                float now = Time.time;
                foreach (var kvp in hiddenBodies) {
                    if (!bodyMarkers.TryGetValue(kvp.Key, out var go) || go.Gone()) {
                        go = new GameObject("ShadeBodyMarker") { layer = 11 };
                        var parts = UCFx.MakeParts(go, 5, i => UCFx.Dot);
                        bodyMarkers[kvp.Key] = go;
                        bodyMarkerParts[kvp.Key] = parts;
                    }
                    go.SetWorldPos(new Vector3(kvp.Value.x, kvp.Value.y, -1.2f));
                    var sparts = bodyMarkerParts[kvp.Key];
                    for (int i = 0; i < sparts.Length; i++) {
                        float a = now * (0.6f + i * 0.10f) + i * 1.4f;
                        float r = 0.20f + 0.05f * Mathf.Sin(now * 1.4f + i);
                        sparts[i].SetLocalPos(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r * 0.6f + 0.05f, 0f));
                        sparts[i].SetLocalScale(Vector3.one * 0.10f);
                        float flicker = Mathf.Abs(Mathf.Sin(now * 3f + i * 2f));
                        sparts[i].SetTint(new Color(Color.r, Color.g, Color.b, 0.14f + 0.08f * flicker)); // faint on purpose
                    }
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Shade] body marker tick failed: {e.Message}");
            }
        }

        private static void RemoveBodyMarker(byte id) {
            if (bodyMarkers.TryGetValue(id, out var go) && go != null) UnityEngine.Object.Destroy(go);
            bodyMarkers.Remove(id);
            bodyMarkerParts.Remove(id);
        }

        private static void ClearBodyMarkers() {
            foreach (var go in bodyMarkers.Values) if (go != null) UnityEngine.Object.Destroy(go);
            bodyMarkers.Clear();
            bodyMarkerParts.Clear();
        }

        // ---- Meeting: delete hidden body objects ----
        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
        static class MeetingStartPatch {
            public static void Postfix() {
                if (!active) return;
                foreach (var kvp in hiddenBodyRefs) {
                    if (kvp.Value != null) UnityEngine.Object.Destroy(kvp.Value.gameObject);
                }
                hiddenBodyRefs.Clear();
                hiddenBodies.Clear();
                revealedBodies.Clear();
                revealedBodyPositions.Clear();
            }
        }

        // ---- Role identity ----
        [HarmonyPatch(typeof(RoleInfo), nameof(RoleInfo.getRoleInfoForPlayer))]
        static class RoleInfoPatch {
            public static void Postfix(PlayerControl p, ref List<RoleInfo> __result) {
                try {
                    if (!active || shade.Gone() || p.Gone() || !UCFast.Same(p, shade) || __result == null) return;
                    bool replaced = false;
                    for (int i = 0; i < __result.Count; i++) {
                        if (__result[i] != null && __result[i].roleId == RoleId.Impostor) {
                            __result[i] = ShadeInfo();
                            replaced = true;
                        }
                    }
                    if (!replaced) __result.Insert(0, ShadeInfo());
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Shade] RoleInfo postfix failed: {e}");
                }
            }
        }
    }
}
