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
    // Shared SARH missile matching.
    // Persistence and relock must use the same logic. Hierarchy matching is
    // preferred because it avoids accidental substring matches and works even
    // when the seeker is a child of the missile prefab.
    // ========================================================================
    internal static class SarhMissileMatcher
    {
        public const string R9RootName = "SAM_Radar2";
        public const string RAM45RootName = "SAM_Radar1";

        public static bool IsR9(GameObject obj)
        {
            return IsMatch(obj, R9RootName);
        }

        public static bool IsRAM45(GameObject obj)
        {
            return IsMatch(obj, RAM45RootName);
        }

        private static bool IsMatch(GameObject obj, string rootName)
        {
            if (obj == null || string.IsNullOrEmpty(rootName))
                return false;

            return ObjectNameUtility.IsUnderNamedObject(obj, rootName);
        }
    }



    // ========================================================================
    // IR missile buffs: flare count and flare rejection.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class StatsPatch
    {
        private static bool flareSweepApplied;
        private static bool seekerSweepApplied;

        public static void Postfix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("IR missile buff patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableIRMissilesBuff)
                return;

            try
            {
                ApplyFlareCountBuff();
                ApplyFlareRejectionBuff();
            }
            catch (Exception ex)
            {
                Log.Exception("IR missile buff", ex);
            }
        }

        private static void ApplyFlareCountBuff()
        {
            if (flareSweepApplied)
                return;

            int found = 0;
            int modified = 0;

            foreach (FlareEjector flareEjector in Resources.FindObjectsOfTypeAll<FlareEjector>())
            {
                if (flareEjector == null)
                    continue;

                found++;

                if (flareEjector.GetComponent<ModifiedStatsFlag>() != null)
                    continue;

                Traverse traverse = Traverse.Create(flareEjector);
                Traverse maxAmmoField = traverse.Field("maxAmmo");
                Traverse ammoField = traverse.Field("ammo");

                if (!maxAmmoField.FieldExists())
                {
                    MissingMemberLog.ErrorOnce(
                        "FlareEjector.maxAmmo",
                        $"[IR Buff] FlareEjector on '{ObjectNameUtility.GetHierarchyPath(flareEjector.gameObject)}' is missing field 'maxAmmo'.");
                    continue;
                }

                if (!ammoField.FieldExists())
                {
                    MissingMemberLog.ErrorOnce(
                        "FlareEjector.ammo",
                        $"[IR Buff] FlareEjector on '{ObjectNameUtility.GetHierarchyPath(flareEjector.gameObject)}' is missing field 'ammo'.");
                    continue;
                }

                int oldMax = maxAmmoField.GetValue<int>();
                int oldAmmo = ammoField.GetValue<int>();

                int newMax = Mathf.RoundToInt(oldMax * RuntimeSettings.FlareCountMultiplier);
                int newAmmo = Mathf.RoundToInt(oldAmmo * RuntimeSettings.FlareCountMultiplier);

                maxAmmoField.SetValue(newMax);
                ammoField.SetValue(newAmmo);

                flareEjector.gameObject.AddComponent<ModifiedStatsFlag>();
                modified++;
            }

            if (found > 0)
            {
                flareSweepApplied = true;

                if (modified > 0)
                    Log.Info($"[IR Buff] Adjusted flare ammo on {modified} FlareEjector(s). Multiplier={RuntimeSettings.FlareCountMultiplier}.");
                else
                    Log.Info("[IR Buff] FlareEjector(s) were already modified by this mod.");
            }
            else
            {
                MissingMemberLog.WarnOnce(
                    "IRBuff.FlareEjectorWaiting",
                    "[IR Buff] No FlareEjector instances found yet. Will retry when another WeaponManager awakens.");
            }
        }

        private static void ApplyFlareRejectionBuff()
        {
            if (seekerSweepApplied)
                return;

            int found = 0;
            int modified = 0;

            foreach (IRSeeker seeker in Resources.FindObjectsOfTypeAll<IRSeeker>())
            {
                if (seeker == null)
                    continue;

                found++;

                if (seeker.GetComponent<ModifiedStatsFlag>() != null)
                    continue;

                Traverse traverse = Traverse.Create(seeker);
                Traverse rejectionField = traverse.Field("flareRejection");

                if (!rejectionField.FieldExists())
                {
                    MissingMemberLog.ErrorOnce(
                        "IRSeeker.flareRejection",
                        $"[IR Buff] IRSeeker on '{ObjectNameUtility.GetHierarchyPath(seeker.gameObject)}' is missing field 'flareRejection'.");
                    continue;
                }

                rejectionField.SetValue(rejectionField.GetValue<float>() * RuntimeSettings.FlareRejectionMultiplier);
                seeker.gameObject.AddComponent<ModifiedStatsFlag>();
                modified++;
            }

            if (found > 0)
            {
                seekerSweepApplied = true;

                if (modified > 0)
                    Log.Info($"[IR Buff] Adjusted flare rejection on {modified} IRSeeker(s). Multiplier={RuntimeSettings.FlareRejectionMultiplier}.");
                else
                    Log.Info("[IR Buff] IRSeeker(s) were already modified by this mod.");
            }
            else
            {
                MissingMemberLog.WarnOnce(
                    "IRBuff.IRSeekerWaiting",
                    "[IR Buff] No IRSeeker instances found yet. Will retry when another WeaponManager awakens.");
            }
        }
    }



    // ========================================================================
    // MMR-S3 (AAM1) max turn rate patch.
    // Searches all loaded GameObjects named AAM1 and applies maxTurnRate only
    // to those that contain a Missile component. This avoids assuming a fixed
    // AAM1/Missile child path.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class MMRS3MaxTurnRatePatch
    {
        private const string AAM1Name = "AAM1";
        private static bool applied;

        public static void Postfix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("MMR-S3 max turn rate patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (applied)
                return;

            try
            {
                applied = TryApply();
            }
            catch (Exception ex)
            {
                Log.Exception("MMR-S3 max turn rate patch", ex);
            }
        }

        private static bool TryApply()
        {
            HashSet<Missile> processed = new HashSet<Missile>();

            int aam1Objects = 0;
            int prefabMembers = 0;
            int prefabChanged = 0;
            int instanceMembers = 0;
            int instanceChanged = 0;

            foreach (GameObject gameObject in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (gameObject == null)
                    continue;

                if (ObjectNameUtility.RemoveCloneSuffix(gameObject.name) != AAM1Name)
                    continue;

                aam1Objects++;

                Missile[] missiles = gameObject.GetComponentsInChildren<Missile>(true);
                if (missiles == null || missiles.Length == 0)
                    continue;

                GameObject rootObject = gameObject;
                if (gameObject.transform != null && gameObject.transform.root != null)
                    rootObject = gameObject.transform.root.gameObject;

                bool isPrefabAsset = ObjectNameUtility.IsPrefabAsset(rootObject);

                foreach (Missile missile in missiles)
                {
                    if (missile == null || missile.gameObject == null)
                        continue;

                    if (!processed.Add(missile))
                        continue;

                    if (TrySetMaxTurnRate(missile, out bool wasChanged))
                    {
                        if (isPrefabAsset)
                        {
                            prefabMembers++;
                            if (wasChanged) prefabChanged++;
                        }
                        else
                        {
                            instanceMembers++;
                            if (wasChanged) instanceChanged++;
                        }
                    }
                }
            }

            foreach (Missile missile in Resources.FindObjectsOfTypeAll<Missile>())
            {
                if (missile == null || missile.gameObject == null)
                    continue;

                if (!ObjectNameUtility.IsUnderNamedObject(missile.gameObject, AAM1Name))
                    continue;

                if (!processed.Add(missile))
                    continue;

                GameObject rootObject = missile.gameObject;
                if (missile.transform != null && missile.transform.root != null)
                    rootObject = missile.transform.root.gameObject;

                bool isPrefabAsset = ObjectNameUtility.IsPrefabAsset(rootObject);

                if (TrySetMaxTurnRate(missile, out bool wasChanged))
                {
                    if (isPrefabAsset)
                    {
                        prefabMembers++;
                        if (wasChanged) prefabChanged++;
                    }
                    else
                    {
                        instanceMembers++;
                        if (wasChanged) instanceChanged++;
                    }
                }
            }

            if (aam1Objects == 0 && processed.Count == 0)
            {
                MissingMemberLog.WarnOnce(
                    "MMRS3MaxTurnRate.Waiting",
                    "[MMR-S3 Max Turn Rate] No AAM1 objects or Missile components under AAM1 found yet. Will retry when another WeaponManager awakens.");
                return false;
            }

            if (prefabMembers + instanceMembers == 0)
            {
                MissingMemberLog.ErrorOnce(
                    "MMRS3MaxTurnRate.NoUsableMissileMember",
                    $"[MMR-S3 Max Turn Rate] Found {aam1Objects} AAM1 object(s) and {processed.Count} Missile candidate(s), but none had a usable 'maxTurnRate' member.");
                return false;
            }

            if (prefabMembers == 0)
            {
                MissingMemberLog.WarnOnce(
                    "MMRS3MaxTurnRate.PrefabWaiting",
                    "[MMR-S3 Max Turn Rate] Found AAM1 Missile component(s), but no AAM1 prefab asset was modified yet. Will retry when another WeaponManager awakens.");
                return false;
            }

            if (prefabChanged + instanceChanged > 0)
                Log.Info($"[MMR-S3 Max Turn Rate] Set Missile.maxTurnRate to {RuntimeSettings.MMRS3MaxTurnRate} on {prefabChanged} prefab member(s) and {instanceChanged} active instance member(s).");
            else
                Log.Info("[MMR-S3 Max Turn Rate] AAM1 Missile component(s) were already at the configured max turn rate.");

            return true;
        }

        private static bool TrySetMaxTurnRate(Missile missile, out bool changed)
        {
            changed = false;

            Traverse traverse = Traverse.Create(missile);
            Traverse field = traverse.Field("maxTurnRate");

            if (field.FieldExists())
            {
                float current = field.GetValue<float>();
                if (current != RuntimeSettings.MMRS3MaxTurnRate)
                {
                    field.SetValue(RuntimeSettings.MMRS3MaxTurnRate);
                    changed = true;
                }

                return true;
            }

            Traverse property = traverse.Property("maxTurnRate");

            if (property.PropertyExists())
            {
                float current = property.GetValue<float>();
                if (current != RuntimeSettings.MMRS3MaxTurnRate)
                {
                    property.SetValue(RuntimeSettings.MMRS3MaxTurnRate);
                    changed = true;
                }

                return true;
            }

            MissingMemberLog.ErrorOnce(
                "Missile.maxTurnRate.AAM1",
                $"[MMR-S3 Max Turn Rate] Missile component on '{ObjectNameUtility.GetHierarchyPath(missile.gameObject)}' is missing field or property 'maxTurnRate'.");

            return false;
        }
    }



    // ========================================================================
    // SARH lock persistence.
    // Uses shared SarhMissileMatcher logic.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class SARHLockPersistencePatch
    {
        private static bool appliedR9;
        private static bool appliedRAM45;

        public static void Postfix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("SARH lock persistence patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableR9LockPersistenceBuff && !RuntimeSettings.EnableRAM45LockPersistenceBuff)
                return;

            try
            {
                if (RuntimeSettings.EnableR9LockPersistenceBuff && !appliedR9)
                {
                    appliedR9 = Apply(
                        "R9",
                        SarhMissileMatcher.R9RootName,
                        RuntimeSettings.R9LockPersistenceValue,
                        SarhMissileMatcher.IsR9);
                }

                if (RuntimeSettings.EnableRAM45LockPersistenceBuff && !appliedRAM45)
                {
                    appliedRAM45 = Apply(
                        "RAM-45",
                        SarhMissileMatcher.RAM45RootName,
                        RuntimeSettings.RAM45LockPersistenceValue,
                        SarhMissileMatcher.IsRAM45);
                }
            }
            catch (Exception ex)
            {
                Log.Exception("SARH lock persistence", ex);
            }
        }

        private static bool Apply(string label, string rootName, float value, Func<GameObject, bool> matcher)
        {
            int found = 0;
            int modified = 0;

            foreach (SARHSeeker seeker in Resources.FindObjectsOfTypeAll<SARHSeeker>())
            {
                if (seeker == null)
                    continue;

                if (!matcher(seeker.gameObject))
                    continue;

                found++;

                if (seeker.GetComponent<ModifiedStatsFlag>() != null)
                    continue;

                Traverse field = Traverse.Create(seeker).Field("lockPersistence");

                if (!field.FieldExists())
                {
                    MissingMemberLog.ErrorOnce(
                        $"SARHSeeker.lockPersistence.{label}",
                        $"[SARH Persistence] {label} seeker on '{ObjectNameUtility.GetHierarchyPath(seeker.gameObject)}' is missing field 'lockPersistence'.");
                    continue;
                }

                field.SetValue(value);
                seeker.gameObject.AddComponent<ModifiedStatsFlag>();
                modified++;
            }

            if (found > 0)
            {
                if (modified > 0)
                    Log.Info($"[SARH Persistence] Applied {label} lock persistence {value} to {modified} seeker(s).");
                else
                    Log.Info($"[SARH Persistence] {label} seeker(s) were already modified by this mod.");

                return true;
            }

            MissingMemberLog.WarnOnce(
                $"SARHPersistence.{label}.Waiting",
                $"[SARH Persistence] No {label} seekers under '{rootName}' found yet. Will retry when another WeaponManager awakens.");

            return false;
        }
    }



    // ========================================================================
    // SARH relock controller.
    // This component lives on the seeker and retries lost SARH tracking.
    // ========================================================================
    public class SARHRelockController : MonoBehaviour
    {
        private SARHSeeker seeker;
        private Traverse seekerTraverse;

        private Traverse targetTransformField;
        private Traverse targetUnitField;
        private Traverse timeWithoutTrackField;
        private Traverse lastTrackingCheckField;
        private Traverse jamAccumulationField;
        private Traverse jamToleranceField;
        private Traverse missileField;

        private Missile cachedMissile;

        private float relockDelay;
        private int maxAttempts;
        private int attemptsUsed;
        private float remainingDelay;
        private bool waitingForRelock;
        private bool initialized;
        private bool initializationFailed;

        public void Setup(SARHSeeker newSeeker, float delay, int attempts)
        {
            if (newSeeker == null)
            {
                Log.Error("[SARH Relock] Setup called with null SARHSeeker. Component will be destroyed.");
                Destroy(this);
                return;
            }

            seeker = newSeeker;
            relockDelay = Mathf.Max(0f, delay);
            maxAttempts = Mathf.Max(0, attempts);
            attemptsUsed = 0;
            waitingForRelock = false;
            remainingDelay = 0f;
            initialized = false;
            initializationFailed = false;
            cachedMissile = null;

            seekerTraverse = Traverse.Create(seeker);

            InitializeFieldReferences();
            ValidateFieldReferences();
        }

        private void InitializeFieldReferences()
        {
            targetTransformField = GetFieldOrProperty("targetTransform");
            targetUnitField = GetFieldOrProperty("targetUnit");
            timeWithoutTrackField = GetFieldOrProperty("timeWithoutTrack");
            lastTrackingCheckField = GetFieldOrProperty("lastTrackingCheck");
            jamAccumulationField = GetFieldOrProperty("jamAccumulation");
            jamToleranceField = GetFieldOrProperty("jamTolerance");
            missileField = GetFieldOrProperty("missile");
        }

        private Traverse GetFieldOrProperty(string name)
        {
            Traverse field = seekerTraverse.Field(name);
            if (field.FieldExists())
                return field;

            Traverse property = seekerTraverse.Property(name);
            if (property.PropertyExists())
                return property;

            return null;
        }

        private void ValidateFieldReferences()
        {
            if (targetTransformField == null || targetUnitField == null)
            {
                initializationFailed = true;

                Log.Error(
                    "[SARH Relock] Missing required field(s) on " +
                    $"'{ObjectNameUtility.GetHierarchyPath(seeker.gameObject)}'. " +
                    $"targetTransform={(targetTransformField != null)}, targetUnit={(targetUnitField != null)}. Relock disabled.");

                return;
            }

            if (timeWithoutTrackField == null)
            {
                MissingMemberLog.WarnOnce(
                    "SARHRelock.timeWithoutTrack",
                    "[SARH Relock] Optional field 'timeWithoutTrack' is missing. Relock may not reset tracking timers correctly.");
            }

            if (lastTrackingCheckField == null)
            {
                MissingMemberLog.WarnOnce(
                    "SARHRelock.lastTrackingCheck",
                    "[SARH Relock] Optional field 'lastTrackingCheck' is missing. Relock may not reset tracking checks correctly.");
            }

            if (jamAccumulationField == null)
            {
                MissingMemberLog.WarnOnce(
                    "SARHRelock.jamAccumulation",
                    "[SARH Relock] Optional field 'jamAccumulation' is missing. Relock will not decay jam accumulation.");
            }

            if (jamToleranceField == null)
            {
                MissingMemberLog.WarnOnce(
                    "SARHRelock.jamTolerance",
                    "[SARH Relock] Optional field 'jamTolerance' is missing. Relock will use a default tolerance for jam decay.");
            }

            if (missileField == null)
            {
                MissingMemberLog.WarnOnce(
                    "SARHRelock.missile",
                    "[SARH Relock] Optional field 'missile' is missing. Relock may not detect active missile lock correctly.");
            }
        }

        private void Update()
        {
            if (seeker == null)
            {
                Destroy(this);
                return;
            }

            if (initializationFailed)
                return;

            if (!initialized)
            {
                initialized = true;
                return;
            }

            try
            {
                UpdateRelock();
            }
            catch (Exception ex)
            {
                initializationFailed = true;
                Log.Exception("SARH Relock controller", ex);
            }
        }

        private void UpdateRelock()
        {
            Missile missile = GetMissile();

            if (missile != null && missile.seekerMode == Missile.SeekerMode.activeLock)
            {
                attemptsUsed = 0;
                waitingForRelock = false;
                remainingDelay = 0f;
                return;
            }

            Transform currentTargetTransform = targetTransformField?.GetValue<Transform>();
            Unit currentTargetUnit = targetUnitField?.GetValue<Unit>();

            if (currentTargetUnit == null || currentTargetTransform != null)
            {
                waitingForRelock = false;
                remainingDelay = 0f;
                return;
            }

            if (!waitingForRelock)
            {
                if (maxAttempts == 0 || attemptsUsed < maxAttempts)
                {
                    waitingForRelock = true;
                    remainingDelay = relockDelay;
                }

                return;
            }

            DecayJam(Time.deltaTime);

            remainingDelay -= Time.deltaTime;
            if (remainingDelay <= 0f)
                TryRelock();
        }

        private void TryRelock()
        {
            attemptsUsed++;

            DecayJam(Mathf.Max(Time.deltaTime, 1f));

            Unit targetUnit = targetUnitField?.GetValue<Unit>();
            if (targetUnit == null || targetUnit.disabled)
            {
                waitingForRelock = false;
                return;
            }

            Transform newTargetTransform = targetUnit.GetRandomPart();
            if (newTargetTransform == null)
            {
                if (maxAttempts == 0 || attemptsUsed < maxAttempts)
                    remainingDelay = relockDelay;
                else
                    waitingForRelock = false;

                MissingMemberLog.WarnOnce(
                    "SARHRelock.NoRandomPart",
                    "[SARH Relock] Target unit exists but GetRandomPart() returned null. Relock attempt skipped.");

                return;
            }

            targetTransformField?.SetValue(newTargetTransform);
            timeWithoutTrackField?.SetValue(0f);
            lastTrackingCheckField?.SetValue(0f);

            waitingForRelock = false;
        }

        private void DecayJam(float deltaTime)
        {
            if (jamAccumulationField == null)
                return;

            float jam = jamAccumulationField.GetValue<float>();
            if (jam <= 0f)
                return;

            float tolerance = jamToleranceField?.GetValue<float>() ?? 0.1f;

            jam -= Mathf.Max(jam, 0.2f) * Mathf.Max(tolerance, 0.1f) * deltaTime;
            jamAccumulationField.SetValue(Mathf.Clamp01(jam));
        }

        private Missile GetMissile()
        {
            if (cachedMissile != null)
                return cachedMissile;

            if (missileField != null)
                cachedMissile = missileField.GetValue<Missile>();

            return cachedMissile;
        }
    }



    // ========================================================================
    // SARH relock patch.
    // Uses shared SarhMissileMatcher logic.
    // ========================================================================
    [HarmonyPatch(typeof(SARHSeeker), "Initialize", new Type[] { typeof(Unit), typeof(GlobalPosition) })]
    public static class SARHRelockPatch
    {
        public static void Postfix(SARHSeeker __instance, Unit target)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("SARH relock patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (__instance == null || target == null)
                return;

            try
            {
                bool isR9 = SarhMissileMatcher.IsR9(__instance.gameObject);
                bool isRAM45 = SarhMissileMatcher.IsRAM45(__instance.gameObject);

                if (!isR9 && !isRAM45)
                    return;

                float delay;
                int attempts;

                if (isR9)
                {
                    if (!RuntimeSettings.EnableR9SARHRelock)
                        return;

                    delay = RuntimeSettings.R9SARHRelockDelay;
                    attempts = RuntimeSettings.R9SARHRelockAttempts;
                }
                else
                {
                    if (!RuntimeSettings.EnableRAM45SARHRelock)
                        return;

                    delay = RuntimeSettings.RAM45SARHRelockDelay;
                    attempts = RuntimeSettings.RAM45SARHRelockAttempts;
                }

                SARHRelockController controller = __instance.GetComponent<SARHRelockController>();
                if (controller == null)
                    controller = __instance.gameObject.AddComponent<SARHRelockController>();

                controller.Setup(__instance, delay, attempts);
            }
            catch (Exception ex)
            {
                Log.Exception("SARH relock patch", ex);
            }
        }
    }



    // ========================================================================
    // Cruise missile RCS patch.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class CruiseMissileRCSPatch
    {
        private sealed class RcsTarget
        {
            public string Name;
            public string Label;
            public Func<float> Value;
            public bool Applied;
        }

        private static readonly List<RcsTarget> Targets = new List<RcsTarget>
        {
            new RcsTarget { Name = "CruiseMissile1", Label = "ALM-C450", Value = () => RuntimeSettings.ALMC450RCS },
            new RcsTarget { Name = "AShM2", Label = "AGM-99", Value = () => RuntimeSettings.AGM99RCS },
            new RcsTarget { Name = "AShM1", Label = "AShM-300", Value = () => RuntimeSettings.AShM300RCS },
            new RcsTarget { Name = "CruiseMissile20kt", Label = "ALND-4 (20kt)", Value = () => RuntimeSettings.ALND420ktRCS }
        };

        private static bool allApplied;

        public static void Postfix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Cruise missile RCS patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (allApplied)
                return;

            try
            {
                foreach (RcsTarget target in Targets)
                {
                    if (target.Applied)
                        continue;

                    int modified = Apply(target.Name, target.Value());

                    if (modified > 0)
                    {
                        target.Applied = true;
                        Log.Info($"[Cruise RCS] Set {target.Label} ('{target.Name}') radarSize to {target.Value()}.");
                    }
                    else
                    {
                        MissingMemberLog.WarnOnce(
                            $"CruiseRCS.{target.Name}.Waiting",
                            $"[Cruise RCS] No MissileDefinition named '{target.Name}' found yet. Will retry when another WeaponManager awakens.");
                    }
                }

                allApplied = Targets.All(t => t.Applied);
            }
            catch (Exception ex)
            {
                Log.Exception("Cruise missile RCS patch", ex);
            }
        }

        private static int Apply(string cleanName, float value)
        {
            int modified = 0;

            foreach (MissileDefinition definition in Resources.FindObjectsOfTypeAll<MissileDefinition>())
            {
                if (definition == null)
                    continue;

                if (ObjectNameUtility.RemoveCloneSuffix(definition.name) != cleanName)
                    continue;

                Traverse traverse = Traverse.Create(definition);

                Traverse field = traverse.Field("radarSize");
                if (field.FieldExists())
                {
                    field.SetValue(value);
                    modified++;
                    continue;
                }

                Traverse property = traverse.Property("radarSize");
                if (property.PropertyExists())
                {
                    property.SetValue(value);
                    modified++;
                    continue;
                }

                MissingMemberLog.ErrorOnce(
                    $"MissileDefinition.radarSize.{cleanName}",
                    $"[Cruise RCS] MissileDefinition '{cleanName}' is missing field or property 'radarSize'.");
            }

            return modified;
        }
    }



    // ========================================================================
    // ARH seeker loft factor patch.
    // Applies configured loftAmount to Scythe (AAM2) and Scimitar (AAM4).
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class ARHSeekerLoftPatch
    {
        private const string ScytheRootName = "AAM2";
        private const string ScimitarRootName = "AAM4";

        private static bool appliedScythe;
        private static bool appliedScimitar;

        public static void Postfix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("ARH seeker loft patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableScytheLoftFactor && !RuntimeSettings.EnableScimitarLoftFactor)
                return;

            try
            {
                if (RuntimeSettings.EnableScytheLoftFactor && !appliedScythe)
                {
                    appliedScythe = Apply(
                        "Scythe",
                        ScytheRootName,
                        RuntimeSettings.ScytheLoftFactorValue);
                }

                if (RuntimeSettings.EnableScimitarLoftFactor && !appliedScimitar)
                {
                    appliedScimitar = Apply(
                        "Scimitar",
                        ScimitarRootName,
                        RuntimeSettings.ScimitarLoftFactorValue);
                }
            }
            catch (Exception ex)
            {
                Log.Exception("ARH seeker loft patch", ex);
            }
        }

        private static bool Apply(string label, string rootName, float value)
        {
            int found = 0;
            int modified = 0;

            foreach (ARHSeeker seeker in Resources.FindObjectsOfTypeAll<ARHSeeker>())
            {
                if (seeker == null)
                    continue;

                if (!ObjectNameUtility.IsUnderNamedObject(seeker.gameObject, rootName))
                    continue;

                found++;

                Traverse traverse = Traverse.Create(seeker);

                Traverse field = traverse.Field("loftAmount");
                if (field.FieldExists())
                {
                    field.SetValue(value);
                    modified++;
                    continue;
                }

                Traverse property = traverse.Property("loftAmount");
                if (property.PropertyExists())
                {
                    property.SetValue(value);
                    modified++;
                    continue;
                }

                MissingMemberLog.ErrorOnce(
                    $"ARHSeeker.loftAmount.{label}",
                    $"[ARH Loft] {label} seeker on '{ObjectNameUtility.GetHierarchyPath(seeker.gameObject)}' is missing field or property 'loftAmount'.");
            }

            if (found == 0)
            {
                MissingMemberLog.WarnOnce(
                    $"ARHLoft.{label}.Waiting",
                    $"[ARH Loft] No ARHSeeker under '{rootName}' found yet. Will retry when another WeaponManager awakens.");

                return false;
            }

            if (modified > 0)
                Log.Info($"[ARH Loft] Set {label} ('{rootName}') loftAmount to {value} on {modified} seeker(s).");
            else
                Log.Info($"[ARH Loft] {label} ('{rootName}') seeker(s) were already processed by this mod.");

            return true;
        }
    }



    // ========================================================================
    // SAH-46 Chicane proxy gun patch.
    // Targets the gun object inside the Chicane cockpit turret:
    //   AttackHelo1/cockpit_R/cockpit_F/turretMount/turret/gun
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class ProxyGunPatch
    {
        private const string AttackHeloRoot = "AttackHelo1";
        private const string GunChildPath = "cockpit_R/cockpit_F/turretMount/turret/gun";
        private static bool applied;

        public static void Postfix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Chicane proxy gun patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableChicaneProxyGun || applied)
                return;

            try
            {
                applied = TryApplyProxyGun();
            }
            catch (Exception ex)
            {
                Log.Exception("Chicane proxy gun patch", ex);
            }
        }

        private static bool TryApplyProxyGun()
        {
            bool foundAnyAircraft = false;
            bool fixedAny = false;

            foreach (WeaponManager weaponManager in Resources.FindObjectsOfTypeAll<WeaponManager>())
            {
                if (weaponManager?.transform?.root == null)
                    continue;

                string rootName = ObjectNameUtility.RemoveCloneSuffix(weaponManager.transform.root.name);
                if (!rootName.Contains(AttackHeloRoot))
                    continue;

                foundAnyAircraft = true;

                Transform gunTransform = weaponManager.transform.root.Find(GunChildPath);
                if (gunTransform == null)
                {
                    MissingMemberLog.ErrorOnce(
                        $"ProxyGun.PathMissing|{rootName}",
                        $"[Proxy Gun] '{rootName}' does not contain gun path '{GunChildPath}'. Expected '{AttackHeloRoot}/{GunChildPath}'.");
                    continue;
                }

                if (TrySetProximityTimer(gunTransform.gameObject))
                    fixedAny = true;
            }

            if (!foundAnyAircraft)
            {
                MissingMemberLog.WarnOnce(
                    "ProxyGun.Waiting",
                    $"[Proxy Gun] No {AttackHeloRoot} WeaponManager found yet. Will retry when another WeaponManager awakens.");

                return false;
            }

            return fixedAny;
        }

        private static bool TrySetProximityTimer(GameObject gunObject)
        {
            if (gunObject == null)
                return false;

            Component gunComponent = GetGunComponent(gunObject);
            if (gunComponent == null)
            {
                MissingMemberLog.ErrorOnce(
                    $"ProxyGun.ComponentMissing|{ObjectNameUtility.GetHierarchyPath(gunObject)}",
                    $"[Proxy Gun] '{ObjectNameUtility.GetHierarchyPath(gunObject)}' has no component named 'Gun'.");

                return false;
            }

            Traverse gunTraverse = Traverse.Create(gunComponent);
            Traverse field = gunTraverse.Field("proximityTimer");

            if (field.FieldExists())
            {
                bool currentValue = field.GetValue<bool>();
                if (!currentValue)
                {
                    field.SetValue(true);
                    Log.Info($"[Proxy Gun] Set Gun.proximityTimer=true on '{ObjectNameUtility.GetHierarchyPath(gunObject)}'.");
                }

                return true;
            }

            Traverse property = gunTraverse.Property("proximityTimer");

            if (property.PropertyExists())
            {
                bool currentValue = property.GetValue<bool>();
                if (!currentValue)
                {
                    property.SetValue(true);
                    Log.Info($"[Proxy Gun] Set Gun.proximityTimer=true on '{ObjectNameUtility.GetHierarchyPath(gunObject)}'.");
                }

                return true;
            }

            MissingMemberLog.ErrorOnce(
                $"ProxyGun.proximityTimer|{ObjectNameUtility.GetHierarchyPath(gunObject)}",
                $"[Proxy Gun] The Gun component on '{ObjectNameUtility.GetHierarchyPath(gunObject)}' is missing field or property 'proximityTimer'.");

            return false;
        }

        private static Component GetGunComponent(GameObject gunObject)
        {
            if (gunObject == null)
                return null;

            foreach (Component component in gunObject.GetComponents<Component>())
            {
                if (component == null)
                    continue;

                if (component.GetType().Name == "Gun")
                    return component;
            }

            return null;
        }
    }



    // ========================================================================
    // EW-25 Medusa laser power draw patch.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class MedusaLaserPatch
    {
        private static bool applied;

        public static void Postfix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
            {
                Log.Error("Medusa laser patch ran before RuntimeSettings.Capture. This patch will be skipped.");
                return;
            }

            if (!RuntimeSettings.EnableMedusaLaserBuff || applied)
                return;

            try
            {
                applied = TryApply();
            }
            catch (Exception ex)
            {
                Log.Exception("Medusa laser patch", ex);
            }
        }

        private static bool TryApply()
        {
            int laserObjects = 0;
            int powerFields = 0;
            int modified = 0;

            foreach (GameObject gameObject in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (gameObject == null || !gameObject.name.Contains("Laser_EW1"))
                    continue;

                laserObjects++;

                foreach (MonoBehaviour component in gameObject.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (component == null)
                        continue;

                    Traverse powerField = Traverse.Create(component).Field("power");
                    if (!powerField.FieldExists())
                        continue;

                    powerFields++;

                    if (component.gameObject.GetComponent<ModifiedStatsFlag>() != null)
                        continue;

                    powerField.SetValue(RuntimeSettings.MedusaLaserPowerDraw);
                    component.gameObject.AddComponent<ModifiedStatsFlag>();
                    modified++;
                }
            }

            if (laserObjects == 0)
            {
                MissingMemberLog.WarnOnce(
                    "MedusaLaser.Waiting",
                    "[Medusa Laser] No Laser_EW1 objects found yet. Will retry when another WeaponManager awakens.");

                return false;
            }

            if (powerFields == 0)
            {
                MissingMemberLog.ErrorOnce(
                    "MedusaLaser.PowerMissing",
                    "[Medusa Laser] Found Laser_EW1 object(s), but no MonoBehaviour with a 'power' field.");

                return false;
            }

            if (modified > 0)
                Log.Info($"[Medusa Laser] Set laser power draw to {RuntimeSettings.MedusaLaserPowerDraw} on {modified} component(s).");

            return true;
        }
    }



    // ========================================================================
    // Runtime blueprint rule used by the removal system.
    // Matching is intentionally exact:
    //   - The cleaned aircraft root name must exactly equal ExactRootName.
    //   - The weapon option identifier must exactly equal one ExactBlueprintKey.
    // No substring matching or deeper hierarchy searching is performed.
    // ========================================================================
    internal sealed class BlueprintWeaponRule
    {
        public string ExactRootName;
        public string DisplayName;
        public bool Enabled;
        public string[] ExactBlueprintKeys;
        public int[] HardpointSets;

        public bool MatchesAircraft(string rootName)
        {
            if (string.IsNullOrEmpty(ExactRootName) || string.IsNullOrEmpty(rootName))
                return false;

            // Exact clean root name only. No Contains, no fallback, no guessing.
            return string.Equals(ExactRootName, rootName, StringComparison.Ordinal);
        }

        public bool MatchesWeaponOption(object weaponOption)
        {
            if (BlueprintRemovalReflection.IsNull(weaponOption) || ExactBlueprintKeys == null)
                return false;

            List<string> identifiers = BlueprintRemovalReflection.GetExactIdentifiers(weaponOption);
            return ExactBlueprintKeys.Any(key => identifiers.Any(id => string.Equals(id, key, StringComparison.Ordinal)));
        }
    }



    // ========================================================================
    // Reflection helper for blueprint weapon option removal.
    // This helper is intentionally narrow:
    //   - It looks directly for HardpointSet.weaponOptions.
    //   - It removes matching entries from that collection.
    //   - It does not recursively search nested weapon/mount/option objects.
    // ========================================================================
    internal static class BlueprintRemovalReflection
    {
        private const BindingFlags Flags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private static readonly string[] WeaponOptionsMemberNames =
        {
            "weaponOptions",
            "WeaponOptions"
        };

        private static readonly string[] IdentifierMemberNames =
        {
            "blueprintKey",
            "jsonKey",
            "key",
            "id",
            "name"
        };

        public static bool IsNull(object obj)
        {
            return obj == null || (obj is UnityEngine.Object unityObject && unityObject == null);
        }

        public static List<string> GetExactIdentifiers(object obj)
        {
            List<string> identifiers = new List<string>();

            if (IsNull(obj))
                return identifiers;

            if (obj is string directString)
                AddIdentifier(identifiers, directString);

            if (obj is Component component && component.gameObject != null)
                AddIdentifier(identifiers, component.gameObject.name);

            if (obj is UnityEngine.Object unityObject)
                AddIdentifier(identifiers, unityObject.name);

            foreach (string memberName in IdentifierMemberNames)
            {
                if (!TryGet(obj, memberName, out object value) || IsNull(value))
                    continue;

                if (value is string stringValue)
                {
                    AddIdentifier(identifiers, stringValue);
                }
                else if (value is UnityEngine.Object valueUnityObject)
                {
                    AddIdentifier(identifiers, valueUnityObject.name);
                }
            }

            return identifiers;
        }

        public static bool TryRemoveWeaponOptions(
            object hardpointSet,
            Func<object, bool> matcher,
            out int removedCount,
            out string failure)
        {
            removedCount = 0;
            failure = null;

            if (IsNull(hardpointSet))
            {
                failure = "hardpoint set is null";
                return false;
            }

            if (matcher == null)
            {
                failure = "matcher is null";
                return false;
            }

            FieldInfo field;
            PropertyInfo property;
            object collection;

            if (!TryGetWeaponOptionsMember(hardpointSet, out field, out property, out collection))
            {
                failure = "missing weaponOptions member";
                return false;
            }

            if (IsNull(collection))
            {
                failure = "weaponOptions member is null";
                return false;
            }

            if (collection is Array array)
            {
                List<object> kept = new List<object>();

                foreach (object item in array)
                {
                    if (!IsNull(item) && matcher(item))
                        removedCount++;
                    else
                        kept.Add(item);
                }

                if (removedCount == 0)
                    return true;

                Type elementType = array.GetType().GetElementType() ?? typeof(object);
                Array newArray = Array.CreateInstance(elementType, kept.Count);

                for (int i = 0; i < kept.Count; i++)
                    newArray.SetValue(kept[i], i);

                return TrySetWeaponOptionsMember(hardpointSet, field, property, newArray, out failure);
            }

            if (collection is IList list)
            {
                if (list.IsReadOnly || list.IsFixedSize)
                {
                    failure = $"weaponOptions list type '{collection.GetType().Name}' is read-only or fixed-size";
                    return false;
                }

                for (int i = list.Count - 1; i >= 0; i--)
                {
                    object item = list[i];

                    if (IsNull(item) || !matcher(item))
                        continue;

                    list.RemoveAt(i);
                    removedCount++;
                }

                return true;
            }

            failure = $"weaponOptions member type '{collection.GetType().Name}' is not an IList or Array";
            return false;
        }

        private static bool TryGetWeaponOptionsMember(
            object target,
            out FieldInfo field,
            out PropertyInfo property,
            out object value)
        {
            field = null;
            property = null;
            value = null;

            foreach (string memberName in WeaponOptionsMemberNames)
            {
                for (Type type = target.GetType(); type != null && type != typeof(object); type = type.BaseType)
                {
                    field = type.GetField(memberName, Flags);
                    if (field != null)
                    {
                        value = field.GetValue(target);
                        return true;
                    }

                    property = type.GetProperty(memberName, Flags);
                    if (property != null && property.CanRead)
                    {
                        value = property.GetValue(target);
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TrySetWeaponOptionsMember(
            object target,
            FieldInfo field,
            PropertyInfo property,
            object newValue,
            out string failure)
        {
            failure = null;

            try
            {
                if (field != null)
                {
                    field.SetValue(target, newValue);
                    return true;
                }

                if (property != null && property.CanWrite)
                {
                    property.SetValue(target, newValue);
                    return true;
                }

                failure = "weaponOptions member is read-only";
                return false;
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                return false;
            }
        }

        private static bool TryGet(object target, string memberName, out object value)
        {
            value = null;

            if (IsNull(target))
                return false;

            for (Type type = target.GetType(); type != null && type != typeof(object); type = type.BaseType)
            {
                FieldInfo field = type.GetField(memberName, Flags);
                if (field != null)
                {
                    value = field.GetValue(target);
                    return true;
                }

                PropertyInfo property = type.GetProperty(memberName, Flags);
                if (property != null && property.CanRead)
                {
                    value = property.GetValue(target);
                    return true;
                }
            }

            return false;
        }

        private static void AddIdentifier(List<string> list, string identifier)
        {
            if (string.IsNullOrEmpty(identifier))
                return;

            string clean = ObjectNameUtility.RemoveCloneSuffix(identifier).Trim();

            if (!string.IsNullOrEmpty(clean) && !list.Contains(clean))
                list.Add(clean);
        }
    }



    // ========================================================================
    // Blueprint weapon removal system.
    // Runs when any scene is loaded and scans all loaded memory, including
    // prefab assets. It removes disabled blueprint options from
    // HardpointSet.weaponOptions instead of setting a disabled bool.
    //
    // The sweep runs on MainMenu AND on the first non-MainMenu scene load.
    // This is critical because Blueprinter loads AFTER BVR in the plugin
    // order, so the MainMenu sweep may fire before Blueprinter has applied
    // its patches. The GameWorld scene sweep catches this case.
    //
    // This system is event-driven. It does not poll.
    // ========================================================================
    internal static class BlueprintWeaponRemovalSystem
    {
        private static bool initialized;
        private static bool sweepSucceeded;
        private static List<BlueprintWeaponRule> rules = new List<BlueprintWeaponRule>();
        private static readonly HashSet<string> removedLogKeys = new HashSet<string>();
        private static readonly HashSet<string> diagnosticLogKeys = new HashSet<string>();

        public static List<BlueprintWeaponRule> Rules => rules;
        public static HashSet<string> DiagnosticLogKeys => diagnosticLogKeys;

        public static bool IsWeaponMountDisabled(WeaponManager weaponManager, object weaponMount)
        {
            if (weaponManager == null || weaponMount == null)
                return false;

            string rootName = ObjectNameUtility.GetCleanRootName(weaponManager.transform.root?.gameObject ?? weaponManager.gameObject);
            if (string.IsNullOrEmpty(rootName))
                return false;

            List<string> identifiers = BlueprintRemovalReflection.GetExactIdentifiers(weaponMount);

            foreach (BlueprintWeaponRule rule in rules)
            {
                if (rule.Enabled)
                    continue;

                if (!rule.MatchesAircraft(rootName))
                    continue;

                if (rule.ExactBlueprintKeys != null && rule.ExactBlueprintKeys.Any(key => identifiers.Any(id => string.Equals(id, key, StringComparison.Ordinal))))
                {
                    return true;
                }
            }

            return false;
        }

        public static void Initialize(Plugin owner)
        {
            if (initialized)
                return;

            if (owner == null)
            {
                Log.Error("BlueprintWeaponRemovalSystem.Initialize was called with a null plugin instance.");
                return;
            }

            if (!RuntimeSettings.Captured)
            {
                Log.Error("BlueprintWeaponRemovalSystem.Initialize was called before RuntimeSettings.Capture. Blueprint removal will not run.");
                return;
            }

            rules.Clear();

            foreach (BlueprintWeaponDefinition definition in BlueprintWeaponRegistry.Definitions)
            {
                if (definition == null)
                {
                    Log.Error("BlueprintWeaponRegistry contains a null definition. This definition will be skipped.");
                    continue;
                }

                if (string.IsNullOrEmpty(definition.ExactAircraftRootName))
                {
                    Log.Error($"Blueprint definition [{definition.Section}] {definition.Key} is missing ExactAircraftRootName. This definition will be skipped.");
                    continue;
                }

                if (definition.ExactBlueprintKeys == null || definition.ExactBlueprintKeys.Length == 0)
                {
                    Log.Error($"Blueprint definition [{definition.Section}] {definition.Key} is missing ExactBlueprintKeys. This definition will be skipped.");
                    continue;
                }

                rules.Add(new BlueprintWeaponRule
                {
                    ExactRootName = definition.ExactAircraftRootName,
                    DisplayName = definition.Key,
                    Enabled = definition.CachedEnabled,
                    ExactBlueprintKeys = definition.ExactBlueprintKeys,
                    HardpointSets = definition.HardpointSets
                });
            }

            initialized = true;

            SceneManager.sceneLoaded += OnSceneLoaded;

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid())
                ApplyAll($"Active scene '{activeScene.name}' at initialization");

            Log.Info("Blueprint weapon removal system initialized using startup-cached config values. Application is event-driven and does not poll.");
        }

        public static void Shutdown()
        {
            if (!initialized)
                return;

            SceneManager.sceneLoaded -= OnSceneLoaded;
            initialized = false;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!initialized || !scene.IsValid())
                return;

            // Always run on MainMenu (original behavior).
            // Also run on the first non-MainMenu scene if the sweep has not
            // yet succeeded. This is critical because Blueprinter loads AFTER
            // BVR in the plugin order. The MainMenu sweep fires before
            // Blueprinter applies its patches to the prefab assets. By the
            // time the GameWorld scene loads, Blueprinter has finished and
            // the prefab assets contain the blueprint weapon options.
            if (scene.name == "MainMenu" || !sweepSucceeded)
            {
                ApplyAll($"Scene '{scene.name}' loaded");
            }
        }

        private static void ApplyAll(string reason)
        {
            if (!initialized)
                return;

            try
            {
                int found = 0;
                int totalRemoved = 0;

                foreach (WeaponManager weaponManager in Resources.FindObjectsOfTypeAll<WeaponManager>())
                {
                    if (BlueprintRemovalReflection.IsNull(weaponManager))
                        continue;

                    found++;
                    totalRemoved += Apply(weaponManager);
                }

                if (found > 0 && totalRemoved > 0)
                {
                    sweepSucceeded = true;
                }

                if (found == 0)
                {
                    MissingMemberLog.ErrorOnce(
                        "BlueprintWeaponRemoval.NoWeaponManagers",
                        $"[Blueprints] No WeaponManager instances were found during blueprint removal sweep. Reason='{reason}'. Loaded prefab assets and scene objects were both included.");
                }
                else
                {
                    string logKey = $"BlueprintWeaponRemoval.SweepComplete|{reason}";
                    if (diagnosticLogKeys.Add(logKey))
                    {
                        Log.Info($"[Blueprints] Completed blueprint removal sweep. WeaponManagers scanned={found}, options removed={totalRemoved}. Reason='{reason}'.");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Exception($"Blueprint weapon removal ({reason})", ex);
            }
        }

        private static int Apply(WeaponManager weaponManager)
        {
            if (BlueprintRemovalReflection.IsNull(weaponManager) || weaponManager.transform == null)
                return 0;

            string rootName = ObjectNameUtility.GetCleanRootName(weaponManager.transform.root?.gameObject ?? weaponManager.gameObject);
            if (string.IsNullOrEmpty(rootName))
                return 0;

            int totalRemoved = 0;

            foreach (BlueprintWeaponRule rule in rules)
            {
                if (!rule.MatchesAircraft(rootName))
                    continue;

                if (rule.Enabled)
                    continue;

                if (weaponManager.hardpointSets == null)
                {
                    MissingMemberLog.ErrorOnce(
                        $"BlueprintWeaponRemoval.HardpointArrayNull|{rootName}",
                        $"[Blueprints] WeaponManager on '{rootName}' has null hardpointSets.");

                    continue;
                }

                foreach (int hardpointSet in rule.HardpointSets)
                {
                    string removalKey = $"{rootName}|{rule.DisplayName}|{hardpointSet}";

                    if (hardpointSet < 0 || hardpointSet >= weaponManager.hardpointSets.Length)
                    {
                        MissingMemberLog.ErrorOnce(
                            $"BlueprintWeaponRemoval.HardpointOutOfRange|{removalKey}",
                            $"[Blueprints] Hardpoint set {hardpointSet} for '{rule.DisplayName}' on '{rootName}' is out of range. Count={weaponManager.hardpointSets.Length}.");

                        continue;
                    }

                    object hardpoint = weaponManager.hardpointSets[hardpointSet];
                    if (BlueprintRemovalReflection.IsNull(hardpoint))
                    {
                        MissingMemberLog.ErrorOnce(
                            $"BlueprintWeaponRemoval.HardpointNull|{removalKey}",
                            $"[Blueprints] Hardpoint set {hardpointSet} on '{rootName}' is null.");

                        continue;
                    }

                    int removedCount;
                    string failure;

                    if (!BlueprintRemovalReflection.TryRemoveWeaponOptions(hardpoint, rule.MatchesWeaponOption, out removedCount, out failure))
                    {
                        MissingMemberLog.ErrorOnce(
                            $"BlueprintWeaponRemoval.WeaponOptionsFailure|{removalKey}|{failure}",
                            $"[Blueprints] Could not remove '{rule.DisplayName}' from hardpoint set {hardpointSet} on '{rootName}'. Failure: {failure}.");

                        continue;
                    }

                    if (removedCount > 0)
                    {
                        totalRemoved += removedCount;
                        removedLogKeys.Add(removalKey);

                        string logKey = $"BlueprintWeaponRemoval.Removed|{removalKey}";
                        if (diagnosticLogKeys.Add(logKey))
                        {
                            Log.Info($"[Blueprints] Removed {removedCount} '{rule.DisplayName}' option(s) from {rootName} hardpoint set {hardpointSet}.");
                        }
                    }
                    else if (!removedLogKeys.Contains(removalKey))
                    {
                        MissingMemberLog.ErrorOnce(
                            $"BlueprintWeaponRemoval.WeaponMissing|{removalKey}",
                            $"[Blueprints] '{rule.DisplayName}' was not found on '{rootName}' hardpoint set {hardpointSet}. Verify ExactAircraftRootName, ExactBlueprintKeys, and hardpoint set.");
                    }
                }
            }

            return totalRemoved;
        }
    }



    // ========================================================================
    // Blueprint weapon spawn-time enforcement.
    // Hooks WeaponManager.SpawnWeapons Prefix to strip disabled blueprint
    // options from hardpointSets before weapons are spawned. This is a
    // safety net for saved missions or network syncs that force a disabled
    // weapon into the loadout.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
    public static class BlueprintWeaponManagerInitPatch
    {
        public static void Prefix(WeaponManager __instance)
        {
            if (!RuntimeSettings.Captured)
                return;

            if (__instance == null || __instance.transform == null)
                return;

            try
            {
                string rootName = ObjectNameUtility.GetCleanRootName(__instance.transform.root?.gameObject ?? __instance.gameObject);
                if (string.IsNullOrEmpty(rootName))
                    return;

                // Strip from the live instance as a safety net.
                if (__instance.hardpointSets != null)
                {
                    foreach (BlueprintWeaponRule rule in BlueprintWeaponRemovalSystem.Rules)
                    {
                        if (rule.Enabled || !rule.MatchesAircraft(rootName))
                            continue;

                        foreach (int hardpointSetIndex in rule.HardpointSets)
                        {
                            if (hardpointSetIndex < 0 || hardpointSetIndex >= __instance.hardpointSets.Length)
                                continue;

                            object hardpoint = __instance.hardpointSets[hardpointSetIndex];
                            if (BlueprintRemovalReflection.IsNull(hardpoint))
                                continue;

                            int removedCount;
                            string failure;

                            if (BlueprintRemovalReflection.TryRemoveWeaponOptions(hardpoint, rule.MatchesWeaponOption, out removedCount, out failure))
                            {
                                if (removedCount > 0)
                                {
                                    string logKey = $"BlueprintWeaponSpawnStrip.instance|{rootName}|{rule.DisplayName}|{hardpointSetIndex}";
                                    if (BlueprintWeaponRemovalSystem.DiagnosticLogKeys.Add(logKey))
                                    {
                                        Log.Info($"[Blueprints] Removed {removedCount} '{rule.DisplayName}' option(s) from {rootName} hardpoint set {hardpointSetIndex} (SpawnWeapons prefix).");
                                    }
                                }
                            }
                            else if (!string.IsNullOrEmpty(failure))
                            {
                                MissingMemberLog.ErrorOnce(
                                    $"BlueprintWeaponSpawnStrip.Failure|instance|{rootName}|{rule.DisplayName}|{hardpointSetIndex}|{failure}",
                                    $"[Blueprints] Could not remove '{rule.DisplayName}' from {rootName} hardpoint set {hardpointSetIndex} (SpawnWeapons prefix). Failure: {failure}.");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Exception("Blueprint weapon SpawnWeapons prefix", ex);
            }
        }
    }



    // ========================================================================
    // Blueprint weapon loadout enforcement.
    // Prevents disabled blueprint weapons from spawning even if they are
    // present in a saved mission, network sync, or AI fallback loadout.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "LoadHardpointSet")]
    public static class BlueprintWeaponLoadPatch
    {
        public static bool Prefix(WeaponManager __instance, object hardpointSet, object weaponMount)
        {
            if (!RuntimeSettings.Captured)
                return true;

            if (weaponMount == null || hardpointSet == null)
                return true;

            try
            {
                if (BlueprintWeaponRemovalSystem.IsWeaponMountDisabled(__instance, weaponMount))
                {
                    Traverse traverse = Traverse.Create(hardpointSet);
                    traverse.Method("RemoveMounts").GetValue();

                    string mountName = weaponMount is UnityEngine.Object uObj ? uObj.name : weaponMount.ToString();

                    string logKey = $"BlueprintWeaponLoad.Blocked|{mountName}";
                    if (BlueprintWeaponRemovalSystem.DiagnosticLogKeys.Add(logKey))
                    {
                        Log.Info($"[Blueprints] Blocked disabled weapon '{mountName}' from spawning via LoadHardpointSet.");
                    }

                    return false;
                }
            }
            catch (Exception ex)
            {
                Log.Exception("Blueprint weapon LoadHardpointSet prefix", ex);
            }

            return true;
        }
    }



    // ========================================================================
    // Blueprint AI selection enforcement.
    // Postfixes SelectAIAircraftWeapons to ensure the AI never returns a
    // loadout containing disabled blueprint weapons, acting as a final safety net.
    // ========================================================================
    [HarmonyPatch(typeof(WeaponManager), "SelectAIAircraftWeapons")]
    public static class BlueprintAISelectionPatch
    {
        public static void Postfix(WeaponManager __instance, object __result)
        {
            if (!RuntimeSettings.Captured)
                return;

            if (__result == null)
                return;

            try
            {
                Traverse traverse = Traverse.Create(__result);
                Traverse weaponsField = traverse.Field("weapons");

                if (!weaponsField.FieldExists())
                    return;

                object weaponsObj = weaponsField.GetValue();

                if (weaponsObj is System.Collections.IList weaponsList)
                {
                    bool modified = false;

                    for (int i = weaponsList.Count - 1; i >= 0; i--)
                    {
                        object mountObj = weaponsList[i];

                        if (mountObj != null && BlueprintWeaponRemovalSystem.IsWeaponMountDisabled(__instance, mountObj))
                        {
                            weaponsList.RemoveAt(i);
                            modified = true;
                        }
                    }

                    if (modified)
                    {
                        string rootName = ObjectNameUtility.GetCleanRootName(__instance.gameObject);

                        string logKey = $"BlueprintAISelection.Cleaned|{rootName}";
                        if (BlueprintWeaponRemovalSystem.DiagnosticLogKeys.Add(logKey))
                        {
                            Log.Info($"[Blueprints] Removed disabled blueprint weapons from AI loadout selection for '{rootName}'.");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Exception("Blueprint AI selection postfix", ex);
            }
        }
    }
}