using System;
using System.IO;

using TaleWorlds.Engine;
using TaleWorlds.ModuleManager;
using FilePath = System.IO.Path;

namespace BannerlordPlayerSettlement.Utils
{
    internal static class SettlementModelScenes
    {
        internal static GameEntity? Create(Scene target, string prefabId)
        {
            if (!prefabId.StartsWith("player_settlement_", StringComparison.Ordinal) ||
                FilePath.GetFileName(prefabId) != prefabId)
            {
                return GameEntity.Instantiate(target, prefabId, true);
            }

            var sceneName = "ps_model_" + prefabId;
            var modulePath = ModuleHelper.GetModuleInfo(Main.ModuleName).FolderPath;
            if (!File.Exists(FilePath.Combine(modulePath, "SceneObj", sceneName, "scene.xscene")))
            {
                return GameEntity.Instantiate(target, prefabId, true);
            }

            var donor = Scene.CreateNewScene(initialize_physics: false, enable_decals: false);
            try
            {
                var options = new SceneInitializationData(initializeWithDefaults: false)
                {
                    DoNotUseLoadingScreen = true,
                    InitSkyboxFromStart = false
                };
                donor.Read(sceneName, Main.ModuleName, ref options);
                var source = donor.FindEntityWithName(prefabId)
                    ?? throw new InvalidDataException($"Missing settlement model '{prefabId}' in scene '{sceneName}'.");
                var frame = source.GetLocalFrame();
                var copy = GameEntity.CopyFrom(target, source, createPhysics: true, callScriptCallbacks: false);
                if (copy != null)
                {
                    // CopyFrom starts at the identity frame. Restore the authored frame before script initialization.
                    copy.SetLocalFrame(ref frame, isTeleportation: true);
                    copy.CallScriptCallbacks(registerScriptComponents: true);
                }
                return copy;
            }
            finally
            {
                donor.ClearAll();
                donor.ManualInvalidate();
            }
        }
    }
}
