#if PS_MODEL_SCENE_PROBE
using System;
using System.Collections.Generic;
using System.Linq;

using TaleWorlds.Engine;

namespace BannerlordPlayerSettlement.Utils
{
    internal static class SettlementModelSceneProbe
    {
        internal static void Run()
        {
            foreach (var model in new[]
            {
                "player_settlement_town_aserai_variant_1_warsails",
                "player_settlement_castle_aserai_variant_1_default",
                "player_settlement_town_village_empire_variant_1_default",
                "player_settlement_town_nord_variant_1_warsails",
                "player_settlement_castle_village_nord_variant_1_warsails"
            })
            {
                Compare(model);
            }
        }

        private static void Compare(string model)
        {
            const string gate = "main_map_city_gate";
            const string port = "main_map_city_port";
            Scene target = Scene.CreateNewScene(initialize_physics: true, enable_decals: false);
            try
            {
                LogManager.Log.ToFile("[ModelSceneProbe] Creating converted " + model);
                var converted = SettlementModelScenes.Create(target, model);
                var actual = Describe(converted).ToArray();
                if (!GameEntity.PrefabExists(model) || model == "player_settlement_castle_village_nord_variant_1_warsails")
                {
                    LogManager.Log.ToFile($"[ModelSceneProbe] {model} loaded={actual.Length}; first={actual[0]}");
                    return;
                }

                LogManager.Log.ToFile("[ModelSceneProbe] Creating original " + model);
                var original = GameEntity.Instantiate(target, model, true);
                var expected = Describe(original).ToArray();
                var missing = expected.Except(actual).Take(4).ToArray();
                var extra = actual.Except(expected).Take(4).ToArray();
                var containsGate = target.FindEntityWithTag(gate) != null && actual.Any(s => s.Contains(gate));
                var containsPort = target.FindEntityWithTag(port) != null && actual.Any(s => s.Contains(port));
                var match = expected.SequenceEqual(actual);
                LogManager.Log.ToFile($"[ModelSceneProbe] {model} match={match}; original={expected.Length}; converted={actual.Length}; gate={containsGate}; port={containsPort}");
                foreach (var row in missing) LogManager.Log.ToFile("[ModelSceneProbe] original only " + row);
                foreach (var row in extra) LogManager.Log.ToFile("[ModelSceneProbe] converted only " + row);
            }
            catch (Exception ex)
            {
                LogManager.Log.ToFile("[ModelSceneProbe] ERROR " + ex);
            }
            finally
            {
                target.ClearAll();
                target.ManualInvalidate();
            }
        }

        private static IEnumerable<string> Describe(GameEntity entity)
        {
            yield return $"{entity.Name} | {entity.GetLocalFrame()} | {string.Join(",", entity.Tags.OrderBy(x => x))} | {string.Join(",", entity.GetScriptComponents().Select(s => s?.GetType().Name ?? "<uninitialized>").OrderBy(x => x))} | meshes={entity.GetComponentCount(GameEntity.ComponentType.MetaMesh)} | body={entity.BodyFlag}";
            foreach (var child in entity.GetChildren())
            {
                foreach (var node in Describe(child)) yield return node;
            }
        }
    }
}
#endif
