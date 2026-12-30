using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BalanceAndVarietyRework
{
    // ========================================================================
    // SAH-46 Chicane bay pylon symmetry system.
    // This system uses event-driven scene sweeps and SpawnWeapons notifications.
    // Path resolution is case-insensitive and tries known pylon name variants.
    // ========================================================================
    internal static class ChicaneBayPylonSymmetrySystem
    {
        private const string AttackHeloRoot = "AttackHelo1";
        private static readonly Vector3 DesiredPylonLocalPosition = new Vector3(0f, -0.35f, -0.1f);

        private static readonly string[] PylonPathCandidates =
        {
            "weaponBay_R/weaponDoorHinge_Ra/weaponDoorHinge_Rb/pylon_bay_R",
            "weaponbay_R/weaponDoorHinge_Ra/weaponDoorHinge_Rb/pylon_bay_R",
            "weaponBay_R/weaponDoorHinge_Ra/weaponDoorHinge_Rb/pyon_bay_R",
            "weaponbay_R/weaponDoorHinge_Ra/weaponDoorHinge_Rb/pyon_bay_R"
        };

        private static bool initialized;
        private static bool sweepSucceeded;
        private static readonly HashSet<string> diagnosticLogKeys = new HashSet<string>();

        public static void Initialize(Plugin owner)
        {
            if (initialized)
                return;

            if (owner == null)
            {
                Log.Error("ChicaneBayPylonSymmetrySystem.Initialize was called with a null plugin instance.");
                return;
            }

            if (!RuntimeSettings.Captured)
            {
                Log.Error("ChicaneBayPylonSymmetrySystem.Initialize was called before RuntimeSettings.Capture. Chicane bay pylon symmetry will not run.");
                return;
            }

            initialized = true;

            if (!RuntimeSettings.EnableChicaneBayPylonSymmetryFix)
            {
                Log.Info("Chicane bay pylon symmetry system is disabled.");
                return;
            }

            SceneManager.sceneLoaded += OnSceneLoaded;

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid())
                ApplyAll($"Active scene '{activeScene.name}' at initialization");

            Log.Info("Chicane bay pylon symmetry system initialized using startup-cached config values. Application is event-driven and does not poll.");
        }

        public static void Shutdown()
        {
            if (!initialized)
                return;

            SceneManager.sceneLoaded -= OnSceneLoaded;
            initialized = false;
        }

        public static void NotifyWeaponManagerSpawned(WeaponManager weaponManager)
        {
            if (!initialized)
            {
                MissingMemberLog.ErrorOnce(
                    "ChicaneBayPylon.SystemNotInitialized",
                    "[Chicane Symmetry] NotifyWeaponManagerSpawned was called before ChicaneBayPylonSymmetrySystem.Initialize.");
                return;
            }

            if (!RuntimeSettings.EnableChicaneBayPylonSymmetryFix)
                return;

            try
            {
                bool aircraftMatched;
                bool pylonFound;
                bool pylonAdjusted;

                if (TryApply(weaponManager, out aircraftMatched, out pylonFound, out pylonAdjusted) && pylonFound)
                    sweepSucceeded = true;
            }
            catch (Exception ex)
            {
                Log.Exception("Chicane bay pylon symmetry spawn notification", ex);
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!initialized || !scene.IsValid() || !RuntimeSettings.EnableChicaneBayPylonSymmetryFix)
                return;

            if (scene.name == "MainMenu" || !sweepSucceeded)
                ApplyAll($"Scene '{scene.name}' loaded");
        }

        private static void ApplyAll(string reason)
        {
            if (!initialized || !RuntimeSettings.EnableChicaneBayPylonSymmetryFix)
                return;

            try
            {
                int weaponManagersScanned = 0;
                int matchedAircraft = 0;
                int pylonsFound = 0;
                int pylonsAdjusted = 0;

                foreach (WeaponManager weaponManager in Resources.FindObjectsOfTypeAll<WeaponManager>())
                {
                    if (weaponManager == null || weaponManager.transform == null)
                        continue;

                    weaponManagersScanned++;

                    bool aircraftMatched;
                    bool pylonFound;
                    bool pylonAdjusted;

                    if (!TryApply(weaponManager, out aircraftMatched, out pylonFound, out pylonAdjusted))
                        continue;

                    if (aircraftMatched)
                        matchedAircraft++;

                    if (pylonFound)
                        pylonsFound++;

                    if (pylonAdjusted)
                        pylonsAdjusted++;
                }

                if (weaponManagersScanned == 0)
                {
                    MissingMemberLog.WarnOnce(
                        "ChicaneBayPylon.NoWeaponManagersWaiting",
                        $"[Chicane Symmetry] No WeaponManager instances were found during pylon symmetry sweep. Reason='{reason}'. Will retry on a later scene load.");
                    return;
                }

                if (matchedAircraft == 0)
                {
                    MissingMemberLog.WarnOnce(
                        "ChicaneBayPylon.AttackHeloWaiting",
                        $"[Chicane Symmetry] No {AttackHeloRoot} WeaponManager was found during pylon symmetry sweep. Reason='{reason}'. Will retry on a later scene load.");
                    return;
                }

                if (pylonsFound > 0)
                {
                    sweepSucceeded = true;

                    string logKey = $"ChicaneBayPylon.Sweep|{reason}";
                    if (diagnosticLogKeys.Add(logKey))
                    {
                        Log.Info(
                            $"[Chicane Symmetry] Completed pylon symmetry sweep. " +
                            $"WeaponManagers scanned={weaponManagersScanned}, matched aircraft={matchedAircraft}, " +
                            $"pylon(s) found={pylonsFound}, adjusted={pylonsAdjusted}. Reason='{reason}'.");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Exception($"Chicane bay pylon symmetry ({reason})", ex);
            }
        }

        private static bool TryApply(WeaponManager weaponManager, out bool aircraftMatched, out bool pylonFound, out bool pylonAdjusted)
        {
            aircraftMatched = false;
            pylonFound = false;
            pylonAdjusted = false;

            if (weaponManager == null || weaponManager.transform == null)
                return false;

            Transform root = weaponManager.transform.root != null ? weaponManager.transform.root : weaponManager.transform;
            string rootName = ObjectNameUtility.GetCleanRootName(root.gameObject);

            if (string.IsNullOrEmpty(rootName) || rootName.IndexOf(AttackHeloRoot, StringComparison.OrdinalIgnoreCase) < 0)
                return false;

            aircraftMatched = true;

            Transform pylon = FindPylon(root);
            if (pylon == null)
            {
                MissingMemberLog.ErrorOnce(
                    $"ChicaneBayPylon.PathMissing|{rootName}",
                    $"[Chicane Symmetry] '{rootName}' is missing pylon path. Tried: {string.Join(" | ", PylonPathCandidates)}.");
                return true;
            }

            pylonFound = true;

            if (pylon.localPosition != DesiredPylonLocalPosition)
            {
                pylon.localPosition = DesiredPylonLocalPosition;
                pylonAdjusted = true;

                string logKey = $"ChicaneBayPylon.Centered|{rootName}";
                if (diagnosticLogKeys.Add(logKey))
                    Log.Info($"[Chicane Symmetry] Centered '{ObjectNameUtility.GetHierarchyPath(pylon.gameObject)}' on '{rootName}'.");
            }

            return true;
        }

        private static Transform FindPylon(Transform root)
        {
            foreach (string candidatePath in PylonPathCandidates)
            {
                Transform result = FindChildPathCaseInsensitive(root, candidatePath);
                if (result != null)
                    return result;
            }

            return null;
        }

        private static Transform FindChildPathCaseInsensitive(Transform root, string path)
        {
            if (root == null)
                return null;

            Transform current = root;

            foreach (string segment in path.Split('/'))
            {
                if (current == null)
                    return null;

                current = FindChildByNameCaseInsensitive(current, segment);
            }

            return current;
        }

        private static Transform FindChildByNameCaseInsensitive(Transform parent, string name)
        {
            if (parent == null || string.IsNullOrEmpty(name))
                return null;

            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child == null)
                    continue;

                string cleanName = ObjectNameUtility.RemoveCloneSuffix(child.name);
                if (string.Equals(cleanName, name, StringComparison.OrdinalIgnoreCase))
                    return child;
            }

            return null;
        }
    }



    // ========================================================================
    // SAH-46 Chicane bay pylon symmetry Harmony hook.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class ChicaneBayPylonSymmetryFixPatch
    {
        public static void Postfix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Chicane bay pylon symmetry patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableChicaneBayPylonSymmetryFix)
                return;

            try
            {
                ChicaneBayPylonSymmetrySystem.NotifyWeaponManagerSpawned(__instance);
            }
            catch (Exception ex)
            {
                Log.Exception("Chicane bay pylon symmetry patch", ex);
            }
        }
    }



    // ========================================================================
    // Canopy glass visibility patch.
    // Hooks Canopy.Awake to use the component as an anchor for a localized search.
    // This avoids global scene sweeps while guaranteeing we catch the interior glass
    // meshes (which are separate from the exterior damage-decal meshes).
    // Uses startup-cached config values only. Runtime config changes are ignored.
    // ========================================================================
    [HarmonyPatch(typeof(Canopy), "Awake")]
    public static class CanopyGlassAwakePatch
    {
        private static readonly HashSet<string> infoLogKeys = new HashSet<string>();

        public static void Postfix(Canopy __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Canopy glass patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            try
            {
                Apply(__instance);
            }
            catch (Exception ex)
            {
                Log.Exception("Canopy glass patch", ex);
            }
        }

        private static void Apply(Canopy canopy)
        {
            if (canopy == null || canopy.transform == null)
                return;

            Transform rootTransform = canopy.transform.root;
            if (rootTransform == null)
                return;

            GameObject rootObject = rootTransform.gameObject;
            if (rootObject == null)
                return;

            // Avoid modifying prefab assets directly. Scene instances are the intended targets.
            if (ObjectNameUtility.IsPrefabAsset(rootObject))
                return;

            string rootName = ObjectNameUtility.RemoveCloneSuffix(rootObject.name);
            if (string.IsNullOrEmpty(rootName))
                return;

            CanopyGlassDefinition matchedDefinition = null;

            foreach (CanopyGlassDefinition definition in CanopyGlassRegistry.Definitions)
            {
                if (definition == null)
                {
                    Log.Error("CanopyGlassRegistry contains a null definition while applying canopy glass visibility.");
                    continue;
                }

                if (!definition.CachedDisabled)
                    continue;

                if (definition.RootNames == null || definition.RootNames.Length == 0)
                {
                    MissingMemberLog.ErrorOnce(
                        $"CanopyGlass.{definition.Section}.InvalidDefinition",
                        $"[Canopy Glass] Definition for '{definition.Section}' is missing RootNames.");
                    continue;
                }

                if (definition.RootNames.Any(root => string.Equals(root, rootName, StringComparison.OrdinalIgnoreCase)))
                {
                    matchedDefinition = definition;
                    break;
                }
            }

            if (matchedDefinition == null)
                return;

            if (matchedDefinition.GlassNames == null || matchedDefinition.GlassNames.Length == 0)
            {
                MissingMemberLog.ErrorOnce(
                    $"CanopyGlass.{matchedDefinition.Section}.MissingGlassNames",
                    $"[Canopy Glass] Definition for '{matchedDefinition.Section}' is missing GlassNames.");
                return;
            }

            HashSet<string> glassNameSet = new HashSet<string>(matchedDefinition.GlassNames, StringComparer.OrdinalIgnoreCase);
            HashSet<string> foundNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int found = 0;
            int disabled = 0;

            // Localized search: ONLY search within this specific aircraft root.
            // This is extremely fast and completely avoids global scene sweeps.
            Transform[] transforms = rootTransform.GetComponentsInChildren<Transform>(true);

            foreach (Transform child in transforms)
            {
                if (child == null || child.gameObject == null)
                    continue;

                string cleanName = ObjectNameUtility.RemoveCloneSuffix(child.name);
                if (string.IsNullOrEmpty(cleanName) || !glassNameSet.Contains(cleanName))
                    continue;

                found++;
                foundNames.Add(cleanName);

                if (child.gameObject.activeSelf)
                {
                    child.gameObject.SetActive(false);
                    disabled++;
                }
            }

            if (found == 0)
            {
                MissingMemberLog.ErrorOnce(
                    $"CanopyGlass.{matchedDefinition.Section}.Missing|{rootName}",
                    $"[Canopy Glass] Aircraft root '{rootName}' was found, but none of the expected glass objects were found: {string.Join(", ", matchedDefinition.GlassNames)}.");
                return;
            }

            string[] missingNames = matchedDefinition.GlassNames
                .Where(glass => !foundNames.Contains(glass))
                .ToArray();

            if (missingNames.Length > 0)
            {
                MissingMemberLog.ErrorOnce(
                    $"CanopyGlass.{matchedDefinition.Section}.PartialMissing|{rootName}",
                    $"[Canopy Glass] Aircraft root '{rootName}' is missing glass object(s): {string.Join(", ", missingNames)}.");
            }

            if (disabled > 0)
            {
                string logKey = $"CanopyGlass.Disabled|{matchedDefinition.Section}|{rootName}";
                if (infoLogKeys.Add(logKey))
                {
                    Log.Info($"[Canopy Glass] Disabled {disabled} glass object(s) for '{matchedDefinition.Section}' on '{rootName}'.");
                }
            }
            else
            {
                string logKey = $"CanopyGlass.AlreadyHidden|{matchedDefinition.Section}|{rootName}";
                if (infoLogKeys.Add(logKey))
                {
                    Log.Info($"[Canopy Glass] Glass for '{matchedDefinition.Section}' on '{rootName}' was already hidden by this mod.");
                }
            }
        }
    }



    // ========================================================================
    // Cargo weight capacity system.
    // Overrides HardpointSet.massLimit on configured cargo bays using
    // startup-cached values. Sub-bays are split equally from the main bay
    // capacity. Application is event-driven (sceneLoaded + Harmony hooks).
    // ========================================================================
    internal static class CargoCapacitySystem
    {
        private static bool initialized;
        private static readonly List<CargoCapacityDefinition> enabledDefinitions = new List<CargoCapacityDefinition>();
        private static readonly HashSet<string> appliedPrefabRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> diagnosticLogKeys = new HashSet<string>();

        public static void Initialize(Plugin owner)
        {
            if (initialized)
                return;

            if (owner == null)
            {
                Log.Error("CargoCapacitySystem.Initialize was called with a null plugin instance.");
                return;
            }

            if (!RuntimeSettings.Captured)
            {
                Log.Error("CargoCapacitySystem.Initialize was called before RuntimeSettings.Capture. Cargo weight capacity overrides will not run.");
                return;
            }

            enabledDefinitions.Clear();
            appliedPrefabRoots.Clear();

            foreach (CargoCapacityDefinition definition in CargoCapacityRegistry.Definitions)
            {
                if (definition == null)
                {
                    Log.Error("CargoCapacityRegistry contains a null definition. This definition will be skipped.");
                    continue;
                }

                if (!definition.CachedEnabled)
                    continue;

                if (string.IsNullOrEmpty(definition.ExactAircraftRootName))
                {
                    Log.Error($"Cargo capacity definition [{definition.Section}] {definition.CapacityKey} is missing ExactAircraftRootName. This definition will be skipped.");
                    continue;
                }

                enabledDefinitions.Add(definition);
            }

            initialized = true;

            if (enabledDefinitions.Count == 0)
            {
                Log.Info("Cargo weight capacity overrides are disabled.");
                return;
            }

            SceneManager.sceneLoaded += OnSceneLoaded;

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid())
                ApplyAll($"Active scene '{activeScene.name}' at initialization");

            Log.Info("Cargo weight capacity system initialized using startup-cached config values. Application is event-driven and does not poll.");
        }

        public static void Shutdown()
        {
            if (!initialized)
                return;

            SceneManager.sceneLoaded -= OnSceneLoaded;
            initialized = false;
        }

        public static void NotifyWeaponManager(WeaponManager weaponManager, string context)
        {
            if (!initialized)
            {
                MissingMemberLog.ErrorOnce(
                    "CargoCapacity.SystemNotInitialized",
                    $"[Cargo Capacity] NotifyWeaponManager ({context}) was called before CargoCapacitySystem.Initialize.");
                return;
            }

            if (enabledDefinitions.Count == 0)
                return;

            try
            {
                bool aircraftMatched;
                int baysMatched;
                int baysAdjusted;
                TryApply(weaponManager, out aircraftMatched, out baysMatched, out baysAdjusted);
            }
            catch (Exception ex)
            {
                Log.Exception($"Cargo weight capacity ({context})", ex);
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!initialized || !scene.IsValid() || enabledDefinitions.Count == 0)
                return;

            if (scene.name == "MainMenu" || !AllEnabledPrefabsApplied())
                ApplyAll($"Scene '{scene.name}' loaded");
        }

        private static bool AllEnabledPrefabsApplied()
        {
            foreach (CargoCapacityDefinition definition in enabledDefinitions)
            {
                if (!appliedPrefabRoots.Contains(definition.ExactAircraftRootName))
                    return false;
            }

            return true;
        }

        private static void ApplyAll(string reason)
        {
            if (!initialized || enabledDefinitions.Count == 0)
                return;

            try
            {
                int weaponManagersScanned = 0;
                int matchedAircraft = 0;
                int totalBaysMatched = 0;
                int totalBaysAdjusted = 0;

                foreach (WeaponManager weaponManager in Resources.FindObjectsOfTypeAll<WeaponManager>())
                {
                    if (weaponManager == null)
                        continue;

                    weaponManagersScanned++;

                    bool aircraftMatched;
                    int baysMatched;
                    int baysAdjusted;

                    if (!TryApply(weaponManager, out aircraftMatched, out baysMatched, out baysAdjusted))
                        continue;

                    if (aircraftMatched)
                        matchedAircraft++;

                    totalBaysMatched += baysMatched;
                    totalBaysAdjusted += baysAdjusted;
                }

                if (weaponManagersScanned == 0)
                {
                    MissingMemberLog.WarnOnce(
                        "CargoCapacity.NoWeaponManagersWaiting",
                        $"[Cargo Capacity] No WeaponManager instances were found during cargo capacity sweep. Reason='{reason}'. Will retry on a later scene load.");
                    return;
                }

                if (matchedAircraft > 0)
                {
                    string logKey = $"CargoCapacity.Sweep|{reason}";
                    if (diagnosticLogKeys.Add(logKey))
                    {
                        Log.Info(
                            $"[Cargo Capacity] Completed cargo capacity sweep. " +
                            $"WeaponManagers scanned={weaponManagersScanned}, matched aircraft={matchedAircraft}, " +
                            $"bay(s) matched={totalBaysMatched}, adjusted={totalBaysAdjusted}. Reason='{reason}'.");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Exception($"Cargo weight capacity ({reason})", ex);
            }
        }

        private static bool TryApply(WeaponManager weaponManager, out bool aircraftMatched, out int baysMatched, out int baysAdjusted)
        {
            aircraftMatched = false;
            baysMatched = 0;
            baysAdjusted = 0;

            if (weaponManager == null || weaponManager.transform == null)
                return false;

            GameObject rootObj = weaponManager.transform.root != null
                ? weaponManager.transform.root.gameObject
                : weaponManager.gameObject;

            string rootName = ObjectNameUtility.GetCleanRootName(rootObj);
            if (string.IsNullOrEmpty(rootName))
                return false;

            CargoCapacityDefinition matchedDefinition = null;

            foreach (CargoCapacityDefinition definition in enabledDefinitions)
            {
                if (string.Equals(definition.ExactAircraftRootName, rootName, StringComparison.OrdinalIgnoreCase))
                {
                    matchedDefinition = definition;
                    break;
                }
            }

            if (matchedDefinition == null)
                return false;

            aircraftMatched = true;

            if (weaponManager.hardpointSets == null)
            {
                MissingMemberLog.ErrorOnce(
                    $"CargoCapacity.HardpointSetsNull|{rootName}",
                    $"[Cargo Capacity] WeaponManager on '{rootName}' has null hardpointSets.");
                return true;
            }

            bool mainMatched;
            bool mainAdjusted;
            TryApplyHardpointSetMassLimit(
                weaponManager,
                rootName,
                matchedDefinition.MainCargoHardpointSetIndex,
                matchedDefinition.CachedMainBayMassLimit,
                "main",
                out mainMatched,
                out mainAdjusted);

            if (mainMatched) baysMatched++;
            if (mainAdjusted) baysAdjusted++;

            int subBayCount = matchedDefinition.SubCargoHardpointSetIndices != null
                ? matchedDefinition.SubCargoHardpointSetIndices.Length
                : 0;

            float splitLimit = 0f;

            if (subBayCount > 0)
            {
                splitLimit = matchedDefinition.CachedMainBayMassLimit / subBayCount;

                foreach (int subSetIndex in matchedDefinition.SubCargoHardpointSetIndices)
                {
                    bool subMatched;
                    bool subAdjusted;
                    TryApplyHardpointSetMassLimit(
                        weaponManager,
                        rootName,
                        subSetIndex,
                        splitLimit,
                        "sub",
                        out subMatched,
                        out subAdjusted);

                    if (subMatched) baysMatched++;
                    if (subAdjusted) baysAdjusted++;
                }
            }

            bool isPrefabAsset = ObjectNameUtility.IsPrefabAsset(rootObj);
            int expectedBayCount = 1 + subBayCount;

            if (baysMatched == expectedBayCount && isPrefabAsset)
                appliedPrefabRoots.Add(matchedDefinition.ExactAircraftRootName);

            if (baysAdjusted > 0)
            {
                string kind = isPrefabAsset ? "prefab" : "instance";
                string logKey = $"CargoCapacity.Applied|{rootName}|{kind}";

                if (diagnosticLogKeys.Add(logKey))
                {
                    if (subBayCount > 0)
                    {
                        Log.Info(
                            $"[Cargo Capacity] Set '{rootName}' ({kind}) main cargo bay massLimit={matchedDefinition.CachedMainBayMassLimit} kg " +
                            $"and {subBayCount} sub-bay(s) massLimit={splitLimit} kg each.");
                    }
                    else
                    {
                        Log.Info(
                            $"[Cargo Capacity] Set '{rootName}' ({kind}) main cargo bay massLimit={matchedDefinition.CachedMainBayMassLimit} kg.");
                    }
                }
            }

            return true;
        }

        private static void TryApplyHardpointSetMassLimit(
            WeaponManager weaponManager,
            string rootName,
            int setIndex,
            float desiredMassLimit,
            string bayRole,
            out bool matched,
            out bool adjusted)
        {
            matched = false;
            adjusted = false;

            if (setIndex < 0 || setIndex >= weaponManager.hardpointSets.Length)
            {
                MissingMemberLog.ErrorOnce(
                    $"CargoCapacity.HardpointOutOfRange|{rootName}|{setIndex}",
                    $"[Cargo Capacity] {bayRole} cargo bay hardpoint set {setIndex} on '{rootName}' is out of range. Count={weaponManager.hardpointSets.Length}.");
                return;
            }

            HardpointSet set = weaponManager.hardpointSets[setIndex];
            if (set == null)
            {
                MissingMemberLog.ErrorOnce(
                    $"CargoCapacity.HardpointNull|{rootName}|{setIndex}",
                    $"[Cargo Capacity] {bayRole} cargo bay hardpoint set {setIndex} on '{rootName}' is null.");
                return;
            }

            bool hasCargoOption = set.weaponOptions != null && set.weaponOptions.Any(opt => opt != null && opt.Cargo);
            if (!hasCargoOption)
            {
                MissingMemberLog.ErrorOnce(
                    $"CargoCapacity.NotCargoBay|{rootName}|{setIndex}",
                    $"[Cargo Capacity] Hardpoint set {setIndex} ('{set.name}') on '{rootName}' has no WeaponMount option with Cargo=true. Verify hardpoint set indices.");
                return;
            }

            matched = true;

            if (set.massLimit != desiredMassLimit)
            {
                set.massLimit = desiredMassLimit;
                adjusted = true;
            }
        }
    }



    // ========================================================================
    // Cargo weight capacity Harmony hooks.
    // Ensures live instances and prefabs have updated HardpointSet.massLimit
    // before UnitCargo.SetLimits and WeaponChecker.VetLoadout evaluate limits.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class CargoCapacitySpawnPatch
    {
        public static void Prefix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Cargo weight capacity SpawnWeapons patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            try
            {
                CargoCapacitySystem.NotifyWeaponManager(__instance, "SpawnWeapons");
            }
            catch (Exception ex)
            {
                Log.Exception("Cargo weight capacity SpawnWeapons patch", ex);
            }
        }
    }



    [HarmonyPatch(typeof(WeaponChecker), "VetLoadout")]
    public static class CargoCapacityVetLoadoutPatch
    {
        public static void Prefix(AircraftDefinition definition)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Cargo weight capacity VetLoadout patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            try
            {
                if (definition == null || definition.unitPrefab == null)
                    return;

                WeaponManager wm = definition.unitPrefab.GetComponent<WeaponManager>();
                if (wm != null)
                    CargoCapacitySystem.NotifyWeaponManager(wm, "VetLoadout");
            }
            catch (Exception ex)
            {
                Log.Exception("Cargo weight capacity VetLoadout patch", ex);
            }
        }
    }
}