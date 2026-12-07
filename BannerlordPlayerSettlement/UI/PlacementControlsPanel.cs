using System;
using System.Linq;

using BannerlordPlayerSettlement.Behaviours;
using BannerlordPlayerSettlement.Extensions;
using BannerlordPlayerSettlement.Utils;

using HarmonyLib;

using SandBox.View.Map;

using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace BannerlordPlayerSettlement.UI
{
    [HarmonyPatch(typeof(MapScreen))]
    internal static class PlacementControlsPanel
    {
        private const string MovieName = "PlayerSettlementControls";
        private const string LegacyPanelType = "MasterCompat.Patches.PlayerSettlementControlsPanel";

        private enum Mode { None, Settlement, DeepEdit, Gate, Port }

        private static MapScreen? _screen;
        private static GauntletLayer? _layer;
        private static GauntletMovieIdentifier? _movie;
        private static PlacementControlsVM? _viewModel;
        private static Mode _mode;
        private static bool _collapsed;
        private static bool _failed;
        private static float _refreshIn;

        internal static bool HandleHint(bool forceShow)
        {
            if (_screen == null || _failed)
                return false;

            if (forceShow)
            {
                _collapsed = !_collapsed;
                _refreshIn = 0;
            }

            return true;
        }

        internal static void ReplaceLegacyPanel(Harmony harmony)
        {
            var mapTick = AccessTools.DeclaredMethod(typeof(MapScreen), "OnFrameTick");
            var legacyPanel = Harmony.GetPatchInfo(mapTick)?.Postfixes
                .Select(patch => patch.PatchMethod.DeclaringType)
                .FirstOrDefault(type => type?.FullName == LegacyPanelType);
            if (legacyPanel == null)
                return;

            // Retire only the older panel's hooks. Other mods may also patch these methods.
            var targets = Harmony.GetAllPatchedMethods()
                .Where(method => method.DeclaringType == typeof(MapScreen) ||
                                 method.DeclaringType == typeof(PlayerSettlementBehaviour))
                .ToArray();
            foreach (var target in targets)
            {
                var patches = Harmony.GetPatchInfo(target);
                if (patches == null)
                    continue;

                foreach (var patch in patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Transpilers))
                {
                    if (patch.PatchMethod.DeclaringType == legacyPanel)
                        harmony.Unpatch(target, patch.PatchMethod);
                }
            }
        }

        internal static string FormatKey(InputKey key) => key switch
        {
            InputKey.LeftMouseButton => new TextObject("{=player_settlement_panel_lmb}LMB").ToString(),
            InputKey.RightMouseButton => new TextObject("{=player_settlement_panel_rmb}RMB").ToString(),
            InputKey.MiddleMouseButton => new TextObject("{=player_settlement_panel_mmb}MMB").ToString(),
            InputKey.LeftShift => "LShift",
            InputKey.RightShift => "RShift",
            InputKey.LeftControl => "LCtrl",
            InputKey.RightControl => "RCtrl",
            InputKey.LeftAlt => "LAlt",
            InputKey.RightAlt => "RAlt",
            InputKey.Escape => "Esc",
            _ => key.ToString()
        };

        [HarmonyPostfix]
        [HarmonyPatch("OnFrameTick")]
        private static void FrameTick(MapScreen __instance, float dt)
        {
            try
            {
                if (_screen != __instance)
                {
                    Release();
                    _screen = __instance;
                    _failed = false;
                }

                if (_failed)
                    return;

                var behaviour = PlayerSettlementBehaviour.Instance;
                var settings = Main.Settings;
                var mode = settings?.Enabled == true && Main.Submodule?.HelpKey != null
                    ? GetMode(behaviour)
                    : Mode.None;

                if (mode == Mode.None)
                {
                    _viewModel?.Hide();
                    _mode = Mode.None;
                    return;
                }

                if (_mode == Mode.None)
                    _collapsed = settings!.DisableAutoHints;

                _refreshIn -= dt;
                if (mode == _mode && _refreshIn > 0)
                    return;

                _mode = mode;
                _refreshIn = 1f;
                EnsureLayer(__instance);
                var (title, help) = GetContent(mode);
                var helpKey = FormatKey(Main.Submodule!.HelpKey.GetInputKey());
                _viewModel!.Set(title, help, helpKey, !_collapsed);
            }
            catch (Exception exception)
            {
                _failed = true;
                LogManager.Log.ToFile($"Placement controls panel: {exception.GetBaseException()}");
                RemoveLayer();
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch("OnFinalize")]
        private static void FinalizeScreen(MapScreen __instance)
        {
            if (_screen == __instance)
                Release();
        }

        private static Mode GetMode(PlayerSettlementBehaviour? behaviour)
        {
            if (behaviour == null)
                return Mode.None;
            if (behaviour.IsPlacingPort)
                return Mode.Port;
            if (behaviour.IsPlacingGate)
                return Mode.Gate;
            if (behaviour.IsDeepEdit)
                return Mode.DeepEdit;
            return behaviour.IsPlacingSettlement ? Mode.Settlement : Mode.None;
        }

        private static (TextObject Title, TextObject Help) GetContent(Mode mode) => mode switch
        {
            Mode.Port => (new TextObject("{=player_settlement_panel_port}Port Position"), PlayerSettlementBehaviour.GetPortPosHelp(compact: true)),
            Mode.Gate => (new TextObject("{=player_settlement_panel_gate}Gate Position"), PlayerSettlementBehaviour.GetGatePosHelp(compact: true)),
            Mode.DeepEdit => (new TextObject("{=player_settlement_panel_deep}Deep Edit"), PlayerSettlementBehaviour.GetDeepEditHelp(compact: true)),
            _ => (new TextObject("{=player_settlement_panel_place}Settlement Placement"), PlayerSettlementBehaviour.GetSettlementPlacementHelp(compact: true))
        };

        private static void EnsureLayer(MapScreen screen)
        {
            if (_layer != null)
                return;

            _viewModel = new PlacementControlsVM();
            _layer = new GauntletLayer(MovieName, 2);
            _movie = _layer.LoadMovie(MovieName, _viewModel);
            if (_movie?.Movie?.IsLoaded != true)
                throw new InvalidOperationException($"Could not load {MovieName}.");
            screen.AddLayer(_layer);
        }

        private static void Release()
        {
            RemoveLayer();
            _screen = null;
            _mode = Mode.None;
        }

        private static void RemoveLayer()
        {
            var layer = _layer;
            var movie = _movie;
            _viewModel = null;
            _layer = null;
            _movie = null;
            if (layer == null)
                return;

            try
            {
                if (movie?.Movie != null)
                    layer.ReleaseMovie(movie);
                if (_screen?.HasLayer(layer) == true)
                    _screen.RemoveLayer(layer);
            }
            catch (Exception exception)
            {
                LogManager.Log.ToFile($"Removing placement controls panel: {exception.GetBaseException()}");
            }
        }
    }

    public sealed class PlacementControlsVM : ViewModel
    {
        private bool _visible, _expanded;
        private string _title = "", _text = "", _mouseControls = "", _footer = "";

        [DataSourceProperty] public bool IsVisible => _visible;
        [DataSourceProperty] public bool IsExpanded => _expanded;
        [DataSourceProperty] public string Title => _title;
        [DataSourceProperty] public string Text => _text;
        [DataSourceProperty] public string MouseControls => _mouseControls;
        [DataSourceProperty] public string Footer => _footer;

        internal void Hide() => SetBool(ref _visible, false, nameof(IsVisible));

        internal void Set(TextObject title, TextObject text, string helpKey, bool expanded)
        {
            var footer = expanded
                ? new TextObject("{=player_settlement_panel_fold}{KEY} to fold")
                : new TextObject("{=player_settlement_panel_show}{KEY} to show controls");
            footer.SetTextVariable("KEY", helpKey);

            SetText(ref _title, title.ToString(), nameof(Title));
            var body = text.ToString().Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\r\n", "\n").Trim();
            var sections = body.Split(new[] { "\n\n" }, 2, StringSplitOptions.None);
            SetText(ref _text, sections[0], nameof(Text));
            SetText(ref _mouseControls, sections.Length == 2 ? sections[1] : "", nameof(MouseControls));
            SetText(ref _footer, footer.ToString(), nameof(Footer));
            SetBool(ref _expanded, expanded, nameof(IsExpanded));
            SetBool(ref _visible, true, nameof(IsVisible));
        }

        private void SetBool(ref bool field, bool value, string name)
        {
            if (field == value)
                return;
            field = value;
            OnPropertyChangedWithValue(value, name);
        }

        private void SetText(ref string field, string value, string name)
        {
            if (field == value)
                return;
            field = value;
            OnPropertyChangedWithValue(value, name);
        }
    }
}
