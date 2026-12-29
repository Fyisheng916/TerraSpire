using System.Text.Json;
using MegaCrit.Sts2.Core.Logging;

namespace TerraSpire;

/// <summary>
/// Centralized TerraSpire configuration (backed by TerraSpire.config.json alongside the mod DLL).
/// Ready to bind directly to an in-game Mod Settings screen in a future update.
/// </summary>
public sealed class TerraConfigData
{
    /// <summary>false (default): TerraSpire potions only drop/appear in TerraSpire Act 2; true: appear in all Acts globally.</summary>
    public bool GlobalPotionPool { get; set; } = false;

    /// <summary>false (default): TerraSpire relics only drop/appear in TerraSpire Act 2; true: appear in all Acts globally.</summary>
    public bool GlobalRelicPool { get; set; } = false;

    /// <summary>Relative weight of each TerraSpire custom event vs 1 for vanilla events in TerraSpire Act 2.</summary>
    public int CustomEventWeight { get; set; } = 1;

    /// <summary>Enable cross-screen charges and native STS2 attack postures.</summary>
    public bool CrossScreenChargeEnabled { get; set; } = true;
}

public static class TerraConfig
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static string ConfigPath => Path.Combine(Entry.Directory, "TerraSpire.config.json");

    public static TerraConfigData Current { get; private set; } = new();

    public static bool GlobalPotionPool
    {
        get => Current.GlobalPotionPool;
        set { Current.GlobalPotionPool = value; Save(); }
    }

    public static bool GlobalRelicPool
    {
        get => Current.GlobalRelicPool;
        set { Current.GlobalRelicPool = value; Save(); }
    }

    public static int CustomEventWeight
    {
        get => Math.Clamp(Current.CustomEventWeight, 1, 10);
        set { Current.CustomEventWeight = Math.Clamp(value, 1, 10); Save(); }
    }

    public static bool EffectiveGlobalPotionPool(MegaCrit.Sts2.Core.Runs.IRunState? run) =>
        (run == null || run.Players.Count <= 1) && GlobalPotionPool;

    public static bool EffectiveGlobalRelicPool(MegaCrit.Sts2.Core.Runs.IRunState? run) =>
        (run == null || run.Players.Count <= 1) && GlobalRelicPool;

    public static int EffectiveCustomEventWeight(MegaCrit.Sts2.Core.Runs.IRunState? run) =>
        (run == null || run.Players.Count <= 1) ? CustomEventWeight : 1;

    public static bool CrossScreenChargeEnabled
    {
        get => Current.CrossScreenChargeEnabled &&
               System.Environment.GetEnvironmentVariable("TERRASPIRE_CLASSIC_ANIM") != "1";
        set { Current.CrossScreenChargeEnabled = value; CrossScreenCharge.Enabled = CrossScreenChargeEnabled; Save(); }
    }

    internal static void Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var loaded = JsonSerializer.Deserialize<TerraConfigData>(File.ReadAllText(ConfigPath));
                if (loaded != null) Current = loaded;
            }
            else
            {
                Save();
            }
            Log.Info($"[TerraSpire] Config loaded: GlobalPotionPool={Current.GlobalPotionPool}, GlobalRelicPool={Current.GlobalRelicPool}, CustomEventWeight={Current.CustomEventWeight}, CrossScreenCharge={Current.CrossScreenChargeEnabled}");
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

    internal static void Save()
    {
        try
        {
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(Current, JsonOpts));
        }
        catch (Exception ex)
        {
            Log.Warn($"[TerraSpire] Config save failed: {ex.Message}");
        }
    }
}
