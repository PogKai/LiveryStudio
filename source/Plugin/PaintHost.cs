using System;
using System.IO;
using KSP.UI.Screens;
using UnityEngine;

namespace LiveryStudio
{
    // Lets any part hold a craft's paint, and moves paint out of 1.0.1-style paint parts (design-notes "Paint on the root part").
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class PaintHost : MonoBehaviour
    {
        static readonly string ModuleName = typeof(ModuleLiveryMaster).Name;
        int migrateFrame = -1;

        void Awake()
        {
            DontDestroyOnLoad(gameObject);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnScene); GameEvents.onGameSceneLoadRequested.Add(OnSceneRequested);
            GameEvents.onProtoVesselLoad.Add(OnProtoVesselLoad);
            GameEvents.onEditorLoad.Add(OnEditorLoad); GameEvents.onEditorShipModified.Add(OnShipModified);
            GameEvents.onVesselLoaded.Add(OnVesselLoaded);
        }

        void OnDestroy()
        {
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnScene); GameEvents.onGameSceneLoadRequested.Remove(OnSceneRequested);
            GameEvents.onProtoVesselLoad.Remove(OnProtoVesselLoad);
            GameEvents.onEditorLoad.Remove(OnEditorLoad); GameEvents.onEditorShipModified.Remove(OnShipModified);
            GameEvents.onVesselLoaded.Remove(OnVesselLoaded);
        }

        // Parts without paint shed the module as soon as their vessel is loaded, so each part's modules match its saved ones. Luna Multiplayer reports a vessel whose counts differ.
        void OnVesselLoaded(Vessel vessel)
        {
            if (vessel == null || vessel.parts == null) return;
            foreach (var p in vessel.parts)
            {
                var master = p == null || p.Modules == null ? null : p.Modules.GetModule<ModuleLiveryMaster>();
                if (master != null) master.DropIfEmpty();
            }
        }

        void OnScene(GameScenes scene) { ModuleLiveryMaster.Leaving = false; if (scene != GameScenes.LOADING && scene != GameScenes.LOADINGBUFFER) Inject(); }

        // Adds the paint module to every part definition, so a craft's paint module loads on whichever part is its root.
        static void Inject()
        {
            if (PartLoader.LoadedPartsList == null) return;
            int added = 0;
            foreach (var info in PartLoader.LoadedPartsList)
            {
                var prefab = info == null ? null : info.partPrefab;
                if (prefab == null || prefab.Modules == null || prefab.Modules.Contains(ModuleName)) continue;
                if (prefab.AddModule(ModuleName, true) != null) added++;
            }
            if (added > 0) Debug.Log("[LiveryStudio] paint storage added to " + added + " part definitions");
        }

        // A craft launched straight from a file (the launch site dialog) flies a converted copy.
        void OnSceneRequested(GameScenes scene)
        {
            PaintKit.ForgetIslands(); ModuleLiveryMaster.Leaving = true;
            if (scene != GameScenes.FLIGHT) return;
            try
            {
                if (FlightDriver.StartupBehaviour == FlightDriver.StartupBehaviours.NEW_FROM_CRAFT_NODE && ShipConstruction.ShipConfig != null) LiveryMerge.Migrate(ShipConstruction.ShipConfig);
                if (FlightDriver.StartupBehaviour != FlightDriver.StartupBehaviours.NEW_FROM_FILE || !File.Exists(FlightDriver.newShipToLoadPath)) return;
                // only a craft that names the old paint part needs converting
                if (File.ReadAllText(FlightDriver.newShipToLoadPath).IndexOf(LiveryMerge.LegacyPartName + "_", StringComparison.Ordinal) < 0) return;
                var craft = ConfigNode.Load(FlightDriver.newShipToLoadPath); if (craft == null || LiveryMerge.Migrate(craft) == 0) return;
                string path = Path.Combine(Folder, "moved-paint-launch.craft"); craft.Save(path); FlightDriver.newShipToLoadPath = path;
                Debug.Log("[LiveryStudio] launching a copy with the paint on the root part");
            }
            catch (Exception x) { Debug.LogError("[LiveryStudio] could not move the launched craft's paint: " + x); }
        }

        static string Folder { get { string folder = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/LiveryStudio/PluginData"); Directory.CreateDirectory(folder); return folder; } }

        void OnProtoVesselLoad(GameEvents.FromToAction<ProtoVessel, ConfigNode> e)
        {
            if (e.to == null) return;
            try { int moved = LiveryMerge.MigrateVessel(e.to); if (moved > 0) Debug.Log("[LiveryStudio] moved paint onto the root part of " + e.to.GetValue("name")); }
            catch (Exception x) { Debug.LogError("[LiveryStudio] could not move a vessel's paint: " + x); }
        }

        void OnEditorLoad(ShipConstruct ship, CraftBrowserDialog.LoadType type) { migrateFrame = Time.frameCount + 2; }
        void OnShipModified(ShipConstruct ship) { if (migrateFrame < 0) migrateFrame = Time.frameCount + 2; }

        // An editor craft with a paint part is rebuilt without it, the way Apply reloads a craft.
        void Update()
        {
            if (migrateFrame < 0 || Time.frameCount < migrateFrame) return;
            if (!HighLogic.LoadedSceneIsEditor || EditorLogic.fetch == null) { migrateFrame = -1; return; }
            var ship = EditorLogic.fetch.ship;
            if (ship == null || EditorLogic.SelectedPart != null || BusyJob.Active || (Paint3D.Instance != null && Paint3D.Instance.Visible)) return;
            migrateFrame = -1;
            if (!ship.parts.Exists(p => p != null && p.partInfo != null && p.partInfo.name == LiveryMerge.LegacyPartName)) return;
            try
            {
                var craft = ship.SaveShip(); if (LiveryMerge.Migrate(craft) == 0) return;
                string path = Path.Combine(Folder, "moved-paint.craft"); craft.Save(path); EditorLogic.LoadShipFromFile(path);
                ScreenMessages.PostScreenMessage("Livery Studio moved this craft's paint onto its root part. Save the craft to keep the change.", 6f, ScreenMessageStyle.UPPER_CENTER);
            }
            catch (Exception x) { Debug.LogError("[LiveryStudio] could not move the craft's paint: " + x); }
        }
    }
}
