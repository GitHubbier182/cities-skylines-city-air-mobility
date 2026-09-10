using System;
using System.Collections.Generic;
using ColossalFramework.UI;
using UnityEngine;

namespace CityAirMobility
{
    internal sealed class CityAirMobilityVehicleRulesPanel : UIPanel
    {
        private const string PanelName =
            "CityAirMobilityVehicleRulesPanel";
        private const float PreferredWidth = 920f;
        private const float PreferredHeight = 720f;
        private const float MinimumWidth = 780f;
        private const float MinimumHeight = 620f;
        private const float HeaderHeight = 42f;
        private const float RowHeight = 50f;
        private const float CheckBoxSize = 28f;
        private const float CheckSpriteSize = 22f;

        private static readonly Color32 PanelTint =
            new Color32(34, 40, 48, 248);
        private static readonly Color32 HeaderTint =
            new Color32(28, 34, 42, 255);
        private static readonly Color32 BodyTint =
            new Color32(42, 48, 56, 245);
        private static readonly Color32 RowTint =
            new Color32(52, 59, 68, 222);
        private static readonly Color32 AltRowTint =
            new Color32(46, 53, 62, 222);
        private static readonly Color32 ColumnTint =
            new Color32(76, 90, 104, 52);
        private static readonly Color32 AlternateColumnTint =
            new Color32(24, 30, 38, 36);
        private static readonly Color32 TextTint =
            new Color32(232, 238, 244, 255);
        private static readonly Color32 MutedTextTint =
            new Color32(180, 190, 200, 255);
        private static readonly Color32 AccentTint =
            new Color32(114, 190, 255, 255);

        private static CityAirMobilityVehicleRulesPanel Instance;

        private readonly List<RowBinding> _rows =
            new List<RowBinding>();
        private List<CityAirMobilityVehicleEntry> _entries =
            new List<CityAirMobilityVehicleEntry>();
        private UIPanel _titleBar;
        private UIButton _minimizeButton;
        private UIScrollablePanel _scrollPanel;
        private UITextField _searchField;
        private UILabel _summaryLabel;
        private UILabel _statusLabel;
        private bool _started;
        private bool _showWhenStarted;
        private bool _showModalWhenStarted;
        private bool _minimized;
        private bool _dragging;
        private bool _modalPushed;
        private UIComponent _suspendedModal;
        private Vector2 _dragStartMouse;
        private Vector3 _dragStartPosition;
        private float _expandedHeight;
        private string _filter = string.Empty;

        private sealed class RowBinding
        {
            public CityAirMobilityVehicleEntry Entry;
            public CityAirMobilityVehicleRule Rule;
            public UICheckBox Flight;
            public UICheckBox Pods;
        }

        public static void ShowPanel()
        {
            ShowPanel(false);
        }

        public static void ShowPanelFromOptions()
        {
            ShowPanel(true);
        }

        private static void ShowPanel(bool takeModalInput)
        {
            UIView view = UIView.GetAView();
            if (view == null)
                return;

            if (Instance == null)
            {
                Instance = view.AddUIComponent(
                    typeof(CityAirMobilityVehicleRulesPanel))
                    as CityAirMobilityVehicleRulesPanel;
            }
            if (Instance == null)
                return;

            if (!Instance._started)
            {
                Instance._showWhenStarted = true;
                Instance._showModalWhenStarted = takeModalInput;
                return;
            }

            Instance.ReloadCatalog();
            Instance.SetMinimized(false);
            Instance.Show();
            Instance.BringToFront();
            Instance.Focus();
            if (takeModalInput)
                Instance.PushOwnModal();
        }

        public static void DestroyInstance()
        {
            if (Instance == null)
                return;
            UnityEngine.Object.Destroy(Instance.gameObject);
            Instance = null;
        }

        public override void Start()
        {
            base.Start();
            Instance = this;
            name = PanelName;
            backgroundSprite = "MenuPanel2";
            color = PanelTint;
            canFocus = true;
            isInteractive = true;
            ApplyResponsiveSize();
            _expandedHeight = height;
            BuildPanel();
            ReloadCatalog();
            CenterInView();
            _started = true;

            if (_showWhenStarted)
            {
                _showWhenStarted = false;
                Show();
                BringToFront();
                Focus();
                if (_showModalWhenStarted)
                    PushOwnModal();
                _showModalWhenStarted = false;
            }
            else
            {
                Hide();
            }
        }

        public override void OnDestroy()
        {
            PopOwnModal();
            if (Instance == this)
                Instance = null;
            base.OnDestroy();
        }

        private void BuildPanel()
        {
            _titleBar = AddUIComponent<UIPanel>();
            _titleBar.width = width;
            _titleBar.height = HeaderHeight;
            _titleBar.relativePosition = Vector3.zero;
            _titleBar.backgroundSprite = "MenuPanel";
            _titleBar.color = HeaderTint;
            _titleBar.isInteractive = true;
            RegisterDragSurface(_titleBar);

            UILabel title = AddLabel(
                _titleBar,
                "City Air Mobility 1.2.5 — Vehicle flight manager",
                14f,
                11f,
                _titleBar.width - 106f,
                24f,
                0.9f,
                TextTint,
                false);
            title.isInteractive = true;
            RegisterDragSurface(title);

            _minimizeButton = AddButton(
                _titleBar,
                "-",
                _titleBar.width - 72f,
                7f,
                28f,
                28f,
                OnMinimize);
            _minimizeButton.tooltip = "Minimize";
            UIButton close = AddButton(
                _titleBar,
                "x",
                _titleBar.width - 38f,
                7f,
                28f,
                28f,
                OnClose);
            close.tooltip = "Close";

            const float margin = 16f;
            float contentTop = HeaderHeight + 18f;
            _summaryLabel = AddLabel(
                this,
                string.Empty,
                margin,
                contentTop,
                width - margin * 2f,
                26f,
                0.68f,
                MutedTextTint,
                false);
            AddLabel(
                this,
                "Selections auto-save and apply immediately; ground-only affects future take-offs, never an active flight.",
                margin,
                contentTop + 28f,
                width - margin * 2f,
                24f,
                0.68f,
                AccentTint,
                false);

            float searchTop = contentTop + 58f;
            AddLabel(
                this,
                "Vehicle",
                margin,
                searchTop + 9f,
                58f,
                24f,
                0.72f,
                MutedTextTint,
                false);
            _searchField = AddTextField(
                this,
                margin + 66f,
                searchTop,
                330f,
                32f);
            _searchField.tooltip =
                "Search by vehicle name, prefab name or Workshop id.";
            AddButton(
                this,
                "Search",
                margin + 408f,
                searchTop,
                78f,
                32f,
                OnSearch);
            AddButton(
                this,
                "Clear",
                margin + 496f,
                searchTop,
                78f,
                32f,
                OnClearSearch);

            float tableTop = searchTop + 48f;
            AddTableHeader(margin, tableTop);
            UIPanel body = AddUIComponent<UIPanel>();
            body.width = width - margin * 2f;
            body.height = height - tableTop - 92f;
            body.relativePosition = new Vector3(margin, tableTop + 42f);
            body.backgroundSprite = "GenericPanel";
            body.color = BodyTint;

            _scrollPanel = body.AddUIComponent<UIScrollablePanel>();
            _scrollPanel.width = body.width - 30f;
            _scrollPanel.height = body.height - 14f;
            _scrollPanel.relativePosition = new Vector3(8f, 7f);
            _scrollPanel.clipChildren = true;
            _scrollPanel.autoLayout = false;
            _scrollPanel.canFocus = true;
            _scrollPanel.scrollWheelAmount = 48;
            _scrollPanel.scrollWheelDirection = UIOrientation.Vertical;

            UIScrollbar scrollbar = AddVerticalScrollbar(
                body,
                body.width - 22f,
                7f,
                _scrollPanel.height,
                14f);
            _scrollPanel.verticalScrollbar = scrollbar;

            _statusLabel = AddLabel(
                this,
                string.Empty,
                margin,
                height - 31f,
                width - margin * 2f,
                24f,
                0.68f,
                MutedTextTint,
                false);
        }

        private void AddTableHeader(float x, float y)
        {
            UIPanel row = AddUIComponent<UIPanel>();
            row.width = width - 48f;
            row.height = 36f;
            row.relativePosition = new Vector3(x + 8f, y + 3f);
            row.backgroundSprite = "GenericPanel";
            row.color = new Color32(48, 56, 66, 210);

            float previewX;
            float flightX;
            float podsX;
            ResolveColumns(row.width, out previewX, out flightX, out podsX);
            AddColumnBand(row, flightX - 15f, 72f, true);
            AddColumnBand(row, podsX - 15f, 72f, false);
            AddLabel(
                row,
                "Vehicle model",
                10f,
                8f,
                previewX - 24f,
                24f,
                0.78f,
                TextTint,
                false);
            UILabel preview = AddLabel(
                row,
                "Preview",
                previewX,
                8f,
                72f,
                24f,
                0.72f,
                MutedTextTint,
                false);
            preview.textAlignment = UIHorizontalAlignment.Center;
            UILabel fly = AddLabel(
                row,
                "Fly",
                flightX - 15f,
                8f,
                72f,
                24f,
                0.74f,
                TextTint,
                false);
            fly.textAlignment = UIHorizontalAlignment.Center;
            fly.tooltip = "Allow this exact vehicle model to begin new flights.";
            UILabel pods = AddLabel(
                row,
                "Pods",
                podsX - 15f,
                8f,
                72f,
                24f,
                0.74f,
                TextTint,
                false);
            pods.textAlignment = UIHorizontalAlignment.Center;
            pods.tooltip =
                "Show CAM lifting pods on this exact vehicle model while flying.";
        }

        private void ReloadCatalog()
        {
            CityAirMobilityVehicleRules.RebuildCatalog();
            _entries = new List<CityAirMobilityVehicleEntry>(
                CityAirMobilityVehicleRules.GetEntries());
            RebuildRows();
            UpdateSummary();
            SetStatus(
                _entries.Count == 0
                    ? "No eligible passenger-car, ambulance, police-car or hearse prefabs are loaded; load a city and reopen this manager."
                    : "Loaded " + _entries.Count
                      + " eligible vehicle models.");
        }

        private void RebuildRows()
        {
            ClearRows();
            float y = 0f;
            int visible = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                CityAirMobilityVehicleEntry entry = _entries[i];
                if (entry == null || !MatchesFilter(entry))
                    continue;
                AddVehicleRow(entry, y, visible);
                y += RowHeight;
                visible++;
            }

            if (visible == 0)
            {
                AddLabel(
                    _scrollPanel,
                    _entries.Count == 0
                        ? "No eligible vehicle models are loaded."
                        : "No vehicle models match this search.",
                    10f,
                    12f,
                    _scrollPanel.width - 20f,
                    56f,
                    0.76f,
                    MutedTextTint,
                    true);
                y = 68f;
            }

            UIPanel spacer = _scrollPanel.AddUIComponent<UIPanel>();
            spacer.width = 1f;
            spacer.height = 1f;
            spacer.relativePosition = new Vector3(0f, y + 8f);
        }

        private void AddVehicleRow(
            CityAirMobilityVehicleEntry entry,
            float y,
            int visibleIndex)
        {
            UIPanel row = _scrollPanel.AddUIComponent<UIPanel>();
            row.width = _scrollPanel.width - 8f;
            row.height = RowHeight - 2f;
            row.relativePosition = new Vector3(0f, y);
            row.backgroundSprite = "GenericPanel";
            row.color = visibleIndex % 2 == 0 ? RowTint : AltRowTint;
            row.tooltip = BuildTooltip(entry);

            float previewX;
            float flightX;
            float podsX;
            ResolveColumns(row.width, out previewX, out flightX, out podsX);
            AddColumnBand(row, flightX - 15f, 72f, true);
            AddColumnBand(row, podsX - 15f, 72f, false);
            UILabel name = AddLabel(
                row,
                entry.DisplayName,
                10f,
                10f,
                previewX - 24f,
                24f,
                0.78f,
                TextTint,
                false);
            name.tooltip = row.tooltip;
            AddThumbnail(row, entry, previewX + 12f, 8f, 48f, 30f);

            RowBinding binding = new RowBinding
            {
                Entry = entry,
                Rule = CityAirMobilityVehicleRules.GetRule(entry.Info)
            };
            binding.Flight = AddCheckBox(
                row,
                binding.Rule.AllowFlight,
                flightX + 7f,
                10f,
                "Allow future flights for " + entry.DisplayName + ".",
                delegate(bool value)
                {
                    binding.Rule.AllowFlight = value;
                    Persist(binding);
                });
            binding.Pods = AddCheckBox(
                row,
                binding.Rule.ShowLiftPods,
                podsX + 7f,
                10f,
                "Show CAM lifting pods on " + entry.DisplayName + ".",
                delegate(bool value)
                {
                    binding.Rule.ShowLiftPods = value;
                    Persist(binding);
                });
            _rows.Add(binding);
        }

        private void Persist(RowBinding binding)
        {
            if (binding == null || binding.Entry == null)
                return;
            CityAirMobilityVehicleRules.SetRule(
                binding.Entry,
                binding.Rule.AllowFlight,
                binding.Rule.ShowLiftPods);
            UpdateSummary();
            string mode = binding.Rule.AllowFlight
                ? (binding.Rule.ShowLiftPods
                    ? "fly with CAM pods"
                    : "fly without CAM pods")
                : "ground only";
            SetStatus(binding.Entry.DisplayName + ": " + mode + ".");
        }

        private void UpdateSummary()
        {
            if (_summaryLabel == null)
                return;
            _summaryLabel.text =
                "Eligible models " + _entries.Count
                + " | Ground only "
                + CityAirMobilityVehicleRules.CountGroundOnly()
                + " | Pods hidden "
                + CityAirMobilityVehicleRules.CountPodsHidden()
                + " | Defaults: fly with pods";
        }

        private bool MatchesFilter(CityAirMobilityVehicleEntry entry)
        {
            if (string.IsNullOrEmpty(_filter))
                return true;
            return Contains(entry.DisplayName, _filter)
                   || Contains(entry.PrefabName, _filter)
                   || Contains(entry.AssetId, _filter);
        }

        private static bool Contains(string value, string filter)
        {
            return !string.IsNullOrEmpty(value)
                   && value.IndexOf(
                       filter,
                       StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void ResolveColumns(
            float rowWidth,
            out float previewX,
            out float flightX,
            out float podsX)
        {
            previewX = rowWidth - 270f;
            flightX = rowWidth - 170f;
            podsX = rowWidth - 88f;
        }

        private void AddColumnBand(
            UIComponent parent,
            float x,
            float bandWidth,
            bool alternate)
        {
            UIPanel band = parent.AddUIComponent<UIPanel>();
            band.width = bandWidth;
            band.height = parent.height;
            band.relativePosition = new Vector3(x, 0f);
            band.backgroundSprite = "GenericPanel";
            band.color = alternate ? ColumnTint : AlternateColumnTint;
            band.isInteractive = false;
        }

        private void AddThumbnail(
            UIPanel row,
            CityAirMobilityVehicleEntry entry,
            float x,
            float y,
            float maxWidth,
            float maxHeight)
        {
            UISprite sprite = row.AddUIComponent<UISprite>();
            sprite.color = new Color32(255, 255, 255, 255);
            VehicleInfo info = entry == null ? null : entry.Info;
            if (TrySetSprite(
                    sprite,
                    info,
                    info == null ? null : info.m_Thumbnail,
                    maxWidth,
                    maxHeight)
                || TrySetSprite(
                    sprite,
                    info,
                    info == null ? null : info.m_InfoTooltipThumbnail,
                    maxWidth,
                    maxHeight))
            {
                sprite.relativePosition = new Vector3(
                    x + (maxWidth - sprite.width) * 0.5f,
                    y + (maxHeight - sprite.height) * 0.5f);
                sprite.tooltip = BuildTooltip(entry);
                return;
            }
            sprite.Hide();
            UILabel unavailable = AddLabel(
                row,
                "—",
                x,
                y + 4f,
                maxWidth,
                maxHeight,
                0.72f,
                MutedTextTint,
                false);
            unavailable.textAlignment = UIHorizontalAlignment.Center;
            unavailable.tooltip = BuildTooltip(entry);
        }

        private static bool TrySetSprite(
            UISprite sprite,
            VehicleInfo info,
            string spriteName,
            float maxWidth,
            float maxHeight)
        {
            if (sprite == null
                || info == null
                || info.m_Atlas == null
                || string.IsNullOrEmpty(spriteName))
            {
                return false;
            }

            try
            {
                UITextureAtlas.SpriteInfo spriteInfo =
                    info.m_Atlas[spriteName];
                if (spriteInfo == null)
                    return false;
                sprite.atlas = info.m_Atlas;
                sprite.spriteName = spriteName;
                float aspect = spriteInfo.region.height > 0.001f
                    ? spriteInfo.region.width / spriteInfo.region.height
                    : 2f;
                float fittedWidth = maxWidth;
                float fittedHeight = fittedWidth / Mathf.Max(0.001f, aspect);
                if (fittedHeight > maxHeight)
                {
                    fittedHeight = maxHeight;
                    fittedWidth = fittedHeight * aspect;
                }
                sprite.width = fittedWidth;
                sprite.height = fittedHeight;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string BuildTooltip(
            CityAirMobilityVehicleEntry entry)
        {
            if (entry == null)
                return string.Empty;
            string vehicleType = entry.IsAmbulance
                ? "Ambulance"
                : entry.IsHearse
                    ? "Hearse"
                    : entry.IsPrisonerTransport
                        ? "Prisoner transport"
                        : entry.IsPoliceCar ? "Police car" : "Passenger car";
            string text = vehicleType
                          + "\nPrefab: " + entry.PrefabName;
            if (!string.IsNullOrEmpty(entry.AssetId))
                text += "\nWorkshop id: " + entry.AssetId;
            return text;
        }

        private void ClearRows()
        {
            _rows.Clear();
            if (_scrollPanel == null)
                return;
            UIComponent[] children =
                new UIComponent[_scrollPanel.components.Count];
            for (int i = 0; i < children.Length; i++)
                children[i] = _scrollPanel.components[i];
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] != null)
                    UnityEngine.Object.Destroy(children[i].gameObject);
            }
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null)
                _statusLabel.text = text ?? string.Empty;
        }

        private void ApplyResponsiveSize()
        {
            UIView view = UIView.GetAView();
            if (view == null)
            {
                width = PreferredWidth;
                height = PreferredHeight;
                return;
            }
            width = Mathf.Clamp(
                PreferredWidth,
                MinimumWidth,
                Mathf.Max(MinimumWidth, view.fixedWidth - 56f));
            height = Mathf.Clamp(
                PreferredHeight,
                MinimumHeight,
                Mathf.Max(MinimumHeight, view.fixedHeight - 72f));
        }

        private void CenterInView()
        {
            UIView view = UIView.GetAView();
            if (view == null)
                return;
            relativePosition = new Vector3(
                Mathf.Max(8f, (view.fixedWidth - width) * 0.5f),
                Mathf.Max(8f, (view.fixedHeight - height) * 0.5f));
        }

        private void ClampToView()
        {
            UIView view = UIView.GetAView();
            if (view == null)
                return;
            relativePosition = new Vector3(
                Mathf.Clamp(
                    relativePosition.x,
                    8f,
                    Mathf.Max(8f, view.fixedWidth - width - 8f)),
                Mathf.Clamp(
                    relativePosition.y,
                    8f,
                    Mathf.Max(8f, view.fixedHeight - height - 8f)),
                relativePosition.z);
        }

        private void SetMinimized(bool minimized)
        {
            _minimized = minimized;
            height = minimized ? HeaderHeight : _expandedHeight;
            for (int i = 0; i < components.Count; i++)
            {
                UIComponent child = components[i];
                if (child != null && child != _titleBar)
                    child.isVisible = !minimized;
            }
            if (_minimizeButton != null)
            {
                _minimizeButton.text = minimized ? "+" : "-";
                _minimizeButton.tooltip = minimized ? "Restore" : "Minimize";
            }
            ClampToView();
        }

        private void RegisterDragSurface(UIComponent component)
        {
            component.eventMouseDown += OnDragMouseDown;
            component.eventMouseMove += OnDragMouseMove;
            component.eventMouseUp += OnDragMouseUp;
        }

        private void OnDragMouseDown(
            UIComponent component,
            UIMouseEventParameter parameter)
        {
            _dragging = true;
            _dragStartMouse = parameter.position;
            _dragStartPosition = relativePosition;
            BringToFront();
        }

        private void OnDragMouseMove(
            UIComponent component,
            UIMouseEventParameter parameter)
        {
            if (!_dragging)
                return;
            Vector2 delta = parameter.position - _dragStartMouse;
            relativePosition = new Vector3(
                _dragStartPosition.x + delta.x,
                _dragStartPosition.y - delta.y,
                relativePosition.z);
            ClampToView();
        }

        private void OnDragMouseUp(
            UIComponent component,
            UIMouseEventParameter parameter)
        {
            _dragging = false;
            ClampToView();
        }

        private void OnClose(
            UIComponent component,
            UIMouseEventParameter parameter)
        {
            _dragging = false;
            Unfocus();
            Hide();
            PopOwnModal();
        }

        private void PushOwnModal()
        {
            try
            {
                if (UIView.HasModalInput()
                    && UIView.GetModalComponent() == this)
                {
                    _modalPushed = true;
                    return;
                }

                if (UIView.HasModalInput())
                {
                    _suspendedModal = UIView.GetModalComponent();
                    if (_suspendedModal != null)
                        _suspendedModal.Unfocus();
                    UIView.PopModal();
                }

                UIView.PushModal(this);
                _modalPushed = true;
            }
            catch (Exception exception)
            {
                _modalPushed = false;
                Debug.Log("[CityAirMobility] Vehicle manager could not take"
                          + " modal input from Options: "
                          + exception.Message);
                RestoreSuspendedModal();
            }
        }

        private void PopOwnModal()
        {
            if (!_modalPushed)
                return;

            try
            {
                if (UIView.HasModalInput()
                    && UIView.GetModalComponent() == this)
                {
                    UIView.PopModal();
                }
            }
            catch (Exception exception)
            {
                Debug.Log("[CityAirMobility] Vehicle manager could not release"
                          + " modal input: " + exception.Message);
            }
            _modalPushed = false;
            RestoreSuspendedModal();
        }

        private void RestoreSuspendedModal()
        {
            UIComponent suspended = _suspendedModal;
            _suspendedModal = null;
            if (suspended == null || !suspended.isVisible)
                return;

            try
            {
                if (!UIView.HasModalInput()
                    || UIView.GetModalComponent() != suspended)
                {
                    UIView.PushModal(suspended);
                }
                suspended.BringToFront();
                suspended.Focus();
            }
            catch (Exception exception)
            {
                Debug.Log("[CityAirMobility] Vehicle manager could not restore"
                          + " Options modal input: " + exception.Message);
            }
        }

        private void OnMinimize(
            UIComponent component,
            UIMouseEventParameter parameter)
        {
            SetMinimized(!_minimized);
        }

        private void OnSearch(
            UIComponent component,
            UIMouseEventParameter parameter)
        {
            _filter = _searchField == null
                ? string.Empty
                : (_searchField.text ?? string.Empty).Trim();
            RebuildRows();
            SetStatus(
                string.IsNullOrEmpty(_filter)
                    ? "Showing all vehicle models."
                    : "Search applied: " + _filter);
        }

        private void OnClearSearch(
            UIComponent component,
            UIMouseEventParameter parameter)
        {
            _filter = string.Empty;
            if (_searchField != null)
                _searchField.text = string.Empty;
            RebuildRows();
            SetStatus("Showing all vehicle models.");
        }

        private static UITextField AddTextField(
            UIComponent parent,
            float x,
            float y,
            float fieldWidth,
            float fieldHeight)
        {
            UITextField field = parent.AddUIComponent<UITextField>();
            field.width = fieldWidth;
            field.height = fieldHeight;
            field.relativePosition = new Vector3(x, y);
            field.textScale = 0.78f;
            field.textColor = TextTint;
            field.cursorWidth = 1;
            field.cursorBlinkTime = 0.45f;
            field.padding = new RectOffset(10, 10, 7, 4);
            field.normalBgSprite = "TextFieldPanel";
            field.hoveredBgSprite = "TextFieldPanelHovered";
            field.focusedBgSprite = "TextFieldPanelHovered";
            field.selectionSprite = "EmptySprite";
            field.builtinKeyNavigation = true;
            return field;
        }

        private static UILabel AddLabel(
            UIComponent parent,
            string text,
            float x,
            float y,
            float labelWidth,
            float labelHeight,
            float textScale,
            Color32 color,
            bool wordWrap)
        {
            UILabel label = parent.AddUIComponent<UILabel>();
            label.text = text;
            label.width = labelWidth;
            label.height = labelHeight;
            label.textScale = textScale;
            label.textColor = color;
            label.autoSize = false;
            label.autoHeight = false;
            label.wordWrap = wordWrap;
            label.relativePosition = new Vector3(x, y);
            return label;
        }

        private static UIButton AddButton(
            UIComponent parent,
            string text,
            float x,
            float y,
            float buttonWidth,
            float buttonHeight,
            MouseEventHandler onClick)
        {
            UIButton button = parent.AddUIComponent<UIButton>();
            button.text = text;
            button.textScale = 0.74f;
            button.textHorizontalAlignment = UIHorizontalAlignment.Center;
            button.textVerticalAlignment = UIVerticalAlignment.Middle;
            button.textPadding = new RectOffset(4, 4, 2, 2);
            button.width = buttonWidth;
            button.height = buttonHeight;
            button.relativePosition = new Vector3(x, y);
            button.normalBgSprite = "ButtonMenu";
            button.hoveredBgSprite = "ButtonMenuHovered";
            button.pressedBgSprite = "ButtonMenuPressed";
            button.disabledBgSprite = "ButtonMenuDisabled";
            if (onClick != null)
                button.eventClick += onClick;
            return button;
        }

        private static UICheckBox AddCheckBox(
            UIComponent parent,
            bool initial,
            float x,
            float y,
            string tooltip,
            Action<bool> onChanged)
        {
            UICheckBox checkbox = parent.AddUIComponent<UICheckBox>();
            checkbox.width = CheckBoxSize;
            checkbox.height = CheckBoxSize;
            checkbox.relativePosition = new Vector3(x, y);
            checkbox.tooltip = tooltip;

            UISprite uncheckedSprite =
                checkbox.AddUIComponent<UISprite>();
            uncheckedSprite.spriteName = "check-unchecked";
            uncheckedSprite.size =
                new Vector2(CheckSpriteSize, CheckSpriteSize);
            uncheckedSprite.relativePosition = new Vector3(
                (CheckBoxSize - CheckSpriteSize) * 0.5f,
                (CheckBoxSize - CheckSpriteSize) * 0.5f);
            UISprite checkedSprite =
                uncheckedSprite.AddUIComponent<UISprite>();
            checkedSprite.spriteName = "check-checked";
            checkedSprite.size = uncheckedSprite.size;
            checkedSprite.relativePosition = Vector3.zero;
            checkbox.checkedBoxObject = checkedSprite;
            checkbox.isChecked = initial;
            checkbox.eventCheckChanged += delegate(
                UIComponent component,
                bool value)
            {
                if (onChanged != null)
                    onChanged(value);
            };
            return checkbox;
        }

        private static UIScrollbar AddVerticalScrollbar(
            UIComponent parent,
            float x,
            float y,
            float scrollbarHeight,
            float scrollbarWidth)
        {
            UIScrollbar scrollbar =
                parent.AddUIComponent<UIScrollbar>();
            scrollbar.width = scrollbarWidth;
            scrollbar.height = scrollbarHeight;
            scrollbar.relativePosition = new Vector3(x, y);
            scrollbar.orientation = UIOrientation.Vertical;
            scrollbar.minValue = 0f;
            scrollbar.maxValue = 100f;
            scrollbar.value = 0f;
            scrollbar.stepSize = 1f;
            scrollbar.incrementAmount = 36f;
            scrollbar.scrollSize = 0.35f;
            scrollbar.autoHide = false;

            UISlicedSprite track =
                scrollbar.AddUIComponent<UISlicedSprite>();
            track.width = scrollbarWidth;
            track.height = scrollbarHeight;
            track.relativePosition = Vector3.zero;
            track.spriteName = "GenericPanel";
            track.color = new Color32(24, 28, 34, 255);
            UISlicedSprite thumb =
                track.AddUIComponent<UISlicedSprite>();
            thumb.width = scrollbarWidth;
            thumb.height = Mathf.Max(42f, scrollbarHeight * 0.32f);
            thumb.relativePosition = Vector3.zero;
            thumb.spriteName = "GenericPanel";
            thumb.color = AccentTint;
            scrollbar.trackObject = track;
            scrollbar.thumbObject = thumb;
            return scrollbar;
        }
    }
}
