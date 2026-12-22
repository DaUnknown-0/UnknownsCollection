// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.

/*
 * ButtonLabelGuard - TOR CustomButtons keep counting down and show their own text after a mid-round
 * faction change.
 *
 * Seen 2026-10-02 in a solo test round: after Role Control switched the local player's faction
 * (PlayerTuning -> RoleManager.SetRole), every ability button read "KILL" and its cooldown stood
 * still. The log shows a NullReferenceException inside GameObject.SetActive at the top of TOR's
 * CustomButton.Update, every frame. That throw aborts Update before the countdown and before
 * OverrideText, which explains both symptoms. A throw inside SetActive comes from a component's
 * OnEnable/OnDisable; the prime suspect is the TextTranslatorTMP every button copies from the
 * vanilla kill button's label (it writes the translated "KILL" when enabled).
 *
 *  1. Once per button, before its first Update: switch the label's TextTranslatorTMP off. TOR owns
 *     these labels and writes their text every frame, the translator has nothing to do there.
 *  2. Four times a second: a button with its own text that still reads something else gets it written again.
 *  3. Finalizer: the first throw per button is logged with the button's state and every component
 *     on it, so a real round's log names the culprit. Swallowed like UTS does, so one broken
 *     button never stops the others.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TheOtherRoles.Objects;

namespace UnknownsCollection {
    public static class ButtonLabelGuard {
        private static readonly HashSet<IntPtr> prepared = new HashSet<IntPtr>();
        private static readonly HashSet<IntPtr> labelLogged = new HashSet<IntPtr>();
        private static readonly HashSet<IntPtr> throwLogged = new HashSet<IntPtr>();
        private static int translatorsOff;
        // IdeasPackDiag A/B run: UC_LABELGUARD_OFF=1 leaves the translators alone.
        private static readonly bool DiagOff = Environment.GetEnvironmentVariable("UC_LABELGUARD_OFF") == "1";

        private static IntPtr Key(CustomButton b) {
            // Plain reference check, not Unity's "!= null": that operator goes through Il2CppInterop and boxes its bool
            // result on the il2cpp heap, and this runs for every TOR button every frame (multi-client test 2026-11-12:
            // ~8 MB of il2cpp garbage per round from this line). Only the native address is needed as a key here.
            try { var ab = b.actionButton; return ReferenceEquals(ab, null) ? IntPtr.Zero : ab.Pointer; } catch { return IntPtr.Zero; }
        }

        // A new HUD builds new buttons. Within one HUD the keyed buttons all live at once, so their
        // native addresses are unique; across HUDs a freed address can come back for a NEW button,
        // which then counted as "already prepared" and kept its translator. So the sets start over.
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Start))]
        static class HudStartResetPatch {
            [HarmonyPriority(Priority.First)]
            public static void Prefix() {
                prepared.Clear();
                labelLogged.Clear();
                throwLogged.Clear();
            }
        }

        // Both used to hang on CustomButton.Update: about 100 calls each per frame for work that is needed once per
        // button and four times a second. One pass per frame over TOR's own list does the same.
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
        static class HudPatch {
            private static int seenCount;
            private static CustomButton seenLast;
            private static int next;
            private static float owed;
            private static long lastPass;

            // Before TOR's own postfix runs the buttons, so a new one is prepared ahead of its first Update.
            [HarmonyPriority(Priority.First)]
            public static void Prefix() {
                if (DiagOff) return;
                var list = CustomButton.buttons;
                int n = list.Count;
                if (n == 0 || (n == seenCount && ReferenceEquals(list[n - 1], seenLast))) return;
                seenCount = n;
                seenLast = list[n - 1];
                for (int i = 0; i < n; i++) Prepare(list[i]);
            }

            [HarmonyPriority(Priority.Last)]
            public static void Postfix() {
                var list = CustomButton.buttons;
                long now = Environment.TickCount64;
                owed = Math.Min(owed + (now - lastPass) * list.Count / 250f, list.Count);   // each button four times a second
                lastPass = now;
                for (; owed >= 1f; owed--) {
                    if (next >= list.Count) next = 0;
                    CheckLabel(list[next++]);
                }
            }
        }

        private static void Prepare(CustomButton b) {
            try {
                if (b == null || b.actionButton.Gone()) return;   // a button of the old HUD: its address may be used again
                if (!prepared.Add(Key(b))) return;
                var label = b.actionButtonLabelText;
                var translator = label != null ? label.GetComponent<TextTranslatorTMP>() : null;
                if (translator == null || !translator.enabled) return;
                translator.enabled = false;
                translatorsOff++;
                if (translatorsOff == 1 || translatorsOff % 20 == 0)
                    UnknownsCollectionPlugin.Logger?.LogInfo($"[ButtonLabelGuard] label translator switched off on {translatorsOff} button(s).");
            } catch { }
        }

        private static void CheckLabel(CustomButton b) {
            try {
                if (b == null || !b.showButtonText || string.IsNullOrEmpty(b.buttonText)) return;
                var label = b.actionButtonLabelText;
                if (label.Gone() || !label.IsUp()) return;
                string was = label.text;
                if (was == b.buttonText) return;
                b.actionButton.OverrideText(b.buttonText);
                if (label.text != b.buttonText) label.text = b.buttonText;
                if (labelLogged.Add(Key(b)))
                    UnknownsCollectionPlugin.Logger?.LogInfo($"[ButtonLabelGuard] '{b.buttonText}' read '{was}'; after rewrite: '{label.text}'.");
            } catch { }
        }

        [HarmonyPatch(typeof(CustomButton), nameof(CustomButton.Update))]
        static class UpdatePatch {
            [HarmonyPriority(Priority.Last)]
            public static Exception Finalizer(CustomButton __instance, Exception __exception) {
                if (__exception == null) return null;
                try {
                    if (throwLogged.Add(Key(__instance))) {
                        var go = __instance.actionButtonGameObject;
                        string comps = "?";
                        try {
                            comps = go == null ? "no GameObject" : string.Join(", ",
                                go.GetComponentsInChildren<UnityEngine.Component>(true)
                                  .Select(c => c == null ? "null" : $"{c.gameObject.name}:{c.GetIl2CppType().Name}{(c.TryCast<UnityEngine.Behaviour>() is UnityEngine.Behaviour bh && !bh.enabled ? "(off)" : "")}"));
                        } catch (Exception e) { comps = "listing failed: " + e.Message; }
                        UnknownsCollectionPlugin.Logger?.LogWarning(
                            $"[ButtonLabelGuard] Update threw for '{__instance.buttonText}' (sprite {__instance.Sprite?.name}, timer {__instance.Timer:F1}, " +
                            $"active {(go != null ? go.activeSelf.ToString() : "-")}): {__exception.GetType().Name}: {__exception.Message}. Components: {comps}");
                    }
                } catch { }
                return null;
            }
        }
    }
}
