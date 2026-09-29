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
    // AeroSentry SPAAG single magazine patch.
    // Hooks Gun.Awake to ensure magazineCapacity and magazines are set BEFORE
    // Gun.Awake calculates maxMagazines, bulletsLoaded, and ammo.
    // This guarantees correct initialization order for all SPAAG1 variants.
    // ========================================================================
    [HarmonyPatch(typeof(Gun), "Awake")]
    public static class SpaagSingleMagazinePatch
    {
        private const string SpaagNameContains = "SPAAG1";
        private static readonly HashSet<string> appliedLogKeys = new HashSet<string>();

        public static void Prefix(Gun __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("AeroSentry SPAAG single magazine patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableSpaagSingleMagazine)
                return;

            try
            {
                if (__instance == null || __instance.gameObject == null)
                    return;

                string rootName = ObjectNameUtility.GetCleanRootName(__instance.gameObject);

                if (rootName.IndexOf(SpaagNameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ApplyToGun(__instance, rootName);
                }
            }
            catch (Exception ex)
            {
                Log.Exception("AeroSentry SPAAG single magazine patch", ex);
            }
        }

        private static void ApplyToGun(Gun gun, string rootName)
        {
            Traverse traverse = Traverse.Create(gun);
            Traverse capField = traverse.Field("magazineCapacity");
            Traverse magsField = traverse.Field("magazines");

            if (!capField.FieldExists())
            {
                MissingMemberLog.ErrorOnce(
                    $"SpaagSingleMagazine.magazineCapacity|{rootName}",
                    $"[SPAAG Single Magazine] Gun on '{rootName}' is missing field 'magazineCapacity'.");
                return;
            }

            if (!magsField.FieldExists())
            {
                MissingMemberLog.ErrorOnce(
                    $"SpaagSingleMagazine.magazines|{rootName}",
                    $"[SPAAG Single Magazine] Gun on '{rootName}' is missing field 'magazines'.");
                return;
            }

            int currentCap = capField.GetValue<int>();
            int currentMags = magsField.GetValue<int>();
            bool changed = false;

            if (currentCap != RuntimeSettings.SpaagMagazineCapacity)
            {
                capField.SetValue(RuntimeSettings.SpaagMagazineCapacity);
                changed = true;
            }

            if (currentMags != RuntimeSettings.SpaagMagazines)
            {
                magsField.SetValue(RuntimeSettings.SpaagMagazines);
                changed = true;
            }

            if (changed)
            {
                string logKey = $"SpaagSingleMagazine.Applied|{rootName}|{RuntimeSettings.SpaagMagazineCapacity}|{RuntimeSettings.SpaagMagazines}";
                if (appliedLogKeys.Add(logKey))
                {
                    Log.Info(
                        $"[SPAAG Single Magazine] Set Gun.magazineCapacity={RuntimeSettings.SpaagMagazineCapacity} " +
                        $"and Gun.magazines={RuntimeSettings.SpaagMagazines} on '{rootName}' before Awake initialization.");
                }
            }
        }
    }



    // ========================================================================
    // Shard Class Corvette single magazine cannon patch.
    // Hooks Gun.Awake to ensure magazineCapacity and magazines are set BEFORE
    // Gun.Awake calculates maxMagazines, bulletsLoaded, and ammo.
    // Targets: Corvette1/bow1/turret_F/cannon_F
    // ========================================================================
    [HarmonyPatch(typeof(Gun), "Awake")]
    public static class CorvetteSingleMagazinePatch
    {
        private const string CorvetteRootContains = "Corvette1";
        private const string CannonPath = "bow1/turret_F/cannon_F";
        private const string CannonObjectName = "cannon_F";

        private static readonly HashSet<string> appliedLogKeys = new HashSet<string>();

        public static void Prefix(Gun __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Shard Class Corvette single magazine cannon patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableCorvetteSingleMagazine)
                return;

            try
            {
                if (__instance == null || __instance.gameObject == null || __instance.transform == null)
                    return;

                string rootName = ObjectNameUtility.GetCleanRootName(__instance.gameObject);
                if (string.IsNullOrEmpty(rootName))
                    return;

                if (rootName.IndexOf(CorvetteRootContains, StringComparison.OrdinalIgnoreCase) < 0)
                    return;

                if (!IsTargetCannon(__instance, rootName))
                    return;

                ApplyToGun(__instance, rootName);
            }
            catch (Exception ex)
            {
                Log.Exception("Shard Class Corvette single magazine cannon patch", ex);
            }
        }

        private static bool IsTargetCannon(Gun gun, string rootName)
        {
            string cleanGunObjectName = ObjectNameUtility.RemoveCloneSuffix(gun.gameObject.name);
            if (cleanGunObjectName != CannonObjectName)
                return false;

            Transform root = gun.transform.root;
            if (root == null)
                return false;

            Transform cannon = root.Find(CannonPath);
            if (cannon == null)
            {
                MissingMemberLog.ErrorOnce(
                    $"CorvetteSingleMagazine.PathMissing|{rootName}",
                    $"[Corvette Single Magazine] '{rootName}' is missing cannon path '{CannonPath}'. Expected '{rootName}/{CannonPath}'.");

                return false;
            }

            if (cannon != gun.transform && !gun.transform.IsChildOf(cannon))
            {
                MissingMemberLog.ErrorOnce(
                    $"CorvetteSingleMagazine.UnexpectedCannonTransform|{rootName}",
                    $"[Corvette Single Magazine] Found '{CannonPath}' on '{rootName}', but the Gun component is not on that transform or one of its children.");

                return false;
            }

            return true;
        }

        private static void ApplyToGun(Gun gun, string rootName)
        {
            Traverse traverse = Traverse.Create(gun);
            Traverse capField = traverse.Field("magazineCapacity");
            Traverse magsField = traverse.Field("magazines");

            if (!capField.FieldExists())
            {
                MissingMemberLog.ErrorOnce(
                    $"CorvetteSingleMagazine.magazineCapacity|{rootName}",
                    $"[Corvette Single Magazine] Gun on '{rootName}/{CannonPath}' is missing field 'magazineCapacity'.");
                return;
            }

            if (!magsField.FieldExists())
            {
                MissingMemberLog.ErrorOnce(
                    $"CorvetteSingleMagazine.magazines|{rootName}",
                    $"[Corvette Single Magazine] Gun on '{rootName}/{CannonPath}' is missing field 'magazines'.");
                return;
            }

            int currentCap = capField.GetValue<int>();
            int currentMags = magsField.GetValue<int>();
            bool changed = false;

            if (currentCap != RuntimeSettings.CorvetteCannonMagazineCapacity)
            {
                capField.SetValue(RuntimeSettings.CorvetteCannonMagazineCapacity);
                changed = true;
            }

            if (currentMags != RuntimeSettings.CorvetteCannonMagazineCount)
            {
                magsField.SetValue(RuntimeSettings.CorvetteCannonMagazineCount);
                changed = true;
            }

            if (changed)
            {
                string logKey = $"CorvetteSingleMagazine.Applied|{rootName}|{RuntimeSettings.CorvetteCannonMagazineCapacity}|{RuntimeSettings.CorvetteCannonMagazineCount}";
                if (appliedLogKeys.Add(logKey))
                {
                    Log.Info(
                        $"[Corvette Single Magazine] Set Gun.magazineCapacity={RuntimeSettings.CorvetteCannonMagazineCapacity} " +
                        $"and Gun.magazines={RuntimeSettings.CorvetteCannonMagazineCount} on '{rootName}/{CannonPath}' before Awake initialization.");
                }
            }
        }
    }



    // ========================================================================
    // Dynamo Class Destroyer railgun self-destruct VFX patch.
    // Hooks Gun.Awake to ensure selfDestructEffect is set BEFORE
    // Gun.Awake initializes the weapon.
    // Targets: Destroyer1/Hull_CF/Hull_CFF/turret_F/cannon_F
    // ========================================================================
    [HarmonyPatch(typeof(Gun), "Awake")]
    public static class DynamoRailgunSelfDestructPatch
    {
        private const string DestroyerRootContains = "Destroyer1";
        private const string CannonPath = "Hull_CF/Hull_CFF/turret_F/cannon_F";
        private const string CannonObjectName = "cannon_F";
        private const string PrefabName = "explosion_10kg";

        private static readonly HashSet<string> appliedLogKeys = new HashSet<string>();
        private static GameObject cachedPrefab;

        public static void Prefix(Gun __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Dynamo railgun self-destruct patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableDynamoRailgunSelfDestructVFX)
                return;

            try
            {
                if (__instance == null || __instance.gameObject == null || __instance.transform == null)
                    return;

                string rootName = ObjectNameUtility.GetCleanRootName(__instance.gameObject);
                if (string.IsNullOrEmpty(rootName))
                    return;

                if (rootName.IndexOf(DestroyerRootContains, StringComparison.OrdinalIgnoreCase) < 0)
                    return;

                if (!IsTargetCannon(__instance, rootName))
                    return;

                ApplyToGun(__instance, rootName);
            }
            catch (Exception ex)
            {
                Log.Exception("Dynamo railgun self-destruct patch", ex);
            }
        }

        private static bool IsTargetCannon(Gun gun, string rootName)
        {
            string cleanGunObjectName = ObjectNameUtility.RemoveCloneSuffix(gun.gameObject.name);
            if (cleanGunObjectName != CannonObjectName)
                return false;

            Transform root = gun.transform.root;
            if (root == null)
                return false;

            Transform cannon = root.Find(CannonPath);
            if (cannon == null)
            {
                MissingMemberLog.ErrorOnce(
                    $"DynamoRailgun.PathMissing|{rootName}",
                    $"[Dynamo Railgun] '{rootName}' is missing cannon path '{CannonPath}'. Expected '{rootName}/{CannonPath}'.");

                return false;
            }

            if (cannon != gun.transform && !gun.transform.IsChildOf(cannon))
            {
                MissingMemberLog.ErrorOnce(
                    $"DynamoRailgun.UnexpectedCannonTransform|{rootName}",
                    $"[Dynamo Railgun] Found '{CannonPath}' on '{rootName}', but the Gun component is not on that transform or one of its children.");

                return false;
            }

            return true;
        }

        private static void ApplyToGun(Gun gun, string rootName)
        {
            if (cachedPrefab == null)
            {
                foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
                {
                    if (go != null && go.name == PrefabName)
                    {
                        cachedPrefab = go;
                        break;
                    }
                }
            }

            if (cachedPrefab == null)
            {
                MissingMemberLog.ErrorOnce(
                    "DynamoRailgun.PrefabMissing",
                    $"[Dynamo Railgun] Could not find prefab '{PrefabName}' in loaded resources.");

                return;
            }

            Traverse traverse = Traverse.Create(gun);

            bool found = false;
            bool alreadySet = false;

            Traverse effectField = traverse.Field("selfDestructEffect");

            if (effectField.FieldExists())
            {
                found = true;

                object currentVal = effectField.GetValue();
                if (currentVal is GameObject currentGo && currentGo == cachedPrefab)
                    alreadySet = true;
                else
                    effectField.SetValue(cachedPrefab);
            }
            else
            {
                Traverse effectProp = traverse.Property("selfDestructEffect");

                if (effectProp.PropertyExists())
                {
                    found = true;

                    object currentVal = effectProp.GetValue();
                    if (currentVal is GameObject currentGo && currentGo == cachedPrefab)
                        alreadySet = true;
                    else
                        effectProp.SetValue(cachedPrefab);
                }
            }

            if (!found)
            {
                MissingMemberLog.ErrorOnce(
                    $"DynamoRailgun.selfDestructEffect|{rootName}",
                    $"[Dynamo Railgun] Gun on '{rootName}/{CannonPath}' is missing field or property 'selfDestructEffect'.");

                return;
            }

            if (alreadySet)
                return;

            string logKey = $"DynamoRailgun.Applied|{rootName}";
            if (appliedLogKeys.Add(logKey))
            {
                Log.Info(
                    $"[Dynamo Railgun] Set Gun.selfDestructEffect='{PrefabName}' on '{rootName}/{CannonPath}' before Awake initialization.");
            }
        }
    }



    // ========================================================================
    // Arresting cable definitions and runtime injection system.
    // This system hooks Ship.Awake to inject cables as carriers spawn.
    // ========================================================================
    internal sealed class ArrestingCableInjection
    {
        public int CableNumber;
        public string ParentPath;
        public Vector3 LocalPosition;
    }

    internal sealed class ArrestingCableCarrierDefinition
    {
        public string Label;
        public string RootName;
        public string FallbackRootContains;
        public string ValidationChildPath;
        public float? ArrestorGearDamping;
        public float? ArrestorGearSpring;
        public ArrestingCableInjection[] Injections;
    }

    internal static class ArrestingCableSystem
    {
        private const string SourceRootName = "FleetCarrier1";
        private const string SourceCablePath = "hull_R/hull_R2/arrestorCable1";
        private const string CableBaseName = "arrestorCable";
        private const string ArrestorGearComponentName = "ArrestorGear";
        private const string WireNumberMemberName = "wireNumber";
        private const string DampingMemberName = "damping";
        private const string SpringMemberName = "spring";

        private static readonly BindingFlags WireNumberBindingFlags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private static Plugin plugin;
        private static bool initialized;
        private static GameObject cachedSourceCable;
        private static List<ArrestingCableCarrierDefinition> definitions = new List<ArrestingCableCarrierDefinition>();
        private static HashSet<GameObject> pendingTargetRoots = new HashSet<GameObject>();
        private static readonly HashSet<string> diagnosticLogKeys = new HashSet<string>();

        public static void Initialize(Plugin owner)
        {
            if (initialized)
                return;

            if (owner == null)
            {
                Log.Error("ArrestingCableSystem.Initialize was called with a null plugin instance.");
                return;
            }

            if (!RuntimeSettings.Captured)
            {
                Log.Error("ArrestingCableSystem.Initialize was called before RuntimeSettings.Capture. Arresting cables will not run.");
                return;
            }

            plugin = owner;

            definitions.Clear();

            if (RuntimeSettings.EnableAnnexArrestingCables)
            {
                definitions.Add(new ArrestingCableCarrierDefinition
                {
                    Label = "Annex Arresting Cables",
                    RootName = "AssaultCarrier1",
                    FallbackRootContains = "AssaultCarrier1",
                    ValidationChildPath = "hull_RL",
                    Injections = new ArrestingCableInjection[]
                    {
                        new ArrestingCableInjection
                        {
                            CableNumber = 1,
                            ParentPath = "hull_RL/hull_RR/hull_wellDeck/hull_RRL",
                            LocalPosition = new Vector3(7.61999989f, 18.4200001f, -17.5900002f)
                        },
                        new ArrestingCableInjection
                        {
                            CableNumber = 2,
                            ParentPath = "hull_RL/hull_RR/hull_wellDeck/hull_RRL/deck_RR",
                            LocalPosition = new Vector3(2.8526125f, 1.57768631f, -17.1718292f)
                        },
                        new ArrestingCableInjection
                        {
                            CableNumber = 3,
                            ParentPath = "hull_RL/hull_RR/hull_wellDeck/hull_RRL/deck_RR",
                            LocalPosition = new Vector3(2.8526125f, 1.57768631f, 2.82816696f)
                        }
                    }
                });
            }

            if (RuntimeSettings.EnableCursorLFDArrestingCables)
            {
                definitions.Add(new ArrestingCableCarrierDefinition
                {
                    Label = "Cursor LFD Arresting Cables",
                    RootName = "SmallCarrier1",
                    FallbackRootContains = "SmallCarrier1",
                    ValidationChildPath = "smallCarrier1_hull_R",
                    ArrestorGearDamping = 7000f,
                    ArrestorGearSpring = 8000f,
                    Injections = new ArrestingCableInjection[]
                    {
                        new ArrestingCableInjection
                        {
                            CableNumber = 1,
                            ParentPath = "smallCarrier1_hull_R",
                            LocalPosition = new Vector3(4.53056812f, 4.13252401f, -5.5f)
                        },
                        new ArrestingCableInjection
                        {
                            CableNumber = 2,
                            ParentPath = "smallCarrier1_hull_R",
                            LocalPosition = new Vector3(4.53056812f, 4.13252401f, 9.64999962f)
                        },
                        new ArrestingCableInjection
                        {
                            CableNumber = 3,
                            ParentPath = "",
                            LocalPosition = new Vector3(4.53056812f, 4.13252401f, 4.73827934f)
                        }
                    }
                });
            }

            initialized = true;

            if (definitions.Count == 0)
            {
                Log.Info("Arresting cable system has no enabled features.");
                return;
            }

            Log.Info($"Arresting cable system initialized. Enabled feature(s): {definitions.Count}.");
        }

        public static void NotifyShipSpawned(Ship ship)
        {
            if (!initialized || ship == null || ship.transform == null)
                return;

            GameObject root = ship.transform.root?.gameObject ?? ship.gameObject;
            if (root == null)
                return;

            string cleanName = ObjectNameUtility.RemoveCloneSuffix(root.name);

            if (cleanName.Equals(SourceRootName, StringComparison.OrdinalIgnoreCase))
            {
                TryCacheSourceCable(ship.transform);
            }

            // Clean destroyed pending roots so old destroyed carriers do not keep
            // the pending set alive indefinitely.
            if (pendingTargetRoots.Count > 0)
                pendingTargetRoots.RemoveWhere(pendingRoot => pendingRoot == null);

            bool attemptedResourceSearch = false;

            foreach (ArrestingCableCarrierDefinition definition in definitions)
            {
                if (!IsTargetRoot(root, definition))
                    continue;

                // If FleetCarrier1 has not spawned, try to use a loaded FleetCarrier1
                // prefab asset or inactive scene object as the cable source.
                if (cachedSourceCable == null && !attemptedResourceSearch)
                {
                    attemptedResourceSearch = true;
                    TryCacheSourceCableFromLoadedResources();
                }

                if (cachedSourceCable != null)
                {
                    ApplyToRoot(definition, root, cachedSourceCable);
                }
                else
                {
                    pendingTargetRoots.Add(root);
                }
            }
        }

        private static bool TryCacheSourceCableFromLoadedResources()
        {
            if (cachedSourceCable != null)
                return true;

            int fleetCarrierObjects = 0;
            GameObject bestSourceRoot = null;
            Transform bestSourceCable = null;

            // Resources.FindObjectsOfTypeAll includes inactive scene objects and loaded
            // prefab assets. This is intentionally event-driven; it is only called when
            // a target carrier needs the source cable.
            foreach (GameObject candidate in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (candidate == null || candidate.transform == null)
                    continue;

                string candidateName = ObjectNameUtility.RemoveCloneSuffix(candidate.name);
                if (!string.Equals(candidateName, SourceRootName, StringComparison.OrdinalIgnoreCase))
                    continue;

                fleetCarrierObjects++;

                Transform cable = FindChildPath(candidate.transform, SourceCablePath);
                if (cable == null || cable.gameObject == null)
                    continue;

                // Prefer a prefab asset so the feature works even when no live
                // FleetCarrier1 exists in the active mission scene.
                if (ObjectNameUtility.IsPrefabAsset(candidate))
                {
                    bestSourceRoot = candidate;
                    bestSourceCable = cable;
                    break;
                }

                if (bestSourceCable == null)
                {
                    bestSourceRoot = candidate;
                    bestSourceCable = cable;
                }
            }

            if (bestSourceCable == null)
            {
                if (fleetCarrierObjects == 0)
                {
                    MissingMemberLog.WarnOnce(
                        "ArrestingCables.SourceResourceSearchWaiting",
                        "[Arresting Cables] No loaded FleetCarrier1 object was found while searching for the arresting cable source. Will retry when another target carrier spawns.");
                }
                else
                {
                    MissingMemberLog.ErrorOnce(
                        "ArrestingCables.SourceResourcePathMissing",
                        $"[Arresting Cables] Found {fleetCarrierObjects} loaded FleetCarrier1 object(s), but none contained source cable path '{SourceCablePath}'.");
                }

                return false;
            }

            cachedSourceCable = bestSourceCable.gameObject;

            if (diagnosticLogKeys.Add("ArrestingCables.SourceFoundInResources"))
            {
                Log.Info($"[Arresting Cables] Successfully cached source cable from loaded FleetCarrier1 object '{ObjectNameUtility.GetHierarchyPath(bestSourceRoot)}' (prefab asset={ObjectNameUtility.IsPrefabAsset(bestSourceRoot)}).");
            }

            ProcessPendingRoots();
            return true;
        }

        private static void TryCacheSourceCable(Transform shipRoot)
        {
            if (cachedSourceCable != null)
                return;

            Transform cable = FindChildPath(shipRoot, SourceCablePath);

            if (cable != null && cable.gameObject != null)
            {
                cachedSourceCable = cable.gameObject;

                if (diagnosticLogKeys.Add("ArrestingCables.SourceFound"))
                {
                    Log.Info("[Arresting Cables] Successfully cached source cable from FleetCarrier1 Awake.");
                }

                ProcessPendingRoots();
            }
            else
            {
                MissingMemberLog.ErrorOnce(
                    "ArrestingCables.SourceMissingOnAwake",
                    $"[Arresting Cables] FleetCarrier1 spawned, but source cable path '{SourceCablePath}' was not found in its hierarchy.");
            }
        }

        private static void ProcessPendingRoots()
        {
            if (cachedSourceCable == null || pendingTargetRoots.Count == 0)
                return;

            List<GameObject> toRemove = new List<GameObject>();

            foreach (GameObject pendingRoot in pendingTargetRoots)
            {
                if (pendingRoot == null)
                {
                    toRemove.Add(pendingRoot);
                    continue;
                }

                foreach (ArrestingCableCarrierDefinition definition in definitions)
                {
                    if (IsTargetRoot(pendingRoot, definition))
                    {
                        ApplyToRoot(definition, pendingRoot, cachedSourceCable);
                        toRemove.Add(pendingRoot);
                        break;
                    }
                }
            }

            foreach (GameObject pendingRoot in toRemove)
                pendingTargetRoots.Remove(pendingRoot);
        }

        private static bool IsTargetRoot(GameObject root, ArrestingCableCarrierDefinition definition)
        {
            if (root == null) return false;

            string cleanName = ObjectNameUtility.RemoveCloneSuffix(root.name);
            if (string.IsNullOrEmpty(cleanName)) return false;

            if (cleanName.Equals(definition.RootName, StringComparison.OrdinalIgnoreCase))
                return true;

            if (!string.IsNullOrEmpty(definition.FallbackRootContains) &&
                cleanName.IndexOf(definition.FallbackRootContains, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return IsPlausibleTargetRoot(root, definition);
            }

            return false;
        }

        private static bool IsPlausibleTargetRoot(GameObject gameObject, ArrestingCableCarrierDefinition definition)
        {
            if (gameObject == null || gameObject.transform == null)
                return false;

            if (gameObject.transform.parent == null || gameObject.transform.root == gameObject.transform)
                return true;

            if (!string.IsNullOrEmpty(definition.ValidationChildPath) &&
                FindChildPath(gameObject.transform, definition.ValidationChildPath) != null)
                return true;

            return false;
        }

        private static bool ApplyToRoot(ArrestingCableCarrierDefinition definition, GameObject carrierRoot, GameObject sourceCable)
        {
            if (carrierRoot == null || carrierRoot.transform == null)
                return false;

            bool allInjected = true;
            int injectedCount = 0;
            int existingCount = 0;

            foreach (ArrestingCableInjection injection in definition.Injections)
            {
                if (injection == null)
                {
                    Log.Error($"[{definition.Label}] Encountered a null arresting cable injection definition. This injection will be skipped.");
                    allInjected = false;
                    continue;
                }

                if (injection.CableNumber < 1)
                {
                    Log.Error($"[{definition.Label}] Injection for '{carrierRoot.name}' has invalid cable number {injection.CableNumber}. This injection will be skipped.");
                    allInjected = false;
                    continue;
                }

                Transform parent = FindChildPath(carrierRoot.transform, injection.ParentPath);
                if (parent == null)
                {
                    MissingMemberLog.ErrorOnce(
                        $"ArrestingCables.{definition.Label}.ParentMissing|{carrierRoot.name}|{injection.ParentPath}",
                        $"[{definition.Label}] '{carrierRoot.name}' is missing parent path '{injection.ParentPath}'. Expected '{carrierRoot.name}/{injection.ParentPath}'.");

                    allInjected = false;
                    continue;
                }

                string cableName = CableBaseName + injection.CableNumber;

                bool wasExisting;
                GameObject cable = EnsureCable(definition, sourceCable, parent, cableName, injection.LocalPosition, injection.CableNumber, out wasExisting);

                if (cable == null)
                {
                    allInjected = false;
                    continue;
                }

                if (wasExisting)
                    existingCount++;
                else
                    injectedCount++;
            }

            if (!allInjected)
                return false;

            string logKey = $"ArrestingCables.{definition.Label}.Root|{carrierRoot.GetInstanceID()}";
            if (diagnosticLogKeys.Add(logKey))
            {
                Log.Info($"[{definition.Label}] Ensured arresting cables on '{carrierRoot.name}'. Injected={injectedCount}, already present={existingCount}.");
            }

            return true;
        }

        private static GameObject EnsureCable(
            ArrestingCableCarrierDefinition definition,
            GameObject sourceCable,
            Transform parent,
            string cableName,
            Vector3 localPosition,
            int cableNumber,
            out bool wasExisting)
        {
            wasExisting = false;

            Transform existing = FindChildByName(parent, cableName);

            GameObject cable;

            if (existing != null)
            {
                cable = existing.gameObject;
                wasExisting = true;
            }
            else
            {
                try
                {
                    cable = UnityEngine.Object.Instantiate(sourceCable, parent, false);
                }
                catch (Exception ex)
                {
                    Log.Exception($"[{definition.Label}] Instantiating '{cableName}' under '{ObjectNameUtility.GetHierarchyPath(parent.gameObject)}'", ex);
                    return null;
                }

                if (cable == null)
                {
                    Log.Error($"[{definition.Label}] Failed to instantiate '{cableName}' under '{ObjectNameUtility.GetHierarchyPath(parent.gameObject)}'.");
                    return null;
                }

                cable.name = cableName;
            }

            if (cable.transform == null)
            {
                Log.Error($"[{definition.Label}] Cable '{cableName}' has a null transform.");
                return null;
            }

            cable.transform.SetParent(parent, false);
            cable.transform.localPosition = localPosition;
            cable.transform.localRotation = Quaternion.identity;
            cable.transform.localEulerAngles = Vector3.zero;

            if (!TryConfigureArrestorGear(definition, cable, cableNumber))
                return null;

            if (cable.GetComponent<ModifiedStatsFlag>() == null)
                cable.AddComponent<ModifiedStatsFlag>();

            cable.SetActive(true);

            return cable;
        }

        private static Transform FindChildPath(Transform root, string path)
        {
            if (root == null)
                return null;

            if (string.IsNullOrEmpty(path))
                return root;

            Transform direct = root.Find(path);
            if (direct != null)
                return direct;

            string[] segments = path.Split('/');
            Transform current = root;

            foreach (string segment in segments)
            {
                if (current == null)
                    return null;

                Transform next = FindChildByName(current, segment);
                if (next == null)
                    return null;

                current = next;
            }

            return current;
        }

        private static Transform FindChildByName(Transform parent, string name)
        {
            if (parent == null || string.IsNullOrEmpty(name))
                return null;

            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);

                if (child != null && ObjectNameUtility.RemoveCloneSuffix(child.name) == name)
                    return child;
            }

            return null;
        }

        private static bool TryConfigureArrestorGear(ArrestingCableCarrierDefinition definition, GameObject cable, int cableNumber)
        {
            if (cable == null)
                return false;

            bool foundArrestorGear = false;

            foreach (Component component in cable.GetComponentsInChildren<Component>(true))
            {
                if (component == null)
                    continue;

                if (component.GetType().Name != ArrestorGearComponentName)
                    continue;

                foundArrestorGear = true;

                if (!TrySetArrestorGearMember(component, WireNumberMemberName, cableNumber))
                {
                    MissingMemberLog.ErrorOnce(
                        $"ArrestingCables.{definition.Label}.wireNumberMissing|{cable.name}",
                        $"[{definition.Label}] {ArrestorGearComponentName} on '{cable.name}' is missing field or property '{WireNumberMemberName}'.");

                    return false;
                }

                if (definition.ArrestorGearDamping.HasValue &&
                    !TrySetArrestorGearMember(component, DampingMemberName, definition.ArrestorGearDamping.Value))
                {
                    MissingMemberLog.ErrorOnce(
                        $"ArrestingCables.{definition.Label}.dampingMissing|{cable.name}",
                        $"[{definition.Label}] {ArrestorGearComponentName} on '{cable.name}' is missing field or property '{DampingMemberName}'.");

                    return false;
                }

                if (definition.ArrestorGearSpring.HasValue &&
                    !TrySetArrestorGearMember(component, SpringMemberName, definition.ArrestorGearSpring.Value))
                {
                    MissingMemberLog.ErrorOnce(
                        $"ArrestingCables.{definition.Label}.springMissing|{cable.name}",
                        $"[{definition.Label}] {ArrestorGearComponentName} on '{cable.name}' is missing field or property '{SpringMemberName}'.");

                    return false;
                }
            }

            if (!foundArrestorGear)
            {
                MissingMemberLog.ErrorOnce(
                    $"ArrestingCables.{definition.Label}.ArrestorGearMissing|{cable.name}",
                    $"[{definition.Label}] '{cable.name}' has no component named '{ArrestorGearComponentName}'.");

                return false;
            }

            if ((definition.ArrestorGearDamping.HasValue || definition.ArrestorGearSpring.HasValue) &&
                diagnosticLogKeys.Add($"ArrestingCables.{definition.Label}.TuningApplied"))
            {
                Log.Info(
                    $"[{definition.Label}] Applied ArrestorGear tuning: " +
                    $"wireNumber per cable" +
                    $"{(definition.ArrestorGearDamping.HasValue ? $", damping={definition.ArrestorGearDamping.Value}" : "")}" +
                    $"{(definition.ArrestorGearSpring.HasValue ? $", spring={definition.ArrestorGearSpring.Value}" : "")}. ");
            }

            return true;
        }

        private static bool TrySetArrestorGearMember(Component component, string memberName, object value)
        {
            try
            {
                for (Type type = component.GetType(); type != null && type != typeof(object); type = type.BaseType)
                {
                    FieldInfo field = type.GetField(memberName, WireNumberBindingFlags);
                    if (field != null)
                    {
                        field.SetValue(component, Convert.ChangeType(value, field.FieldType, CultureInfo.InvariantCulture));
                        return true;
                    }

                    PropertyInfo property = type.GetProperty(memberName, WireNumberBindingFlags);
                    if (property != null && property.CanWrite)
                    {
                        property.SetValue(component, Convert.ChangeType(value, property.PropertyType, CultureInfo.InvariantCulture));
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Exception($"[{ArrestorGearComponentName}.{memberName}] Setting '{memberName}' on '{component?.gameObject?.name}'", ex);
            }

            return false;
        }
    }



    // ========================================================================
    // Harmony hook for arresting cables.
    // Hooks Ship.Awake to catch carrier spawns without polling or scene sweeps.
    // ========================================================================
    [HarmonyPatch(typeof(Ship), "Awake")]
    public static class ShipAwakeArrestingCablePatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Ship __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Ship Awake arresting cable patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableAnnexArrestingCables && !RuntimeSettings.EnableCursorLFDArrestingCables)
                return;

            try
            {
                ArrestingCableSystem.NotifyShipSpawned(__instance);
            }
            catch (Exception ex)
            {
                Log.Exception("Ship Awake arresting cable patch", ex);
            }
        }
    }
}