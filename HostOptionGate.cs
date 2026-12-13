// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.

/*
 * HostOptionGate - a guest must not play by the values in their own config.
 *
 * Every CustomOption reads this computer's config when it is created, on a guest too. The host only sends the options
 * it has: if it lacks this mod, or runs a version without an id, the guest would keep its own value. So joining as a
 * guest puts this mod's options on their defaults (in memory only: no config write, no message, nothing sent), and the
 * host's sync overwrites them as usual. Opening an own lobby or freeplay later reads the config again. A guest who
 * becomes host of a lobby keeps what is there.
 *
 * Reflection only, so the same code also works without a compile-time reference on TOR.
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;

namespace UnknownsCollection {
    internal static class HostOptionGate {
        private static readonly HashSet<object> own = new();   // this mod's CustomOption objects, nothing else
        private static bool onDefaults;                        // put there as a guest, config not read again yet
        private static int guestGame;                          // the game that happened in

        // ---------------------------------------------------------------- which options are ours

        /// <summary>Call before this mod creates its first option.</summary>
        internal static HashSet<object> Snapshot() {
            try {
                var all = AllOptions();
                if (all != null) return new HashSet<object>(all.Cast<object>());
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[UC/Gate] option snapshot failed: {e.Message}"); }
            return null;
        }

        /// <summary>Call after the last one: what appeared in between is ours. Without a snapshot nothing is touched.</summary>
        internal static void AddNewSince(HashSet<object> before) {
            if (before == null) return;
            try {
                foreach (var o in AllOptions()) if (!before.Contains(o)) Add(o);
                UnknownsCollectionPlugin.Logger?.LogInfo($"[UC/Gate] {own.Count} own option(s): {string.Join(", ", own.Select(Id).OrderBy(i => i))}");
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[UC/Gate] option capture failed: {e.Message}"); }
        }

        /// <summary>One option of this mod, for registrations that happen through reflection.</summary>
        internal static void Add(object option) {
            if (option != null && Id(option) != 0) own.Add(option);
        }

        private static IEnumerable AllOptions() {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) {
                Type type = null;
                try { type = asm.GetType("TheOtherRoles.CustomOption", false); } catch { }
                if (type != null) return type.GetField("options", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as IEnumerable;
            }
            return null;
        }

        private static object Get(object option, string field) => option.GetType().GetField(field).GetValue(option);

        private static int Id(object option) => (int)Get(option, "id");

        // ---------------------------------------------------------------- joining

        private static void OnJoined() {
            var ac = AmongUsClient.Instance;
            if (ac == null || own.Count == 0) return;
            if (!ac.AmHost) {
                Apply(defaults: true);
                onDefaults = true;
                guestGame = ac.GameId;
                UnknownsCollectionPlugin.Logger?.LogInfo($"[UC/Gate] guest: {own.Count} option(s) on defaults until the host sends them.");
                return;
            }
            // The same online game again means the old host left and this player took over: a host change, keep the values.
            if (onDefaults && !(ac.NetworkMode == NetworkModes.OnlineGame && ac.GameId == guestGame)) {
                Apply(defaults: false);
                onDefaults = false;
                UnknownsCollectionPlugin.Logger?.LogInfo($"[UC/Gate] hosting again: options read from the config.");
            }
            var changed = own.Where(o => (int)Get(o, "selection") != (int)Get(o, "defaultSelection"))
                             .OrderBy(Id).Select(o => $"{Id(o)}={Get(o, "selection")}");
            UnknownsCollectionPlugin.Logger?.LogInfo($"[UC/Gate] host: own settings apply, not on default: {string.Join(", ", changed)}");
        }

        private static void Apply(bool defaults) {
            foreach (var option in own) {
                try {
                    int value;
                    if (defaults) value = (int)Get(option, "defaultSelection");
                    else {
                        if (Get(option, "entry") is not ConfigEntry<int> entry) continue;
                        value = Math.Clamp(entry.Value, 0, Math.Max(0, ((Array)Get(option, "selections")).Length - 1));
                    }
                    option.GetType().GetField("selection").SetValue(option, value);
                } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[UC/Gate] option not set: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        private static class JoinedPatch {
            [HarmonyPriority(Priority.First)]          // before anything else reads the options of the new lobby
            public static void Postfix() {
                try { OnJoined(); } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[UC/Gate] join failed: {e.Message}"); }
            }
        }
    }
}
