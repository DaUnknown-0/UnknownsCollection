// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.

/*
 * PackDiag - freeplay autotest for the changes of December 2026 (env UC_DIAG_PACK=1, off otherwise). It starts the
 * freeplay itself (map: UC_DIAG_PACK_MAP, default 2 = Polus; further maps after a comma only get the relic test) and walks through: losing a role to Sidekick, Eraser, Mixer
 * and Shifter, the Collector's reachable relics, the guide (pages, own role, search in the texts, all languages), music
 * and picture preloading, the Hypnotist's darkness against the old formula, private displays, the King's new advisor.
 * Every result is logged with "ok" or "WRONG"; pictures go to <game>/UCShots. Ends with "[PackDiag] all done".
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Unity.IL2CPP.Utils;
using HarmonyLib;
using TheOtherRoles;
using UnityEngine;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsCollection {
    public static class PackDiag {
        private static readonly bool On = Environment.GetEnvironmentVariable("UC_DIAG_PACK") == "1";
        private static readonly int[] Maps = (Environment.GetEnvironmentVariable("UC_DIAG_PACK_MAP") ?? "2").Split(',').Select(s => int.TryParse(s, out int m) ? m : 2).ToArray();
        private static int map = -1;
        private static bool running;
        private static int wrong;
        private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static void Log(string s) => UnknownsCollectionPlugin.Logger?.LogInfo("[PackDiag] " + s);
        private static void Check(bool ok, string s) { if (!ok) wrong++; Log((ok ? "ok     " : "WRONG  ") + s); }
        private static void Step(string name, Action run) {
            try { run(); } catch (Exception e) { wrong++; Log($"WRONG  {name}: {(e is TargetInvocationException t ? t.InnerException : e)}"); }
        }
        private static void Shot(string name) {
            try {
                string dir = Path.Combine(BepInEx.Paths.GameRootPath, "UCShots");
                Directory.CreateDirectory(dir);
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            } catch (Exception e) { Log("no picture: " + e.Message); }
        }
        private static object Get(Type t, string field, object on = null) => t.GetField(field, All).GetValue(on);
        private static void Set(Type t, string field, object value) => t.GetField(field, All).SetValue(null, value);
        private static object Call(Type t, string method, params object[] args) {
            var m = t.GetMethods(All).First(x => x.Name == method && x.GetParameters().Length == args.Length);
            return m.Invoke(null, args);
        }

        [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start))]
        static class MenuPatch {
            static bool Prepare() => On;
            public static void Postfix(MainMenuManager __instance) {
                if (map + 1 >= Maps.Length) return;
                map++;
                running = false;
                __instance.StartCoroutine(Enter());
            }
        }

        private static IEnumerator Enter() {
            float t0 = Time.time;
            while (true) {
                bool ok = false;
                try { ok = EOSManager.Instance != null && EOSManager.Instance.HasFinishedLoginFlow(); } catch { }
                if (ok) break;
                if (Time.time - t0 > 90f) { Log("login timeout"); yield break; }
                yield return null;
            }
            try {
                var popover = UnityEngine.Object.FindObjectOfType<FreeplayPopover>(true);
                for (var t = popover.transform; t != null; t = t.parent) if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                popover.Show();
                popover.PlayMap((MapNames)Maps[map]);
                Log("freeplay started");
            } catch (Exception e) { Log($"freeplay failed: {e}"); }
        }

        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
        static class TickPatch {
            static bool Prepare() => On;
            public static void Postfix(HudManager __instance) {
                if (running || UCFast.Ship.Gone() || UCFast.Me.Gone()) return;
                running = true;
                __instance.StartCoroutine(map == 0 ? Run() : MoreMaps());
            }
        }

        // ---- Collector: where could relics lie on this map? The grid goes into a text file (o reached, # solid or not
        // reached, C a place in use, X a place left out). ----
        private static void Relics() {
            var clock = Stopwatch.StartNew();
            Set(typeof(Collector), "reachableBuilt", false);
            var test = (Func<Vector2, bool>)Call(typeof(Collector), "Reachable");
            long built = clock.ElapsedMilliseconds;
            clock.Restart();
            int bad = 0, all = 0;
            for (int i = 0; i < 40; i++)
                foreach (var p in (List<UnityEngine.Vector2>)Call(typeof(Collector), "PickRelicPositions", 6)) { all++; if (test != null && !test(p)) bad++; }
            Check(all >= 200 && bad == 0, $"map {Maps[map]}: test built in {built} ms; relics: {all} spots in 40 draws, {bad} out of reach, {clock.ElapsedMilliseconds / 40f:0.0} ms a draw");
            object g = typeof(Sleepwalker).GetMethod("BuildReach", All).Invoke(null, new object[] { ShipStatus.Instance, true });
            int w = (int)Get(g.GetType(), "W", g), h = (int)Get(g.GetType(), "H", g);
            var hit = (bool[])Get(g.GetType(), "Hit", g);
            var min = (Vector2)Get(g.GetType(), "Min", g);
            var pic = hit.Select(x => x ? 'o' : '#').ToArray();
            int edge = 0;
            for (int i = 0; i < hit.Length; i++) if (hit[i] && (i % w == 0 || i % w == w - 1 || i / w == 0 || i / w == h - 1)) edge++;
            int kept = 0;
            var gone = new List<string>();
            foreach (var con in UnityEngine.Object.FindObjectsOfType<Console>()) {
                Vector2 at = con.transform.position;
                bool ok = false;
                for (int i = 0; i < 4 && !ok; i++) ok = Call(typeof(Collector), "SpotNear", at) != null;
                if (ok) kept++;
                else gone.Add($"{con.name} in {Call(typeof(Sleepwalker), "RoomNameAt", at, false)} ({at.x:0.0}, {at.y:0.0})");
                int x = Mathf.FloorToInt((at.x - min.x) / 0.5f), y = Mathf.FloorToInt((at.y - min.y) / 0.5f);
                if (x >= 0 && y >= 0 && x < w && y < h) pic[y * w + x] = ok ? 'C' : 'X';
            }
            Log($"map {Maps[map]}: {kept} places usable, {gone.Count} left out, {edge} reached cells at the edge: {string.Join("; ", gone)}");
            var sb = new System.Text.StringBuilder();
            for (int y = h - 1; y >= 0; y--) sb.AppendLine(new string(pic, y * w, w));
            string dir = Path.Combine(BepInEx.Paths.GameRootPath, "UCShots");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"reach_{Maps[map]}.txt"), sb.ToString());
        }

        private static IEnumerator MoreMaps() {
            yield return new WaitForSeconds(5f);
            Step("relics", Relics);
            yield return Next();
        }

        private static IEnumerator Next() {
            yield return new WaitForSeconds(1f);
            if (map + 1 >= Maps.Length) { Log($"{wrong} wrong. all done"); yield break; }
            AmongUsClient.Instance.ExitGame(DisconnectReasons.ExitGame);
        }

        private static IEnumerator Run() {
            yield return new WaitForSeconds(8f);
            var me = PlayerControl.LocalPlayer;
            var others = PlayerControl.AllPlayerControls.ToArray().Where(p => p != null && p.PlayerId != me.PlayerId).ToList();
            byte a = others[0].PlayerId, b = others[1].PlayerId, c = others[2].PlayerId;
            Log($"{others.Count} dummies, everybody has the mod: {TeslaVersionHandshake.EveryoneHasMod()}");
            var lost = new List<string>();
            Action<byte, UCRoleLoss.Cause> heard = (id, cause) => lost.Add($"{id}:{cause}");
            UCRoleLoss.Lost += heard;
            var hidden = new List<string>();
            Step("stream hook", () => {
                const string key = "UnknownsSmokescreen.HideTree";
                var before = AppDomain.CurrentDomain.GetData(key) as Action<GameObject>;
                Action<GameObject> spy = go => { hidden.Add(go.name); before?.Invoke(go); };
                AppDomain.CurrentDomain.SetData(key, spy);
                Log($"stream window mod answers: {before != null}, private sounds muted: {StreamPrivate.MuteSound}");
            });

            // ---- every role of the table: hand it out, take it away ----
            Type mixer = typeof(Mixer);
            var table = ((IEnumerable)Call(mixer, "Table")).Cast<object>().ToList();
            foreach (var r in table) {
                Step("role table", () => {
                    var t = r.GetType();
                    string name = (string)Get(t, "Name", r);
                    var set = Get(t, "UcSet", r) as Action<byte>;
                    if (name == "Judge") set = id => Judge.SendSet(new List<byte> { id });
                    if (name == "Hunter") set = id => Call(typeof(Hunter), "SendSetHunter", id, false);
                    if (name == "King") set = id => King.SendSet(id, c);
                    if (name == "Mixer") set = Mixer.SendSet;
                    if (name == "Werewolf") set = id => Werewolf.SendSetWerewolf(id, 0);
                    if (name == "Collector") set = Collector.SendSetCollector;
                    if (name == "Pelican") set = id => Pelican.SendSetPelican(id, 0);
                    if (name == "Necromancer") set = Necromancer.SendSetNecromancer;
                    if (name == "Stalker") set = id => Stalker.SendSet(id, b);
                    if (name == "Follower") set = Follower.SendSetFollower;
                    if (set == null) return;
                    set(a);
                    bool got = (bool)Call(mixer, "Holds", r, a);
                    int n = Mixer.TakeAwayAll(a, out string names);
                    bool still = (bool)Call(mixer, "Holds", r, a);
                    Check(got && !still, $"{name}: given {got}, taken {n} ({names}), still there {still}");
                });
                yield return null;
            }

            // ---- Sidekick, Shifter, Mixer ----
            Step("sidekick", () => {
                Jackal.jackal = me;
                Bellringer.SendSet(a);
                RPCProcedure.jackalCreatesSidekick(a);
                Check(Sidekick.sidekick != null && Sidekick.sidekick.PlayerId == a && Mixer.TakeAwayAll(a, out _) == 0, $"Sidekick lost the Bellringer; heard: {string.Join(" ", lost)}");
                Sidekick.sidekick = null; Jackal.jackal = null;
            });
            yield return new WaitForSeconds(0.5f);
            Step("shifter", () => {
                lost.Clear();
                Shifter.shifter = me; Shifter.futureShift = Helpers.playerById(b);
                Bellringer.SendSet(b);
                RPCProcedure.shifterShift(b);
                bool mine = (bool)Call(typeof(Bellringer), "IsLocalBellringer");
                Check(mine && Mixer.TakeAwayAll(b, out _) == 0, $"Shifter took the Bellringer: {mine}; heard: {string.Join(" ", lost)}");
            });
            yield return new WaitForSeconds(1f);
            Step("bell", () => {
                Call(typeof(Bellringer), "ShowNotice", "The bell rang (test)", 3f);
                Call(typeof(Bellringer), "MakeBellObject", (Vector2)me.GetTruePosition());
                FollowerFx.SpawnShift(me.GetTruePosition());
                Call(typeof(Sleepwalker), "StartFx");
                Check(new[] { "UCBell", "UCBellNotice", "FollowerShiftFx", "SleepwalkerWakeOverlay", "SleepwalkerWakeText" }.All(hidden.Contains), "private displays announced: " + string.Join(", ", hidden.Distinct()));
            });
            yield return new WaitForSeconds(4f);
            Step("mixer", () => {
                lost.Clear();
                foreach (var o in new[] { CustomOptionHolder.medicSpawnRate, CustomOptionHolder.seerSpawnRate, Paramedic.SpawnRate }) o?.updateSelection(10);
                Mixer.SendSet(me.PlayerId);
                Judge.SendSet(new List<byte> { b });
                string said = Mixer.DiagMixNow(b);
                Check(!Judge.HasJudge(b), $"Mixer on a Judge: {said}; heard: {string.Join(" ", lost)}");
                Mixer.TakeAwayAll(me.PlayerId, out _); Mixer.TakeAwayAll(b, out _);
            });

            Step("relics", Relics);
            yield return null;

            // ---- private sounds ----
            Step("private sounds", () => {
                const string key = "UnknownsSmokescreen.MutePrivateSounds";
                var before = AppDomain.CurrentDomain.GetData(key);
                AppDomain.CurrentDomain.SetData(key, (Func<bool>)(() => true));
                bool silent = UCAssets.PlayWerewolfHeartbeatLoop().Gone();
                AppDomain.CurrentDomain.SetData(key, (Func<bool>)(() => false));
                bool heardIt = UCAssets.PlayWerewolfHeartbeatLoop().Exists();
                UCAssets.StopWerewolfHeartbeat();
                AppDomain.CurrentDomain.SetData(key, before);
                Check(silent && heardIt, $"own role sound: left out while muted {silent}, played otherwise {heardIt}");
            });

            // ---- download: two files of the asset folder go away and have to come back on their own (game copy only) ----
            if (BepInEx.Paths.GameRootPath.Contains("WinterTest")) {
                string big = null, small = null;
                Step("delete two files", () => {
                    var files = new DirectoryInfo(UCAssetStore.Folder).GetFiles().OrderBy(f => f.Length).ToList();
                    small = files[0].FullName; big = files[^1].FullName;
                    Log($"files ready before: {UCAssetStore.ReadyCount}/{UCAssetStore.Total}; deleting {files[0].Name} ({files[0].Length}) and {files[^1].Name} ({files[^1].Length})");
                    File.Delete(small); File.Delete(big);
                });
                yield return new WaitForSeconds(1f);
                var lines = new List<string>();
                float end = Time.time + 60f, slowest = 0f;
                while (Time.time < end && !(File.Exists(small) && File.Exists(big))) {
                    if (DownloadBoard.Table.TryGetValue(UnknownsCollectionPlugin.PluginName, out var v)) {
                        string line = $"{v[0]}/{v[1]}";
                        if (lines.Count == 0 || lines[^1] != line) lines.Add(line);
                    }
                    slowest = Mathf.Max(slowest, Time.unscaledDeltaTime);
                    yield return null;
                }
                yield return new WaitForSeconds(2f);
                Check(UCAssetStore.ReadyCount == UCAssetStore.Total && !DownloadBoard.Table.ContainsKey(UnknownsCollectionPlugin.PluginName),
                      $"download: {UCAssetStore.ReadyCount}/{UCAssetStore.Total} ready again, progress {string.Join(" ", lines.Take(8))}, longest picture {slowest * 1000f:0} ms");
            }

            // ---- preloading ----
            Step("warm music", () => {
                var clock = Stopwatch.StartNew();
                UCAssets.WarmClip("werewolf_howl");
                Log($"music preload asked in {clock.Elapsed.TotalMilliseconds:0.00} ms");
            });
            double worst = 0;
            int steps = 0;
            for (; steps < 600 && !UCAssets.LoadedClip("werewolf_howl").Exists(); steps++) {
                var clock = Stopwatch.StartNew();
                UCAssets.WarmStep();
                worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
                yield return null;
            }
            Check(UCAssets.LoadedClip("werewolf_howl").Exists(), $"music preload: ready after {steps} frames, longest step {worst:0.0} ms");
            worst = 0;
            for (int i = 0; i < 30; i++) {
                var clock = Stopwatch.StartNew();
                WerewolfFx.WarmDeathFrames();
                worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
                yield return null;
            }
            Step("silver death", () => {
                int warmed = (int)Get(typeof(WerewolfFx), "deathWarmed");
                var clock = Stopwatch.StartNew();
                WerewolfFx.PlaySilverDeath(me.GetTruePosition());
                Check(warmed == 24 && Get(typeof(WerewolfFx), "deathFrames") != null, $"silver death: {warmed} pictures ahead, longest frame {worst:0.0} ms, start {clock.Elapsed.TotalMilliseconds:0.0} ms");
            });
            yield return new WaitForSeconds(1f);

            // ---- Hypnotist: the prepared darkness against the old formula ----
            Step("darkness", () => {
                Type v = typeof(HypnotistView);
                const float radius = 3.2f, frame = 5.5f;
                var clock = Stopwatch.StartNew();
                Call(v, "PaintMask", (Vector2)me.GetTruePosition(), radius, frame);
                double first = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                for (int i = 0; i < 20; i++) Call(v, "PaintMask", (Vector2)me.GetTruePosition(), radius, frame);
                double each = clock.Elapsed.TotalMilliseconds / 20;
                var px = (Color32[])Get(v, "maskPx");
                var ray = (float[])Get(v, "rayLen");
                int n = (int)Math.Sqrt(px.Length), rays = ray.Length, max = 0;
                float half = n / 2f, unit = frame / half;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++) {
                        float dx = (x + 0.5f - half) * unit, dy = (y + 0.5f - half) * unit + 0.1f;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float f = (Mathf.Atan2(dy, dx) / (Mathf.PI * 2f) + 1f) % 1f * rays;
                        int k0 = (int)f % rays, k1 = (k0 + 1) % rays;
                        float lit = Mathf.Clamp01((Mathf.Lerp(ray[k0], ray[k1], f - Mathf.Floor(f)) - d) / 0.15f);
                        int want = (byte)(0.77f * Mathf.Lerp(1f, Mathf.Clamp01(d / radius), lit) * 255f);
                        max = Math.Max(max, Math.Abs(want - px[y * n + x].a));
                    }
                Check(max <= 1, $"darkness: largest difference to the old formula {max} of 255, first {first:0.00} ms, then {each:0.00} ms");
            });
            yield return null;

            // ---- the guide ----
            Type help = typeof(UCHelpMenu);
            Step("guide on the own role", () => {
                Call(typeof(Hunter), "SendSetHunter", me.PlayerId, false);
                UCHelpMenu.DiagToggle();
                var sel = Get(help, "selected");
                string name = (string)sel?.GetType().GetField("name", All)?.GetValue(sel);
                Check(name == "Hunter", $"the guide opened on {name ?? "nothing"}, keys free: {Poltergeist.KeysFree()}");
            });
            yield return new WaitForSeconds(1.5f);
            Shot("guide_hunter_1");
            yield return new WaitForSeconds(0.5f);
            Step("turn", () => { Call(help, "TurnPage", 1); Log($"page {Get(help, "bodyPage")} of {Get(help, "bodyPages")}"); });
            yield return new WaitForSeconds(0.5f);
            Shot("guide_hunter_2");
            yield return new WaitForSeconds(0.5f);
            Step("mayor", () => UCHelpMenu.DiagSelect("Mayor"));
            yield return new WaitForSeconds(0.5f);
            Shot("guide_mayor");
            yield return new WaitForSeconds(0.5f);
            Step("search", () => { Set(help, "searchQuery", "tasks"); Call(help, "BuildList"); });
            yield return new WaitForSeconds(0.5f);
            Shot("guide_search_tasks");
            yield return new WaitForSeconds(0.5f);
            Step("search off", () => { Set(help, "searchQuery", ""); Call(help, "BuildList"); });

            var entries = ((IEnumerable)Call(help, "Entries")).Cast<object>().ToList();
            var langs = new[] { "brazilian", "cs", "dutch", "en", "fi", "filipino", "french", "german", "hu", "id", "irish", "italian", "japanese", "korean", "latam", "pl",
                                "portuguese", "ro", "russian", "schinese", "spanish", "sv", "tchinese", "tr", "uk", "vi" };
            foreach (string lang in langs) {
                int max = 0, two = 0; string longest = "";
                Set(help, "sessionLang", lang);
                for (int i = 0; i < entries.Count; i++) {
                    int n = i;
                    Step("pages " + lang, () => {
                        var e = entries[n];
                        string key = (string)e.GetType().GetField("key", All).GetValue(e);
                        Call(help, "ShowBody", (string)Call(help, "T", key));
                        int pages = (int)Get(help, "bodyPages");
                        if (pages > 1) two++;
                        if (pages > max) { max = pages; longest = key; }
                    });
                    if (i % 12 == 11) yield return null;
                }
                Check(max >= 1 && max <= 3, $"{lang}: {entries.Count} texts, {two} with more than one page, longest {longest} with {max}");
            }
            foreach (string lang in new[] { "german", "japanese", "russian" }) {
                Step(lang, () => { Set(help, "sessionLang", lang); UCHelpMenu.DiagSelect("Werewolf"); Call(help, "BuildList"); });
                yield return new WaitForSeconds(0.7f);
                Shot("guide_werewolf_" + lang);
                yield return new WaitForSeconds(0.5f);
            }
            Step("close", () => { Set(help, "sessionLang", null); UCHelpMenu.DiagToggle(); Call(typeof(Hunter), "SendSetHunter", byte.MaxValue, false); });

            // ---- a meeting: Eraser, the King's advisor ----
            Step("king", () => {
                King.SendSet(me.PlayerId, c);
                Bellringer.SendSet(b);
            });
            yield return new WaitForSeconds(1.5f);
            Step("advisor leaves", () => { GameData.Instance.GetPlayerById(c).Disconnected = true; me.CmdReportDeadBody(null); });
            float until = Time.time + 20f;
            while (!UCFast.MeetingUp && Time.time < until) yield return null;
            yield return new WaitForSeconds(4f);
            Step("eraser", () => {
                lost.Clear();
                Check(UCFast.MeetingUp, "meeting is up");
                Check((byte)Get(typeof(King), "advisorId") == c, "the advisor stays the same until the meeting is over");
                var target = Helpers.playerById(b);
                Eraser.futureErased = new List<PlayerControl> { target };
                RPCProcedure.erasePlayerRoles(b);
                Check(Mixer.TakeAwayAll(b, out _) == 0, $"the Eraser took the Bellringer; heard: {string.Join(" ", lost)}");
                Eraser.futureErased = new List<PlayerControl>();
                UCFast.Meeting.RpcClose();
            });
            until = Time.time + 25f;
            while ((UCFast.InMeeting || (byte)Get(typeof(King), "advisorId") == c) && Time.time < until) yield return null;
            yield return new WaitForSeconds(2.5f);
            Step("new advisor", () => {
                byte now = (byte)Get(typeof(King), "advisorId");
                Check(now != c && now != byte.MaxValue, $"advisor before {c}, now {now} ({Helpers.playerById(now)?.Data?.PlayerName})");
            });
            Shot("king_new_advisor");
            yield return new WaitForSeconds(1f);
            UCRoleLoss.Lost -= heard;
            yield return Next();
        }
    }
}
