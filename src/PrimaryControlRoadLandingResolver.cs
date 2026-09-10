using ColossalFramework;
using UnityEngine;

namespace CityAirMobility
{
    /// <summary>
    /// Resolves the terminal used when a primary flight-category control is
    /// switched off. A returned point is already a valid final CAM-to-vanilla
    /// handback point; callers must never commit an unvalidated lane position
    /// and hope that touchdown can repair it later.
    /// </summary>
    internal static class PrimaryControlRoadLandingResolver
    {
        private const float RoadMarginOffset = 5f;
        private const float AlternativeExclusionRadiusSqr = 256f;

        internal static bool TryResolve(
            ushort vehicleId,
            ref Vehicle data,
            out Vector3 destination)
        {
            return TryResolveCore(
                vehicleId,
                ref data,
                false,
                Vector3.zero,
                false,
                out destination);
        }

        internal static bool TryResolveCargoAbort(
            ushort vehicleId,
            ref Vehicle data,
            out Vector3 destination)
        {
            return TryResolveCore(
                vehicleId,
                ref data,
                false,
                Vector3.zero,
                true,
                out destination);
        }

        internal static bool TryResolveAlternative(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 currentDestination,
            out Vector3 destination)
        {
            return TryResolveCore(
                vehicleId,
                ref data,
                true,
                currentDestination,
                false,
                out destination);
        }

        private static bool TryResolveCore(
            ushort vehicleId,
            ref Vehicle data,
            bool excludeCurrentDestination,
            Vector3 currentDestination,
            bool requireClearCargoRecoveryPath,
            out Vector3 destination)
        {
            destination = Vector3.zero;
            VehicleInfo vehicleInfo = data.Info;
            NetManager netManager = NetManager.instance;
            TerrainManager terrainManager = TerrainManager.instance;
            if (vehicleInfo == null
                || netManager == null
                || terrainManager == null
                || netManager.m_segments == null
                || netManager.m_segments.m_buffer == null
                || netManager.m_lanes == null
                || netManager.m_lanes.m_buffer == null)
            {
                return false;
            }

            Vector3 origin = data.GetLastFramePosition();
            if (!IsFinite(origin))
                return false;

            bool found = false;
            float nearestSqr = float.MaxValue;
            NetSegment[] segments = netManager.m_segments.m_buffer;
            NetLane[] lanes = netManager.m_lanes.m_buffer;
            int segmentLimit = (int)Mathf.Min(
                netManager.m_segments.m_size,
                (uint)segments.Length);

            for (int segmentIndex = 1;
                 segmentIndex < segmentLimit;
                 segmentIndex++)
            {
                ref NetSegment segment = ref segments[segmentIndex];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0
                    || (segment.m_flags & NetSegment.Flags.Collapsed) != 0)
                {
                    continue;
                }

                NetInfo roadInfo = segment.Info;
                if (roadInfo == null
                    || roadInfo.m_lanes == null
                    || !(roadInfo.m_netAI is RoadBaseAI)
                    || roadInfo.m_netAI is RoadTunnelAI)
                {
                    continue;
                }

                uint laneId = segment.m_lanes;
                for (int laneIndex = 0;
                     laneIndex < roadInfo.m_lanes.Length && laneId != 0u;
                     laneIndex++)
                {
                    if (laneId >= (uint)lanes.Length)
                        break;

                    ref NetLane lane = ref lanes[laneId];
                    uint nextLaneId = lane.m_nextLane;
                    NetInfo.Lane laneInfo = roadInfo.m_lanes[laneIndex];
                    if (!IsCompatibleLane(laneInfo, vehicleInfo))
                    {
                        laneId = nextLaneId;
                        continue;
                    }

                    Vector3 lanePosition;
                    float laneOffset;
                    lane.GetClosestPosition(
                        origin,
                        out lanePosition,
                        out laneOffset);
                    Vector3 laneDirection;
                    lane.CalculatePositionAndDirection(
                        Mathf.Clamp01(laneOffset),
                        out lanePosition,
                        out laneDirection);
                    laneDirection.y = 0f;
                    if (!IsFinite(lanePosition)
                        || laneDirection.sqrMagnitude < 0.001f)
                    {
                        laneId = nextLaneId;
                        continue;
                    }

                    laneDirection.Normalize();
                    Vector3 lateral = new Vector3(
                        -laneDirection.z,
                        0f,
                        laneDirection.x);
                    ConsiderMargin(
                        vehicleId,
                        origin,
                        lanePosition,
                        lateral,
                        terrainManager,
                        excludeCurrentDestination,
                        currentDestination,
                        requireClearCargoRecoveryPath,
                        ref found,
                        ref nearestSqr,
                        ref destination);
                    ConsiderMargin(
                        vehicleId,
                        origin,
                        lanePosition,
                        -lateral,
                        terrainManager,
                        excludeCurrentDestination,
                        currentDestination,
                        requireClearCargoRecoveryPath,
                        ref found,
                        ref nearestSqr,
                        ref destination);
                    laneId = nextLaneId;
                }
            }

            return found;
        }

        private static bool IsCompatibleLane(
            NetInfo.Lane lane,
            VehicleInfo vehicle)
        {
            if (lane == null
                || (lane.m_laneType
                    & (NetInfo.LaneType.Vehicle
                       | NetInfo.LaneType.TransportVehicle)) == 0
                || (lane.m_vehicleType & vehicle.m_vehicleType) == 0)
            {
                return false;
            }

            VehicleInfo.VehicleCategory laneCategory =
                VehicleInfo.GetCategory(
                    lane.m_vehicleCategoryPart1,
                    lane.m_vehicleCategoryPart2);
            return laneCategory == VehicleInfo.VehicleCategory.None
                   || vehicle.vehicleCategory
                      == VehicleInfo.VehicleCategory.None
                   || (laneCategory & vehicle.vehicleCategory) != 0;
        }

        private static void ConsiderMargin(
            ushort vehicleId,
            Vector3 origin,
            Vector3 lanePosition,
            Vector3 lateral,
            TerrainManager terrain,
            bool excludeCurrentDestination,
            Vector3 currentDestination,
            bool requireClearCargoRecoveryPath,
            ref bool found,
            ref float nearestSqr,
            ref Vector3 destination)
        {
            Vector3 candidate = lanePosition
                                + lateral * RoadMarginOffset;
            candidate.y = Mathf.Max(
                lanePosition.y,
                terrain.SampleDetailHeight(candidate));
            if (!IsFinite(candidate)
                || (excludeCurrentDestination
                    && HorizontalDistanceSqr(
                           candidate,
                           currentDestination)
                       < AlternativeExclusionRadiusSqr)
                || !CargoDroneDispatchContext
                    .IsTerrainSupportedRoadMargin(candidate)
                || FlyingCarFlightRegistry.IsLandingReserved(
                    candidate,
                    vehicleId))
            {
                return;
            }

            float distanceSqr = (candidate - origin).sqrMagnitude;
            if (distanceSqr >= nearestSqr)
                return;

            // Surface support and a free CAM reservation do not establish
            // that the complete vehicle fits among live road traffic. Use
            // the same body/yaw proof as descent admission before committing
            // either the first shutdown terminal or a replacement.
            if (!UniversalFlyingCarController.IsLandingPositionClear(
                    vehicleId,
                    candidate))
            {
                return;
            }

            if (requireClearCargoRecoveryPath
                && (!CargoDroneController.IsGroundTouchdownClear(
                        vehicleId,
                        candidate)
                    || !FlyingCarCollisionAvoidance.IsVerticalColumnClear(
                        candidate)
                    || !FlyingCarCollisionAvoidance.IsCruiseCorridorClear(
                        origin,
                        candidate,
                        origin.y)))
            {
                return;
            }

            found = true;
            nearestSqr = distanceSqr;
            destination = candidate;
        }

        private static float HorizontalDistanceSqr(
            Vector3 first,
            Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return deltaX * deltaX + deltaZ * deltaZ;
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
