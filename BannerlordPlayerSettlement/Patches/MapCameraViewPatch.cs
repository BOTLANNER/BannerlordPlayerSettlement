
using BannerlordPlayerSettlement.Behaviours;
using BannerlordPlayerSettlement.Extensions;
using BannerlordPlayerSettlement.UI;

using HarmonyLib;

using SandBox.View.Map;

using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;

namespace BannerlordPlayerSettlement.Patches
{
    [HarmonyPatch(typeof(MapCameraView))]
    public static class MapCameraViewPatch
    {

        [HarmonyPrefix]
        [HarmonyPatch(nameof(OnBeforeTick))]
        public static bool OnBeforeTick(ref MapCameraView __instance, ref MapCameraView.InputInformation inputInformation)
        {
            var behaviour = PlayerSettlementBehaviour.Instance;
            if (behaviour?.IsPlacing == true && !PlacementInput.IsNaming && !inputInformation.IsInMenu &&
                Game.Current?.GameStateManager.ActiveState is MapState { Handler: MapScreen mapScreen })
            {
                // Feed the map camera axes separately from the native party-movement keys.
                var input = mapScreen.SceneLayer.Input;
                if (!behaviour.CanTransformPlacement || !HasPlacementModifier(input))
                {
                    PlacementInput.ReadKeyboardCamera(input, ref inputInformation);
                }
            }

            behaviour?.OnBeforeTick(ref inputInformation);
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(GetMapCameraInput))]
        public static bool GetMapCameraInput(ref bool __result, ref MapCameraView __instance, MapCameraView.InputInformation inputInformation)
        {
            var behaviour = PlayerSettlementBehaviour.Instance;
            if (behaviour?.CanTransformPlacement != true ||
                Game.Current?.GameStateManager.ActiveState is not MapState { Handler: MapScreen mapScreen })
            {
                return true;
            }

            var input = mapScreen.SceneLayer.Input;
            if (PlacementInput.ReadMouseGesture(input, inputInformation.RightMouseButtonDown) != PlacementMouseGesture.None ||
                HasPlacementModifier(input))
            {
                __result = true;
                return false;
            }

            return true;
        }

        private static bool HasPlacementModifier(IInputContext input)
        {
            var submodule = Main.Submodule!;
            return PlacementInput.IsKeyDown(input, submodule.RotateModifierKey.GetInputKey()) ||
                   PlacementInput.IsKeyDown(input, submodule.CycleModifierKey.GetInputKey()) ||
                   PlacementInput.IsKeyDown(input, submodule.ScaleModifierKey.GetInputKey());
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(HandleMouse))]
        public static bool HandleMouse(bool rightMouseButtonPressed)
        {
            var behaviour = PlayerSettlementBehaviour.Instance;
            if (!rightMouseButtonPressed || behaviour?.CanTransformPlacement != true ||
                Game.Current?.GameStateManager.ActiveState is not MapState { Handler: MapScreen mapScreen })
            {
                return true;
            }

            return PlacementInput.ReadMouseGesture(mapScreen.SceneLayer.Input, true) == PlacementMouseGesture.None;
        }

    }
}
