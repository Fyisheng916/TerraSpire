using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Pooling;
using System.Collections;
using System.Reflection;

namespace TerraSpire;

internal static class EngineExit
{
    // The root Window exits after its children, even on SceneTree.Quit().
    // A room change, a return to the main menu or closing a subwindow must never drain the pools.
    internal static void OnRootExiting()
    {
        try { HdArt.Shutdown(); }
        catch(Exception ex) { GD.PushWarning($"[TerraSpire] Stopping art prewarm failed: {ex.Message}"); }

        // STS2 0.115 leaves two preallocated UI pools and the inactive environment
        // outside the tree. Only release these known, unused objects at final exit.
        try
        {
            if(NGame.Instance is not {} game || !GodotObject.IsInstanceValid(game) || game.IsInsideTree())return;
            if(typeof(NodePool).GetField("_pools",BindingFlags.NonPublic|BindingFlags.Static)?.GetValue(null)
                is IDictionary pools)
            {
                ReleaseIdle<NCard>(pools);
                ReleaseIdle<NGridCardHolder>(pools);
            }
            if(typeof(NGame).GetProperty("WorldEnvironment",BindingFlags.NonPublic|BindingFlags.Instance)
                ?.GetValue(game) is WorldEnvironment env && Detached(env))
                env.Free();
            FinishRequestedLoads();
        }
        catch(Exception ex) { GD.PushWarning($"[TerraSpire] Releasing idle game nodes failed: {ex.Message}"); }
    }

    // On an early quit the loader no longer processes frames. Pair only its issued
    // LoadThreadedRequest calls with Get. Never pump the session or start another load.
    private static void FinishRequestedLoads()
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var loader=NAssetLoader.Instance;
        if(!GodotObject.IsInstanceValid(loader) || loader.IsInsideTree() ||
            typeof(NAssetLoader).GetField("_currentSession",flags)?.GetValue(loader)
                is not AssetLoadingSession session || session.IsCompleted)return;

        object? Read(string name) => typeof(AssetLoadingSession).GetField(name,flags)?.GetValue(session);
        foreach(var field in new[]{"_finalizing","_loading"})
            if(Read(field) is Queue<string> paths)
                foreach(string path in paths)Receive(path);
        if(Read("_vfxLoading") is true && Read("_currentVfxPath") is string vfx)Receive(vfx);

        static void Receive(string path)
        {
            if(ResourceLoader.LoadThreadedGetStatus(path) is ResourceLoader.ThreadLoadStatus.Loaded
                or ResourceLoader.ThreadLoadStatus.InProgress)
                _=ResourceLoader.LoadThreadedGet(path);
        }
    }

    private static bool Detached(Node node) => GodotObject.IsInstanceValid(node) &&
        !node.IsQueuedForDeletion() && !node.IsInsideTree() && node.GetParent()==null;

    private static void ReleaseIdle<T>(IDictionary pools) where T:Node,IPoolable
    {
        // Skip different pool implementations. Leave checked-out and attached nodes alone.
        if(pools[typeof(T)] is not NodePool<T> pool || pool.DebugFreeObjects is not List<T> idle)return;
        foreach(var node in idle.ToArray())
            if(Detached(node) && node.GetType()==typeof(T) && idle.Remove(node))
                node.Free();
    }
}
