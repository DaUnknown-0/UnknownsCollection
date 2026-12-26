// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * The Judge (Crewmate)
 *
 * Modelled on the Judge of the Among Us 18.0.0 update (User 2026-12-13): once per game the Judge can
 * OVERRULE a meeting. He picks a player on his meeting screen (gavel icon, two clicks), the voting
 * ends at once and that player is ejected, no matter how anyone voted.
 *
 *  - OVERRULE MODE (option 1874):
 *      "Evil Only" (like the base game): a correct verdict hits the Impostor team or a
 *      killing neutral (list KillingNeutrals below); on anyone else the JUDGE is ejected instead.
 *      "Always Eject" (default): the chosen player is always ejected, the Judge is never punished.
 *  - UNLOCK: only after "Tasks Needed To Overrule" finished tasks (clamped to the Judge's own task count).
 *  - ONE VERDICT PER MEETING: with two Judges the first request that reaches the host wins; the second
 *    Judge keeps his Overrule.
 *  - THE EJECTION IS A NORMAL MEETING RESULT: the host calls RpcVotingComplete with the verdict, so the
 *    exile screen, confirm-ejects, Jester, Lovers, Void and the end-of-game checks work as for any vote.
 *    It is not a kill: shields, Medic and the like are not involved.
 *  - OVERRULE IGNORES ALL VOTES: Mayor's double vote, the Tiebreaker and the Swapper all act inside
 *    TOR's vote count (MeetingHud.CheckForEndVoting), which an Overrule never reaches. A Swapper who
 *    already swapped in this meeting gets his swap back (the swap did nothing). A count the host still
 *    tries afterwards (a late vote) is dropped, see LateCountGuard.
 *  - The Judge is always a plain Crewmate underneath, so he can never be the Swapper (or Mayor) too.
 *    A later role change (Mixer, Sidekick, Eraser, ...) takes the Judge away (ErasePatch), and the
 *    host refuses an Overrule from anyone who is no plain Crewmate any more (StillPlainCrew).
 *
 * Crew tag over a plain Crewmate (keeps his tasks). Options 1870-1874, RPC module 247 (Sub 0 set,
 * Sub 1 request, Sub 2 verdict, Sub 3 cancel), draft sentinel 241. See ID-Registry.md.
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
    public static class Judge {
        // Court mahogany: warm red-brown, clearly apart from the Impostor red and the amber/gold crew tags.
        public static readonly UnityEngine.Color Color = new Color(0.72f, 0.38f, 0.22f);

        // ---- Options (IDs 1870-1874) ----
        public static CustomOption SpawnRate;
        public static CustomOption SpawnMinPlayers;
        public static CustomOption Count;
        public static CustomOption TasksNeeded;
        public static CustomOption Mode;          // 0 Always Eject (default), 1 Evil Only

        // ---- Runtime state ----
        public static readonly List<PlayerControl> judges = new List<PlayerControl>();
        public static bool active => judges.Count > 0;
        private static readonly HashSet<byte> used = new HashSet<byte>();   // judges who already overruled

        // the verdict of the current meeting (identical on every client after Sub 2)
        internal static bool overruled;
        internal static byte verdictJudge = byte.MaxValue, verdictTarget = byte.MaxValue, verdictExiled = byte.MaxValue;
        internal static bool verdictCorrect;
        private static bool exilePending;
        private static bool ownCall;              // host: our own RpcVotingComplete is running

        private const byte RpcId = UnknownsCollectionPlugin.JudgeRpcId;
        private const byte SubSet = 0;
        private const byte SubRequest = 1;
        private const byte SubVerdict = 2;
        private const byte SubCancel = 3;          // host: the verdict could not end the voting, take it back

        // the local Swapper's charges when this meeting began (-1 = none taken yet) and whether the
        // results of this meeting are already on screen (the verdict can arrive before or after them)
        private static int swapChargesAtStart = -1;
        private static bool resultsShown;
        private static bool rawRoleInfo;          // true while StillPlainCrew reads TOR's own role list

        private static RoleInfo info;
        public static RoleInfo JudgeInfo() => info ??= new RoleInfo(
            "Judge", Color, "Once per game: end a meeting and eject the player you choose",
            "Overrule ignores all votes, also swaps", RoleId.Crewmate);

        private static readonly System.Random rnd = new System.Random();

        // ---- "Evil Only": who is judged correctly ----
        // The Impostor team (every UC impostor role sits on a vanilla Impostor) plus the neutrals that
        // kill. Kept in ONE place on purpose; read from the role statics, not from RoleInfo, so the check
        // does not depend on any display postfix.
        internal static readonly (string name, Func<PlayerControl, bool> holds)[] KillingNeutrals = {
            ("Jackal",   p => Jackal.jackal != null && Jackal.jackal.PlayerId == p.PlayerId),
            ("Sidekick", p => Sidekick.sidekick != null && Sidekick.sidekick.PlayerId == p.PlayerId),
            ("Thief",    p => Thief.thief != null && Thief.thief.PlayerId == p.PlayerId),
            ("Pelican",  p => Pelican.pelican != null && Pelican.pelican.PlayerId == p.PlayerId),
            ("Stalker",  p => Stalker.stalker != null && Stalker.stalker.PlayerId == p.PlayerId),
        };

        /// <summary>Other plugins can add their own killing roles here (true = counts as evil).</summary>
        public static readonly List<Func<PlayerControl, bool>> ExtraKillers = new List<Func<PlayerControl, bool>>();

        public static bool IsEvil(PlayerControl p) {
            if (p == null || p.Data == null) return false;
            if (p.Data.Role != null && p.Data.Role.IsImpostor) return true;
            foreach (var k in KillingNeutrals) { try { if (k.holds(p)) return true; } catch { } }
            foreach (var k in ExtraKillers) { try { if (k(p)) return true; } catch { } }
            return false;
        }

        public static void CreateOptions() {
            try {
                SpawnRate = CustomOption.Create(1870, Types.Crewmate, "Judge", CustomOptionHolder.rates, null, true);
                SpawnMinPlayers = CustomOption.Create(1871, Types.Crewmate, "Judge Minimum Players To Spawn",
                    6f, 4f, 15f, 1f, SpawnRate);
                Count = CustomOption.Create(1872, Types.Crewmate, "Number Of Judges", 1f, 1f, 3f, 1f, SpawnRate);
                TasksNeeded = CustomOption.Create(1873, Types.Crewmate, "Tasks Needed To Overrule", 3f, 0f, 10f, 1f, SpawnRate);
                Mode = CustomOption.Create(1874, Types.Crewmate, "Overrule Mode",
                    new[] { "Always Eject", "Evil Only" }, SpawnRate);
                UnknownsCollectionPlugin.Logger?.LogInfo("[Judge] Options created.");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Judge] CreateOptions failed: {e}");
            }
        }

        public static void TryPatch(Harmony harmony) => UCRpc.Register(RpcId, HandleModuleRpc);

        // ---- helpers ----
        private static bool AmHost() => UCFast.AmHost;
        private static int LobbyPlayerCount() =>
            PlayerControl.AllPlayerControls.ToArray().Count(p => p != null && p.Data != null && !p.Data.Disconnected);
        private static bool Alive(PlayerControl p) => UCFast.IsAlive(p);
        public static bool IsJudge(PlayerControl p) {
            if (judges.Count == 0 || !p.Exists()) return false;
            foreach (var j in judges) if (j.Exists() && j.PlayerId == p.PlayerId) return true;
            return false;
        }
        public static bool HasUsed(byte id) => used.Contains(id);
        private static bool AlwaysEject() => (Mode?.getSelection() ?? 0) == 0;

        /// <summary>The Judge sits on a plain Crewmate: false once a role change (Mixer, Sidekick, Chance,
        /// ...) gave him a TOR role on top. Reads TOR's list without the Judge entry of RoleInfoPatch.</summary>
        internal static bool StillPlainCrew(PlayerControl p) {
            if (p == null || p.Data == null || p.Data.Role == null || p.Data.Role.IsImpostor) return false;
            rawRoleInfo = true;
            try {
                var main = RoleInfo.getRoleInfoForPlayer(p, false)?.FirstOrDefault(i => i != null && !i.isModifier);
                return main != null && main.roleId == RoleId.Crewmate;
            } catch { return true; }
            finally { rawRoleInfo = false; }
        }

        private static bool RemoveJudge(byte id) {
            int n = judges.RemoveAll(j => j == null || j.PlayerId == id);
            return n > 0;
        }

        // Overrule works while votes can be cast, the same window as TOR's Guesser.
        internal static bool VotingOpen(MeetingHud hud) =>
            hud != null && (hud.state == MeetingHud.VoteStates.NotVoted || hud.state == MeetingHud.VoteStates.Voted);

        /// <summary>How many more tasks the judge needs (0 = unlocked).</summary>
        public static int TasksMissing(PlayerControl p) {
            if (p == null || p.Data == null) return 0;
            int want = Mathf.RoundToInt(TasksNeeded?.getFloat() ?? 3f);
            try {
                var (done, total) = TasksHandler.taskInfo(p.Data);
                want = Mathf.Min(want, total);   // a judge with fewer tasks than the option is not locked for good
                return Mathf.Max(0, want - done);
            } catch { return 0; }
        }

        // ---- Set (host) ----
        public static void SendSet(IList<byte> ids) {
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubSet);
                w.Write((byte)ids.Count);
                foreach (var id in ids) w.Write(id);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySet(ids);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Judge] SendSet failed: {e}"); }
        }

        internal static PlayerControl AnyJudge() => judges.Count > 0 ? judges[0] : null;
        internal static bool HasJudge(byte id) => judges.Exists(j => j != null && j.PlayerId == id);

        /// <summary>Host: one Judge hands his role to another player (255: to nobody), the other Judges keep theirs.
        /// The message clears who already overruled; the host decides about that and remembers it.</summary>
        internal static void SendMove(byte from, byte to) {
            var ids = judges.Where(j => j != null && j.PlayerId != from).Select(j => j.PlayerId).ToList();
            var spent = used.Where(ids.Contains).ToList();
            if (to != byte.MaxValue && !ids.Contains(to)) ids.Add(to);
            SendSet(ids);
            foreach (byte id in spent) used.Add(id);
        }

        private static void ApplySet(IList<byte> ids) {
            judges.Clear();
            used.Clear();
            foreach (var id in ids) AddJudge(id);
        }

        private static void AddJudge(byte id) {
            var p = id == byte.MaxValue ? null : Helpers.playerById(id);
            if (p == null || IsJudge(p)) return;
            judges.Add(p);
            UCPromotion.Claim(id);
            RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] {p.Data?.PlayerName} is a Judge.");
        }

        public static void MarkFromDraft(byte playerId) => AddJudge(playerId);

        private static void HandleModuleRpc(MessageReader reader) {
            try {
                byte sub = reader.ReadByte();
                if (sub == SubSet) {
                    int n = reader.ReadByte();
                    var ids = new List<byte>();
                    for (int i = 0; i < n; i++) ids.Add(reader.ReadByte());
                    if (UCRpc.RequireHost("Judge.Set")) ApplySet(ids);
                } else if (sub == SubRequest) {
                    byte target = reader.ReadByte();
                    // the judge is whoever sent it; only the host decides
                    if (AmHost() && UCRpc.Sender != null) HostOverrule(UCRpc.Sender.PlayerId, target);
                } else if (sub == SubVerdict) {
                    byte judge = reader.ReadByte(), target = reader.ReadByte(), exiled = reader.ReadByte();
                    bool correct = reader.ReadBoolean();
                    if (UCRpc.RequireHost("Judge.Verdict")) ApplyVerdict(judge, target, exiled, correct);
                } else if (sub == SubCancel) {
                    byte judge = reader.ReadByte();
                    if (UCRpc.RequireHost("Judge.Cancel")) CancelVerdict(judge);
                }
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Judge] HandleRpc failed: {e}"); }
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
                    int n = Mathf.Clamp(Mathf.RoundToInt(Count?.getFloat() ?? 1f), 1, 3);
                    var ids = new List<byte>();
                    while (ids.Count < n && candidates.Count > 0) {
                        int i = rnd.Next(candidates.Count);
                        ids.Add(candidates[i].PlayerId);
                        candidates.RemoveAt(i);
                    }
                    if (ids.Count > 0) SendSet(ids);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Judge] IntroEnd pick failed: {e}");
                }
            }
        }

        // ---- Overrule: request (judge) -> verdict (host) ----
        internal static void RequestOverrule(byte target) {
            var lp = PlayerControl.LocalPlayer;
            if (lp == null) return;
            if (AmHost()) { HostOverrule(lp.PlayerId, target); return; }
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubRequest);
                w.Write(target);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] overrule on {target} requested.");
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Judge] request failed: {e}"); }
        }

        /// <summary>Host: checks the request, announces the verdict and ends the voting with it.
        /// Returns false (and logs why) when it is refused.</summary>
        internal static bool HostOverrule(byte judgeId, byte targetId) {
            if (!AmHost()) return false;
            var hud = MeetingHud.Instance;
            var judge = Helpers.playerById(judgeId);
            var target = Helpers.playerById(targetId);
            string why = null;
            if (overruled) why = "another overrule came first";
            else if (hud == null || !VotingOpen(hud)) why = "voting is not open";
            else if (!IsJudge(judge)) why = "not a judge";
            else if (!StillPlainCrew(judge)) why = "the judge has another role now";
            else if (!Alive(judge)) why = "the judge is dead";
            else if (used.Contains(judgeId)) why = "overrule already used";
            else if (TasksMissing(judge) > 0) why = $"{TasksMissing(judge)} more task(s) needed";
            else if (!Alive(target) || targetId == judgeId) why = "invalid target";
            if (why != null) {
                RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] overrule {judgeId} -> {targetId} refused: {why}.");
                return false;
            }

            bool correct = IsEvil(target);
            byte exiledId = AlwaysEject() || correct ? targetId : judgeId;
            try {
                var w = UCRpc.Begin(RpcId);
                w.Write(SubVerdict);
                w.Write(judgeId);
                w.Write(targetId);
                w.Write(exiledId);
                w.Write(correct);
                AmongUsClient.Instance.FinishRpcImmediately(w);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Judge] verdict send failed: {e}"); }
            ApplyVerdict(judgeId, targetId, exiledId, correct);

            // The voting ends now. Only the judge's own "vote" is shown (on the target); every other
            // ballot counts as missed, so no vote icons stand on anyone else.
            var states = new Il2CppStructArray<MeetingHud.VoterState>(hud.playerStates.Length);
            for (int i = 0; i < hud.playerStates.Length; i++) {
                var pva = hud.playerStates[i];
                byte vote = pva.TargetPlayerId == judgeId ? targetId : pva.AmDead ? (byte)252 : (byte)254;
                states[i] = new MeetingHud.VoterState { VoterId = pva.TargetPlayerId, VotedForId = vote };
            }
            var exiled = GameData.Instance != null ? GameData.Instance.GetPlayerById(exiledId) : null;
            ownCall = true;
            try { hud.RpcVotingComplete(states, exiled, false); }
            catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Judge] ending the voting failed: {e}"); }
            finally { ownCall = false; }
            // If the voting is still open, the meeting did not end (an exception here or inside the call).
            // Take the verdict back on every client, or LateCountGuard would drop every count after it
            // and the meeting would hang. The judge keeps his Overrule for a later meeting.
            if (VotingOpen(hud)) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Judge] the voting did not end, verdict {judgeId} -> {targetId} taken back.");
                try {
                    var w = UCRpc.Begin(RpcId);
                    w.Write(SubCancel);
                    w.Write(judgeId);
                    AmongUsClient.Instance.FinishRpcImmediately(w);
                } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Judge] cancel send failed: {e}"); }
                CancelVerdict(judgeId);
                return false;
            }
            RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] verdict: judge {judgeId} -> {targetId} ({(correct ? "evil" : "not evil")}), ejected {exiledId}.");
            return true;
        }

        private static void ApplyVerdict(byte judgeId, byte targetId, byte exiledId, bool correct) {
            overruled = true;
            verdictJudge = judgeId;
            verdictTarget = targetId;
            verdictExiled = exiledId;
            verdictCorrect = correct;
            exilePending = true;
            used.Add(judgeId);
            armed = byte.MaxValue;
            HideButtons();
            // The results came first (the verdict packet was late): refund the swap and set the title now.
            if (resultsShown) {
                RestoreSwap();
                ShowTitle(MeetingHud.Instance);
            }
        }

        // every client: the host could not end the voting with the verdict
        private static void CancelVerdict(byte judgeId) {
            if (!overruled || verdictJudge != judgeId) return;
            ResetMeeting();
            used.Remove(judgeId);
            RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] verdict of {judgeId} taken back, the voting goes on.");
        }

        private static void ResetMeeting() {
            overruled = false;
            verdictJudge = verdictTarget = verdictExiled = byte.MaxValue;
            verdictCorrect = false;
            exilePending = false;
            resultsShown = false;
        }

        // Every client, whichever comes first (verdict or results): the swap of this meeting did nothing.
        // Sets the local Swapper back to his charges at the start of the meeting; never lowers them,
        // so a swap TOR already returned (guessed target) is not counted twice.
        private static void RestoreSwap() {
            try {
                var lp = PlayerControl.LocalPlayer;
                if (Swapper.swapper == null || lp == null || Swapper.swapper.PlayerId != lp.PlayerId) return;
                if (swapChargesAtStart < 0 || Swapper.charges >= swapChargesAtStart) return;
                Swapper.charges = swapChargesAtStart;
                VotingCompletePatch.refunds++;
                ShowRefund();
                RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] the swap was overruled, swap refunded ({Swapper.charges}).");
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Judge] swap refund failed: {e}"); }
        }

        private static void ShowTitle(MeetingHud hud) {
            try {
                if (!overruled || hud == null || hud.TitleText == null) return;
                hud.TitleText.text = $"<color=#{ColorUtility.ToHtmlStringRGB(Rgba.Lerp(Color, Rgba.white, 0.35f))}>{UCLocalization.Tr("uc.ui.judge.title")}</color>";
            } catch { }
        }

        // ---- Meeting: the gavel buttons of the local judge ----
        private static readonly Dictionary<byte, SpriteRenderer> buttons = new Dictionary<byte, SpriteRenderer>();
        private static byte armed = byte.MaxValue;
        internal static int ButtonCount => buttons.Count(kv => kv.Value != null && kv.Value.gameObject.activeSelf);

        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
        static class MeetingStartPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix(MeetingHud __instance) {
                try {
                    ResetMeeting();
                    swapChargesAtStart = Swapper.charges;
                    buttons.Clear();
                    armed = byte.MaxValue;
                    var lp = PlayerControl.LocalPlayer;
                    if (!IsJudge(lp) || !Alive(lp) || used.Contains(lp.PlayerId) || !StillPlainCrew(lp)) return;
                    float x = HandleGuesser.isGuesser(lp.PlayerId) ? -0.5f : -0.95f;
                    foreach (var pva in __instance.playerStates) {
                        if (pva == null || pva.AmDead || pva.TargetPlayerId == lp.PlayerId) continue;
                        if (!Alive(Helpers.playerById(pva.TargetPlayerId))) continue;
                        AddButton(pva, x);
                    }
                    Recolor(lp);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Judge] meeting UI failed: {e}");
                }
            }
        }

        private static void AddButton(PlayerVoteArea pva, float x) {
            var templateTr = pva.Buttons != null ? pva.Buttons.transform.Find("CancelButton") : null;
            if (templateTr == null) return;
            var go = UnityEngine.Object.Instantiate(templateTr.gameObject, pva.transform);
            go.name = "JudgeGavel";
            go.transform.localPosition = new Vector3(x, 0.03f, -1.3f);
            var r = go.GetComponent<SpriteRenderer>();
            // the cancel button draws its red disc on a child: only our own icon may show
            foreach (var sr in go.GetComponentsInChildren<SpriteRenderer>(true))
                if (sr != null && sr != r) sr.enabled = false;
            float templateWidth = r.sprite != null ? r.sprite.bounds.size.x : 0f;
            var sprite = GavelSprite();
            if (sprite != null) r.sprite = sprite;
            if (sprite != null && templateWidth > 0.01f && sprite.bounds.size.x > 0.01f) {
                float k = templateWidth * 0.95f / sprite.bounds.size.x;
                go.transform.localScale = new Vector3(go.transform.localScale.x * k, go.transform.localScale.y * k, 1f);
            }
            byte target = pva.TargetPlayerId;
            var button = go.GetComponent<PassiveButton>();
            button.OnClick.RemoveAllListeners();
            button.OnClick.AddListener((System.Action)(() => OnGavelClick(target)));
            buttons[target] = r;
        }

        // grey while locked, white when ready, the judge's colour on the armed one
        private static void Recolor(PlayerControl lp) {
            bool locked = TasksMissing(lp) > 0;
            foreach (var kv in buttons) {
                if (kv.Value == null) continue;
                kv.Value.SetTint(locked ? new Color(0.45f, 0.45f, 0.45f, 0.8f) : kv.Key == armed ? Color : Rgba.white);
            }
        }

        private static void HideButtons() {
            foreach (var kv in buttons) if (kv.Value != null) kv.Value.gameObject.SetActive(false);
        }

        /// <summary>First click arms the gavel on a player, the second click on the same player overrules.</summary>
        internal static void OnGavelClick(byte target) {
            try {
                var hud = MeetingHud.Instance;
                var lp = PlayerControl.LocalPlayer;
                if (hud == null || lp == null || !VotingOpen(hud) || overruled) return;
                if (!IsJudge(lp) || !Alive(lp) || used.Contains(lp.PlayerId) || !StillPlainCrew(lp)) return;
                int missing = TasksMissing(lp);
                if (missing > 0) {
                    hud.TitleText.text = UCLocalization.Tr("uc.ui.judge.locked", missing);
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] gavel locked ({missing} task(s) missing).");
                    return;
                }
                var p = Helpers.playerById(target);
                if (!Alive(p)) return;
                if (armed != target) {
                    armed = target;
                    hud.TitleText.text = UCLocalization.Tr("uc.ui.judge.confirm", p.Data.PlayerName);
                    Recolor(lp);
                    return;
                }
                armed = byte.MaxValue;
                RequestOverrule(target);
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Judge] gavel click failed: {e}");
            }
        }

        // A judge who dies in the meeting (guessed) loses the gavels; a task finished during the meeting
        // (some mods allow it) unlocks them.
        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Update))]
        static class MeetingTickPatch {
            private static float next;
            public static void Postfix(MeetingHud __instance) {
                try {
                    if (buttons.Count == 0 || Time.time < next) return;
                    next = Time.time + 0.25f;
                    var lp = UCFast.Me;
                    if (overruled || !Alive(lp) || __instance.state == MeetingHud.VoteStates.Results
                        || __instance.state == MeetingHud.VoteStates.Proceeding) { HideButtons(); return; }
                    foreach (var kv in buttons)
                        if (kv.Value.Exists() && kv.Value.IsOn() && !Alive(UCFast.Player(kv.Key)))
                            kv.Value.Show(false);
                    Recolor(lp);
                } catch { }
            }
        }

        // ---- The count itself ----
        // After an Overrule the host may still run TOR's count (a vote that arrives late makes
        // CheckForEndVoting fire during the results). HarmonyX runs every prefix, so TOR's count cannot
        // be stopped there; its RpcVotingComplete is dropped here instead (and the exiled cleared before
        // the Void's prefix looks at it).
        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.RpcVotingComplete))]
        static class LateCountGuard {
            internal static int dropped;
            [HarmonyPriority(Priority.First)]
            public static bool Prefix([HarmonyArgument(1)] ref NetworkedPlayerInfo exiled, [HarmonyArgument(2)] ref bool tie) {
                if (!overruled || ownCall) return true;
                dropped++;
                RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] a later vote count ({(exiled != null ? exiled.PlayerId.ToString() : "none")}) was dropped: the Judge already decided.");
                exiled = null;
                tie = false;
                return false;
            }
        }
        internal static int DroppedCounts => LateCountGuard.dropped;

        // Every client, before the results are drawn: a confirmed swap did nothing. Clear it so TOR's
        // PopulateResults does not slide the two portraits, and give the Swapper his charge back.
        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.VotingComplete))]
        static class VotingCompletePatch {
            internal static int refunds;
            public static void Prefix() {
                try {
                    if (!overruled) return;
                    RestoreSwap();
                    Swapper.playerId1 = Swapper.playerId2 = byte.MaxValue;
                } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Judge] swap reset failed: {e}"); }
            }

            public static void Postfix(MeetingHud __instance) {
                resultsShown = true;
                ShowTitle(__instance);
            }
        }
        internal static int SwapRefunds => VotingCompletePatch.refunds;

        // TOR's Swapper panel still read "Swaps: 0" / "Swapping!" after the refund (two-client test PJ2,
        // 13.12.): both texts are private statics of TOR's MeetingHudPatch, so they are set by reflection.
        private static System.Reflection.FieldInfo swapCountText, swapLabelText;
        private static void ShowRefund() {
            try {
                if (swapCountText == null) {
                    var t = AccessTools.TypeByName("TheOtherRoles.Patches.MeetingHudPatch");
                    swapCountText = AccessTools.Field(t, "meetingExtraButtonText");
                    swapLabelText = AccessTools.Field(t, "meetingExtraButtonLabel");
                }
                if (swapCountText?.GetValue(null) is TMPro.TextMeshPro count && count != null)
                    count.text = $"Swaps: {Swapper.charges}";
                if (swapLabelText?.GetValue(null) is TMPro.TextMeshPro label && label != null)
                    label.text = Helpers.cs(Rgba.Lerp(Color, Rgba.white, 0.35f), UCLocalization.Tr("uc.ui.judge.swap_back"));
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Judge] swap panel update failed: {e.Message}");
            }
        }

        // ---- The exile line ----
        // A second line under the one the game (and TOR's confirm-ejects text) already wrote, so the role
        // reveal settings of the lobby still apply and a sentence other mods put in front still fits. Priority.Last like the Void, after TOR's bookkeeping.
        internal static string LastExileLine = "";

        [HarmonyPatch(typeof(ExileController), nameof(ExileController.BeginForGameplay))]
        static class ExileBeginPatch {
            [HarmonyPriority(Priority.Last)]
            public static void Postfix(ExileController __instance) {
                try {
                    if (!exilePending || __instance == null) return;
                    exilePending = false;
                    string orig = __instance.completeString ?? "";
                    string targetName = Helpers.playerById(verdictTarget)?.Data?.PlayerName ?? "?";
                    __instance.completeString = verdictExiled == verdictTarget
                        ? UCLocalization.Tr("uc.ui.judge.exile_ok", orig)
                        : UCLocalization.Tr("uc.ui.judge.exile_wrong", targetName, orig);
                    LastExileLine = __instance.completeString;
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] exile line: {LastExileLine}");
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Judge] exile line failed: {e}");
                }
            }
        }

        // ---- The gavel icon (drawn once, no asset needed) ----
        private static Sprite gavel;

        private static float Seg(float px, float py, float ax, float ay, float bx, float by) {
            float vx = bx - ax, vy = by - ay;
            float t = Mathf.Clamp01(((px - ax) * vx + (py - ay) * vy) / (vx * vx + vy * vy));
            float dx = px - (ax + t * vx), dy = py - (ay + t * vy);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        internal static Sprite GavelSprite() {
            if (gavel != null) return gavel;
            try {
                const int S = 128;
                var tex = new Texture2D(S, S, TextureFormat.ARGB32, false) { filterMode = FilterMode.Bilinear };
                var px = new Color[S * S];
                var wood = new Color(0.62f, 0.36f, 0.18f);
                var woodDark = new Color(0.42f, 0.22f, 0.10f);
                var brass = new Color(0.95f, 0.76f, 0.30f);
                var ink = new Color(0.08f, 0.05f, 0.04f);
                // drawing coordinates (y down): handle from the lower left up to the head, head across it
                // in the upper right, sounding block at the lower right
                const float hx = 72f, hy = 56f;              // head centre
                const float dx = 0.7071f, dy = 0.7071f;      // head axis, square to the handle
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++) {
                        float handle = Seg(x, y, 20f, 108f, hx, hy) - 7f;
                        float head = Seg(x, y, hx - dx * 30f, hy - dy * 30f, hx + dx * 30f, hy + dy * 30f) - 17f;
                        float block = Seg(x, y, 80f, 112f, 116f, 112f) - 6f;    // sounding block
                        float sdf = Mathf.Min(Mathf.Min(handle, head), block);
                        // round parchment badge with a mahogany rim behind the gavel
                        float rr = Mathf.Sqrt((x - 63.5f) * (x - 63.5f) + (y - 63.5f) * (y - 63.5f));
                        Color c = new Color(0, 0, 0, 0);
                        if (rr < 62f) {
                            c = rr > 55f ? new Color(0.50f, 0.24f, 0.13f) : new Color(0.96f, 0.91f, 0.80f);
                            c.a = Mathf.Clamp01(62f - rr);
                        }
                        if (sdf < 0f) {
                            if (head < 0f) {
                                // brass bands near both ends of the head
                                float along = Mathf.Abs((x - hx) * dx + (y - hy) * dy);
                                c = along > 18f && along < 24f ? brass : (head < -11f ? wood : woodDark);
                            } else c = handle < 0f ? wood : woodDark;
                            if (sdf > -4f) c = ink;                  // outline
                            c.a = 1f;
                        } else if (sdf < 1.2f) {
                            c = Rgba.Lerp(ink, c, sdf / 1.2f); c.a = Mathf.Max(c.a, 1f - sdf / 1.2f);   // soft outer edge
                        }
                        // texture rows run bottom-up: flip so the drawing reads like the comment
                        px[(S - 1 - y) * S + x] = c;
                    }
                tex.SetPixels(px.ToIl2Cpp());
                tex.Apply(false, true);
                tex.hideFlags |= HideFlags.HideAndDontSave;
                gavel = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 150f);
                gavel.hideFlags |= HideFlags.HideAndDontSave;
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Judge] gavel sprite failed: {e}");
            }
            return gavel;
        }

        // ---- Role identity ----
        [HarmonyPatch(typeof(RoleInfo), nameof(RoleInfo.getRoleInfoForPlayer))]
        static class RoleInfoPatch {
            public static void Postfix(PlayerControl p, ref List<RoleInfo> __result) {
                try {
                    if (rawRoleInfo || !active || p.Gone() || __result == null || !IsJudge(p)) return;
                    // only over the plain Crewmate entry: with another role on top the Judge is gone
                    for (int i = 0; i < __result.Count; i++)
                        if (__result[i] != null && __result[i].roleId == RoleId.Crewmate) __result[i] = JudgeInfo();
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Judge] RoleInfo postfix failed: {e}");
                }
            }
        }

        // Every client: a role change runs TOR's erasePlayerRoles on the player first (Mixer, Jackal's
        // Sidekick, Eraser, Follower, Chance reassign). The Judge tag goes with it, Overrule included.
        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.erasePlayerRoles))]
        static class ErasePatch {
            public static void Postfix([HarmonyArgument(0)] byte playerId) {
                try {
                    if (!active) return;
                    var p = Helpers.playerById(playerId);
                    if (p != null && !p.canBeErased()) return;   // TOR refused the erase
                    if (RemoveJudge(playerId))
                        RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Judge] {p?.Data?.PlayerName ?? playerId.ToString()} lost the Judge role (role change).");
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Judge] erase postfix failed: {e}");
                }
            }
        }

        // ---- Resets ----
        private static void FullReset() {
            judges.Clear();
            used.Clear();
            ResetMeeting();
            swapChargesAtStart = -1;
            buttons.Clear();
            armed = byte.MaxValue;
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            public static void Postfix() => UCResetGuard.Run("Judge", FullReset);
        }

        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        static class LobbyResetPatch {
            public static void Postfix() => UCResetGuard.Run("Judge", FullReset);
        }
    }
}
