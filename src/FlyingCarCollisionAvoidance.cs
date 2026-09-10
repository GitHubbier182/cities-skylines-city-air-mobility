using ColossalFramework;
using UnityEngine;

namespace CityAirMobility
{
    internal static class FlyingCarCollisionAvoidance
    {
        private const int VehicleGridResolution = 54;
        private const float VehicleGridCellSize = 320f;
        private const float VehicleGridHalfExtent = 27f;
        private const int BuildingGridResolution = 270;
        private const float BuildingGridCellSize = 64f;
        private const float BuildingGridHalfExtent = 135f;
        private const float AirTrafficDetectionRadius = 128f;
        private const float AirTrafficPredictionTime = 4f;
        private const float FlyingCarSeparation = 18f;
        private const float AircraftSeparation = 36f;
        private const float BuildingSearchMargin = 72f;
        private const float BuildingHorizontalClearance = 5f;
        private const float BuildingVerticalClearance = 8f;
        private const float VerticalColumnScanHeight = 2048f;
        private const float MaximumSafeObservationDistance = 64f;
        private const float MaximumSafeObservationDistanceSqr =
            MaximumSafeObservationDistance
            * MaximumSafeObservationDistance;
        private const float ConflictHorizontalSpeedFactor = 0.25f;

        public static bool IsVerticalColumnClear(Vector3 groundPosition)
        {
            Vector3 columnTop = groundPosition;
            columnTop.y += VerticalColumnScanHeight;
            Vector3 ignoredAvoidance;
            float ignoredTop;
            return !TryFindBuildingConflict(
                groundPosition,
                columnTop,
                out ignoredAvoidance,
                out ignoredTop);
        }

        public static bool IsCruiseCorridorClear(
            Vector3 startPosition,
            Vector3 endPosition,
            float altitude)
        {
            Vector3 start = startPosition;
            Vector3 end = endPosition;
            start.y = altitude;
            end.y = altitude;
            Vector3 ignoredAvoidance;
            float ignoredTop;
            return !TryFindBuildingConflict(
                start,
                end,
                out ignoredAvoidance,
                out ignoredTop);
        }

        public static bool ApplyManagedFlightRules(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 landingPosition,
            Vector3 previousSafePosition,
            ref Vehicle.Frame frameData)
        {
            Vector3 nativeCandidatePosition = frameData.m_position;
            bool hasLocalPreviousSafePosition =
                (nativeCandidatePosition - previousSafePosition).sqrMagnitude
                <= MaximumSafeObservationDistanceSqr;
            Vector3 avoidance = Vector3.zero;
            float requiredVerticalVelocity = float.NegativeInfinity;
            bool blockCurrentStep = false;
            bool rejectNativePosition = false;

            Vector3 rejectedBuildingAway;
            float rejectedBuildingTop = float.NegativeInfinity;
            if (hasLocalPreviousSafePosition
                && TryFindBuildingConflict(
                    previousSafePosition,
                    frameData.m_position,
                    out rejectedBuildingAway,
                    out rejectedBuildingTop))
            {
                blockCurrentStep = true;
                rejectNativePosition = true;
                avoidance += rejectedBuildingAway * 2f;
                float heightDelta = rejectedBuildingTop + BuildingVerticalClearance
                                    - previousSafePosition.y;
                if (heightDelta > 0f)
                {
                    requiredVerticalVelocity = Mathf.Max(
                        0.5f,
                        heightDelta * 0.12f);
                }
            }

            Vector3 lookAheadEnd = GetLookAheadEnd(
                ref data,
                ref frameData,
                landingPosition);
            Vector3 lookAheadBuildingAway;
            float lookAheadBuildingTop;
            if (TryFindBuildingConflict(
                    frameData.m_position,
                    lookAheadEnd,
                    out lookAheadBuildingAway,
                    out lookAheadBuildingTop))
            {
                avoidance += lookAheadBuildingAway * 2f;
                bool takingOff =
                    (data.m_flags & Vehicle.Flags.TakingOff) != 0;
                bool landing =
                    (data.m_flags & Vehicle.Flags.Landing) != 0;
                if (takingOff || landing)
                    blockCurrentStep = true;

                if (!landing)
                {
                    float heightDelta = lookAheadBuildingTop + BuildingVerticalClearance
                                        - frameData.m_position.y;
                    if (heightDelta > 0f)
                        requiredVerticalVelocity = Mathf.Max(0.5f, heightDelta * 0.12f);
                }
                else
                {
                    requiredVerticalVelocity = 0f;
                }
            }

            Vector3 trafficAvoidance;
            float trafficVertical;
            if (TryFindAirTrafficConflict(
                    vehicleId,
                    frameData.m_position,
                    frameData.m_velocity,
                    out trafficAvoidance,
                    out trafficVertical))
            {
                avoidance += trafficAvoidance;
                requiredVerticalVelocity = Mathf.Max(
                    requiredVerticalVelocity,
                    trafficVertical);
            }

            Vector3 velocity = frameData.m_velocity;
            const Vehicle.Flags transitionFlags =
                Vehicle.Flags.TakingOff | Vehicle.Flags.Landing;
            // Native HelicopterAI does not retain Flying throughout every
            // established CAM flight. Only explicit endpoint transitions may
            // use the authoritative endpoint-transition cap.
            float maximumSpeed = (data.m_flags & transitionFlags) != 0
                ? FlyingCarFlightRegistry.AuthoritativeEndpointFrameSpeed
                : 18.75f;
            if (blockCurrentStep)
            {
                velocity.x *= ConflictHorizontalSpeedFactor;
                velocity.z *= ConflictHorizontalSpeedFactor;
            }
            float steeringSpeed = Mathf.Max(0.75f, velocity.magnitude);

            avoidance.y = 0f;
            if (avoidance.sqrMagnitude > 0.0001f)
            {
                avoidance.Normalize();
                Vector3 horizontalVelocity = velocity;
                horizontalVelocity.y = 0f;
                Vector3 desiredHorizontal = horizontalVelocity
                                            + avoidance * steeringSpeed;
                if (desiredHorizontal.sqrMagnitude > 0.0001f)
                {
                    desiredHorizontal.Normalize();
                    float horizontalSpeed = Mathf.Max(
                        0.75f,
                        horizontalVelocity.magnitude);
                    velocity.x = desiredHorizontal.x * horizontalSpeed;
                    velocity.z = desiredHorizontal.z * horizontalSpeed;
                }
            }

            if (!float.IsNegativeInfinity(requiredVerticalVelocity))
            {
                if ((data.m_flags & Vehicle.Flags.Landing) != 0)
                    velocity.y = Mathf.Min(0f, Mathf.Max(velocity.y, requiredVerticalVelocity));
                else
                    velocity.y = Mathf.Max(velocity.y, requiredVerticalVelocity);
            }

            if (velocity.magnitude > maximumSpeed)
                velocity = velocity.normalized * maximumSpeed;

            if (rejectNativePosition)
            {
                // Vanilla has already generated this candidate position. A
                // velocity-only correction cannot undo a segment that crossed
                // a building, so reject only that unsafe horizontal advance.
                // Permit a clear vertical gain at the exact last safe X/Z so
                // the native controller can climb out and generate a later
                // clear continuation without changing its route or target.
                Vector3 heldPosition = previousSafePosition;
                float verticalAdvance = 0f;
                if (nativeCandidatePosition.y > previousSafePosition.y)
                {
                    verticalAdvance = nativeCandidatePosition.y
                                      - previousSafePosition.y;
                }

                if (verticalAdvance > 0.0001f)
                {
                    Vector3 verticalCandidate = new Vector3(
                        previousSafePosition.x,
                        previousSafePosition.y + verticalAdvance,
                        previousSafePosition.z);
                    Vector3 ignoredAway;
                    float ignoredTop;
                    float ignoredTrafficVertical;
                    if (!TryFindBuildingConflict(
                            previousSafePosition,
                            verticalCandidate,
                            out ignoredAway,
                            out ignoredTop)
                        && !TryFindAirTrafficConflict(
                            vehicleId,
                            verticalCandidate,
                            Vector3.up * verticalAdvance,
                            out ignoredAway,
                            out ignoredTrafficVertical))
                    {
                        heldPosition.y = verticalCandidate.y;
                    }
                }
                frameData.m_position = heldPosition;
            }
            frameData.m_velocity = velocity;
            return rejectNativePosition;
        }

        private static Vector3 GetLookAheadEnd(
            ref Vehicle data,
            ref Vehicle.Frame frameData,
            Vector3 landingPosition)
        {
            Vector3 position = frameData.m_position;
            Vector3 velocity = frameData.m_velocity;
            Vector3 end = position + velocity * AirTrafficPredictionTime;

            if ((data.m_flags & Vehicle.Flags.Landing) != 0)
            {
                Vector3 toLanding = landingPosition - position;
                float distance = toLanding.magnitude;
                if (distance > 0.01f)
                    end = position + toLanding.normalized * Mathf.Min(96f, distance);
            }
            else if ((data.m_flags & Vehicle.Flags.TakingOff) != 0)
            {
                Vector3 horizontal = velocity;
                horizontal.y = 0f;
                if (horizontal.sqrMagnitude < 0.01f)
                    horizontal = frameData.m_rotation * Vector3.forward;
                horizontal.y = 0f;
                if (horizontal.sqrMagnitude > 0.01f)
                    end += horizontal.normalized * 32f;
            }

            return end;
        }

        private static bool TryFindAirTrafficConflict(
            ushort vehicleId,
            Vector3 position,
            Vector3 velocity,
            out Vector3 avoidance,
            out float verticalVelocity)
        {
            avoidance = Vector3.zero;
            verticalVelocity = float.NegativeInfinity;
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return false;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);

            bool conflict;
            if (!TryAccumulateAirTrafficGrid(
                    manager,
                    vehicleLimit,
                    vehicleId,
                    position,
                    velocity,
                    false,
                    ref avoidance,
                    ref verticalVelocity,
                    out conflict))
            {
                return true;
            }

            bool largeConflict;
            if (!TryAccumulateAirTrafficGrid(
                    manager,
                    vehicleLimit,
                    vehicleId,
                    position,
                    velocity,
                    true,
                    ref avoidance,
                    ref verticalVelocity,
                    out largeConflict))
            {
                return true;
            }
            return conflict || largeConflict;
        }

        private static bool TryAccumulateAirTrafficGrid(
            VehicleManager manager,
            int vehicleLimit,
            ushort vehicleId,
            Vector3 position,
            Vector3 velocity,
            bool large,
            ref Vector3 avoidance,
            ref float verticalVelocity,
            out bool conflict)
        {
            float cellSize = large ? VehicleGridCellSize : 32f;
            float halfExtent = large ? VehicleGridHalfExtent : 270f;
            int resolution = large ? VehicleGridResolution : 540;
            int minX;
            int minZ;
            int maxX;
            int maxZ;
            GetVehicleGridRange(
                position,
                AirTrafficDetectionRadius,
                cellSize,
                halfExtent,
                resolution,
                out minX,
                out minZ,
                out maxX,
                out maxZ);

            conflict = false;
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    ushort otherId = large
                        ? manager.m_vehicleGrid2[z * resolution + x]
                        : manager.m_vehicleGrid[z * resolution + x];
                    int guard = 0;
                    while (otherId != 0)
                    {
                        if (otherId >= vehicleLimit)
                            return false;
                        ref Vehicle other = ref manager.m_vehicles.m_buffer[otherId];
                        ushort nextId = other.m_nextGridVehicle;
                        if (otherId != vehicleId
                            && (other.m_flags & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                            == (Vehicle.Flags.Created | Vehicle.Flags.Spawned)
                            && other.Info != null)
                        {
                            bool flyingCar = FlyingCarFlightRegistry.IsHighlighted(
                                otherId,
                                ref other);
                            VehicleInfo.VehicleType type = other.Info.m_vehicleType;
                            const VehicleInfo.VehicleType aircraftTypes =
                                VehicleInfo.VehicleType.Plane
                                | VehicleInfo.VehicleType.Helicopter
                                | VehicleInfo.VehicleType.Blimp
                                | VehicleInfo.VehicleType.Balloon;
                            bool aircraft = (type & aircraftTypes) != 0;
                            if (flyingCar || aircraft)
                            {
                                Vector3 relativePosition =
                                    other.GetLastFramePosition() - position;
                                Vector3 relativeVelocity =
                                    other.GetLastFrameVelocity() - velocity;
                                float relativeSpeedSqr = relativeVelocity.sqrMagnitude;
                                float closestTime = relativeSpeedSqr < 0.001f
                                    ? 0f
                                    : Mathf.Clamp(
                                        -Vector3.Dot(relativePosition, relativeVelocity)
                                        / relativeSpeedSqr,
                                        0f,
                                        AirTrafficPredictionTime);
                                Vector3 separation = relativePosition
                                                     + relativeVelocity * closestTime;
                                float required = aircraft
                                    ? AircraftSeparation
                                    : FlyingCarSeparation;
                                if (separation.sqrMagnitude < required * required)
                                {
                                    conflict = true;
                                    Vector3 horizontalAway = -separation;
                                    horizontalAway.y = 0f;
                                    if (horizontalAway.sqrMagnitude < 0.01f)
                                    {
                                        Vector3 forward = velocity.sqrMagnitude < 0.01f
                                            ? Vector3.forward
                                            : velocity.normalized;
                                        horizontalAway = Vector3.Cross(
                                            Vector3.up,
                                            forward);
                                    }

                                    float side = vehicleId < otherId ? 1f : -1f;
                                    avoidance += horizontalAway.normalized
                                                 + Vector3.Cross(
                                                     Vector3.up,
                                                     horizontalAway.normalized)
                                                 * side;
                                    if (vehicleId < otherId)
                                        verticalVelocity = Mathf.Max(verticalVelocity, 1f);
                                }
                            }
                        }

                        otherId = nextId;
                        guard++;
                        if (guard > vehicleLimit)
                            return false;
                    }
                }
            }

            return true;
        }

        private static bool TryFindBuildingConflict(
            Vector3 start,
            Vector3 end,
            out Vector3 avoidance,
            out float buildingTop)
        {
            avoidance = Vector3.zero;
            buildingTop = float.NegativeInfinity;
            BuildingManager manager = BuildingManager.instance;
            if (manager == null)
                return false;
            int buildingLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_buildings.m_size,
                manager.m_buildings.m_buffer.Length);

            float minWorldX = Mathf.Min(start.x, end.x) - BuildingSearchMargin;
            float minWorldZ = Mathf.Min(start.z, end.z) - BuildingSearchMargin;
            float maxWorldX = Mathf.Max(start.x, end.x) + BuildingSearchMargin;
            float maxWorldZ = Mathf.Max(start.z, end.z) + BuildingSearchMargin;
            int minX = Mathf.Max(
                (int)(minWorldX / BuildingGridCellSize + BuildingGridHalfExtent),
                0);
            int minZ = Mathf.Max(
                (int)(minWorldZ / BuildingGridCellSize + BuildingGridHalfExtent),
                0);
            int maxX = Mathf.Min(
                (int)(maxWorldX / BuildingGridCellSize + BuildingGridHalfExtent),
                BuildingGridResolution - 1);
            int maxZ = Mathf.Min(
                (int)(maxWorldZ / BuildingGridCellSize + BuildingGridHalfExtent),
                BuildingGridResolution - 1);

            bool conflict = false;
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    ushort buildingId = manager.m_buildingGrid[
                        z * BuildingGridResolution + x];
                    int guard = 0;
                    while (buildingId != 0)
                    {
                        if (buildingId >= buildingLimit)
                            return true;
                        ref Building building = ref manager.m_buildings.m_buffer[buildingId];
                        ushort nextId = building.m_nextGridBuilding;
                        BuildingInfo info = building.Info;
                        if ((building.m_flags & Building.Flags.Created) != 0
                            && info != null
                            && info.m_generatedInfo != null)
                        {
                            Vector3 minimum = info.m_generatedInfo.m_min;
                            Vector3 maximum = info.m_generatedInfo.m_max;
                            float top = building.m_position.y + maximum.y;
                            float bottom = building.m_position.y + minimum.y;
                            if (SegmentIntersectsBuildingEnvelope(
                                    start,
                                    end,
                                    ref building,
                                    minimum,
                                    maximum,
                                    bottom - 4f,
                                    top + BuildingVerticalClearance))
                            {
                                conflict = true;
                                Vector3 localCenter = new Vector3(
                                    (minimum.x + maximum.x) * 0.5f,
                                    0f,
                                    (minimum.z + maximum.z) * 0.5f);
                                float cosine = Mathf.Cos(building.m_angle);
                                float sine = Mathf.Sin(building.m_angle);
                                Vector3 worldCenter = building.m_position
                                                      + new Vector3(
                                                          localCenter.x * cosine
                                                          - localCenter.z * sine,
                                                          0f,
                                                          localCenter.x * sine
                                                          + localCenter.z * cosine);
                                float closestTime = ClosestHorizontalTime(
                                    start,
                                    end,
                                    worldCenter);
                                Vector3 closest = Vector3.Lerp(start, end, closestTime);
                                float deltaX = closest.x - worldCenter.x;
                                float deltaZ = closest.z - worldCenter.z;
                                Vector3 away = new Vector3(deltaX, 0f, deltaZ);
                                if (away.sqrMagnitude < 0.01f)
                                {
                                    Vector3 direction = end - start;
                                    direction.y = 0f;
                                    away = direction.sqrMagnitude < 0.01f
                                        ? Vector3.right
                                        : Vector3.Cross(Vector3.up, direction.normalized);
                                }
                                avoidance += away.normalized;
                                buildingTop = Mathf.Max(buildingTop, top);
                            }
                        }

                        buildingId = nextId;
                        guard++;
                        if (guard > buildingLimit)
                            return true;
                    }
                }
            }

            return conflict;
        }

        private static bool SegmentIntersectsBuildingEnvelope(
            Vector3 start,
            Vector3 end,
            ref Building building,
            Vector3 minimum,
            Vector3 maximum,
            float bottom,
            float top)
        {
            float angle = building.m_angle;
            float cosine = Mathf.Cos(angle);
            float sine = Mathf.Sin(angle);
            Vector3 startDelta = start - building.m_position;
            Vector3 endDelta = end - building.m_position;
            Vector3 localStart = new Vector3(
                startDelta.x * cosine + startDelta.z * sine,
                start.y,
                -startDelta.x * sine + startDelta.z * cosine);
            Vector3 localEnd = new Vector3(
                endDelta.x * cosine + endDelta.z * sine,
                end.y,
                -endDelta.x * sine + endDelta.z * cosine);

            float minimumTime = 0f;
            float maximumTime = 1f;
            return IntersectsSlab(
                       localStart.x,
                       localEnd.x,
                       minimum.x - BuildingHorizontalClearance,
                       maximum.x + BuildingHorizontalClearance,
                       ref minimumTime,
                       ref maximumTime)
                   && IntersectsSlab(
                       localStart.z,
                       localEnd.z,
                       minimum.z - BuildingHorizontalClearance,
                       maximum.z + BuildingHorizontalClearance,
                       ref minimumTime,
                       ref maximumTime)
                   && IntersectsSlab(
                       localStart.y,
                       localEnd.y,
                       bottom,
                       top,
                       ref minimumTime,
                       ref maximumTime);
        }

        private static bool IntersectsSlab(
            float start,
            float end,
            float minimum,
            float maximum,
            ref float minimumTime,
            ref float maximumTime)
        {
            float delta = end - start;
            if (Mathf.Abs(delta) < 0.0001f)
                return start >= minimum && start <= maximum;

            float inverse = 1f / delta;
            float first = (minimum - start) * inverse;
            float second = (maximum - start) * inverse;
            if (first > second)
            {
                float swap = first;
                first = second;
                second = swap;
            }

            minimumTime = Mathf.Max(minimumTime, first);
            maximumTime = Mathf.Min(maximumTime, second);
            return minimumTime <= maximumTime;
        }

        private static float ClosestHorizontalTime(
            Vector3 start,
            Vector3 end,
            Vector3 point)
        {
            float deltaX = end.x - start.x;
            float deltaZ = end.z - start.z;
            float lengthSqr = deltaX * deltaX + deltaZ * deltaZ;
            if (lengthSqr < 0.001f)
                return 0f;
            return Mathf.Clamp(
                ((point.x - start.x) * deltaX + (point.z - start.z) * deltaZ)
                / lengthSqr,
                0f,
                1f);
        }

        private static void GetVehicleGridRange(
            Vector3 position,
            float radius,
            float cellSize,
            float halfExtent,
            int resolution,
            out int minX,
            out int minZ,
            out int maxX,
            out int maxZ)
        {
            minX = Mathf.Max(
                (int)((position.x - radius)
                      / cellSize + halfExtent),
                0);
            minZ = Mathf.Max(
                (int)((position.z - radius)
                      / cellSize + halfExtent),
                0);
            maxX = Mathf.Min(
                (int)((position.x + radius)
                      / cellSize + halfExtent),
                resolution - 1);
            maxZ = Mathf.Min(
                (int)((position.z + radius)
                      / cellSize + halfExtent),
                resolution - 1);
        }
    }
}
