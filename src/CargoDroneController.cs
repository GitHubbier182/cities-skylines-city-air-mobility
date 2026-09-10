using System;
using System.Collections.Generic;
using System.IO;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace CityAirMobility
{
    internal struct CargoDroneTransaction
    {
        public bool Active;
        public bool DeliveryStarted;
        public bool LandingPauseStarted;
        public bool TerminalReleasePending;
        public bool PriorityDelivery;
        public uint LandingPauseStartFrame;
        public int PrefabIndex;
        public ushort SourceBuilding;
        public ushort TargetBuilding;
        public byte TransferType;
        public ushort CargoAmount;
        public uint JourneyToken;
        public Vector3 Destination;
        public float AltitudeOffset;
    }

    internal static class CargoDroneController
    {
        internal static string DescribeDiagnosticState(ushort vehicleId, ref Vehicle data)
        {
            CargoDroneTransaction transaction = Transactions[vehicleId];
            bool matches = transaction.Active && data.Info != null
                && transaction.PrefabIndex == data.Info.m_prefabDataIndex
                && transaction.SourceBuilding == data.m_sourceBuilding
                && transaction.TargetBuilding == data.m_targetBuilding
                && transaction.TransferType == data.m_transferType
                && transaction.CargoAmount == data.m_transferSize;
            return " camTransaction=" + transaction.Active
                + " camTransactionMatches=" + matches
                + " camTransactionSource=" + transaction.SourceBuilding
                + " camTransactionTarget=" + transaction.TargetBuilding
                + " camTransactionLoad=" + transaction.CargoAmount
                + " camPendingCargoSave=" + PendingLoadedCargoStates[vehicleId].Active
                + " camPendingLaunch=" + HasPendingLaunchPosition[vehicleId]
                + " camBlockedTarget=" + BlockedTargetBuildings[vehicleId];
        }

        private struct CargoMotionProgress
        {
            public bool Active;
            public uint CitizenUnits;
            public int PrefabIndex;
            public Vector3 Target;
            public float InitialHorizontalDistance;
            public float BestHorizontalDistance;
            public uint LastProgressFrame;
            public uint ObservationCount;
            public uint NextLandingSearchFrame;
            public bool SearchFailureLogged;
        }

        private struct PendingLoadedCargoState
        {
            public bool Active;
            public CargoDroneTransaction Transaction;
            public uint AdoptedJourneyToken;
            public bool HasPendingLaunch;
            public Vector3 PendingLaunch;
            public ushort BlockedTarget;
            public uint BlockedStart;
        }

        private const int VehicleCapacity = 65536;
        private const int MaximumAdoptionsPerStep = 8;
        private const uint ScheduleIntervalMask = 127u;
        private const uint SummaryIntervalMask = 2047u;
        private const float MinimumNonZeroFlightDistance = 1f;
        private const float MinimumContinuationFlightDistance = 12f;
        private const float GroundTouchdownSeparation = 6f;
        private const float GroundTouchdownHeight = 5f;
        private const float CargoProgressDistance = 4f;
        private const uint MaximumCargoNoProgressFrames = 2048u;
        private const uint RecoveryLandingSearchRetryFrames = 256u;

        private static readonly CargoDroneTransaction[] Transactions =
            new CargoDroneTransaction[VehicleCapacity];
        private static readonly PendingLoadedCargoState[]
            PendingLoadedCargoStates =
                new PendingLoadedCargoState[VehicleCapacity];
        private static readonly ushort[] ReservedTargetVehicles =
            new ushort[VehicleCapacity];
        private static readonly uint[] AdoptedJourneyTokens =
            new uint[VehicleCapacity];
        private static readonly bool[] HasPendingLaunchPosition =
            new bool[VehicleCapacity];
        private static readonly Vector3[] PendingLaunchPositions =
            new Vector3[VehicleCapacity];
        private static readonly ushort[] BlockedTargetBuildings =
            new ushort[VehicleCapacity];
        private static readonly uint[] BlockedTargetStartFrames =
            new uint[VehicleCapacity];
        private static readonly CargoMotionProgress[] MotionProgress =
            new CargoMotionProgress[VehicleCapacity];
        private static readonly List<ushort> PendingGroundVehicles =
            new List<ushort>();
        private static readonly List<ushort> RehydratedPersistentVehicles =
            new List<ushort>();
        private static int _scanCursor = 1;
        private static int _continuationScanCursor = 1;
        private static CargoFleetScan _activeFleetScan;
        private static string _activeFleetScanTicket;
        private static uint _dedicatedFleetCountFrame = uint.MaxValue;
        private static int _dedicatedFleetCount = -1;
        private static bool _schedulerConfirmed;
        private static int _persistentRestoredTransactionCount;
        private static int _adoptRejectMissingAi;
        private static int _adoptRejectTarget;
        private static int _adoptRejectEndpoint;
        private static int _adoptRejectLanding;
        private static int _adoptRejectLaunch;
        private static int _adoptRejectDistance;
        private static int _adoptRejectLaunchColumn;
        private static int _adoptRejectFlightRuntime;
        private static int _adoptRejectDuplicate;
        private static int _adoptRejectBeginFlight;
        private static bool _roadSeparationConfirmed;
        private static FlyingCarFlightAdapter _flightAdapter;

        public static bool HasActiveFleetScan
        {
            get { return _activeFleetScan != null; }
        }

        public static int PersistentRestoredTransactionCount
        {
            get { return _persistentRestoredTransactionCount; }
        }

        public static void InitializeFlightRuntime(GameObject root)
        {
            _flightAdapter = root.AddComponent<FlyingCarFlightAdapter>();
        }

        public static void ShutdownFlightRuntime()
        {
            _flightAdapter = null;
        }

        public static void BeginLevel()
        {
            DiscardPersistentLoadState();
            _scanCursor = 1;
            _continuationScanCursor = 1;
            _activeFleetScan = null;
            _activeFleetScanTicket = null;
            _dedicatedFleetCountFrame = uint.MaxValue;
            _dedicatedFleetCount = -1;
            _schedulerConfirmed = false;
            _roadSeparationConfirmed = false;
            _persistentRestoredTransactionCount = 0;
            ResetAdoptionDiagnostics();
            CargoDronePrefab.ResetForLevel();
            CargoDroneDispatchContext.ResetForLevel();
        }

        public static void DiscardPersistentLoadState()
        {
            Array.Clear(Transactions, 0, Transactions.Length);
            Array.Clear(
                PendingLoadedCargoStates,
                0,
                PendingLoadedCargoStates.Length);
            Array.Clear(
                ReservedTargetVehicles,
                0,
                ReservedTargetVehicles.Length);
            Array.Clear(AdoptedJourneyTokens, 0, AdoptedJourneyTokens.Length);
            Array.Clear(
                HasPendingLaunchPosition,
                0,
                HasPendingLaunchPosition.Length);
            Array.Clear(
                PendingLaunchPositions,
                0,
                PendingLaunchPositions.Length);
            Array.Clear(
                BlockedTargetBuildings,
                0,
                BlockedTargetBuildings.Length);
            Array.Clear(
                BlockedTargetStartFrames,
                0,
                BlockedTargetStartFrames.Length);
            Array.Clear(MotionProgress, 0, MotionProgress.Length);
            PendingGroundVehicles.Clear();
            RehydratedPersistentVehicles.Clear();
            _persistentRestoredTransactionCount = 0;
        }

        public static void EndLevel()
        {
            BeginLevel();
        }

        public static void WritePersistentState(BinaryWriter writer)
        {
            int count = 0;
            for (int i = 1; i < VehicleCapacity; i++)
            {
                if (Transactions[i].Active
                    || HasPendingLaunchPosition[i]
                    || BlockedTargetBuildings[i] != 0
                    || PendingLoadedCargoStates[i].Active)
                    count++;
            }
            writer.Write(count);
            for (int i = 1; i < VehicleCapacity; i++)
            {
                PendingLoadedCargoState pending =
                    PendingLoadedCargoStates[i];
                CargoDroneTransaction transaction = pending.Active
                    ? pending.Transaction
                    : Transactions[i];
                if (!transaction.Active
                    && !HasPendingLaunchPosition[i]
                    && BlockedTargetBuildings[i] == 0
                    && !pending.Active)
                    continue;
                writer.Write((ushort)i);
                writer.Write(transaction.Active);
                writer.Write(transaction.DeliveryStarted);
                writer.Write(transaction.LandingPauseStarted);
                writer.Write(transaction.TerminalReleasePending);
                writer.Write(transaction.PriorityDelivery);
                writer.Write(transaction.LandingPauseStartFrame);
                writer.Write(transaction.PrefabIndex);
                writer.Write(transaction.SourceBuilding);
                writer.Write(transaction.TargetBuilding);
                writer.Write(transaction.TransferType);
                writer.Write(transaction.CargoAmount);
                writer.Write(transaction.JourneyToken);
                WritePersistentVector(writer, transaction.Destination);
                writer.Write(transaction.AltitudeOffset);
                writer.Write(
                    pending.Active
                        ? pending.AdoptedJourneyToken
                        : AdoptedJourneyTokens[i]);
                writer.Write(
                    pending.Active
                        ? pending.HasPendingLaunch
                        : HasPendingLaunchPosition[i]);
                WritePersistentVector(
                    writer,
                    pending.Active
                        ? pending.PendingLaunch
                        : PendingLaunchPositions[i]);
                writer.Write(
                    pending.Active
                        ? pending.BlockedTarget
                        : BlockedTargetBuildings[i]);
                writer.Write(
                    pending.Active
                        ? pending.BlockedStart
                        : BlockedTargetStartFrames[i]);
            }
        }

        public static int ReadPersistentState(BinaryReader reader)
        {
            VehicleManager manager = VehicleManager.instance;
            int liveLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_vehicles.m_size,
                    manager.m_vehicles.m_buffer.Length);
            int count = reader.ReadInt32();
            if (count < 0 || count >= VehicleCapacity)
                throw new InvalidDataException(
                    "Invalid persisted cargo transaction count.");
            int restored = 0;
            int pendingCount = 0;
            for (int i = 0; i < count; i++)
            {
                ushort vehicleId = reader.ReadUInt16();
                CargoDroneTransaction transaction =
                    new CargoDroneTransaction
                    {
                        Active = reader.ReadBoolean(),
                        DeliveryStarted = reader.ReadBoolean(),
                        LandingPauseStarted = reader.ReadBoolean(),
                        TerminalReleasePending = reader.ReadBoolean(),
                        PriorityDelivery = reader.ReadBoolean(),
                        LandingPauseStartFrame = reader.ReadUInt32(),
                        PrefabIndex = reader.ReadInt32(),
                        SourceBuilding = reader.ReadUInt16(),
                        TargetBuilding = reader.ReadUInt16(),
                        TransferType = reader.ReadByte(),
                        CargoAmount = reader.ReadUInt16(),
                        JourneyToken = reader.ReadUInt32(),
                        Destination = ReadPersistentVector(reader),
                        AltitudeOffset = reader.ReadSingle()
                    };
                uint adoptedJourneyToken = reader.ReadUInt32();
                bool hasPendingLaunch = reader.ReadBoolean();
                Vector3 pendingLaunch = ReadPersistentVector(reader);
                ushort blockedTarget = reader.ReadUInt16();
                uint blockedStart = reader.ReadUInt32();
                if (!IsFinitePersistentVector(transaction.Destination)
                    || !IsFinitePersistentValue(
                        transaction.AltitudeOffset)
                    || !IsFinitePersistentVector(pendingLaunch)
                    || (transaction.Active
                        && transaction.PrefabIndex < 0))
                {
                    throw new InvalidDataException(
                        "Invalid persisted cargo state for vehicle "
                        + vehicleId + ".");
                }

                bool retireLegacyTerminal =
                    transaction.TerminalReleasePending;
                transaction.DeliveryStarted = false;
                transaction.LandingPauseStarted = false;
                transaction.TerminalReleasePending = false;
                transaction.LandingPauseStartFrame = 0u;
                if (retireLegacyTerminal)
                    transaction.Active = false;
                blockedTarget = 0;
                blockedStart = 0u;

                vehicleId =
                    FlyingCarFlightRegistry.ResolveLoadedVehicleId(vehicleId);
                if (vehicleId == 0 || vehicleId >= liveLimit)
                    continue;
                ref Vehicle data =
                    ref manager.m_vehicles.m_buffer[vehicleId];
                PendingLoadedCargoStates[vehicleId] =
                    new PendingLoadedCargoState
                    {
                        Active = true,
                        Transaction = transaction,
                        AdoptedJourneyToken = adoptedJourneyToken,
                        HasPendingLaunch = hasPendingLaunch,
                        PendingLaunch = pendingLaunch,
                        BlockedTarget = blockedTarget,
                        BlockedStart = blockedStart
                    };
                if (TryActivatePendingLoadedCargoState(
                        vehicleId,
                        ref data))
                {
                    restored++;
                }
                else
                {
                    pendingCount++;
                }
            }
            CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Saved cargo state rebound:"
                + " restored=" + restored
                + " pending=" + pendingCount
                + ".");
            _persistentRestoredTransactionCount = restored;
            return restored;
        }

        public static bool TryRehydratePersistedDrone(
            ushort savedVehicleId,
            FlyingCarFlight flight,
            ushort savedSourceBuilding,
            ushort savedTargetBuilding,
            ushort savedTransferSize,
            out ushort loadedVehicleId)
        {
            loadedVehicleId = 0;
            if (savedVehicleId == 0 || !flight.IsCargoDrone)
                return false;

            PendingLoadedCargoState pending =
                PendingLoadedCargoStates[savedVehicleId];
            CargoDroneTransaction transaction = pending.Transaction;
            if (!pending.Active
                || !transaction.Active
                || transaction.PrefabIndex != flight.PrefabIndex
                || transaction.SourceBuilding != savedSourceBuilding
                || transaction.TargetBuilding != savedTargetBuilding
                || transaction.TransferType == byte.MaxValue
                || transaction.CargoAmount != savedTransferSize
                || (transaction.TargetBuilding != 0
                    && transaction.CargoAmount == 0)
                || (transaction.TargetBuilding == 0
                    && transaction.CargoAmount != 0))
            {
                return false;
            }

            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return false;
            VehicleInfo info;
            try
            {
                info = PrefabCollection<VehicleInfo>.GetPrefab(
                    (uint)transaction.PrefabIndex);
            }
            catch
            {
                return false;
            }
            if (!CargoDronePrefab.IsDedicated(info))
                return false;

            Vector3 position = flight.HasLastSafePosition
                ? flight.LastSafePosition
                : flight.TakeoffPosition;
            Randomizer randomizer = new Randomizer(
                transaction.JourneyToken
                ^ ((uint)savedVehicleId << 16)
                ^ transaction.TargetBuilding);
            ushort createdVehicleId;
            if (!manager.CreateVehicle(
                    out createdVehicleId,
                    ref randomizer,
                    info,
                    position,
                    (TransferManager.TransferReason)
                        transaction.TransferType,
                    false,
                    false))
            {
                CityAirMobilityDiagnostics.AdvancedWarning(
                    "[CityAirMobility] Saved cargo drone could not be"
                    + " recreated because VehicleManager declined a new"
                    + " record savedVehicle=" + savedVehicleId + ".");
                return false;
            }

            PendingLoadedCargoState allocatedPending =
                PendingLoadedCargoStates[createdVehicleId];
            bool committed = false;
            try
            {
                ref Vehicle data =
                    ref manager.m_vehicles.m_buffer[createdVehicleId];
                bool wasSpawned =
                    (data.m_flags & Vehicle.Flags.Spawned) != 0;
                if (wasSpawned)
                    data.Unspawn(createdVehicleId);

                data.m_transferType = transaction.TransferType;
                data.m_transferSize = transaction.CargoAmount;
                info.m_vehicleAI.SetSource(
                    createdVehicleId,
                    ref data,
                    transaction.SourceBuilding);
                if (transaction.TargetBuilding != 0)
                {
                    info.m_vehicleAI.SetTarget(
                        createdVehicleId,
                        ref data,
                        transaction.TargetBuilding);
                }
                uint incidentalPath = data.m_path;
                AirborneFlightPrimitives.CommitPathReplacement(
                    ref data,
                    ref incidentalPath);
                data.m_flags |= Vehicle.Flags.TransferToTarget;
                if (transaction.TargetBuilding == 0)
                    data.m_flags |= Vehicle.Flags.GoingBack;

                Vehicle.Frame frame = data.GetLastFrameData();
                frame.m_position = position;
                frame.m_velocity = Vector3.zero;
                frame.m_swayPosition = Vector3.zero;
                frame.m_swayVelocity = Vector3.zero;
                frame.m_angleVelocity = 0f;
                Vector3 heading = flight.CargoTouchdownPosition - position;
                heading.y = 0f;
                if (heading.sqrMagnitude > 0.01f)
                    frame.m_rotation = Quaternion.LookRotation(heading);
                data.m_frame0 = frame;
                data.m_frame1 = frame;
                data.m_frame2 = frame;
                data.m_frame3 = frame;
                data.m_flags &= ~(Vehicle.Flags.WaitingPath
                                  | Vehicle.Flags.WaitingCargo
                                  | Vehicle.Flags.WaitingTarget
                                  | Vehicle.Flags.Stopped
                                  | Vehicle.Flags.Leaving
                                  | Vehicle.Flags.Arriving
                                  | Vehicle.Flags.Parking);
                data.Spawn(createdVehicleId);
                loadedVehicleId = createdVehicleId;
                RehydratedPersistentVehicles.Add(createdVehicleId);
                committed = true;
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[CityAirMobility] Saved cargo-drone recreation rolled"
                    + " back savedVehicle=" + savedVehicleId
                    + " createdVehicle=" + createdVehicleId + ": "
                    + exception.Message);
                return false;
            }
            finally
            {
                if (!committed)
                {
                    ReleaseUncommittedRehydratedCarrier(manager, createdVehicleId);
                    PendingLoadedCargoStates[createdVehicleId] =
                        allocatedPending;
                }
            }
        }

        public static void RollBackRehydratedVehicle(
            ushort vehicleId)
        {
            if (vehicleId == 0)
                return;
            RehydratedPersistentVehicles.Remove(vehicleId);
            PendingLoadedCargoState pending =
                PendingLoadedCargoStates[vehicleId];
            VehicleManager manager = VehicleManager.instance;
            if (manager != null)
                ReleaseUncommittedRehydratedCarrier(manager, vehicleId);
            PendingLoadedCargoStates[vehicleId] = pending;
        }

        public static void CommitPersistentRehydration()
        {
            RehydratedPersistentVehicles.Clear();
        }

        public static void RollBackPersistentRehydration()
        {
            if (RehydratedPersistentVehicles.Count == 0)
                return;

            ushort[] createdVehicles =
                RehydratedPersistentVehicles.ToArray();
            RehydratedPersistentVehicles.Clear();
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return;

            for (int index = 0; index < createdVehicles.Length; index++)
            {
                ushort vehicleId = createdVehicles[index];
                if (vehicleId == 0
                    || vehicleId >= manager.m_vehicles.m_buffer.Length)
                {
                    continue;
                }

                ref Vehicle data =
                    ref manager.m_vehicles.m_buffer[vehicleId];
                if ((data.m_flags & Vehicle.Flags.Created) == 0
                    || !CargoDronePrefab.IsDedicated(data.Info))
                {
                    continue;
                }

                try
                {
                    ReleaseUncommittedRehydratedCarrier(manager, vehicleId);
                }
                catch (Exception exception)
                {
                    Debug.LogError(
                        "[CityAirMobility] Rejected-payload rollback could"
                        + " not release recreated cargo carrier vehicle="
                        + vehicleId + ": " + exception.Message);
                }
            }
        }

        // Only load-time replacement carriers enter this rollback. Their load
        // is a copy of the still-owned saved manifest, not a fresh withdrawal.
        // Release native links/path/record with an empty payload so vanilla
        // cannot refund that copy into the source building.
        private static void ReleaseUncommittedRehydratedCarrier(
            VehicleManager manager,
            ushort vehicleId)
        {
            ref Vehicle data = ref manager.m_vehicles.m_buffer[vehicleId];
            data.m_transferSize = 0;
            manager.ReleaseVehicle(vehicleId);
        }

        public static bool ActivateRehydratedPersistentState(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!TryActivatePendingLoadedCargoState(vehicleId, ref data))
                return false;
            _persistentRestoredTransactionCount++;
            return true;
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

            PendingLoadedCargoState pending =
                PendingLoadedCargoStates[savedVehicleId];
            if (pending.Active
                && !PendingLoadedCargoStates[loadedVehicleId].Active)
            {
                PendingLoadedCargoStates[loadedVehicleId] = pending;
            }
            PendingLoadedCargoStates[savedVehicleId] =
                default(PendingLoadedCargoState);
            if (AdoptedJourneyTokens[loadedVehicleId] == 0u)
            {
                AdoptedJourneyTokens[loadedVehicleId] =
                    AdoptedJourneyTokens[savedVehicleId];
            }
            AdoptedJourneyTokens[savedVehicleId] = 0u;
            if (!HasPendingLaunchPosition[loadedVehicleId])
            {
                HasPendingLaunchPosition[loadedVehicleId] =
                    HasPendingLaunchPosition[savedVehicleId];
                PendingLaunchPositions[loadedVehicleId] =
                    PendingLaunchPositions[savedVehicleId];
            }
            HasPendingLaunchPosition[savedVehicleId] = false;
            PendingLaunchPositions[savedVehicleId] = Vector3.zero;
            if (BlockedTargetBuildings[loadedVehicleId] == 0)
            {
                BlockedTargetBuildings[loadedVehicleId] =
                    BlockedTargetBuildings[savedVehicleId];
                BlockedTargetStartFrames[loadedVehicleId] =
                    BlockedTargetStartFrames[savedVehicleId];
            }
            BlockedTargetBuildings[savedVehicleId] = 0;
            BlockedTargetStartFrames[savedVehicleId] = 0u;
        }

        public static void DiscardLoadedVehicleState(ushort vehicleId)
        {
            if (vehicleId == 0)
                return;
            PendingLoadedCargoStates[vehicleId] =
                default(PendingLoadedCargoState);
            AdoptedJourneyTokens[vehicleId] = 0u;
            HasPendingLaunchPosition[vehicleId] = false;
            PendingLaunchPositions[vehicleId] = Vector3.zero;
            BlockedTargetBuildings[vehicleId] = 0;
            BlockedTargetStartFrames[vehicleId] = 0u;
        }

        private static bool TryActivatePendingLoadedCargoState(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (vehicleId == 0)
                return false;
            PendingLoadedCargoState pending =
                PendingLoadedCargoStates[vehicleId];
            if (!pending.Active
                || (data.m_flags & Vehicle.Flags.Created) == 0
                || data.Info == null
                || !CargoDronePrefab.IsDedicated(data.Info)
                || (pending.Transaction.PrefabIndex != 0
                    && data.Info.m_prefabDataIndex
                       != pending.Transaction.PrefabIndex)
                || (pending.Transaction.Active
                    && (data.m_sourceBuilding != pending.Transaction.SourceBuilding
                        || data.m_targetBuilding != pending.Transaction.TargetBuilding
                        || data.m_transferType != pending.Transaction.TransferType
                        || data.m_transferSize != pending.Transaction.CargoAmount)))
            {
                return false;
            }

            Transactions[vehicleId] = pending.Transaction;
            AdoptedJourneyTokens[vehicleId] =
                pending.AdoptedJourneyToken;
            HasPendingLaunchPosition[vehicleId] =
                pending.HasPendingLaunch;
            PendingLaunchPositions[vehicleId] =
                pending.PendingLaunch;
            BlockedTargetBuildings[vehicleId] =
                pending.BlockedTarget;
            BlockedTargetStartFrames[vehicleId] =
                pending.BlockedStart;
            if (pending.HasPendingLaunch
                && !PendingGroundVehicles.Contains(vehicleId))
            {
                PendingGroundVehicles.Add(vehicleId);
            }
            if (pending.Transaction.Active
                && GetLandingBuilding(pending.Transaction) != 0
                && ReservedTargetVehicles[
                    GetLandingBuilding(pending.Transaction)] == 0)
            {
                ReservedTargetVehicles[
                    GetLandingBuilding(pending.Transaction)] = vehicleId;
            }
            PendingLoadedCargoStates[vehicleId] =
                default(PendingLoadedCargoState);
            return true;
        }

        private static void WritePersistentVector(
            BinaryWriter writer,
            Vector3 value)
        {
            writer.Write(value.x);
            writer.Write(value.y);
            writer.Write(value.z);
        }

        private static Vector3 ReadPersistentVector(BinaryReader reader)
        {
            return new Vector3(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle());
        }

        private static bool IsFinitePersistentVector(Vector3 value)
        {
            return IsFinitePersistentValue(value.x)
                   && IsFinitePersistentValue(value.y)
                   && IsFinitePersistentValue(value.z);
        }

        private static bool IsFinitePersistentValue(float value)
        {
            return !float.IsNaN(value)
                   && !float.IsInfinity(value);
        }

        public static void ScheduleFromActiveCargoFleet()
        {
            SimulationManager simulation = SimulationManager.instance;
            VehicleManager manager = VehicleManager.instance;
            CargoDronePrefab.RefreshLocalization();
            if (FlyingCarFlightRegistry.LevelActive)
                CargoDronePriorityService.Update();
            CargoDroneDispatchContext.EmitDiagnosticsIfDue();
            if (!FlyingCarFlightRegistry.LevelActive
                || simulation == null
                || manager == null)
            {
                return;
            }

            if (_activeFleetScan != null)
            {
                if (_activeFleetScanTicket == null)
                    QueueCargoFleetBatch(_activeFleetScan);
                return;
            }

            if ((simulation.m_currentFrameIndex & ScheduleIntervalMask) != 0u)
                return;

            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (vehicleLimit <= 1)
                return;

            CargoFleetScan scan = new CargoFleetScan(
                manager,
                vehicleLimit,
                simulation.m_currentFrameIndex);
            _activeFleetScan = scan;
            QueueCargoFleetBatch(scan);
        }

        private static void QueueCargoFleetBatch(CargoFleetScan scan)
        {
            string ticket;
            if (CityAirMobilityScanCoordinator.TryQueue(
                    "cargo-fleet",
                    delegate
                    {
                        return scan.Step();
                    },
                    delegate
                    {
                        CompleteCargoFleetBatch(scan);
                    },
                    delegate(Exception exception)
                    {
                        FailCargoFleetScan(scan, exception);
                    },
                    out ticket))
            {
                _activeFleetScanTicket = ticket;
                return;
            }

            RunCargoFleetScanLocally(scan, null);
        }

        private static void CompleteCargoFleetBatch(
            CargoFleetScan scan)
        {
            if (!ReferenceEquals(_activeFleetScan, scan))
                return;

            _activeFleetScanTicket = null;
            _activeFleetScan = null;
        }

        private static void FailCargoFleetScan(
            CargoFleetScan scan,
            Exception exception)
        {
            if (!ReferenceEquals(_activeFleetScan, scan))
                return;

            RunCargoFleetScanLocally(scan, exception);
        }

        private static void RunCargoFleetScanLocally(
            CargoFleetScan scan,
            Exception managerException)
        {
            if (managerException != null)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Cargo-fleet manager request failed;"
                    + " resuming the same scan through the local scheduler."
                    + " exception="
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
                    "[CityAirMobility] Cargo-fleet local fallback failed: "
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

        private sealed class CargoFleetScan
        {
            private const int CountBatchSize = 256;
            private const int AdoptionBatchSize = 64;
            private const int CountPhase = 0;
            private const int ContinuationPhase = 1;
            private const int FreshPhase = 2;
            private const int CompletePhase = 3;

            private readonly VehicleManager _manager;
            private readonly int _vehicleLimit;
            private readonly uint _scheduledFrame;

            private int _phase;
            private int _vehicleIndex = 1;
            private int _phaseStart;
            private int _active;
            private int _available;
            private int _adopted;
            private int _candidates;
            private int _continuationAdopted;
            private int _continuationCandidates;
            private bool _summaryEmitted;

            public CargoFleetScan(
                VehicleManager manager,
                int vehicleLimit,
                uint scheduledFrame)
            {
                _manager = manager;
                _vehicleLimit = vehicleLimit;
                _scheduledFrame = scheduledFrame;
            }

            public bool Step()
            {
                if (!FlyingCarFlightRegistry.LevelActive)
                    return true;

                if (_phase == CountPhase)
                    return StepCount();
                if (_phase == ContinuationPhase)
                    return StepContinuation();
                if (_phase == FreshPhase)
                    return StepFresh();

                EmitSummary();
                return true;
            }

            private bool StepCount()
            {
                int remaining = CountBatchSize;
                while (_vehicleIndex < _vehicleLimit && remaining-- > 0)
                {
                    ushort vehicleId = (ushort)_vehicleIndex;
                    ref Vehicle data =
                        ref _manager.m_vehicles.m_buffer[vehicleId];
                    if (!CityAirMobilitySettings.AllowCargoDrones
                        && (data.m_flags & Vehicle.Flags.Created) != 0
                        && CargoDronePrefab.IsDedicated(data.Info)
                        && !FlyingCarFlightRegistry
                            .IsLoadBindingPending(vehicleId))
                    {
                        FlyingCarFlight activeFlight;
                        if (!FlyingCarFlightRegistry.TryGet(
                                vehicleId,
                                ref data,
                                out activeFlight))
                        {
                            _manager.ReleaseVehicle(vehicleId);
                            _vehicleIndex++;
                            continue;
                        }
                    }
                    if (Transactions[vehicleId].Active)
                    {
                        CargoDroneTransaction ignored;
                        if (TryGet(vehicleId, ref data, out ignored))
                            _active++;
                    }
                    _vehicleIndex++;
                }

                if (_vehicleIndex < _vehicleLimit)
                    return false;

                _available =
                    CityAirMobilitySettings.MaximumCargoDrones - _active;
                if (!CityAirMobilitySettings.AllowCargoDrones
                    || _available <= 0)
                {
                    _phase = CompletePhase;
                    EmitSummary();
                    return true;
                }

                _phase = ContinuationPhase;
                _phaseStart = Mathf.Clamp(
                    _continuationScanCursor,
                    1,
                    _vehicleLimit - 1);
                _vehicleIndex = _phaseStart;
                return false;
            }

            private bool StepContinuation()
            {
                int observationsRemaining = CountBatchSize;
                int candidatesRemaining = AdoptionBatchSize;
                int adoptionsRemaining = MaximumAdoptionsPerStep;
                while (observationsRemaining-- > 0
                       && candidatesRemaining > 0
                       && adoptionsRemaining > 0)
                {
                    ushort vehicleId = (ushort)_vehicleIndex;
                    ref Vehicle data =
                        ref _manager.m_vehicles.m_buffer[vehicleId];
                    if (HasPendingLaunchPosition[vehicleId]
                        && IsCandidate(ref data))
                    {
                        candidatesRemaining--;
                        _candidates++;
                        _continuationCandidates++;
                        if (TryAdopt(vehicleId, ref data))
                        {
                            _adopted++;
                            _continuationAdopted++;
                            _available--;
                            adoptionsRemaining--;
                        }
                    }

                    AdvanceVehicleIndex();
                    if (_vehicleIndex == _phaseStart || _available <= 0)
                    {
                        _continuationScanCursor = _vehicleIndex;
                        BeginFreshPhase();
                        break;
                    }
                }
                return false;
            }

            private void BeginFreshPhase()
            {
                _phase = FreshPhase;
                _phaseStart = Mathf.Clamp(
                    _scanCursor,
                    1,
                    _vehicleLimit - 1);
                _vehicleIndex = _phaseStart;
            }

            private bool StepFresh()
            {
                if (_available <= 0)
                {
                    _scanCursor = _vehicleIndex;
                    _phase = CompletePhase;
                    EmitSummary();
                    return true;
                }

                int observationsRemaining = CountBatchSize;
                int candidatesRemaining = AdoptionBatchSize;
                int adoptionsRemaining = MaximumAdoptionsPerStep;
                while (observationsRemaining-- > 0
                       && candidatesRemaining > 0
                       && adoptionsRemaining > 0)
                {
                    ushort vehicleId = (ushort)_vehicleIndex;
                    ref Vehicle data =
                        ref _manager.m_vehicles.m_buffer[vehicleId];
                    if (!HasPendingLaunchPosition[vehicleId]
                        && IsCandidate(ref data))
                    {
                        candidatesRemaining--;
                        _candidates++;
                        if (TryAdopt(vehicleId, ref data))
                        {
                            _adopted++;
                            _available--;
                            adoptionsRemaining--;
                        }
                    }

                    AdvanceVehicleIndex();
                    if (_vehicleIndex == _phaseStart || _available <= 0)
                    {
                        _scanCursor = _vehicleIndex;
                        _phase = CompletePhase;
                        EmitSummary();
                        return true;
                    }
                }
                return false;
            }

            private void AdvanceVehicleIndex()
            {
                _vehicleIndex++;
                if (_vehicleIndex >= _vehicleLimit)
                    _vehicleIndex = 1;
            }

            private void EmitSummary()
            {
                if (_summaryEmitted)
                    return;

                _summaryEmitted = true;
                if (!_schedulerConfirmed
                    || _adopted > 0
                    || (_scheduledFrame & SummaryIntervalMask) == 0u)
                {
                    _schedulerConfirmed = true;
                    CityAirMobilityDiagnostics.Advanced(
                        "[CityAirMobility] Cargo-drone scheduler adopted="
                        + _adopted
                        + " continuationAdopted="
                        + _continuationAdopted
                        + " candidates=" + _candidates
                        + " continuationCandidates="
                        + _continuationCandidates
                        + " active=" + (_active + _adopted)
                        + " cap="
                        + CityAirMobilitySettings.MaximumCargoDrones
                        + " scannedVehicleIds=" + (_vehicleLimit - 1)
                        + " nativeLoadLimit="
                        + CargoDronePrefab.MaximumAcceptedNativeLoad
                        + " prefabCargoCapacity="
                        + CargoDronePrefab.CargoCapacity
                        + " maximumAdoptionsPerStep="
                        + MaximumAdoptionsPerStep
                        + " dispatchMode="
                        + (CargoDronePriorityService.RecoveryMode
                            ? "shortage-first"
                            : "normal")
                        + " adoptRejectMissingAi="
                        + _adoptRejectMissingAi
                        + " adoptRejectTarget=" + _adoptRejectTarget
                        + " adoptRejectEndpoint=" + _adoptRejectEndpoint
                        + " adoptRejectLanding=" + _adoptRejectLanding
                        + " adoptRejectLaunch=" + _adoptRejectLaunch
                        + " adoptRejectDistance=" + _adoptRejectDistance
                        + " adoptRejectLaunchColumn="
                        + _adoptRejectLaunchColumn
                        + " adoptRejectFlightRuntime="
                        + _adoptRejectFlightRuntime
                        + " adoptRejectDuplicate=" + _adoptRejectDuplicate
                        + " adoptRejectBeginFlight="
                        + _adoptRejectBeginFlight
                        + " lifecycleContainment=per-vehicle"
                        + " airborneRouteOwner=native-HelicopterAI"
                        + " scanOwner=Scratchy's Scan Manager.");
                    ResetAdoptionDiagnostics();
                }
            }
        }

        public static bool IsActive(ushort vehicleId, ref Vehicle data)
        {
            CargoDroneTransaction transaction;
            return TryGet(vehicleId, ref data, out transaction);
        }

        public static bool TryStartBeforeRoadMovement(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!FlyingCarFlightRegistry.LevelActive
                || !CityAirMobilitySettings.AllowCargoDrones
                || !IsReadyForFlight(ref data))
                return false;
            return TryAdopt(vehicleId, ref data);
        }

        public static bool MustWaitForFlight(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!FlyingCarFlightRegistry.LevelActive
                || vehicleId == 0
                || !CargoDronePrefab.IsDedicated(data.Info)
                || IsActive(vehicleId, ref data))
            {
                return false;
            }

            if ((data.m_flags & Vehicle.Flags.Created) == 0
                || data.m_sourceBuilding == 0
                || data.m_transferSize
                   > CargoDronePrefab.MaximumAcceptedNativeLoad
                || data.m_leadingVehicle != 0
                || data.m_trailingVehicle != 0)
            {
                return false;
            }

            return (data.m_targetBuilding != 0
                    && data.m_transferSize >= 1)
                   || (HasPendingLaunchPosition[vehicleId]
                       && (data.m_flags & Vehicle.Flags.WaitingTarget) != 0);
        }

        public static bool RunManagedSimulation(
            CargoTruckAI cargoAi,
            ushort vehicleId,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            if (!CargoDronePrefab.IsDedicated(data.Info))
                return false;

            FlyingCarFlight flight;
            if (!FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight)
                || !flight.IsCargoDrone)
            {
                return false;
            }

            // The exact native cargo owner stays spawned for rendering,
            // selection and persistence. Vanilla CarAI excludes transition
            // vehicles from road-collision checks, which keeps this airborne
            // record from stopping traffic without unlinking it from the
            // vehicle grid. Touchdown clears the flag before native arrival.
            data.m_flags |= Vehicle.Flags.Transition;
            if (!_roadSeparationConfirmed)
            {
                _roadSeparationConfirmed = true;
                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Cargo-drone native road-collision"
                    + " separation confirmed vehicle=" + vehicleId
                    + " owner=Vehicle.Flags.Transition"
                    + " rollback=touchdown.");
            }

            if (flight.Phase == FlyingCarPhase.AwaitingGroundPath)
            {
                FlyingCarFlightRegistry
                    .BeginAuthoritativeRoadLandingAfterNativeArrival(
                        vehicleId,
                        ref data);
                return true;
            }
            if (flight.Phase != FlyingCarPhase.Flying)
                return false;
            if (_flightAdapter == null)
            {
                AirborneFlightPrimitives.StabilizeGroundedFrame(
                    ref data);
                return true;
            }

            if (!flight.TakeoffReleased)
            {
                if ((data.m_flags & Vehicle.Flags.TakingOff) != 0)
                {
                    Vector3 currentPosition = data.GetLastFramePosition();
                    if (!flight.HasStableAltitude
                        || flight.StableAltitude
                           <= currentPosition.y + 0.01f)
                    {
                        float takeoffAltitude =
                            _flightAdapter.GetEquivalentFlightHeight(
                                vehicleId,
                                currentPosition,
                                flight.CargoTouchdownPosition);
                        if (float.IsNaN(takeoffAltitude)
                            || float.IsInfinity(takeoffAltitude)
                            || !FlyingCarFlightRegistry
                                .SetCargoTakeoffAltitude(
                                    vehicleId,
                                    ref data,
                                    takeoffAltitude))
                        {
                            AirborneFlightPrimitives
                                .HoldAtCurrentAirbornePose(ref data);
                            return true;
                        }
                    }

                    if (!FlyingCarFlightRegistry
                        .RunAuthoritativeCargoTakeoffStep(
                            vehicleId,
                            ref data))
                    {
                        AirborneFlightPrimitives
                            .HoldAtCurrentAirbornePose(ref data);
                    }
                    return true;
                }

                // Normalize any restored pre-release record whose native
                // transition flag had already cleared. This changes only the
                // one-way ownership latch and never rewrites its live frame.
                FlyingCarFlightRegistry.EnforceTakeoffColumnAfterSimulation(
                    vehicleId,
                    ref data);
                FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight);
            }

            // HelicopterAI owns the curved airborne route to the validated
            // road margin. Its Landing flag is the agreed handoff to CAM's
            // fixed-column terminal transition; it is not a delivery callback.
            if ((data.m_flags & Vehicle.Flags.Landing) != 0)
            {
                if (!LandingTrafficController.MayAdvance(
                        vehicleId,
                        ref data,
                        flight.CargoTouchdownPosition))
                    return true;

                if (FlyingCarFlightRegistry.RunAuthoritativeLandingStep(
                        vehicleId,
                        ref data))
                {
                    AirborneFlightPrimitives
                        .StabilizeGroundedFrame(ref data);
                    if (FlyingCarFlightRegistry
                        .ShouldAbortCargoAfterTouchdown(
                            vehicleId,
                            ref data))
                    {
                        ReleaseMisbehavingCargoAfterTouchdown(
                            vehicleId,
                            ref data);
                    }
                    else
                    {
                        CompleteDelivery(
                            cargoAi,
                            vehicleId,
                            ref data);
                    }
                }
                return true;
            }

            if (ObserveCargoMotionAndBeginRecovery(
                    vehicleId,
                    ref data,
                    flight))
            {
                return true;
            }
            FlyingCarFlightRegistry.TryGet(
                vehicleId,
                ref data,
                out flight);

            _flightAdapter.m_info = CityAirMobilitySettings.AllowCargoDrones
                ? AirborneFlightPrimitives.GetFlightProfile(data.Info, data.m_flags)
                : UniversalFlyingCarController.GetCancellationFlightProfile(
                    data.Info, data.m_flags);
            _flightAdapter.RunFlightStep(
                vehicleId,
                ref data,
                physicsLodRefPos);
            FlyingCarFlightRegistry.RecordSafePosition(
                vehicleId,
                ref data,
                data.GetLastFramePosition());
            return true;
        }

        public static bool UpdateManagedFrame(
            ushort vehicleId,
            ref Vehicle data,
            ref Vehicle.Frame frameData)
        {
            if (_flightAdapter == null
                || !CargoDronePrefab.IsDedicated(data.Info))
            {
                return false;
            }

            FlyingCarFlight flight;
            if (!FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight)
                || !flight.IsCargoDrone)
            {
                return false;
            }

            if ((data.m_flags & Vehicle.Flags.Landing) != 0)
            {
                UniversalFlyingCarController.ApplyVisualBank(ref frameData);
                frameData.m_swayPosition = Vector3.zero;
                frameData.m_swayVelocity = Vector3.zero;
                return true;
            }

            if (!flight.TakeoffReleased
                && (data.m_flags & Vehicle.Flags.TakingOff) != 0)
            {
                FlyingCarFlightRegistry.ApplyVanillaTransitionGeometry(
                    vehicleId,
                    ref data,
                    ref frameData);
                frameData.m_rotation = UniversalFlyingCarController
                    .LevelFlightRotation(frameData.m_rotation);
                frameData.m_angleVelocity = 0f;
                frameData.m_steerAngle = 0f;
                frameData.m_swayPosition = Vector3.zero;
                frameData.m_swayVelocity = Vector3.zero;
                return true;
            }

            _flightAdapter.m_info = CityAirMobilitySettings.AllowCargoDrones
                ? AirborneFlightPrimitives.GetFlightProfile(data.Info, data.m_flags)
                : UniversalFlyingCarController.GetCancellationFlightProfile(
                    data.Info, data.m_flags);
            _flightAdapter.UpdateFlightFrame(
                vehicleId,
                ref data,
                ref frameData);
            return true;
        }

        private static bool ObserveCargoMotionAndBeginRecovery(
            ushort vehicleId,
            ref Vehicle data,
            FlyingCarFlight flight)
        {
            if (vehicleId == 0
                || !flight.IsCargoDrone
                || flight.Phase != FlyingCarPhase.Flying
                || flight.CargoNativeArrivalConfirmed
                || flight.CargoAbortAfterTouchdown)
            {
                ClearCargoMotionProgress(vehicleId);
                return false;
            }

            SimulationManager simulation = SimulationManager.instance;
            uint currentFrame = simulation == null
                ? 0u
                : simulation.m_currentFrameIndex;
            Vector3 position = data.GetLastFramePosition();
            CargoMotionProgress progress = EnsureCargoMotionProgress(
                vehicleId,
                flight,
                position,
                currentFrame);

            if (!flight.TakeoffReleased
                || (data.m_flags & Vehicle.Flags.TakingOff) != 0)
            {
                progress.BestHorizontalDistance = HorizontalDistance(
                    position,
                    flight.CargoTouchdownPosition);
                progress.InitialHorizontalDistance =
                    progress.BestHorizontalDistance;
                progress.LastProgressFrame = currentFrame;
                progress.ObservationCount++;
                MotionProgress[vehicleId] = progress;
                return false;
            }

            float distance = HorizontalDistance(
                position,
                flight.CargoTouchdownPosition);
            if (progress.BestHorizontalDistance - distance
                >= CargoProgressDistance)
            {
                progress.BestHorizontalDistance = distance;
                progress.LastProgressFrame = currentFrame;
                progress.SearchFailureLogged = false;
            }
            progress.ObservationCount++;
            if (unchecked(currentFrame - progress.LastProgressFrame)
                < MaximumCargoNoProgressFrames)
            {
                MotionProgress[vehicleId] = progress;
                return false;
            }

            if (unchecked(currentFrame - progress.NextLandingSearchFrame)
                >= 0x80000000u)
            {
                MotionProgress[vehicleId] = progress;
                AirborneFlightPrimitives.HoldAtCurrentAirbornePose(
                    ref data);
                return true;
            }

            Vector3 recoveryLanding;
            if (!PrimaryControlRoadLandingResolver.TryResolveCargoAbort(
                    vehicleId,
                    ref data,
                    out recoveryLanding)
                || !FlyingCarFlightRegistry.ForceCargoAbortLanding(
                    vehicleId,
                    ref data,
                    recoveryLanding))
            {
                progress.NextLandingSearchFrame = unchecked(
                    currentFrame + RecoveryLandingSearchRetryFrames);
                if (!progress.SearchFailureLogged)
                {
                    progress.SearchFailureLogged = true;
                    Debug.LogWarning(
                        "[CityAirMobility] Misbehaving cargo drone="
                        + vehicleId
                        + " is held at its last accepted pose while CAM"
                        + " waits for a clear compatible recovery road"
                        + " margin; reason=NoHorizontalProgress"
                        + " position=" + position + ".");
                }
                MotionProgress[vehicleId] = progress;
                AirborneFlightPrimitives.HoldAtCurrentAirbornePose(
                    ref data);
                return true;
            }

            uint stalledFrames = unchecked(
                currentFrame - progress.LastProgressFrame);
            Debug.LogWarning(
                "[CityAirMobility] Misbehaving cargo drone diverted to"
                + " controlled landing and native release vehicle="
                + vehicleId
                + " identityCitizenUnits=" + flight.CitizenUnits
                + " identityPrefab=" + flight.PrefabIndex
                + " reason=NoHorizontalProgress"
                + " observations=" + progress.ObservationCount
                + " stalledSimulationFrames=" + stalledFrames
                + " initialHorizontalDistance="
                + progress.InitialHorizontalDistance.ToString("0.0")
                + " bestHorizontalDistance="
                + progress.BestHorizontalDistance.ToString("0.0")
                + " currentHorizontalDistance="
                + distance.ToString("0.0")
                + " currentPosition=" + position
                + " recoveryLanding=" + recoveryLanding + ".");
            ClearCargoMotionProgress(vehicleId);
            // The recovery transaction now owns movement. Do not let the
            // caller execute another native cruise step after this handoff.
            AirborneFlightPrimitives.HoldAtCurrentAirbornePose(ref data);
            return true;
        }

        private static CargoMotionProgress EnsureCargoMotionProgress(
            ushort vehicleId,
            FlyingCarFlight flight,
            Vector3 position,
            uint currentFrame)
        {
            CargoMotionProgress progress = MotionProgress[vehicleId];
            float targetDeltaX = progress.Target.x
                                 - flight.CargoTouchdownPosition.x;
            float targetDeltaZ = progress.Target.z
                                 - flight.CargoTouchdownPosition.z;
            bool sameIdentity = progress.Active
                                && progress.CitizenUnits
                                   == flight.CitizenUnits
                                && progress.PrefabIndex
                                   == flight.PrefabIndex
                                && targetDeltaX * targetDeltaX
                                   + targetDeltaZ * targetDeltaZ < 1f;
            if (sameIdentity)
                return progress;

            float distance = HorizontalDistance(
                position,
                flight.CargoTouchdownPosition);
            return new CargoMotionProgress
            {
                Active = true,
                CitizenUnits = flight.CitizenUnits,
                PrefabIndex = flight.PrefabIndex,
                Target = flight.CargoTouchdownPosition,
                InitialHorizontalDistance = distance,
                BestHorizontalDistance = distance,
                LastProgressFrame = currentFrame,
                ObservationCount = 0u,
                NextLandingSearchFrame = currentFrame,
                SearchFailureLogged = false
            };
        }

        private static float HorizontalDistance(
            Vector3 first,
            Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return Mathf.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
        }

        private static void ClearCargoMotionProgress(ushort vehicleId)
        {
            if (vehicleId != 0)
                MotionProgress[vehicleId] = default(CargoMotionProgress);
        }

        public static bool TryResolveFlightAltitude(
            ushort vehicleId,
            Vector3 startPosition,
            Vector3 destination,
            out float altitudeOffset)
        {
            altitudeOffset = 0f;
            if (_flightAdapter == null)
                return false;
            // Horizontal routing and altitude planning belong to the native
            // HelicopterAI. CAM supplies no cargo-specific layer or straight-
            // chord corridor restriction; it owns only the validated launch
            // and touchdown transitions around that native flight.
            return true;
        }

        public static bool BeginFlight(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 launchPosition,
            Vector3 finalTouchdown,
            float altitudeOffset)
        {
            if (!CityAirMobilitySettings.AllowCargoDrones
                || _flightAdapter == null
                || !FlyingCarFlightRegistry.TryBegin(
                    vehicleId,
                    ref data,
                    finalTouchdown,
                    true,
                    altitudeOffset,
                    finalTouchdown))
            {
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
            bool wasSpawned =
                (originalFlags & Vehicle.Flags.Spawned) != 0;
            try
            {
                if (wasSpawned)
                    data.Unspawn(vehicleId);
                RelocateToLaunch(ref data, launchPosition);
                FlyingCarFlightRegistry.SetTakeoffAnchor(
                    vehicleId,
                    ref data,
                    launchPosition);
                data.Spawn(vehicleId);

                _flightAdapter.m_info =
                    AirborneFlightPrimitives.GetTakeoffProfile(
                        data.Info);
                if (!_flightAdapter.BeginFlight(
                        vehicleId,
                        ref data,
                        launchPosition,
                        finalTouchdown))
                {
                    throw new InvalidOperationException(
                        "Native HelicopterAI declined cargo-drone flight.");
                }

                data.m_flags &= ~(Vehicle.Flags.WaitingPath
                                  | Vehicle.Flags.WaitingCargo
                                  | Vehicle.Flags.Stopped
                                  | Vehicle.Flags.Leaving
                                  | Vehicle.Flags.Arriving
                                  | Vehicle.Flags.Parking);
                data.m_flags |= Vehicle.Flags.TakingOff
                                | Vehicle.Flags.Transition;
                FlyingCarFlightRegistry
                    .ReassertTakeoffAnchorAfterInitialization(
                        vehicleId,
                        ref data);
                float takeoffAltitude =
                    _flightAdapter.GetEquivalentFlightHeight(
                        vehicleId,
                        launchPosition,
                        finalTouchdown);
                if (float.IsNaN(takeoffAltitude)
                    || float.IsInfinity(takeoffAltitude)
                    || !FlyingCarFlightRegistry
                        .SetCargoTakeoffAltitude(
                            vehicleId,
                            ref data,
                            takeoffAltitude))
                {
                    throw new InvalidOperationException(
                        "Native HelicopterAI did not provide a finite"
                        + " cargo route altitude.");
                }
                AirborneFlightPrimitives
                    .CommitPathReplacement(
                        ref data,
                        ref originalPath);
                return true;
            }
            catch (Exception exception)
            {
                FlyingCarFlightRegistry.Clear(vehicleId);
                UniversalFlyingCarController.RestoreFailedAdoption(
                    vehicleId, ref data, originalFlags,
                    target0, target1, target2, target3, originalPath,
                    frame0, frame1, frame2, frame3, originalSegment);
                Debug.LogError(
                    "[CityAirMobility] Cargo controller rolled back"
                    + " vehicle=" + vehicleId + ": "
                    + exception.Message);
                return false;
            }
        }

        private static void RelocateToLaunch(
            ref Vehicle data,
            Vector3 launchPosition)
        {
            Vehicle.Frame frame = data.GetLastFrameData();
            frame.m_position = launchPosition;
            frame.m_velocity = Vector3.zero;
            frame.m_swayPosition = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_angleVelocity = 0f;
            data.m_frame0 = frame;
            data.m_frame1 = frame;
            data.m_frame2 = frame;
            data.m_frame3 = frame;
        }

        internal static bool TryMoveLandingToRoadMargin(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!FlyingCarFlightRegistry.ShouldSearchLandingAlternative(
                    vehicleId,
                    ref data))
            {
                return false;
            }
            FlyingCarFlightRegistry.RecordLandingAlternativeSearch(
                vehicleId,
                ref data);

            ushort targetBuilding = data.m_targetBuilding;
            BuildingManager buildings = BuildingManager.instance;
            int limit = buildings == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    buildings.m_buildings.m_size,
                    buildings.m_buildings.m_buffer.Length);
            if (targetBuilding == 0 || targetBuilding >= limit)
                return false;

            ref Building building =
                ref buildings.m_buildings.m_buffer[targetBuilding];
            BuildingAI buildingAi = building.Info == null
                ? null
                : building.Info.m_buildingAI;
            if (buildingAi == null)
                return false;

            Randomizer randomizer =
                CargoDroneDispatchContext.CreateEndpointRandomizer(
                    data.m_sourceBuilding,
                    targetBuilding,
                    data.m_transferType,
                    true);
            Vector3 access;
            Vector3 ignoredFacingPoint;
            buildingAi.CalculateUnspawnPosition(
                targetBuilding,
                ref building,
                ref randomizer,
                data.Info,
                out access,
                out ignoredFacingPoint);
            Vector3 margin;
            if (!CargoDroneDispatchContext
                    .TryResolveClearRoadMarginTargetPosition(
                        access,
                        targetBuilding,
                        vehicleId,
                        ref data,
                        out margin))
            {
                return false;
            }
            FlyingCarFlight previousFlight;
            FlyingCarFlightRegistry.TryGet(vehicleId, ref data, out previousFlight);
            bool moved = FlyingCarFlightRegistry.TryApplyCargoTrafficMargin(
                vehicleId,
                ref data,
                margin);
            if (moved)
            {
                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Cargo vehicle=" + vehicleId
                    + " moved its occupied touchdown to another clear"
                    + " road margin at the unchanged destination building="
                    + targetBuilding + " from=" + previousFlight.CargoTouchdownPosition
                    + " to=" + margin
                    + " controlDisabled=" + !CityAirMobilitySettings.AllowCargoDrones + ".");
            }
            return moved;
        }

        public static int CountDedicatedVehicles()
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return 0;

            SimulationManager simulation = SimulationManager.instance;
            uint currentFrame = simulation == null
                ? uint.MaxValue
                : simulation.m_currentFrameIndex;
            if (_dedicatedFleetCount >= 0
                && _dedicatedFleetCountFrame == currentFrame)
            {
                return _dedicatedFleetCount;
            }

            int limit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            int count = 0;
            for (int vehicleIndex = 1;
                 vehicleIndex < limit;
                 vehicleIndex++)
            {
                ref Vehicle data =
                    ref manager.m_vehicles.m_buffer[vehicleIndex];
                if ((data.m_flags & Vehicle.Flags.Created) != 0
                    && CargoDronePrefab.IsDedicated(data.Info))
                {
                    count++;
                }
            }
            _dedicatedFleetCountFrame = currentFrame;
            _dedicatedFleetCount = count;
            return count;
        }

        public static void RecordDedicatedCreationSelection()
        {
            SimulationManager simulation = SimulationManager.instance;
            uint currentFrame = simulation == null
                ? uint.MaxValue
                : simulation.m_currentFrameIndex;
            if (_dedicatedFleetCount < 0
                || _dedicatedFleetCountFrame != currentFrame)
            {
                return;
            }

            if (_dedicatedFleetCount < int.MaxValue)
                _dedicatedFleetCount++;
        }

        public static int GetCurrentFlightDeliveryCount(ref Vehicle data)
        {
            return (data.m_flags & Vehicle.Flags.Created) != 0
                   && CargoDronePrefab.IsDedicated(data.Info)
                   && data.m_targetBuilding != 0
                   && data.m_transferSize > 0
                ? 1
                : 0;
        }

        public static void CompleteDelivery(
            CargoTruckAI cargoAi,
            ushort vehicleId,
            ref Vehicle data)
        {
            CompleteDeliveryCore(
                cargoAi,
                vehicleId,
                ref data,
                true);
        }

        private static void ReleaseMisbehavingCargoAfterTouchdown(
            ushort vehicleId,
            ref Vehicle data)
        {
            ushort payload = data.m_transferSize;
            byte transferType = data.m_transferType;
            ushort sourceBuilding = data.m_sourceBuilding;
            ushort targetBuilding = data.m_targetBuilding;
            Vector3 touchdown = data.GetLastFramePosition();
            CargoDroneTransaction transaction;
            if (TryGet(vehicleId, ref data, out transaction))
            {
                ReleaseTargetReservation(
                    vehicleId,
                    GetLandingBuilding(transaction));
            }

            FlyingCarFlightRegistry.Clear(vehicleId);
            ClearCargoMotionProgress(vehicleId);
            data.m_flags &= ~(Vehicle.Flags.TakingOff
                              | Vehicle.Flags.Flying
                              | Vehicle.Flags.Landing
                              | Vehicle.Flags.Transition);
            ClearTransaction(vehicleId);
            AdoptedJourneyTokens[vehicleId] = 0u;
            ClearBlockedTarget(vehicleId);
            ClearPendingLaunchPosition(vehicleId);
            FlyingCarVisuals.ReleaseCargoDrone(vehicleId);

            VehicleManager manager = VehicleManager.instance;
            if (manager != null)
                manager.ReleaseVehicle(vehicleId);
            Debug.LogWarning(
                "[CityAirMobility] Misbehaving cargo drone completed its"
                + " controlled recovery touchdown and was released through"
                + " the native vehicle manager vehicle=" + vehicleId
                + " source=" + sourceBuilding
                + " target=" + targetBuilding
                + " transferType=" + transferType
                + " payload=" + payload
                + " touchdown=" + touchdown
                + "; no cargo arrival was fabricated at the diversion."
            );
        }

        private static void CompleteDeliveryCore(
            CargoTruckAI cargoAi,
            ushort vehicleId,
            ref Vehicle data,
            bool attemptContinuationImmediately)
        {
            CargoDroneTransaction transaction;
            if (!TryGet(vehicleId, ref data, out transaction))
            {
                return;
            }

            if (transaction.DeliveryStarted)
                return;

            data.m_flags &= ~(Vehicle.Flags.TakingOff
                              | Vehicle.Flags.Flying
                              | Vehicle.Flags.Landing
                              | Vehicle.Flags.Transition);

            try
            {
                ushort targetBefore = data.m_targetBuilding;
                ushort cargoBefore = data.m_transferSize;
                Vector3 touchdownPosition = data.GetLastFramePosition();
                transaction.DeliveryStarted = true;
                Transactions[vehicleId] = transaction;
                ClearCargoMotionProgress(vehicleId);
                // The authoritative descent is complete. End CAM flight
                // ownership before entering native cargo arrival so a
                // legitimate native release is observed as grounded vanilla
                // lifecycle, never as an airborne fleet failure.
                FlyingCarFlightRegistry.Clear(vehicleId);
                bool nativeRequestsUnspawn = cargoAi.ArriveAtDestination(
                    vehicleId,
                    ref data);
                ReleaseTargetReservation(
                    vehicleId,
                    GetLandingBuilding(transaction));
                bool stillCreated =
                    (data.m_flags & Vehicle.Flags.Created) != 0;
                ushort targetAfter = data.m_targetBuilding;
                ushort cargoAfter = data.m_transferSize;
                ClearTransaction(vehicleId);
                ClearPendingLaunchPosition(vehicleId);
                FlyingCarVisuals.ReleaseCargoDrone(vehicleId);
                bool continuingFlight =
                    stillCreated
                    && CityAirMobilitySettings.AllowCargoDrones
                    && IsReadyForFlight(ref data);
                if (stillCreated)
                {
                    if ((data.m_flags & Vehicle.Flags.Spawned) != 0)
                        data.Unspawn(vehicleId);
                    if (!continuingFlight)
                    {
                        VehicleManager manager = VehicleManager.instance;
                        if (manager != null)
                        {
                            manager.ReleaseVehicle(vehicleId);
                            stillCreated = false;
                        }
                    }
                    else
                    {
                        SetPendingLaunchPosition(
                            vehicleId,
                            touchdownPosition);
                        if (attemptContinuationImmediately)
                            TryAdopt(vehicleId, ref data);
                    }
                }
                CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Cargo drone vehicle=" + vehicleId
                          + " handed payload=" + transaction.CargoAmount
                          + " type=" + transaction.TransferType
                          + " to native CargoTruckAI.ArriveAtDestination"
                          + " nativeRequestsUnspawn="
                          + nativeRequestsUnspawn
                          + " targetBefore=" + targetBefore
                          + " targetAfter=" + targetAfter
                          + " cargoBefore=" + cargoBefore
                          + " cargoAfter=" + cargoAfter
                          + " vehicleRetained=" + stillCreated
                          + " continuingFlight=" + continuingFlight
                          + " retiredBecauseChainComplete="
                          + (!continuingFlight
                             && CityAirMobilitySettings.AllowCargoDrones)
                          + " retiredBecauseControlDisabled="
                          + (!CityAirMobilitySettings.AllowCargoDrones)
                          + ".");
            }
            catch (Exception exception)
            {
                FlyingCarFlightRegistry.Clear(vehicleId);
                data.m_flags &= ~(Vehicle.Flags.TakingOff
                                  | Vehicle.Flags.Flying
                                  | Vehicle.Flags.Landing
                                  | Vehicle.Flags.Transition);
                if ((data.m_flags & Vehicle.Flags.Spawned) != 0)
                    data.Unspawn(vehicleId);
                ClearTransaction(vehicleId);
                ClearPendingLaunchPosition(vehicleId);
                FlyingCarVisuals.ReleaseCargoDrone(vehicleId);
                Debug.LogError("[CityAirMobility] Native cargo delivery failed for vehicle="
                               + vehicleId
                               + "; CAM cleared only its flight state and left"
                               + " the unspawned native cargo lifecycle in charge: "
                               + exception.Message);
            }
        }

        public static void ReleaseVehicle(ushort vehicleId)
        {
            if (vehicleId == 0)
                return;
            FlyingCarFlightRegistry.ClearReleasedCargoFlight(vehicleId);
            ClearCargoMotionProgress(vehicleId);
            PendingLoadedCargoStates[vehicleId] =
                default(PendingLoadedCargoState);
            VehicleManager manager = VehicleManager.instance;
            if (manager != null
                && vehicleId < manager.m_vehicles.m_buffer.Length
                && CargoDronePrefab.IsDedicated(
                    manager.m_vehicles.m_buffer[vehicleId].Info))
            {
                _dedicatedFleetCountFrame = uint.MaxValue;
                _dedicatedFleetCount = -1;
            }
            ClearTransaction(vehicleId);
            AdoptedJourneyTokens[vehicleId] = 0u;
            ClearBlockedTarget(vehicleId);
            ClearPendingLaunchPosition(vehicleId);
            FlyingCarVisuals.ReleaseCargoDrone(vehicleId);
        }

        private static int CountActiveDrones(
            VehicleManager manager,
            int vehicleLimit)
        {
            int count = 0;
            for (int vehicleIndex = 1;
                 vehicleIndex < vehicleLimit;
                 vehicleIndex++)
            {
                ushort vehicleId = (ushort)vehicleIndex;
                if (!Transactions[vehicleId].Active)
                    continue;
                ref Vehicle data = ref manager.m_vehicles.m_buffer[vehicleId];
                CargoDroneTransaction ignored;
                if (TryGet(vehicleId, ref data, out ignored))
                    count++;
            }
            return count;
        }

        private static bool TryAdopt(ushort vehicleId, ref Vehicle data)
        {
            if (!CityAirMobilitySettings.AllowCargoDrones
                || !UniversalFlyingCarController.NewFlightAdoptionAllowed)
                return false;

            CargoTruckAI cargoAi = data.Info == null
                ? null
                : data.Info.m_vehicleAI as CargoTruckAI;
            if (cargoAi == null)
            {
                Increment(ref _adoptRejectMissingAi);
                return false;
            }

            bool returningToSource = IsReturningToSource(ref data);
            ushort nativeTargetBuilding = data.m_targetBuilding;
            ushort targetBuilding = returningToSource
                ? data.m_sourceBuilding
                : nativeTargetBuilding;
            BuildingManager buildings = BuildingManager.instance;
            int buildingLimit = buildings == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    buildings.m_buildings.m_size,
                    buildings.m_buildings.m_buffer.Length);
            if (targetBuilding == 0
                || buildings == null
                || targetBuilding >= buildingLimit)
            {
                Increment(ref _adoptRejectTarget);
                return false;
            }

            ref Building building =
                ref buildings.m_buildings.m_buffer[targetBuilding];
            BuildingAI buildingAi = building.Info == null
                ? null
                : building.Info.m_buildingAI;
            if (buildingAi == null)
            {
                Increment(ref _adoptRejectTarget);
                return false;
            }

            ushort reservedVehicle = ReservedTargetVehicles[targetBuilding];
            if (reservedVehicle != 0
                && reservedVehicle != vehicleId
                && IsTargetReservationActive(
                    reservedVehicle,
                    targetBuilding))
            {
                Increment(ref _adoptRejectDuplicate);
                return false;
            }
            if (reservedVehicle != 0
                && reservedVehicle != vehicleId)
            {
                ReservedTargetVehicles[targetBuilding] = 0;
            }

            Vector3 destination;
            Vector3 targetDirection;
            Randomizer randomizer =
                CargoDroneDispatchContext.CreateEndpointRandomizer(
                    data.m_sourceBuilding,
                    targetBuilding,
                    data.m_transferType,
                    true);
            buildingAi.CalculateUnspawnPosition(
                targetBuilding,
                ref building,
                ref randomizer,
                data.Info,
                out destination,
                out targetDirection);
            if (destination == Vector3.zero)
            {
                Increment(ref _adoptRejectEndpoint);
                return false;
            }
            Vector3 finalTouchdown;
            if (!CargoDroneDispatchContext.TryResolveClearTargetPosition(
                    destination,
                    targetDirection,
                    targetBuilding,
                    data.Info,
                    vehicleId,
                    out finalTouchdown))
            {
                Increment(ref _adoptRejectLanding);
                return false;
            }

            Vector3 launchPosition;
            bool continuingFlight = HasPendingLaunchPosition[vehicleId];
            if (continuingFlight)
            {
                launchPosition = PendingLaunchPositions[vehicleId];
            }
            else if (returningToSource)
            {
                launchPosition = data.GetLastFramePosition();
            }
            else if (!CargoDroneDispatchContext.TryResolveLaunchPosition(
                         data.m_sourceBuilding,
                         targetBuilding,
                         data.m_transferType,
                         data.Info,
                         out launchPosition))
            {
                Increment(ref _adoptRejectLaunch);
                return false;
            }
            float distance = Vector3.Distance(
                launchPosition,
                finalTouchdown);
            float altitudeOffset;
            uint token = CreateJourneyToken(ref data);
            if (continuingFlight
                && distance <= MinimumContinuationFlightDistance)
            {
                ClearBlockedTarget(vehicleId);
                AssignTransaction(vehicleId, CreateTransaction(
                    ref data,
                    nativeTargetBuilding,
                    finalTouchdown,
                    0f,
                    token));
                CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Cargo drone vehicle=" + vehicleId
                          + " next native destination is within "
                          + MinimumContinuationFlightDistance.ToString("0")
                          + "m of its retained touchdown; delivering payload="
                          + data.m_transferSize
                          + " directly through CargoTruckAI instead of"
                          + " creating a near-zero flight targetBuilding="
                          + targetBuilding
                          + " distance=" + distance.ToString("0.0") + "m.");
                CompleteDeliveryCore(
                    cargoAi,
                    vehicleId,
                    ref data,
                    false);
                return false;
            }
            if (distance < MinimumNonZeroFlightDistance)
            {
                Increment(ref _adoptRejectDistance);
                return false;
            }
            if (!FlyingCarCollisionAvoidance.IsVerticalColumnClear(
                    launchPosition)
                || !AirborneFlightPrimitives.IsGroundPositionClear(
                    vehicleId,
                    launchPosition)
                || FlyingCarFlightRegistry.IsLandingReserved(
                    launchPosition))
            {
                Increment(ref _adoptRejectLaunchColumn);
                return false;
            }
            if (!TryResolveFlightAltitude(
                    vehicleId,
                    launchPosition,
                    finalTouchdown,
                    out altitudeOffset))
            {
                Increment(ref _adoptRejectFlightRuntime);
                return false;
            }

            if (AdoptedJourneyTokens[vehicleId] == token
                && !continuingFlight)
            {
                Increment(ref _adoptRejectDuplicate);
                return false;
            }

            AssignTransaction(vehicleId, CreateTransaction(
                ref data,
                nativeTargetBuilding,
                finalTouchdown,
                altitudeOffset,
                token));

            if (!BeginFlight(
                    vehicleId,
                    ref data,
                    launchPosition,
                    finalTouchdown,
                    altitudeOffset))
            {
                Increment(ref _adoptRejectBeginFlight);
                ClearTransaction(vehicleId);
                FlyingCarVisuals.ReleaseCargoDrone(vehicleId);
                return false;
            }

            ClearPendingLaunchPosition(vehicleId);
            ClearBlockedTarget(vehicleId);
            AdoptedJourneyTokens[vehicleId] = token;
            FlightSessionStatistics.Record(
                FlightSessionCategory.CargoDrone);
            CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Adopted cargo drone vehicle=" + vehicleId
                      + " sourceBuilding=" + data.m_sourceBuilding
                      + " targetBuilding=" + targetBuilding
                      + " returningToSource=" + returningToSource
                      + " transferType=" + data.m_transferType
                      + " payload=" + data.m_transferSize
                      + " physicalSize="
                      + CargoDronePrefab.GetPhysicalSizeName(
                          data.Info,
                          data.m_transferSize)
                      + " nominalSizeCapacity="
                      + CargoDronePrefab.GetNominalSizeCapacity(
                          data.Info,
                          data.m_transferSize)
                      + " priority="
                      + Transactions[vehicleId].PriorityDelivery
                      + " continuation=" + continuingFlight
                      + " remainingDistance=" + distance.ToString("0")
                      + " altitudeOffset="
                      + altitudeOffset.ToString("0")
                      + "f.");
            return true;
        }

        private static void Increment(ref int counter)
        {
            if (counter < int.MaxValue)
                counter++;
        }

        private static void ResetAdoptionDiagnostics()
        {
            _adoptRejectMissingAi = 0;
            _adoptRejectTarget = 0;
            _adoptRejectEndpoint = 0;
            _adoptRejectLanding = 0;
            _adoptRejectLaunch = 0;
            _adoptRejectDistance = 0;
            _adoptRejectLaunchColumn = 0;
            _adoptRejectFlightRuntime = 0;
            _adoptRejectDuplicate = 0;
            _adoptRejectBeginFlight = 0;
        }

        private static void AssignTransaction(
            ushort vehicleId,
            CargoDroneTransaction transaction)
        {
            ClearTransaction(vehicleId);
            Transactions[vehicleId] = transaction;
            ushort landingBuilding = GetLandingBuilding(transaction);
            if (transaction.Active && landingBuilding != 0)
            {
                ReservedTargetVehicles[landingBuilding] = vehicleId;
            }
        }

        private static void ClearTransaction(ushort vehicleId)
        {
            if (vehicleId == 0)
                return;

            CargoDroneTransaction existing = Transactions[vehicleId];
            ushort landingBuilding = GetLandingBuilding(existing);
            if (existing.Active
                && landingBuilding != 0
                && ReservedTargetVehicles[landingBuilding] == vehicleId)
            {
                ReservedTargetVehicles[landingBuilding] = 0;
            }
            Transactions[vehicleId] = default(CargoDroneTransaction);
        }

        private static void ReleaseTargetReservation(
            ushort vehicleId,
            ushort targetBuilding)
        {
            if (targetBuilding != 0
                && ReservedTargetVehicles[targetBuilding] == vehicleId)
            {
                ReservedTargetVehicles[targetBuilding] = 0;
            }
        }

        private static bool IsTargetReservationActive(
            ushort vehicleId,
            ushort targetBuilding)
        {
            VehicleManager manager = VehicleManager.instance;
            int vehicleLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_vehicles.m_size,
                    manager.m_vehicles.m_buffer.Length);
            if (vehicleId == 0 || vehicleId >= vehicleLimit)
                return false;

            ref Vehicle data =
                ref manager.m_vehicles.m_buffer[vehicleId];
            CargoDroneTransaction transaction;
            return TryGet(vehicleId, ref data, out transaction)
                   && !transaction.DeliveryStarted
                   && GetLandingBuilding(transaction) == targetBuilding;
        }

        private static ushort GetLandingBuilding(
            CargoDroneTransaction transaction)
        {
            return transaction.TargetBuilding != 0
                ? transaction.TargetBuilding
                : transaction.SourceBuilding;
        }

        private static CargoDroneTransaction CreateTransaction(
            ref Vehicle data,
            ushort targetBuilding,
            Vector3 finalTouchdown,
            float altitudeOffset,
            uint token)
        {
            return new CargoDroneTransaction
            {
                Active = true,
                DeliveryStarted = false,
                LandingPauseStarted = false,
                TerminalReleasePending = false,
                PriorityDelivery =
                    CargoDronePriorityService.IsPriorityMatch(
                        targetBuilding,
                        (TransferManager.TransferReason)data.m_transferType),
                PrefabIndex = data.Info.m_prefabDataIndex,
                SourceBuilding = data.m_sourceBuilding,
                TargetBuilding = targetBuilding,
                TransferType = data.m_transferType,
                CargoAmount = data.m_transferSize,
                LandingPauseStartFrame = 0u,
                JourneyToken = token,
                Destination = finalTouchdown,
                AltitudeOffset = altitudeOffset
            };
        }

        internal static bool IsGroundTouchdownClear(
            ushort landingVehicleId,
            Vector3 position)
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
            {
                return false;
            }

            // Initial cargo dispatch is validated before the dedicated drone
            // has a vehicle ID. Retain the released cargo-only separation
            // check for that pre-allocation boundary; body-aware yaw checks
            // begin as soon as the concrete drone exists.
            if (landingVehicleId == 0)
            {
                float separationSqr =
                    GroundTouchdownSeparation * GroundTouchdownSeparation;
                int vehicleLimit = CityAirMobilityCapacity
                    .GetUShortBufferLimit(
                        manager.m_vehicles.m_size,
                        manager.m_vehicles.m_buffer.Length);
                for (int index = 0;
                     index < PendingGroundVehicles.Count;
                     index++)
                {
                    ushort vehicleId = PendingGroundVehicles[index];
                    if (vehicleId == 0
                        || vehicleId >= vehicleLimit
                        || !HasPendingLaunchPosition[vehicleId])
                    {
                        continue;
                    }

                    Vector3 occupied = PendingLaunchPositions[vehicleId];
                    float deltaX = occupied.x - position.x;
                    float deltaZ = occupied.z - position.z;
                    if (deltaX * deltaX + deltaZ * deltaZ < separationSqr
                        && Mathf.Abs(occupied.y - position.y)
                           < GroundTouchdownHeight)
                    {
                        return false;
                    }
                }
                return true;
            }

            if (landingVehicleId >= manager.m_vehicles.m_buffer.Length)
                return false;

            ref Vehicle landingVehicle =
                ref manager.m_vehicles.m_buffer[landingVehicleId];
            return IsGroundTouchdownClear(
                landingVehicleId,
                ref landingVehicle,
                position,
                landingVehicle.GetLastFrameData().m_rotation);
        }

        internal static bool IsGroundTouchdownClear(
            ushort landingVehicleId,
            ref Vehicle landingVehicle,
            Vector3 position,
            Quaternion landingRotation)
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return false;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            for (int index = 0;
                 index < PendingGroundVehicles.Count;
                 index++)
            {
                ushort vehicleId = PendingGroundVehicles[index];
                if (vehicleId == landingVehicleId
                    || vehicleId == 0
                    || vehicleId >= vehicleLimit
                    || !HasPendingLaunchPosition[vehicleId])
                {
                    continue;
                }

                Vector3 occupied = PendingLaunchPositions[vehicleId];
                ref Vehicle pendingVehicle = ref manager.m_vehicles
                    .m_buffer[vehicleId];
                if (UniversalFlyingCarController
                        .DoVehicleFootprintsOverlapForLanding(
                            ref landingVehicle,
                            position,
                            landingRotation,
                            ref pendingVehicle,
                            occupied,
                            0.25f)
                    && Mathf.Abs(occupied.y - position.y)
                       < GroundTouchdownHeight)
                {
                    return false;
                }
            }
            return true;
        }

        internal static void AccumulateGroundTouchdownBlockedYawMask(
            ushort landingVehicleId,
            ref Vehicle landingVehicle,
            Vector3 position,
            float initialYaw,
            float yawIncrement,
            int candidateCount,
            ref uint blockedYawMask)
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
            {
                blockedYawMask = (1u << candidateCount) - 1u;
                return;
            }
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            uint allBlocked = (1u << candidateCount) - 1u;
            for (int index = 0;
                 index < PendingGroundVehicles.Count;
                 index++)
            {
                ushort vehicleId = PendingGroundVehicles[index];
                if (vehicleId == landingVehicleId
                    || vehicleId == 0
                    || vehicleId >= vehicleLimit
                    || !HasPendingLaunchPosition[vehicleId])
                {
                    continue;
                }
                Vector3 occupied = PendingLaunchPositions[vehicleId];
                if (Mathf.Abs(occupied.y - position.y)
                    >= GroundTouchdownHeight)
                {
                    continue;
                }
                ref Vehicle pendingVehicle = ref manager.m_vehicles
                    .m_buffer[vehicleId];
                for (int step = 0; step < candidateCount; step++)
                {
                    uint bit = 1u << step;
                    if ((blockedYawMask & bit) != 0u)
                        continue;
                    Quaternion candidate = Quaternion.Euler(
                        0f,
                        initialYaw + step * yawIncrement,
                        0f);
                    if (UniversalFlyingCarController
                            .DoVehicleFootprintsOverlapForLanding(
                                ref landingVehicle,
                                position,
                                candidate,
                                ref pendingVehicle,
                                occupied,
                                0.25f))
                    {
                        blockedYawMask |= bit;
                    }
                }
                if (blockedYawMask == allBlocked)
                    return;
            }
        }

        private static void SetPendingLaunchPosition(
            ushort vehicleId,
            Vector3 position)
        {
            if (!HasPendingLaunchPosition[vehicleId])
                PendingGroundVehicles.Add(vehicleId);
            HasPendingLaunchPosition[vehicleId] = true;
            PendingLaunchPositions[vehicleId] = position;
        }

        private static void ClearPendingLaunchPosition(ushort vehicleId)
        {
            if (vehicleId == 0)
                return;
            if (HasPendingLaunchPosition[vehicleId])
                PendingGroundVehicles.Remove(vehicleId);
            HasPendingLaunchPosition[vehicleId] = false;
            PendingLaunchPositions[vehicleId] = Vector3.zero;
        }

        private static void ClearBlockedTarget(ushort vehicleId)
        {
            if (vehicleId == 0)
                return;
            BlockedTargetBuildings[vehicleId] = 0;
            BlockedTargetStartFrames[vehicleId] = 0u;
        }

        private static bool TryGet(
            ushort vehicleId,
            ref Vehicle data,
            out CargoDroneTransaction transaction)
        {
            transaction = default(CargoDroneTransaction);
            if (vehicleId == 0)
                return false;

            TryActivatePendingLoadedCargoState(
                vehicleId,
                ref data);
            CargoDroneTransaction candidate = Transactions[vehicleId];
            if (!candidate.Active)
                return false;
            if ((data.m_flags & Vehicle.Flags.Created) == 0
                || data.Info == null
                || data.Info.m_prefabDataIndex != candidate.PrefabIndex
                || data.m_sourceBuilding != candidate.SourceBuilding
                || data.m_targetBuilding != candidate.TargetBuilding
                || data.m_transferType != candidate.TransferType)
            {
                ClearTransaction(vehicleId);
                return false;
            }

            transaction = candidate;
            return true;
        }

        private static bool IsCandidate(ref Vehicle data)
        {
            const Vehicle.Flags blocked = Vehicle.Flags.Deleted
                                          | Vehicle.Flags.TakingOff
                                          | Vehicle.Flags.Flying
                                          | Vehicle.Flags.Landing
                                          | Vehicle.Flags.GoingBack
                                          | Vehicle.Flags.Arriving
                                          | Vehicle.Flags.Leaving;
            return (data.m_flags & Vehicle.Flags.Created) != 0
                   && data.Info != null
                   && data.Info.m_vehicleAI is CargoDroneAI
                   && data.m_sourceBuilding != 0
                   && data.m_targetBuilding != 0
                   && data.m_transferSize >= 1
                   && data.m_transferSize
                      <= CargoDronePrefab.MaximumAcceptedNativeLoad
                   && data.m_leadingVehicle == 0
                   && data.m_trailingVehicle == 0
                   && (data.m_flags & blocked) == 0;
        }

        private static bool IsReadyForFlight(ref Vehicle data)
        {
            const Vehicle.Flags blocked =
                Vehicle.Flags.Deleted
                | Vehicle.Flags.TakingOff
                | Vehicle.Flags.Flying
                | Vehicle.Flags.Landing
                | Vehicle.Flags.Arriving;
            return (data.m_flags & Vehicle.Flags.Created) != 0
                   && CargoDronePrefab.IsDedicated(data.Info)
                   && data.m_sourceBuilding != 0
                   && data.m_targetBuilding != 0
                   && data.m_transferSize >= 1
                   && data.m_transferSize
                      <= CargoDronePrefab.MaximumAcceptedNativeLoad
                   && data.m_leadingVehicle == 0
                   && data.m_trailingVehicle == 0
                   && (data.m_flags & blocked) == 0;
        }

        private static bool IsReturningToSource(ref Vehicle data)
        {
            return (data.m_flags & Vehicle.Flags.GoingBack) != 0
                   && data.m_sourceBuilding != 0
                   && data.m_targetBuilding == 0;
        }

        private static uint CreateJourneyToken(ref Vehicle data)
        {
            uint token = data.m_path
                         ^ ((uint)data.m_sourceBuilding << 16)
                         ^ data.m_targetBuilding
                         ^ ((uint)data.m_transferType << 24)
                         ^ ((uint)data.m_transferSize << 4);
            if (IsReturningToSource(ref data))
                token ^= 0x9e3779b9u;
            return token == 0u ? 1u : token;
        }
    }
}
