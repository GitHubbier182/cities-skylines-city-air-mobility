using System;
using System.Globalization;
using ColossalFramework;
using UnityEngine;

namespace CityAirMobility
{
    // Read-only evidence capture at the existing render boundary. This records
    // the exact vehicle state behind an implausible visible displacement and
    // never edits rendering, simulation, movement or lifecycle state.
    internal static class FlightDiscontinuityDiagnostics
    {
        private const int VehicleCapacity =
            CityAirMobilityCapacity.UShortIdDomainExclusive;
        private const int MaximumObservedUnityFrameGap = 8;
        private const float MinimumJumpDistance = 32f;
        private const float MaximumExpectedUnitsPerUnityFrame = 6f;
        private const int PerIdentityAlertLimit = 3;
        private const int GlobalAlertLimit = 48;
        private const int AlertCooldownUnityFrames = 30;

        private struct Observation
        {
            public bool Active;
            public uint CitizenUnits;
            public int PrefabIndex;
            public int UnityFrame;
            public Vector3 RenderedPosition;
            public FlyingCarPhase Phase;
            public bool TakeoffReleased;
            public byte AlertCount;
            public int LastAlertUnityFrame;
        }

        private static readonly Observation[] Observations =
            new Observation[VehicleCapacity];
        private static int _globalAlertCount;

        public static void Reset()
        {
            Array.Clear(Observations, 0, Observations.Length);
            _globalAlertCount = 0;
        }

        public static void Clear(ushort vehicleId)
        {
            if (vehicleId != 0)
                Observations[vehicleId] = default(Observation);
        }

        public static void ObserveRenderedPosition(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 renderedPosition)
        {
            if (!CityAirMobilitySettings.AdvancedDiagnostics)
            {
                if (vehicleId != 0)
                    Observations[vehicleId] = default(Observation);
                return;
            }
            if (vehicleId == 0 || !IsFinite(renderedPosition))
                return;

            FlyingCarFlight flight;
            if (!FlyingCarFlightRegistry.TryObserve(
                    vehicleId,
                    ref data,
                    out flight))
            {
                Observations[vehicleId] = default(Observation);
                return;
            }

            int unityFrame = Time.frameCount;
            Observation previous = Observations[vehicleId];
            bool sameIdentity = previous.Active
                                && previous.CitizenUnits
                                   == flight.CitizenUnits
                                && previous.PrefabIndex
                                   == flight.PrefabIndex;
            int unityFrameDelta = sameIdentity
                ? unityFrame - previous.UnityFrame
                : 0;
            if (sameIdentity
                && unityFrameDelta > 0
                && unityFrameDelta <= MaximumObservedUnityFrameGap)
            {
                float distance = Vector3.Distance(
                    previous.RenderedPosition,
                    renderedPosition);
                float permittedDistance = Mathf.Max(
                    MinimumJumpDistance,
                    MaximumExpectedUnitsPerUnityFrame * unityFrameDelta);
                bool cooldownComplete = previous.AlertCount == 0
                                        || unityFrame
                                           - previous.LastAlertUnityFrame
                                           >= AlertCooldownUnityFrames;
                if (distance > permittedDistance
                    && cooldownComplete
                    && previous.AlertCount < PerIdentityAlertLimit
                    && _globalAlertCount < GlobalAlertLimit)
                {
                    previous.AlertCount++;
                    previous.LastAlertUnityFrame = unityFrame;
                    _globalAlertCount++;
                    LogDiscontinuity(
                        vehicleId,
                        ref data,
                        flight,
                        previous,
                        renderedPosition,
                        unityFrame,
                        unityFrameDelta,
                        distance,
                        permittedDistance);
                }
            }
            else if (!sameIdentity)
            {
                previous = default(Observation);
            }

            previous.Active = true;
            previous.CitizenUnits = flight.CitizenUnits;
            previous.PrefabIndex = flight.PrefabIndex;
            previous.UnityFrame = unityFrame;
            previous.RenderedPosition = renderedPosition;
            previous.Phase = flight.Phase;
            previous.TakeoffReleased = flight.TakeoffReleased;
            Observations[vehicleId] = previous;
        }

        private static void LogDiscontinuity(
            ushort vehicleId,
            ref Vehicle data,
            FlyingCarFlight flight,
            Observation previous,
            Vector3 renderedPosition,
            int unityFrame,
            int unityFrameDelta,
            float distance,
            float permittedDistance)
        {
            SimulationManager simulation = SimulationManager.instance;
            uint simulationFrame = simulation == null
                ? 0u
                : simulation.m_currentFrameIndex;
            Vehicle.Frame live = data.GetLastFrameData();
            string prefabName = data.Info == null
                ? "<null>"
                : data.Info.name;

            CityAirMobilityDiagnostics.AdvancedWarning(
                "[CityAirMobility] FLIGHT DISCONTINUITY vehicle="
                + vehicleId
                + " identityCitizenUnits=" + flight.CitizenUnits
                + " identityPrefab=" + flight.PrefabIndex
                + " prefabName=" + prefabName
                + " unityFrame=" + unityFrame
                + " unityDelta=" + unityFrameDelta
                + " simulationFrame=" + simulationFrame
                + " renderedFrom=" + Format(previous.RenderedPosition)
                + " renderedTo=" + Format(renderedPosition)
                + " renderedDistance=" + Format(distance)
                + " triggerDistance=" + Format(permittedDistance)
                + " phaseFrom=" + previous.Phase
                + " phaseTo=" + flight.Phase
                + " flags=" + data.m_flags
                + " takeoffReleasedFrom=" + previous.TakeoffReleased
                + " takeoffReleasedTo=" + flight.TakeoffReleased
                + " takeoffReleaseFrame=" + flight.TakeoffReleaseFrame
                + " takeoffAnchor=" + Format(flight.TakeoffPosition)
                + " destination=" + Format(flight.Destination)
                + " lastSafe="
                + (flight.HasLastSafePosition
                    ? Format(flight.LastSafePosition)
                    : "<none>")
                + " waitingLandingClearance="
                + flight.WaitingForLandingClearance
                + " landingColumnAligning="
                + flight.LandingColumnAligning
                + " verticalLandingCommitted="
                + flight.VerticalLandingCommitted
                + " source=" + data.m_sourceBuilding
                + " target=" + data.m_targetBuilding
                + " transferSize=" + data.m_transferSize
                + " path=" + data.m_path
                + " live=" + FormatFrame(live)
                + " frame0=" + FormatFrame(data.m_frame0)
                + " frame1=" + FormatFrame(data.m_frame1)
                + " frame2=" + FormatFrame(data.m_frame2)
                + " frame3=" + FormatFrame(data.m_frame3)
                + " alert=" + previous.AlertCount
                + "/" + PerIdentityAlertLimit
                + " globalAlert=" + _globalAlertCount
                + "/" + GlobalAlertLimit
                + ". Observer made no state change.");
        }

        private static string FormatFrame(Vehicle.Frame frame)
        {
            return "{position=" + Format(frame.m_position)
                   + ",velocity=" + Format(frame.m_velocity)
                   + "}";
        }

        private static string Format(Vector3 value)
        {
            return "("
                   + Format(value.x) + ","
                   + Format(value.y) + ","
                   + Format(value.z) + ")";
        }

        private static string Format(float value)
        {
            return value.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x)
                   && !float.IsInfinity(value.x)
                   && !float.IsNaN(value.y)
                   && !float.IsInfinity(value.y)
                   && !float.IsNaN(value.z)
                   && !float.IsInfinity(value.z);
        }
    }
}
