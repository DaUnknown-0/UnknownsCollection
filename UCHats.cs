// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherHats), GPL-3.0.

/*
 * UCHats - four OWN custom hats ("Virus", "Werbetafel", "Werewolf", "Monster Hunter") added to TOR's
 * hat shop from the outside, WITHOUT a single change to The Other Roles.
 *
 * ---------------------------------------------------------------------------------------------
 * WHY THE DETOUR (disk extraction + reflection) IS NECESSARY
 * ---------------------------------------------------------------------------------------------
 * TOR builds every custom hat in CustomHatManager.CreateHatBehaviour(CustomHat), and the sprites
 * come from the PRIVATE CustomHatManager.CreateHatSprite(string):
 *
 *     var texture = Helpers.loadTextureFromDisk(Path.Combine(HatsDirectory, path));
 *     if (texture == null) texture = Helpers.loadTextureFromResources(path);
 *
 * There are exactly two sources, and only one of them is reachable for us:
 *
 *   a) loadTextureFromResources(path) does Assembly.GetExecutingAssembly().GetManifestResourceStream(path)
 *      - "executing assembly" is TheOtherRoles.dll. Our PNGs live in UnknownsCollection.dll, so this
 *      path can NEVER see them. (It also reverses the file bytes whenever the path contains
 *      "HorseHats", see Helpers.cs - another reason to stay away from it. Our folder is called
 *      "hats" precisely so nothing collides with that special case.)
 *
 *   b) loadTextureFromDisk(Path.Combine(HatsDirectory, path)) reads a plain file from
 *      <Among Us>/TheOtherHats. That directory is TOR's public contract with the hat repository -
 *      no assembly identity involved. So if OUR png simply lies there, TOR loads it happily
 *      without ever knowing that this mod exists.
 *
 * Hence: we embed the PNGs in our own DLL and extract them into TheOtherHats on startup (step 1),
 * then hand TOR CustomHat records that point at the extracted file names (step 2). Everything TOR
 * itself has to read (Resource, BackResource, ClimbResource) must be ON DISK; the extra blink
 * frames of the animated hats stay embedded-only and go through our own loader.
 *
 * The registration list, CustomHatManager.UnregisteredHats, is `internal static` - visible inside
 * TheOtherRoles.dll only - so it can only be reached by reflection. The CustomHat class itself is
 * public, so the records we put in are ordinary, fully typed objects; only the field access needs
 * reflection. HatManagerPatches.GetHatByIdPrefix later drains that list and turns every entry into
 * a real HatData, so our hats travel through TOR's completely untouched code path.
 *
 * Step 3 - the download guard: HatsLoader.CoFetchHats calls GenerateDownloadList(UnregisteredHats)
 * right after adding the repository hats. Our entries have no ResHash*, and
 * ResourceRequireDownload() treats "no hash" as "must download", so TOR would try to fetch
 * .../TheOtherHats/master/hats/UC_*.png and log a 404 per file. We therefore hang a Harmony
 * POSTFIX on GenerateDownloadList and remove our own file names from the returned list. A postfix
 * (instead of a prefix that hides the hats, or a transpiler) was chosen because it is the smallest
 * possible intervention: the original method runs completely unchanged, TOR's own hats keep their
 * normal hash check, and we only edit the strings that belong to us. It is also self-healing - if
 * the files are ever missing from disk, we still do not ask TOR to download them from a repository
 * that does not host them.
 *
 * Step 4 - the animations: HatData/HatViewData have no notion of frames or time (see CustomHat.cs
 * and HatExtension.cs - purely static sprite slots), so an animated hat cannot be expressed in
 * TOR's data model at all. Instead we own the last word per frame: HatParentPatches.LateUpdatePrefix
 * returns false for cached custom hats (it skips the original LateUpdate), but HarmonyX still runs
 * every POSTFIX afterwards - so our postfix on HatParent.LateUpdate is the final writer of the
 * animated layer's sprite each frame. Driven by Time.time, purely local and purely cosmetic: no
 * RPC, no host authority, and deliberately NO dependency on TeslaVersionHandshake - the hats must
 * work even when nobody else has the mod (everyone else simply sees the default hat, exactly like
 * with any other custom hat that a player has not downloaded).
 *
 * Layer mechanics that the HatDef table below leans on (all verified in TOR 4.8.0 sources):
 *   - PopulateFromViewData: InFront=true -> FrontLayer only. Behind WITH BackImage -> BOTH layers
 *     (Back = BackImage, Front = MainImage). Behind WITHOUT BackImage -> BackLayer only.
 *     CreateHatBehaviour forces Behind = true whenever BackResource is set.
 *   - SetClimbAnim/SetFloorAnim DISABLE the BackLayer and put ClimbImage/FloorImage on the
 *     FrontLayer. A climb sprite must therefore contain the WHOLE design in one image, and our
 *     animation postfix uses "BackLayer off although this hat has a BackImage" as the cheap,
 *     reflection-free signal that a climb/floor pose is active (pose guard 1). Pose guard 2
 *     compares against HatViewData.ClimbImage via a one-time reflection read of TOR's internal
 *     ViewDataCache - overwriting the climb sprite once would lose the pose until the next
 *     SetIdleAnim, because SetClimbAnim only fires on pose CHANGES, not per frame.
 *   - FloorImage is forced to MainImage by CreateHatBehaviour, so corpses show the static main
 *     sprite (without the back layer). Not fixable from outside; looks acceptable.
 *
 * TOR-internal reflection touch points (all soft-fail with a logged warning):
 *   CustomHatManager.HatsDirectory (property), CustomHatManager.UnregisteredHats (field),
 *   CustomHatManager.ViewDataCache (field, only for pose guard 2).
 *
 * Nothing in here writes to TheOtherRoles-main: no TOR file is added, changed or patched at build
 * time; every hook is a runtime Harmony patch plus reflection reads.
 */

using AmongUs.Data;
using HarmonyLib;
using PowerTools;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TheOtherRoles.Modules.CustomHats;
using UnityEngine;

namespace UnknownsCollection {
    public static class UCHats {
        // The role-costume hats' ProductIds. DERIVED, never written out by hand: CreateHatBehaviour
        // builds them as `"hat_" + ch.Name.Replace(' ', '_')` (CustomHatManager.cs:97), and that
        // underscore cost a playtest - "hat_Monster Hunter" matched nothing, so setLook put NO hat on
        // the promoted sheriff (he lost the one he was wearing) and the wardrobe lock never recognised
        // its own chip. The Werewolf hat has no space in its name and was therefore unaffected, which
        // is exactly why the bug only showed up with the second costume.
        // Shared with WerewolfFx / HunterFx, which put these hats on the transformed beast resp. the
        // promoted sheriff via setLook - which is also WHY the hat locks at the bottom of this file exist.
        public static string HatIdOf(string hatName) =>
            "hat_" + (hatName ?? string.Empty).Replace(' ', '_');

        public const string WerewolfHatName = "Werewolf";
        public const string HunterHatName = "Monster Hunter";
        public static readonly string WerewolfHatId = HatIdOf(WerewolfHatName);
        public static readonly string HunterHatId = HatIdOf(HunterHatName);

        // Embedded PNGs: Resources\hats\*.png, pinned to this logical name in the csproj.
        private const string ResourcePrefix = "UnknownsCollection.Resources.hats.";

        private const string Author = "DaUnknown-0";
        // Own package so the hats get their own headline in the hat shop instead of being scattered
        // into TOR's "Misc." bucket (HatsTabPatches groups by HatExtension.Package).
        private const string Package = "Unknown's Collection";

        // Which renderer an animation writes to. This cannot be derived from HatData.InFront:
        // a hat with a BackImage has InFront == false but keeps its MainImage on the FRONT layer
        // (both layers active), so the layer carrying the animated part is a per-hat decision.
        private enum AnimTarget { Front, Back }

        // One declaration per hat; everything else (disk files, download strip list, animation
        // lookup) is derived from this table. File names use the "UC_" prefix so they can never
        // collide with a file of the official TheOtherHats repository (which would make our
        // download-strip below drop somebody else's hat). Hat NAMES were checked against the
        // official TheOtherHats manifest and are free.
        private sealed class HatDef {
            // --- declaration ---
            public string Name;
            public bool Behind;
            public string MainFile;                 // in <Among Us>\TheOtherHats (read by TOR)
            public string BackFile;                 // null = no back layer
            public string ClimbFile;                // null = vanishes on ladders (pre-fix behavior)
            public string MainRes;                  // embedded source (without ResourcePrefix)
            public string BackRes;
            public string ClimbRes;                 // null while ClimbFile is set = reuse an already
                                                    //   extracted file (no second copy on disk)
            public int AnimFrames;                  // 0 = static hat
            public float AnimFps;
            public string AnimPattern;              // "{0}" = 1-based frame index
            // Walk loop (2026-10-05): one frame per sprite of the crewmate's own run cycle (12). The
            // artwork of each frame is shifted by the measured offset between body and hat in that
            // run sprite, so the costume stays glued to the body while running.
            public int WalkFrames;                  // 0 = no walk loop
            public string WalkPattern;
            public string BackWalkPattern;          // optional: back layer frames for the walk loop
            public Sprite[] Walk, BackWalk;
            public Sprite BackIdle;
            public AnimTarget Target;
            public bool LockFlip;                   // true = never mirror (pure-text hats)
            public bool FollowBody;                 // true = ride the body's walk animation (see below)
            // --- runtime state ---
            public bool DiskOk, BackOk, ClimbOk;
            public Sprite[] Frames;
            public bool FramesTried;
            public bool Seen;                       // somebody wore it since the last lobby
        }

        /// <summary>In the lobby: the loops of a hat nobody wore since the last lobby are let go (about 4 MB per 16
        /// frames). Every figure of the round before is gone by then; the hat loads them again when it is worn.</summary>
        internal static void FreeIdle() {
            foreach (var def in AnimByName.Values) {
                bool seen = def.Seen;
                def.Seen = false;
                if (seen || def.Frames == null) continue;
                UCAssets.DestroyFrames(def.Frames);
                UCAssets.DestroyFrames(def.Walk);
                UCAssets.DestroyFrames(def.BackWalk);
                def.Frames = def.Walk = def.BackWalk = null;
                def.FramesTried = false;
            }
        }

        private static readonly HatDef[] Defs = {
            new HatDef {
                Name = "Virus",
                MainFile = "UC_Virus.png", MainRes = "virus_1.png",
                AnimFrames = 16, AnimFps = 10f, AnimPattern = "virus_{0}.png",
                WalkFrames = 12, WalkPattern = "virus_walk_{0}.png",
                Target = AnimTarget.Front, FollowBody = true,
                // Ladder pose: deliberately the SAME png as idle. The spike wreath sits AROUND the
                // body and fits the climb silhouette too; before this, the hat vanished on ladders
                // (ClimbImage == null). No ClimbRes -> no second copy on disk.
                ClimbFile = "UC_Virus.png", ClimbRes = null,
            },
            new HatDef {
                Name = "Werbetafel", Behind = true,
                MainFile = "UC_Werbetafel.png", MainRes = "werbetafel_1.png",
                // Ladder pose shows the player from behind, so this is the BACK of the billboard
                // (plain metal, no text - also sidesteps every mirrored-text problem).
                ClimbFile = "UC_Werbetafel_climb.png", ClimbRes = "werbetafel_climb.png",
                AnimFrames = 16, AnimFps = 10f, AnimPattern = "werbetafel_{0}.png",
                // No walk loop and no FollowBody: a Behind-only hat lives on the back layer, which the
                // head-node sync does not drive the way it drives a front layer (test 2026-10-05: the
                // sign jumped against the body with baked walk offsets).
                // Behind without BackImage -> TOR renders the whole hat through the BackLayer.
                Target = AnimTarget.Back,
                // Never mirror the billboard: a hat that is pure text has no "left version" - it
                // must always read the same way. (TOR's own answer would be a flipresource PNG,
                // but a second pre-mirrored copy of six blink frames for one flag is not worth it.)
                LockFlip = true,
            },
            new HatDef {
                Name = WerewolfHatName, Behind = true,   // forced by BackResource anyway
                MainFile = "UC_Werewolf.png", MainRes = "werewolf_1.png",
                BackFile = "UC_Werewolf_back.png", BackRes = "werewolf_back.png",
                ClimbFile = "UC_Werewolf_climb.png", ClimbRes = "werewolf_climb.png",
                // Full-body beast in side profile (crewmates stand sideways; the snout points the
                // same way as the visor). Frames 2..6 only vary the glowing eye.
                AnimFrames = 16, AnimFps = 10f, AnimPattern = "werewolf_{0}.png",
                WalkFrames = 12, WalkPattern = "werewolf_walk_{0}.png",
                // BackImage present -> BOTH layers active; the eye lives on the FrontLayer.
                Target = AnimTarget.Front,
                LockFlip = false,                   // the profile mirrors with the walk direction
                FollowBody = true,
            },
            new HatDef {
                // The Hunter's costume (Paket W2): unlike the beast this hat does NOT hide the player -
                // body, legs and visor stay uncovered on purpose, the hat only adds the leather hat,
                // coat, quiver and crossbow. That is what lets the crew still recognise "our sheriff"
                // under the hunter's garb (the same rule the old flipbook skin followed).
                // Name deliberately not "Hunter": the official TheOtherHats repository is not readable
                // offline, and a name collision would silently drop our hat (Register skips duplicates).
                Name = HunterHatName, Behind = true,   // forced by BackResource anyway
                MainFile = "UC_Hunter.png", MainRes = "hunter_1.png",
                BackFile = "UC_Hunter_back.png", BackRes = "hunter_back.png",
                ClimbFile = "UC_Hunter_climb.png", ClimbRes = "hunter_climb.png",
                // Side profile like the wolf (crewmates stand sideways); frames 2..6 only vary the
                // silver glint on the bolt tip and the sheriff star.
                AnimFrames = 16, AnimFps = 10f, AnimPattern = "hunter_{0}.png",
                WalkFrames = 12, WalkPattern = "hunter_walk_{0}.png", BackWalkPattern = "hunter_back_walk_{0}.png",
                Target = AnimTarget.Front,
                LockFlip = false,                   // the profile mirrors with the walk direction
                FollowBody = true,
            },
        };

        // Every file we ever put into TheOtherHats - the download guard strips exactly these.
        private static readonly string[] OwnDiskFiles = Defs
            .SelectMany(d => new[] { d.MainFile, d.BackFile, d.ClimbFile })
            .Where(f => f != null).Distinct().ToArray();

        // Animated hats by HatData.name, filled in TryPatch (only hats that actually registered).
        private static readonly Dictionary<string, HatDef> AnimByName = new();
        // Product ids of our hats that lost a name collision in Register: the hat in the shop under
        // that name is somebody else's, so neither our animation nor a role-costume lock may touch it.
        private static readonly HashSet<string> SkippedIds = new();

        private static bool loggedAnimError;

        public static void TryPatch(Harmony harmony) {
            try {
                string dir = ResolveHatsDirectory();
                if (dir == null) {
                    UnknownsCollectionPlugin.Logger?.LogWarning(
                        "[Hats] could not resolve TOR's hats directory - custom hats skipped.");
                    return;
                }

                // Step 1: put every PNG TOR itself reads next to the repository hats.
                hatsDir = dir;
                UCAssetStore.FileArrived += OnAssetArrived;
                foreach (var def in Defs) {
                    def.DiskOk = ExtractIfNeeded(dir, ResourcePrefix + def.MainRes, def.MainFile);
                    def.BackOk = def.BackRes != null
                        && ExtractIfNeeded(dir, ResourcePrefix + def.BackRes, def.BackFile);
                    def.ClimbOk = def.ClimbRes != null
                        ? ExtractIfNeeded(dir, ResourcePrefix + def.ClimbRes, def.ClimbFile)
                        : def.ClimbFile != null && def.DiskOk;   // climb reuses the main file
                }

                // Step 2: register - but only hats whose main file actually made it to disk.
                // Registering a hat without its file would make TOR's CreateHatBehaviour throw on
                // every GetHatById (it treats that as "not downloaded yet") and keep its loader
                // loop alive forever.
                var pending = new List<CustomHat>();
                foreach (var def in Defs) {
                    if (!def.DiskOk) continue;

                    // A BackResource whose file is missing would be WORSE than none at all:
                    // CreateHatBehaviour forces Behind = true without checking the sprite, and
                    // PopulateFromViewData then renders the MainImage on the BackLayer - the whole
                    // hat would hide behind the player. Degrade to front-only instead.
                    bool back = def.BackRes != null && def.BackOk;
                    if (def.BackRes != null && !back) {
                        UnknownsCollectionPlugin.Logger?.LogWarning(
                            $"[Hats] {def.Name}: back sprite missing - falling back to front-only.");
                    }

                    var ch = new CustomHat {
                        Name = def.Name, Author = Author, Package = Package,
                        // Bounce feeds HatData.NoBounce (CreateHatBehaviour inverts it). The per-frame
                        // NoBounce read lives in the vanilla LateUpdate that TOR skips, so the real
                        // driver is SetBounceNode below - this flag just keeps any vanilla path that
                        // DOES run (uncached frames) from contradicting it.
                        Resource = def.MainFile, Adaptive = false, Bounce = def.FollowBody,
                        Behind = back || (def.BackRes == null && def.Behind),
                    };
                    if (back) ch.BackResource = def.BackFile;
                    if (def.ClimbOk) ch.ClimbResource = def.ClimbFile;
                    pending.Add(ch);

                    if (def.AnimFrames > 0) AnimByName[def.Name] = def;
                }

                if (pending.Count > 0 && !Register(pending)) return;
                // Register dropped our hats that collide by name; forget their animation as well.
                foreach (var name in AnimByName.Keys.Where(n => SkippedIds.Contains(HatIdOf(n))).ToList())
                    AnimByName.Remove(name);

                // Step 3 + 4: the two Harmony hooks. Patched manually (not via [HarmonyPatch]
                // attributes) so a missing target logs a clear line instead of blowing up PatchAll.
                PatchDownloadGuard(harmony);
                if (AnimByName.Count > 0) PatchAnimation(harmony);

                // Step 5: the role-costume hat locks (see the section at the bottom of this file).
                // Only armed when at least one lockable hat actually made it into the shop.
                if (pending.Any(h => h != null && IsRoleHat(HatIdOf(h.Name))))
                    UCFx.RegisterTick(TickHatLock);

                UnknownsCollectionPlugin.Logger?.LogInfo(
                    $"[Hats] registered {pending.Count} custom hat(s) in {dir}.");
            } catch (Exception ex) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Hats] setup failed: {ex}");
            }
        }

        // ---- Step 1: extraction -------------------------------------------------------------

        // CustomHatManager.HatsDirectory is `internal static` -> reflection. The fallback rebuilds
        // the exact same expression from the PUBLIC const CustomHatManager.ResourcesDirectory
        // ("TheOtherHats"), so a renamed/removed property can never make us write somewhere else.
        private static string ResolveHatsDirectory() {
            try {
                var prop = typeof(CustomHatManager).GetProperty(
                    "HatsDirectory", BindingFlags.NonPublic | BindingFlags.Static);
                if (prop?.GetValue(null) is string fromTor && !string.IsNullOrEmpty(fromTor)) return fromTor;
            } catch (Exception ex) {
                UnknownsCollectionPlugin.Logger?.LogWarning(
                    $"[Hats] HatsDirectory reflection failed ({ex.Message}) - using the computed path.");
            }
            try {
                string root = Path.GetDirectoryName(Application.dataPath);
                if (string.IsNullOrEmpty(root)) return null;
                return Path.Combine(root, CustomHatManager.ResourcesDirectory);
            } catch {
                return null;
            }
        }

        // Writes the embedded PNG into TheOtherHats. Only touches the disk when the file is missing
        // or its content differs, so a normal start does no I/O beyond one read, and a mod update
        // with new artwork still refreshes the file. Creates the directory if TOR has not yet
        // (HatsLoader does it only after the manifest download succeeds - which fails offline).
        private static bool ExtractIfNeeded(string dir, string resourceName, string fileName) {
            try {
                byte[] data = ReadResource(resourceName);
                if (data == null) {
                    // Outsourced (UCAssetStore) and not downloaded yet: a copy from an earlier start keeps the hat
                    // working; without one the hat sits out this session and is written when the file arrives.
                    bool have = File.Exists(Path.Combine(dir, fileName));
                    if (UCAssetStore.Owns(resourceName))
                        UnknownsCollectionPlugin.Logger?.LogInfo(have
                            ? $"[Hats] {fileName}: not downloaded yet, using the copy in {Path.GetFileName(dir)}."
                            : $"[Hats] {fileName}: not downloaded yet, the hat is available after the next start.");
                    else UnknownsCollectionPlugin.Logger?.LogWarning($"[Hats] embedded resource missing: {resourceName}");
                    return have;
                }
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, fileName);
                if (File.Exists(path)) {
                    var existing = File.ReadAllBytes(path);
                    if (existing.Length == data.Length && existing.SequenceEqual(data)) return true;
                }
                File.WriteAllBytes(path, data);
                UnknownsCollectionPlugin.Logger?.LogInfo($"[Hats] wrote {fileName}.");
                return true;
            } catch (Exception ex) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Hats] could not extract {fileName}: {ex.Message}");
                return false;
            }
        }

        // When a hat file TOR reads from disk arrives from the asset repository, write it to TheOtherHats so the next
        // start registers the hat (TOR only reads the disk once, at registration).
        private static void OnAssetArrived(string res) {
            if (res == null || !res.StartsWith(ResourcePrefix, StringComparison.Ordinal) || hatsDir == null) return;
            string file = res.Substring(ResourcePrefix.Length);
            foreach (var def in Defs) {
                if (def.MainRes == file) ExtractIfNeeded(hatsDir, res, def.MainFile);
                if (def.BackRes == file && def.BackFile != null) ExtractIfNeeded(hatsDir, res, def.BackFile);
                if (def.ClimbRes == file && def.ClimbFile != null) ExtractIfNeeded(hatsDir, res, def.ClimbFile);
            }
        }

        private static string hatsDir;

        /// <summary>TOR's hat folder, once TryPatch resolved it (UCOnlineHats puts its pictures there too).</summary>
        internal static string HatsDir => hatsDir ?? ResolveHatsDirectory();

        private static byte[] ReadResource(string logicalName) {
            // embedded or from the asset folder (UCAssetStore; null while not downloaded)
            using Stream stream = UCAssetStore.Open(logicalName);
            if (stream == null) return null;
            var data = new byte[stream.Length];
            int read = 0;
            while (read < data.Length) {
                int n = stream.Read(data, read, data.Length - read);
                if (n <= 0) break;
                read += n;
            }
            return read == data.Length ? data : null;
        }

        // ---- Step 2: registration -----------------------------------------------------------

        // Appends our records to the internal CustomHatManager.UnregisteredHats. Runs during our
        // plugin Load(), i.e. right after TOR's Load() (hard dependency) and therefore long before
        // HatsLoader's coroutine has finished downloading the manifest - our hats are in the list
        // from the very first moment, whatever the network does afterwards.
        private static bool Register(List<CustomHat> hats) {
            try {
                var field = typeof(CustomHatManager).GetField(
                    "UnregisteredHats", BindingFlags.NonPublic | BindingFlags.Static);
                if (field?.GetValue(null) is not List<CustomHat> list) {
                    UnknownsCollectionPlugin.Logger?.LogWarning(
                        "[Hats] CustomHatManager.UnregisteredHats not found - custom hats skipped.");
                    return false;
                }
                foreach (var hat in hats.ToList()) {
                    // A name collision with the official repository would silently drop our hat -
                    // and for a role costume that means the role loses its look. Worth a line in the
                    // log rather than a quiet `continue`.
                    if (list.Any(h => h?.Name == hat.Name)) {
                        UnknownsCollectionPlugin.Logger?.LogWarning(
                            $"[Hats] a hat named '{hat.Name}' is already registered - ours is skipped.");
                        SkippedIds.Add(HatIdOf(hat.Name));
                        hats.Remove(hat);
                        continue;
                    }
                    list.Add(hat);
                }
                return true;
            } catch (Exception ex) {
                UnknownsCollectionPlugin.Logger?.LogError($"[Hats] registration failed: {ex}");
                return false;
            }
        }

        // ---- Step 3: keep our files out of TOR's download queue ------------------------------

        private static void PatchDownloadGuard(Harmony harmony) {
            var target = AccessTools.Method(typeof(CustomHatManager), "GenerateDownloadList");
            if (target == null) {
                UnknownsCollectionPlugin.Logger?.LogWarning(
                    "[Hats] GenerateDownloadList not found - TOR may log 404s for our hat files.");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(UCHats), nameof(StripOwnFiles))));
        }

        // The returned list is the very object HatsLoader iterates over, so removing in place is
        // enough. Our files are already on disk - there is nothing to fetch, and the repository
        // does not host them.
        private static void StripOwnFiles(List<string> __result) {
            try {
                __result?.RemoveAll(f => OwnDiskFiles.Contains(f) || UCOnlineHats.DiskFiles.Contains(f));
            } catch (Exception ex) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Hats] download strip failed: {ex.Message}");
            }
        }

        // ---- Step 4: the frame animations ----------------------------------------------------

        private static void PatchAnimation(Harmony harmony) {
            var target = AccessTools.Method(typeof(HatParent), nameof(HatParent.LateUpdate));
            if (target == null) {
                UnknownsCollectionPlugin.Logger?.LogWarning(
                    "[Hats] HatParent.LateUpdate not found - animated hats stay on their first frame.");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(UCHats), nameof(LateUpdatePostfix))));
        }

        // ---- walk bounce for the full-body costumes (playtest 2026-07-31, 2nd attempt) --------
        //
        // A crewmate's walk cycle lives INSIDE its body sprite (AU swaps frames), and the head bobs a
        // few pixels doing so. Vanilla keeps the hat glued to the head with the SpriteAnimNodeSync
        // component on the HatParent: it positions the hat at an animation NODE each frame, NodeId 0
        // being the bobbing head node and NodeId 1 the static one. HatParent.LateUpdate re-asserts
        // `NodeId = Hat.NoBounce ? 1 : 0` per frame - and exactly that never runs for our hats,
        // because TOR's LateUpdatePrefix ends in `return false` for every cached custom hat
        // (HatParentPatches.cs). TOR itself still drives the component in its climb branch via
        // GetComponent<SpriteAnimNodeSync>(), which is also the proof that it exists and works on
        // custom hats.
        //
        // First attempt here was a hand-rolled offset from the body sprite's bounds. That fought the
        // real mechanism and mis-anchored itself as soon as a walk frame stood taller than the frame
        // it calibrated on (screenshots 2026-07-31: brim on the visor in one walk direction). Gone -
        // we now simply do for the idle pose what TOR already does for the climb pose: point the sync
        // node at the head (NodeId 0) and let the game's own animation data move the hat.
        private static void SetBounceNode(HatParent parentHat) {
            try {
                var sync = parentHat.SpriteSyncNode != null
                    ? parentHat.SpriteSyncNode
                    : parentHat.GetComponent<SpriteAnimNodeSync>();
                if (sync != null && sync.NodeId != 0) sync.NodeId = 0;

                // The sync component does NOT move the HatParent: its `Renderer` field points at the
                // FRONT layer and only that transform is snapped to the head node. A one-layer hat
                // never notices; on ours the back layer (coat back + quiver) stayed put while the
                // front bobbed - playtest screenshots 2026-07-31, "der Rucksack ragt beim Laufen
                // raus". So the back layer simply copies the front layer's local X/Y each frame
                // (keeping its own Z - that is the front/back sorting). One frame of lag against the
                // sync is possible depending on component order, invisible at walk-bob amplitudes.
                var front = parentHat.FrontLayer;
                var back = parentHat.BackLayer;
                if (front == null || back == null || !back.enabled) return;
                var f = front.transform.localPosition;
                var b = back.transform.localPosition;
                if (Mathf.Abs(b.x - f.x) > 0.0005f || Mathf.Abs(b.y - f.y) > 0.0005f)
                    back.transform.localPosition = new Vector3(f.x, f.y, b.z);
            } catch { }
        }

        // Runs AFTER TOR's LateUpdatePrefix, which returns false for cached custom hats. HarmonyX
        // still executes postfixes when a prefix skips the original, so this is the last writer of
        // the sprite in the frame and cannot be overwritten by TOR's flip handling.
        // hat.name crosses into Il2Cpp and allocates a new managed string on every read; this postfix
        // runs for every hat every frame. HatData objects live for the session, so their name is cached
        // by object pointer.
        private static readonly Dictionary<IntPtr, string> hatNameCache = new Dictionary<IntPtr, string>();
        private static string HatNameOf(HatData hat) {
            IntPtr key = hat.Pointer;
            if (!hatNameCache.TryGetValue(key, out var name)) {
                if (hatNameCache.Count > 4096) hatNameCache.Clear();
                name = hat.name;
                hatNameCache[key] = name;
            }
            return name;
        }

        private static void LateUpdatePostfix(HatParent __instance) {
            try {
                if (__instance == null) return;
                var hat = __instance.Hat;
                if (hat == null) return;
                string hatName = HatNameOf(hat);
                if (!AnimByName.TryGetValue(hatName, out var def)) return;
                def.Seen = true;

                if (def.FollowBody) SetBounceNode(__instance);

                var renderer = def.Target == AnimTarget.Front ? __instance.FrontLayer : __instance.BackLayer;
                if (renderer.Gone() || !renderer.IsDrawn()) return;

                // Ladder/climb pose of BackLayer-hats: SetClimbAnim disables the BackLayer, so a
                // disabled renderer already returned above. A null sprite covers hats without a
                // climb resource (nothing to animate over).
                if (!renderer.HasSprite()) return;

                // Pose guard 1 (reflection-free): a hat whose BackImage is registered has BOTH
                // layers enabled in the idle pose; SetClimbAnim/SetFloorAnim switch the BackLayer
                // off. Skipping here also keeps corpses on the static FloorImage (= MainImage).
                if (def.BackOk && (__instance.BackLayer.Gone() || !__instance.BackLayer.IsDrawn())) return;

                // Pose guard 2 (exact): never write over the climb sprite. SetClimbAnim fires only
                // on pose CHANGES - overwrite it once and the pose is gone until SetIdleAnim.
                if (TryGetViewData(hatName, out var view) && view != null &&
                    (renderer.Shows(view.ClimbImage) || renderer.Shows(view.LeftClimbImage))) return;

                // Never mirror pure-text hats. Cosmetics follow the player's facing, which turned
                // the billboard into unreadable mirror writing whenever the player walked left.
                if (def.LockFlip && renderer.flipX) renderer.flipX = false;

                var strip = GetFrames(def);
                if (strip == null) return;

                // Walk loop: follows the crewmate's own run cycle sprite by sprite.
                int runIndex = def.Walk != null ? RunFrameOf(__instance, def.WalkFrames) : -1;
                var frame = runIndex >= 0
                    ? def.Walk[runIndex]
                    : strip[Mathf.FloorToInt(Time.time * def.AnimFps) % strip.Length];
                if (frame.Exists() && !renderer.Shows(frame)) renderer.sprite = frame;
                if (def.BackWalk != null && def.Target == AnimTarget.Front && __instance.BackLayer != null) {
                    var back = __instance.BackLayer;
                    // captured before UC ever writes this layer, walking or not (audit 21.10.: taken on the
                    // first stand-still it could be a walk frame UC had put there, frozen as "idle" for good)
                    if (def.BackIdle == null) def.BackIdle = back.sprite;
                    var want = runIndex >= 0 ? def.BackWalk[runIndex] : def.BackIdle;
                    if (want.Exists() && !back.Shows(want)) back.sprite = want;
                }
            } catch (Exception ex) {
                if (loggedAnimError) return;
                loggedAnimError = true;
                UnknownsCollectionPlugin.Logger?.LogError($"[Hats] hat animation failed (logged once): {ex}");
            }
        }

        // One-time reflection read of TOR's internal ViewDataCache (Dictionary<string, HatViewData>,
        // readonly - the reference never changes, so caching the dictionary object is safe).
        // Deliberately NOT CosmeticsCache.GetHat: TOR has a prefix on it that logs on every call,
        // which would flood the log once per frame. If the reflection breaks with a TOR update,
        // pose guard 1 still protects every hat that has a back layer.
        private static Dictionary<string, HatViewData> viewCache;
        private static bool viewCacheTried;

        private static bool TryGetViewData(string name, out HatViewData view) {
            view = null;
            if (!viewCacheTried) {
                viewCacheTried = true;
                try {
                    var field = typeof(CustomHatManager).GetField(
                        "ViewDataCache", BindingFlags.NonPublic | BindingFlags.Static);
                    viewCache = field?.GetValue(null) as Dictionary<string, HatViewData>;
                } catch (Exception ex) {
                    UnknownsCollectionPlugin.Logger?.LogWarning(
                        $"[Hats] ViewDataCache reflection failed ({ex.Message}).");
                }
                if (viewCache == null) {
                    UnknownsCollectionPlugin.Logger?.LogWarning(
                        "[Hats] ViewDataCache unreachable - climb-pose guard runs on layer states only.");
                }
            }
            return viewCache != null && viewCache.TryGetValue(name, out view);
        }

        private static readonly Dictionary<int, (PlayerControl pc, float recheck)> hatOwners = new();

        // -1 = not running (or no player behind this hat: shop preview, lobby dummy).
        private static int RunFrameOf(HatParent hat, int frames) {
            try {
                int id = hat.GetInstanceID();
                if (!hatOwners.TryGetValue(id, out var e) || (e.pc == null && Time.time >= e.recheck)) {
                    if (hatOwners.Count > 256) hatOwners.Clear();
                    e = (hat.GetComponentInParent<PlayerControl>(), Time.time + 2f);
                    hatOwners[id] = e;
                }
                var anims = e.pc != null && e.pc.MyPhysics != null ? e.pc.MyPhysics.Animations : null;
                if (anims == null || !anims.IsPlayingRunAnimation()) return -1;
                var animator = anims.Animator != null ? anims.Animator.m_animator : null;
                if (animator == null) return -1;
                float t = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
                return Mathf.Clamp(Mathf.FloorToInt((t - Mathf.Floor(t)) * frames), 0, frames - 1);
            } catch { return -1; }
        }

        private static Sprite[] LoadStrip(HatDef def, string pattern, int count) {
            if (pattern == null || count <= 0) return null;
            var built = new Sprite[count];
            for (int i = 0; i < count; i++) {
                built[i] = LoadHatSprite(ResourcePrefix + string.Format(pattern, i + 1));
                if (built[i] == null) {
                    UnknownsCollectionPlugin.Logger?.LogWarning($"[Hats] {def.Name}: frame {string.Format(pattern, i + 1)} missing - that loop is off.");
                    return null;
                }
            }
            return built;
        }

        // Lazily built on the first rendered frame (Unity is definitely up by then). All frames or
        // none: a half-loaded strip would blink with holes, so we fall back to the static frame 1
        // that TOR already loaded from disk.
        private static Sprite[] GetFrames(HatDef def) {
            if (def.FramesTried) return def.Frames;
            // frames outsourced and still downloading (UCAssetStore): static frame 1 for now, try again later
            if (UCAssetStore.Waiting(ResourcePrefix + string.Format(def.AnimPattern, 1))
                || (def.WalkPattern != null && UCAssetStore.Waiting(ResourcePrefix + string.Format(def.WalkPattern, 1)))) return null;
            def.FramesTried = true;
            var built = new Sprite[def.AnimFrames];
            for (int i = 0; i < built.Length; i++) {
                built[i] = LoadHatSprite(ResourcePrefix + string.Format(def.AnimPattern, i + 1));
                if (built[i] != null) continue;
                UnknownsCollectionPlugin.Logger?.LogWarning(
                    $"[Hats] {def.Name}: anim frame {i + 1} missing - hat stays static.");
                return null;
            }
            def.Frames = built;
            def.Walk = LoadStrip(def, def.WalkPattern, def.WalkFrames);
            def.BackWalk = def.Walk != null ? LoadStrip(def, def.BackWalkPattern, def.WalkFrames) : null;
            return built;
        }

        // Same calibration TOR's private CreateHatSprite uses (CustomHatManager.cs): pivot
        // (0.53, 0.575) and pixelsPerUnit = texture.width * 0.375f. Computed from the texture, not
        // hardcoded, so a re-exported asset at a different resolution still lines up with frame 1.
        private static Sprite LoadHatSprite(string logicalName) {
            try {
                byte[] data = ReadResource(logicalName);
                if (data == null) return null;
                var texture = new Texture2D(2, 2, TextureFormat.ARGB32, true);
                if (!ImageConversion.LoadImage(texture, data, false)) return null;
                // MEMORY (2026-08-29): same diet UTS puts TOR's hat pack on (HatTextureDiet.cs).
                // DXT5 is a quarter of ARGB32 and invisible at the size a hat is drawn; dropping the
                // CPU copy halves what is left - nothing here ever reads a pixel back. Mipmaps stay,
                // they are what keeps a hat drawn far below native size from shimmering. A Compress
                // that refuses (odd sizes) leaves the texture as it was rather than losing the hat.
                try { texture.Compress(true); } catch { }
                texture.Apply(false, true);
                var sprite = Sprite.Create(texture,
                    new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.53f, 0.575f),
                    texture.width * 0.375f);
                if (sprite == null) return null;
                texture.hideFlags |= HideFlags.HideAndDontSave | HideFlags.DontUnloadUnusedAsset;
                sprite.hideFlags |= HideFlags.HideAndDontSave | HideFlags.DontUnloadUnusedAsset;
                return sprite;
            } catch (Exception ex) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Hats] sprite load failed ({logicalName}): {ex.Message}");
                return null;
            }
        }

        // ---- Step 5: the role-costume hat locks ------
        //
        // A hat that a ROLE wears as its costume must not be wearable as an ordinary cosmetic while
        // that role can still turn up in a round:
        //   Werewolf hat        - the beast's transformation look (WerewolfFx.ApplyWolfLook). A
        //                         crewmate walking around as the beast would fake (or mask) one.
        //   Monster Hunter hat  - the promoted sheriff's costume (HunterFx.ApplyHunterLook). A
        //                         crewmate in the hunter's coat would fake the very promotion the
        //                         whole crew is watching for - and the guess protection that hangs
        //                         off "everyone can see who the Hunter is" would protect a liar.
        // Three layers, from soft to hard:
        //
        //   1. The wardrobe chip is greyed out and its button disabled (HatsTab.OnEnable postfix -
        //      it must be a postfix because TOR's own OnEnablePrefix returns false and rebuilds the
        //      whole tab itself, HatsTabPatches.cs:21; the chips only exist after it ran).
        //   2. ClickEquip is blocked as a backstop (controller flow selects with A and equips with
        //      a separate button, so a disabled chip alone does not cover every input path).
        //   3. TickHatLock runs on the shared UCFx tick (HudManager.Update - main menu wardrobes
        //      have no HUD, but there LocalPlayer is null and only the saved value matters, which
        //      layer 1+2 already protect): if the SAVED hat is a locked one, it is swapped back to
        //      the hat the player wore BEFORE - remembered in the plugin config every time we see an
        //      unlocked hat, so it survives restarts - and announced via RpcSetHat so the lobby sees
        //      the swap immediately.
        //
        // The role options are read live: the host's own values are always current, a client's are
        // whatever the lobby last synced - exactly the scope in which the hat matters. Deliberately
        // NOT gated on TeslaVersionHandshake: a wardrobe in the main menu has no lobby to ask.

        private const string NoHatId = "hat_NoHat";   // vanilla "empty" hat, verified in the 4.7.0 metadata
        private static float lastHatFixTime;          // throttle: never spam RpcSetHat if a swap cannot stick
        private static bool toldAboutLock;            // the swap is explained once per session

        // One entry per hat that a role can put on somebody. Evaluated live; a throwing option read
        // must never lock a hat by accident, so every probe fails to "not locked".
        private static readonly (string Id, Func<bool> Locked)[] HatLocks = {
            (WerewolfHatId, WerewolfHatLocked),
            (HunterHatId, HunterHatLocked),
        };

        // A Werewolf who is in play (Role Control, Chaos) always locks it. Otherwise the spawn rate,
        // and inside a lobby also its minimum player count (audit 04.10.: a 5-player lobby with the
        // Werewolf at 10 % and minimum 6 locked both role hats for a role that could never roll).
        // Outside a lobby (main menu wardrobe) there is no player count to ask: stays locked.
        private static bool WerewolfHatLocked() {
            try {
                if (Werewolf.active && Werewolf.werewolf != null) return true;
                if (Werewolf.SpawnRate == null || Werewolf.SpawnRate.getSelection() <= 0) return false;
                if (AmongUsClient.Instance == null || AmongUsClient.Instance.GameState == InnerNet.InnerNetClient.GameStates.NotJoined) return true;
                int players = 0;
                foreach (var p in PlayerControl.AllPlayerControls)
                    if (p != null && p.Data != null && !p.Data.Disconnected) players++;
                return players >= (Werewolf.SpawnMinPlayers?.getFloat() ?? 6f);
            }
            catch { return false; }
        }

        // "A Hunter can happen in this lobby": a Werewolf to hunt, the Hunter event switched on, a
        // Sheriff to promote - and the costume itself switched on (option 1508). With the costume off
        // the hat is nobody's uniform, so it stays an ordinary cosmetic everyone may wear.
        private static bool HunterHatLocked() {
            try {
                return WerewolfHatLocked()
                    && Hunter.Enabled != null && Hunter.Enabled.getBool()
                    && Hunter.HatCostume != null && Hunter.HatCostume.getBool()
                    && TheOtherRoles.CustomOptionHolder.sheriffSpawnRate != null
                    && TheOtherRoles.CustomOptionHolder.sheriffSpawnRate.getSelection() > 0;
            } catch { return false; }
        }

        private static bool IsHatLocked(string productId) {
            if (string.IsNullOrEmpty(productId) || SkippedIds.Contains(productId)) return false;
            foreach (var lock_ in HatLocks)
                if (productId == lock_.Id && lock_.Locked()) return true;
            return false;
        }

        // A role hat is never a valid fallback - not even a currently unlocked one, because the very
        // next option change would need another swap.
        private static bool IsRoleHat(string productId) {
            if (string.IsNullOrEmpty(productId) || SkippedIds.Contains(productId)) return false;
            foreach (var lock_ in HatLocks) if (productId == lock_.Id) return true;
            return false;
        }

        private static string PreviousHat() {
            var entry = UnknownsCollectionPlugin.PreviousHatBeforeLock;
            string prev = entry != null ? entry.Value : null;
            return string.IsNullOrEmpty(prev) || IsRoleHat(prev) ? NoHatId : prev;
        }

        private static void RememberHat(string hatId) {
            try {
                var entry = UnknownsCollectionPlugin.PreviousHatBeforeLock;
                if (entry == null || string.IsNullOrEmpty(hatId) || IsRoleHat(hatId)) return;
                if (entry.Value != hatId) entry.Value = hatId;   // ConfigEntry setters persist to disk
            } catch { }
        }

        private static float nextHatLockTick;
        private static void TickHatLock() {
            try {
                // customization.Hat allocates a string per read; four checks a second are plenty for a
                // lock that already waits a second between fixes.
                if (Time.time < nextHatLockTick) return;
                nextHatLockTick = Time.time + 0.25f;
                var customization = DataManager.Player?.Customization;
                if (customization == null) return;
                string saved = customization.Hat;
                if (string.IsNullOrEmpty(saved)) return;
                if (!IsHatLocked(saved)) { RememberHat(saved); return; }
                if (Time.time - lastHatFixTime < 1f) return;
                lastHatFixTime = Time.time;

                string prev = PreviousHat();
                customization.Hat = prev;
                var lp = UCFast.Me;
                if (lp.Exists()) lp.RpcSetHat(prev);
                UnknownsCollectionPlugin.Logger?.LogInfo(
                    $"[Hats] '{saved}' is a role costume in this lobby - swapped back to '{prev}'.");
                // Say it once per session (audit 04.10.: the hat just changed back without a word).
                if (!toldAboutLock && HudManager.InstanceExists && UCFast.Hud.Chat.Exists() && lp.Exists()) {
                    toldAboutLock = true;
                    try { UCFast.Hud.Chat.AddChat(lp, UCLocalization.Tr("uc.ui.hats.role_costume")); } catch { }
                }
            } catch (Exception ex) {
                UnknownsCollectionPlugin.Logger?.LogWarning($"[Hats] hat lock tick failed: {ex.Message}");
            }
        }

        // Which hat a wardrobe chip stands for. TOR REBUILDS the whole tab in its own OnEnable prefix
        // and stamps the HatData onto ColorChip.Tag there (HatsTabPatches.cs:138) - that is the only
        // field it fills. The first version of this lock read chip.Inner.Hat instead, which AU never
        // populates on a TOR-built chip: the loop found nothing, no chip was ever greyed out and the
        // Werewolf hat was silently wearable too (playtest 2026-07-31). Tag first, Inner.Hat only as
        // a fallback for a future TOR that stops setting it.
        private static HatData ChipHat(ColorChip chip) {
            if (chip == null) return null;
            try {
                var tagged = chip.Tag;
                if (tagged != null) {
                    var hat = tagged.TryCast<HatData>();
                    if (hat != null) return hat;
                }
            } catch { }
            try { return chip.Inner != null ? chip.Inner.Hat : null; } catch { return null; }
        }

        private static bool loggedTabLock;

        // Layer 1: grey the chip out. SetUnavailable is the vanilla "locked cosmetic" treatment;
        // disabling the PassiveButton kills the hover/click listeners TOR wired up in its own
        // OnEnable prefix (HatsTabPatches.cs:100-109).
        [HarmonyPatch(typeof(HatsTab), nameof(HatsTab.OnEnable))]
        private static class HatsTabLockPatch {
            public static void Postfix(HatsTab __instance) {
                try {
                    if (__instance == null || __instance.ColorChips == null) return;
                    int chips = 0, identified = 0, locked = 0;
                    foreach (ColorChip chip in __instance.ColorChips) {
                        chips++;
                        var hat = ChipHat(chip);
                        if (hat == null) continue;
                        identified++;
                        if (!IsHatLocked(hat.ProductId)) continue;
                        locked++;
                        try { chip.SetUnavailable(); } catch { }
                        try { if (chip.Button != null) chip.Button.enabled = false; } catch { }
                    }
                    // Once per session: the silent failure above cost a playtest, so the next one is
                    // diagnosable straight from the log.
                    if (!loggedTabLock) {
                        loggedTabLock = true;
                        UnknownsCollectionPlugin.Logger?.LogInfo(
                            $"[Hats] wardrobe: {chips} chip(s), {identified} identified, {locked} locked " +
                            $"(werewolf={WerewolfHatLocked()}, hunter={HunterHatLocked()}).");
                    }
                } catch (Exception ex) {
                    UnknownsCollectionPlugin.Logger?.LogWarning($"[Hats] hat lock (tab) failed: {ex.Message}");
                }
            }
        }

        // Layer 2: the equip itself. currentHat is what SelectHat last previewed - exactly what
        // ClickEquip would write into the save and the RpcSetHat.
        [HarmonyPatch(typeof(HatsTab), nameof(HatsTab.ClickEquip))]
        private static class HatsTabEquipPatch {
            public static bool Prefix(HatsTab __instance) {
                try {
                    if (__instance == null) return true;
                    var hat = __instance.currentHat;
                    if (hat != null && IsHatLocked(hat.ProductId)) return false;
                } catch { }
                return true;
            }
        }
    }
}
