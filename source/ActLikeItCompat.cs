using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace TerraSpire;

// Act Like It 2 ships a loader and several runtime assemblies. Use the one
// actually patching EnterAct, and keep TerraAct out of BaseLib's random roll.
[HarmonyPatch(typeof(ModelDb), nameof(ModelDb.InitIds))]
internal static class ActLikeItCompat
{
    private const int Slot = 2;
    private static Func<int, IRunState, IReadOnlyList<ActModel>>? _selectable;

    // Register the type before the framework resolves its registry in its InitIds postfix.
    private static void Prefix()
    {
        if (_selectable != null) return;
        try
        {
            var enter = AccessTools.Method(typeof(RunManager), nameof(RunManager.EnterAct));
            var registry = Harmony.GetPatchInfo(enter)?.Prefixes
                .Select(p => p.PatchMethod.DeclaringType?.Assembly.GetType("ActLikeIt2.ActRegistry"))
                .FirstOrDefault(t => t != null);
            if (registry == null) return;

            var optionsType = registry.Assembly.GetType("ActLikeIt2.ActRegistrationOptions", true)!;
            var options = Activator.CreateInstance(optionsType)!;
            optionsType.GetProperty("ActNumber")!.SetValue(options, Slot);
            optionsType.GetProperty("OptionDescription")?.SetValue(options, TLoc.Text("act_choice.terra",
                "探索泰拉大陆，获得向导赠送的一件随机纪念品。"));
            var selectable = registry.GetMethod("GetSelectableActs", [typeof(int), typeof(IRunState)])!
                .CreateDelegate<Func<int, IRunState, IReadOnlyList<ActModel>>>();
            var hook = ModelDb.GetById<GuideGiftHook>(ModelDb.GetId<GuideGiftHook>());
            ModHelper.SubscribeForRunStateHooks(Entry.Id, run =>
                _selectable != null && run.CurrentActIndex == Slot - 1 && run.Act is TerraAct ? [hook] : []);
            registry.GetMethod("Register", [optionsType])!.MakeGenericMethod(typeof(TerraAct))
                .Invoke(null, [options]);
            _selectable = selectable;
            Log.Info("[TerraSpire] Registered TerraAct with Act Like It 2 for Act 2.");
        }
        catch (Exception ex)
        {
            _selectable = null;
            Log.Warn($"[TerraSpire] Act Like It 2 registration failed, keeping Guide: {ex.GetBaseException().Message}");
        }
    }

    internal static bool OffersTerra(RunState run)
    {
        if (_selectable == null) return false;
        try
        {
            // Registration is one-based. EnterAct and the candidate query are zero-based.
            var choices = _selectable(Slot - 1, run);
            return choices.Count > 1 && choices.Any(act => act is TerraAct);
        }
        catch (Exception ex)
        {
            Log.Warn($"[TerraSpire] Could not query Act Like It 2 choices, keeping Guide: {ex.GetBaseException().Message}");
            return false;
        }
    }

    private sealed class GuideGiftHook : AbstractModel
    {
        public override bool ShouldReceiveCombatHooks => false;
        public override async Task BeforeActEntered()
        {
            // This runs after the shared choice (including Random), before the Ancient.
            if (Game.Run is not { CurrentActIndex: Slot - 1, Act: TerraAct } run) return;
            foreach (var player in run.Players)
                await TerraGuide.Welcome(run, player);
        }
    }
}
