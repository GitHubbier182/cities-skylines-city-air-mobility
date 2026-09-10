using System;
using System.IO;
using System.Reflection;
using ColossalFramework.Math;
using UnityEngine;

namespace CityAirMobility
{
    // Ambulances deliberately do not enter the population/service scheduler.
    // This controller owns only the ambulance-specific adoption, airborne
    // delegation, surface handback and journey token.
    internal static class AmbulanceFlightController
    {
        private const int VehicleCapacity = 65536;
        private const float MinimumPlannedRoadDistance = 250f;
        private const uint ScheduleIntervalMask = 127u;
        private const uint ScheduleFrameOffset = 64u;
        private const int ScanBatchSize = 256;
        private const int MaximumAdoptionsPerStep = 8;
        private const Vehicle.Flags BlockedFlags =
            Vehicle.Flags.Deleted
            | Vehicle.Flags.WaitingPath
            | Vehicle.Flags.Stopped
            | Vehicle.Flags.TakingOff
            | Vehicle.Flags.Flying
            | Vehicle.Flags.Landing
            | Vehicle.Flags.WaitingSpace
            | Vehicle.Flags.WaitingLoading
            | Vehicle.Flags.Parking
            | Vehicle.Flags.WaitingTarget
            | Vehicle.Flags.Arriving
            | Vehicle.Flags.Leaving;

        private static readonly uint[] JourneyTokens =
            new uint[VehicleCapacity];
        private static readonly AmbulanceStartPathFindDelegate StartPathFind =
            CreateStartPathFindDelegate();
        private static FlyingCarFlightAdapter _adapter;
        private static AmbulanceFleetScan _activeFleetScan;
        private static string _activeFleetScanTicket;
        private static int _adopted;
        private static int _rejectedDestination;
        private static int _rejectedDuplicate;
        private static int _rejectedDistance;
        private static int _rejectedColumn;
        private static int _rejectedReservation;
        private static int _rejectedInitialization;

        public static bool HasActiveFleetScan
        {
            get { return _activeFleetScan != null; }
        }

        public static void Initialize(GameObject root)
        {
            Array.Clear(JourneyTokens, 0, JourneyTokens.Length);
            _adapter = root.AddComponent<FlyingCarFlightAdapter>();
            _activeFleetScan = null;
            _activeFleetScanTicket = null;
            ResetDiagnostics();
        }

        public static void Shutdown()
        {
            _adapter = null;
            _activeFleetScan = null;
            _activeFleetScanTicket = null;
            Array.Clear(JourneyTokens, 0, JourneyTokens.Length);
            ResetDiagnostics();
        }

        public static void ScheduleFromActiveFleet()
        {
            SimulationManager simulation = SimulationManager.instance;
            if (!FlyingCarFlightRegistry.LevelActive
                || simulation == null)
            {
                return;
            }

            if (_activeFleetScan != null)
            {
                if (_activeFleetScanTicket == null)
                    QueueFleetBatch(_activeFleetScan);
                return;
            }

            if ((simulation.m_currentFrameIndex & ScheduleIntervalMask)
                != ScheduleFrameOffset)
            {
                return;
            }

            VehicleManager manager = VehicleManager.instance;
            if (manager == null || _adapter == null)
                return;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (vehicleLimit <= 1)
                return;

            _activeFleetScan =
                new AmbulanceFleetScan(manager, vehicleLimit);
            QueueFleetBatch(_activeFleetScan);
        }

        private static void QueueFleetBatch(AmbulanceFleetScan scan)
        {
            string ticket;
            if (CityAirMobilityScanCoordinator.TryQueue(
                    "ambulance-fleet",
                    delegate
                    {
                        return scan.Step();
                    },
                    delegate
                    {
                        CompleteFleetScan(scan);
                    },
                    delegate(Exception exception)
                    {
                        RunFleetScanLocally(scan, exception);
                    },
                    out ticket))
            {
                _activeFleetScanTicket = ticket;
                return;
            }

            RunFleetScanLocally(scan, null);
        }

        private static void CompleteFleetScan(AmbulanceFleetScan scan)
        {
            if (!ReferenceEquals(_activeFleetScan, scan))
                return;
            _activeFleetScan = null;
            _activeFleetScanTicket = null;
        }

        private static void RunFleetScanLocally(
            AmbulanceFleetScan scan,
            Exception managerException)
        {
            if (managerException != null)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Ambulance-fleet manager request"
                    + " failed; resuming the same scan through the local"
                    + " scheduler. exception="
                    + managerException);
            }

            if (!ReferenceEquals(_activeFleetScan, scan))
                return;
            _activeFleetScanTicket = null;
            bool completed = false;
            try
            {
                completed = scan.Step();
            }
            catch (Exception exception)
            {
                completed = true;
                Debug.LogError(
                    "[CityAirMobility] Ambulance-fleet local fallback"
                    + " failed: "
                    + exception);
            }
            finally
            {
                if (completed && ReferenceEquals(_activeFleetScan, scan))
                {
                    _activeFleetScan = null;
                    _activeFleetScanTicket = null;
                }
            }
        }

        public static bool TryAdoptReadyJourney(
            ushort vehicleId,
            ref Vehicle data)
        {
            return vehicleId != 0
                   && IsCandidate(ref data)
                   && TryAdopt(vehicleId, ref data);
        }

        internal static bool RetainAfterRejectedNativePathStart(
            ushort vehicleId,
            ref Vehicle data)
        {
            return ServiceFlightLifecycleDiagnostics
                .RetainAfterRejectedPathStart(
                    vehicleId,
                    ref data,
                    ServiceFlightCategory.Ambulance);
        }

        internal static bool TryAdoptRetainedReturnWhenReady(
            ushort vehicleId,
            ref Vehicle data)
        {
            return ServiceFlightLifecycleDiagnostics
                       .IsRejectedReturnReady(
                           vehicleId,
                           ref data,
                           ServiceFlightCategory.Ambulance)
                   && TryAdopt(vehicleId, ref data);
        }

        public static bool RunManagedSimulation(
            AmbulanceAI ambulanceAi,
            ushort vehicleId,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            FlyingCarFlight flight;
            if (!FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight)
                || data.Info == null
                || !(data.Info.m_vehicleAI is AmbulanceAI)
                || flight.IsCargoDrone)
            {
                return false;
            }

            if (!CityAirMobilitySettings.AllowAmbulances
                && flight.Phase == FlyingCarPhase.Flying
                && !flight.PrimaryControlLanding)
            {
                Vector3 nearestRoad;
                if (!UniversalFlyingCarController
                        .TryResolveNearestCompatibleRoadLanding(
                            vehicleId,
                            ref data,
                            out nearestRoad)
                    || !FlyingCarFlightRegistry
                        .ForcePrimaryControlLanding(
                            vehicleId,
                            ref data,
                            nearestRoad))
                {
                    AirborneFlightPrimitives.HoldForLandingClearance(
                        vehicleId,
                        ref data);
                    return true;
                }

                Debug.LogWarning(
                    "[CityAirMobility] Ambulance flight control disabled;"
                    + " diverting active vehicle=" + vehicleId
                    + " to nearest compatible road point=" + nearestRoad
                    + ".");
                FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight);
            }

            if (flight.Phase == FlyingCarPhase.AwaitingGroundPath)
            {
                FlyingCarFlightRegistry
                    .BeginAuthoritativeRoadLandingAfterNativeArrival(
                        vehicleId,
                        ref data);
                return true;
            }
            if (flight.Phase == FlyingCarPhase.NativeGroundPathPending)
            {
                FlyingCarFlightRegistry.Clear(vehicleId);
                return false;
            }
            if (flight.Phase == FlyingCarPhase.SurfaceRoadHandoff)
            {
                return !CompleteLanding(
                    ambulanceAi,
                    vehicleId,
                    ref data);
            }
            if (flight.Phase != FlyingCarPhase.Flying)
                return false;

            if (_adapter == null)
            {
                AirborneFlightPrimitives.StabilizeGroundedFrame(
                    ref data);
                return true;
            }

            if ((data.m_flags & Vehicle.Flags.Landing) != 0)
            {
                if (!LandingTrafficController.MayAdvance(
                        vehicleId,
                        ref data,
                        flight.Destination))
                    return true;

                if (FlyingCarFlightRegistry.RunAuthoritativeLandingStep(
                        vehicleId,
                        ref data))
                {
                    bool nativeContinuationAccepted = CompleteLanding(
                        ambulanceAi,
                        vehicleId,
                        ref data);
                    return !nativeContinuationAccepted;
                }
                return true;
            }

            _adapter.m_info =
                AirborneFlightPrimitives.GetFlightProfile(
                    data.Info,
                    data.m_flags);
            UniversalFlyingCarController
                .PrepareLiveRotationForSimulation(ref data);
            _adapter.RunFlightStep(
                vehicleId,
                ref data,
                physicsLodRefPos);
            FlyingCarFlightRegistry.EnforceTakeoffColumnAfterSimulation(
                vehicleId,
                ref data);

            FlyingCarFlight updated;
            if (FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out updated)
                && updated.Phase == FlyingCarPhase.AwaitingGroundPath)
            {
                FlyingCarFlightRegistry
                    .BeginAuthoritativeRoadLandingAfterNativeArrival(
                        vehicleId,
                        ref data);
            }
            return true;
        }

        public static bool UpdateManagedFrame(
            ushort vehicleId,
            ref Vehicle data,
            ref Vehicle.Frame frameData)
        {
            if (_adapter == null
                || data.Info == null
                || !(data.Info.m_vehicleAI is AmbulanceAI)
                || !FlyingCarFlightRegistry.IsFlying(
                    vehicleId,
                    ref data))
            {
                return false;
            }

            if ((data.m_flags & Vehicle.Flags.Landing) != 0)
            {
                LevelAndPresent(ref data, ref frameData);
                return true;
            }

            _adapter.m_info =
                AirborneFlightPrimitives.GetFlightProfile(
                    data.Info,
                    data.m_flags);
            _adapter.UpdateFlightFrame(
                vehicleId,
                ref data,
                ref frameData);

            FlyingCarFlight flight;
            if (FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight))
            {
                Vector3 lastSafe;
                FlyingCarFlightRegistry.TryGetLastSafePosition(
                    vehicleId,
                    ref data,
                    out lastSafe);
                FlyingCarCollisionAvoidance.ApplyManagedFlightRules(
                    vehicleId,
                    ref data,
                    flight.Destination,
                    lastSafe,
                    ref frameData);
            }
            FlyingCarFlightRegistry.ApplyVanillaTransitionGeometry(
                vehicleId,
                ref data,
                ref frameData);
            FlyingCarFlightRegistry.RecordSafePosition(
                vehicleId,
                ref data,
                frameData.m_position);
            LevelAndPresent(ref data, ref frameData);
            return true;
        }

        public static void ReleaseVehicle(
            ushort vehicleId,
            ref Vehicle data)
        {
            ServiceFlightLifecycleDiagnostics.ObserveNativeRelease(
                vehicleId,
                ref data,
                ServiceFlightCategory.Ambulance);
            FlyingCarFlightRegistry.Clear(vehicleId);
            if (vehicleId != 0)
                JourneyTokens[vehicleId] = 0u;
        }

        public static void WritePersistentState(
            BinaryWriter writer,
            int version)
        {
            int count = 0;
            for (int i = 1; i < JourneyTokens.Length; i++)
            {
                if (JourneyTokens[i] != 0u)
                    count++;
            }
            writer.Write(count);
            for (int i = 1; i < JourneyTokens.Length; i++)
            {
                if (JourneyTokens[i] == 0u)
                    continue;
                writer.Write((ushort)i);
                writer.Write(JourneyTokens[i]);
            }
            if (version >= 15)
            {
                // The former return-reservation ledger is intentionally not
                // restored. Preserve only its schema slot.
                writer.Write(0);
            }
        }

        public static int ReadPersistentState(
            BinaryReader reader,
            int version)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count >= VehicleCapacity)
                throw new InvalidDataException(
                    "Invalid persisted ambulance-journey token count.");
            int restored = 0;
            for (int i = 0; i < count; i++)
            {
                ushort vehicleId =
                    FlyingCarFlightRegistry.ResolveLoadedVehicleId(
                        reader.ReadUInt16());
                uint token = reader.ReadUInt32();
                if (vehicleId == 0 || token == 0u)
                    continue;
                JourneyTokens[vehicleId] = token;
                restored++;
            }
            if (version >= 15)
            {
                int reservationCount = reader.ReadInt32();
                if (reservationCount < 0
                    || reservationCount >= VehicleCapacity)
                {
                    throw new InvalidDataException(
                        "Invalid persisted ambulance return-reservation count.");
                }
                for (int i = 0; i < reservationCount; i++)
                {
                    reader.ReadUInt16();
                    reader.ReadUInt16();
                    reader.ReadInt32();
                    ReadVector(reader);
                    ReadVector(reader);
                }
            }
            return restored;
        }

        private static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle());
        }

        public static void RestoreLegacyJourneyToken(
            ushort vehicleId,
            uint token)
        {
            if (vehicleId != 0 && token != 0u)
                JourneyTokens[vehicleId] = token;
        }

        public static void RemapLoadedVehicleState(
            ushort savedVehicleId,
            ushort loadedVehicleId)
        {
            if (savedVehicleId == 0
                || loadedVehicleId == 0
                || savedVehicleId == loadedVehicleId)
            {
                return;
            }
            if (JourneyTokens[loadedVehicleId] == 0u)
            {
                JourneyTokens[loadedVehicleId] =
                    JourneyTokens[savedVehicleId];
            }
            JourneyTokens[savedVehicleId] = 0u;
        }

        public static void DiscardLoadedVehicleState(ushort vehicleId)
        {
            if (vehicleId != 0)
                JourneyTokens[vehicleId] = 0u;
        }

        public static void DiscardPersistentLoadState()
        {
            Array.Clear(JourneyTokens, 0, JourneyTokens.Length);
        }

        private static bool TryAdopt(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!UniversalFlyingCarController.NewFlightAdoptionAllowed
                || !CityAirMobilitySettings.AllowAmbulances
                || !CityAirMobilityVehicleRules.MayFly(data.Info))
                return false;

            ushort target;
            uint journeyToken;
            Vector3 destination;
            if (!TryResolveDestination(
                    vehicleId,
                    ref data,
                    out target,
                    out journeyToken,
                    out destination))
            {
                Increment(ref _rejectedDestination);
                return false;
            }
            if (JourneyTokens[vehicleId] == journeyToken)
            {
                Increment(ref _rejectedDuplicate);
                return false;
            }

            Vector3 start = data.GetLastFramePosition();
            float flightDistance = Vector3.Distance(start, destination);
            float plannedDistance =
                AirborneFlightPrimitives
                    .GetPlannedRoadJourneyDistance(
                        ref data,
                        flightDistance);
            bool loadedReturn =
                (data.m_flags & Vehicle.Flags.GoingBack) != 0
                && data.m_sourceBuilding != 0
                && data.m_transferSize > 0;
            if (!loadedReturn
                && plannedDistance < MinimumPlannedRoadDistance)
            {
                Increment(ref _rejectedDistance);
                return false;
            }
            if (!FlyingCarCollisionAvoidance.IsVerticalColumnClear(start)
                || !FlyingCarCollisionAvoidance.IsVerticalColumnClear(
                    destination))
            {
                Increment(ref _rejectedColumn);
                return false;
            }
            if (!FlyingCarFlightRegistry.TryBegin(
                    vehicleId,
                    ref data,
                    destination))
            {
                Increment(ref _rejectedReservation);
                return false;
            }

            Vehicle.Flags originalFlags = data.m_flags;
            Vector4 target0 = data.m_targetPos0;
            Vector4 target1 = data.m_targetPos1;
            Vector4 target2 = data.m_targetPos2;
            Vector4 target3 = data.m_targetPos3;
            uint originalPath = data.m_path;
            Vehicle.Frame frame0 = data.m_frame0;
            Vehicle.Frame frame1 = data.m_frame1;
            Vehicle.Frame frame2 = data.m_frame2;
            Vehicle.Frame frame3 = data.m_frame3;
            Segment3 originalSegment = data.m_segment;
            try
            {
                _adapter.m_info =
                    AirborneFlightPrimitives.GetTakeoffProfile(
                        data.Info);
                if (!_adapter.BeginFlight(
                        vehicleId,
                        ref data,
                        start,
                        destination))
                {
                    throw new InvalidOperationException(
                        "Native HelicopterAI declined ambulance flight.");
                }

                data.m_flags &= ~(Vehicle.Flags.WaitingPath
                                  | Vehicle.Flags.Stopped);
                data.m_flags |= Vehicle.Flags.TakingOff;
                FlyingCarFlightRegistry
                    .ReassertTakeoffAnchorAfterInitialization(
                        vehicleId,
                        ref data);
            }
            catch (Exception exception)
            {
                Increment(ref _rejectedInitialization);
                FlyingCarFlightRegistry.Clear(vehicleId);
                UniversalFlyingCarController.RestoreFailedAdoption(
                    vehicleId, ref data, originalFlags,
                    target0, target1, target2, target3, originalPath,
                    frame0, frame1, frame2, frame3, originalSegment);
                Debug.LogError(
                    "[CityAirMobility] Ambulance controller rolled back"
                    + " vehicle=" + vehicleId + ": "
                    + exception.Message);
                return false;
            }

            JourneyTokens[vehicleId] = journeyToken;
            AirborneFlightPrimitives
                .CommitPathReplacement(
                    ref data,
                    ref originalPath);
            ServiceFlightLifecycleDiagnostics.RecordAdoption(
                vehicleId,
                ref data,
                ServiceFlightCategory.Ambulance,
                target);
            FlightSessionStatistics.Record(
                FlightSessionCategory.Ambulance);
            Increment(ref _adopted);
            CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Ambulance controller adopted vehicle="
                + vehicleId
                + " target=" + target
                + " goingBack="
                + ((data.m_flags & Vehicle.Flags.GoingBack) != 0)
                + " transferSize=" + data.m_transferSize
                + " emergency="
                + ((data.m_flags
                    & (Vehicle.Flags.Emergency1
                       | Vehicle.Flags.Emergency2)) != 0)
                + ".");
            return true;
        }

        private static bool TryResolveDestination(
            ushort vehicleId,
            ref Vehicle data,
            out ushort targetBuilding,
            out uint journeyToken,
            out Vector3 destination)
        {
            return TryResolveDestination(
                vehicleId,
                ref data,
                out targetBuilding,
                out journeyToken,
                out destination,
                false,
                false,
                Vector3.zero);
        }

        private static bool TryResolveDestination(
            ushort vehicleId,
            ref Vehicle data,
            out ushort targetBuilding,
            out uint journeyToken,
            out Vector3 destination,
            bool requireImmediateGroundClearance,
            bool hasPreferredDestination,
            Vector3 preferredDestination)
        {
            bool goingBack =
                (data.m_flags & Vehicle.Flags.GoingBack) != 0;
            targetBuilding = goingBack
                ? data.m_sourceBuilding
                : data.m_targetBuilding;
            journeyToken = 0u;
            destination = Vector3.zero;

            BuildingManager manager = BuildingManager.instance;
            int limit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_buildings.m_size,
                    manager.m_buildings.m_buffer.Length);
            if (targetBuilding == 0 || targetBuilding >= limit)
                return false;

            ref Building building =
                ref manager.m_buildings.m_buffer[targetBuilding];
            BuildingAI buildingAi = building.Info == null
                ? null
                : building.Info.m_buildingAI;
            if (buildingAi == null)
                return false;

            Randomizer randomizer = new Randomizer(vehicleId);
            Vector3 facing;
            buildingAi.CalculateUnspawnPosition(
                targetBuilding,
                ref building,
                ref randomizer,
                data.Info,
                out destination,
                out facing);
            Vector3 clearDestination = Vector3.zero;
            bool resolved = destination != Vector3.zero
                && (hasPreferredDestination
                    ? CargoDroneDispatchContext
                        .TryRetainOrResolveRoadMarginTargetPosition(
                            destination,
                            targetBuilding,
                            vehicleId,
                            ref data,
                            preferredDestination,
                            out clearDestination)
                    : CargoDroneDispatchContext
                        .TryResolveServiceLandingZoneTargetPosition(
                            destination,
                            targetBuilding,
                            vehicleId,
                            ref data,
                            requireImmediateGroundClearance,
                            out clearDestination));
            if (!resolved)
            {
                return false;
            }
            destination = clearDestination;
            journeyToken = CreateJourneyToken(
                data.m_sourceBuilding,
                targetBuilding,
                goingBack);
            return journeyToken != 0u;
        }

        internal static bool TryResolveCurrentRoadsideDestination(
            ushort vehicleId,
            ref Vehicle data,
            out Vector3 destination)
        {
            return TryResolveCurrentRoadsideDestination(
                vehicleId,
                ref data,
                false,
                Vector3.zero,
                out destination);
        }

        internal static bool RequestForcedRecoveryContinuation(
            ushort vehicleId,
            ref Vehicle data)
        {
            AmbulanceAI ambulanceAi = data.Info == null
                ? null
                : data.Info.m_vehicleAI as AmbulanceAI;
            return ambulanceAi != null
                   && StartPathFind != null
                   && StartPathFind(ambulanceAi, vehicleId, ref data);
        }

        internal static bool TryResolveCurrentRoadsideDestination(
            ushort vehicleId,
            ref Vehicle data,
            bool hasPreferredDestination,
            Vector3 preferredDestination,
            out Vector3 destination)
        {
            ushort ignoredTarget;
            uint ignoredJourneyToken;
            return TryResolveDestination(
                vehicleId,
                ref data,
                out ignoredTarget,
                out ignoredJourneyToken,
                out destination,
                false,
                hasPreferredDestination,
                preferredDestination);
        }

        private static bool CompleteLanding(
            AmbulanceAI ambulanceAi,
            ushort vehicleId,
            ref Vehicle data)
        {
            Vector3 touchdown = data.GetLastFramePosition();
            if (!CargoDroneDispatchContext
                    .IsTerrainSupportedRoadMargin(touchdown))
            {
                Vector3 supportedDestination;
                FlyingCarFlight landingFlight;
                bool forcedPrimaryLanding =
                    FlyingCarFlightRegistry.TryGet(
                        vehicleId,
                        ref data,
                        out landingFlight)
                    && landingFlight.PrimaryControlLanding;
                bool resolved = forcedPrimaryLanding
                    ? UniversalFlyingCarController
                        .TryResolveNearestCompatibleRoadLanding(
                            vehicleId,
                            ref data,
                            out supportedDestination)
                    : TryResolveCurrentRoadsideDestination(
                        vehicleId,
                        ref data,
                        out supportedDestination);
                if (resolved
                    && (supportedDestination - touchdown).sqrMagnitude > 1f
                    && FlyingCarFlightRegistry
                        .TryRedirectUnsupportedRoadLanding(
                            vehicleId,
                            ref data,
                            supportedDestination))
                {
                    Debug.LogWarning(
                        "[CityAirMobility] Redirected unsupported ambulance"
                        + " touchdown before vanilla handback vehicle="
                        + vehicleId + ".");
                    return false;
                }

                AirborneFlightPrimitives.HoldForLandingClearance(
                    vehicleId,
                    ref data);
                Debug.LogWarning(
                    "[CityAirMobility] Retained airborne ambulance ownership"
                    + " because no terrain-supported vanilla handback exists"
                    + " vehicle=" + vehicleId + ".");
                return false;
            }

            AirborneFlightPrimitives.RestoreNativeFlightFlags(ref data);
            AirborneFlightPrimitives.StabilizeGroundedFrame(ref data);
            Vector4 grounded = data.GetLastFramePosition();
            data.m_targetPos0 = grounded;
            data.m_targetPos1 = grounded;
            data.m_targetPos2 = grounded;
            data.m_targetPos3 = grounded;
            ServiceFlightLifecycleDiagnostics.RecordTouchdown(
                vehicleId,
                ref data,
                ServiceFlightCategory.Ambulance);

            FlyingCarFlightRegistry.Clear(vehicleId);
            data.m_flags &= ~Vehicle.Flags.Stopped;
            bool accepted =
                StartPathFind != null
                && StartPathFind(ambulanceAi, vehicleId, ref data);
            if (!accepted)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Grounded ambulance vehicle="
                    + vehicleId
                    + " declined its one native continuation request; CAM"
                    + " has ended ownership and will not retry, reland or"
                    + " suppress release.");
            }
            CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Ambulance vehicle=" + vehicleId
                + " returned to AmbulanceAI continuationAccepted="
                + accepted + ".");
            return accepted;
        }

        private static bool IsCandidate(ref Vehicle data)
        {
            bool loadedReturn =
                (data.m_flags & Vehicle.Flags.GoingBack) != 0
                && data.m_sourceBuilding != 0
                && data.m_transferSize > 0;
            Vehicle.Flags blocked = BlockedFlags;
            if (loadedReturn)
            {
                blocked &= ~(Vehicle.Flags.Stopped
                             | Vehicle.Flags.Leaving);
            }
            return CityAirMobilitySettings.AllowAmbulances
                   && (data.m_flags
                       & (Vehicle.Flags.Created
                          | Vehicle.Flags.Spawned))
                      == (Vehicle.Flags.Created
                          | Vehicle.Flags.Spawned)
                   && data.Info != null
                   && data.Info.m_vehicleAI is AmbulanceAI
                   && CityAirMobilityVehicleRules.MayFly(data.Info)
                   && data.m_path != 0u
                   && (data.m_targetBuilding != 0
                       || ((data.m_flags
                            & Vehicle.Flags.GoingBack) != 0
                           && data.m_sourceBuilding != 0))
                   && (data.m_flags & blocked) == 0
                   && data.m_trailingVehicle == 0;
        }

        private static void LevelAndPresent(
            ref Vehicle data,
            ref Vehicle.Frame frame)
        {
            UniversalFlyingCarController.ApplyVisualBank(ref frame);
            frame.m_swayPosition.x = 0f;
            frame.m_swayPosition.z = 0f;
            if ((data.m_flags
                 & (Vehicle.Flags.Emergency1
                    | Vehicle.Flags.Emergency2)) != 0)
            {
                frame.m_blinkState = 10f;
            }
        }

        private static uint CreateJourneyToken(
            ushort source,
            ushort target,
            bool goingBack)
        {
            unchecked
            {
                uint token = 2166136261u;
                token = (token ^ source) * 16777619u;
                token = (token ^ target) * 16777619u;
                token =
                    (token ^ (goingBack ? 1u : 0u))
                    * 16777619u;
                return token == 0u ? 1u : token;
            }
        }

        private static void ResetDiagnostics()
        {
            _adopted = 0;
            _rejectedDestination = 0;
            _rejectedDuplicate = 0;
            _rejectedDistance = 0;
            _rejectedColumn = 0;
            _rejectedReservation = 0;
            _rejectedInitialization = 0;
        }

        private static void Increment(ref int counter)
        {
            if (counter < int.MaxValue)
                counter++;
        }

        private sealed class AmbulanceFleetScan
        {
            private readonly VehicleManager _manager;
            private readonly int _vehicleLimit;
            private readonly int _destinationRejectStart;
            private readonly int _duplicateRejectStart;
            private readonly int _distanceRejectStart;
            private readonly int _columnRejectStart;
            private readonly int _reservationRejectStart;
            private readonly int _initializationRejectStart;

            private int _vehicleIndex = 1;
            private int _spawned;
            private int _active;
            private int _ready;
            private int _adoptedThisScan;
            private int _groundOnlyModels;
            private int _waitingTarget;
            private int _waitingLoading;
            private int _waitingPath;
            private int _stopped;
            private int _arriving;
            private int _leaving;

            public AmbulanceFleetScan(
                VehicleManager manager,
                int vehicleLimit)
            {
                _manager = manager;
                _vehicleLimit = vehicleLimit;
                _destinationRejectStart = _rejectedDestination;
                _duplicateRejectStart = _rejectedDuplicate;
                _distanceRejectStart = _rejectedDistance;
                _columnRejectStart = _rejectedColumn;
                _reservationRejectStart = _rejectedReservation;
                _initializationRejectStart = _rejectedInitialization;
            }

            public bool Step()
            {
                if (!FlyingCarFlightRegistry.LevelActive)
                    return true;

                int remaining = ScanBatchSize;
                int adoptionsRemaining = MaximumAdoptionsPerStep;
                while (_vehicleIndex < _vehicleLimit && remaining-- > 0)
                {
                    ushort vehicleId = (ushort)_vehicleIndex;
                    ref Vehicle data =
                        ref _manager.m_vehicles.m_buffer[vehicleId];
                    _vehicleIndex++;

                    if (!IsSpawnedAmbulance(ref data))
                        continue;

                    _spawned++;
                    CountNativeState(ref data);
                    if (!CityAirMobilityVehicleRules.MayFly(data.Info))
                        _groundOnlyModels++;

                    FlyingCarFlight flight;
                    if (FlyingCarFlightRegistry.TryGet(
                            vehicleId,
                            ref data,
                            out flight)
                        && !flight.IsCargoDrone)
                    {
                        _active++;
                        continue;
                    }

                    if (!IsCandidate(ref data))
                        continue;

                    _ready++;
                    if (adoptionsRemaining > 0
                        && TryAdopt(vehicleId, ref data))
                    {
                        _adoptedThisScan++;
                        adoptionsRemaining--;
                    }
                }

                if (_vehicleIndex < _vehicleLimit)
                    return false;

                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Ambulance controller scan:"
                    + " spawned=" + _spawned
                    + " active=" + _active
                    + " ready=" + _ready
                    + " adopted=" + _adoptedThisScan
                    + " adoptedSinceLoad=" + _adopted
                    + " groundOnlyModels=" + _groundOnlyModels
                    + " waitingTarget=" + _waitingTarget
                    + " waitingLoading=" + _waitingLoading
                    + " waitingPath=" + _waitingPath
                    + " stopped=" + _stopped
                    + " arriving=" + _arriving
                    + " leaving=" + _leaving
                    + " rejectDestination="
                    + Delta(_rejectedDestination, _destinationRejectStart)
                    + " rejectDuplicate="
                    + Delta(_rejectedDuplicate, _duplicateRejectStart)
                    + " rejectDistance="
                    + Delta(_rejectedDistance, _distanceRejectStart)
                    + " rejectColumn="
                    + Delta(_rejectedColumn, _columnRejectStart)
                    + " rejectReservation="
                    + Delta(_rejectedReservation, _reservationRejectStart)
                    + " rejectInitialization="
                    + Delta(
                        _rejectedInitialization,
                        _initializationRejectStart)
                    + " lifecycleContainment=per-vehicle"
                    + " scanOwner=Scratchy's Scan Manager.");
                return true;
            }

            private void CountNativeState(ref Vehicle data)
            {
                Vehicle.Flags flags = data.m_flags;
                if ((flags & Vehicle.Flags.WaitingTarget) != 0)
                    _waitingTarget++;
                if ((flags & Vehicle.Flags.WaitingLoading) != 0)
                    _waitingLoading++;
                if ((flags & Vehicle.Flags.WaitingPath) != 0)
                    _waitingPath++;
                if ((flags & Vehicle.Flags.Stopped) != 0)
                    _stopped++;
                if ((flags & Vehicle.Flags.Arriving) != 0)
                    _arriving++;
                if ((flags & Vehicle.Flags.Leaving) != 0)
                    _leaving++;
            }

            private static int Delta(int current, int start)
            {
                return current >= start
                    ? current - start
                    : int.MaxValue - start + current;
            }
        }

        private static bool IsSpawnedAmbulance(ref Vehicle data)
        {
            return (data.m_flags
                    & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                   == (Vehicle.Flags.Created | Vehicle.Flags.Spawned)
                   && data.Info != null
                   && data.Info.m_vehicleAI is AmbulanceAI;
        }

        private static AmbulanceStartPathFindDelegate
            CreateStartPathFindDelegate()
        {
            MethodInfo method = typeof(AmbulanceAI).GetMethod(
                "StartPathFind",
                BindingFlags.Instance
                | BindingFlags.Public
                | BindingFlags.NonPublic,
                null,
                new[] {
                    typeof(ushort),
                    typeof(Vehicle).MakeByRefType()
                },
                null);
            return method == null
                ? null
                : (AmbulanceStartPathFindDelegate)
                    Delegate.CreateDelegate(
                        typeof(AmbulanceStartPathFindDelegate),
                        null,
                        method);
        }

        private delegate bool AmbulanceStartPathFindDelegate(
            AmbulanceAI ai,
            ushort vehicleId,
            ref Vehicle data);
    }
}
