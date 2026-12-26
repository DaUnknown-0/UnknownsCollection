// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * The Werewolf (Impostor) - Paket W, Stufe 1: the ALPHA MODE.
 *
 * A normal TOR Impostor is silently promoted to "The Werewolf" at game start (host-authoritative pick,
 * broadcast on the shared UC channel, module byte 211). For most of the round he is an ordinary
 * Impostor. His power is a single, conditional endgame move:
 *
 *   CHARGE   A countdown (option 1555) ticks down ONLY while the Lights sabotage is active. Fixing the
 *            lights pauses it (default) or resets it to full (option 1559). At zero the beast is ready.
 *   GATE     He may only transform while he is the LAST living Impostor (option 1513; the Spy can be
 *            counted as one, option 1514). The whole role is therefore a comeback mechanic, not an
 *            opener.
 *   WOLF     Transforming starts Y seconds (option 1556) of WOLF DARKNESS:
 *            - nobody can fix the lights (SwitchMinigame closes itself),
 *            - EVERY player is reduced to a real TORCH: a light radius (option 1515 - infinite, or
 *              2.0x down to 0.5x of the standard crew sight) AND the Lighter's directional flashlight
 *              cone - except the werewolf (full impostor vision, never less than the torch),
 *              the Lighter (keeps his own) and the dead,
 *            - the wolf is faster (1554) and kills faster (1553),
 *            - everyone SEES the beast: after a short pitch-black beat (the Camouflager look) the
 *              werewolf wears the full-body "Werewolf" custom hat as his entire look, at 1.5x
 *              player scale (WerewolfFx owns the pixels, UCHats locks the hat away from the
 *              lobby wardrobe while the role is enabled),
 *            - his victims are marked with a public blood ring - the forensic price of the power.
 *            The form ends by itself after Y, at meeting start and at the werewolf's death; the charge
 *            then restarts from full.
 *   SILVER   Silver is the beast's weakness (option 1557: Wounds / Kills / No effect). Who does what,
 *            as decided by the user on 2026-07-25:
 *              HUNTER   - always kills, in either form and in every mode. Killing the beast is the
 *                         entire reason the crew promoted him; the toughness below is what he exists
 *                         to overcome.
 *              SHERIFF  - kills the wolf in HUMAN form (TOR's own path, untouched). Against the WOLF
 *                         form his shot is survivable ONCE PER GAME: it wounds instead of killing
 *                         (forced revert + slow + kill cooldown to max + the charge starts over).
 *                         The next sheriff bullet kills. Mode "Kills" removes this exception.
 *              TRAPS    - Trapper (1518) and the UC Saboteur's traps (1519) always WOUND, never kill,
 *                         and never consume the toughness: a trap is iron, not silver, and the trapper
 *                         cannot know who walks into it. Mode "No effect" disables them.
 *              HANDCUFFS- the Deputy's cuffs force him back into human shape (1482), independent of
 *                         1557 - being restrained is not silver damage.
 *
 * WHY THE PATCHES LOOK LIKE THEY DO
 * ---------------------------------
 *  - CalculateLightRadius is a POSTFIX. TOR already owns that method with a Prefix that returns false
 *    (ShipStatusPatch.cs:17-81, the Trickster branch at :55 is the precedent for forcing darkness on
 *    everyone). Under HarmonyX every prefix runs and `false` only skips the ORIGINAL - a second prefix
 *    could never win against TOR's, a postfix always does.
 *  - The flashlight CONE is two more postfixes, on PlayerControl.IsFlashlightEnabled and
 *    PlayerControl.AdjustLighting - the exact pair TOR uses for the Lighter (PlayerControlPatch.cs:
 *    1463-1488), whose prefixes both return false and hard-code "only the Lighter". A radius alone is
 *    not a flashlight: it just shrinks the circle (and during a lights sabotage it would even make the
 *    crew's circle BIGGER than it already is). The cone is purely local state - it never leaves the
 *    client whose light it is - and is edge-triggered from the per-frame driver, because AU calls
 *    AdjustLighting on its own schedule only.
 *  - SwitchMinigame.Begin is a POSTFIX that calls Close(), byte-for-byte the shape TOR uses for the
 *    Swapper (UsablesPatch.cs:295-303), so the two coexist instead of fighting.
 *  - The vent block is a POSTFIX on Vent.CanUse (setting canUse/couldUse to false), NOT a prefix on
 *    Vent.Use: TOR's Vent.Use prefix performs the venting itself and returns false, so a competing
 *    prefix there would be pointless. TOR's own Vent.Use prefix asks CanUse first, so the block lands.
 *  - The sheriff's shot is suppressed with a PREFIX on RPCProcedure.uncheckedMurderPlayer - the one
 *    funnel every TOR field kill passes through (Buttons.cs:413-418 sends it, RPC.cs:480 executes it).
 *    That RPC arrives on every client with identical arguments, so the "this hit only wounds" verdict
 *    is deterministic everywhere and needs no extra round trip (waiting for one would let the murder
 *    happen on the clients that already processed the RPC).
 *  - Kill timers go through PlayerControl.SetKillTimer, which TOR clamps to the configured maximum
 *    (PlayerControlPatch.cs:1348-1361) - every value we set is BELOW that clamp, so it always lands.
 *
 *   HOWL     A SECOND button next to the transformation (option 1780, on by default; it is not a
 *            replacement): spends the same charge on a shorter night (option 1781, % of the wolf
 *            form) in which the crew walks with torches while he stays in human shape. It is a bluff:
 *            sounds, music, darkness, cuffs and end are the transformation's own. His fellow
 *            Impostors keep their sight in either night.
 *   MAPS     Without a Lights sabotage (Fungle, any map with no Electrical switch system) nothing
 *            ever charges: the role is not handed out there (audit 04.10.), random pick and draft.
 *
 * Options: 1551-1559 (core), 1513-1519 (spillover), 1482 (deputy), 1509 (Bait), 1780-1781 (howl),
 * 1784 (earliest transformation round).
 * See ID-Registry.md.
 * RPC: module byte 211 on UCRpc.CallId 230. Subtypes: SubSetWerewolf=0, SubSetForm=1, SubWound=2,
 * SubSetHunter=3 (Hunter.cs) - Paket W2 (the Hunter) is the Sheriff's endgame counter-move against the
 * Werewolf, so it shares this module byte instead of claiming a new one (see Hunter.cs's own header for
 * the full role). This file's own additions for W2: IsLastImpostor is now PUBLIC (Hunter's trigger
 * reuses the exact same "am I the last impostor standing" probe the wolf's own transform gate uses),
 * BeginRpc is INTERNAL (Hunter.cs sends its subtype through it), HandleModuleRpc's switch dispatches
 * SubSetHunter to Hunter.ApplySetHunter, and SilverBulletPatch now also recognizes a shot fired by the
 * Hunter (who may no longer be Sheriff.sheriff after a deputy promotion) and arms WerewolfFx's one-shot
 * death sequence on a LETHAL wolf-form hit.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Hazel;
using UnityEngine;
using AmongUs.GameOptions;
using TheOtherRoles;
using TheOtherRoles.Utilities;
using static TheOtherRoles.TheOtherRoles;
using Types = TheOtherRoles.CustomOption.CustomOptionType;

namespace UnknownsCollection {
    public static class Werewolf {
        // ---- Theme ----
        public static readonly UnityEngine.Color Color = Palette.ImpostorRed;

        // ---- Options (core 1551-1559) ----
        public static CustomOption SpawnRate;              // 1551 (header, rates)
        public static CustomOption SpawnMinPlayers;        // 1552
        public static CustomOption KillCooldownReduction;  // 1553 (%)
        public static CustomOption SpeedMultiplier;        // 1554
        public static CustomOption ChargeTime;             // 1555 (s, only counts down in darkness)
        public static CustomOption FormDuration;           // 1556 (s)
        public static CustomOption SilverInteraction;      // 1557 (Kills / Wounds / Off)
        public static CustomOption HowlOnTransform;        // 1558
        public static CustomOption ChargeResetOnLightsFix; // 1559
        // ---- Options (spillover 1513-1519 + 1482) ----
        public static CustomOption OnlyAsLastImpostor;     // 1513
        public static CustomOption EarliestRound;          // 1784 - no transformation/howl before this round
        private static int meetingsHeld;                   // meetings of this game (round = meetings + 1)
        public static CustomOption SpyCountsAsImpostor;    // 1514
        public static CustomOption FlashlightRadius;       // 1515 (choice: infinite / 2.0x .. 0.5x)
        public static CustomOption WolfFormRestrictions;   // 1516
        public static CustomOption ExhaustionSlow;         // 1517
        public static CustomOption TrapperTrapWounds;      // 1518
        public static CustomOption SaboteurTrapWounds;     // 1519
        public static CustomOption IgnoreBaitInWolfForm;   // 1509
        public static CustomOption DeputyHandcuffsRevert;  // 1482
        // ---- Options (howl, 1780-1781) ----
        public static CustomOption HowlEnabled;            // 1780
        public static CustomOption HowlDurationPercent;    // 1781 (% of the wolf form duration)

        // ---- Runtime state ----
        public static PlayerControl werewolf;
        public static bool active;
        // Synced on every client (SubSetForm): drives the skin, the darkness, the fix block and the
        // blood rings, so all of those need no separate RPC of their own.
        public static bool wolfForm;
        // Has the beast shown itself at least once this game? The Hunter waits for that (User 04.10.):
        // with a single Impostor the Werewolf is the last one from the first second, and the Sheriff
        // used to become the Hunter before anything had happened.
        public static bool everTransformed;
        private static float formEndTime;
        // The HOWL (User 2026-10-02): the alternative to transforming. In human shape, with the
        // lights out and a full charge, he howls: everyone hears it, and for a share of the wolf form
        // duration (50 % by default) the lamp night of the wolf form falls - every crewmate on his
        // torch, nobody can fix the lights - but the wolf stays human: no look, no speed, no faster
        // kills, no blood rings, no silver weakness. Not gated on "last impostor": that is the point of
        // having an alternative. His fellow Impostors keep their own sight. Synced like the form.
        public static bool howlNight;
        private static float howlEndTime;
        // Which of the 7 wolf-form music variants this round uses. Picked by the host in the very same
        // RPC that assigns the role, so the whole lobby shares one musical identity for the round.
        private static int musicVariant;

        // Owner-client only (the werewolf's own client is the authority for its own timers).
        private static float chargeLeft;
        private static bool lightsWereOut;
        private static bool chargeReadyAnnounced;
        private static AudioSource heartbeatSource;
        // Throttle for the heartbeat (re)acquire attempt in TickCharge: PlayWerewolfHeartbeatLoop can
        // return null (e.g. UCAssets.GetClip failed to load the clip), and heartbeatSource staying null
        // used to make TickCharge retry EVERY frame - a full asset-load attempt per frame while it kept
        // failing. 0f means "try on the next TickCharge call".
        private static float nextHeartbeatTry;

        // Silver bookkeeping. silverHitsTaken counts SHERIFF hits that landed on the WOLF form, per
        // GAME (decision: "the beast is tough ONCE" - a wolf that already carries a silver wound dies
        // to the next bullet even after reverting and transforming again). Trap wounds deliberately do
        // NOT consume the toughness: options 1518/1519 promise a wound, so they always wound.
        private static int silverHitsTaken;
        private static float lastWoundTime = -99f;
        private static float woundSlowUntil;
        private static float exhaustSlowUntil;

        // Speed handling: a velocity multiply, no bookkeeping at all (AUDIT-2026-08-23, M-6).
        //
        // This used to assign MyPhysics.Speed outright and keep two fields (speedBase, appliedMult)
        // to be able to undo it - and that undo was the whole problem. MyPhysics.Speed is ONE global
        // float per player and three effects assigned it: this form, the Scout ability and the
        // Poltergeist hex. Every absolute write captures whatever the field currently holds, which
        // may already be another effect's product, so a hex cast during wolf form got rebased into
        // speedBase and stayed as a permanent floor after reverting - a frame-dependent race nobody
        // could reproduce on demand. A round that ended in wolf form could leave a doubled base speed
        // behind entirely, which is what the earlier RestoreSpeed fix was patching around.
        //
        // The multiplier is now applied to body.velocity per tick and NOTHING is stored: no base to
        // capture, no restore to get wrong, no order dependency between the three effects. See
        // SpeedMultNow and the two FixedUpdate patches at the bottom of this file.

        private static TheOtherRoles.Objects.CustomButton transformButton;
        private static TheOtherRoles.Objects.CustomButton howlButton;

        // ---- Constants ----
        private const float WoundSlowFactor = 0.8f;
        private const float WoundSlowSecs = 10f;
        private const float ExhaustSlowFactor = 0.85f;
        private const float ExhaustSlowSecs = 5f;
        private const float MusicVolume = 0.55f;
        private const int MusicVariants = 7;   // werewolf_form_music + music2..music7
        private const string MusicCue = "werewolf_form";
        private const int MusicPriority = 50;  // per WEREWOLF_PLAN.md §11.2 (reactor 100 wins over us)

        // ---- Custom RPC subtypes: module byte 211 in the shared UC channel (UCRpc.CallId = 230) ----
        private const byte RpcId = UnknownsCollectionPlugin.WerewolfRpcId;
        private const byte SubSetWerewolf = 0;  // playerId, musicVariant
        private const byte SubSetForm = 1;      // wolf(byte 0/1), seconds(float)
        private const byte SubWound = 2;        // (no payload - the wolf is the only possible victim)
        private const byte SubSilverVerdict = 4; // sourceId, kill(0/1), showAnimation  host -> everyone (3 = Hunter)
        private const byte SubSetHowl = 5;      // on(byte 0/1), seconds(float)        the werewolf -> everyone

        // ---- Role identity ----
        private static RoleInfo werewolfInfo;
        public static RoleInfo WerewolfInfo() => werewolfInfo ??= new RoleInfo(
            "Werewolf", Color, "As the last Impostor, become the beast in the dark",
            "As the last Impostor, become the beast in the dark", RoleId.Impostor);

        public static void CreateOptions() {
            try {
                SpawnRate = CustomOption.Create(1551, Types.Impostor, "Werewolf",
                    CustomOptionHolder.rates, null, true);
                SpawnMinPlayers = CustomOption.Create(1552, Types.Impostor, "Werewolf Minimum Players To Spawn",
                    6f, 4f, 15f, 1f, SpawnRate);
                KillCooldownReduction = CustomOption.Create(1553, Types.Impostor, "Wolf Kill Cooldown Reduction (%)",
                    30f, 0f, 75f, 5f, SpawnRate);
                // Percent, not a 1.0-2.0 factor: TOR builds slider values with
                // "for (float s = min; s <= max; s += step)" (CustomOptions.cs:85), and 0.1 has no
                // exact float representation - the accumulated error surfaced in the menu as
                // "1,4000001". Whole percent steps are exact, and the label already says "%".
                SpeedMultiplier = CustomOption.Create(1554, Types.Impostor, "Wolf Speed Multiplier (%)",
                    140f, 100f, 200f, 5f, SpawnRate);
                ChargeTime = CustomOption.Create(1555, Types.Impostor, "Alpha Charge Time In Darkness (s)",
                    8f, 3f, 30f, 1f, SpawnRate);
                FormDuration = CustomOption.Create(1556, Types.Impostor, "Wolf Form Duration (s)",
                    12f, 5f, 30f, 1f, SpawnRate);
                // The string-choice overload of CustomOption.Create always defaults to index 0
                // (CustomOptions.cs:78 passes "" as the default value), so the wanted default -
                // "Wounds" - is simply listed FIRST instead of patching defaultSelection after the
                // config entry has already been bound. The choice texts are deliberately verbose:
                // UCLocalization matches selection strings by their English TEXT across all uc.* keys,
                // so a bare "Off" here would silently re-translate every bool option in the mod.
                SilverInteraction = CustomOption.Create(1557, Types.Impostor, "Silver Interaction",
                    new string[] { "Wounds The Wolf", "Kills The Wolf", "No Silver Effect" }, SpawnRate);
                HowlOnTransform = CustomOption.Create(1558, Types.Impostor, "Howl On Transform",
                    true, SpawnRate);
                ChargeResetOnLightsFix = CustomOption.Create(1559, Types.Impostor, "Charge Reset On Lights Fix",
                    false, SpawnRate);

                OnlyAsLastImpostor = CustomOption.Create(1513, Types.Impostor, "Only As Last Impostor",
                    true, SpawnRate);
                // The comeback timing as its own visible option (User 2026-10-04, Fable review) instead
                // of a hidden extra rule for one-impostor lobbies: with one impostor he is the last one
                // from the start, which is what "Only As Last Impostor" says. Round 1 = before the
                // first meeting.
                EarliestRound = CustomOption.Create(1784, Types.Impostor, "Earliest Transformation Round",
                    1f, 1f, 5f, 1f, SpawnRate);
                SpyCountsAsImpostor = CustomOption.Create(1514, Types.Impostor, "Spy Counts As Impostor",
                    false, SpawnRate);
                // Option 1515 is a CHOICE list, not a numeric slider: the wanted range ("infinite,
                // then 2x down to 0.5x of the standard sight") has a special value at one end that no
                // min/max/step slider can express. It is created through the CONSTRUCTOR instead of
                // CustomOption.Create, because the string overload always defaults to index 0
                // (CustomOptions.cs:80 passes "" as the default value) and index 0 is "Infinite" here -
                // the constructor is public and takes the default value directly, so the list can keep
                // the user's own order without the "list the default first" trick option 1557 needs.
                FlashlightRadius = new CustomOption(1515, Types.Impostor, "Flashlight Radius For Everyone",
                    FlashlightChoices, FlashlightChoices[DefaultFlashlightIndex], SpawnRate, false);
                WolfFormRestrictions = CustomOption.Create(1516, Types.Impostor, "Wolf Form Restrictions",
                    true, SpawnRate);
                ExhaustionSlow = CustomOption.Create(1517, Types.Impostor, "Exhaustion Slow After Revert",
                    true, SpawnRate);
                TrapperTrapWounds = CustomOption.Create(1518, Types.Impostor, "Trapper Trap Wounds The Wolf",
                    true, SpawnRate);
                SaboteurTrapWounds = CustomOption.Create(1519, Types.Impostor, "Saboteur Trap Wounds The Wolf",
                    true, SpawnRate);
                DeputyHandcuffsRevert = CustomOption.Create(1482, Types.Impostor, "Deputy Handcuffs Force Revert",
                    true, SpawnRate);
                IgnoreBaitInWolfForm = CustomOption.Create(1509, Types.Impostor, "Wolf Form Ignores Bait",
                    true, SpawnRate);
                // An extra button beside the transformation, not a replacement (audit 04.10.: the old
                // name said "Instead Of").
                HowlEnabled = CustomOption.Create(1780, Types.Impostor, "Howl Ability (Alternative To Transforming)",
                    true, SpawnRate);
                HowlDurationPercent = CustomOption.Create(1781, Types.Impostor, "Howl Night Duration (% Of Wolf Form)",
                    50f, 25f, 100f, 5f, SpawnRate);

                WerewolfFx.Init(); // force the FX static ctor (UCFx tick/reset registration)
                UnknownsCollectionPlugin.Logger?.LogInfo("[Werewolf] Options created.");
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] CreateOptions failed: {e}");
            }
        }

        public static void TryPatch(Harmony harmony) {
            // Receiver registration on the shared UC channel (UCRpc.CallId = 230).
            UCRpc.Register(RpcId, HandleModuleRpc);

            // TheOtherRoles.Objects.Trap is INTERNAL, so its trigger cannot be reached with an
            // attribute patch from this assembly - reflection + a manual postfix is the only way in
            // (same idiom as UCRoleDraft.PatchDraftData). triggerTrap(playerId, trapId) runs on every
            // client via TOR's own TriggerTrap RPC, so the postfix sees every trapping everywhere.
            try {
                var trapType = typeof(CustomOption).Assembly.GetType("TheOtherRoles.Objects.Trap");
                var m = trapType?.GetMethod("triggerTrap", BindingFlags.Public | BindingFlags.Static);
                if (m == null) {
                    UnknownsCollectionPlugin.Logger?.LogWarning(
                        "[Werewolf] Trap.triggerTrap not found - option 1518 (Trapper trap wounds the wolf) is inert.");
                } else {
                    var post = typeof(Werewolf).GetMethod(nameof(OnTrapperTrap), BindingFlags.Public | BindingFlags.Static);
                    harmony.Patch(m, postfix: new HarmonyMethod(post));
                    UnknownsCollectionPlugin.Logger?.LogInfo("[Werewolf] Trapper trap hook patched.");
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] TryPatch failed: {e}");
            }
        }

        // ====================================================================
        // Helpers
        // ====================================================================
        private static bool InMeeting() => UCFast.InMeeting;

        private static bool IsAlive(PlayerControl p) => UCFast.IsAlive(p);

        private static int LobbyPlayerCount() =>
            PlayerControl.AllPlayerControls.ToArray().Count(p => p != null && p.Data != null && !p.Data.Disconnected);

        public static bool IsLocalWerewolf() =>
            UCFast.IsMe(werewolf);

        private static float ChargeTimeValue() => ChargeTime != null ? ChargeTime.getFloat() : 8f;
        private static float FormDurationValue() => FormDuration != null ? FormDuration.getFloat() : 12f;
        // Option 1554 stores whole percent (140 = 1.4x) - see the comment at its definition.
        private static float SpeedMultValue() =>
            SpeedMultiplier != null ? SpeedMultiplier.getFloat() / 100f : 1.4f;
        private static float KillReductionValue() =>
            Mathf.Clamp01((KillCooldownReduction != null ? KillCooldownReduction.getFloat() : 30f) / 100f);
        // ---- The torch (option 1515) ----
        //
        // The visible choices and the numbers behind them, ASCENDING by radius (darkest first,
        // "Infinite" last): TOR's "+" button calls updateSelection(selection + 1) (CustomOptions.cs
        // StringOptionIncreasePatch), i.e. it always walks FORWARD through this array. With the list
        // sorted descending (as it originally shipped: Infinite, 2.0x, ..., 0.5x) "+" therefore walked
        // toward smaller radii and "-" toward larger ones - inverted from what +/- means everywhere
        // else. Ascending order makes "+" brighten and "-" darken, like every other slider option.
        // The two arrays are kept in lockstep and everything reads the FACTOR BY INDEX, never by
        // parsing the visible text: UCLocalization replaces opt.selections with translated strings
        // (UCLocalization.cs:178), so a text-based lookup would break in every non-English client.
        private static readonly string[] FlashlightChoices = {
            "0.5x", "0.6x", "0.7x", "0.8x", "0.9x", "1.0x", "1.1x", "1.2x", "1.3x", "1.4x",
            "1.5x", "1.6x", "1.7x", "1.8x", "1.9x", "2.0x",
            "Infinite",
        };
        private static readonly float[] FlashlightFactors = {
            0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1.0f, 1.1f, 1.2f, 1.3f, 1.4f,
            1.5f, 1.6f, 1.7f, 1.8f, 1.9f, 2.0f,
            0f,   // last index = infinite, handled separately - never used as a factor
        };
        // 0.5x - the darkest setting, and the closest one to the old fixed 35%-of-MaxLightRadius value.
        private const int DefaultFlashlightIndex = 0;

        private static int FlashlightIndex() {
            if (FlashlightRadius == null) return DefaultFlashlightIndex;
            return Mathf.Clamp(FlashlightRadius.getSelection(), 0, FlashlightFactors.Length - 1);
        }
        private static bool FlashlightInfinite() => FlashlightIndex() == FlashlightFactors.Length - 1;
        private static float FlashlightFactor() => FlashlightFactors[FlashlightIndex()];
        private static bool RestrictionsOn() => WolfFormRestrictions == null || WolfFormRestrictions.getBool();

        // 0 = Wounds (default), 1 = Kills, 2 = No effect - the order of the selection array above.
        // SilverKills is only named for readability: the code branches on "anything but Wounds",
        // because Kills and No-effect differ solely in whether the TRAPS still wound (see TrapHitTheWolf).
        private const int SilverWounds = 0, SilverKills = 1, SilverOff = 2;
        private static int SilverMode() => SilverInteraction != null ? SilverInteraction.getSelection() : SilverWounds;

        private static float BaseKillCooldown() {
            try { return GameOptionsManager.Instance.currentNormalGameOptions.KillCooldown; }
            catch { return 30f; }
        }

        // The wolf darkness is exactly "the werewolf is currently transformed" - wolfForm is synced by
        // SubSetForm, so every client derives the vision override and the fix block from the same flag.
        public static bool WolfDarkActive() => active && (wolfForm || howlNight) && IsAlive(werewolf);

        private static bool HowlOn() => HowlEnabled == null || HowlEnabled.getBool();
        private static float HowlSeconds() =>
            FormDurationValue() * Mathf.Clamp((HowlDurationPercent != null ? HowlDurationPercent.getFloat() : 50f) / 100f, 0.1f, 1f);

        // Same probe TOR's own SabotageTuning/Siphoner and UC's BeaconFx use (BeaconFx.cs:171):
        // the Electrical system cast to SwitchSystem, whose IsActive flag is synced on every client.
        /// Does this map have the Lights sabotage the whole role runs on? (Electrical as a SwitchSystem.)
        public static bool MapHasLightsSabotage() {
            try {
                var ship = ShipStatus.Instance;
                if (ship == null || ship.Systems == null) return true;   // unknown yet: do not block
                return ship.Systems.TryGetValue(SystemTypes.Electrical, out ISystemType sys) && sys != null
                       && sys.TryCast<SwitchSystem>() != null;
            } catch { return true; }
        }

        private static bool LightsSabotageActive() {
            try {
                var ship = MapUtilities.CachedShipStatus;
                if (ship.Gone() || ship.Systems == null) return false;
                if (!ship.Systems.TryGetValue(SystemTypes.Electrical, out ISystemType sys) || sys == null) return false;
                var sw = sys.TryCast<SwitchSystem>();
                return sw != null && sw.IsActive;
            } catch {
                return false;
            }
        }

        // "He is the last one left." Counts living Impostors; the Spy is a crewmate in TOR, so it only
        // counts when option 1514 says so (it plays like an impostor for the crew's purposes).
        // PUBLIC (Paket W2): Hunter.cs's own trigger ("all non-werewolf impostors are dead") reuses
        // this exact probe instead of duplicating it - the two conditions are the same question.
        public static bool IsLastImpostor() {
            try {
                int imps = 0;
                foreach (var p in UCFast.Players) {
                    if (!IsAlive(p) || p.Info().Role.Gone()) continue;
                    if (p.Info().Role.IsImpostor) imps++;
                }
                if (SpyCountsAsImpostor != null && SpyCountsAsImpostor.getBool()
                    && Spy.spy.Exists() && IsAlive(Spy.spy)) imps++;
                return imps <= 1 && werewolf.Exists() && IsAlive(werewolf) && werewolf.Info().Role.Exists()
                       && werewolf.Info().Role.IsImpostor;
            } catch {
                // Fail CLOSED, like LightsSabotageActive() above: this probe gates CanTransformNow() (and
                // Hunter's own trigger), so a throw must not hand out a transform the option would forbid.
                return false;
            }
        }

        private static bool ChargeReady() => chargeLeft <= 0f;

        // LightsSabotageActive is part of the condition, not just of the charging: the beast comes out
        // IN THE DARK. Without it a wolf could bank a full charge during one blackout and then
        // transform minutes later in broad daylight, which defeats the whole point of the alpha mode
        // (and of the crew fixing the lights at all).
        public static bool CanTransformNow() =>
            active && IsLocalWerewolf() && IsAlive(werewolf) && !wolfForm && !howlNight && !InMeeting()
            && ChargeReady() && LightsSabotageActive() && LockOpen();

        // The howl: same charge, the same darkness requirement and since 2026-10-04 the same locks
        // ("last impostor", earliest round): it took the crew's repair and put everyone on torches
        // while the transformation itself was still locked (audit 8.2).
        public static bool CanHowlNow() =>
            HowlOn() && active && IsLocalWerewolf() && IsAlive(werewolf) && !wolfForm && !howlNight && !InMeeting()
            && ChargeReady() && LightsSabotageActive() && LockOpen();

        private static bool LockOpen() =>
            (OnlyAsLastImpostor == null || !OnlyAsLastImpostor.getBool() || IsLastImpostor())
            && meetingsHeld + 1 >= (int)(EarliestRound?.getFloat() ?? 1f);

        private static bool musicWarm;      // this round's music was unpacked in the background already
        private static string MusicClipName() =>
            musicVariant <= 0 ? "werewolf_form_music" : $"werewolf_form_music{musicVariant + 1}";

        // ====================================================================
        // RPC
        // ====================================================================
        // INTERNAL (Paket W2): Hunter.cs shares this module byte, so it reuses this helper to send its
        // own two subtypes instead of duplicating the "write the subtype right after Begin" idiom.
        internal static MessageWriter BeginRpc(byte subtype) {
            MessageWriter w = UCRpc.Begin(RpcId); // shared UC channel; RpcId is the module byte
            w.Write(subtype);
            return w;
        }

        public static void SendSetWerewolf(byte id, byte variant) {
            try {
                var w = BeginRpc(SubSetWerewolf);
                w.Write(id);
                w.Write(variant);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySetWerewolf(id, variant);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] SendSetWerewolf failed: {e}"); }
        }

        // Sent by the werewolf's OWN client only (single sender - no host/owner double trigger).
        private static void SendSetForm(bool wolf, float secs) {
            try {
                var w = BeginRpc(SubSetForm);
                w.Write((byte)(wolf ? 1 : 0));
                w.Write(secs);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySetForm(wolf, secs);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] SendSetForm failed: {e}"); }
        }

        // Sent by the werewolf's OWN client only, like the form.
        private static void SendSetHowl(bool on, float secs) {
            try {
                var w = BeginRpc(SubSetHowl);
                Vector2 at = RandomSpot();
                w.Write((byte)(on ? 1 : 0));
                w.Write(secs);
                w.Write(at.x);
                w.Write(at.y);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplySetHowl(on, secs, at);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] SendSetHowl failed: {e}"); }
        }

        // Where the bluff is heard: a random room, rolled once by the sender so that everybody hears it from the
        // same place. From his own position it would point at the human who is standing there (24.12.2026).
        private static Vector2 RandomSpot() {
            try {
                var rooms = new List<Vector2>();
                foreach (var r in ShipStatus.Instance.AllRooms)
                    if (r != null && r.roomArea != null) rooms.Add(r.roomArea.bounds.center);
                if (rooms.Count > 0) return rooms[rnd.Next(rooms.Count)];
            } catch { }
            return werewolf.GetTruePosition();
        }

        private static void SendWound() {
            try {
                var w = BeginRpc(SubWound);
                AmongUsClient.Instance.FinishRpcImmediately(w);
                ApplyWound();
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] SendWound failed: {e}"); }
        }

        private static void HandleModuleRpc(MessageReader reader) {
            try {
                byte subtype = reader.ReadByte();
                switch (subtype) {
                    case SubSetWerewolf: {
                        byte id = reader.ReadByte();
                        byte variant = reader.ReadByte();
                        // Host-authoritative role assignment (host pick in IntroCutscene.OnDestroy / UCRoleDraft) - a
                    // forged one would let any client declare any player this role (AUDIT H-3).
                        if (UCRpc.RequireHost("Werewolf.SetWerewolf")) ApplySetWerewolf(id, variant);
                        break;
                    }
                    case SubSetForm: {
                        bool wolf = reader.ReadByte() != 0;
                        float secs = reader.ReadSingle();
                        // Owner-authored: the werewolf's own client decides its transformation (AUDIT-2026-08-15).
                        if (UCRpc.RequireOwnerOrHost(werewolf, "Werewolf.SetForm")) ApplySetForm(wolf, secs);
                        break;
                    }
                    case SubSetHowl: {
                        bool on = reader.ReadByte() != 0;
                        float secs = reader.ReadSingle();
                        Vector2? at = reader.BytesRemaining >= 8 ? new Vector2(reader.ReadSingle(), reader.ReadSingle()) : null;
                        if (UCRpc.RequireOwnerOrHost(werewolf, "Werewolf.SetHowl")) ApplySetHowl(on, secs, at);
                        break;
                    }
                    case SubSilverVerdict: {
                        byte src = reader.ReadByte();
                        bool kill = reader.ReadByte() != 0;
                        byte anim = reader.ReadByte();
                        if (UCRpc.RequireHost("Werewolf.SilverVerdict")) ApplySilverVerdict(src, kill, anim);
                        break;
                    }
                    case SubWound:
                        // Owner-authored: only the wolf itself can report taking a wound (AUDIT-2026-08-15).
                        if (UCRpc.RequireOwnerOrHost(werewolf, "Werewolf.Wound")) ApplyWound();
                        break;
                    // Paket W2: the Hunter's own subtype, dispatched here because it shares this module
                    // byte (see the file-header note above and Hunter.cs's own RPC section).
                    case Hunter.SubSetHunter: {
                        byte id = reader.ReadByte();
                        byte naturalGuesser = reader.ReadByte();
                        // Host-authoritative role assignment, same as SetWerewolf above (AUDIT-2026-08-15).
                        if (UCRpc.RequireHost("Hunter.SetHunter")) Hunter.ApplySetHunter(id, naturalGuesser != 0);
                        break;
                    }
                }
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] HandleRpc failed: {e}");
            }
        }

        // ====================================================================
        // Appliers (all of these run on EVERY client)
        // ====================================================================
        private static void ApplySetWerewolf(byte id, byte variant) {
            // This resets wolfForm/charge below, so the effects that belong to those states have to
            // go with them: wolf look, blood rings, the round music cue, the vision cone and the
            // charge heartbeat. Clearing the fields alone is not enough - those effects live outside
            // them, and the per-frame driver that would normally stop them runs ONLY for the current
            // werewolf. A handed-over or withdrawn beast therefore kept its look and kept the
            // heartbeat pounding for the rest of the round. Idempotent, so a fresh assignment is
            // unaffected.
            ClearLingeringEffects();

            werewolf = Helpers.playerById(id);
            active = werewolf != null;
            everTransformed = false;
            if (active) UCPromotion.Claim(id);
            musicVariant = Mathf.Clamp(variant, 0, MusicVariants - 1);
            musicWarm = false;
            wolfForm = false;
            formEndTime = 0f;
            howlNight = false;
            howlEndTime = 0f;
            chargeLeft = ChargeTimeValue();
            lightsWereOut = false;
            chargeReadyAnnounced = false;
            silverHitsTaken = 0;
            woundSlowUntil = 0f;
            exhaustSlowUntil = 0f;
            lastWoundTime = -99f;
            if (active)
                RoundLog.Info(UnknownsCollectionPlugin.Logger, 
                    $"[Werewolf] The Werewolf is {werewolf.Data?.PlayerName} (music variant {musicVariant + 1}).");
        }

        public static void MarkFromDraft(byte playerId) =>
            // The draft has no music byte to carry, so the variant is derived from the drafted player -
            // still identical on every client, which is all the shared-identity rule needs.
            ApplySetWerewolf(playerId, (byte)(playerId % MusicVariants));

        private static void ApplySetForm(bool wolf, float secs) {
            if (!active || werewolf == null) return;
            // A transform sent just before a report can land after this client's meeting start, whose
            // EndFormSilent already ran: it would put the wolf into the meeting (look, howl, flare) on
            // some clients only. The meeting always wins.
            if (wolf && InMeeting()) return;
            if (wolf == wolfForm) {
                if (wolf) formEndTime = Time.time + secs; // idempotent refresh
                return;
            }
            Vector2 pos = werewolf.GetTruePosition();

            if (wolf) everTransformed = true;
            if (wolf) {
                wolfForm = true;
                formEndTime = Time.time + secs;

                UCAssets.PlayWerewolfTransformAt(pos);
                if (HowlOnTransform == null || HowlOnTransform.getBool())
                    UCAssets.PlayWerewolfHowlAt(pos);
                WerewolfFx.SpawnFlare(pos);
                WerewolfFx.BeginTransformLook(werewolf);

                // Force-close a lights minigame that is ALREADY open on this client (the Begin postfix
                // below only catches the ones opened from now on) - Swapper precedent, UsablesPatch.cs:295.
                CloseOpenSwitchMinigame();

                if (IsLocalWerewolf()) {
                    StopHeartbeat();
                    // One-time cut of the RUNNING kill timer, on top of the per-kill reduction below.
                    var me = PlayerControl.LocalPlayer;
                    if (me != null && me.killTimer > 0f)
                        me.SetKillTimer(me.killTimer * (1f - KillReductionValue()));
                }
                RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Werewolf] Wolf form ON for {secs:F1}s.");
            } else {
                wolfForm = false;
                formEndTime = 0f;

                UCAssets.PlayWerewolfRevertAt(pos);
                WerewolfFx.SpawnFlare(pos, 0.35f);
                WerewolfFx.BeginRevertLook();
                UCMusic.Release(MusicCue);

                // Set on EVERY client, like woundSlowUntil in ApplyWound below - SpeedMultNow reads this
                // locally for whichever client happens to run it, so a local-only write left every
                // non-owner client thinking the werewolf was never slowed after reverting.
                if (ExhaustionSlow == null || ExhaustionSlow.getBool())
                    exhaustSlowUntil = Time.time + ExhaustSlowSecs;

                if (IsLocalWerewolf()) {
                    chargeLeft = ChargeTimeValue();   // the next transformation must be charged again
                    chargeReadyAnnounced = false;
                }
                RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Werewolf] Wolf form OFF.");
            }
        }

        private static Vector2 howlSpot;   // where the running howl night was last heard

        private static void ApplySetHowl(bool on, float secs, Vector2? at = null) {
            if (!active || werewolf == null) return;
            // Same race as ApplySetForm: a howl sent just before a report must not start the night
            // inside this client's meeting (audit 04.10.).
            if (on && InMeeting()) return;
            if (on) {
                if (howlNight) { howlEndTime = Time.time + secs; return; }   // idempotent refresh
                howlNight = true;
                howlEndTime = Time.time + secs;
                // The bluff has to pass for the real thing (24.12.2026): the same sounds under the same option, then
                // the same music (HudUpdatePatch) and the same revert sound at the end - but from a random room, not
                // from him. The look stays human: a flare without a beast would give him away.
                Vector2 pos = howlSpot = at ?? werewolf.GetTruePosition();
                UCAssets.PlayWerewolfTransformAt(pos);
                if (HowlOnTransform == null || HowlOnTransform.getBool())
                    UCAssets.PlayWerewolfHowlAt(pos);
                CloseOpenSwitchMinigame();
                if (IsLocalWerewolf()) {
                    StopHeartbeat();
                    chargeLeft = ChargeTimeValue();   // the howl spends the charge, like the form
                    chargeReadyAnnounced = false;
                }
                RoundLog.Info(UnknownsCollectionPlugin.Logger, $"[Werewolf] Howl night ON for {secs:F1}s.");
            } else {
                if (!howlNight) return;
                howlNight = false;
                howlEndTime = 0f;
                UCAssets.PlayWerewolfRevertAt(at ?? howlSpot);
                UCMusic.Release(MusicCue);
                RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Werewolf] Howl night OFF.");
            }
        }

        // Silent end used by the meeting/death paths: no revert sound, no exhaustion, no howl - the
        // form simply ceases to exist. Runs locally on every client (both triggers are global events).
        private static void EndFormSilent() {
            if (howlNight) UCMusic.Release(MusicCue);
            howlNight = false;      // the howl's night ends on the same events (meeting, death)
            howlEndTime = 0f;
            if (!wolfForm) return;
            wolfForm = false;
            formEndTime = 0f;
            WerewolfFx.ClearLook();
            UCMusic.Release(MusicCue);
            if (IsLocalWerewolf()) {
                chargeLeft = ChargeTimeValue();
                chargeReadyAnnounced = false;
            }
        }

        // The shared "wound" reaction of every anti-beast source (spec §W1 Silber/Anti-Bestie v1).
        // Runs on every client; the 0.5 s guard makes a double delivery (deterministic sheriff path +
        // an RPC-driven trap path landing in the same frame) harmless.
        private static void ApplyWound() {
            if (!active || werewolf == null) return;
            if (Time.time - lastWoundTime < 0.5f) return;
            lastWoundTime = Time.time;

            Vector2 pos = werewolf.GetTruePosition();
            UCAssets.PlayWerewolfSilverAt(pos);
            woundSlowUntil = Time.time + WoundSlowSecs;

            if (wolfForm) {
                // Forced revert: audible + visible, exactly like a voluntary one, but it does NOT grant
                // the exhaustion window on top (the wound slow is already the harsher penalty).
                wolfForm = false;
                formEndTime = 0f;
                UCAssets.PlayWerewolfRevertAt(pos);
                WerewolfFx.BeginRevertLook();
                UCMusic.Release(MusicCue);
                if (IsLocalWerewolf()) {
                    chargeLeft = ChargeTimeValue();
                    chargeReadyAnnounced = false;
                }
            }

            if (IsLocalWerewolf()) {
                var me = PlayerControl.LocalPlayer;
                if (me != null) me.SetKillTimer(BaseKillCooldown()); // straight to maximum
            }
            RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Werewolf] Silver wound applied.");
        }

        // Shared entry point of the two TRAP sources (Trapper + UC Saboteur). Only the werewolf's own
        // client reacts, so the wound is broadcast exactly once.
        //
        // Traps ALWAYS wound, never kill - not even in silver mode "Kills".
        // A trap normally just holds someone in place and the trapper cannot know who walks into it;
        // turning it into the deadliest weapon in the game on a mode switch made an environmental
        // hazard outclass the aimed silver shot. "Kills" therefore applies to the sheriff only.
        private static void TrapHitTheWolf() {
            if (!active || !IsLocalWerewolf() || !IsAlive(werewolf)) return;
            if (SilverMode() == SilverOff) return;
            SendWound();
        }

        private static void CloseOpenSwitchMinigame() {
            try {
                var mg = Minigame.Instance;
                if (mg == null) return;
                var sw = mg.TryCast<SwitchMinigame>();
                if (sw != null) sw.Close();
            } catch { }
        }

        private static void StopHeartbeat() {
            try {
                if (heartbeatSource.Exists()) UCAssets.StopWerewolfHeartbeat();
            } catch { }
            heartbeatSource = null;
            nextHeartbeatTry = 0f;
        }

        // Everything that outlives the wolfForm/charge fields: look, blood rings, round music, the
        // vision cone and the heartbeat loop. Used by the round reset AND by every (re)assignment,
        // so no effect can survive a handover. Each call is safe to repeat.
        // RestoreSpeed is gone with the absolute write (AUDIT-2026-08-23, M-6). It existed to undo
        // an assignment to MyPhysics.Speed, and getting that undo exactly right - including the case
        // of a round ending mid-form, which once left a permanently doubled base speed - was the
        // whole difficulty. A velocity multiply has nothing to undo: the moment wolfForm is false
        // the multiplier is 1 and the next physics tick moves at the normal speed by itself.
        private static void ClearLingeringEffects() {
            try { WerewolfFx.ClearLook(); } catch { }
            try { WerewolfFx.ClearBloodRings(); } catch { }
            try { UCMusic.Release(MusicCue); } catch { }
            StopHeartbeat();
            ForceConeOff();
        }

        // ====================================================================
        // Round reset
        // ====================================================================
        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.resetVariables))]
        static class ResetPatch {
            public static void Postfix() => UCResetGuard.Run("Werewolf", () => {
                // Field assignments FIRST, ClearLingeringEffects LAST. It used to be the other way
                // round, which maximised the blast radius: that call reaches into WerewolfFx, UCMusic,
                // the heartbeat and MyPhysics.Speed, so a throw anywhere in there left all 15 fields
                // below untouched and the Werewolf active into the next round. Nothing here can throw,
                // so with this order the risky part can only cost itself. See UCResetGuard.cs.
                werewolf = null;
                meetingsHeld = 0;
                active = false;
                everTransformed = false;
                wolfForm = false;
                formEndTime = 0f;
                howlNight = false;
                howlEndTime = 0f;
                musicVariant = 0;
                chargeLeft = 0f;
                lightsWereOut = false;
                chargeReadyAnnounced = false;
                silverHitsTaken = 0;
                silverWaitSince = -1f;
                lastWoundTime = -99f;
                woundSlowUntil = 0f;
                exhaustSlowUntil = 0f;
                nextHeartbeatTry = 0f;
                // transformButton deliberately kept (resetVariables runs AFTER HudManager.Start).

                ClearLingeringEffects();
            });
        }

        // The role keeps no PlayerId lists, but the two PlayerControl/flag pairs above would still
        // survive into a FOREIGN lobby if a round ends without resetVariables ever running. Clearing
        // them on join is the same belt-and-suspenders rule the mod family adopted after the
        // "resetVariables lobby leak" bug.
        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        static class GameJoinPatch {
            public static void Postfix() {
                ClearLingeringEffects();

                werewolf = null;
                active = false;
                everTransformed = false;
                wolfForm = false;
                howlNight = false;
                silverHitsTaken = 0;
                silverWaitSince = -1f;
            }
        }

        // ====================================================================
        // Game end: "was there a beast this round?" (Paket W4, victory scene)
        // ====================================================================
        // TOR calls RPCProcedure.resetVariables() from its own AmongUsClient.OnGameEnd POSTFIX
        // (EndGamePatch.cs:233), which wipes `active`/`werewolf` long before EndGameManager even
        // exists. The victory scene therefore needs a snapshot taken while the statics are still
        // alive - the same lifetime rule the Bug's winnerBugId and the Pelican's winnerPelicanId
        // follow: re-stamped at every game end, deliberately NOT cleared by resetVariables.
        public static bool HadWerewolfThisRound { get; private set; }

        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
        static class GameEndSnapshotPatch {
            [HarmonyPriority(Priority.First)]
            public static void Prefix() {
                // A beast that showed itself, or is still alive at the end (audit 04.10.: a Werewolf who
                // died early and never transformed still got the howl-at-the-moon finale).
                try {
                    HadWerewolfThisRound = active && werewolf != null
                        && (everTransformed || (werewolf.Data != null && !werewolf.Data.IsDead && !werewolf.Data.Disconnected));
                } catch { }
            }
        }

        // ====================================================================
        // Game start: host-authoritative pick
        // ====================================================================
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
                    if (rnd.Next(1, 101) > chance) return;
                    if (!MapHasLightsSabotage()) {
                        RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Werewolf] this map has no Lights sabotage - not handed out.");
                        return;
                    }

                    var candidates = PlayerControl.AllPlayerControls.ToArray().Where(UCPromotion.IsPlainImpostor).ToList();
                    if (candidates.Count == 0) return;
                    // The music variant is rolled ONCE per round, here, and travels with the role
                    // assignment - so every client hears the same track for the whole round.
                    SendSetWerewolf(candidates[rnd.Next(candidates.Count)].PlayerId,
                                    (byte)rnd.Next(MusicVariants));
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] IntroEnd pick failed: {e}");
                }
            }
        }

        // ====================================================================
        // Button
        // ====================================================================
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Start))]
        static class HudStartPatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix(HudManager __instance) {
                try {
                    var sprite = UCAssets.WerewolfTransformIcon
                        ?? (__instance.KillButton != null && __instance.KillButton.graphic != null
                            ? __instance.KillButton.graphic.sprite : null);
                    transformButton = new TheOtherRoles.Objects.CustomButton(
                        () => {
                            if (!active || !IsLocalWerewolf()) return;
                            if (wolfForm) SendSetForm(false, 0f);
                            else if (CanTransformNow()) SendSetForm(true, FormDurationValue());
                        },
                        () => active && IsLocalWerewolf()
                              && UCFast.Me.Info().Exists() && !UCFast.Me.Info().IsDead,
                        () => UCFast.Me.CanMove && !InMeeting()
                              && (wolfForm || CanTransformNow()),
                        () => { },
                        sprite,
                        // Same slot the other single-button UC Impostor roles use (Silencer/Maniac):
                        // the Werewolf is always promoted onto a PLAIN Impostor, so no TOR ability
                        // button can ever share the row with it.
                        TheOtherRoles.Objects.CustomButton.ButtonPositions.lowerRowCenter,
                        __instance, KeyCode.F, false, UCLocalization.Tr("uc.ui.werewolf.button_transform"));
                    transformButton.MaxTimer = 0f;
                    transformButton.Timer = 0f;

                    // The howl, next to it. Same charge ring as the transform button (TickButton).
                    howlButton = new TheOtherRoles.Objects.CustomButton(
                        () => { if (CanHowlNow()) SendSetHowl(true, HowlSeconds()); },
                        () => HowlOn() && active && IsLocalWerewolf()
                              && UCFast.Me.Info().Exists() && !UCFast.Me.Info().IsDead
                              && !wolfForm,
                        () => UCFast.Me.CanMove && !InMeeting() && CanHowlNow(),
                        () => { },
                        UCAssets.WerewolfHowlIcon ?? sprite,
                        TheOtherRoles.Objects.CustomButton.ButtonPositions.lowerRowLeft,
                        __instance, KeyCode.G, false, UCLocalization.Tr("uc.ui.werewolf.button_howl"));
                    howlButton.MaxTimer = 0f;
                    howlButton.Timer = 0f;
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] Button creation failed: {e}");
                }
            }
        }

        // ====================================================================
        // Per-frame driver
        // ====================================================================
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
        static class HudUpdatePatch {
            public static void Postfix() {
                try {
                    // The cone is a per-CLIENT thing (every survivor carries his own torch), so it ticks
                    // BEFORE the "is there even a beast" bail-out: that is also the path which switches
                    // the torch back off once the form, the round or the wolf itself is gone.
                    TickCone();

                    SilverWaitTick();
                    HandcuffTick();

                    // The wolf's own corpse, restyled once it appears. Also before the bail-out: it
                    // has to keep looking for the body after the beast is dead, which is exactly when
                    // several of the checks below stop being true. It throttles itself.
                    WerewolfCorpse.Tick();

                    // Same reasoning for the heartbeat, which is a LOCAL loop: everything that starts
                    // and stops it lives behind the two bail-outs below, so anyone who stops being the
                    // werewolf (role reassigned, withdrawn, died) would never reach the stop call and
                    // the loop would pound on for the rest of the session. A single frame gate that
                    // repeats the full audibility condition cannot be bypassed by any exit path.
                    if (heartbeatSource.Exists()) {
                        bool audible = active && werewolf.Exists() && IsLocalWerewolf() && IsAlive(werewolf)
                                       && !InMeeting() && !wolfForm && !howlNight && chargeLeft > 0f && LightsSabotageActive();
                        if (!audible) StopHeartbeat();
                    }

                    if (!active || werewolf.Gone()) return;

                    // 1. Safety net: the beast dies/leaves -> the form dies with it (the murder/exile
                    //    postfixes below do this too; this catches every remaining path).
                    if ((wolfForm || howlNight) && !IsAlive(werewolf)) EndFormSilent();
                    if (!musicWarm) { musicWarm = true; UCMusic.Warm(MusicCue, MusicClipName()); }   // long before the first change

                    // 1b. The howl's night ends after its time, announced by the owner, with the same
                    //     half-second local fallback as the form below.
                    if (howlNight && Time.time >= howlEndTime) {
                        if (IsLocalWerewolf()) SendSetHowl(false, 0f);
                        else if (Time.time >= howlEndTime + 0.5f) ApplySetHowl(false, 0f);
                    }

                    // 2. Auto end after Y. The OWNER announces it (single sender); every other client
                    //    ends it locally half a second later in case that announcement never arrives.
                    if (wolfForm && Time.time >= formEndTime) {
                        if (IsLocalWerewolf()) SendSetForm(false, 0f); // normal revert - grants the exhaustion slow via ApplySetForm
                        // Desync-recovery fallback only (the owner's SendSetForm above never arrived in
                        // time): EndFormSilent deliberately does NOT set exhaustSlowUntil, same as the
                        // death/leave safety net at #1 above - a client that only ever sees this local
                        // catch-up end should not fabricate a penalty the owner's own ApplySetForm never
                        // decided on.
                        else if (Time.time >= formEndTime + 0.5f) EndFormSilent();
                    }

                    // 3. Wolf-form music. UCMusic's contract wants a Request EVERY frame while the cue
                    //    should be audible plus a Release at the end (done in ApplySetForm/EndFormSilent).
                    //    The howl night plays it too: silence would tell the crew that it is only the bluff.
                    if ((wolfForm || howlNight) && !InMeeting()) {
                        UCMusic.Request(MusicCue, MusicClipName(), MusicPriority, MusicVolume,
                                        Mathf.Max(0f, (wolfForm ? formEndTime : howlEndTime) - Time.time), true);
                    }

                    if (wolfForm && Hunter.active && IsAlive(Hunter.hunter)) WerewolfFx.WarmDeathFrames();

                    if (!IsLocalWerewolf()) return;

                    // ---- everything below is OWNER-CLIENT ONLY ----
                    TickCharge();
                    // TickSpeed is gone (AUDIT M-6): the speed is applied per physics tick in the
                    // two FixedUpdate patches below, not re-stamped from the HUD update.
                    TickButton();
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] HudUpdate failed: {e}");
                }
            }
        }

        // Alpha charge: counts down ONLY while the lights are out, pauses (default) or resets (1559)
        // when they come back on. Frozen while the wolf form is running - that phase has its own timer.
        private static void TickCharge() {
            // A dead beast charges nothing, and a meeting freezes the countdown - in both cases the
            // heartbeat loop has to stop, or it would keep pounding through the meeting/ghost phase.
            if (InMeeting() || !IsAlive(werewolf)) { StopHeartbeat(); return; }
            bool lightsOut = LightsSabotageActive();

            if (!wolfForm && !howlNight) {
                if (lightsOut && chargeLeft > 0f) {
                    chargeLeft = Mathf.Max(0f, chargeLeft - Time.deltaTime);
                    if (heartbeatSource.Gone() && chargeLeft > 0f && Time.time >= nextHeartbeatTry) {
                        heartbeatSource = UCAssets.PlayWerewolfHeartbeatLoop();
                        if (heartbeatSource.Gone()) nextHeartbeatTry = Time.time + 1f; // failed - stop hammering the asset load every frame
                    }
                } else if (!lightsOut) {
                    StopHeartbeat();
                    if (lightsWereOut && ChargeResetOnLightsFix != null && ChargeResetOnLightsFix.getBool()) {
                        chargeLeft = ChargeTimeValue();
                        chargeReadyAnnounced = false;
                    }
                }
                if (chargeLeft <= 0f) {
                    StopHeartbeat();
                    if (!chargeReadyAnnounced) {
                        chargeReadyAnnounced = true;
                        UCAssets.PlayWerewolfGrowl(); // local-only "you are ready" cue
                    }
                }
            } else {
                StopHeartbeat();
            }
            lightsWereOut = lightsOut;
        }

        // The wolf's speed factor for RIGHT NOW: the form bonus, cut by whichever slow is currently
        // strongest. A pure function of the live state - it stores nothing, which is the entire
        // point of the M-6 rework (see the field comment near the top of this file).
        //
        // Slows deliberately do not stack multiplicatively: a wounded AND exhausted wolf takes the
        // harsher of the two, not their product, so the two never conspire into a crawl.
        private static float SpeedMultNow() {
            float mult = wolfForm ? SpeedMultValue() : 1f;
            float slow = 1f;
            if (Time.time < woundSlowUntil) slow = Mathf.Min(slow, WoundSlowFactor);
            if (Time.time < exhaustSlowUntil) slow = Mathf.Min(slow, ExhaustSlowFactor);
            return mult * slow;
        }

        // Owner side: the physics that actually move the wolf.
        //
        // Both patches gate on the werewolf's OWN id rather than on IsLocalWerewolf, so the remote
        // patch below can apply the same factor to everyone else's view of the beast. wolfForm,
        // werewolf and both slow timers are RPC-synced, so every client computes the same number.
        [HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.FixedUpdate))]
        static class SpeedOwnerPatch {
            public static void Postfix(PlayerPhysics __instance) {
                try {
                    if (!active || werewolf.Gone()) return;
                    if (!__instance.Mine() || __instance.myPlayer.Gone() || __instance.myPlayer.Info().Gone()) return;
                    if (__instance.myPlayer.PlayerId != werewolf.PlayerId) return;
                    float m = SpeedMultNow();
                    if (Mathf.Abs(m - 1f) < 0.0001f) return;
                    if (__instance.myPlayer.Info().IsDead || !__instance.myPlayer.CanMove) return;
                    __instance.body.ScaleVelocity(m);
                } catch { }
            }
        }

        // Remote side: what everyone else sees between position updates.
        [HarmonyPatch(typeof(CustomNetworkTransform), nameof(CustomNetworkTransform.FixedUpdate))]
        static class SpeedRemotePatch {
            public static void Postfix(CustomNetworkTransform __instance) {
                try {
                    if (!active || werewolf.Gone()) return;
                    if (__instance.Mine() || __instance.myPlayer.Gone() || __instance.myPlayer.Info().Gone()) return;
                    if (__instance.myPlayer.PlayerId != werewolf.PlayerId) return;
                    float m = SpeedMultNow();
                    if (Mathf.Abs(m - 1f) < 0.0001f) return;
                    if (__instance.myPlayer.Info().IsDead) return;
                    __instance.body.ScaleVelocity(m);
                } catch { }
            }
        }

        private static void TickButton() {
            if (transformButton == null) return;
            // Icon: the flipbook driver (UCButtonAnim) matches by sprite instance id, so setting the
            // STATIC icon here selects which of the two animations plays - the two cooperate.
            var icon = wolfForm ? UCAssets.WerewolfRevertIcon : UCAssets.WerewolfTransformIcon;
            if (icon.Exists() && !UCFast.Same(transformButton.Sprite, icon)
                && !IsFrameOf(transformButton.Sprite, wolfForm)) transformButton.Sprite = icon;
            // CustomButton re-applies buttonText every Update (Objects/CustomButton.cs:236), so the
            // label can simply be swapped here instead of rebuilding the button - and for the same
            // reason it is safe to rebuild it only 4x/s: CustomButton keeps pushing the last value
            // we stored, so the caption stays on screen between our repaints (AUDIT-2026-08-16).
            // The wolf countdown shows whole seconds, so 4x/s is more than it can even display.
            // The key carries the form, so flipping between wolf and human repaints on the very next
            // frame instead of waiting out the interval - that switch is a direct reaction to the
            // player's own click and has to look instant.
            if (UCLabelThrottle.Due(wolfForm ? "werewolf.label.wolf" : "werewolf.label.human")) {
                string label = UCLocalization.Tr(
                    wolfForm ? "uc.ui.werewolf.button_revert" : "uc.ui.werewolf.button_transform");
                if (wolfForm) {
                    // How much wolf time is left. It cannot go on the cooldown ring: CustomButton only
                    // fires onClick while Timer < 0, so a running timer there would lock the werewolf into
                    // its form. The label is the one place that shows a number without disabling the button.
                    int left = Mathf.CeilToInt(Mathf.Max(0f, formEndTime - Time.time));
                    label += $" ({left}s)";
                }
                transformButton.buttonText = label;
            }

            if (wolfForm) {
                // Reverting is always allowed - no cooldown ring, the button must be clickable
                // (CustomButton.onClickEvent requires Timer < 0).
                transformButton.MaxTimer = 0f;
                transformButton.Timer = -1f;
            } else {
                transformButton.MaxTimer = ChargeTimeValue();
                transformButton.Timer = chargeLeft > 0f ? chargeLeft : -1f;
            }

            if (howlButton != null) {
                if (howlNight) {
                    // the night's remaining seconds on the label, like the wolf form's
                    if (UCLabelThrottle.Due("werewolf.label.howl")) {
                        int left = Mathf.CeilToInt(Mathf.Max(0f, howlEndTime - Time.time));
                        howlButton.buttonText = $"{UCLocalization.Tr("uc.ui.werewolf.button_howl")} ({left}s)";
                    }
                    howlButton.MaxTimer = 0f;
                    howlButton.Timer = 0f;
                } else {
                    howlButton.buttonText = UCLocalization.Tr("uc.ui.werewolf.button_howl");
                    howlButton.MaxTimer = ChargeTimeValue();
                    howlButton.Timer = chargeLeft > 0f ? chargeLeft : -1f;
                }
            }
        }

        // Cheap guard so TickButton does not fight UCButtonAnim frame-by-frame: while the correct
        // animation is playing, the button sprite is one of ITS frames, never the other icon. The two
        // frame sets are resolved once (GetFrames walks 16 cache lookups + string builds per call -
        // far too much for a check that runs every frame).
        private static Sprite[] transformFrames, revertFrames;
        private static bool frameSetsResolved;
        internal static void ForgetButtonFrames() { transformFrames = revertFrames = null; frameSetsResolved = false; }

        private static bool IsFrameOf(Sprite current, bool revert) {
            if (current.Gone()) return false;
            if (!frameSetsResolved) {
                transformFrames = UCAssets.GetFrames("werewolf_transform", 115f);
                revertFrames = UCAssets.GetFrames("werewolf_revert", 115f);
                // outsourced frames still downloading: resolve again later (UCAssetStore)
                frameSetsResolved = !UCAssets.FramesWaiting("werewolf_transform") && !UCAssets.FramesWaiting("werewolf_revert");
            }
            var frames = revert ? revertFrames : transformFrames;
            if (frames == null) return false;
            for (int i = 0; i < frames.Length; i++) if (UCFast.Same(frames[i], current)) return true;
            return false;
        }

        // ====================================================================
        // Wolf darkness: vision + lights-fix block
        // ====================================================================

        // What option 1515 measures itself against: the STANDARD crew sight, i.e. what a crewmate sees
        // with the lights ON (MaxLightRadius * CrewLightMod - the value TOR's own GetNeutralLightRadius
        // lerps to at switch value 255, ShipStatusPatch.cs:95). Deliberately NOT the current, sabotaged
        // radius: the wolf darkness always runs during a lights sabotage, so measuring against the
        // sabotaged circle would leave even "2x" pitch black. Taking CrewLightMod into account (the old
        // code used bare MaxLightRadius) means a host who already plays with a bigger or smaller crew
        // vision keeps that as the reference point - "0.5x" is half of what THIS lobby calls normal.
        private static float CrewBaseRadius(ShipStatus ship) {
            float mod = 1f;
            try { mod = GameOptionsManager.Instance.currentNormalGameOptions.CrewLightMod; } catch { }
            return ship.MaxLightRadius * mod;
        }

        // "Infinite" is a number too - the light just has to outrun the screen. The AU camera shows
        // roughly 3 world units in each direction and MaxLightRadius alone already fills a good part of
        // it, so ten times that is past every edge of the view; walls still cut the light off, which is
        // exactly what makes it read as "the torch reaches as far as you can see".
        private const float InfiniteRadiusFactor = 10f;

        private static float TorchRadius(ShipStatus ship) =>
            FlashlightInfinite() ? ship.MaxLightRadius * InfiniteRadiusFactor
                                 : CrewBaseRadius(ship) * FlashlightFactor();

        // POSTFIX - see the file header: TOR's own CalculateLightRadius prefix (ShipStatusPatch.cs:17)
        // returns false, so only a postfix can have the last word.
        // ---- Light radius: contributed to the central UC vision pipeline (UCVision.cs) ----
        // Was an own CalculateLightRadius postfix until 2026-08-11 (AUDIT-2026-08-11.md, M-5).
        //
        // This is NOT a per-role bonus like Scout/Beacon/NightVision - it is a whole-map lighting
        // regime: while the wolf night is up, EVERY player's radius is redefined here. That is why the
        // pipeline runs it LAST and lets it overwrite whatever the grants above produced; a Scout
        // ability lighting up the map would defeat the entire point of the night.
        // Returns true when it took over, so the pipeline can log/behave accordingly.
        public static bool ApplyNightOverride(ref float result, ShipStatus ship, NetworkedPlayerInfo p, float torValue = -1f) {
            try {
                if (!WolfDarkActive() || p == null || ship == null) return false;
                // The beast owns the dark: full impostor vision - but never LESS than the torch the
                // crew is walking around with. With the torch set to 2x or infinite the crew's circle
                // would otherwise out-reach the wolf's, and the hunted would spot the hunter first.
                if (werewolf != null && p.PlayerId == werewolf.PlayerId) {
                    float imp = ship.MaxLightRadius
                                * GameOptionsManager.Instance.currentNormalGameOptions.ImpostorLightMod;
                    result = Mathf.Max(imp, TorchRadius(ship));
                    return true;
                }
                // The Lighter keeps whatever TOR computed for him (explicit carve-out) - TOR's own value,
                // not one a Beacon or Scout grant raised first (audit 04.10.). The Giant bonus and the
                // Blind hex still apply (audit 21.10.: the raw value dropped both, a hex on him was wasted).
                if (Lighter.lighter != null && p.PlayerId == Lighter.lighter.PlayerId) {
                    if (torValue >= 0f) result = torValue * Giant.VisionMult(p) * Poltergeist.VisionDamp(p);
                    return true;
                }
                // The night is the crew's: his fellow Impostors keep their own sight, in the howl night
                // and in the wolf form (audit 04.10.: with "Only As Last Impostor" off the wolf could
                // transform beside living partners, who were then put on a torch as well).
                if (p.Role != null && p.Role.IsImpostor) return false;
                // Paket W2: the Hunter is exempted from the blanket flashlight too - he gets the SAME
                // crew radius as everyone else, scaled up by his own multiplier (option 1504, 1.0-2.5x)
                // instead of a flat value. At "Infinite" there is nothing left to scale.
                if (Hunter.active && Hunter.hunter != null && p.PlayerId == Hunter.hunter.PlayerId) {
                    result = FlashlightInfinite()
                        ? TorchRadius(ship)
                        : CrewBaseRadius(ship) * FlashlightFactor() * Hunter.FlashlightMultiplierValue();
                    return true;
                }
                result = TorchRadius(ship);
                return true;
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] night override failed: {e}");
                return false;
            }
        }


        // ---- The flashlight CONE (the other half of "flashlight") ----
        //
        // The radius above only shrinks the circle. What actually makes a torch is the CONE, and TOR's
        // Lighter shows the exact three pieces it takes (PlayerControlPatch.cs:1463-1488):
        //   1. PlayerControl.IsFlashlightEnabled has to say yes for the local player,
        //   2. PlayerControl.AdjustLighting has to hand the light source over to the flashlight setup:
        //      lightSource.SetupLightingForGameplay(true, width, TargetFlashlight.transform),
        //   3. SetFlashlightInputMethod picks how the cone is aimed (mouse / stick).
        // TOR owns BOTH of those methods with prefixes that return false and hard-code "only the
        // Lighter" (IsFlashlightEnabled sets __result = false for everyone else), so POSTFIXES are the
        // only way in - the same rule as the radius patch above.
        //
        // All of this is strictly LOCAL: a cone only ever exists on the client whose own light it is,
        // and it is never sent anywhere.

        // TOR's own Lighter default (option 113 "Flashlight Width", 0.1-1.0). The Hunter's cone is
        // widened by the same multiplier that already scales his radius (option 1504), so one setting
        // shapes his whole torch instead of adding a second slider for it.
        private const float ConeWidth = 0.3f;

        // True while WE are the ones holding the cone on. It is what tells "switch our torch off again"
        // apart from "this client never had one" - without it the postfix would also stamp
        // enableFlashlight=false onto the Lighter's cone and onto Fungle's own night flashlight.
        private static bool coneIsOurs;
        private static bool coneWarned;

        private static bool IsLocalLighter() {
            var me = UCFast.Me;
            return me.Exists() && Lighter.lighter.Exists() && Lighter.lighter.PlayerId == me.PlayerId;
        }

        // Who walks the dark with a torch: everybody EXCEPT the wolf (he owns the dark with full
        // impostor vision), the Lighter (TOR already gives him his own cone) and the dead (ghosts see
        // everything anyway). Exactly the carve-out list of the radius postfix above.
        private static bool LocalWantsCone() {
            try {
                if (!WolfDarkActive()) return false;
                var me = UCFast.Me;
                if (me.Gone() || me.Info().Gone() || me.Info().IsDead || me.Info().Disconnected) return false;
                if (werewolf.Exists() && me.PlayerId == werewolf.PlayerId) return false;
                if (IsLocalLighter()) return false;
                if (me.Info().Role.Exists() && me.Info().Role.IsImpostor) return false;   // see ApplyNightOverride
                return true;
            } catch {
                return false;
            }
        }

        private static float LocalConeWidth() {
            float w = ConeWidth;
            var me = PlayerControl.LocalPlayer;
            if (Hunter.active && Hunter.hunter != null && me != null && Hunter.hunter.PlayerId == me.PlayerId)
                w *= Hunter.FlashlightMultiplierValue();
            return Mathf.Clamp(w, 0.1f, 1f);
        }

        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.IsFlashlightEnabled))]
        static class FlashlightEnabledPatch {
            public static void Postfix(PlayerControl __instance, ref bool __result) {
                try {
                    if (__instance == null || !__instance.Mine()) return;
                    if (LocalWantsCone()) __result = true;
                } catch { }
            }
        }

        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.AdjustLighting))]
        static class AdjustLightingPatch {
            public static void Postfix(PlayerControl __instance) {
                try {
                    if (__instance == null || !__instance.Mine()) return;
                    bool want = LocalWantsCone();
                    if (!want && !coneIsOurs) return;   // nothing of ours to set, nothing to undo
                    if (__instance.lightSource == null || __instance.TargetFlashlight == null) return;
                    coneIsOurs = want;
                    __instance.SetFlashlightInputMethod();
                    __instance.lightSource.SetupLightingForGameplay(
                        want, LocalConeWidth(), __instance.TargetFlashlight.transform);
                } catch (Exception e) {
                    if (!coneWarned) {   // per-frame path - report it once, never spam the log
                        coneWarned = true;
                        UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] flashlight cone failed: {e}");
                    }
                }
            }
        }

        // The cone is edge-triggered: AU calls AdjustLighting on its own schedule only, so every change
        // of our own condition (transform, revert, silver wound, death, meeting, round end) has to ask
        // for it. One bool compare per frame, one call per actual change.
        private static void TickCone() {
            if (LocalWantsCone() == coneIsOurs) return;
            try {
                var me = UCFast.Me;
                if (me.Exists()) me.AdjustLighting();   // the postfix above does the actual work
            } catch { }
        }

        // The torch has to be TURNED OFF, not just forgotten: dropping the flag alone would leave it
        // burning into the next lobby (the resetVariables lobby-leak rule).
        private static void ForceConeOff() {
            if (!coneIsOurs) return;
            coneIsOurs = false;
            try {
                var me = PlayerControl.LocalPlayer;
                if (me != null && me.lightSource != null && me.TargetFlashlight != null) {
                    me.SetFlashlightInputMethod();
                    me.lightSource.SetupLightingForGameplay(false, ConeWidth, me.TargetFlashlight.transform);
                }
            } catch { }
        }

        // Nobody fixes the lights while the beast is out. Same shape TOR uses to keep the Swapper away
        // from the switches (UsablesPatch.cs:295-303), so both postfixes simply run one after another.
        [HarmonyPatch(typeof(SwitchMinigame), nameof(SwitchMinigame.Begin))]
        static class SwitchBeginPatch {
            public static void Postfix(SwitchMinigame __instance) {
                try {
                    if (WolfDarkActive() && __instance != null) __instance.Close();
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogWarning($"[Werewolf] switch block failed: {e.Message}");
                }
            }
        }

        // ====================================================================
        // Wolf-form restrictions (option 1516): no vent, no report
        // ====================================================================

        // Postfix (not a competing prefix): TOR replaces Vent.CanUse wholesale with a prefix that
        // returns false, so this postfix gets the final word on canUse/couldUse. TOR's Vent.Use prefix
        // consults CanUse before venting, so the block reaches the actual vent attempt too.
        [HarmonyPatch(typeof(Vent), nameof(Vent.CanUse))]
        static class VentBlockPatch {
            public static void Postfix(ref float __result,
                                       [HarmonyArgument(0)] NetworkedPlayerInfo pc,
                                       [HarmonyArgument(1)] ref bool canUse,
                                       [HarmonyArgument(2)] ref bool couldUse) {
                try {
                    if (!wolfForm || !RestrictionsOn() || werewolf == null || pc == null) return;
                    if (pc.PlayerId != werewolf.PlayerId) return;
                    canUse = couldUse = false;
                    __result = float.MaxValue;
                } catch { }
            }
        }

        // A beast does not sabotage. Exactly the shape TOR uses to keep the Janitor away from the
        // sabotage map (UsablesPatch.cs:205-215) - a Refresh postfix, so the button is re-disabled
        // right after the game re-enables it, instead of racing it from HudManager.Update.
        [HarmonyPatch(typeof(SabotageButton), nameof(SabotageButton.Refresh))]
        static class SabotageBlockPatch {
            public static void Postfix() {
                try {
                    if (!wolfForm || !RestrictionsOn() || !IsLocalWerewolf()) return;
                    FastDestroyableSingleton<HudManager>.Instance.SabotageButton.SetDisabled();
                } catch { }
            }
        }

        // A beast does not file reports. Returning false here only skips the ORIGINAL DoClick, which is
        // exactly the intent (TOR's own prefix on the same method does the same for handcuffs).
        [HarmonyPatch(typeof(ReportButton), nameof(ReportButton.DoClick))]
        static class ReportBlockPatch {
            public static bool Prefix() {
                try {
                    if (wolfForm && RestrictionsOn() && IsLocalWerewolf()) return false;
                } catch { }
                return true;
            }
        }

        // ====================================================================
        // Kills: cooldown reduction + blood ring + death of the beast
        // ====================================================================
        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.MurderPlayer))]
        static class MurderPatch {
            // "Wolf Form Ignores Bait": the transformation is a loud, timed window, and losing it to
            // the one Bait the wolf happened to run into ends the whole ability before it starts.
            // Two things have to go, and they sit on either side of TOR's own postfix
            // (PlayerControlPatch.MurderPlayerPatch.Postfix), which is what arms the Bait:
            //   - the orange kill flash it shows the killer: suppressed by turning TOR's own
            //     Bait.showKillFlash off for the duration of this one call (prefix + finalizer, so a
            //     throwing patch further down the chain can never leave it off),
            //   - the queued self-report itself: removed from Bait.active afterwards.
            // Only the wolf FORM is exempt. A werewolf killing as a plain impostor triggers the Bait
            // exactly like everyone else.
            private static bool flashSuppressed;

            private static bool SuppressBaitFor(PlayerControl killer, PlayerControl target) {
                try {
                    if (IgnoreBaitInWolfForm == null || !IgnoreBaitInWolfForm.getBool()) return false;
                    if (!active || !wolfForm) return false;
                    if (werewolf == null || killer == null || target == null) return false;
                    if (killer.PlayerId != werewolf.PlayerId) return false;
                    return Bait.bait != null
                           && Bait.bait.Any(x => x != null && x.PlayerId == target.PlayerId);
                } catch {
                    return false;
                }
            }

            [HarmonyPriority(Priority.Low)]  // last postfix: TOR sets its own kill timers before us
            public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target) {
                flashSuppressed = false;
                try {
                    if (!SuppressBaitFor(__instance, target) || !Bait.showKillFlash) return;
                    Bait.showKillFlash = false;
                    flashSuppressed = true;
                } catch { }
            }

            // Runs even when the original or another patch throws - Bait.showKillFlash is a global
            // TOR setting and must never stay off for everyone else.
            [HarmonyPriority(Priority.Low)]  // last postfix: TOR sets its own kill timers before us
            public static void Finalizer() {
                if (!flashSuppressed) return;
                flashSuppressed = false;
                try { Bait.showKillFlash = true; } catch { }
            }

            [HarmonyPriority(Priority.Low)]  // last postfix: TOR sets its own kill timers before us
            public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target) {
                try {
                    if (SuppressBaitFor(__instance, target)) DropQueuedBaitReport(target);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] bait suppression failed: {e}");
                }

                try {
                    if (!active || werewolf == null || target == null || __instance == null) return;
                    // A blocked murder still runs the postfixes: no blood ring, no shortened cooldown,
                    // and a wolf who survives an attack keeps his form.
                    if (target.Data == null || !target.Data.IsDead) return;

                    // The beast itself dies -> the form dies with it, on every client.
                    if (target.PlayerId == werewolf.PlayerId) { EndFormSilent(); return; }

                    if (!wolfForm || __instance.PlayerId != werewolf.PlayerId) return;

                    // Blood ring + bite, drawn by EVERY client from its own copy of the murder: no RPC
                    // needed because wolfForm is already synced (WEREWOLF_PLAN.md §4.6).
                    Vector2 at = target.GetTruePosition();
                    try {
                        foreach (var db in UnityEngine.Object.FindObjectsOfType<DeadBody>()) {
                            if (db != null && db.ParentId == target.PlayerId) { at = db.transform.position; break; }
                        }
                    } catch { }
                    WerewolfFx.SpawnBloodRing(at);
                    UCAssets.PlayWerewolfKillAt(at);

                    // Reduced kill cooldown, owner client only (killTimer is a local value).
                    if (IsLocalWerewolf())
                        __instance.SetKillTimer(BaseKillCooldown() * (1f - KillReductionValue()));
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] MurderPatch failed: {e}");
                }
            }

            // TOR queues the self-report as an entry in Bait.active, counted down by its own
            // baitUpdate (PlayerControlPatch.cs:875) and fired on the KILLER's client. Removing the
            // entry for this victim cancels exactly that one report and touches nothing else - other
            // baited bodies keep their timers.
            private static void DropQueuedBaitReport(PlayerControl target) {
                if (Bait.active == null || Bait.active.Count == 0) return;
                foreach (var entry in new Dictionary<DeadPlayer, float>(Bait.active)) {
                    var dead = entry.Key;
                    if (dead?.player == null || dead.player.PlayerId != target.PlayerId) continue;
                    Bait.active.Remove(dead);
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, 
                        "[Werewolf] wolf form ignored a Bait - self-report cancelled.");
                }
            }
        }

        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Exiled))]
        static class ExiledPatch {
            public static void Postfix(PlayerControl __instance) {
                try {
                    if (!active || werewolf == null || __instance == null) return;
                    if (__instance.PlayerId == werewolf.PlayerId) EndFormSilent();
                } catch { }
            }
        }

        // ====================================================================
        // Meeting: the form never survives a meeting
        // ====================================================================
        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
        static class MeetingStartPatch {
            public static void Postfix() {
                try {
                    meetingsHeld++;
                    EndFormSilent();
                    StopHeartbeat();
                    WerewolfFx.ClearBloodRings(); // the bodies they marked are gone after this meeting
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] MeetingStart failed: {e}");
                }
            }
        }

        // ====================================================================
        // Silver: sheriff bullet (tough rule), traps, deputy handcuffs
        // ====================================================================

        // Every TOR field kill funnels through RPCProcedure.uncheckedMurderPlayer (RPC.cs:480) and the
        // sheriff's shot is sent to every client (Buttons.cs:413-418) before being executed locally.
        //
        // HOST VERDICT (Opus audit round 2, 2026-10-02): the sheriff's wound-or-kill depends on wolfForm,
        // which flips through the werewolf's own RPC and therefore at different moments on each client.
        // A shot within one latency of a form change killed him on some clients and wounded him on
        // others. In Wounds mode every client now holds the sheriff's shot back; the host decides from
        // its own state and broadcasts the verdict (SubSilverVerdict), and every client applies exactly
        // that. The Hunter's bolt and the other silver modes stay synchronous: their outcome does not
        // depend on the form.
        private static bool silverPass;   // set while a host verdict replays TOR's murder

        // Client fallback (review 2026-10-02): the host judges in a prefix on the managed
        // uncheckedMurderPlayer, and .NET tiering can drop that detour. The host then kills by TOR's
        // default and never sends a verdict, while every client held the shot back: the wolf was dead
        // on the host and alive everywhere else. A client that hears nothing within SilverVerdictWait
        // applies the default kill itself, which is what the silent host did.
        private const float SilverVerdictWait = 4f;
        private static float silverWaitSince = -1f;
        private static byte silverWaitSource, silverWaitAnim;

        private static void SilverWaitTick() {
            if (silverWaitSince < 0f) return;
            // the wolf's own client waits longer: a death there sends his ghost role to everybody
            var me = UCFast.Me;
            float wait = me.Exists() && werewolf.Exists() && me.PlayerId == werewolf.PlayerId ? SilverVerdictWait * 2.5f : SilverVerdictWait;
            if (Time.time - silverWaitSince < wait) return;
            silverWaitSince = -1f;
            if (!active || werewolf.Gone() || werewolf.Info().Gone() || werewolf.Info().IsDead) return;
            UnknownsCollectionPlugin.Logger?.LogWarning(
                $"[Werewolf] no silver verdict from the host within {wait:F0} s - applying TOR's default kill.");
            ApplySilverVerdict(silverWaitSource, true, silverWaitAnim);
        }

        private static void ApplySilverVerdict(byte sourceId, bool kill, byte showAnimation) {
            silverWaitSince = -1f;
            if (!active || werewolf == null) return;
            if (kill) {
                if (werewolf.Data == null || werewolf.Data.IsDead) return;
                silverPass = true;
                try { RPCProcedure.uncheckedMurderPlayer(sourceId, werewolf.PlayerId, showAnimation); }
                finally { silverPass = false; }
            } else {
                // The host says "wound", but here the wolf already died: the 4 s fallback fired before a late
                // verdict, or this client's own detour was lost and TOR killed him at once. The host is the
                // truth, so he lives here as well (audit 21.10.: dead here, alive on the host, ghost walking
                // there and the win conditions apart). Same revive as the Paramedic's.
                if (werewolf.Data != null && werewolf.Data.IsDead) ReviveLocally();
                silverHitsTaken++;
                ApplyWound();
            }
        }

        private static void ReviveLocally() {
            try {
                byte id = werewolf.PlayerId;
                werewolf.Revive();
                RoleManager.Instance.SetRole(werewolf, RoleTypes.Impostor);
                // His own client may have handed out a ghost role when he died here; that went over the
                // network, so the owner takes it back the same way.
                var lp = PlayerControl.LocalPlayer;
                if (lp != null && lp.PlayerId == id) { try { werewolf.RpcSetRole(RoleTypes.Impostor, true); } catch { } }
                foreach (var body in UnityEngine.Object.FindObjectsOfType<DeadBody>())
                    if (body != null && body.ParentId == id) UnityEngine.Object.Destroy(body.gameObject);
                try { GameData.Instance?.RecomputeTaskCounts(); } catch { }
                Pelican.ForgetDeath(id);
                UnknownsCollectionPlugin.Logger?.LogWarning("[Werewolf] the host's silver verdict was a wound, but he had died here - revived to match the host.");
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] local revive failed: {e}"); }
        }

        // A Sheriff shot at the werewolf that a non-host HOLDS for the host's verdict (SilverBulletPatch):
        // the kill overlay must not arm on it, the replayed kill (silverPass) arms it (audit 21.10.).
        internal static bool SilverShotHeld(byte sourceId, byte targetId) {
            try {
                if (!active || werewolf == null || silverPass || sourceId == targetId || targetId != werewolf.PlayerId) return false;
                if (Sheriff.sheriff == null || sourceId != Sheriff.sheriff.PlayerId) return false;
                if (Hunter.active && Hunter.hunter != null && sourceId == Hunter.hunter.PlayerId) return false;
                if (SilverMode() != SilverWounds) return false;
                var ac = AmongUsClient.Instance;
                return ac != null && !ac.AmHost;
            } catch { return false; }
        }

        private static void SendSilverVerdict(byte sourceId, bool kill, byte showAnimation) {
            try {
                var w = BeginRpc(SubSilverVerdict);
                w.Write(sourceId);
                w.Write((byte)(kill ? 1 : 0));
                w.Write(showAnimation);
                AmongUsClient.Instance.FinishRpcImmediately(w);
            } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] SendSilverVerdict failed: {e}"); }
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.uncheckedMurderPlayer))]
        static class SilverBulletPatch {
            public static bool Prefix(byte sourceId, byte targetId, byte showAnimation) {
                try {
                    if (!active || werewolf == null) return true;
                    if (targetId != werewolf.PlayerId || sourceId == targetId) return true;

                    // Paket W2: a silver bullet can come from EITHER the current Sheriff.sheriff
                    // (unchanged W1 behaviour) OR the Hunter - who loses that slot as soon as a Deputy
                    // is promoted into it (option 1506, Hunter.ApplySetHunter), so the old check alone
                    // would miss him from that moment on.
                    bool bySheriff = Sheriff.sheriff != null && sourceId == Sheriff.sheriff.PlayerId;
                    bool byHunter = Hunter.active && Hunter.hunter != null && sourceId == Hunter.hunter.PlayerId;
                    if (!bySheriff && !byHunter) return true;

                    // Snapshot BEFORE anything below mutates state - the death sequence is keyed on
                    // "was he a wolf at the moment of the shot", not on whatever wolfForm reads after a
                    // forced revert or the murder's own postfixes have already run.
                    bool wasWolf = wolfForm;
                    Vector2 pos = werewolf.GetTruePosition();

                    // THE HUNTER ALWAYS KILLS, in either form and in every
                    // silver mode - his silver bolts are the whole point of the role, and the toughness
                    // below is what the crew promoted him to overcome. Only the sheriff's stray shot is
                    // survivable.
                    if (byHunter) {
                        if (wasWolf) WerewolfFx.PlaySilverDeath(pos);
                        return true;
                    }

                    if (SilverMode() != SilverWounds) return true; // Kills / Off -> TOR's behaviour, untouched
                    if (silverPass) return true;           // the host's kill verdict, replayed
                    var ac = AmongUsClient.Instance;
                    if (ac == null || !ac.AmHost) {               // wait for the host's verdict
                        if (silverWaitSince < 0f) silverWaitSince = Time.time;   // a second shot keeps the first deadline
                        silverWaitSource = sourceId;
                        silverWaitAnim = showAnimation;
                        return false;
                    }

                    // human form: silver is lethal as always; second sheriff hit: the toughness is spent
                    bool kill = !wasWolf || silverHitsTaken >= 1;
                    SendSilverVerdict(sourceId, kill, showAnimation);
                    if (kill) return true;
                    silverHitsTaken++;
                    ApplyWound();
                    return false;                          // the bullet does not kill - this time
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] SilverBulletPatch failed: {e}");
                    return true;
                }
            }
        }

        // Postfix on the INTERNAL TheOtherRoles.Objects.Trap.triggerTrap, patched by reflection in
        // TryPatch. Public because Harmony has to reach it from outside this class.
        public static void OnTrapperTrap(byte playerId) {
            try {
                if (!active || werewolf == null) return;
                if (TrapperTrapWounds != null && !TrapperTrapWounds.getBool()) return;
                if (playerId != werewolf.PlayerId) return;
                if (!wolfForm) return; // the trap only bites the BEAST, a human impostor just gets stuck
                TrapHitTheWolf();
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] OnTrapperTrap failed: {e}");
            }
        }

        // UC's own Saboteur trap (SaboteurTrap.Trigger runs on every client, same as TOR's).
        [HarmonyPatch(typeof(SaboteurTrap), nameof(SaboteurTrap.Trigger))]
        static class SaboteurTrapPatch {
            public static void Postfix(byte playerId) {
                try {
                    if (!active || werewolf == null) return;
                    if (SaboteurTrapWounds != null && !SaboteurTrapWounds.getBool()) return;
                    if (playerId != werewolf.PlayerId || !wolfForm) return;
                    TrapHitTheWolf();
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] SaboteurTrapPatch failed: {e}");
                }
            }
        }

        // Silver handcuffs (option 1482, USER variant): being cuffed does not block the transformation,
        // it CANCELS it - the wolf darkness ends early. deputyUsedHandcuffs (RPC.cs:676) runs on every
        // client, so the werewolf's own client is gated in as the single sender of the revert.
        // Same rule by STATE (review 2026-10-02, UC-12): the postfix below sits on a managed TOR
        // method whose detour .NET tiering can drop. TOR's body still adds the wolf to
        // Deputy.handcuffedPlayers on every client and removes him when the cuffs run out, so the wolf's
        // own client reverts once per cuffing here too. cuffSeen keeps it to one revert per cuffing,
        // exactly like the postfix (a transformation started later in the same cuffing stands).
        private static bool cuffSeen;

        // Owner only. The howl's night ends on the cuffs like the form does, or they would expose the bluff.
        private static void EndNight() { if (wolfForm) SendSetForm(false, 0f); else SendSetHowl(false, 0f); }

        private static void HandcuffTick() {
            if (!active || werewolf.Gone() || !IsLocalWerewolf()) return;
            bool cuffed = Deputy.handcuffedPlayers != null && Deputy.handcuffedPlayers.Contains(werewolf.PlayerId);
            if (!cuffed) { cuffSeen = false; return; }
            if (cuffSeen) return;
            cuffSeen = true;
            if (!wolfForm && !howlNight) return;
            if (DeputyHandcuffsRevert != null && !DeputyHandcuffsRevert.getBool()) return;
            RoundLog.Info(UnknownsCollectionPlugin.Logger, "[Werewolf] cuffed in the wolf's night - ending it (state check).");
            EndNight();
        }

        [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.deputyUsedHandcuffs))]
        static class HandcuffPatch {
            public static void Postfix(byte targetId) {
                try {
                    if (!active || werewolf == null || (!wolfForm && !howlNight)) return;
                    if (DeputyHandcuffsRevert != null && !DeputyHandcuffsRevert.getBool()) return;
                    if (targetId != werewolf.PlayerId) return;
                    if (!IsLocalWerewolf()) return;
                    cuffSeen = true;
                    EndNight();
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] HandcuffPatch failed: {e}");
                }
            }
        }

        // ====================================================================
        // Role identity
        // ====================================================================
        [HarmonyPatch(typeof(RoleInfo), nameof(RoleInfo.getRoleInfoForPlayer))]
        static class RoleInfoPatch {
            public static void Postfix(PlayerControl p, ref List<RoleInfo> __result) {
                try {
                    if (!active || werewolf.Gone() || p.Gone() || !UCFast.Same(p, werewolf) || __result == null) return;
                    bool replaced = false;
                    for (int i = 0; i < __result.Count; i++) {
                        if (__result[i] != null && __result[i].roleId == RoleId.Impostor) {
                            __result[i] = WerewolfInfo();
                            replaced = true;
                        }
                    }
                    if (!replaced) __result.Insert(0, WerewolfInfo());
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] RoleInfo postfix failed: {e}");
                }
            }
        }
    }
}
