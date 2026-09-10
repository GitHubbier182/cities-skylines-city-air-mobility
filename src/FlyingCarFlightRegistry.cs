using ColossalFramework;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CityAirMobility
{
    internal enum FlyingCarPhase : byte
    {
        None,
        Flying,
        AwaitingGroundPath,
        NativeGroundPathPending,
        SurfaceRoadHandoff
    }

    internal enum PersistedFlyingVehicleKind : byte
    {
        Unknown,
        PassengerCar,
        Ambulance,
        PoliceCar,
        Hearse,
        CargoDrone
    }

    internal struct FlyingCarFlight
    {
        public FlyingCarPhase Phase;
        public bool IsCargoDrone;
        public float CargoAltitudeOffset;
        public Vector3 CargoTouchdownPosition;
        public bool CargoTrafficMarginApplied;
        public string LandingWaitReason; // Transient diagnostic, not persisted.
        // A cargo flight that violates the bounded movement-progress contract
        // lands under the existing primary-control shutdown controller and is
        // then released instead of completing or continuing its transaction.
        // This owner survives a save made during the recovery landing.
        public bool CargoAbortAfterTouchdown;
        // Only the native HelicopterAI arrival callback may establish this
        // boundary. Vehicle.Flags.Landing is an internal approach state and
        // does not transfer horizontal movement or frame ownership to CAM.
        public bool CargoNativeArrivalConfirmed;
        public bool PassengerTrafficStepApplied;
        public byte PassengerLandingRelocationCount;
        public byte LandingBlockedAttemptCount;
        public uint CitizenUnits;
        public int PrefabIndex;
        public Vector3 Destination;
        public bool LandingReservationCommitted;
        public uint RetryFrame;
        public byte GroundPathFailureCount;
        public float StableAltitude;
        public Vehicle.Flags StableAltitudePhase;
        public bool HasStableAltitude;
        public bool WaitingForLandingClearance;
        public uint LandingClearanceWaitStartFrame;
        public bool LandingQueueRegistered;
        public uint LandingQueueArrivalFrame;
        public Vector3 LandingQueueAreaAnchor;
        public uint LandingAlternativeRetryFrame;
        public Vector3 LastSafePosition;
        public bool HasLastSafePosition;
        public Vector3 TakeoffPosition;
        public bool TakeoffReleased;
        public uint TakeoffReleaseFrame;
        public float LandingApproachAltitude;
        public bool HasLandingApproachAltitude;
        public bool LandingColumnAligning;
        public Vector3 LandingColumnAlignmentPosition;
        public uint LandingColumnAlignmentFrame;
        public bool VerticalLandingCommitted;
        public uint LandingDescentFrame;
        public float LandingDescentAltitude;
        public Vector3 RoadHandoffOrigin;
        public Vector3 RoadHandoffLastPosition;
        public float RoadHandoffRoadAltitude;
        public bool HasRoadHandoffRoadAltitude;
        public float RoadHandoffMaximumDistanceSqr;
        public uint RoadHandoffUntilFrame;
        // Schema-15 compatibility only. The rejected grounded handoff owner
        // is not active; these fields are read and written solely so saves
        // made by builds 40-68 remain structurally readable.
        public Vector3 ReservedRoadHandoffPosition;
        public bool HasReservedRoadHandoffPosition;
        public bool ForcedRecoveryLanding;
        public bool PrimaryControlLanding;
    }

    internal static class FlyingCarFlightRegistry
    {
        private struct PendingLoadedFlight
        {
            public bool Active;
            public FlyingCarFlight Flight;
            public PersistedFlyingVehicleKind Kind;
            public Vehicle.Flags FlightFlags;
            public ushort SourceBuilding;
            public ushort TargetBuilding;
            public ushort TransferSize;
            public bool RequiresRoadsideDestinationMigration;
            public bool AllowLegacyRelink;
        }

        private const int VehicleCapacity = 65536;
        private const int MaximumCargoRehydrationPasses = 3;
        private const int MaximumPriorityReconciliationsPerFrame = 4;
        private const float LegacyFrameRelinkDistanceSqr = 4f;
        private const float LandingReservationRadius = 12f;
        private const float LandingReservationRadiusSqr =
            LandingReservationRadius * LandingReservationRadius;
        private const float LandingReservationCellSize =
            LandingReservationRadius;
        private const float LandingHorizontalUnitsPerSimulationFrame =
            50f / 60f;
        private const float PrimaryShutdownHorizontalUnitsPerSimulationFrame =
            300f / 60f;
        // CAM displays one native velocity unit as 8 km/h; authoritative
        // movement advances that velocity over 16 simulation frames.
        internal const float CancellationFrameSpeed = 600f * 1.609344f / 8f;
        private const float CancellationUnitsPerSimulationFrame =
            CancellationFrameSpeed / 16f;
        private const float RelocatedLandingMaximumHorizontalSpeed = 10f;
        private const float RelocatedLandingMinimumHorizontalSpeed = 2f;
        private const float RelocatedLandingDistanceResponse = 0.75f;
        private const float LandingYawDegreesPerSimulationFrame =
            90f / 60f;
        private const float PrimaryShutdownYawDegreesPerSimulationFrame =
            360f / 60f;
        private const float RelocatedLandingYawDegreesPerSimulationFrame =
            45f / 60f;
        private const float LandingMovementHeadingToleranceDegrees = 10f;
        internal const float AuthoritativeLandingVerticalSpeed = 25f;
        internal const float AuthoritativeEndpointFrameSpeed =
            AuthoritativeLandingVerticalSpeed * 16f / 60f;
        private const float LandingVerticalUnitsPerSimulationFrame =
            AuthoritativeLandingVerticalSpeed / 60f;
        private const float PrimaryShutdownVerticalSpeed = 120f;
        private const float PrimaryShutdownVerticalUnitsPerSimulationFrame =
            PrimaryShutdownVerticalSpeed / 60f;
        internal const float LandingSafeHoldingHeight = 15f;
        private const float LandingQueueAreaRadius = 24f;
        private const float LandingQueueAreaRadiusSqr =
            LandingQueueAreaRadius * LandingQueueAreaRadius;
        private const uint LandingAlternativeRetryIntervalFrames = 120u;
        private const uint LandingClearanceStabilityFrames = 64u;
        private const uint GroundContinuationRetryIntervalFrames = 32u;
        private const float NativeRoadHandoffMovementSqr = 0.25f;
        private const float SurfaceRoadHandoffUnitsPerFrame = 8f / 60f;
        private const byte MaximumPassengerLandingRelocations = 3;
        private const uint MaximumLandingFrameDelta = 16u;
        private const float TouchdownTolerance = 0.01f;
        private const Vehicle.Flags NativeFlightFlags =
            Vehicle.Flags.TakingOff
            | Vehicle.Flags.Flying
            | Vehicle.Flags.Landing;
        private static readonly FlyingCarFlight[] Flights = new FlyingCarFlight[VehicleCapacity];
        private static readonly PendingLoadedFlight[] PendingLoadedFlights =
            new PendingLoadedFlight[VehicleCapacity];
        private static readonly ushort[] LoadedVehicleIdRemaps =
            new ushort[VehicleCapacity];
        private static readonly byte[] PendingReconciliationAttempts =
            new byte[VehicleCapacity];
        private static readonly bool[] PersistentNativeFlagsCaptured =
            new bool[VehicleCapacity];
        private static readonly Vehicle.Flags[] PersistentNativeFlags =
            new Vehicle.Flags[VehicleCapacity];
        private static readonly ushort[] LandingQueueVehicleIds =
            new ushort[VehicleCapacity];
        private static readonly int[] LandingQueueIndexPlusOne =
            new int[VehicleCapacity];
        private static readonly Dictionary<long, List<ushort>>
            LandingReservationCells =
                new Dictionary<long, List<ushort>>();
        private static readonly long[] LandingReservationCellKeys =
            new long[VehicleCapacity];
        private static readonly bool[] LandingReservationIndexed =
            new bool[VehicleCapacity];
        private static int _landingQueueCount;
        private static bool _levelActive;
        private static bool _persistentBindingTransactionActive;
        private static int _pendingLoadedFlightCount;
        private static int _priorityPendingFlightCount;
        private static int _pendingReconciliationCursor = 1;

        public static bool LevelActive
        {
            get { return _levelActive; }
        }

        public static int PendingLoadedFlightCount
        {
            get { return _pendingLoadedFlightCount; }
        }

        public static int PriorityPendingFlightCount
        {
            get { return _priorityPendingFlightCount; }
        }

        // Called only from the simulation thread. This is a read-only view of
        // exact live registry identities and owns no lifecycle decision.
        public static ActiveFlightPopulationSnapshot CaptureActivePopulation(
            System.Text.StringBuilder cancellationDetails = null)
        {
            ActiveFlightPopulationSnapshot snapshot =
                default(ActiveFlightPopulationSnapshot);
            VehicleManager manager = VehicleManager.instance;
            int liveLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_vehicles.m_size,
                    manager.m_vehicles.m_buffer.Length);
            for (int vehicleIndex = 1;
                 vehicleIndex < liveLimit;
                 vehicleIndex++)
            {
                ref Vehicle data =
                    ref manager.m_vehicles.m_buffer[vehicleIndex];
                VehicleInfo info = data.Info;
                bool inService =
                    (data.m_flags
                     & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                    == (Vehicle.Flags.Created | Vehicle.Flags.Spawned)
                    && info != null;
                if (inService)
                {
                    if (info.m_vehicleAI is AmbulanceAI)
                        snapshot.AmbulancesInService++;
                    else if (info.m_vehicleAI is HearseAI)
                        snapshot.HearsesInService++;
                    else if (CityAirMobilityVehicleRules
                                 .IsPrisonerTransport(info))
                        snapshot.PrisonerTransportInService++;
                    else if (info.m_vehicleAI is PoliceCarAI)
                        snapshot.PoliceCarsInService++;
                }

                FlyingCarFlight flight = Flights[vehicleIndex];
                if (flight.Phase == FlyingCarPhase.None)
                    continue;

                if (flight.Phase != FlyingCarPhase.Flying)
                    continue;

                if ((data.m_flags & Vehicle.Flags.Created) == 0
                    || info == null
                    || flight.PrefabIndex != info.m_prefabDataIndex)
                {
                    snapshot.Unclassified++;
                    continue;
                }

                if (cancellationDetails != null
                    && !CityAirMobilitySettings.IsPrimaryFlightControlEnabled(info))
                {
                    cancellationDetails.Append(" [vehicle=").Append(vehicleIndex)
                        .Append(" ai=").Append(info.m_vehicleAI.GetType().Name)
                        .Append(" primaryLanding=").Append(flight.PrimaryControlLanding)
                        .Append(" waitingClearance=").Append(flight.WaitingForLandingClearance)
                        .Append(" committed=").Append(flight.VerticalLandingCommitted)
                        .Append(" gate=").Append(flight.LandingWaitReason ?? "none")
                        .Append(" cargoMarginApplied=").Append(flight.CargoTrafficMarginApplied)
                        .Append(" position=").Append(data.GetLastFramePosition())
                        .Append(" destination=").Append(GetLandingAnchor(flight))
                        .Append(']');
                }

                if (flight.IsCargoDrone
                    || CargoDronePrefab.IsDedicated(info))
                {
                    string size = CargoDronePrefab.GetPhysicalSizeName(
                        info,
                        data.m_transferSize);
                    if (size == "small")
                        snapshot.CargoSmall++;
                    else if (size == "medium")
                        snapshot.CargoMedium++;
                    else
                        snapshot.CargoLarge++;
                }
                else if (info.m_vehicleAI is AmbulanceAI)
                    snapshot.Ambulance++;
                else if (info.m_vehicleAI is HearseAI)
                    snapshot.Hearse++;
                else if (CityAirMobilityVehicleRules.IsPrisonerTransport(info))
                    snapshot.PrisonerTransport++;
                else if (info.m_vehicleAI is PoliceCarAI)
                    snapshot.Police++;
                else if (info.m_vehicleAI is PassengerCarAI)
                    snapshot.Passenger++;
                else
                    snapshot.Unclassified++;
            }
            return snapshot;
        }

        public static void DiscardPersistentLoadState()
        {
            ClearAll();
        }

        public static void BeginPersistentBindingTransaction()
        {
            System.Array.Clear(
                PersistentNativeFlagsCaptured,
                0,
                PersistentNativeFlagsCaptured.Length);
            _persistentBindingTransactionActive = true;
        }

        public static void CommitPersistentBindingTransaction()
        {
            _persistentBindingTransactionActive = false;
            System.Array.Clear(
                PersistentNativeFlagsCaptured,
                0,
                PersistentNativeFlagsCaptured.Length);
        }

        public static void RollBackPersistentBindingTransaction()
        {
            _persistentBindingTransactionActive = false;
            VehicleManager manager = VehicleManager.instance;
            int liveLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_vehicles.m_size,
                    manager.m_vehicles.m_buffer.Length);
            for (int index = 1; index < liveLimit; index++)
            {
                if (!PersistentNativeFlagsCaptured[index])
                    continue;
                manager.m_vehicles.m_buffer[index].m_flags =
                    PersistentNativeFlags[index];
            }
            System.Array.Clear(
                PersistentNativeFlagsCaptured,
                0,
                PersistentNativeFlagsCaptured.Length);
        }

        public static void BeginLevel()
        {
            ClearAll();
            FlightDiscontinuityDiagnostics.Reset();
            _levelActive = true;
        }

        public static void EndLevel()
        {
            _levelActive = false;
            ClearAll();
            FlightDiscontinuityDiagnostics.Reset();
        }

        public static bool TryBegin(ushort vehicleId, ref Vehicle data, Vector3 destination)
        {
            return TryBegin(vehicleId, ref data, destination, false);
        }

        public static bool TryBegin(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 destination,
            bool isCargoDrone,
            float cargoAltitudeOffset = 0f)
        {
            return TryBegin(
                vehicleId,
                ref data,
                destination,
                isCargoDrone,
                cargoAltitudeOffset,
                destination);
        }

        public static bool TryBegin(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 destination,
            bool isCargoDrone,
            float cargoAltitudeOffset,
            Vector3 cargoTouchdownPosition)
        {
            return TryBegin(
                vehicleId,
                ref data,
                destination,
                isCargoDrone,
                cargoAltitudeOffset,
                cargoTouchdownPosition,
                0);
        }

        private static bool TryBegin(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 destination,
            bool isCargoDrone,
            float cargoAltitudeOffset,
            Vector3 cargoTouchdownPosition,
            ushort ignoredReservationVehicleId,
            bool bypassReservation = false)
        {
            if (!_levelActive || vehicleId == 0 || data.Info == null)
                return false;
            Vector3 reservationPosition = isCargoDrone
                ? cargoTouchdownPosition
                : destination;
            if (!bypassReservation
                && IsLandingReserved(
                    reservationPosition,
                    ignoredReservationVehicleId))
                return false;

            Flights[vehicleId] = new FlyingCarFlight
            {
                Phase = FlyingCarPhase.Flying,
                IsCargoDrone = isCargoDrone,
                CargoAltitudeOffset = cargoAltitudeOffset,
                CargoTouchdownPosition = cargoTouchdownPosition,
                CargoTrafficMarginApplied = false,
                CargoNativeArrivalConfirmed = false,
                PassengerTrafficStepApplied = false,
                PassengerLandingRelocationCount = 0,
                LandingBlockedAttemptCount = 0,
                CitizenUnits = data.m_citizenUnits,
                PrefabIndex = data.Info.m_prefabDataIndex,
                Destination = destination,
                LandingReservationCommitted = true,
                RetryFrame = 0u,
                GroundPathFailureCount = 0,
                StableAltitude = data.GetLastFramePosition().y,
                StableAltitudePhase = Vehicle.Flags.TakingOff,
                HasStableAltitude = true,
                WaitingForLandingClearance = false,
                LandingClearanceWaitStartFrame = 0u,
                LandingQueueRegistered = false,
                LandingQueueArrivalFrame = 0u,
                LandingQueueAreaAnchor = Vector3.zero,
                LandingAlternativeRetryFrame = 0u,
                LastSafePosition = data.GetLastFramePosition(),
                HasLastSafePosition = true,
                TakeoffPosition = data.GetLastFramePosition(),
                TakeoffReleased = false,
                TakeoffReleaseFrame = 0u,
                LandingApproachAltitude = 0f,
                HasLandingApproachAltitude = false,
                LandingColumnAligning = false,
                LandingColumnAlignmentPosition = Vector3.zero,
                LandingColumnAlignmentFrame = 0u,
                VerticalLandingCommitted = false,
                LandingDescentFrame = 0u,
                LandingDescentAltitude = 0f,
                RoadHandoffOrigin = Vector3.zero,
                RoadHandoffLastPosition = Vector3.zero,
                RoadHandoffRoadAltitude = 0f,
                HasRoadHandoffRoadAltitude = false,
                RoadHandoffMaximumDistanceSqr = 0f,
                RoadHandoffUntilFrame = 0u
            };
            TrackLandingReservation(vehicleId, Flights[vehicleId]);
            return true;
        }

        public static bool TryRestoreLoadedFlight(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 destination)
        {
            if (!TryBegin(
                    vehicleId,
                    ref data,
                    destination,
                    false,
                    0f,
                    destination,
                    vehicleId))
                return false;

            FlyingCarFlight flight = Flights[vehicleId];
            Vector3 savedPosition = data.GetLastFramePosition();
            Vehicle.Flags savedTransition =
                data.m_flags
                & (Vehicle.Flags.TakingOff | Vehicle.Flags.Landing);
            flight.TakeoffPosition = savedPosition;
            flight.TakeoffReleased =
                (data.m_flags & Vehicle.Flags.TakingOff) == 0;
            flight.TakeoffReleaseFrame = 0u;
            flight.LastSafePosition = savedPosition;
            flight.HasLastSafePosition = true;
            flight.StableAltitude = savedPosition.y;
            flight.StableAltitudePhase = savedTransition;
            flight.HasStableAltitude = true;
            flight.HasLandingApproachAltitude = false;
            flight.LandingColumnAligning = false;
            flight.VerticalLandingCommitted = false;
            Flights[vehicleId] = flight;
            TrackLandingReservation(vehicleId, flight);
            return true;
        }

        public static bool TryForceRestoreRecoveryFlight(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 destination)
        {
            if (!TryBegin(
                    vehicleId,
                    ref data,
                    destination,
                    false,
                    0f,
                    destination,
                    vehicleId,
                    true))
            {
                return false;
            }

            FlyingCarFlight flight = Flights[vehicleId];
            Vector3 savedPosition = data.GetLastFramePosition();
            flight.TakeoffPosition = savedPosition;
            flight.TakeoffReleased = true;
            flight.TakeoffReleaseFrame = 0u;
            flight.LastSafePosition = savedPosition;
            flight.HasLastSafePosition = true;
            flight.StableAltitude = savedPosition.y;
            flight.StableAltitudePhase = Vehicle.Flags.Landing;
            flight.HasStableAltitude = true;
            flight.HasLandingApproachAltitude = false;
            flight.LandingColumnAligning = false;
            flight.VerticalLandingCommitted = false;
            flight.ForcedRecoveryLanding = true;
            Flights[vehicleId] = flight;
            TrackLandingReservation(vehicleId, flight);
            return true;
        }

        public static bool ForceRecoveryTouchdown(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || !flight.ForcedRecoveryLanding)
            {
                return false;
            }

            Vector3 touchdown = GetLandingAnchor(flight);
            Vehicle.Frame frame = data.GetLastFrameData();
            Vector3 previousPosition = frame.m_position;
            frame.m_position = touchdown;
            frame.m_velocity = Vector3.zero;
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_rotation =
                UniversalFlyingCarController.LevelFlightRotation(
                    frame.m_rotation);
            frame.m_steerAngle = 0f;
            data.m_frame0 = frame;
            data.m_frame1 = frame;
            data.m_frame2 = frame;
            data.m_frame3 = frame;
            data.SetFrameData(CurrentFrame, frame);
            SetSegmentFromFrame(ref data, ref frame);
            RelocateSpawnedVehicleGrid(
                vehicleId,
                ref data,
                previousPosition,
                touchdown);

            data.m_flags &= ~(Vehicle.Flags.TakingOff
                              | Vehicle.Flags.Flying
                              | Vehicle.Flags.Landing
                              | Vehicle.Flags.WaitingPath
                              | Vehicle.Flags.WaitingSpace
                              | Vehicle.Flags.Stopped);
            flight.Phase = FlyingCarPhase.AwaitingGroundPath;
            flight.VerticalLandingCommitted = true;
            flight.LandingDescentAltitude = touchdown.y;
            flight.LastSafePosition = touchdown;
            flight.HasLastSafePosition = true;
            flight.RetryFrame = CurrentFrame + 1u;
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool ForceGroundNativeVehicle(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 touchdown)
        {
            if (vehicleId == 0
                || data.Info == null
                || !UniversalFlyingCarController.IsFinitePositionForRecovery(
                    touchdown))
            {
                return false;
            }

            Vehicle.Frame frame = data.GetLastFrameData();
            Vector3 previousPosition = frame.m_position;
            frame.m_position = touchdown;
            frame.m_velocity = Vector3.zero;
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_rotation =
                UniversalFlyingCarController.LevelFlightRotation(
                    frame.m_rotation);
            frame.m_steerAngle = 0f;
            data.m_frame0 = frame;
            data.m_frame1 = frame;
            data.m_frame2 = frame;
            data.m_frame3 = frame;
            data.SetFrameData(CurrentFrame, frame);
            SetSegmentFromFrame(ref data, ref frame);
            RelocateSpawnedVehicleGrid(
                vehicleId,
                ref data,
                previousPosition,
                touchdown);

            data.m_flags &= ~(Vehicle.Flags.TakingOff
                              | Vehicle.Flags.Flying
                              | Vehicle.Flags.Landing
                              | Vehicle.Flags.WaitingPath
                              | Vehicle.Flags.WaitingSpace
                              | Vehicle.Flags.Stopped
                              | Vehicle.Flags.Parking
                              | Vehicle.Flags.Arriving
                              | Vehicle.Flags.Leaving);
            Vector4 grounded = touchdown;
            data.m_targetPos0 = grounded;
            data.m_targetPos1 = grounded;
            data.m_targetPos2 = grounded;
            data.m_targetPos3 = grounded;
            Clear(vehicleId);
            return true;
        }

        public static void RestoreLoadedSnapshot(
            ushort vehicleId,
            ref Vehicle data,
            FlyingCarFlight flight)
        {
            if (!_levelActive
                || vehicleId == 0
                || flight.Phase == FlyingCarPhase.None
                || (data.m_flags & Vehicle.Flags.Created) == 0
                || data.Info == null
                || flight.CitizenUnits != data.m_citizenUnits
                || flight.PrefabIndex != data.Info.m_prefabDataIndex)
            {
                return;
            }

            Flights[vehicleId] = flight;
            TrackLandingReservation(vehicleId, flight);
        }

        public static void WritePersistentState(
            BinaryWriter writer,
            int version)
        {
            VehicleManager manager = VehicleManager.instance;
            int liveLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_vehicles.m_size,
                    manager.m_vehicles.m_buffer.Length);
            int count = 0;
            for (int i = 1; i < VehicleCapacity; i++)
            {
                if (Flights[i].Phase != FlyingCarPhase.None
                    || PendingLoadedFlights[i].Active)
                    count++;
            }
            writer.Write(count);
            for (int i = 1; i < VehicleCapacity; i++)
            {
                FlyingCarFlight flight = Flights[i];
                PendingLoadedFlight pending =
                    PendingLoadedFlights[i];
                if (flight.Phase == FlyingCarPhase.None
                    && pending.Active)
                {
                    flight = pending.Flight;
                }
                if (flight.Phase == FlyingCarPhase.None)
                    continue;
                writer.Write((ushort)i);
                writer.Write((byte)flight.Phase);
                writer.Write(flight.IsCargoDrone);
                writer.Write(flight.CargoAltitudeOffset);
                WriteVector(writer, flight.CargoTouchdownPosition);
                writer.Write(flight.CargoTrafficMarginApplied);
                writer.Write(flight.CitizenUnits);
                writer.Write(flight.PrefabIndex);
                WriteVector(writer, flight.Destination);
                writer.Write(flight.RetryFrame);
                writer.Write(flight.GroundPathFailureCount);
                writer.Write(flight.StableAltitude);
                writer.Write((uint)flight.StableAltitudePhase);
                writer.Write(flight.HasStableAltitude);
                writer.Write(flight.WaitingForLandingClearance);
                WriteVector(writer, flight.LastSafePosition);
                writer.Write(flight.HasLastSafePosition);
                WriteVector(writer, flight.TakeoffPosition);
                writer.Write(flight.TakeoffReleased);
                writer.Write(flight.TakeoffReleaseFrame);
                writer.Write(flight.LandingApproachAltitude);
                writer.Write(flight.HasLandingApproachAltitude);
                writer.Write(flight.LandingColumnAligning);
                WriteVector(writer, flight.LandingColumnAlignmentPosition);
                writer.Write(flight.LandingColumnAlignmentFrame);
                writer.Write(flight.VerticalLandingCommitted);
                writer.Write(flight.LandingDescentFrame);
                writer.Write(flight.LandingDescentAltitude);
                WriteVector(writer, flight.RoadHandoffOrigin);
                WriteVector(writer, flight.RoadHandoffLastPosition);
                writer.Write(flight.RoadHandoffRoadAltitude);
                writer.Write(flight.HasRoadHandoffRoadAltitude);
                writer.Write(flight.RoadHandoffMaximumDistanceSqr);
                writer.Write(flight.RoadHandoffUntilFrame);
                if (version >= 15)
                {
                    WriteVector(writer, Vector3.zero);
                    writer.Write(false);
                }
                if (version >= 2)
                {
                    if (pending.Active)
                    {
                        writer.Write((byte)pending.Kind);
                        writer.Write(
                            (uint)(pending.FlightFlags
                                   & NativeFlightFlags));
                        writer.Write(pending.SourceBuilding);
                        writer.Write(pending.TargetBuilding);
                        writer.Write(pending.TransferSize);
                    }
                    else
                    {
                        bool hasLiveVehicle = i < liveLimit;
                        Vehicle data = hasLiveVehicle
                            ? manager.m_vehicles.m_buffer[i]
                            : default(Vehicle);
                        PersistedFlyingVehicleKind kind =
                            hasLiveVehicle
                                ? GetPersistedVehicleKind(data.Info)
                                : PersistedFlyingVehicleKind.Unknown;
                        writer.Write((byte)kind);
                        writer.Write(
                            (uint)(data.m_flags & NativeFlightFlags));
                        writer.Write(data.m_sourceBuilding);
                        writer.Write(data.m_targetBuilding);
                        writer.Write(data.m_transferSize);
                    }
                }
                if (version >= 6)
                    writer.Write(flight.PassengerTrafficStepApplied);
                if (version >= 8)
                {
                    writer.Write(flight.LandingClearanceWaitStartFrame);
                    writer.Write(flight.LandingAlternativeRetryFrame);
                    writer.Write(flight.PassengerLandingRelocationCount);
                }
                if (version >= 9)
                {
                    writer.Write(flight.LandingQueueRegistered);
                    writer.Write(flight.LandingQueueArrivalFrame);
                    WriteVector(writer, flight.LandingQueueAreaAnchor);
                }
                if (version >= 10)
                {
                    writer.Write(flight.LandingReservationCommitted);
                    writer.Write(flight.LandingBlockedAttemptCount);
                }
                if (version >= 17)
                    writer.Write(flight.PrimaryControlLanding);
                if (version >= 18)
                    writer.Write(flight.CargoAbortAfterTouchdown);
                if (version >= 19)
                    writer.Write(flight.CargoNativeArrivalConfirmed);
            }
        }

        public static int ReadPersistentState(
            BinaryReader reader,
            int version)
        {
            VehicleManager manager = VehicleManager.instance;
            int liveLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_vehicles.m_size,
                    manager.m_vehicles.m_buffer.Length);
            int count = reader.ReadInt32();
            if (count < 0 || count >= VehicleCapacity)
                throw new InvalidDataException("Invalid persisted flight count.");
            int staged = 0;
            int rejected = 0;
            int relinked = 0;
            for (int i = 0; i < count; i++)
            {
                ushort vehicleId = reader.ReadUInt16();
                FlyingCarFlight flight = new FlyingCarFlight
                {
                    Phase = (FlyingCarPhase)reader.ReadByte(),
                    IsCargoDrone = reader.ReadBoolean(),
                    CargoAltitudeOffset = reader.ReadSingle(),
                    CargoTouchdownPosition = ReadVector(reader),
                    CargoTrafficMarginApplied = reader.ReadBoolean(),
                    CitizenUnits = reader.ReadUInt32(),
                    PrefabIndex = reader.ReadInt32(),
                    Destination = ReadVector(reader),
                    RetryFrame = reader.ReadUInt32(),
                    GroundPathFailureCount = reader.ReadByte(),
                    StableAltitude = reader.ReadSingle(),
                    StableAltitudePhase =
                        (Vehicle.Flags)reader.ReadUInt32(),
                    HasStableAltitude = reader.ReadBoolean(),
                    WaitingForLandingClearance = reader.ReadBoolean(),
                    LastSafePosition = ReadVector(reader),
                    HasLastSafePosition = reader.ReadBoolean(),
                    TakeoffPosition = ReadVector(reader),
                    TakeoffReleased = reader.ReadBoolean(),
                    TakeoffReleaseFrame = reader.ReadUInt32(),
                    LandingApproachAltitude = reader.ReadSingle(),
                    HasLandingApproachAltitude = reader.ReadBoolean(),
                    LandingColumnAligning = reader.ReadBoolean(),
                    LandingColumnAlignmentPosition = ReadVector(reader),
                    LandingColumnAlignmentFrame = reader.ReadUInt32(),
                    VerticalLandingCommitted = reader.ReadBoolean(),
                    LandingDescentFrame = reader.ReadUInt32(),
                    LandingDescentAltitude = reader.ReadSingle(),
                    RoadHandoffOrigin = ReadVector(reader),
                    RoadHandoffLastPosition = ReadVector(reader),
                    RoadHandoffRoadAltitude = reader.ReadSingle(),
                    HasRoadHandoffRoadAltitude = reader.ReadBoolean(),
                    RoadHandoffMaximumDistanceSqr = reader.ReadSingle(),
                    RoadHandoffUntilFrame = reader.ReadUInt32()
                };
                if (version >= 15)
                {
                    flight.ReservedRoadHandoffPosition = ReadVector(reader);
                    flight.HasReservedRoadHandoffPosition =
                        reader.ReadBoolean();
                }
                PersistedFlyingVehicleKind savedKind =
                    PersistedFlyingVehicleKind.Unknown;
                Vehicle.Flags savedFlightFlags = 0;
                ushort savedSourceBuilding = 0;
                ushort savedTargetBuilding = 0;
                ushort savedTransferSize = 0;
                if (version >= 2)
                {
                    savedKind =
                        (PersistedFlyingVehicleKind)reader.ReadByte();
                    savedFlightFlags =
                        (Vehicle.Flags)reader.ReadUInt32();
                    savedSourceBuilding = reader.ReadUInt16();
                    savedTargetBuilding = reader.ReadUInt16();
                    savedTransferSize = reader.ReadUInt16();
                }
                if (version >= 6)
                    flight.PassengerTrafficStepApplied = reader.ReadBoolean();
                if (version >= 8)
                {
                    flight.LandingClearanceWaitStartFrame =
                        reader.ReadUInt32();
                    flight.LandingAlternativeRetryFrame =
                        reader.ReadUInt32();
                    flight.PassengerLandingRelocationCount =
                        reader.ReadByte();
                }
                else if (flight.PassengerTrafficStepApplied)
                {
                    flight.PassengerLandingRelocationCount = 1;
                }
                if (version >= 9)
                {
                    flight.LandingQueueRegistered = reader.ReadBoolean();
                    flight.LandingQueueArrivalFrame = reader.ReadUInt32();
                    flight.LandingQueueAreaAnchor = ReadVector(reader);
                }
                else if (flight.WaitingForLandingClearance
                         && flight.LandingClearanceWaitStartFrame != 0u)
                {
                    flight.LandingQueueRegistered = true;
                    flight.LandingQueueArrivalFrame =
                        flight.LandingClearanceWaitStartFrame;
                    flight.LandingQueueAreaAnchor = flight.IsCargoDrone
                        ? flight.CargoTouchdownPosition
                        : flight.Destination;
                }
                flight.LandingReservationCommitted = version >= 10
                    ? reader.ReadBoolean()
                    : true;
                flight.LandingBlockedAttemptCount = version >= 10
                    ? reader.ReadByte()
                    : (byte)0;
                flight.PrimaryControlLanding = version >= 17
                    && reader.ReadBoolean();
                if (flight.PrimaryControlLanding)
                    flight.ForcedRecoveryLanding = true;
                flight.CargoAbortAfterTouchdown = version >= 18
                    && reader.ReadBoolean();
                flight.CargoNativeArrivalConfirmed = version >= 19
                    && reader.ReadBoolean();
                if (!IsValidPersistedFlight(
                        flight,
                        savedKind,
                        savedFlightFlags,
                        version))
                {
                    throw new InvalidDataException(
                        "Invalid persisted flight record for vehicle "
                        + vehicleId + ".");
                }
                if (vehicleId == 0
                    || vehicleId >= liveLimit
                    || flight.Phase == FlyingCarPhase.None)
                {
                    rejected++;
                    continue;
                }
                ushort loadedVehicleId = vehicleId;
                ref Vehicle data =
                    ref manager.m_vehicles.m_buffer[loadedVehicleId];
                if (version >= 2)
                {
                    SetPendingLoadedFlight(
                        loadedVehicleId,
                        new PendingLoadedFlight
                        {
                            Active = true,
                            Flight = flight,
                            Kind = savedKind,
                            FlightFlags = savedFlightFlags,
                            SourceBuilding = savedSourceBuilding,
                            TargetBuilding = savedTargetBuilding,
                            TransferSize = savedTransferSize,
                            RequiresRoadsideDestinationMigration =
                                !flight.IsCargoDrone
                                && (version < 12
                                    || !flight.LandingReservationCommitted),
                            AllowLegacyRelink = false
                        });
                    staged++;
                    continue;
                }

                PersistedFlyingVehicleKind legacyKind =
                    GetPersistedVehicleKind(data.Info);
                bool exactSlotReady =
                    (data.m_flags & Vehicle.Flags.Created) != 0
                    && data.Info != null
                    && data.Info.m_prefabDataIndex == flight.PrefabIndex
                    && legacyKind != PersistedFlyingVehicleKind.Unknown
                    && flight.IsCargoDrone
                       == (legacyKind
                           == PersistedFlyingVehicleKind.CargoDrone);
                if (!exactSlotReady
                    && (data.m_flags & Vehicle.Flags.Created) != 0
                    && !TryFindLegacyRelinkCandidate(
                        vehicleId,
                        flight,
                        liveLimit,
                        out loadedVehicleId,
                        out legacyKind))
                {
                    rejected++;
                    continue;
                }

                if (loadedVehicleId != vehicleId)
                {
                    LoadedVehicleIdRemaps[vehicleId] = loadedVehicleId;
                    relinked++;
                }

                ref Vehicle loadedData =
                    ref manager.m_vehicles.m_buffer[loadedVehicleId];
                SetPendingLoadedFlight(
                    loadedVehicleId,
                    new PendingLoadedFlight
                    {
                        Active = true,
                        Flight = flight,
                        Kind = legacyKind,
                        FlightFlags =
                            loadedData.m_flags & NativeFlightFlags,
                        SourceBuilding = loadedData.m_sourceBuilding,
                        TargetBuilding = loadedData.m_targetBuilding,
                        TransferSize = loadedData.m_transferSize,
                        RequiresRoadsideDestinationMigration =
                            version < 5 && !flight.IsCargoDrone,
                        AllowLegacyRelink = true
                    });
                staged++;
            }
            CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Saved-flight registry staged:"
                + " version=" + version
                + " staged=" + staged
                + " rejected=" + rejected
                + " relinked=" + relinked
                + ".");
            return staged;
        }

        public static int BindStagedPersistentFlights()
        {
            VehicleManager manager = VehicleManager.instance;
            int liveLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_vehicles.m_size,
                    manager.m_vehicles.m_buffer.Length);
            int restored = 0;
            int reboundCitizenUnits = 0;
            int normalizedTransitions = 0;
            int rehydratedCargoFlights =
                RehydrateMissingPersistedCargoFlights(manager, liveLimit);
            for (int index = 1; index < liveLimit; index++)
            {
                if (!PendingLoadedFlights[index].Active)
                    continue;

                ushort vehicleId = (ushort)index;
                ref Vehicle data =
                    ref manager.m_vehicles.m_buffer[vehicleId];
                bool citizenUnitsRebound;
                bool transitionNormalized;
                if (!TryActivatePendingLoadedFlight(
                        vehicleId,
                        ref data,
                        out citizenUnitsRebound,
                        out transitionNormalized))
                {
                    continue;
                }

                restored++;
                if (citizenUnitsRebound)
                    reboundCitizenUnits++;
                if (transitionNormalized)
                    normalizedTransitions++;
                if (PendingLoadedFlights[index].Active)
                    continue;
                CargoDroneController.ActivateRehydratedPersistentState(
                    vehicleId,
                    ref data);
            }

            CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Saved-flight registry rebound:"
                + " restored=" + restored
                + " pending=" + _pendingLoadedFlightCount
                + " citizenUnitRebinds=" + reboundCitizenUnits
                + " normalizedTransitions=" + normalizedTransitions
                + " rehydratedCargoFlights=" + rehydratedCargoFlights
                + ".");
            return restored;
        }

        private static int RehydrateMissingPersistedCargoFlights(
            VehicleManager manager,
            int liveLimit)
        {
            if (manager == null || liveLimit <= 1)
                return 0;
            int rehydrated = 0;
            for (int pass = 1;
                 pass <= MaximumCargoRehydrationPasses;
                 pass++)
            {
                int passRehydrated = 0;
                for (int index = 1; index < liveLimit; index++)
                {
                    PendingLoadedFlight pending = PendingLoadedFlights[index];
                    if (!pending.Active
                        || !pending.Flight.IsCargoDrone
                        || pending.Kind
                           != PersistedFlyingVehicleKind.CargoDrone)
                    {
                        continue;
                    }

                    ref Vehicle savedData =
                        ref manager.m_vehicles.m_buffer[index];
                    if ((savedData.m_flags & Vehicle.Flags.Created) != 0)
                        continue;

                    ushort savedVehicleId = (ushort)index;
                    ushort loadedVehicleId;
                    if (!CargoDroneController.TryRehydratePersistedDrone(
                            savedVehicleId,
                            pending.Flight,
                            pending.SourceBuilding,
                            pending.TargetBuilding,
                            pending.TransferSize,
                            out loadedVehicleId)
                        || loadedVehicleId == 0
                        || loadedVehicleId >= liveLimit)
                    {
                        continue;
                    }

                    if (loadedVehicleId != savedVehicleId
                        && PendingLoadedFlights[loadedVehicleId].Active)
                    {
                        CargoDroneController.RollBackRehydratedVehicle(
                            loadedVehicleId);
                        CityAirMobilityDiagnostics.AdvancedWarning(
                            "[CityAirMobility] Saved cargo-drone recreation"
                            + " rolled back because the allocated vehicle slot"
                            + " belongs to another pending saved flight"
                            + " savedVehicle=" + savedVehicleId
                            + " allocatedVehicle=" + loadedVehicleId
                            + " pass=" + pass + ".");
                        continue;
                    }

                    if (loadedVehicleId != savedVehicleId)
                    {
                        PendingLoadedFlights[savedVehicleId] =
                            default(PendingLoadedFlight);
                        UntrackLandingReservation(savedVehicleId);
                        PendingReconciliationAttempts[savedVehicleId] = 0;
                        PendingLoadedFlights[loadedVehicleId] = pending;
                        TrackLandingReservation(
                            loadedVehicleId,
                            pending.Flight);
                        PendingReconciliationAttempts[loadedVehicleId] = 0;
                        LoadedVehicleIdRemaps[savedVehicleId] = loadedVehicleId;
                        CargoDroneController.RemapLoadedVehicleState(
                            savedVehicleId,
                            loadedVehicleId);
                    }
                    rehydrated++;
                    passRehydrated++;
                    CityAirMobilityDiagnostics.Advanced(
                        "[CityAirMobility] Saved cargo drone recreated"
                        + " mid-flight savedVehicle=" + savedVehicleId
                        + " liveVehicle=" + loadedVehicleId
                        + " phase=" + pending.Flight.Phase
                        + " payload=" + pending.TransferSize
                        + " source=" + pending.SourceBuilding
                        + " target=" + pending.TargetBuilding
                        + " pass=" + pass + ".");
                }
                if (passRehydrated == 0)
                    break;
            }
            return rehydrated;
        }

        private static bool IsValidPersistedFlight(
            FlyingCarFlight flight,
            PersistedFlyingVehicleKind kind,
            Vehicle.Flags flightFlags,
            int version)
        {
            if ((byte)flight.Phase < (byte)FlyingCarPhase.Flying
                || (byte)flight.Phase
                   > (byte)FlyingCarPhase.SurfaceRoadHandoff
                || flight.PrefabIndex < 0
                || !IsFinite(flight.CargoAltitudeOffset)
                || !IsFinite(flight.CargoTouchdownPosition)
                || !IsFinite(flight.Destination)
                || !IsFinite(flight.StableAltitude)
                || !IsFinite(flight.LastSafePosition)
                || !IsFinite(flight.TakeoffPosition)
                || !IsFinite(flight.LandingApproachAltitude)
                || !IsFinite(flight.LandingColumnAlignmentPosition)
                || !IsFinite(flight.LandingDescentAltitude)
                || !IsFinite(flight.LandingQueueAreaAnchor)
                || !IsFinite(flight.RoadHandoffOrigin)
                || !IsFinite(flight.RoadHandoffLastPosition)
                || !IsFinite(flight.RoadHandoffRoadAltitude)
                || !IsFinite(flight.RoadHandoffMaximumDistanceSqr)
                || flight.RoadHandoffMaximumDistanceSqr < 0f
                || (version >= 8
                    && flight.PassengerLandingRelocationCount
                       > MaximumPassengerLandingRelocations)
                || (flight.CargoAbortAfterTouchdown
                    && !flight.IsCargoDrone)
                || (flight.CargoNativeArrivalConfirmed
                    && !flight.IsCargoDrone))
            {
                return false;
            }

            if (version < 2)
                return true;
            return (byte)kind
                       >= (byte)PersistedFlyingVehicleKind.Unknown
                   && (byte)kind
                      <= (byte)PersistedFlyingVehicleKind.CargoDrone
                   && (flightFlags & ~NativeFlightFlags) == 0;
        }

        public static ushort ResolveLoadedVehicleId(ushort savedVehicleId)
        {
            if (savedVehicleId == 0)
                return 0;
            ushort remapped = LoadedVehicleIdRemaps[savedVehicleId];
            return remapped == 0 ? savedVehicleId : remapped;
        }

        public static void PrioritizePendingLoadedFlights()
        {
            if (!_levelActive || _priorityPendingFlightCount == 0)
                return;

            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return;
            int liveLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (liveLimit <= 1)
                return;

            for (int processed = 0;
                 processed < MaximumPriorityReconciliationsPerFrame
                 && _priorityPendingFlightCount > 0;
                 processed++)
            {
                int inspected = 0;
                bool processedPending = false;
                while (inspected < VehicleCapacity - 1)
                {
                    if (_pendingReconciliationCursor >= VehicleCapacity)
                        _pendingReconciliationCursor = 1;
                    ushort savedVehicleId =
                        (ushort)_pendingReconciliationCursor++;
                    inspected++;
                    PendingLoadedFlight pending =
                        PendingLoadedFlights[savedVehicleId];
                    if (!pending.Active
                        || PendingReconciliationAttempts[savedVehicleId] >= 3)
                    {
                        continue;
                    }

                    processedPending = true;

                    ref Vehicle savedSlot =
                        ref manager.m_vehicles.m_buffer[savedVehicleId];
                    bool citizenUnitsRebound;
                    bool transitionNormalized;
                    if (TryActivatePendingLoadedFlight(
                            savedVehicleId,
                            ref savedSlot,
                            out citizenUnitsRebound,
                            out transitionNormalized))
                    {
                        LogPendingReconciliation(
                            "bound",
                            savedVehicleId,
                            savedVehicleId);
                        break;
                    }

                    ushort loadedVehicleId;
                    PersistedFlyingVehicleKind loadedKind;
                    if (pending.AllowLegacyRelink
                        && TryFindLegacyRelinkCandidate(
                            savedVehicleId,
                            pending.Flight,
                            liveLimit,
                            out loadedVehicleId,
                            out loadedKind))
                    {
                        byte attempts =
                            PendingReconciliationAttempts[savedVehicleId];
                        PendingLoadedFlights[savedVehicleId] =
                            default(PendingLoadedFlight);
                        UntrackLandingReservation(savedVehicleId);
                        PendingReconciliationAttempts[savedVehicleId] = 0;
                        pending.Kind = loadedKind;
                        ref Vehicle loadedData =
                            ref manager.m_vehicles.m_buffer[loadedVehicleId];
                        pending.FlightFlags =
                            loadedData.m_flags & NativeFlightFlags;
                        pending.SourceBuilding = loadedData.m_sourceBuilding;
                        pending.TargetBuilding = loadedData.m_targetBuilding;
                        pending.TransferSize = loadedData.m_transferSize;
                        PendingLoadedFlights[loadedVehicleId] = pending;
                        TrackLandingReservation(
                            loadedVehicleId,
                            pending.Flight);
                        PendingReconciliationAttempts[loadedVehicleId] =
                            attempts;
                        LoadedVehicleIdRemaps[savedVehicleId] = loadedVehicleId;
                        UniversalFlyingCarController.RemapLoadedVehicleState(
                            savedVehicleId,
                            loadedVehicleId);
                        AmbulanceFlightController.RemapLoadedVehicleState(
                            savedVehicleId,
                            loadedVehicleId);
                        CargoDroneController.RemapLoadedVehicleState(
                            savedVehicleId,
                            loadedVehicleId);
                        if (TryActivatePendingLoadedFlight(
                                loadedVehicleId,
                                ref loadedData,
                                out citizenUnitsRebound,
                                out transitionNormalized))
                        {
                            LogPendingReconciliation(
                                "relinked",
                                savedVehicleId,
                                loadedVehicleId);
                        }
                        break;
                    }

                    PendingReconciliationAttempts[savedVehicleId]++;
                    if (PendingReconciliationAttempts[savedVehicleId] >= 3)
                    {
                        _priorityPendingFlightCount--;
                        _pendingLoadedFlightCount--;
                        PendingLoadedFlights[savedVehicleId] =
                            default(PendingLoadedFlight);
                        UntrackLandingReservation(savedVehicleId);
                        PendingReconciliationAttempts[savedVehicleId] = 0;
                        UniversalFlyingCarController.DiscardLoadedVehicleState(
                            savedVehicleId);
                        AmbulanceFlightController.DiscardLoadedVehicleState(
                            savedVehicleId);
                        CargoDroneController.DiscardLoadedVehicleState(
                            savedVehicleId);
                        Debug.LogWarning(
                            "[CityAirMobility] Stale saved flight retired after"
                            + " three priority reconciliation attempts"
                            + " vehicle=" + savedVehicleId
                            + " remainingPriority="
                            + _priorityPendingFlightCount
                            + " remainingPending="
                            + _pendingLoadedFlightCount
                            + "; no live vehicle matched its authoritative"
                            + " identity.");
                    }
                    break;
                }

                if (!processedPending)
                    return;
            }
        }

        private static void LogPendingReconciliation(
            string result,
            ushort savedVehicleId,
            ushort loadedVehicleId)
        {
            CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Pending saved flight "
                + result
                + " savedVehicle=" + savedVehicleId
                + " liveVehicle=" + loadedVehicleId
                + " remainingPriority=" + _priorityPendingFlightCount
                + " remainingPending=" + _pendingLoadedFlightCount
                + ".");
        }

        private static void SetPendingLoadedFlight(
            ushort vehicleId,
            PendingLoadedFlight pending)
        {
            if (!PendingLoadedFlights[vehicleId].Active && pending.Active)
            {
                _pendingLoadedFlightCount++;
                _priorityPendingFlightCount++;
                PendingReconciliationAttempts[vehicleId] = 0;
            }
            PendingLoadedFlights[vehicleId] = pending;
            if (pending.Active)
                TrackLandingReservation(vehicleId, pending.Flight);
            else
                UntrackLandingReservation(vehicleId);
        }

        private static bool TryFindLegacyRelinkCandidate(
            ushort savedVehicleId,
            FlyingCarFlight flight,
            int liveLimit,
            out ushort vehicleId,
            out PersistedFlyingVehicleKind kind)
        {
            vehicleId = 0;
            kind = PersistedFlyingVehicleKind.Unknown;
            ushort citizenMatch = 0;
            PersistedFlyingVehicleKind citizenKind =
                PersistedFlyingVehicleKind.Unknown;
            ushort frameMatch = 0;
            PersistedFlyingVehicleKind frameKind =
                PersistedFlyingVehicleKind.Unknown;
            int citizenMatches = 0;
            int frameMatches = 0;

            for (int index = 1; index < liveLimit; index++)
            {
                ushort candidateId = (ushort)index;
                if (candidateId == savedVehicleId
                    || Flights[index].Phase != FlyingCarPhase.None
                    || PendingLoadedFlights[index].Active)
                {
                    continue;
                }

                ref Vehicle candidate =
                    ref VehicleManager.instance.m_vehicles.m_buffer[index];
                if ((candidate.m_flags & Vehicle.Flags.Created) == 0
                    || candidate.Info == null
                    || candidate.Info.m_prefabDataIndex
                       != flight.PrefabIndex)
                {
                    continue;
                }

                PersistedFlyingVehicleKind candidateKind =
                    GetPersistedVehicleKind(candidate.Info);
                if (candidateKind == PersistedFlyingVehicleKind.Unknown
                    || flight.IsCargoDrone
                       != (candidateKind
                           == PersistedFlyingVehicleKind.CargoDrone))
                {
                    continue;
                }

                if (flight.CitizenUnits != 0
                    && candidate.m_citizenUnits == flight.CitizenUnits)
                {
                    citizenMatch = candidateId;
                    citizenKind = candidateKind;
                    citizenMatches++;
                }

                if (flight.HasLastSafePosition)
                {
                    Vector3 displacement =
                        candidate.GetLastFramePosition()
                        - flight.LastSafePosition;
                    if (IsFinite(displacement)
                        && displacement.sqrMagnitude
                           <= LegacyFrameRelinkDistanceSqr)
                    {
                        frameMatch = candidateId;
                        frameKind = candidateKind;
                        frameMatches++;
                    }
                }
            }

            if (citizenMatches == 1)
            {
                vehicleId = citizenMatch;
                kind = citizenKind;
                return true;
            }
            if (frameMatches != 1)
                return false;

            vehicleId = frameMatch;
            kind = frameKind;
            return true;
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

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value)
                   && !float.IsInfinity(value);
        }

        private static bool TryActivatePendingLoadedFlight(
            ushort vehicleId,
            ref Vehicle data,
            out bool citizenUnitsRebound,
            out bool transitionNormalized)
        {
            citizenUnitsRebound = false;
            transitionNormalized = false;
            if (vehicleId == 0)
                return false;

            PendingLoadedFlight pending =
                PendingLoadedFlights[vehicleId];
            if (!pending.Active
                || (data.m_flags & Vehicle.Flags.Created) == 0
                || data.Info == null
                || data.Info.m_prefabDataIndex
                   != pending.Flight.PrefabIndex
                || GetPersistedVehicleKind(data.Info)
                   == PersistedFlyingVehicleKind.Unknown)
            {
                return false;
            }

            PersistedFlyingVehicleKind liveKind =
                GetPersistedVehicleKind(data.Info);
            if ((pending.Kind != PersistedFlyingVehicleKind.Unknown
                 && liveKind != pending.Kind)
                || pending.Flight.IsCargoDrone
                   != (liveKind
                       == PersistedFlyingVehicleKind.CargoDrone)
                || data.m_sourceBuilding != pending.SourceBuilding
                || data.m_targetBuilding != pending.TargetBuilding
                || data.m_transferSize != pending.TransferSize)
            {
                return false;
            }

            // A saved cargo flight cannot own a live carrier without its
            // matching delivery transaction. Older stale release records may
            // otherwise bind by prefab/endpoints and strand it at touchdown.
            if (pending.Flight.IsCargoDrone
                && !CargoDroneController.IsActive(vehicleId, ref data))
            {
                return false;
            }

            FlyingCarFlight flight = pending.Flight;
            if (pending.RequiresRoadsideDestinationMigration)
            {
                bool legacyPrematureGroundPhase =
                    flight.Phase != FlyingCarPhase.Flying;
                Vector3 safeDestination;
                bool resolvedRoadsideDestination =
                    liveKind == PersistedFlyingVehicleKind.Ambulance
                        ? AmbulanceFlightController
                            .TryResolveCurrentRoadsideDestination(
                                vehicleId,
                                ref data,
                                true,
                                flight.Destination,
                                out safeDestination)
                        : UniversalFlyingCarController
                            .TryResolveCurrentRoadsideDestination(
                                vehicleId,
                                ref data,
                                true,
                                flight.Destination,
                                out safeDestination);
                if (!resolvedRoadsideDestination)
                {
                    return false;
                }
                flight.Destination = safeDestination;
                flight.LandingReservationCommitted = true;
                flight.WaitingForLandingClearance = false;
                flight.LandingQueueRegistered = false;
                flight.LandingQueueArrivalFrame = 0u;
                flight.LandingQueueAreaAnchor = Vector3.zero;
                flight.HasLandingApproachAltitude = false;
                flight.LandingApproachAltitude = 0f;
                flight.LandingColumnAligning = false;
                flight.LandingColumnAlignmentPosition = Vector3.zero;
                flight.LandingColumnAlignmentFrame = 0u;
                flight.VerticalLandingCommitted = false;
                flight.LandingDescentFrame = 0u;
                flight.LandingDescentAltitude = 0f;
                if (legacyPrematureGroundPhase)
                {
                    flight.Phase = FlyingCarPhase.Flying;
                    CapturePersistentNativeFlags(vehicleId, ref data);
                    data.m_flags =
                        (data.m_flags & ~NativeFlightFlags)
                        | Vehicle.Flags.Landing;
                }
            }
            bool groundedContinuationRetry =
                !flight.IsCargoDrone
                && flight.Phase == FlyingCarPhase.AwaitingGroundPath
                && flight.VerticalLandingCommitted;
            if (!flight.IsCargoDrone
                && flight.Phase != FlyingCarPhase.Flying
                && !groundedContinuationRetry)
            {
                flight.Phase = FlyingCarPhase.Flying;
                flight.WaitingForLandingClearance = false;
                flight.LandingQueueRegistered = false;
                flight.LandingQueueArrivalFrame = 0u;
                flight.LandingQueueAreaAnchor = Vector3.zero;
                flight.HasLandingApproachAltitude = false;
                flight.LandingApproachAltitude = 0f;
                flight.LandingColumnAligning = false;
                flight.LandingColumnAlignmentPosition = Vector3.zero;
                flight.LandingColumnAlignmentFrame = 0u;
                flight.VerticalLandingCommitted = false;
                flight.LandingDescentFrame = 0u;
                flight.LandingDescentAltitude = 0f;
                CapturePersistentNativeFlags(vehicleId, ref data);
                data.m_flags =
                    (data.m_flags & ~NativeFlightFlags)
                    | Vehicle.Flags.Landing;
                pending.FlightFlags = Vehicle.Flags.Landing;
            }
            if (flight.CitizenUnits != data.m_citizenUnits)
            {
                flight.CitizenUnits = data.m_citizenUnits;
                citizenUnitsRebound = true;
            }

            Vehicle.Flags currentFlightFlags =
                data.m_flags & NativeFlightFlags;
            Vehicle.Flags restoredFlightFlags =
                pending.FlightFlags & NativeFlightFlags;
            if (flight.Phase == FlyingCarPhase.Flying
                && restoredFlightFlags == 0)
            {
                restoredFlightFlags =
                    currentFlightFlags != 0
                        ? currentFlightFlags
                        : (flight.VerticalLandingCommitted
                           || flight.LandingColumnAligning
                            ? Vehicle.Flags.Landing
                            : Vehicle.Flags.Flying);
            }
            else if (flight.Phase != FlyingCarPhase.Flying)
            {
                restoredFlightFlags = 0;
            }

            if (currentFlightFlags != restoredFlightFlags)
            {
                CapturePersistentNativeFlags(vehicleId, ref data);
                data.m_flags =
                    (data.m_flags & ~NativeFlightFlags)
                    | restoredFlightFlags;
                transitionNormalized = true;
            }

            Flights[vehicleId] = flight;
            PendingLoadedFlights[vehicleId] =
                default(PendingLoadedFlight);
            TrackLandingReservation(vehicleId, flight);
            if (_pendingLoadedFlightCount > 0)
                _pendingLoadedFlightCount--;
            if (PendingReconciliationAttempts[vehicleId] < 3
                && _priorityPendingFlightCount > 0)
            {
                _priorityPendingFlightCount--;
            }
            PendingReconciliationAttempts[vehicleId] = 0;
            if (flight.LandingQueueRegistered)
                AddLandingQueueVehicle(vehicleId);
            return true;
        }

        private static void CapturePersistentNativeFlags(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!_persistentBindingTransactionActive
                || vehicleId == 0
                || PersistentNativeFlagsCaptured[vehicleId])
            {
                return;
            }

            PersistentNativeFlagsCaptured[vehicleId] = true;
            PersistentNativeFlags[vehicleId] = data.m_flags;
        }

        private static PersistedFlyingVehicleKind GetPersistedVehicleKind(
            VehicleInfo info)
        {
            if (info == null)
                return PersistedFlyingVehicleKind.Unknown;
            if (CargoDronePrefab.IsDedicated(info))
                return PersistedFlyingVehicleKind.CargoDrone;
            VehicleAI ai = info.m_vehicleAI;
            if (ai is AmbulanceAI)
                return PersistedFlyingVehicleKind.Ambulance;
            if (ai is HearseAI)
                return PersistedFlyingVehicleKind.Hearse;
            if (ai is PoliceCarAI)
                return PersistedFlyingVehicleKind.PoliceCar;
            if (ai is PassengerCarAI)
                return PersistedFlyingVehicleKind.PassengerCar;
            return PersistedFlyingVehicleKind.Unknown;
        }

        private static void WriteVector(BinaryWriter writer, Vector3 value)
        {
            writer.Write(value.x);
            writer.Write(value.y);
            writer.Write(value.z);
        }

        private static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle());
        }

        internal static string DescribeDiagnosticState(ushort vehicleId, ref Vehicle data)
        {
            // TryGet can bind pending saves and repair entries; do not use
            // it in a diagnostic reader.
            FlyingCarFlight flight = Flights[vehicleId];
            bool matches = flight.Phase != FlyingCarPhase.None
                && (data.m_flags & Vehicle.Flags.Created) != 0
                && data.Info != null
                && flight.PrefabIndex == data.Info.m_prefabDataIndex
                && flight.CitizenUnits == data.m_citizenUnits;
            return "camLevelActive=" + LevelActive
                + " camPhase=" + flight.Phase
                + " camIdentityMatches=" + matches
                + " camPendingSave=" + PendingLoadedFlights[vehicleId].Active
                + " camCargoFlight=" + flight.IsCargoDrone
                + " camPrimaryLanding=" + flight.PrimaryControlLanding;
        }

        // Presentation must not bind saves, repair registry state or mutate
        // reservation collections concurrently with simulation.
        internal static bool TryObserve(
            ushort vehicleId, ref Vehicle data, out FlyingCarFlight flight)
        {
            flight = Flights[vehicleId];
            return vehicleId != 0
                   && flight.Phase != FlyingCarPhase.None
                   && (data.m_flags & Vehicle.Flags.Created) != 0
                   && data.Info != null
                   && flight.PrefabIndex == data.Info.m_prefabDataIndex;
        }

        public static bool TryGet(ushort vehicleId, ref Vehicle data, out FlyingCarFlight flight)
        {
            flight = default(FlyingCarFlight);
            if (vehicleId == 0)
                return false;

            bool ignoredCitizenUnitsRebound;
            bool ignoredTransitionNormalized;
            TryActivatePendingLoadedFlight(
                vehicleId,
                ref data,
                out ignoredCitizenUnitsRebound,
                out ignoredTransitionNormalized);

            FlyingCarFlight candidate = Flights[vehicleId];
            if (candidate.Phase == FlyingCarPhase.None)
                return false;

            if ((data.m_flags & Vehicle.Flags.Created) == 0
                || data.Info == null
                || candidate.PrefabIndex != data.Info.m_prefabDataIndex)
            {
                RemoveLandingQueueVehicle(vehicleId);
                Flights[vehicleId] = default(FlyingCarFlight);
                UntrackLandingReservation(vehicleId);
                return false;
            }

            if (candidate.CitizenUnits != data.m_citizenUnits)
            {
                // Citizen units are transient journey bookkeeping.  The
                // vehicle id and prefab remain the authoritative live
                // identity while the created vehicle is still present.  A
                // previous accepted correction rebound this snapshot; losing
                // that rule orphaned long-lived Camper Vans in mid-air.
                candidate.CitizenUnits = data.m_citizenUnits;
                Flights[vehicleId] = candidate;
                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Rebound live flight citizen units"
                    + " vehicle=" + vehicleId + ".");
            }

            flight = candidate;
            return true;
        }

        public static bool IsFlying(ushort vehicleId, ref Vehicle data)
        {
            FlyingCarFlight flight;
            return TryGet(vehicleId, ref data, out flight) && flight.Phase == FlyingCarPhase.Flying;
        }

        public static bool IsForcedRecoveryLanding(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            return TryGet(vehicleId, ref data, out flight)
                   && flight.ForcedRecoveryLanding;
        }

        public static bool ForceConfusedPassengerLanding(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.Flying
                || flight.ForcedRecoveryLanding)
            {
                return false;
            }

            Vector3 currentPosition = data.GetLastFramePosition();
            flight.ForcedRecoveryLanding = true;
            flight.PrimaryControlLanding = false;
            flight.WaitingForLandingClearance = false;
            flight.LandingClearanceWaitStartFrame = 0u;
            flight.LandingQueueRegistered = false;
            flight.LandingQueueArrivalFrame = 0u;
            flight.LandingQueueAreaAnchor = flight.Destination;
            flight.LandingAlternativeRetryFrame = 0u;
            flight.LandingBlockedAttemptCount = 0;
            flight.RetryFrame = 0u;
            flight.HasLandingApproachAltitude = true;
            flight.LandingApproachAltitude = currentPosition.y;
            flight.LandingColumnAligning = true;
            flight.LandingColumnAlignmentPosition = currentPosition;
            flight.LandingColumnAlignmentFrame = CurrentFrame;
            flight.VerticalLandingCommitted = false;
            flight.LandingDescentFrame = 0u;
            flight.LandingDescentAltitude = 0f;
            flight.LastSafePosition = currentPosition;
            flight.HasLastSafePosition = true;
            data.m_flags &= ~(Vehicle.Flags.TakingOff
                              | Vehicle.Flags.Flying
                              | Vehicle.Flags.WaitingPath
                              | Vehicle.Flags.WaitingSpace
                              | Vehicle.Flags.Stopped);
            data.m_flags |= Vehicle.Flags.Landing;
            RemoveLandingQueueVehicle(vehicleId);
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool ForcePrimaryControlLanding(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 destination)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying
                || !IsFinite(destination)
                || IsLandingReserved(destination, vehicleId))
            {
                return false;
            }

            Vector3 currentPosition = data.GetLastFramePosition();
            flight.Destination = destination;
            if (flight.IsCargoDrone)
                flight.CargoTouchdownPosition = destination;
            flight.LandingReservationCommitted = true;
            flight.ForcedRecoveryLanding = true;
            flight.PrimaryControlLanding = true;
            flight.PassengerTrafficStepApplied = false;
            flight.PassengerLandingRelocationCount = 0;
            flight.WaitingForLandingClearance = false;
            flight.LandingClearanceWaitStartFrame = 0u;
            flight.LandingQueueRegistered = false;
            flight.LandingQueueArrivalFrame = 0u;
            flight.LandingQueueAreaAnchor = destination;
            flight.LandingAlternativeRetryFrame = 0u;
            flight.LandingBlockedAttemptCount = 0;
            flight.RetryFrame = 0u;
            // A primary-control diversion replaces the old terminal even if
            // the vehicle had already committed to its previous descent
            // column. Re-enter horizontal alignment from the exact live pose;
            // retaining VerticalLandingCommitted would snap X/Z to the new
            // road margin on the next authoritative landing step.
            flight.HasLandingApproachAltitude = true;
            flight.LandingApproachAltitude = currentPosition.y;
            flight.LandingColumnAligning = true;
            flight.LandingColumnAlignmentPosition = currentPosition;
            flight.LandingColumnAlignmentFrame = CurrentFrame;
            flight.VerticalLandingCommitted = false;
            flight.LandingDescentFrame = 0u;
            flight.LandingDescentAltitude = 0f;
            flight.LastSafePosition = currentPosition;
            flight.HasLastSafePosition = true;
            data.m_flags &= ~(Vehicle.Flags.TakingOff
                              | Vehicle.Flags.Flying
                              | Vehicle.Flags.WaitingPath
                              | Vehicle.Flags.WaitingSpace
                              | Vehicle.Flags.Stopped);
            data.m_flags |= Vehicle.Flags.Landing;
            RemoveLandingQueueVehicle(vehicleId);
            Flights[vehicleId] = flight;
            TrackLandingReservation(vehicleId, flight);
            return true;
        }

        public static bool ForceCargoAbortLanding(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 destination)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || !flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.Flying
                || flight.CargoAbortAfterTouchdown
                || !ForcePrimaryControlLanding(
                    vehicleId,
                    ref data,
                    destination)
                || !TryGet(vehicleId, ref data, out flight))
            {
                return false;
            }

            flight.CargoAbortAfterTouchdown = true;
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool ShouldAbortCargoAfterTouchdown(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            return TryGet(vehicleId, ref data, out flight)
                   && flight.IsCargoDrone
                   && flight.CargoAbortAfterTouchdown;
        }

        public static bool IsGroundContinuationRetryPending(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            return TryGet(vehicleId, ref data, out flight)
                   && !flight.IsCargoDrone
                   && flight.Phase == FlyingCarPhase.AwaitingGroundPath
                   && flight.VerticalLandingCommitted;
        }

        public static bool IsGroundContinuationRetryDue(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            return TryGet(vehicleId, ref data, out flight)
                   && !flight.IsCargoDrone
                   && flight.Phase == FlyingCarPhase.AwaitingGroundPath
                   && flight.VerticalLandingCommitted
                   && flight.GroundPathFailureCount < 3
                   && (flight.RetryFrame == 0u
                       || HasReachedFrame(CurrentFrame, flight.RetryFrame));
        }

        public static byte RecordGroundContinuationFailure(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.AwaitingGroundPath
                || !flight.VerticalLandingCommitted)
            {
                return 0;
            }

            if (flight.GroundPathFailureCount < byte.MaxValue)
                flight.GroundPathFailureCount++;
            flight.RetryFrame = unchecked(
                CurrentFrame + GroundContinuationRetryIntervalFrames);
            Flights[vehicleId] = flight;
            return flight.GroundPathFailureCount;
        }

        public static bool BeginNativeGroundPathObservation(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.AwaitingGroundPath)
            {
                return false;
            }
            Vector3 position = data.GetLastFramePosition();
            flight.Phase = FlyingCarPhase.NativeGroundPathPending;
            flight.RoadHandoffOrigin = position;
            flight.RoadHandoffLastPosition = position;
            flight.RetryFrame = 0u;
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool BeginSurfaceRoadHandoff(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 roadPosition)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.AwaitingGroundPath
                || !IsFinite(roadPosition))
            {
                return false;
            }
            Vector3 origin = data.GetLastFramePosition();
            Vector3 delta = roadPosition - origin;
            if (delta.sqrMagnitude < 0.0625f)
                return false;
            flight.Phase = FlyingCarPhase.SurfaceRoadHandoff;
            flight.RoadHandoffOrigin = origin;
            flight.RoadHandoffLastPosition = roadPosition;
            flight.RoadHandoffRoadAltitude = roadPosition.y;
            flight.HasRoadHandoffRoadAltitude = true;
            flight.RoadHandoffMaximumDistanceSqr = delta.sqrMagnitude;
            flight.RoadHandoffUntilFrame = CurrentFrame;
            data.m_flags &= ~NativeFlightFlags;
            data.m_flags |= Vehicle.Flags.Stopped;
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool RunSurfaceRoadHandoffStep(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.SurfaceRoadHandoff)
            {
                return false;
            }
            Vehicle.Frame frame = data.GetLastFrameData();
            Vector3 previous = frame.m_position;
            Vector3 toRoad = flight.RoadHandoffLastPosition - previous;
            float remaining = toRoad.magnitude;
            uint elapsed = GetLandingFrameDelta(
                flight.RoadHandoffUntilFrame);
            float step = SurfaceRoadHandoffUnitsPerFrame * elapsed;
            bool reached = remaining <= step || remaining < 0.01f;
            Vector3 next = reached
                ? flight.RoadHandoffLastPosition
                : previous + toRoad / remaining * step;
            if (!UniversalFlyingCarController.IsGroundPositionClear(
                    vehicleId,
                    next))
            {
                frame.m_velocity = Vector3.zero;
                data.SetFrameData(CurrentFrame, frame);
                return false;
            }
            Vector3 horizontal = toRoad;
            horizontal.y = 0f;
            Quaternion rotation =
                UniversalFlyingCarController.LevelFlightRotation(
                    frame.m_rotation);
            if (horizontal.sqrMagnitude > 0.001f)
            {
                Quaternion target = Quaternion.LookRotation(
                    horizontal.normalized,
                    Vector3.up);
                rotation = Quaternion.RotateTowards(
                    rotation,
                    target,
                    90f / 60f * elapsed);
            }
            frame.m_position = next;
            frame.m_rotation = rotation;
            frame.m_velocity = reached ? Vector3.zero : next - previous;
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_angleVelocity = 0f;
            frame.m_steerAngle = 0f;
            data.SetFrameData(CurrentFrame, frame);
            SetSegmentFromFrame(ref data, ref frame);
            RelocateSpawnedVehicleGrid(
                vehicleId,
                ref data,
                previous,
                next);
            flight.RoadHandoffUntilFrame = CurrentFrame;
            flight.LastSafePosition = next;
            flight.HasLastSafePosition = true;
            if (reached)
            {
                flight.Phase = FlyingCarPhase.AwaitingGroundPath;
                flight.VerticalLandingCommitted = true;
                flight.RetryFrame = CurrentFrame;
            }
            Flights[vehicleId] = flight;
            return reached;
        }

        public static bool ObserveNativeGroundPathProgress(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.NativeGroundPathPending)
            {
                return false;
            }
            Vector3 position = data.GetLastFramePosition();
            Vector3 displacement = position - flight.RoadHandoffOrigin;
            displacement.y = 0f;
            flight.RoadHandoffLastPosition = position;
            Flights[vehicleId] = flight;
            if ((data.m_flags & Vehicle.Flags.WaitingPath) != 0
                || data.m_path == 0u
                || displacement.sqrMagnitude
                   < NativeRoadHandoffMovementSqr)
            {
                return false;
            }
            Clear(vehicleId);
            return true;
        }

        public static bool ContainNativeGroundPathRelease(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (ObserveNativeGroundPathProgress(vehicleId, ref data))
                return false;
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.NativeGroundPathPending)
            {
                return false;
            }
            Vehicle.Frame frame = data.GetLastFrameData();
            frame.m_position = flight.RoadHandoffOrigin;
            frame.m_velocity = Vector3.zero;
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_rotation =
                UniversalFlyingCarController.LevelFlightRotation(
                    frame.m_rotation);
            frame.m_angleVelocity = 0f;
            SimulationManager simulation = SimulationManager.instance;
            if (simulation != null)
                data.SetFrameData(simulation.m_currentFrameIndex, frame);
            data.m_flags |= Vehicle.Flags.Created
                            | Vehicle.Flags.Spawned
                            | Vehicle.Flags.Stopped;
            data.m_flags &= ~Vehicle.Flags.WaitingPath;
            uint failedPath = data.m_path;
            AirborneFlightPrimitives.CommitPathReplacement(
                ref data,
                ref failedPath);
            Vector4 held = frame.m_position;
            data.m_targetPos0 = held;
            data.m_targetPos1 = held;
            data.m_targetPos2 = held;
            data.m_targetPos3 = held;
            flight.Phase = FlyingCarPhase.AwaitingGroundPath;
            flight.VerticalLandingCommitted = true;
            if (flight.GroundPathFailureCount < byte.MaxValue)
                flight.GroundPathFailureCount++;
            flight.RetryFrame = unchecked(
                CurrentFrame + GroundContinuationRetryIntervalFrames);
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool RestartLandingAfterGroundContinuationFailures(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.AwaitingGroundPath
                || flight.GroundPathFailureCount < 3)
            {
                return false;
            }

            flight.Phase = FlyingCarPhase.Flying;
            flight.GroundPathFailureCount = 0;
            flight.RetryFrame = 0u;
            flight.WaitingForLandingClearance = true;
            flight.LandingClearanceWaitStartFrame = CurrentFrame;
            flight.LandingAlternativeRetryFrame = 0u;
            flight.PassengerLandingRelocationCount = 0;
            flight.LandingBlockedAttemptCount = 3;
            flight.HasLandingApproachAltitude = true;
            flight.LandingApproachAltitude =
                data.GetLastFramePosition().y + LandingSafeHoldingHeight;
            flight.LandingColumnAligning = false;
            flight.VerticalLandingCommitted = false;
            flight.LandingDescentFrame = 0u;
            flight.LandingDescentAltitude = 0f;
            data.m_flags &= ~(Vehicle.Flags.TakingOff | Vehicle.Flags.Flying);
            data.m_flags |= Vehicle.Flags.Landing | Vehicle.Flags.Stopped;
            Flights[vehicleId] = flight;
            return true;
        }

        public static void ReleaseLandingReservationForReallocation(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone)
            {
                return;
            }

            flight.LandingReservationCommitted = false;
            flight.LandingQueueRegistered = false;
            flight.LandingQueueArrivalFrame = 0u;
            flight.LandingQueueAreaAnchor = Vector3.zero;
            RemoveLandingQueueVehicle(vehicleId);
            Flights[vehicleId] = flight;
            UntrackLandingReservation(vehicleId);
        }

        public static bool IsObservedFinalDescent(
            ushort vehicleId,
            ref Vehicle data,
            out Vector3 landingAnchor)
        {
            landingAnchor = Vector3.zero;
            if (vehicleId == 0)
                return false;

            FlyingCarFlight flight = Flights[vehicleId];
            if (flight.Phase != FlyingCarPhase.Flying
                || !flight.VerticalLandingCommitted
                || (data.m_flags & Vehicle.Flags.Landing) == 0
                || (data.m_flags & Vehicle.Flags.Created) == 0
                || data.Info == null
                || flight.PrefabIndex != data.Info.m_prefabDataIndex
                || flight.CitizenUnits != data.m_citizenUnits)
            {
                return false;
            }

            landingAnchor = GetLandingAnchor(flight);
            return true;
        }

        public static bool IsLoadBindingPending(ushort vehicleId)
        {
            return vehicleId != 0
                   && PendingLoadedFlights[vehicleId].Active;
        }

        public static bool IsCargoDrone(ushort vehicleId, ref Vehicle data)
        {
            FlyingCarFlight flight;
            return TryGet(vehicleId, ref data, out flight)
                   && flight.IsCargoDrone;
        }

        public static bool IsHighlighted(ushort vehicleId, ref Vehicle data)
        {
            FlyingCarFlight flight;
            return TryGet(vehicleId, ref data, out flight)
                   && flight.Phase != FlyingCarPhase.None;
        }

        public static bool TryGetLastSafePosition(
            ushort vehicleId,
            ref Vehicle data,
            out Vector3 position)
        {
            position = data.GetLastFramePosition();
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || !flight.HasLastSafePosition)
            {
                return false;
            }

            position = flight.LastSafePosition;
            return true;
        }

        public static void SetTakeoffAnchor(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 position)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying)
            {
                return;
            }

            flight.TakeoffPosition = position;
            flight.LastSafePosition = position;
            flight.HasLastSafePosition = true;
            flight.StableAltitude = position.y;
            flight.StableAltitudePhase = Vehicle.Flags.TakingOff;
            flight.HasStableAltitude = true;
            Flights[vehicleId] = flight;
        }

        public static void RecordSafePosition(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 position)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying)
            {
                return;
            }

            flight.LastSafePosition = position;
            flight.HasLastSafePosition = true;
            Flights[vehicleId] = flight;
        }

        public static bool SetCargoTakeoffAltitude(
            ushort vehicleId,
            ref Vehicle data,
            float altitude)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying
                || !flight.IsCargoDrone
                || flight.TakeoffReleased
                || !IsFinite(altitude))
            {
                return false;
            }

            flight.StableAltitude = Mathf.Max(
                flight.TakeoffPosition.y,
                altitude);
            flight.StableAltitudePhase = Vehicle.Flags.TakingOff;
            flight.HasStableAltitude = true;
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool RunAuthoritativeCargoTakeoffStep(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying
                || !flight.IsCargoDrone
                || flight.TakeoffReleased
                || (data.m_flags & Vehicle.Flags.TakingOff) == 0
                || !flight.HasStableAltitude)
            {
                return false;
            }

            Vehicle.Frame frame = data.GetLastFrameData();
            Vector3 previousPosition = frame.m_position;
            uint elapsed = flight.TakeoffReleaseFrame == 0u
                ? 1u
                : unchecked(CurrentFrame - flight.TakeoffReleaseFrame);
            if (elapsed == 0u)
                elapsed = 1u;
            else if (elapsed > MaximumLandingFrameDelta)
                elapsed = MaximumLandingFrameDelta;
            float verticalStep =
                LandingVerticalUnitsPerSimulationFrame * elapsed;
            frame.m_position.x = flight.TakeoffPosition.x;
            frame.m_position.z = flight.TakeoffPosition.z;
            frame.m_position.y = Mathf.Min(
                flight.StableAltitude,
                frame.m_position.y + verticalStep);
            bool reachedAltitude =
                frame.m_position.y
                >= flight.StableAltitude - TouchdownTolerance;
            frame.m_velocity = reachedAltitude
                ? Vector3.zero
                : Vector3.up * AuthoritativeEndpointFrameSpeed;
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_rotation =
                UniversalFlyingCarController.LevelFlightRotation(
                    frame.m_rotation);
            frame.m_angleVelocity = 0f;
            frame.m_steerAngle = 0f;
            data.SetFrameData(CurrentFrame, frame);
            SetSegmentFromFrame(ref data, ref frame);
            RelocateSpawnedVehicleGrid(
                vehicleId,
                ref data,
                previousPosition,
                frame.m_position);

            flight.TakeoffReleaseFrame = CurrentFrame;
            flight.LastSafePosition = frame.m_position;
            flight.HasLastSafePosition = true;
            if (reachedAltitude)
            {
                flight.TakeoffReleased = true;
                data.m_flags &= ~Vehicle.Flags.TakingOff;
                data.m_flags |= Vehicle.Flags.Flying;
            }
            Flights[vehicleId] = flight;
            return true;
        }

        public static void EnforceTakeoffColumnAfterSimulation(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying
                || flight.TakeoffReleased)
            {
                return;
            }

            if ((data.m_flags & Vehicle.Flags.TakingOff) == 0)
            {
                flight.TakeoffReleased = true;
                flight.TakeoffReleaseFrame = CurrentFrame;
                Flights[vehicleId] = flight;
                return;
            }

            Vehicle.Frame frame = data.GetLastFrameData();
            Vector3 displacedPosition = frame.m_position;
            LockFrameToColumn(ref frame, flight.TakeoffPosition);
            data.SetFrameData(CurrentFrame, frame);
            LockFrameToColumn(ref data.m_frame0, flight.TakeoffPosition);
            LockFrameToColumn(ref data.m_frame1, flight.TakeoffPosition);
            LockFrameToColumn(ref data.m_frame2, flight.TakeoffPosition);
            LockFrameToColumn(ref data.m_frame3, flight.TakeoffPosition);
            SetSegmentFromFrame(ref data, ref frame);
            RelocateSpawnedVehicleGrid(
                vehicleId,
                ref data,
                displacedPosition,
                frame.m_position);

            flight.LastSafePosition = frame.m_position;
            flight.HasLastSafePosition = true;
            Flights[vehicleId] = flight;
        }

        public static void ReassertTakeoffAnchorAfterInitialization(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying)
            {
                return;
            }

            Vehicle.Frame frame = data.GetLastFrameData();
            Vector3 displacedPosition = frame.m_position;
            LockFrameToTakeoffAnchor(ref frame, flight.TakeoffPosition);
            data.SetFrameData(CurrentFrame, frame);
            LockFrameToTakeoffAnchor(
                ref data.m_frame0,
                flight.TakeoffPosition);
            LockFrameToTakeoffAnchor(
                ref data.m_frame1,
                flight.TakeoffPosition);
            LockFrameToTakeoffAnchor(
                ref data.m_frame2,
                flight.TakeoffPosition);
            LockFrameToTakeoffAnchor(
                ref data.m_frame3,
                flight.TakeoffPosition);
            SetSegmentFromFrame(ref data, ref frame);
            RelocateSpawnedVehicleGrid(
                vehicleId,
                ref data,
                displacedPosition,
                frame.m_position);

            flight.StableAltitude = flight.TakeoffPosition.y;
            flight.StableAltitudePhase = Vehicle.Flags.TakingOff;
            flight.HasStableAltitude = true;
            flight.LastSafePosition = flight.TakeoffPosition;
            flight.HasLastSafePosition = true;
            Flights[vehicleId] = flight;
        }

        public static void ApplyVanillaTransitionGeometry(
            ushort vehicleId,
            ref Vehicle data,
            ref Vehicle.Frame frameData)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying)
            {
                return;
            }

            bool takingOff =
                (data.m_flags & Vehicle.Flags.TakingOff) != 0;
            if (flight.TakeoffReleased)
            {
                return;
            }

            if (!takingOff)
            {
                flight.TakeoffReleased = true;
                flight.TakeoffReleaseFrame = CurrentFrame;
                Flights[vehicleId] = flight;
                return;
            }

            frameData.m_position.x = flight.TakeoffPosition.x;
            frameData.m_position.z = flight.TakeoffPosition.z;
            frameData.m_velocity.x = 0f;
            frameData.m_velocity.z = 0f;
            frameData.m_swayPosition.x = 0f;
            frameData.m_swayPosition.z = 0f;
            frameData.m_swayVelocity.x = 0f;
            frameData.m_swayVelocity.z = 0f;
        }

        public static void RecordLandingWaitReason(ushort vehicleId, string reason)
        {
            if (vehicleId != 0 && Flights[vehicleId].Phase == FlyingCarPhase.Flying)
            {
                FlyingCarFlight flight = Flights[vehicleId];
                flight.LandingWaitReason = reason;
                Flights[vehicleId] = flight;
            }
        }

        public static bool SetLandingClearanceWait(
            ushort vehicleId,
            ref Vehicle data,
            bool waiting)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight))
            {
                return false;
            }

            if (flight.WaitingForLandingClearance == waiting)
            {
                if (waiting && flight.RetryFrame != 0u)
                {
                    // Any renewed obstruction invalidates a partially
                    // completed clear-window observation.
                    flight.RetryFrame = 0u;
                    Flights[vehicleId] = flight;
                }
                return false;
            }

            flight.WaitingForLandingClearance = waiting;
            if (waiting)
            {
                if (flight.LandingClearanceWaitStartFrame == 0u)
                    flight.LandingClearanceWaitStartFrame = CurrentFrame;
            }
            else
            {
                flight.LandingClearanceWaitStartFrame = 0u;
                flight.RetryFrame = 0u;
            }
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool HasStableLandingClearance(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight))
                return false;

            // A first clear arrival may proceed normally. Only a vehicle
            // already sent to the safety hold must prove that the endpoint
            // stays clear before it begins another descent.
            if (!flight.WaitingForLandingClearance)
                return true;

            if (flight.RetryFrame == 0u)
            {
                flight.RetryFrame = unchecked(
                    CurrentFrame + LandingClearanceStabilityFrames);
                Flights[vehicleId] = flight;
                return false;
            }

            if (!HasReachedFrame(CurrentFrame, flight.RetryFrame))
                return false;

            flight.RetryFrame = 0u;
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool EnsureLandingQueueArrival(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying
                || (data.m_flags & Vehicle.Flags.Landing) == 0)
            {
                return false;
            }

            if (!flight.LandingQueueRegistered)
            {
                Vehicle.Frame frame = data.GetLastFrameData();
                flight.LandingQueueRegistered = true;
                flight.LandingQueueArrivalFrame = CurrentFrame;
                flight.LandingQueueAreaAnchor = GetLandingAnchor(flight);
                flight.HasLandingApproachAltitude = true;
                flight.LandingApproachAltitude = frame.m_position.y;
                flight.LandingColumnAligning = true;
                flight.LandingColumnAlignmentPosition = frame.m_position;
                flight.LandingColumnAlignmentFrame = CurrentFrame;
                flight.VerticalLandingCommitted = false;
                flight.LandingDescentFrame = CurrentFrame;
                flight.LandingDescentAltitude = frame.m_position.y;
                flight.WaitingForLandingClearance = true;
                flight.LandingClearanceWaitStartFrame = CurrentFrame;
                Flights[vehicleId] = flight;
            }

            AddLandingQueueVehicle(vehicleId);
            return true;
        }

        public static bool HasLandingQueuePriority(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || !flight.LandingQueueRegistered)
            {
                return false;
            }

            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return false;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);

            for (int i = 0; i < _landingQueueCount; i++)
            {
                ushort otherVehicleId = LandingQueueVehicleIds[i];
                if (otherVehicleId == vehicleId)
                    continue;

                if (otherVehicleId >= vehicleLimit)
                {
                    RemoveLandingQueueVehicle(otherVehicleId);
                    i--;
                    continue;
                }

                ref Vehicle otherData =
                    ref manager.m_vehicles.m_buffer[otherVehicleId];
                FlyingCarFlight other = Flights[otherVehicleId];
                if (!other.LandingQueueRegistered
                    || other.Phase != FlyingCarPhase.Flying
                    || (otherData.m_flags & Vehicle.Flags.Created) == 0
                    || (otherData.m_flags & Vehicle.Flags.Landing) == 0
                    || otherData.Info == null
                    || other.PrefabIndex
                       != otherData.Info.m_prefabDataIndex
                    || other.CitizenUnits != otherData.m_citizenUnits)
                {
                    RemoveLandingQueueVehicle(otherVehicleId);
                    i--;
                    continue;
                }

                float deltaX = other.LandingQueueAreaAnchor.x
                               - flight.LandingQueueAreaAnchor.x;
                float deltaZ = other.LandingQueueAreaAnchor.z
                               - flight.LandingQueueAreaAnchor.z;
                if (deltaX * deltaX + deltaZ * deltaZ
                    >= LandingQueueAreaRadiusSqr)
                {
                    continue;
                }

                int arrivalComparison = unchecked(
                    (int)(other.LandingQueueArrivalFrame
                          - flight.LandingQueueArrivalFrame));
                if (arrivalComparison < 0
                    || (arrivalComparison == 0
                        && otherVehicleId < vehicleId))
                {
                    return false;
                }
            }

            return true;
        }

        public static void YieldBlockedLandingQueuePriority(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || !flight.LandingQueueRegistered)
            {
                return;
            }

            // A blocked oldest endpoint must not strand every other clear
            // arrival in the same local queue. Retain the registration and
            // exact journey, but move this turn behind flights already
            // waiting so another clear endpoint can use the one-at-a-time
            // descent exclusion.
            flight.LandingQueueArrivalFrame = CurrentFrame;
            Flights[vehicleId] = flight;
        }

        public static bool ShouldSearchLandingAlternative(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying
                || (!flight.IsCargoDrone
                    && !flight.PrimaryControlLanding
                    && flight.PassengerLandingRelocationCount
                       >= MaximumPassengerLandingRelocations))
            {
                return false;
            }

            if (flight.LandingAlternativeRetryFrame != 0u
                && !HasReachedFrame(
                    CurrentFrame,
                    flight.LandingAlternativeRetryFrame))
            {
                return false;
            }

            if (flight.LandingBlockedAttemptCount < 3)
            {
                flight.LandingBlockedAttemptCount++;
                flight.LandingAlternativeRetryFrame = unchecked(
                    CurrentFrame + LandingAlternativeRetryIntervalFrames);
                Flights[vehicleId] = flight;
                return flight.LandingBlockedAttemptCount >= 3;
            }

            return true;
        }

        public static void RecordLandingAlternativeSearch(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying)
            {
                return;
            }

            flight.LandingAlternativeRetryFrame = unchecked(
                CurrentFrame + LandingAlternativeRetryIntervalFrames);
            flight.LandingBlockedAttemptCount = 0;
            Flights[vehicleId] = flight;
        }

        public static bool RunLandingClearanceHoldStep(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying)
            {
                return false;
            }

            Vector3 anchor = GetLandingAnchor(flight);
            Vehicle.Frame frame = data.GetLastFrameData();
            Vector3 position = frame.m_position;
            float safeAltitude = anchor.y + LandingSafeHoldingHeight;
            float movementStep = GetLandingMovementStep(
                flight.LandingDescentFrame,
                LandingVerticalUnitsPerSimulationFrame);
            bool climbing = position.y < safeAltitude;
            if (climbing)
                position.y = Mathf.Min(safeAltitude, position.y + movementStep);

            bool reachedSafeAltitude =
                position.y >= safeAltitude - TouchdownTolerance;

            frame.m_position = position;
            frame.m_velocity = climbing && !reachedSafeAltitude
                ? Vector3.up * Mathf.Min(
                    AuthoritativeEndpointFrameSpeed,
                    safeAltitude - position.y)
                : Vector3.zero;
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_rotation =
                UniversalFlyingCarController.LevelFlightRotation(
                    frame.m_rotation);
            frame.m_angleVelocity = 0f;
            frame.m_steerAngle = 0f;
            data.SetFrameData(CurrentFrame, frame);
            SetSegmentFromFrame(ref data, ref frame);

            flight.HasLandingApproachAltitude = true;
            flight.LandingApproachAltitude = position.y;
            flight.LandingColumnAligning = true;
            flight.LandingColumnAlignmentPosition = position;
            flight.LandingColumnAlignmentFrame = CurrentFrame;
            flight.LandingDescentFrame = CurrentFrame;
            flight.LandingDescentAltitude = position.y;
            flight.LastSafePosition = position;
            flight.HasLastSafePosition = true;
            if (flight.VerticalLandingCommitted
                && position.y >= safeAltitude - TouchdownTolerance)
            {
                // The vehicle owns the local final-descent exclusion only
                // while it is below the safe holding band. Once it has
                // climbed clear, leave it waiting at the same endpoint but
                // let another nearby flight acquire the bounded descent.
                flight.VerticalLandingCommitted = false;
            }
            Flights[vehicleId] = flight;
            return true;
        }

        public static bool RunAuthoritativeLandingStep(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.Flying
                || (data.m_flags & Vehicle.Flags.Landing) == 0)
            {
                return false;
            }

            Vector3 landingAnchor = GetLandingAnchor(flight);
            Vehicle.Frame frame = data.GetLastFrameData();
            Vector3 gridPositionBeforeStep = frame.m_position;
            if (!flight.HasLandingApproachAltitude)
            {
                // GetLastFrameData is the authoritative live simulation frame
                // at this boundary. LastSafePosition is sampled from native
                // UpdateFrame callbacks, which also visit older interpolation
                // slots and can therefore lag as far back as take-off. It may
                // inform bounded collision observation, but it must never
                // choose the landing-entry position.
                flight.LandingApproachAltitude = frame.m_position.y;
                flight.HasLandingApproachAltitude = true;
                flight.LandingColumnAligning = true;
                flight.LandingColumnAlignmentPosition = frame.m_position;
                flight.LandingColumnAlignmentFrame = CurrentFrame;
                float startDeltaX =
                    landingAnchor.x - frame.m_position.x;
                float startDeltaZ =
                    landingAnchor.z - frame.m_position.z;
                CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Vehicle " + vehicleId
                          + " entered authoritative landing"
                          + " horizontalDistance="
                          + Mathf.Sqrt(
                              startDeltaX * startDeltaX
                              + startDeltaZ * startDeltaZ).ToString("F1")
                          + " verticalDistance="
                          + Mathf.Max(
                              0f,
                              flight.LandingApproachAltitude
                              - landingAnchor.y).ToString("F1")
                          + ".");
            }

            Vector3 position = flight.VerticalLandingCommitted
                ? frame.m_position
                : flight.LandingColumnAlignmentPosition;
            Quaternion rotation =
                UniversalFlyingCarController.LevelFlightRotation(
                    frame.m_rotation);
            Quaternion previousLevelRotation = rotation;
            uint landingElapsed = 1u;
            float descentElapsedFrames = 0f;
            bool wasVerticallyCommitted =
                flight.VerticalLandingCommitted;
            bool acceleratedRecoveryLanding =
                flight.ForcedRecoveryLanding;
            if (!flight.VerticalLandingCommitted)
            {
                float deltaX = landingAnchor.x - position.x;
                float deltaZ = landingAnchor.z - position.z;
                float remaining = Mathf.Sqrt(
                    deltaX * deltaX + deltaZ * deltaZ);
                uint elapsed = GetLandingFrameDelta(
                    flight.LandingColumnAlignmentFrame);
                landingElapsed = elapsed;
                float horizontalUnitsPerSimulationFrame =
                    GetLandingHorizontalUnitsPerSimulationFrame(
                        flight,
                        remaining,
                        acceleratedRecoveryLanding);
                if (remaining <= TouchdownTolerance)
                {
                    position.x = landingAnchor.x;
                    position.z = landingAnchor.z;
                    flight.LandingColumnAligning = false;
                    flight.VerticalLandingCommitted = true;
                    position.y = flight.LandingApproachAltitude;
                    flight.LandingDescentAltitude = position.y;
                    descentElapsedFrames = elapsed;
                }
                else
                {
                    Vector3 approachDirection =
                        new Vector3(deltaX, 0f, deltaZ) / remaining;
                    Quaternion approachRotation =
                        Quaternion.LookRotation(
                            approachDirection,
                            Vector3.up);
                    float yawDegreesPerSimulationFrame =
                        acceleratedRecoveryLanding
                            ? PrimaryShutdownYawDegreesPerSimulationFrame
                            : flight.PassengerTrafficStepApplied
                            ? RelocatedLandingYawDegreesPerSimulationFrame
                            : LandingYawDegreesPerSimulationFrame;
                    float headingAngle = Quaternion.Angle(
                        rotation,
                        approachRotation);
                    rotation = Quaternion.RotateTowards(
                        rotation,
                        approachRotation,
                        yawDegreesPerSimulationFrame * elapsed);
                    float turningFrames = headingAngle
                                          <= LandingMovementHeadingToleranceDegrees
                        ? 0f
                        : Mathf.Min(
                            elapsed,
                            (headingAngle
                             - LandingMovementHeadingToleranceDegrees)
                            / yawDegreesPerSimulationFrame);
                    float movementFrames = Mathf.Max(
                        0f,
                        elapsed - turningFrames);
                    float alignmentStep =
                        horizontalUnitsPerSimulationFrame * movementFrames;
                    if (movementFrames > 0f)
                    {
                        if (remaining <= alignmentStep)
                        {
                            position.x = landingAnchor.x;
                            position.z = landingAnchor.z;
                            flight.LandingColumnAligning = false;
                            flight.VerticalLandingCommitted = true;
                            position.y = flight.LandingApproachAltitude;
                            flight.LandingDescentAltitude = position.y;
                            float movementFramesUsed =
                                remaining
                                / horizontalUnitsPerSimulationFrame;
                            descentElapsedFrames = Mathf.Max(
                                0f,
                                movementFrames - movementFramesUsed);
                        }
                        else
                        {
                            position.x +=
                                approachDirection.x * alignmentStep;
                            position.z +=
                                approachDirection.z * alignmentStep;
                        }
                    }
                }

                if (!flight.VerticalLandingCommitted)
                    position.y = flight.LandingApproachAltitude;
                flight.LandingColumnAlignmentPosition = position;
                flight.LandingColumnAlignmentFrame = CurrentFrame;
            }

            if (flight.VerticalLandingCommitted && !wasVerticallyCommitted)
            {
                // Alignment can reach the column in this step from outside
                // ApplyLandingYawAtColumn's tolerance. Commit the body yaw
                // actually proved clear, rather than the travel heading.
                Quaternion touchdownRotation;
                if (AirborneFlightPrimitives.TryResolveClearLandingYaw(
                        vehicleId, ref data, landingAnchor,
                        out touchdownRotation))
                {
                    rotation = touchdownRotation;
                }
                else
                {
                    flight.VerticalLandingCommitted = false;
                    flight.LandingColumnAligning = true;
                    flight.WaitingForLandingClearance = true;
                    flight.RetryFrame = 0u;
                }
            }

            if (flight.VerticalLandingCommitted)
            {
                if (wasVerticallyCommitted)
                {
                    landingElapsed = GetLandingFrameDelta(
                        flight.LandingDescentFrame);
                    descentElapsedFrames = landingElapsed;
                }
                float descentStep =
                    (acceleratedRecoveryLanding
                        ? PrimaryShutdownVerticalUnitsPerSimulationFrame
                        : LandingVerticalUnitsPerSimulationFrame)
                    * descentElapsedFrames;
                float nextAltitude = Mathf.Max(
                    landingAnchor.y,
                    position.y - descentStep);
                position.y = nextAltitude;
                position.x = landingAnchor.x;
                position.z = landingAnchor.z;
                flight.LandingDescentFrame = CurrentFrame;
            }

            bool reachedTouchdown =
                flight.VerticalLandingCommitted
                && position.y
                   <= landingAnchor.y + TouchdownTolerance;
            frame.m_position = position;
            frame.m_velocity = GetAuthoritativeLandingRenderTangent(
                flight,
                position,
                landingAnchor,
                rotation,
                reachedTouchdown,
                acceleratedRecoveryLanding);
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            UniversalFlyingCarController.ApplyAuthoritativeLandingBank(
                ref frame,
                previousLevelRotation,
                rotation,
                landingElapsed);
            frame.m_steerAngle = 0f;
            data.SetFrameData(CurrentFrame, frame);
            SetSegmentFromFrame(ref data, ref frame);
            RelocateSpawnedVehicleGrid(
                vehicleId,
                ref data,
                gridPositionBeforeStep,
                position);

            flight.LastSafePosition = position;
            flight.HasLastSafePosition = true;
            if (reachedTouchdown)
            {
                flight.Phase = FlyingCarPhase.AwaitingGroundPath;
                flight.RetryFrame = CurrentFrame + 1u;
                Flights[vehicleId] = flight;
                return true;
            }

            Flights[vehicleId] = flight;
            return false;
        }

        public static bool TryApplyCargoTrafficMargin(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 position)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || !flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.Flying
                || (flight.CargoTrafficMarginApplied
                    && CityAirMobilitySettings.AllowCargoDrones)
                || !IsFinite(position)
                || flight.VerticalLandingCommitted
                || (position - flight.CargoTouchdownPosition).sqrMagnitude < 1f
                || IsLandingReserved(position, vehicleId)
                || !AirborneFlightPrimitives.IsGroundPositionClear(vehicleId, position))
            {
                return false;
            }

            Vector3 currentPosition = data.GetLastFramePosition();
            RemoveLandingQueueVehicle(vehicleId);
            flight.LandingQueueRegistered = false;
            flight.LandingQueueArrivalFrame = 0u;
            flight.WaitingForLandingClearance = false;
            flight.LandingClearanceWaitStartFrame = 0u;
            flight.LandingBlockedAttemptCount = 0;
            flight.LandingWaitReason = null;
            flight.CargoTouchdownPosition = position;
            flight.CargoTrafficMarginApplied = true;
            flight.RetryFrame = 0u;
            flight.LandingQueueAreaAnchor = position;
            flight.HasLandingApproachAltitude = true;
            flight.LandingApproachAltitude = currentPosition.y;
            flight.LandingColumnAligning = true;
            flight.LandingColumnAlignmentPosition = currentPosition;
            flight.LandingColumnAlignmentFrame = CurrentFrame;
            flight.VerticalLandingCommitted = false;
            flight.LandingDescentFrame = 0u;
            flight.LandingDescentAltitude = 0f;
            flight.LastSafePosition = currentPosition;
            flight.HasLastSafePosition = true;
            Flights[vehicleId] = flight;
            TrackLandingReservation(vehicleId, flight);
            return true;
        }

        public static bool TryApplyPassengerTrafficStep(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 position)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.Flying
                || (!flight.PrimaryControlLanding
                    && flight.PassengerLandingRelocationCount
                       >= MaximumPassengerLandingRelocations))
            {
                return false;
            }

            Vector3 currentPosition = data.GetLastFramePosition();
            flight.Destination = position;
            flight.PassengerTrafficStepApplied = true;
            // Shutdown must remain recoverable when moving road traffic
            // consumes successive clear margins, including a saved flight
            // that already exhausted the old three-relocation limit. Keep
            // the persisted byte bounded; searches retain their timed gate.
            if (flight.PassengerLandingRelocationCount
                < MaximumPassengerLandingRelocations)
                flight.PassengerLandingRelocationCount++;
            flight.LandingQueueRegistered = false;
            flight.LandingQueueArrivalFrame = 0u;
            flight.LandingQueueAreaAnchor = position;
            flight.LandingBlockedAttemptCount = 0;
            flight.RetryFrame = 0u;
            flight.WaitingForLandingClearance = false;
            flight.LandingClearanceWaitStartFrame = 0u;
            flight.LandingAlternativeRetryFrame = unchecked(
                CurrentFrame + LandingAlternativeRetryIntervalFrames);
            flight.HasLandingApproachAltitude = true;
            flight.LandingApproachAltitude = currentPosition.y;
            flight.LandingColumnAligning = true;
            flight.LandingColumnAlignmentPosition = currentPosition;
            flight.LandingColumnAlignmentFrame = CurrentFrame;
            flight.VerticalLandingCommitted = false;
            flight.LandingDescentFrame = 0u;
            flight.LandingDescentAltitude = 0f;
            flight.LastSafePosition = currentPosition;
            flight.HasLastSafePosition = true;
            Flights[vehicleId] = flight;
            RemoveLandingQueueVehicle(vehicleId);
            TrackLandingReservation(vehicleId, flight);
            return true;
        }

        public static bool TryRedirectUnsupportedRoadLanding(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 position)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.AwaitingGroundPath
                || !IsFinite(position)
                || IsLandingReserved(position, vehicleId))
            {
                return false;
            }

            Vector3 currentPosition = data.GetLastFramePosition();
            flight.Phase = FlyingCarPhase.Flying;
            flight.Destination = position;
            flight.LandingReservationCommitted = true;
            flight.WaitingForLandingClearance = false;
            flight.LandingClearanceWaitStartFrame = 0u;
            flight.LandingQueueRegistered = false;
            flight.LandingQueueArrivalFrame = 0u;
            flight.LandingQueueAreaAnchor = position;
            flight.LandingAlternativeRetryFrame = 0u;
            flight.HasLandingApproachAltitude = true;
            flight.LandingApproachAltitude = currentPosition.y;
            flight.LandingColumnAligning = true;
            flight.LandingColumnAlignmentPosition = currentPosition;
            flight.LandingColumnAlignmentFrame = CurrentFrame;
            flight.VerticalLandingCommitted = false;
            flight.LandingDescentFrame = 0u;
            flight.LandingDescentAltitude = 0f;
            flight.RetryFrame = 0u;
            flight.GroundPathFailureCount = 0;
            flight.LastSafePosition = currentPosition;
            flight.HasLastSafePosition = true;
            data.m_flags &= ~(Vehicle.Flags.TakingOff
                              | Vehicle.Flags.Flying
                              | Vehicle.Flags.Stopped);
            data.m_flags |= Vehicle.Flags.Landing;
            Flights[vehicleId] = flight;
            TrackLandingReservation(vehicleId, flight);
            return true;
        }

        public static bool TryCommitLandingReservation(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 position)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.Flying
                || !IsFinite(position))
            {
                return false;
            }

            if (flight.LandingReservationCommitted)
                return true;
            if (IsLandingReserved(position, vehicleId))
                return false;

            flight.Destination = position;
            flight.LandingReservationCommitted = true;
            flight.LandingQueueAreaAnchor = position;
            flight.WaitingForLandingClearance = false;
            flight.LandingClearanceWaitStartFrame = 0u;
            flight.LandingAlternativeRetryFrame = 0u;
            Flights[vehicleId] = flight;
            TrackLandingReservation(vehicleId, flight);
            return true;
        }

        private static float GetLandingMovementStep(
            uint previousFrame,
            float unitsPerSimulationFrame)
        {
            return unitsPerSimulationFrame
                   * GetLandingFrameDelta(previousFrame);
        }

        private static float GetLandingHorizontalUnitsPerSimulationFrame(
            FlyingCarFlight flight,
            float remainingDistance,
            bool acceleratedRecoveryLanding)
        {
            if (flight.PrimaryControlLanding
                || (flight.IsCargoDrone && !CityAirMobilitySettings.AllowCargoDrones))
                return CancellationUnitsPerSimulationFrame;
            if (acceleratedRecoveryLanding)
                return PrimaryShutdownHorizontalUnitsPerSimulationFrame;
            if (!flight.PassengerTrafficStepApplied)
                return LandingHorizontalUnitsPerSimulationFrame;

            float speed = Mathf.Clamp(
                remainingDistance * RelocatedLandingDistanceResponse,
                RelocatedLandingMinimumHorizontalSpeed,
                RelocatedLandingMaximumHorizontalSpeed);
            return speed / 60f;
        }

        private static uint GetLandingFrameDelta(uint previousFrame)
        {
            uint elapsed = previousFrame == 0u
                ? 1u
                : unchecked(CurrentFrame - previousFrame);
            if (elapsed > MaximumLandingFrameDelta)
                return MaximumLandingFrameDelta;
            return elapsed < 1u ? 1u : elapsed;
        }

        private static Vector3 GetAuthoritativeLandingRenderTangent(
            FlyingCarFlight flight,
            Vector3 position,
            Vector3 landingAnchor,
            Quaternion rotation,
            bool reachedTouchdown,
            bool acceleratedRecoveryLanding)
        {
            // Vehicle render history stores one frame per sixteen simulation
            // ticks and consumes m_velocity as the outgoing Bezier tangent.
            // Publish the intended next stored-frame movement, clamped to the
            // remaining endpoint distance. Reusing the previous interval's
            // full displacement can make the final curve overshoot below the
            // touchdown plane when less than one interval remains.
            if (reachedTouchdown)
                return Vector3.zero;

            if (flight.VerticalLandingCommitted)
            {
                float remainingHeight = Mathf.Max(
                    0f,
                    position.y - landingAnchor.y);
                float endpointFrameSpeed =
                    (acceleratedRecoveryLanding
                        ? PrimaryShutdownVerticalSpeed
                        : AuthoritativeLandingVerticalSpeed)
                    * MaximumLandingFrameDelta / 60f;
                return Vector3.down * Mathf.Min(
                    endpointFrameSpeed,
                    remainingHeight);
            }

            Vector3 toColumn = new Vector3(
                landingAnchor.x - position.x,
                0f,
                landingAnchor.z - position.z);
            float remainingHorizontal = toColumn.magnitude;
            if (remainingHorizontal <= TouchdownTolerance)
                return Vector3.zero;

            Vector3 direction = toColumn / remainingHorizontal;
            Quaternion targetRotation = Quaternion.LookRotation(
                direction,
                Vector3.up);
            if (Quaternion.Angle(rotation, targetRotation)
                > LandingMovementHeadingToleranceDegrees)
            {
                return Vector3.zero;
            }

            float intendedDistance =
                GetLandingHorizontalUnitsPerSimulationFrame(
                    flight,
                    remainingHorizontal,
                    acceleratedRecoveryLanding)
                * MaximumLandingFrameDelta;
            return direction * Mathf.Min(
                intendedDistance,
                remainingHorizontal);
        }

        private static Vector3 GetLandingAnchor(FlyingCarFlight flight)
        {
            return flight.IsCargoDrone
                ? flight.CargoTouchdownPosition
                : flight.Destination;
        }

        private static void RelocateSpawnedVehicleGrid(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 previousPosition,
            Vector3 currentPosition)
        {
            if ((data.m_flags & Vehicle.Flags.Spawned) == 0
                || data.Info == null)
            {
                return;
            }

            bool large = data.Info.m_isLargeVehicle;
            float cellSize = large ? 320f : 32f;
            int halfGrid = large ? 27 : 270;
            int maximumCell = large ? 53 : 539;
            int previousX = Mathf.Clamp(
                (int)(previousPosition.x / cellSize + halfGrid),
                0,
                maximumCell);
            int previousZ = Mathf.Clamp(
                (int)(previousPosition.z / cellSize + halfGrid),
                0,
                maximumCell);
            int currentX = Mathf.Clamp(
                (int)(currentPosition.x / cellSize + halfGrid),
                0,
                maximumCell);
            int currentZ = Mathf.Clamp(
                (int)(currentPosition.z / cellSize + halfGrid),
                0,
                maximumCell);
            if (previousX == currentX && previousZ == currentZ)
                return;

            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return;

            manager.RemoveFromGrid(
                vehicleId,
                ref data,
                large,
                previousX,
                previousZ);
            manager.AddToGrid(
                vehicleId,
                ref data,
                large,
                currentX,
                currentZ);
        }

        public static void MarkArrived(ushort vehicleId, ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight))
                return;

            flight.Phase = FlyingCarPhase.AwaitingGroundPath;
            if (flight.IsCargoDrone)
                flight.CargoNativeArrivalConfirmed = true;
            flight.RetryFrame = CurrentFrame + 1u;
            Flights[vehicleId] = flight;
        }

        public static bool BeginAuthoritativeRoadLandingAfterNativeArrival(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlight flight;
            if (!TryGet(vehicleId, ref data, out flight)
                || flight.Phase != FlyingCarPhase.AwaitingGroundPath)
            {
                return false;
            }

            // Passenger/service and cargo controllers all call this boundary
            // after the shared native helicopter adapter reports arrival.
            // Cargo then uses CargoTouchdownPosition through GetLandingAnchor;
            // rejecting it here leaves the flight permanently awaiting while
            // its four old horizontal frame slots continue to be rendered.
            flight.Phase = FlyingCarPhase.Flying;
            flight.RetryFrame = 0u;
            flight.WaitingForLandingClearance = false;
            flight.LandingClearanceWaitStartFrame = 0u;
            flight.LandingQueueRegistered = false;
            flight.LandingQueueArrivalFrame = 0u;
            flight.LandingQueueAreaAnchor = Vector3.zero;
            flight.LandingAlternativeRetryFrame = 0u;
            flight.HasLandingApproachAltitude = false;
            flight.LandingApproachAltitude = 0f;
            flight.LandingColumnAligning = false;
            flight.LandingColumnAlignmentPosition = Vector3.zero;
            flight.LandingColumnAlignmentFrame = 0u;
            flight.VerticalLandingCommitted = false;
            flight.LandingDescentFrame = 0u;
            flight.LandingDescentAltitude = 0f;
            data.m_flags &= ~(Vehicle.Flags.TakingOff | Vehicle.Flags.Flying);
            data.m_flags |= Vehicle.Flags.Landing;
            Flights[vehicleId] = flight;
            return true;
        }

        internal static void ClearReleasedCargoFlight(ushort vehicleId)
        {
            if (vehicleId == 0)
                return;

            // A recreated carrier can be allocated into another saved flight's
            // slot and then rolled back. Release the live ledger, but retain
            // the pending saved identity and its reservation for reconciliation.
            FlightDiscontinuityDiagnostics.Clear(vehicleId);
            RemoveLandingQueueVehicle(vehicleId);
            Flights[vehicleId] = default(FlyingCarFlight);
            if (PendingLoadedFlights[vehicleId].Active)
                TrackLandingReservation(vehicleId, PendingLoadedFlights[vehicleId].Flight);
            else
                UntrackLandingReservation(vehicleId);
        }

        public static void Clear(ushort vehicleId)
        {
            if (vehicleId != 0)
            {
                FlightDiscontinuityDiagnostics.Clear(vehicleId);
                RemoveLandingQueueVehicle(vehicleId);
                Flights[vehicleId] = default(FlyingCarFlight);
                UntrackLandingReservation(vehicleId);
                if (PendingLoadedFlights[vehicleId].Active)
                {
                    if (_pendingLoadedFlightCount > 0)
                        _pendingLoadedFlightCount--;
                    if (PendingReconciliationAttempts[vehicleId] < 3
                        && _priorityPendingFlightCount > 0)
                    {
                        _priorityPendingFlightCount--;
                    }
                }
                PendingLoadedFlights[vehicleId] =
                    default(PendingLoadedFlight);
                PendingReconciliationAttempts[vehicleId] = 0;
            }
        }

        private static uint CurrentFrame
        {
            get
            {
                SimulationManager manager = SimulationManager.instance;
                return manager == null ? 0u : manager.m_currentFrameIndex;
            }
        }

        private static bool HasReachedFrame(uint current, uint deadline)
        {
            return unchecked((int)(current - deadline)) >= 0;
        }

        private static void AddLandingQueueVehicle(ushort vehicleId)
        {
            if (vehicleId == 0
                || LandingQueueIndexPlusOne[vehicleId] != 0)
            {
                return;
            }

            LandingQueueVehicleIds[_landingQueueCount] = vehicleId;
            LandingQueueIndexPlusOne[vehicleId] = _landingQueueCount + 1;
            _landingQueueCount++;
        }

        private static void RemoveLandingQueueVehicle(ushort vehicleId)
        {
            if (vehicleId == 0)
                return;
            int indexPlusOne = LandingQueueIndexPlusOne[vehicleId];
            if (indexPlusOne == 0)
                return;

            int index = indexPlusOne - 1;
            int lastIndex = _landingQueueCount - 1;
            ushort lastVehicleId = LandingQueueVehicleIds[lastIndex];
            LandingQueueVehicleIds[index] = lastVehicleId;
            LandingQueueIndexPlusOne[lastVehicleId] = index + 1;
            LandingQueueVehicleIds[lastIndex] = 0;
            LandingQueueIndexPlusOne[vehicleId] = 0;
            _landingQueueCount = lastIndex;
        }

        private static void ClearAll()
        {
            System.Array.Clear(Flights, 0, Flights.Length);
            System.Array.Clear(
                PendingLoadedFlights,
                0,
                PendingLoadedFlights.Length);
            System.Array.Clear(
                LoadedVehicleIdRemaps,
                0,
                LoadedVehicleIdRemaps.Length);
            System.Array.Clear(
                PendingReconciliationAttempts,
                0,
                PendingReconciliationAttempts.Length);
            System.Array.Clear(
                PersistentNativeFlagsCaptured,
                0,
                PersistentNativeFlagsCaptured.Length);
            System.Array.Clear(
                LandingQueueVehicleIds,
                0,
                LandingQueueVehicleIds.Length);
            System.Array.Clear(
                LandingQueueIndexPlusOne,
                0,
                LandingQueueIndexPlusOne.Length);
            LandingReservationCells.Clear();
            System.Array.Clear(
                LandingReservationIndexed,
                0,
                LandingReservationIndexed.Length);
            _persistentBindingTransactionActive = false;
            _pendingLoadedFlightCount = 0;
            _priorityPendingFlightCount = 0;
            _pendingReconciliationCursor = 1;
            _landingQueueCount = 0;
        }

        private static void LockFrameToColumn(
            ref Vehicle.Frame frame,
            Vector3 anchor)
        {
            frame.m_position.x = anchor.x;
            frame.m_position.z = anchor.z;
            frame.m_velocity.x = 0f;
            frame.m_velocity.z = 0f;
            frame.m_swayPosition.x = 0f;
            frame.m_swayPosition.z = 0f;
            frame.m_swayVelocity.x = 0f;
            frame.m_swayVelocity.z = 0f;
        }

        private static void LockFrameToTakeoffAnchor(
            ref Vehicle.Frame frame,
            Vector3 anchor)
        {
            frame.m_position = anchor;
            frame.m_velocity = Vector3.zero;
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_angleVelocity = 0f;
            frame.m_steerAngle = 0f;
        }

        private static void SetSegmentFromFrame(
            ref Vehicle data,
            ref Vehicle.Frame frame)
        {
            float halfLength = 0.5f;
            if (data.Info != null && data.Info.m_generatedInfo != null)
            {
                halfLength = Mathf.Max(
                    halfLength,
                    data.Info.m_generatedInfo.m_size.z * 0.5f);
            }

            Vector3 extent = frame.m_rotation
                             * new Vector3(0f, 0f, halfLength);
            data.m_segment.a = frame.m_position - extent;
            data.m_segment.b = frame.m_position + extent;
        }

        internal static bool IsLandingReserved(Vector3 destination)
        {
            return IsLandingReserved(destination, 0);
        }

        internal static bool IsLandingReserved(
            Vector3 destination,
            ushort ignoredVehicleId)
        {
            int cellX = Mathf.FloorToInt(
                destination.x / LandingReservationCellSize);
            int cellZ = Mathf.FloorToInt(
                destination.z / LandingReservationCellSize);
            for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
            {
                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    long key = GetLandingReservationCellKey(
                        cellX + offsetX,
                        cellZ + offsetZ);
                    List<ushort> vehicleIds;
                    if (!LandingReservationCells.TryGetValue(
                            key,
                            out vehicleIds))
                    {
                        continue;
                    }

                    for (int index = 0;
                         index < vehicleIds.Count;
                         index++)
                    {
                        ushort vehicleId = vehicleIds[index];
                        if (vehicleId == ignoredVehicleId
                            || !LandingReservationIndexed[vehicleId]
                            || LandingReservationCellKeys[vehicleId] != key)
                        {
                            continue;
                        }

                        Vector3 reservedPosition;
                        if (!TryGetIndexedLandingReservation(
                                vehicleId,
                                out reservedPosition))
                        {
                            continue;
                        }
                        float deltaX =
                            reservedPosition.x - destination.x;
                        float deltaZ =
                            reservedPosition.z - destination.z;
                        if (deltaX * deltaX + deltaZ * deltaZ
                            < LandingReservationRadiusSqr)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static void TrackLandingReservation(
            ushort vehicleId,
            FlyingCarFlight flight)
        {
            if (vehicleId == 0
                || flight.Phase == FlyingCarPhase.None
                || !flight.LandingReservationCommitted)
            {
                UntrackLandingReservation(vehicleId);
                return;
            }

            Vector3 position = flight.IsCargoDrone
                ? flight.CargoTouchdownPosition
                : flight.Destination;
            int cellX = Mathf.FloorToInt(
                position.x / LandingReservationCellSize);
            int cellZ = Mathf.FloorToInt(
                position.z / LandingReservationCellSize);
            long key = GetLandingReservationCellKey(cellX, cellZ);
            if (LandingReservationIndexed[vehicleId]
                && LandingReservationCellKeys[vehicleId] == key)
            {
                return;
            }

            UntrackLandingReservation(vehicleId);
            List<ushort> vehicleIds;
            if (!LandingReservationCells.TryGetValue(key, out vehicleIds))
            {
                vehicleIds = new List<ushort>();
                LandingReservationCells.Add(key, vehicleIds);
            }
            vehicleIds.Add(vehicleId);
            LandingReservationCellKeys[vehicleId] = key;
            LandingReservationIndexed[vehicleId] = true;
        }

        private static void UntrackLandingReservation(ushort vehicleId)
        {
            if (vehicleId == 0 || !LandingReservationIndexed[vehicleId])
                return;

            long key = LandingReservationCellKeys[vehicleId];
            LandingReservationIndexed[vehicleId] = false;
            LandingReservationCellKeys[vehicleId] = 0L;
            List<ushort> vehicleIds;
            if (LandingReservationCells.TryGetValue(key, out vehicleIds))
            {
                vehicleIds.Remove(vehicleId);
                if (vehicleIds.Count == 0)
                    LandingReservationCells.Remove(key);
            }
        }

        private static bool TryGetIndexedLandingReservation(
            ushort vehicleId,
            out Vector3 position)
        {
            position = Vector3.zero;
            FlyingCarFlight flight = Flights[vehicleId];
            if (flight.Phase == FlyingCarPhase.None
                && PendingLoadedFlights[vehicleId].Active)
            {
                flight = PendingLoadedFlights[vehicleId].Flight;
            }
            if (flight.Phase == FlyingCarPhase.None
                || !flight.LandingReservationCommitted)
            {
                return false;
            }
            position = flight.IsCargoDrone
                ? flight.CargoTouchdownPosition
                : flight.Destination;
            return true;
        }

        private static long GetLandingReservationCellKey(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }
    }
}
