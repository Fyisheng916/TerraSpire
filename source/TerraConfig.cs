using System.Text.Json;
using BaseLib.Config;
using MegaCrit.Sts2.Core.Logging;

namespace TerraSpire;

/// <summary>
/// Native in-game settings panel powered by BaseLib's SimpleModConfig.
/// Appears in Settings -> Mod Configuration (BaseLib) -> TerraSpire, and in the Main Menu Mod Config.
/// </summary>
[ConfigHoverTipsByDefault]
public sealed class TerraModConfig : SimpleModConfig
{
    [ConfigSection("AssistSection")]
    public static bool SkipActOne { get; set; } = false;

    [ConfigSection("GameplaySection")]
    public static bool GlobalPotionPool { get; set; } = false;

    public static bool GlobalRelicPool { get; set; } = false;

    public static bool ClassicEliteRelics { get; set; } = false;

    // BaseLib stores scalar settings as strings. Keep the old key and convert
    // at the UI boundary so existing numeric preferences still load.
    internal static int Weight = 1;
    [ConfigTextInput("[0-5]", MaxLength = 1)]
    public static string CustomEventWeight
    {
        get => Weight.ToString(System.Globalization.CultureInfo.InvariantCulture);
        set => Weight = int.TryParse(value, out int n) ? Math.Clamp(n, 0, 5) : 1;
    }

    public static bool CrossScreenChargeEnabled { get; set; } = true;

    public override void SetupConfigUI(Godot.Control optionContainer)
    {
        base.SetupConfigUI(optionContainer);
        var row = optionContainer.FindChild(nameof(CustomEventWeight), true, false);
        var field = row?.FindChildren("*", "", true, false).OfType<Godot.LineEdit>().FirstOrDefault();
        if (field is null) return;
        field.Alignment = Godot.HorizontalAlignment.Center;
        field.AddThemeFontSizeOverride("font_size", 29);
        field.AddThemeColorOverride("font_color", new Godot.Color("ffdf97"));
        var style = new Godot.StyleBoxFlat {
            BgColor = new Godot.Color("121823dd"), BorderColor = new Godot.Color("93856a"),
        };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(6);
        field.AddThemeStyleboxOverride("normal", style);
    }
}

/// <summary>
/// Centralized TerraSpire configuration (backed by BaseLib ModConfig UI + TerraSpire.config.json).
/// </summary>
public sealed class TerraConfigData
{
    /// <summary>true: All enemies in Act 1 combats start with 1 HP to quickly reach TerraSpire Act 2.</summary>
    public bool SkipActOne { get; set; } = false;

    /// <summary>false (default): TerraSpire potions only drop/appear in TerraSpire Act 2; true: appear in all Acts globally.</summary>
    public bool GlobalPotionPool { get; set; } = false;

    /// <summary>false (default): TerraSpire relics only drop/appear in TerraSpire Act 2; true: appear in all Acts globally.</summary>
    public bool GlobalRelicPool { get; set; } = false;

    /// <summary>Use the three original elite rewards for new runs hosted by this player.</summary>
    public bool ClassicEliteRelics { get; set; } = false;

    /// <summary>Relative weight of each TerraSpire custom event vs 1 for vanilla events in TerraSpire Act 2.</summary>
    public int CustomEventWeight { get; set; } = 1;

    /// <summary>Enable cross-screen charges and native STS2 attack postures.</summary>
    public bool CrossScreenChargeEnabled { get; set; } = true;
}

public static class TerraConfig
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static string ConfigPath => Path.Combine(Entry.Directory, "TerraSpire.config.json");
    private static TerraModConfig? _modConfig;
    private static bool _syncing;

    public static TerraConfigData Current { get; private set; } = new();

    public static bool SkipActOne
    {
        get => Current.SkipActOne;
        set
        {
            Current.SkipActOne = value;
            TerraModConfig.SkipActOne = value;
            Save();
        }
    }

    public static bool GlobalPotionPool
    {
        get => Current.GlobalPotionPool;
        set
        {
            Current.GlobalPotionPool = value;
            TerraModConfig.GlobalPotionPool = value;
            Save();
        }
    }

    public static bool GlobalRelicPool
    {
        get => Current.GlobalRelicPool;
        set
        {
            Current.GlobalRelicPool = value;
            TerraModConfig.GlobalRelicPool = value;
            Save();
        }
    }

    public static bool ClassicEliteRelics
    {
        get => Current.ClassicEliteRelics;
        set
        {
            Current.ClassicEliteRelics = value;
            TerraModConfig.ClassicEliteRelics = value;
            EliteRelicRules.Refresh();
            Save();
        }
    }

    public static int CustomEventWeight
    {
        get => Math.Clamp(Current.CustomEventWeight, 0, 5);
        set
        {
            int clamped = Math.Clamp(value, 0, 5);
            Current.CustomEventWeight = clamped;
            TerraModConfig.Weight = clamped;
            Save();
        }
    }

    public static bool EffectiveSkipActOne(MegaCrit.Sts2.Core.Runs.IRunState? run) =>
        HostRules.For(run)?.SkipActOne ?? SkipActOne;

    public static bool EffectiveGlobalPotionPool(MegaCrit.Sts2.Core.Runs.IRunState? run) =>
        HostRules.For(run)?.GlobalPotionPool ?? GlobalPotionPool;

    public static bool EffectiveGlobalRelicPool(MegaCrit.Sts2.Core.Runs.IRunState? run) =>
        HostRules.For(run)?.GlobalRelicPool ?? GlobalRelicPool;

    public static int EffectiveCustomEventWeight(MegaCrit.Sts2.Core.Runs.IRunState? run) =>
        HostRules.For(run)?.Weight ?? CustomEventWeight;

    public static bool CrossScreenChargeEnabled
    {
        get => Current.CrossScreenChargeEnabled &&
               System.Environment.GetEnvironmentVariable("TERRASPIRE_CLASSIC_ANIM") != "1";
        set
        {
            Current.CrossScreenChargeEnabled = value;
            TerraModConfig.CrossScreenChargeEnabled = value;
            CrossScreenCharge.Enabled = CrossScreenChargeEnabled;
            Save();
        }
    }

    private static void RegisterSettingsLocalization()
    {
        TLoc.Put("settings_ui", "TERRASPIRE.mod_title", "泰拉尖塔 (TerraSpire)");

        TLoc.Put("settings_ui", "TERRASPIRE-ASSIST_SECTION.title", "辅助功能");
        TLoc.Put("settings_ui", "TERRASPIRE-SKIP_ACT_ONE.title", "第一幕敌人仅有 1 点生命");
        TLoc.Put("settings_ui", "TERRASPIRE-SKIP_ACT_ONE.hover.title", "快速通过第一幕");
        TLoc.Put("settings_ui", "TERRASPIRE-SKIP_ACT_ONE.hover.desc",
            "包括精英、首领和召唤物。联机沿用房主开局设置。");

        TLoc.Put("settings_ui", "TERRASPIRE-GAMEPLAY_SECTION.title", "玩法与表现");
        TLoc.Put("settings_ui", "TERRASPIRE-GLOBAL_POTION_POOL.title", "全幕掉落泰拉药水");
        TLoc.Put("settings_ui", "TERRASPIRE-GLOBAL_POTION_POOL.hover.desc",
            "默认只在泰拉大陆掉落，开启后各幕均可掉落。联机沿用房主开局设置。");

        TLoc.Put("settings_ui", "TERRASPIRE-GLOBAL_RELIC_POOL.title", "全幕掉落泰拉遗物");
        TLoc.Put("settings_ui", "TERRASPIRE-GLOBAL_RELIC_POOL.hover.desc",
            "普通泰拉遗物可在各幕掉落，专属奖励不变。联机沿用房主开局设置。");

        TLoc.Put("settings_ui", "TERRASPIRE-CLASSIC_ELITE_RELICS.title", "精英专属遗物沿用一代效果");
        TLoc.Put("settings_ui", "TERRASPIRE-CLASSIC_ELITE_RELICS.hover.title", "一代遗物效果");
        TLoc.Put("settings_ui", "TERRASPIRE-CLASSIC_ELITE_RELICS.hover.desc",
            "蠕虫围巾将 5 点及以下的未格挡攻击伤害降至 1 点。\n混乱之脑每 6 回合给予 1 层无实体。\n蜂巢背包开战时给予 1 层缓冲。\n默认关闭。联机沿用房主开局设置。");

        TLoc.Put("settings_ui", "TERRASPIRE-CUSTOM_EVENT_WEIGHT.title", "泰拉事件权重（0～5）");
        TLoc.Put("settings_ui", "TERRASPIRE-CUSTOM_EVENT_WEIGHT.hover.desc",
            "填整数，默认 1。数值越大，泰拉事件越常见。填 0 只出现原版事件。联机沿用房主开局设置。");

        TLoc.Put("settings_ui", "TERRASPIRE-CROSS_SCREEN_CHARGE_ENABLED.title", "跨屏冲锋与攻击动作");
        TLoc.Put("settings_ui", "TERRASPIRE-CROSS_SCREEN_CHARGE_ENABLED.hover.desc",
            "关闭后，泰拉怪物在原地攻击。只影响本机画面。");
    }

    private static void PullFromModConfig()
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            Current.SkipActOne = TerraModConfig.SkipActOne;
            Current.GlobalPotionPool = TerraModConfig.GlobalPotionPool;
            Current.GlobalRelicPool = TerraModConfig.GlobalRelicPool;
            Current.ClassicEliteRelics = TerraModConfig.ClassicEliteRelics;
            EliteRelicRules.Refresh();
            Current.CustomEventWeight = Math.Clamp(TerraModConfig.Weight, 0, 5);
            Current.CrossScreenChargeEnabled = TerraModConfig.CrossScreenChargeEnabled;
            CrossScreenCharge.Enabled = CrossScreenChargeEnabled;
            SaveJsonOnly();
        }
        finally
        {
            _syncing = false;
        }
    }

    // Do not let an incomplete legacy JSON file prevent BaseLib from registering
    // the settings page or loading its own saved preferences.
    private static bool _canWriteJson = true;

    private static void ReadLegacySettings()
    {
        _canWriteJson = true;
        try
        {
            if (!File.Exists(ConfigPath)) return;
            var raw = File.ReadAllText(ConfigPath);
            try
            {
                Current = JsonSerializer.Deserialize<TerraConfigData>(raw)
                    ?? throw new JsonException("Empty settings");
            }
            catch (JsonException)
            {
                var backup = $"{ConfigPath}.{Guid.NewGuid():N}.bak";
                File.Copy(ConfigPath, backup);
                Log.Warn($"[TerraSpire] Invalid config backed up as {Path.GetFileName(backup)}. Loading BaseLib preferences.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // If we could not read or back up the original, leave it untouched.
            _canWriteJson = false;
            Log.Warn($"[TerraSpire] Config file unavailable. Loading BaseLib preferences. {ex.Message}");
        }
    }

    internal static void Load()
    {
        RegisterSettingsLocalization();
        ReadLegacySettings();
        try
        {
            // Seed BaseLib ModConfig defaults from existing TerraSpire.config.json before BaseLib loads its own saved file
            TerraModConfig.SkipActOne = Current.SkipActOne;
            TerraModConfig.GlobalPotionPool = Current.GlobalPotionPool;
            TerraModConfig.GlobalRelicPool = Current.GlobalRelicPool;
            TerraModConfig.ClassicEliteRelics = Current.ClassicEliteRelics;
            TerraModConfig.Weight = Math.Clamp(Current.CustomEventWeight, 0, 5);
            TerraModConfig.CrossScreenChargeEnabled = Current.CrossScreenChargeEnabled;

            if (_modConfig == null)
            {
                _modConfig = new TerraModConfig();
                ModConfigRegistry.Register(Entry.Id, _modConfig);
                _modConfig.ConfigChanged += (_, _) => PullFromModConfig();
                _modConfig.OnConfigReloaded += PullFromModConfig;
            }
            PullFromModConfig();

            Log.Info($"[TerraSpire] Config loaded: SkipActOne={Current.SkipActOne}, GlobalPotionPool={Current.GlobalPotionPool}, GlobalRelicPool={Current.GlobalRelicPool}, ClassicEliteRelics={Current.ClassicEliteRelics}, CustomEventWeight={Current.CustomEventWeight}, CrossScreenCharge={Current.CrossScreenChargeEnabled}");
        }
        catch (Exception ex)
        {
            Log.Warn($"[TerraSpire] Config load failed (using defaults): {ex.Message}");
        }
        finally
        {
            CrossScreenCharge.Enabled = CrossScreenChargeEnabled;
        }
    }

    private static void SaveJsonOnly()
    {
        try
        {
            if (!_canWriteJson) return;
            // The game can be closed during a settings change. Publish complete
            // files only, using a unique sibling so simultaneous clients don't collide.
            string temp = $"{ConfigPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(Current, JsonOpts));
                File.Move(temp, ConfigPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[TerraSpire] Config save failed: {ex.Message}");
        }
    }

    internal static void Save()
    {
        SaveJsonOnly();
        if (!_syncing && _modConfig != null)
        {
            _syncing = true;
            try { _modConfig.Save(); }
            catch (Exception ex) { Log.Warn($"[TerraSpire] ModConfig save failed: {ex.Message}"); }
            finally { _syncing = false; }
        }
    }
}
