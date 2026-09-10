using System;
using UnityEngine;

namespace CityAirMobility
{
    internal enum ServiceFlightCategory : byte
    {
        None,
        Ambulance,
        Hearse
    }

    // Observes vanilla-owned service results and proves whether a rejected
    // native post-pickup path belongs to an exact CAM outbound journey. It
    // narrows the approved failed-path recovery to an eligible live journey.
    internal static class ServiceFlightLifecycleDiagnostics
    {
        private const int VehicleCapacity =
            CityAirMobilityCapacity.UShortIdDomainExclusive;
        private const byte OutboundFlight = 1;
        private const byte OutboundGrounded = 2;
        private const byte PickupObserved = 3;
        private const byte ReturnFlight = 4;
        private const byte ReturnGrounded = 5;
        private const byte RejectedReturnPath = 6;

        private struct Observation
        {
            public ServiceFlightCategory Category;
            public byte Stage;
            public ushort SourceBuilding;
            public ushort TargetBuilding;
            public ushort LoadBeforeArrival;
            public uint CitizenUnits;
            public int PrefabIndex;
        }

        private static readonly Observation[] Observations =
            new Observation[VehicleCapacity];

        public static void Reset()
        {
            Array.Clear(Observations, 0, Observations.Length);
        }

        public static void RecordAdoption(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category,
            ushort resolvedTarget)
        {
            if (vehicleId == 0
                || category == ServiceFlightCategory.None)
                return;

            bool goingBack =
                (data.m_flags & Vehicle.Flags.GoingBack) != 0;
            Observation observation = Observations[vehicleId];
            if (observation.Category != category
                || data.Info == null
                || observation.PrefabIndex != data.Info.m_prefabDataIndex
                || observation.CitizenUnits != data.m_citizenUnits)
            {
                observation = default(Observation);
            }

            observation.Category = category;
            observation.SourceBuilding = data.m_sourceBuilding != 0
                ? data.m_sourceBuilding
                : observation.SourceBuilding;
            observation.TargetBuilding = resolvedTarget;
            observation.LoadBeforeArrival = data.m_transferSize;
            observation.CitizenUnits = data.m_citizenUnits;
            observation.PrefabIndex = data.Info == null
                ? -1
                : data.Info.m_prefabDataIndex;
            observation.Stage = goingBack
                ? ReturnFlight
                : OutboundFlight;
            Observations[vehicleId] = observation;

            if (goingBack
                && CityAirMobilitySettings.AdvancedDiagnostics)
            {
                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Service lifecycle "
                    + GetLabel(category)
                    + " vehicle=" + vehicleId
                    + " began native GoingBack flight to source="
                    + observation.SourceBuilding
                    + " with load=" + data.m_transferSize + ".");
            }
        }

        public static void RecordTouchdown(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category)
        {
            if (!TryGet(
                    vehicleId,
                    ref data,
                    category,
                    out Observation observation))
                return;

            bool goingBack =
                (data.m_flags & Vehicle.Flags.GoingBack) != 0;
            observation.Stage = goingBack
                ? ReturnGrounded
                : OutboundGrounded;
            Observations[vehicleId] = observation;
            if (CityAirMobilitySettings.AdvancedDiagnostics)
            {
                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Service lifecycle "
                    + GetLabel(category)
                    + " vehicle=" + vehicleId
                    + (goingBack
                        ? " completed return-flight touchdown; vanilla now owns source entry and unload."
                        : " completed outbound-flight touchdown; vanilla now owns destination entry and pickup."));
            }
        }

        public static void ObserveNativeSimulation(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category)
        {
            if (!TryGet(
                    vehicleId,
                    ref data,
                    category,
                    out Observation observation)
                || observation.Stage != OutboundGrounded
                || data.m_transferSize <= observation.LoadBeforeArrival)
            {
                return;
            }

            bool assignmentAdvanced =
                data.m_targetBuilding != observation.TargetBuilding
                || (data.m_flags & Vehicle.Flags.GoingBack) != 0;
            if (!assignmentAdvanced)
                return;

            observation.Stage = PickupObserved;
            Observations[vehicleId] = observation;
            if (CityAirMobilitySettings.AdvancedDiagnostics)
            {
                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Service lifecycle "
                    + GetLabel(category)
                    + " vehicle=" + vehicleId
                    + " completed vanilla pickup at target="
                    + observation.TargetBuilding
                    + "; loadBefore=" + observation.LoadBeforeArrival
                    + " loadAfter=" + data.m_transferSize
                    + " nextTarget=" + data.m_targetBuilding
                    + " goingBack="
                    + ((data.m_flags & Vehicle.Flags.GoingBack) != 0)
                    + ".");
            }
        }

        public static bool HasLoadedOutboundContinuation(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category)
        {
            if (!FlyingCarFlightRegistry.LevelActive
                || (data.m_flags & Vehicle.Flags.Created) == 0
                || !CityAirMobilitySettings.IsPrimaryFlightControlEnabled(data.Info)
                || !CityAirMobilityVehicleRules.MayFly(data.Info)
                || !TryGet(
                    vehicleId,
                    ref data,
                    category,
                    out Observation observation))
            {
                return false;
            }

            return (observation.Stage == OutboundGrounded
                    || observation.Stage == PickupObserved
                    || observation.Stage == RejectedReturnPath)
                   && data.m_sourceBuilding != 0
                   && data.m_sourceBuilding == observation.SourceBuilding
                   && data.m_transferSize
                      > observation.LoadBeforeArrival;
        }

        public static bool RetainAfterRejectedPathStart(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category)
        {
            if (!HasLoadedOutboundContinuation(
                    vehicleId,
                    ref data,
                    category))
            {
                return false;
            }

            Observation observation = Observations[vehicleId];
            observation.Stage = RejectedReturnPath;
            Observations[vehicleId] = observation;
            Debug.LogWarning(
                "[CityAirMobility] Native " + GetLabel(category)
                + " post-pickup path start was rejected; retained the exact"
                + " stopped vehicle until vanilla completes its staff/load"
                + " leave boundary vehicle=" + vehicleId
                + " source=" + data.m_sourceBuilding
                + " target=" + data.m_targetBuilding
                + " load=" + data.m_transferSize + ".");
            return true;
        }

        public static bool ContainFailedReturnPathBeforeNativeSimulation(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category)
        {
            if (!HasLoadedOutboundContinuation(
                    vehicleId,
                    ref data,
                    category)
                || data.m_path == 0u
                || (data.m_flags & Vehicle.Flags.WaitingPath) == 0)
            {
                return false;
            }

            PathManager manager = PathManager.instance;
            uint failedPath = data.m_path;
            if (manager == null
                || failedPath >= (uint)manager.m_pathUnits.m_buffer.Length)
            {
                return false;
            }

            ref PathUnit path =
                ref manager.m_pathUnits.m_buffer[(int)failedPath];
            if ((path.m_pathFindFlags & PathUnit.FLAG_FAILED) == 0)
                return false;

            Observation observation = Observations[vehicleId];
            observation.Stage = RejectedReturnPath;
            Observations[vehicleId] = observation;
            AirborneFlightPrimitives.CommitPathReplacement(
                ref data,
                ref failedPath);
            data.m_flags &= ~Vehicle.Flags.WaitingPath;
            Debug.LogWarning(
                "[CityAirMobility] Native " + GetLabel(category)
                + " post-pickup path failed asynchronously; removed only"
                + " that failed path and retained the exact stopped vehicle"
                + " until vanilla completes its staff/load leave boundary"
                + " vehicle=" + vehicleId
                + " source=" + data.m_sourceBuilding
                + " target=" + data.m_targetBuilding
                + " load=" + data.m_transferSize + ".");
            return true;
        }

        public static bool IsRejectedReturnReady(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category)
        {
            if (!HasLoadedOutboundContinuation(vehicleId, ref data, category)
                || !TryGet(
                    vehicleId,
                    ref data,
                    category,
                    out Observation observation)
                || observation.Stage != RejectedReturnPath
                || data.m_sourceBuilding == 0
                || data.m_transferSize <= observation.LoadBeforeArrival)
            {
                return false;
            }

            Vehicle.Flags flags = data.m_flags;
            return (flags & Vehicle.Flags.Leaving) != 0
                   && (flags
                       & (Vehicle.Flags.Stopped
                          | Vehicle.Flags.WaitingLoading
                          | Vehicle.Flags.Arriving
                          | Vehicle.Flags.WaitingPath)) == 0;
        }

        public static void ObserveNativeRelease(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category)
        {
            if (vehicleId == 0)
                return;
            if (!CityAirMobilitySettings.AdvancedDiagnostics)
            {
                Observations[vehicleId] = default(Observation);
                return;
            }
            if (!TryGet(
                    vehicleId,
                    ref data,
                    category,
                    out Observation observation))
                return;

            if (observation.Stage == ReturnGrounded
                && data.m_sourceBuilding == 0
                && data.m_targetBuilding == 0)
            {
                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Service lifecycle "
                    + GetLabel(category)
                    + " vehicle=" + vehicleId
                    + " completed native source arrival at source="
                    + observation.SourceBuilding
                    + "; retainedLoadBeforeConcreteRelease="
                    + data.m_transferSize
                    + "; vanilla owns final patient/coffin cleanup and release.");
            }
            else
            {
                CityAirMobilityDiagnostics.AdvancedWarning(
                    "[CityAirMobility] Service lifecycle "
                    + GetLabel(category)
                    + " vehicle=" + vehicleId
                    + " was released before a confirmed complete CAM-observed round trip;"
                    + " stage=" + observation.Stage
                    + " source=" + data.m_sourceBuilding
                    + " target=" + data.m_targetBuilding
                    + " load=" + data.m_transferSize
                    + ". Vanilla owns the release decision.");
            }
            Observations[vehicleId] = default(Observation);
        }

        private static bool TryGet(
            ushort vehicleId,
            ref Vehicle data,
            ServiceFlightCategory category,
            out Observation observation)
        {
            observation = default(Observation);
            if (vehicleId == 0 || category == ServiceFlightCategory.None)
                return false;
            observation = Observations[vehicleId];
            bool sameIdentity = observation.Category == category
                                && observation.Stage != 0
                                && data.Info != null
                                && observation.PrefabIndex
                                   == data.Info.m_prefabDataIndex
                                && observation.CitizenUnits
                                   == data.m_citizenUnits;
            if (!sameIdentity)
                Observations[vehicleId] = default(Observation);
            return sameIdentity;
        }

        private static string GetLabel(ServiceFlightCategory category)
        {
            return category == ServiceFlightCategory.Ambulance
                ? "ambulance"
                : "hearse";
        }
    }
}
