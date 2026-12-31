using BaseLib.Utils;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using System.Reflection;
using System.Text.Json;

namespace TerraSpire;

[ModInitializer(nameof(Initialize))]
public static class Entry
{
    public static bool IsInitialized {get;private set;}
    public const string Id = "TerraSpire";
    public static string Directory => Path.GetDirectoryName(typeof(Entry).Assembly.Location)!;
    internal static readonly SavedSpireField<Player, string> SavedState = new(() => "{}", "TerraSpireState");
    public static void Initialize()
    {
        _ = SavedState;
        _ = HostRules.Saved;
        TerraConfig.Load();
        MotionRig.Prepare();
        var harmony=new Harmony("terraspire.core");
        harmony.PatchAll(typeof(Entry).Assembly);
        Compatibility.Install(harmony);
        if(Engine.GetMainLoop() is SceneTree tree)
            tree.Root.TreeExiting+=EngineExit.OnRootExiting;
        var hooks=new TerraRunHooks();
        ModHelper.SubscribeForCombatStateHooks("TerraSpire",_=>[hooks]);
        IsInitialized=true;
        MegaCrit.Sts2.Core.Logging.Log.Info($"[TerraSpire] {typeof(Entry).Assembly.GetName().Version?.ToString(3)} loaded for v0.115.0.");
    }
}

public sealed class Journey
{
    public bool ClassicEliteRelics { get; set; }
    public bool GuideSeen { get; set; }
    public bool Entered { get; set; }
    public int Bridge { get; set; }
    public bool WallRelicClaimed { get; set; }
    public bool CrystalRewardPending { get; set; }
    public bool SkeletronRewardPending { get; set; }
    public int CrystalReward { get; set; }
    public bool TransitionSeen { get; set; }
    public int Trades { get; set; }
    public int PendingLuckFloor { get; set; }
    public static Journey Read(Player player)
    {
        try
        {
            var raw = Entry.SavedState.Get(player);
            if (string.IsNullOrWhiteSpace(raw)) return new();
            return JsonSerializer.Deserialize<Journey>(raw) ?? new();
        }
        catch (JsonException) { return new(); }
    }
    public void Save(Player player) => Entry.SavedState.Set(player, JsonSerializer.Serialize(this));
}

public static partial class TLoc
{
    internal const string Table = "terraspire";
    private static readonly Dictionary<string, string> Strings = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> EnglishStrings = new(StringComparer.Ordinal);
    internal static readonly Dictionary<string, Dictionary<string, string>> Native = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Dictionary<string, string>> EnglishNative = new(StringComparer.Ordinal);
    private sealed class MergeState { internal int Version = -1; internal bool English; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocTable, MergeState> MergedVersion = new();
    private static readonly Dictionary<string,int> Versions = new(StringComparer.Ordinal);
    public static LocString Text(string key, string text)
    {
        Strings[key] = text;
        EnglishStrings[key] = Translate(text);
        return new(Table, key);
    }
    public static LocString Dynamic(string prefix, string text)
    {
        // Hash-keyed so multiple instances/players with different dynamic values never overwrite each other's tooltips!
        string key = $"{prefix}.{text.GetHashCode():X8}";
        return Text(key, text);
    }
    public static void Put(string table, string key, string text)
    {
        if (!Native.TryGetValue(table, out var entries))
        {
            Native[table] = entries = new();
            EnglishNative[table] = new();
        }
        if (entries.TryGetValue(key, out var old) && old == text) return;
        entries[key] = text;
        EnglishNative[table][key] = Translate(text);
        Versions[table] = Versions.GetValueOrDefault(table) + 1;
    }
    public static void Move(MonsterModel model, string id, string title)
    {
        Put("monsters", model.Id.Entry + ".moves." + id + ".title", title);
    }
    [HarmonyPatch(typeof(LocManager), nameof(LocManager.GetTable))]
    private static class Lookup
    {
        private static bool Prefix(string name, ref LocTable __result)
        {
            if (name != Table) return true;
            __result = new LocTable(Table, UseEnglish ? EnglishStrings : Strings);
            return false;
        }
        private static void Postfix(string name, LocTable? __result)
        {
            if (__result == null || !Native.TryGetValue(name, out var entries)) return;
            var ver = MergedVersion.GetOrCreateValue(__result);
            bool english = UseEnglish;
            if (ver.Version != Versions[name] || ver.English != english)
            {
                __result.MergeWith(english ? EnglishNative[name] : entries);
                ver.Version = Versions[name];
                ver.English = english;
            }
        }
    }
}

internal static class Game
{
    public static RunState? Run => RunManager.Instance.DebugOnlyGetState();
    public static bool Active => Run?.Act is TerraAct;
    public static Player? Player => Run?.Players.FirstOrDefault();
    public static bool IsTerra(EventModel model) => model is TerraEvent;
    public static void ReplaceSecondAct(RunState run)
    {
        var acts = run.Acts.ToList();
        if (acts.Count < 2) return;
        var terra = ModelDb.Act<TerraAct>().ToMutable();
        terra.GenerateRooms(run);
        acts[1] = terra;
        AccessTools.Property(typeof(RunState), nameof(RunState.Acts)).SetValue(run, acts);
    }
}
