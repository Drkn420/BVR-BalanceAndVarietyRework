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

// NOTE: Three blank lines are intentionally kept between distinct code blocks for readability.
//
// ============================================================================
// MAINTENANCE GUIDE
// ============================================================================
//
// 1. New config-driven gameplay features should bind config entries through
//    Plugin.BindRestartRequired. This automatically:
//       - Marks them as restart-required by description and startup caching,
//         while remaining editable in the config manager.
//       - Adds them to the seed/hash system when exportToSeed is true.
//
// 2. New features must read values from RuntimeSettings, not directly from
//    live ConfigEntry values, unless the feature is explicitly designed to
//    support live changes. This mod is intended to require a full restart.
//
// 3. New features must fail loudly. If an expected prefab, component, field,
//    property, or hierarchy path is missing, log an error with enough context
//    to diagnose the issue. Use MissingMemberLog.ErrorOnce or Log.Error.
//
// 4. New Harmony patches must be registered in Plugin.RegisterHarmonyPatches.
//
// 5. New patches should be idempotent. They may run multiple times before the
//    intended Unity objects are loaded, so they should retry safely and only
//    mark themselves applied after success.
//
// ============================================================================
namespace BalanceAndVarietyRework
{
    [BepInPlugin("com.Draken0015.BVR", "Balance and Variety Rework", BaseVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string BaseVersion = "1.2.5";

        // Seed format version is separate from mod version so future seed layout
        // changes can fail loudly instead of silently importing wrong data.
        private const int SeedFormatVersion = 2;
        private const string SeedFormatPrefix = "BVR2";
        private const string SeedPayloadPrefix = "BVRSEED";
        private const string HashPayloadPrefix = "BVRHASH";

        public static Plugin Instance { get; private set; }
        public static string FullVersionWithHash { get; private set; }
        public static List<ConfigEntryBase> AllRegisteredConfigs = new List<ConfigEntryBase>();

        // Static references for config binding and seed export.
        // Runtime gameplay code should use RuntimeSettings instead of reading these live.
        public static ConfigEntry<bool> EnableIRMissilesBuff;
        public static ConfigEntry<float> FlareCountMultiplier;
        public static ConfigEntry<float> FlareRejectionMultiplier;
        public static ConfigEntry<bool> EnableMMRS3MaxTurnRate;
        public static ConfigEntry<float> MMRS3MaxTurnRate;
        public static ConfigEntry<bool> EnableR9LockPersistenceBuff;
        public static ConfigEntry<float> R9LockPersistenceValue;
        public static ConfigEntry<bool> EnableRAM45LockPersistenceBuff;
        public static ConfigEntry<float> RAM45LockPersistenceValue;
        public static ConfigEntry<bool> EnableR9SARHRelock;
        public static ConfigEntry<float> R9SARHRelockDelay;
        public static ConfigEntry<int> R9SARHRelockAttempts;
        public static ConfigEntry<bool> EnableRAM45SARHRelock;
        public static ConfigEntry<float> RAM45SARHRelockDelay;
        public static ConfigEntry<int> RAM45SARHRelockAttempts;
        public static ConfigEntry<bool> EnableExternalRadarSARH;
        public static ConfigEntry<float> ALMC450RCS;
        public static ConfigEntry<float> AGM99RCS;
        public static ConfigEntry<float> AShM300RCS;
        public static ConfigEntry<float> ALND420ktRCS;
        public static ConfigEntry<bool> EnableScytheLoftFactor;
        public static ConfigEntry<float> ScytheLoftFactorValue;
        public static ConfigEntry<bool> EnableScimitarLoftFactor;
        public static ConfigEntry<float> ScimitarLoftFactorValue;
        public static ConfigEntry<bool> EnableDemolitionBombArmor;
        public static ConfigEntry<float> DemolitionBombPierceArmor;
        public static ConfigEntry<float> DemolitionBombBlastArmor;
        public static ConfigEntry<float> DemolitionBombFireArmor;
        public static ConfigEntry<float> DemolitionBombPierceTolerance;
        public static ConfigEntry<float> DemolitionBombBlastTolerance;
        public static ConfigEntry<float> DemolitionBombFireTolerance;
        public static ConfigEntry<float> DemolitionBombOverpressureLimit;
        public static ConfigEntry<bool> EnableChicaneBayPylonSymmetryFix;
        public static ConfigEntry<bool> EnableMedusaLaserBuff;
        public static ConfigEntry<float> MedusaLaserPowerDraw;
        public static ConfigEntry<bool> EnableSpaagSingleMagazine;
        public static ConfigEntry<int> SpaagMagazineCapacity;
        public static ConfigEntry<int> SpaagMagazines;
        public static ConfigEntry<bool> EnableCorvetteSingleMagazine;
        public static ConfigEntry<int> CorvetteCannonMagazineCapacity;
        public static ConfigEntry<int> CorvetteCannonMagazineCount;
        public static ConfigEntry<bool> EnableDynamoRailgunSelfDestructVFX;
        public static ConfigEntry<bool> EnableAnnexArrestingCables;
        public static ConfigEntry<bool> EnableCursorLFDArrestingCables;

        private void Awake()
        {
            Instance = this;
            Log.Info($"BVR - Starting Balance and Variety Rework v{BaseVersion}.");

            BindImportantNotices();
            BindFunctionalConfigs();
            BindBlueprinterWeapons();
            BindCanopyGlass();
            BindCargoCapacities();

            TryImportPendingConfigSeed();

            // Restart-only semantics:
            // Capture all values after seed import so no later runtime config change
            // can affect already initialized systems.
            RuntimeSettings.Capture();

            FinalizeVersionAndHash();
            RegisterHarmonyPatches();

            BlueprintWeaponRemovalSystem.Initialize(this);
            ArrestingCableSystem.Initialize(this);
            ChicaneBayPylonSymmetrySystem.Initialize(this);
            CargoCapacitySystem.Initialize(this);

            Log.Info("BVR - Balance and Variety Rework Mod Loaded!");
        }

        private void OnDestroy()
        {
            BlueprintWeaponRemovalSystem.Shutdown();
            ChicaneBayPylonSymmetrySystem.Shutdown();
            CargoCapacitySystem.Shutdown();
        }

        private ConfigEntry<T> BindAndTrack<T>(
            string section,
            string key,
            T defaultValue,
            string description,
            bool exportToSeed = true,
            ConfigurationManagerAttributes attributes = null)
        {
            if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key))
            {
                Log.Error($"BVR tried to bind a config entry with an invalid section or key. Section='{section}', Key='{key}'.");
            }

            string id = GetConfigId(section, key);
            if (AllRegisteredConfigs.Any(c => GetConfigId(c.Definition.Section, c.Definition.Key) == id))
            {
                Log.Error($"Duplicate tracked config entry detected: [{section}] {key}. Seed/hash export may become unstable.");
            }

            ConfigDescription configDesc = attributes != null
                ? new ConfigDescription(description, null, attributes)
                : new ConfigDescription(description);

            ConfigEntry<T> entry = Config.Bind(section, key, defaultValue, configDesc);

            if (exportToSeed)
                AllRegisteredConfigs.Add(entry);

            return entry;
        }

        private ConfigEntry<T> BindRestartRequired<T>(string section, string key, T defaultValue, string description)
        {
            // Restart-only semantics are enforced by RuntimeSettings.Capture, not by
            // locking the config manager UI. Keep these entries editable so users can
            // change them in-game, then restart to apply the new values.
            return BindAndTrack(
                section,
                key,
                defaultValue,
                description + " Requires a full game restart.",
                true,
                null);
        }

        private void BindImportantNotices()
        {
            BindAndTrack(
                "Important Notices",
                "Restart Required",
                "Changes made here require a full game restart to apply.",
                "Please restart the game after changing any settings.",
                false,
                new ConfigurationManagerAttributes { ReadOnly = true, HideDefaultButton = true, Order = 100 });

            BindAndTrack(
                "Important Notices",
                "Mod Version",
                $"v{BaseVersion}",
                "The currently installed version.",
                false,
                new ConfigurationManagerAttributes { ReadOnly = true, HideDefaultButton = true, Order = 99 });

            BindAndTrack(
                "Important Notices",
                "Current Config Hash",
                "Calculating...",
                "Compare this hash with other players. The hash includes the mod version. If it does not match even after importing a seed, a mod version mismatch is likely.",
                false,
                new ConfigurationManagerAttributes { ReadOnly = true, HideDefaultButton = true, Order = 98 });

            BindAndTrack(
                "Important Notices",
                "Current Config Seed",
                "Calculating...",
                "Copy this seed to share your configuration. The seed includes the mod version and config sections. If an imported seed does not produce the same hash, a mod version mismatch is likely.",
                false,
                new ConfigurationManagerAttributes { ReadOnly = true, HideDefaultButton = true, Order = 97 });

            BindAndTrack(
                "Important Notices",
                "Import Config Seed",
                "",
                "Paste a seed here and restart. The seed is imported during the next startup and does not apply while the current game session is running.",
                false,
                new ConfigurationManagerAttributes { HideDefaultButton = true, Order = 96 });
        }

        private void BindFunctionalConfigs()
        {
            EnableIRMissilesBuff = BindRestartRequired(
                "Missile Balance - IR",
                "Enable IR Missiles Buff",
                true,
                "Master toggle for IR buffs.");

            FlareCountMultiplier = BindRestartRequired(
                "Missile Balance - IR",
                "Flare Count Multiplier",
                2.0f,
                "Multiplies total flares.");

            FlareRejectionMultiplier = BindRestartRequired(
                "Missile Balance - IR",
                "Flare Rejection Multiplier",
                2.0f,
                "Multiplies flare rejection.");

            EnableMMRS3MaxTurnRate = BindRestartRequired(
                "Missile Balance - IR",
                "Enable MMR-S3 Max Turn Rate",
                false,
                "Master toggle for MMR-S3 (AAM1) max turn rate changes.");

            MMRS3MaxTurnRate = BindRestartRequired(
                "Missile Balance - IR",
                "MMR-S3 Max Turn Rate",
                45.0f,
                "Missile.maxTurnRate for the MMR-S3 (AAM1). Vanilla is 180.");

            EnableR9LockPersistenceBuff = BindRestartRequired(
                "Missile Balance - SARH",
                "Enable R9 Lock Persistence",
                true,
                "Master toggle.");

            R9LockPersistenceValue = BindRestartRequired(
                "Missile Balance - SARH",
                "R9 Lock Persistence Value",
                3.0f,
                "Lock persistence duration.");

            EnableRAM45LockPersistenceBuff = BindRestartRequired(
                "Missile Balance - SARH",
                "Enable RAM45 Lock Persistence",
                true,
                "Master toggle.");

            RAM45LockPersistenceValue = BindRestartRequired(
                "Missile Balance - SARH",
                "RAM45 Lock Persistence Value",
                3.0f,
                "Lock persistence duration.");

            EnableR9SARHRelock = BindRestartRequired(
                "Missile Balance - SARH",
                "Enable R9 SARH Relock",
                true,
                "Master toggle.");

            R9SARHRelockDelay = BindRestartRequired(
                "Missile Balance - SARH",
                "R9 SARH Relock Delay",
                3.0f,
                "Delay before relock.");

            R9SARHRelockAttempts = BindRestartRequired(
                "Missile Balance - SARH",
                "R9 SARH Relock Attempts",
                0,
                "0 = infinite.");

            EnableRAM45SARHRelock = BindRestartRequired(
                "Missile Balance - SARH",
                "Enable RAM45 SARH Relock",
                true,
                "Master toggle.");

            RAM45SARHRelockDelay = BindRestartRequired(
                "Missile Balance - SARH",
                "RAM45 SARH Relock Delay",
                3.0f,
                "Delay before relock.");

            RAM45SARHRelockAttempts = BindRestartRequired(
                "Missile Balance - SARH",
                "RAM45 SARH Relock Attempts",
                0,
                "0 = infinite.");

            EnableExternalRadarSARH = BindRestartRequired(
                "Missile Balance - SARH",
                "Enable External Radar SARH Support",
                true,
                "Allows SARH missiles to subscribe to external mounted radars (such as the EW-25 Medusa's Radome). When disabled, SARH missiles fall back to the aircraft's built-in nose radar instead.");

            ALMC450RCS = BindRestartRequired(
                "Missile Balance - Cruise",
                "ALM-C450 RCS",
                0.0005f,
                "Vanilla is 0.005.");

            AGM99RCS = BindRestartRequired(
                "Missile Balance - Cruise",
                "AGM-99 RCS",
                0.008f,
                "Vanilla is 0.008.");

            AShM300RCS = BindRestartRequired(
                "Missile Balance - Cruise",
                "AShM-300 RCS",
                0.005f,
                "Vanilla is 0.005.");

            ALND420ktRCS = BindRestartRequired(
                "Missile Balance - Cruise",
                "ALND-4 (20kt) RCS",
                0.001f,
                "Vanilla is 0.005.");

            EnableScytheLoftFactor = BindRestartRequired(
                "Missile Balance - ARH",
                "Enable Scythe Loft Factor",
                true,
                "Master toggle.");

            ScytheLoftFactorValue = BindRestartRequired(
                "Missile Balance - ARH",
                "Scythe Loft Factor Value",
                0.7f,
                "ARHSeeker.loftAmount for the Scythe (AAM2). Vanilla is 0.7.");

            EnableScimitarLoftFactor = BindRestartRequired(
                "Missile Balance - ARH",
                "Enable Scimitar Loft Factor",
                true,
                "Master toggle.");

            ScimitarLoftFactorValue = BindRestartRequired(
                "Missile Balance - ARH",
                "Scimitar Loft Factor Value",
                0.1f,
                "ARHSeeker.loftAmount for the Scimitar (AAM4). Vanilla is 0.1.");

            EnableDemolitionBombArmor = BindRestartRequired(
                "Demolition Bomb Changes",
                "Enable Demolition Bomb Armor Changes",
                true,
                "Master toggle. Overrides ArmorProperties on the Demolition Bomb (bomb_demolition).");

            DemolitionBombPierceArmor = BindRestartRequired(
                "Demolition Bomb Changes",
                "Pierce Armor",
                1600.0f,
                "ArmorProperties.pierceArmor for the Demolition Bomb (bomb_demolition). Defaults to 80x Piledriver TBM (20). Vanilla is 20.");

            DemolitionBombBlastArmor = BindRestartRequired(
                "Demolition Bomb Changes",
                "Blast Armor",
                4000.0f,
                "ArmorProperties.blastArmor for the Demolition Bomb (bomb_demolition). Defaults to 80x Piledriver TBM (50). Vanilla is 400.");

            DemolitionBombFireArmor = BindRestartRequired(
                "Demolition Bomb Changes",
                "Fire Armor",
                100.0f,
                "ArmorProperties.fireArmor for the Demolition Bomb (bomb_demolition). Defaults to 80x Piledriver TBM (1.25). Vanilla is 3.25.");

            DemolitionBombPierceTolerance = BindRestartRequired(
                "Demolition Bomb Changes",
                "Pierce Tolerance",
                2.0f,
                "ArmorProperties.pierceTolerance for the Demolition Bomb (bomb_demolition). Vanilla is 2.");

            DemolitionBombBlastTolerance = BindRestartRequired(
                "Demolition Bomb Changes",
                "Blast Tolerance",
                1.0f,
                "ArmorProperties.blastTolerance for the Demolition Bomb (bomb_demolition). Vanilla is 1.");

            DemolitionBombFireTolerance = BindRestartRequired(
                "Demolition Bomb Changes",
                "Fire Tolerance",
                0.25f,
                "ArmorProperties.fireTolerance for the Demolition Bomb (bomb_demolition). Vanilla is 0.25.");

            DemolitionBombOverpressureLimit = BindRestartRequired(
                "Demolition Bomb Changes",
                "Overpressure Limit",
                80.0f,
                "ArmorProperties.overpressureLimit for the Demolition Bomb (bomb_demolition). Vanilla is 80.");

            EnableChicaneBayPylonSymmetryFix = BindRestartRequired(
                "SAH-46 Chicane Changes",
                "Enable Bay Pylon Symmetry Fix",
                true,
                "Centers right bay pylon.");

            EnableMedusaLaserBuff = BindRestartRequired(
                "EW-25 Medusa Changes",
                "Enable Laser Buff",
                true,
                "Master toggle.");

            MedusaLaserPowerDraw = BindRestartRequired(
                "EW-25 Medusa Changes",
                "Laser Power Draw Value",
                60.0f,
                "Vanilla is 120.");

            EnableSpaagSingleMagazine = BindRestartRequired(
                "AeroSentry SPAAG Changes",
                "Enable SPAAG Single Magazine Gun",
                true,
                "Master toggle. Consolidates the AeroSentry SPAAG gun ammo into one magazine. Vanilla Gun.magazineCapacity is 25 and Gun.magazines is 40.");

            SpaagMagazineCapacity = BindRestartRequired(
                "AeroSentry SPAAG Changes",
                "SPAAG Gun Magazine Capacity",
                1025,
                "Gun.magazineCapacity for SPAAG1/Turret/gun. Vanilla is 25.");

            SpaagMagazines = BindRestartRequired(
                "AeroSentry SPAAG Changes",
                "SPAAG Gun Magazine Count",
                0,
                "Gun.magazines for SPAAG1/Turret/gun. Vanilla is 40.");

            EnableCorvetteSingleMagazine = BindRestartRequired(
                "Shard Class Corvette Changes",
                "Enable Single Magazine 57mm Cannon",
                true,
                "Master toggle. Consolidates the Shard Class Corvette 57mm cannon ammo into one magazine.");

            CorvetteCannonMagazineCapacity = BindRestartRequired(
                "Shard Class Corvette Changes",
                "Corvette 57mm Cannon Magazine Capacity",
                1206,
                "Gun.magazineCapacity for Corvette1/bow1/turret_F/cannon_F.");

            CorvetteCannonMagazineCount = BindRestartRequired(
                "Shard Class Corvette Changes",
                "Corvette 57mm Cannon Magazine Count",
                0,
                "Gun.magazines for Corvette1/bow1/turret_F/cannon_F.");

            EnableDynamoRailgunSelfDestructVFX = BindRestartRequired(
                "Dynamo Class Destroyer Changes",
                "Enable Railgun Self-Destruct VFX",
                true,
                "Master toggle. Sets the Dynamo railgun's self-destruct effect to explosion_10kg.");

            EnableAnnexArrestingCables = BindRestartRequired(
                "Annex Carrier Changes",
                "Enable Annex Carrier Arresting Cables",
                true,
                "Master toggle. Adds Hyperion Fleet Carrier arresting cables to the Annex Carrier.");

            EnableCursorLFDArrestingCables = BindRestartRequired(
                "Cursor LFD Changes",
                "Enable Cursor LFD Arresting Cables",
                true,
                "Master toggle. Adds Hyperion Fleet Carrier arresting cables to the Cursor LFD.");
        }

        private void BindBlueprinterWeapons()
        {
            foreach (BlueprintWeaponDefinition def in BlueprintWeaponRegistry.Definitions)
            {
                if (def == null)
                {
                    Log.Error("BlueprintWeaponRegistry contains a null definition. This definition will be skipped.");
                    continue;
                }

                def.ConfigEntry = BindRestartRequired(def.Section, def.Key, def.DefaultValue, def.Description);
            }
        }

        private void BindCanopyGlass()
        {
            foreach (CanopyGlassDefinition def in CanopyGlassRegistry.Definitions)
            {
                if (def == null)
                {
                    Log.Error("CanopyGlassRegistry contains a null definition. This definition will be skipped.");
                    continue;
                }

                def.ConfigEntry = BindRestartRequired(def.Section, def.Key, def.DefaultValue, def.Description);
            }
        }

        private void BindCargoCapacities()
        {
            foreach (CargoCapacityDefinition def in CargoCapacityRegistry.Definitions)
            {
                if (def == null)
                {
                    Log.Error("CargoCapacityRegistry contains a null definition. This definition will be skipped.");
                    continue;
                }

                def.EnableConfigEntry = BindRestartRequired(def.Section, def.EnableKey, def.DefaultEnabled, def.EnableDescription);
                def.CapacityConfigEntry = BindRestartRequired(def.Section, def.CapacityKey, def.DefaultMainBayMassLimit, def.CapacityDescription);
            }
        }

        private void TryImportPendingConfigSeed()
        {
            ConfigEntryBase importEntry = Config["Important Notices", "Import Config Seed"];
            if (importEntry == null)
            {
                Log.Error("The 'Import Config Seed' config entry could not be found. Seed import is disabled.");
                return;
            }

            string seed = importEntry.BoxedValue as string;
            if (string.IsNullOrWhiteSpace(seed))
                return;

            Log.Info("BVR - Import Config Seed is present. Attempting import before runtime settings are cached.");

            if (TryImportConfigSeed(seed))
                Log.Info("BVR - Seed imported successfully.");
            else
                Log.Error("BVR - Seed import failed. The seed field will still be cleared to avoid repeating the same failure on every startup.");

            importEntry.BoxedValue = string.Empty;
        }

        private void FinalizeVersionAndHash()
        {
            string hash = GenerateConfigHash();
            string seed = GenerateConfigSeed();

            FullVersionWithHash = $"{BaseVersion}-{hash}";

            SetNoticeValue("Current Config Hash", hash);
            SetNoticeValue("Current Config Seed", seed);
            SetNoticeValue("Mod Version", $"v{BaseVersion}");

            Config.Save();

            Log.Info($"BVR - Config hash '{hash}' generated for mod version '{BaseVersion}'.");
        }

        private void SetNoticeValue(string key, string value)
        {
            ConfigEntryBase entry = Config["Important Notices", key];
            if (entry == null)
            {
                Log.Error($"Could not find Important Notice config key '{key}'.");
                return;
            }

            entry.BoxedValue = value;
        }

        private void RegisterHarmonyPatches()
        {
            Type[] patchTypes =
            {
                typeof(StatsPatch),
                typeof(MMRS3MaxTurnRatePatch),
                typeof(SARHLockPersistencePatch),
                typeof(SARHRelockPatch),
                typeof(ExternalRadarAttachPatch),
                typeof(ExternalRadarDestroyPatch),
                typeof(ExternalRadarPreserveDefaultPatch),
                typeof(SARHExternalRadarInitializePatch),
                typeof(SARHSeekerTrackingConstraintsPatch),
                typeof(CruiseMissileRCSPatch),
                typeof(ARHSeekerLoftPatch),
                typeof(DemolitionBombArmorPatch),
                typeof(DemolitionBombArmorAwakePatch),
                typeof(ChicaneBayPylonSymmetryFixPatch),
                typeof(MedusaLaserPatch),
                typeof(SpaagSingleMagazinePatch),
                typeof(CorvetteSingleMagazinePatch),
                typeof(DynamoRailgunSelfDestructPatch),
                typeof(ShipAwakeArrestingCablePatch),
                typeof(CanopyGlassAwakePatch),
                typeof(BlueprintWeaponManagerInitPatch),
                typeof(BlueprintWeaponLoadPatch),
                typeof(BlueprintAISelectionPatch),
                typeof(CargoCapacitySpawnPatch),
                typeof(CargoCapacityVetLoadoutPatch)
            };

            foreach (Type patchType in patchTypes)
            {
                try
                {
                    Harmony.CreateAndPatchAll(patchType);
                }
                catch (Exception ex)
                {
                    Log.Error($"Failed to register Harmony patches for {patchType.Name}. This feature will not work. {ex}");
                }
            }
        }

        private string GenerateConfigHash()
        {
            using (MD5 md5 = MD5.Create())
            {
                string payload = GeneratePayload(HashPayloadPrefix);
                string hex = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", "");
                return hex.Length >= 6 ? hex.Substring(0, 6) : hex;
            }
        }

        private string GenerateConfigSeed()
        {
            return $"{SeedFormatPrefix}-{ToUrlSafeBase64(GeneratePayload(SeedPayloadPrefix))}";
        }

        private string GeneratePayload(string prefix)
        {
            StringBuilder payload = new StringBuilder();

            // Payload format:
            // PREFIX|ModVersion|SeedFormatVersion|Section:Key:Type:Value|...
            payload.Append(prefix)
                   .Append('|')
                   .Append(BaseVersion)
                   .Append('|')
                   .Append(SeedFormatVersion);

            foreach (ConfigEntryBase entry in AllRegisteredConfigs
                .OrderBy(c => c.Definition.Section)
                .ThenBy(c => c.Definition.Key))
            {
                payload.Append('|').Append(EntryToSeedString(entry));
            }

            return payload.ToString();
        }

        private static string EntryToSeedString(ConfigEntryBase entry)
        {
            return
                Uri.EscapeDataString(entry.Definition.Section) + ":" +
                Uri.EscapeDataString(entry.Definition.Key) + ":" +
                GetTypeKey(entry.SettingType) + ":" +
                Uri.EscapeDataString(ConvertValueToString(entry.BoxedValue, entry.SettingType));
        }

        private bool TryImportConfigSeed(string seed)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(seed))
                {
                    Log.Warn("Seed import failed because the seed was empty.");
                    return false;
                }

                seed = seed.Trim();

                if (seed.StartsWith("BVR1-", StringComparison.Ordinal))
                {
                    Log.Error("Seed import failed because the seed uses the old BVR1 format. This rewrite uses the section-aware BVR2 format. Generate a new seed with the current mod version.");
                    return false;
                }

                if (!seed.StartsWith(SeedFormatPrefix + "-", StringComparison.Ordinal))
                {
                    Log.Error($"Seed import failed because the seed must start with '{SeedFormatPrefix}-'.");
                    return false;
                }

                string payload = FromUrlSafeBase64(seed.Substring(SeedFormatPrefix.Length + 1));
                if (string.IsNullOrEmpty(payload))
                {
                    Log.Error("Seed import failed because the seed is not valid URL-safe Base64.");
                    return false;
                }

                string[] parts = payload.Split('|');
                if (parts.Length < 3 || parts[0] != SeedPayloadPrefix)
                {
                    Log.Error($"Seed import failed because the payload is not a valid {SeedPayloadPrefix} payload.");
                    return false;
                }

                string seedModVersion = parts[1];

                if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seedFormatVersion))
                {
                    Log.Error("Seed import failed because the seed format version is not a number.");
                    return false;
                }

                if (seedFormatVersion != SeedFormatVersion)
                {
                    Log.Error($"Seed import failed because seed format version {seedFormatVersion} is not supported by this mod version. Expected format version {SeedFormatVersion}.");
                    return false;
                }

                if (!string.Equals(seedModVersion, BaseVersion, StringComparison.Ordinal))
                {
                    Log.Warn($"Seed was generated with mod version '{seedModVersion}', but this mod version is '{BaseVersion}'. Import will continue, but a version mismatch may cause missing or extra settings.");
                }

                Dictionary<string, ConfigEntryBase> configsById = new Dictionary<string, ConfigEntryBase>();

                foreach (ConfigEntryBase entry in AllRegisteredConfigs)
                {
                    string id = GetConfigId(entry.Definition.Section, entry.Definition.Key);

                    if (!configsById.ContainsKey(id))
                        configsById.Add(id, entry);
                    else
                        Log.Error($"Duplicate config entry detected while importing seed: [{entry.Definition.Section}] {entry.Definition.Key}.");
                }

                int applied = 0;
                int unknown = 0;
                int malformed = 0;

                for (int i = 3; i < parts.Length; i++)
                {
                    string entryText = parts[i];
                    if (string.IsNullOrEmpty(entryText))
                        continue;

                    string[] entryParts = entryText.Split(':');
                    if (entryParts.Length != 4)
                    {
                        malformed++;
                        Log.Warn($"Malformed seed entry ignored: '{entryText}'. Expected Section:Key:Type:Value with escaped section and key.");
                        continue;
                    }

                    string section = Uri.UnescapeDataString(entryParts[0]);
                    string key = Uri.UnescapeDataString(entryParts[1]);
                    string typeKey = entryParts[2];
                    string rawValue = entryParts[3];

                    string id = GetConfigId(section, key);

                    if (!configsById.TryGetValue(id, out ConfigEntryBase entry))
                    {
                        unknown++;
                        Log.Warn($"Seed contains unknown config entry [{section}] {key}. It may belong to another mod version.");
                        continue;
                    }

                    string expectedTypeKey = GetTypeKey(entry.SettingType);
                    if (!string.Equals(typeKey, expectedTypeKey, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Warn($"Seed value type mismatch for [{section}] {key}. Expected '{expectedTypeKey}', seed contains '{typeKey}'. Import will still attempt conversion.");
                    }

                    try
                    {
                        entry.BoxedValue = ConvertStringToValue(Uri.UnescapeDataString(rawValue), entry.SettingType);
                        applied++;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"Failed to parse seed value for [{section}] {key}. Value text: '{rawValue}'. {ex.Message}");
                    }
                }

                if (malformed > 0)
                    Log.Warn($"Seed import encountered {malformed} malformed entr{(malformed == 1 ? "y" : "ies")}.");

                if (unknown > 0)
                    Log.Warn($"Seed import ignored {unknown} unknown config entr{(unknown == 1 ? "y" : "ies")}.");

                if (applied > 0)
                {
                    Config.Save();
                    return true;
                }

                Log.Error("Seed import parsed but did not apply any config values.");
                return false;
            }
            catch (Exception ex)
            {
                Log.Error($"Seed import failed unexpectedly. {ex}");
                return false;
            }
        }

        private static string GetConfigId(string section, string key)
        {
            return $"{section}::{key}";
        }

        private static string GetTypeKey(Type t)
        {
            if (t == typeof(bool)) return "bool";
            if (t == typeof(int)) return "int";
            if (t == typeof(float)) return "float";
            if (t == typeof(double)) return "double";
            if (t == typeof(long)) return "long";
            if (t == typeof(string)) return "string";
            return t.Name.ToLowerInvariant();
        }

        private static string ConvertValueToString(object value, Type type)
        {
            if (value == null)
                return "";

            if (value is bool b)
                return b ? "True" : "False";

            if (value is float f)
                return f.ToString("R", CultureInfo.InvariantCulture);

            if (value is double d)
                return d.ToString("R", CultureInfo.InvariantCulture);

            if (value is int i)
                return i.ToString(CultureInfo.InvariantCulture);

            if (value is long l)
                return l.ToString(CultureInfo.InvariantCulture);

            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }

        private static object ConvertStringToValue(string raw, Type type)
        {
            Type underlying = Nullable.GetUnderlyingType(type) ?? type;

            if (underlying == typeof(string))
                return raw ?? "";

            if (string.IsNullOrEmpty(raw))
                return underlying.IsValueType ? Activator.CreateInstance(underlying) : null;

            if (underlying == typeof(bool))
                return raw == "1" || bool.Parse(raw);

            if (underlying == typeof(float))
                return float.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);

            if (underlying == typeof(double))
                return double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);

            if (underlying == typeof(int))
                return int.Parse(raw, CultureInfo.InvariantCulture);

            if (underlying == typeof(long))
                return long.Parse(raw, CultureInfo.InvariantCulture);

            return Convert.ChangeType(raw, underlying, CultureInfo.InvariantCulture);
        }

        private static string ToUrlSafeBase64(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text))
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');
        }

        private static string FromUrlSafeBase64(string data)
        {
            if (string.IsNullOrWhiteSpace(data))
                return null;

            data = data.Replace('-', '+').Replace('_', '/');

            int mod = data.Length % 4;
            if (mod == 2)
                data += "==";
            else if (mod == 3)
                data += "=";
            else if (mod == 1)
                return null;

            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(data));
            }
            catch
            {
                return null;
            }
        }
    }



    // ========================================================================
    // Configuration Manager attribute support.
    // These fields are read by common BepInEx configuration manager plugins.
    // ========================================================================
#pragma warning disable CS0169, CS0414, CS0649
    internal sealed class ConfigurationManagerAttributes
    {
        public bool? ReadOnly;
        public bool? HideDefaultButton;
        public int? Order;
    }
#pragma warning restore CS0169, CS0414, CS0649



    // ========================================================================
    // Shared runtime marker component.
    // ========================================================================
    public class ModifiedStatsFlag : MonoBehaviour { }



    // ========================================================================
    // Central logging.
    // All features should use this instead of Debug.Log directly so failures
    // are visible in both the Unity console and the BepInEx log.
    // BepInEx automatically captures Unity's Debug.Log calls.
    // ========================================================================
    internal static class Log
    {
        private const string Prefix = "[BVR] ";

        public static void Info(string message)
        {
            Debug.Log(Prefix + message);
        }

        public static void Warn(string message)
        {
            Debug.LogWarning(Prefix + message);
        }

        public static void Error(string message)
        {
            Debug.LogError(Prefix + message);
        }

        public static void Exception(string feature, Exception ex)
        {
            Error($"{feature} failed unexpectedly. {ex}");
        }
    }



    // ========================================================================
    // One-time diagnostic logging.
    // Prevents repeated spam while still failing loudly the first time an
    // expected object, component, field, or path is missing.
    // ========================================================================
    internal static class MissingMemberLog
    {
        private static readonly HashSet<string> LoggedKeys = new HashSet<string>();

        public static void WarnOnce(string key, string message)
        {
            if (LoggedKeys.Add("W|" + key))
                Log.Warn(message);
        }

        public static void ErrorOnce(string key, string message)
        {
            if (LoggedKeys.Add("E|" + key))
                Log.Error(message);
        }
    }



    // ========================================================================
    // Startup-cached config values.
    // All gameplay code must read from here. This guarantees restart-required
    // semantics even if the config file or config manager changes later.
    // Config entries may be edited in the runtime config manager; those edits
    // are intended for the next startup and are intentionally not applied live.
    // ========================================================================
    internal static class RuntimeSettings
    {
        public static bool Captured { get; private set; }

        public static bool EnableIRMissilesBuff;
        public static float FlareCountMultiplier;
        public static float FlareRejectionMultiplier;
        public static bool EnableMMRS3MaxTurnRate;
        public static float MMRS3MaxTurnRate;
        public static bool EnableR9LockPersistenceBuff;
        public static float R9LockPersistenceValue;
        public static bool EnableRAM45LockPersistenceBuff;
        public static float RAM45LockPersistenceValue;
        public static bool EnableR9SARHRelock;
        public static float R9SARHRelockDelay;
        public static int R9SARHRelockAttempts;
        public static bool EnableRAM45SARHRelock;
        public static float RAM45SARHRelockDelay;
        public static int RAM45SARHRelockAttempts;
        public static bool EnableExternalRadarSARH;
        public static float ALMC450RCS;
        public static float AGM99RCS;
        public static float AShM300RCS;
        public static float ALND420ktRCS;
        public static bool EnableScytheLoftFactor;
        public static float ScytheLoftFactorValue;
        public static bool EnableScimitarLoftFactor;
        public static float ScimitarLoftFactorValue;
        public static bool EnableDemolitionBombArmor;
        public static float DemolitionBombPierceArmor;
        public static float DemolitionBombBlastArmor;
        public static float DemolitionBombFireArmor;
        public static float DemolitionBombPierceTolerance;
        public static float DemolitionBombBlastTolerance;
        public static float DemolitionBombFireTolerance;
        public static float DemolitionBombOverpressureLimit;
        public static bool EnableChicaneBayPylonSymmetryFix;
        public static bool EnableMedusaLaserBuff;
        public static float MedusaLaserPowerDraw;
        public static bool EnableSpaagSingleMagazine;
        public static int SpaagMagazineCapacity;
        public static int SpaagMagazines;
        public static bool EnableCorvetteSingleMagazine;
        public static int CorvetteCannonMagazineCapacity;
        public static int CorvetteCannonMagazineCount;
        public static bool EnableDynamoRailgunSelfDestructVFX;
        public static bool EnableAnnexArrestingCables;
        public static bool EnableCursorLFDArrestingCables;

        public static void Capture()
        {
            if (Captured)
            {
                Log.Warn("RuntimeSettings.Capture was called more than once. Ignoring duplicate capture to preserve restart-only semantics.");
                return;
            }

            if (Plugin.EnableIRMissilesBuff == null)
            {
                Log.Error("Cannot capture runtime settings because functional config entries were not fully bound.");
                return;
            }

            EnableIRMissilesBuff = Plugin.EnableIRMissilesBuff.Value;
            FlareCountMultiplier = SafeFloat(Plugin.FlareCountMultiplier.Value, 2.0f, "Flare Count Multiplier");
            FlareRejectionMultiplier = SafeFloat(Plugin.FlareRejectionMultiplier.Value, 2.0f, "Flare Rejection Multiplier");
            EnableMMRS3MaxTurnRate = Plugin.EnableMMRS3MaxTurnRate.Value;
            MMRS3MaxTurnRate = SafeFloat(Plugin.MMRS3MaxTurnRate.Value, 45.0f, "MMR-S3 Max Turn Rate");

            EnableR9LockPersistenceBuff = Plugin.EnableR9LockPersistenceBuff.Value;
            R9LockPersistenceValue = SafeFloat(Plugin.R9LockPersistenceValue.Value, 3.0f, "R9 Lock Persistence Value");

            EnableRAM45LockPersistenceBuff = Plugin.EnableRAM45LockPersistenceBuff.Value;
            RAM45LockPersistenceValue = SafeFloat(Plugin.RAM45LockPersistenceValue.Value, 3.0f, "RAM45 Lock Persistence Value");

            EnableR9SARHRelock = Plugin.EnableR9SARHRelock.Value;
            R9SARHRelockDelay = SafeFloat(Plugin.R9SARHRelockDelay.Value, 3.0f, "R9 SARH Relock Delay");
            R9SARHRelockAttempts = Plugin.R9SARHRelockAttempts.Value;

            EnableRAM45SARHRelock = Plugin.EnableRAM45SARHRelock.Value;
            RAM45SARHRelockDelay = SafeFloat(Plugin.RAM45SARHRelockDelay.Value, 3.0f, "RAM45 SARH Relock Delay");
            RAM45SARHRelockAttempts = Plugin.RAM45SARHRelockAttempts.Value;

            EnableExternalRadarSARH = Plugin.EnableExternalRadarSARH.Value;

            ALMC450RCS = SafeFloat(Plugin.ALMC450RCS.Value, 0.0005f, "ALM-C450 RCS");
            AGM99RCS = SafeFloat(Plugin.AGM99RCS.Value, 0.008f, "AGM-99 RCS");
            AShM300RCS = SafeFloat(Plugin.AShM300RCS.Value, 0.005f, "AShM-300 RCS");
            ALND420ktRCS = SafeFloat(Plugin.ALND420ktRCS.Value, 0.001f, "ALND-4 (20kt) RCS");

            EnableScytheLoftFactor = Plugin.EnableScytheLoftFactor.Value;
            ScytheLoftFactorValue = SafeFloat(Plugin.ScytheLoftFactorValue.Value, 0.7f, "Scythe Loft Factor Value");

            EnableScimitarLoftFactor = Plugin.EnableScimitarLoftFactor.Value;
            ScimitarLoftFactorValue = SafeFloat(Plugin.ScimitarLoftFactorValue.Value, 0.1f, "Scimitar Loft Factor Value");

            EnableDemolitionBombArmor = Plugin.EnableDemolitionBombArmor.Value;
            DemolitionBombPierceArmor = SafeNonNegativeFloat(Plugin.DemolitionBombPierceArmor.Value, 1600.0f, "Pierce Armor");
            DemolitionBombBlastArmor = SafeNonNegativeFloat(Plugin.DemolitionBombBlastArmor.Value, 4000.0f, "Blast Armor");
            DemolitionBombFireArmor = SafeNonNegativeFloat(Plugin.DemolitionBombFireArmor.Value, 100.0f, "Fire Armor");
            DemolitionBombPierceTolerance = SafeNonNegativeFloat(Plugin.DemolitionBombPierceTolerance.Value, 2.0f, "Pierce Tolerance");
            DemolitionBombBlastTolerance = SafeNonNegativeFloat(Plugin.DemolitionBombBlastTolerance.Value, 1.0f, "Blast Tolerance");
            DemolitionBombFireTolerance = SafeNonNegativeFloat(Plugin.DemolitionBombFireTolerance.Value, 0.25f, "Fire Tolerance");
            DemolitionBombOverpressureLimit = SafeNonNegativeFloat(Plugin.DemolitionBombOverpressureLimit.Value, 80.0f, "Overpressure Limit");

            EnableChicaneBayPylonSymmetryFix = Plugin.EnableChicaneBayPylonSymmetryFix.Value;

            EnableMedusaLaserBuff = Plugin.EnableMedusaLaserBuff.Value;
            MedusaLaserPowerDraw = SafeFloat(Plugin.MedusaLaserPowerDraw.Value, 60.0f, "Laser Power Draw Value");

            EnableSpaagSingleMagazine = Plugin.EnableSpaagSingleMagazine.Value;
            SpaagMagazineCapacity = SafeInt(Plugin.SpaagMagazineCapacity.Value, 1025, "SPAAG Gun Magazine Capacity");
            SpaagMagazines = SafeInt(Plugin.SpaagMagazines.Value, 0, "SPAAG Gun Magazine Count");

            EnableCorvetteSingleMagazine = Plugin.EnableCorvetteSingleMagazine.Value;
            CorvetteCannonMagazineCapacity = SafeInt(Plugin.CorvetteCannonMagazineCapacity.Value, 1206, "Corvette 57mm Cannon Magazine Capacity");
            CorvetteCannonMagazineCount = SafeInt(Plugin.CorvetteCannonMagazineCount.Value, 0, "Corvette 57mm Cannon Magazine Count");

            EnableDynamoRailgunSelfDestructVFX = Plugin.EnableDynamoRailgunSelfDestructVFX.Value;

            EnableAnnexArrestingCables = Plugin.EnableAnnexArrestingCables.Value;
            EnableCursorLFDArrestingCables = Plugin.EnableCursorLFDArrestingCables.Value;

            foreach (BlueprintWeaponDefinition definition in BlueprintWeaponRegistry.Definitions)
            {
                if (definition == null)
                {
                    Log.Error("BlueprintWeaponRegistry contains a null definition while capturing runtime settings.");
                    continue;
                }

                if (definition.ConfigEntry == null)
                {
                    Log.Error($"Blueprint config entry for [{definition.Section}] {definition.Key} was not bound. Falling back to default value.");
                    definition.CachedEnabled = definition.DefaultValue;
                }
                else
                {
                    definition.CachedEnabled = definition.ConfigEntry.Value;
                }
            }

            foreach (CanopyGlassDefinition definition in CanopyGlassRegistry.Definitions)
            {
                if (definition == null)
                {
                    Log.Error("CanopyGlassRegistry contains a null definition while capturing runtime settings.");
                    continue;
                }

                if (definition.ConfigEntry == null)
                {
                    Log.Error($"Canopy glass config entry for [{definition.Section}] {definition.Key} was not bound. Falling back to default value.");
                    definition.CachedDisabled = definition.DefaultValue;
                }
                else
                {
                    definition.CachedDisabled = definition.ConfigEntry.Value;
                }
            }

            foreach (CargoCapacityDefinition definition in CargoCapacityRegistry.Definitions)
            {
                if (definition == null)
                {
                    Log.Error("CargoCapacityRegistry contains a null definition while capturing runtime settings.");
                    continue;
                }

                if (definition.EnableConfigEntry == null)
                {
                    Log.Error($"Cargo capacity enable config entry for [{definition.Section}] {definition.EnableKey} was not bound. Falling back to default value.");
                    definition.CachedEnabled = definition.DefaultEnabled;
                }
                else
                {
                    definition.CachedEnabled = definition.EnableConfigEntry.Value;
                }

                if (definition.CapacityConfigEntry == null)
                {
                    Log.Error($"Cargo capacity value config entry for [{definition.Section}] {definition.CapacityKey} was not bound. Falling back to default value.");
                    definition.CachedMainBayMassLimit = definition.DefaultMainBayMassLimit;
                }
                else
                {
                    definition.CachedMainBayMassLimit = SafeNonNegativeFloat(
                        definition.CapacityConfigEntry.Value,
                        definition.DefaultMainBayMassLimit,
                        definition.CapacityKey);
                }
            }

            Captured = true;
            Log.Info("BVR runtime settings captured. Any future config changes require a full game restart.");
        }

        private static int SafeInt(int value, int fallback, string name)
        {
            if (value < 0)
            {
                Log.Error($"Config value '{name}' is invalid ({value}). Using fallback value {fallback}.");
                return fallback;
            }

            return value;
        }

        private static float SafeFloat(float value, float fallback, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                Log.Error($"Config value '{name}' is invalid ({value}). Using fallback value {fallback}.");
                return fallback;
            }

            return value;
        }

        private static float SafeNonNegativeFloat(float value, float fallback, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
            {
                Log.Error($"Config value '{name}' is invalid ({value}). Using fallback value {fallback}.");
                return fallback;
            }

            return value;
        }
    }



    // ========================================================================
    // Object name and hierarchy helpers.
    // ========================================================================
    internal static class ObjectNameUtility
    {
        public static string RemoveCloneSuffix(string name)
        {
            return string.IsNullOrEmpty(name) ? "" : name.Replace("(Clone)", "");
        }

        public static string GetCleanRootName(GameObject obj)
        {
            if (obj == null)
                return "";

            Transform root = obj.transform?.root;
            return RemoveCloneSuffix((root?.gameObject ?? obj).name);
        }

        public static bool IsUnderNamedObject(GameObject obj, string targetName)
        {
            if (obj == null || string.IsNullOrEmpty(targetName))
                return false;

            Transform current = obj.transform;
            while (current != null)
            {
                if (RemoveCloneSuffix(current.gameObject.name) == targetName)
                    return true;

                current = current.parent;
            }

            return false;
        }

        public static string GetHierarchyPath(GameObject obj)
        {
            if (obj == null)
                return "<null>";

            string path = obj.name;
            Transform current = obj.transform.parent;

            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }

            return path;
        }

        public static bool IsPrefabAsset(GameObject obj)
        {
            if (obj == null)
                return false;

            try
            {
                // Prefab assets generally do not belong to a valid scene.
                return !obj.scene.IsValid();
            }
            catch
            {
                return false;
            }
        }
    }



    // ========================================================================
    // Blueprint weapon definitions.
    // To add a new blueprint toggle:
    //   1. Add a new BlueprintWeaponDefinition below.
    //   2. Ensure Section, Key, Description, and DefaultValue are user-friendly.
    //   3. Ensure ExactAircraftRootName and ExactBlueprintKeys are correct.
    //   4. No additional binding code is required; Plugin.BindBlueprinterWeapons
    //      handles it automatically.
    //
    // Matching rules are intentionally strict:
    //   - The aircraft root name must exactly equal ExactAircraftRootName.
    //   - The weapon option identifier must exactly equal one ExactBlueprintKey.
    //   - No substring matching is allowed.
    // ========================================================================
    internal class BlueprintWeaponDefinition
    {
        public string Section, Key, Description;
        public bool DefaultValue;
        public string ExactAircraftRootName;
        public int[] HardpointSets;
        public string[] ExactBlueprintKeys;
        public ConfigEntry<bool> ConfigEntry;
        public bool CachedEnabled;
    }

    internal static class BlueprintWeaponRegistry
    {
        public static readonly List<BlueprintWeaponDefinition> Definitions = new List<BlueprintWeaponDefinition>
        {
            new BlueprintWeaponDefinition { Section = "CI-22 Cricket Changes", Key = "Enable Cricket Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on sets 2, 3", DefaultValue = true, ExactAircraftRootName = "COIN", HardpointSets = new[] { 2, 3 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "CI-22 Cricket Changes", Key = "Enable Cricket Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on sets 2, 3", DefaultValue = true, ExactAircraftRootName = "COIN", HardpointSets = new[] { 2, 3 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "T/A-30 Compass Changes", Key = "Enable Compass Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on set 1", DefaultValue = true, ExactAircraftRootName = "trainer", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "T/A-30 Compass Changes", Key = "Enable Compass Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on set 1", DefaultValue = true, ExactAircraftRootName = "trainer", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "T/A-30 Compass Changes", Key = "Enable Compass ARM-45 x1", Description = "Enables Blueprinter BVR_ARM45x1 on sets 1, 2", DefaultValue = true, ExactAircraftRootName = "trainer", HardpointSets = new[] { 1, 2 }, ExactBlueprintKeys = new[] { "BVR_ARM45x1" } },
            new BlueprintWeaponDefinition { Section = "VT-7 Vagrant Changes", Key = "Enable Vagrant Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on set 3", DefaultValue = true, ExactAircraftRootName = "VTOLTrainer1", HardpointSets = new[] { 3 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "VT-7 Vagrant Changes", Key = "Enable Vagrant Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on set 3", DefaultValue = true, ExactAircraftRootName = "VTOLTrainer1", HardpointSets = new[] { 3 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "VT-7 Vagrant Changes", Key = "Enable Vagrant ARM-45 x1", Description = "Enables Blueprinter BVR_ARM45x1 on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "VTOLTrainer1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "BVR_ARM45x1" } },
            new BlueprintWeaponDefinition { Section = "UH-90 Ibis Changes", Key = "Enable Ibis Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on sets 0, 1", DefaultValue = true, ExactAircraftRootName = "UtilityHelo1", HardpointSets = new[] { 0, 1 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "UH-90 Ibis Changes", Key = "Enable Ibis Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on sets 0, 1", DefaultValue = true, ExactAircraftRootName = "UtilityHelo1", HardpointSets = new[] { 0, 1 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "UH-90 Ibis Changes", Key = "Enable Ibis ARM-45 x1", Description = "Enables Blueprinter BVR_ARM45x1 on sets 0, 1", DefaultValue = true, ExactAircraftRootName = "UtilityHelo1", HardpointSets = new[] { 0, 1 }, ExactBlueprintKeys = new[] { "BVR_ARM45x1" } },
            new BlueprintWeaponDefinition { Section = "UH-90 Ibis Changes", Key = "Enable Ibis ARM-45 x2", Description = "Enables Blueprinter BVR_ARM45x2 on sets 0, 1", DefaultValue = true, ExactAircraftRootName = "UtilityHelo1", HardpointSets = new[] { 0, 1 }, ExactBlueprintKeys = new[] { "BVR_ARM45x2" } },
            new BlueprintWeaponDefinition { Section = "UH-90 Ibis Changes", Key = "Enable Ibis Radome", Description = "Enables Blueprinter BVR_UtilityHelo1_Radome on set 4", DefaultValue = true, ExactAircraftRootName = "UtilityHelo1", HardpointSets = new[] { 4 }, ExactBlueprintKeys = new[] { "BVR_UtilityHelo1_Radome" } },
            new BlueprintWeaponDefinition { Section = "UH-90 Ibis Changes", Key = "Enable Ibis Light Radar Jamming Pod", Description = "Enables Blueprinter BVR_JammingPod1_Weakx1 on sets 0, 1", DefaultValue = true, ExactAircraftRootName = "UtilityHelo1", HardpointSets = new[] { 0, 1 }, ExactBlueprintKeys = new[] { "BVR_JammingPod1_Weakx1" } },
            new BlueprintWeaponDefinition { Section = "SAH-46 Chicane Changes", Key = "Enable Chicane Scythe x2", Description = "Enables Blueprinter AAM2_double on set 2", DefaultValue = true, ExactAircraftRootName = "AttackHelo1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "AAM2_double" } },
            new BlueprintWeaponDefinition { Section = "SAH-46 Chicane Changes", Key = "Enable Chicane Scythe x1", Description = "Enables Blueprinter AAM2_single on set 2", DefaultValue = true, ExactAircraftRootName = "AttackHelo1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "AAM2_single" } },
            new BlueprintWeaponDefinition { Section = "SAH-46 Chicane Changes", Key = "Enable Chicane Internal Kingpin x8", Description = "Enables Blueprinter BVR_Rocket2_4Podx2_BayDoor on set 1", DefaultValue = true, ExactAircraftRootName = "AttackHelo1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2_BayDoor" } },
            new BlueprintWeaponDefinition { Section = "SAH-46 Chicane Changes", Key = "Enable Chicane Internal Lynchpin x14", Description = "Enables Blueprinter BVR_RocketPod1_double_BayDoor on set 1", DefaultValue = true, ExactAircraftRootName = "AttackHelo1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double_BayDoor" } },
            new BlueprintWeaponDefinition { Section = "SAH-46 Chicane Changes", Key = "Enable Chicane ARM-45 x1", Description = "Enables Blueprinter BVR_ARM45x1 on sets 2, 3, 4", DefaultValue = true, ExactAircraftRootName = "AttackHelo1", HardpointSets = new[] { 2, 3, 4 }, ExactBlueprintKeys = new[] { "BVR_ARM45x1" } },
            new BlueprintWeaponDefinition { Section = "A-19 Brawler Changes", Key = "Enable Brawler ARM-45 x1", Description = "Enables Blueprinter BVR_ARM45x1 on sets 5, 6, 7", DefaultValue = true, ExactAircraftRootName = "CAS1", HardpointSets = new[] { 5, 6, 7 }, ExactBlueprintKeys = new[] { "BVR_ARM45x1" } },
            new BlueprintWeaponDefinition { Section = "FS-12 Revoker Changes", Key = "Enable Revoker Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on set 2", DefaultValue = true, ExactAircraftRootName = "Fighter1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "FS-12 Revoker Changes", Key = "Enable Revoker Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on set 2", DefaultValue = true, ExactAircraftRootName = "Fighter1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "FS-12 Revoker Changes", Key = "Enable Revoker Kingpin x12 Triple", Description = "Enables Blueprinter Rocket2_4Podx3 on set 2", DefaultValue = true, ExactAircraftRootName = "Fighter1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "Rocket2_4Podx3" } },
            new BlueprintWeaponDefinition { Section = "FS-12 Revoker Changes", Key = "Enable Revoker Lynchpin x21 Triple", Description = "Enables Blueprinter RocketPod1_triple on set 2", DefaultValue = true, ExactAircraftRootName = "Fighter1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "RocketPod1_triple" } },
            new BlueprintWeaponDefinition { Section = "FS-12 Revoker Changes", Key = "Enable Revoker ARM-45 x1", Description = "Enables Blueprinter BVR_ARM45x1 on sets 2, 3", DefaultValue = true, ExactAircraftRootName = "Fighter1", HardpointSets = new[] { 2, 3 }, ExactBlueprintKeys = new[] { "BVR_ARM45x1" } },
            new BlueprintWeaponDefinition { Section = "FS-20 Vortex Changes", Key = "Enable Vortex Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on set 3", DefaultValue = true, ExactAircraftRootName = "SmallFighter1", HardpointSets = new[] { 3 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "FS-20 Vortex Changes", Key = "Enable Vortex Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on set 3", DefaultValue = true, ExactAircraftRootName = "SmallFighter1", HardpointSets = new[] { 3 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "FS-20 Vortex Changes", Key = "Enable Vortex ARM-45 x2", Description = "Enables Blueprinter BVR_ARM45x2 on set 3", DefaultValue = true, ExactAircraftRootName = "SmallFighter1", HardpointSets = new[] { 3 }, ExactBlueprintKeys = new[] { "BVR_ARM45x2" } },
            new BlueprintWeaponDefinition { Section = "FS-20 Vortex Changes", Key = "Enable Vortex ARM-45 x1", Description = "Enables Blueprinter BVR_ARM45x1 on set 4", DefaultValue = true, ExactAircraftRootName = "SmallFighter1", HardpointSets = new[] { 4 }, ExactBlueprintKeys = new[] { "BVR_ARM45x1" } },
            new BlueprintWeaponDefinition { Section = "VL-49 Tarantula Changes", Key = "Enable Tarantula Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on sets 4, 5", DefaultValue = true, ExactAircraftRootName = "QuadVTOL1", HardpointSets = new[] { 4, 5 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "VL-49 Tarantula Changes", Key = "Enable Tarantula Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on sets 4, 5", DefaultValue = true, ExactAircraftRootName = "QuadVTOL1", HardpointSets = new[] { 4, 5 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "VL-49 Tarantula Changes", Key = "Enable Tarantula 20mm Rotary Cannon", Description = "Enables Blueprinter BVR_turret_20mm_rotary on set 3", DefaultValue = true, ExactAircraftRootName = "QuadVTOL1", HardpointSets = new[] { 3 }, ExactBlueprintKeys = new[] { "BVR_turret_20mm_rotary" } },
            new BlueprintWeaponDefinition { Section = "VL-49 Tarantula Changes", Key = "Enable Tarantula 57mm Side Mount", Description = "Enables Blueprinter BVR_turret_57mm_SideMount on set 2", DefaultValue = true, ExactAircraftRootName = "QuadVTOL1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "BVR_turret_57mm_SideMount" } },
            new BlueprintWeaponDefinition { Section = "VL-49 Tarantula Changes", Key = "Enable Tarantula 57mm Belly Mount", Description = "Enables Blueprinter BVR_turret_57mm_BellyMount on set 2", DefaultValue = true, ExactAircraftRootName = "QuadVTOL1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "BVR_turret_57mm_BellyMount" } },
            new BlueprintWeaponDefinition { Section = "KR-67 Ifrit Changes", Key = "Enable Ifrit Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on set 4", DefaultValue = true, ExactAircraftRootName = "Multirole1", HardpointSets = new[] { 4 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "KR-67 Ifrit Changes", Key = "Enable Ifrit Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on set 4", DefaultValue = true, ExactAircraftRootName = "Multirole1", HardpointSets = new[] { 4 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "KR-67 Ifrit Changes", Key = "Enable Ifrit ARM-45 x2", Description = "Enables Blueprinter BVR_ARM45x2 on sets 4, 5", DefaultValue = true, ExactAircraftRootName = "Multirole1", HardpointSets = new[] { 4, 5 }, ExactBlueprintKeys = new[] { "BVR_ARM45x2" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Kingpin x8 Double", Description = "Enables Blueprinter BVR_Rocket2_4Podx2 on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "BVR_Rocket2_4Podx2" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Lynchpin x14 Double", Description = "Enables Blueprinter BVR_RocketPod1_double on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "BVR_RocketPod1_double" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Kingpin x12 Triple", Description = "Enables Blueprinter Rocket2_4Podx3 on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "Rocket2_4Podx3" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Lynchpin x21 Triple", Description = "Enables Blueprinter RocketPod1_triple on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "RocketPod1_triple" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa RAM-45 x3", Description = "Enables Blueprinter BVR_SAM_Radar1x3 on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "BVR_SAM_Radar1x3" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Internal RAM-45 x3", Description = "Enables Blueprinter BVR_SAM_Radar1x3_Internal on set 1", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "BVR_SAM_Radar1x3_Internal" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa R9 Stratolance x2", Description = "Enables Blueprinter BVR_SAM_Radar2x2 on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "BVR_SAM_Radar2x2" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Internal R9 Stratolance x2", Description = "Enables Blueprinter BVR_SAM_Radar2x2_Internal on set 1", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "BVR_SAM_Radar2x2_Internal" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa ARM-45 x2", Description = "Enables Blueprinter BVR_ARM45x2 on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "BVR_ARM45x2" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Dorsal Radar Jamming Pod", Description = "Enables Blueprinter BVR_JammingPod1_Dorsalx1 on set 2", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 2 }, ExactBlueprintKeys = new[] { "BVR_JammingPod1_Dorsalx1" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa MMR-S3 x3", Description = "Enables Blueprinter AAM1_triple on set 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 4 }, ExactBlueprintKeys = new[] { "AAM1_triple" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Eyeball Mk.II x2", Description = "Enables Blueprinter AGM_scanner1_double_line on set 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 4 }, ExactBlueprintKeys = new[] { "AGM_scanner1_double_line" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa PAB-125 x4", Description = "Enables Blueprinter bomb_125_quad on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "bomb_125_quad" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Internal PAB-125 x6", Description = "Enables Blueprinter bomb_125_internalx6 on set 1", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "bomb_125_internalx6" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa PAB-250 x3", Description = "Enables Blueprinter bomb_250_triple on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "bomb_250_triple" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Internal PAB-250 x3", Description = "Enables Blueprinter bomb_250_internalx3 on set 1", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "bomb_250_internalx3" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa GPO-500 x2", Description = "Enables Blueprinter bomb_500_double on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "bomb_500_double" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Internal GPO-500 x4", Description = "Enables Blueprinter bomb_500_internalx4_flat on set 1", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "bomb_500_internalx4_flat" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa PAB-80LR x4", Description = "Enables Blueprinter bomb_glide1_quad on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "bomb_glide1_quad" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa PAB-250LR x2", Description = "Enables Blueprinter bomb_250_glide_double on set 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 4 }, ExactBlueprintKeys = new[] { "bomb_250_glide_double" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Internal PAB-250LR x3", Description = "Enables Blueprinter bomb_250_glide_internalx3 on set 1", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "bomb_250_glide_internalx3" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa GPO-2P Auger x1", Description = "Enables Blueprinter bomb_penetrator1_mount on sets 3, 4", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 3, 4 }, ExactBlueprintKeys = new[] { "bomb_penetrator1_mount" } },
            new BlueprintWeaponDefinition { Section = "EW-25 Medusa Changes", Key = "Enable Medusa Internal GPO-2P Auger x2", Description = "Enables Blueprinter bomb_penetrator1_internalx2 on set 1", DefaultValue = true, ExactAircraftRootName = "EW1", HardpointSets = new[] { 1 }, ExactBlueprintKeys = new[] { "bomb_penetrator1_internalx2" } },
            new BlueprintWeaponDefinition { Section = "SFB-81 Darkreach Changes", Key = "Enable Darkreach Internal R9 Stratolance x4", Description = "Enables Blueprinter BVR_SAM_Radar2x4_Internal on sets 1, 2, 3", DefaultValue = true, ExactAircraftRootName = "Darkreach", HardpointSets = new[] { 1, 2, 3 }, ExactBlueprintKeys = new[] { "BVR_SAM_Radar2x4_Internal" } },
            new BlueprintWeaponDefinition { Section = "C-75 Mercator Changes", Key = "Enable Mercator Internal R9 Stratolance x8", Description = "Enables Blueprinter BVR_SAM_Radar2x8_Internal on sets 1, 2", DefaultValue = true, ExactAircraftRootName = "CargoJet1", HardpointSets = new[] { 1, 2 }, ExactBlueprintKeys = new[] { "BVR_SAM_Radar2x8_Internal" } }
        };
    }



    // ========================================================================
    // Canopy glass definitions.
    // To add a new canopy glass toggle:
    //   1. Add a new CanopyGlassDefinition below.
    //   2. Ensure Section, Key, Description, and DefaultValue are user-friendly.
    //   3. Ensure RootNames and GlassNames are correct.
    //   4. No additional binding code is required; Plugin.BindCanopyGlass
    //      handles it automatically.
    // ========================================================================
    internal class CanopyGlassDefinition
    {
        public string Section, Key, Description;
        public bool DefaultValue;
        public string[] RootNames;
        public string[] GlassNames;
        public ConfigEntry<bool> ConfigEntry;
        public bool CachedDisabled;
    }

    internal static class CanopyGlassRegistry
    {
        public static readonly List<CanopyGlassDefinition> Definitions = new List<CanopyGlassDefinition>
        {
            new CanopyGlassDefinition { Section = "CI-22 Cricket Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "COIN" }, GlassNames = new[] { "canopyGlass_F_interior", "canopy_glass_R_interior" } },
            new CanopyGlassDefinition { Section = "T/A-30 Compass Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "trainer" }, GlassNames = new[] { "canopyglass_R_int", "canopyglass_F_int", "canopyglass_FF_int" } },
            new CanopyGlassDefinition { Section = "VT-7 Vagrant Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "VTOLTrainer1" }, GlassNames = new[] { "canopy_R_int", "canopy_F_int" } },
            new CanopyGlassDefinition { Section = "UH-90 Ibis Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "UtilityHelo1" }, GlassNames = new[] { "canopyGlass_int", "cockpitWindowGlass_int", "doorGlass_L_int" } },
            new CanopyGlassDefinition { Section = "SAH-46 Chicane Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "AttackHelo1" }, GlassNames = new[] { "canopyglass_RL_interior", "canopyglass_interior", "canopyglass_FL_interior" } },
            new CanopyGlassDefinition { Section = "A-19 Brawler Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "CAS1" }, GlassNames = new[] { "canopyGlass_int", "canopyGlass_F_int" } },
            new CanopyGlassDefinition { Section = "FS-12 Revoker Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "Fighter1" }, GlassNames = new[] { "canopyGlass_interior" } },
            new CanopyGlassDefinition { Section = "FS-20 Vortex Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "SmallFighter1" }, GlassNames = new[] { "canopy_int" } },
            new CanopyGlassDefinition { Section = "VL-49 Tarantula Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "QuadVTOL1" }, GlassNames = new[] { "glass_cockpit_int", "door_FFL_glass_int", "door_FFR_glass_int", "nose_glass_int" } },
            new CanopyGlassDefinition { Section = "KR-67 Ifrit Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "Multirole1" }, GlassNames = new[] { "canopy_R_int", "canopy_F_int" } },
            new CanopyGlassDefinition { Section = "EW-25 Medusa Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "EW1" }, GlassNames = new[] { "canopy_int" } },
            new CanopyGlassDefinition { Section = "SFB-81 Darkreach Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "Darkreach" }, GlassNames = new[] { "canopyGlass_interior", "windows_interior" } },
            new CanopyGlassDefinition { Section = "Alkyon AB-4 Changes", Key = "Disable Canopy Glass", Description = "Disables this aircraft's canopy glass for better visibility.", DefaultValue = true, RootNames = new[] { "FastBomber1" }, GlassNames = new[] { "canopy_int", "doorGlass_L_int", "doorGlass_R_int" } }
        };
    }



    // ========================================================================
    // Cargo weight capacity definitions.
    // To add a new cargo capacity override:
    //   1. Add a new CargoCapacityDefinition below.
    //   2. Ensure Section, keys, descriptions, defaults, and hardpoint set
    //      indices match the aircraft prefab.
    //   3. No additional binding code is required; Plugin.BindCargoCapacities
    //      handles it automatically.
    // ========================================================================
    internal class CargoCapacityDefinition
    {
        public string Section, EnableKey, EnableDescription, CapacityKey, CapacityDescription;
        public bool DefaultEnabled;
        public float DefaultMainBayMassLimit;
        public string ExactAircraftRootName;
        public int MainCargoHardpointSetIndex;
        public int[] SubCargoHardpointSetIndices;
        public ConfigEntry<bool> EnableConfigEntry;
        public ConfigEntry<float> CapacityConfigEntry;
        public bool CachedEnabled;
        public float CachedMainBayMassLimit;
    }

    internal static class CargoCapacityRegistry
    {
        public static readonly List<CargoCapacityDefinition> Definitions = new List<CargoCapacityDefinition>
        {
            new CargoCapacityDefinition
            {
                Section = "UH-90 Ibis Changes",
                EnableKey = "Enable Ibis Cargo Weight Capacity",
                EnableDescription = "Master toggle. Overrides the UH-90 Ibis cargo bay weight capacity. Vanilla is 6500 kg (6.5t) for the main Cargo Bay, and 3500 kg (3.5t) each for Cargo Bay (Front) and Cargo Bay (Rear).",
                DefaultEnabled = true,
                CapacityKey = "Ibis Cargo Weight Capacity",
                CapacityDescription = "HardpointSet.massLimit (in kg) for the UH-90 Ibis main Cargo Bay. Front and Rear cargo bays are automatically split equally (half each). Vanilla is 6500 (6.5t) main, 3500 (3.5t) front/rear.",
                DefaultMainBayMassLimit = 20000f,
                ExactAircraftRootName = "UtilityHelo1",
                MainCargoHardpointSetIndex = 3,
                SubCargoHardpointSetIndices = new[] { 4, 5 }
            },
            new CargoCapacityDefinition
            {
                Section = "VL-49 Tarantula Changes",
                EnableKey = "Enable Tarantula Cargo Weight Capacity",
                EnableDescription = "Master toggle. Overrides the VL-49 Tarantula cargo bay weight capacity. Vanilla is 20000 kg (20t) for the main Cargo Bay, and 10000 kg (10t) each for Cargo Bay (Front) and Cargo Bay (Rear).",
                DefaultEnabled = true,
                CapacityKey = "Tarantula Cargo Weight Capacity",
                CapacityDescription = "HardpointSet.massLimit (in kg) for the VL-49 Tarantula main Cargo Bay. Front and Rear cargo bays are automatically split equally (half each). Vanilla is 20000 (20t) main, 10000 (10t) front/rear.",
                DefaultMainBayMassLimit = 80000f,
                ExactAircraftRootName = "QuadVTOL1",
                MainCargoHardpointSetIndex = 0,
                SubCargoHardpointSetIndices = new[] { 1, 2 }
            },
            new CargoCapacityDefinition
            {
                Section = "C-75 Mercator Changes",
                EnableKey = "Enable Mercator Cargo Weight Capacity",
                EnableDescription = "Master toggle. Overrides the C-75 Mercator cargo bay weight capacity. Vanilla is 130000 kg (130t) for the Cargo Bay.",
                DefaultEnabled = true,
                CapacityKey = "Mercator Cargo Weight Capacity",
                CapacityDescription = "HardpointSet.massLimit (in kg) for the C-75 Mercator Cargo Bay. Vanilla is 130000 (130t).",
                DefaultMainBayMassLimit = 200000f,
                ExactAircraftRootName = "CargoJet1",
                MainCargoHardpointSetIndex = 0,
                SubCargoHardpointSetIndices = Array.Empty<int>()
            }
        };
    }
}