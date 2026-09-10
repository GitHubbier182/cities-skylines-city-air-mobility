using System.Globalization;
using System.Collections.Generic;
using System.IO;
using ColossalFramework;
using ColossalFramework.UI;
using ICities;
using ScratchyBald.CitiesSkylines.UI;
using UnityEngine;

namespace CityAirMobility
{
    public sealed class CityAirMobilityMod : IUserMod
    {
        private static readonly string[] MinimumDistanceOptions =
        {
            "500 m",
            "1 km",
            "1.5 km",
            "2 km",
            "2.5 km",
            "3 km",
            "3.5 km",
            "4 km",
            "4.5 km",
            "5 km"
        };

        private static UITextField _maximumShareField;
        private static string _maximumShareDraft;
        private static UITextField _maximumCargoDronesField;
        private static string _maximumCargoDronesDraft;
        private static UIDropDown _minimumDistanceDropdown;
        private static UICheckBox _advancedDiagnosticsCheckbox;
        private static readonly List<BoundCheckbox> BoundCategoryCheckboxes =
            new List<BoundCheckbox>();
        private static bool _refreshingOptionsUi;
        private static readonly Color32 GridTextTint =
            new Color32(232, 238, 244, 255);
        private static readonly Color32 GridAccentTint =
            new Color32(114, 190, 255, 255);
        private static readonly Color32 GridRowTint =
            new Color32(48, 60, 72, 235);
        private static readonly Color32 GridAlternateRowTint =
            new Color32(42, 53, 64, 235);

        private sealed class CategoryOption
        {
            public string Label;
            public string Tooltip;
            public System.Func<bool> Getter;
            public System.Action<bool> Setter;
        }

        private sealed class BoundCheckbox
        {
            public UICheckBox Control;
            public System.Func<bool> Getter;
        }

        public string Name
        {
            get
            {
                return "City Air Mobility: Flying Cars & Delivery Drones";
            }
        }

        public string Description
        {
            get
            {
                return "Private cars, ambulances, police cars, hearses, optional prisoner transport and delivery drones use visible road-to-air journeys.";
            }
        }

        public void OnSettingsUI(UIHelperBase helper)
        {
            CityAirMobilitySettings.EnsureCurrentDefaults();
            ResetOptionsUiBindings();
            UIHelperBase group = helper.AddGroup(
                "City Air Mobility");
            UIHelper concrete = group as UIHelper;
            UIComponent root = concrete == null
                ? null
                : concrete.self as UIComponent;
            if (root == null)
            {
                if (!FlyingCarFlightRegistry.LevelActive)
                {
                    group.AddGroup("Load a city to change its CAM options.");
                    return;
                }
                AddGeneralOptions(group, 0f);
                AddCategoryFallback(group, BuildCategoryOptions());
                _advancedDiagnosticsCheckbox = group.AddCheckbox(
                    "Diagnostics — enable advanced logs",
                    CityAirMobilitySettings.AdvancedDiagnostics,
                    delegate(bool value)
                    {
                        if (!_refreshingOptionsUi)
                            CityAirMobilitySettings.AdvancedDiagnostics = value;
                    }) as UICheckBox;
                group.AddButton(
                    "Open vehicle flight manager",
                    CityAirMobilityVehicleRulesPanel.ShowPanelFromOptions);
                group.AddButton(
                    "View session flight stats",
                    ShowFlightSessionStats);
                FinishOptionsUiBinding();
                return;
            }

            UILabel unavailable = root.AddUIComponent<UILabel>();
            unavailable.text = "Load a city to change its CAM options.";
            unavailable.textScale = 0.9f;
            UIPanel controls = AddTwoColumnOptions(root, BuildCategoryOptions());
            CityAirMobilitySettingsUiSynchronizer synchronizer =
                root.gameObject.AddComponent<CityAirMobilitySettingsUiSynchronizer>();
            synchronizer.Initialize(controls, unavailable);
            FinishOptionsUiBinding();
        }

        private static void AddGeneralOptions(
            UIHelperBase group,
            float controlWidth)
        {
            _maximumShareDraft = CityAirMobilitySettings.MaximumFlyingSharePercent.ToString(
                CultureInfo.InvariantCulture);
            _maximumShareField = group.AddTextfield(
                "Maximum share of passenger cars allowed to fly (1-100%)",
                _maximumShareDraft,
                UpdateMaximumFlyingShare,
                ApplyMaximumFlyingShare) as UITextField;
            if (_maximumShareField != null)
            {
                _maximumShareField.numericalOnly = true;
                _maximumShareField.maxLength = 3;
                _maximumShareField.tooltip =
                    "Enter a whole number from 1 to 100. Existing flights are never terminated when this limit is reduced.";
            }
            ConfigureLabeledOption(_maximumShareField, controlWidth);
            UIButton applyShareButton = group.AddButton(
                "Apply flying-car percentage",
                delegate { ApplyMaximumFlyingShare(_maximumShareDraft); })
                as UIButton;
            ConfigureOptionButton(applyShareButton, controlWidth);

            _maximumCargoDronesDraft = CityAirMobilitySettings.MaximumCargoDrones.ToString(
                CultureInfo.InvariantCulture);
            _maximumCargoDronesField = group.AddTextfield(
                "Maximum concurrent cargo drones (1-1000)",
                _maximumCargoDronesDraft,
                UpdateMaximumCargoDrones,
                ApplyMaximumCargoDrones) as UITextField;
            if (_maximumCargoDronesField != null)
            {
                _maximumCargoDronesField.numericalOnly = true;
                _maximumCargoDronesField.maxLength = 4;
                _maximumCargoDronesField.tooltip =
                    "Enter a whole number from 1 to 1000. Existing drones are never terminated when this limit is reduced.";
            }
            ConfigureLabeledOption(_maximumCargoDronesField, controlWidth);
            UIButton applyCargoButton = group.AddButton(
                "Apply cargo-drone limit",
                delegate { ApplyMaximumCargoDrones(_maximumCargoDronesDraft); })
                as UIButton;
            ConfigureOptionButton(applyCargoButton, controlWidth);

            _minimumDistanceDropdown = group.AddDropdown(
                "Minimum passenger-car trip distance",
                MinimumDistanceOptions,
                CityAirMobilitySettings.MinimumFlightDistanceIndex,
                delegate(int index)
                {
                    if (!_refreshingOptionsUi)
                    {
                        CityAirMobilitySettings.MinimumFlightDistanceIndex =
                            index;
                    }
                }) as UIDropDown;
            ConfigureLabeledOption(_minimumDistanceDropdown, controlWidth);
        }

        private static List<CategoryOption> BuildCategoryOptions()
        {
            List<CategoryOption> options = new List<CategoryOption>
            {
                new CategoryOption
                {
                    Label = "Passenger",
                    Tooltip = "Allow passenger cars to begin new flights.",
                    Getter = delegate { return CityAirMobilitySettings.Enabled; },
                    Setter = delegate(bool value) { CityAirMobilitySettings.Enabled = value; }
                },
                new CategoryOption
                {
                    Label = "Ambulance",
                    Tooltip = "Allow ambulances to begin new flights.",
                    Getter = delegate { return CityAirMobilitySettings.AllowAmbulances; },
                    Setter = delegate(bool value) { CityAirMobilitySettings.AllowAmbulances = value; }
                },
                new CategoryOption
                {
                    Label = "Police",
                    Tooltip = "Allow ordinary police cars to begin new flights.",
                    Getter = delegate { return CityAirMobilitySettings.AllowPoliceCars; },
                    Setter = delegate(bool value) { CityAirMobilitySettings.AllowPoliceCars = value; }
                },
                new CategoryOption
                {
                    Label = "Hearse",
                    Tooltip = "Allow hearses to begin new flights.",
                    Getter = delegate { return CityAirMobilitySettings.AllowHearses; },
                    Setter = delegate(bool value) { CityAirMobilitySettings.AllowHearses = value; }
                }
            };
            if (CityAirMobilityFeatures.AfterDarkAvailable)
            {
                options.Add(new CategoryOption
                {
                    Label = "Prisoner",
                    Tooltip = "Allow After Dark prisoner-transport vans to begin new flights.",
                    Getter = delegate { return CityAirMobilitySettings.AllowPrisonerTransport; },
                    Setter = delegate(bool value) { CityAirMobilitySettings.AllowPrisonerTransport = value; }
                });
            }
            options.Add(new CategoryOption
            {
                Label = "Cargo",
                Tooltip = "Allow dedicated cargo drones to begin new deliveries.",
                Getter = delegate { return CityAirMobilitySettings.AllowCargoDrones; },
                Setter = delegate(bool value) { CityAirMobilitySettings.AllowCargoDrones = value; }
            });
            return options;
        }

        private static void AddCategoryFallback(
            UIHelperBase group,
            List<CategoryOption> options)
        {
            for (int i = 0; i < options.Count; i++)
            {
                CategoryOption fallback = options[i];
                UICheckBox checkbox = group.AddCheckbox(
                    "Allow " + fallback.Label.ToLowerInvariant() + " flights",
                    fallback.Getter(),
                    delegate(bool value)
                    {
                        if (!_refreshingOptionsUi)
                            fallback.Setter(value);
                    }) as UICheckBox;
                BindCategoryCheckbox(checkbox, fallback);
            }
        }

        private static UIPanel AddTwoColumnOptions(
            UIComponent root,
            List<CategoryOption> options)
        {
            float layoutWidth = Mathf.Max(720f, root.width - 24f);
            float columnGap = 12f;
            float columnWidth = (layoutWidth - columnGap) * 0.5f;
            float flightControlsHeight = 138f + options.Count * 40f;
            const float diagnosticsGap = 12f;
            const float diagnosticsHeight = 88f;
            float layoutHeight = Mathf.Max(
                390f,
                flightControlsHeight + diagnosticsGap + diagnosticsHeight);

            UIPanel layout = root.AddUIComponent<UIPanel>();
            layout.name = "CityAirMobilityTwoColumnOptions";
            layout.width = layoutWidth;
            layout.height = layoutHeight;

            UIPanel left = AddOptionsColumn(
                layout,
                "Journey and fleet controls",
                0f,
                columnWidth,
                layoutHeight);
            UIPanel leftContent = left.AddUIComponent<UIPanel>();
            leftContent.width = columnWidth - 16f;
            leftContent.height = layoutHeight - 48f;
            leftContent.relativePosition = new Vector3(8f, 40f);
            leftContent.autoLayout = true;
            leftContent.autoLayoutDirection = LayoutDirection.Vertical;
            leftContent.autoLayoutPadding = new RectOffset(0, 0, 0, 4);
            AddGeneralOptions(new UIHelper(leftContent), leftContent.width);

            UIPanel right = AddOptionsColumn(
                layout,
                "Flight controls",
                columnWidth + columnGap,
                columnWidth,
                flightControlsHeight);
            AddVerticalCategoryGrid(right, options);
            AddDiagnosticsPanel(
                layout,
                columnWidth + columnGap,
                flightControlsHeight + diagnosticsGap,
                columnWidth,
                diagnosticsHeight);
            return layout;
        }

        private static UIPanel AddOptionsColumn(
            UIComponent parent,
            string headingText,
            float x,
            float width,
            float height)
        {
            UIPanel panel = parent.AddUIComponent<UIPanel>();
            panel.width = width;
            panel.height = height;
            panel.relativePosition = new Vector3(x, 0f);
            panel.backgroundSprite = "GenericPanel";
            panel.color = new Color32(38, 48, 58, 225);

            UILabel heading = panel.AddUIComponent<UILabel>();
            heading.text = headingText;
            heading.textScale = 0.82f;
            heading.textColor = GridAccentTint;
            heading.relativePosition = new Vector3(10f, 9f);
            return panel;
        }

        private static void AddVerticalCategoryGrid(
            UIPanel panel,
            List<CategoryOption> options)
        {
            const float rowHeight = 38f;
            float rowWidth = panel.width - 16f;
            for (int i = 0; i < options.Count; i++)
            {
                CategoryOption option = options[i];
                UIPanel row = panel.AddUIComponent<UIPanel>();
                row.width = rowWidth;
                row.height = rowHeight;
                row.relativePosition = new Vector3(
                    8f,
                    40f + i * (rowHeight + 2f));
                row.backgroundSprite = "GenericPanel";
                row.color = i % 2 == 0
                    ? GridRowTint
                    : GridAlternateRowTint;
                row.tooltip = option.Tooltip;

                UILabel label = row.AddUIComponent<UILabel>();
                label.autoSize = false;
                label.width = rowWidth - 54f;
                label.height = rowHeight;
                label.text = option.Label;
                label.textScale = 0.76f;
                label.textColor = GridTextTint;
                label.verticalAlignment = UIVerticalAlignment.Middle;
                label.relativePosition = new Vector3(10f, 0f);
                label.tooltip = option.Tooltip;

                UICheckBox checkbox = row.AddUIComponent<UICheckBox>();
                checkbox.width = 24f;
                checkbox.height = 24f;
                checkbox.relativePosition = new Vector3(
                    rowWidth - 36f,
                    7f);
                checkbox.tooltip = option.Tooltip
                                   + " Active flights always complete their landing.";

                UISprite uncheckedSprite =
                    checkbox.AddUIComponent<UISprite>();
                uncheckedSprite.spriteName = "check-unchecked";
                uncheckedSprite.size = new Vector2(20f, 20f);
                uncheckedSprite.relativePosition = new Vector3(2f, 2f);

                UISprite checkedSprite =
                    uncheckedSprite.AddUIComponent<UISprite>();
                checkedSprite.spriteName = "check-checked";
                checkedSprite.size = uncheckedSprite.size;
                checkedSprite.relativePosition = Vector3.zero;

                checkbox.checkedBoxObject = checkedSprite;
                checkbox.isChecked = option.Getter();
                CategoryOption captured = option;
                checkbox.eventCheckChanged += delegate(
                    UIComponent component,
                    bool value)
                {
                    if (!_refreshingOptionsUi)
                        captured.Setter(value);
                };
                BindCategoryCheckbox(checkbox, captured);
            }

            AddVehicleManagerButton(panel, options.Count, rowWidth);
            AddFlightStatsButton(panel, options.Count, rowWidth);
        }

        private static void AddDiagnosticsPanel(
            UIComponent parent,
            float x,
            float y,
            float width,
            float height)
        {
            UIPanel panel = AddOptionsColumn(
                parent,
                "Diagnostics",
                x,
                width,
                height);
            panel.relativePosition = new Vector3(x, y);

            const string tooltip =
                "Write detailed per-flight, scheduler, lifecycle, persistence and rendering diagnostics to Unity logs. Leave off unless investigating a problem.";
            float rowWidth = width - 16f;
            UIPanel row = panel.AddUIComponent<UIPanel>();
            row.width = rowWidth;
            row.height = 38f;
            row.relativePosition = new Vector3(8f, 40f);
            row.backgroundSprite = "GenericPanel";
            row.color = GridRowTint;
            row.tooltip = tooltip;

            UILabel label = row.AddUIComponent<UILabel>();
            label.autoSize = false;
            label.width = rowWidth - 54f;
            label.height = row.height;
            label.text = "Advanced logs";
            label.textScale = 0.76f;
            label.textColor = GridTextTint;
            label.verticalAlignment = UIVerticalAlignment.Middle;
            label.relativePosition = new Vector3(10f, 0f);
            label.tooltip = tooltip;

            _advancedDiagnosticsCheckbox =
                row.AddUIComponent<UICheckBox>();
            _advancedDiagnosticsCheckbox.width = 24f;
            _advancedDiagnosticsCheckbox.height = 24f;
            _advancedDiagnosticsCheckbox.relativePosition =
                new Vector3(rowWidth - 36f, 7f);
            _advancedDiagnosticsCheckbox.tooltip = tooltip;

            UISprite uncheckedSprite =
                _advancedDiagnosticsCheckbox.AddUIComponent<UISprite>();
            uncheckedSprite.spriteName = "check-unchecked";
            uncheckedSprite.size = new Vector2(20f, 20f);
            uncheckedSprite.relativePosition = new Vector3(2f, 2f);

            UISprite checkedSprite =
                uncheckedSprite.AddUIComponent<UISprite>();
            checkedSprite.spriteName = "check-checked";
            checkedSprite.size = uncheckedSprite.size;
            checkedSprite.relativePosition = Vector3.zero;

            _advancedDiagnosticsCheckbox.checkedBoxObject = checkedSprite;
            _advancedDiagnosticsCheckbox.isChecked =
                CityAirMobilitySettings.AdvancedDiagnostics;
            _advancedDiagnosticsCheckbox.eventCheckChanged += delegate(
                UIComponent component,
                bool value)
            {
                if (!_refreshingOptionsUi)
                    CityAirMobilitySettings.AdvancedDiagnostics = value;
            };
        }

        private static void AddVehicleManagerButton(
            UIPanel panel,
            int optionCount,
            float rowWidth)
        {
            UIPanel host = panel.AddUIComponent<UIPanel>();
            host.width = rowWidth;
            host.height = 38f;
            host.relativePosition = new Vector3(
                8f,
                52f + optionCount * 40f);

            UIButton button = new UIHelper(host).AddButton(
                "Open vehicle flight manager",
                CityAirMobilityVehicleRulesPanel.ShowPanelFromOptions)
                as UIButton;
            if (button == null)
                return;
            button.width = rowWidth;
            button.height = host.height;
            button.relativePosition = Vector3.zero;
        }

        private static void AddFlightStatsButton(
            UIPanel panel,
            int optionCount,
            float rowWidth)
        {
            UIPanel host = panel.AddUIComponent<UIPanel>();
            host.width = rowWidth;
            host.height = 38f;
            host.relativePosition = new Vector3(
                8f,
                92f + optionCount * 40f);

            UIButton button = new UIHelper(host).AddButton(
                "View session flight stats",
                ShowFlightSessionStats) as UIButton;
            if (button == null)
                return;
            button.width = rowWidth;
            button.height = host.height;
            button.relativePosition = Vector3.zero;
            button.tooltip =
                "Show flights started since this city was loaded; restored in-progress flights are not counted again.";
        }

        private static void ShowFlightSessionStats()
        {
            SimulationManager simulation = SimulationManager.instance;
            if (!FlyingCarFlightRegistry.LevelActive || simulation == null)
            {
                ShowFlightStatsMessage(
                    "Session flight statistics become available after a playable city has loaded.");
                return;
            }

            object sessionIdentity;
            if (!FlightSessionStatistics.TryBeginPopulationSnapshot(
                    out sessionIdentity))
            {
                return;
            }

            try
            {
                simulation.AddAction(delegate
                {
                    if (!FlyingCarFlightRegistry.LevelActive
                        || !FlightSessionStatistics.IsCurrentSession(
                            sessionIdentity))
                    {
                        FlightSessionStatistics.CompletePopulationSnapshot(
                            sessionIdentity);
                        return;
                    }

                    try
                    {
                        FlightSessionSnapshot counts =
                            FlightSessionStatistics.Capture();
                        ActiveFlightPopulationSnapshot population =
                            FlyingCarFlightRegistry.CaptureActivePopulation();
                        CargoDroneDispatchSnapshot cargoDispatch =
                            CargoDroneDispatchContext
                                .CaptureDiagnosticsSnapshot();
                        Debug.Log(
                            "[CityAirMobility] Flight statistics snapshot:"
                            + " flyingAmbulances=" + population.Ambulance
                            + " ambulancesInService="
                            + population.AmbulancesInService
                            + " flyingPoliceCars=" + population.Police
                            + " policeCarsInService="
                            + population.PoliceCarsInService
                            + " flyingHearses=" + population.Hearse
                            + " hearsesInService=" + population.HearsesInService
                            + " flyingPrisonerTransport="
                            + population.PrisonerTransport
                            + " prisonerTransportInService="
                            + population.PrisonerTransportInService
                            + " cargoAllowed=" + cargoDispatch.Allowed
                            + " cargoTransfers=" + cargoDispatch.TransferScopes
                            + " cargoEligibleScopes="
                            + cargoDispatch.EligibleScopes
                            + " cargoCreateChecks="
                            + cargoDispatch.CargoCreationChecks
                            + " cargoSelected=" + cargoDispatch.Selected
                            + " cargoRoadDispatchesReserved="
                            + cargoDispatch.RoadDispatchesReserved
                            + " createdVehicles="
                            + cargoDispatch.CreatedVehicles
                            + " vehicleRecordLimit="
                            + cargoDispatch.VehicleRecordLimit
                            + " dedicatedCargoVehicles="
                            + cargoDispatch.DedicatedVehicles + ".");
                        CityAirMobilityThreading.QueueMainThreadAction(delegate
                        {
                            if (!FlyingCarFlightRegistry.LevelActive
                                || !FlightSessionStatistics.IsCurrentSession(
                                    sessionIdentity))
                            {
                                FlightSessionStatistics
                                    .CompletePopulationSnapshot(sessionIdentity);
                                return;
                            }

                            try
                            {
                                ShowFlightStatsMessage(
                                    BuildFlightStatsMessage(
                                        counts,
                                        population,
                                        cargoDispatch));
                            }
                            finally
                            {
                                FlightSessionStatistics
                                    .CompletePopulationSnapshot(sessionIdentity);
                            }
                        });
                    }
                    catch (System.Exception exception)
                    {
                        FlightSessionStatistics.CompletePopulationSnapshot(
                            sessionIdentity);
                        Debug.LogWarning(
                            "[CityAirMobility] Session flight snapshot result"
                            + " could not be captured or queued: " + exception.Message);
                    }
                });
            }
            catch (System.Exception exception)
            {
                FlightSessionStatistics.CompletePopulationSnapshot(
                    sessionIdentity);
                Debug.LogWarning(
                    "[CityAirMobility] Session flight snapshot could not"
                    + " be queued: " + exception.Message);
            }
        }

        private static string BuildFlightStatsMessage(
            FlightSessionSnapshot counts,
            ActiveFlightPopulationSnapshot population,
            CargoDroneDispatchSnapshot cargoDispatch)
        {
            string message =
                "Flights started since this city was loaded:\n\n"
                + "Passenger cars: " + FormatFlightCount(counts.Passenger)
                + "\nAmbulances: " + FormatFlightCount(counts.Ambulance)
                + "\nPolice cars: " + FormatFlightCount(counts.Police)
                + "\nHearses: " + FormatFlightCount(counts.Hearse)
                + "\nPrisoner transport: "
                + FormatFlightCount(counts.PrisonerTransport)
                + "\nCargo drones: " + FormatFlightCount(counts.CargoDrone)
                + "\n\nTotal: " + FormatFlightCount(counts.Total)
                + "\n\nFlying now:\n\n"
                + "Passenger cars: " + population.Passenger
                + "\nAmbulances: " + population.Ambulance + " / "
                + population.AmbulancesInService
                + "\nPolice cars: " + population.Police + " / "
                + population.PoliceCarsInService
                + "\nHearses: " + population.Hearse + " / "
                + population.HearsesInService
                + "\nPrisoner transport: " + population.PrisonerTransport
                + " / " + population.PrisonerTransportInService
                + "\nCargo drones: " + population.CargoTotal
                + " (small " + population.CargoSmall
                + ", medium " + population.CargoMedium
                + ", large " + population.CargoLarge + ")";
            if (population.Unclassified != 0)
            {
                message += "\nFlights awaiting identity refresh: "
                           + population.Unclassified
                           + " (normally settles after loading)";
            }

            if (counts.CargoDrone == 0 && population.CargoTotal == 0)
            {
                message += "\n\nCargo launch evidence"
                           + " (since load or the last advanced report):\n\n"
                           + "Enabled/cap/mode: " + cargoDispatch.Allowed
                           + " / " + cargoDispatch.MaximumDrones
                           + " / "
                           + (cargoDispatch.RecoveryMode
                               ? "shortage-first"
                               : "normal")
                           + "\nTransfers/eligible/create checks/drone/road: "
                           + cargoDispatch.TransferScopes + " / "
                           + cargoDispatch.EligibleScopes + " / "
                           + cargoDispatch.CargoCreationChecks + " / "
                           + cargoDispatch.Selected + " / "
                           + cargoDispatch.RoadDispatchesReserved
                           + "\nVehicle records/dedicated: "
                           + cargoDispatch.CreatedVehicles + " / "
                           + cargoDispatch.VehicleRecordLimit + " ; "
                           + cargoDispatch.DedicatedVehicles + " / "
                           + cargoDispatch.MaximumDrones
                           + "\nMatch rejects disabled/invalid/outside/payload/park/recovery/cap/distance: "
                           + cargoDispatch.RejectedDisabled + " / "
                           + cargoDispatch.RejectedInvalidMatch + " / "
                           + cargoDispatch.RejectedOutsideConnection + " / "
                           + cargoDispatch.RejectedPayload + " / "
                           + cargoDispatch.RejectedLocalPark + " / "
                           + cargoDispatch.RejectedRecoveryMode + " / "
                           + cargoDispatch.RejectedFleetCap + " / "
                           + cargoDispatch.RejectedOfferDistance
                           + "\nCreation rejects context/consumed/reason/prefab/building: "
                           + cargoDispatch.RejectedNoEligibleContext + " / "
                           + cargoDispatch.RejectedConsumedContext + " / "
                           + cargoDispatch.RejectedReasonMismatch + " / "
                           + cargoDispatch.RejectedPrefabUnavailable + " / "
                           + cargoDispatch.RejectedBuildingUnavailable
                           + "\nFlight rejects source/target/distance/landing/runtime: "
                           + cargoDispatch.RejectedSourceLaunch + " / "
                           + cargoDispatch.RejectedTargetEndpoint + " / "
                           + cargoDispatch.RejectedExactDistance + " / "
                           + cargoDispatch.RejectedTargetLandingSearch + " / "
                           + cargoDispatch.RejectedNativeFlightRuntime
                           + "\nLanding candidate rejects column/ground/reservation: "
                           + cargoDispatch.TargetCandidateColumnReject + " / "
                           + cargoDispatch.TargetCandidateGroundReject + " / "
                           + cargoDispatch
                               .TargetCandidateReservationReject;
            }
            return message
                   + "\n\nFlying total: " + population.Total
                   + "\n\nSession starts exclude flights already airborne when the city loaded; the flying-now section is a live snapshot.";
        }

        private static void ShowFlightStatsMessage(string message)
        {
            try
            {
                if (UIView.library != null)
                {
                    ExceptionPanel panel =
                        UIView.library.ShowModal<ExceptionPanel>(
                            "ExceptionPanel");
                    if (panel != null)
                    {
                        panel.SetMessage(
                            "City Air Mobility — Session flight stats",
                            message,
                            false);
                        return;
                    }
                }
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Session flight stats panel could not"
                    + " be opened: " + exception.Message);
            }

            DebugOutputPanel.AddMessage(
                ColossalFramework.Plugins.PluginManager.MessageType.Message,
                message);
        }

        private static string FormatFlightCount(long count)
        {
            return count.ToString("N0", CultureInfo.InvariantCulture);
        }

        private static void ConfigureLabeledOption(
            UIComponent control,
            float availableWidth)
        {
            if (control == null || availableWidth <= 0f)
                return;

            UIPanel container = control.parent as UIPanel;
            if (container == null)
                return;

            container.width = availableWidth;
            container.height = 76f;
            UILabel label = container.Find<UILabel>("Label");
            if (label != null)
            {
                label.autoSize = false;
                label.wordWrap = true;
                label.width = availableWidth;
                label.height = 38f;
                label.relativePosition = Vector3.zero;
            }

            control.width = availableWidth;
            control.relativePosition = new Vector3(0f, 40f);
        }

        private static void ConfigureOptionButton(
            UIButton button,
            float availableWidth)
        {
            if (button == null || availableWidth <= 0f)
                return;
            button.width = availableWidth;
        }

        private static void ResetOptionsUiBindings()
        {
            _maximumShareField = null;
            _maximumCargoDronesField = null;
            _minimumDistanceDropdown = null;
            _advancedDiagnosticsCheckbox = null;
            BoundCategoryCheckboxes.Clear();
        }

        private static void BindCategoryCheckbox(
            UICheckBox checkbox,
            CategoryOption option)
        {
            if (checkbox == null || option == null)
                return;
            BoundCategoryCheckboxes.Add(new BoundCheckbox
            {
                Control = checkbox,
                Getter = option.Getter
            });
        }

        private static void FinishOptionsUiBinding()
        {
            RefreshOptionsUiFromSettings();

        }

        internal static void RefreshOptionsUiFromSettings(bool force = false)
        {
            if (_refreshingOptionsUi)
                return;

            _refreshingOptionsUi = true;
            try
            {
                string maximumShare =
                    CityAirMobilitySettings.MaximumFlyingSharePercent.ToString(
                        CultureInfo.InvariantCulture);
                if (_maximumShareField != null
                    && (force || !_maximumShareField.hasFocus)
                    && _maximumShareField.text != maximumShare)
                {
                    _maximumShareField.text = maximumShare;
                }
                if (_maximumShareField == null
                    || force || !_maximumShareField.hasFocus)
                {
                    _maximumShareDraft = maximumShare;
                }

                string maximumCargo =
                    CityAirMobilitySettings.MaximumCargoDrones.ToString(
                        CultureInfo.InvariantCulture);
                if (_maximumCargoDronesField != null
                    && (force || !_maximumCargoDronesField.hasFocus)
                    && _maximumCargoDronesField.text != maximumCargo)
                {
                    _maximumCargoDronesField.text = maximumCargo;
                }
                if (_maximumCargoDronesField == null
                    || force || !_maximumCargoDronesField.hasFocus)
                {
                    _maximumCargoDronesDraft = maximumCargo;
                }

                int minimumDistanceIndex =
                    CityAirMobilitySettings.MinimumFlightDistanceIndex;
                if (_minimumDistanceDropdown != null
                    && _minimumDistanceDropdown.selectedIndex
                       != minimumDistanceIndex)
                {
                    _minimumDistanceDropdown.selectedIndex =
                        minimumDistanceIndex;
                }

                for (int i = 0; i < BoundCategoryCheckboxes.Count; i++)
                {
                    BoundCheckbox binding = BoundCategoryCheckboxes[i];
                    if (binding.Control != null
                        && binding.Getter != null
                        && binding.Control.isChecked != binding.Getter())
                    {
                        binding.Control.isChecked = binding.Getter();
                    }
                }

                if (_advancedDiagnosticsCheckbox != null
                    && _advancedDiagnosticsCheckbox.isChecked
                       != CityAirMobilitySettings.AdvancedDiagnostics)
                {
                    _advancedDiagnosticsCheckbox.isChecked =
                        CityAirMobilitySettings.AdvancedDiagnostics;
                }
            }
            finally
            {
                _refreshingOptionsUi = false;
            }
        }

        private static void UpdateMaximumFlyingShare(string value)
        {
            if (_refreshingOptionsUi)
                return;
            _maximumShareDraft = value;
            int percentage;
            if (!int.TryParse(
                    (value ?? string.Empty).Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out percentage))
            {
                return;
            }

            if (percentage >= 1 && percentage <= 100)
                CityAirMobilitySettings.MaximumFlyingSharePercent = percentage;
        }

        private static void ApplyMaximumFlyingShare(string value)
        {
            int percentage;
            if (!int.TryParse(
                    (value ?? string.Empty).Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out percentage))
            {
                RestoreMaximumFlyingShareField();
                return;
            }

            CityAirMobilitySettings.MaximumFlyingSharePercent = Mathf.Clamp(
                percentage,
                1,
                100);
            RestoreMaximumFlyingShareField();
        }

        private static void UpdateMaximumCargoDrones(string value)
        {
            if (_refreshingOptionsUi)
                return;
            _maximumCargoDronesDraft = value;
            int maximum;
            if (!int.TryParse(
                    (value ?? string.Empty).Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out maximum))
            {
                return;
            }

            if (maximum >= 1 && maximum <= 1000)
                CityAirMobilitySettings.MaximumCargoDrones = maximum;
        }

        private static void RestoreMaximumFlyingShareField()
        {
            _maximumShareDraft = CityAirMobilitySettings.MaximumFlyingSharePercent.ToString(
                CultureInfo.InvariantCulture);
            if (_maximumShareField != null)
                _maximumShareField.text = _maximumShareDraft;
        }

        private static void ApplyMaximumCargoDrones(string value)
        {
            int maximum;
            if (!int.TryParse(
                    (value ?? string.Empty).Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out maximum))
            {
                RestoreMaximumCargoDronesField();
                return;
            }

            CityAirMobilitySettings.MaximumCargoDrones = Mathf.Clamp(
                maximum,
                1,
                1000);
            RestoreMaximumCargoDronesField();
        }

        private static void RestoreMaximumCargoDronesField()
        {
            _maximumCargoDronesDraft = CityAirMobilitySettings.MaximumCargoDrones.ToString(
                CultureInfo.InvariantCulture);
            if (_maximumCargoDronesField != null)
                _maximumCargoDronesField.text = _maximumCargoDronesDraft;
        }
    }

    internal sealed class CityAirMobilitySettingsUiSynchronizer
        : MonoBehaviour
    {
        private UIComponent _controls;
        private UIComponent _unavailable;

        internal void Initialize(UIComponent controls, UIComponent unavailable)
        {
            _controls = controls;
            _unavailable = unavailable;
            Update();
        }

        private void Update()
        {
            bool cityLoaded = FlyingCarFlightRegistry.LevelActive;
            if (_controls != null)
            {
                _controls.isEnabled = cityLoaded;
                _controls.isVisible = cityLoaded;
            }
            if (_unavailable != null)
                _unavailable.isVisible = !cityLoaded;
            if (cityLoaded)
                CityAirMobilityMod.RefreshOptionsUiFromSettings();
        }
    }

    internal static class CityAirMobilitySettings
    {
        private const int MinimumDistanceStep = 500;
        private const int MinimumDistanceMaximum = 5000;
        private const int DefaultMinimumDistance = 2000;
        private const int DefaultMaximumCargoDrones = 1000;
        private const int DefaultMaximumFlyingSharePercent = 2;

        private static bool _enabled = true;
        private static bool _allowAmbulances;
        private static bool _allowPoliceCars;
        private static bool _allowHearses;
        private static bool _allowPrisonerTransport;
        private static bool _allowCargoDrones = true;
        private static bool _advancedDiagnostics;
        private static int _maximumCargoDrones =
            DefaultMaximumCargoDrones;
        private static int _minimumFlightDistance =
            DefaultMinimumDistance;
        private static int _maximumFlyingSharePercent =
            DefaultMaximumFlyingSharePercent;

        public static bool Enabled
        {
            get { return _enabled; }
            set
            {
                _enabled = value;
                if (!value)
                    UniversalFlyingCarController
                        .RequestPrimaryControlLandingAudit();
            }
        }

        public static bool AllowAmbulances
        {
            get { return _allowAmbulances; }
            set
            {
                _allowAmbulances = value;
                if (!value)
                    UniversalFlyingCarController
                        .RequestPrimaryControlLandingAudit();
            }
        }

        public static bool AllowPoliceCars
        {
            get { return _allowPoliceCars; }
            set
            {
                _allowPoliceCars = value;
                if (!value)
                    UniversalFlyingCarController
                        .RequestPrimaryControlLandingAudit();
            }
        }

        public static bool AllowHearses
        {
            get { return _allowHearses; }
            set
            {
                _allowHearses = value;
                if (!value)
                    UniversalFlyingCarController
                        .RequestPrimaryControlLandingAudit();
            }
        }

        public static bool AllowPrisonerTransport
        {
            get
            {
                return CityAirMobilityFeatures.AfterDarkAvailable
                       && _allowPrisonerTransport;
            }
            set
            {
                _allowPrisonerTransport = value;
                if (!value)
                    UniversalFlyingCarController
                        .RequestPrimaryControlLandingAudit();
            }
        }

        public static bool AllowCargoDrones
        {
            get { return _allowCargoDrones; }
            set
            {
                _allowCargoDrones = value;
                if (!value)
                    UniversalFlyingCarController
                        .RequestPrimaryControlLandingAudit();
            }
        }

        public static bool IsPrimaryFlightControlEnabled(VehicleInfo info)
        {
            if (info == null || info.m_vehicleAI == null)
                return false;
            if (info.m_vehicleAI is CargoDroneAI)
                return AllowCargoDrones;
            if (info.m_vehicleAI is AmbulanceAI)
                return AllowAmbulances;
            if (info.m_vehicleAI is HearseAI)
                return AllowHearses;
            if (info.m_vehicleAI is PoliceCarAI)
            {
                return CityAirMobilityVehicleRules.IsPrisonerTransport(info)
                    ? AllowPrisonerTransport
                    : AllowPoliceCars;
            }
            return info.m_vehicleAI is PassengerCarAI && Enabled;
        }

        public static bool HasDisabledPrimaryFlightControl
        {
            get
            {
                return !_enabled
                       || !_allowAmbulances
                       || !_allowPoliceCars
                       || !_allowHearses
                       || (CityAirMobilityFeatures.AfterDarkAvailable
                           && !_allowPrisonerTransport)
                       || !_allowCargoDrones;
            }
        }

        public static bool AdvancedDiagnostics
        {
            get
            {
                return _advancedDiagnostics;
            }
            set
            {
                bool changed = AdvancedDiagnostics != value;
                _advancedDiagnostics = value;
                if (changed)
                {
                    Debug.Log(
                        "[CityAirMobility] Advanced diagnostics "
                        + (value ? "enabled." : "disabled."));
                }
            }
        }

        public static int MaximumCargoDrones
        {
            get
            {
                return _maximumCargoDrones;
            }
            set
            {
                _maximumCargoDrones = Mathf.Clamp(value, 1, 1000);
            }
        }

        public static float MinimumFlightDistance
        {
            get
            {
                return _minimumFlightDistance;
            }
            set
            {
                int index = Mathf.Clamp(
                    Mathf.RoundToInt(value / MinimumDistanceStep) - 1,
                    0,
                    MinimumDistanceMaximum / MinimumDistanceStep - 1);
                MinimumFlightDistanceIndex = index;
            }
        }

        public static int MinimumFlightDistanceIndex
        {
            get
            {
                return Mathf.Clamp(
                    _minimumFlightDistance / MinimumDistanceStep - 1,
                    0,
                    MinimumDistanceMaximum / MinimumDistanceStep - 1);
            }
            set
            {
                int index = Mathf.Clamp(
                    value,
                    0,
                    MinimumDistanceMaximum / MinimumDistanceStep - 1);
                _minimumFlightDistance =
                    (index + 1) * MinimumDistanceStep;
            }
        }

        public static int MaximumFlyingSharePercent
        {
            get { return _maximumFlyingSharePercent; }
            set
            {
                _maximumFlyingSharePercent = Mathf.Clamp(value, 1, 100);
            }
        }

        public static void EnsureCurrentDefaults()
        {
            _maximumCargoDrones = Mathf.Clamp(
                _maximumCargoDrones,
                1,
                1000);
            _minimumFlightDistance = Mathf.Clamp(
                Mathf.RoundToInt(
                    _minimumFlightDistance / (float)MinimumDistanceStep)
                * MinimumDistanceStep,
                MinimumDistanceStep,
                MinimumDistanceMaximum);
            _maximumFlyingSharePercent = Mathf.Clamp(
                _maximumFlyingSharePercent,
                1,
                100);
        }

        public static void ResetForLevel()
        {
            _enabled = true;
            _allowAmbulances = false;
            _allowPoliceCars = false;
            _allowHearses = false;
            _allowPrisonerTransport = false;
            _allowCargoDrones = true;
            // A city without a CAM record receives every default, including
            // diagnostics; a valid city record restores its own choice later.
            _advancedDiagnostics = false;
            _maximumCargoDrones = DefaultMaximumCargoDrones;
            _minimumFlightDistance = DefaultMinimumDistance;
            _maximumFlyingSharePercent =
                DefaultMaximumFlyingSharePercent;
        }

        public static void WritePersistentState(BinaryWriter writer)
        {
            writer.Write(_enabled);
            writer.Write(_allowAmbulances);
            writer.Write(_allowPoliceCars);
            writer.Write(_allowHearses);
            writer.Write(_allowPrisonerTransport);
            writer.Write(_allowCargoDrones);
            writer.Write(_advancedDiagnostics);
            writer.Write(_maximumCargoDrones);
            writer.Write(_minimumFlightDistance);
            writer.Write(_maximumFlyingSharePercent);
        }

        public static void ReadPersistentState(BinaryReader reader)
        {
            ReadPersistentState(reader, true);
        }

        public static void ReadPersistentState(
            BinaryReader reader,
            bool apply)
        {
            bool enabled = reader.ReadBoolean();
            bool allowAmbulances = reader.ReadBoolean();
            bool allowPoliceCars = reader.ReadBoolean();
            bool allowHearses = reader.ReadBoolean();
            bool allowPrisonerTransport = reader.ReadBoolean();
            bool allowCargoDrones = reader.ReadBoolean();
            bool advancedDiagnostics = reader.ReadBoolean();
            int maximumCargoDrones = reader.ReadInt32();
            int minimumFlightDistance = reader.ReadInt32();
            int maximumFlyingSharePercent = reader.ReadInt32();
            if (!apply)
                return;

            _enabled = enabled;
            _allowAmbulances = allowAmbulances;
            _allowPoliceCars = allowPoliceCars;
            _allowHearses = allowHearses;
            _allowPrisonerTransport = allowPrisonerTransport;
            _allowCargoDrones = allowCargoDrones;
            _advancedDiagnostics = advancedDiagnostics;
            _maximumCargoDrones = maximumCargoDrones;
            _minimumFlightDistance = minimumFlightDistance;
            _maximumFlyingSharePercent = maximumFlyingSharePercent;
            EnsureCurrentDefaults();
        }
    }

    internal static class CityAirMobilityDiagnostics
    {
        public static void Advanced(string message)
        {
            if (CityAirMobilitySettings.AdvancedDiagnostics)
                Debug.Log(message);
        }

        public static void AdvancedWarning(string message)
        {
            if (CityAirMobilitySettings.AdvancedDiagnostics)
                Debug.LogWarning(message);
        }
    }

    internal static class CityAirMobilityFeatures
    {
        private static bool? _afterDarkAvailable;

        public static bool AfterDarkAvailable
        {
            get
            {
                if (_afterDarkAvailable.HasValue)
                    return _afterDarkAvailable.Value;
                try
                {
                    _afterDarkAvailable = SteamHelper.IsDLCOwned(
                        SteamHelper.DLC.AfterDarkDLC);
                }
                catch (System.Exception exception)
                {
                    Debug.LogWarning(
                        "[CityAirMobility] Unable to confirm After Dark ownership;"
                        + " prisoner transport remains unavailable. "
                        + exception.Message);
                    _afterDarkAvailable = false;
                }
                return _afterDarkAvailable.Value;
            }
        }
    }

    public sealed class CityAirMobilityLoading : LoadingExtensionBase
    {
        private static readonly ReleaseNoticeContent ReleaseNotice = new ReleaseNoticeContent(
            "CityAirMobility.ShownReleaseNoticeId",
            "v1.2.5",
            "City Air Mobility 1.2.5",
            "Smoother fleet discovery and cargo flights",
            "New since the released v1.2.4:",
            "CAM",
            new[]
            {
                "Faster restoration of saved flights.",
                "Smoother cargo flights with vertical take-off and roadside landing.",
                "Stalled drones land safely before being removed.",
                "Delivery drones operate alongside ordinary vans and lorries.",
                "City options restore correctly and stay synchronized with Options.",
                "Improved drone selection and delivery information.",
                "Under the hood improvements & fixes."
            },
            true,
            "Open vehicle manager",
            CityAirMobilityVehicleRulesPanel.ShowPanel,
            new[]
            {
                new ReleaseNoticeVersion("v1.2.0", "31 July 2026, 23:17 BST", new[]
                {
                    "Flights cruise faster, bank into turns and approach from their real airborne position.",
                    "Passenger, service and cargo flights resume their exact journey and phase after reload.",
                    "Adds hearse flights and optional After Dark prisoner-transport flights.",
                    "Adds compact flight permissions, session totals and clearer fleet controls.",
                    "Improves landing, ambulance and cargo-drone continuity while returning grounded vehicles to their native AI."
                }, true),
                new ReleaseNoticeVersion("v1.1.1", "29 July 2026, 05:09 BST", new[]
                {
                    "Blocked cargo drones return their load to normal matching instead of waiting forever.",
                    "Landed road vehicles stop retrying an unusable touchdown path indefinitely."
                }, true),
                new ReleaseNoticeVersion("v1.1.0", "29 July 2026, 02:11 BST", new[]
                {
                    "Adds a searchable flying-vehicle manager and independent ambulance and police permissions.",
                    "Balances small, medium and large cargo drones for city freight.",
                    "Adds optional Vehicle Wealthizer Revisited flight rules."
                }, true),
                new ReleaseNoticeVersion("v1.0.0", "27 July 2026, 09:36 BST", new[]
                {
                    "Initial release: passenger cars, optional ambulances and delivery drones can fly real journeys.",
                    "Flights preserve the same vehicle, occupants, cargo and destination from take-off to landing.",
                    "Options control flying-car share, cargo-drone limits and minimum trip distance."
                }, false)
            });

        private GameObject _root;

        public override void OnCreated(ILoading loading)
        {
            base.OnCreated(loading);
        }

        public override void OnLevelLoaded(LoadMode mode)
        {
            base.OnLevelLoaded(mode);
            if (mode != LoadMode.LoadGame && mode != LoadMode.NewGame)
                return;

            FlightSessionStatistics.Reset();
            CityAirMobilityThreading.ClearMainThreadActions();
            FlyingCarFlightRegistry.EndLevel();
            CargoDroneController.BeginLevel();
            CityAirMobilityScanCoordinator.Initialize();
            CityAirMobilitySettings.EnsureCurrentDefaults();
            if (!CargoDronePrefab.Initialize())
            {
                FailLevelActivation(
                    "its dedicated cargo-drone prefabs could not be"
                    + " initialized");
                return;
            }
            if (_root == null)
            {
                _root = new GameObject("CityAirMobilityRoot");
                Object.DontDestroyOnLoad(_root);
            }
            if (_root.GetComponent<CargoDroneSummaryPresenter>() == null)
                _root.AddComponent<CargoDroneSummaryPresenter>();
            UniversalFlyingCarController.Initialize(_root);
            AmbulanceFlightController.Initialize(_root);
            CargoDroneController.InitializeFlightRuntime(_root);
            if (!CityAirMobilityHarmony.Apply())
            {
                FailLevelActivation(
                    "it could not attach its required game boundaries");
                return;
            }
            FlyingCarFlightRegistry.BeginLevel();
            bool restoredState =
                CityAirMobilitySerializableData.RestorePendingState();
            // Cached Options controls may retain keyboard focus and an old
            // draft across cities. Replace that draft under the binding guard.
            CityAirMobilityMod.RefreshOptionsUiFromSettings(true);
            CityAirMobilityVehicleRules.RebuildCatalog();
            if (restoredState
                && CityAirMobilitySettings.HasDisabledPrimaryFlightControl)
            {
                EmergencyLandingProgressController.Begin();
            }
            OneTimeUpdateNoticePanel.ShowIfNeeded(UIView.GetAView(), ReleaseNotice);
            Debug.Log("[CityAirMobility] Enabled. selector=active-road-scheduler allowPassengerCars="
                      + CityAirMobilitySettings.Enabled
                      + " maxActiveShare="
                      + CityAirMobilitySettings.MaximumFlyingSharePercent + "%"
                      + " minimumFlightDistance=" + CityAirMobilitySettings.MinimumFlightDistance.ToString("0")
                      + " allowAmbulances=" + CityAirMobilitySettings.AllowAmbulances
                      + " allowPoliceCars=" + CityAirMobilitySettings.AllowPoliceCars
                      + " allowHearses=" + CityAirMobilitySettings.AllowHearses
                      + " afterDarkAvailable="
                      + CityAirMobilityFeatures.AfterDarkAvailable
                      + " allowPrisonerTransport="
                      + CityAirMobilitySettings.AllowPrisonerTransport
                      + " allowCargoDrones=" + CityAirMobilitySettings.AllowCargoDrones
                      + " maximumCargoDrones=" + CityAirMobilitySettings.MaximumCargoDrones
                      + " advancedDiagnostics="
                      + CityAirMobilitySettings.AdvancedDiagnostics
                      + " harmony=true");
        }

        private void FailLevelActivation(string reason)
        {
            CityAirMobilitySerializableData.DiscardPendingState();
            EmergencyLandingProgressController.Shutdown();
            CityAirMobilityScanCoordinator.Shutdown();
            CityAirMobilityHarmony.Unpatch();
            UniversalFlyingCarController.Shutdown();
            AmbulanceFlightController.Shutdown();
            CargoDroneController.ShutdownFlightRuntime();
            CargoDroneController.EndLevel();
            FlyingCarFlightRegistry.EndLevel();
            FlyingCarVisuals.Release();
            CityAirMobilitySettings.ResetForLevel();
            CityAirMobilityVehicleRules.ResetForLevel();
            CityAirMobilityMod.RefreshOptionsUiFromSettings(true);
            if (_root != null)
            {
                Object.Destroy(_root);
                _root = null;
            }
            DebugOutputPanel.AddMessage(
                ColossalFramework.Plugins.PluginManager.MessageType.Error,
                "City Air Mobility stayed inactive for this city because "
                + reason
                + ". Ordinary vehicle and cargo simulation remains"
                + " untouched. Check Player.log or output_log.txt.");
        }

        public override void OnLevelUnloading()
        {
            CityAirMobilitySerializableData.DiscardPendingState();
            OneTimeUpdateNoticePanel.DestroyInstance();
            CityAirMobilityVehicleRulesPanel.DestroyInstance();
            EmergencyLandingProgressController.Shutdown();
            FlyingCarFlightRegistry.EndLevel();
            CityAirMobilityScanCoordinator.Shutdown();
            CityAirMobilityHarmony.Unpatch();
            UniversalFlyingCarController.Shutdown();
            AmbulanceFlightController.Shutdown();
            CargoDroneController.ShutdownFlightRuntime();
            CargoDroneController.EndLevel();
            FlightSessionStatistics.Reset();
            CityAirMobilityThreading.ClearMainThreadActions();
            FlyingCarVisuals.Release();
            CityAirMobilitySettings.ResetForLevel();
            CityAirMobilityVehicleRules.ResetForLevel();
            CityAirMobilityMod.RefreshOptionsUiFromSettings(true);
            if (_root != null)
            {
                Object.Destroy(_root);
                _root = null;
            }
            base.OnLevelUnloading();
        }
    }
}
