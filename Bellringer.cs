// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * The Bellringer (Crewmate)
 *
 * Hangs up to N small bells around the ship (button BELL, F). The bells are visible only to the
 * Bellringer. When anyone is KILLED within range of a bell, that bell rings and breaks: everyone (or
 * only the Bellringer, option) hears a chime, reads "The bell in <room> rang!" and gets an arrow to
 * the bell for a few seconds. The bell says WHERE, never WHO.
 *
 *  - Host-authoritative ring: only the host checks kills against the bells (MurderPlayer postfix) and
 *    sends Sub 2; every client applies the same ring, so the "which bell broke" state never drifts.
 *  - Bells outlive their ringer: a dead Bellringer's bells still ring.
 *  - Bodies that vanish (Shade), get cleaned (Janitor/Cleaner/Vulture) or are faked (Faker): the ring
 *    happens at the moment of the kill, so a vanished body still gives its place away; a fake body is
 *    no kill and rings nothing.
 *  - Mistweaver fog: a bell inside a fog patch is MUFFLED (option 2272): it still breaks, but only the
 *    Bellringer hears it, quietly, and nobody gets the arrow.
 *  - Only real kills ring (MurderPlayer with a dead victim, not suicides): exiles, Tesla discharges
 *    via exile and disconnects do not.
 *
 * Crew tag over a plain Crewmate (keeps his tasks). Options 2260-2265, RPC module 248 on channel 230
 * (Sub 0 set, Sub 1 place, Sub 2 ring), draft sentinel 242.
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
    public static class Bellringer {
        // Bell bronze: a warm brass yellow, apart from the gold of the King and the amber of the Beacon.
        public static readonly UnityEngine.Color Color = new Color(0.85f, 0.66f, 0.25f);

        // ---- Options (IDs 2260-2265) ----
        public static CustomOption SpawnRate;
        public static CustomOption SpawnMinPlayers;
        public static CustomOption BellCount;
        public static CustomOption BellRange;
        public static CustomOption ArrowSeconds;
        public static CustomOption Hearers;        // 0 Everyone, 1 Bellringer Only

        // ---- Runtime state ----
        public static PlayerControl bellringer;
        public static bool active;

        internal class Bell {
            public int id;
            public Vector2 pos;
            public bool rung;
            public GameObject obj;
        }
        internal static readonly List<Bell> bells = new List<Bell>();
        internal static int placedCount;
        internal static int ringCount;
        internal static bool lastRingMuffled;
        internal static int loudRings, muffledRings;
        internal static string lastNotice = "";

        private const byte RpcId = UnknownsCollectionPlugin.BellringerRpcId;
        private const byte SubSet = 0;
        private const byte SubPlace = 1;
        private const byte SubRing = 2;
        private const float MinBellSpacing = 1.5f;
        private const float PlaceCooldown = 10f;

        private static RoleInfo info;
        public static RoleInfo BellringerInfo() => info ??= new RoleInfo(
            "Bellringer", Color, "Hang bells: a kill near one rings it for everyone",
            "Kills near your bells ring out", RoleId.Crewmate);

        private static readonly System.Random rnd = new System.Random();
        private static CustomButton bellButton;

        public static void CreateOptions() {
            try {
                SpawnRate = CustomOption.Create(2260, Types.Crewmate, "Bellringer", CustomOptionHolder.rates, null, true);
                SpawnMinPlayers = CustomOption.Create(2261, Types.Crewmate, "Bellringer Minimum Players To Spawn",
                    6f, 4f, 15f, 1f, SpawnRate);
                BellCount = CustomOption.Create(2262, Types.Crewmate, "Number Of Bells", 3f, 1f, 5f, 1f, SpawnRate);
                BellRange = CustomOption.Create(2263, Types.Crewmate, "Bell Range", 3f, 1.5f, 5f, 0.5f, SpawnRate);
                ArrowSeconds = CustomOption.Create(2264, Types.Crewmate, "Bell Arrow Duration", 5f, 2f, 10f, 1f, SpawnRate);
                Hearers = CustomOption.Create(2265, Types.Crewmate, "Who Hears The Bell",
                    new[] { "Everyone", "Bellringer Only" }, SpawnRate);
                UnknownsCollectionPlugin.Logger?.LogInfo("[Bellringer] Options created.");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] CreateOptions failed: {e}");
            }
        }

        public static void TryPatch(Harmony harmony) {
            UCRpc.Register(RpcId, HandleModuleRpc);
            UCFx.RegisterTick(Tick);
        }

        // ---- helpers ----
        private static bool AmHost() => UCFast.AmHost;
        private static int LobbyPlayerCount() =>
            PlayerControl.AllPlayerControls.ToArray().Count(p => p != null && p.Data != null && !p.Data.Disconnected);
        private static bool InMeeting() => UCFast.InMeeting;
        public static bool IsBellringer(PlayerControl p) => active && bellringer.Exists() && p.Exists() && p.PlayerId == bellringer.PlayerId;
        private static bool IsLocalBellringer() => IsBellringer(UCFast.Me);
        public static int MaxBells => Mathf.Clamp(Mathf.RoundToInt(BellCount?.getFloat() ?? 3f), 1, 5);
        public static int BellsLeft => Mathf.Max(0, MaxBells - placedCount);
        private static float Range => BellRange?.getFloat() ?? 3f;
        private static bool EveryoneHears => (Hearers?.getSelection() ?? 0) == 0;
        internal static int ActiveBells => bells.Count(b => !b.rung);

        // ---- Set (host) ----
        public static void SendSet(byte id) {
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubSet);
                w.Write(id);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySet(id);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] SendSet failed: {e}"); }
        }

        private static void ApplySet(byte id) {
            ClearBells();
            placedCount = 0;
            bellringer = id == byte.MaxValue ? null : Helpers.playerById(id);
            active = bellringer != null;
            if (!active) return;
            UCPromotion.Claim(id);
            RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Bellringer] The Bellringer is {bellringer.Data?.PlayerName}.");
        }

        public static void MarkFromDraft(byte playerId) => ApplySet(playerId);

        private static void HandleModuleRpc(MessageReader reader) {
            try {
                byte sub = reader.ReadByte();
                if (sub == SubSet) {
                    byte id = reader.ReadByte();
                    if (UCRpc.RequireHost("Bellringer.Set")) ApplySet(id);
                } else if (sub == SubPlace) {
                    float x = reader.ReadSingle(), y = reader.ReadSingle();
                    if (UCRpc.RequireOwnerOrHost(bellringer, "Bellringer.Place")) ApplyPlace(new Vector2(x, y));
                } else if (sub == SubRing) {
                    int id = reader.ReadByte();
                    bool muffled = reader.ReadBoolean();
                    if (UCRpc.RequireHost("Bellringer.Ring")) ApplyRing(id, muffled);
                }
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] HandleRpc failed: {e}"); }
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
                    var candidates = PlayerControl.AllPlayerControls.ToArray().Where(UCPromotion.IsPlainCrewmate).ToList();
                    if (candidates.Count == 0) return;
                    SendSet(candidates[rnd.Next(candidates.Count)].PlayerId);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] IntroEnd pick failed: {e}");
                }
            }
        }

        // ---- Place (Bellringer -> everyone) ----
        internal static bool CanPlaceHere() {
            var lp = UCFast.Me;
            if (lp.Gone() || lp.Info().Gone() || lp.Info().IsDead || InMeeting()) return false;
            if (BellsLeft <= 0) return false;
            Vector2 at = lp.TruePos();
            foreach (var b in bells) if (!b.rung && Vector2.Distance(b.pos, at) < MinBellSpacing) return false;
            return true;
        }

        /// <summary>Hangs a bell at the local player's feet (the button and the self test both use this).</summary>
        internal static bool PlaceHere() {
            if (!IsLocalBellringer() || !CanPlaceHere()) return false;
            Vector2 at = PlayerControl.LocalPlayer.GetTruePosition();
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubPlace);
                w.Write(at.x);
                w.Write(at.y);
                AmongUsClient.Instance.FinishRpcImmediately(w);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] place send failed: {e}"); }
            ApplyPlace(at);
            return true;
        }

        private static void ApplyPlace(Vector2 at) {
            if (!active || placedCount >= MaxBells) return;
            var bell = new Bell { id = placedCount, pos = at };
            placedCount++;
            bells.Add(bell);
            if (IsLocalBellringer()) {
                bell.obj = MakeBellObject(at);
                PlayChime(0.45f, 1.25f);
            }
            RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Bellringer] bell {bell.id} hung at ({at.x:0.0}, {at.y:0.0}) in {RoomName(at)}.");
        }

        // ---- Ring (host decides on every kill) ----
        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.MurderPlayer))]
        static class MurderPatch {
            public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target) {
                try {
                    if (!AmHost() || !active || bells.Count == 0 || target == null) return;
                    if (target.Data == null || !target.Data.IsDead) return;              // blocked murder: nobody died
                    if (__instance == null || __instance.PlayerId == target.PlayerId) return;   // suicide is no kill
                    Vector2 at = target.GetTruePosition();
                    float range = Range;
                    foreach (var b in bells) {
                        if (b.rung || Vector2.Distance(b.pos, at) > range) continue;
                        bool muffled = Mistweaver.MufflesAt(b.pos);
                        SendRing(b.id, muffled);
                    }
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] kill check failed: {e}");
                }
            }
        }

        private static void SendRing(int id, bool muffled) {
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubRing);
                w.Write((byte)id);
                w.Write(muffled);
                AmongUsClient.Instance.FinishRpcImmediately(w);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] ring send failed: {e}"); }
            ApplyRing(id, muffled);
        }

        private static Arrow arrow;
        private static Vector2 arrowTarget;
        private static float arrowUntil;
        private static float noticeUntil;

        private static void ApplyRing(int id, bool muffled) {
            var b = bells.FirstOrDefault(x => x.id == id);
            if (b == null || b.rung) return;
            b.rung = true;
            ringCount++;
            lastRingMuffled = muffled;
            if (muffled) muffledRings++; else loudRings++;
            if (b.obj != null) BellBreakFx(b);
            string room = RoomName(b.pos);
            RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Bellringer] bell {id} in {room} rang{(muffled ? " (muffled by fog)" : "")}.");

            bool mine = IsLocalBellringer();
            bool hears = mine || (!muffled && EveryoneHears);
            if (!hears) return;
            if (muffled) {
                PlayChime(0.35f, 0.7f);
                ShowNotice(string.Format(UCLocalization.Tr("uc.ui.bellringer.muffled"), room), 4f);
                return;
            }
            PlayChime(0.9f, 1f);
            ShowNotice(string.Format(UCLocalization.Tr("uc.ui.bellringer.rang"), room), Mathf.Max(3f, ArrowSeconds?.getFloat() ?? 5f));
            try {
                if (arrow == null || arrow.arrow == null) arrow = new Arrow(Color);
                arrow.arrow.SetActive(true);
                arrowTarget = b.pos;
                arrowUntil = Time.time + (ArrowSeconds?.getFloat() ?? 5f);
                arrow.Update(arrowTarget);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[Bellringer] arrow failed: {e.Message}"); }
        }

        internal static bool ArrowVisible => arrow != null && arrow.arrow != null && arrow.arrow.activeSelf;

        // ---- per-frame (UCFx tick) ----
        private static void Tick() {
            if (arrow != null && arrow.arrow.Exists() && arrow.arrow.IsOn()) {
                if (Time.time > arrowUntil || InMeeting()) arrow.arrow.Show(false);
                else arrow.Update(arrowTarget);
            }
            if (notice.Exists() && notice.IsOn()) {
                float left = noticeUntil - Time.time;
                if (left <= 0f || UCFast.MeetingUp) notice.Show(false);
                else { var c = notice.color; c.a = Mathf.Clamp01(left / 0.6f); notice.color = c; }
            }
            if (bells.Count > 0) {
                bool show = IsLocalBellringer() && !InMeeting();
                float t = Time.time;
                foreach (var b in bells) {
                    if (b.obj.Gone()) continue;
                    if (b.obj.IsOn() != show) b.obj.Show(show);
                    if (!show || b.rung) continue;
                    // a slow swing so the bell reads as hanging, not as a sticker on the floor
                    b.obj.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * 1.7f + b.id) * 8f);
                }
            }
        }

        // ---- HUD notice: one line under the room tracker ----
        private static TMPro.TextMeshPro notice;

        internal static void ShowNotice(string text, float seconds) {
            lastNotice = text ?? "";
            try {
                var hud = FastDestroyableSingleton<HudManager>.Instance;
                if (hud == null) return;
                if (notice == null) {
                    var src = hud.roomTracker != null ? hud.roomTracker.text : null;
                    if (src == null) return;
                    // a clone of a live HUD label brings the game's font and material (see Surveyor)
                    notice = UnityEngine.Object.Instantiate(src, hud.transform);
                    notice.gameObject.name = "UCBellNotice";
                    StreamPrivate.Hide(notice.gameObject);
                    var tracker = notice.GetComponent<RoomTracker>();
                    if (tracker != null) UnityEngine.Object.DestroyImmediate(tracker);
                    var ap = notice.GetComponent<AspectPosition>();
                    if (ap != null) UnityEngine.Object.DestroyImmediate(ap);
                    notice.transform.localPosition = new Vector3(0f, -1.15f, -10f);   // above the room name; higher up it ran into the task list
                    notice.transform.localScale = Vector3.one;
                    notice.fontSize = 2.6f;
                    notice.fontSizeMin = 2.6f; notice.fontSizeMax = 2.6f;
                    notice.enableAutoSizing = false;
                    notice.rectTransform.sizeDelta = new Vector2(14f, 1f);
                    notice.enableVertexGradient = false;
                    notice.alignment = TMPro.TextAlignmentOptions.Center;
                    notice.enableWordWrapping = false;
                    notice.outlineWidth = 0.22f;
                    notice.outlineColor = new Color32(0, 0, 0, 255);
                }
                notice.text = text;
                notice.color = Color;
                notice.gameObject.SetActive(true);
                noticeUntil = Time.time + seconds;
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[Bellringer] notice failed: {e.Message}"); }
        }

        // ---- Rooms (same rule as the Surveyor: smallest AllRooms area that holds the point) ----
        internal static string RoomName(Vector2 pos) {
            try {
                var ship = ShipStatus.Instance;
                if (ship == null || ship.AllRooms == null) return UCLocalization.Tr("uc.ui.bellringer.hallway");
                PlainShipRoom best = null;
                float bestArea = float.MaxValue;
                foreach (var room in ship.AllRooms) {
                    if (room == null || room.roomArea == null || room.RoomId == SystemTypes.Hallway) continue;
                    if (!room.roomArea.OverlapPoint(pos)) continue;
                    var size = room.roomArea.bounds.size;
                    float area = size.x * size.y;
                    if (area < bestArea) { bestArea = area; best = room; }
                }
                if (best == null) return UCLocalization.Tr("uc.ui.bellringer.hallway");
                return FastDestroyableSingleton<TranslationController>.Instance.GetString(best.RoomId);
            } catch { return "?"; }
        }

        // ---- Visuals ----
        private static Sprite bellSprite, iconSprite;

        internal static Sprite IconSprite => iconSprite ??= BuildBell(128, 115f, true);
        private static Sprite BellSprite => bellSprite ??= BuildBell(64, 150f, false);

        private static GameObject MakeBellObject(Vector2 at) {
            var go = new GameObject("UCBell") { layer = 11 };
            StreamPrivate.Hide(go);
            // hanging point a little above the feet, drawn behind players standing in front of it
            go.transform.position = new Vector3(at.x, at.y + 0.35f, (at.y + 0.35f) / 1000f + 0.002f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = BellSprite;
            go.SetActive(IsLocalBellringer());
            return go;
        }

        private static void BellBreakFx(Bell b) {
            try {
                var sr = b.obj.GetComponent<SpriteRenderer>();
                if (sr != null) sr.color = new Color(0.45f, 0.42f, 0.38f, 0.75f);   // a dull, cracked bell stays as a reminder
                b.obj.transform.localRotation = Quaternion.Euler(0f, 0f, 24f);
            } catch { }
        }

        // A bronze bell with a dark mouth, a crown loop and a clapper. icon = with a soft dark disc behind
        // it, like the other UC buttons.
        private static Sprite BuildBell(int n, float ppu, bool icon) {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var clear = new Color(0f, 0f, 0f, 0f);
            for (int x = 0; x < n; x++)
                for (int y = 0; y < n; y++) {
                    float u = (x + 0.5f) / n - 0.5f;    // -0.5..0.5
                    float v = (y + 0.5f) / n;           // 0 bottom .. 1 top
                    Color c = clear;
                    if (icon) {
                        float d = Mathf.Sqrt(u * u + (v - 0.5f) * (v - 0.5f));
                        if (d < 0.48f) c = new Color(0.12f, 0.10f, 0.08f, 0.85f * Mathf.Clamp01((0.48f - d) * 40f));
                    }
                    // body: from the lip (v 0.18) to the shoulder (v 0.78), flaring towards the lip
                    float top = 0.78f, lip = 0.18f;
                    if (v >= lip && v <= top) {
                        float k = (top - v) / (top - lip);           // 0 at the shoulder, 1 at the lip
                        float half = 0.12f + 0.08f * k + 0.17f * k * k * k;
                        if (Mathf.Abs(u) <= half) {
                            float shade = 0.55f + 0.45f * Mathf.Cos(Mathf.Clamp(u / half, -1f, 1f) * 1.3f + 0.35f);
                            c = new Color(0.93f * shade + 0.05f, 0.70f * shade + 0.03f, 0.26f * shade, 1f);
                            if (Mathf.Abs(u) > half - 0.022f) c = new Color(0.38f, 0.24f, 0.08f, 1f);        // outline
                            if (v < lip + 0.05f) c = new Color(0.62f, 0.42f, 0.13f, 1f);                     // lip band
                            if (v < lip + 0.018f || (v < lip + 0.05f && Mathf.Abs(u) > half - 0.022f)) c = new Color(0.38f, 0.24f, 0.08f, 1f);
                            if (v > top - 0.12f && v < top - 0.09f) c = new Color(0.62f, 0.42f, 0.13f, 1f);  // shoulder band
                        }
                    }
                    // shoulder cap
                    float cap = Mathf.Sqrt(u * u + (v - top) * (v - top) * 1.6f);
                    if (v > top && cap < 0.13f) c = cap > 0.11f ? new Color(0.38f, 0.24f, 0.08f, 1f) : new Color(0.95f, 0.76f, 0.32f, 1f);
                    // crown loop
                    float ring = Mathf.Abs(Mathf.Sqrt(u * u + (v - 0.9f) * (v - 0.9f)) - 0.045f);
                    if (ring < 0.016f && v > 0.86f) c = new Color(0.38f, 0.24f, 0.08f, 1f);
                    // clapper below the lip
                    float cl = Mathf.Sqrt(u * u + (v - 0.13f) * (v - 0.13f));
                    if (cl < 0.055f) c = cl > 0.04f ? new Color(0.25f, 0.16f, 0.06f, 1f) : new Color(0.55f, 0.40f, 0.16f, 1f);
                    // highlight streak
                    if (v > 0.32f && v < 0.68f && u > -0.13f && u < -0.09f && c.a > 0.99f && c.r > 0.5f) c = Rgba.Lerp(c, Rgba.white, 0.45f);
                    tex.SetPixel(x, y, c);
                }
            tex.Apply(false, true);
            tex.hideFlags |= HideFlags.HideAndDontSave;
            var s = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), ppu);
            s.hideFlags |= HideFlags.HideAndDontSave;
            return s;
        }

        // ---- Sound: a synthesized bell strike (inharmonic partials, long decay) ----
        private static AudioClip chime;

        private static void PlayChime(float volume, float pitch) {
            try {
                if (SoundManager.Instance == null) return;
                if (chime == null) chime = UCAssets.GetClipByName("bellringer_bell");
                if (chime == null) {
                    const int sr = 22050;
                    int len = (int)(sr * 2.2f);
                    var data = new float[len];
                    float[] ratio = { 0.5f, 1f, 1.19f, 1.5f, 2f, 2.74f };
                    float[] amp = { 0.30f, 0.45f, 0.22f, 0.18f, 0.16f, 0.08f };
                    float[] dec = { 1.1f, 1.6f, 2.2f, 2.6f, 3.4f, 4.5f };
                    const float f0 = 784f;
                    for (int i = 0; i < len; i++) {
                        float t = i / (float)sr;
                        float s = 0f;
                        for (int k = 0; k < ratio.Length; k++)
                            s += amp[k] * Mathf.Exp(-dec[k] * t) * Mathf.Sin(2f * Mathf.PI * f0 * ratio[k] * t);
                        float attack = Mathf.Clamp01(t / 0.004f);
                        data[i] = s * attack * 0.8f;
                    }
                    chime = AudioClip.Create("uc_bell_chime", len, 1, sr, false);
                    chime.hideFlags |= HideFlags.HideAndDontSave;
                    chime.SetData(data, 0);
                }
                var src = SoundManager.Instance.PlaySound(chime, false, volume);
                if (src != null) src.pitch = pitch;
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[Bellringer] chime failed: {e.Message}"); }
        }

        // ---- Button ----
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Start))]
        static class HudStartPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix(HudManager __instance) {
                try {
                    notice = null;   // the old HUD object died with the previous HudManager
                    bellButton = new CustomButton(
                        () => { if (PlaceHere()) bellButton.Timer = bellButton.MaxTimer; },
                        () => IsLocalBellringer() && UCFast.Me.Info().Exists() && !UCFast.Me.Info().IsDead,
                        () => {
                            try { bellButton?.actionButton?.SetUsesRemaining(BellsLeft); } catch { }
                            return UCFast.Me.CanMove && CanPlaceHere();
                        },
                        () => { },
                        IconSprite,
                        CustomButton.ButtonPositions.lowerRowRight,
                        __instance, KeyCode.F, false, UCLocalization.Tr("uc.ui.bellringer.button"));
                    bellButton.MaxTimer = PlaceCooldown;
                    bellButton.Timer = 5f;
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] Button creation failed: {e}");
                }
            }
        }

        // ---- Role identity (display only, the logic never reads it) ----
        [HarmonyPatch(typeof(RoleInfo), nameof(RoleInfo.getRoleInfoForPlayer))]
        static class RoleInfoPatch {
            public static void Postfix(PlayerControl p, ref List<RoleInfo> __result) {
                try {
                    if (!IsBellringer(p) || __result == null) return;
                    bool replaced = false;
                    for (int i = 0; i < __result.Count; i++)
                        if (__result[i] != null && __result[i].roleId == RoleId.Crewmate) { __result[i] = BellringerInfo(); replaced = true; }
                    if (!replaced) __result.Insert(0, BellringerInfo());
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Bellringer] RoleInfo postfix failed: {e}");
                }
            }
        }

        // ---- Resets ----
        private static void ClearBells() {
            foreach (var b in bells) if (b.obj != null) UnityEngine.Object.Destroy(b.obj);
            bells.Clear();
        }

        private static void FullReset() {
            ClearBells();
            bellringer = null;
            active = false;
            placedCount = 0;
            ringCount = 0;
            lastRingMuffled = false;
            loudRings = muffledRings = 0;
            if (arrow != null && arrow.arrow != null) UnityEngine.Object.Destroy(arrow.arrow);
            arrow = null;
            if (notice != null) notice.gameObject.SetActive(false);
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            public static void Postfix() => UCResetGuard.Run("Bellringer", FullReset);
        }

        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        static class LobbyResetPatch {
            public static void Postfix() => UCResetGuard.Run("Bellringer", FullReset);
        }
    }
}
