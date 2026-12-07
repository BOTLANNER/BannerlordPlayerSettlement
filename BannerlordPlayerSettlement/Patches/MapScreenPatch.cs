
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;

using BannerlordPlayerSettlement.Behaviours;
using BannerlordPlayerSettlement.Extensions;
using BannerlordPlayerSettlement.UI;
using BannerlordPlayerSettlement.UI.Viewmodels;

using HarmonyLib;

using SandBox.View.Map;
using SandBox.View.Map.Visuals;

using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;

namespace BannerlordPlayerSettlement.Patches
{

    [HarmonyPatch(typeof(MapScreen))]
    public static class MapScreenPatch
    {

        static MethodInfo GetFrameAndVisualOfEngines = AccessTools.Property(typeof(MapScreen), "FrameAndVisualOfEngines").GetMethod;
        public static Dictionary<UIntPtr, Tuple<MatrixFrame, SettlementVisual>> FrameAndVisualOfEngines()
        {
            return (Dictionary<UIntPtr, Tuple<MatrixFrame, SettlementVisual>>) GetFrameAndVisualOfEngines.Invoke(null, null);
        }


        static MethodInfo GetDesiredDecalColorMethod = AccessTools.Method(typeof(MapScreen), "GetDesiredDecalColor");

        public static uint GetDesiredDecalColor(this MapScreen mapScreen, bool isPrepOver, bool isHovered, bool isEnemy, bool isEmpty, bool isPlayerLeader)
        {
            return (uint) GetDesiredDecalColorMethod.Invoke(mapScreen, new object[] { isPrepOver, isHovered, isEnemy, isEmpty, isPlayerLeader });
        }


        static MethodInfo GetDesiredMaterialNameMethod = AccessTools.Method(typeof(MapScreen), "GetDesiredMaterialName");

        public static string GetDesiredMaterialName(this MapScreen mapScreen, bool isRanged, bool isAttacker, bool isEmpty, bool isTower)
        {
            return (string) GetDesiredMaterialNameMethod.Invoke(mapScreen, new object[] { isRanged, isAttacker, isEmpty, isTower });
        }

        static MethodInfo IsEscapedMethod = AccessTools.Method(typeof(MapView), "IsEscaped") ?? AccessTools.DeclaredMethod(typeof(MapView), "IsEscaped");

        static bool CheckIsEscaped(this MapView mapView)
        {
            try
            {
                return (bool) IsEscapedMethod.Invoke(mapView, new object[] { });
            }
            catch (Exception e)
            {
                // No logging, this is default behaviour
                return false;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch("TaleWorlds.CampaignSystem.GameState.IMapStateHandler.AfterWaitTick")]
        public static bool AfterWaitTick(ref MapScreen __instance, ref MapViewsContainer ____mapViewsContainer, float dt)
        {
            if (!PlacementInput.IsNaming && PlayerSettlementBehaviour.Instance?.IsPlacing == true &&
                __instance.SceneLayer.Input.IsKeyReleased(InputKey.Escape))
            {
                if (!____mapViewsContainer.IsThereAnyViewIsEscaped())
                {
                    if (PlayerSettlementBehaviour.Instance.IsPlacingGate || PlayerSettlementBehaviour.Instance.IsPlacingPort)
                    {
                        PlayerSettlementBehaviour.Instance.RefreshVisualSelection();
                        return false;
                    }
                    PlayerSettlementBehaviour.Instance.Reset();
                    MapBarExtensionVM.Current?.OnRefresh();
                    return false;
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(HandleLeftMouseButtonClick))]
        public static bool HandleLeftMouseButtonClick(ref MapScreen __instance, MapEntityVisual visualOfSelectedEntity, CampaignVec2 intersectionPoint, PathFaceRecord mouseOverFaceIndex, bool isDoubleClick)
        {

            var input = __instance.SceneLayer.Input;
            var behaviour = PlayerSettlementBehaviour.Instance;
            if (!PlacementInput.IsNaming && behaviour?.CanTransformPlacement == true &&
                PlacementInput.ReadMouseGesture(input, input.IsKeyDown(InputKey.RightMouseButton)) != PlacementMouseGesture.None)
            {
                return false;
            }

            if (!PlacementInput.IsNaming && behaviour?.IsDeepEdit == true && input.GetIsMouseActive() &&
                PlacementInput.IsControlOnlyDown(input))
            {
                Vec3 rayStart = Vec3.Zero;
                Vec3 rayEnd = Vec3.Zero;
                __instance.SceneLayer.SceneView.TranslateMouse(ref rayStart, ref rayEnd);
                behaviour.SelectDeepPart(rayStart, rayEnd, input.GetMousePositionPixel());
                return false;
            }

            if (__instance.SceneLayer.Input.GetIsMouseActive() && PlayerSettlementBehaviour.Instance != null && PlayerSettlementBehaviour.Instance.IsPlacingPort && !intersectionPoint.IsOnLand && mouseOverFaceIndex.IsValid() && PlayerSettlementBehaviour.Instance.PlacementSupported)
            {
                PlayerSettlementBehaviour.Instance.ApplyNow();
                return false;
            }
            else if (__instance.SceneLayer.Input.GetIsMouseActive() && PlayerSettlementBehaviour.Instance != null && PlayerSettlementBehaviour.Instance.IsPlacingGate && intersectionPoint.IsOnLand && PlayerSettlementBehaviour.Instance.PlacementSupported)
            {
                PlayerSettlementBehaviour.Instance.StartPortPlacement();
                return false;
            }
            else if (__instance.SceneLayer.Input.GetIsMouseActive() && PlayerSettlementBehaviour.Instance != null && PlayerSettlementBehaviour.Instance.IsPlacingSettlement && intersectionPoint.IsOnLand && PlayerSettlementBehaviour.Instance.PlacementSupported)
            {
                if (PlayerSettlementBehaviour.Instance.IsDeepEdit)
                {
                    return false;
                }
                PlayerSettlementBehaviour.Instance.StartGatePlacement();
                return false;
            }
            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(CheckCursorState))]
        public static void CheckCursorState(ref MapScreen __instance)
        {
            if (__instance.SceneLayer.Input.GetIsMouseActive() && PlayerSettlementBehaviour.Instance != null)
            {
                if (PlayerSettlementBehaviour.Instance.IsPlacingPort || PlayerSettlementBehaviour.Instance.IsPlacingGate || PlayerSettlementBehaviour.Instance.IsPlacingSettlement)
                {
                    __instance.SceneLayer.ActiveCursor = PlayerSettlementBehaviour.Instance.PlacementSupported ? TaleWorlds.ScreenSystem.CursorType.Default : TaleWorlds.ScreenSystem.CursorType.Disabled;
                }
            }
        }
    }
}
