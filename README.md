# BVR - Balance and Variety Rework

## What this is:
This rebalance project aims to push Nuclear Option's gameplay towards a more realistic simlite experience while still honouring ShockFront's vision.
Its main design focus is customisation.
Any change the mod introduces can be toggled and all values can be tweaked, which makes sandbox-style play and tuning a lot more approachable.

BVR captures its settings at startup, so config changes require a full game restart to take effect.

When playing multiplayer, it has a seed system which allows easy sharing of config settings, and a hash system so you know you all have the same settings.
The current config hash and seed can be viewed in the `Important Notices` section, and seeds can be imported through the `Import Config Seed` field.

## What this does currently:

### General Missile & Countermeasure Changes:
- Slightly buffs IR missile flare rejection while giving aircraft more flares.
  - Both use customizable multipliers, defaulting to `2.0x`.
- Adds a toggleable MMR-S3 (AAM1) max turn rate tuning option (`Missile.maxTurnRate`), with its own master toggle (`Enable MMR-S3 Max Turn Rate`).
  - Defaults to disabled; when enabled, defaults to `45.0` (vanilla is `180`).
- Adds customizable SARH lock persistence for R9 Stratolance and RAM-45 missiles.
  - Defaults to `3.0s`.
  - Set to `600` for effectively infinite persistence.
- Adds SARH relocking to the original target after a delay for R9 Stratolance and RAM-45.
  - Configurable delay and attempt limits, and decays jam accumulation while waiting.
  - Defaults to `3.0s` delay and infinite attempts.
- Adds external mounted radar support and airborne tracking constraints for semi-active radar homing (SARH) missiles (`Enable External Radar SARH Support` under `Missile Balance - SARH`, defaults to `true`).
  - Allows airborne SARH missiles (such as RAM-45 and R9 Stratolance) to subscribe to dynamically mounted external radars, such as the EW-25 Medusa's Radome and the C-75 Mercator's mounted radar (`Radar_CJ1`).
  - When toggled off, SARH missiles fall back to the aircraft's built-in nose radar instead (if one is installed and operational).
  - Tracks mounted radar health and attachment state: if the radar part is damaged to 0 HP, destroyed, or detached, it shuts down immediately, breaking guidance on in-flight missiles subscribed to it and reverting the aircraft to its built-in radar (re-arming it if the external radar was active).
  - Enforces radar operational state, radar armed state (turning radar off breaks SARH guidance), and radar gimbal cone limits (e.g. a nose radar's `60°` cone; missiles stop tracking if the target leaves the cone and can resume once it re-enters), while preserving line-of-sight checks.

### Cruise Missile RCS Changes:
Adds configurable radar cross-section values for cruise missiles:
- **ALM-C450:** default `0.0005` (vanilla is `0.005`)
- **AGM-99:** default `0.008` (vanilla is `0.008`)
- **AShM-300:** default `0.005` (vanilla is `0.005`)
- **ALND-4 (20kt):** default `0.001` (vanilla is `0.005`)

### ARH Seeker Changes:
Adds configurable loft-factor support for active radar missiles:
- **Scythe (AAM2):** configurable `loftAmount`, default `0.7` (vanilla is `0.7`)
- **Scimitar (AAM4):** configurable `loftAmount`, default `0.1` (vanilla is `0.1`)

These options are included so the behaviour can be adjusted even though the defaults currently match vanilla.

### Demolition Bomb Changes:
Adds a master toggle and customizable armor values (`ArmorProperties`) for the Demolition Bomb (`bomb_demolition`):
- **Pierce Armor (`pierceArmor`):** default `1600` (80x Piledriver TBM's `20`; vanilla is `20`)
- **Blast Armor (`blastArmor`):** default `4000` (80x Piledriver TBM's `50`; vanilla is `400`)
- **Fire Armor (`fireArmor`):** default `100` (80x Piledriver TBM's `1.25`; vanilla is `3.25`)
- **Pierce Tolerance (`pierceTolerance`):** default `2` (vanilla is `2`)
- **Blast Tolerance (`blastTolerance`):** default `1` (vanilla is `1`)
- **Fire Tolerance (`fireTolerance`):** default `0.25` (vanilla is `0.25`)
- **Overpressure Limit (`overpressureLimit`):** default `80` (vanilla is `80`)

### ARM-45 Anti-Radiation Missile:
Adds a new custom medium-range anti-radiation missile via Blueprinter:
- **ARM-45:** Uses the same body as the RAM-45 missile, fitted with an anti-radiation seeker that locks on to radar emissions after launch, making it ideal for attacking SAM sites at medium range.
- Available as a single mount (`ARM-45`, x1) on the T/A-30 Compass, VT-7 Vagrant, UH-90 Ibis, SAH-46 Chicane, A-19 Brawler, FS-12 Revoker, and FS-20 Vortex, and as a double mount (`ARM-45 x2`) on the UH-90 Ibis, FS-20 Vortex, KR-67 Ifrit, and EW-25 Medusa.

### SAH-46 Chicane Changes:
- Gives the Chicane internal bays AGR-18 Lynchpin (x14) and AGR-24 Kingpin (x8) double rocket pod options.
- Optionally gives the Chicane single (x1) or double (x2) AAM-24 Scythe mounts on hardpoint set 2.
- Includes a symmetry fix to properly center the right internal weapon bay pylon.

### EW-25 Medusa Changes:
- Buffs the Medusa's laser by lowering its energy consumption from `120` to `60` power draw.
  - This gives it a new role as a decent-ish area defence unit.
- Gives the Medusa AGR-18 Lynchpin (x14) and AGR-24 Kingpin (x8) double rocket pod options on hardpoint sets 3 and 4.
- Gives the Medusa AGR-18 Lynchpin (x21) and AGR-24 Kingpin (x12) triple rocket pod options on hardpoint sets 3 and 4.
- Gives the Medusa RAM-45 x3 launchers on hardpoint sets 3 and 4.
- Gives the Medusa internal RAM-45 x3 launchers on hardpoint set 1.
- Gives the Medusa R9 Stratolance x2 launchers on hardpoint sets 3 and 4.
- Gives the Medusa internal R9 Stratolance x2 launchers on hardpoint set 1.
- Gives the Medusa ARM-45 x2 launchers on hardpoint sets 3 and 4, a Dorsal Radar Jamming Pod on hardpoint set 2, MMR-S3 x3 and Eyeball Mk.II x2 on hardpoint set 4, and expanded internal/external bomb options (PAB-125, PAB-250, GPO-500, PAB-80LR, PAB-250LR, and GPO-2P Auger).

### C-75 Mercator Changes:
- Gives the Mercator internal R9 Stratolance x8 launchers on hardpoint sets 1 and 2.
- Supports SARH missile guidance through the Mercator's AESA radar. SARH weapons were overhauled to keep track of onboard radar power state, damage, detachment, radar gimbal cone limits, and line of sight. (They act like real SARH now!)
- Increases the Mercator's customizable cargo bay weight capacity from vanilla `130000` kg (`130t`) to a default of `200000` kg (`200t`).

### Hexhound UGV Variants:
Adds four new Hexhound UGV variants via Blueprinter:
- **Hexhound ATGM:** An anti-armour variant equipped with a large, long-range multiple ATGM launcher. Due to its limited internal volume, it only carries 4 ATGMs, requiring a nearby munitions unit to be effective in prolonged engagements.
- **Hexhound CRAM:** Equipped with a 12.7mm CRAM turret, capable of engaging aircraft and lightly armored targets such as bombs and UGVs.
- **Hexhound IFV:** Equipped with a 25mm automatic cannon, capable of damaging most enemy combatants.
- **Hexhound Munitions:** A support variant capable of rearming friendly units within 300m.

### AeroSentry SPAAG Changes:
- Adds a master toggle to consolidate the AeroSentry SPAAG gun ammo into a single magazine.
- Lets you tune the magazine capacity and total magazine count away from vanilla values.
- Default values are set to `1025` magazine capacity and `0` magazine count, which retains the vanilla total ammo but removes the burst behaviour. 
- This significantly improves the AeroSentry's sustained fire profile while keeping the total ammo budget intact. (Almost as capable as Anvil now)

### Shard Class Corvette Changes:
- Adds a master toggle to consolidate the Shard Class Corvette 57mm cannon ammo into a single magazine.
- Default values are `1206` magazine capacity and `0` magazine count, allowing it to fire continuously.

### Dynamo Class Destroyer Changes:
- Adds a master toggle that sets the Dynamo railgun's self-destruct VFX to the explosion effect used by the `explosion_10kg` payload. (It lacked VFX before)


### Annex Carrier Changes:
- Adds an optional arresting cable system to the Annex Carrier using Hyperion Fleet Carrier style cable placement.

### Cursor LFD Changes:
- Adds an optional arresting cable system to the Cursor LFD using the same Hyperion Fleet Carrier style cable layout.
- The cables are stronger on the Cursor to compensate for the shorter deck.

### Cargo Weight Capacity Changes:
Adds per-aircraft toggles and customizable cargo bay weight capacities.
For aircraft with split Front/Rear cargo bays, the smaller bays are automatically set to an equal share (half each) of the configured main bay value:
- **UH-90 Ibis:** default `20000` kg (`20t`) main bay, `10000` kg (`10t`) front/rear bays (vanilla is `6500` kg / `6.5t` main, `3500` kg / `3.5t` front/rear).
- **VL-49 Tarantula:** default `80000` kg (`80t`) main bay, `40000` kg (`40t`) front/rear bays (vanilla is `20000` kg / `20t` main, `10000` kg / `10t` front/rear).
- **C-75 Mercator:** default `200000` kg (`200t`) main bay (vanilla is `130000` kg / `130t`).
Those changes are primarily felt on Tarantula, which can now carry a few more truck variants. Ibis and Mercator are volume limited, not weight limited.

### Canopy Glass Visibility Changes:
Adds switchable interior canopy glass visibility toggles across all 13 airframes (exterior damage decals stay intact):
- CI-22 Cricket, T/A-30 Compass, VT-7 Vagrant, UH-90 Ibis, SAH-46 Chicane, A-19 Brawler, FS-12 Revoker, FS-20 Vortex, VL-49 Tarantula, KR-67 Ifrit, EW-25 Medusa, SFB-81 Darkreach, and Alkyon AB-4.
This helps people who are annoyed by strong glare and dirt on the glass.

### Expanded Blueprint Weapon Options Across Airframes:
Adds the following customizable blueprint loadout options across multiple airframes.  
Toggling any option off in config removes it from hardpoints, blocks it from saved/synced loadouts, and keeps the AI from picking it.  
Hardpoint sets start at `0` and increase from left to right in the loadout selection screen.

- **CI-22 Cricket:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint sets 2 and 3.

- **T/A-30 Compass:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint set 1.
  - ARM-45 (x1) on hardpoint sets 1 and 2.

- **VT-7 Vagrant:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint set 3.
  - ARM-45 (x1) on hardpoint sets 3 and 4.

- **UH-90 Ibis:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint sets 0 and 1.
  - Asymmetric pylons are always considered separately, so 0 and 1 in this case are the stubs.
  - ARM-45 (x1) and ARM-45 (x2) on hardpoint sets 0 and 1.
  - Light Radar Jamming Pod on hardpoint sets 0 and 1.
  - Radome on hardpoint set 4 (front cargo bay).

- **SAH-46 Chicane:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on its internal bay.
  - Optional AAM-24 Scythe x1 or x2 mount on hardpoint set 2.
  - ARM-45 (x1) on hardpoint sets 2, 3, and 4.

- **A-19 Brawler:**
  - ARM-45 (x1) on hardpoint sets 5, 6, and 7.

- **FS-12 Revoker:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint set 2.
  - AGR-18 Lynchpin (x21) triple and AGR-24 Kingpin (x12) triple on hardpoint set 2.
  - ARM-45 (x1) on hardpoint sets 2 and 3.

- **FS-20 Vortex:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint set 3.
  - ARM-45 (x2) on hardpoint set 3 and ARM-45 (x1) on hardpoint set 4.

- **VL-49 Tarantula:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint sets 4 and 5.
  - 20mm CIWS rotary cannon on hardpoint set 3.
  - 57mm Flak side mount on hardpoint set 2.
  - 57mm belly mount on hardpoint set 2.

- **KR-67 Ifrit:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint set 4.
  - ARM-45 (x2) on hardpoint sets 4 and 5.

- **EW-25 Medusa:**
  - AGR-18 Lynchpin (x14) double and AGR-24 Kingpin (x8) double on hardpoint sets 3 and 4.
  - AGR-18 Lynchpin (x21) triple and AGR-24 Kingpin (x12) triple on hardpoint sets 3 and 4.
  - ARM-45 (x2) on hardpoint sets 3 and 4.
  - Dorsal Radar Jamming Pod on hardpoint set 2. (For a total of 5 if no weapons are taken)
  - MMR-S3 (x3) and Eyeball Mk.II (x2) on hardpoint set 4.
  - External bombs: PAB-125 (x4), PAB-250 (x3), GPO-500 (x2), PAB-80LR (x4), and GPO-2P Auger (x1) on hardpoint sets 3 and 4; PAB-250LR (x2) on hardpoint set 4.
  - Internal bombs: PAB-125 (x6), PAB-250 (x3), GPO-500 (x4), PAB-250LR (x3), and GPO-2P Auger (x2) on hardpoint set 1.
  - RAM-45 x3 launchers on hardpoint sets 3 and 4.
  - Internal RAM-45 x3 launchers on hardpoint set 1.
  - R9 Stratolance x2 launchers on hardpoint sets 3 and 4.
  - Internal R9 Stratolance x2 launchers on hardpoint set 1.

- **SFB-81 Darkreach:**
  - Internal R9 Stratolance x4 launchers on hardpoint sets 1, 2, and 3.

- **C-75 Mercator:**
  - Internal R9 Stratolance x8 launchers on hardpoint sets 1 and 2.

## More things are planned and in active development! :D
If you have any other changes you'd like to see, sound them out in the issues section or on the Discord mod forums. I'll keep track and consider all of them. <3
Things that just tweak values and take loadouts from other airframes are relatively easy to code.
Changing the scripts / logic in the game (i.e. SARH relocking infinitely, which I did implement eventually) is quite a bit harder to do. But I'll still try! :D

I love when you guys offer feedback, so please let me know what you think so I get the motivation to keep working on this project!
I hope you have a wonderful day and have fun! <3
