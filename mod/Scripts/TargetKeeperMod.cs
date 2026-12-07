using System.Collections.Generic;
using System.Globalization;
using Pug.UnityExtensions;
using PugMod;
using PugTilemap;
using TargetKeeperOptions;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEngine;
using Object = UnityEngine.Object;

// Target Keeper 1.0 - works with Core Keeper 1.3.1. Rewrite of the AutoTarget mod.
//
// Auto-aim: while you attack with a weapon, the aim goes to the closest enemy. Lock: pin one enemy.
// Works with keyboard + mouse and with a controller.
//
// How it works (no Harmony):
// - The game's SendClientInputSystem (client world, last in RunSimulationSystemGroup) builds the
//   local player's ClientInput every frame (aim, targeting direction, facing direction, world point)
//   and stores it in ClientInputData (what is sent to the server), ClientInputForLatestFrameCD and
//   ClientInputHistoryCD. TargetKeeperSystem runs right after it, in the same group, and rewrites
//   those fields toward the target. The old mod patched the game's methods with Harmony instead.
// - The aim is only changed while it matters (see TargetKeeperSettings): you are pressing attack,
//   the held item is a weapon, the target is in range and there is no wall between you and it, and
//   (controller) you are not aiming with the right stick yourself. Everything else (mining, digging,
//   placing, walking next to a wall) keeps the game's own facing.
// - The line of sight test is the game's own wall raycast (SinglePugMap.RaycastWalls), the same one
//   that stops enemy attacks behind walls.
//
// Plain EntityQuery/EntityManager code (no Entities.ForEach or SystemAPI), so it does not depend on
// Unity source-generated files. No System.Reflection (the mod loader forbids it).

public class TargetKeeperMod : IMod
{
    // Also the config folder name: <game config>/mods/TargetKeeper/.
    public const string MOD_NAME = "TargetKeeper";
    public const string MOD_VERSION = "1.0";

    private const double ConfigRefreshInterval = 5.0;
    private const float LongPressSeconds = 0.5f;
    // Keep holding this long and auto-aim turns off even when a lock was just released.
    private const float VeryLongPressSeconds = 1.5f;

    private World _clientWorld;
    private bool _clientPending;
    private double _nextConfigRefresh;

    // Gamepad button state (tap = next target, hold = release).
    private bool _padWasDown;
    private float _padDownAt;
    private bool _padLongFired;
    private bool _padOffFired;

    public void EarlyInit()
    {
        Debug.Log($"[{MOD_NAME}] Loading v{MOD_VERSION}");
        API.Client.OnWorldCreated += OnClientWorldCreated;
        API.Client.OnWorldDestroyed += OnClientWorldDestroyed;
    }

    public void Init()
    {
        TargetKeeperConfig.Reload();
        TargetKeeperState.AutoAim = TargetKeeperConfig.AutoAimAtStart;
        TargetKeeperState.Unloaded = false;
        Debug.Log($"[{MOD_NAME}] Loaded v{MOD_VERSION} ({TargetKeeperConfig.Describe()})");
        RegisterOptionsMenu();
        _clientPending = true;
        TryRegister();
    }

    public void Shutdown()
    {
        API.Client.OnWorldCreated -= OnClientWorldCreated;
        API.Client.OnWorldDestroyed -= OnClientWorldDestroyed;
        // The system stays in the world until it is closed; this makes it do nothing.
        TargetKeeperState.Unloaded = true;
        TargetKeeperState.ClearTargets();
        TargetRings.ClearAll();
        _clientWorld = null;
    }

    public void ModObjectLoaded(Object obj)
    {
    }

    // Options > Interface > Target Keeper. Everything here is client-side: only your own game matters.
    private static void RegisterOptionsMenu()
    {
        ModOptionsMenu.Register("Target Keeper", "Target Keeper", new[]
        {
            ModMenuOption.Toggle("Auto-aim", "Mira automÃƒÆ’Ã‚Â¡tica",
                () => TargetKeeperState.AutoAim, v => TargetKeeperState.AutoAim = v),
            ModMenuOption.Toggle("Auto-aim on at start", "Mira automÃƒÆ’Ã‚Â¡tica ao iniciar",
                () => TargetKeeperConfig.AutoAimAtStart, TargetKeeperConfig.SetAutoAimAtStart),
            ModMenuOption.Choice("Targeting range", "Alcance da mira",
                new[] { 5f, 8f, 10f, 12f, 15f, 20f, 25f, 30f, 40f }, "{0} tiles", "{0} blocos",
                () => TargetKeeperConfig.Range, TargetKeeperConfig.SetRange),
            ModMenuOption.Toggle("Only hostile enemies", "SÃƒÆ’Ã‚Â³ inimigos hostis",
                () => TargetKeeperConfig.OnlyHostile, TargetKeeperConfig.SetOnlyHostile),
            ModMenuOption.Toggle("Ignore enemies behind walls", "Ignorar inimigos atrÃƒÆ’Ã‚Â¡s de paredes",
                () => TargetKeeperConfig.RequireLineOfSight, TargetKeeperConfig.SetRequireLineOfSight),
            ModMenuOption.Toggle("Only while attacking", "SÃƒÆ’Ã‚Â³ enquanto ataca",
                () => TargetKeeperConfig.OnlyWhileAttacking, TargetKeeperConfig.SetOnlyWhileAttacking),
            ModMenuOption.Toggle("Only with weapons", "SÃƒÆ’Ã‚Â³ com armas",
                () => TargetKeeperConfig.WeaponsOnly, TargetKeeperConfig.SetWeaponsOnly),
            ModMenuOption.Choice("Prefer where I aim", "Preferir onde eu miro",
                new[] { 0f, 0.5f, 1f, 2f, 3f }, "{0}", "{0}",
                () => TargetKeeperConfig.DirectionBias, TargetKeeperConfig.SetDirectionBias),
            ModMenuOption.Choice("Danger priority (0 off, 1 mild, 2 strong)", "Prioridade por perigo (0 nÃƒÆ’Ã‚Â£o, 1 leve, 2 forte)",
                new[] { 0f, 1f, 2f }, "{0}", "{0}",
                () => TargetKeeperConfig.DangerPriority, v => TargetKeeperConfig.SetDangerPriority((int)v)),
            ModMenuOption.Toggle("Bosses first", "Chefes primeiro",
                () => TargetKeeperConfig.BossPriority, TargetKeeperConfig.SetBossPriority),
            ModMenuOption.Choice("Melee reach (0 = no limit)", "Alcance corpo a corpo (0 = sem limite)",
                new[] { 0f, 3f, 4f, 5f, 6f, 8f, 10f, 15f }, "{0} tiles", "{0} blocos",
                () => TargetKeeperConfig.MeleeRange, TargetKeeperConfig.SetMeleeRange),
            ModMenuOption.Toggle("Lead moving targets (bows, throwing)", "Antecipar alvos em movimento (arcos, arremesso)",
                () => TargetKeeperConfig.LeadTarget, TargetKeeperConfig.SetLeadTarget),
            ModMenuOption.Choice("Projectile speed (before the first shot)", "Velocidade do projÃƒÆ’Ã‚Â©til (antes do 1Ãƒâ€šÃ‚Âº tiro)",
                new[] { 6f, 8f, 10f, 12f, 16f, 20f, 25f, 30f, 40f }, "{0} tiles/s", "{0} blocos/s",
                () => TargetKeeperConfig.ProjectileSpeed, TargetKeeperConfig.SetProjectileSpeed),
            ModMenuOption.Toggle("Right stick pauses auto-aim", "AnalÃƒÆ’Ã‚Â³gico direito pausa a mira",
                () => TargetKeeperConfig.StickOverridesAim, TargetKeeperConfig.SetStickOverridesAim),
            ModMenuOption.Toggle("Turn the character to the target", "Virar o personagem para o alvo",
                () => TargetKeeperConfig.FaceTarget, TargetKeeperConfig.SetFaceTarget),
            ModMenuOption.Choice("Release lock out of sight after", "Soltar trava sem ver o alvo apÃƒÆ’Ã‚Â³s",
                new[] { 0f, 0.5f, 1f, 1.5f, 3f, 5f, 10f, 30f }, "{0} s", "{0} s",
                () => TargetKeeperConfig.LockLostSeconds, TargetKeeperConfig.SetLockLostSeconds),
            ModMenuOption.Toggle("Target circle", "CÃƒÆ’Ã‚Â­rculo no alvo",
                () => TargetKeeperConfig.Highlight, TargetKeeperConfig.SetHighlight),
        });
    }

    public void Update()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (now >= _nextConfigRefresh)
        {
            _nextConfigRefresh = now + ConfigRefreshInterval;
            TargetKeeperConfig.Reload();
        }
        ModOptionsMenu.Update();
        TryRegister();

        PlayerController player = Manager.main != null ? Manager.main.player : null;
        if (player == null)
        {
            TargetRings.ClearAll();
            return;
        }

        HandleInput(player);
        TargetRings.Tick();
    }

    private void OnClientWorldCreated()
    {
        _clientPending = true;
        TryRegister();
    }

    private void OnClientWorldDestroyed()
    {
        _clientWorld = null;
        _clientPending = false;
        TargetKeeperState.ClearTargets();
        TargetRings.ClearAll();
    }

    // The game's systems may not all exist yet when the world-created event fires, so
    // registration is retried every frame until SendClientInputSystem can be found.
    private void TryRegister()
    {
        if (!_clientPending)
        {
            return;
        }
        World world = GetClientWorld();
        if (world == null)
        {
            return;
        }
        if (world == _clientWorld || TargetKeeperSystem.TryRegister(world))
        {
            _clientWorld = world;
            _clientPending = false;
        }
    }

    private static World GetClientWorld()
    {
        try
        {
            World world = API.Client.World;
            return world != null && world.IsCreated ? world : null;
        }
        catch (System.Exception)
        {
            return null; // ECS manager not ready yet.
        }
    }

    // ---- input ----

    private void HandleInput(PlayerController player)
    {
        if (SendClientInputSystem.PlayerInputBlocked())
        {
            _padWasDown = false;
            return;
        }

        if (TargetKeeperConfig.ToggleKey != KeyCode.None && Input.GetKeyDown(TargetKeeperConfig.ToggleKey))
        {
            ToggleAutoAim();
        }
        if (TargetKeeperConfig.LockKey != KeyCode.None && Input.GetKeyDown(TargetKeeperConfig.LockKey))
        {
            if (TargetKeeperState.Locked != Entity.Null)
            {
                TargetKeeperState.RequestRelease = true;
            }
            else
            {
                TargetKeeperState.RequestLockUnderCursor = true;
            }
        }

        HandleGamepad();
    }

    private static void ToggleAutoAim()
    {
        TargetKeeperState.AutoAim = !TargetKeeperState.AutoAim;
        if (!TargetKeeperState.AutoAim)
        {
            TargetKeeperState.Auto = Entity.Null;
        }
        if (TargetKeeperConfig.DebugLogging)
        {
            Debug.Log($"[{MOD_NAME}] Auto-aim {(TargetKeeperState.AutoAim ? "ON" : "OFF")}");
        }
    }

    // Controller: one button (default: click the right stick, R3).
    //   tap  : auto-aim off -> turns it on; on -> locks the next target (clockwise around you).
    //   hold : releases the lock; with no lock, turns auto-aim off. Keep holding (1.5 s) to turn it off for sure.
    private void HandleGamepad()
    {
        bool down = false;
        bool modifierOk = true;
        bool any = false;
        foreach (Rewired.Joystick joystick in GamepadList())
        {
            Rewired.IGamepadTemplate pad = joystick.GetTemplate<Rewired.IGamepadTemplate>();
            if (pad == null)
            {
                continue;
            }
            any = true;
            if (TargetKeeperConfig.DebugLogging)
            {
                DebugLogPressedButtons(pad);
            }
            if (TargetKeeperConfig.GamepadModifier.Length > 0)
            {
                Rewired.IControllerTemplateButton modifier = PickButton(pad, TargetKeeperConfig.GamepadModifier);
                modifierOk = modifier != null && modifier.value;
            }
            Rewired.IControllerTemplateButton button = PickButton(pad, TargetKeeperConfig.GamepadButton);
            if (button != null && button.value)
            {
                down = true;
            }
        }
        if (!any)
        {
            _padWasDown = false;
            return;
        }
        down = down && modifierOk;

        float now = Time.realtimeSinceStartup;
        if (down && !_padWasDown)
        {
            _padDownAt = now;
            _padLongFired = false;
            _padOffFired = false;
        }
        if (down && _padLongFired && !_padOffFired && now - _padDownAt >= VeryLongPressSeconds)
        {
            _padOffFired = true;
            if (TargetKeeperState.AutoAim)
            {
                ToggleAutoAim();
            }
        }
        if (down && !_padLongFired && now - _padDownAt >= LongPressSeconds)
        {
            _padLongFired = true;
            if (TargetKeeperState.Locked != Entity.Null)
            {
                TargetKeeperState.RequestRelease = true;
            }
            else if (TargetKeeperState.AutoAim)
            {
                ToggleAutoAim();
            }
        }
        if (!down && _padWasDown && !_padLongFired)
        {
            if (!TargetKeeperState.AutoAim)
            {
                ToggleAutoAim();
            }
            else
            {
                TargetKeeperState.RequestCycle = true;
            }
        }
        _padWasDown = down;
    }

    private static IList<Rewired.Joystick> GamepadList()
    {
        PlayerController player = Manager.main.player;
        PlayerInput input = player != null ? player.inputModule : null;
        if (input == null || input.rewiredPlayer == null)
        {
            return new List<Rewired.Joystick>();
        }
        return input.rewiredPlayer.controllers.Joysticks;
    }

    private static string Norm(string value)
    {
        return value.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
    }

    private static Rewired.IControllerTemplateButton PickButton(Rewired.IGamepadTemplate pad, string name)
    {
        switch (Norm(name))
        {
            case "a": return pad.a;
            case "b": return pad.b;
            case "x": return pad.x;
            case "y": return pad.y;
            case "leftbumper": case "lb": return pad.leftBumper;
            case "rightbumper": case "rb": return pad.rightBumper;
            case "back": case "select": case "view": return pad.back;
            case "start": case "menu": return pad.start;
            case "leftstickbutton": case "l3": return pad.leftStick.press;
            case "rightstickbutton": case "r3": return pad.rightStick.press;
            case "dpadup": return pad.dPad.up;
            case "dpaddown": return pad.dPad.down;
            case "dpadleft": return pad.dPad.left;
            case "dpadright": return pad.dPad.right;
            default: return null;
        }
    }

    // debugLogging: prints every gamepad button you press, to find a free one for gamepadButton.
    private static void DebugLogPressedButtons(Rewired.IGamepadTemplate pad)
    {
        string[] names =
        {
            "A", "B", "X", "Y", "LeftBumper", "RightBumper", "Back", "Start",
            "LeftStickButton", "RightStickButton", "DPadUp", "DPadDown", "DPadLeft", "DPadRight",
        };
        for (int i = 0; i < names.Length; i++)
        {
            Rewired.IControllerTemplateButton button = PickButton(pad, names[i]);
            if (button != null && button.justPressed)
            {
                Debug.Log($"[{MOD_NAME}] Gamepad button pressed: {names[i]}");
            }
        }
    }
}

// ---- config ----

// One file per setting: <game config>/mods/TargetKeeper/cfg-<name>.json, edit its "value".
// (The game's config API cannot store a whole settings object from a mod. Plain numbers, true/false
// and text work.) The files are re-read every few seconds, so changes apply without restarting the game.
// A missing or invalid setting falls back to its default.
public class TargetKeeperSettings
{
    // Auto-aim is on when the game starts.
    public bool autoAimAtStart = false;
    // Enemies farther than this (tiles) are ignored.
    public float targetingRange = 12f;
    // Only enemies that are hostile to you: farm animals, critters and neutral creatures are never targets.
    public bool onlyHostile = true;
    // How much enemies that are fighting you come first: 0 = closest only, 1 = mild, 2 = strong.
    // Enemies that just hit you, then enemies chasing or attacking, then idle ones.
    public int dangerPriority = 1;
    // Bosses come before their minions.
    public bool bossPriority = false;
    // Melee weapons only auto-target enemies within this many tiles (0 = same as targetingRange).
    public float meleeRange = 6f;
    // Bows, guns and throwing weapons aim ahead of a moving enemy. The faster the enemy, the more it leads.
    public bool leadTarget = true;
    // Projectile speed (tiles per second) used until the mod has seen the weapon's real projectile (first shot).
    public float projectileSpeed = 10f;
    // Ignore enemies behind walls. This is what stops the character from turning to enemies you cannot reach.
    public bool requireLineOfSight = true;
    // Only turn toward the target while the attack button is held. Off = always face the target.
    public bool onlyWhileAttacking = true;
    // Only for weapons (melee, ranged, beam, summoning, throwing, casting). Pickaxes, shovels, hoes and the like keep the game's aim.
    public bool weaponsOnly = true;
    // 0 = closest enemy. Higher = prefers enemies in the direction you aim (stick, cursor) or face.
    public float directionBias = 1f;
    // Controller: moving the right stick yourself pauses auto-aim while you do.
    public bool stickOverridesAim = true;
    // Also turn the character (melee swings) toward the target, not only the shots.
    public bool faceTarget = true;
    // A locked enemy is released after being out of sight for this long (seconds).
    public float lockLostSeconds = 1.5f;
    // Circles on the locked (gold) and auto-aim (cyan) targets.
    public bool highlight = true;
    // Keyboard: toggle auto-aim / lock the enemy under the cursor. Unity KeyCode names ("None" disables).
    public string toggleKey = "F";
    public string lockKey = "T";
    // Controller: tap = next target, hold = release. Names: A B X Y LeftBumper RightBumper Back Start
    // LeftStickButton RightStickButton DPadUp DPadDown DPadLeft DPadRight. Empty = no controller button.
    public string gamepadButton = "RightStickButton";
    // Optional: this button must be held too (a chord), e.g. "LeftBumper". Empty = none.
    public string gamepadModifier = "";
    // Writes what the mod does to Player.log (also every gamepad button pressed).
    public bool debugLogging = false;
}

public static class TargetKeeperConfig
{
    private const string Section = "cfg";

    private static IConfigEntry<int> _dangerEntry;
    private static IConfigEntry<bool> _bossEntry, _leadEntry;
    private static IConfigEntry<float> _meleeRangeEntry, _projectileSpeedEntry;
    private static IConfigEntry<bool> _onlyHostileEntry, _autoAimAtStartEntry, _requireLosEntry, _onlyWhileAttackingEntry, _weaponsOnlyEntry,
        _stickOverridesEntry, _faceTargetEntry, _highlightEntry, _debugEntry;
    private static IConfigEntry<float> _rangeEntry, _biasEntry, _lockLostEntry;
    private static IConfigEntry<string> _toggleKeyEntry, _lockKeyEntry, _padButtonEntry, _padModifierEntry;
    private static string _lastDescription;

    public static bool AutoAimAtStart { get; private set; }
    public static float Range { get; private set; } = 12f;
    public static bool OnlyHostile { get; private set; } = true;
    public static int DangerPriority { get; private set; } = 1;
    public static bool BossPriority { get; private set; }
    public static float MeleeRange { get; private set; } = 6f;
    public static bool LeadTarget { get; private set; } = true;
    public static float ProjectileSpeed { get; private set; } = 10f;
    public static bool RequireLineOfSight { get; private set; } = true;
    public static bool OnlyWhileAttacking { get; private set; } = true;
    public static bool WeaponsOnly { get; private set; } = true;
    public static float DirectionBias { get; private set; } = 1f;
    public static bool StickOverridesAim { get; private set; } = true;
    public static bool FaceTarget { get; private set; } = true;
    public static float LockLostSeconds { get; private set; } = 1.5f;
    public static bool Highlight { get; private set; } = true;
    public static KeyCode ToggleKey { get; private set; } = KeyCode.F;
    public static KeyCode LockKey { get; private set; } = KeyCode.T;
    public static string GamepadButton { get; private set; } = "RightStickButton";
    public static string GamepadModifier { get; private set; } = "";
    public static bool DebugLogging { get; private set; }

    public static void Reload()
    {
        var d = new TargetKeeperSettings();
        var s = new TargetKeeperSettings
        {
            autoAimAtStart = Read(ref _autoAimAtStartEntry, "autoAimAtStart", d.autoAimAtStart,
                "true = auto-aim is on when the game starts (default false)."),
            targetingRange = Read(ref _rangeEntry, "targetingRange", d.targetingRange,
                "Enemies farther than this many tiles are ignored (default 12, allowed 3 to 40)."),
            onlyHostile = Read(ref _onlyHostileEntry, "onlyHostile", d.onlyHostile,
                "true = only enemies hostile to you; farm animals, critters and neutral creatures are never targets (default true)."),
            dangerPriority = Read(ref _dangerEntry, "dangerPriority", d.dangerPriority,
                "Enemies fighting you come first: 0 = closest only, 1 = mild, 2 = strong (default 1)."),
            bossPriority = Read(ref _bossEntry, "bossPriority", d.bossPriority,
                "true = bosses come before their minions (default false)."),
            meleeRange = Read(ref _meleeRangeEntry, "meleeRange", d.meleeRange,
                "Melee weapons only auto-target enemies within this many tiles, 0 = same as targetingRange (default 6, allowed 0 to 40)."),
            leadTarget = Read(ref _leadEntry, "leadTarget", d.leadTarget,
                "true = bows, guns and throwing weapons aim ahead of moving enemies; the faster the enemy, the more (default true)."),
            projectileSpeed = Read(ref _projectileSpeedEntry, "projectileSpeed", d.projectileSpeed,
                "Projectile speed in tiles per second, only used by leadTarget until the mod sees the weapon's real projectile on the first shot (default 10, allowed 4 to 60)."),
            requireLineOfSight = Read(ref _requireLosEntry, "requireLineOfSight", d.requireLineOfSight,
                "true = ignore enemies behind walls (default true)."),
            onlyWhileAttacking = Read(ref _onlyWhileAttackingEntry, "onlyWhileAttacking", d.onlyWhileAttacking,
                "true = turn toward the target only while the attack button is held (default true)."),
            weaponsOnly = Read(ref _weaponsOnlyEntry, "weaponsOnly", d.weaponsOnly,
                "true = only for weapons; pickaxes, shovels and other tools keep the game's aim (default true)."),
            directionBias = Read(ref _biasEntry, "directionBias", d.directionBias,
                "0 = closest enemy; higher = prefers enemies where you aim or face (default 1, allowed 0 to 3)."),
            stickOverridesAim = Read(ref _stickOverridesEntry, "stickOverridesAim", d.stickOverridesAim,
                "Controller: true = moving the right stick pauses auto-aim (default true)."),
            faceTarget = Read(ref _faceTargetEntry, "faceTarget", d.faceTarget,
                "true = the character also turns toward the target, so melee swings hit it (default true)."),
            lockLostSeconds = Read(ref _lockLostEntry, "lockLostSeconds", d.lockLostSeconds,
                "A locked enemy is released after being out of sight this many seconds (default 1.5, allowed 0 to 30)."),
            highlight = Read(ref _highlightEntry, "highlight", d.highlight,
                "true = draw a circle on the target (default true)."),
            toggleKey = Read(ref _toggleKeyEntry, "toggleKey", d.toggleKey,
                "Keyboard key that turns auto-aim on or off (Unity KeyCode name, default F, None = off)."),
            lockKey = Read(ref _lockKeyEntry, "lockKey", d.lockKey,
                "Keyboard key that locks the enemy under the cursor, or releases the lock (default T, None = off)."),
            gamepadButton = Read(ref _padButtonEntry, "gamepadButton", d.gamepadButton,
                "Controller button: tap = auto-aim on / next target, hold = release. A B X Y LeftBumper RightBumper Back Start " +
                "LeftStickButton RightStickButton DPadUp DPadDown DPadLeft DPadRight (default RightStickButton, empty = off)."),
            gamepadModifier = Read(ref _padModifierEntry, "gamepadModifier", d.gamepadModifier,
                "Optional controller button that must be held with gamepadButton, same names (default empty = none)."),
            debugLogging = Read(ref _debugEntry, "debugLogging", d.debugLogging,
                "true = write what the mod does and every controller button pressed to Player.log (default false)."),
        };
        Apply(s);

        string description = Describe();
        if (_lastDescription != null && description != _lastDescription)
        {
            Debug.Log($"[{TargetKeeperMod.MOD_NAME}] Settings changed: {description}");
        }
        _lastDescription = description;
    }

    // Registers the setting's file the first time (writing the default), then reads its "value".
    private static T Read<T>(ref IConfigEntry<T> entry, string key, T defaultValue, string description)
    {
        try
        {
            if (entry == null)
            {
                entry = API.Config.Register(TargetKeeperMod.MOD_NAME, Section, description, key, defaultValue);
            }
            return entry.Value;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[{TargetKeeperMod.MOD_NAME}] Could not read cfg-{key}.json, using the default: {e.Message}");
            return defaultValue;
        }
    }

    private static void Apply(TargetKeeperSettings s)
    {
        AutoAimAtStart = s.autoAimAtStart;
        Range = Clamp(s.targetingRange, 3f, 40f, 12f);
        OnlyHostile = s.onlyHostile;
        DangerPriority = math.clamp(s.dangerPriority, 0, 2);
        BossPriority = s.bossPriority;
        MeleeRange = Clamp(s.meleeRange, 0f, 40f, 6f);
        LeadTarget = s.leadTarget;
        ProjectileSpeed = Clamp(s.projectileSpeed, 4f, 60f, 10f);
        RequireLineOfSight = s.requireLineOfSight;
        OnlyWhileAttacking = s.onlyWhileAttacking;
        WeaponsOnly = s.weaponsOnly;
        DirectionBias = Clamp(s.directionBias, 0f, 3f, 1f);
        StickOverridesAim = s.stickOverridesAim;
        FaceTarget = s.faceTarget;
        LockLostSeconds = Clamp(s.lockLostSeconds, 0f, 30f, 1.5f);
        Highlight = s.highlight;
        ToggleKey = ParseKey(s.toggleKey, KeyCode.F);
        LockKey = ParseKey(s.lockKey, KeyCode.T);
        GamepadButton = s.gamepadButton ?? "";
        GamepadModifier = s.gamepadModifier ?? "";
        DebugLogging = s.debugLogging;
    }

    private static float Clamp(float value, float min, float max, float fallback)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
        {
            return fallback;
        }
        return math.clamp(value, min, max);
    }

    private static KeyCode ParseKey(string value, KeyCode fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }
        return System.Enum.TryParse(value.Trim(), true, out KeyCode key) ? key : fallback;
    }

    // Used by the in-game menu: write the setting's file, then apply it right away.
    public static void SetAutoAimAtStart(bool value) => Write(_autoAimAtStartEntry, value);
    public static void SetRange(float value) => Write(_rangeEntry, value);
    public static void SetOnlyHostile(bool value) => Write(_onlyHostileEntry, value);
    public static void SetDangerPriority(int value) => Write(_dangerEntry, value);
    public static void SetBossPriority(bool value) => Write(_bossEntry, value);
    public static void SetMeleeRange(float value) => Write(_meleeRangeEntry, value);
    public static void SetLeadTarget(bool value) => Write(_leadEntry, value);
    public static void SetProjectileSpeed(float value) => Write(_projectileSpeedEntry, value);
    public static void SetRequireLineOfSight(bool value) => Write(_requireLosEntry, value);
    public static void SetOnlyWhileAttacking(bool value) => Write(_onlyWhileAttackingEntry, value);
    public static void SetWeaponsOnly(bool value) => Write(_weaponsOnlyEntry, value);
    public static void SetDirectionBias(float value) => Write(_biasEntry, value);
    public static void SetStickOverridesAim(bool value) => Write(_stickOverridesEntry, value);
    public static void SetFaceTarget(bool value) => Write(_faceTargetEntry, value);
    public static void SetLockLostSeconds(float value) => Write(_lockLostEntry, value);
    public static void SetHighlight(bool value) => Write(_highlightEntry, value);

    private static void Write<T>(IConfigEntry<T> entry, T value)
    {
        if (entry == null)
        {
            return;
        }
        entry.Value = value;
        Reload();
    }

    public static string Describe()
    {
        return string.Format(CultureInfo.InvariantCulture,
            "onlyHostile=" + OnlyHostile + " dangerPriority=" + DangerPriority + " bossPriority=" + BossPriority +
            " meleeRange=" + MeleeRange.ToString(CultureInfo.InvariantCulture) + " leadTarget=" + LeadTarget +
            " projectileSpeed=" + ProjectileSpeed.ToString(CultureInfo.InvariantCulture) + " targetingRange={0} requireLineOfSight={1} onlyWhileAttacking={2} weaponsOnly={3} directionBias={4} " +
            "stickOverridesAim={5} faceTarget={6} lockLostSeconds={7} highlight={8} toggleKey={9} lockKey={10} " +
            "gamepadButton={11} gamepadModifier={12} autoAimAtStart={13} debugLogging={14}",
            Range, RequireLineOfSight, OnlyWhileAttacking, WeaponsOnly, DirectionBias, StickOverridesAim, FaceTarget,
            LockLostSeconds, Highlight, ToggleKey, LockKey, GamepadButton, GamepadModifier, AutoAimAtStart, DebugLogging);
    }
}

// ---- shared state ----

public static class TargetKeeperState
{
    public static bool Unloaded;
    // Auto-aim toward the best enemy is on.
    public static bool AutoAim;
    // Manually locked enemy.
    public static Entity Locked = Entity.Null;
    // Enemy chosen by auto-aim (while nothing is locked).
    public static Entity Auto = Entity.Null;
    // The current target is in sight and in range: the aim is redirected to Direction.
    public static bool HasAim;
    // Unit vector on the map plane (x, z) toward the current target (or the spot to lead it to).
    public static float2 Direction;
    // The world point being aimed at (x, z): the target, or ahead of it when leading a moving target.
    public static float2 AimWorld;

    // Requests from the hotkeys, handled by TargetKeeperSystem on its next update.
    public static bool RequestLockUnderCursor;
    public static bool RequestCycle;
    public static bool RequestRelease;

    public static Entity Current => Locked != Entity.Null ? Locked : Auto;

    public static void ClearTargets()
    {
        Locked = Entity.Null;
        Auto = Entity.Null;
        HasAim = false;
        Direction = float2.zero;
        RequestLockUnderCursor = false;
        RequestCycle = false;
        RequestRelease = false;
    }
}

// ---- the system ----

// Runs right after the game's SendClientInputSystem (client world) and rewrites the local player's
// aim fields toward the target. Created explicitly by TargetKeeperMod.
[DisableAutoCreation]
[UpdateInGroup(typeof(RunSimulationSystemGroup), OrderLast = true)]
[UpdateAfter(typeof(SendClientInputSystem))]
public class TargetKeeperSystem : SystemBase
{
    private const float ScanInterval = 0.1f;
    private const float AttackGraceSeconds = 0.2f;
    private const float CursorPickRadius = 1.5f;
    private const float StickManualThreshold = 0.5f;
    // Closer than this the target is "in reach": a wall test would only fail on the player's own tile.
    private const float LosMinDistance = 1.2f;

    private struct Candidate
    {
        public Entity entity;
        public EntityMonoBehaviour mono;
        public float2 dir;
        public float dist;
        public float angle;
        public float score;
    }

    private EntityQuery _inputQuery;
    private TileAccessor _tiles;
    private readonly List<Candidate> _candidates = new List<Candidate>();
    private float _nextScan;
    private float _attackUntil;
    private float _lockUnseenSince = -1f;
    private bool _orderChecked;
    private bool _failed;
    private int _errors;

    // Held item, read once per frame.
    private ObjectType _heldType = ObjectType.NonUsable;
    // Enemies that hit the player in the last two seconds (refreshed every scan).
    private readonly HashSet<Entity> _attackers = new HashSet<Entity>();
    private int _dangerMode;
    private EntityQuery _networkTimeQuery;
    private EntityQuery _tickRateQuery;
    private EntityQuery _projectileQuery;
    private float _nextProjectileLog;
    // Projectile speed (tiles per second) seen for each weapon the player fired, by object id.
    private EntityQuery _playerProjectileQuery;
    private readonly Dictionary<int, float> _learnedSpeed = new Dictionary<int, float>();
    private int _heldId;
    // Below this enemy speed (tiles per second) there is no lead; it grows to full by speed + 1.
    private const float LeadStartSpeed = 0.5f;

    // Where each enemy was a moment ago, to know how fast it moves (for leading shots).
    private struct Track
    {
        public float2 pos;
        public float time;
        public float2 vel;
        public int stamp;
    }

    private readonly Dictionary<Entity, Track> _tracks = new Dictionary<Entity, Track>();
    private readonly List<Entity> _staleTracks = new List<Entity>();
    private int _stamp;
    // Never lead a target by more than this many tiles (a teleporting enemy would send the shot far away).
    private const float MaxLeadTiles = 5f;
    private const float MaxTrackSpeed = 12f;

    // Adds the system to the group that runs SendClientInputSystem, ordered after it.
    public static bool TryRegister(World world)
    {
        if (world.GetExistingSystemManaged<TargetKeeperSystem>() != null)
        {
            return true;
        }
        SendClientInputSystem input = world.GetExistingSystemManaged<SendClientInputSystem>();
        if (input == null)
        {
            return false; // Not created yet; retried next frame.
        }
        ComponentSystemGroup group = FindGroupContaining(world, input.SystemHandle);
        if (group == null)
        {
            return false;
        }
        TargetKeeperSystem system = world.CreateSystemManaged<TargetKeeperSystem>();
        group.AddSystemToUpdateList(system);
        group.SortSystems();
        Debug.Log($"[{TargetKeeperMod.MOD_NAME}] Auto-aim active in the client world (same group as SendClientInputSystem, ordered after it).");
        return true;
    }

    private static ComponentSystemGroup FindGroupContaining(World world, SystemHandle target)
    {
        foreach (ComponentSystemBase system in world.Systems)
        {
            if (!(system is ComponentSystemGroup group))
            {
                continue;
            }
            using (NativeList<SystemHandle> children = group.GetAllSystems(Allocator.Temp))
            {
                for (int i = 0; i < children.Length; i++)
                {
                    if (children[i] == target)
                    {
                        return group;
                    }
                }
            }
        }
        return null;
    }

    protected override void OnCreate()
    {
        base.OnCreate();
        _tiles = new TileAccessor(ref CheckedStateRef);
        _inputQuery = GetEntityQuery(
            ComponentType.ReadWrite<ClientInputData>(),
            ComponentType.ReadWrite<ClientInputForLatestFrameCD>(),
            ComponentType.ReadWrite<ClientInputHistoryCD>());
        _networkTimeQuery = GetEntityQuery(ComponentType.ReadOnly<NetworkTime>());
        _tickRateQuery = GetEntityQuery(ComponentType.ReadOnly<ClientServerTickRate>());
        _projectileQuery = GetEntityQuery(ComponentType.ReadOnly<ProjectileCD>(), ComponentType.ReadOnly<MovementSpeedCD>());
        // Projectiles shot from the player's weapons carry ProjectileSourceCD (enemy projectiles do not).
        _playerProjectileQuery = GetEntityQuery(ComponentType.ReadOnly<ProjectileCD>(), ComponentType.ReadOnly<MovementSpeedCD>(),
            ComponentType.ReadOnly<ProjectileSourceCD>(), ComponentType.ReadOnly<LocalTransform>());
        RequireForUpdate(_inputQuery);
    }

    protected override void OnUpdate()
    {
        if (_failed || TargetKeeperState.Unloaded)
        {
            return;
        }
        PlayerController player = Manager.main != null ? Manager.main.player : null;
        if (player == null)
        {
            TargetKeeperState.ClearTargets();
            return;
        }
        if (!_orderChecked)
        {
            _orderChecked = true;
            CheckUpdateOrder();
        }

        try
        {
            RefreshHeldType(player);
            CompleteDependency();
            _tiles.Update(this);
            UpdateTargets(player);
            ApplyAim(player);
            LearnProjectileSpeed(player);
            LogProjectileSpeeds();
            _errors = 0;
        }
        catch (System.Exception e)
        {
            _errors++;
            Debug.LogWarning($"[{TargetKeeperMod.MOD_NAME}] Error ({_errors}): {e}");
            TargetKeeperState.HasAim = false;
            if (_errors >= 10)
            {
                _failed = true;
                Debug.LogError($"[{TargetKeeperMod.MOD_NAME}] Too many errors, auto-aim turned off until the game restarts.");
            }
        }
    }

    private void CheckUpdateOrder()
    {
        try
        {
            foreach (ComponentSystemBase system in World.Systems)
            {
                if (!(system is ComponentSystemGroup group))
                {
                    continue;
                }
                using (NativeList<SystemHandle> children = group.GetAllSystems(Allocator.Temp))
                {
                    int self = -1;
                    int input = -1;
                    for (int i = 0; i < children.Length; i++)
                    {
                        if (children[i] == SystemHandle)
                        {
                            self = i;
                        }
                        if (World.GetExistingSystemManaged<SendClientInputSystem>() != null &&
                            children[i] == World.GetExistingSystemManaged<SendClientInputSystem>().SystemHandle)
                        {
                            input = i;
                        }
                    }
                    if (self >= 0 && input >= 0)
                    {
                        if (self < input)
                        {
                            Debug.LogWarning($"[{TargetKeeperMod.MOD_NAME}] Wrong update order ({self} vs SendClientInputSystem {input}); auto-aim will not work.");
                        }
                        else if (TargetKeeperConfig.DebugLogging)
                        {
                            Debug.Log($"[{TargetKeeperMod.MOD_NAME}] Update order OK ({self} vs SendClientInputSystem {input}).");
                        }
                        return;
                    }
                }
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[{TargetKeeperMod.MOD_NAME}] Could not check update order: {e.Message}");
        }
    }

    // ---- choosing the target ----

    private void UpdateTargets(PlayerController player)
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        bool request = TargetKeeperState.RequestCycle || TargetKeeperState.RequestLockUnderCursor || TargetKeeperState.RequestRelease;
        bool wantTargets = TargetKeeperState.AutoAim || TargetKeeperState.Locked != Entity.Null || request;

        if (TargetKeeperState.RequestRelease)
        {
            TargetKeeperState.RequestRelease = false;
            ReleaseLock();
        }

        if (!wantTargets)
        {
            TargetKeeperState.Auto = Entity.Null;
            TargetKeeperState.HasAim = false;
            return;
        }

        bool cycle = TargetKeeperState.RequestCycle;
        bool lockCursor = TargetKeeperState.RequestLockUnderCursor;
        TargetKeeperState.RequestCycle = false;
        TargetKeeperState.RequestLockUnderCursor = false;

        if (now >= _nextScan || cycle || lockCursor)
        {
            _nextScan = now + ScanInterval;
            GatherCandidates(player);
            if (lockCursor)
            {
                LockUnderCursor();
            }
            if (cycle)
            {
                CycleTarget();
            }
            MaintainTargets(player, now);
        }

        UpdateDirection(player);
    }

    private void ReleaseLock()
    {
        if (TargetKeeperState.Locked != Entity.Null && TargetKeeperConfig.DebugLogging)
        {
            Debug.Log($"[{TargetKeeperMod.MOD_NAME}] Lock released");
        }
        TargetKeeperState.Locked = Entity.Null;
        _lockUnseenSince = -1f;
    }

    // Every living hostile enemy in range (and in sight, if enabled), with a score (lower = better).
    private void GatherCandidates(PlayerController player)
    {
        _candidates.Clear();
        EntityManager em = EntityManager;
        World world = World;
        Entity playerEntity = player.entity;
        Vector3 playerPos = player.transform.position;
        Vector3 playerWorld = player.WorldPosition;
        float range = TargetKeeperConfig.Range;
        float rangeSq = range * range;
        float2 reference = ReferenceDirection(player, playerPos);
        bool hasReference = math.lengthsq(reference) > 0.01f;
        float bias = TargetKeeperConfig.DirectionBias;

        // The same two faction questions the game asks (see IsValidTarget).
        FactionCD playerFaction = default;
        bool hasPlayerFaction = EntityUtility.TryGetComponentData<FactionCD>(playerEntity, world, out playerFaction);
        bool onlyHostile = TargetKeeperConfig.OnlyHostile;
        float now = UnityEngine.Time.realtimeSinceStartup;

        // Who is fighting you right now (for the danger priority).
        _dangerMode = TargetKeeperConfig.DangerPriority;
        _attackers.Clear();
        if (_dangerMode > 0)
        {
            CollectRecentAttackers(playerEntity);
        }
        _stamp++;

        foreach (var kvp in Manager.memory.entityMonoLookUp)
        {
            EntityMonoBehaviour mono = kvp.Value;
            if (mono == null || !mono.isEnemy || !mono.gameObject.activeInHierarchy || mono.currentHealth <= 0)
            {
                continue;
            }
            Entity e = kvp.Key;
            if (!IsValidTarget(em, world, e, hasPlayerFaction, playerFaction, onlyHostile))
            {
                continue;
            }

            Vector3 diff = mono.transform.position - playerPos;
            float2 dir2 = new float2(diff.x, diff.z);
            float distSq = math.lengthsq(dir2);
            if (distSq > rangeSq)
            {
                continue;
            }
            if (TargetKeeperConfig.RequireLineOfSight && IsBlockedByWall(playerWorld, mono.WorldPosition))
            {
                continue;
            }

            float dist = math.sqrt(distSq);
            if (TargetKeeperConfig.LeadTarget)
            {
                UpdateTrack(e, mono.WorldPosition, now);
            }
            float2 dir = dist > 0.001f ? dir2 / dist : new float2(0f, 1f);
            float angle = hasReference ? Vector2.Angle(new Vector2(reference.x, reference.y), new Vector2(dir.x, dir.y)) : 0f;
            _candidates.Add(new Candidate
            {
                entity = e,
                mono = mono,
                dir = dir,
                dist = dist,
                angle = angle,
                // In front: the plain distance. Behind: up to 1 + 2 * bias times farther.
                // Then scaled by how dangerous the enemy is (see ThreatFactor).
                score = dist * (1f + bias * angle / 90f) * ThreatFactor(em, world, e),
            });
        }
        if (TargetKeeperConfig.LeadTarget)
        {
            DropStaleTracks();
        }
    }

    // Danger priority: below 1 = looks more important (picked sooner), above 1 = less.
    //   enemy that hit you in the last 2 s          -> much more important
    //   enemy in a combat state (chasing, attacking) -> more important (IsInCombatCD, set by the game's IsInCombatSystem)
    //   enemy that is idle (sleeping, wandering)     -> less important
    // Bosses can also go first (bossPriority).
    private float ThreatFactor(EntityManager em, World world, Entity e)
    {
        float factor = 1f;
        if (_dangerMode > 0)
        {
            bool strong = _dangerMode >= 2;
            if (_attackers.Contains(e))
            {
                factor = strong ? 0.35f : 0.6f;
            }
            else if (EntityUtility.TryGetComponentData<IsInCombatCD>(e, world, out IsInCombatCD combat) && combat.isInCombat)
            {
                factor = strong ? 0.6f : 0.8f;
            }
            else
            {
                factor = strong ? 2f : 1.2f;
            }
        }
        if (TargetKeeperConfig.BossPriority && em.HasComponent<BossCD>(e))
        {
            factor *= 0.6f;
        }
        return factor;
    }

    // The game keeps the last attackers of each player in a ring buffer (PlayerRecentAttackersBuffer, replicated to the client).
    private void CollectRecentAttackers(Entity playerEntity)
    {
        EntityManager em = EntityManager;
        if (!em.HasBuffer<PlayerRecentAttackersBuffer>(playerEntity) ||
            !_networkTimeQuery.TryGetSingleton(out NetworkTime time) ||
            !_tickRateQuery.TryGetSingleton(out ClientServerTickRate rate))
        {
            return;
        }
        NetworkTick current = time.ServerTick;
        if (!current.IsValid)
        {
            return;
        }
        int window = math.max(1, (int)rate.SimulationTickRate) * 2;
        DynamicBuffer<PlayerRecentAttackersBuffer> buffer = em.GetBuffer<PlayerRecentAttackersBuffer>(playerEntity, true);
        for (int i = 0; i < buffer.Length; i++)
        {
            NetworkTick tick = buffer[i].Tick;
            if (!tick.IsValid || buffer[i].attacker == Entity.Null)
            {
                continue;
            }
            int ago = current.TicksSince(tick);
            if (ago >= 0 && ago <= window)
            {
                _attackers.Add(buffer[i].attacker);
            }
        }
    }

    private void UpdateTrack(Entity e, Vector3 world, float now)
    {
        float2 pos = new float2(world.x, world.z);
        if (!_tracks.TryGetValue(e, out Track track))
        {
            _tracks[e] = new Track { pos = pos, time = now, vel = float2.zero, stamp = _stamp };
            return;
        }
        track.stamp = _stamp;
        float dt = now - track.time;
        if (dt >= 0.03f)
        {
            float2 v = dt > 0.5f ? float2.zero : (pos - track.pos) / dt;
            float speed = math.length(v);
            if (speed > MaxTrackSpeed)
            {
                v = v / speed * MaxTrackSpeed;
            }
            track.vel = math.lerp(track.vel, v, 0.5f);
            track.pos = pos;
            track.time = now;
        }
        _tracks[e] = track;
    }

    private void DropStaleTracks()
    {
        _staleTracks.Clear();
        foreach (var kvp in _tracks)
        {
            if (kvp.Value.stamp != _stamp)
            {
                _staleTracks.Add(kvp.Key);
            }
        }
        for (int i = 0; i < _staleTracks.Count; i++)
        {
            _tracks.Remove(_staleTracks[i]);
        }
    }

    // Can this entity be a target? Rules taken from the game's own code:
    // - alive enemy: EnemyCD, health above 0 and not being destroyed (EntityUtility.EntityIsValidEnemyToDamage);
    // - never a pet, minion or farm animal (the game's beam targeting skips PetCD and MinionCD too);
    // - the player may damage it: playerFaction.CanAttack(target), the check PlayerControllerBurstedUtility makes before a hit;
    // - it is hostile: target.CanAttack(playerFaction), the check AttackPlayerSystem makes before it hits the player.
    //   Farm animals, critters and neutral creatures fail this one, so they are skipped. (onlyHostile = false drops it.)
    // - not immune to damage right now (boss shield phases and the like).
    private static bool IsValidTarget(EntityManager em, World world, Entity e, bool hasPlayerFaction, FactionCD playerFaction, bool onlyHostile)
    {
        if (!em.Exists(e))
        {
            return false;
        }
        // Mounts and breedable animals (tameable creatures) are never targets either.
        if (em.HasComponent<MinionCD>(e) || em.HasComponent<PetCD>(e) || em.HasComponent<CattleCD>(e) ||
            em.HasComponent<MountCD>(e) || em.HasComponent<BreedToggleCD>(e))
        {
            return false;
        }
        if (em.HasComponent<EntityDestroyedCD>(e) && em.IsComponentEnabled<EntityDestroyedCD>(e))
        {
            return false;
        }
        if (EntityUtility.TryGetComponentData<ImmuneToDamageCD>(e, world, out ImmuneToDamageCD immune) &&
            immune.Value == ImmuneToDamageState.Immune)
        {
            return false;
        }
        if (hasPlayerFaction && EntityUtility.TryGetComponentData<FactionCD>(e, world, out FactionCD targetFaction))
        {
            if (!playerFaction.CanAttack(targetFaction, default))
            {
                return false;
            }
            if (onlyHostile && !targetFaction.CanAttack(playerFaction, default))
            {
                return false;
            }
        }
        return true;
    }

    // Where the player is aiming: the cursor (mouse), the right stick, or else the facing direction.
    private static float2 ReferenceDirection(PlayerController player, Vector3 playerPos)
    {
        PlayerInput input = player.inputModule;
        if (input == null)
        {
            return float2.zero;
        }
        if (input.PrefersKeyboardAndMouse())
        {
            if (Manager.ui != null && Manager.ui.mouse != null)
            {
                Vector3 mouse = Manager.ui.mouse.GetMouseGameViewPosition();
                float2 toMouse = new float2(mouse.x - playerPos.x, mouse.z - playerPos.z);
                if (math.lengthsq(toMouse) > 0.01f)
                {
                    return math.normalize(toMouse);
                }
            }
            return float2.zero;
        }
        Vector2 stick = input.GetInputAxisValue(PlayerInput.InputAxisType.CHARACTER_AIM_HORIZONTAL, PlayerInput.InputAxisType.CHARACTER_AIM_VERTICAL);
        if (stick.sqrMagnitude > 0.09f)
        {
            return math.normalize(new float2(stick.x, stick.y));
        }
        Vector3 facing = player.facingDirection.vec3;
        float2 f = new float2(facing.x, facing.z);
        return math.lengthsq(f) > 0.01f ? math.normalize(f) : float2.zero;
    }

    private int IndexOf(Entity entity)
    {
        for (int i = 0; i < _candidates.Count; i++)
        {
            if (_candidates[i].entity == entity)
            {
                return i;
            }
        }
        return -1;
    }

    private int BestIndex()
    {
        return BestIndex(float.MaxValue);
    }

    // Best (lowest score) candidate no farther than maxDist tiles.
    private int BestIndex(float maxDist)
    {
        int best = -1;
        float bestScore = float.MaxValue;
        for (int i = 0; i < _candidates.Count; i++)
        {
            if (_candidates[i].dist <= maxDist && _candidates[i].score < bestScore)
            {
                bestScore = _candidates[i].score;
                best = i;
            }
        }
        return best;
    }

    // Keyboard + mouse: lock the enemy closest to the cursor.
    private void LockUnderCursor()
    {
        if (Manager.ui == null || Manager.ui.mouse == null)
        {
            return;
        }
        Vector3 mouse = Manager.ui.mouse.GetMouseGameViewPosition();
        int best = -1;
        float bestSq = CursorPickRadius * CursorPickRadius;
        for (int i = 0; i < _candidates.Count; i++)
        {
            Vector3 p = _candidates[i].mono.transform.position;
            float dx = p.x - mouse.x;
            float dz = p.z - mouse.z;
            float sq = dx * dx + dz * dz;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = i;
            }
        }
        if (best >= 0)
        {
            SetLock(_candidates[best].entity);
        }
        else if (TargetKeeperConfig.DebugLogging)
        {
            Debug.Log($"[{TargetKeeperMod.MOD_NAME}] No enemy under the cursor to lock");
        }
    }

    // Controller: lock the next enemy clockwise around the player (starting from the current target).
    private void CycleTarget()
    {
        if (_candidates.Count == 0)
        {
            return;
        }
        Entity current = TargetKeeperState.Current;
        int currentIndex = current != Entity.Null ? IndexOf(current) : -1;
        if (currentIndex < 0)
        {
            SetLock(_candidates[BestIndex()].entity);
            return;
        }
        // Clockwise = decreasing angle. Pick the candidate with the smallest clockwise step from the current one.
        float currentAngle = Mathf.Atan2(_candidates[currentIndex].dir.y, _candidates[currentIndex].dir.x);
        int next = -1;
        float bestStep = float.MaxValue;
        for (int i = 0; i < _candidates.Count; i++)
        {
            if (i == currentIndex)
            {
                continue;
            }
            float step = currentAngle - Mathf.Atan2(_candidates[i].dir.y, _candidates[i].dir.x);
            while (step <= 0.0001f)
            {
                step += 2f * Mathf.PI;
            }
            if (step < bestStep)
            {
                bestStep = step;
                next = i;
            }
        }
        SetLock(_candidates[next >= 0 ? next : currentIndex].entity);
    }

    private void SetLock(Entity entity)
    {
        TargetKeeperState.Locked = entity;
        TargetKeeperState.Auto = Entity.Null;
        _lockUnseenSince = -1f;
        if (TargetKeeperConfig.DebugLogging)
        {
            Debug.Log($"[{TargetKeeperMod.MOD_NAME}] Target locked: {entity}");
        }
    }

    // Keeps the lock and the auto target valid, once per scan.
    private void MaintainTargets(PlayerController player, float now)
    {
        if (TargetKeeperState.Locked != Entity.Null)
        {
            Entity locked = TargetKeeperState.Locked;
            EntityMonoBehaviour mono = Manager.memory.GetEntityMono(locked);
            bool alive = mono != null && mono.gameObject.activeInHierarchy && mono.isEnemy && mono.currentHealth > 0;
            if (!alive)
            {
                ReleaseLock();
            }
            else if (IndexOf(locked) >= 0)
            {
                _lockUnseenSince = -1f;
            }
            else
            {
                // Out of range or behind a wall: wait a moment (the enemy may just be moving around a corner).
                if (_lockUnseenSince < 0f)
                {
                    _lockUnseenSince = now;
                }
                if (now - _lockUnseenSince >= TargetKeeperConfig.LockLostSeconds)
                {
                    ReleaseLock();
                }
            }
            TargetKeeperState.Auto = Entity.Null;
            return;
        }

        if (!TargetKeeperState.AutoAim)
        {
            TargetKeeperState.Auto = Entity.Null;
            return;
        }

        // With a melee weapon only enemies within meleeRange are auto targets (a sword cannot reach the far ones).
        float autoRange = TargetKeeperConfig.Range;
        if (_heldType == ObjectType.MeleeWeapon && TargetKeeperConfig.MeleeRange > 0f)
        {
            autoRange = math.min(autoRange, TargetKeeperConfig.MeleeRange);
        }
        int best = BestIndex(autoRange);
        if (best < 0)
        {
            TargetKeeperState.Auto = Entity.Null;
            return;
        }
        // Stick with the current auto target unless another one is clearly better (no flicker between two enemies).
        int current = TargetKeeperState.Auto != Entity.Null ? IndexOf(TargetKeeperState.Auto) : -1;
        if (current >= 0 && _candidates[current].dist > autoRange)
        {
            current = -1;
        }
        if (current >= 0 && _candidates[best].score >= _candidates[current].score * 0.7f)
        {
            return;
        }
        TargetKeeperState.Auto = _candidates[best].entity;
    }

    // Every frame: the direction to the current target. HasAim is false when it is out of sight.
    private void UpdateDirection(PlayerController player)
    {
        Entity target = TargetKeeperState.Current;
        TargetKeeperState.HasAim = false;
        if (target == Entity.Null)
        {
            return;
        }
        if (TargetKeeperState.Locked != Entity.Null && _lockUnseenSince >= 0f)
        {
            return; // Locked but not visible right now: do not turn toward it.
        }
        EntityMonoBehaviour mono = Manager.memory.GetEntityMono(target);
        if (mono == null || !mono.gameObject.activeInHierarchy)
        {
            return;
        }
        Vector3 targetWorld = mono.WorldPosition;
        Vector3 playerWorld = player.WorldPosition;
        float2 playerPos = new float2(playerWorld.x, playerWorld.z);
        float2 aim = new float2(targetWorld.x, targetWorld.z);

        // Lead a moving target when shooting projectiles: aim where it will be when the shot arrives.
        // The lead grows with the enemy's own speed: none for a parked one, full for a fast one.
        float leadWeight = 0f;
        Track track = default;
        if (TargetKeeperConfig.LeadTarget && IsProjectileWeapon(_heldType) && _tracks.TryGetValue(target, out track))
        {
            leadWeight = math.saturate((math.length(track.vel) - LeadStartSpeed) / 1f);
        }
        if (leadWeight > 0f)
        {
            float2 targetPos = aim;
            float2 enemyVelocity = track.vel * leadWeight;
            float speed = CurrentProjectileSpeed();
            float travel = math.length(targetPos - playerPos) / speed;
            for (int i = 0; i < 2; i++)
            {
                aim = targetPos + enemyVelocity * travel;
                travel = math.length(aim - playerPos) / speed;
            }
            float2 offset = aim - targetPos;
            float length = math.length(offset);
            if (length > MaxLeadTiles)
            {
                aim = targetPos + offset / length * MaxLeadTiles;
            }
        }

        float2 dir = aim - playerPos;
        if (math.lengthsq(dir) < 0.0001f)
        {
            return;
        }
        TargetKeeperState.Direction = math.normalize(dir);
        TargetKeeperState.AimWorld = aim;
        TargetKeeperState.HasAim = true;
    }

    // True when a wall tile lies between the two world positions (the game's own raycast).
    private bool IsBlockedByWall(Vector3 from, Vector3 to)
    {
        float2 a = new float2(from.x, from.z);
        float2 b = new float2(to.x, to.z);
        float2 d = b - a;
        float len = math.length(d);
        if (len < LosMinDistance)
        {
            return false;
        }
        // Stop a little before the enemy: it may stand in the doorway or against the wall.
        return SinglePugMap.RaycastWalls(a, d / len, len - 0.5f, out TileHitInfo hit, _tiles);
    }

    // ---- writing the aim ----

    private void ApplyAim(PlayerController player)
    {
        if (!TargetKeeperState.HasAim || !(TargetKeeperState.AutoAim || TargetKeeperState.Locked != Entity.Null))
        {
            return;
        }
        if (SendClientInputSystem.PlayerInputBlocked() || (Manager.ui != null && Manager.ui.isShowingMap))
        {
            return;
        }

        using (NativeArray<Entity> entities = _inputQuery.ToEntityArray(Allocator.Temp))
        {
            for (int i = 0; i < entities.Length; i++)
            {
                Entity entity = entities[i];
                ClientInputForLatestFrameCD latest = EntityManager.GetComponentData<ClientInputForLatestFrameCD>(entity);
                ClientInput input = latest.clientInput;

                if (!ShouldRedirect(player, ref input))
                {
                    continue;
                }

                float2 dir = TargetKeeperState.Direction;
                input.aimDirection = dir;
                input.targetingDirection = dir;
                if (TargetKeeperConfig.FaceTarget)
                {
                    input.facingDirection = Direction.FromVector(new Vector3(dir.x, 0f, dir.y));
                }
                // Spells and other "aim at this spot" items use the world point.
                input.mouseOrJoystickWorldPoint = TargetKeeperState.AimWorld;

                // Same copies SendClientInputSystem makes at the end of its update.
                EntityManager.SetComponentData(entity, UnsafeUtility.As<ClientInput, ClientInputData>(ref input));
                latest.clientInput = input;
                EntityManager.SetComponentData(entity, latest);

                ClientInputHistoryCD history = EntityManager.GetComponentData<ClientInputHistoryCD>(entity);
                history.aimDirection = input.aimDirection;
                history.targetingDirection = input.targetingDirection;
                history.facingDirection = input.facingDirection;
                EntityManager.SetComponentData(entity, history);
            }
        }
    }

    // Is this one of the moments the aim should go to the target?
    private bool ShouldRedirect(PlayerController player, ref ClientInput input)
    {
        float now = UnityEngine.Time.realtimeSinceStartup;

        if (TargetKeeperConfig.WeaponsOnly && !IsWeapon(_heldType))
        {
            return false;
        }

        if (TargetKeeperConfig.OnlyWhileAttacking)
        {
            if (input.IsButtonStateSet(CommandInputButtonStateNames.Interact_HeldDown) ||
                input.IsButtonStateSet(CommandInputButtonStateNames.Interact_Pressed))
            {
                _attackUntil = now + AttackGraceSeconds;
            }
            if (now > _attackUntil)
            {
                return false;
            }
        }

        // Controller: the player is aiming by hand with the right stick.
        if (TargetKeeperConfig.StickOverridesAim && !input.prefersKeyboardAndMouse &&
            math.length(input.joystickDirection) > StickManualThreshold)
        {
            return false;
        }
        return true;
    }

    private void RefreshHeldType(PlayerController player)
    {
        try
        {
            _heldType = player.GetHeldObjectType();
            _heldId = (int)player.GetHeldObject().objectID;
        }
        catch (System.Exception)
        {
            _heldType = ObjectType.NonUsable;
        }
    }

    private static bool IsWeapon(ObjectType type)
    {
        switch (type)
        {
            case ObjectType.MeleeWeapon:
            case ObjectType.RangeWeapon:
            case ObjectType.ThrowingWeapon:
            case ObjectType.BeamWeapon:
            case ObjectType.SummoningWeapon:
            case ObjectType.CastingItem:
                return true;
            default:
                return false;
        }
    }

    // Weapons that fire a projectile that takes time to arrive.
    private static bool IsProjectileWeapon(ObjectType type)
    {
        return type == ObjectType.RangeWeapon || type == ObjectType.ThrowingWeapon;
    }

    // Speed of the projectiles the held weapon fires: seen on the first shot, then remembered per weapon.
    // Until the weapon has fired once (or if its projectiles are not found) projectileSpeed is used.
    private float CurrentProjectileSpeed()
    {
        return _learnedSpeed.TryGetValue(_heldId, out float learned) ? learned : TargetKeeperConfig.ProjectileSpeed;
    }

    // Reads the speed of the player's own projectiles that were just fired (within 2.5 tiles of the player).
    // The game moves them by direction * speed * deltaTime, so speed * the speed modifier is tiles per second.
    private void LearnProjectileSpeed(PlayerController player)
    {
        if (!TargetKeeperConfig.LeadTarget || !IsProjectileWeapon(_heldType))
        {
            return;
        }
        EntityManager em = EntityManager;
        Vector3 playerWorld = player.WorldPosition;
        using (NativeArray<Entity> projectiles = _playerProjectileQuery.ToEntityArray(Allocator.Temp))
        {
            for (int i = 0; i < projectiles.Length; i++)
            {
                Entity projectile = projectiles[i];
                float3 position = em.GetComponentData<LocalTransform>(projectile).Position;
                float dx = position.x - playerWorld.x;
                float dz = position.z - playerWorld.z;
                if (dx * dx + dz * dz > 6.25f)
                {
                    continue;
                }
                float speed = em.GetComponentData<MovementSpeedCD>(projectile).speed;
                if (em.HasComponent<MovementSpeedModifierCD>(projectile))
                {
                    speed *= em.GetComponentData<MovementSpeedModifierCD>(projectile).Value;
                }
                if (speed < 1f || speed > 80f)
                {
                    continue;
                }
                if (!_learnedSpeed.TryGetValue(_heldId, out float known) || math.abs(known - speed) > 0.05f)
                {
                    _learnedSpeed[_heldId] = speed;
                    if (TargetKeeperConfig.DebugLogging)
                    {
                        Debug.Log($"[{TargetKeeperMod.MOD_NAME}] Projectile speed for weapon {_heldId}: {speed} tiles/s");
                    }
                }
            }
        }
    }

    // debugLogging + leadTarget: prints the speed of projectiles in the world, to calibrate projectileSpeed.
    private void LogProjectileSpeeds()
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (!TargetKeeperConfig.DebugLogging || !TargetKeeperConfig.LeadTarget || now < _nextProjectileLog)
        {
            return;
        }
        _nextProjectileLog = now + 1f;
        using (NativeArray<MovementSpeedCD> speeds = _projectileQuery.ToComponentDataArray<MovementSpeedCD>(Allocator.Temp))
        {
            int count = math.min(speeds.Length, 3);
            for (int i = 0; i < count; i++)
            {
                Debug.Log($"[{TargetKeeperMod.MOD_NAME}] Projectile in the world: speed={speeds[i].speed} originalSpeed={speeds[i].originalSpeed}");
            }
        }
    }
}

// ---- target markers ----

// Marks the locked (gold) and auto-aim (cyan) target: four arcs around its feet, each with a dark outline so it
// reads on any floor. LineRenderers parented to the enemy's transform, drawn once in local space, so Unity moves
// them with the enemy.
public static class TargetRings
{
    private const int Segments = 64;
    private const float LockedRadius = 0.62f;
    private const float AutoRadius = 0.56f;
    private const float LockedWidth = 0.12f;
    private const float AutoWidth = 0.1f;
    private const float SpinDegreesPerSecond = 45f;
    private const float OutlineScale = 1.9f;

    private static readonly Color LockedColor = new Color(1f, 0.8f, 0.2f, 1f);
    private static readonly Color AutoColor = new Color(0.45f, 0.95f, 1f, 0.9f);
    private static readonly Color OutlineColor = new Color(0f, 0f, 0f, 0.8f);

    private static LineRenderer _lockedRing;
    private static LineRenderer _autoRing;
    private static Entity _lockedShown = Entity.Null;
    private static Entity _autoShown = Entity.Null;

    public static void Tick()
    {
        if (!TargetKeeperConfig.Highlight || TargetKeeperState.Unloaded)
        {
            ClearAll();
            return;
        }
        Show(ref _lockedRing, ref _lockedShown, "TargetKeeper_LockedRing", LockedColor, LockedRadius, LockedWidth, TargetKeeperState.Locked);
        Entity auto = TargetKeeperState.AutoAim && TargetKeeperState.Locked == Entity.Null ? TargetKeeperState.Auto : Entity.Null;
        Show(ref _autoRing, ref _autoShown, "TargetKeeper_AutoRing", AutoColor, AutoRadius, AutoWidth, auto);
        // The locked ring turns slowly; the auto-aim one stays still.
        if (_lockedShown != Entity.Null && _lockedRing != null)
        {
            _lockedRing.transform.localRotation = Quaternion.Euler(0f, UnityEngine.Time.realtimeSinceStartup * SpinDegreesPerSecond, 0f);
        }
    }

    public static void ClearAll()
    {
        Hide(_lockedRing);
        Hide(_autoRing);
        _lockedShown = Entity.Null;
        _autoShown = Entity.Null;
    }

    private static void Show(ref LineRenderer ring, ref Entity shown, string name, Color color, float radius, float width, Entity target)
    {
        if (target == Entity.Null)
        {
            if (shown != Entity.Null)
            {
                Hide(ring);
                shown = Entity.Null;
            }
            return;
        }
        if (ring == null)
        {
            ring = BuildRing(name, color, radius, width);
            shown = Entity.Null;
        }
        EntityMonoBehaviour mono = Manager.memory.GetEntityMono(target);
        if (mono == null)
        {
            Hide(ring);
            shown = Entity.Null;
            return;
        }
        if (target != shown || ring.transform.parent != mono.transform)
        {
            ring.transform.SetParent(mono.transform, false);
            ring.transform.localPosition = Vector3.zero;
            // The enemy sprite stands over the ground and hides part of the ring: draw the ring in the
            // sprite's own sorting layer, above it.
            Renderer sprite = mono.GetComponentInChildren<SpriteRenderer>();
            if (sprite != null)
            {
                foreach (LineRenderer lr in ring.GetComponentsInChildren<LineRenderer>(true))
                {
                    lr.sortingLayerID = sprite.sortingLayerID;
                    lr.sortingOrder = sprite.sortingOrder + (lr.name == "outline" ? 20 : 21);
                }
            }
            shown = target;
        }
        ring.gameObject.SetActive(true);
    }

    private static void Hide(LineRenderer ring)
    {
        if (ring == null)
        {
            return;
        }
        ring.transform.SetParent(null);
        ring.gameObject.SetActive(false);
    }

    private static Material NewMaterial()
    {
        // UI/Default has a depth-test switch, so the ring is never cut by the enemy's sprite.
        Shader shader = Shader.Find("UI/Default");
        Material material = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
        if (material.HasProperty("unity_GUIZTestMode"))
        {
            material.SetInt("unity_GUIZTestMode", 8); // CompareFunction.Always
        }
        material.renderQueue = 3500;
        return material;
    }

    private static LineRenderer MakeOne(string name, Transform parent, Color color, float width, Vector3[] points, AnimationCurve curve)
    {
        var go = new GameObject(name);
        if (parent != null)
        {
            go.transform.SetParent(parent, false);
        }
        var lr = go.AddComponent<LineRenderer>();
        lr.material = NewMaterial();
        lr.startColor = color;
        lr.endColor = color;
        lr.widthMultiplier = width;
        lr.widthCurve = curve;
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.numCapVertices = 4;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sortingOrder = 200;
        lr.positionCount = points.Length;
        lr.SetPositions(points);
        return lr;
    }

    private static LineRenderer BuildRing(string name, Color color, float radius, float width)
    {
        // Four arcs with gaps: a width curve that drops to zero between them.
        var keys = new List<Keyframe> { new Keyframe(0f, 0f, 0f, 0f) };
        for (int k = 0; k < 4; k++)
        {
            float a = k * 0.25f + 0.01f;
            float b = a + 0.17f;
            keys.Add(new Keyframe(a - 0.004f, 0f, 0f, 0f));
            keys.Add(new Keyframe(a, 1f, 0f, 0f));
            keys.Add(new Keyframe(b, 1f, 0f, 0f));
            keys.Add(new Keyframe(b + 0.004f, 0f, 0f, 0f));
        }
        keys.Add(new Keyframe(1f, 0f, 0f, 0f));
        var curve = new AnimationCurve(keys.ToArray());
        var circle = new Vector3[Segments];
        for (int i = 0; i < Segments; i++)
        {
            float angle = 2f * Mathf.PI * i / Segments;
            circle[i] = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }
        LineRenderer ring = MakeOne(name, null, color, width, circle, curve);
        MakeOne("outline", ring.transform, OutlineColor, width * OutlineScale, circle, curve);
        ring.gameObject.SetActive(false);
        return ring;
    }
}
