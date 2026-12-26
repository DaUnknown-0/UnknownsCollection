// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * UCAssets - shared asset loaders for ALL Unknown's Collection roles.
 *
 * Button icons are OUR OWN embedded PNGs (drawn in the TOR comic-burst style, tinted with each role's
 * identity color: impostor roles red, Poltergeist violet, Scout teal, Siphoner cyan, the crew-side
 * Saboteur search button blue), so this brings its own sprite loader - TOR's
 * Helpers.loadSpriteFromResources only reads TOR's assembly.
 *
 * Sounds are headerless 2-channel signed 32-bit PCM LE @ 48 kHz (the historical raw-PCM format this mod
 * uses), synthesized offline (AssetGen tool). This is also the sole loader for tesla_warning and Glitch
 * now (previously duplicated in TeslaSound.cs/BugSound.cs; those are retired once their callers switch
 * to PlayTeslaWarning()/PlayBugGlitch()). PlayAt() adds distance attenuation (smoothstep falloff, full
 * volume within 4 units of the local player, silent by 22) plus simple stereo panning derived from the
 * world-space X difference, so world-anchored cues (door slam, explosion) get quieter AND move in the
 * stereo field with distance/direction.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace UnknownsCollection {
    public static class UCAssets {
        private static readonly Dictionary<string, Sprite> sprites = new();
        private static readonly Dictionary<string, AudioClip> clips = new();
        // Negative cache for clip names whose LoadRawClip genuinely failed (missing/corrupt embedded
        // resource) - separate from `clips` itself, whose "cached != null" check has to keep re-trying a
        // Unity-destroyed clip (fake-null) to recreate it. Without this a single bad name got
        // LoadRawClip'd (assembly resource stream + full Vorbis decode) again on EVERY call, e.g. once
        // per frame from Werewolf's heartbeat loop while it kept failing to acquire an AudioSource.
        private static readonly HashSet<string> failedClips = new();

        // ---- Button icons ----

        // Poltergeist (violet)
        public static Sprite ManifestIcon => GetSprite("UnknownsCollection.Resources.poltergeist_manifest.png", 115f);
        public static Sprite DoorIcon => GetSprite("UnknownsCollection.Resources.poltergeist_door.png", 115f);
        public static Sprite HandIcon => GetSprite("UnknownsCollection.Resources.poltergeist_hand.png", 115f);
        public static Sprite HexIcon => GetSprite("UnknownsCollection.Resources.poltergeist_hex.png", 115f);
        // Impostor roles (red)
        public static Sprite IllusionistRecordIcon => GetSprite("UnknownsCollection.Resources.illusionist_record.png", 115f);
        public static Sprite IllusionistPlaybackIcon => GetSprite("UnknownsCollection.Resources.illusionist_playback.png", 115f);
        public static Sprite ManiacBombIcon => GetSprite("UnknownsCollection.Resources.maniac_bomb.png", 115f);
        public static Sprite ManiacPassIcon => GetSprite("UnknownsCollection.Resources.maniac_pass.png", 115f);
        public static Sprite SaboteurSabotageIcon => GetSprite("UnknownsCollection.Resources.saboteur_sabotage.png", 115f);
        public static Sprite SaboteurTrapIcon => GetSprite("UnknownsCollection.Resources.saboteur_trap.png", 115f);
        public static Sprite SaboteurSelfLimpIcon => GetSprite("UnknownsCollection.Resources.saboteur_selflimp.png", 115f);
        public static Sprite SilencerIcon => GetSprite("UnknownsCollection.Resources.silencer_silence.png", 115f);
        // ideas pack 2026-10-02 (null until the AssetGen icons are embedded; the roles fall back to TOR sprites)
        public static Sprite ParamedicIcon => GetSprite("UnknownsCollection.Resources.paramedic_revive.png", 115f);
        public static Sprite SurveyorIcon => GetSprite("UnknownsCollection.Resources.surveyor_mark.png", 115f);
        public static Sprite HypnotistIcon => GetSprite("UnknownsCollection.Resources.hypnotist_hypnotize.png", 115f);
        public static Sprite HypnotistVoteIcon => GetSprite("UnknownsCollection.Resources.hypnotist_vote.png", 150f);
        public static Sprite SkinwalkerIcon => GetSprite("UnknownsCollection.Resources.skinwalker_skin.png", 115f);
        public static Sprite FakerIcon => GetSprite("UnknownsCollection.Resources.faker_fakebody.png", 115f);
        public static Sprite FakerSwapIcon => GetSprite("UnknownsCollection.Resources.faker_swap.png", 115f);
        // Cursed Pirate's ghost spyglass (null until embedded; falls back to TOR's tracker sprite)
        public static Sprite CursedPirateIcon => GetSprite("UnknownsCollection.Resources.cursedpirate_spyglass.png", 115f);
        // Crew (blue/teal/cyan)
        public static Sprite SaboteurSearchIcon => GetSprite("UnknownsCollection.Resources.saboteur_search.png", 100f);
        public static Sprite ScoutIcon => GetSprite("UnknownsCollection.Resources.scout_transparent.png", 115f);
        public static Sprite SiphonerIcon => GetSprite("UnknownsCollection.Resources.siphoner_drain.png", 115f);
        // Werewolf (red, Paket W). Button icons at the standard 115 ppu; werewolf_form is only the
        // short transformation flare (256 ppu -> ~1 unit), the bloodring is a world marker around a
        // wolf victim's corpse (200 ppu -> ~1.28 units across) and overlay_wolfhead is the kill-overlay
        // prop reserved for W4.
        public static Sprite WerewolfTransformIcon => GetSprite("UnknownsCollection.Resources.werewolf_transform.png", 115f);
        // The howl (human shape, no transformation). Null until embedded; falls back to the transform icon.
        public static Sprite WerewolfHowlIcon => GetSprite("UnknownsCollection.Resources.werewolf_howl.png", 115f);
        // Black paw print the Detective sees in wolf form (100x100 at 600 ppu like TOR's Footprint.png).
        // Null until embedded; WerewolfPawprints then uses TOR's footprint shape in black.
        public static Sprite WerewolfPawprint => GetSprite("UnknownsCollection.Resources.werewolf_pawprint.png", 600f);
        public static Sprite WerewolfRevertIcon => GetSprite("UnknownsCollection.Resources.werewolf_revert.png", 115f);
        public static Sprite WerewolfFormSprite => GetSprite("UnknownsCollection.Resources.werewolf_form.png", 256f);
        public static Sprite WerewolfBloodRing => GetSprite("UnknownsCollection.Resources.werewolf_bloodring.png", 200f);
        public static Sprite OverlayWolfHead => GetSprite("UnknownsCollection.Resources.overlay_wolfhead.png", 200f);
        // Victory scene (Paket W4, WEREWOLF_PLAN.md 4.8b): the full moon plus the STILL of the
        // werewolf_victory flipbook. Both live on the end screen, which is scaled like the rest of
        // the UI, so they use the same ppu as the animation frames (WerewolfFx.VictoryPpu = 200) -
        // a still and a frame stay interchangeable that way.
        public static Sprite WerewolfMoon => GetSprite("UnknownsCollection.Resources.werewolf_moon.png", 100f);
        // There is no corpse artwork of its own any more: a beast shot down in wolf form keeps the
        // last frame of its death flipbook as its body (WerewolfCorpse.cs), and every other death
        // leaves the vanilla corpse alone.
        public static Sprite WerewolfVictorySprite => GetSprite("UnknownsCollection.Resources.werewolf_victory.png", 200f);

        // Hunter (Paket W2, the Sheriff's endgame). hunter_shoot is the animated kill-button icon at the
        // standard 115 ppu; werewolf_death is the STILL of the flipbook that lives under Resources/anim
        // (same ppu as its frames, so a still and a frame are interchangeable); overlay_silverbolt is
        // the kill-overlay prop reserved for W4 (Kind.SilverBolt).
        public static Sprite HunterShootIcon => GetSprite("UnknownsCollection.Resources.hunter_shoot.png", 115f);
        // Frame 1 of the "Monster Hunter" hat - the costume the promoted Sheriff actually wears since
        // 2026-07-31 (HunterFx). Used by the help-menu demo, which draws it OVER a crewmate figure the
        // same way the game layers the hat over the bean; the ppu is irrelevant there because StagePic
        // rescales to a target height, so it stays at the standard value.
        public static Sprite HunterHatSprite => GetSprite("UnknownsCollection.Resources.hats.hunter_1.png", 115f);
        public static Sprite WerewolfDeathSprite => GetSprite("UnknownsCollection.Resources.werewolf_death.png", 200f);
        public static Sprite OverlaySilverBolt => GetSprite("UnknownsCollection.Resources.overlay_silverbolt.png", 100f);

        // Pelican (Paket W3, teal/orange). pelican_swallow is the animated kill-button icon at the
        // standard 115 ppu; pelican_belly is a HUD sprite (parented under HudManager, NOT a world
        // object) sized like the other HUD icons; overlay_pelican is the kill-overlay prop reserved
        // for W4 - registered here (100 ppu, same as every other overlay part) so W4 only has to add
        // the Kind, not the loader.
        public static Sprite PelicanSwallowIcon => GetSprite("UnknownsCollection.Resources.pelican_swallow.png", 115f);
        public static Sprite PelicanBellySprite => GetSprite("UnknownsCollection.Resources.pelican_belly.png", 115f);
        public static Sprite OverlayPelican => GetSprite("UnknownsCollection.Resources.overlay_pelican.png", 100f);

        // Collector (gold) + Manipulator (red)
        public static Sprite CollectorIcon => GetSprite("UnknownsCollection.Resources.collector_collect.png", 115f);
        public static Sprite GamblerIcon => GetSprite("UnknownsCollection.Resources.gambler_bet.png", 115f);
        public static Sprite NecromancerIcon => GetSprite("UnknownsCollection.Resources.necromancer_raise.png", 115f);
        // Stalker (night indigo): the strike button, animated like every other UC button.
        public static Sprite StalkerIcon => GetSprite("UnknownsCollection.Resources.stalker_strike.png", 115f);
        public static Sprite ManipulatorIcon => GetSprite("UnknownsCollection.Resources.manipulator_fake.png", 115f);
        // Bug: the System Crash button (06.11.). No own picture yet: null -> BugCrash falls back to TOR's Hacker icon.
        public static Sprite BugCrashIcon => GetSprite("UnknownsCollection.Resources.bug_crash.png", 115f);
        // WORLD sprite (in-map object): 200 ppu -> the ~110 px crystal stands ~0.55 units tall.
        public static Sprite CollectorRelicSprite => GetSprite("UnknownsCollection.Resources.collector_relic.png", 200f);

        // ---- Kill-overlay sprites (UCKillOverlay; transparent parts, tinted/animated in code) ----
        public static Sprite OverlayCrewBody => GetSprite("UnknownsCollection.Resources.overlay_crew_body.png", 100f);
        public static Sprite OverlayCrewVisor => GetSprite("UnknownsCollection.Resources.overlay_crew_visor.png", 100f);
        public static Sprite OverlayBoltA => GetSprite("UnknownsCollection.Resources.overlay_bolt_a.png", 100f);
        public static Sprite OverlayBoltB => GetSprite("UnknownsCollection.Resources.overlay_bolt_b.png", 100f);
        public static Sprite OverlayConsole => GetSprite("UnknownsCollection.Resources.overlay_console.png", 100f);
        public static Sprite OverlayVial => GetSprite("UnknownsCollection.Resources.overlay_vial.png", 100f);
        public static Sprite OverlayShadow => GetSprite("UnknownsCollection.Resources.overlay_shadow.png", 100f);
        public static Sprite OverlayBomb => GetSprite("UnknownsCollection.Resources.overlay_bomb.png", 100f);
        public static Sprite OverlayBurst => GetSprite("UnknownsCollection.Resources.overlay_burst.png", 100f);
        public static Sprite OverlayWhite => GetSprite("UnknownsCollection.Resources.overlay_white.png", 100f);
        // TOR-role kill overlays (second wave)
        public static Sprite OverlayRevolver => GetSprite("UnknownsCollection.Resources.overlay_revolver.png", 100f);
        public static Sprite OverlayStar => GetSprite("UnknownsCollection.Resources.overlay_star.png", 100f);
        public static Sprite OverlayMuzzle => GetSprite("UnknownsCollection.Resources.overlay_muzzle.png", 100f);
        public static Sprite OverlayFangs => GetSprite("UnknownsCollection.Resources.overlay_fangs.png", 100f);
        public static Sprite OverlaySigil => GetSprite("UnknownsCollection.Resources.overlay_sigil.png", 100f);
        public static Sprite OverlayHat => GetSprite("UnknownsCollection.Resources.overlay_hat.png", 100f);
        public static Sprite OverlayKatana => GetSprite("UnknownsCollection.Resources.overlay_katana.png", 100f);
        public static Sprite OverlayReticle => GetSprite("UnknownsCollection.Resources.overlay_reticle.png", 100f);
        public static Sprite OverlayMask => GetSprite("UnknownsCollection.Resources.overlay_mask.png", 100f);
        public static Sprite OverlayRoleCard => GetSprite("UnknownsCollection.Resources.overlay_rolecard.png", 100f);
        public static Sprite OverlayClaw => GetSprite("UnknownsCollection.Resources.overlay_claw.png", 100f);
        public static Sprite OverlayWanted => GetSprite("UnknownsCollection.Resources.overlay_wanted.png", 100f);
        public static Sprite OverlayCoin => GetSprite("UnknownsCollection.Resources.overlay_coin.png", 100f);

        // ---- Animated button icon frames ----

        // 16-frame seamless loops generated by AssetGen (embedded under Resources/anim). Returns
        // null if ANY frame is missing, so callers (UCButtonAnim) cleanly fall back to the static
        // icon instead of playing a loop with holes. The ppu must match the static icon's.
        public static Sprite[] GetFrames(string baseName, float pixelsPerUnit = 115f) {
            if (FramesWaiting(baseName)) return null;           // still downloading (UCAssetStore): no log, try later
            var frames = new Sprite[16];
            for (int i = 0; i < frames.Length; i++) {
                frames[i] = GetSprite($"UnknownsCollection.Resources.anim.{baseName}_f{i:00}.png", pixelsPerUnit);
                if (frames[i].Gone()) return null;
            }
            return frames;
        }


        /// <summary>Frames of this loop are outsourced and may still arrive this session (UCAssetStore.Waiting):
        /// callers keep their fallback for now instead of giving up on the loop for good.</summary>
        public static bool FramesWaiting(string baseName) {
            for (int i = 0; i < 16; i++)
                if (UCAssetStore.Waiting($"UnknownsCollection.Resources.anim.{baseName}_f{i:00}.png")) return true;
            return false;
        }

        public static Sprite GetSprite(string path, float pixelsPerUnit) =>
            GetSprite(path, pixelsPerUnit, new Vector2(0.5f, 0.5f));

        public static Sprite GetSprite(string path, float pixelsPerUnit, UnityEngine.Vector2 pivot) {
            string key = path + "_" + pixelsPerUnit + "_" + pivot.x + "_" + pivot.y;
            if (sprites.TryGetValue(key, out var cached) && cached.Exists()) return cached;
            try {
                var tex = LoadTexture(path);
                if (tex.Gone()) return null;
                var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                    pivot, pixelsPerUnit);
                sprite.hideFlags |= HideFlags.HideAndDontSave | HideFlags.DontSaveInEditor;
                sprites[key] = sprite;
                return sprite;
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[UCAssets] sprite load failed ({path}): {e.Message}");
                return null;
            }
        }

        private static Texture2D LoadTexture(string path) {
            // embedded, or from the asset folder (UCAssetStore: outsourced pictures; null while not downloaded)
            using Stream stream = UCAssetStore.Open(path);
            if (stream == null) return null;
            var data = new byte[stream.Length];
            // AUDIT-2026-08-23, L-19: a single Read() call is not guaranteed to fill the buffer in one
            // go (Stream.Read may legitimately return fewer bytes than requested, e.g. for a manifest
            // resource stream backed by a chunked/buffered reader), which used to silently hand a
            // truncated byte array to ImageConversion.LoadImage and either fail to decode or decode a
            // corrupted image. Same read-loop pattern as UCHats.ReadResource, which already gets this
            // right for the exact same kind of embedded-resource stream.
            int read = 0;
            while (read < data.Length) {
                int n = stream.Read(data, read, data.Length - read);
                if (n <= 0) break;
                read += n;
            }
            if (read != data.Length) return null;
            // PERF/MEMORY: no mip chain. A pyramid costs a third of the texture on top of it and
            // buys nothing here: everything this loader hands out is drawn at a fixed on-screen
            // size (button icons at 115 ppu, their 16-frame animation loops, the help-menu stills),
            // so the smaller levels are never the ones sampled. Measured over the embedded PNGs
            // this loader reaches - 368 animation frames plus 56 loose icons, 36,4 MB of pixels -
            // the chain was up to 12,1 MB of pure overhead in a process that is 32-bit and has
            // already died of OutOfMemory once (see Nightfall's material catalogue). Every
            // procedurally drawn texture in this codebase already passes false here, and
            // UnknownsAtlas' own resource loader does too; this was the odd one out. The hat
            // loader in UCHats.cs deliberately KEEPS its chain - hats are drawn far below their
            // native size on the player, which is exactly the case mipmaps exist for.
            var tex = new Texture2D(2, 2, TextureFormat.ARGB32, false);
            if (!ImageConversion.LoadImage(tex, data, false)) return null;
            // MEMORY: a LoadImage'd texture stays readable, i.e. Unity keeps a full CPU copy next
            // to the GPU one. Nothing in this codebase reads pixels back from these (no GetPixel /
            // ReadPixels anywhere), so the copy was pure overhead: half of every icon and frame.
            tex.Apply(false, true);
            tex.hideFlags |= HideFlags.HideAndDontSave | HideFlags.DontSaveInEditor;
            return tex;
        }

        // ---- Volume levels ----
        // Named steps so new cues can be assigned a sensible default without picking a fresh literal.
        // Existing literals that already matched one of these values were switched over 1:1 (no audible
        // change); values that don't cleanly map to a step (e.g. 0.7f/0.85f/0.9f outliers) were left as-is.
        public const float VolSoft = 0.6f;
        public const float VolStd = 0.8f;
        public const float VolLoud = 1.0f;

        // Stereo panning range in world units: at this distance from the local player on the X axis,
        // a PlayAt() cue pans fully to one ear. The AU camera never rotates, so world-X maps to screen-X.
        private const float PanRange = 6f;

        // ---- Sounds: Poltergeist ----

        // Tight falloff for ALL positional Poltergeist cues: with the default 4→22-unit curve they
        // were still at ~74 % volume 10 units away - effectively map-wide ("played globally / too
        // loud" in playtests). Haunt cues are meant to be heard around the haunt only, roughly within
        // vision range: full volume up to 2 units, silent by 9.
        private const float PolterFull = 2f;
        private const float PolterSilent = 9f;

        public static void PlayManifest(float volume = VolStd) => Play("poltergeist_manifest", volume);
        public static void PlayPoof(UnityEngine.Vector2 at, float volume = 0.9f) => PlayAt("poltergeist_poof", at, volume, PolterFull, PolterSilent);
        public static void PlayDoorSlam(UnityEngine.Vector2 at, float volume = VolLoud) => PlayAt("poltergeist_door", at, volume, PolterFull, PolterSilent);
        public static void PlayHex(float volume = 0.7f) => Play("poltergeist_hex", volume);
        public static void PlayGhostHand(float volume = VolSoft) => Play("poltergeist_hand", volume);

        // Position-bound variants of the cues above (distance-gated, per design decision: manifest-start,
        // hex-cast and ghost-hand-start are audible around the ghost/target position, not just locally).
        public static void PlayManifestAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("poltergeist_manifest", at, volume, PolterFull, PolterSilent);
        public static void PlayHexAt(UnityEngine.Vector2 at, float volume = 0.7f) => PlayAt("poltergeist_hex", at, volume, PolterFull, PolterSilent);
        public static void PlayGhostHandAt(UnityEngine.Vector2 at, float volume = VolSoft) => PlayAt("poltergeist_hand", at, volume, PolterFull, PolterSilent);

        // New Poltergeist cues (hand release, hex expiring, manifest-kill reveal).
        public static void PlayPoltergeistHandStopAt(UnityEngine.Vector2 at, float volume = VolSoft) => PlayAt("poltergeist_handstop", at, volume, PolterFull, PolterSilent);
        public static void PlayPoltergeistHexEndAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("poltergeist_hexend", at, volume, PolterFull, PolterSilent);
        public static void PlayPoltergeistRevealAt(UnityEngine.Vector2 at, float volume = VolLoud) => PlayAt("poltergeist_reveal", at, volume, PolterFull, PolterSilent);

        // ---- Sounds: role cues ----

        public static void PlayZap(UnityEngine.Vector2 at, float volume = 0.9f) => PlayAt("saboteur_zap", at, volume);
        public static void PlayTrapSnap(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("saboteur_trap", at, volume);
        public static void PlayFuse(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("maniac_fuse", at, volume);
        public static void PlayExplosion(UnityEngine.Vector2 at, float volume = VolLoud) => PlayAt("maniac_explosion", at, volume);
        public static void PlayShh(float volume = VolStd) => Play("silencer_silence", volume);
        public static void PlayCloneShimmer(UnityEngine.Vector2 at, float volume = 0.7f) => PlayAt("illusionist_clone", at, volume);
        public static void PlayPoisonGurgle(float volume = VolStd) => Play("poisoner_poison", volume);
        public static void PlayScoutWhoosh(UnityEngine.Vector2 at, float volume = 0.7f) => PlayAt("scout_whoosh", at, volume);
        public static void PlaySiphonerDrain(float volume = VolSoft) => PlayOwn("siphoner_drain", volume);
        public static void PlayWitnessSting(float volume = VolStd) => Play("witness_sting", volume);
        public static void PlayShadeVanish(float volume = 0.7f) => Play("shade_vanish", volume);
        public static void PlayFollowerShift(float volume = VolStd) => PlayOwn("follower_shift", volume);
        public static void PlayCopycatLearn(float volume = 0.7f) => PlayOwn("copycat_learn", volume);

        public static void PlayRelicPickup(UnityEngine.Vector2 at, float volume = 0.7f) => PlayAt("collector_pickup", at, volume);
        public static void PlayCollectorWin(float volume = 0.85f) => Play("collector_win", volume);
        public static void PlayManipulatorWarp(float volume = 0.7f) => PlayOwn("manipulator_warp", volume);

        // Burning-fuse loop (seamless clip): started for the bomb carrier, stopped on pass/explode.
        // Returns the looping AudioSource so callers can escalate the loop (volume/pitch ramp toward
        // the explosion) without reaching into the loader; null if the clip/SoundManager is missing.
        public static AudioSource PlayFuseLoop(float volume = 0.7f) {
            try {
                var source = Play("maniac_fuse", volume);
                if (source != null) source.loop = true;
                return source;
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[UCAssets] fuse loop failed: {e.Message}");
                return null;
            }
        }
        public static void StopFuseLoop() {
            try {
                var clip = GetClip("maniac_fuse");
                if (clip != null) SoundManager.Instance?.StopSound(clip);
            } catch { }
        }

        // ---- Sounds: Tesla ----
        // tesla_warning was previously a standalone loader (TeslaSound.cs); consolidated here since its
        // embedded LogicalName already matches this class's standard "UnknownsCollection.Resources.<name>.raw"
        // convention (verified against the csproj - no path deviation needed).
        public static void PlayTeslaWarning(float volume = VolStd) => Play("tesla_warning", volume);
        public static void PlayTeslaPromote(float volume = VolStd) => PlayOwn("tesla_promote", volume);
        public static void PlayTeslaPulse(float volume = VolSoft) => Play("tesla_pulse", volume);
        // Heard as far as the discharge flash is seen (TeslaKillFx.FlashRange 12), not across most of
        // the map on the default 4-22 curve (audit 04.10.).
        public static void PlayTeslaDischargeAt(UnityEngine.Vector2 at, float volume = VolLoud) => PlayAt("tesla_discharge", at, volume, 3f, 12f);
        public static void PlayTeslaSelect(float volume = VolSoft) => PlayOwn("tesla_select", volume);

        // ---- Sounds: Illusionist / Copycat ----
        public static void PlayIllusionistUnravelAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("illusionist_unravel", at, volume);
        public static void PlayIllusionistDenyAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("illusionist_deny", at, volume);
        public static void PlayIllusionistRecord(float volume = VolSoft) => PlayOwn("illusionist_record", volume);
        public static void PlayCopycatWard(float volume = VolStd) => PlayOwn("copycat_ward", volume);
        public static void PlayCopycatMiss(float volume = VolSoft) => PlayOwn("copycat_miss", volume);

        // ---- Sounds: Maniac / Poisoner / Silencer ----
        public static void PlayManiacPassAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("maniac_pass", at, volume);
        public static void PlayManiacPlant(float volume = VolSoft) => PlayOwn("maniac_plant", volume);
        public static void PlayPoisonerAntidote(float volume = VolStd) => Play("poisoner_antidote", volume);
        public static void PlaySilencerMark(float volume = VolSoft) => PlayOwn("silencer_mark", volume);

        // ---- Sounds: Saboteur (scan/defuse minigame + misc cues) ----
        public static void PlaySaboteurMark(float volume = VolSoft) => PlayOwn("saboteur_mark", volume);
        public static void PlaySaboteurScanHit(float volume = VolSoft) => Play("saboteur_scanhit", volume);
        public static void PlaySaboteurScanMiss(float volume = VolSoft) => Play("saboteur_scanmiss", volume);
        public static void PlaySaboteurSafe(float volume = VolStd) => Play("saboteur_safe", volume);
        public static void PlaySaboteurAlarm(float volume = VolStd) => Play("saboteur_alarm", volume);
        public static void PlaySaboteurWireWrong(float volume = VolSoft) => Play("saboteur_wirewrong", volume);
        public static void PlaySaboteurDefused(float volume = VolStd) => Play("saboteur_defused", volume);

        // ---- Sounds: Crew-side (Shade / Witness / Siphoner) ----
        public static void PlayShadeRevealAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("shade_reveal", at, volume);
        public static void PlayWitnessNote(float volume = VolStd) => Play("witness_note", volume);
        public static void PlaySiphonerStop(float volume = VolSoft) => PlayOwn("siphoner_stop", volume);

        // ---- Sounds: Collector / Manipulator / Beacon ----
        public static void PlayCollectorReady(float volume = VolStd) => PlayOwn("collector_ready", volume);
        public static void PlayCollectorChannel(float volume = VolSoft) => PlayOwn("collector_channel", volume);
        public static void PlayManipulatorEnd(float volume = VolStd) => PlayOwn("manipulator_end", volume);
        public static void PlayBeaconShare(float volume = VolSoft) => Play("beacon_share", volume);

        // ---- Sounds: Werewolf ----
        // Transform/revert/kill are world-anchored beats around the beast itself (default 4->22 curve).
        // The HOWL is the deliberate exception: it is the role's public risk signal, so it uses a very
        // wide falloff (full volume up to 6 units, still faintly audible at 40) - practically map-wide
        // but clearly directional/distance-graded, exactly as WEREWOLF_PLAN.md §5.2 specifies.
        public static void PlayWerewolfTransformAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("werewolf_transform", at, volume);
        public static void PlayWerewolfRevertAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("werewolf_revert", at, volume);
        public static void PlayWerewolfHowlAt(UnityEngine.Vector2 at, float volume = VolLoud) => PlayAt("werewolf_howl", at, volume, 6f, 40f);
        // Non-positional howl (WEREWOLF_PLAN.md 5.2). Used by the victory scene on the END SCREEN,
        // where there is no ship, no local player position and therefore nothing to attenuate against.
        public static void PlayWerewolfHowl(float volume = VolLoud) => Play("werewolf_howl", volume);
        public static void PlayWerewolfGrowl(float volume = VolSoft) => PlayOwn("werewolf_growl", volume);
        public static void PlayWerewolfKillAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("werewolf_kill", at, volume);
        public static void PlayWerewolfSilverAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("werewolf_silver", at, volume);
        // Heartbeat: the alpha-charge tension cue, local to the werewolf only (it would otherwise leak
        // "a werewolf is charging" to bystanders). Loops until StopWerewolfHeartbeat().
        public static AudioSource PlayWerewolfHeartbeatLoop(float volume = VolSoft) {
            try {
                var source = PlayOwn("werewolf_heartbeat", volume);
                if (source != null) source.loop = true;
                return source;
            } catch { return null; }
        }
        public static void StopWerewolfHeartbeat() {
            try {
                var clip = GetClip("werewolf_heartbeat");
                if (clip != null) SoundManager.Instance?.StopSound(clip);
            } catch { }
        }

        // ---- Sounds: Pelican ----
        // The swallow itself is world-anchored (the gulp belongs to the spot the victim vanished from);
        // digestion/release are announced at the belly's own position. The CALL is the role's public
        // tell during the hunt - same very wide falloff the werewolf howl uses (full up to 6 units,
        // faintly audible out to 40) so "something is hunting you" travels, but stays directional.
        // The three-part hunt score (intro / six loop variants / graceful-end outro) is NOT played
        // through here: it runs on the UCMusic channel (cue "pelican_hunt", priority 50) so it can
        // never layer on top of the werewolf form music or a reactor.
        public static void PlayPelicanSwallowAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("pelican_swallow", at, volume);
        public static void PlayPelicanDigestAt(UnityEngine.Vector2 at, float volume = VolStd) => PlayAt("pelican_digest", at, volume);
        public static void PlayPelicanReleaseAt(UnityEngine.Vector2 at, float volume = VolLoud) => PlayAt("pelican_release", at, volume);
        public static void PlayPelicanCallAt(UnityEngine.Vector2 at, float volume = VolLoud) => PlayAt("pelican_call", at, volume, 6f, 40f);
        public static void PlayPelicanHunt(float volume = VolStd) => Play("pelican_hunt", volume);
        // Victory fanfare on the end screen (Collector precedent: PlayCollectorWin). The same clip is
        // ALSO used as the in-round outro through UCMusic - never at the same time, because
        // UCMusic.StopAll runs in AmongUsClient.OnGameEnd, i.e. before the end screen exists.
        public static void PlayPelicanHuntEnd(float volume = 0.85f) => Play("pelican_hunt_end", volume);

        // ---- Sounds: Reactor score (Paket R) ----
        // reactor_intro (3.2 s) / reactor_music + music2..music6 (six 16 s loops) / reactor_boom
        // (9.5 s) / reactor_fixed (4 s). Deliberately WITHOUT a Play* wrapper: these nine clips are
        // MUSIC and may only ever be started through UCMusic (cue "reactor", priority 100), which
        // guarantees that at most one music bed is audible. A Play() shortcut here would be the one
        // way to layer the reactor on top of the werewolf/pelican score - exactly what the channel
        // exists to prevent. ReactorMusic.cs resolves them by NAME through GetClipByName below, so
        // no registration beyond the csproj EmbeddedResource entries is needed.
        // Volume warm-up note: a 16 s stereo 48 kHz clip decodes into a ~6 MB float buffer, so
        // ReactorMusic touches the clips it will need one per frame right after the sabotage starts
        // (see its WarmUp), where the vanilla alarm masks the decode - never at the +2.0 s downbeat.

        // ---- Sounds: Bug ----
        // Glitch was previously a standalone loader (BugSound.cs) with no Play wrapper at all;
        // consolidated here (its LogicalName "UnknownsCollection.Resources.Glitch.raw" already matches
        // this class's standard convention - verified against the csproj, no path deviation needed).
        public static void PlayBugGlitch(float volume = VolSoft) => Play("Glitch", volume);

        // ---- Sounds: Auditor ----
        // Both are self-only: the stamp fires when a crew completion lands in his queue, the rewind
        // when a revert goes through. Bystanders must never hear either (info-leak rule), so there is
        // deliberately no PlayAt variant.
        public static void PlayAuditorStamp(float volume = VolSoft) => PlayOwn("auditor_stamp", volume);
        public static void PlayAuditorRevert(float volume = VolStd) => PlayOwn("auditor_revert", volume);

        // ---- Sounds: UI / meta ----
        public static void PlayUcReveal(float volume = VolStd) => Play("uc_reveal", volume);

        // A cue only the owner of a role hears: it names the role, so it is left out while Unknown's Smokescreen
        // keeps private sounds away from the stream. Cues for victims and public ones go through Play as before.
        private static AudioSource PlayOwn(string name, float volume) => StreamPrivate.MuteSound ? null : Play(name, volume);

        // Plays a clip locally (no distance/positioning) and returns the AudioSource so callers can
        // further configure it (e.g. loop, or feed it into PlayAt's panning below).
        private static AudioSource Play(string name, float volume) {
            try {
                var clip = GetClip(name);
                if (clip == null || SoundManager.Instance == null) return null;
                return SoundManager.Instance.PlaySound(clip, false, volume);
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[UCAssets] Play {name} failed: {e.Message}");
                return null;
            }
        }

        // World-anchored cue: full volume within fullDist units of the local player, fading to silent
        // by silentDist units using a smoothstep curve (feels more present up close, more natural
        // falloff than a linear ramp). Defaults keep the historical 4→22 curve for public events
        // (explosion, zap, ...); cues that should only be heard around their source pass a tighter
        // pair (see the Poltergeist constants below). Also derives simple stereo panning from the
        // world-space X difference between the cue and the local player (the AU camera never rotates,
        // so world-X maps directly to screen-X). Defensive against a missing local player and a missing
        // AudioSource (e.g. SFX disabled).
        private static AudioSource PlayAt(string name, Vector2 at, float volume,
                                          float fullDist = 4f, float silentDist = 22f) {
            try {
                float vol = volume;
                Vector2? localPos = null;
                var local = PlayerControl.LocalPlayer;
                if (local != null) {
                    Vector2 lp = local.GetTruePosition();
                    localPos = lp;
                    float d = Vector2.Distance(lp, at);
                    float k = Mathf.Clamp01(1f - (d - fullDist) / Mathf.Max(0.01f, silentDist - fullDist));
                    vol *= k * k * (3f - 2f * k); // smoothstep
                }
                if (vol <= 0.02f) return null;
                var src = Play(name, vol);
                if (src != null && localPos.HasValue) {
                    src.panStereo = Mathf.Clamp((at.x - localPos.Value.x) / PanRange, -1f, 1f);
                }
                return src;
            } catch {
                return null;
            }
        }

        // ---- Between rounds: let go of what a whole round did not need ----
        // Decoded music is ~6 MB per 16 s loop (19 of them), a button loop or a werewolf scene 1.3 to 4.8 MB. All of it
        // used to stay loaded for the session once it had been needed. Now a big clip or a frame set that nobody asked
        // for since the previous lobby is destroyed there; the next use loads it again exactly like the first one did.
        // What the last round used stays, so nothing is loaded over and over.
        private const int IdleClipSamples = 48000 * 2 * 5;         // only beds and long tails; short cues stay
        private static readonly HashSet<string> usedClips = new();

        [HarmonyLib.HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
        private static class LobbyFreePatch {
            public static void Postfix() {
                try { FreeIdleClips(); } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[UCAssets] freeing clips failed: {e.Message}"); }
                try { UCButtonAnim.FreeIdle(); WerewolfFx.FreeIdle(); UCHats.FreeIdle(); }
                catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[UCAssets] freeing frames failed: {e.Message}"); }
            }
        }

        private static void FreeIdleClips() {
            var sound = SoundManager.Instance;
            if (sound.Gone()) return;
            List<string> idle = null;
            foreach (var kv in clips)
                if (!usedClips.Contains(kv.Key) && kv.Value.Exists() && kv.Value.samples * kv.Value.channels > IdleClipSamples
                    && !sound.SoundIsPlaying(kv.Value)) (idle ??= new List<string>()).Add(kv.Key);
            usedClips.Clear();
            if (idle == null) return;
            foreach (string name in idle) {
                sound.StopSound(clips[name]);                       // also drops the finished AudioSource kept for the clip
                UnityEngine.Object.Destroy(clips[name]);
                clips.Remove(name);
            }
        }

        /// <summary>Destroys loaded sprites of this class (with their textures) and forgets them; the next GetSprite loads anew.</summary>
        internal static void Free(Sprite[] frames) {
            if (frames == null) return;
            List<string> keys = null;
            foreach (var kv in sprites)
                foreach (var f in frames)
                    if (ReferenceEquals(kv.Value, f)) { (keys ??= new List<string>()).Add(kv.Key); break; }
            if (keys != null) foreach (string k in keys) sprites.Remove(k);
            DestroyFrames(frames);
        }

        internal static void DestroyFrames(Sprite[] frames) {
            if (frames == null) return;
            foreach (var f in frames) {
                if (f.Gone()) continue;
                var tex = f.texture;
                UnityEngine.Object.Destroy(f);
                if (tex.Exists()) UnityEngine.Object.Destroy(tex);
            }
        }

        private static AudioClip GetClip(string name) {
            usedClips.Add(name);
            if (clips.TryGetValue(name, out var cached) && cached.Exists()) return cached;
            if (failedClips.Contains(name)) return null; // already known bad - don't hammer LoadRawClip again
            string res = $"UnknownsCollection.Resources.{name}.ogg";
            var clip = warming.TryGetValue(name, out var half) ? FinishNow(name, half) : LoadRawClip(res, name);
            clips[name] = clip;
            // an outsourced clip that is still downloading is not "bad": it is tried again on the next call
            if (clip.Gone() && !UCAssetStore.Waiting(res)) failedClips.Add(name);
            return clip;
        }

        // Music-channel access (UCMusic manages its own AudioSources but must share this cache so
        // SoundManager.StopSound - which is CLIP-based - always refers to the one instance per name).
        // External clips: another plugin's AudioClip under a reserved "ext:" name, e.g. the reactor loop a
        // player picked in the music panel of TOR - Forgotten Fixes (contract "Unknowns.Music.ReactorLoop",
        // see ReactorMusic.StartCue). GetClipByName resolves them first, so UCMusic needs no second path.
        private static readonly Dictionary<string, AudioClip> externalClips = new();

        internal static void SetExternalClip(string name, AudioClip clip) {
            if (string.IsNullOrEmpty(name)) return;
            if (clip == null) externalClips.Remove(name);
            else externalClips[name] = clip;
        }

        internal static AudioClip GetClipByName(string name) =>
            name != null && externalClips.TryGetValue(name, out var ext) && ext.Exists() ? ext : GetClip(name);

        // Ogg Vorbis (was: headerless 2-channel signed 32-bit PCM LE @ 48 kHz), decoded fully into the
        // same float[] via NVorbis (pure C#, ILRepack-merged into this assembly). Unity then loops over
        // the BUFFER, not the codec, so loop seams are bit-identical to the old raw path - the decoder
        // returns exactly the original sample count (stored in the Vorbis granule position; verified
        // 54/54 in tmp\OGG_MESSBERICHT.md. ffmpeg's own decoder truncates 128 frames on decode - never
        // use it to "verify" these assets, only NVorbis).
        private static AudioClip LoadRawClip(string path, string clipName) {
            try {
                var pcm = Decode(path);
                if (pcm == null) return null;
                var clip = CreateClip(clipName, pcm);
                ClipFill.SetData(clip, pcm.Data, pcm.Channels);   // not SetData(float[]): one il2cpp array per clip (ClipFill)
                return clip;
            } catch {
                return null;
            }
        }

        private sealed class Pcm { public float[] Data; public int Channels, Rate; }

        // No Unity in here, runs on any thread.
        private static Pcm Decode(string path) {
            using Stream stream = UCAssetStore.Open(path);   // embedded or downloaded (UCAssetStore)
            if (stream == null) return null;
            using var vorbis = new NVorbis.VorbisReader(stream, false);
            int channels = vorbis.Channels;                  // all UC assets: 2, 48000 Hz
            var samples = new float[vorbis.TotalSamples * channels];
            int total = 0;
            while (total < samples.Length) {
                int read = vorbis.ReadSamples(samples, total, samples.Length - total);
                if (read <= 0) break;
                total += read;
            }
            return new Pcm { Data = samples, Channels = channels, Rate = vorbis.SampleRate };
        }

        private static AudioClip CreateClip(string name, Pcm pcm) {
            var clip = AudioClip.Create(name, pcm.Data.Length / pcm.Channels, pcm.Channels, pcm.Rate, false);
            clip.hideFlags |= HideFlags.HideAndDontSave | HideFlags.DontSaveInEditor;
            return clip;
        }

        // ---- unpacking in the background (music: 0.1 to 0.6 s per track in one frame before) ----
        // WarmClip decodes on a worker thread, WarmStep copies the samples into the clip a piece per frame, LoadedClip
        // answers without ever decoding. GetClip still gives the clip at once and finishes what is left here itself.
        private sealed class Warming { public System.Threading.Tasks.Task<Pcm> Work; public Pcm Pcm; public AudioClip Clip; public int At; }
        private static readonly Dictionary<string, Warming> warming = new();
        private const int WarmFloatsPerFrame = 16384 * 8;       // about 0.7 s of stereo sound, well below a millisecond or two

        internal static AudioClip LoadedClip(string name) {
            if (name == null) return null;
            if (externalClips.TryGetValue(name, out var ext) && ext.Exists()) return ext;
            if (!clips.TryGetValue(name, out var clip) || !clip.Exists()) return null;
            usedClips.Add(name);
            return clip;
        }

        internal static void WarmClip(string name) {
            if (name == null || warming.ContainsKey(name) || failedClips.Contains(name) || LoadedClip(name).Exists()) return;
            string res = $"UnknownsCollection.Resources.{name}.ogg";
            if (!UCAssetStore.Exists(res)) {
                if (!UCAssetStore.Waiting(res)) failedClips.Add(name);
                return;
            }
            usedClips.Add(name);
            warming[name] = new Warming { Work = System.Threading.Tasks.Task.Run(() => Decode(res)) };
        }

        /// <summary>Main thread, every frame of a round: one piece of one clip.</summary>
        internal static void WarmStep() {
            if (warming.Count == 0) return;
            foreach (var kv in warming) {
                var w = kv.Value;
                if (w.Pcm == null && !w.Work.IsCompleted) continue;
                if (!Fill(kv.Key, w, WarmFloatsPerFrame)) return;
                warming.Remove(kv.Key);                          // done or broken; the enumeration ends here
                return;
            }
        }

        /// true: finished (the clip is in `clips`) or failed
        private static bool Fill(string name, Warming w, int floats) {
            try {
                if (w.Pcm == null) {
                    w.Pcm = w.Work.GetAwaiter().GetResult();
                    if (w.Pcm == null) return true;
                    w.Clip = CreateClip(name, w.Pcm);
                }
                if (!ClipFill.Step(w.Clip, w.Pcm.Data, w.Pcm.Channels, ref w.At, floats)) return false;
                clips[name] = w.Clip;
            } catch (Exception e) {
                failedClips.Add(name);
                UnknownsCollectionPlugin.Logger?.LogWarning($"[UCAssets] unpacking {name} failed: {e.Message}");
            }
            return true;
        }

        private static AudioClip FinishNow(string name, Warming w) {
            Fill(name, w, int.MaxValue);
            warming.Remove(name);
            return clips.TryGetValue(name, out var clip) ? clip : null;
        }
    }
}
