// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * UCButtonAnim - purely cosmetic animation driver for Unknown's Collection ability buttons.
 *
 * One effect, riding on the fact that TOR's CustomButton.Update() re-applies
 * `actionButtonRenderer.sprite = Sprite` every frame:
 *
 *  Flipbook: 16-frame seamless icon loops (AssetGen `anim/` output). Each tick simply sets
 *     `btn.Sprite` to the current frame; TOR pushes it to the renderer itself. Buttons are matched
 *     by sprite instance-id (the static icon AND every frame map to the same set), so no role file
 *     needs to register anything - and buttons of OTHER mods/TOR are never touched.
 *     The loop only plays while the ability is USABLE (design decision): on cooldown / mid-effect
 *     the icon holds frame 0, so motion itself signals "ready". Playback starts at frame 0 on the
 *     not-ready -> ready transition instead of jumping into a global clock.
 *
 *  The size pulse that used to ride along is gone for good (User 2026-10-04), with its client
 *  option. Buttons without frames simply stay static.
 *
 * Round-start safety (see the resetVariables lesson): this class keeps NO references to buttons
 * across rounds - per-button state is keyed by the CustomButton object and cleared on reset;
 * every tick null-checks before touching anything. Nothing gameplay-relevant is gated on it.
 */

using System;
using System.Collections.Generic;
using TheOtherRoles.Objects;
using UnityEngine;

namespace UnknownsCollection {
    public static class UCButtonAnim {
        private const float Fps = 14f;            // flipbook playback speed (16 frames -> ~1.14s loop)

        private static readonly int DesatId = Shader.PropertyToID("_Desat");

        // Frames load on first use (09.10.): BuildMap only notes which static icon belongs to which loop; the 16
        // frames of a set are read when a button with that icon is actually on screen. Before, all 25 sets
        // (416 frames, 33,8 MB of pixels) were loaded in the first round whatever roles were in play, for a
        // player who usually has none to two animated UC buttons.
        private sealed class AnimSet { public Sprite[] frames; public string baseName; public float ppu; public bool failed, shown; }

        // sprite instance-id -> animation set (static icon and all 16 frames map to the same set)
        private static Dictionary<int, AnimSet> frameMap;
        private static bool buildTried;

        // Per-ActionButton cosmetic state, keyed by instance-id. Buttons are re-instantiated every
        // round (HudManager.Start), so stale ids are simply dropped on reset.
        private static readonly Dictionary<CustomButton, long> readySince = new();  // TickCount64 of the not-ready -> ready flip
        // CustomButton -> its animation set, null = not animated (decided once per button object)
        private static readonly Dictionary<CustomButton, AnimSet> perButton = new();

        static UCButtonAnim() {
            UCFx.RegisterTick(Tick);
            UCFx.RegisterReset(() => { readySince.Clear(); perButton.Clear(); animated.Clear(); seenCount = 0; seenLast = null; });
        }

        // Touched once from the plugin's Load() purely to force the static constructor (and thus
        // the RegisterTick/RegisterReset calls) to run before the first round - same pattern as
        // ManipulatorFx.Init().
        public static void Init() { }

        private static void Tick() {
            if (frameMap == null) {
                if (buildTried) return;
                buildTried = true;
                BuildMap();
                if (frameMap == null) return;
            }

            var buttons = CustomButton.buttons;
            if (buttons == null) return;

            // Which button is animated is decided once per button object (TOR builds new ones every HUD), and only
            // the animated ones are walked per frame: a player has none to two of the ~110 in TOR's list.
            int n = buttons.Count;
            if (n == 0) { animated.Clear(); seenCount = 0; return; }
            if (n != seenCount || !ReferenceEquals(buttons[n - 1], seenLast)
                || (undecided && Environment.TickCount64 >= nextScan)) Scan(buttons);
            for (int i = 0; i < animated.Count; i++) {
                var (btn, set) = animated[i];
                // Unity reads below are the cheap kind only: ReferenceEquals + the native pointer instead of
                // Unity's == (a boxed bool per call through Il2CppInterop), the clock from TickCount64 instead of
                // Time.time (a boxed float), see memory il2cpp-gc-pitfalls.
                var ab = btn.actionButton;
                if (ReferenceEquals(ab, null) || ab.m_CachedPtr == IntPtr.Zero || ReferenceEquals(btn.Sprite, null)) continue;
                var go = btn.actionButtonGameObject;
                if (ReferenceEquals(go, null) || go.m_CachedPtr == IntPtr.Zero || !go.IsOn()) continue; // hidden: skip
                // only now: TOR creates the buttons of EVERY role and hides those the player does not have
                if (set.frames == null && !EnsureFrames(set)) continue;
                set.shown = true;

                // "Usable" = cooldown elapsed, no active effect, and TOR did not desaturate it
                // (reusing TOR's own CouldUse verdict from its material instead of re-running the
                // role lambdas; worst case this lags one frame behind).
                bool ready = btn.Timer <= 0f && !btn.isEffectActive;
                var mat = btn.actionButtonMat;
                if (ready && !ReferenceEquals(mat, null) && mat.m_CachedPtr != IntPtr.Zero && mat.HasProperty(DesatId))
                    ready = mat.GetFloat(DesatId) < 0.5f;

                // 1. Flipbook - only while usable; otherwise hold the static frame 0. Playback is
                // clocked from the moment this button became ready, so it always starts at frame 0.
                if (ready) {
                    long now = Environment.TickCount64;
                    if (!readySince.TryGetValue(btn, out long since)) { since = now; readySince[btn] = since; }
                    btn.Sprite = set.frames[(int)((now - since) * 0.001f * Fps) % set.frames.Length];
                } else {
                    readySince.Remove(btn);
                    btn.Sprite = set.frames[0];
                }
            }
        }

        private static readonly List<(CustomButton btn, AnimSet set)> animated = new();
        private static int seenCount;
        private static CustomButton seenLast;
        private static bool undecided;
        private static long nextScan;

        private static void Scan(List<CustomButton> buttons) {
            seenCount = buttons.Count;
            seenLast = buttons[seenCount - 1];
            undecided = false;
            nextScan = Environment.TickCount64 + 100;
            animated.Clear();
            if (perButton.Count > seenCount * 2 + 16) perButton.Clear();
            foreach (var btn in buttons) {
                if (btn == null) continue;
                if (!perButton.TryGetValue(btn, out var set)) {
                    var spr = btn.Sprite;
                    if (ReferenceEquals(spr, null)) { undecided = true; continue; }   // icon not set yet: decide later
                    frameMap.TryGetValue(spr.GetInstanceID(), out set);
                    perButton[btn] = set;
                }
                if (set != null) animated.Add((btn, set));
            }
        }

        private static void BuildMap() {
            // Every UC button icon with its AssetGen anim base name + pixels-per-unit (must match
            // the static icon's ppu in UCAssets, or the animated frames would change button size).
            var sources = new (Sprite statik, string baseName, float ppu)[] {
                (UCAssets.ManifestIcon,             "poltergeist_manifest", 115f),
                (UCAssets.DoorIcon,                 "poltergeist_door",     115f),
                (UCAssets.HandIcon,                 "poltergeist_hand",     115f),
                (UCAssets.HexIcon,                  "poltergeist_hex",      115f),
                (UCAssets.IllusionistRecordIcon,    "illusionist_record",   115f),
                (UCAssets.IllusionistPlaybackIcon,  "illusionist_playback", 115f),
                (UCAssets.ManiacBombIcon,           "maniac_bomb",          115f),
                (UCAssets.ManiacPassIcon,           "maniac_pass",          115f),
                (UCAssets.SaboteurSabotageIcon,     "saboteur_sabotage",    115f),
                (UCAssets.SaboteurTrapIcon,         "saboteur_trap",        115f),
                // saboteur_selflimp deliberately NOT animated.
                (UCAssets.SilencerIcon,             "silencer_silence",     115f),
                (UCAssets.SaboteurSearchIcon,       "saboteur_search",      100f),
                (UCAssets.ScoutIcon,                "scout_transparent",    115f),
                (UCAssets.SiphonerIcon,             "siphoner_drain",       115f),
                (UCAssets.CollectorIcon,            "collector_collect",    115f),
                (UCAssets.ManipulatorIcon,          "manipulator_fake",     115f),
                (UCAssets.WerewolfTransformIcon,    "werewolf_transform",   115f),
                (UCAssets.WerewolfRevertIcon,       "werewolf_revert",      115f),
                (UCAssets.HunterShootIcon,          "hunter_shoot",         115f),
                (UCAssets.PelicanSwallowIcon,       "pelican_swallow",      115f),
                (UCAssets.StalkerIcon,              "stalker_strike",       115f),
                (UCAssets.FakerIcon,                "faker_fakebody",       115f),
                (UCAssets.FakerSwapIcon,            "faker_swap",           115f),
            };

            var map = new Dictionary<int, AnimSet>();
            int sets = 0;
            foreach (var (statik, baseName, ppu) in sources) {
                if (statik == null) continue;                 // static icon missing -> nothing to match
                map[statik.GetInstanceID()] = new AnimSet { baseName = baseName, ppu = ppu };
                sets++;
            }
            if (sets > 0) frameMap = map;
            UnknownsCollectionPlugin.Logger?.LogInfo($"[UCButtonAnim] animated icon sets registered: {sets}/{sources.Length} (frames load on first use)");
        }

        /// <summary>In the lobby: a loop no button showed since the last lobby is let go (1.3 MB each). A button that still
        /// carries one of its frames keeps the set.</summary>
        internal static void FreeIdle() {
            if (frameMap == null) return;
            foreach (var set in new HashSet<AnimSet>(frameMap.Values)) {
                bool shown = set.shown;
                set.shown = false;
                if (shown || set.frames == null || InUse(set)) continue;
                foreach (var f in set.frames) if (f.Exists()) frameMap.Remove(f.GetInstanceID());
                UCAssets.Free(set.frames);
                set.frames = null;
                Werewolf.ForgetButtonFrames();
            }
        }

        private static bool InUse(AnimSet set) {
            var buttons = CustomButton.buttons;
            if (buttons != null)
                foreach (var b in buttons)
                    if (b != null && b.Sprite is not null && Array.Exists(set.frames, f => UCFast.Same(f, b.Sprite))) return true;
            return false;
        }

        /// <summary>Load a set's 16 frames the first time its button shows. Missing frames: the button keeps its
        /// static icon for the rest of the session (tried once, like the old eager load).</summary>
        private static bool EnsureFrames(AnimSet set) {
            if (set.frames != null) return true;
            if (set.failed) return false;
            var frames = UCAssets.GetFrames(set.baseName, set.ppu);
            if (frames == null) {
                if (UCAssets.FramesWaiting(set.baseName)) return false;   // still downloading: static icon for now
                set.failed = true;
                UnknownsCollectionPlugin.Logger?.LogWarning($"[UCButtonAnim] frames missing for {set.baseName}, static icon stays");
                return false;
            }
            set.frames = frames;
            // the button now cycles through these sprites: each must find its set again
            foreach (var f in frames) if (f.Exists()) frameMap[f.GetInstanceID()] = set;
            UnknownsCollectionPlugin.Logger?.LogInfo($"[UCButtonAnim] loaded frames for {set.baseName}");
            return true;
        }
    }
}
