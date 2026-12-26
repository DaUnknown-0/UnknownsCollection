// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * Unknown's Collection - a separate BepInEx plugin that layers brand-new "roles" on top of
 * The Other Roles WITHOUT modifying TOR's source. Like the Revenger in "Useful TOR Stuff",
 * each role is built from Harmony patches: own RoleInfo (display tag), CustomButton/meeting UI,
 * a small custom RPC, and host-authoritative game logic.
 *
 * Roles and modifiers: each one lives in its own file (Tesla.cs, Saboteur.cs, Werewolf.cs, ...); the
 * README lists them all, and ID-Registry.md (in the TOR Mod folder) owns every option ID, RPC module
 * byte and draft sentinel. This header no longer keeps its own list, it only went stale.
 */

global using Il2CppInterop.Runtime;
global using Il2CppInterop.Runtime.Attributes;
global using Il2CppInterop.Runtime.InteropTypes;
global using Il2CppInterop.Runtime.InteropTypes.Arrays;
global using Il2CppInterop.Runtime.Injection;

using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UnknownsCollection;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInProcess("Among Us.exe")]
[BepInDependency("me.eisbison.theotherroles", BepInDependency.DependencyFlags.HardDependency)]
public class UnknownsCollectionPlugin : BasePlugin
{
    public const string PluginGuid = "com.tormod.unknownscollection";
    public const string PluginName = "Unknown's Collection";
    public const string PluginVersion = "1.7.0";
    public static readonly System.Version Version = System.Version.Parse(PluginVersion);

    // MODULE BYTES, not callIds (since the RPC consolidation).
    //
    // All of Unknown's Collection now speaks over ONE custom callId - UCRpc.CallId = 230 - and the
    // byte below is written directly after it to say WHICH module a message belongs to (see UCRpc.cs
    // for the rationale). The values are the historical per-module callIds and were kept unchanged
    // so logs, comments and ID-Registry.md still line up; they no longer occupy anything in TOR's
    // callId space, they only have to be unique WITHIN this mod.
    //
    // The bytes in use run from 190 to 234, plus 245 (UCOnlineHats); see the constants below and ID-Registry.md.
    //
    // Consequence: only ONE byte (230) has to stay free globally instead of 18. TOR's CustomRPC enum
    // currently runs 100-183 and keeps growing; the watchdog in Load() below shouts if it ever gets
    // close to our channel. Other DaUnknown mods: 104/105/139/167 (TOR refs), 200-202/250-251
    // (ChanceMod), 240 + 244-254 (Useful TOR Stuff).
    public const byte TeslaRpcId = 190;
    public const byte VersionHandshakeRpcId = 191;
    public const byte SaboteurRpcId = 192;
    public const byte PoisonerRpcId = 193;
    public const byte SilencerRpcId = 194;
    public const byte IllusionistRpcId = 195;
    public const byte SiphonerRpcId = 196;
    public const byte WitnessRpcId = 197;
    public const byte BugRpcId = 198;
    public const byte ManiacRpcId = 199;
    public const byte FollowerRpcId = 207; // 200 conflicts with another DaUnknown mod's reserved range
    public const byte ShadeRpcId = 205;   // 201 conflicts with Chance.ChaosRpcId
    public const byte CopycatRpcId = 206; // 202 conflicts with Chance.ChaosModifierClearRpcId
    public const byte ScoutRpcId = 203;
    public const byte BeaconRpcId = 204;
    public const byte PoltergeistRpcId = 208;
    public const byte CollectorRpcId = 209;
    public const byte ManipulatorRpcId = 210;
    public const byte WerewolfRpcId = 211;
    public const byte PelicanRpcId = 212;
    public const byte PlayerTuningRpcId = 213; // host tooling: per-player speed/cooldown/vent/tasks
    public const byte AuditorRpcId = 214;
    public const byte GamblerRpcId = 215;  // crew MODIFIER, no draft entry (rides on top of a role)
    public const byte NecromancerRpcId = 216;  // neutral; raises corpses (Sub 0 set, Sub 1 raise)
    public const byte ColorGrantRpcId = 217;   // host tooling: ask a player to change colour
    public const byte StalkerRpcId = 218;      // neutral; stalk a target unseen, then strike (Sub 0 set, 1 meter, 2 complete, 3 fallback, 4 set-target)
    public const byte VoidRpcId = 219;         // crew MODIFIER; one ejection passes through (Sub 0 set, Sub 1 triggered)
    public const byte KingRpcId = 220;         // crew; no tasks, knows the advisor's role, carries the VIP (Sub 0 set)
    public const byte SleepwalkerRpcId = 221;  // MODIFIER; wakes up elsewhere after meetings (Sub 0 set, Sub 1 wake x/y)
    public const byte LastWordsRpcId = 222;    // MODIFIER; a sentence posted after the carrier's death (Sub 0 set, Sub 1 words)
    public const byte SixthSenseRpcId = 223;   // crew MODIFIER; pulses near a ready killer (Sub 0 set, Sub 1 ready)
    public const byte ColorblindRpcId = 224;   // MODIFIER; sees everyone in grey (Sub 0 set)
    public const byte ParamedicRpcId = 225;    // crew; revives a fresh body (Sub 0 set, 1 request, 2 revive)
    public const byte JudgeRpcId = 247;        // crew; overrules one meeting (Sub 0 set, 1 request, 2 verdict); module byte on channel 230
    public const byte SurveyorRpcId = 226;     // crew; marks rooms, sees the head count (Sub 0 set)
    public const byte HypnotistRpcId = 227;    // impostor; steers a victim's vote (Sub 0 set, 1 hypnotize, 2 pick)
    public const byte MixerRpcId = 232;        // crew; mixes a player's role (Sub 0 set, 1 mix, 2 notify, 3 revenge, 4 shoot, 5 tor-swap, 6 result)
    public const byte CursedPirateRpcId = 234; // impostor; dead, marks prey for his teammates (Sub 0 set, 1 mark)
    public const byte OnlineHatsRpcId = 245;   // online hat catalogue: which streamed hats a player wears, see UCOnlineHats
    public const byte GuessPickRpcId = 233;    // the UC role a guesser picked in TOR's grid (guesserId, index; 255 = no UC role), see UCGuessNames
    public const byte SkinwalkerRpcId = 228;   // impostor; wears the victim's skin (Sub 0 set, 1 skin)
    public const byte GiantRpcId = 229;        // MODIFIER; bigger, slower, sees further (Sub 0 set)
    public const byte FakerRpcId = 231;        // impostor; lays a fake body of a living player (Sub 0 set, 1 place)
    public const byte BellringerRpcId = 248;   // crew; bells ring on kills nearby (Sub 0 set, 1 place, 2 ring); module byte on channel 230
    public const byte MistweaverRpcId = 249;   // impostor; fog patches that cut crew vision (Sub 0 set, 1 fog); module byte on channel 230
    public const byte MuddyBootsRpcId = 200;   // modifier; boot prints everyone sees (Sub 0 set)

    public static ManualLogSource Logger { get; private set; }
    public static ConfigEntry<bool> BugGlitchEnabled { get; set; }
    public static ConfigEntry<bool> MusicWerewolf { get; set; }
    public static ConfigEntry<bool> MusicPelican { get; set; }
    public static ConfigEntry<bool> MusicReactor { get; set; }
    public static ConfigEntry<string> PreviousHatBeforeLock { get; set; }
    public static ConfigEntry<string> AssetSource { get; set; }

    internal static Assembly TORAssembly;

    public override void Load()
    {
        Logger = Log;
        Logger.LogInfo($"{PluginName} v{PluginVersion} loading...");
        // Before any patch: patches on game methods are built once after all plugins loaded (start time, HarmonyBatch).
        HarmonyBatch.Install(Config.Bind("Performance", "Batch Harmony Patches At Start", true,
            "Build every patched game method once after all plugins have loaded instead of once per patch (faster start).").Value,
            s => Logger.LogInfo("[HarmonyBatch] " + s));

        var enabled = Config.Bind("General", "Enabled", true, "Enable this mod");
        if (!enabled.Value) {
            // Register in the Mod Manager EVEN WHEN DISABLED, then stop. Without this the mod
            // vanishes from the manager's list the moment someone switches it off - and the only
            // switch to turn it back on lives in exactly that list, so the mod could never be
            // re-enabled from inside the game (chicken and egg; it took editing the .cfg by hand).
            // Nothing else runs: no patches, no options, no RPC channel.
            RegisterInModManager(enabled);
            Logger.LogInfo($"{PluginName} is disabled in config - skipping load (still listed in the Mod Manager).");
            return;
        }

        TORAssembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "TheOtherRoles");

        var harmony = new Harmony(PluginGuid);

        // Collision watchdog for our single custom callId (see UCRpc.cs). TOR's CustomRPC enum grows
        // with every release; if it ever reaches our channel (or Useful TOR Stuff's), the two mods
        // would silently mis-parse each other's payloads. Reflection-only, log-only, once per start.
        WarnOnRpcIdCollisions();

        // Mod-presence handshake receiver on the shared UC channel. It has no TryPatch (all its
        // patches are attribute-based), so the registration happens here - and BEFORE the roles, so
        // a very early lobby broadcast can never find the channel unregistered.
        TeslaVersionHandshake.RegisterRpc();

        // Every option created from here to the end of Load is this mod's (HostOptionGate).
        var optionsBefore = HostOptionGate.Snapshot();

        // Kill cutscenes: host options (per family + per role), see UCKillOverlay.CreateOptions.
        UCKillOverlay.CreateOptions();

        // The Tesla role. CreateOptions must run after TOR's CustomOptionHolder.Load() (guaranteed
        // by the hard dependency). Most patches are attribute-based and picked up by PatchAll below;
        // TryPatch adds the reflection patch on TOR's resetVariables + resolves the UncheckedMurder RPC.
        Tesla.CreateOptions();
        Tesla.TryPatch(harmony);

        // The Saboteur role (Impostor). Same construction as the Tesla: options after TOR's
        // CustomOptionHolder.Load(), reflection setup in TryPatch, attribute patches via PatchAll.
        Saboteur.CreateOptions();
        Saboteur.TryPatch(harmony);

        // The Silencer role (Impostor). Mutes a marked player (vote + chat) for the next meeting.
        Silencer.CreateOptions();
        Silencer.TryPatch(harmony);

        // The Siphoner role (Crewmate). Drains a nearby Impostor's kill cooldown (host-authoritative).
        Siphoner.CreateOptions();
        Siphoner.TryPatch(harmony);

        // The Witness role (Crewmate). Sole-witness sighting -> red name, body-report reveal, anon notes.
        Witness.CreateOptions();
        Witness.TryPatch(harmony);

        // The Poisoner role (Impostor). Kills poison bodies; reporter dies after X meetings unless saved by Medic.
        Poisoner.CreateOptions();
        Poisoner.TryPatch(harmony);

        // The Illusionist role (Impostor). Records a path and replays it as an unkillable shielded clone.
        Illusionist.CreateOptions();
        Illusionist.TryPatch(harmony);

        // Per-player settings (config file + in-game toggle via UC Options menu).
        IdeasPackDiag.Enabled = Config.Bind("Diagnostics", "Ideas Pack Test", false,
            "Autotest only: in freeplay makes the local player Giant + Surveyor after 10 s and saves BepInEx/UC_ideas_diag.png.");
        Sleepwalker.DiagProbe = Config.Bind("Diagnostics", "Sleepwalker Probe", 0,
            "Autotest only: starts a Freeplay on map (value - 1, e.g. 3 = Polus), probes wake-up spots once and photographs them into UCShots. 0 = off (default).");
        BugGlitchEnabled = Config.Bind("Bug", "Bug Win Glitch Effects", true,
            "Enable visual/sound glitch effects on the Bug win screen");
        // Custom kill cutscenes: HOST options since 2026-10-07 (UCKillOverlay.CreateOptions, one switch
        // per family and per role); the former per-player "KillAnimations" config section is retired.
        // Music beds (UCMusic channel). Purely local taste - a player
        // who mutes them still sees every gameplay effect, so these are NOT host-synced. The reactor
        // score additionally has a host option (1483) that decides whether it exists in the round at
        // all; this switch only decides whether THIS client hears it.
        MusicWerewolf = Config.Bind("Music", "Werewolf Form Music", true,
            "Play the wolf-form music while the werewolf is transformed.");
        MusicPelican = Config.Bind("Music", "Pelican Hunt Music", true,
            "Play the hunt music during the pelican's final chase.");
        MusicReactor = Config.Bind("Music", "Reactor Music", true,
            "Play the reactor/seismic sabotage score (only ever heard if the host enabled it in the game options).");
        // Bookkeeping for the role-costume hat locks (UCHats.TickHatLock): the last hat this player
        // wore that is NOT a role costume (Werewolf / Monster Hunter), so a lobby that locks one can
        // swap it back - even across a game restart. Written by the mod, not meant to be edited by
        // hand. The config KEY still says "Werewolf" so an existing entry keeps working.
        AssetSource = Config.Bind("Assets", "Download source", "",
            "Where the large pictures and sounds (hats, button animations, eject scene, music) are downloaded from. " +
            "Empty = the UnknownsCollection-Assets repository at the tag of this build. Only that repository or a local " +
            "test server (http://127.0.0.1:...) is accepted.");
        PreviousHatBeforeLock = Config.Bind("Cosmetics", "Last Hat Before Werewolf", "",
            "Internal: the hat worn before a role-costume hat, restored while that role is enabled.");

        // The Bug role (Neutral). Survive until the end and win with the winning team.
        Bug.CreateOptions();
        Bug.TryPatch(harmony);

        // The Maniac role (Impostor). Plant a bomb on a player that can be passed before detonation.
        Maniac.CreateOptions();
        Maniac.TryPatch(harmony);

        // The Follower role (Neutral). Copy the role of the first player to die.
        Follower.CreateOptions();
        Follower.TryPatch(harmony);

        // The Shade role (Impostor). Victim's body disappears; others find it by proximity.
        Shade.CreateOptions();
        Shade.TryPatch(harmony);

        // The Copycat role (Neutral). Copies witnessed abilities, wins with winning team if alive.
        Copycat.CreateOptions();
        Copycat.TryPatch(harmony);

        // The Scout role (Crewmate). Goes transparent and fast; lights don't affect during ability.
        Scout.CreateOptions();
        Scout.TryPatch(harmony);

        // The Beacon role (Crewmate). Lights never affect them; nearby crew share their vision.
        Beacon.CreateOptions();
        Beacon.TryPatch(harmony);

        // The Poltergeist (ghost role, keeps its original team). The first player to die rises and
        // haunts: door slams, hexes, a ghost hand on reactor consoles and a manifest disguise.
        Poltergeist.CreateOptions();
        Poltergeist.TryPatch(harmony);

        // The Collector role (Neutral). Collect hidden relics scattered over the map to win alone.
        Collector.CreateOptions();
        Collector.TryPatch(harmony);

        // The Manipulator role (Impostor). Makes the admin table and vitals lie for a while.
        Manipulator.CreateOptions();
        Manipulator.TryPatch(harmony);

        // The Werewolf role (Impostor). As the last living Impostor he can charge up in the dark and
        // turn into a beast: unfixable darkness, flashlight vision for everyone else, and silver as
        // his only weakness.
        Werewolf.CreateOptions();
        Werewolf.TryPatch(harmony);

        // The corpse the beast leaves behind (option only - the swap runs from the Werewolf's own
        // HUD tick, its resets are attribute-based patches picked up by PatchAll below). Must follow
        // Werewolf.CreateOptions(): the option hangs under the werewolf spawn rate.
        WerewolfCorpse.CreateOptions();

        // The Hunter (Paket W2) - not a spawnable role but the Sheriff's ENDGAME: once every
        // non-Werewolf Impostor is dead and the beast is still alive, the Sheriff is promoted into a
        // silver-armed hunter. Its options hang off the Werewolf spawn rate, so CreateOptions must run
        // AFTER Werewolf.CreateOptions() above.
        Hunter.CreateOptions();
        Hunter.TryPatch(harmony);

        // The Pelican (Paket W3) - a SOLO NEUTRAL with his own win condition: he swallows his victims
        // instead of killing them (no corpse until a meeting digests them or his own death frees them)
        // and wins as the last survivor. Once only he and one other player are left, the hunt starts:
        // a public countdown, no meetings, no reports, no vents, no abilities - eat or lose.
        Pelican.CreateOptions();
        Pelican.TryPatch(harmony);

        // The Auditor (Impostor). Every task a living crewmate finishes lands in his own task list;
        // doing it himself resets that exact task for that exact crewmate (server-authoritative, so
        // the task bar really drops). His kill cooldown scales with the number of reverts.
        Auditor.CreateOptions();
        Auditor.TryPatch(harmony);

        // The Gambler (crew MODIFIER, the first one in this mod). Predicts what the round will do;
        // every bet is settled inside a meeting so a win never leaks information early. Tier decides
        // the stake: speed, own tasks, and at the top the impostors' kill cooldown.
        Gambler.CreateOptions();
        Gambler.TryPatch(harmony);

        // The Necromancer (Neutral): raises fresh corpses into a silent army - thralls look alive,
        // vote with weight zero, cannot guess; he wins when enough of "the living" are his. Dies he,
        // dies the army. Mutually exclusive with the Poltergeist (option), see Necromancer.cs.
        Necromancer.CreateOptions();
        Necromancer.TryPatch(harmony);

        // The Stalker (Neutral): watches one target from a narrow torch cone without being seen by
        // anyone; at 100 % he may strike, and any death of the target then wins him the game.
        Stalker.CreateOptions();
        Stalker.TryPatch(harmony);

        // The Void (crew MODIFIER): one ejection passes through him (the exile screen shows the void
        // swallowing him instead), his own vote never counts.
        VoidModifier.CreateOptions();
        VoidModifier.TryPatch(harmony);

        // The King (Crewmate): no tasks, no powers; knows his advisor's starting role and carries the
        // VIP crown with a royal death flash.
        King.CreateOptions();
        King.TryPatch(harmony);

        // The Sleepwalker (MODIFIER): dozes off in the meeting and wakes up in a random room after
        // the exile screen - no start-of-round alibi, always alone at first. Host picks the spot.
        Sleepwalker.CreateOptions();
        Sleepwalker.TryPatch(harmony);

        // Last Words (MODIFIER): one sentence written during the round (N), posted anonymously in
        // the first meeting after the carrier's death. Lies included.
        LastWords.CreateOptions();
        LastWords.TryPatch(harmony);

        // Sixth Sense (crew MODIFIER): the screen edge pulses while a killer with a READY kill
        // stands in range - that, never who. Killers announce their own readiness transitions.
        SixthSense.CreateOptions();
        SixthSense.TryPatch(harmony);

        // Colorblind (MODIFIER): every player is camouflage-grey for the carrier, all game long,
        // on the map, in the meeting and in the chat. Names and hats stay (option).
        Colorblind.CreateOptions();
        Colorblind.TryPatch(harmony);

        // Ideas pack 2026-10-02: Paramedic and Surveyor (crew), Hypnotist and Skinwalker (impostor),
        // Giant (modifier). Options 1740-1768, RPC modules 225-229, draft sentinels 222-225.
        Paramedic.CreateOptions();
        Paramedic.TryPatch(harmony);
        Surveyor.CreateOptions();
        Surveyor.TryPatch(harmony);
        // Judge (crew). Options 1870-1874, RPC module 247, draft sentinel 241.
        Judge.CreateOptions();
        Judge.TryPatch(harmony);
        Hypnotist.CreateOptions();
        Hypnotist.TryPatch(harmony);
        Skinwalker.CreateOptions();
        Skinwalker.TryPatch(harmony);
        // Faker (impostor, 2026-10-08): a fake body of a living player. Options 1794-1798, RPC module 231.
        Faker.CreateOptions();
        Faker.TryPatch(harmony);
        // Bellringer (crew) and Mistweaver (impostor). Options 2260-2272,
        // RPC modules 248/249, draft sentinels 242/243.
        Bellringer.CreateOptions();
        Bellringer.TryPatch(harmony);
        Mistweaver.CreateOptions();
        Mistweaver.TryPatch(harmony);
        Giant.CreateOptions();
        Giant.TryPatch(harmony);
        // Muddy Boots (modifier): options 1880-1883, RPC module 200, sentinel 239.
        MuddyBoots.CreateOptions();
        MuddyBoots.TryPatch(harmony);

        // Mixer (crew, User 2026-10-02): options 1769-1773, RPC module 232, draft sentinel 226.
        Mixer.CreateOptions();
        Mixer.TryPatch(harmony);
        UCGuessNames.TryPatch(harmony);

        // Cursed Pirate (impostor, User 2026-10-02): options 1774-1779, RPC module 234, draft sentinel 227.
        CursedPirate.CreateOptions();
        CursedPirate.TryPatch(harmony);

        // Reactor music (Paket R) - not a role: a score for the reactor/seismic sabotage that is
        // written against the REAL ICriticalSabotage countdown, so the blast in its finale lands on
        // the explosion. Off by default; runs on the UCMusic channel at the mod's highest priority.
        ReactorMusic.CreateOptions();
        ReactorMusic.TryPatch(harmony);

        // PlayerTuning - remote-control surface for host tooling (per-player speed/cooldown/vent
        // ban/task replacement, module byte 213). No options, no own game logic; the Harmony
        // patches are attribute-based and come in via PatchAll below.
        PlayerTuning.TryPatch(harmony);

        // Publish this mod's role colours (by option ID and by name) so the settings list can print
        // them in colour instead of white. Must run after every CreateOptions above (it reads the
        // SpawnRate IDs) and before UCLocalization below, which rewrites the option names.
        UCOptionColors.Register();

        // Localization: loads the uc.* tables and translates UC's RoleInfos + options by
        // matching their pristine English text (follows UTS's UTS.Loc.ActiveCode/Epoch via
        // the poll patches picked up by PatchAll below). Must run AFTER every CreateOptions
        // above so the first-pass originals are complete.
        UCLocalization.Initialize();

        // All attribute-based [HarmonyPatch] classes in this assembly (Tesla patches + handshake +
        // the PingTracker version line + UCOptionsPatch).
        harmony.PatchAll(typeof(UnknownsCollectionPlugin).Assembly);
        // The role picks at the intro run in a shuffled order, not in registration order (7.1).
        UCPromotion.CentralizePicks(harmony);

        // Reflection-based patch (internal TOR type): inject the Tesla/Saboteur spawn rates into the
        // Role Draft so the draft respects their configured rate + 100% force.
        UCRoleDraft.PatchDraftData(harmony);

        // Self-updater: checks GitHub releases and offers an in-game update (channel-aware: follows the
        // shared test-versions toggle). Must exist before registration so the repo fields resolve.
        var updater = AddComponent<UnknownsCollectionUpdater>();
        // Large pictures and sounds from the asset repository (UCAssetStore): checks the cache in the background
        // and downloads what is missing. Started before UCHats, which reads its hat files during this Load().
        try { UCAssetStore.Start(updater, AssetSource.Value); }
        catch (Exception e) { Logger.LogWarning($"[UC/Assets] start failed: {e.Message}"); }

        // Host tooling: ask a player to change colour (they have to accept). The RPC receiver and
        // the two screens; the palette entry itself is an attribute patch picked up by PatchAll.
        // The palette slots FIRST: UCColorGrant needs them to exist before it can hand one out,
        // and this is a direct call rather than a patch because TOR built its palette during its
        // own Load, before anything here could patch that method (see UCColors.Install).
        UCColors.Install();
        UCColorGrant.RegisterRpc();
        AddComponent<UCColorGrantUI>();

        // Register in the shared Mod Manager registry (cross-plugin, via AppDomain - no hard reference
        // to Useful TOR Stuff). Mirrors how ForceImpostorMod registers itself.
        RegisterInModManager(enabled);

        // Cosmetic button animations (flipbook icons). Init() only forces the
        // static ctor so its UCFx tick/reset registration happens before the first round.
        UCButtonAnim.Init();

        // Custom role kill overlays (Tesla/Saboteur-task/Poisoner/Shade/Maniac). Same pattern.
        UCKillOverlay.Init();

        // Trap cleanup registration (frees trap-frozen players on round reset AND game end).
        SaboteurTrap.Init();

        // Own custom hats ("Virus", "Werbetafel", full-body "Werewolf"). Extracts the PNGs into
        // TOR's TheOtherHats folder and registers them through reflection - TOR itself stays
        // untouched (see UCHats.cs). Purely cosmetic, deliberately NOT gated on the mod handshake.
        UCHats.TryPatch(harmony);
        // Hats without a mod update (2026-11-05): list and pictures from the asset repository, live (UCOnlineHats.cs).
        try { UCOnlineHats.Start(updater, UCHats.HatsDir); }
        catch (Exception e) { Logger.LogWarning($"[UC/OnlineHats] start failed: {e.Message}"); }

        HostOptionGate.AddNewSince(optionsBefore);
        Logger.LogInfo($"{PluginName} v{PluginVersion} loaded.");
    }

    // Reads TOR's internal CustomRPC enum via reflection and warns if TOR ever grew into the byte
    // range our (and the sibling mods') channels live in. Purely diagnostic: nothing is changed, the
    // log line just tells us to move a channel BEFORE players hit the mis-parse in a live round.
    private void WarnOnRpcIdCollisions()
    {
        try {
            var rpcEnum = TORAssembly?.GetType("TheOtherRoles.CustomRPC");
            if (rpcEnum == null || !rpcEnum.IsEnum) {
                Logger.LogWarning("[UCRpc] TOR's CustomRPC enum not found - RPC collision watchdog skipped.");
                return;
            }

            int highest = -1;
            var collisions = new List<string>();
            foreach (var name in Enum.GetNames(rpcEnum)) {
                int value = Convert.ToInt32(Enum.Parse(rpcEnum, name));
                if (value > highest) highest = value;
                // >= 200: TOR has entered the block the DaUnknown mods reserved for themselves.
                // == 230 / == 240: a direct hit on the Unknown's Collection / Useful TOR Stuff channel.
                if (value >= 200 || value == UCRpc.CallId || value == 240)
                    collisions.Add($"{name}={value}");
            }

            if (collisions.Count > 0)
                Logger.LogWarning(
                    "[UCRpc] TOR's CustomRPC now uses ids in the range reserved by the DaUnknown mods: "
                    + string.Join(", ", collisions)
                    + $". Our channel is {UCRpc.CallId} (Useful TOR Stuff uses 240) - move the affected "
                    + "channel before the next release or RPC payloads will be mis-parsed.");

            Logger.LogInfo($"[UCRpc] channel {UCRpc.CallId}; highest TOR CustomRPC id is {highest}.");
        } catch (Exception ex) {
            Logger.LogWarning($"[UCRpc] RPC collision watchdog failed: {ex.Message}");
        }
    }

    private void RegisterInModManager(ConfigEntry<bool> enabled)
    {
        try {
            var modData = new Dictionary<string, object> {
                { "Guid", PluginGuid },
                { "Name", PluginName },
                { "Version", Version },
                { "RepositoryOwner", UnknownsCollectionUpdater.RepositoryOwner },
                { "RepositoryName", UnknownsCollectionUpdater.RepositoryName },
                { "ButtonColor", new UnityEngine.Color(0.12f, 0.72f, 1f) }, // electric cyan
                { "Enabled", enabled },
                // False while the mod sits disabled: its patches never ran this session, so a
                // re-enable needs a restart. The manager still shows the entry and its switch.
                { "RuntimeEnabled", enabled.Value }
            };
            AppDomain.CurrentDomain.SetData($"ModManager.RegisteredMod.{PluginGuid}", modData);

            // Append our GUID to the shared manifest so GetAllMods() finds us (we are not hardcoded).
            var manifest = AppDomain.CurrentDomain.GetData("ModManager.Manifest") as List<string>
                           ?? new List<string>();
            if (!manifest.Contains(PluginGuid)) {
                manifest.Add(PluginGuid);
                AppDomain.CurrentDomain.SetData("ModManager.Manifest", manifest);
            }
            Logger.LogInfo("Registered Unknown's Collection in the Mod Manager registry + manifest.");
        } catch (Exception ex) {
            Logger.LogError($"Failed to register Unknown's Collection in Mod Manager: {ex}");
        }
    }

    /// <summary>Writes the lines RoundLog kept during the round (roles, deaths, targets), once nothing is secret any more.</summary>
    [HarmonyPatch]
    internal static class RoundLogFlushPatch
    {
        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
        [HarmonyPostfix]
        public static void Ended() => RoundLog.Flush();

        [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
        [HarmonyPostfix]
        public static void Joined() => RoundLog.Flush();
    }

    // PingTracker version line (top corner). Uses the shared vX.Y.Z(.W) formatter so a CI test build
    // (vX.Y.Z.W tag) shows its test number when the shared toggle is on, and a stable build shows vX.Y.Z.
    [HarmonyPatch(typeof(PingTracker), nameof(PingTracker.Update))]
    public static class VersionDisplayPatch
    {
        // The mod name, localized - the click-driven letter-decode animation this line used to play
        // on its own click is retired along with the rest of the old per-mod click handling below;
        // UnknownsCollective.Render() now owns the click entirely (toggle/expand + shared credit).
        private static string ModName => UCLocalization.Tr("uc.ui.modname");

        // PERF: this line only ever changes when the language changes, but it was rebuilt sixty
        // times a second - an interpolation plus a VersionDisplay.FormatRich call per frame. The
        // cache is keyed on the translated name itself rather than hooked to
        // UCLocalization.LanguageApplied: a plain string compare costs nothing next to the rebuild
        // it replaces, needs no subscription to unwind, and is self-healing if the name ever
        // changes by some path that does not raise that event.
        private static string cachedLine;
        private static string cachedForName;
        // FormatRich also depends on the shared "show test versions" switch; without it in the key
        // the line kept its old form after toggling until the language changed or the game restarted.
        private static bool cachedForTest;

        [HarmonyPriority(Priority.Low)]  // after TOR's own PingTracker postfix
        public static void Postfix(PingTracker __instance)
        {
            if (ReferenceEquals(__instance, null) || ReferenceEquals(__instance.text, null) || __instance.text.m_CachedPtr == System.IntPtr.Zero) return;   // no Unity ==: it boxes a bool per call (il2cpp heap), every frame in every mod
            if (PingMemo.Serve(__instance.text)) return;
            string text = __instance.text.text, before = text;
            if (string.IsNullOrEmpty(text)) return;

            string name = ModName;
            bool test = VersionDisplay.ShowTestVersions();
            if (cachedLine == null || !string.Equals(cachedForName, name, StringComparison.Ordinal) || cachedForTest != test)
            {
                cachedForName = name;
                cachedForTest = test;
                cachedLine = $"<color=#1FB8FF>{name}</color> v{VersionDisplay.FormatRich(UnknownsCollectionPlugin.Version)}";
            }

            UnknownsCollective.Contribute(UnknownsCollectionPlugin.PluginGuid, cachedLine);
            text = UnknownsCollective.Render(__instance.text, text);

            // PERF: TextMeshPro rebuilds its mesh on EVERY assignment to .text, even when the
            // string is identical - the setter marks the text dirty without comparing. Six of our
            // mods write this same field one after another each frame (UC, UTS, Chance, HostFix,
            // Nightfall, ForceImpostor) and UnknownsCollective.Render is idempotent within a
            // frame, so at most the first of those writes carries a change. Comparing first turns
            // six rebuilds per frame into one, and into none while the ping text sits still.
            if (!string.Equals(before, text, StringComparison.Ordinal))
                __instance.text.text = text;
            PingMemo.Remember(__instance.text, before, text);
        }
    }
}
