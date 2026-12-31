using System.Runtime.CompilerServices;
using BaseLib.Abstracts;
using BaseLib.Utils;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace TerraSpire;

// The presence bit distinguishes weight 0 with every switch off from a pre-sync save.
internal readonly record struct HostRules(int Bits)
{
    private const int Present = 0x80;
    internal bool Valid => Bits >= Present && Bits < 0xE0; // event weight 0 .. 5
    internal bool SkipActOne => (Bits & 1) != 0;
    internal bool GlobalPotionPool => (Bits & 2) != 0;
    internal bool GlobalRelicPool => (Bits & 4) != 0;
    internal bool ClassicEliteRelics => (Bits & 8) != 0;
    internal int Weight => (Bits >> 4) & 7;

    internal static HostRules Capture() => new(Present | (TerraConfig.CustomEventWeight << 4)
        | (TerraConfig.SkipActOne ? 1 : 0) | (TerraConfig.GlobalPotionPool ? 2 : 0)
        | (TerraConfig.GlobalRelicPool ? 4 : 0) | (TerraConfig.ClassicEliteRelics ? 8 : 0));

    // BaseLib serializes this field both in JSON and in the run sent to joining clients.
    internal static readonly SavedSpireField<IRunState, int> Saved = new(() => 0, "TerraSpireHostRules");

    internal static HostRules? For(IRunState? run)
    {
        if (run == null) return null;
        var rules = new HostRules(Saved.Get(run));
        if (rules.Valid) return rules;
        // No local preferences during multiplayer setup before the lobby has applied its snapshot.
        return run.Players.Count > 1 ? new HostRules(Present | (1 << 4)) : null;
    }
}

// BaseLib supplies the packet format. The receiving handler belongs to the lobby.
// Use the same ordered reliable channel and buffering as the game's lobby start messages.
public sealed class TerraHostRulesMessage : ICustomMessage
{
    internal byte Value;
    public bool ShouldBroadcast => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public bool ShouldBuffer => true;
    public void Serialize(PacketWriter writer) => writer.WriteByte(Value);
    public void Deserialize(PacketReader reader) => Value = reader.ReadByte();
    public void HandleMessage(ulong senderId) { } // Only the matching client lobby can accept this.
}

[HarmonyPatch]
internal static class HostRulesSync
{
    // Never overwrite TerraConfig.Current or BaseLib's user preferences. A lobby owns
    // its pending snapshot until it creates the run, even if the menu closes first.
    private static readonly ConditionalWeakTable<object, Pending> PendingByLobby = new();
    private sealed class Pending
    {
        internal HostRules Rules;
        private INetClientGameService? _client;

        // BaseLib's normal run handler may not be installed yet on joining clients.
        internal void Listen(INetClientGameService client)
        {
            _client = client;
            client.RegisterMessageHandler<CustomMessageWrapper>(Receive);
        }

        private void Receive(CustomMessageWrapper packet, ulong senderId)
        {
            if (packet.Message is not TerraHostRulesMessage message ||
                _client?.IsConnected != true || _client.NetClient?.HostNetId != senderId) return;
            var rules = new HostRules(message.Value);
            if (rules.Valid) Rules = rules;
        }

        internal void Stop()
        {
            _client?.UnregisterMessageHandler<CustomMessageWrapper>(Receive);
            _client = null;
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(StartRunLobby), MethodType.Constructor,
        typeof(GameMode), typeof(bool), typeof(INetGameService), typeof(IStartRunLobbyListener), typeof(int))]
    private static void TrackNew(StartRunLobby __instance) => Track(__instance, __instance.NetService);

    [HarmonyPostfix, HarmonyPatch(typeof(LoadRunLobby), MethodType.Constructor,
        typeof(INetGameService), typeof(ILoadRunLobbyListener), typeof(SerializableRun))]
    private static void TrackLoad(LoadRunLobby __instance) => Track(__instance, __instance.NetService);

    private static void Track(object lobby, INetGameService net)
    {
        if (net is INetClientGameService client && net.Type == NetGameType.Client)
            PendingByLobby.GetOrCreateValue(lobby).Listen(client);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(StartRunLobby), nameof(StartRunLobby.CleanUp))]
    private static void ClearStart(StartRunLobby __instance) => ClearLobby(__instance);

    [HarmonyPrefix, HarmonyPatch(typeof(LoadRunLobby), nameof(LoadRunLobby.CleanUp))]
    private static void ClearLoad(LoadRunLobby __instance) => ClearLobby(__instance);

    private static void ClearLobby(object lobby)
    {
        if (PendingByLobby.TryGetValue(lobby, out var pending)) pending.Stop();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(StartRunLobby), "BeginRunForAllPlayers")]
    private static void Start(StartRunLobby __instance, bool ____isBeginningRun)
    {
        if (!____isBeginningRun) Send(__instance, __instance.NetService);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(LoadRunLobby), "TryBeginRunForAllPlayers")]
    private static void Load(LoadRunLobby __instance) => Send(__instance, __instance.NetService);

    private static void Send(object lobby, INetGameService net)
    {
        if (net.Type != NetGameType.Host) return;
        var rules = HostRules.Capture();
        PendingByLobby.GetOrCreateValue(lobby).Rules = rules;
        CustomMessageWrapper.Send(new TerraHostRulesMessage { Value = (byte)rules.Bits }, net);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(StartRunLobby), "HandleLobbyBeginRunMessage")]
    private static bool CheckStart(StartRunLobby __instance) => Check(__instance, __instance.NetService);

    [HarmonyPrefix, HarmonyPatch(typeof(LoadRunLobby), "HandleLobbyBeginRunMessage")]
    private static bool CheckLoad(LoadRunLobby __instance) => Check(__instance, __instance.NetService);

    private static bool Check(object lobby, INetGameService net)
    {
        if (net.Type != NetGameType.Client) return true;
        if (PendingByLobby.TryGetValue(lobby, out var pending) && pending.Rules.Valid) return true;
        // Starting with client-local settings could desync the very first encounter.
        Log.Warn("[TerraSpire] Missing host rules. Check that all players are using the same mod build.");
        net.Disconnect(NetError.ModMismatch);
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpNewMultiplayer))]
    private static void NewRun(RunState state, StartRunLobby lobby) => Apply(state, lobby);

    [HarmonyPrefix, HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpSavedMultiplayer))]
    private static void SavedRun(RunState state, LoadRunLobby lobby) => Apply(state, lobby);

    private static void Apply(RunState state, object lobby)
    {
        // A continued run retains its original rules. A legacy save adopts the
        // host's choice once, when first continued with this version.
        if (!new HostRules(HostRules.Saved.Get(state)).Valid &&
            PendingByLobby.TryGetValue(lobby, out var pending) && pending.Rules.Valid)
            HostRules.Saved.Set(state, pending.Rules.Bits);
        ClearLobby(lobby);
        PendingByLobby.Remove(lobby);
    }
}
