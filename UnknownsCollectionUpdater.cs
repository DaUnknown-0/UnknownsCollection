// Unknown's Collection - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Based on The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.

/*
 * The updater of this mod. Check, download, installation and the button in the main menu are in ModUpdater.cs, the file all
 * mods share. The names in here are looked up by reflection (see there) and stay as they are.
 */

using System;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace UnknownsCollection {
    public class UnknownsCollectionUpdater : MonoBehaviour {
        public const string RepositoryOwner = "DaUnknown-0";
        public const string RepositoryName = "UnknownsCollection";
        public const string PluginAssetName = "UnknownsCollection.dll";

        public static UnknownsCollectionUpdater Instance { get; private set; }

        public UnknownsCollectionUpdater(IntPtr ptr) : base(ptr) { }

        private UpdaterCore core;

        public void Awake() {
            if (Instance) Destroy(Instance);
            Instance = this;
            core = new UpdaterCore(this, new UpdaterSetup {
                Repo = RepositoryName, Dll = PluginAssetName, Name = UnknownsCollectionPlugin.PluginName, Running = UnknownsCollectionPlugin.Version, Log = UnknownsCollectionPlugin.Logger,
                Color = new Color(0.12f, 0.72f, 1f), ButtonHeight = 0.48f, AnnouncementNumber = 6974, AnnouncementDelay = 0f, Translate = Translate
            });
        }

        public void Start() => core.Start();

        public void Update() {
            try { UCAssetStore.Tick(); } catch (Exception e) { UnknownsCollectionPlugin.Logger?.LogWarning($"[UC] asset tick: {e.Message}"); }
        }

        // ---- the contract with the Mod Manager (reflection, also from older versions of Forgotten Fixes) ----
        [HideFromIl2Cpp] public bool HasUpdate() => core.HasUpdate;
        [HideFromIl2Cpp] public void TriggerUpdateFromManager() => core.InstallUpdate();
        [HideFromIl2Cpp] public int GetUpdateState() => core.State;
        [HideFromIl2Cpp] public float GetUpdateProgress() => core.Progress;
        [HideFromIl2Cpp] public bool GetCheckCompleted() => core.CheckCompleted;
        [HideFromIl2Cpp] public void TriggerCheckFromManager() => core.Check();
        [HideFromIl2Cpp] public string GetReleaseNotes() => core.ReleaseNotes;
        [HideFromIl2Cpp] public bool HasChannelRelease(bool stable) => core.HasChannelRelease(stable);
        [HideFromIl2Cpp] public void TriggerChannelSwitch(bool stable) => core.InstallChannel(stable);
        [HideFromIl2Cpp] public bool ReleasesLoaded() => core.ReleasesLoaded;

        [HideFromIl2Cpp]
        private static string Translate(UpdaterText what, object[] args) => UCLocalization.Tr("uc.updater." + what switch {
            UpdaterText.Updating => "updating",
            UpdaterText.Downloading => "downloading",
            UpdaterText.Copying => "copying",
            UpdaterText.Done => "success",
            UpdaterText.Failed => "failed",
            UpdaterText.Button => "button_update",
            UpdaterText.Announcement => "announcement",
            UpdaterText.ShortTitle => "announcement_shorttitle",
            _ => "announcement_title"
        }, args);
    }
}
