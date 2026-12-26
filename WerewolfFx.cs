// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * WerewolfFx - every VISIBLE part of the Werewolf (Paket W1) plus the Hunter's silver-death sequence
 * (Paket W2, item 7 - the kill itself belongs to Hunter.cs, this file only owns the pixels of the
 * VICTIM's animation). Werewolf.cs owns the rules, this file owns the pixels. Effects, all of them
 * deliberately PUBLIC (visible to every client):
 *
 *  1. WOLF LOOK (the beast itself; replaces the old UCCharacterSkin
 *     flipbook). The transformation is a LOOK CHANGE through TOR's own setLook pipeline:
 *       a) the moment the form flips, the werewolf turns pitch black - exactly the Camouflager
 *          look, setLook("", 6, "", "", "", "") (RPC.cs:644) - while the transform flare burns,
 *       b) after that dark beat the beast appears: the full-body "Werewolf" custom hat (UCHats,
 *          front + back + climb layers, animated eye) worn on the still camo-black body (colour 6,
 *          so no player colour peeks out under the fur; visor/skin/pet stripped, the name comes
 *          back), and the player is scaled up by 1.5x (WolfSizePatch below - a Priority.Low
 *          postfix on PlayerControl.FixedUpdate, because TOR's playerSizeUpdate forces 0.7 on
 *          EVERY player EVERY frame (PlayerControlPatch.cs:463-486), so only a later postfix
 *          sticks; the collider is counter-scaled like TOR does for the Mini, so the hitbox
 *          stays vanilla-sized),
 *       c) the revert runs the same dark beat backwards and ends in setDefaultLook.
 *     Because the beast is an ordinary hat on the ordinary body, every vanilla rule (darkness,
 *     walls, ladders/climb pose, corpses) works without the hand-rolled visibility math the old
 *     flipbook needed. A per-frame guard re-applies the wolf look if something else (Camouflager
 *     end, night vision) rewrote it - and deliberately backs off WHILE a global camouflage or the
 *     Mushroom mixup is running (the beast is hidden like everyone else, TOR restores looks when
 *     it ends). The matching lobby-side rule - nobody can WEAR the Werewolf hat while the role is
 *     enabled - lives in UCHats.cs (hat lock).
 *
 *  2. BLOOD RING. A wolf-form kill leaves a ring of blood + paw prints around the corpse, visible to
 *     everyone - the forensic counterweight to the reduced kill cooldown. Needs no RPC: the murder
 *     itself is already broadcast and `wolfForm` is synced, so every client draws its own ring from
 *     its own copy of the same event. Rings are cleared on meeting start (bodies are gone then) and
 *     on the shared UCFx round reset.
 *
 *  3. TRANSFORM FLARE. A short red/dark burst (werewolf_form.png) at the moment of the change, so the
 *     skin swap does not just pop in.
 *
 *  4. SILVER DEATH SEQUENCE (Paket W2). Fired by Werewolf.cs's SilverBulletPatch the instant the
 *     HUNTER lands a lethal silver hit on the wolf-form beast: a one-shot werewolf_death_f00-23
 *     flipbook (~12 fps) at the victim's position, with werewolf_silver played back at ~frame 3
 *     (0.25 s) for the "impact" beat. A free-floating world sprite, NOT parented to the player
 *     transform (unlike the wolf skin above) - the victim is dying/dead and its cosmetics may
 *     already be hidden/disabled by the time this plays, so the sequence must survive that. When it
 *     ends it HANDS THE LAST FRAME OVER to WerewolfCorpse, which paints it onto the real dead body:
 *     the beast's carcass then lies there until somebody reports it, and there is only ever one body
 *     on the floor. While the flipbook runs, WerewolfCorpse keeps the real body hidden.
 *
 *  5. VICTORY SCENE (Paket W4, plan 4.8b). The Impostors won and there was a beast: a dark panel,
 *     the full moon and the one-shot werewolf_victory flipbook take over the end screen for a few
 *     seconds, howl included, then fade out again. The only part of this file that does NOT run on
 *     the UCFx tick - the end-game scene has no HudManager (see its own section below).
 *
 * Driven by UCFx's shared per-frame tick + round-reset registries like every other UC FX class.
 */

using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using TheOtherRoles;

namespace UnknownsCollection {
    public static class WerewolfFx {
        // ---- blood rings ----
        private sealed class Ring {
            public GameObject go;
            public SpriteRenderer sr;
            public float start;
        }
        private static readonly List<Ring> rings = new();
        private const float RingBloomSecs = 0.45f;
        private const float RingAlpha = 0.85f;

        // ---- transform flare ----
        private sealed class Flare {
            public GameObject go;
            public SpriteRenderer sr;
            public float start;
            public float life;
        }
        private static readonly List<Flare> flares = new();

        static WerewolfFx() {
            UCFx.RegisterTick(Tick);
            UCFx.RegisterReset(Clear);
        }

        // Touched once from Werewolf.CreateOptions() so the static constructor (and therefore the
        // UCFx tick/reset registration) definitely runs at plugin start - same reason BeaconFx.Init()
        // exists: nothing else would reference this class before the first transformation.
        public static void Init() { }

        // ==================================================================================
        // Wolf look (see the file header, item 1): dark camo beat -> Werewolf hat + 1.5x scale.
        // All of this is purely visual and runs on EVERY client from the synced wolfForm flag,
        // exactly like the old skin did - no RPC of its own.
        // ==================================================================================
        private enum LookPhase { None, DarkToWolf, Wolf, DarkToHuman }

        private static LookPhase lookPhase = LookPhase.None;
        private static PlayerControl lookOwner;
        private static float lookPhaseEnd;
        private static bool lookWarned;

        // The dark beats share their length with the flares SpawnFlare draws over them (0.55 s on
        // transform, 0.35 s on revert), so the black crewmate is exactly the silhouette inside the
        // burst and the beast/human pops in when the light collapses.
        private const float TransformDarkSecs = 0.55f;
        private const float RevertDarkSecs = 0.35f;

        // 1.5x the vanilla crewmate. 0.7 is what TOR's playerSizeUpdate
        // stamps on every non-Mini player each frame (PlayerControlPatch.cs:467).
        private const float VanillaScale = 0.7f;
        private const float WolfScaleFactor = 1.5f;

        private static bool GlobalCamoActive() {
            try { return Camouflager.camouflageTimer > 0f || Helpers.MushroomSabotageActive(); }
            catch { return false; }
        }

        public static void BeginTransformLook(PlayerControl player) {
            if (player == null) return;
            lookOwner = player;
            lookPhase = LookPhase.DarkToWolf;
            lookPhaseEnd = Time.time + TransformDarkSecs;
            ApplyDarkLook();
        }

        public static void BeginRevertLook() {
            if (lookOwner == null) { lookPhase = LookPhase.None; return; }
            lookPhase = LookPhase.DarkToHuman;
            lookPhaseEnd = Time.time + RevertDarkSecs;
            ApplyDarkLook();
            ResetScale(lookOwner); // shrink with the flash, not a beat later
        }

        // Instant, silent restore - the meeting/death/reset path. Safe to call when nothing is on.
        public static void ClearLook() {
            var owner = lookOwner;
            var phase = lookPhase;
            lookPhase = LookPhase.None;
            lookOwner = null;
            if (owner == null || phase == LookPhase.None) return;
            try { if (!GlobalCamoActive()) owner.setDefaultLook(); } catch { }
            ResetScale(owner);
        }

        // Black like the Camouflager makes everyone - byte-for-byte TOR's own camo look (RPC.cs:644).
        // If a global camouflage/mixup is already running the werewolf is black (or a mushroom)
        // anyway, and overwriting would fight TOR's own restore.
        private static void ApplyDarkLook() {
            try {
                if (GlobalCamoActive() || lookOwner == null) return;
                lookOwner.setLook("", 6, "", "", "", "");
            } catch (Exception e) { WarnOnce(e); }
        }

        // The beast: own name, but the CAMO-BLACK body (colour 6) under the full-body Werewolf hat,
        // no visor/skin/pet - the hat IS the whole silhouette (front + back layer), and the body
        // parts that still peek out under the fur (the legs) must read as the beast's shadow, not
        // as the player's own colour (playtest 2026-07-28: purple legs under the pelt).
        private static void ApplyWolfLook() {
            try {
                if (lookOwner.Gone() || lookOwner.Info().Gone() || GlobalCamoActive()) return;
                lookOwner.setLook(lookOwner.Info().PlayerName, 6, UCHats.WerewolfHatId, "", "", "");
            } catch (Exception e) { WarnOnce(e); }
        }

        private static bool WearsWolfHat() {
            try {
                var hp = lookOwner.Exists() && lookOwner.cosmetics.Exists() ? lookOwner.cosmetics.hat : null;
                return hp.Exists() && hp.Hat.Exists() && hp.Hat.ProductId == UCHats.WerewolfHatId;
            } catch { return true; } // a broken probe must never turn into a per-frame setLook storm
        }

        private static void ResetScale(PlayerControl p) {
            try {
                if (p.Gone()) return;
                p.transform.localScale = new Vector3(VanillaScale, VanillaScale, 1f);
                var col = p.Collider != null ? p.Collider.TryCast<CircleCollider2D>() : null;
                if (col != null) {
                    col.radius = Mini.defaultColliderRadius;
                    col.offset = Mini.defaultColliderOffset * Vector2.down;
                }
            } catch { }
        }

        private static void WarnOnce(Exception e) {
            if (lookWarned) return;
            lookWarned = true;
            UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] wolf look failed (logged once): {e}");
        }

        // ---- the beast is NAMELESS --------------------------------
        //
        // The costume alone did not hide who the beast is: the black body carries the player's normal
        // name tag, so anybody who saw the wolf could simply read it off. Now the tag is blanked for
        // the duration of the form.
        //
        // WHY A LOW-PRIORITY POSTFIX AND NOT setLook():
        // setLook writes the name exactly once (Helpers.cs:371), but TOR REWRITES the tag of every
        // player in its own HudManager.Update postfix, every single frame:
        //     nameText.text = Helpers.hidePlayerName(localPlayer, player) ? "" : playerName;
        // (UpdatePatch.cs:39, called from UpdatePatch.Postfix -> setNameColors, followed by
        // setNameTags which appends the Mafia letters and the lovers' heart). Anything we write
        // earlier is gone one frame later. So we run LAST: same method, Priority.Low, which HarmonyX
        // orders after TOR's own postfix - the same trick Werewolf.MurderPatch and the beast's scale
        // patch already use. Blanking the text also drops the heart/letter suffixes that were appended
        // to it, which is intended: they identify the player just as well as the name does.
        //
        // WHO STILL SEES IT: the werewolf on his OWN client (nothing is given away, and a player whose
        // own tag vanishes just files a bug report), and the dead - ghosts are shown every role anyway,
        // hiding it from them buys nothing. Lovers are deliberately NOT exempt: a heart floating over
        // the beast would name it just as loudly.
        //
        // The name comes back on its own: the moment lookPhase returns to None (revert, meeting, death,
        // reset) this postfix stops touching the tag and TOR's own line writes the real name again.
        [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
        private static class WolfNameHidePatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix() {
                try {
                    if (lookPhase == LookPhase.None || lookOwner.Gone() || lookOwner.cosmetics.Gone()) return;
                    var me = UCFast.Me;
                    if (me.Gone() || me.Info().Gone()) return;
                    if (me.Info().IsDead) return;                            // ghosts see everything
                    if (me.PlayerId == lookOwner.PlayerId) return;         // his own tag stays for him
                    var tag = lookOwner.cosmetics.nameText;
                    if (tag.Exists() && !string.IsNullOrEmpty(tag.text)) tag.text = "";
                } catch { }   // a broken frame must never take the HUD down with it
            }
        }

        // Throttle for the re-apply guard below: a hat that never shows up (custom hat missing)
        // would otherwise rebuild the cosmetics every frame for the whole wolf form.
        private static float nextWolfLookRetry;

        private static void TickLook() {
            if (lookPhase == LookPhase.None) return;
            if (lookOwner.Gone() || lookOwner.Info().Gone()
                || lookOwner.Info().Disconnected || lookOwner.Info().IsDead) { ClearLook(); return; }

            switch (lookPhase) {
                case LookPhase.DarkToWolf:
                    if (Time.time >= lookPhaseEnd) {
                        lookPhase = LookPhase.Wolf;
                        ApplyWolfLook();
                    }
                    break;
                case LookPhase.Wolf:
                    // Re-apply guard: a Camouflager end or night-vision pass rewrites the look via
                    // setDefaultLook behind our back - the hat probe is one string compare per frame.
                    if (!GlobalCamoActive() && !WearsWolfHat() && Time.time >= nextWolfLookRetry) {
                        nextWolfLookRetry = Time.time + 0.5f;
                        ApplyWolfLook();
                    }
                    break;
                case LookPhase.DarkToHuman:
                    if (Time.time >= lookPhaseEnd) {
                        var owner = lookOwner;
                        lookPhase = LookPhase.None;
                        lookOwner = null;
                        try { if (!GlobalCamoActive()) owner.setDefaultLook(); } catch { }
                        ResetScale(owner);
                    }
                    break;
            }
        }

        // TOR's playerSizeUpdate stamps localScale = 0.7 and the default collider onto EVERY player in
        // its own PlayerControl.FixedUpdate postfix (PlayerControlPatch.cs:463-486, no priority), so
        // the beast's size has to be a LATER postfix on the same method - Priority.Low, the same trick
        // Werewolf.cs's MurderPatch uses to run after TOR's kill-timer writes. The collider is scaled
        // back down by the same factor (the Mini precedent, just inverted), so the beast LOOKS half a
        // player taller but collides and gets targeted exactly like the human underneath.
        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
        static class WolfSizePatch {
            [HarmonyPriority(Priority.Low)]
            public static void Postfix(PlayerControl __instance) {
                try {
                    if (lookPhase != LookPhase.Wolf || lookOwner.Gone() || __instance.Gone()) return;
                    if (__instance.PlayerId != lookOwner.PlayerId) return;
                    // Same gate as TOR's own postfix: outside a running round it never writes 0.7,
                    // so we must not write 1.05 either.
                    if (UCFast.Client.Gone()
                        || UCFast.Client.GameState != InnerNet.InnerNetClient.GameStates.Started) return;
                    float scale = VanillaScale * WolfScaleFactor;
                    __instance.SetLocalScale(new Vector3(scale, scale, 1f));
                    var col = __instance.Collider.Exists() ? __instance.Collider.TryCast<CircleCollider2D>() : null;
                    if (col.Exists()) col.radius = Mini.defaultColliderRadius * VanillaScale / scale;
                } catch { }
            }
        }

        // ==================================================================================
        // Blood ring
        // ==================================================================================

        public static void SpawnBloodRing(UnityEngine.Vector2 at) {
            try {
                var sprite = UCAssets.WerewolfBloodRing;
                if (sprite == null) return;
                // z just above the floor so the ring lies UNDER the corpse sprite but over the tiles.
                var go = new GameObject("WerewolfBloodRing") { layer = 11 };
                go.transform.position = new Vector3(at.x, at.y, at.y / 1000f + 0.002f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.color = new Color(1f, 1f, 1f, 0f);
                rings.Add(new Ring { go = go, sr = sr, start = Time.time });
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Werewolf] blood ring failed: {e.Message}");
            }
        }

        public static void ClearBloodRings() {
            foreach (var r in rings) if (r.go != null) UnityEngine.Object.Destroy(r.go);
            rings.Clear();
        }

        private static void TickRings() {
            for (int i = rings.Count - 1; i >= 0; i--) {
                var r = rings[i];
                if (r.go.Gone() || r.sr.Gone()) { rings.RemoveAt(i); continue; }
                float t = Mathf.Clamp01((Time.time - r.start) / RingBloomSecs);
                float ease = 1f - (1f - t) * (1f - t);       // ease-out bloom
                r.sr.SetTint(new Color(1f, 1f, 1f, RingAlpha * ease));
                r.go.SetLocalScale(Vector3.one * (0.55f + 0.45f * ease));
            }
        }

        // ==================================================================================
        // Transform flare
        // ==================================================================================

        public static void SpawnFlare(UnityEngine.Vector2 at, float life = 0.55f) {
            try {
                var sprite = UCAssets.WerewolfFormSprite;
                if (sprite == null) return;
                var go = new GameObject("WerewolfFlare") { layer = 11 };
                go.transform.position = new Vector3(at.x, at.y, -1.2f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.color = new Color(1f, 1f, 1f, 0f);
                flares.Add(new Flare { go = go, sr = sr, start = Time.time, life = life });
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Werewolf] flare failed: {e.Message}");
            }
        }

        private static void TickFlares() {
            for (int i = flares.Count - 1; i >= 0; i--) {
                var f = flares[i];
                if (f.go.Gone() || f.sr.Gone() || Time.time - f.start >= f.life) {
                    if (f.go.Exists()) UnityEngine.Object.Destroy(f.go);
                    flares.RemoveAt(i);
                    continue;
                }
                float t = (Time.time - f.start) / f.life;
                float alpha = t < 0.25f ? t / 0.25f : 1f - (t - 0.25f) / 0.75f;
                f.sr.SetTint(new Color(1f, 1f, 1f, Mathf.Clamp01(alpha) * 0.9f));
                f.go.SetLocalScale(Vector3.one * (0.6f + 0.9f * t));
            }
        }

        // ==================================================================================
        // Silver death sequence (Paket W2, spec item 7) - fired by Werewolf.SilverBulletPatch the
        // instant the Hunter's shot is a LETHAL hit on the wolf-form beast (never on a mere wound, and
        // never on a human-form kill - "Menschform stirbt normal", no special sequence there).
        // ==================================================================================
        private const int DeathFrameCount = 24;
        private const float DeathFps = 12f;         // ~2.0 s for the 24-frame one-shot
        private const float DeathPpu = 400f;        // 448 px frames -> ~1.12 units, the size of the worn wolf
        // The carcass on the real body is larger than the worn wolf (WerewolfCorpse.CarcassScale on a corpse: 1.68 in
        // world units, measured 24.12.2026). The dying beast rears up to that size while the bolt hits, so there is no
        // jump at either end. The lift keeps its feet where the carcass will lie.
        private const float DeathGrow = 1.68f, DeathGrowSecs = 0.35f, DeathGrowLift = 0.484f;
        private const float DeathSoundDelay = 3f / DeathFps; // "~frame 3" per WEREWOLF_PLAN.md 4.11
        // THE SEQUENCE HANDS THE CARCASS OVER, IT DOES NOT KEEP IT
        // A free-floating sprite that stays on the floor is a second body: the game spawns a real
        // DeadBody for the same kill a few frames earlier, so the round ends up with the beast lying
        // next to a crewmate corpse, and the two read as two victims. The last frame is therefore
        // published here and painted onto the REAL body by WerewolfCorpse, which is also what makes
        // it last until the report - the DeadBody is the object the game keeps until a meeting, this
        // one was never more than an animation.
        public static bool SilverDeathPlaying { get; private set; }
        public static Sprite DeathCarcass { get; private set; }

        private sealed class DeathSeq {
            public GameObject go;
            public SpriteRenderer sr;
            public UnityEngine.Vector2 at;
            public float start;
            public bool soundPlayed, grown;
        }
        private static readonly List<DeathSeq> deathSeqs = new();
        private static Sprite[] deathFrames;
        private static bool deathFramesTried;

        // In the lobby: a scene that did not play since the last lobby gives its frames back (4.8 MB each).
        private static bool deathUsed, victoryUsed;
        internal static void FreeIdle() {
            if (!deathUsed && (deathFrames != null || deathWarmed > 0) && deathSeqs.Count == 0 && DeathCarcass.Gone()) {
                UCAssets.Free(deathLoaded);
                Array.Clear(deathLoaded, 0, DeathFrameCount);
                deathFrames = null; deathFramesTried = false; deathWarmed = 0;
            }
            if (!victoryUsed && victoryFrames != null) {
                UCAssets.Free(victoryFrames);
                victoryFrames = null; victoryFramesTried = false;
            }
            deathUsed = victoryUsed = false;
        }

        private static string DeathFramePath(int i) => $"UnknownsCollection.Resources.anim.werewolf_death_f{i:00}.png";
        private static readonly Sprite[] deathLoaded = new Sprite[DeathFrameCount];
        private static int deathWarmed;
        private static float nextDeathWarm;

        private static bool LoadDeathFrame(int i) {
            deathLoaded[i] = UCAssets.GetSprite(DeathFramePath(i), i == DeathFrameCount - 1 ? DeathPpu * 2f : DeathPpu); // the last frame stays on the floor: 896 px
            return deathLoaded[i].Exists();
        }

        /// <summary>One frame of the silver death per call, while the beast is out and a Hunter lives: all 24 at the moment
        /// of the shot made the game stop for a blink. LoadDeathFrames still loads whatever is missing by then.</summary>
        internal static void WarmDeathFrames() {
            if (deathFrames != null || deathFramesTried || deathWarmed >= DeathFrameCount || Time.time < nextDeathWarm) return;
            if (LoadDeathFrame(deathWarmed)) deathWarmed++;
            else if (UCAssetStore.Waiting(DeathFramePath(deathWarmed))) nextDeathWarm = Time.time + 2f;   // still downloading
            else deathWarmed = DeathFrameCount;                                                           // missing: nothing to warm
        }

        private static void LoadDeathFrames() {
            deathUsed = true;
            if (deathFramesTried) return;
            deathFramesTried = true;
            for (int i = 0; i < DeathFrameCount; i++) {
                if (!LoadDeathFrame(i)) {
                    deathFrames = null;
                    // still downloading (UCAssetStore): try again next time
                    if (UCAssetStore.Waiting(DeathFramePath(i))) deathFramesTried = false;
                    return;
                }
            }
            deathFrames = deathLoaded;
        }

        // "at" is a snapshot of the beast's position taken by the CALLER before anything about the
        // kill runs (Prefix, before the murder itself) - the victim's cosmetics/GameObject state after
        // that point is irrelevant, this is a free-floating world sprite, not parented to the player.
        public static void PlaySilverDeath(UnityEngine.Vector2 at) {
            try {
                LoadDeathFrames();
                if (deathFrames == null) {
                    // No frames -> at least keep the audible beat so the kill is not completely silent.
                    UCAssets.PlayWerewolfSilverAt(at);
                    return;
                }
                var go = new GameObject("WerewolfSilverDeath") { layer = 11 };
                go.transform.position = new Vector3(at.x, at.y, -1.1f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = deathFrames[0];
                deathSeqs.Add(new DeathSeq { go = go, sr = sr, at = at, start = Time.time });
                // Set here rather than in the tick: the real body can spawn in the very next frame,
                // and WerewolfCorpse has to know to keep it hidden from that frame on.
                SilverDeathPlaying = true;
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Werewolf] silver death sequence failed: {e.Message}");
            }
        }

        private static void TickDeathSeqs() {
            for (int i = deathSeqs.Count - 1; i >= 0; i--) {
                var d = deathSeqs[i];
                if (d.go.Gone() || d.sr.Gone()) { deathSeqs.RemoveAt(i); continue; }
                float t = Time.time - d.start;

                if (!d.soundPlayed && t >= DeathSoundDelay) {
                    d.soundPlayed = true;
                    UCAssets.PlayWerewolfSilverAt(d.go.WorldPos());
                }

                if (!d.grown) {
                    float g = Mathf.SmoothStep(0f, 1f, t / DeathGrowSecs);
                    d.go.transform.localScale = Vector3.one * Mathf.Lerp(1f, DeathGrow, g);
                    d.go.transform.position = new Vector3(d.at.x, d.at.y + DeathGrowLift * g, -1.1f);
                    d.grown = g >= 1f;
                }

                float animSecs = DeathFrameCount / DeathFps;
                if (t < animSecs) {
                    d.sr.sprite = deathFrames[Mathf.Clamp((int)(t * DeathFps), 0, DeathFrameCount - 1)];
                } else {
                    // Handover, not a fade: the last frame becomes the corpse's artwork and this
                    // object goes. No blend between the two - the carcass the animation ends on and
                    // the carcass on the body are the same pixels, so a swap in one frame is
                    // invisible, while a cross-fade would show both at once.
                    DeathCarcass = deathFrames[DeathFrameCount - 1];
                    UnityEngine.Object.Destroy(d.go);
                    deathSeqs.RemoveAt(i);
                }
            }
            SilverDeathPlaying = deathSeqs.Count > 0;
        }

        // ==================================================================================
        // VICTORY SCENE (Paket W4, WEREWOLF_PLAN.md 4.8b) - "howling at the moon".
        //
        // The Impostors won and there WAS a werewolf this round: a dark panel slides over the end
        // screen, the full moon rises behind it and the one-shot werewolf_victory flipbook plays in
        // front of it (~12 fps, last frame held), with the howl starting the moment the head is all
        // the way back (~frame 13, 1.08 s). Then the whole thing fades out again and hands the end
        // screen back - the podium and the win text are only ever COVERED, never destroyed.
        //
        // Not driven by UCFx: its tick hangs off HudManager.Update, and the HUD does not exist in
        // the end-game scene at all - hence a self-contained MonoBehaviour (the Bug's end-screen
        // effects use exactly the same construction).
        //
        // ---- WHY THE TRIGGER LOOKS LIKE IT DOES (Paket E!) ----
        // Bug.cs re-encodes a HIJACKED team win as BugHijackBase(20) + original reason, i.e. 20-26
        // and 31 (Bug.cs:67-79). A stolen IMPOSTOR win therefore arrives as 22-25, never as the raw
        // 2-5 this check tests for - so a Bug that took the round away from the Impostors can never
        // trigger the wolf's celebration. The same holds for the legacy flat Bug reason 18, for the
        // Collector's 19 and for the Pelican's 32: none of them is a vanilla impostor reason, so all
        // of them fall through. The check is deliberately written as an explicit whitelist of the
        // four vanilla impostor reasons instead of a "not one of ours" blacklist, so a future UC win
        // reason cannot accidentally opt itself IN.
        // ==================================================================================
        private const int VictoryFrameCount = 24;
        private const float VictoryFps = 12f;
        private const float VictoryPpu = 200f;                       // 448 px frames -> 2.24 units
        private const float VictoryHowlDelay = 13f / VictoryFps;     // "head is back" beat, ~1.08 s

        private static Sprite[] victoryFrames;
        private static bool victoryFramesTried;

        private static void LoadVictoryFrames() {
            victoryUsed = true;
            if (victoryFramesTried) return;
            victoryFramesTried = true;
            var frames = new Sprite[VictoryFrameCount];
            for (int i = 0; i < VictoryFrameCount; i++) {
                frames[i] = UCAssets.GetSprite($"UnknownsCollection.Resources.anim.werewolf_victory_f{i:00}.png",
                                               VictoryPpu);
                if (frames[i] == null) {
                    victoryFrames = null;
                    if (UCAssetStore.Waiting($"UnknownsCollection.Resources.anim.werewolf_victory_f{i:00}.png")) victoryFramesTried = false;
                    return;
                }
            }
            victoryFrames = frames;
        }

        // The four VANILLA impostor game-over reasons. Anything a mod re-encoded (Bug 18/20-26/31,
        // Collector 19, Pelican 32, TOR's own 10-16) is by definition not in this list.
        private static bool ImpostorTeamWin(int reason) =>
            reason == (int)GameOverReason.ImpostorByVote
            || reason == (int)GameOverReason.ImpostorByKill
            || reason == (int)GameOverReason.ImpostorBySabotage
            || reason == (int)GameOverReason.ImpostorDisconnect;

        [HarmonyPatch(typeof(EndGameManager), nameof(EndGameManager.SetEverythingUp))]
        static class VictoryScenePatch {
            [HarmonyPriority(Priority.Last)]  // after TOR rebuilt the podium and its bonus line
            public static void Postfix(EndGameManager __instance) {
                try {
                    if (__instance == null) return;
                    if (!Werewolf.HadWerewolfThisRound) return;
                    int reason = (int)TheOtherRoles.Patches.OnGameEndPatch.gameOverReason;
                    if (!ImpostorTeamWin(reason)) return;

                    LoadVictoryFrames();
                    if (victoryFrames == null) {
                        UnknownsCollectionPlugin.Logger?.LogWarning(
                            "[Werewolf] victory frames missing - scene skipped.");
                        return;
                    }
                    var scene = __instance.gameObject.AddComponent<WerewolfVictoryScene>();
                    scene.mgr = __instance;
                    RoundLog.Info(UnknownsCollectionPlugin.Logger, 
                        $"[Werewolf] Victory scene armed (impostor win, reason {reason}).");
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] victory scene failed: {e}");
                }
            }
        }

        private class WerewolfVictoryScene : MonoBehaviour {
            static WerewolfVictoryScene() =>
                Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp<WerewolfVictoryScene>();

            public EndGameManager mgr;

            private const float PanelFadeIn = 0.4f;
            private const float AnimStart = 0.35f;
            private const float HoldSecs = 2.4f;     // how long the last frame stays up
            private const float FadeOut = 1.1f;
            private const float PanelAlpha = 0.86f;

            private float startTime;
            private bool howled;
            private GameObject root;
            private SpriteRenderer panel, glow, moon, wolf;

            private void Start() {
                try {
                    startTime = Time.time;
                    int layer = mgr != null ? mgr.gameObject.layer : gameObject.layer;

                    root = new GameObject("WerewolfVictory") { layer = layer };
                    root.transform.SetParent(mgr != null ? mgr.transform : transform, false);
                    // In FRONT of the podium beans (z = -8) so the cinematic really covers the screen;
                    // it fades out again at the end, so nothing is permanently hidden.
                    root.transform.localPosition = new Vector3(0f, 0f, -30f);

                    panel = Sr("panel", UCAssets.OverlayWhite, 0f, 0f, 1000, new Color(0.02f, 0.02f, 0.04f, 0f), 400f, layer);
                    glow = Sr("glow", UCFx.Dot, 0.45f, 0.95f, 1001, new Color(1f, 0.96f, 0.78f, 0f), 4.4f, layer);
                    if (glow != null) UCFx.TryMakeAdditive(glow);
                    moon = Sr("moon", UCAssets.WerewolfMoon, 0.45f, 0.95f, 1002, new Color(1f, 1f, 1f, 0f), 0.82f, layer);
                    wolf = Sr("wolf", victoryFrames[0], 0f, -0.5f, 1003, new Color(1f, 1f, 1f, 0f), 1.05f, layer);
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogError($"[Werewolf] victory scene build failed: {e}");
                    Destroy(this);
                }
            }

            private SpriteRenderer Sr(string name, Sprite sprite, float x, float y, int order,
                                      Color color, float scale, int layer) {
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = new Vector3(x, y, 0f);
                go.transform.localScale = new Vector3(scale, scale, 1f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.color = color;
                sr.sortingOrder = order;
                return sr;
            }

            private void Update() {
                try {
                    if (root.Gone()) { Destroy(this); return; }
                    float t = Time.time - startTime;
                    float animSecs = VictoryFrameCount / VictoryFps;
                    float endAt = AnimStart + animSecs + HoldSecs;

                    float fadeIn = Mathf.Clamp01(t / PanelFadeIn);
                    float fadeOut = t > endAt ? Mathf.Clamp01((t - endAt) / FadeOut) : 0f;
                    float a = fadeIn * (1f - fadeOut);

                    SetA(panel, PanelAlpha * a);
                    SetA(glow, 0.30f * a * (0.85f + 0.15f * Mathf.Sin(t * 1.7f)));
                    SetA(moon, a);

                    float wt = t - AnimStart;
                    if (wt >= 0f) {
                        int frame = wt < animSecs
                            ? Mathf.Clamp((int)(wt * VictoryFps), 0, VictoryFrameCount - 1)
                            : VictoryFrameCount - 1;                    // hold the last frame
                        wolf.sprite = victoryFrames[frame];
                        SetA(wolf, Mathf.Clamp01(wt / 0.2f) * a);
                        if (!howled && wt >= VictoryHowlDelay) {
                            howled = true;
                            try { UCAssets.PlayWerewolfHowl(); } catch { }
                        }
                    }

                    if (fadeOut >= 1f) {
                        Destroy(root);
                        root = null;
                        Destroy(this);
                    }
                } catch (Exception e) {
                    UnknownsCollectionPlugin.Logger?.LogWarning($"[Werewolf] victory scene tick: {e.Message}");
                    if (root.Exists()) Destroy(root);
                    root = null;
                    Destroy(this);
                }
            }

            private static void SetA(SpriteRenderer sr, float alpha) {
                if (sr.Gone()) return;
                var c = sr.Tint();
                sr.SetTint(new Color(c.r, c.g, c.b, Mathf.Clamp01(alpha)));
            }
        }

        // ==================================================================================
        // Drivers
        // ==================================================================================

        private static void Tick() {
            try { TickLook(); } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[Werewolf] look tick: {e.Message}"); }
            try { TickRings(); } catch { }
            try { TickFlares(); } catch { }
            try { TickDeathSeqs(); } catch { }
        }

        private static void Clear() {
            try { ClearLook(); } catch { }
            try { ClearBloodRings(); } catch { }
            try {
                foreach (var f in flares) if (f.go != null) UnityEngine.Object.Destroy(f.go);
                flares.Clear();
            } catch { }
            try {
                foreach (var d in deathSeqs) if (d.go != null) UnityEngine.Object.Destroy(d.go);
                deathSeqs.Clear();
                SilverDeathPlaying = false;
                DeathCarcass = null;   // a new round must never inherit the last beast's carcass
            } catch { }
        }
    }
}
