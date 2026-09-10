using ColossalFramework;
using ColossalFramework.UI;
using UnityEngine;

namespace CityAirMobility
{
    internal static class EmergencyLandingProgressController
    {
        private const uint ObservationIntervalFrames = 128u;

        private static volatile bool _active;
        private static volatile int _generation;
        private static bool _hasObservationFrame;
        private static uint _lastObservationFrame;
        private static int _maximumAffectedFlights;

        public static void Begin()
        {
            if (!FlyingCarFlightRegistry.LevelActive)
                return;

            _active = true;
            _generation++;
            _hasObservationFrame = false;
            EmergencyLandingProgressPanel.ShowProgress(
                -1,
                "Preparing the emergency landing sequence...");
        }

        // Called only from the simulation thread. The population snapshot is
        // presentation-only and never participates in flight ownership.
        public static void ObserveSimulationProgress()
        {
            if (!_active || !FlyingCarFlightRegistry.LevelActive)
                return;

            SimulationManager simulation = SimulationManager.instance;
            if (simulation == null)
                return;

            uint currentFrame = simulation.m_currentFrameIndex;
            if (_hasObservationFrame
                && unchecked(currentFrame - _lastObservationFrame)
                   < ObservationIntervalFrames)
            {
                return;
            }

            _hasObservationFrame = true;
            _lastObservationFrame = currentFrame;
            var cancellationDetails = CityAirMobilitySettings.AdvancedDiagnostics
                ? new System.Text.StringBuilder() : null;
            ActiveFlightPopulationSnapshot population =
                FlyingCarFlightRegistry.CaptureActivePopulation(cancellationDetails);
            int remaining = CountAffectedFlights(population);
            if (remaining > _maximumAffectedFlights)
                _maximumAffectedFlights = remaining;

            int generation = _generation;
            bool auditComplete =
                UniversalFlyingCarController.RecordlessOrphanGateComplete;
            if (cancellationDetails != null)
                CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Shutdown progress utc="
                + System.DateTime.UtcNow.ToString("o")
                + " frame=" + currentFrame + " remaining=" + remaining
                + " auditComplete=" + auditComplete
                + " passengers=" + population.Passenger
                + " ambulances=" + population.Ambulance
                + " police=" + population.Police
                + " hearses=" + population.Hearse
                + " prisoners=" + population.PrisonerTransport
                + " cargo=" + population.CargoTotal
                + cancellationDetails.ToString());
            if (remaining == 0 && auditComplete)
            {
                _active = false;
                _maximumAffectedFlights = 0;
                CityAirMobilityThreading.QueueMainThreadAction(
                    delegate
                    {
                        if (generation == _generation && !_active)
                            EmergencyLandingProgressPanel.HidePanel();
                    });
                return;
            }

            int percent = GetProgressPercent(remaining, auditComplete);
            string detail = remaining > 0
                ? remaining.ToString("N0")
                  + (remaining == 1
                      ? " affected CAM flight remains airborne."
                      : " affected CAM flights remain airborne.")
                : "Checking the fleet for airborne stragglers...";
            CityAirMobilityThreading.QueueMainThreadAction(
                delegate
                {
                    if (generation == _generation && _active)
                    {
                        EmergencyLandingProgressPanel.ShowProgress(
                            percent,
                            detail);
                    }
                });
        }

        public static void Shutdown()
        {
            _active = false;
            _generation++;
            _hasObservationFrame = false;
            _lastObservationFrame = 0u;
            _maximumAffectedFlights = 0;
            EmergencyLandingProgressPanel.DestroyInstance();
        }

        private static int CountAffectedFlights(
            ActiveFlightPopulationSnapshot population)
        {
            // Unknown/stale records are diagnostic evidence, not confirmed
            // members of a disabled category, so they must not hold this
            // player-facing emergency operation open forever.
            int count = 0;
            if (!CityAirMobilitySettings.Enabled)
                count += population.Passenger;
            if (!CityAirMobilitySettings.AllowAmbulances)
                count += population.Ambulance;
            if (!CityAirMobilitySettings.AllowPoliceCars)
                count += population.Police;
            if (!CityAirMobilitySettings.AllowHearses)
                count += population.Hearse;
            if (!CityAirMobilitySettings.AllowPrisonerTransport)
                count += population.PrisonerTransport;
            if (!CityAirMobilitySettings.AllowCargoDrones)
                count += population.CargoTotal;
            return count;
        }

        private static int GetProgressPercent(
            int remaining,
            bool auditComplete)
        {
            if (_maximumAffectedFlights <= 0)
                return auditComplete ? 100 : -1;

            int completed = _maximumAffectedFlights - remaining;
            int percent = Mathf.Clamp(
                completed * 100 / _maximumAffectedFlights,
                0,
                100);
            return !auditComplete && percent >= 100 ? 95 : percent;
        }
    }

    internal sealed class EmergencyLandingProgressPanel : UIPanel
    {
        private const float PanelWidth = 500f;
        private const float PanelHeight = 128f;

        private static EmergencyLandingProgressPanel Instance;

        private UILabel _messageLabel;
        private UILabel _progressLabel;
        private int _progressPercent = -1;
        private string _progressDetail = "Preparing...";
        private bool _showWhenStarted;
        private bool _started;

        public static bool ShowProgress(
            int progressPercent,
            string progressDetail)
        {
            UIView view = UIView.GetAView();
            if (view == null)
                return false;

            if (Instance == null)
            {
                Instance = view.AddUIComponent(
                    typeof(EmergencyLandingProgressPanel))
                    as EmergencyLandingProgressPanel;
            }
            if (Instance == null)
                return false;

            Instance.SetProgress(progressPercent, progressDetail);
            if (Instance._started)
                Instance.ShowNow(view);
            else
                Instance._showWhenStarted = true;
            return true;
        }

        public static void HidePanel()
        {
            if (Instance == null)
                return;
            Instance._showWhenStarted = false;
            Instance.Hide();
        }

        public static void DestroyInstance()
        {
            if (Instance == null)
                return;
            Object.Destroy(Instance.gameObject);
            Instance = null;
        }

        public override void Start()
        {
            base.Start();
            Instance = this;
            name = "CityAirMobilityEmergencyLandingProgressPanel";
            width = PanelWidth;
            height = PanelHeight;
            backgroundSprite = "MenuPanel2";
            color = new Color32(36, 44, 52, 248);
            canFocus = false;
            isInteractive = false;

            _messageLabel = AddLabel(
                "Emergency landing vehicles \u2014 buckle up!",
                18f,
                18f,
                PanelWidth - 36f,
                30f,
                0.82f);
            _messageLabel.textColor = new Color32(246, 211, 112, 255);

            _progressLabel = AddLabel(
                string.Empty,
                18f,
                62f,
                PanelWidth - 36f,
                45f,
                0.70f);
            _progressLabel.wordWrap = true;
            _progressLabel.textColor = new Color32(190, 220, 240, 255);
            SetProgress(_progressPercent, _progressDetail);

            _started = true;
            if (_showWhenStarted)
            {
                _showWhenStarted = false;
                UIView view = UIView.GetAView();
                if (view != null)
                    ShowNow(view);
                else
                    Hide();
            }
            else
            {
                Hide();
            }
        }

        public override void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
            base.OnDestroy();
        }

        private void SetProgress(
            int progressPercent,
            string progressDetail)
        {
            _progressPercent = progressPercent < 0
                ? -1
                : Mathf.Clamp(progressPercent, 0, 100);
            _progressDetail = string.IsNullOrEmpty(progressDetail)
                ? "Preparing..."
                : progressDetail;
            if (_progressLabel != null)
            {
                _progressLabel.text = _progressPercent >= 0
                    ? _progressPercent + "% complete  \u2022  " + _progressDetail
                    : _progressDetail;
            }
        }

        private void ShowNow(UIView view)
        {
            SetProgress(_progressPercent, _progressDetail);
            relativePosition = new Vector3(
                Mathf.Clamp(
                    (view.fixedWidth - width) * 0.5f,
                    8f,
                    Mathf.Max(8f, view.fixedWidth - width - 8f)),
                Mathf.Clamp(
                    (view.fixedHeight - height) * 0.42f,
                    8f,
                    Mathf.Max(8f, view.fixedHeight - height - 8f)),
                0f);
            Show();
            BringToFront();
        }

        private UILabel AddLabel(
            string text,
            float x,
            float y,
            float labelWidth,
            float labelHeight,
            float scale)
        {
            UILabel label = AddUIComponent<UILabel>();
            label.text = text;
            label.textScale = scale;
            label.autoSize = false;
            label.autoHeight = false;
            label.width = labelWidth;
            label.height = labelHeight;
            label.relativePosition = new Vector3(x, y);
            return label;
        }
    }
}
