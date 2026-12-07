using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

using BannerlordPlayerSettlement.Behaviours;

using HarmonyLib;

using SandBox.View.Map;

using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.Engine.InputSystem;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade.ViewModelCollection.Inquiries;
using TaleWorlds.ScreenSystem;

namespace BannerlordPlayerSettlement.UI
{
    internal static class PlacementInput
    {
        private static readonly ConditionalWeakTable<TextInquiryData, object> NameInquiries = new();
        private static readonly object NameInquiryMarker = new();
        private static TextQueryPopUpVM? _namePopup;
        [ThreadStatic] private static int _localInputDepth;

        internal static bool IsNaming => _namePopup != null;

        internal static void ShowNameInquiry(TextInquiryData data, bool pauseGameActiveState, bool prioritize)
        {
            NameInquiries.Add(data, NameInquiryMarker);
            InformationManager.ShowTextInquiry(data, pauseGameActiveState, prioritize);
        }

        internal static void ClearNameInquiry() => _namePopup = null;

        internal static bool IsKeyDown(IInputContext input, InputKey key)
        {
            _localInputDepth++;
            try { return input.IsKeyDown(key); }
            finally { _localInputDepth--; }
        }

        internal static bool IsKeyReleased(IInputContext input, InputKey key)
        {
            _localInputDepth++;
            try { return input.IsKeyReleased(key); }
            finally { _localInputDepth--; }
        }

        internal static void ReadKeyboardCamera(IInputContext input, ref MapCameraView.InputInformation cameraInput)
        {
            _localInputDepth++;
            try
            {
                if (input.IsAltDown() || input.IsControlDown() || input.IsShiftDown())
                    return;

                cameraInput.RX += (input.IsKeyDown(InputKey.D) ? 1f : 0f) - (input.IsKeyDown(InputKey.A) ? 1f : 0f);
                cameraInput.RY += (input.IsKeyDown(InputKey.W) ? 1f : 0f) - (input.IsKeyDown(InputKey.S) ? 1f : 0f);
                cameraInput.RotateLeftKeyDown |= input.IsKeyDown(InputKey.Q);
                cameraInput.RotateRightKeyDown |= input.IsKeyDown(InputKey.E);
            }
            finally { _localInputDepth--; }
        }

        internal static bool IsControlOnlyDown(IInputContext input)
        {
            _localInputDepth++;
            try { return input.IsControlDown() && !input.IsAltDown() && !input.IsShiftDown(); }
            finally { _localInputDepth--; }
        }

        internal static int ConsumeSelectionScroll(IInputContext input, ref MapCameraView.InputInformation cameraInput)
        {
            var scroll = cameraInput.DeltaMouseScroll;
            if (scroll == 0f || !IsControlOnlyDown(input))
                return 0;

            cameraInput.DeltaMouseScroll = 0f;
            cameraInput.MapZoomIn = 0f;
            cameraInput.MapZoomOut = 0f;
            return scroll > 0f ? 1 : -1;
        }

        internal static PlacementMouseGesture ReadMouseGesture(IInputContext input, bool rightMouseDown)
        {
            if (!rightMouseDown)
                return PlacementMouseGesture.None;

            _localInputDepth++;
            try { return PlacementMouseControls.GetGesture(input.IsAltDown(), input.IsControlDown(), input.IsShiftDown()); }
            finally { _localInputDepth--; }
        }

        internal static bool IsSharedKey(InputKey key) => key is
            InputKey.Enter or InputKey.NumpadEnter or InputKey.Escape or
            InputKey.LeftMouseButton or InputKey.RightMouseButton or InputKey.MiddleMouseButton or
            InputKey.X1MouseButton or InputKey.X2MouseButton or InputKey.MouseScrollUp or InputKey.MouseScrollDown;

        private static bool Blocks(InputKey key)
        {
            if (_localInputDepth != 0 || IsSharedKey(key))
                return false;

            var behaviour = PlayerSettlementBehaviour.Instance;
            return IsNaming || (behaviour?.IsPlacing == true &&
                Game.Current?.GameStateManager?.ActiveState is MapState &&
                ScreenManager.TopScreen is MapScreen);
        }

        [HarmonyPatch(typeof(TextQueryPopUpVM), nameof(TextQueryPopUpVM.SetData))]
        private static class NameShown
        {
            private static void Postfix(TextQueryPopUpVM __instance, TextInquiryData data)
            {
                if (NameInquiries.TryGetValue(data, out _))
                    _namePopup = __instance;
                else if (_namePopup == __instance)
                    ClearNameInquiry();
            }
        }

        [HarmonyPatch(typeof(TextQueryPopUpVM), nameof(TextQueryPopUpVM.OnClearData))]
        private static class NameClosed
        {
            private static void Prefix(TextQueryPopUpVM __instance)
            {
                if (_namePopup == __instance)
                    ClearNameInquiry();
            }
        }

        [HarmonyPatch(typeof(EditableTextWidget), nameof(EditableTextWidget.HandleInput))]
        private static class NameEditor
        {
            private static void Prefix(EditableTextWidget __instance, out bool __state)
            {
                __state = IsNaming && __instance.IsFocused && __instance.Id == "TextInputWidget";
                if (__state)
                    _localInputDepth++;
            }

            private static void Finalizer(bool __state)
            {
                if (__state)
                    _localInputDepth--;
            }
        }

        [HarmonyPatch]
        private static class KeyboardQueries
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (var name in new[] { nameof(Input.IsKeyDown), nameof(Input.IsKeyDownImmediate),
                                            nameof(Input.IsKeyPressed), nameof(Input.IsKeyReleased) })
                {
                    yield return AccessTools.DeclaredMethod(typeof(Input), name);
                    yield return AccessTools.DeclaredMethod(typeof(EngineInputManager), "TaleWorlds.InputSystem.IInputManager." + name);
                }
            }

            [HarmonyPriority(Priority.First)]
            private static bool Prefix(InputKey __0, ref bool __result)
            {
                if (!Blocks(__0))
                    return true;

                __result = false;
                return false;
            }
        }

        [HarmonyPatch]
        private static class KeyStateQueries
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKeyState));
                yield return AccessTools.DeclaredMethod(typeof(EngineInputManager), "TaleWorlds.InputSystem.IInputManager.GetKeyState");
            }

            [HarmonyPriority(Priority.First)]
            private static bool Prefix(InputKey __0, ref Vec2 __result)
            {
                if (!Blocks(__0))
                    return true;

                __result = Vec2.Zero;
                return false;
            }
        }
    }
}

