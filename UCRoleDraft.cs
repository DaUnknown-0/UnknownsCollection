// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * Role-Draft integration for the Unknown's Collection roles.
 *
 * TOR's RoleDraft lets each player pick a role from RoleInfo.allRoleInfos, filtered by FACTION and the
 * spawn settings, then assigns the pick via RPCProcedure.setRole(roleId, ...). Our roles are NOT real
 * RoleIds - they are tags layered over a plain Impostor / Crewmate, normally chosen by a random
 * promotion at IntroCutscene.OnDestroy. To make them DRAFTABLE without touching TOR source we:
 *
 *   1. add lightweight "draft entries" (own RoleInfo, sentinel RoleId 200-227) to RoleInfo.allRoleInfos
 *      for the duration of the intro, only while each role's full spawn gate is met. The RoleInfo COLOR
 *      decides the draft faction (RoleInfo.isImpostor == color == Palette.ImpostorRed), so impostor
 *      entries use ImpostorRed and crew entries use their own (non-red) colour -> they are offered to
 *      crewmates, not impostors;
 *   2. inject each entry's spawn rate into the draft's imp/crew settings (reflection, the patch class is
 *      internal to TOR) so the draft's availability + 100%-forcing maths respect the configured rate;
 *   3. intercept RPCProcedure.setRole for the sentinel ids (a prefix that marks the player as the role
 *      instead of running TOR's switch). setRole runs on every client via the draft RPC, so the mark is
 *      consistent everywhere - no extra sync needed; and
 *   4. suppress the random promotion while the draft runs (each role's IntroEnd checks DraftWillRun()).
 *
 * The entries are removed again at the end of the intro so they never leak into in-game systems.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TheOtherRoles;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsCollection {
    public static class UCRoleDraft {
        // Sentinel RoleId bytes - TOR's RoleId enum only runs 0..58, so 200+ are free and stable.
        public const byte TeslaDraftId = 200;
        public const byte SaboteurDraftId = 201;
        public const byte PoisonerDraftId = 202;
        public const byte SilencerDraftId = 203;
        public const byte IllusionistDraftId = 204;
        public const byte SiphonerDraftId = 205;
        public const byte WitnessDraftId = 206;
        public const byte BugDraftId = 207;
        public const byte ManiacDraftId = 208;
        public const byte FollowerDraftId = 209;
        public const byte ShadeDraftId = 210;
        public const byte CopycatDraftId = 211;
        public const byte ScoutDraftId = 212;
        public const byte BeaconDraftId = 213;
        public const byte CollectorDraftId = 214;
        public const byte ManipulatorDraftId = 215;
        // Paket W4: the 200-215 window the header talks about is FULL (16 roles, 200-215 all taken),
        // so the block simply continues upwards. Still perfectly safe: TOR's RoleId enum ends at
        // Shifter = 58 (RPC.cs:23-83), and the byte is only ever compared against our own constants -
        // 216/217 are as free and as stable as 200 was.
        public const byte WerewolfDraftId = 216;
        public const byte PelicanDraftId = 217;
        public const byte AuditorDraftId = 218;
        public const byte NecromancerDraftId = 219;
        public const byte StalkerDraftId = 220;
        public const byte KingDraftId = 221;
        public const byte ParamedicDraftId = 222;
        public const byte SurveyorDraftId = 223;
        public const byte HypnotistDraftId = 224;
        public const byte SkinwalkerDraftId = 225;
        public const byte MixerDraftId = 226;
        public const byte CursedPirateDraftId = 227;
        public const byte FakerDraftId = 229;      // 228 is taken by another mod, 230+ are modifier sentinels
        public const byte JudgeDraftId = 241;      // 230-240 are modifier/other sentinels
        public const byte BellringerDraftId = 242;
        public const byte MistweaverDraftId = 243;
        // NO Void entry: the Void is a MODIFIER (rides on top of a drafted role), like the Gambler.
        // NO Hunter entry, deliberately: the Hunter is not a rolled role at all. He is an EVENT inside
        // a Werewolf round - the living original Sheriff is promoted the moment the beast is the last
        // Impostor standing (Hunter.cs, host-authoritative trigger). He has no spawn rate to inject
        // into the draft's maths, no MarkFromDraft hook, and drafting him would mean handing somebody
        // "Hunter" who is not the Sheriff - which the whole role is built on. He is only listed in the
        // help menu and the guess grid (both gated on the Werewolf rate + Hunter Enabled).

        // ---- Draft entry table (all UC roles) ----
        private class Entry {
            public byte id;
            public RoleInfo info;
            public bool impostor;             // imp faction (ImpostorRed) vs crew faction
            public Func<CustomOption> rateOpt;
            public Func<CustomOption> minOpt;
            public Action<byte> mark;
            public Func<bool> gate;            // extra spawn condition (null = none)
        }

        private static List<Entry> entries;
        private static List<Entry> Entries() {
            if (entries != null) return entries;
            entries = new List<Entry> {
                Make(TeslaDraftId,       "Tesla",       Palette.ImpostorRed, "Charge two players and bring them together",
                     true,  () => Tesla.SpawnRate,       () => Tesla.SpawnMinPlayers,       Tesla.MarkFromDraft),
                Make(SaboteurDraftId,    "Saboteur",    Palette.ImpostorRed, "Sabotage a task or lay a trap",
                     true,  () => Saboteur.SpawnRate,    () => Saboteur.SpawnMinPlayers,    Saboteur.MarkFromDraft),
                Make(PoisonerDraftId,   "Poisoner",   Palette.ImpostorRed, "Your kills poison the reporter; the Medic can save them",
                     true,  () => Poisoner.SpawnRate,   () => Poisoner.SpawnMinPlayers,   Poisoner.MarkFromDraft),
                Make(SilencerDraftId,    "Silencer",    Palette.ImpostorRed, "Mute a player for the next meeting",
                     true,  () => Silencer.SpawnRate,    () => Silencer.SpawnMinPlayers,    Silencer.MarkFromDraft),
                Make(IllusionistDraftId, "Illusionist", Palette.ImpostorRed, "Record a path and replay it as an unkillable clone",
                     true,  () => Illusionist.SpawnRate, () => Illusionist.SpawnMinPlayers, Illusionist.MarkFromDraft),
                Make(SiphonerDraftId,    "Siphoner",    Siphoner.Color,      "Drain the Impostor's kill power by standing near them",
                     false, () => Siphoner.SpawnRate,    () => Siphoner.SpawnMinPlayers,    Siphoner.MarkFromDraft),
                Make(WitnessDraftId,     "Witness",     Witness.Color,       "Be the sole witness of a kill and expose the killer",
                     false, () => Witness.SpawnRate,     () => Witness.SpawnMinPlayers,     Witness.MarkFromDraft),
                Make(BugDraftId,         "Bug",         Bug.Color,           "Survive until the end to win alone",
                     false, () => Bug.SpawnRate,         () => Bug.SpawnMinPlayers,         Bug.MarkFromDraft),
                Make(ManiacDraftId,      "Maniac",      Palette.ImpostorRed, "Plant a bomb on a player that can be passed",
                     true,  () => Maniac.SpawnRate,      () => Maniac.SpawnMinPlayers,      Maniac.MarkFromDraft),
                Make(FollowerDraftId,    "Follower",    Follower.Color,      "Copy the role of the first player to die",
                     false, () => Follower.SpawnRate,    () => Follower.SpawnMinPlayers,    Follower.MarkFromDraft),
                Make(ShadeDraftId,       "Shade",       Palette.ImpostorRed, "Victim's body vanishes; others can find it by proximity",
                     true,  () => Shade.SpawnRate,       () => Shade.SpawnMinPlayers,       Shade.MarkFromDraft),
                Make(CopycatDraftId,     "Copycat",     Copycat.Color,       "Copy abilities you witness and win with the winners",
                     false, () => Copycat.SpawnRate,     () => Copycat.SpawnMinPlayers,     Copycat.MarkFromDraft),
                Make(ScoutDraftId,       "Scout",       Scout.Color,         "Go transparent and fast; lights don't affect you",
                     false, () => Scout.SpawnRate,       () => Scout.SpawnMinPlayers,       Scout.MarkFromDraft),
                Make(BeaconDraftId,      "Beacon",      Beacon.Color,        "Lights never affect you; crew shares your vision",
                     false, () => Beacon.SpawnRate,      () => Beacon.SpawnMinPlayers,      Beacon.MarkFromDraft),
                Make(CollectorDraftId,   "Collector",   Collector.Color,     "Find and collect the hidden relics to win alone",
                     false, () => Collector.SpawnRate,   () => Collector.SpawnMinPlayers,   Collector.MarkFromDraft),
                Make(ManipulatorDraftId, "Manipulator", Palette.ImpostorRed, "Make the ship's security devices lie",
                     true,  () => Manipulator.SpawnRate, () => Manipulator.SpawnMinPlayers, Manipulator.MarkFromDraft),
                Make(WerewolfDraftId,    "Werewolf",    Palette.ImpostorRed, "As the last Impostor, become the beast in the dark",
                     true,  () => Werewolf.SpawnRate,   () => Werewolf.SpawnMinPlayers,   Werewolf.MarkFromDraft,
                     Werewolf.MapHasLightsSabotage),
                // Neutral, but drafted from the CREW pool: the draft's faction filter is purely the
                // colour (ImpostorRed == impostor entry), and the Pelican is always promoted onto a
                // plain Crewmate - exactly like the Bug/Follower/Copycat/Collector entries above.
                Make(PelicanDraftId,     "Pelican",     Pelican.Color,       "Swallow them all and be the last one standing",
                     false, () => Pelican.SpawnRate,    () => Pelican.SpawnMinPlayers,    Pelican.MarkFromDraft),
                Make(AuditorDraftId,     "Auditor",     Palette.ImpostorRed, "Undo the tasks the crew completes",
                     true,  () => Auditor.SpawnRate,    () => Auditor.SpawnMinPlayers,    Auditor.MarkFromDraft),
                // Neutral over a plain Crewmate, drafted from the crew pool like Bug/Collector/Pelican.
                Make(NecromancerDraftId, "Necromancer", Necromancer.Color,   "Raise fresh corpses into your silent army",
                     false, () => Necromancer.SpawnRate, () => Necromancer.SpawnMinPlayers, Necromancer.MarkFromDraft),
                // Neutral over a plain Crewmate (crew pool); the host appoints the target right after the pick.
                Make(StalkerDraftId,     "Stalker",     Stalker.Color,       "Watch your target unseen, then strike",
                     false, () => Stalker.SpawnRate,    () => Stalker.SpawnMinPlayers,    Stalker.MarkFromDraft),
                Make(KingDraftId,        "King",        King.Color,          "No tasks, no powers - but you know your advisor's role",
                     false, () => King.SpawnRate,       () => King.SpawnMinPlayers,       King.MarkFromDraft),
                Make(ParamedicDraftId,   "Paramedic",   Paramedic.Color,     "Reach a fresh body in time and bring the victim back",
                     false, () => Paramedic.SpawnRate,  () => Paramedic.SpawnMinPlayers,  Paramedic.MarkFromDraft),
                Make(SurveyorDraftId,    "Surveyor",    Surveyor.Color,      "Mark rooms and always see how many players are inside",
                     false, () => Surveyor.SpawnRate,   () => Surveyor.SpawnMinPlayers,   Surveyor.MarkFromDraft),
                Make(HypnotistDraftId,   "Hypnotist",   Palette.ImpostorRed, "Hypnotize a player and steer their next vote",
                     true,  () => Hypnotist.SpawnRate,  () => Hypnotist.SpawnMinPlayers,  Hypnotist.MarkFromDraft),
                Make(SkinwalkerDraftId,  "Skinwalker",  Palette.ImpostorRed, "Wear your victim's skin and walk among them",
                     true,  () => Skinwalker.SpawnRate, () => Skinwalker.SpawnMinPlayers, Skinwalker.MarkFromDraft),
                Make(MixerDraftId,       "Mixer",       Mixer.Color,         "Mix a player: after the next meeting they get another role of their team",
                     false, () => Mixer.SpawnRate,      () => Mixer.SpawnMinPlayers,      Mixer.MarkFromDraft),
                // Only with a second Impostor: his whole ability is helping a living teammate.
                Make(CursedPirateDraftId, "Cursed Pirate", Palette.ImpostorRed, "Even dead, your spyglass shows your crew their prey",
                     true,  () => CursedPirate.SpawnRate, () => CursedPirate.SpawnMinPlayers, CursedPirate.MarkFromDraft,
                     CursedPirate.EnoughImpostors),
                Make(FakerDraftId,       "Faker",       Palette.ImpostorRed, "Lay a fake body and force a meeting",
                     true,  () => Faker.SpawnRate,      () => Faker.SpawnMinPlayers,      Faker.MarkFromDraft),
                Make(JudgeDraftId,       "Judge",       Judge.Color,         "Once per game: end a meeting and eject the player you choose",
                     false, () => Judge.SpawnRate,      () => Judge.SpawnMinPlayers,      Judge.MarkFromDraft),
                Make(BellringerDraftId,  "Bellringer",  Bellringer.Color,    "Hang bells: a kill near one rings it for everyone",
                     false, () => Bellringer.SpawnRate, () => Bellringer.SpawnMinPlayers, Bellringer.MarkFromDraft),
                Make(MistweaverDraftId,  "Mistweaver",  Palette.ImpostorRed, "Weave fog that blinds the crew inside it",
                     true,  () => Mistweaver.SpawnRate, () => Mistweaver.SpawnMinPlayers, Mistweaver.MarkFromDraft),
            };
            return entries;
        }

        // UC's neutrals count against TOR's "Maximum Neutral Roles" in the draft, as in the random
        // picks (UCPromotion.RunPicks); as crew entries they used to slip past it (User 04.10.).
        private static readonly HashSet<string> NeutralEntries = new() {
            "Bug", "Follower", "Copycat", "Collector", "Pelican", "Necromancer", "Stalker",
        };

        private static Entry Make(byte id, string name, UnityEngine.Color color, string desc, bool impostor,
                                  Func<CustomOption> rateOpt, Func<CustomOption> minOpt, Action<byte> mark, Func<bool> gate = null) {
            return new Entry {
                id = id,
                info = new RoleInfo(name, color, desc, desc, (RoleId)id, NeutralEntries.Contains(name)),
                impostor = impostor,
                rateOpt = rateOpt,
                minOpt = minOpt,
                mark = mark,
                gate = gate,
            };
        }

        // Whether the Role Draft is the active assignment path (the draft option alone is sufficient
        // here; other gamemodes don't assign TOR roles, so our roles simply won't appear there).
        public static bool DraftWillRun() {
            try { return CustomOptionHolder.isDraftMode != null && CustomOptionHolder.isDraftMode.getBool(); }
            catch { return false; }
        }

        private static int PlayerCount() {
            int n = 0;
            foreach (PlayerControl p in PlayerControl.AllPlayerControls)
                if (p != null && p.Data != null && !p.Data.Disconnected) n++;
            return n;
        }

        // A role is draftable only when its full spawn gate is met: draft on, everyone has the mod,
        // rate > 0, AND the lobby is at least its "Minimum Players To Spawn".
        private static bool Draftable(Entry e) {
            var rate = e.rateOpt();
            var min = e.minOpt();
            return DraftWillRun() && TeslaVersionHandshake.EveryoneHasMod()
                   && rate != null && rate.getSelection() > 0
                   && PlayerCount() >= (min != null ? min.getFloat() : 6f)
                   && (e.gate == null || SafeGate(e.gate));
        }

        private static bool SafeGate(Func<bool> gate) {
            try { return gate(); } catch { return false; }
        }

        // Add/remove each entry from the draft list to match its current draftability.
        private static void SyncEntries() {
            foreach (var e in Entries()) SetEntry(e.info, Draftable(e), e.info.name);
        }

        private static void SetEntry(RoleInfo ri, bool want, string name) {
            try {
                bool has = RoleInfo.allRoleInfos.Contains(ri);
                if (want && !has) {
                    RoleInfo.allRoleInfos.Add(ri);
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[UCRoleDraft] {name} added to draft list.");
                } else if (!want && has) {
                    RoleInfo.allRoleInfos.Remove(ri);
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[UCRoleDraft] SetEntry({name}) failed: {e}");
            }
        }

        // Unconditionally drop all entries (end of intro / reset).
        private static void RemoveAll() {
            try {
                foreach (var e in Entries())
                    if (e.info != null) RoleInfo.allRoleInfos.Remove(e.info);
            } catch { }
        }

        // The Role Draft keys availability AND the 100%-forcing logic on RoleManagerSelectRolesPatch's
        // imp/crew/neutral settings (RoleId -> rate). Our sentinel roles aren't there by default, so this
        // postfix injects their spawn rate into the matching faction dictionary (imp for impostor roles,
        // crew for crew roles), including a 100% force. Reflection-based: the patch class is internal.
        public static void PatchDraftData(Harmony harmony) {
            CaptureTorEntries();   // plugin load: allRoleInfos is still TOR's own list
            try {
                var t = typeof(CustomOption).Assembly.GetType("TheOtherRoles.Patches.RoleManagerSelectRolesPatch");
                var m = t?.GetMethod("getRoleAssignmentData", BindingFlags.Public | BindingFlags.Static);
                if (m == null) {
                    UnknownsCollectionPlugin.Logger?.LogWarning("[UCRoleDraft] getRoleAssignmentData not found - draft rate injection disabled.");
                    return;
                }
                var post = typeof(UCRoleDraft).GetMethod(nameof(InjectDraftRates), BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(m, postfix: new HarmonyMethod(post));
                UnknownsCollectionPlugin.Logger?.LogInfo("[UCRoleDraft] Draft rate injection patched.");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[UCRoleDraft] PatchDraftData failed: {e}");
            }
        }

        // Postfix on RoleManagerSelectRolesPatch.getRoleAssignmentData. __result is the (internal-nested)
        // RoleAssignmentData; its public impSettings / crewSettings fields are managed dictionaries.
        //
        // IMPORTANT: this postfix must NEVER touch RoleInfo.allRoleInfos (Add/Remove). getRoleAssignmentData()
        // is called by TOR from inside "foreach (RoleInfo roleInfo in RoleInfo.allRoleInfos)" loops - both
        // the draft's own pick loop (RoleDraft.CoSelectRoles) and the Guesser shot-list build (guesserOnClick,
        // MeetingPatch.cs) call it once per iterated role. Mutating allRoleInfos here (as SyncEntries() used
        // to) throws "Collection was modified" on whichever loop happens to be running. impSettings/crewSettings
        // however are plain local dictionaries freshly created per call, not the enumerated collection, so
        // mutating THEM is always safe. Membership in allRoleInfos is instead kept in sync exactly once, from
        // ShowTeamPatch.Prefix below - that runs before IntroCutscene.ShowTeam's body (and therefore strictly
        // before RoleDraft's pick loop starts enumerating), so it never overlaps a live foreach over the list.
        public static void InjectDraftRates(object __result) {
            try {
                if (__result == null || !DraftWillRun()) return;
                var impField = __result.GetType().GetField("impSettings");
                var crewField = __result.GetType().GetField("crewSettings");
                var imp = impField?.GetValue(__result) as Dictionary<byte, int>;
                var crew = crewField?.GetValue(__result) as Dictionary<byte, int>;
                if (imp == null && crew == null) return;

                foreach (var e in Entries()) {
                    var dict = e.impostor ? imp : crew;
                    if (dict == null) continue;
                    // Already given out this draft -> rate 0, NOT Remove: TOR's availability filter
                    // only skips a role when its settings entry EXISTS with value 0. This is our own
                    // no-repeat layer on top of TOR's alreadyPicked (which is skipped on any client
                    // where receivePick dies before its Add - see SetRolePatch below).
                    if (pickedBy.ContainsKey(e.id)) dict[e.id] = 0;
                    else if (Draftable(e)) dict[e.id] = e.rateOpt().getSelection();
                    else dict.Remove(e.id);
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[UCRoleDraft] InjectDraftRates failed: {e}");
            }
        }

        // True while the intro cutscene (and therefore a potential draft) is on screen. Set/cleared by
        // the ShowTeam/OnDestroy patches below; used by the showFlash guard.
        private static bool introActive;

        // Our own record of which sentinel roles were picked this draft (roleId -> playerId). TOR's
        // alreadyPicked would normally prevent repeats, but its Add sits AFTER the setRole call in
        // RoleDraft.receivePick - any exception on that path skips it on that client and the role is
        // offered again (observed in playtests: two players ended up as the Bug). This dictionary is
        // filled in SetRolePatch BEFORE the mark runs, feeds the rate-0 filter in InjectDraftRates,
        // and doubles as the first-wins guard against a duplicate pick actually re-assigning the role.
        private static readonly Dictionary<byte, byte> pickedBy = new();

        /*
         * TOR's draft offers EVERYTHING in allRoleInfos. Guess-grid entries live there too, for
         * meetings: UC's in-round RoleInfos (UCGuesser), the Hunter, UTS' Revenger. Their removal
         * hangs on MeetingHud.Close / resetVariables postfixes, and when one of those is skipped
         * (HarmonyX drops the remaining postfixes after a throw) the entry is still there at the next
         * draft: the Hunter and the Revenger were offered as picks (User 2026-10-02), with
         * RoleId.Sheriff / RoleId.Lover behind them.
         * So right before the draft the list is cut back to TOR's own entries (captured at plugin
         * load, before any mod touched it) plus our draft entries. The guess entries come back on
         * their own: UTS re-adds the Revenger at the intro end, UCGuesser at every meeting start.
         */
        private static List<RoleInfo> torEntries;

        public static void CaptureTorEntries() {
            try { torEntries ??= new List<RoleInfo>(RoleInfo.allRoleInfos); }
            catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[UCRoleDraft] capture failed: {e}"); }
        }

        private static void PurgeForeignEntries() {
            try {
                Hunter.RestoreRoleInfos();   // a Hunter guess-grid swap that never got undone
                if (torEntries == null || torEntries.Count == 0) return;
                var keep = new HashSet<RoleInfo>(torEntries);
                foreach (var e in Entries()) keep.Add(e.info);
                var foreign = RoleInfo.allRoleInfos.Where(ri => ri != null && !keep.Contains(ri)).ToList();
                if (foreign.Count == 0) return;
                foreach (var ri in foreign) RoleInfo.allRoleInfos.Remove(ri);
                UnknownsCollectionPlugin.Logger?.LogWarning(
                    $"[UCRoleDraft] removed {foreign.Count} non-draftable entr(y/ies) before the draft: {string.Join(", ", foreign.Select(r => r.name))}");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[UCRoleDraft] pre-draft cleanup failed: {e}");
            }
        }

        // Add the draft entries just before the team/role-draft intro builds its role list. This is the
        // ONLY place allRoleInfos membership is synced: it runs as a Prefix, i.e. before ShowTeam's body
        // (and thus before RoleDraft's postfix-chained CoSelectRoles coroutine even exists), so there is
        // no live "foreach (... in RoleInfo.allRoleInfos)" it could ever collide with.
        [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.ShowTeam))]
        static class ShowTeamPatch {
            public static void Prefix() {
                introActive = true;
                pickedBy.Clear(); // fresh draft, fresh no-repeat record
                if (DraftWillRun()) {
                    PurgeForeignEntries();
                    SyncEntries();
                }
            }
        }

        // Remove them once the intro ends (after CoSelectRoles has finished enumerating and returned), so
        // they never leak into in-game systems.
        [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy))]
        static class OnDestroyPatch {
            [HarmonyPriority(Priority.First)]  // before the role random-pick postfixes
            public static void Postfix() { introActive = false; RemoveAll(); }
        }

        // Safety: also drop them on a full reset.
        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            // Cheap state first, RemoveAll (which mutates TOR's allRoleInfos) last, so a throw in
            // there cannot leave the draft flagged as still running. See UCResetGuard.cs.
            public static void Postfix() => UCResetGuard.Run("UCRoleDraft", () => {
                introActive = false;
                pickedBy.Clear();
                RemoveAll();
            });
        }

        // GLOBAL flash guard while the draft intro is on screen. Helpers.showFlash disables
        // HudManager.FullScreen when its fade ends - the very renderer TOR's Role Draft uses as its
        // black backdrop (it only re-sets the COLOR each frame, never re-enables it). ANY flash fired
        // during a draft therefore permanently cuts the blackscreen and exposes the game world/HUD
        // behind the draft UI. The generic UCRevealFx cue is already suppressed for draft picks
        // (SuppressRevealForDraftPick), but roles with bespoke promote cues (e.g. Tesla's "You are THE
        // TESLA!" flash in ApplySetTesla) - and any future/foreign flash source - go through here, so
        // block them ALL at the source for the duration of the draft intro. Random (non-draft)
        // promotions at IntroCutscene.OnDestroy are unaffected: introActive is already false there.
        [HarmonyPatch(typeof(Helpers), nameof(Helpers.showFlash))]
        static class ShowFlashDraftGuardPatch {
            public static bool Prefix() {
                if (!(introActive && DraftWillRun())) return true;
                RoundLog.Info(UnknownsCollectionPlugin.Logger, "[UCRoleDraft] showFlash suppressed (Role Draft on screen).");
                return false;
            }
        }

        // Intercept the draft pick for our sentinel roles: mark the player as that UC role instead of
        // running TOR's setRole switch (which has no case for these ids). Runs on every client.
        // The mark() runs with the UCRevealFx promotion cue suppressed: its screen flash would disable
        // HudManager.FullScreen at flash end - the renderer the Role Draft uses as its black backdrop -
        // and permanently cut the draft's blackscreen (see UCPromotion.SuppressRevealForDraftPick).
        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.setRole))]
        static class SetRolePatch {
            [HarmonyPriority(Priority.High)]
            public static bool Prefix(byte roleId, byte playerId) {
                foreach (var e in Entries())
                    if (roleId == e.id) {
                        // First-wins: a duplicate pick for an already-assigned single-slot role must
                        // never re-assign it to a second player (the statics would silently overwrite
                        // the first winner). Deterministic on every client - the pick RPCs arrive in
                        // the same order everywhere.
                        if (pickedBy.TryGetValue(roleId, out byte firstPlayer) && firstPlayer != playerId) {
                            UnknownsCollectionPlugin.Logger?.LogWarning(
                                $"[UCRoleDraft] Duplicate draft pick for role id {roleId} by player {playerId} " +
                                $"ignored - already assigned to player {firstPlayer}.");
                            return false;
                        }
                        // Record BEFORE the mark: even if the mark throws, this client keeps knowing
                        // the role is gone (feeds the rate-0 filter in InjectDraftRates).
                        pickedBy[roleId] = playerId;

                        // The mark must NEVER throw out of here: this prefix runs inside TOR's
                        // RoleDraft.receivePick, and an escaping exception would skip its
                        // alreadyPicked.Add - the role would then be offered AGAIN to later pickers.
                        UCPromotion.SuppressRevealForDraftPick = true;
                        try { e.mark(playerId); }
                        catch (Exception ex) {
                            UnknownsCollectionPlugin.Logger?.LogError($"[UCRoleDraft] mark({e.info?.name}) failed: {ex}");
                        }
                        finally { UCPromotion.SuppressRevealForDraftPick = false; }
                        return false;
                    }
                return true;
            }
        }
    }
}
